# Changelog

## 0.4.2

- New: `VehiclesLeaveUploadRoom`. With a few ValheimRAFT vehicles nearby, nothing you built was saved: every new
  piece, on a vehicle or on land, was gone after you logged out, and changes to chests could be lost the same way.
  ValheimRAFT changes a loaded vehicle nearly every frame, and the game sends vehicles, with their whole hull, before
  anything else you change. That filled the upload, so the rest waited and was dropped when you logged out. Now new
  pieces go out before vehicles, other changes get their turn, and a vehicle that nobody steers and that hardly moves
  is sent at most 5 times a second. Works for the player who has 0.4.2; the server does not need it for this. Pieces
  already lost cannot be brought back, because the server never had them.

## 0.4.1

- New: `SafeVehicleMove`. ValheimRAFT's `vehicle move` command could destroy the character of the player who used it
  on a long move: the ship arrived, but there was no respawn and the game logged errors until it was restarted.
  ValheimRAFT waits up to 20 s for the destination and then moves the ship and the player in separate steps, and the
  game removes a player who is saved in one place and shown in another. Now the ship moves at once, and you follow
  through the normal teleport loading screen to the same place on deck. You arrive standing, not holding the wheel,
  and the ship stays frozen until you are there. It is not moved while another player is aboard or while it is still
  loading. Works for the player who has 0.4.1; the server does not need it for this.
- The same could in theory happen in the first frame of a teleport to a portal on a vehicle.
  `WaitForVehicleOnPortalArrival` now prevents that too.

## 0.4.0

- For ValheimRAFT 6.0.4 or newer. On an older ValheimRAFT the bridge does not load: keep 0.3.3 for 5.1.3 and 5.1.4.
- Removed the fixes ValheimRAFT 6.0.4 now has itself: `VehicleOwnerUsesConnectionId`, `ServerSafeControlResponse`,
  `IgnoreChestCallbacksToRemovedAmmoTracker`, `KeepShipPortalLinks` and `PortalsMoveWithTheirVehicle`. Their lines in
  an existing config file no longer do anything. The last one could also trade a portal's ownership back and forth
  with the server, which now moves boat portals itself.
- `WaitForVehicleOnPortalArrival` now works with ValheimRAFT 6.0.4's own tracking of the vehicle. The teleport goes
  where the vehicle is instead of where your game last had its portal, and you still stay in the loading screen until
  the whole vehicle has loaded. Being sent back when the vehicle is not there did not work with 6.0.4: it showed the
  "blocked portal" message and then left you where the vehicle was last known to be.

## 0.3.3

- Fixed: teleporting to a portal on a vehicle could leave you in the portal animation for a minute, which looked
  like forever. When your game has the portal somewhere its vehicle is not, the vehicle never loads there, and the
  bridge waited the full 60 s for it. Now, once that area has loaded and the vehicle is still not loading there
  10 s later, you go back to where you entered, with Valheim's "blocked portal" message.
- New: `PortalsMoveWithTheirVehicle`. A portal built on a vehicle could stay behind in mid-air when another player
  sailed the vehicle away, and teleports to it went there. A portal moves for everyone only on the game that owns
  it, and Valheim gives a portal to whichever player is near the portal, not to the one sailing the vehicle. Now the
  game that owns a vehicle also takes ownership of its portals, and a portal already left behind comes back to its
  vehicle the next time that game has the vehicle loaded. Works when the player who owns the vehicle (normally the
  one who last steered it) runs 0.3.3.
- `ListMovedPortalsOnce` now also has the server tell players' games when a portal has left their area, so they drop
  it. Valheim does this for every other object but not for portals, so once the server lists a moving portal only
  where it is, a player who watched the vehicle leave would otherwise keep its portal in mid-air.

## 0.3.2

- New: `OwnerDecidesAutoAnchor`. A sailing vehicle no longer stops and drops its anchor when another player comes
  near. ValheimRAFT anchors a vehicle when it finds nobody aboard, and every game that has the vehicle loaded runs
  that check against its own list of players aboard. A nearby player's game that had just loaded the vehicle had not
  counted anyone aboard yet, so it sent the anchor to the player steering. Now only the game that owns the vehicle
  anchors it automatically, and not while a player holds the wheel. It also ignores anchor requests from other
  players' games unless they come from the player at the wheel, so a vehicle is protected as soon as the player who
  owns it (normally the one who last steered it) runs 0.3.2.
