# Changelog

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
