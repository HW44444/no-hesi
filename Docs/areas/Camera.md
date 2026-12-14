# Camera area – chase cam, helmet cam, crash cinematic, motion blur, minimap

Owner files: `Assets/Scripts/Core/Camera/`, `Assets/Scripts/Runtime/Camera/`, `Assets/Tests/EditMode/Camera/`,
`Assets/Tests/PlayMode/Camera/`.

## 1. Design

All camera decisions are made in engine-independent Core classes that work in a tiny world-space vector type
(`CamVec3`, same handedness as `Vector3`, `Cross(Up, Forward) == Right`). The `RiderCamera` MonoBehaviour only
gathers the inputs, calls `Step`, converts the resulting `CameraPose` to a `Transform`, and applies the effect values.

```
MotorcycleController.FixedUpdate → TelemetryUpdated → RiderCamera.OnTelemetry (telemetry + LastInput.CameraToggle / LookBack)
RiderCamera.LateUpdate (order 300):
    toggle        → SetMode (0.35 s blend from the current pose; mode persisted via GameServices.Save)
    crash         → IPlayerMotorcycle.IsCrashed or RunEvents.Crashed → BeginCrashView (rider bodies scanned once)
    third person  → ChaseCameraModel.Step(bike pose, velocity, lean, pitch, accel) → position / look target / roll / FOV
                    → sphere-cast from the bike against Default|Environment|Traffic|Police pulls the camera in
    first person  → FirstPersonCameraModel.Step(speed, lean, accel, suspension, look-back) → local offset + angle offsets
                    applied on top of the bike rotation at MotorcycleController.HeadAnchor
    crash view    → CrashCameraModel.Step(focus) (third person) or ride the rider "Head" body (first person)
    effects       → MotionBlurIntensity (static MotionBlurDriver.Current + events), VisorDropletAmount (IWeatherState.VisorDroplets)
                    HelmetOverlay values, background colour from WeatherSystem when RenderSettings.skybox is null
HelmetOverlay.LateUpdate (310): quad sizes from FOV/aspect, aperture narrowing, droplet alpha / UV scroll / streak
MotionBlurDriver.LateUpdate (305): speed-line particle emission when the settings disable blur
MinimapMarkers (315) / MinimapCamera (320): markers and road strip on the Minimap layer, ortho camera above the player
```

Sign conventions: the Core uses telemetry signs (lean/roll + right, pitch + nose up, yaw + right). Unity rolls LEFT for
a positive local-Z rotation and pitches DOWN for a positive local-X rotation, so `RiderCamera` applies
`AngleAxis(-roll, forward)` and `Euler(-pitch, yaw, -rollRelative)`; nothing else converts.

### ChaseCameraModel (Core)

* Ideal offset: `distance = 2.6 + 0.7·s + 0.6·w + lag`, `height = 1.05 − 0.25·s + 0.25·w`, with `s = clamp01(speed/70)`
  and `w = clamp01(pitch/45°)`; FOV smooth-steps 60° → 78° over 0–70 m/s.
* Follow: 85 % of the bike velocity is carried directly (`VelocityFeedForward`), the remaining error is closed by a
  critically damped spring with `ω = 10 + 0.8·speed` rad/s, integrated with the exact closed form
  (`CriticallyDampedSpring`: unconditionally stable, no overshoot from rest). The continuous-time lag bound is
  `2·(1−ff)·v/ω` = 0.32 m at 80 m/s; the discrete lag is at most half a frame below that. Tests verify < 0.4 m at
  10/30/55/80 m/s and that the camera stays behind the bike (dot > 0.8, 2–7 m) while accelerating and through a curve.
* Acceleration lag: `clamp(accel·0.06, −0.3, +0.6)` m, smoothed at 6 /s (design: up to 0.6 m of thrust lag).
* Roll: 35 % of the lean, smoothed at 10 /s. Look target: 0.7 m above the bike origin, ahead along the velocity by
  `clamp(speed·0.08, 0, 4)` m, yawed into the corner by `clamp(lean·0.15, ±6°)`; in a wheelie the look target rises by
  `distance·tan(0.4·pitch)` (camera pitches up with 40 % of the bike pitch).

### FirstPersonCameraModel (Core)

Pose relative to the bike frame: `LocalOffset = (shakeX, bob + shakeY, eye 0.04 m)`, `RollRelativeToBike = −0.2·lean`
(helmet roll = 100 % lean − 20 % counter-lean = 0.8·lean, so a 50° lean shows a 40° horizon), nod
`clamp(accel·0.6°, ±7°)` (braking nods forward/down), head lead `clamp(lean·0.1°, ±8°)` – both critically damped at
12 rad/s – bob kick `Δ(mean suspension compression)·(−0.4 m)` returned by an 18 rad/s spring and clamped to ±0.06 m,
shake amplitude `0 → 6 mm` smooth-stepped over 40–80 m/s from two incommensurate sines (strictly bounded), look-back
180° in 0.15 s. FOV 75° → 88° over 0–83.3 m/s.

