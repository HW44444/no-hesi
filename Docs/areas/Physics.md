# Physics area – motorcycle controller

Owner files: `Assets/Scripts/Core/Physics/`, `Assets/Scripts/Runtime/Physics/`, `Assets/Tests/EditMode/Physics/`, `Assets/Tests/PlayMode/Physics/`.

## 1. Design

The bike is a hybrid: Unity's `Rigidbody` + two `WheelCollider`s do contact, suspension and tyre slip;
every custom force is decided by an engine-independent Core model and applied by
`MotorcycleController.FixedUpdate` (100 Hz). The Core models are unit-tested under `dotnet test`
and the controller is a thin applier.

```
Input (IRiderInputSource.Read)
  -> EngineModel        rpm, clutch, gears, limiter         -> rear WheelCollider.motorTorque
  -> AbsModel x2        slip-based brake modulation          -> WheelCollider.brakeTorque
  -> WeightTransferModel CoM + axle loads + CdA               -> Rigidbody.centerOfMass, tyre loads
  -> TireModel          mu per wheel -> WheelFrictionCurve    -> forward/sidewaysFriction
  -> LeanModel          roll torque, steer angle, yaw assist  -> AddRelativeTorque, front steerAngle
  -> drag (+ crosswind on bridges), lift/downforce, rolling resistance, queued pitch torque
                                                               -> AddForceAtPosition / AddRelativeTorque
  -> MotorcycleTelemetry published (TelemetryUpdated)
```

### Hierarchy (`MotorcycleBuilder`)
Root `Motorcycle` (layer Bike, tag Player) with the Rigidbody (mass = bike + rider, interpolation,
continuous-dynamic, maxAngularVelocity 30, solver 16/8, explicit inertia tensor), a low-friction frame
`BoxCollider`, `FrontWheel`/`RearWheel` WheelColliders (radius, travel, spring/damper from the spec, the
collider centre placed so the wheel rests on y = 0 at static sag, `JointSpring.targetPosition` = 1 − sag / travel so
PhysX rests there too), `FrontWheelVisual`/`RearWheelVisual` (`WheelVisual` follows `GetWorldPose` and keeps the hub one
radius above the contact, see Limitations), a `RumbleDriver`, `BodyVisuals` (tank, seat, tail, fairing, screen, bars, forks,
swingarm, exhaust, lights from `PrimitiveFactory`), and the `RiderAnchor` (seat), `HeadAnchor`
(first-person camera) and `ChaseAnchor` transforms. The root origin is on the ground at mid-wheelbase
(x right, y up, z forward) which is also the Core `WeightTransferModel` frame.

`forceAppPointFraction` defaults to **0**: WheelCollider forces act at the contact patch. This is what
makes wheelies and stoppies emergent – the drive/brake force acts a full `cgHeight` below the CoM, so
the front lifts at `a = g · cgRearFraction · wheelbase / cgHeight` (1.11 g for the stock spec) with no
scripted pitch. Raising the point towards the wheel centre (fraction 1) makes power wheelies impossible.

### Sign conventions
Telemetry and Core use lean **+right**, pitch **+nose up**, steer **+right**, yaw rate **+right**.
Unity differs: a positive rotation about local **Z rolls left** and about **X pitches nose down**;
`MotorcycleController` converts (roll torque is applied as `-RollTorqueNm` on Z, pitch as `-nm` on X).
To spawn a bike leaned 2° right use `Quaternion.Euler(0, 0, -2)`.

### EngineModel
Two regimes. **Locked**: clutch engaged, rear wheel grounded, wheel rpm above the stall zone – rpm follows
the wheel through `spec.OverallRatio(gear)` and the full `spec.EngineTorque(rpm, throttle)` (drive or
engine braking) goes to the wheel. **Slipping**: launch, clutch pulled, shift with a partial quickshifter,
neutral or airborne – the crank integrates with `spec.engineInertia`, the clutch transmits up to a
capacity that ramps with rpm above idle (`ClutchBite/FullIdleMultiple`) so the bike launches from 0 and
never stalls (an idle governor holds idle). A free airborne wheel is spun up without 100 Hz chatter.
Rev limiter: soft throttle cut over `LimiterSoftBandRpm` below the redline, total above it. Automatic box:
up at 95 % redline (wheel-derived rpm, so a slipping launch does not shift), down below 45 % if the lower
gear stays under 90 %, anti-hunt interval 0.35 s; manual `ShiftUp`/`ShiftDown` always honoured, over-rev
downshifts refused, neutral only below 1.5 m/s. `quickshifter` 0..1 scales the torque passed during
`shiftTimeS`.

