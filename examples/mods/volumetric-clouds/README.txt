VOLUMETRIC CLOUDS 2.0.0 ? OPENWARTHINK

Requires the matching updated MW2Mercs player. Enable Volumetric Clouds in Options > Mods.
This remains an independent optional mod; no graphics/quality.json, original assets or gameplay rules are replaced.
Disable it to restore the previous rendering path. Other mod switches and settings remain their own.

Procedural data are generated once per process and reused across mod reloads and missions:
128^3 gradient Perlin FBM + three Worley scales; 64^3 cellular erosion; 32^3 curl field;
256^2 weather map (coverage, type, front, height). No cloud photographs or third-party cloud package is used.

The original background/camera/reflection integration is retained. New rendering adds curved planetary layers,
height-dependent types, weather fronts, differential wind, curl/evolution, adaptive marching and conservative
coarse-density empty-space skipping. Beer-Lambert extinction, dual Henyey-Greenstein scattering, three approximate
multiple-scattering orders and bounded silver lining replace the old ad-hoc forward highlight.

Temporal reconstruction uses cloud distance, previous camera projection and wind displacement. Neighborhood
clamping and depth checks limit ghosting. Cuts, changed sun/fade, projection and resolution reset history.
Cloud transmittance shadows are updated at a bounded rate, softened in a separate small map, and affect direct
sunlight. World geometry, fog visibility, collisions, weather rules, damage, animation and game RNG are unchanged.

QUALITY: copy presets/low.json, medium.json, high.json or ultra.json over graphics/clouds.json.
Low: quarter resolution, 48 view / 3 light samples, 128 shadow map.
Medium: half resolution, 80 / 4 samples, 256 shadow map.
High (default): half resolution, 112 / 6 samples, 256 shadow map.
Ultra: half resolution, 160 / 8 samples, 512 shadow map.
presets/balanced.json remains a Medium alias for older workflows.

WEATHER: clear, broken, overcast, storm. Ready-to-edit configurations are in weather/.
Storm changes cloud fronts and vertical structure only: it does not change rain, AI, damage or weapon rules.

CONFIGURATION: graphics/clouds.json; existing graphics-file watcher reloads edits.
coverage, density, altitudeMetres, thicknessMetres, scaleMetres control the cloud mass.
weatherScaleMetres, weatherVariation, cloudType and weather control regional distribution.
windMetresPerSecond, windDirectionDegrees, windShear, evolution, turbulence and curlMetres control motion.
erosion and detailDistanceMetres control small structure and its distance filtering.
planetRadiusMetres, maxDistanceMetres, atmosphericDensity control the curved layer and aerial perspective.
cloudTint, atmosphereTint and sunlightTint are independent RGBA objects with r,g,b,a components.
forwardScattering, multiScattering and silverLining control phase/scattering approximations.
temporal, temporalBlend, reconstructionSharpness, resolutionScale, steps and lightSteps control reconstruction.
shadows, shadowStrength, shadowResolution, shadowDistanceMetres, shadowSoftnessMetres, shadowInterval control
surface shadows. Unsupported values are clamped to safe ranges.
respectMissionClouds=true restricts the effect to original *CLOU* skies; keep it on for cloudless/space missions.

MISSION OVERRIDES: add a missions object with mission prefix keys. Each entry uses the same flat schema.
Example: "missions": { "YOUR_MISSION_ID": { "weather": "storm", "altitudeMetres": 2200,
"cloudTint": {"r": 0.85, "g": 0.72, "b": 0.6, "a": 1} } }
Unspecified fields inherit the global configuration. No production code targets a specific model or mission.

INSPECTOR: in Play mode select 'MW2 optional volumetric clouds', enable Inspector Overrides and edit Settings.
With overrides off, configuration files and mission overrides are authoritative. Inspector edits are runtime-only.

PERFORMANCE (measured 2026-11-27, default High settings, test range, NVIDIA GeForce RTX 4070 SUPER):
1920x1080: about 1.0 ms GPU per frame (0.4 - 1.6 ms depending on the scene).
2560x1440: about 1.6 ms GPU per frame (1.0 - 2.5 ms depending on the scene).
Measured as the difference in GPU frame time with the clouds on and off in the same scene, frame cap and vsync off.
Other GPUs, presets and missions will differ. To measure on your machine, start the player with --cloud-timing-ab:
the clouds switch on and off every 5 s and the log gets a line "MW2 clouds A/B: ... clouds cost X ms".
Main cost knobs: resolutionScale, steps, lightSteps (see QUALITY presets above), then shadows.

This is a practical atmospheric approximation, not an exact multiple-scattering solver or an entire Nubis engine.
No hardware-independent FPS guarantee is implied. The original pipeline and original game content are preserved.