### CrashCameraModel (Core)

`Begin(cameraPos, cameraVel, focus, fov)`: free flight with the world velocity (decay 4 /s) for 0.3 s, then a slow
18°/s orbit around the smoothed focus starting from the direction the camera already sits in (no jump), radius easing
7 → 4.5 m and FOV easing to 50° over 2.5 s, the camera carried onto the orbit by a 5 rad/s critically damped spring.
Motion blur is forced to 0 in the crash view.

Crash focus (Runtime, independent of the Crash area's types): on the first frame `IsCrashed` is true (or
`RunEvents.Crashed`), `FindObjectsByType<Rigidbody>` is called once; bodies on layer `Rider` are cached, the heaviest is
the pelvis, one whose name contains "Head" is the head. Focus = midpoint(bike centre of mass, pelvis) each frame (bike
only when no rider bodies exist). First person after a crash rides the head body (rotation smoothed at 10 /s) when it
exists, else keeps the bike's helmet view. When `IsCrashed` goes false (`ResetTo` / run restart) the chase spring is
snapped to the current position and springs back.

### Runtime components

* **`RiderCamera`** (`[RequireComponent(Camera)]`, order 300). Configures the camera (near 0.05, far 2500, HDR, Minimap
  layer culled, tag `MainCamera`, AudioListener if the scene has none), creates `HelmetOverlay`, `MotionBlurDriver`
  and (if none exists) `MinimapCamera`. Resolves the bike from `GameServices.Player` lazily (or `SetPlayer`), subscribes
  to `MotorcycleController.TelemetryUpdated` to see the one-shot `CameraToggle` that the controller consumes in
  `Read()`; without a controller it rising-edge polls `IRiderInputSource.Current`. Static surface for the UI:
  `RiderCamera.Current`, `ModeChanged`, `MotionBlurChanged`, `VisorDropletsChanged`, `CrashViewChanged`; instance:
  `Mode`, `SetMode(mode, instant)`, `ToggleMode()`, `MotionBlurIntensity`, `VisorDropletAmount`, `IsCrashView`,
  `CrashFocus`, `LookBack01`, `Overlay`, `Camera`.
