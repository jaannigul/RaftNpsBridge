using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Serialization;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Shared.Constants;

namespace RaftNpsBridge.Patches;

/// <summary>
/// ValheimRAFT stores a vehicle's hull in its ZDO and, in some cases, loads that stored hull instead
/// of building one from the pieces: right after an owner change (VehiclePiecesController.RebuildBounds
/// treats the geometry as unstable for 5 s), and on every game that does not own the vehicle.
/// Before 6.0.4, saving failed when a hull part had more than 255 triangles, and a failed save left the
/// previous stored hull in place. A vehicle that grew past that limit under such a version can still
/// carry a hull from when it was smaller, until its owner's game saves a new one: parts of it lose
/// their collision and sink into the ground, and players standing outside the old hull drop out of the
/// onboard area, which also takes them off the wheel. 6.0.4 simplifies each part to 255 triangles and
/// keeps its outermost points, so its hulls reach as far as the vehicle does.
///
/// When the vehicle loads, VehicleManager copies the stored hull's revision into
/// vehicleConvexHullDataVersionHash, so IsConvexHullInitialized() is true before this game has any
/// hull, and a game that does not own the vehicle yet (normal right after a portal) loads the stored
/// hull instead of building one. Physics then starts on the old hull.
///
/// This makes a game build the hull from the pieces before it accepts any stored one, and after that
/// refuses a stored hull that does not reach as far as the hull built from the pieces (by more than
/// <see cref="ToleranceMetres"/> on any side), keeping the current one. A stored hull that covers the
/// vehicle is applied as before. It also logs how the stored hull compares when the vehicle loads.
/// </summary>
[HarmonyPatch]
internal static class StoredHullPatches
{
  private const float ToleranceMetres = 1f;

  private sealed class HullReference
  {
    public Bounds PieceBuiltBounds;
    public bool HasPieceBuiltBounds;
    public string? LastLoggedComparison;
  }

  // Weak keys: entries go away with the destroyed controllers.
  private static readonly ConditionalWeakTable<VehiclePiecesController, HullReference> References = new();

  // True while ValheimRAFT applies a stored hull. It calls OnConvexHullGenerated from inside
  // RebuildBoundsFromData, and that hull must not become the piece-built reference.
  private static bool _isApplyingStoredHull;

  [HarmonyPatch(typeof(BasePiecesController), nameof(BasePiecesController.RebuildBoundsFromData))]
  [HarmonyPrefix]
  private static bool RebuildBoundsFromData_Prefix(BasePiecesController __instance, List<ConvexHullDataSerializer.ColliderData> hulls)
  {
    _isApplyingStoredHull = true;

    if (__instance is not VehiclePiecesController pieces) return true;
    if (!References.TryGetValue(pieces, out var reference) || !reference.HasPieceBuiltBounds)
    {
      // Nothing to check it against yet; RebuildBounds builds the hull from the pieces instead
      // (see IsConvexHullInitialized_Postfix).
      Plugin.Log.LogInfo($"Vehicle {pieces.PersistentZdoId}: not applying the stored hull before this game has built one from the pieces.");
      _isApplyingStoredHull = false;
      return false;
    }

    if (!TryGetBounds(hulls, out var stored)) return true;

    var shortfall = Shortfall(reference.PieceBuiltBounds, stored);
    if (shortfall <= ToleranceMetres)
    {
      Plugin.Log.LogInfo($"Vehicle {pieces.PersistentZdoId}: applying the stored hull ({Describe(stored)}); it covers the hull built from the pieces ({Describe(reference.PieceBuiltBounds)}).");
      return true;
    }

    Plugin.Log.LogWarning($"Vehicle {pieces.PersistentZdoId}: refused an out-of-date stored hull. It falls short of the vehicle by {shortfall:F1} m (stored {Describe(stored)}, built from the pieces {Describe(reference.PieceBuiltBounds)}). Keeping the current hull.");
    _isApplyingStoredHull = false;
    return false;
  }

  /// <summary>
  /// Only VehiclePiecesController.RebuildBounds asks this, to choose between loading the stored hull
  /// and building one. Until this game has built a hull from the pieces, answer "not initialised" so
  /// it builds one, as it does for a vehicle that never had a hull stored.
  /// </summary>
  [HarmonyPatch(typeof(VehicleManager), nameof(VehicleManager.IsConvexHullInitialized))]
  [HarmonyPostfix]
  private static void IsConvexHullInitialized_Postfix(VehicleManager __instance, ref bool __result)
  {
    if (!__result) return;

    var pieces = __instance.PiecesController;
    if (pieces == null) return;
    if (References.TryGetValue(pieces, out var reference) && reference.HasPieceBuiltBounds) return;

    __result = false;
  }

  [HarmonyPatch(typeof(BasePiecesController), nameof(BasePiecesController.RebuildBoundsFromData))]
  [HarmonyFinalizer]
  private static void RebuildBoundsFromData_Finalizer()
  {
    _isApplyingStoredHull = false;
  }

  /// <summary>Records the hull ValheimRAFT built from the pieces, and compares the stored one with it.</summary>
  [HarmonyPatch(typeof(VehiclePiecesController), nameof(VehiclePiecesController.OnConvexHullGenerated))]
  [HarmonyPostfix]
  private static void OnConvexHullGenerated_Postfix(VehiclePiecesController __instance, bool hasSucceeded)
  {
    if (!hasSucceeded || _isApplyingStoredHull) return;
    if (!TryGetBounds(__instance, out var pieceBuilt)) return;

    var reference = References.GetOrCreateValue(__instance);
    reference.PieceBuiltBounds = pieceBuilt;
    reference.HasPieceBuiltBounds = true;

    LogStoredHullComparison(__instance, reference);
  }