### LeanModel
* **Target lean**: `tan(phi_t) = steer · tan(phi_max · k(v)) · authority(v)` with the design curve
  `k(v)` (0.25 at 0, 0.6 at 40 km/h, 1 from 90 km/h) and `authority = min(1, (1+(vRef/vHigh)²)/(1+(v/vHigh)²))`
  (`vHigh = spec.highSpeedStabilityMs`) so above ~100 km/h a given stick deflection leans less and the
  bike needs deliberate input. Clamped to `± maxLean · sqrt(gripMultiplier)`. The equivalent demanded
  curvature is `tan(phi_t)·g/v²`.
* **Countersteer**: at speed (fades in 8..16 m/s) the lean target follows the bar input through a
  `CountersteerDelayS` delay line and a decaying pulse of `-CountersteerLeanRad · Δsteer` is added, so a
  step to the right makes the bike roll briefly LEFT (~-2°, ~0.1 s) before diving right; the front wheel
  flicks the same way (`CountersteerSteerDeg`, scaled by (16 m/s / v)²).
* **Roll torque** (units of m·g·h): cascaded angle→rate controller `kd·(clamp(kp/kd·err, ±maxRate) - rate)`
  with `kp = LeanStiffness·spec.leanResponse·(1+StiffnessSpeedGain·v/vHigh)`,
  `kd = LeanDampingGain·spec.leanDamping·(1+DampingSpeedGain·v/vHigh)`, rate limit
  `spec.leanRateDegPerS·RatePeakFactor/(1+RateSpeedGain·v/vHigh)`; plus the progressive self-righting
  `-(0.15·u + 0.85·u³)` (u = lean/maxLean, fed forward at the target so it only shapes the approach and
  resists going past the limit), `OverLeanStiffness` beyond the limit, and the **low-speed terms**: below
  `spec.lowSpeedStabilityMs` the controller fades out (`LowSpeedAssist` = fraction kept) and
  `-LowSpeedSteerTorque·steer` lets the rider catch the bike by steering into the fall (also at 0 m/s). The fall
  itself is real gravity on the Rigidbody: `LowSpeedInstability` (an extra `sin(lean)` torque) defaults to **0** and
  is only a difficulty knob. Saturated at `TorqueLimit` (2.2 m·g·h); `AirborneAuthority` in the air.
* **Grip authority**: the roll torque stands for moments the tyres produce, so everything the tyres would have to
  generate (tracking, self-righting, the over-lean spring, the bar push) and the yaw assist are multiplied by
  `GripAuthority` = 1 up to a combined slip of `GripFadeSlipStart` (1.2; 1.0 = friction peak) falling to 0 at
  `GripFadeSlipEnd` (2.2). A sliding tyre leaves the bike to gravity, so low grip + lean now ends in a real fall
  (over-lean low-side / Fall / ExtremeLean in the Crash area) instead of a held drift. The front's slip always counts;
  the rear's is weighted by `|lean| / RearSlipLeanFullDeg` (20°) because a wheelspin launch or a locked rear brake in a
  straight line does not take the balance away.
* **Expert mode** (design §6.3): `InvertSteerAtSpeed` flips the sign of the bar input above `InvertSteerSpeedMs`
  (30 km/h, blended over `InvertSteerBlendMs`); only the input mapping changes (`Output.MappedSteer`).
* **Reverse**: fades and gains use |v|, but the kinematic yaw and the lean-following steer use the signed speed; the
  yaw assist is withdrawn while rolling backwards.
* **Steer angle**: direct `steer·maxSteerDeg·steerResponse/(1+v/vLow)` at walking pace, blending
  (vLow..2.5·vLow) into the lean-following geometric angle `atan(wheelbase·g·tan(lean)/v²)` plus the
  counter-flick.
* **Yaw assist ("tyre camber thrust")**: torque `YawAssistGain·I_yaw/τ·(v·κ_lean - yawRate)` capped at
  `YawAssistLimit·m·g·h`, so the bike turns at the kinematic radius of its lean even when WheelCollider
  slip is imperfect. `LateralComShiftM = HangOffFraction·h·sin(lean)`.