* **`HelmetOverlay`** – two `Quad`s 0.12 m ahead of the camera, scaled every frame to `2·d·tan(FOV/2)·1.3` (× aspect).
  `VisorQuad`: a generated 256² RGBA elliptical vignette (transparent centre, dark edge from radius 0.58 to 0.8 of the
  quad half-size, so the dark starts at ~75 % of the view half-width and the corners are black); its scale shrinks by up
  to 8 % above 200 km/h (tunnel vision). `DropletQuad`: a generated tiling droplet mask (seeded random circles with a
  bright rim and a run-off tail), tint alpha = `VisorDropletAmount × 0.7`, UV offset scrolling downward at
  `0.06·(0.3 + 0.7·amount)` repeats/s, UV scale `1/streak` with streak `1 → 3` over 0–45 m/s so drops become streaks.
  Materials from `CameraMaterials.UnlitTransparent` (URP Unlit set to transparent → `Sprites/Default` →
  `Unlit/Transparent`; when the shader has no colour property the alpha goes through the quad's vertex colours).
  Hidden outside first person and in the crash view.
* **`MotionBlurDriver`** – `static float Current` (0..1), `static bool BlurEnabled`, `static event Changed`,
  `static Report(intensity, enabled)` called by `RiderCamera` every frame; the Scenes area copies `Current` into its
  URP Volume motion-blur override. Fallback: a camera-space (local simulation space, child of the camera) stretched
  billboard particle system emitting up to 350 lines/s between 55 and 85 m/s when `GameSettingsData.motionBlur` is off
  or the tier is Low (`speedLinesAlways` adds them on every tier). Lines spawn in a 16×9×8 m box 14 m ahead and
  stream towards the lens at 70 m/s.
* **`MinimapCamera`** – orthographic, culling mask = Minimap only, `RenderTexture` 256² (ARGB32, 16-bit depth) created
  in `Awake` and exposed as `Texture`; 150 m above the player, pitched 90° down with yaw = bike heading (smoothed at
  6 /s across the ±180° wrap) so forward is up, half-extent 110 → 420 m over 0–80 m/s, centre pushed 55 % of the
  extent ahead. `Camera.enabled` follows `GameSettingsData.showMinimap`. `MinimapCamera.Instance` prevents duplicates.
* **`MinimapMarkers`** – pools built in `Awake`: a triangle mesh for the player (rotated to the heading), 128 quads for
  `TrafficManager.Active` (manager found with `FindFirstObjectByType` once, retried every second while absent), 16
  quads for police bodies found with `Physics.OverlapSphereNonAlloc` on the Police layer within 700 m (deduplicated per
  rigidbody), and a `LineRenderer` road strip refreshed every 0.25 s from `IRoadNetwork.GetCenterline(−200, +1100 m,
  10 m)`. Everything lives on the Minimap layer at `player.y + 6 m`. No per-frame allocations.

## 2. Tuning guide

**RiderCamera**

| Field | Effect | Typical |
|---|---|---|
| `startMode` / `loadModeFromSettings` / `persistModeToSettings` | initial mode and whether it round-trips through `GameSettingsData.cameraMode` | ThirdPerson / on / on |
| `modeBlendS` | switch blend length | 0.35 s (0 = cut) |
| `nearClip`, `farClip`, `allowHdr` | camera planes; keep near ≤ 0.1 or the helmet overlay clips | 0.05 / 2500 / on |
| `collisionEnabled`, `collisionRadius`, `collisionMask`, `collisionReleaseLambda` | chase sphere-cast pull-in; release smoothing | on / 0.25 m / Default+Env+Traffic+Police / 6 |
| `chase.baseDistanceM`, `baseHeightM` | rest offset | 2.6 m / 1.05 m (design) |
| `chase.distanceGainAtSpeedM`, `heightDropAtSpeedM`, `speedRefMs` | speed reaction (saturates at `speedRefMs`) | 0.7 / 0.25 / 70 |
| `chase.fovMinDeg`, `fovMaxDeg` | FOV at rest / at `speedRefMs` | 60 / 78 |
| `chase.leanFollow`, `rollDampLambda` | camera roll fraction of lean; smoothing | 0.35 / 10 |
| `chase.lookYawPerLeanDeg`, `maxLookYawDeg` | look into the corner | 0.15 / 6° |
| `chase.lookHeightM`, `lookAheadS`, `lookAheadMaxM` | look target | 0.7 m / 0.08 s / 4 m |
| `chase.omegaAtRest`, `omegaPerSpeed`, `velocityFeedForward` | follow stiffness and rigidity; lag bound = `2(1−ff)v/ω` | 10 / 0.8 / 0.85 (lower ff = floatier, more lag) |
| `chase.lagPerAccelM`, `lagMaxAccelM`, `lagMaxBrakeM`, `lagDampLambda` | thrust lag | 0.06 / 0.6 / 0.3 / 6 |
| `chase.wheeliePitchFollow`, `wheeliePullBackM`, `wheelieHeightRaiseM`, `wheelieRefPitchDeg` | wheelie reaction | 0.4 / 0.6 / 0.25 / 45° |
| `firstPerson.eyeForwardOffsetM` | eye ahead of HeadAnchor | 0.04 m |
| `firstPerson.fovMinDeg`, `fovMaxDeg`, `fovSpeedMaxMs` | helmet FOV | 75 / 88 / 83.3 |
| `firstPerson.leanFollow`, `counterLean` | helmet roll = `(leanFollow − counterLean)·lean` | 1.0 / 0.2 |
| `firstPerson.nodPerAccelDeg`, `maxNodDeg` | brake nod | 0.6°/(m/s²) / 7° |
| `firstPerson.leadYawPerLeanDeg`, `maxLeadYawDeg`, `headOmega` | head lead; spring speed | 0.1 / 8° / 12 |
| `firstPerson.lookBackBlendS` | 180° flip time | 0.15 s |
| `firstPerson.bumpGainM`, `bumpOmega`, `bumpMaxM` | bob from suspension deltas | −0.4 / 18 / 0.06 m |
| `firstPerson.shakeStartMs`, `shakeFullMs`, `shakeMaxM`, `shakeHz` | high-speed shake | 40 / 80 / 6 mm / 11 Hz |
| `crash.freeFlightS`, `freeFlightDecay` | detach phase | 0.3 s / 4 |
| `crash.orbitRateDegS`, `orbitRadiusStartM`, `orbitRadiusEndM`, `orbitHeightM`, `zoomS`, `fovEndDeg`, `followOmega` | orbit and zoom | 18 / 7 / 4.5 / 2.2 / 2.5 / 50 / 5 |
| `crash.focusDampLambda`, `headFollowLambda`, `headEyeOffset` | focus smoothing; first-person head cam | 8 / 10 / (0, 0.04, 0.08) |
| `motionBlur.startMs`, `fullMs`, `maxIntensity`, `thirdPersonScale`, `ignoreSettings` | blur mapping | 16.7 / 83.3 / 0.6 / 0.6 / off |

**HelmetOverlay**: `distanceM` (0.12; > near plane), `coverScale` (1.3; must exceed `1/(1−narrowing)`), `textureSize`
(256), `vignetteInner/Outer` (0.58/0.8 of the quad half-size; the view edge sits at `1/coverScale` = 0.77),
`apertureAspect` (0.86), `visorTint`, `tunnelVisionStartMs/FullMs/Narrowing` (55.6/83.3/0.08), `dropletCount/Seed/
Min/MaxRadiusPx` (160/4/2/7), `dropletTint` (alpha 0.7 at full droplets ≈ 20 % cover), `dropletRunSpeed` (0.06),
`streakFullSpeedMs` (45), `maxStreak` (3), `dropletHideBelow` (0.01).

**MotionBlurDriver**: `speedLinesFallback` (on), `speedLinesAlways` (off), `speedLinesStartMs/FullMs` (55/85),
`maxEmission` (350/s), `lineSpeedMs` (70), `lineLifetimeS` (0.3), `lineWidthM` (0.025), `lineStretch` (0.06),
`spawnDistanceM` (14), `spawnBoxM` (16×9×8), `lineColor` (alpha 0.22), `thirdPersonEmissionScale` (0.5).

**MinimapCamera**: `textureSize` (256), `background`, `cameraDepth` (−5), `heightM` (150), `sizeMinM/sizeMaxM/
sizeSpeedMaxMs` (110/420/80), `lookAheadFraction` (0.55), `rotateWithHeading` (on; off = north up),
`headingDampLambda` (6), `sizeDampLambda` (2), `respectSettings` (on), `createMarkers` (on).

**MinimapMarkers**: `markerHeightM` (6; below the camera's near plane), `playerSizeM/trafficSizeM/policeSizeM`
(9/6/8 m – sized for the 110–420 m extent), `maxTrafficMarkers` (128 ≥ `TrafficManager.maxVehicles`),
`maxPoliceMarkers` (16), `policeScanRadiusM` (700), colours, `managerRetryS` (1), `drawRoad` (on),
`roadBehindM/roadAheadM/roadStepM` (200/1100/10), `roadRefreshS` (0.25), `roadWidthM` (16), `roadColor`.

## 3. Tests

EditMode (`Tools/CoreTests/test.sh --filter FullyQualifiedName~NoHesi.Tests.Camera`, 88 tests): FOV bounds and
monotonicity (chase 60–78, helmet 75–88), roll fractions (35 % chase, 80 % helmet / −20 % relative), motion blur mapping
(0 below 60 km/h, 0.6 at 300 km/h, first person > third, 0 when disabled or crashed, always in 0..1), shake amplitude
monotonic and noise strictly bounded over 20 000 samples, look-back timing, headings and heading damping across the
wrap, minimap extent; spring closed-form match and stability for dt 1 ms–5 s with ω = 400; chase follow converging
without overshoot, lag < 0.4 m at 10–80 m/s (and consistent with the analytic bound), staying behind the bike
(dot > 0.8, 2–7 m) while accelerating and through a 20°/s curve, acceleration lag caps, wheelie reaction, look yaw cap,
20 000 random steps finite and bounded; helmet nod/lead/look-back/bump/shake limits and 20 000 random steps; crash free
flight distance, orbit rate, radius/FOV easing, continuity at Begin, moving focus.

PlayMode (`Assets/Tests/PlayMode/Camera`, Unity only): chase camera stays behind the accelerating bike (dot > 0.8,
2–7 m) for 3 s; toggle switches to first person within 0.1 m of the HeadAnchor and back; blur higher in first person
and zero in the crash view; crash view orbits the focus and releases on `ResetTo`; visor droplets follow the weather
service; minimap texture/culling/heading/markers; police markers from Police-layer bodies.

## 4. Limitations

* The design calls the helmet overlay a UI Toolkit element; it is implemented as camera-attached world-space quads so
  the Camera area needs no UI document. The UI area can draw its own HUD visor on top using `VisorDropletsChanged`.
* The droplet layer is a single scrolling mask (drops accumulate/blow off only through the alpha value from
  `IWeatherState.VisorDroplets`); individual drops are not spawned or tracked.
* Motion blur itself is not applied here: `MotionBlurDriver.Current` must be copied into a URP Volume by the Scenes
  area (the URP C# API is not available to the compile check). The speed-line fallback is the only in-area visual.
* The crash focus is derived from Rider-layer rigidbodies found at crash time; a ragdoll spawned later than the crash
  frame (or on another layer) is not picked up until the next crash. With no rider bodies the camera orbits the bike.
* Shader availability in builds depends on the project including URP Unlit / Particles Unlit (or the built-in
  fallbacks) in Always Included Shaders, as for every code-created material in the project.
* The chase sphere-cast ignores the Road layer on purpose (crests would otherwise pull the camera in); a very low camera
  on a steep climb can clip the road mesh briefly.
* `Camera.aspect` is read from the camera; in the editor's Game view with an unusual aspect the overlay quads are
  resized every frame, so a one-frame mismatch is possible after a window resize.