  private static void LogStoredHullComparison(VehiclePiecesController pieces, HullReference reference)
  {
    string comparison;
    var isOutOfDate = false;
    var payload = pieces.GetHullData();
    if (payload == null || payload.Length == 0)
    {
      comparison = "no hull is stored with the vehicle";
    }
    else
    {
      List<ConvexHullDataSerializer.ColliderData> stored;
      try
      {
        stored = ConvexHullDataSerializer.Deserialize(payload);
      }
      catch (Exception e)
      {
        comparison = $"the stored hull cannot be read ({e.Message})";
        LogOnChange(pieces, reference, comparison, isOutOfDate);
        return;
      }

      if (!TryGetBounds(stored, out var storedBounds))
      {
        comparison = "the stored hull has no solid parts";
      }
      else
      {
        var shortfall = Shortfall(reference.PieceBuiltBounds, storedBounds);
        var revision = pieces.m_zdo?.GetInt(VehicleZdoVars.VehicleConvexHullDataVersionHash, 0) ?? 0;
        isOutOfDate = shortfall > ToleranceMetres;
        comparison = isOutOfDate
          ? $"the stored hull (revision {revision}, {Describe(storedBounds)}) is out of date: it falls short of the vehicle by {shortfall:F1} m"
          : $"the stored hull (revision {revision}, {Describe(storedBounds)}) covers the vehicle";
      }
    }

    LogOnChange(pieces, reference, comparison, isOutOfDate);
  }

  // Building triggers a hull rebuild per change: only log when the verdict changes.
  private static void LogOnChange(VehiclePiecesController pieces, HullReference reference, string comparison, bool isWarning)
  {
    if (comparison == reference.LastLoggedComparison) return;
    reference.LastLoggedComparison = comparison;

    var message = $"Vehicle {pieces.PersistentZdoId}: hull built from the pieces ({Describe(reference.PieceBuiltBounds)}, {CountTriangles(pieces)} triangles); {comparison}.";
    if (isWarning) Plugin.Log.LogWarning(message);
    else Plugin.Log.LogInfo(message);
  }

  /// <summary>
  /// How far the stored bounds fail to reach the reference on its worst side, in metres.
  /// Stored hulls that are larger are not penalised.
  /// </summary>
  private static float Shortfall(Bounds reference, Bounds stored)
  {
    var lowGap = stored.min - reference.min;
    var highGap = reference.max - stored.max;
    return Mathf.Max(0f,
      Mathf.Max(lowGap.x, Mathf.Max(lowGap.y, lowGap.z)),
      Mathf.Max(highGap.x, Mathf.Max(highGap.y, highGap.z)));
  }

  /// <summary>Stored vertices are already in the space of the pieces controller.</summary>
  private static bool TryGetBounds(List<ConvexHullDataSerializer.ColliderData>? hulls, out Bounds bounds)
  {
    bounds = default;
    var hasPoint = false;
    if (hulls == null) return false;

    foreach (var hull in hulls)
    {
      if (hull == null || hull.IsTrigger || hull.Vertices == null) continue;
      foreach (var vertex in hull.Vertices)
      {
        Encapsulate(ref bounds, ref hasPoint, vertex);
      }
    }

    return hasPoint;
  }

  /// <summary>Same space as ValheimRAFT's serializer: collider mesh to world to the pieces controller.</summary>
  private static bool TryGetBounds(VehiclePiecesController pieces, out Bounds bounds)
  {
    bounds = default;
    var hasPoint = false;
    var colliders = pieces.convexHullComponent != null ? pieces.convexHullComponent.convexHullMeshColliders : null;
    if (colliders == null) return false;

    var root = pieces.transform;
    foreach (var collider in colliders)
    {
      if (collider == null || collider.isTrigger || collider.sharedMesh == null) continue;
      var colliderTransform = collider.transform;
      foreach (var vertex in collider.sharedMesh.vertices)
      {
        Encapsulate(ref bounds, ref hasPoint, root.InverseTransformPoint(colliderTransform.TransformPoint(vertex)));
      }
    }

    return hasPoint;
  }

  private static void Encapsulate(ref Bounds bounds, ref bool hasPoint, Vector3 point)
  {
    if (!hasPoint)
    {
      bounds = new Bounds(point, Vector3.zero);
      hasPoint = true;
      return;
    }

    bounds.Encapsulate(point);
  }

  private static int CountTriangles(VehiclePiecesController pieces)
  {
    var count = 0;
    var colliders = pieces.convexHullComponent != null ? pieces.convexHullComponent.convexHullMeshColliders : null;
    if (colliders == null) return 0;
    foreach (var collider in colliders)
    {
      if (collider == null || collider.isTrigger || collider.sharedMesh == null) continue;
      count += collider.sharedMesh.triangles.Length / 3;
    }

    return count;
  }

  private static string Describe(Bounds bounds)
  {
    var size = bounds.size;
    return $"{size.x:F1} x {size.y:F1} x {size.z:F1} m centred at ({bounds.center.x:F1}, {bounds.center.y:F1}, {bounds.center.z:F1})";
  }
}
