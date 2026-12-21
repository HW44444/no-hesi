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
                                 BikeShowcase on a turntable (rebuilt on ShopService.Changed), OrbitCamera, UiRoot + ShopController
Gameplay    GameplayBootstrap    see below
PhysicsTest PhysicsTestBootstrap flat straight + loop (PhysicsTestTrack plan), stock bike + Wheelie + Crash, audio, RiderCamera,
                                 HUD, ScenarioRunner (ScenarioRunnerModel + ScenarioBoard)
```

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

### GameplayBootstrap order

1. `BootstrapUtil.EnsureSave()` (finds/creates the persistent `SaveSystem`, loads, re-arms its RunEnded listener that
   `BootstrapBase.OnDestroy`'s `RunEvents.ClearAll()` dropped in the previous scene), then the saved display settings.
2. `LegacyInputSource` with the `InputBindings` from Resources (code default otherwise) and the saved sensitivity.
3. Conditions: `SeededRoller(seed)` rolls time of day and weather through `WeightedChoice` from the Inspector weights
   (day/sunset/night/sunrise, clear/overcast/rain) and derives per-system seeds; `WeatherSystem` configured before `Awake`.
4. `RoadNetwork` (`autoTrackPlayer` off when the PlayerTracker streams), `CityGenerator`, `RainEffects`.
5. Bike: `MotorcycleBuilder.Build(CurrentBikeProvider.GetSelectedSpec())`, `ResetTo` at road distance 0 in the
   rightmost lane at 60 km/h, then `WheelieSystem`, `CrashSystem` (creates and mounts the `RiderRagdoll`),
   `BikeDamageVisual`, `AudioRig.Create(bike)` (engine/bike audio on the bike, world/police/crash audio on "Audio").
6. `TrafficManager` (its `laneDropTaperM` is copied from the road's `taperLengthM`, so an Inspector change on the
   road cannot desynchronise the lane-drop handling) + `NearMissDetector` + `LaneSplitDetector`.
7. `RunDirector` (`autoStart` off), `PoliceSystem`, `DifficultyApplier`.
8. `RiderCamera` on its own Camera (builds HelmetOverlay, MotionBlurDriver, MinimapCamera) + `MotionBlurVolumeBinder`,
   then `BootstrapUtil.EnsureAudioListener(bike)`: the audio rig of step 5 was created before any camera existed, so
   the listener is settled here (the rider camera's own, else the main camera, else the bike when `enableCamera` is
   off). The physics test scene does the same.
9. `UiRoot` + `HudController` + `PauseMenuController` + `RunSummaryController`.
10. `PlayerTracker` (road streaming + world bounds).
11. `Start()` → `RunDirector.StartRun()` once every component has been through Awake/OnEnable.

`PlayerTracker` (order -255) samples the road at the bike every frame, calls `EnsureGenerated(d + aheadM)` and
`ReleaseBefore(d - behindM)`, and feeds `WorldBoundsModel` (Core): below `floorY` → immediate `Crashed(Fall)`, off the
carriageway (lateral offset beyond half width + margin, or more than `maxHeightAboveRoadM` above/below the surface)
for longer than `offRoadGraceS` → `Crashed(Fall)`; both call `MotorcycleController.SetCrashed(true)` so the
RunDirector ends the run through its usual crash path.

### Core classes

| Class | Purpose | Tests |
|---|---|---|
| `DisplaySettings` / `DisplaySettingsPlan` | saved settings → quality level, vsync, frame cap, master volume | `DisplaySettingsTests` |
| `WeightedChoice` / `SeededRoller` | deterministic weighted rolls and derived seeds | `WeightedChoiceTests` |
| `OrbitCameraModel` | frame-rate independent orbit + bob for the showcase cameras | `OrbitCameraModelTests` |
| `WorldBoundsModel` | fall / off-road verdict with grace timer and latch | `WorldBoundsModelTests` |
| `PhysicsTestTrack` | injected RoadNetwork plan: straight, eased constant-radius loop, tail; curvature cap | `PhysicsTestTrackTests` |
| `ScenarioCatalog` / `ScenarioThresholds` | the twelve scenarios, their targets and pass thresholds | `ScenarioRunnerModelTests` |
| `ScenarioRunnerModel` | per-step script + measurement + verdict + headline of one scenario | `ScenarioRunnerModelTests` |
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

`ProjectSettings/GraphicsSettings.asset` lists the shaders that code-created materials look up by name under Always
Included Shaders: URP Lit, Simple Lit, Unlit, Particles/Unlit, Particles/Lit (by package GUID) and the builtin
`Skybox/Procedural`, next to the builtin defaults. Nothing else in the project references them, so without these
entries a plain File > Build would strip them.

Editor assembly (`NoHesi.Editor`, compile-checked by `Tools/CompileCheck/NoHesi.Editor.csproj` against a
`UnityEditor.dll` reference and the URP API shim, with `UNITY_RENDER_PIPELINE_UNIVERSAL` defined):

* **No Hesi/Generate Catalog Assets** – `BikeSpecAsset` per `BikeCatalog` bike under `Assets/Data/Bikes`, `CatalogAsset`
  at `Assets/Resources/NoHesiCatalog.asset`, default `InputBindings` at `Assets/Resources/InputBindings.asset`
  (the runtime probes both by name; existing assets are updated in place so GUIDs survive).
* **No Hesi/Rebuild Scenes** – recreates the five scenes with `EditorSceneManager` and sets `EditorBuildSettings.scenes`.
* **No Hesi/Regenerate URP Assets** – rebuilds the pipeline assets through `UniversalRenderPipelineAsset.Create` (URP only).
  Soft shadows are written through the serialized field `m_SoftShadowsSupported`, because the `supportsSoftShadows`
  setter is internal in current URP.
* **No Hesi/Register Always Included Shaders** – adds the shaders code-created materials find by name to GraphicsSettings
  (those of `AssetGenerator.RequiredShaders` that exist and are not listed yet, which with the committed asset is
  none; the built-in fallbacks `Standard`, `Unlit/*`, `Particles/Standard Unlit` only when the URP shaders are absent,
  since Always Included compiles every variant of a shader into the player). `AlwaysIncludedShadersPreprocessor`
  (`IPreprocessBuildWithReport`) runs it before every player build, so File > Build and direct
  `BuildPipeline.BuildPlayer` calls are covered as well as `BuildScript`.
* **No Hesi/Build/…** – `BuildScript.BuildWindows/BuildLinux/BuildMac` (`-executeMethod` friendly), output `Builds/<Platform>/NoHesi`.

### Motion blur binding

`MotionBlurVolumeBinder` sits on the RiderCamera object. Inside Unity with URP (`UNITY_RENDER_PIPELINE_UNIVERSAL`
defined by the `NoHesi.Scenes` asmdef's `versionDefines`) it creates a global `Volume` with a `MotionBlur` override
(CameraOnly mode), enables post-processing on the camera's `UniversalAdditionalCameraData`, and copies
`MotionBlurDriver.Current × maxIntensity` into the override every `LateUpdate` (disabling the override below
`disableBelow`). Without the define it is an empty component (`IsBound == false`).

### Physics test scene

`PhysicsTestBootstrap` builds the `PhysicsTestTrack` plan into a `RoadNetwork` whose `keepBehindM` exceeds the track
length so nothing is released when a scenario teleports the bike back to the start. `RoadNetwork.Awake` would
otherwise plan and build `initialAheadM` of its seeded procedural road before the plan is injected, so the bootstrap
configures it with an `initialAheadM` of negative infinity (a request behind the start of the centreline appends no
segment and builds no mesh) and sets the real value (`initialBuildAheadM`, 600 m) just before `SetPlan`, which then
does the one and only build. `ScenarioRunner` (order 40, after
the controller's FixedUpdate at -100 and before the WheelieSystem at 50) owns a `ScriptedInputSource`: on `Run(kind)` it
aborts any running script, resets the crash system (friction, mass, ragdoll remount), `ResetTo`s the bike at the start
pose with the scenario's start speed, resets the wheelie state, swaps in a `ScenarioWeather` (fully wet, grip 0.62) for
wet scenarios and places the wall for the collision scenario, waits `settleBeforeStartS`, then feeds
`ScenarioRunnerModel.Step` the telemetry every physics step and writes the returned `RiderInput` to the scripted
source. On completion the result goes to the `ScenarioBoard` (console + markers), to `Debug.Log`, and the next queued
scenario starts after `pauseBetweenRunsS`; when idle the bike is handed back to `GameServices.Input`.

## 2. Tuning guide

### GameplayBootstrap

| Field | Meaning | Typical |
|---|---|---|
| `seed` | run seed (0 = time-derived); fixes road, city, weather, traffic and police | 0 in play, fixed in tests |
| `fixedTimestep` | `Time.fixedDeltaTime` | 0.01 |
| `startSpeedKmh`, `startLane`, `startDistanceM` | spawn pose (design: 60 km/h, rightmost lane, distance 0) | 60, -1, 0 |
| `timeOfDayWeights` / `weatherWeights` | relative weights of the four presets / three weathers | 1,1.5,1.2,0.8 / 2,1,1 |
| `rainStrengthMin/Max`, `forceTimeOfDay`, `forceWeather`, `autoWeather` | rain roll range and overrides | 0.4–1, off, off, on |
| `enableCity … enablePlayerTracker` | one toggle per subsystem | all on |
| `streamAheadM` / `streamBehindM` | road guaranteed ahead / released behind | 800 / 300 |
| `floorY` | altitude that counts as falling off the world | -50 |
| `prewarmVehicles` / `maxVehicles` | traffic pool | 60 / 120 |

### PlayerTracker

`aheadM`/`behindM` as above; `offRoadGraceS` 3 s (design §2.4), `offRoadMarginM` 4 m of shoulder,
`maxHeightAboveRoadM` 6 m (bridges have their own road sample, so this only triggers when the bike leaves the deck),
`fellMessage` toast text, `endRunOnFall`/`offRoadRule` toggles.

### BootBootstrap

`nextScene` ("MainMenu"), `framesBeforeLoad` (1: let the splash camera render), `applyDisplaySettings`,
`applyAudioSettings`, `warmAudioClips` (synthesises every clip once so the gameplay scene has no hitch).

### MainMenuBootstrap / ShopBootstrap / OrbitCamera

Backdrop seed, road length (320 m), bike lane, time of day; orbit radius (7.5 / 5.5 m), height (2.2 / 1.6 m), rate
(6 deg/s; 0 in the shop where the bike turns on a 12 deg/s turntable instead), bob amplitude/period (0.35 m / 16 s),
look height (0.75 m).

### PhysicsTestBootstrap

| Field | Meaning | Typical |
|---|---|---|
| `straightLengthM` | flat straight before the loop | 3000 |
| `initialBuildAheadM` | track meshes built immediately ahead of the start pose; the rest streams in | 600 |
| `loopRadiusM`, `loopTurnDeg`, `tailStraightM` | loop geometry (radius is raised to the curvature cap if needed) | 320, 270, 600 |
| `lanes` | lanes per direction | 3 |
| `bikeId`, `stockSpec` | which bike, with or without the save's upgrades | "", true |
| `enableWheelie/Crash/Camera/Hud/Audio/ScenarioRunner` | subsystem toggles | all on |

### ScenarioRunner

| Field | Meaning | Typical |
|---|---|---|
| `thresholds` | every pass threshold and script gain (`ScenarioThresholds`) | design §16 defaults |
| `settleBeforeStartS` | suspension settle after a reset before the script starts | 0.3 |
| `pauseBetweenRunsS` | gap between queued scenarios | 1.5 |
| `manualControlWhenIdle` | hand the bike back to the keyboard between scenarios | on |
| `startDistanceM`, `startLane`, `startLiftM` | reset pose | 0, -2 (centre), 0.02 |
| `wetGripMultiplier`, `wetWetness` | the wet state registered for wet scenarios | 0.62, 1 |
| `wallWidthM/HeightM/ThicknessM` | collision wall (1 m high so the frame hits it and the rider flies over) | 14, 1, 1 |
| `runKey … togglePanelKey` | keyboard shortcuts | Return, F5, Backspace, PageUp/Down, F1 |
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
* `SceneBootstrapIntegrationTests` (PlayMode): the menu's showcase bike is built once and the camera keeps orbiting,
  saved v-sync / frame cap survive a scene bootstrap, a gameplay scene without the camera subsystem has exactly one
  audio listener (on the bike), and traffic takes the road's taper length.

### MotionBlurVolumeBinder

`maxIntensity` (1), `clamp` (0.05 screen fraction), `quality` (0–2), `volumePriority` (10), `disableBelow` (0.005).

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
* The Always Included Shaders entries were written by hand: the URP shader GUIDs are the package's (taken from the
  6000.0 Graphics repository) and `Skybox/Procedural` is builtin fileID 106. If a URP update moved a shader, its
  entry would become a missing reference and the build preprocessor would add the shader found by name.
* Always Included Shaders compiles every variant of the URP shaders into a player build (that is what lets
  code-created materials switch keywords such as emission at runtime), which makes the first build slow.
