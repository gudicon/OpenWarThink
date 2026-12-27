# Known differences from the original

Please look here before you report a bug. The first list is behaviour that looks wrong but is the same in the original
game; the second is what the port does differently. Anything else that differs from the original is a bug:
[report it](https://github.com/gudicon/OpenWarThink/issues/new?template=bug_report.yml).

## Looks wrong, but is original

Checked in the original program's code or data; items marked * were also seen in the running original.

- **Some units sleep until you come close, or never wake.** Mission orders say when each unit powers up. *
- **LUT3: the artillery stays silent.** Its formation name in the mission data does not exist in the game's tables.
- **Some turrets never hit anything.** They turn their torso only part of the way to a target far off their heading. *
- **An SRM carrier or another short-range unit holds its fire** until you are inside its weapon's range (270 m for SRMs).
- **A mech that lost a leg lies down and stops firing** when its body is tilted too far.
- **BET2: the governor's car is destroyed within about 80–100 seconds** if you do not help it. *
- **SIG3 and SIG4: the DropShip can get stuck** and never reach its landing point. In a ten-minute run of SIG3 the original's
  ship circled far to the west, and the mission went on with the enemies at Nav Alpha destroyed. A player described it in
  [2009](https://www.mech2.org/forum/viewtopic.php?t=826). The win code below helps. *
- **Speed can change a little on level ground next to a hill.** The game sometimes uses the slope left over from its last hit
  test, even one made by the player's crosshair, so where you look can slightly change how a unit moves nearby.
- **GRA5 does not end** after the enemies are destroyed and the cache is inspected. A hidden mandatory order to protect the
  cache has no time limit, so it never counts as done. Leaving the mission or destroying the cache counts as a failure. *
  A player described the same in [1997](https://www.mech2.org/forum/viewtopic.php?t=293). The original's code wins it: hold
  `Ctrl`+`Alt`+`Shift` and type `li` (from v0.10.11).
- **Star League caches give no weapons**, in GRA5 for example. The version 1.1 shell skips the code that hands out a mission's
  own rewards; you only get what you salvage from wrecks.
- **Tons of ammunition can stick together** in the MechLab. Remove the first ton of a type and add two, or repair a mech whose
  first ton was used up: two tons share one number, leave the mech together, and only one returns to the stock.
- **One hit on a three-slot double heat sink** loses the whole heat sink, while its other two slots stay taken.
- **The instant action MechLab can refuse a variant for its ammunition** after stuck tons (see above) were removed.
- **A mech with a destroyed engine or actuators can be launched again** without repair, and walks at full speed.
- **Opening Customizing can take a few points of armour.** Armour weight is rounded to half a ton and points above it are lost.
- **A weapon replaced by the repair becomes the last one** in the weapon order.
- **Distant terrain appears out of nowhere.** Each mission has its own view distance, 400 to 6400 m, usually 800 m. *
- **Distant explosions are loud but late.** Sound fades slowly and travels at about 1 km in 3 seconds.
- **GRA2: a Jenner falls from a mountain at the start and survives.** Nothing takes damage until the first unit has
  powered up. *

## Different in the port

**Graphics**
- The original draws without a depth buffer; the port uses one, so shadows, marks and sprites can overlap differently.
- Rain, point lights and the light of explosions are computed per pixel, not per polygon corner.
- Projectiles, debris and effects are not cut off at the mission's view distance.

**Sound**
- Stereo panning is an approximation of the original sound library's curve.
- The background hum uses Windows MIDI, so it is missing on macOS.
- How long radio texts stay on screen is approximate.

**Combat and AI**
- Lines of sight and shots are tested by Unity's physics; hits on the scenery can differ in rare cases.
- Units are updated in Unity's order, so a battle does not repeat shot for shot.
- The leftover slope next to hills (see above) grows with the frame rate in the original. The port holds it at its strength at
  90 frames per second, and which slope is left over is approximate.
- In our test runs damage did not depend on the frame rate in any steady way, but a small effect is not ruled out.

**Shell**
- Movie Playback, Video Options and the Windows help are not available (their menu items are grey).
- Cockpit Controls opens the port's own key binding screen.
- Saved games, custom mechs and settings are written to your user folder, never to the game folder.

- A game saved before a random mission gets its own map back when loaded. By its code, the original keeps the map of the random
  mission started last.

**Network**
- MercNet uses its own protocol and cannot connect to the original game; there is no IPX, modem or ActiveNet support.
- Custom mechs, team emblems, `/kick` and `/ping` are not supported in MercNet.

## Still open

- **SIG3 and SIG4**: one player of the original wrote that the DropShip in SIG3 did arrive on the third try. In our test runs of
  the port at 15 to 90 frames per second it no longer arrives, and in SIG3 it follows recordings of the original to within a metre
  for the first half minute of flight. What made it arrive for that player is not known.
- Night and infrared colours late in IVA3 and IVA5 still need a comparison with the original.
