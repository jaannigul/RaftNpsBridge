using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace RaftNpsBridge.Patches;

/// <summary>
/// A player's game sends what it changed in a fixed order: Prioritized objects (players and
/// ValheimRAFT vehicles), then objects the server has never had, then everything else, until the send
/// is full. ValheimRAFT 6.0.4 changes a loaded vehicle's ZDO nearly every frame, and each time the
/// whole ZDO goes out, with the hull stored in it (up to about 3 KB). A few vehicles fill the upload that way,
/// so nothing behind them is ever sent: new building pieces, chest contents and repairs exist only in
/// that player's game. Logging out drops whatever still waits when the upload is full, and they are gone.
///
/// Here new objects always go out before vehicles, vehicles go before other changes at most ten times
/// a second and after them otherwise, and a vehicle nobody steers that hardly moves is sent at most
/// five times a second. The server's own sends are left alone.
/// </summary>
[HarmonyPatch]
internal static class VehicleUploadPatches
{
  private const float VehiclesFirstInterval = 0.1f;
  private const float IdleSendInterval = 0.2f;
  private const float IdleSpeed = 0.5f;

  // ZDOMan.ClientSortSendZDOS has just set m_tempSortValue to -1.5 for each second since the object was last
  // sent, at most 100 s, and to that maximum for one the server has never had.
  private const float SortValuePerSecond = -1.5f;
  private const float SortValueNeverSent = 100f * SortValuePerSecond;

  private static readonly List<ZDO> Vehicles = new();
  private static float _vehiclesFirstAt;
  private static bool _loggingOut;

  /// <summary>Runs last, after NetworkPerformanceSystem has moved fighting creatures forward in the list.</summary>
  [HarmonyPatch(typeof(ZDOMan), "CreateSyncList")]
  [HarmonyPostfix]
  [HarmonyPriority(Priority.Last)]
  private static void CreateSyncList_Postfix(List<ZDO> toSync)
  {
    if (ZNet.instance == null || ZNet.instance.IsServer()) return;

    var now = Time.time;
    var vehiclesFirst = !_loggingOut && now - _vehiclesFirstAt >= VehiclesFirstInterval;
    if (Arrange(toSync, vehiclesFirst, _loggingOut) && vehiclesFirst) _vehiclesFirstAt = now;
  }

  /// <summary>Logging out sends everything that still waits, so no vehicle is held back then.</summary>
  [HarmonyPatch(typeof(ZDOMan), "FlushClientObjects")]
  [HarmonyPrefix]
  private static void FlushClientObjects_Prefix() => _loggingOut = true;

  [HarmonyPatch(typeof(ZDOMan), "FlushClientObjects")]
  [HarmonyFinalizer]
  private static void FlushClientObjects_Finalizer() => _loggingOut = false;

  /// <summary>
  /// Moves the vehicles in the list and takes out the idle ones that were sent moments ago; those stay in the
  /// game's queue of changes for a later send. Returns whether any vehicle is left in the list.
  /// </summary>
  private static bool Arrange(List<ZDO> toSync, bool vehiclesFirst, bool sendAll)
  {
    Vehicles.Clear();
    var others = 0;
    var afterNew = 0;
    for (var i = 0; i < toSync.Count; i++)
    {
      var zdo = toSync[i];
      if (NpsOwnershipPatch.IsVehiclePrefab(zdo.GetPrefab()))
      {
        if (sendAll || !WasSentMomentsAgo(zdo) || !IsIdle(zdo)) Vehicles.Add(zdo);
        continue;
      }

      toSync[others++] = zdo;
      if (zdo.Type == ZDO.ObjectType.Prioritized || zdo.m_tempSortValue <= SortValueNeverSent) afterNew = others;
    }

    toSync.RemoveRange(others, toSync.Count - others);
    if (Vehicles.Count == 0) return false;

    toSync.InsertRange(vehiclesFirst ? afterNew : others, Vehicles);
    return true;
  }

  private static bool WasSentMomentsAgo(ZDO zdo) =>
    zdo.m_tempSortValue <= 0f && zdo.m_tempSortValue > IdleSendInterval * SortValuePerSecond;

  /// <summary>A vehicle this game has just handed to another player is not idle: the new owner has to hear of it.</summary>
  private static bool IsIdle(ZDO zdo) =>
    zdo.IsOwner()
    && zdo.GetLong(ZDOVars.s_user) == 0L
    && zdo.GetVec3(ZDOVars.s_velHash, Vector3.zero).sqrMagnitude < IdleSpeed * IdleSpeed;
}
