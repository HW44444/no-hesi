# No Hesi – Architecture & Engineering Contract

This document is the binding contract between the subsystems. Read it before touching code.
`Docs/design.md` says *what* the game is; this file says *how* the code is organised.

## 1. Assemblies and folders

| Assembly | Folder | References | Rules |
|---|---|---|---|
| `NoHesi.Core` | `Assets/Scripts/Core/<Area>/` | nothing (no UnityEngine) | Pure C# simulation models, decision logic, economy, save schema. Deterministic, allocation-free in hot paths, unit-tested. |
| `NoHesi.Runtime` | `Assets/Scripts/Runtime/<Area>/` | Core, UnityEngine | MonoBehaviours, ScriptableObjects, procedural builders. Applies Core models through Unity physics/rendering/audio. |
| `NoHesi.Scenes` | `Assets/Scripts/Runtime/Scenes/` | Core, Runtime, URP | Scene bootstraps and the URP volume binding. A separate assembly on top of `NoHesi.Runtime`: nothing in `NoHesi.Runtime` may reference it. |
| `NoHesi.Editor` | `Assets/Scripts/Editor/` | Core, Runtime, Scenes, URP, UnityEditor | Menu items that generate assets/scenes, build script, build preprocessor. Compile-checked against a `UnityEditor.dll` reference (2021.1) and the URP API shim. |
| `NoHesi.Tests.EditMode` | `Assets/Tests/EditMode/<Area>/` | Core, NUnit | Engine-independent tests. Run in Unity **and** with `Tools/CoreTests/test.sh` (dotnet). |
| `NoHesi.Tests.PlayMode` | `Assets/Tests/PlayMode/<Area>/` | Core, Runtime, UnityEngine.TestTools | Scene-level physics tests (`[UnityTest]` coroutines). Compile-checked here, executed in Unity. |

Areas (one owner each): `Shared`, `Physics`, `Wheelie`, `Crash`, `Traffic`, `Environment`, `Police`, `Camera`, `UI`, `Audio`, `Progression`, `Scenes`.
Create files only inside your own area folders (plus the matching test folders). Never edit another area's files; if you need something from another area that is missing, code against the interfaces in `Runtime/Shared/Contracts.cs`, add a *new* file in your own folder, and note the gap in your report.

## 2. Verification loop (mandatory)

```bash
Tools/CompileCheck/compile.sh                # full compile against real UnityEngine reference assemblies: Core, Runtime, Scenes, Editor, PlayMode tests
Tools/CompileCheck/compile.sh Physics        # Core + Runtime/Shared + the listed areas and the areas their code needs (use while others are mid-edit)
Tools/CoreTests/test.sh                      # all EditMode tests under dotnet + NUnit
Tools/CoreTests/test.sh --filter Name~Wheelie
```
* Both scripts take a lock; concurrent callers wait. Builds take 5–20 s.
* `warning CS` lines are printed: fix the ones in your files.
* If the full build fails only in another area's files, use the area build to verify yours and move on.
* The compile check mirrors the assembly definitions: `Runtime/Scenes` is compiled as its own `NoHesi.Scenes` assembly after `NoHesi.Runtime` (so a Runtime → Scenes reference fails here as it does in Unity), and `NoHesi.Scenes` / `NoHesi.Editor` are compiled with `UNITY_RENDER_PIPELINE_UNIVERSAL` against `Tools/CompileCheck/UrpShim/UrpShim.cs`, a member-for-member copy (same accessibility) of the few URP 17 / Core RP members those two assemblies use. `compile.sh Scenes` / `compile.sh Editor` build them on their own. Before using another URP member there, add it to the shim from the package source.
* Unity-package APIs that are NOT available to the compile check (and therefore must not be used): Input System package, TextMeshPro, Cinemachine, Addressables, and the URP C# API (`UnityEngine.Rendering.Universal`, Core RP `Volume`) anywhere outside `NoHesi.Scenes` / `NoHesi.Editor`. UI Toolkit (`UnityEngine.UIElements`), Particle systems, Audio, WheelCollider, ragdoll joints, `UnityEngine.Rendering` (engine types only), `RenderSettings`, `Light`, `LineRenderer`, `TrailRenderer`, `LOD Group` are available.
* Never ship compile-check shims into `Assets/`.

## 3. Runtime conventions

