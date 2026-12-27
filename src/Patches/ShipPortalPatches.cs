using System;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Patches;

namespace RaftNpsBridge.Patches;

/// <summary>
/// Portals built on a ValheimRAFT vehicle. ValheimRAFT 6.0.4 keeps the teleport aimed at the vehicle
/// (Teleport_Patch: the portal on the loaded vehicle, else the vehicle's position plus the portal's
/// place on it), and once the teleport has ended holds the player there for up to 10 s, until the
/// first pieces are active. Valheim still ends the teleport as soon as the area is "ready" and it
/// finds a floor, and a large vehicle keeps receiving pieces after the first ones are active, so the
/// deck under the portal can be missing when the player is let go. QuickTeleport shortens these waits
/// further.
///
/// While the local player teleports to a vehicle's portal, this reports the area around the target as
/// not ready until the vehicle has finished loading, and turns the player the way the portal faces
/// now. After <see cref="MaxWaitSeconds"/> it stops holding and Valheim decides.
///
/// This game's news of a vehicle can be out of date, and then the vehicle never loads where the
/// teleport goes. Once the area has loaded and, <see cref="NotHereSeconds"/> later, the vehicle is
/// still not there, the teleport takes the player back to where they entered, as Valheim does when a
/// portal is blocked.
/// </summary>
[HarmonyPatch]
internal static class ShipPortalPatches
{
  private const float MaxWaitSeconds = 60f;

  // After the area around the target has loaded: how long the vehicle gets to appear there.
  private const float NotHereSeconds = 10f;

  // IsAreaReady calls this close to the target are the arrival check; others are left alone.
  private const float TargetRadiusMetres = 16f;

  private sealed class Arrival
  {
    public ZDOID PortalId;
    public int VehicleId;
    public float StartTime;

    // The vehicle has loaded, or the wait gave up: Valheim decides from here on.
    public bool IsReleased;

    // Since when Valheim has found every object it knows of around the target loaded. Null while it has not.
    public float? AreaReadyTime;
  }

  // Only the local player's teleport is tracked. Null means Valheim decides when it ends.
  private static Arrival? _arrival;

  private static readonly AccessTools.FieldRef<Player, Vector3> TeleportTargetPos =
    AccessTools.FieldRefAccess<Player, Vector3>("m_teleportTargetPos");

  // Private in ValheimRAFT. While it tracks a teleport it overwrites the target every frame, so the player
  // can only be sent back after this. Null when an update renamed it: then nobody is sent back.
  private static readonly Action<Player>? StopRaftTracking = FindStopRaftTracking();

  private static Action<Player>? FindStopRaftTracking()
  {
    var method = AccessTools.Method(typeof(Teleport_Patch), "ClearTeleportTracking", new[] { typeof(Player) });
    if (method != null) return AccessTools.MethodDelegate<Action<Player>>(method);

    Plugin.Log.LogWarning("ShipPortalPatches: Teleport_Patch.ClearTeleportTracking was not found. ValheimRAFT may have changed; a teleport to a vehicle that is not there waits the full time instead of sending you back.");
    return null;
  }

  /// <summary>
  /// ValheimRAFT starts every teleport to a vehicle's portal here, and records it only when it began.
  /// The method is static and calls its player "__instance", a name Harmony fills with null for static
  /// methods, so the player is taken by position.
  /// </summary>
  [HarmonyPatch(typeof(Teleport_Patch), nameof(Teleport_Patch.TeleportToObject))]
  [HarmonyPostfix]
  private static void TeleportToObject_Postfix(Player __0, ZDOID objectId, int parentVehicleId)
  {
    var player = __0;
    if (player != null && player == Player.m_localPlayer) KeepAreaAroundPlayer(player);

    // Entering a portal again while the teleport runs also gets here.
    if (_arrival != null || parentVehicleId == 0) return;
    if (player == null || player != Player.m_localPlayer || !player.IsTeleporting()) return;
    if (!Teleport_Patch.m_teleportTarget.TryGetValue(player, out var portalId) || portalId != objectId) return;

    _arrival = new Arrival { PortalId = objectId, VehicleId = parentVehicleId, StartTime = Time.time };
    Plugin.Log.LogInfo($"Teleporting to vehicle {parentVehicleId}: arrival waits until the vehicle has loaded (at most {MaxWaitSeconds:F0}s).");
  }

