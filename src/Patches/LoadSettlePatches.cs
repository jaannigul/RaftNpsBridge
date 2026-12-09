using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.SharedScripts;

namespace RaftNpsBridge.Patches;

/// <summary>
/// ValheimRAFT keeps a vehicle kinematic until its first piece activation pass completes, but a
/// large vehicle keeps receiving piece ZDOs from the server after that, and its first hull is often
/// built from only part of them. Simulating the partial vehicle floats it on the wrong hull and
/// centre of mass, and it shakes or launches.
/// This keeps it frozen until no piece has arrived for <see cref="QuietSeconds"/> and a hull has been
/// built from the pieces after the last one arrived (requesting that build itself when needed), at
/// most <see cref="MaxWaitSeconds"/>, then recalculates the centre of mass. While it waits, a hull
/// stored with the vehicle is not loaded instead of building one, and the partial hulls it builds are
/// not saved over the stored one. Once per loaded instance: building
/// on the vehicle later does not freeze it again.
/// It logs when it releases the vehicle and the top speed the vehicle reaches in its first
/// <see cref="SpeedWatchSeconds"/> of physics, so a vehicle that launches on release shows up in the log.
/// </summary>
[HarmonyPatch]
internal static class LoadSettlePatches
{
  private const float QuietSeconds = 2f;
  private const float MaxWaitSeconds = 30f;
  private const float SpeedWatchSeconds = 5f;
  private const float RebuildRetrySeconds = 3f;

  private sealed class PieceState
  {
    public float LastPieceTime;

    // Counts IncrementPieceRevision calls, so "built after the last piece" is exact within a frame.
    public int PieceRevision;
    public int BuildRevision = -1;
    public int LastHullRevision = -1;
    public int RebuildRequestedForRevision = -1;
    public float RebuildRequestedTime = -1f;
  }

  private sealed class SettleState
  {
    public float StartTime = -1f;
    public bool HasSettled;
    public float ReleaseTime = -1f;
    public float PhysicsStartTime = -1f;
    public float TopSpeed;
    public bool HasLoggedTopSpeed;
    // The last hull save while loading was skipped.
    public bool HasSkippedSave;
  }

  // Weak keys: entries go away with the destroyed controllers.
  private static readonly ConditionalWeakTable<VehiclePiecesController, PieceState> PieceStates = new();
  private static readonly ConditionalWeakTable<VehicleMovementController, SettleState> SettleStates = new();

  // True while ValheimRAFT builds a hull from the pieces. With the default foreground hull mode it
  // calls OnConvexHullGenerated before RebuildBounds returns.
  private static VehiclePiecesController? _buildingFromPieces;

  /// <summary>Set by Plugin when this patch class is applied.</summary>
  internal static bool IsActive;

  /// <summary>
  /// Whether this loaded vehicle has finished loading: released by this wait when it is active,
  /// otherwise when ValheimRAFT has activated its pieces.
  /// </summary>
  internal static bool HasFinishedLoading(VehicleMovementController movement, VehiclePiecesController pieces)
  {
    if (!IsActive) return pieces.IsInitialPieceActivationComplete;
    return SettleStates.TryGetValue(movement, out var state) && state.HasSettled;
  }

  /// <summary>ValheimRAFT has activated the pieces and none has arrived for <see cref="QuietSeconds"/>.</summary>
  private static bool HavePiecesSettled(VehiclePiecesController pieces, float now)
  {
    return pieces.IsInitialPieceActivationComplete &&
           pieces.PendingPiecesState is not (PendingPieceStateEnum.Running or PendingPieceStateEnum.Scheduled) &&
           now - PieceStates.GetOrCreateValue(pieces).LastPieceTime >= QuietSeconds;
  }

  /// <summary>Called for every piece added to or removed from the vehicle.</summary>
  [HarmonyPatch(typeof(VehiclePiecesController), nameof(VehiclePiecesController.IncrementPieceRevision))]
  [HarmonyPostfix]
  private static void IncrementPieceRevision_Postfix(VehiclePiecesController __instance)
  {
    var state = PieceStates.GetOrCreateValue(__instance);
    state.LastPieceTime = Time.time;
    state.PieceRevision++;
  }