### TireModel
`mu = lerp(tireGripDry, tireGripWet, wetness) · surfaceGrip · f_load · f_lean · f_warm`, where `surfaceGrip` is the
**surface-type** factor only: the weather's wet-grip multiplier is already inside the surface sample, so the controller
strips it with `TireModel.SurfaceTypeGrip(sample, weatherMultiplier)` and rain is counted once (through `wetness`),
`f_load = (load/ref)^-k` (doubling the load loses `tireLoadSensitivity`), `f_lean` = 1 up to 45°, 0.7 at
`maxLeanDeg`, then -0.03/deg to a 0.3 floor, `f_warm` 0.85→1 over `tireWarmupS` of rolling minus 5 % at
full wetness. Emits `WheelFrictionCurve` values (extremum = mu, asymptote 0.75/0.8 mu, slips 0.2/0.6 and
0.25/0.6, stiffness from the spec) and a combined-slip estimate `sqrt((fs/fsExt)²+(ss/ssExt)²)`.

### WeightTransferModel
CoM = (hang-off or lean-model lateral shift + rider.x, `cgHeight` + rider.y, `(cgRearFraction-0.5)·wb`
+ rider.z). Loads: static split by CoM position, transfer `m·ax·h/wb`, clamped to [0, weight] with the
sum preserved. Also `LiftAccel`, `StoppieDecel`, tuck (auto 40→55 m/s or rider back) and the CdA blend.
`ApplyRiderOffset` moves the combined CoM **1:1**; until it is called the controller maps the
`RiderWeight` input itself (`riderWeightShiftM` fore/aft, `riderWeightShiftHeightM` down when back).

### AbsModel
Per wheel: slip ≥ `ReleaseSlip` releases the brake towards `1 - absStrength` at `ReleaseRate`, slip ≤
`ReapplySlip` re-applies at `ReapplyRate`; inert below `MinSpeedMs`, when airborne or with `absStrength` 0.
The rear uses `absStrength · rearStrengthFraction`.

### Simulators (Core, used by tests and for tuning)
`LongitudinalSimulator`: 1-D engine + loads + tyres + drag + rolling with grip, wheelie and stoppie caps.
`LeanResponseSimulator`: inverted-pendulum plant for the lean controller (gravity, centripetal term,
bicycle-model path curvature with lag, yaw assist).

## 2. Measured numbers (stock `BikeSpec`, EditMode simulations)

| Quantity | Model prediction | Target |
|---|---|---|
| 0–100 km/h | **2.97 s** (1st gear, wheelie/grip capped at 1.1 g) | 3.0–3.6 s (design 3.0, PlayMode 2.8–3.3) |
| 0–200 km/h | 6.6 s | ≈ 7.5 s |
| Top speed | **292.8 km/h** in 6th at 13 230 rpm | 290–300 |
| 100–0 km/h, front brake only | **43.6 m** (ABS utilisation 0.7) | 40–45 m |
| 100–0 km/h, both brakes | 38.4 m | |
| 45° lean at 100 km/h | **0.56 s** (steer 0.67), overshoot 0.7 % | 0.45–0.6 s |
| Countersteer, +1 step at 30 m/s | lean −1.8° at 0.09 s, rate < 0 until 0.10 s, then +160°/s | opposite rate in the first ~0.15 s |
| Full steer at 100 / 144 / 216 km/h | 56° / 48° / 34° | ≤ maxLean + 3° |
| Walking pace, no input, 2° start | falls past 30° in < 3 s; steer feedback holds < 2° | |

## 3. Tuning guide

All Inspector fields are on `MotorcycleController` (copied to the Core settings every step, so changes
apply live) and `MotorcycleBuilder.BuildSettings` (read once when the hierarchy is built).

**Feel**
* `lean.leanStiffness` (9) – quicker lean response; too high overshoots. `lean.leanDampingGain` (0.2) –
  more = calmer, slower. `lean.ratePeakFactor` (1.8) × `spec.leanRateDegPerS` caps the roll rate;
  `rateSpeedGain` (0.4) slows direction changes at speed (gyroscopic feel).
* `lean.authorityReferenceMs` (25) – speed above which the stick gets less lean per deflection; lower it
  for a calmer highway bike.
* `lean.countersteerLeanRad` (0.3), `countersteerDelayS` (0.09), `countersteerTimeConstantS` (0.1) – size
  and duration of the counter-lean; 0 / 0 removes it (arcade). `countersteerSteerDeg` (2.5) – visible
  front-wheel flick.
* `lean.lowSpeedAssist` (0) – 1 makes the bike never fall at walking pace; `lowSpeedInstability` (0 = real
  gravity only; raise it to make walking-pace falls quicker than physics); `lowSpeedSteerTorque` (0.5) how much bar
  authority the rider has to catch it.
* `lean.gripFadeSlipStart/End` (1.2 / 2.2) – how soon a sliding tyre lets the bike fall; raise both for a more
  forgiving bike. `lean.rearSlipLeanFullDeg` (20). `lean.expertInvertSteer` + `expertInvertSpeedMs`.