  /// <summary>
  /// ValheimRAFT moves the area this game keeps loaded to the destination as soon as a teleport starts, but
  /// the player stays where they are for its first 2 s. Valheim destroys what is outside that area, the
  /// player's own character included, if it checks before the player's next update puts the area back. This
  /// puts it back at once; the teleport moves the area together with the player.
  /// </summary>
  internal static void KeepAreaAroundPlayer(Player player)
  {
    ZNet.instance.SetReferencePosition(player.transform.position);
  }

  /// <summary>Runs each frame of the local player's teleport, before Valheim and other mods.</summary>
  [HarmonyPatch(typeof(Player), "UpdateTeleport")]
  [HarmonyPrefix]
  [HarmonyPriority(Priority.First)]
  private static void UpdateTeleport_Prefix(
    Player __instance,
    bool ___m_teleporting,
    ref Vector3 ___m_teleportTargetPos,
    ref Quaternion ___m_teleportTargetRot,
    Vector3 ___m_teleportFromPos,
    Quaternion ___m_teleportFromRot)
  {
    if (__instance != Player.m_localPlayer) return;

    if (!___m_teleporting) _arrival = null;
    var arrival = _arrival;
    if (arrival == null) return;

    // ValheimRAFT follows the vehicle with the target position, but keeps the rotation it started with.
    var portal = ZNetScene.instance.FindInstance(arrival.PortalId);
    if (portal != null) ___m_teleportTargetRot = portal.transform.rotation;

    if (arrival.IsReleased) return;

    var now = Time.time;
    var waited = now - arrival.StartTime;
    var isVehicleHere = TryGetVehicle(arrival.VehicleId, out var hasFinishedLoading);
    var hasTimedOut = waited >= MaxWaitSeconds;

    if (hasFinishedLoading)
    {
      arrival.IsReleased = true;
      Plugin.Log.LogInfo($"Vehicle {arrival.VehicleId} has loaded after {waited:F1}s: arriving on it.");
    }
    else if (!isVehicleHere && StopRaftTracking != null &&
             (hasTimedOut || now - arrival.AreaReadyTime >= NotHereSeconds))
    {
      Plugin.Log.LogWarning(
        $"Vehicle {arrival.VehicleId} is not at {___m_teleportTargetPos:F0}, where this game has it: it was not loading there after {waited:F0}s. " +
        "This game's news of the vehicle is out of date, or the vehicle is gone. Sending you back to where you entered.");

      // Valheim's own way back when a portal is blocked: its from position, with its message.
      StopRaftTracking(__instance);
      ___m_teleportTargetPos = ___m_teleportFromPos;
      ___m_teleportTargetRot = ___m_teleportFromRot;
      _arrival = null;
      __instance.Message(MessageHud.MessageType.Center, "$msg_portal_blocked");
    }
    else if (hasTimedOut)
    {
      arrival.IsReleased = true;
      Plugin.Log.LogWarning($"Vehicle {arrival.VehicleId} had not loaded after {MaxWaitSeconds:F0}s. Letting the teleport finish without it.");
    }
  }

  /// <summary>
  /// Valheim, and QuickTeleport, end a teleport only when this says the target area is ready.
  /// Runs after every other postfix so the vehicle wait has the last word.
  /// </summary>
  [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.IsAreaReady))]
  [HarmonyPostfix]
  [HarmonyPriority(Priority.Last)]
  private static void IsAreaReady_Postfix(Vector3 point, ref bool __result)
  {
    var arrival = _arrival;
    if (arrival == null || arrival.IsReleased) return;

    // Null between death and respawn.
    var player = Player.m_localPlayer;
    if (player == null || !player.IsTeleporting()) return;
    if ((point - TeleportTargetPos(player)).sqrMagnitude > TargetRadiusMetres * TargetRadiusMetres) return;

    if (!__result)
    {
      // Also when newer news of the vehicle moved the target to an area that has yet to load.
      arrival.AreaReadyTime = null;
      return;
    }

    arrival.AreaReadyTime ??= Time.time;
    __result = false;
  }

  /// <summary>Whether the vehicle exists in this game, and whether it has finished loading.</summary>
  private static bool TryGetVehicle(int vehicleId, out bool hasFinishedLoading)
  {
    hasFinishedLoading = false;
    if (!VehicleManager.VehicleInstances.TryGetValue(vehicleId, out var manager) || manager == null) return false;

    var pieces = manager.PiecesController;
    var movement = manager.MovementController;
    hasFinishedLoading = pieces != null && movement != null && LoadSettlePatches.HasFinishedLoading(movement, pieces);
    return true;
  }
}
