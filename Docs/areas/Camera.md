# Camera area – chase cam, helmet cam, crash cinematic, motion blur, minimap

Owner files: `Assets/Scripts/Core/Camera/`, `Assets/Scripts/Runtime/Camera/`, `Assets/Tests/EditMode/Camera/`,
`Assets/Tests/PlayMode/Camera/`.

## 1. Design

All camera decisions are made in engine-independent Core classes that work in a tiny world-space vector type
(`CamVec3`, same handedness as `Vector3`, `Cross(Up, Forward) == Right`). The `RiderCamera` MonoBehaviour only
gathers the inputs, calls `Step`, converts the resulting `CameraPose` to a `Transform`, and applies the effect values.

```
MotorcycleController.FixedUpdate → TelemetryUpdated → RiderCamera.OnTelemetry (one-shot LastInput.CameraToggle / LookBack)
RiderCamera.LateUpdate (order 300): reads controller.Telemetry once
    toggle        → SetMode (0.35 s blend from the current pose relative to the bike; the setting changes at once, the
                    save file is written when paused / run over)
    crash         → IPlayerMotorcycle.IsCrashed → BeginCrashView (severity from RunEvents.Crashed or CrashSystem.LastCrash)
    teleport      → the bike moved further than riding explains (ResetTo, respawn) → every model cuts to the new place
    third person  → ChaseCameraModel.Step(bike pose, CoM height, velocity, lean, pitch, accel) → position / look target / roll / FOV
                    → sphere-cast from the bike against Default|Environment|Traffic|Police → CameraPullIn; the view
                    direction stays that of the free camera
    first person  → FirstPersonCameraModel.Step(speed, lean, accel, suspension, look-back) → local offset + view rotation
                    applied on top of the bike rotation at the mounted rider's head (RiderRagdoll.Head), else
                    MotorcycleController.HeadAnchor
    crash view    → first person: ride the rider's head for headCamS (0.35 s), then as third person
                    → CrashCameraModel.Step(focus): free flight swept through the world, then the orbit with a
                    sphere-cast from the focus → CameraPullIn; ImpactShakeModel on top
    effects       → MotionBlurIntensity (static MotionBlurDriver.Current + events), VisorDropletAmount (IWeatherState.VisorDroplets)
                    HelmetOverlay values, background colour from WeatherSystem when RenderSettings.skybox is null
HelmetOverlay.LateUpdate (310): VisorDropletModel.Step (rain, speed, helmet aperture), visor opening and droplet
                    elements repainted in the UiRoot HUD layer
MotionBlurDriver.LateUpdate (305): speed-line particle emission when the settings disable blur
MinimapMarkers (315) / MinimapCamera (320): markers and road strip on the Minimap layer, ortho camera above the player
```

