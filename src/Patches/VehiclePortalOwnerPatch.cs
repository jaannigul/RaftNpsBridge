using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.Controllers;

namespace RaftNpsBridge.Patches;

/// <summary>
/// A portal built on a vehicle moves only for the game that owns the portal's ZDO: ZDO.SetPosition
/// raises the data revision only for the owner, so other games' writes stay on their own copy.
/// ValheimRAFT keeps a portal's ZDO at the portal's own position, not at the vehicle's like other
/// pieces, so the portal and the vehicle can be in different sectors and the server can give them to
/// different players (ZDOMan.ReleaseNearbyZDOS hands out a ZDO by its position). When the portal's
/// owner is not the game sailing the vehicle, the portal stops moving for everyone once the vehicle
/// leaves that game's area: it stays where that game last saw it, its owner keeps it because it is
/// still in that game's area, and teleports to it go there.
///
/// Before ValheimRAFT writes the piece positions (ForceUpdateAllPiecePositions, on every sector
/// change and at least every 10 s), the game that owns the vehicle takes ownership of the vehicle's
/// portals, so the positions it writes reach everyone. ValheimRAFT puts a piece that has not loaded
/// at the vehicle's position, so a portal already left behind comes back to the vehicle.
/// </summary>
[HarmonyPatch(typeof(VehiclePiecesController), nameof(VehiclePiecesController.ForceUpdateAllPiecePositions), new[] { typeof(Vector3) })]
internal static class VehiclePortalOwnerPatch
{
  // Portals already reported, so the log shows each takeover once.
  private static readonly HashSet<ZDOID> Logged = new();

  private static void Prefix(VehiclePiecesController __instance)
  {
    // Same early-outs as ForceUpdateAllPiecePositions: take a portal only when its position is about to be written.
    var manager = __instance.Manager;
    var vehicleZdo = __instance.m_zdo;
    var zdoMan = ZDOMan.instance;
    var game = Game.instance;
    if (manager == null || !manager.IsInitialized || manager.isCreative ||
        vehicleZdo == null || !__instance.isActiveAndEnabled || zdoMan == null || game == null)
    {
      return;
    }

    if (!vehicleZdo.IsOwner()) return;

    var vehicleId = manager.PersistentZdoId;
    if (!VehiclePiecesController.m_allPieces.TryGetValue(vehicleId, out var pieceIds)) return;

    var portalPrefabs = game.PortalPrefabHash;
    foreach (var pieceId in pieceIds)
    {
      var zdo = zdoMan.GetZDO(pieceId);
      if (zdo == null || !zdo.IsValid() || zdo.IsOwner() || !portalPrefabs.Contains(zdo.GetPrefab())) continue;
      if (!VehiclePiecesController.IsPieceOfVehicle(zdo, vehicleId)) continue;

      var previousOwner = zdo.GetOwner();
      zdo.SetOwner(ZDOMan.GetSessionID());

      if (!Logged.Add(zdo.m_uid)) continue;
      var from = previousOwner == 0L ? "nobody" : $"connection {previousOwner}";
      var distance = Vector3.Distance(zdo.GetPosition(), vehicleZdo.GetPosition());
      Plugin.Log.LogInfo(
        $"Vehicle {vehicleId}: this game owns it and took over its portal '{zdo.GetString(ZDOVars.s_tag, "")}' ({zdo.m_uid}) from {from}, " +
        $"so the portal moves with the vehicle for everyone. It was listed {distance:F0} m from the vehicle.");
    }
  }
}
