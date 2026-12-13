using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ValheimVehicles.Controllers;
using ValheimVehicles.SharedScripts;

namespace RaftNpsBridge.Patches;

/// <summary>
/// Marks the time ValheimRAFT spends in one of its "nobody aboard" checks, so AutoAnchorPatches
/// can tell an automatic anchor from one a player asked for. SyncAnchor runs every frame,
/// SendDelayedAnchor every 30s from the onboard player check, and DelayedAnchor after the
/// optional auto-anchor delay. Each calls SendSetAnchor(Anchored) when this game's list of
/// players aboard is empty.
/// </summary>
[HarmonyPatch]
internal static class AutoAnchorCheckPatch
{
  internal static VehicleMovementController? Checking;

  private static IEnumerable<MethodBase> TargetMethods()
  {
    yield return AccessTools.Method(typeof(VehicleMovementController), "SyncAnchor");
    yield return AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.SendDelayedAnchor));
    yield return AccessTools.Method(typeof(VehicleMovementController), nameof(VehicleMovementController.DelayedAnchor));
  }

  private static void Prefix(VehicleMovementController __instance) => Checking = __instance;

  private static void Finalizer() => Checking = null;
}

/// <summary>
/// Every game that has a vehicle loaded runs ValheimRAFT's "nobody aboard" checks against its own
/// list of players aboard, and SendSetAnchor sends the anchor to the game that owns the vehicle,
/// which applies it. A nearby player's game that has just loaded a sailing vehicle has not put
/// anyone aboard yet (the onboard area grows as the pieces arrive), so it anchored the vehicle
/// under the player steering it.
/// Here only the owner's game anchors automatically, and not while a player holds the wheel.
/// The owner also ignores an anchor request from another game unless that game's player holds
/// the wheel, so it is protected from players who run an older bridge or none.
/// </summary>
[HarmonyPatch]
internal static class AutoAnchorPatches
{
  private static readonly HashSet<(ZDOID, string)> Logged = new();

  [HarmonyPatch(typeof(VehicleMovementController), nameof(VehicleMovementController.SendSetAnchor))]
  [HarmonyPrefix]
  private static bool SendSetAnchor_Prefix(VehicleMovementController __instance, AnchorState state)
  {
    if (AutoAnchorCheckPatch.Checking != __instance || state != AnchorState.Anchored) return true;
    var zdo = __instance.m_nview != null ? __instance.m_nview.GetZDO() : null;
    if (zdo == null) return true;

    if (!__instance.m_nview!.IsOwner())
    {
      LogOnce(__instance, zdo, "owner", "this game found nobody aboard but did not anchor it: the game that owns the vehicle decides that.");
      return false;
    }

    var helmsman = GetHelmsman(zdo);
    if (helmsman == null) return true;
    LogOnce(__instance, zdo, "helmsman", $"this game found nobody aboard but did not anchor it: {helmsman.GetPlayerName()} holds the wheel.");
    return false;
  }

  [HarmonyPatch(typeof(VehicleMovementController), nameof(VehicleMovementController.RPC_SetAnchor))]
  [HarmonyPrefix]
  private static bool RPC_SetAnchor_Prefix(VehicleMovementController __instance, long sender, int state)
  {
    if (state != (int)AnchorState.Anchored || sender == ZDOMan.GetSessionID()) return true;
    var zdo = __instance.m_nview != null ? __instance.m_nview.GetZDO() : null;
    if (zdo == null) return true;

    var helmsman = GetHelmsman(zdo);
    if (helmsman != null && helmsman.GetOwner() == sender) return true;

    LogOnce(__instance, zdo, $"request {sender}", $"ignored an anchor request from another player's game (connection {sender}). Only the game of the player at the wheel drops the anchor, and the game that owns the vehicle drops it when nobody is aboard.");
    return false;
  }

  /// <summary>
  /// The player whose id the vehicle has as its wheel user (OnControlsHandOff sets it, releasing
  /// the wheel clears it), if that player is still in this game. A player who logged out at the
  /// wheel is gone, so the vehicle can anchor again.
  /// </summary>
  private static Player? GetHelmsman(ZDO zdo)
  {
    var playerId = zdo.GetLong(ZDOVars.s_user);
    return playerId == 0L ? null : Player.GetPlayer(playerId);
  }

  private static void LogOnce(VehicleMovementController movement, ZDO zdo, string kind, string message)
  {
    if (!Logged.Add((zdo.m_uid, kind))) return;
    Plugin.Log.LogInfo($"Vehicle {movement.Manager?.PersistentZdoId}: {message}");
  }
}