* `stabilityAssist` – +25 % righting, 50° limit (design §3.3).
* `lean.yawAssistGain` (1) – 0 relies purely on WheelCollider lateral slip (the bike then runs wider than
  the kinematic radius); 2 is very "on rails".

**Performance**
* 0–100: `build.forceAppPointFraction` must stay near 0 for wheelies; the launch is shaped by
  `engine.clutchBiteIdleMultiple` (1.5) / `clutchFullIdleMultiple` (4.0) (lower = harder launch) and
  `clutchCapacityFactor` (1.6). Top speed is pure drag vs power (`spec.dragCdA`, `peakTorqueNm`, curve).
* Braking: `spec.frontBrakeTorqueNm`, `abs.releaseSlip` (0.14) / `reapplySlip` (0.08) – higher slip
  targets use more of the friction peak (shorter stops, more stoppie risk). `abs.rearStrengthFraction`.
* Grip: `tire.*` slips and ratios map straight onto `WheelFrictionCurve`; `leanPenaltyAtMaxLean` (0.7)
  sets how much edge grip is left; `warmupStartFactor` (0.85).

**Hierarchy** (`build.*`): inertias (roll 25 / pitch 60 / yaw 48 kg·m² at 275 kg) – pitch inertia sets
how quickly a wheelie develops; frame box size/friction (a downed bike slides on `frameFriction` 0.15);
substeps (5 m/s, 12/15) for WheelCollider stability at 100 Hz; anchor offsets; colours.

**Aero**: `aeroCentreHeightOffsetM` (0.1) – drag above the CoM lifts the nose slightly at speed.
`aerodynamicLift` + `liftPointWheelbaseFraction` (1 = front axle): `0.5·ρ·spec.liftCoefficient·v²` along the bike's up
axis (design §6.8; −0.03 winglets ≈ −65 N at 60 m/s, steadier front, wheelies harder through the real moment balance).
`crosswind`, `crosswindMaxMs` (4), `crosswindNoiseHz` (0.12), `crosswindFadeS` (1.5), `sideCdA` (0.9): on
`RoadSample.OnBridge` a slow two-sine gust blows along the road's right vector; the air velocity seen by the bike is
`v − wind` and the drag uses the side area across the bike, about 85 N at 40 m/s in a full 4 m/s gust (design §5.7).

**Reset**: `spinUpWheelsOnReset`, `spinUpMaxSteps` (6), `spinUpMaxTorqueNm`, `spinUpToleranceFraction` (0.03).

**Landing effects** (requested by the Crash area): `landingJitterAmplitudeDeg` (4), `landingJitterHz` (9),
`landingSpeedLossS` (0.25).

**Rumble** (`RumbleDriver` on the bike, `build.addRumbleDriver`): `intensity` slider, `tuning.*` (engine load → low
motor, tyre slip → high motor, bumps, near-miss and police-threat pulses).

**Other**: `acceptAssistInput` – accept the WheelieSystem's assist shaping (there is no assist torque or pitch damping
in the controller); `riderShiftTimeS` (0.35) for the fallback rider-weight mapping;
`build.targetPositionZeroIsExtended` (see Limitations).

## 4. Public API (`MotorcycleController`)
`Spec`, `Telemetry`, `Body`, `RiderAnchor`, `HeadAnchor`, `ChaseAnchor`, `FrontWheel`, `RearWheel`,
`Velocity`, `IsCrashed`, `CurrentGripMultiplier`, `LastInput`, `Engine`/`Lean`/`Tires`/`WeightTransfer`
(the live models), `LastLeanOutput`, `LastWeightOutput`, `RiderOffset`;
`SetInputSource(IRiderInputSource)`, `ResetTo(pos, rot, speed)` (sets the pose and assigns the velocity at once, so the
very next telemetry reports it with no ±v/dt acceleration spike; spins both wheels up to the road speed over a few
steps, during which slip and acceleration read as settled; resets every model, the crashed flag, the external rider
offset, the published wheelie info and the cached lean/weight outputs),
`ApplyRiderOffset(Vector3)`, `AddPitchTorque(float)` (+ nose up, applied next step; the single external pitch hook),
`ApplyAssistInput(rearBrake01, throttleScale01)` (one-shot input shaping for the next step, design §7.8),
`ApplyLanding(jitterS, speedLossFraction)` (design §7.6), `SetBodyMass(kg)` (mass **and** the explicit inertia
tensor; used by SetSpec and the crash system), `SetCrashed(bool)`, `SetWheelieInfo(balancePointDeg, marginDeg, active)`,
`Configure(spec, build, visuals)`, `SetSpec(spec)`, `event TelemetryUpdated`; read-outs `CurrentCrosswindMs`,
`LastLiftForceN`, `LastSurfaceTypeGrip`, `SpinUpStepsLeft`, `LandingJitterLeftS`, `LandingSpeedToShedMs`. Registered as `IPlayerMotorcycle` in `Awake`.
`MotorcycleBuilder.Build(spec, parent, withVisuals = true[, settings])` returns a ready controller.
PlayMode: `BikeTestRig.CreateFlatGround`, `CreateBike`, `AttachScriptedInput`, `SimulateSeconds`,
`BalanceSteer`, `HoldSpeedThrottle`, `TestWeather`.

