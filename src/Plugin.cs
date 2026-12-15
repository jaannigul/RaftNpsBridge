using System;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using RaftNpsBridge.Patches;

namespace RaftNpsBridge;

[BepInPlugin(Guid, Name, Version)]
[BepInDependency(RaftGuid)]
[BepInDependency(NpsGuid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(FarLandsGuid, BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BaseUnityPlugin
{
  public const string Guid = "local.RaftNpsBridge";
  public const string Name = "RaftNpsBridge";
  // Set by <Version> in RaftNpsBridge.csproj.
  public const string Version = BuildInfo.Version;

  public const string RaftGuid = "zolantris.ValheimRAFT";
  public const string NpsGuid = "MidnightsFX.NetworkPerformanceSystem";
  public const string FarLandsGuid = "ru.ivest.farlands";

  internal static ManualLogSource Log = null!;

  private void Awake()
  {
    Log = Logger;

    var vehicleOwner = Config.Bind("ValheimRAFT fixes", "VehicleOwnerUsesConnectionId", true,
      "When a player takes the wheel, give the vehicle, its pieces and its ram to that player's connection id. ValheimRAFT 5.1.3 uses the character id, which no connection matches, so the server hands the vehicle to whichever nearby player it checks first.");
    var serverControlResponse = Config.Bind("ValheimRAFT fixes", "ServerSafeControlResponse", true,
      "On a dedicated server, run the wheel handoff without the player message that throws a NullReferenceException there (ValheimRAFT issue 363).");
    var waitForPieces = Config.Bind("ValheimRAFT fixes", "WaitForPiecesAfterLoad", true,
      "Keep a freshly loaded vehicle frozen until its pieces stop arriving (2s quiet) and its hull has been built from all of them (at most 30s), then recalculate its centre of mass. While it waits, the hull is built from the pieces instead of loading the one stored with the vehicle, and hulls built while pieces are still arriving are not saved over the stored one.");
    var centerOfMass = Config.Bind("ValheimRAFT fixes", "CenterOfMassAfterHullRebuild", true,
      "Recalculate the centre of mass whenever the vehicle hull is rebuilt, instead of only on ValheimRAFT's 30s timer.");
    var ammoGuard = Config.Bind("ValheimRAFT fixes", "IgnoreChestCallbacksToRemovedAmmoTracker", true,
      "Skip chest change callbacks that reach an ammo tracker which no longer exists. Without this the callback throws inside the chest's inventory load.");
    var refuseOutdatedHull = Config.Bind("ValheimRAFT fixes", "RefuseOutdatedStoredHull", true,
      "Build a loading vehicle's hull from its pieces instead of loading the hull stored with it, and afterwards refuse a stored hull that falls more than 1 m short of the hull built from the pieces. ValheimRAFT cannot save hulls with more than 255 triangles per part, so a vehicle that grew past that keeps an old, smaller hull and loads it when it loads after a portal and when someone takes the wheel: it jumps vertically, parts of it sink into the ground and the player at the wheel is thrown off. Also logs how the stored hull compares when the vehicle loads.");
    var waitForVehicleOnPortal = Config.Bind("ValheimRAFT fixes", "WaitForVehicleOnPortalArrival", true,
      "When you teleport to a portal built on a vehicle, stay in the loading screen until that vehicle has finished loading (at most 60s), and arrive at the portal's current position and rotation. Without this Valheim can end the teleport before the deck exists and puts you on the ground or seabed under it. If the vehicle is not where your game has the portal (10s after that area has loaded it is not loading there), you go back to where you entered, as with a blocked portal.");
    var keepShipPortalLinks = Config.Bind("ValheimRAFT fixes", "KeepShipPortalLinks", true,
      "Only the game that owns a portal built on a vehicle writes that portal's rotation. ValheimRAFT 5.1.3 writes it on every player's game every frame, which makes each player's copy look newer than the server's, so the link the server sets never arrives: the portal on the vehicle stays 'Not connected' and you can teleport to it but not back. Also logs when a vehicle portal's link changes.");
    var listMovedPortalsOnce = Config.Bind("ValheimRAFT fixes", "ListMovedPortalsOnce", true,
      "When a portal moves into another area of the map, take it out of the server's portal list for the area it left. Valheim only adds it to the new area's list, and the world save writes a portal once for every list it is in, so after a server restart a portal on a sailing vehicle came back as several portals in one spot, linked to each other and teleporting you back onto the vehicle. On the server this also tells players' games when a portal has left their area, as Valheim does for every other object, so they drop it instead of keeping it in mid-air where the vehicle was. Portals are listed and saved on the server, so this needs the bridge there.");
    var portalsMoveWithVehicle = Config.Bind("ValheimRAFT fixes", "PortalsMoveWithTheirVehicle", true,
      "The game that owns a vehicle also takes ownership of the portals built on it. A portal moves for everyone only on the game that owns it, and Valheim gives a portal to whichever player is near the portal, not to the one sailing the vehicle, so a portal could stay behind in mid-air where another player last saw the vehicle, with teleports to it going there. A portal already left behind comes back to its vehicle. Works when the game that owns the vehicle (normally the player who last steered it) has the bridge.");
    var ownerDecidesAutoAnchor = Config.Bind("ValheimRAFT fixes", "OwnerDecidesAutoAnchor", true,
      "Only the game that owns a vehicle anchors it automatically when it finds nobody aboard, and not while a player holds the wheel. That game also ignores anchor requests from other players' games unless they come from the player at the wheel. ValheimRAFT runs its 'nobody aboard' check on every game that has the vehicle loaded, and a nearby player's game that has just loaded a sailing vehicle has not counted anyone aboard yet, so the vehicle stopped and anchored under the player steering it. Protects a vehicle when the game that owns it (normally the player who last steered it) has the bridge.");
    var farLandsSkipVehicles = Config.Bind("FarLands", "LeaveRaftVehiclesToTheGame", true,
      "Keep the pieces of ValheimRAFT vehicles out of FarLands' far buildings, so the game always draws them. FarLands places far pieces where their saved data says, and ValheimRAFT saves every piece of a vehicle at the vehicle's centre with the rotation it was built with, so FarLands drew a ship as a heap of misplaced, stretched pieces, hid the real ones, and kept copies where the ship had been. Only has an effect where FarLands is installed.");
    var npsLeaveVehiclesAlone = Config.Bind("NetworkPerformanceSystem", "LeaveRaftVehiclesAlone", true,
      "Stop NetworkPerformanceSystem moving the ownership of ValheimRAFT vehicles and their pieces. ValheimRAFT hands them to the player at the wheel itself. Only has an effect where NetworkPerformanceSystem is installed (it arbitrates on the server).");

    var harmony = new Harmony(Guid);
    Apply(harmony, typeof(VehicleOwnerPatches), vehicleOwner.Value);
    Apply(harmony, typeof(ServerControlResponsePatch), serverControlResponse.Value);
    LoadSettlePatches.IsActive = Apply(harmony, typeof(LoadSettlePatches), waitForPieces.Value);
    Apply(harmony, typeof(CenterOfMassPatch), centerOfMass.Value);
    Apply(harmony, typeof(AmmoControllerPatch), ammoGuard.Value);
    Apply(harmony, typeof(StoredHullPatches), refuseOutdatedHull.Value);
    Apply(harmony, typeof(ShipPortalPatches), waitForVehicleOnPortal.Value);
    Apply(harmony, typeof(ShipPortalLinkPatch), keepShipPortalLinks.Value);
    Apply(harmony, typeof(PortalListPatch), listMovedPortalsOnce.Value);
    Apply(harmony, typeof(VehiclePortalOwnerPatch), portalsMoveWithVehicle.Value);
    Apply(harmony, typeof(AutoAnchorCheckPatch), ownerDecidesAutoAnchor.Value);
    Apply(harmony, typeof(AutoAnchorPatches), ownerDecidesAutoAnchor.Value);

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
