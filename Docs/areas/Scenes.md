# Scenes area – bootstraps, scene files, editor tooling, build configuration, physics test scene

Owner files: `Assets/Scripts/Core/Scenes/`, `Assets/Scripts/Runtime/Scenes/` (assembly `NoHesi.Scenes`),
`Assets/Tests/EditMode/Scenes/`, `Assets/Tests/PlayMode/Scenes/`, `Assets/Scenes/`, `Assets/Settings/`,
`Assets/Scripts/Editor/`, `Assets/Resources/` + `Assets/Data/` (generated content), `README.md`.

## 1. Design

Every scene file holds exactly one GameObject with a `BootstrapBase` subclass; the bootstrap constructs the whole
scene in `Awake` (execution order -400) in dependency order, with no inspector references. Everything a system needs
is created from `PrimitiveFactory` primitives or generated meshes, so the scene YAML stays a few kilobytes and the art
can be swapped in one place.

```
Boot        BootBootstrap        SaveSystem.EnsureExists + Load → DisplaySettings.Resolve → QualitySettings/vsync/frame cap,
                                 AudioListener.volume, ProceduralAudio.WarmAll, splash camera → SceneManager.LoadScene("MainMenu")
MainMenu    MainMenuBootstrap    Save, LegacyInputSource, WeatherSystem(Sunset, slow clock), RoadNetwork(320 m) + CityGenerator,
                                 BikeShowcase at the parking spot (selected bike, static), OrbitCamera on the showcase object
                                 (OrbitCameraModel), UiRoot + MainMenuController
Shop        ShopBootstrap        Save, input, ShopService (registered), WeatherSystem(Night), garage floor + accent light,
                                 BikeShowcase on a turntable with the rider in the equipped gear (bike rebuilt and rider
                                 recoloured on ShopService.Changed), OrbitCamera, UiRoot + ShopController
Gameplay    GameplayBootstrap    see below
PhysicsTest PhysicsTestBootstrap flat straight in pieces + half loop + tail (PhysicsTestTrack plan), skid pad + safety ground,
                                 stock bike + Wheelie + Crash on reference assists, audio, RiderCamera, HUD,
                                 ScenarioRunner (ScenarioRunnerModel + ScenarioBoard)
```

Every bootstrap that shows UI creates it through `BootstrapUtil.EnsureUi()`, which first loads the generated
`Resources/NoHesiPanelSettings` asset (when it exists) so that UI Toolkit's runtime shaders are loaded before the
`UiRoot` makes its panel from it; see "Shaders in player builds" below.

Every bootstrap except Boot starts the same way: `BootstrapUtil.EnsureSave()`, then
`BootstrapUtil.ApplySavedDisplay(save)` (Inspector toggle `applyDisplaySettings`), which resolves the saved settings
through `DisplaySettings.Resolve` and pushes quality level, v-sync and frame cap with `BootBootstrap.ApplyDisplay`.
`BootstrapBase.Awake` itself never touches v-sync or the frame cap, so the player's choice holds in every scene, and a
scene opened directly in the Editor gets it without going through Boot.

`BikeShowcase` builds the display bike once: the bootstrap calls `Rebuild()` during its own Awake and `Start()` only
builds when no bike exists yet. The bike object is replaced whenever the selection changes, so the orbit cameras
target the showcase object's own transform (the menu bootstrap places it at the parking spot), never the bike's. The
static showcase bike stays registered as `IPlayerMotorcycle`: it is kinematic (zero velocity), and the menu backdrop's
ocean and lamps centre on it, which is what a backdrop wants.

With `showRider` (on in the shop, off in the menu) the showcase seats a rider on the bike: the Crash area's
`RiderRagdoll`, bound and mounted on the display bike (kinematic, posed every frame, contact sensors off). It reads
the equipped gear colours from the save, and the showcase re-applies them when `ShopService.Changed` fires or its
half-second poll sees another item equipped, so buying or equipping a helmet, jacket, pants, gloves or boots shows
on the rider at once (design §13.2 "live preview on the rider model"). A bike rebuild takes the rider with it and
seats a new one.

### GameplayBootstrap order

1. `BootstrapUtil.EnsureSave()` (finds/creates the persistent `SaveSystem`, loads; its RunEnded listener stays
   subscribed across scenes, nothing clears `RunEvents` on a scene change), then the saved display settings.
2. `LegacyInputSource` with the `InputBindings` from Resources (code default otherwise) and the saved sensitivity.
3. Conditions: `SeededRoller(seed)` rolls time of day, weather and rain strength through `WeightedChoice` from the
   Inspector weights (day/sunset/night/sunrise, clear/overcast/rain) and derives per-system seeds. All three rolls are
   always taken, in that order, so a seed gives the same rolled values whatever is then replaced. Design §2.2: a
   condition the player picked in the Garage ("Free ride": `GameSettingsData.startTimeOfDay` / `startWeather`, Core
   `RunConditions`) replaces its roll; one left on Random keeps it ("Career"). The Inspector's `forceTimeOfDay` /
   `forceWeather` beat both. `WeatherSystem` is configured before its `Awake`.
