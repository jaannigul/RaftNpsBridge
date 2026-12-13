using System;
using System.Collections.Generic;
using HarmonyLib;
using ValheimVehicles.Shared.Constants;

namespace RaftNpsBridge.Patches;

/// <summary>
/// FarLands draws the pieces of zones past its handoff distance itself, as merged meshes, and hides
/// the game's own renderers of those pieces. It reads each piece's position and rotation from its
/// ZDO. ValheimRAFT keeps the pieces of a vehicle as children of the vehicle and writes the
/// vehicle's position into every piece's ZDO, and never updates the ZDO rotation, so FarLands drew
/// all of a ship's pieces stacked at the ship's centre in the rotation they were built with, and
/// hid the real ones. It also keeps what it drew in its cache as the ship's zone, so copies stayed
/// where the ship had been.
/// This keeps pieces that belong to a vehicle or a swivel (ValheimRAFT's own test, see
/// DynamicHierarchyBatchExclusion.HasPersistedMovingParent) out of FarLands: ZoneBuildingsReader
/// never sees them, so they are not drawn, not counted in a zone's fingerprint and not hidden, and
/// FarBuildings.Merged says no for them, so a freshly created piece is not hidden either.
///
/// FarLands is not referenced at build time: the targets are looked up by name, so a renamed
/// method only disables this patch, with a warning.
/// </summary>
internal static class FarLandsVehiclePiecesPatch
{
  private const string CollectType = "FarLands.ZoneBuildingsReader";
  private const string MergedTarget = "FarLands.FarBuildings:Merged";

  // ValheimRAFT stores the swivel parent under its string key.
  private static readonly int SwivelParentId = "SwivelParentId".GetStableHashCode();

  public static void Apply(Harmony harmony)
  {
    var collectType = AccessTools.TypeByName(CollectType);
    var collect = collectType == null
      ? null
      : AccessTools.Method(collectType, "Collect", new[] { typeof(List<ZDO>), typeof(Vector2s) });
    var merged = AccessTools.Method(MergedTarget, new[] { typeof(ZDO) });
    if (collect == null || merged == null || merged.ReturnType != typeof(bool))
    {
      Plugin.Log.LogWarning($"FarLandsVehiclePiecesPatch: NOT applied, {CollectType}.Collect(List<ZDO>, Vector2s) or {MergedTarget}(ZDO) was not found. FarLands may have changed; it may draw ValheimRAFT vehicles in the wrong place.");
      return;
    }

    try
    {
      harmony.Patch(collect, prefix: new HarmonyMethod(typeof(FarLandsVehiclePiecesPatch), nameof(Collect_Prefix)));
      harmony.Patch(merged, postfix: new HarmonyMethod(typeof(FarLandsVehiclePiecesPatch), nameof(Merged_Postfix)));
      Plugin.Log.LogInfo("FarLandsVehiclePiecesPatch: applied.");
    }
    catch (Exception e)
    {
      Plugin.Log.LogError($"FarLandsVehiclePiecesPatch: NOT applied. {e.Message}");
    }
  }

  /// <summary>
  /// The list is a ZDOMan sector list (or its portal list), so it is never changed: a zone that
  /// holds vehicle pieces gets a copy without them.
  /// </summary>
  private static void Collect_Prefix(ref List<ZDO> __0)
  {
    var zdos = __0;
    if (zdos == null) return;

    List<ZDO>? kept = null;
    for (var i = 0; i < zdos.Count; i++)
    {
      var zdo = zdos[i];
      if (kept == null)
      {
        if (!IsMovingPiece(zdo)) continue;
        kept = new List<ZDO>(zdos.Count);
        for (var j = 0; j < i; j++) kept.Add(zdos[j]);
        continue;
      }

      if (!IsMovingPiece(zdo)) kept.Add(zdo);
    }

    if (kept != null) __0 = kept;
  }

  private static void Merged_Postfix(ZDO __0, ref bool __result)
  {
    if (__result && IsMovingPiece(__0)) __result = false;
  }

  private static bool IsMovingPiece(ZDO? zdo)
  {
    return zdo != null &&
           (zdo.GetInt(VehicleZdoVars.MBParentId, 0) != 0 || zdo.GetInt(SwivelParentId, 0) != 0);
  }
}
