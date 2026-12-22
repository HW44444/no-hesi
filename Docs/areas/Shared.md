# Shared area

The types every other area builds on: `Assets/Scripts/Core/Shared`, `Assets/Scripts/Runtime/Shared`, the tests in
`Assets/Tests/EditMode/Shared` and `Assets/Tests/PlayMode/Shared`, `ProjectSettings/*.asset` and
`Packages/manifest.json`. `Docs/architecture.md` section 4 lists the types; this file is the contract behind them:
who may call what, how long things live and which numbers are tunable.

## 1. Input

Pipeline: `ProjectSettings/InputManager.asset` + `InputBindings` → `LegacyInputSource.Update` (raw device state) →
Core `InputShaper` (ramps, dead zones, curve) and `AxisButton` (axes used as buttons) → `RiderInput` →
`IRiderInputSource.Current` / `Read()`.

### Default bindings (design §3.1)

| Action | Keyboard | Gamepad | Input Manager axis / button |
|---|---|---|---|
| Throttle | `W` | Right trigger | `JoyThrottle` (10th axis) |
| Front brake | `Space` | Left trigger | `JoyBrake` (9th axis) |
| Rear brake | `S`, also `Left Shift` | LB | button 4 |
| Steer | `A` / `D`, also `Left` / `Right` | Left stick X | `JoyAxis1` |
| Rider weight forward / back | `Up` / `Down` | Left stick Y | `RiderWeight` (2nd axis, inverted: up = +1) |
| Shift up / down | `E` / `Q` | RB / X | buttons 5 / 2 |
| Clutch | `Left Ctrl` | - | |
| Camera | `C` | Y | button 3 |
| Wheelie assist | `V` | D-pad up | `JoyAxis7` |
| Look back (hold) | `Tab` | Right stick click | button 9 |
| Units | `U` | D-pad down | `-JoyAxis7` |
| Pause / Restart | `Esc` / `R` | Start / Back | buttons 7 / 6 |

Numbers are for XInput pads on Windows; other drivers and platforms number axes differently, which is what the
capture screen is for. `Left Shift` and the `Left` / `Right` arrows are fixed alternates: they are not shown in
Settings and give way when the player binds that key to an action.

* **A gamepad action must never use an axis name that also has keys.** Unity merges Input Manager entries of the same
  name, and `Horizontal` / `Vertical` exist twice (keys and stick). They are for `UiNavigation` only. A rider action on
  one of them is driven by A/D past the bindings and the ramps. `InputManagerAssetTests` parses the asset and fails on
  it.
* `JoyAxis1` to `JoyAxis10` are the raw axes the capture screen binds. A leading `-` in a binding inverts an axis.
* Saved rebinds are text (`BindingText`): `"w"`, `"button:4"`, `"axis:-JoyAxis5"`. A save lists only what the player
  changed. When a saved key collides with the default of an unlisted action, `ApplyOverrides` swaps that action onto the
  freed key, or unbinds it if there is none.
* An `Assets/Resources/InputBindings.asset` generated before the defaults changed keeps its old values. Delete it and run
  **No Hesi > Generate Catalog Assets** again.

### Feel (Inspector fields of `InputBindings`)

| Field | Default | Effect |
|---|---|---|
| `keyboardSteerRiseS` / `keyboardSteerFallS` | 0.333 / 0.167 s | 3 and 6 units/s: a tap is a small countersteer impulse |
| `keyboardThrottleRiseS` / `keyboardThrottleFallS` | 0.25 / 0.1 s | a short tap is a measured blip |
| `keyboardBrakeRiseS` / `keyboardBrakeFallS` | 0.15 / 0.1 s | brake keys and the LB button |
| `keyboardWeightRiseS` | 0.08 s | short on purpose: the body's travel time is the Wheelie area's rider shift time |
| `gamepadDeadzone` / `triggerDeadzone` | 0.12 / 0.05 | per axis, remaining travel rescaled to 0..1 |
| `steerCurvePower` | 1.6 | `sign(s)·abs(s)^power`, stick only |
| `axisButtonThreshold` / `axisButtonHysteresis` | 0.5 / 0.15 | press level of an axis used as a button, and how far it must come back to release |

Keys ramp in their own state and pads are not smoothed at all; each output is the larger request of the two. Letting go
of a trigger or the weight stick therefore takes effect in the same frame, also when a key was used before. The first
sample of an axis bound as a button is its resting state, never a press: this covers triggers that rest past the
threshold and a d-pad still held from the capture that bound it. `LegacyInputSource.maxFrameStepS` (0.1 s) caps how far a
hitch can advance a ramp.

### Read and Current