4. `RoadNetwork` (`autoTrackPlayer` off when the PlayerTracker streams), `CityGenerator`, `RainEffects`.
5. Bike: `MotorcycleBuilder.Build(CurrentBikeProvider.GetSelectedSpec())`, `ResetTo` at road distance 0 in the
   rightmost lane at 60 km/h, then `WheelieSystem`, `CrashSystem` (creates and mounts the `RiderRagdoll`),
   `BikeDamageVisual`, `AudioRig.Create(bike)` (engine/bike audio on the bike, world/police/crash audio on "Audio").
6. `TrafficManager` (its `laneDropTaperM` is copied from the road's `taperLengthM`, so an Inspector change on the
   road cannot desynchronise the lane-drop handling) + `NearMissDetector` + `LaneSplitDetector`.
7. `RunDirector` (`autoStart` off), `PoliceSystem`.
8. `RiderCamera` on its own Camera (builds HelmetOverlay and MotionBlurDriver; the minimap is the HUD's centreline map, `createMinimapCamera` is off) + `MotionBlurVolumeBinder`,
   then `BootstrapUtil.EnsureAudioListener(bike)`: the audio rig of step 5 was created before any camera existed, so
   the listener is settled here (the rider camera's own, else the main camera, else the bike when `enableCamera` is
   off). The physics test scene does the same.
9. `UiRoot` + `HudController` + `PauseMenuController` + `RunSummaryController`.
10. `PlayerTracker` (road streaming + world bounds).
11. `Start()` → `RunDirector.StartRun()` once every component has been through Awake/OnEnable.

`PlayerTracker` (order -255) samples the road at the bike every frame, calls `EnsureGenerated(d + aheadM)` and
`ReleaseBefore(d - behindM)`, and feeds `WorldBoundsModel` (Core): below `floorY` → immediate `Crashed(Fall)`, off the
drivable surface (or more than `maxHeightAboveRoadM` above/below it) for longer than `offRoadGraceS` →
`Crashed(Fall)`; both call `MotorcycleController.SetCrashed(true)` so the RunDirector ends the run through its usual
crash path.

"Drivable surface" is the whole paved cross-section, measured from the road centreline (the middle of the median),
not from the centre of the player's carriageway. `RoadSample.LateralOffset` is relative to the carriageway centre, so
the tracker adds the spline's `CenterOffset` and asks `WorldBoundsModel.Drivable` for the reach on either side: the
outer lane edge, mirrored for the oncoming direction (the mesh builder paves both carriageways and the median
between them), plus `offRoadMarginM` for shoulder and barrier. On city streets and boulevards nothing separates the
directions and design §9.2 expects the player to cross the centre line, so an oncoming lane is road; measured the old
way its centre lay beyond the limit and three seconds there ended the run with "OFF THE ROAD". Across the mouth of an
intersection the paved cross-street stub (shoulder + `crossStreetLengthM`) extends the side it is on (both sides of a
city street, the city side of a boulevard). A road service that is not a `RoadNetwork` only reports its carriageway
and is judged symmetrically about it, as before.

### Core classes

| Class | Purpose | Tests |
|---|---|---|
| `DisplaySettings` / `DisplaySettingsPlan` | saved settings → quality level, vsync, frame cap, master volume | `DisplaySettingsTests` |
| `WeightedChoice` / `SeededRoller` | deterministic weighted rolls and derived seeds | `WeightedChoiceTests` |
| `OrbitCameraModel` | frame-rate independent orbit + bob for the showcase cameras | `OrbitCameraModelTests` |
| `WorldBoundsModel` / `DrivableExtent` | fall / off-road verdict with grace timer and latch; reach of the paved cross-section either side of the centreline | `WorldBoundsModelTests` |
| `RunConditions` | free-ride start conditions: stored choice, cycling order, labels, what a run resolves to | `RunConditionsTests` |
| `PhysicsTestTrack` / `SkidPadLayout` | injected RoadNetwork plan: straight in pieces, eased constant-radius loop (at most a half turn), tail; curvature cap; where the skid pad lies | `PhysicsTestTrackTests` |
| `ScenarioCatalog` / `ScenarioThresholds` | the twelve scenarios, their targets and pass thresholds, which need the open area | `ScenarioRunnerModelTests` |
| `ScenarioRunnerModel` | per-step script + measurement + verdict + headline of one scenario (steady lean = time-weighted mean of the window's samples; max lean passes only without a crash) | `ScenarioRunnerModelTests` |
| `ScenarioBoard` | latest result per scenario, counters, bounded console log, run-all queue | `ScenarioBoardTests` |

### Scene files, GUIDs and generated assets

`Assets/Scenes/*.unity` are minimal Unity YAML (occlusion, render, lightmap and navmesh settings, one GameObject with
Transform + bootstrap MonoBehaviour, SceneRoots). Inspector fields absent from the YAML take the script's field
initialisers, which are the shipped defaults.

Only the GUIDs that something references are fixed, and `Tools/gen-meta.py` pins exactly those (a regenerated meta
for one of these paths gets the same GUID again):

* the five bootstrap scripts: md5 of the lower-case path, referenced as `m_Script` by the scene files;
* the five scene metas: `1a0b1c2d3e4f5a6b7c8d9e0f1a2b3c01..05`, listed in `ProjectSettings/EditorBuildSettings.asset`;
* the URP assets: `2b1c3d4e5f6a7b8c9d0e1f2a3b4c5d01..03` (tiers), `47dd9508c76f8079f0637bad76fcecb4` (renderer) and
  `3c2d4e5f6a7b8c9d0e1f2a3b4c5d6e01` (global settings), referenced by `QualitySettings.asset`, `GraphicsSettings.asset`
  and each other.

Every other `.meta` keeps whatever GUID it was created with (about a third of them are not the md5 of their path), so
metas must not be deleted in the expectation that the script reproduces them. `python3 Tools/gen-meta.py --check`
verifies the pinned GUIDs, that every GUID referenced from the project settings, scenes and settings assets resolves
to a project asset or a known URP package asset, that `EditorBuildSettings` paths and GUIDs agree, and that there are
no duplicate GUIDs, orphaned metas or assets without a meta.

`Assets/Settings/URP-{Low,Medium,High}.asset` are `UniversalRenderPipelineAsset`s (script GUID
`bf2edee5c58d82540a51f03df9d42094`, meta GUIDs `2b1c3d4e5f6a7b8c9d0e1f2a3b4c5d01..03` as referenced by
`QualitySettings.asset` / `GraphicsSettings.asset`) sharing `URP-Renderer.asset` (`UniversalRendererData`,
`de640fe3d0db1804a85f9fc8f5cadab6`, Forward+). Per tier: shadow distance 40/80/150 m, cascades 1/2/4, MSAA 1/2/4x,
HDR off/on/on, render scale 0.85/1/1, soft shadows off/on/on, additional light shadows only on High. The renderer's
shader fields are left out so the editor's `ResourceReloader` fills them on first import; `postProcessData` points at
the package's `PostProcessData.asset` so the motion blur volume has an effect.

`Assets/Settings/UniversalRenderPipelineGlobalSettings.asset` is the URP global settings asset Unity 6 requires
(script GUID `2ec995e51a6e251468d2a3fd8a686257`), registered in `GraphicsSettings.asset` under
`m_RenderPipelineGlobalSettingsMap`. With it tracked, URP's `UniversalRenderPipelineGlobalSettings.Ensure()` finds a
registered asset on the first editor or batch-mode session instead of creating an untracked
`Assets/UniversalRenderPipelineGlobalSettings.asset` and rewriting `GraphicsSettings.asset`. The file is hand-written
and minimal (asset version 8, rendering layer names); the editor fills in the per-feature settings list
(`RenderPipelineGraphicsSettings`) when it first loads the asset, which shows up as a one-time diff of this tracked file.

### Shaders in player builds

Every material and the UI panel are created in code. Nothing in the project references their shaders, so a player
build strips them unless something is done about it, and in the Editor (where every shader is always available)
the problem is invisible. `AssetGenerator.PrepareBuild` does four things, and `AlwaysIncludedShadersPreprocessor`
(`IPreprocessBuildWithReport`, order -100) runs it before every player build, as does `BuildScript`:

* **Variant templates.** `Assets/Resources/ShaderVariants/*.mat`, one material per shader + keyword combination the
  runtime creates. A build keeps the `shader_feature` variants that materials in the build use, a material under
  Resources is in the build, and its shader comes with it, so `Shader.Find` keeps working:

  | Template | Shader | Keywords | Runtime material |
  |---|---|---|---|
  | `LitOpaque` | URP Lit | none | `PrimitiveFactory.Lit` (road, city, vehicles, bike, rider) |
  | `LitEmissive` | URP Lit | `_EMISSION` | `PrimitiveFactory.Emissive` (markings, neon, lamps), the ocean |
  | `UnlitOpaque` | URP Unlit | none | `CameraMaterials.UnlitOpaque` (minimap markers) |
  | `ParticlesTransparent` | URP Particles/Unlit | `_SURFACE_TYPE_TRANSPARENT` | `CameraMaterials.Particle` (speed lines) |
  | `ParticlesPlain` | URP Particles/Unlit | none | `RainEffects` (rain, wheel spray) |
  | `ParticlesEmissive` | URP Particles/Unlit | `_EMISSION` | `BikeDamageVisual` (scrape sparks) |

  The first five are made by calling the runtime factory itself, so they cannot drift from it; the last two mirror
  factories that are private to their areas and must be updated here if those ever enable another keyword. After
  import the generator reads every template back, logs its shader and keywords, and warns when they differ from
  what the runtime material enables (URP validates materials on import and may normalise keywords).
* **Always Included Shaders** holds only `Sprites/Default` and `Skybox/Procedural` (and the built-in fallbacks
  `Standard`, `Unlit/*`, `Particles/Standard Unlit` in a project without URP). URP Lit, Simple Lit, Unlit,
  Particles/Unlit and Particles/Lit were in it and have been removed (`AssetGenerator.VariantHeavyShaders`; the
  preprocessor removes them again if they come back): that list compiles *every* `shader_feature` combination of a
  shader, which for URP Lit (a dozen-plus local features times the lighting `multi_compile`s) means hours of
  compilation or an out-of-memory build. Simple Lit and Particles/Lit are not drawn by anything.
* **Fog stripping** is Custom with linear fog kept (`m_FogStripping: 1`). `WeatherSystem` switches
  `RenderSettings.fog` on from code with `FogMode.Linear`, the scene files have fog off, and the default Automatic
  mode derives the fog variants to keep from the scene files alone: fog would be missing from every player build.
* **UI Toolkit shaders.** `Assets/Resources/NoHesiPanelSettings.asset` is a `PanelSettings` created by the editor,
  whose hidden shader fields exist precisely "so they don't get stripped". `UiRoot` instantiates its panel from
  this asset (which also brings the theme, so Unity's "No Theme Style Sheet" warning does not appear); without it the
  panel is made with `ScriptableObject.CreateInstance` and falls back to `Shader.Find` for those shaders. With the
  asset in Resources they are in the build, and `BootstrapUtil.EnsureUi` loads it before the UI is created. The generator reports how many shader references the asset carries and, if the editor
  left some empty, calls the panel's own shader initialiser once before warning.

The templates and the panel asset are generated, not committed (they cannot be written by hand reliably); the first
build or **No Hesi > Generate Build Support Assets** creates them and they should then be committed.

Editor assembly (`NoHesi.Editor`, compile-checked by `Tools/CompileCheck/NoHesi.Editor.csproj` against a
`UnityEditor.dll` reference and the URP API shim, with `UNITY_RENDER_PIPELINE_UNIVERSAL` defined):

* **No Hesi/Generate Catalog Assets** – `BikeSpecAsset` per `BikeCatalog` bike under `Assets/Data/Bikes`, `CatalogAsset`
  at `Assets/Resources/NoHesiCatalog.asset`, default `InputBindings` at `Assets/Resources/InputBindings.asset`
  (the runtime probes both by name; existing assets are updated in place so GUIDs survive).
* **No Hesi/Rebuild Scenes** – recreates the five scenes with `EditorSceneManager` and sets `EditorBuildSettings.scenes`.
* **No Hesi/Regenerate URP Assets** – rebuilds the pipeline assets through `UniversalRenderPipelineAsset.Create` (URP only)
  with every per-tier value of the committed assets: shadow distance, cascades, MSAA, HDR, render scale through the
  API; soft shadows, main light shadow map resolution, additional light shadows and the per-object light limit through
  their serialized fields (`m_SoftShadowsSupported`, `m_MainLightShadowmapResolution`,
  `m_AdditionalLightShadowsSupported`, `m_AdditionalLightsPerObjectLimit`: the setters are internal or absent in
  current URP). A renderer that has to be recreated gets `postProcessData` pointed at the package's asset (by GUID),
  without which the motion blur volume does nothing.
* **No Hesi/Generate Build Support Assets** – the shader variant templates and the panel settings asset (above).
* **No Hesi/Configure Shader Inclusion** – the Always Included Shaders list and the fog stripping mode (above).
  `AlwaysIncludedShadersPreprocessor` runs both before every player build, so File > Build and direct
  `BuildPipeline.BuildPlayer` calls are covered as well as `BuildScript`.
* **No Hesi/Build/…** – `BuildScript.BuildWindows/BuildLinux/BuildMac` (`-executeMethod` friendly), output `Builds/<Platform>/NoHesi`.

### Motion blur binding

`MotionBlurVolumeBinder` sits on the RiderCamera object. Inside Unity with URP (`UNITY_RENDER_PIPELINE_UNIVERSAL`
defined by the `NoHesi.Scenes` asmdef's `versionDefines`) it creates a global `Volume` with a `MotionBlur` override
(CameraOnly mode) and copies `MotionBlurDriver.Current × maxIntensity` into the override every `LateUpdate`
(disabling the override below `disableBelow`).

Post-processing on the camera's `UniversalAdditionalCameraData` follows `MotionBlurDriver.BlurEnabled` (setting on
and tier above Low), not the speed: on while blur is allowed, so the pass does not toggle as the bike accelerates,
and off otherwise, so the Low tier and players who disabled the blur do not render through the intermediate target
and the post-process blit for nothing (design §15: motion blur only at Medium and above). `managePostProcessing`
switches this off for a scene that adds other volume overrides.

The driver's speed lines are its fallback for "blur disabled in the settings" only, so by itself it shows nothing
when the setting is on but no volume exists. The binder closes that gap: whenever it drives no volume (compiled
without URP, disabled, destroyed) it sets the driver's `speedLinesAlways` and restores it when it drives one again,
and a bootstrap whose `enableMotionBlurVolume` is off calls `MotionBlurVolumeBinder.UseSpeedLines(camera)` instead
of adding the component. There is always exactly one speed effect.

### Physics test scene

`PhysicsTestBootstrap` builds the `PhysicsTestTrack` plan into a `RoadNetwork` whose `keepBehindM` exceeds the track
length so nothing is released when a scenario teleports the bike back to the start. `RoadNetwork.Awake` would
otherwise plan and build `initialAheadM` of its seeded procedural road before the plan is injected, so the bootstrap
configures it with an `initialAheadM` of negative infinity (a request behind the start of the centreline appends no
segment and builds no mesh) and sets the real value (`initialBuildAheadM`, 600 m) just before `SetPlan`, which then
does the one and only build.

The track. The straight is planned as pieces (`straightPieceM`, 500 m, whole metres so the spline's rounding cannot
shift the loop; a remainder under 50 m is merged). The road network builds every segment that starts at or before
the requested distance, so with one 3150 m segment `initialBuildAheadM` had no effect; with pieces only the first two
are built during scene start and the rest follows one per frame and culls separately. The loop turns at most a half
turn (`PhysicsTestTrack.MaxLoopTurnDeg`): the previous 270° default brought the tail back across the main straight
at grade 106 m before its end, each road's barriers lying across the other. With 180° the tail runs back parallel
to the straight, about two loop radii away.

The skid pad. A held lean at 100 km/h moves the bike 100 m sideways in six seconds, and the straight is an ordinary
barriered carriageway: the side barrier is 7.9 m from the centre lane and a contact with it is a crash. The
cornering scenarios therefore measured the barrier (Cornering 100 always failed about 1.6 s into the hold, Max lean
could pass by crashing, Low-side passed on a barrier hit). `ScenarioDefinition.NeedsOpenArea` marks the four steering
scenarios (cornering, countersteer step, max lean, low-side) and the runner starts them on the pad
(`ScenarioRunner.SetOpenArea`, `useOpenArea`): a 600 m square box collider on the Road layer, level with the road
surface, 30 m beyond the verge on the side the loop turns away from (`PhysicsTestTrack.SkidPad`), with the start
pose at 15 % of its width and 30 % of its length so most of the pad lies ahead and to the right, where the scripts
steer. `PhysicsTestTrackTests` runs the steering scripts against the Physics area's Core lean plant and checks both
halves: the bike is past the barrier line before the lean is even averaged, and stays more than 40 m inside the pad.
Max lean also requires no crash now (`Evaluate`).

On the pad the bike would be told it rides on concrete: the controller asks the registered road for the surface
under it, and a road network classifies everything outside its lanes as shoulder (grip 0.95). The bootstrap
registers a `SkidPadRoad`, a decorator of the road service that answers a sample taken on the pad with asphalt and
the current weather and passes everything else through; `OnDestroy` hands the registration back. A flat safety
ground (16 km square, 0.15 m below the road, below the verge) lies under the whole area so a bike that rides off
the pad or over the verge keeps rolling instead of falling for ever; this scene has no PlayerTracker.

Reference assists. `stockSpec` removes the save's upgrades, but the saved assists would still change the results
(wheelie assist prevents the loop-out, ABS off locks the front in the braking scripts, the stability assist caps
max lean at 50°). With `referenceAssists` (default on) the bootstrap stops the `WheelieSystem` from reading the
saved assist (`syncAssistWithSettings` off, assist off, so toggling it in the scene does not touch the save either)
and asks the persistent `RiderAssistApplier` to stand down for the lifetime of the scene (`applyAssists`, restored
in `OnDestroy`), which leaves the controller's shipped defaults: automatic gearbox, stability assist off, traction
control on, ABS as the spec has it.

`ScenarioRunner` (order 40, after
the controller's FixedUpdate at -100 and before the WheelieSystem at 50) owns a `ScriptedInputSource`: on `Run(kind)` it
aborts any running script, resets the crash system (friction, mass, ragdoll remount), `ResetTo`s the bike at the start
pose (road or skid pad) with the scenario's start speed, warms the tyres for the scenarios flagged `WarmTyres` (a reset
leaves them as spawned, 85 % grip: the reference-number scenarios, the wet stop that is compared with the dry one
and the lean scenarios are measured on warm tyres; the wheelie and collision scenarios keep the spawn state), resets the
wheelie state, swaps in a `ScenarioWeather` (fully wet, grip 0.62) for
wet scenarios (and for the low-side's grip step, below) and places the wall for the collision scenario, waits `settleBeforeStartS`, then feeds
`ScenarioRunnerModel.Step` the telemetry every physics step and writes the returned `RiderInput` to the scripted
source. On completion the result goes to the `ScenarioBoard` (console + markers), to `Debug.Log`, and the next queued
scenario starts after `pauseBetweenRunsS`; when idle the bike is handed back to `GameServices.Input`.

The low-side needs a grip step. The lean target respects the grip the tyres have and the ABS lets a locking wheel go
completely, so on one constant surface no rider input is a guaranteed fall (full steer and front brake on a wet road,
the old script, now just corners at 36°). `ScenarioDefinition.GripStep`: the script leans the bike to
`LowSideGripStepLeanDeg` (40°) on the dry, then `ScenarioRunnerModel.GripStepActive` tells the runner to register the wet
weather and switch the ABS off while the front brake comes on. `LowSide_IsAGuaranteedFall_ForTheTyreModel` checks with
the Core models that the bike gets to 40°, that a wet tyre cannot hold it there and that the brake locks the front.

Whenever a session ends (the last scenario completes, Abort, the component is disabled, or the queue is cleared
during the pause between two runs) the runner restores the weather and the ABS, removes the wall and hands the bike back, so
nothing of a scenario stays in the rider's way; the wall used to stay across the straight until the next scenario
without one. CLEAR rewrites the summary line and only reports "idle" when nothing is running. RESET BIKE (Home)
puts the bike back on the start line, upright and at rest with the crash and wheelie state cleared, which is the
only way to ride by hand again after a scenario that ended in a crash. The panel's buttons are not focusable: the
run key (Return) is also UI Toolkit's Submit, and a button that had been clicked once would fire again with every
later Return, in the same frame as the runner's own handler.

## 2. Tuning guide

### GameplayBootstrap

| Field | Meaning | Typical |
|---|---|---|
| `seed` | run seed (0 = time-derived); fixes road, city, weather, traffic and police | 0 in play, fixed in tests |
| `fixedTimestep` | `Time.fixedDeltaTime` | 0.01 |
| `startSpeedKmh`, `startLane`, `startDistanceM` | spawn pose (design: 60 km/h, rightmost lane, distance 0) | 60, -1, 0 |
| `timeOfDayWeights` / `weatherWeights` | relative weights of the four presets / three weathers | 1,1.5,1.2,0.8 / 2,1,1 |
| `rainStrengthMin/Max`, `autoWeather` | rain roll range; weather changes during the run | 0.4–1, on |
| `usePlayerConditions` | start in the time of day / weather picked in the Garage (free ride) instead of the roll | on |
| `forceTimeOfDay`, `forceWeather` (+ `forced…`) | Inspector overrides that beat both the roll and the player's choice | off, off |
| `enableCity … enablePlayerTracker` | one toggle per subsystem | all on |
| `streamAheadM` / `streamBehindM` | road guaranteed ahead / released behind | 800 / 300 |
| `floorY` | altitude that counts as falling off the world | -50 |
| `prewarmVehicles` / `maxVehicles` | traffic pool | 60 / 120 |

### PlayerTracker

`aheadM`/`behindM` as above; `offRoadGraceS` 3 s (design §2.4); `offRoadMarginM` 4 m beyond the outer lane edge on
either side of the road (shoulder 2.5 m + barrier: past it the bike is over the barrier);
`maxHeightAboveRoadM` 6 m (bridges have their own road sample, so this only triggers when the bike leaves the deck),
`offRoadSeverity` 0.6 / `fellSeverity` 1 (crash severity before the equipped gear takes its share off, as the wheelie
system's loop-out does), `fellMessage` toast text (the only toast of such a crash; none once the run has ended), `endRunOnFall`/`offRoadRule` toggles. `OffsetFromCentreline` and `Drivable` show what the
last check measured.

### BootBootstrap

`nextScene` ("MainMenu"), `framesBeforeLoad` (1: let the splash camera render), `applyDisplaySettings`,
`applyAudioSettings`, `warmAudioClips` (synthesises every clip once so the gameplay scene has no hitch).

### MainMenuBootstrap / ShopBootstrap / OrbitCamera

Backdrop seed, road length (320 m), bike lane, time of day; orbit radius (7.5 / 5.5 m), height (2.2 / 1.6 m), rate
(6 deg/s; 0 in the shop where the bike turns on a 12 deg/s turntable instead), bob amplitude/period (0.35 m / 16 s),
look height (0.75 m). `showRider` on either bootstrap seats the rider in the equipped gear on the display bike (on in
the shop, off in the menu).

### PhysicsTestBootstrap

| Field | Meaning | Typical |
|---|---|---|
| `straightLengthM` | flat straight before the loop | 3000 |
| `straightPieceM` | length of the pieces the straight is planned in (0 = one piece) | 500 |
| `initialBuildAheadM` | pieces that start within this distance of the start pose are built during scene start; the rest follows one per frame | 600 |
| `loopRadiusM`, `loopTurnDeg`, `tailStraightM` | loop geometry (the radius is raised to the road layout's curvature cap if smaller: 408 m at 216 km/h and 42° of lean; the turn is clamped to ±180) | 410, 180, 600 |
| `lanes` | lanes per direction | 3 |
| `buildSkidPad`, `skidPadSizeM`, `skidPadGapM`, `skidPadColor` | the open area for the steering scenarios and its gap to the verge | on, 600, 30 |
| `buildGround`, `groundSizeM`, `groundDropM`, `groundColor` | safety ground under the test area and how far below the road it lies | on, 16000, 0.15 |
| `bikeId`, `stockSpec` | which bike, with or without the save's upgrades | "", true |
| `referenceAssists` | ignore the saved assists (wheelie assist off, auto gearbox, stability off, TC on, stock ABS) | true |
| `enableWheelie/Crash/Camera/Hud/Audio/ScenarioRunner` | subsystem toggles | all on |

### ScenarioRunner

| Field | Meaning | Typical |
|---|---|---|
| `thresholds` | every pass threshold and script gain (`ScenarioThresholds`) | design §16 defaults |
| `settleBeforeStartS` | suspension settle after a reset before the script starts | 0.3 |
| `pauseBetweenRunsS` | gap between queued scenarios | 1.5 |
| `manualControlWhenIdle` | hand the bike back to the keyboard between scenarios | on |
| `startDistanceM`, `startLane`, `startLiftM` | reset pose on the road | 0, -2 (centre), 0.02 |
| `useOpenArea`, `hasOpenArea`, `openAreaStart`, `openAreaYawDeg` | start the steering scenarios on the skid pad; the pose is filled in by the bootstrap | on, set by `SetOpenArea` |
| `wetGripMultiplier`, `wetWetness` | the wet state registered for wet scenarios | 0.62, 1 |
| `wallWidthM/HeightM/ThicknessM` | collision wall (1 m high so the frame hits it and the rider flies over) | 14, 1, 1 |
| `runKey … togglePanelKey`, `resetBikeKey` | keyboard shortcuts | Return, F5, Backspace, PageUp/Down, F1, Home |
| `panelWidthPx`, `rowFontSize`, `consoleLines`, `readoutHz` | panel layout and live readout rate | 560, 18, 8, 5 |

Interpretation of the headlines: the Physics area's Core simulators predict 0–100 km/h in 2.97 s and 100–0 in about
39 m with the stock litre bike; the real WheelCollider response will differ, so the panel's `thresholds` carry wider
windows (2.6–3.6 s, 30–48 m, loop-out within 5 s) than the design table for interactive tuning. The gate with the
design's own numbers is the PlayMode test below.

### Design §16.1 scenarios

* Scenario 16, `Bike_RidesUprightAndWheeliesInScene` (`Assets/Tests/PlayMode/Scenes/BikeSceneScenarioTests.cs`): the
  physics test scene with the stock reference bike (`raiton1000r`), wheelie and crash systems on. Hands-off straight
  line for 10 s at 100 km/h with lean < 2°; then the scene's own runner scripts with the design limits as hard
  assertions: 0–100 km/h in 2.8–3.3 s, 100–0 in 34–42 m, front wheel up within 1.5 s of full throttle in 1st with
  the weight back, and loop-out with the ragdoll released within 4 s. This is the gate for physics tuning changes.
* Scenarios 4–14 exist under their table names in `Assets/Tests/EditMode/Scenes/RequiredScenarioTests.cs` (1–3 are in
  `Wheelie/BalancePointModelTests`, 15 in `Progression/SaveSerializerTests`), so
  `Tools/CoreTests/test.sh --filter Name~Traffic_MergeCompletesBeforeTaperEnd` and the like find them. Where the
  shipped model words a row differently the test says so in a comment: the lean response window (0.45–0.60 s) is
  timed as a step to a 45° target at the 100 Hz step, and the Handling Tier 3 comparison as a full-steer flick at
  1 ms; the follow gap is compared to `t_follow · v` after subtracting the IDM standstill distance; the threat decay
  is that of the deficit meter (the shipped time-pressure baseline never decays by design).
* The same fixture runs the rest of the test scene: every steering scenario starts on the skid pad, stays on it
  and never ends against a solid object (Cornering 100 is ridden out and measures a steady lean); `RunAll` produces
  twelve results with only the collision scenario hitting anything, and leaves no wall and dry weather behind; the
  wet state is registered exactly while a wet scenario runs; the wall stands only during its scenario; the track is
  built in pieces with the pad clear of it, level with the road and asphalt for the tyres; reference assists ignore
  the saved ones and the applier is restored afterwards.
* `GameplayBootstrapTests` (PlayMode): besides the launch test, the off-road rule on a city street segment: both
  oncoming lanes and the centre line accumulate no off-road time; 20 m beyond the carriageway raises one
  `Crashed(Fall)` after the grace period and the run director ends the run as a crash; below the floor is immediate.
* `SceneBootstrapIntegrationTests` (PlayMode): the menu's showcase bike is built once and the camera keeps orbiting,
  saved v-sync / frame cap survive a scene bootstrap, a gameplay scene without the camera subsystem has exactly one
  audio listener (on the bike), traffic takes the road's taper length, the boot scene applies the saved plan and
  master volume, the shop registers its service and shows a newly equipped helmet on the rider, a run starts in the
  conditions the player picked (and the roll does not depend on what is overridden), and the motion blur binder
  either drives a volume with post-processing following the setting or hands over to the speed lines.
* All three fixtures tear down through `SceneTestUtil.DestroyScene` with `DestroyImmediate`. `Object.Destroy` takes
  effect at the end of the frame, and the next SetUp runs in the same frame: its new `SaveSystem` would find the
  dying one registered and destroy itself, the next bootstrap would bind to the dying instance, and the dying
  scene's listeners would still hear the next test's run events.

### MotionBlurVolumeBinder

`maxIntensity` (1), `clamp` (0.05 screen fraction), `quality` (0–2), `volumePriority` (10), `disableBelow` (0.005),
`managePostProcessing` (on: the post-processing pass runs only while blur is allowed).

## 3. Limitations

* Unity was not available: the five scene files, the URP assets (including the global settings asset and the Always
  Included Shaders entries), the Editor assembly and all PlayMode tests (including `GameplayBootstrapTests`,
  `SceneBootstrapIntegrationTests` and the scenario-16 gate `Bike_RidesUprightAndWheeliesInScene`) are compile-checked
  or hand-written but have never executed in the editor. The scenario-16 limits are the design's; the Core
  simulators put the stock bike inside them (2.97 s, about 39 m), but the first run in Unity may show that the
  WheelCollider bike needs re-tuning to pass, which is what the gate is for.
  The editor menu items (`Rebuild Scenes`, `Regenerate URP Assets`) exist precisely as the recovery path if the
  hand-written YAML is rejected.
* The URP assets omit the renderer's shader references and rely on URP's editor-side `ResourceReloader` to fill them;
  the `postProcessData` GUID is the package's well-known one but is unverified against URP 17.0.3 in this environment.
* `MotionBlurVolumeBinder` and the URP branch of `AssetGenerator` are compiled by the dotnet check against
  `Tools/CompileCheck/UrpShim/UrpShim.cs`, a hand-copied slice of the URP 17 API, and the editor code against a
  2021.1 `UnityEditor.dll`: that catches wrong members and accessibility (the internal `supportsSoftShadows` setter
  fails there), but it is only as accurate as the copy and says nothing about behaviour.
* The showcase bike in the menu and the shop registers as `IPlayerMotorcycle` like any `MotorcycleController`; it is
  kinematic and disabled, so systems that follow the player see a parked bike.
* The ScenarioRunner's live readout allocates one short string per refresh (5 Hz, only while a scenario runs) and one
  headline per completed scenario; list/console labels are only reassigned when their text changes.
* Scenarios reset through `MotorcycleController.ResetTo`, `CrashSystem.ResetState` and `WheelieSystem.ResetState`; the
  ragdoll is re-mounted in place but keeps whatever joint drift the previous crash left until the next remount, and the
  `BikeDamageVisual` (not added in the test scene) would keep its deformation.
* `ScenarioWeather` replaces the registered `IWeatherState` for wet scenarios; other systems that cached the
  `WeatherSystem` reference (sky, fog) keep showing dry weather, which is intentional for a tuning scene.
* `GameplayBootstrap` respawn logic ends the run when the bike falls (design §2.4); there is no mid-run respawn,
  matching the design's "single unbroken attempt".
* `AssetGenerator` writes the catalogue and bindings under `Assets/Resources` (not `Assets/Data`) because the runtime
  probes them with `Resources.Load`; the per-bike `BikeSpecAsset`s live under `Assets/Data/Bikes`.
* No player has been built. The variant templates, the panel settings asset and the fog stripping mode follow
  Unity's documented rules (variants of materials in the build are kept; objects under Resources are in the build;
  automatic fog stripping looks at scene files), but which hidden shader fields a `PanelSettings` carries differs
  between editor versions and the URP material validation on import is version dependent. The generator logs what
  it produced; one development build should confirm that menus draw, nothing is pink and fog is visible. A runtime
  material that enables a keyword no template has (a new factory in another area) would lose that variant in a
  build: add a template in `AssetGenerator.BuildVariantTemplates`.
* The generated build support assets are not committed, so the first build of a fresh clone writes new files under
  `Assets/Resources`; commit them afterwards.
* `Skybox/Procedural` in Always Included Shaders is builtin fileID 106, written by hand; the preprocessor adds the
  shader found by name if that entry does not resolve.
* The free-ride buttons live in the Garage's NEXT RUN panel (a row of two buttons under the assist toggles). The
  panel has no scroll view and its height was estimated, not seen: if the row is clipped at 1080p, reduce the
  Garage's `fontSize` or move the row.
* Past the end of the tail the road generator continues with its seeded procedural plan, as it always did. Nothing
  keeps that continuation away from the test track or the skid pad; it only exists once a rider has gone more than
  four kilometres along the track by hand.
* The skid pad's "asphalt" is the `SkidPadRoad` decorator's answer to `IRoadNetwork.Sample`. Code that asks
  `IWeatherState.SurfaceAt` instead (which re-derives the surface from the sample's lateral offset) still hears
  concrete there; the bike does not use that path while a road is registered.
