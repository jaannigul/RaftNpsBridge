using System.Collections.Generic;
using HarmonyLib;

namespace RaftNpsBridge.Patches;

/// <summary>
/// Valheim keeps every portal in ZDOMan.m_portalObjects, one list per sector, and pairs portals
/// from those lists. It files a portal under its sector when the portal is created or an update
/// for it arrives, but never takes it out of the sector it left. A portal on a moving vehicle is
/// therefore listed under every sector it has passed through, and when it is destroyed only its
/// current sector's entry is removed while its ZDO is reused for another object.
///
/// Valheim's own pairing never pairs a portal with itself, but ValheimCommunityPatch's
/// 'Fix Portal Connection Scan' pairs the copies with each other: the portal links to itself,
/// shows as connected and teleports you back onto it.
///
/// This moves a portal's entry when its sector changes, so each portal is listed once, under
/// the sector it is in. Portal pairing runs on the server, so that is where this matters.
/// </summary>
[HarmonyPatch]
internal static class PortalListPatch
{
  private static readonly AccessTools.FieldRef<ZDOMan, Dictionary<ZoneSystem.SectorIndex, List<ZDO>>> PortalObjects =
    AccessTools.FieldRefAccess<ZDOMan, Dictionary<ZoneSystem.SectorIndex, List<ZDO>>>("m_portalObjects");

  private static readonly List<ZoneSystem.SectorIndex> EmptiedSectors = new();

  /// <summary>Runs whenever a ZDO's position changes. Valheim's own code returns straight away for portals.</summary>
  [HarmonyPatch(typeof(ZDO), "SetSector")]
  [HarmonyPostfix]
  private static void SetSector_Postfix(
    ZDO __instance,
    ZoneSystem.SectorIndex sectorIndex,
    ZoneSystem.SectorIndex oldSector)
  {
    if (sectorIndex == oldSector) return;

    var game = Game.instance;
    var zdoMan = ZDOMan.instance;
    if (game == null || zdoMan == null || !game.PortalPrefabHash.Contains(__instance.GetPrefab())) return;

    var portals = PortalObjects(zdoMan);
    var wasListed = false;
    foreach (var pair in portals)
    {
      if (pair.Key == sectorIndex || !pair.Value.Remove(__instance)) continue;
      wasListed = true;
      if (pair.Value.Count == 0) EmptiedSectors.Add(pair.Key);
    }

    foreach (var sector in EmptiedSectors) portals.Remove(sector);
    EmptiedSectors.Clear();

    // A portal Valheim has not filed yet, such as one being created, is left for Valheim to add.
    if (!wasListed) return;

    if (!portals.TryGetValue(sectorIndex, out var list)) portals[sectorIndex] = list = new List<ZDO>();
    if (!list.Contains(__instance)) list.Add(__instance);

    // Valheim marks the portal list for the next save when it files a portal under a new sector.
    zdoMan.SetDirtyPortals();
  }
}
