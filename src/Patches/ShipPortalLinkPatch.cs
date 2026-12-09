using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.Controllers;

namespace RaftNpsBridge.Patches;

/// <summary>
/// Portals built on a ValheimRAFT vehicle lose their link on players' games. Every frame,
/// ValheimRAFT's SyncVehiclePortals writes each portal's rotation into its ZDO on every player's
/// game. Valheim's ZDO.SetRotation raises the data revision even when this game does not own the
/// ZDO, and a game ignores incoming data whose revision is not newer than its own. So each player's
/// copy of the portal always looks newer than the server's, the link the server sets never reaches
/// them, and the portal on the vehicle stays "Not connected": you can teleport to it but not back.
///
/// This lets only the ZDO's owner write the rotation. Position writes are left alone: Valheim's
/// ZDO.SetPosition raises the revision only for the owner.
/// </summary>
[HarmonyPatch]
internal static class ShipPortalLinkPatch
{
  // Last link logged per portal, so the log shows changes and not every frame.
  private static readonly Dictionary<ZDOID, ZDOID> LoggedLinks = new();

  [HarmonyPatch(typeof(VehiclePiecesController), nameof(VehiclePiecesController.SyncVehiclePortals))]
  [HarmonyTranspiler]
  private static IEnumerable<CodeInstruction> SyncVehiclePortals_Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    var setRotation = AccessTools.Method(typeof(ZDO), nameof(ZDO.SetRotation), [typeof(Quaternion)]);
    var replacement = AccessTools.Method(typeof(ShipPortalLinkPatch), nameof(SetRotationIfOwner));

    var list = new List<CodeInstruction>(instructions);
    var replaced = 0;
    foreach (var instruction in list)
    {
      if (!instruction.Calls(setRotation)) continue;
      instruction.opcode = OpCodes.Call;
      instruction.operand = replacement;
      replaced++;
    }

    if (replaced != 1)
    {
      throw new InvalidOperationException($"expected one ZDO.SetRotation call in SyncVehiclePortals, found {replaced}");
    }

    return list;
  }

  private static void SetRotationIfOwner(ZDO zdo, Quaternion rotation)
  {
    if (zdo.IsOwner()) zdo.SetRotation(rotation);
    LogLinkChange(zdo);
  }

  private static void LogLinkChange(ZDO zdo)
  {
    var link = zdo.GetConnectionZDOID(ZDOExtraData.ConnectionType.Portal);
    if (LoggedLinks.TryGetValue(zdo.m_uid, out var logged) && logged == link) return;
    LoggedLinks[zdo.m_uid] = link;

    var tag = zdo.GetString(ZDOVars.s_tag, "");
    var owner = zdo.IsOwner() ? "this game owns it" : zdo.HasOwner() ? "another player or the server owns it" : "nobody owns it";
    var state = link.IsNone() ? "not linked" : $"linked to {link}";
    Plugin.Log.LogInfo($"Portal '{tag}' on a vehicle ({zdo.m_uid}): {state}; {owner}.");
  }
}
