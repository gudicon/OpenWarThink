FLIGHT / TACTICAL HUD 1.12

Enable in Options -> Mods -> FLIGHT / Tactical HUD -> ACCEPT, then enter a mission.
Requires a Player built with Mw2CockpitFlightHud. Works independently of COMMAND UI.

A cyan heading tape, speed and throttle left of the aim, heat to the right,
weapon sections at both sides, radar at the upper left, target view and target
analysis at the lower left, and diagnostics at the lower right. A circular gunsight follows the
original aim point and ready/locking/locked states; its broken acquisition ring
closes and turns amber on lock.
In cockpit view a projected pitch ladder marks world elevation every 5 degrees,
with a solid horizon, dashed negative angles and a fixed centre datum. The ladder
follows the actual camera pitch, roll and zoom. Toggle it with the compass;
external and missile cameras do not display it.
Target brackets, damage colours, sensor blanking and HUD/window commands are retained.
Power-up and power-down use the original HUD animation. No cockpit geometry or
simulation rules are changed. Alternate window modes use the original renderers.

hud/flight-hud.json:
  enabled       true/false
  scale         0.75..1.25 (also fitted to the screen)
  panelOpacity  0..0.85
  red/green/blue 0..1 (main ink colour; warning colours remain distinct)
Reload mods after editing settings. Disable the mod to restore the original HUD.
Uses the same Bank Gothic font as COMMAND UI (hud/fonts/bankgothicmdbt_medium.otf),
also when COMMAND UI is disabled. The font is commercial and not shipped with the
public copy: if you own it, put the file there; without it the system font is used.
Text with unsupported glyphs (including Cyrillic) uses the system font.
No images or game data are included.

Verify in a mission: select/fire/cycle weapons; RDY/FIRE/WAIT/OFF and ammunition
follow the installed weapons. Change throttle and reverse, use jets if fitted,
heat the mech, select a target/nav and inspect it. Toggle compass, weapons and
HUD, cycle the seven windows, open objectives, and power down/up. Try 1280x800,
1024x768 and 1920x1080. Sensor/network radar restrictions remain effective.

1.2: Fighter reference layout: heading tape above the combiner centre, wider
horizon ladder, winged acquisition pipper, mirrored curved THROTTLE / JET FUEL
scales, lighter panel glass and a compact weapon list. Fuel arc is only shown
when jump jets are fitted and that telemetry window is visible.

1.3: Vector target corners with acquisition contraction and inset off-screen
TGT chevrons. Gunsight acquisition ring uses the actual lock timer. Selected
weapon, ammunition and range validity appear beneath the pipper. Critical heat
and shutdown warnings occupy a dedicated central strip. Bank Gothic text fits
its allocated width; weapon column headers no longer depend on space padding.

1.4: High-contrast text outlines and backed vector strokes for snow and sky.
Dark instrument glass, cyan radar geometry and Bank Gothic radar range. Target
identity has its own dark strip; the overlapping sensor-view title is removed.
Thermal labels distinguish load, cooling and rising temperature.

1.5: Phosphor-green primary symbology with layered soft text, vector and radar
glow. Warning and target affiliation colours remain distinct. Set glow (0..1)
in hud/flight-hud.json to adjust the effect; 0 disables glow.

1.6: Weapons follow actual MEK mount sections: LT/LA/LL left, RT/RA/RL right,
CT above the target display, head at the top. Empty sections are omitted. Large
central banks use multiple columns. Vector icons distinguish laser, missile,
ballistic, PPC and AMS. Selected weapon is highlighted in its section; the
duplicated weapon text beneath the pipper is removed. Ammo is each weapon pool,
not a summed total.

1.7: Green projected startup console in cockpit view. Typed initialization log
transitions to reactor/sensors/weapons columns with live loadout data. Progress
uses the actual power-up deadline; controls and original startup sounds retain
their normal timing. Shutdown, external view, destruction and ejection retain
the original power HUD.

1.8: Heat arc, thermal load and rate on the left. Speed, altitude and throttle
on the right. Jet fuel remains a compact bar with altitude, leaving the left
arc exclusively for heat. Window visibility and alternate modes are retained.

1.8.1: Startup glass follows the clipped-corner frame silhouette. Radar and
diagnostics retain their backing and headings without rectangular borders.

1.8.2: Throttle and heat rails use straight sides with 45-degree chamfered
ends, matching the startup frame. Fill and value pointers follow the bevels.

1.8.3: Restored curved heat and throttle rails. Fill is now 32 separate
transverse ticks, illuminating from bottom to top; empty ticks remain faint.

1.8.4: Radar and system diagnostics draw without dark backing glass.

1.8.5: Reference-style weapon silhouettes: beam with radial flash for lasers,
finned missiles and shell-only ballistic icons. Missiles and shells point right.

1.8.6: AMBIENT temperature in Celsius below the heat-rate readout, from the
mission PLNT / network temperature setting used by heat dissipation. Above
+50 C it is amber. Follows the heat-rate window visibility.

1.9: Real mesh holograms replace target palette views and the self damage puppet.
Built-in-compatible procedural shader: silhouette rim, animated scanlines and
scan sweep, transparent background, green/amber/red regional damage colours.
Uses dedicated offscreen mesh draws without changing world materials or layers.
Asset Store Hologram VFX URP is not imported (project uses Built-in rendering).

1.10: Target analysis beside hologram: model identifier, tonnage, power state,
and installed weapons grouped by type with icons/counts and damaged-mount
counts. Respects radar availability and target sensor blanking. Radar range
moves above its circle. Hologram framing fits projected bounds more tightly.

1.11: Radar moves to the upper left; target view, identity strip and target
analysis move to the lower left. The target card, target analysis and the
self damage view (SYSTEMS / DIAGNOSTICS) have dark instrument backing. The
F12 mission objectives and the B command computer use the HUD glass and Bank
Gothic text instead of the original bitmap font; same entries, states, values
and keys. The command computer stacks below the objectives when both are open.
Window 5 (off by default) moves to the upper right.

1.12: The target and self holograms show the model in use: the MechWarrior
Online mech of the mwo-mechs mod (also for your own mech seen from the
cockpit) or the detailed Panther, else the original model. The target is seen
as in the original target window: level, along your bearing to it, as from
the cockpit, instead of a fixed three-quarter view of its own heading.