* **Every tunable is an Inspector field** with a `[Tooltip]` and sensible default. Group with `[Header]`.
* **No allocations in `FixedUpdate`/`Update`** after warm-up: pre-size lists, cache components, use `NonAlloc` physics queries, avoid LINQ, strings, closures.
* **Physics in `FixedUpdate` (100 Hz, `Time.fixedDeltaTime = 0.01`)**, presentation in `Update`/`LateUpdate`.
* Every script lives in `namespace NoHesi` (Runtime) / `NoHesi.Core` (Core) / `NoHesi.Tests…` (tests); sub-namespaces by area are fine (`NoHesi.Traffic`).
* No `TODO`, no stubs, no `NotImplementedException`. If something cannot be done, implement the functional alternative and document it in your report.
* Scenes are **built procedurally by a bootstrap** (`BootstrapBase` subclass) – no hand-wired inspector references in scene files. Every object a system needs is created in code from `PrimitiveFactory` primitives or generated meshes. Visual art is therefore replaceable in one place.
* Materials: `PrimitiveFactory.Lit(color)` / `Emissive(color)`. Shader found by name (URP Lit, fallback Standard).
* Layers/tags: use `Layers` and `Tags` constants (`Runtime/Shared/Layers.cs`). Bike=3, Rider=6, Road=7, Traffic=8, Police=9, Environment=10, Minimap=11. Slots 3, 6 and 7 are Unity's reserved "Builtin Layer" slots: the Tags & Layers inspector shows them read-only, so their names exist only in `ProjectSettings/TagManager.asset` and can only be changed by editing that YAML (`LayerMask.LayerToName` honours them). `Player` is a builtin Unity tag and is therefore not listed among the custom tags there.
* Services: register concrete systems in `Awake` with `GameServices.Register<IFoo>(this)`; unregister in `OnDestroy`. Resolve lazily (`GameServices.Road`), and tolerate `null` (tests may run a subsystem alone).
* Events: raise through `NoHesi.Core.RunEvents`. Subscribe in `OnEnable`, unsubscribe in `OnDisable`: nothing clears the events on a scene change (lifetime and delivery rules in `Docs/areas/Shared.md`).
* Units are SI everywhere; convert only in UI via `Units`.
* Keep MonoBehaviours thin: decision/maths lives in a Core class that the MonoBehaviour feeds and applies. That Core class gets EditMode tests.

## 4. Shared types (already implemented in `Shared/`)

Core: `MathUtil`, `Curve`, `Units`, `RiderInput`, `BikeSpec` (+`EngineTorque`, ratios), `MotorcycleTelemetry`, `RunSummary`, `CrashInfo`, `NearMissInfo`, `LaneSplitInfo`, `WheelieResult`, `RunEvents`, `SurfaceState`/`SurfaceType`, `GameSettingsData` (+`BindingOverride`, `RainQuality`), `BindingText`, `InputShaper` (+`InputFeel`, `RawControls`, `AxisButton`, `InputAxes`), `SaveData`/`LastRunData`/`BikeUpgradeState`/`PlayerStats`/`UpgradeCategory`/`GearSlot`, `ISimModel`.

Runtime: `GameServices`, `IRiderInputSource` (+`LegacyInputSource`, `ScriptedInputSource`, `InputBindings`), `IRoadNetwork`/`RoadSample`/`RoadEvent`, `IWeatherState`/`WeatherKind`/`TimeOfDayPreset`, `IPlayerMotorcycle`, `IRunClock`, `ISaveService`, `Layers`/`Tags`, `PrimitiveFactory`, `BootstrapBase`.

You may extend `BikeSpec`, `MotorcycleTelemetry`, `RunSummary` and the info structs by **adding** fields (never renaming/removing). Keep additions documented with a comment.

## 5. Area responsibilities and public surface

### Physics (`Runtime/Physics`, `Core/Physics`)
`MotorcycleController : MonoBehaviour, IPlayerMotorcycle` – the bike. Builds its own rigidbody hierarchy procedurally via `MotorcycleBuilder.Build(spec, parent)` (frame rigidbody, two `WheelCollider`s, visual meshes, rider attach point). Public API:
* `BikeSpec Spec`, `MotorcycleTelemetry Telemetry`, `Rigidbody Body`, `Transform RiderAnchor`, `WheelCollider FrontWheel/RearWheel`.
* `void SetInputSource(IRiderInputSource)` (defaults to `GameServices.Input`).
* `void ResetTo(Vector3, Quaternion, float speedMs)`.
* `void ApplyRiderOffset(Vector3 localOffset)` – wheelie/crash systems move the centre of mass through this.
* `void AddPitchTorque(float nm)` – the single hook for an external pitch torque, applied next step (debug aids only; the wheelie assist does not use it).
* `void ApplyAssistInput(float rearBrake01, float throttleScale01)` – one-shot input shaping for the next step: the wheelie assist's rear brake and throttle cut (design §7.8).
* `void ApplyLanding(float jitterS, float speedLossFraction)` – steer jitter and speed loss of a Hard/Slam wheelie landing (design §7.6), requested by the crash system.
* `void SetBodyMass(float kg)` – rigidbody mass together with the explicit inertia tensor (crash system dropping/restoring the rider, re-spec).
* `event Action<MotorcycleTelemetry> TelemetryUpdated` (raised at the end of every controller FixedUpdate, before PhysX integrates the step).
* `void SetRideOver(bool)` – the run ended without a crash: the bike stops by itself in its lane (`PullOverModel`) and the player's controls, which now work the summary screen, are ignored.
* `void SetCrashed(bool)` – disables control/driving forces when the crash system takes over.
* `float CurrentGripMultiplier` – from `GameServices.Weather` (default 1).
Beside it `RumbleDriver` (motor values from the telemetry) and `PadVibration` (sends them to the pad in use; XInput on Windows).
Core: `EngineModel` (rpm, torque, gears, limiter, shift logic), `LeanModel` (target lean, countersteer shaping, lean torque PD with speed-dependent gains, self-righting), `TireModel` (combined-slip friction curve → `WheelFrictionCurve` values and load sensitivity), `WeightTransferModel`, `PullOverModel`.

