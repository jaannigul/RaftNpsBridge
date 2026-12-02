using HarmonyLib;
using ValheimVehicles.Controllers;

namespace RaftNpsBridge.Patches;

/// <summary>
/// ValheimRAFT 5.1.3 OnControlsHandOff passes Player.GetPlayerID() (the character profile id) to
/// ZDO.SetOwner. ZDO owners are peer session ids (ZDOMan.GetSessionID()), so no peer matches and
/// the server's ReleaseNearbyZDOS gives the vehicle to whichever nearby peer it checks first.
/// This runs right after the handoff, in the same frame, and sets the owner the handoff meant.
/// </summary>
[HarmonyPatch(typeof(VehicleMovementController), nameof(VehicleMovementController.OnControlsHandOff))]
internal static class VehicleOwnerPatches
{
  private static void Postfix(VehicleMovementController __instance, Player? targetPlayer)
  {
    // Same early-outs as OnControlsHandOff: when it returned before claiming, do nothing either.
    if (targetPlayer == null ||
        !__instance.Manager ||
        __instance.PiecesController == null ||
        __instance.m_nview == null ||
        __instance.m_nview.GetZDO() == null)
    {
      return;
    }

    // The player's own ZDO is owned by their peer.
    var ownerPeerId = targetPlayer.GetOwner();
    if (ownerPeerId == 0L) return;

    __instance.PiecesController.ClaimOwnershipAllPieces(ownerPeerId);

    var ram = __instance.vehicleRam;
    if (ram != null && ram.m_nview != null && ram.m_nview.GetZDO() != null)
    {
      ram.m_nview.GetZDO().SetOwner(ownerPeerId);
    }
  }
}

/// <summary>
/// RPC_RequestResponse is sent to everyone, the dedicated server included. There
/// Player.m_localPlayer is null, and when nobody held the wheel before, Player.GetPlayer(previous)
/// is null too, so the original's comparison passes and it calls Message on null (issue 363).
/// With no local player the messages have nobody to show to, so only the handoff runs.
/// </summary>
[HarmonyPatch(typeof(VehicleMovementController), "RPC_RequestResponse")]
internal static class ServerControlResponsePatch
{
  private static bool Prefix(VehicleMovementController __instance, bool granted, long targetPlayerId, long previousPlayerId)
  {
    if (Player.m_localPlayer != null) return true;

    __instance.CancelDebounceTakeoverControls();
    if (!__instance.Manager) return false;

    if (granted)
    {
      __instance.OnControlsHandOff(Player.GetPlayer(targetPlayerId), Player.GetPlayer(previousPlayerId));
    }

    return false;
  }
}
