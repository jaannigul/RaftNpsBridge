using System;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using RaftNpsBridge.Patches;

namespace RaftNpsBridge;

[BepInPlugin(Guid, Name, Version)]
[BepInDependency(RaftGuid, RaftMinimumVersion)]
[BepInDependency(NpsGuid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(FarLandsGuid, BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BaseUnityPlugin
{
  public const string Guid = "local.RaftNpsBridge";
  public const string Name = "RaftNpsBridge";
  // Set by <Version> in RaftNpsBridge.csproj.
  public const string Version = BuildInfo.Version;

  public const string RaftGuid = "zolantris.ValheimRAFT";
  // 6.0.4 has its own version of the fixes 0.4.0 dropped. BepInEx does not load the bridge on an older one.
  public const string RaftMinimumVersion = "6.0.4";
  public const string NpsGuid = "MidnightsFX.NetworkPerformanceSystem";
  public const string FarLandsGuid = "ru.ivest.farlands";

  internal static ManualLogSource Log = null!;

  private void Awake()
  {
    Log = Logger;

    var waitForPieces = Config.Bind("ValheimRAFT fixes", "WaitForPiecesAfterLoad", true,
      "Keep a freshly loaded vehicle frozen until its pieces stop arriving (2s quiet) and its hull has been built from all of them (at most 30s), then recalculate its centre of mass. While it waits, the hull is built from the pieces instead of loading the one stored with the vehicle, and hulls built while pieces are still arriving are not saved over the stored one.");
    var centerOfMass = Config.Bind("ValheimRAFT fixes", "CenterOfMassAfterHullRebuild", true,
      "Recalculate the centre of mass whenever the vehicle hull is rebuilt, instead of only on ValheimRAFT's 30s timer.");
    var refuseOutdatedHull = Config.Bind("ValheimRAFT fixes", "RefuseOutdatedStoredHull", true,
      "Build a loading vehicle's hull from its pieces instead of loading the hull stored with it, and afterwards refuse a stored hull that falls more than 1 m short of the hull built from the pieces. Before 6.0.4 ValheimRAFT could not save hulls with more than 255 triangles per part, so a vehicle that grew past that can still carry an old, smaller hull and load it after a portal or when someone takes the wheel: it jumps vertically, parts of it sink into the ground and the player at the wheel is thrown off. Also logs how the stored hull compares when the vehicle loads.");
    var waitForVehicleOnPortal = Config.Bind("ValheimRAFT fixes", "WaitForVehicleOnPortalArrival", true,
      "When you teleport to a portal built on a vehicle, stay in the loading screen until that vehicle has finished loading (at most 60s), and arrive facing the way its portal faces now. ValheimRAFT holds you at the portal for at most 10s and only until the first pieces are active, so on a large vehicle the deck can still be missing. If the vehicle is not where your game has it (10s after that area has loaded it is not there), you go back to where you entered, as with a blocked portal.");
    var safeVehicleMove = Config.Bind("ValheimRAFT fixes", "SafeVehicleMove", true,
      "Make ValheimRAFT's 'vehicle move' command safe for the player who uses it. ValheimRAFT waits up to 20s and then moves you and the vehicle in separate steps, and on a long move the game could destroy your character between them: no respawn, and errors until a restart. With this the vehicle moves at once and you follow through the normal teleport loading screen to the same place on deck, standing, not holding the wheel. The vehicle stays frozen until you have arrived. It is not moved while another player is aboard.");
    var listMovedPortalsOnce = Config.Bind("ValheimRAFT fixes", "ListMovedPortalsOnce", true,
      "When a portal moves into another area of the map, take it out of the server's portal list for the area it left. Valheim only adds it to the new area's list, and the world save writes a portal once for every list it is in, so after a server restart a portal on a sailing vehicle can come back as several portals in one spot, linked to each other and teleporting you back onto the vehicle. ValheimRAFT cleans the lists up at most every 30s; this keeps them right in between. On the server this also tells players' games when a portal has left their area, as Valheim does for every other object, so they drop it instead of keeping it in mid-air where the vehicle was. Portals are listed and saved on the server, so this needs the bridge there.");
    var ownerDecidesAutoAnchor = Config.Bind("ValheimRAFT fixes", "OwnerDecidesAutoAnchor", true,
      "Only the game that owns a vehicle anchors it automatically when it finds nobody aboard, and not while a player holds the wheel. That game also ignores anchor requests from other players' games unless they come from the player at the wheel. ValheimRAFT runs its 'nobody aboard' check on every game that has the vehicle loaded, and a nearby player's game that has just loaded a sailing vehicle has not counted anyone aboard yet, so the vehicle stopped and anchored under the player steering it. Protects a vehicle when the game that owns it (normally the player who last steered it) has the bridge.");
    var vehiclesLeaveUploadRoom = Config.Bind("ValheimRAFT fixes", "VehiclesLeaveUploadRoom", true,
      "Keep loaded vehicles from filling your upload, so that what you build is saved. ValheimRAFT changes a loaded vehicle nearly every frame, each change is sent whole with the vehicle's hull in it, and the game sends vehicles before anything you build or change. With a few vehicles nearby, new pieces and chest contents could never reach the server and were gone after you logged out. With this new pieces go out before vehicles, other changes get their turn, and a vehicle that nobody steers and that hardly moves is sent at most 5 times a second. Works for the player who has the bridge.");
    var farLandsSkipVehicles = Config.Bind("FarLands", "LeaveRaftVehiclesToTheGame", true,
      "Keep the pieces of ValheimRAFT vehicles out of FarLands' far buildings, so the game always draws them. FarLands places far pieces where their saved data says, and ValheimRAFT saves every piece of a vehicle at the vehicle's centre with the rotation it was built with, so FarLands drew a ship as a heap of misplaced, stretched pieces, hid the real ones, and kept copies where the ship had been. Only has an effect where FarLands is installed.");
    var npsLeaveVehiclesAlone = Config.Bind("NetworkPerformanceSystem", "LeaveRaftVehiclesAlone", true,
      "Stop NetworkPerformanceSystem moving the ownership of ValheimRAFT vehicles and their pieces. ValheimRAFT hands them to the player at the wheel itself. Only has an effect where NetworkPerformanceSystem is installed (it arbitrates on the server).");

    var harmony = new Harmony(Guid);
    LoadSettlePatches.IsActive = Apply(harmony, typeof(LoadSettlePatches), waitForPieces.Value);
    Apply(harmony, typeof(CenterOfMassPatch), centerOfMass.Value);
    Apply(harmony, typeof(StoredHullPatches), refuseOutdatedHull.Value);
    Apply(harmony, typeof(ShipPortalPatches), waitForVehicleOnPortal.Value);
    Apply(harmony, typeof(VehicleMovePatches), safeVehicleMove.Value);
    Apply(harmony, typeof(PortalListPatch), listMovedPortalsOnce.Value);
    Apply(harmony, typeof(AutoAnchorCheckPatch), ownerDecidesAutoAnchor.Value);
    Apply(harmony, typeof(AutoAnchorPatches), ownerDecidesAutoAnchor.Value);
    Apply(harmony, typeof(VehicleUploadPatches), vehiclesLeaveUploadRoom.Value);

    if (!Chainloader.PluginInfos.ContainsKey(FarLandsGuid))
    {
      Log.LogInfo("FarLands not installed: its vehicle patch is not needed here.");
    }
    else if (!farLandsSkipVehicles.Value)
    {
      Log.LogInfo("FarLandsVehiclePiecesPatch: disabled in config.");
    }
    else
    {
      FarLandsVehiclePiecesPatch.Apply(harmony);
    }

    if (!Chainloader.PluginInfos.ContainsKey(NpsGuid))
    {
      Log.LogInfo("NetworkPerformanceSystem not installed: its ownership patch is not needed here.");
    }
    else if (!npsLeaveVehiclesAlone.Value)
    {
      Log.LogInfo("NpsOwnershipPatch: disabled in config.");
    }
    else
    {
      NpsOwnershipPatch.Apply(harmony);
    }
  }

  /// <summary>
  /// Applies one patch class on its own, so a target that ValheimRAFT renamed in an update
  /// disables only that fix and says so in the log.
  /// </summary>
  private static bool Apply(Harmony harmony, Type patchClass, bool enabled)
  {
    if (!enabled)
    {
      Log.LogInfo($"{patchClass.Name}: disabled in config.");
      return false;
    }

    try
    {
      harmony.CreateClassProcessor(patchClass).Patch();
      Log.LogInfo($"{patchClass.Name}: applied.");
      return true;
    }
    catch (Exception e)
    {
      Log.LogError($"{patchClass.Name}: NOT applied, the ValheimRAFT method it patches may have changed. {e.Message}");
      return false;
    }
  }
}