  /// <summary>Only the build from the pieces runs this base method; stored hulls skip it.</summary>
  [HarmonyPatch(typeof(BasePiecesController), nameof(BasePiecesController.RebuildBounds))]
  [HarmonyPrefix]
  private static void RebuildBounds_Prefix(BasePiecesController __instance)
  {
    if (__instance is not VehiclePiecesController pieces) return;
    var state = PieceStates.GetOrCreateValue(pieces);
    state.BuildRevision = state.PieceRevision;
    _buildingFromPieces = pieces;
  }

  [HarmonyPatch(typeof(BasePiecesController), nameof(BasePiecesController.RebuildBounds))]
  [HarmonyFinalizer]
  private static void RebuildBounds_Finalizer()
  {
    _buildingFromPieces = null;
  }

  [HarmonyPatch(typeof(VehiclePiecesController), nameof(VehiclePiecesController.OnConvexHullGenerated))]
  [HarmonyPostfix]
  private static void OnConvexHullGenerated_Postfix(VehiclePiecesController __instance, bool hasSucceeded)
  {
    if (!hasSucceeded || _buildingFromPieces != __instance) return;
    var state = PieceStates.GetOrCreateValue(__instance);
    state.LastHullRevision = state.BuildRevision;
  }

  /// <summary>
  /// Only VehiclePiecesController.RebuildBounds asks this, to choose between loading the stored hull
  /// and building one. While the vehicle waits to be released, answer "not initialised" so the hull
  /// is built from the pieces that have arrived.
  /// </summary>
  [HarmonyPatch(typeof(VehicleManager), nameof(VehicleManager.IsConvexHullInitialized))]
  [HarmonyPostfix]
  private static void IsConvexHullInitialized_Postfix(VehicleManager __instance, ref bool __result)
  {
    if (!__result) return;
    var movement = __instance.MovementController;
    if (movement == null) return;
    if (SettleStates.TryGetValue(movement, out var state) && state.HasSettled) return;

    __result = false;
  }

  /// <summary>
  /// ValheimRAFT saves every hull it builds over the one stored with the vehicle, including the
  /// hulls built while a loading vehicle's pieces are still arriving. Such a hull covers only part
  /// of the vehicle, and on a large vehicle it can be the only one small enough to save (255
  /// triangles per part), so it replaces a complete stored hull that the full build cannot replace.
  /// Players without the bridge then load the partial hull. This skips the save until the pieces
  /// have settled; if the last save was skipped, the vehicle's release saves the hull built from all
  /// of them.
  /// </summary>
  [HarmonyPatch(typeof(VehiclePiecesController), nameof(VehiclePiecesController.SaveConvexHullColliderZdoData))]
  [HarmonyPrefix]
  private static bool SaveConvexHullColliderZdoData_Prefix(VehiclePiecesController __instance)
  {
    var movement = __instance.MovementController;
    if (movement == null) return true;

    var state = SettleStates.GetOrCreateValue(movement);
    if (state.HasSettled || HavePiecesSettled(__instance, Time.time))
    {
      state.HasSkippedSave = false;
      return true;
    }

    if (!state.HasSkippedSave)
    {
      state.HasSkippedSave = true;
      Plugin.Log.LogInfo($"Vehicle {__instance.Manager?.PersistentZdoId}: not saving hulls built while its pieces are still arriving; the stored hull stays until one is built from all of them.");
    }

    return false;
  }

