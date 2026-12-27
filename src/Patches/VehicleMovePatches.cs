using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.ConsoleCommands;
using ValheimVehicles.Controllers;
using ValheimVehicles.Patches;
using ValheimVehicles.Shared.Constants;

namespace RaftNpsBridge.Patches;

/// <summary>
/// ValheimRAFT's commands that move a vehicle ("vehicle move" and its vertical version). ValheimRAFT 6.0.4
/// waits up to 20 s for the destination to load while everyone is still at the old place, and then moves them
/// by hand in separate steps, the player before the deck they stand on or the wheel they hold. Valheim
/// destroys every object saved outside the area around the player, and it measures that area from where the
/// player is shown. Between the steps the player can be saved at the destination and shown at the old place,
/// so a move out of the area can destroy the player's own character: no respawn, and errors until the game is
/// restarted.
///
/// This moves the vehicle, its pieces and the creatures aboard in one frame, and sends the player after them
/// with Valheim's own teleport, aimed at the same place on the vehicle the way ValheimRAFT aims at a vehicle's
/// portal. The vehicle stays frozen until the player has arrived, so the area and its water are loaded when
/// its physics starts.
///
/// Another player aboard would have to be moved by their own game, which has the same problem, so the vehicle
/// is not moved while there is one.
/// </summary>
[HarmonyPatch]
internal static class VehicleMovePatches
{
  // ValheimRAFT lets a player out this far above the place it is given, and that can be inside a ceiling.
  private const float RaftExitHeight = 1f;
  private const float DeckClearance = 0.1f;

  // With nobody aboard: how long the vehicle gets to unload here before its physics is allowed again.
  private const float UnloadSeconds = 2f;

  private static readonly AccessTools.FieldRef<Character, float> MaxAirAltitude =
    AccessTools.FieldRefAccess<Character, float>("m_maxAirAltitude");

  [HarmonyPatch(typeof(VehicleCommands), "MoveVehicle")]
  [HarmonyPrefix]
  private static bool MoveVehicle_Prefix(VehicleManager? vehicleInstance, Vector3 offset, ref IEnumerator __result)
  {
    __result = MoveVehicle(vehicleInstance, offset);
    return false;
  }

  private static IEnumerator MoveVehicle(VehicleManager? manager, Vector3 offset)
  {
    var player = Player.m_localPlayer;
    if (manager == null || player == null) yield break;

    var movement = manager.MovementController;
    var pieces = manager.PiecesController;
    var onboard = manager.OnboardController;
    if (movement == null || movement.m_body == null || pieces == null || onboard == null ||
        manager.m_nview == null || !manager.m_nview.IsValid())
    {
      yield break;
    }

    // Pieces that have not arrived yet would stay behind.
    if (!LoadSettlePatches.HasFinishedLoading(movement, pieces))
    {
      Tell(player, "The vehicle is still loading. Try again in a few seconds.");
      yield break;
    }

    if (movement.IsTeleporting || player.IsTeleporting())
    {
      Tell(player, "A move or teleport is already running. Try again in a few seconds.");
      yield break;
    }

    var playersAboard = onboard.GetPlayersOnShip();
    if (playersAboard.Exists(other => other != player))
    {
      Tell(player, "Another player is aboard. Everyone else has to leave the vehicle before it can be moved.");
      yield break;
    }

    var vehicleId = manager.PersistentZdoId;
    var rootId = manager.m_nview.GetZDO().m_uid;
    var destination = manager.transform.position + offset;
    var heading = Quaternion.Euler(0f, manager.transform.eulerAngles.y, 0f);

    // First, because it can be refused, and then nothing has moved yet.
    var isPlayerAboard = playersAboard.Contains(player) || player.transform.IsChildOf(pieces.transform);
    if (isPlayerAboard && !TrySendPlayer(player, manager, vehicleId, destination, heading))
    {
      onboard.AddPlayerToLocalShip(player);
      Tell(player, "You teleported a moment ago. Try again in a few seconds.");
      yield break;
    }

    Plugin.Log.LogInfo(
      $"Moving vehicle {vehicleId} from {manager.transform.position:F0} to {destination:F0}, " +
      (isPlayerAboard ? "with you aboard." : "with nobody aboard."));

    var creatures = new List<Rigidbody>();
    try
    {
      // ValheimRAFT keeps a vehicle that is teleporting frozen, in every player's game.
      movement.SetIsTeleporting(true);
      if (isPlayerAboard) pieces.RemoveTempPiece(player.GetComponent<ZNetView>());
      Relocate(manager, movement, pieces, destination, heading, creatures);
    }
    catch (Exception e)
    {
      Plugin.Log.LogError($"Vehicle {vehicleId}: the move failed partway. {e}");
    }

    var unloadTime = Time.time + UnloadSeconds;
    while (isPlayerAboard
             ? player != null && player.IsTeleporting()
             : Time.time < unloadTime && TryGetMovement(vehicleId, out _))
    {
      // ValheimRAFT gives up on a teleport after 20 s, and a slow area can take longer to load.
      if (TryGetMovement(vehicleId, out var held) && !held!.IsTeleporting) held.SetIsTeleporting(true);
      yield return null;
    }

    // The vehicle, and the creatures with it, may have been unloaded and loaded again on the way.
    foreach (var creature in creatures)
    {
      if (creature != null) creature.isKinematic = false;
    }

    if (TryGetMovement(vehicleId, out var moved))
    {
      moved!.SetIsTeleporting(false);
      Plugin.Log.LogInfo($"Vehicle {vehicleId}: moved to {moved.transform.position:F0}, releasing it to ValheimRAFT's physics.");
      yield break;
    }

    // Not loaded here. When another player's game has it by now, that game clears this itself after 20 s.
    var zdo = ZDOMan.instance.GetZDO(rootId);
    if (zdo != null && (zdo.IsOwner() || !zdo.HasOwner())) zdo.Set(VehicleZdoVars.VehicleIsTeleporting, false);
    Plugin.Log.LogInfo($"Vehicle {vehicleId}: moved to {destination:F0}. It is no longer loaded here.");
  }

