using System.Collections.Generic;
using HarmonyLib;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;

namespace RaftNpsBridge.Patches;

/// <summary>
/// NetworkPerformanceSystem moves the owner of Prioritized ZDOs to the nearby player with the
/// lowest ping unless OwnershipPolicy.IsDirectlyControlled says someone controls it. It only
/// counts a ship as controlled when the prefab has Valheim's own Ship component. ValheimRAFT
/// vehicles are Prioritized but use their own ship class, so NPS reassigns them while somebody is
/// steering, and the vehicle ends up owned by one player while its pieces belong to another.
/// This reports ValheimRAFT vehicles, and pieces that belong to one, as controlled, which makes NPS
/// leave their ownership to ValheimRAFT.
///
/// NPS is not referenced at build time: the target is looked up by name, so a renamed method only
/// disables this patch, with a warning.
/// </summary>
internal static class NpsOwnershipPatch
{
  private const string TargetMethod = "NetworkPerformanceSystem.Runtime.OwnershipPolicy:IsDirectlyControlled";

  private static readonly Dictionary<int, bool> IsVehiclePrefabByHash = new();

  public static void Apply(Harmony harmony)
  {
    var target = AccessTools.Method(TargetMethod, new[] { typeof(ZDO) });
    if (target == null || target.ReturnType != typeof(bool))
    {
      Plugin.Log.LogWarning($"NpsOwnershipPatch: NOT applied, {TargetMethod}(ZDO) was not found. NetworkPerformanceSystem may have changed; ValheimRAFT vehicles are not protected from its ownership moves.");
      return;
    }

    try
    {
      harmony.Patch(target, postfix: new HarmonyMethod(typeof(NpsOwnershipPatch), nameof(Postfix)));
      Plugin.Log.LogInfo("NpsOwnershipPatch: applied.");
    }
    catch (System.Exception e)
    {
      Plugin.Log.LogError($"NpsOwnershipPatch: NOT applied. {e.Message}");
    }
  }

  private static void Postfix(ZDO __0, ref bool __result)
  {
    if (__result || __0 == null) return;

    if (IsVehiclePrefab(__0.GetPrefab()) || __0.GetInt(VehicleZdoVars.MBParentId, 0) != 0)
    {
      __result = true;
    }
  }

  internal static bool IsVehiclePrefab(int prefabHash)
  {
    if (IsVehiclePrefabByHash.TryGetValue(prefabHash, out var cached)) return cached;
    if (ZNetScene.instance == null) return false;

    var prefab = ZNetScene.instance.GetPrefab(prefabHash);
    // Unknown here (prefab not registered yet): decide again next time.
    if (prefab == null) return false;

    var isVehicle = PrefabNames.IsVehicle(prefab.name) || prefab.name.StartsWith(PrefabNames.AirVehicle);
    IsVehiclePrefabByHash[prefabHash] = isVehicle;
    return isVehicle;
  }
}
