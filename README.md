# RaftNpsBridge

Fixes for **ValheimRAFT 6.0.4** boats, especially large ones on dedicated servers, and a bridge that stops
**NetworkPerformanceSystem** from taking boats away from the player at the wheel. It patches both mods at runtime
and does not replace either.

Not affiliated with [ValheimRAFT](https://github.com/zolantris/ValheimMods) by zolantris or NetworkPerformanceSystem
by MidnightMods. Source and issues: https://github.com/jaannigul/RaftNpsBridge

## What it fixes

- New building pieces, on a boat or on land near one, disappearing after you log out, and changes to chests and other
  things not being saved, because the boats nearby fill your upload.
- Boats shaking for many seconds, jumping vertically or shooting off after you log in or arrive by portal.
- Boats sinking into the ground and the player at the wheel being thrown off when they start steering.
- Arriving through a portal built on a boat before the boat has loaded, and landing on the ground or seabed under it.
- A teleport to a boat that is not where your game has it, which could leave you in the air or the sea: you go back to
  where you entered instead.
- ValheimRAFT's `vehicle move` command destroying your character on a long move, so that you had to restart the game.
- A portal built on a boat coming back from a server restart as two portals in one spot, linked to each other, so it
  teleported you back onto the boat.
- A boat stopping and dropping its anchor while you sail it, when another player comes near.
- NetworkPerformanceSystem moving the boat to whichever nearby player has the lowest ping while someone is steering.
- FarLands drawing a boat in the distance as a heap of misplaced, stretched pieces, and leaving copies where the boat
  had been.

The shaking and the sinking come from the hull a boat uses while it loads: one built from only part of its pieces, or
an old one stored with the boat. Before 6.0.4 ValheimRAFT could not save a hull part with more than 255 triangles and
kept the previous one, so a boat that grew under an older version can still carry an old, smaller hull.

ValheimRAFT 6.0.4 fixes several things itself that earlier versions of this mod fixed: boats handed to the wrong
player at the wheel, the dedicated server error when someone takes it (issue #363), the chest error near cannons, boat
portals showing "Not connected", and boat portals staying behind in mid-air. The bridge no longer touches those.

## Requirements

- ValheimRAFT **6.0.4** or newer. On an older one BepInEx does not load the bridge: use RaftNpsBridge 0.3.3 with
  ValheimRAFT 5.1.3 and 5.1.4. A newer one may have changed the patched code: the log then says which fix is not applied.
- BepInExPack Valheim.
- NetworkPerformanceSystem is optional. The bridge only patches it where it is installed.
- FarLands is optional. The bridge only patches it where it is installed.

## Install

Install it for **every player and on the server**. Any player's game can end up running a boat's physics, and the
portal list and NetworkPerformanceSystem fixes run on the server.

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
| `WaitForPiecesAfterLoad` | Keeps a freshly loaded vehicle frozen until its pieces stop arriving (2 s quiet) and its hull has been built from all of them, at most 30 s, then recalculates its centre of mass. While it waits, the hull is built from the pieces instead of loading the one stored with the vehicle, and hulls built while pieces are still arriving are not saved over the stored one. |
| `CenterOfMassAfterHullRebuild` | Recalculates the centre of mass after every hull rebuild instead of only every 30 s. |
| `RefuseOutdatedStoredHull` | Builds a loading vehicle's hull from its pieces instead of loading the stored one, and afterwards refuses a stored hull that falls more than 1 m short of the hull built from the pieces, keeping the current one. |
| `WaitForVehicleOnPortalArrival` | When you teleport to a portal built on a vehicle, you stay in the loading screen until the vehicle has finished loading (at most 60 s), then arrive facing the way its portal faces now. ValheimRAFT holds you at the portal for at most 10 s and only until the first pieces are active, so on a large vehicle the deck can still be missing. If the vehicle is not where your game has it (10 s after that area has loaded it is not there), you go back to where you entered, as with a blocked portal. Works with QuickTeleport. |
| `SafeVehicleMove` | Makes ValheimRAFT's `vehicle move <east> <up> <north>` command safe for the player who uses it. The vehicle moves at once and you follow through the normal teleport loading screen to the same place on deck, standing, not holding the wheel. The vehicle stays frozen until you have arrived. It is not moved while another player is aboard or while it is still loading; a message says so. ValheimRAFT waits up to 20 s and then moves you and the vehicle in separate steps, and on a long move the game could destroy your character between them. |
| `ListMovedPortalsOnce` | When a portal moves into another area of the map, takes it out of the server's portal list for the area it left. Valheim only adds it to the new area's list, and the world save writes a portal once for every list it is in, so after a server restart a portal on a sailing vehicle can come back as several portals in one spot, linked to each other. ValheimRAFT cleans the lists up at most every 30 s; this keeps them right in between. On the server it also tells players' games when a portal has left their area, as Valheim does for every other object, so they drop it instead of keeping it in mid-air where the vehicle was. Needs the bridge on the server. |
| `OwnerDecidesAutoAnchor` | Only the game that owns a vehicle anchors it automatically when it finds nobody aboard, and not while a player holds the wheel. That game also ignores anchor requests from other players' games unless they come from the player at the wheel. ValheimRAFT runs the "nobody aboard" check on every game that has the vehicle loaded, and a nearby player's game that has just loaded a sailing vehicle has not counted anyone aboard yet, so it anchored the vehicle under the player steering it. |
| `VehiclesLeaveUploadRoom` | Keeps loaded vehicles from filling your upload. ValheimRAFT changes a loaded vehicle nearly every frame, each change is sent whole with the vehicle's hull in it (up to about 3 KB), and the game sends vehicles before anything you build or change. With a few vehicles nearby, the rest could wait for as long as you were there, and the game drops what still waits when you log out. With this new pieces go out before vehicles, other changes get their turn, and a vehicle that nobody steers and that moves slower than 0.5 m/s is sent at most 5 times a second. A vehicle someone steers is sent as often as there is room for. |
| `LeaveRaftVehiclesToTheGame` (FarLands section) | Keeps the pieces of ValheimRAFT vehicles out of FarLands' far buildings, so the game always draws them. FarLands places far pieces where their saved data says, and ValheimRAFT saves every piece of a vehicle at the vehicle's centre with the rotation it was built with. Copies FarLands already cached stay until you come near that place again or delete its `BepInEx/cache/FarLands/*.buildings.farlands` file with the game closed. |
| `LeaveRaftVehiclesAlone` (NetworkPerformanceSystem section) | Makes NetworkPerformanceSystem treat ValheimRAFT vehicles and their pieces as player-controlled, so it leaves their ownership to ValheimRAFT. It only recognises vanilla ships otherwise. |

## What it logs

- When a vehicle loads, how its stored hull compares with the hull built from its pieces (a warning when the stored
  one is out of date).
- When it refuses or applies a stored hull, and once per load when it skips saving hulls built while pieces are
  still arriving.
- When a loaded vehicle is released to physics, and its top speed in its first 5 s of physics (a warning above
  3 m/s).
- When you teleport to a vehicle: when the wait starts, when the vehicle has loaded, or a warning when
  the vehicle was not there and you were sent back, or when it gave up after 60 s.
- When you use `vehicle move`: where the vehicle goes from and to, when it is released, or why it was not moved.
- Once per vehicle, when your game found nobody aboard but did not anchor it, and when it ignored an anchor request
  from another player's game.

## Known limits

- `VehiclesLeaveUploadRoom` protects what is built by a player who has the bridge. Players without it can still lose
  what they build near vehicles. Pieces that were lost before cannot be brought back: the server never had them.
- Players without the bridge still load an out-of-date stored hull, until the game that owns the boat saves a new one.
- ValheimRAFT attaches loose items that touch a boat (so things on deck ride along). A boat resting on the shore can
  pick up branches and stones lying there; pick them up to remove them.

## Building from source

Needs the .NET SDK and these DLLs, which are not in the repository:

- `..\ValheimMods\libs`: Valheim's `valheim_Data\Managed` DLLs, plus `BepInEx.dll`, `0Harmony.dll` and `Jotunn.dll`.
- `deps\ValheimRAFT-6.0.4`: `ValheimVehicles.dll`, `Zolantris.Shared.dll`, `ZdoWatcher.dll`, `DynamicLocations.dll`
  from the ValheimRAFT 6.0.4 release.

```
dotnet build -c Release
```

This builds `bin/Release/RaftNpsBridge.dll` and the Thunderstore package `dist/RaftNpsBridge-<version>.zip`.
The version comes from `<Version>` in `RaftNpsBridge.csproj`; update `CHANGELOG.md` with it.
NetworkPerformanceSystem is not referenced at build time: its method is looked up by name when the game starts.

## License

GPL-3.0, like ValheimRAFT and NetworkPerformanceSystem, which it patches. See `LICENSE`.