- New: `LeaveRaftVehiclesToTheGame` (FarLands section). With FarLands, a ship in the distance was drawn as a heap of
  misplaced, stretched pieces, the real pieces were hidden, and copies stayed where the ship had been. FarLands draws
  far pieces where their saved data puts them, and ValheimRAFT saves every piece of a vehicle at the vehicle's centre
  with the rotation it was built with. Now FarLands leaves the pieces of vehicles (and of swivels) to the game. Copies
  FarLands already keeps in its cache stay until you come near that place again, or until you delete FarLands'
  buildings cache (`BepInEx/cache/FarLands/*.buildings.farlands`) while the game is closed.

## 0.3.1

- New: `ListMovedPortalsOnce`. Stops a portal built on a vehicle from multiplying. Valheim files a moving portal under
  each new area of the map without taking it out of the old ones, and the world save writes the portal once for each
  of those areas. After a server restart the vehicle carried that many portals in one spot, linked to each other, so
  entering one teleported you back onto the vehicle, and the number grew with every restart. Before a restart,
  ValheimCommunityPatch's 'Fix Portal Connection Scan' could also link the portal to itself. Now a portal is listed
  once, under the area it is in. Needs the bridge on the server. Copies that already exist stay: once the server runs
  0.3.1 and has been restarted, remove the extra ones with the hammer. A portal that already links to itself keeps
  that link until you rename it.

## 0.3.0

- New: `WaitForVehicleOnPortalArrival`. Teleporting to a portal built on a vehicle keeps you in the loading screen
  until that vehicle has finished loading (at most 60 s) and puts you at the portal's current position and rotation.
  Valheim, and QuickTeleport even sooner, could end the teleport before the deck existed and drop you on the ground or
  seabed under it.
- New: `KeepShipPortalLinks`. A portal built on a vehicle showed "Not connected" on players' games, so you could
  teleport to it but not back. ValheimRAFT writes the portal's rotation on every player's game every frame, and
  Valheim then treats that player's copy as newer than the link the server sends. Now only the portal's owner writes
  it. Logs when a vehicle portal's link changes.
- `WaitForPiecesAfterLoad` no longer lets ValheimRAFT save the hulls it builds while a loading vehicle's pieces are
  still arriving. Such a hull covers only part of the vehicle, and on a large vehicle it can be the only one under the
  255-triangle limit, so it replaced the complete stored hull that players without the bridge load. The hull built
  from all the pieces is saved when the vehicle is released.

## 0.2.2

- A loading vehicle stays frozen until a hull has been built from all of its pieces, not only until the pieces stop
  arriving. The first hull is often built from part of them; the bridge requests a rebuild when the last hull predates
  the last piece.
- The top-speed log line starts counting when the vehicle is first simulated, not when the bridge releases it.

## 0.2.1

- A loading vehicle builds its hull from its pieces instead of loading the hull stored with it. ValheimRAFT treated the
  stored hull's revision number as a hull that already exists, so a game that did not own the vehicle yet (normal
  after a portal) started physics on the stored hull, which can be far out of date.

## 0.2.0

- New: `RefuseOutdatedStoredHull`. ValheimRAFT cannot save a hull part with more than 255 triangles and keeps the
  previous hull stored when saving fails; it loads that hull when someone takes the wheel. The bridge refuses a stored
  hull that falls more than 1 m short of the hull built from the pieces. Fixes vehicles sinking into the ground and
  players being thrown off the wheel when they steer.
- Logs how the stored hull compares with the vehicle, when a stored hull is refused or applied, when a vehicle is
  released after loading and its top speed in the following seconds.

## 0.1.0

- First version: owner fix when taking the wheel, dedicated-server fix for ValheimRAFT issue #363, waiting for pieces
  after load, centre of mass after hull rebuilds, removed ammo tracker callbacks, and the NetworkPerformanceSystem
  ownership patch.
