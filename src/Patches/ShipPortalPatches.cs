using HarmonyLib;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;

namespace RaftNpsBridge.Patches;

/// <summary>
/// Portals built on a ValheimRAFT vehicle. ValheimRAFT already teleports to the destination portal's
/// current position (Teleport_Patch keeps the target portal in m_teleportTarget), but Valheim ends the
/// teleport as soon as the area is "ready" and it finds a floor, which can be before the vehicle has
/// loaded: the deck is missing, and after 15 s Valheim puts the player on the ground or seabed
/// under the target instead. QuickTeleport shortens these waits further.
///
/// While the local player teleports to a portal that belongs to a vehicle, this keeps the target
/// position and rotation on the portal's live transform (or its ZDO before it has loaded), and
/// reports the area around the target as not ready until the vehicle has finished loading and the
/// portal sits on it. After <see cref="MaxWaitSeconds"/>, or when the portal is gone, it stops
/// holding and Valheim decides.
///
/// This game's copy of a portal can say it is somewhere its vehicle is not: the portal was left
/// behind there, or this game last had news of it there. Then the vehicle never loads around the
/// target. Once the area has loaded and, <see cref="NotHereSeconds"/> later, the vehicle is still not
/// loading there, the teleport takes the player back to where they entered, as Valheim does when a
/// portal is blocked, instead of holding them for the full wait.
/// </summary>
[HarmonyPatch]
internal static class ShipPortalPatches
{
  private const float MaxWaitSeconds = 60f;

  // After the area around the target has loaded: how long the vehicle gets to appear there, or, once
  // it has finished loading, to have the portal on it.
  private const float NotHereSeconds = 10f;

  // IsAreaReady calls this close to the target are the arrival check; others are left alone.
  private const float TargetRadiusMetres = 16f;

  // ValheimRAFT sets the first target in front of the destination portal. A target this far from the
  // portal means the teleport did not go through it (m_teleportTarget can hold a stale entry, for
  // example before a dungeon entrance).
  private const float StartTargetToleranceMetres = 50f;

  private sealed class Arrival
  {
    public ZDOID PortalId;
    public float StartTime;
    public Vector3 Target;

    // The vehicle has loaded, or the wait gave up: Valheim decides from here on.
    public bool IsReleased;

    // When Valheim first found every object it knows of around the target loaded. Null until then.
    public float? AreaReadyTime;
  }

  // Only the local player's teleport is tracked. Null means Valheim decides when it ends.
  private static Arrival? _arrival;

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

    if (!___m_teleporting || !Teleport_Patch.m_teleportTarget.TryGetValue(__instance, out var portalId))
    {
      _arrival = null;
      return;
    }

    // No ZDO: the portal was removed or its vehicle destroyed. No parent: not a portal on a vehicle.
    var portalZdo = ZDOMan.instance.GetZDO(portalId);
    var vehicleId = portalZdo?.GetInt(VehicleZdoVars.MBParentId, 0) ?? 0;
    if (portalZdo == null || vehicleId == 0)
    {
      _arrival = null;
      return;
    }

    var (position, rotation) = GetExit(portalZdo);
    var now = Time.time;
    if (_arrival == null || _arrival.PortalId != portalId)
    {
      // Until an arrival exists this patch does not write the target, so it still holds where
      // TeleportTo sent the player.
      if ((___m_teleportTargetPos - position).sqrMagnitude > StartTargetToleranceMetres * StartTargetToleranceMetres)
      {
        _arrival = null;
        return;
      }

      _arrival = new Arrival { PortalId = portalId, StartTime = now };
      Plugin.Log.LogInfo($"Teleporting to a portal on vehicle {vehicleId}: arrival waits until the vehicle has loaded (at most {MaxWaitSeconds:F0}s).");
    }

    var arrival = _arrival;
    ___m_teleportTargetPos = position;
    ___m_teleportTargetRot = rotation;
    arrival.Target = position;

    if (arrival.IsReleased) return;