  /// <summary>
  /// Lets go of the wheel and starts Valheim's teleport to the place on the moved vehicle where the player
  /// stands now. False when Valheim refuses, as it does within 2 s of another teleport.
  /// </summary>
  private static bool TrySendPlayer(Player player, VehicleManager manager, int vehicleId, Vector3 destination, Quaternion heading)
  {
    // A player still attached or parented to the vehicle would be carried along, or destroyed when it unloads.
    Player_Patch.ReleasePlayerVehicleControl(player, unparentFromVehicle: true, callAttachStop: true);

    var toVehicle = Quaternion.Inverse(manager.transform.rotation);
    var place = toVehicle * (player.transform.position - manager.transform.position);
    var facing = Quaternion.Euler(0f, (toVehicle * player.transform.rotation).eulerAngles.y, 0f);

    // No portal to aim at: ValheimRAFT then goes by the vehicle and the place on it.
    Teleport_Patch.TeleportToObject(
      player,
      destination + heading * place + Vector3.up * DeckClearance,
      heading * facing,
      ZDOID.None,
      vehicleId,
      place + Vector3.up * (DeckClearance - RaftExitHeight),
      facing,
      0f);
    if (!player.IsTeleporting()) return false;

    ShipPortalPatches.KeepAreaAroundPlayer(player);
    return true;
  }

  /// <summary>
  /// Moves the vehicle, its pieces and the creatures aboard, in the world and in their saved data, within
  /// this frame. The creatures are left frozen and added to <paramref name="creatures"/>.
  /// </summary>
  private static void Relocate(
    VehicleManager manager,
    VehicleMovementController movement,
    VehiclePiecesController pieces,
    Vector3 destination,
    Quaternion heading,
    List<Rigidbody> creatures)
  {
    // Creative mode would keep the vehicle out of ValheimRAFT's physics after the move. ValheimRAFT's own move ends it too.
    if (manager.isCreative) manager.SetCreativeMode(false);

    if (!movement.m_body.isKinematic)
    {
      movement.m_body.linearVelocity = Vector3.zero;
      movement.m_body.angularVelocity = Vector3.zero;
      movement.m_body.isKinematic = true;
    }

    // Only the game that owns an object tells the server where it went.
    pieces.ClaimOwnershipAllPieces(ZDOMan.GetSessionID());
    foreach (var aboard in pieces.m_tempPieces)
    {
      if (aboard != null && aboard.IsValid() && !aboard.IsOwner()) aboard.ClaimOwnership();
    }

    var from = manager.transform.position;
    manager.m_nview.GetZDO().SetPosition(destination);
    var characters = VehiclePiecesController.StampAllVehicleZdosToPosition(
      manager.PersistentZdoId, destination, from, pieces.m_tempPieces);

    SetPose(manager.transform, movement.m_body, destination, heading);
    SetPose(pieces.transform, pieces.m_localRigidbody, destination, heading);

    foreach (var (nview, position) in characters)
    {
      if (nview == null || !nview.TryGetComponent<Character>(out var character)) continue;

      character.transform.position = position;
      // Otherwise moving the vehicle down counts as a fall.
      MaxAirAltitude(character) = position.y;
      if (!character.TryGetComponent<Rigidbody>(out var body)) continue;

      body.position = position;
      creatures.Add(body);
    }
  }

  private static void SetPose(Transform transform, Rigidbody? body, Vector3 position, Quaternion rotation)
  {
    transform.SetPositionAndRotation(position, rotation);
    if (body == null) return;

    body.position = position;
    body.rotation = rotation;
  }

  private static bool TryGetMovement(int vehicleId, out VehicleMovementController? movement)
  {
    movement = VehicleManager.VehicleInstances.TryGetValue(vehicleId, out var manager) && manager != null
      ? manager.MovementController
      : null;
    return movement != null;
  }

  private static void Tell(Player player, string message)
  {
    Plugin.Log.LogInfo($"Vehicle not moved. {message}");
    player.Message(MessageHud.MessageType.Center, message);
  }
}
