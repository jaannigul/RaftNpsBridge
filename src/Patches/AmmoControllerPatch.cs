using HarmonyLib;
using ValheimVehicles.SharedScripts;

namespace RaftNpsBridge.Patches;

/// <summary>
/// AmmoController.TryAddNearbyContainer subscribes a lambda to each chest's
/// Inventory.m_onChanged and never removes it. When the tracker is destroyed (the vehicle
/// reloads or moves) and the chest is not, the chest's next change calls OnContainerChanged on
/// the destroyed tracker, and its isActiveAndEnabled check throws. That happens inside
/// Container.Load, so the chest stops loading part-way.
/// This skips those calls. The stale delegates stay on the inventory until the chest unloads.
/// </summary>
[HarmonyPatch(typeof(AmmoController), "OnContainerChanged")]
internal static class AmmoControllerPatch
{
  // Unity's == operator: true for a destroyed component, where a member access would throw.
  private static bool Prefix(AmmoController __instance) => __instance != null;
}
