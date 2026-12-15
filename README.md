# RaftNpsBridge

Fixes for **ValheimRAFT 5.1.4** boats, especially large ones on dedicated servers, and a bridge that stops
**NetworkPerformanceSystem** from taking boats away from the player at the wheel. It patches both mods at runtime
and does not replace either.

Not affiliated with [ValheimRAFT](https://github.com/zolantris/ValheimMods) by zolantris or NetworkPerformanceSystem
by MidnightMods. Source and issues: https://github.com/jaannigul/RaftNpsBridge

## What it fixes

- Boats shaking for many seconds, jumping vertically or shooting off after you log in or arrive by portal.
- Boats sinking into the ground and the player at the wheel being thrown off when they start steering.
- Arriving through a portal built on a boat before the boat has loaded, and landing on the ground or seabed under it.
- A portal built on a boat showing "Not connected": you could teleport to it but not back.
- A portal built on a boat multiplying with every server restart into a stack of portals in one spot, linked to each
  other, so it teleported you back onto the boat.
- A portal built on a boat staying behind in mid-air when another player sails the boat away, and teleports to it
  leaving you stuck in the portal animation until you relogged.
- A boat stopping and dropping its anchor while you sail it, when another player comes near.
- The boat being handed to the wrong player when someone takes the wheel.
- An error on dedicated servers whenever someone takes the wheel (ValheimRAFT issue #363).
- An error when chests near a cannon load, which can leave the chest showing only part of its items.
- NetworkPerformanceSystem moving the boat to whichever nearby player has the lowest ping while someone is steering.
- FarLands drawing a boat in the distance as a heap of misplaced, stretched pieces, and leaving copies where the boat
  had been.

The first two come from the hull ValheimRAFT stores with each boat. A hull part with more than 255 triangles cannot
be saved, and a failed save keeps the previous one, so a boat that has grown keeps an old, smaller hull and loads it
after portals and when someone takes the wheel.

## Requirements

- ValheimRAFT **5.1.4** (5.1.3 works too). Other versions may have changed the patched code: the log then says which fix is not applied.
- BepInExPack Valheim.
- NetworkPerformanceSystem is optional. The bridge only patches it where it is installed.
- FarLands is optional. The bridge only patches it where it is installed.

## Install

Install it for **every player and on the server**. Any player's game can end up running a boat's physics, and the
portal pairing and NetworkPerformanceSystem fixes run on the server.

**With Thunderstore Mod Manager or r2modman:** Settings → *Import local mod* → choose the zip.
If you copied an earlier version into `BepInEx/plugins/RaftNpsBridge` by hand, delete that folder first so it is not
loaded twice.

**By hand:** unpack the zip into `BepInEx/plugins/RaftNpsBridge/`.

Then start the game and look in `BepInEx/LogOutput.log` for `Loading [RaftNpsBridge …]` followed by one
`applied.` line per fix. A `NOT applied` line means that fix's target changed in ValheimRAFT or
NetworkPerformanceSystem; the other fixes still work.

To uninstall, remove it in the mod manager or delete the `RaftNpsBridge` folder.

## Settings

The config file is `BepInEx/config/local.RaftNpsBridge.cfg`, created on first start. Every fix can be turned off on
its own and defaults to on. Each machine reads its own copy; the server does not push it to players.

| Setting | What it does |
|---|---|
| `VehicleOwnerUsesConnectionId` | Taking the wheel gives the vehicle, its pieces and its ram to the player's connection id. ValheimRAFT 5.1.4 uses the character id, which no connection matches, so the server hands the vehicle to whichever nearby player it checks first. |
| `ServerSafeControlResponse` | On a dedicated server, runs the wheel handoff without the message code that throws there (ValheimRAFT issue #363). |
| `WaitForPiecesAfterLoad` | Keeps a freshly loaded vehicle frozen until its pieces stop arriving (2 s quiet) and its hull has been built from all of them, at most 30 s, then recalculates its centre of mass. While it waits, the hull is built from the pieces instead of loading the one stored with the vehicle, and hulls built while pieces are still arriving are not saved over the stored one. |
| `CenterOfMassAfterHullRebuild` | Recalculates the centre of mass after every hull rebuild instead of only every 30 s. |
| `IgnoreChestCallbacksToRemovedAmmoTracker` | Skips chest callbacks that reach a removed ammo tracker. Without this they throw while the chest loads. |
| `RefuseOutdatedStoredHull` | Builds a loading vehicle's hull from its pieces instead of loading the stored one, and afterwards refuses a stored hull that falls more than 1 m short of the hull built from the pieces, keeping the current one. |
| `WaitForVehicleOnPortalArrival` | When you teleport to a portal built on a vehicle, you stay in the loading screen until the vehicle has finished loading (at most 60 s), then arrive at the portal's current position and rotation. If the vehicle is not where your game has the portal (10 s after that area has loaded it is not loading there), you go back to where you entered, as with a blocked portal. Works with QuickTeleport. |
| `KeepShipPortalLinks` | Only the game that owns a portal built on a vehicle writes its rotation. ValheimRAFT 5.1.4 writes it on every player's game every frame, which makes each player's copy look newer than the server's, so the link the server sets never arrives and the portal stays "Not connected". |
| `ListMovedPortalsOnce` | When a portal moves into another area of the map, takes it out of the server's portal list for the area it left. Valheim only adds it to the new area's list, and the world save writes a portal once for every list it is in, so after a server restart a portal on a sailing vehicle came back as several portals in one spot, linked to each other. On the server it also tells players' games when a portal has left their area, as Valheim does for every other object, so they drop it instead of keeping it in mid-air where the vehicle was. Needs the bridge on the server. Copies that already exist stay: remove them with the hammer once the server runs this and has been restarted. |
| `PortalsMoveWithTheirVehicle` | The game that owns a vehicle also takes ownership of the portals built on it. A portal moves for everyone only on the game that owns it, and Valheim gives a portal to whichever player is near the portal, not to the one sailing the vehicle, so a portal could stay behind where another player last saw the vehicle. A portal already left behind comes back to its vehicle. |
| `OwnerDecidesAutoAnchor` | Only the game that owns a vehicle anchors it automatically when it finds nobody aboard, and not while a player holds the wheel. That game also ignores anchor requests from other players' games unless they come from the player at the wheel. ValheimRAFT runs the "nobody aboard" check on every game that has the vehicle loaded, and a nearby player's game that has just loaded a sailing vehicle has not counted anyone aboard yet, so it anchored the vehicle under the player steering it. |
| `LeaveRaftVehiclesToTheGame` (FarLands section) | Keeps the pieces of ValheimRAFT vehicles out of FarLands' far buildings, so the game always draws them. FarLands places far pieces where their saved data says, and ValheimRAFT saves every piece of a vehicle at the vehicle's centre with the rotation it was built with. Copies FarLands already cached stay until you come near that place again or delete its `BepInEx/cache/FarLands/*.buildings.farlands` file with the game closed. |
| `LeaveRaftVehiclesAlone` (NetworkPerformanceSystem section) | Makes NetworkPerformanceSystem treat ValheimRAFT vehicles and their pieces as player-controlled, so it leaves their ownership to ValheimRAFT. It only recognises vanilla ships otherwise. |

## What it logs

- When a vehicle loads, how its stored hull compares with the hull built from its pieces (a warning when the stored
  one is out of date).
- When it refuses or applies a stored hull, and once per load when it skips saving hulls built while pieces are
  still arriving.
- When a loaded vehicle is released to physics, and its top speed in its first 5 s of physics (a warning above
  3 m/s).
- When you teleport to a portal on a vehicle: when the wait starts, when the vehicle has loaded, or a warning when
  the vehicle was not there and you were sent back, or when it gave up after 60 s.
- Once per portal, when your game took over a portal of a vehicle it owns, and how far from the vehicle it was.
- When a portal on a vehicle is linked or unlinked on your game, with its name and who owns it.
- Once per vehicle, when your game found nobody aboard but did not anchor it, and when it ignored an anchor request
  from another player's game.

## Known limits

- Players without the bridge still load an out-of-date stored hull. The bridge refuses it but cannot remove it.
- A player without the bridge standing near a boat portal still overwrites its link on the server, so the portal can
  stay unlinked for everyone until that player leaves.
- ValheimRAFT attaches loose items that touch a boat (so things on deck ride along). A boat resting on the shore can
  pick up branches and stones lying there; pick them up to remove them.

## Building from source

Needs the .NET SDK and these DLLs, which are not in the repository:

- `..\ValheimMods\libs`: Valheim's `valheim_Data\Managed` DLLs, plus `BepInEx.dll`, `0Harmony.dll` and `Jotunn.dll`.
- `deps\ValheimRAFT-5.1.3`: `ValheimVehicles.dll`, `Zolantris.Shared.dll`, `ZdoWatcher.dll`, `DynamicLocations.dll`
  from the ValheimRAFT 5.1.3 release.

```
dotnet build -c Release
```

This builds `bin/Release/RaftNpsBridge.dll` and the Thunderstore package `dist/RaftNpsBridge-<version>.zip`.
The version comes from `<Version>` in `RaftNpsBridge.csproj`; update `CHANGELOG.md` with it.
NetworkPerformanceSystem is not referenced at build time: its method is looked up by name when the game starts.

## License

GPL-3.0, like ValheimRAFT and NetworkPerformanceSystem, which it patches. See `LICENSE`.
