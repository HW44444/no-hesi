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
                    applied on top of the bike rotation at the mounted rider's head (RiderRagdoll.Head), else
                    MotorcycleController.HeadAnchor
    crash view    → CrashCameraModel.Step(focus) (third person) or ride the rider "Head" body (first person)
    effects       → MotionBlurIntensity (static MotionBlurDriver.Current + events), VisorDropletAmount (IWeatherState.VisorDroplets)
                    HelmetOverlay values, background colour from WeatherSystem when RenderSettings.skybox is null
HelmetOverlay.LateUpdate (310): VisorDropletModel.Step (rain, speed, helmet aperture), visor opening and droplet
                    elements repainted in the UiRoot HUD layer
MotionBlurDriver.LateUpdate (305): speed-line particle emission when the settings disable blur
MinimapMarkers (315) / MinimapCamera (320): markers and road strip on the Minimap layer, ortho camera above the player
```

Sign conventions: the Core uses telemetry signs (lean/roll + right, pitch + nose up, yaw + right). Unity rolls LEFT for
a positive local-Z rotation and pitches DOWN for a positive local-X rotation, so `RiderCamera` applies
`AngleAxis(-roll, forward)` and `Euler(-pitch, yaw, -rollRelative)`; nothing else converts.

### ChaseCameraModel (Core)

* Ideal offset: `distance = 2.6 + 0.7·s + 0.6·w + lag`, `height = 1.05 − 0.25·s + 0.25·w`, with `s = clamp01(speed/70)`
  and `w = clamp01(pitch/45°)`; FOV smooth-steps 65° → 78° over 0–70 m/s (design §4.2).
* Follow: 85 % of the bike velocity is carried directly (`VelocityFeedForward`), the remaining error is closed by a
  critically damped spring with `ω = 10 + 0.8·speed` rad/s, integrated with the exact closed form
  (`CriticallyDampedSpring`: unconditionally stable, no overshoot from rest). The continuous-time lag bound is
  `2·(1−ff)·v/ω` = 0.32 m at 80 m/s; the discrete lag is at most half a frame below that. Tests verify < 0.4 m at
  10/30/55/80 m/s and that the camera stays behind the bike (dot > 0.8, 2–7 m) while accelerating and through a curve.
* Acceleration lag: `clamp(accel·0.06, −0.3, +0.6)` m, smoothed at 6 /s (design: up to 0.6 m of thrust lag).
* Roll: 70 % of the lean (design §4.2), smoothed at 10 /s. Look target: 0.7 m above the bike origin, ahead along the velocity by
  `clamp(speed·0.08, 0, 4)` m, yawed into the corner by `clamp(lean·0.15, ±6°)`; in a wheelie the look target rises by
  `distance·tan(0.4·pitch)` (camera pitches up with 40 % of the bike pitch).

### FirstPersonCameraModel (Core)

Pose relative to the bike frame: `LocalOffset = (shakeX, bob + shakeY, eye 0.05 m)`, `RollRelativeToBike = −0.6·lean`
(helmet roll = 100 % lean − 60 % counter-rotation = 0.4·lean, so a 55° lean shows a 22° horizon, design §4.1), nod
`clamp(accel·0.6°, ±7°)` (braking nods forward/down), head lead `clamp(lean·0.35, ±22°)` (35 % of the lean; the cap
only bites beyond a 62° lean) – both critically damped at 12 rad/s – bob kick `Δ(mean suspension compression)·(−0.4 m)` returned by an 18 rad/s spring and clamped to ±0.06 m,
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
  layer culled, tag `MainCamera`, AudioListener if the scene has none), creates `HelmetOverlay` and `MotionBlurDriver`;
  the `MinimapCamera` is opt-in (`createMinimapCamera`, off by default: the HUD draws its minimap from the road
  centreline, so a second camera rendering a RenderTexture every frame would have no viewer). Resolves the bike from `GameServices.Player` lazily (or `SetPlayer`), subscribes
  to `MotorcycleController.TelemetryUpdated` to see the one-shot `CameraToggle` that the controller consumes in
  `Read()`; without a controller it rising-edge polls `IRiderInputSource.Current`. Static surface for the UI:
  `RiderCamera.Current`, `ModeChanged`, `MotionBlurChanged`, `VisorDropletsChanged`, `CrashViewChanged`; instance:
  `Mode`, `SetMode(mode, instant)`, `ToggleMode()`, `MotionBlurIntensity`, `VisorDropletAmount`, `IsCrashView`,
  `CrashFocus`, `LookBack01`, `Overlay`, `Camera`, `Tuck01`, `EyeOnRiderHead`.
  *First-person eye*: while a `RiderRagdoll` is registered and mounted, the eye is the centre of its head (the head
  bone sits at the neck; the head's sphere collider gives the centre) plus `riderHeadEyeOffset`, so the view moves
  with the rider's tuck, weight shift and hang-off (design §4.1); otherwise the bike's `HeadAnchor`. While the camera
  sits inside the head (mounted, or riding the head after a crash) the head, helmet and visor renderers are switched
  to shadows-only so they cannot block the view, and restored in third person.
  *Audio view source*: implements the Audio area's `ICameraViewSource` and registers it in `GameServices`, so the
  wind / rain mix follows the live mode in the same frame; `Tuck01` is `CameraRigMath.RiderTuck01` (weight forward
  or the 40–55 m/s automatic tuck = 1, weight fully back = 0.5), smoothed at 6 /s.
* **`HelmetOverlay`** – UI Toolkit (design §4.1 / §5.6). A container at index 0 of `UiRoot.HudLayer` (below every HUD
  element) holding two elements that draw their own meshes through `generateVisualContent`:
  `VisorFrameElement`, the helmet edge around a superellipse opening (clear inside, fading to the helmet colour over
  `edgeSoftness`, solid beyond), and `VisorDropletsElement`, one textured quad per live droplet of the Core
  `VisorDropletModel`, stretched along the droplet's motion (`1 → 3` over 0–45 m/s).
  The opening comes from the equipped helmet's `visorAperture` (`CurrentBikeProvider.GetVisorAperture`, design §12.5):
  half-height `0.78·aperture`, half-width `0.97·aperture^0.25`, corner exponent 4.5 (race lid, aperture 0.8: a narrow
  slot) → 2.4 (open-face, 1.35: nearly no frame); it narrows 8 % between 200 and 300 km/h (tunnel vision).
  Droplets (`VisorDropletModel`, Core, tested): they land at `60/s × rain × aperture` at random positions until they
  cover `0.20 × rain × aperture` of the view (design: about 20 % at full rain), large ones run down at rest, the wind
  pushes them outward and removes them at `0.06 + 0.011·speed` per second, so the visor clears in about a second at
  speed and in about half a minute when parked. Fixed pool (420), seeded, no allocation. The model keeps running in
  third person so the visor is already wet when the view switches. Hidden outside first person and in the crash
  view. When the scene has no `UiRoot` the overlay creates one the first time it is shown (and removes it again on
  destroy if nothing else moved in).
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
| `nearClip`, `farClip`, `allowHdr` | camera planes; keep near ≤ 0.1 so the rider's arms and tank stay visible | 0.05 / 2500 / on |
| `createMinimapCamera` | add the opt-in top-down `MinimapCamera` (nothing displays its texture by default) | off |
| `anchorToRiderHead`, `riderHeadEyeOffset`, `hideRiderHeadInFirstPerson` | eye on the ragdoll head; offset from the head centre; head drawn as shadows only | on / (0, 0.02, 0) / on |
| `autoTuckStartMs`, `autoTuckFullMs`, `tuckWhenWeightBack`, `tuckDampLambda` | rider tuck published to the wind audio | 40 / 55 / 0.5 / 6 |
| `collisionEnabled`, `collisionRadius`, `collisionMask`, `collisionReleaseLambda` | chase sphere-cast pull-in; release smoothing | on / 0.25 m / Default+Env+Traffic+Police / 6 |
| `chase.baseDistanceM`, `baseHeightM` | rest offset | 2.6 m / 1.05 m (design) |
| `chase.distanceGainAtSpeedM`, `heightDropAtSpeedM`, `speedRefMs` | speed reaction (saturates at `speedRefMs`) | 0.7 / 0.25 / 70 |
| `chase.fovMinDeg`, `fovMaxDeg` | FOV at rest / at `speedRefMs` | 65 / 78 (design) |
| `chase.leanFollow`, `rollDampLambda` | camera roll fraction of lean; smoothing | 0.7 (design) / 10 |
| `chase.lookYawPerLeanDeg`, `maxLookYawDeg` | look into the corner | 0.15 / 6° |
| `chase.lookHeightM`, `lookAheadS`, `lookAheadMaxM` | look target | 0.7 m / 0.08 s / 4 m |
| `chase.omegaAtRest`, `omegaPerSpeed`, `velocityFeedForward` | follow stiffness and rigidity; lag bound = `2(1−ff)v/ω` | 10 / 0.8 / 0.85 (lower ff = floatier, more lag) |
| `chase.lagPerAccelM`, `lagMaxAccelM`, `lagMaxBrakeM`, `lagDampLambda` | thrust lag | 0.06 / 0.6 / 0.3 / 6 |
| `chase.wheeliePitchFollow`, `wheeliePullBackM`, `wheelieHeightRaiseM`, `wheelieRefPitchDeg` | wheelie reaction | 0.4 / 0.6 / 0.25 / 45° |
| `firstPerson.eyeForwardOffsetM` | eye ahead of the head centre / HeadAnchor | 0.05 m (design) |
| `firstPerson.fovMinDeg`, `fovMaxDeg`, `fovSpeedMaxMs` | helmet FOV | 75 / 88 / 83.3 |
| `firstPerson.leanFollow`, `counterLean` | helmet roll = `(leanFollow − counterLean)·lean` | 1.0 / 0.6 (design: residual 0.4) |
| `firstPerson.nodPerAccelDeg`, `maxNodDeg` | brake nod | 0.6°/(m/s²) / 7° |
| `firstPerson.leadYawPerLeanDeg`, `maxLeadYawDeg`, `headOmega` | head lead; spring speed | 0.35 (design) / 22° / 12 |
| `firstPerson.lookBackBlendS` | 180° flip time | 0.15 s |
| `firstPerson.bumpGainM`, `bumpOmega`, `bumpMaxM` | bob from suspension deltas | −0.4 / 18 / 0.06 m |
| `firstPerson.shakeStartMs`, `shakeFullMs`, `shakeMaxM`, `shakeHz` | high-speed shake | 40 / 80 / 6 mm / 11 Hz |
| `crash.freeFlightS`, `freeFlightDecay` | detach phase | 0.3 s / 4 |
| `crash.orbitRateDegS`, `orbitRadiusStartM`, `orbitRadiusEndM`, `orbitHeightM`, `zoomS`, `fovEndDeg`, `followOmega` | orbit and zoom | 18 / 7 / 4.5 / 2.2 / 2.5 / 50 / 5 |
| `crash.focusDampLambda`, `headFollowLambda`, `headEyeOffset` | focus smoothing; first-person head cam | 8 / 10 / (0, 0.04, 0.08) |
| `motionBlur.startMs`, `fullMs`, `maxIntensity`, `thirdPersonScale`, `ignoreSettings` | blur mapping | 16.7 / 83.3 / 0.6 / 0.6 / off |

**HelmetOverlay**: opening `apertureHalfWidth/HalfHeight` (0.97 / 0.78 of the half view for a standard helmet),
`apertureWidthExponent` (0.25), `edgeSoftness` (0.2), `narrow/wideShapeExponent` (4.5 / 2.4) between
`narrow/wideAperture` (0.8 / 1.35), `visorTint`, `outlineSegments` (72), `apertureFromGear` (on) / `apertureOverride`,
`tunnelVisionStartMs/FullMs/Narrowing` (55.6 / 83.3 / 0.08). Droplets: `dropletCapacity` (420), `peakCoverage` (0.20),
`spawnPerSecondAtFull` (60), `dropletMin/MaxRadius` (0.010 / 0.034 of the view height), `dropletRadiusBias` (1.6),
`baseRemovalPerS` (0.06), `blowOffPerMs` (0.011: raise it and the visor clears sooner at speed), `gravityRunPerS`
(0.05), `windRunPerMs` (0.0035), `windTakesOverMs` (35), `dropletFadeInS` (0.12), `dropletFadeOutBelow` (0.25),
`dropletSeed`, `dropletTint`, `dropletSpriteSize` (64), `streakFullSpeedMs` (45), `maxStreak` (3),
`simulateWhileHidden` (on), `createUiRootIfMissing` (on).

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
monotonicity (chase 65–78, helmet 75–88), roll fractions (70 % chase, 40 % helmet / −60 % relative, the design's 55° →
22° example), rider tuck, visor droplets (peak coverage, rain and aperture scaling, blow-off with speed, bounds,
determinism), motion blur mapping
(0 below 60 km/h, 0.6 at 300 km/h, first person > third, 0 when disabled or crashed, always in 0..1), shake amplitude
monotonic and noise strictly bounded over 20 000 samples, look-back timing, headings and heading damping across the
wrap, minimap extent; spring closed-form match and stability for dt 1 ms–5 s with ω = 400; chase follow converging
without overshoot, lag < 0.4 m at 10–80 m/s (and consistent with the analytic bound), staying behind the bike
(dot > 0.8, 2–7 m) while accelerating and through a 20°/s curve, acceleration lag caps, wheelie reaction, look yaw cap,
20 000 random steps finite and bounded; helmet nod/lead/look-back/bump/shake limits and 20 000 random steps; crash free
flight distance, orbit rate, radius/FOV easing, continuity at Begin, moving focus.

PlayMode (`Assets/Tests/PlayMode/Camera`, Unity only): chase camera stays behind the accelerating bike (dot > 0.8,
2–7 m) for 3 s; toggle switches to first person within 0.1 m of the HeadAnchor and back; with a mounted ragdoll the
eye rides the head (within 0.12 m of its centre), the head is shadows-only and the audio view source reports first
person; blur higher in first person and zero in the crash view; crash view orbits the focus and releases on
`ResetTo`; visor droplets follow the weather service and the overlay's elements sit at the bottom of the HUD layer; minimap texture/culling/heading/markers; police markers from Police-layer bodies.

## 4. Limitations

* Helmet-specific visor shapes come from one number (`GearItem.visorAperture`): the opening's size and corner shape
  are derived from it; a helmet cannot carry an arbitrary outline or a visor tint.
* Droplets are drawn as flat sprites (no refraction of the scene behind them).
* The `MinimapCamera` / `MinimapMarkers` pair is kept as an opt-in alternative minimap; nothing in the shipped scenes
  displays its texture.
* Motion blur itself is not applied here: `MotionBlurDriver.Current` must be copied into a URP Volume by the Scenes
  area (the URP C# API is not available to the compile check). The speed-line fallback is the only in-area visual.
* The crash focus is derived from Rider-layer rigidbodies found at crash time; a ragdoll spawned later than the crash
  frame (or on another layer) is not picked up until the next crash. With no rider bodies the camera orbits the bike.
* Shader availability in builds depends on the project including URP Unlit / Particles Unlit (or the built-in
  fallbacks) in Always Included Shaders, as for every code-created material in the project.
* The chase sphere-cast ignores the Road layer on purpose (crests would otherwise pull the camera in); a very low camera
  on a steep climb can clip the road mesh briefly.
* The first-person eye follows the head's position only; the view direction stays bike-relative (the model's own
  roll / yaw / nod), it does not copy the ragdoll head's rotation.