  [HarmonyPatch(typeof(VehicleMovementController), nameof(VehicleMovementController.GuardedFixedUpdate))]
  [HarmonyPrefix]
  private static bool GuardedFixedUpdate_Prefix(VehicleMovementController __instance)
  {
    var pieces = __instance.PiecesController;

    // Before the first activation pass ValheimRAFT already holds the vehicle kinematic itself.
    if (pieces == null || !pieces.IsInitialPieceActivationComplete) return true;

    var state = SettleStates.GetOrCreateValue(__instance);
    if (state.HasSettled)
    {
      WatchTopSpeed(__instance, state);
      return true;
    }

    var now = Time.time;
    if (state.StartTime < 0f) state.StartTime = now;

    var pieceState = PieceStates.GetOrCreateValue(pieces);
    var havePiecesSettled = HavePiecesSettled(pieces, now);

    // Background hull builds finish later, outside RebuildBounds, so they cannot be matched to the
    // pieces they used; only the default foreground mode waits for the hull.
    var canTrackHull = pieces.selectedHullGenerationMode == BasePiecesController.HullGenerationMode.ConvexHullForeground;
    var hasCurrentHull = !canTrackHull || pieceState.LastHullRevision >= pieceState.PieceRevision;
    var hasTimedOut = now - state.StartTime >= MaxWaitSeconds;

    if (!hasTimedOut && (!havePiecesSettled || !hasCurrentHull))
    {
      // The pieces have settled but the hull predates the last of them: build it once more, and
      // again every few seconds if ValheimRAFT skipped or failed the build.
      if (havePiecesSettled && !hasCurrentHull &&
          (pieceState.RebuildRequestedForRevision != pieceState.PieceRevision ||
           now - pieceState.RebuildRequestedTime >= RebuildRetrySeconds))
      {
        pieceState.RebuildRequestedForRevision = pieceState.PieceRevision;
        pieceState.RebuildRequestedTime = now;
        try
        {
          pieces.ForceRebuildBounds();
        }
        catch (Exception e)
        {
          Plugin.Log.LogWarning($"Vehicle {__instance.Manager?.PersistentZdoId}: could not request a hull rebuild. {e.Message}");
        }
      }

      if (__instance.m_body != null) __instance.m_body.isKinematic = true;
      return false;
    }

    if (hasTimedOut)
    {
      var waitingFor = havePiecesSettled ? "a hull built from all its pieces" : "its pieces";
      Plugin.Log.LogWarning($"Vehicle {__instance.Manager?.PersistentZdoId} was still waiting for {waitingFor} after {MaxWaitSeconds}s. Starting physics anyway.");
    }
    else
    {
      Plugin.Log.LogInfo($"Vehicle {__instance.Manager?.PersistentZdoId}: pieces stopped arriving and the hull was built from all of them after {now - state.StartTime:F1}s, releasing it to ValheimRAFT's physics.");
    }

    state.HasSettled = true;
    state.ReleaseTime = now;

    // The hull built from all the pieces can finish before they have been quiet long enough to save
    // it, and nothing builds it again: save it now, on the game ValheimRAFT would save it on.
    if (!hasTimedOut && canTrackHull && state.HasSkippedSave && pieces.m_zdo != null && pieces.m_zdo.IsOwner())
    {
      pieces.SaveConvexHullColliderZdoData();
    }

    // UpdateVehicleStats only refreshes this every 30s.
    if (__instance.m_body != null) __instance.UpdateCenterOfMass();
    return true;
  }

  private static void WatchTopSpeed(VehicleMovementController movement, SettleState state)
  {
    if (state.HasLoggedTopSpeed || state.ReleaseTime < 0f) return;

    var body = movement.m_body;
    if (body == null) return;

    // ValheimRAFT can still hold the body kinematic after the release (for example until the hull
    // exists): the watch starts when the body is first simulated.
    if (state.PhysicsStartTime < 0f)
    {
      if (body.isKinematic) return;
      state.PhysicsStartTime = Time.time;
    }

    if (!body.isKinematic)
    {
      state.TopSpeed = Mathf.Max(state.TopSpeed, body.linearVelocity.magnitude);
    }

    if (Time.time - state.PhysicsStartTime < SpeedWatchSeconds) return;

    state.HasLoggedTopSpeed = true;
    var message = $"Vehicle {movement.Manager?.PersistentZdoId}: top speed in the first {SpeedWatchSeconds:F0}s of physics was {state.TopSpeed:F1} m/s.";
    if (state.TopSpeed > 3f) Plugin.Log.LogWarning(message);
    else Plugin.Log.LogInfo(message);
  }
}

/// <summary>
/// The centre of mass depends on the hull colliders, but ValheimRAFT only recalculates it on a
/// 30s timer. This recalculates it as soon as a hull rebuild succeeds.
/// </summary>
[HarmonyPatch(typeof(VehiclePiecesController), nameof(VehiclePiecesController.OnConvexHullGenerated))]
internal static class CenterOfMassPatch
{
  private static void Postfix(VehiclePiecesController __instance, bool hasSucceeded)
  {
    if (!hasSucceeded) return;

    var movement = __instance.MovementController;
    if (movement != null && movement.m_body != null)
    {
      movement.UpdateCenterOfMass();
    }
  }
}