### Wheelie (`Runtime/Wheelie`, `Core/Wheelie`)
`WheelieSystem : MonoBehaviour` sits beside the controller: tracks front-wheel lift, computes the balance point from geometry + rider offset (`BalancePointModel`), applies rider weight → `ApplyRiderOffset`, optional assist (rear brake + throttle cut as input shaping → `ApplyAssistInput`, no torque), detects loop-out (`LoopOutDetector`, design §7.5) → `RunEvents.RaiseCrashed(LoopOut)`, scores wheelies (`WheelieScorer` in Core) → `RunEvents.RaiseWheelieEnded`. Publishes `BalanceMarginDeg`/`BalancePointDeg` back into telemetry through `MotorcycleController.SetWheelieInfo(balancePointDeg, marginDeg, active)`.

### Crash (`Runtime/Crash`, `Core/Crash`)
`RiderRagdoll` (procedural capsule ragdoll with `CharacterJoint`s, attached to `RiderAnchor` by a `ConfigurableJoint`/kinematic follow while riding), `CrashSystem` (collision impulse thresholds, the mounted rider's head/torso contact sensors, extreme lean, loop-out, low-side and wheelie-landing detection; separates rider, applies impulse, raises `RunEvents.RaiseCrashed`, calls `SetCrashed(true)`), `CrashSeverity`, `CrashDetector`, `LandingModel` (Core). Also `CrashCamera` hooks are consumed by Camera area.

### Traffic (`Runtime/Traffic`, `Core/Traffic`)
`TrafficManager` (pool, spawning around the player by distance along `IRoadNetwork`, density from `IRunClock.Difficulty01`; `ReportPoliceCar` puts the police cars among the vehicles the drivers see), `TrafficVehicle` (kinematic Rigidbody moving along lanes, `TrafficBrain` Core state machine: follow/lane-change/merge/mistake, turn-signal state exposed for visuals), `VehicleArchetype` data (Core `VehicleCatalog` with the nine types), `VehicleBuilder` (primitive visuals + box collider + signal lights), `NearMissDetector` and `LaneSplitDetector` (raise `RunEvents`). Vehicles have tag `Traffic`, layer `Traffic`; the player bike collides with them physically (non-kinematic bike vs kinematic traffic → bike loses).

### Environment (`Runtime/Environment`, `Core/Environment`)
`RoadNetwork : MonoBehaviour, IRoadNetwork` (streamed procedural segments: straights, curves, elevation, lane count changes 1–4, tunnels, bridges, overpasses; mesh + `MeshCollider` on layer Road; lane markings; barriers), `CityGenerator` (buildings, neon, streetlights near the road, pooled per segment), `WeatherSystem : IWeatherState` (time of day, sky/fog/light, rain scaling with player speed, wetness, visor droplets value), `RainEffects` (particle rain, spray, visor overlay hooks for Camera/UI), `SurfaceProvider`. Core: `RoadLayoutGenerator` (seeded segment plan), `RainModel` (speed→intensity→grip curves).

### Police (`Runtime/Police`, `Core/Police`)
`RunDirector : MonoBehaviour, IRunClock` (run lifecycle: start, distance/elapsed, money accrual via Progression's `Economy`, fail conditions, run summary, restart), `PoliceSystem` (threat model from min-speed deficit, crash → immediate, its own pool of `PoliceVehicle` pursuit cars at high threat, siren/light state), `DifficultyRamp` (Core) behind `IRunClock.Difficulty01`, from which Traffic, Environment and Weather derive density, lane drops, aggressiveness and rain with their own tuning. Core: `RunRules` (minimum speed curve, grace timers), `ThreatModel`, `PursuitBrain`.

### Camera (`Runtime/Camera`)
`RiderCamera` (third/first person modes, lean follow, speed FOV, shake from suspension/crash, visor overlay toggle, look-back; first-person eye on the mounted rider's head; registers the Audio area's `ICameraViewSource`), switch on `RiderInput.CameraToggle`, motion-blur intensity exposed as a float for the URP volume (`MotionBlurDriver` that sets a static value the Scenes area wires to a Volume if present). `HelmetOverlay` (UI Toolkit visor frame + individual droplets in the `UiRoot` HUD layer; Core `VisorDropletModel`).

### UI (`Runtime/UI`, `Core/UI`)
UI Toolkit, built in code (`UIDocument` + runtime `PanelSettings` made in code, from the generated asset when it exists; no UXML or USS assets). `HudController` (speedo, gear, tach, odometer, run distance, money, minimap from `IRoadNetwork.GetCenterline`, upcoming turn, police warning, wheelie balance indicator, toasts), `MainMenuController` (Ride, Garage, Shop, Stats, Settings, Quit), `GarageController`, `StatsController`, `PauseMenuController`, `RunSummaryController`, `ShopController` (bikes/upgrades/gear; uses Progression's `ShopService`), `SettingsController` (assists, units, chill, quality preset, resolution, volumes, key and gamepad rebinding with capture). The panel theme is `Assets/Resources/UnityDefaultRuntimeTheme.tss`.

### Audio (`Runtime/Audio`, `Core/Audio`)
`ProceduralAudio` (generates AudioClips: engine layers, wind, tyre, rain, siren, impacts, slide), `EngineAudio` (real-time per-cylinder synthesis through `EngineSynthFilter`.`OnAudioFilterRead`, or an RPM/throttle/gear-driven mix of pre-rendered layers on the Low preset), `BikeAudio` (wind, tyre, suspension bumps), `WorldAudio` (traffic hum, rain), `WeatherAudio` (distance-delayed thunder, visor droplet ticks), `PoliceAudio`, `CrashAudio`. Core: `EngineSoundModel` (how rpm/throttle map to layer gains/pitches), `EngineSynth`, `WeatherAudioModel`.

### Progression (`Runtime/Progression`, `Core/Progression`)
Core: `BikeCatalog` (6 bikes as `BikeSpec`s), `UpgradeCatalog` (6 categories × 3 tiers, prices, `Apply(spec, state) → spec`), `GearCatalog`, `Economy` (money formulas, run summary computation from run stats), `SaveSerializer` (hand-written JSON writer/reader for `SaveData`, tested under dotnet), `BikeStatsCalculator` (measured numbers for the garage and shop). Runtime: `SaveSystem : ISaveService` (file IO in `Application.persistentDataPath`), `RiderAssistApplier` (saved assists → the bike), `ShopService`, ScriptableObject mirrors `BikeSpecAsset`, `CatalogAsset` with `CreateAssetMenu` + conversion to/from Core.

### Scenes (`Runtime/Scenes`, `Assets/Scenes`, `Assets/Scripts/Editor`)
Bootstraps per scene: `BootBootstrap` (loads save, applies settings, → MainMenu), `MainMenuBootstrap`, `GameplayBootstrap` (constructs road, weather, city, bike + rider + camera + wheelie + crash + traffic + police + HUD + audio and starts the run), `ShopBootstrap`, `PhysicsTestBootstrap` (flat test track + scenario runner). Scene `.unity` YAML files with one bootstrap object each. Editor: `AssetGenerator` menu (catalog assets, input bindings), `BuildScript` (`-executeMethod NoHesi.EditorTools.BuildScript.BuildWindows`). Also the PlayMode test scenarios for the 16 required tests.

## 6. Data flow per physics step

```
LegacyInputSource.Update  → RiderInput
MotorcycleController.FixedUpdate: Read() → EngineModel → drive torque to rear WheelCollider
                                          → LeanModel  → roll torque + steer angle on front WheelCollider
                                          → TireModel  → WheelFrictionCurve per wheel from load, lean, wetness
                                          → aero/rolling forces, centre of mass from WeightTransferModel + rider offset
                                          → Telemetry published (TelemetryUpdated)
WheelieSystem (after controller) : lift detection, balance point, rider offset, loop-out, scoring
CrashSystem (collision callbacks + telemetry): separation, ragdoll, RunEvents.Crashed
TrafficManager.FixedUpdate: brains → kinematic moves; detectors → RunEvents
RunDirector.FixedUpdate: distance, min speed, threat, money → RunEnded
LateUpdate: RiderCamera, HUD, Audio
```

## 7. Definition of done for an area
1. All files compile with `compile.sh` (full build or your area build), zero warnings in your files.
2. EditMode tests for every Core class (`test.sh` green). PlayMode tests for the scenario(s) your area owns from the list in `Docs/design.md` §16, written against the `PhysicsTestBootstrap` helpers or self-contained (build a flat ground plane and the bike in the test).
3. Every tunable exposed in the Inspector with a tooltip.
4. A short section appended to `Docs/areas/<Area>.md` describing the design, tuning guide and limitations.