Sign conventions: the Core uses telemetry signs (lean/roll + right, pitch + nose up, yaw + right). Unity rolls LEFT for
a positive local-Z rotation and pitches DOWN for a positive local-X rotation, so `RiderCamera` applies
`AngleAxis(-roll, forward)` for the chase and shake rolls. The helmet view's rotation is composed in the Core as a
`CamQuat` (Unity's component layout, product and handedness), already in Unity's signs, and copied 1:1.

Every model holds its pose for a zero dt (paused) and cuts to its targets on the first `Step` after a `Reset`.

### ChaseCameraModel (Core)

* Ideal offset: `distance = 2.6 + 0.7·s + 0.6·w + lag`, `height = 1.05 + 0.25·w` above the bike's centre of
  mass (`BikeSpec.cgHeightM` above the road, so about 1.67 m up: over the rider's head, with the lane visible beyond), with `s = clamp01(speed/70)`
  and `w = clamp01(pitch/45°)`; FOV smooth-steps 65° → 78° over 0–70 m/s (design §4.2).
* Follow: 85 % of the bike velocity is carried directly (`VelocityFeedForward`), the remaining error is closed by a
  critically damped spring with `ω = 10 + 0.8·speed` rad/s, integrated with the exact closed form
  (`CriticallyDampedSpring`: unconditionally stable, no overshoot from rest). The continuous-time lag bound is
  `2·(1−ff)·v/ω` = 0.32 m at 80 m/s; the discrete lag is at most half a frame below that. Tests verify < 0.4 m at
  10/30/55/80 m/s and that the camera stays behind the bike (dot > 0.8, 2–7 m) while accelerating and through a curve.
* Acceleration lag: `clamp(accel·0.06, −0.3, +0.6)` m, smoothed at 6 /s (design: up to 0.6 m of thrust lag).
* Roll: 70 % of the lean (design §4.2), smoothed at 10 /s. Look target: 0.45 m above the centre of mass, ahead along the
  velocity by `clamp(speed·0.08, 0, 4)` m; in a wheelie it rises by `distance·tan(0.4·pitch)` (camera pitches up with
  40 % of the bike pitch). The whole line of sight is then yawed about the camera into the corner by
  `clamp(lean·0.15, ±6°)`, smoothed like the roll.

### FirstPersonCameraModel (Core)

Pose relative to the bike frame: `LocalOffset = (shakeX, bob + shakeY, eye 0.05 m)` and `Rotation = ViewRotation(...)` =
undo the lean → lead yaw about the level up axis → residual tilt about the line of sight → look-back turn → nod. The
order matters: turning the head about the leaned bike's axis would point the view 11° down at the road at a 45° lean, and
turning round before the counter-roll would tilt the rear view by 1.6 × the lean. As it is the view stays on the horizon
in a corner and looks back with the same 0.4 × lean tilt. The parts: `RollRelativeToBike = −0.6·lean`
(helmet roll = 100 % lean − 60 % counter-rotation = 0.4·lean, so a 55° lean shows a 22° horizon, design §4.1), nod
`clamp(accel·0.6°, ±7°)` (braking nods forward/down), head lead `clamp(lean·0.35, ±22°)` (35 % of the lean; the cap
only bites beyond a 62° lean) – both critically damped at 12 rad/s – bob kick `Δ(mean suspension compression)·(−0.4 m)` returned by an 18 rad/s spring and clamped to ±0.06 m,
shake amplitude `0 → 6 mm` smooth-stepped over 40–80 m/s from two incommensurate sines (strictly bounded), look-back
180° in 0.15 s. FOV 75° → 88° over 0–83.3 m/s.

### CrashCameraModel (Core)

`Begin(cameraPos, cameraVel, focus, focusVel, travel, fov, freeFlight)`: free flight with the world velocity (the bike's
just before the crash; decay 4 /s) for 0.3 s, then a slow 18°/s orbit around the smoothed focus, radius easing 7 → 4.5 m
and FOV easing to 50° over 2.5 s, the camera carried onto the orbit by a 5 rad/s critically damped spring. The orbit
starts from the side the flight ended on, so the camera does not swing back over the rider; after hitting an obstacle
(`Block`) or when it leaves the rider's head it backs off the way the rider came. A rider thrown at 40 m/s is still
sliding when the summary appears, so the focus velocity is tracked (horizontally) and the orbit travels with it; a plain
follow would trail 15 m behind. Motion blur is forced to 0 in the crash view.

Focus (`CameraRigMath.CrashFocus`): the rider's pelvis, drawn half way towards the bike but by at most `focusBikePullM`
(2 m), so both are in shot while they are close and the rider stays in shot when they separate. The bodies come from the
registered `RiderRagdoll`; without one, a one-off scan of the Rider layer at crash time (heaviest body = trunk, a name
containing "Head" = head); without any, the camera orbits the bike. Positions are the interpolated transforms, not
`Rigidbody.worldCenterOfMass`, which steps at 100 Hz.

The view turns towards the crash and levels out at `lookDampLambda` (7 /s) from the riding pose, so there is no cut. In
first person it rides the head body (rotation smoothed at 10 /s) for `headCamS` first and then detaches: design §4.3 has
no exception for the helmet view, and 2.5 s inside a tumbling head is not readable.

Impact shake (`ImpactShakeModel`, design §8.3): offset up to 0.15 m and roll up to 3.5° at severity 1, proportional to
the severity, fading out quadratically to exactly zero over 0.6 s.

When `IsCrashed` goes false (`ResetTo` / run restart) the camera cuts to the riding view.

### Runtime components

* **`RiderCamera`** (`[RequireComponent(Camera)]`, order 300). Configures the camera (near 0.05, far 2500, HDR, Minimap
  layer culled, tag `MainCamera`, AudioListener if the scene has none), creates `HelmetOverlay` and `MotionBlurDriver`;
  the `MinimapCamera` is opt-in (`createMinimapCamera`, off by default: the HUD draws its minimap from the road
  centreline, so a second camera rendering a RenderTexture every frame would have no viewer). Resolves the bike from `GameServices.Player` lazily (or `SetPlayer`), subscribes
  to `MotorcycleController.TelemetryUpdated` to see the one-shot `CameraToggle` that the controller consumes in
  `Read()`; without a controller it rising-edge polls `IRiderInputSource.Current`. Static surface for the UI:
  `RiderCamera.Current`, `ModeChanged`, `MotionBlurChanged`, `VisorDropletsChanged`, `CrashViewChanged`; instance:
  `Mode`, `SetMode(mode, instant)`, `ToggleMode()`, `MotionBlurIntensity`, `VisorDropletAmount`, `IsCrashView`,
  `IsCrashHeadCam`, `CrashFocus`, `ImpactShake`, `LookBack01`, `Overlay`, `Camera`, `Tuck01`, `EyeOnRiderHead`,
  `ApplyTuning()` (Inspector edits in play mode call it through `OnValidate`). Disabling the component releases the bike,
  the visor and the blur value; enabling it resolves them again.
  *First-person eye*: while a `RiderRagdoll` is registered and mounted, the eye is the centre of its head (the head
  bone sits at the neck; the head's sphere collider gives the centre) plus `riderHeadEyeOffset`, so the view moves
  with the rider's tuck, weight shift and hang-off (design §4.1); otherwise the bike's `HeadAnchor`. While the camera
  is within `hideRiderHeadWithinM` (0.3 m) of the head's centre the head, helmet and visor renderers are switched to
  shadows-only so they cannot block the view; the distance rule keeps the rider's head on during the blend in from the
  chase view and off for the first moments of the way out.
  *Audio view source*: implements the Audio area's `ICameraViewSource` and registers it in `GameServices`, so the
  wind / rain mix follows the live mode in the same frame; `Tuck01` is `CameraRigMath.RiderTuck01` (weight forward
  or the 40–55 m/s automatic tuck = 1, weight fully back = 0.5: the head is lower but not behind the screen, while the drag counts that rider as upright), smoothed at 6 /s.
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
  `static Report(intensity, enabled)` called by `RiderCamera` every frame; the Scenes area's
  `MotionBlurVolumeBinder` copies `Current` into a URP Volume motion-blur override. Fallback: a camera-space (local simulation space, child of the camera) stretched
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
| `teleportMinM`, `teleportSpeedFactor` | a bike moving further than both `teleportMinM` and `factor × speed × dt` in a frame was reset: cut | 5 m / 3 |
| `modeBlendS` | switch blend length | 0.35 s (0 = cut) |
| `nearClip`, `farClip`, `allowHdr` | camera planes; keep near ≤ 0.1 so the rider's arms and tank stay visible | 0.05 / 2500 / on |
| `createMinimapCamera` | add the opt-in top-down `MinimapCamera` (nothing displays its texture by default) | off |
| `anchorToRiderHead`, `riderHeadEyeOffset`, `hideRiderHeadInFirstPerson`, `hideRiderHeadWithinM` | eye on the ragdoll head; offset from the head centre; head drawn as shadows only while the camera is this close | on / (0, 0.02, 0) / on / 0.3 m |
| `autoTuckStartMs`, `autoTuckFullMs`, `tuckWhenWeightBack`, `tuckDampLambda` | rider tuck published to the wind audio | 40 / 55 / 0.5 / 6 |
| `collisionEnabled`, `collisionRadius`, `collisionMask`, `collisionReleaseLambda`, `collisionMinDistance` | sphere-cast pull-in of the chase and crash cameras; release smoothing; closest the camera is pushed to its pivot | on / 0.25 m / Default+Env+Traffic+Police / 6 / 0.3 m |
| `chase.baseDistanceM`, `baseHeightM` | rest offset; the height counts from the centre of mass | 2.6 m / 1.05 m (design) |
| `chase.distanceGainAtSpeedM`, `heightDropAtSpeedM`, `speedRefMs` | speed reaction (saturates at `speedRefMs`); a height drop above about 0.1 m puts the tucked rider in front of the lane | 0.7 / 0 / 70 |
| `chase.fovMinDeg`, `fovMaxDeg` | FOV at rest / at `speedRefMs` | 65 / 78 (design) |
| `chase.leanFollow`, `rollDampLambda` | camera roll fraction of lean; smoothing | 0.7 (design) / 10 |
| `chase.lookYawPerLeanDeg`, `maxLookYawDeg` | yaw of the view into the corner | 0.15 / 6° |
| `chase.lookHeightM`, `lookAheadS`, `lookAheadMaxM` | look target (height above the centre of mass; also the collision pivot) | 0.45 m / 0.08 s / 4 m |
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
| `crash.focusDampLambda`, `focusBikePullM`, `lookDampLambda` | focus smoothing; how far the focus may leave the rider for the bike; turning and levelling of the view | 8 / 2 m / 7 |
| `crash.headCamS`, `headFollowLambda`, `headEyeOffset` | first person: time on the tumbling head (0 = detach at once, 10 = stay), smoothing, eye | 0.35 s / 10 / (0, 0.04, 0.08) |
| `crash.shakeMaxM`, `shakeMaxRollDeg`, `shakeDurationS`, `shakeHz` | impact shake at severity 1 (keep the offset below `collisionRadius`) | 0.15 m / 3.5° / 0.6 s / 9 |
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

EditMode (`Tools/CoreTests/test.sh --filter FullyQualifiedName~NoHesi.Tests.Camera`, 138 tests): FOV bounds and
monotonicity (chase 65–78, helmet 75–88), roll fractions, rider tuck, visor droplets (peak coverage, rain and aperture
scaling, blow-off with speed, bounds, determinism), motion blur mapping, shake amplitude and noise bounds, look-back
timing, headings across the wrap, minimap extent, teleport rule, crash focus rule; `CamQuat` signs and product; pull-in
(instant in, smooth out, minimum); spring closed form and stability; chase height above the centre of mass, the lane
visible over the tucked rider, lag < 0.4 m at 10–80 m/s, staying behind the bike while accelerating and through a curve,
the view yaw reaching 6° at every speed, wheelie reaction, cut after a reset; the composed helmet view (level line of
sight, 35 % lead and 40 % tilt at up to 55° of lean, the same tilt looking back); zero dt holding every model's pose;
crash free flight, orbit rate, zoom, travelling with a sliding rider, abrupt stops, backing off after an impact and out of
the helmet; impact shake growing with severity and ending at zero; 20 000 random steps finite and bounded.

PlayMode (`Assets/Tests/PlayMode/Camera`, Unity only): chase camera stays behind the accelerating bike (dot > 0.8,
2–7 m) for 3 s; toggle switches to first person within 0.1 m of the HeadAnchor and back, and never loses the bike at
55 m/s; a respawn cuts; pausing holds the picture; an obstacle pulls the camera in without swinging the view and lets it
out again; the crash view starts from the leaned riding pose, does not go through a wall, leaves the helmet, keeps the
rider as its subject and is shaken by the announced severity; the head is hidden only with the camera inside it;
disable / enable keeps following the telemetry; switching the view writes no file while a run is on; blur, visor
droplets and overlay; minimap texture/culling/heading/markers; police markers from Police-layer bodies.

## 4. Limitations

* Helmet-specific visor shapes come from one number (`GearItem.visorAperture`): the opening's size and corner shape
  are derived from it; a helmet cannot carry an arbitrary outline or a visor tint.
* Droplets are drawn as flat sprites (no refraction of the scene behind them).
* The `MinimapCamera` / `MinimapMarkers` pair is kept as an opt-in alternative minimap; nothing in the shipped scenes
  displays its texture.
* Motion blur itself is not applied here but by the Scenes area's `MotionBlurVolumeBinder` (this assembly may not use the
  URP C# API). The speed-line fallback is the only in-area visual.
* A ragdoll registered later than the crash frame is not picked up until the next crash.
* When an obstacle comes between the rider and the crash camera the camera is put in front of it at once, which reads as
  a cut (it never passes through the truck).
* Shader availability in builds depends on the project including URP Unlit / Particles Unlit (or the built-in
  fallbacks) in Always Included Shaders, as for every code-created material in the project.
* The chase sphere-cast ignores the Road layer on purpose (crests would otherwise pull the camera in); a very low camera
  on a steep climb can clip the road mesh briefly.
* The first-person eye follows the head's position only; the view direction stays bike-relative (the model's own
  roll / yaw / nod), it does not copy the ragdoll head's rotation.