One-shot buttons (shift, camera, assist, units, pause, restart) are latched when pressed and stay set until a `Read()`.

* `Read()` delivers and clears them. The `MotorcycleController` calls it once per physics step. While the game is paused
  no step runs, so the owner of the pause (`RunDirector`, or `PauseMenuController` without a director) calls it from
  `Update`, and `PauseMenuController.Resume` calls it once to drop the press that closed the menu. Nobody else may call
  it: a second reader swallows presses meant for the bike.
* `Current` only looks. A press can show there for several frames, so callers detect the rising edge.
* Disabling the source, or `inputEnabled = false`, releases every axis and drops pending presses.
* `ScriptedInputSource` follows the same rules for tests and the scenario runner.

## 2. Services and events

* **`GameServices`**: register in `Awake`, unregister in `OnDestroy`, resolve lazily and tolerate null. The registry is
  not cleared on a scene change. A Unity object destroyed without unregistering reads as not registered. `Require` throws
  and is for code that cannot run without the service.
* **`RunEvents`**: subscribe in `OnEnable`, unsubscribe in `OnDisable`. Nothing clears the events on a scene change, so the
  `SaveSystem` (DontDestroyOnLoad) stays subscribed and credits the run in every scene. `ClearAll` is for test tear-down
  and runs once at the start of a play session (`GameServices.ResetForPlaySession`, which covers Enter Play Mode without a
  domain reload).
* **Delivery**: handlers run in subscription order, and one that throws does not stop the others. The exception goes to
  `RunEvents.HandlerFailed` (the Unity console at runtime; plain dotnet tests get it rethrown after the raise). Raising
  does not allocate.
* **`BootstrapBase`** runs `Build()` in `Awake` and does nothing on destroy.

## 3. Data

* **`BikeSpec`**: the defaults are the fallback bike of every system that gets no spec, and are one coherent bike: listed
  power (188 hp), top speed (293 km/h) and balance point (48°) follow from the curve, the drag and the geometry.
  `MathUtilTests` pins that, so change the physical and the display numbers together. `rakeDeg`, `trailM` and
  `SurfaceState.Roughness` are descriptive: no model reads them.
* **`RunSummary`**: `bestCombo` is the longest near-miss / lane-split chain; `crashSpeedMs` and `crashObjectTag` describe
  the crash that ended the run and feed the summary's cause line. `PlayerStats.bestMoney` and `bestNearMissCombo` are the
  matching personal bests. Fields are only ever appended.
* **`Curve`**: piecewise linear, clamped at the ends; two keys with the same x make a step.
* **`MathUtil.Damp` / `SmoothDamp`** leave value and velocity alone when dt is 0 (paused).

## 4. Layers, tags, primitives, project settings

| Layer | Index | Mask that contains it |
|---|---|---|
| Default | 0 | `GroundMask`, `CollidableMask` |
| Bike / Rider | 3 / 6 | none |
| Road | 7 | `GroundMask`, `CollidableMask` |
| Traffic / Police | 8 / 9 | `VehicleMask`, `CollidableMask` |
| Environment | 10 | `GroundMask`, `CollidableMask` |
| Minimap | 11 | none |

The collision matrix leaves every pair on; the masks only filter queries. Tags: `Player` (built in), `Traffic`,
`Police`, `Road`, `Rider`.

* **`PrimitiveFactory`**: `Lit` and `Emissive` materials are shared per full parameter set, so never modify one. A primitive
  made with `collider = false` has its collider disabled at once and destroyed later in the frame; Unity's deferred
  `Destroy` alone would leave it live for the next physics step.
* **Scripting backend** is Mono with stripping off, so the three desktop targets build from one machine with the regular
  build support modules. IL2CPP needs its own module and toolchain per target.

## 5. Tests

EditMode: `InputShaperTests` (ramps, dead zones, source mixing, `AxisButton`), `InputManagerAssetTests` (the axis table),
`BindingTextTests`, `RunEventsTests`, `SharedSchemaTests`, `MathUtilTests` (maths, `Curve`, `Units`, `BikeSpec`,
`RiderInput`). PlayMode (compile-checked here, run in Unity): `SharedPlayTests` covers the binding table and its save round
trip, the latch, `GameServices`, event lifetime across a bootstrap teardown, layers and tags, and `PrimitiveFactory`.

## 6. Limitations

* Legacy Input Manager only. It cannot tell pads apart, has no vibration API, and one key plus one pad control per action
  is all that can be rebound.
* An action left unbound by a rebind is not stored as such (an empty value means "use the default"), so it can come back on
  its default key after a restart.
* The held keys and pad axes themselves cannot be simulated in a test; `LegacyInputSource` is tested through its Core parts.