## 5. Limitations
* Unity is not installed here: the PlayMode scenarios are compile-checked only. The Core numbers above
  come from the 1-D / 1-DoF simulators; the WheelCollider tyre response will differ and the Inspector
  gains (`leanStiffness`, `leanDampingGain`, `yawAssistGain`, ABS slips, `clutchBite*`) are the first
  things to re-tune in the real scene. The PlayMode tolerances were chosen with that in mind.
* The reference assemblies for the compile check are Unity 2021.3, where `Rigidbody.linearVelocity` and
  `PhysicsMaterial` do not exist; the code therefore reads velocity through
  `GetPointVelocity(worldCenterOfMass)`, assigns it in `ResetTo` through `Rigidbody.velocity` (present in both
  versions; the Unity 6 rename warning CS0618 is suppressed at that one line),
  and configures the frame friction through `collider.material` (no type name). If `collider.material`
  returns null in a given Unity version the frame keeps the default friction (0.6). `frictionCombine` is
  left at Average for the same reason.
* `Rigidbody.angularDrag` is left at Unity's default (0.05/s) because the property name changed in Unity 6;
  this is negligible pitch damping compared with the gravity moment.
* `SetSpec` after the bike is built updates mass, power, grip and handling but not the built geometry
  (wheelbase, wheel radius, suspension); rebuild the bike for a different chassis.
* The combined-slip friction circle is the WheelCollider's own; `TireModel.CombinedSlip` is an estimate for
  telemetry and effects, not a force limiter.
* 0–100 km/h predicts 2.97 s, a hair under the 3.0 s lower bound of the brief (inside design.md's
  2.8–3.3 s PlayMode window). The limit is the wheelie/grip ceiling of the stock spec geometry
  (cgRearFraction 0.48, cgHeight 0.62), not the launch model.
* `ScriptedInputSource` from `Runtime/Shared` is reused rather than a new type.
* **WheelCollider ray tilt.** The suspension ray is fixed to the frame, so at pitch θ the simulated hub of the
  grounded wheel sits `r·cos θ` above the road with the contact `r·sin θ` ahead of it: the bike pivots about a
  bike-fixed contact patch, which is exactly the pivot design §7.2 and `BalancePointModel` describe
  (`tan θ_b = a / h`). Counter-rotating the colliders would move the physics to a round-wheel pivot
  (`atan(a / (h − r))`, about 18° higher) and away from the design's numbers, so the physics is left as designed and
  only the picture is corrected: `WheelVisual.clampToGround` lifts the visual hub back to one radius above the contact.
* **Suspension rest point.** `JointSpring.targetPosition` is set to 1 − sag / travel, following the WheelCollider
  manual (1 = fully extended, 0 = fully compressed), so the wheel rests `sag` into its travel. The direction cannot be
  confirmed without the editor; the PlayMode test `Suspension_RestsWithSag_AndTravelLeftBothWays` checks it, and
  `build.targetPositionZeroIsExtended` flips it if the wheels park at the wrong end.
* **Roll torque limit.** `TorqueLimit` stays at the design's 2.2 m·g·h (more than gravity's 1.0), so with gripping
  tyres the controller always wins; falls come from the grip-authority fade, not from a lower limit. The fade
  thresholds are the first thing to tune in PlayMode if low-sides come too early or too late.
* **Rumble output.** The legacy Input Manager has no vibration API and the Input System package is not available to
  the compile check, so `RumbleDriver` stops at published motor values (`LowMotor`/`HighMotor`, static
  `CurrentLow`/`CurrentHigh`) for an input backend to send to the pad. Its `intensity` slider and
  `lean.expertInvertSteer` are Inspector fields; `GameSettingsData` (Shared) has no entries for them yet.
* The crosswind needs an `IRoadNetwork` whose samples set `OnBridge`; without a road service there is no wind.