    if (IsVehicleReady(vehicleId, portalZdo))
    {
      arrival.IsReleased = true;
      Plugin.Log.LogInfo($"Vehicle {vehicleId} has loaded after {now - arrival.StartTime:F1}s: arriving at its portal.");
    }
    else if (arrival.AreaReadyTime is { } areaReadyTime && now - areaReadyTime >= NotHereSeconds && !IsVehicleLoading(vehicleId))
    {
      // Valheim's own way back when a portal is blocked: its from position, with its message. Without
      // ValheimRAFT's target entry, ValheimRAFT does not put the player at the portal when the teleport
      // ends, and this patch stops moving the target.
      ___m_teleportTargetPos = ___m_teleportFromPos;
      ___m_teleportTargetRot = ___m_teleportFromRot;
      Teleport_Patch.m_teleportTarget.Remove(__instance);
      _arrival = null;
      __instance.Message(MessageHud.MessageType.Center, "$msg_portal_blocked");
      Plugin.Log.LogWarning(
        $"Vehicle {vehicleId} is not at its portal {portalId}: this game has the portal at {position:F0}, and {now - areaReadyTime:F0}s after " +
        "that area loaded the vehicle was not loading there. The portal was left behind there, or this game's news of it is out of date. " +
        "Sending you back to where you entered.");
    }
    else if (now - arrival.StartTime >= MaxWaitSeconds)
    {
      arrival.IsReleased = true;
      Plugin.Log.LogWarning($"Vehicle {vehicleId} had not loaded after {MaxWaitSeconds:F0}s. Letting the teleport finish without it.");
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
    if (!__result) return;

    var arrival = _arrival;
    if (arrival == null || arrival.IsReleased) return;

    // Null between death and respawn.
    var player = Player.m_localPlayer;
    if (player == null || !player.IsTeleporting()) return;
    if ((point - arrival.Target).sqrMagnitude > TargetRadiusMetres * TargetRadiusMetres) return;

    arrival.AreaReadyTime ??= Time.time;
    __result = false;
  }

  /// <summary>
  /// Where Valheim puts a player leaving this portal: in front of it and 1 m up. Before the portal
  /// has loaded this uses its ZDO, which ValheimRAFT keeps in step with the vehicle.
  /// </summary>
  private static (Vector3 position, Quaternion rotation) GetExit(ZDO portalZdo)
  {
    var instance = ZNetScene.instance.FindInstance(portalZdo);
    var source = instance != null ? instance.gameObject : ZNetScene.instance.GetPrefab(portalZdo.GetPrefab());
    var portal = source != null ? source.GetComponent<TeleportWorld>() : null;
    var exitDistance = portal != null ? portal.m_exitDistance : 1f;

    var origin = instance != null ? instance.transform.position : portalZdo.GetPosition();
    var rotation = instance != null ? instance.transform.rotation : portalZdo.GetRotation();
    return (origin + rotation * Vector3.forward * exitDistance + Vector3.up, rotation);
  }

  /// <summary>The vehicle has finished loading and the portal is one of its pieces.</summary>
  private static bool IsVehicleReady(int vehicleId, ZDO portalZdo)
  {
    if (!VehicleManager.VehicleInstances.TryGetValue(vehicleId, out var manager) || manager == null) return false;

    var pieces = manager.PiecesController;
    var movement = manager.MovementController;
    if (pieces == null || movement == null) return false;

    var portal = ZNetScene.instance.FindInstance(portalZdo);
    if (portal == null || portal.GetComponentInParent<VehiclePiecesController>() != pieces) return false;

    return LoadSettlePatches.HasFinishedLoading(movement, pieces);
  }

  /// <summary>The vehicle exists in this game and has not finished loading.</summary>
  private static bool IsVehicleLoading(int vehicleId)
  {
    if (!VehicleManager.VehicleInstances.TryGetValue(vehicleId, out var manager) || manager == null) return false;

    var pieces = manager.PiecesController;
    var movement = manager.MovementController;
    if (pieces == null || movement == null) return true;

    return !LoadSettlePatches.HasFinishedLoading(movement, pieces);
  }
}
