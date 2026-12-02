# Example mods

Each folder is a complete mod. To use one, copy the folder into the `Mods` folder next to the game
(`MW2Mercs.exe`; **Options → Mods → OPEN MODS FOLDER** opens it), then in **Options → Mods** press
**RELOAD**, switch the mod **ON** and press **ACCEPT**. **TEST RANGE** on the same screen opens a mission to try
weapon looks in.

| Folder | What it does | How it is made |
|---|---|---|
| `energy-lasers` | Lasers as wavering energy beams: small red, medium green, large blue; pulse lasers flash three times; coloured flash, light and sparks on impact | JSON only, drawn by the game; no Unity needed |
| `burn-lasers` | Lasers as light: the beam is there at once and burns while the shot is under way, with molten spatter, vapour and cooling armour where it hits | prefabs from an asset bundle (`lasers.windows` for Windows, `lasers.mac` for macOS); `source/MakeBurnLasers.cs` builds them. Copy the mod without the `source` folder |
| `full-arsenal` | New looks for every weapon: burning laser beams, missiles with flame and smoke trails, autocannon tracers and muzzle blasts, a gauss slug with an ion trail, PPC plasma in crackling arcs, flamer fire, inferno napalm, a NARC beacon | prefabs from an asset bundle (`arsenal.windows`, Windows only for now); `source/MakeFullArsenal.cs` builds them. Copy the mod without the `source` folder |
| `big-explosions` | Bigger destruction of mechs and vehicles: a fireball that climbs into a mushroom, a dust ring, burning chunks and a wreck burning under black smoke; bigger mechs blow up bigger | prefabs from an asset bundle (`booms.windows`, Windows only for now); `source/MakeBigExplosions.cs` builds them. Copy the mod without the `source` folder |
| `modern-light` | Modern lighting with each mission's own sun and sky: metal mechs with highlights, sun shadows, darker corners, reflections of the world in armour and cockpit glass, the cockpit frame lit from inside, smooth edges and glow. Night missions stay dark | `graphics/quality.json`; changes only the look. Heavier on the graphics card |
| `sharp-picture` | Smooth polygon edges, calm distant textures, a little more contrast and a soft glow on bright lights, with the original lighting | `graphics/quality.json`; changes only the look |
| `fix-instant-shots` | Every shot of every weapon flies the whole way to the target. In the original a shot slot remembers where its last shot stopped, so every second shot at a target that stands still hits at once; this mod turns that off | `rules/fixes.json`; changes the game, not its look |
| `scenario-editor` | The scenario editor: Mercenary → Scenario Editor. Place mechs, vehicles and aircraft on any map of the game, name groups and sides, give them routes (move, hold, attack), set objectives (destroy, reach, protect, identify; target, bonus, return), events, triggers, radio messages and a mission area; PREVIEW plays it at once from the cockpit, EXPORT puts it into Mercenary → Play Scenario, where it plays without the mod | `tools/scenario-editor.json`; the editor is part of the game, the mod switches it on |
| `command-ui` | COMMAND / HD Interface: an HD layer over the shell: a hangar main menu, 3D mech previews you can turn and zoom, a new Mech Lab with search, pilot dossiers with portraits, readable briefings, contracts and news. Every action still goes through the original game's own checks | `shell/modern-ui.json`, a backdrop and 42 portraits. The interface font (Bank Gothic Md BT) is commercial and not included: put your own `bankgothicmdbt_medium.otf` into `shell/fonts/`, or the system font is used |
| `flight-hud` | A tactical cockpit HUD: heading tape, speed and heat, weapon sections, radar, target view and analysis, a gunsight with lock states; objectives (F12) and the command computer in the same style | `hud/flight-hud.json`; the font as for `command-ui`, in `hud/fonts/` |
| `pilot-progress` | Wingmen who come back from a mission earn experience and promotions (gunnery or piloting, the values the original AI uses), with ranks, kills and a salary raise; saves stay readable by the original game | `career/pilot-progress.json`; changes the career, not its look |
| `mwo-mechs` | Shows the mechs of your installed MechWarrior Online in place of the original models, with their walk clips, weapons on the hardpoints and cockpits. Nothing from MechWarrior Online is included or copied: the game reads its archives while a mission loads. Only the look changes | `tools/mwo-mechs.json` and `mwo/mechs.json`; Mercenary → MechWarrior Online Mechs finds the game |
| `max-mech-detail` | Every mech and wreck outside the cockpit keeps its most detailed model (LOD1) at any distance, and their windshields are solid in one colour; the cockpit, terrain and buildings are unchanged. Many mechs on screen may lower the frame rate | `graphics/detail.json`; changes only the look |
| `volumetric-clouds` | Volumetric clouds in place of the flat cloud layer: procedural (no photographs), with weather types (clear, broken, overcast, storm), wind, a curved horizon, light through the clouds and their soft shadows on the ground. Missions without clouds keep their sky | `graphics/clouds.json`; quality presets in `presets/`, weather in `weather/`. Changes only the look; heavier on the graphics card |
| `mech-pbr-retexture` | Remastered Graphics: modern lighting with PBR detail derived at mission load from the original mech textures (camouflage and insignia stay), armoured glass lit by the sky, PBR terrain in four biomes, an HD mountain backdrop, volumetric clouds, scorch marks and footstep dust. Too large for this folder: **download it from [Releases](https://github.com/gudicon/OpenWarThink/releases)** (`graphics-mods.zip`) | `graphics/quality.json`, `remaster.json`, `clouds.json`, terrain and sky PNG maps; changes only the look. Windows; heavier on the graphics card |

Use one weapon look mod at a time (`energy-lasers`, `burn-lasers` or `full-arsenal`), and one picture mod
(`modern-light`, `sharp-picture` or `mech-pbr-retexture`; the last already has the clouds, so
`volumetric-clouds` is not needed with it): when two mods have the same file, the one lower in the list on the Mods screen
wins. The others combine freely: weapon looks, explosions, picture, mech detail and fixes each use their own files.

Every active mod except a language mod must be the same for every player in a MercNet game; the game refuses
players whose mods differ from the host's.

To make your own looks, see the [Mod Kit](../../modkit/README.md).

To translate the game into another language, see [Translating the game](TRANSLATING.md).
