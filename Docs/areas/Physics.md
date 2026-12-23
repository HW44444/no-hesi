# Physics area – motorcycle controller

Owner files: `Assets/Scripts/Core/Physics/`, `Assets/Scripts/Runtime/Physics/`, `Assets/Tests/EditMode/Physics/`, `Assets/Tests/PlayMode/Physics/`.

## 1. Design

The bike is a hybrid: Unity's `Rigidbody` + two `WheelCollider`s do contact, suspension and tyre slip;
every custom force is decided by an engine-independent Core model and applied by
`MotorcycleController.FixedUpdate` (100 Hz). The Core models are unit-tested under `dotnet test`
and the controller is a thin applier.

```
Input (IRiderInputSource.Read)
  -> road + weather     ONE road sample every `roadSampleInterval` steps: surface type, local wetness, bridge flag
  -> kinematics         speed along the horizontal heading; exact lean / pitch / heading rates
  -> WeightTransferModel CoM (rider offset + hang-off), tuck -> CdA   -> AddTorque (ShiftTorque; Rigidbody.centerOfMass stays as built)
  -> TireModel          mu per wheel -> WheelFrictionCurve    -> forward/sidewaysFriction; holdable lean
  -> EngineModel        rpm, clutch, gears, limiter, shift cut, TC -> rear WheelCollider.motorTorque (+ driveline inertia)
  -> AbsModel x2        slip-based brake modulation          -> WheelCollider.brakeTorque
  -> LeanModel          roll torque, steer angle, yaw assist  -> AddRelativeTorque (roll), AddTorque (yaw, world up), front steerAngle
  -> drag (+ crosswind on bridges), lift/downforce, rolling resistance, queued pitch torque
                                                               -> AddForceAtPosition / AddForce / AddRelativeTorque
  -> MotorcycleTelemetry published (TelemetryUpdated)
```

`TelemetryUpdated` is raised at the end of the controller's `FixedUpdate`, i.e. **before** PhysX integrates the forces
of that step: every value describes the state the step started from (one step, 10 ms, behind the forces just applied).

**Kinematics.** `SpeedMs`, `DistanceM`, the accelerations and the rolling resistance use the horizontal *heading*
(`MotorcycleController.HeadingOf`: the ground track of the wheel plane, `right × up_world`), not `transform.forward`,
which tips up in a wheelie (a 45° wheelie used to read 29 % slow on the speedo, the odometer, the police minimum speed
and the wheelie distance). The angular rates are the exact time derivatives of the telemetry angles:
`leanRate = ω·(up·sinθ − forward)/cos²θ`, `pitchRate = ω·(forward × up)/cosθ`, and the yaw rate is the heading rate
about the **world** vertical (`ω·up − right.y·(ω·lateral)/|right_h|`), which is what the lean model compares with
`v·κ`; the yaw assist is applied about the world vertical too. (Measured about the tilted body axes, a steady corner
at 45° read 29 % less yaw and 20°/s of phantom pitch rate.)

### Hierarchy (`MotorcycleBuilder`)
Root `Motorcycle` (layer Bike, tag Player) with the Rigidbody (mass = bike + rider, interpolation,
continuous-dynamic, maxAngularVelocity 30, solver 16/8, explicit inertia tensor), a frame `BoxCollider` (see below),
`FrontWheel`/`RearWheel` WheelColliders (radius, travel, spring/damper from the spec, the
collider centre placed so the wheel rests on y = 0 at static sag, `JointSpring.targetPosition` = 1 − sag / travel so
PhysX rests there too), `FrontWheelVisual`/`RearWheelVisual` (`WheelVisual` follows `GetWorldPose` and keeps the hub one
radius from the road in the wheel's own plane, see Limitations), a `RumbleDriver`, `BodyVisuals` (tank, seat, tail, fairing, screen, bars, forks,
swingarm, exhaust, lights from `PrimitiveFactory`), and the `RiderAnchor` (seat), `HeadAnchor`
(first-person camera) and `ChaseAnchor` transforms. The root origin is on the ground at mid-wheelbase
(x right, y up, z forward) which is also the Core `WeightTransferModel` frame.

**Frame box.** The bike pivots about the tyre contact line (the WheelCollider contact has no tyre width), so a box of
half-width w whose lower edge is b above the road touches down at `atan(b/w)`: 57.5° for the old fixed 0.42 × 0.33 m
box, inside the lean range of the strada, raiton and corsa. `MotorcycleBuilder.FrameBottomM` now raises the bottom per
bike (Core `ChassisGeometry.MinFrameBottomM`) until the edge clears the road at `spec.maxLeanDeg +
frameLeanClearanceDeg` (3°) with the cornering compression of the suspension (sag × (1/cos φ − 1)) included: 0.34 m
(vespo) … 0.42 m (raiton) … 0.45 m (corsa); the top of the box stays where it was. The frame material's friction
(`frameFriction`, 0.35) combines by **Minimum**, so the Inspector value is the one in force against the road.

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
Three regimes. **Locked**: clutch engaged, rear wheel grounded, wheel rpm above the stall zone – rpm follows
the wheel through `spec.OverallRatio(gear)` and the full `spec.EngineTorque(rpm, throttle)` (drive or
engine braking) goes to the wheel. **Slipping**: launch, clutch pulled, neutral or airborne – the crank integrates
with `spec.engineInertia`, the clutch transmits up to a capacity that ramps with rpm above idle
(`ClutchBite/FullIdleMultiple`) so the bike launches from 0 and never stalls (an idle governor holds idle). With launch control
(`spec.launchControlRpm`, ECU tier 3) the revs are capped there while the throttle is pinned off the line, and the bite
window moves up to it once they have reached it (lever in, waiting); from idle the ordinary bite applies. A free
airborne wheel is spun up without 100 Hz chatter. **Shifting** (design §6.7 shift cut; any bike with `quickshifter`
< 1, for `shiftTimeS`): the ignition is cut to the quickshifter fraction, that fraction of the engine torque still
reaches the wheel, and the revs are matched to the new gear – falling on the way up, blipped on the way down – so they
arrive on the wheel-imposed rpm exactly as the shift ends and the clutch re-locks with nothing to dump. (Before, the
clutch simply opened: an upshift flared into the limiter and then put 1.67× the locked torque through the wheel for
0.36 s; an automatic downshift hit the rear tyre with 3–4× its grip.) A full quickshifter (1) never unlocks.
Rev limiter: soft throttle cut over `LimiterSoftBandRpm` below the redline, total above it. Automatic box:
up at 95 % redline, or where the soft limiter begins to cut if a wide band puts that lower, once the wheel-derived rpm has stayed there for `UpshiftDwellS` (0.05 s, so one sample of wheelspin
does not change gear), down below 45 % if the lower gear stays under 90 %, anti-hunt interval 0.35 s; manual
`ShiftUp`/`ShiftDown` always honoured, over-rev downshifts refused, neutral only below 1.5 m/s.
**Traction control** (ECU tier 3, `spec.tractionControlSlip`): the controller feeds the rear wheel's forward slip to
`EngineModel.RearSlip` itself every step and carries the on/off switch (`tractionControl` Inspector field, set by
Progression's `RiderAssistApplier` from the save) across re-specs, so it works on a bike built alone.

**Driveline inertia** (`EngineModel.ReflectedInertiaKgM2`, `reflectEngineInertia`): with the clutch locked the engine
turns with the rear wheel, so the controller adds `engineInertia × ratio²` to the wheel (through `WheelCollider.mass`;
11.4 kg·m² in 1st against 0.77 for the bare wheel, 2.4 in 6th) – without it a surplus of 500 Nm spun the wheel up 15×
too fast, a full slide inside 50 ms, and the limiter chattered at the physics rate. The same inertia would also soak
up drive torque in the low gears, which the catalog's torque figures were not tuned for, so the controller adds the
torque that turns it at the bike's own (smoothed) acceleration, `I·a/r`: while the tyre grips no tyre force is spent
on it and the straight-line numbers are exactly those of the spec; only *slip* – wheelspin, lock-up – meets the big
inertia. The mass is only written when the inertia changes (gear change, clutch lock) and never during the
post-reset spin-up.

### LeanModel
* **Target lean**: `tan(phi_t) = steer · tan(phi_max · k(v)) · authority(v)` with the design curve
  `k(v)` (0.25 at 0, 0.6 at 40 km/h, 1 from 90 km/h), `phi_max = spec.maxLeanDeg` and `authority = min(1, (1+(vRef/vHigh)²)/(1+(v/vHigh)²))`
  (`vHigh = spec.highSpeedStabilityMs`, `vRef` = 40 m/s) so above 144 km/h a given stick deflection leans less and the
  bike needs deliberate input. Full steer still commands what the road asks for: at each bike's highest police minimum
  (80 % of its top speed, at most 200 km/h) it reaches 44–48° against the 42° of the tightest street turn, stock or with
  engine tier 3 (with `vRef` = 25 four bikes stopped at 35–40° and could not follow that turn; `RoadLayoutGeneratorTests`
  checks both limits, the tyres' and the bars'). The equivalent demanded curvature is `tan(phi_t)·g/v²`.
* **Lean limit = what the tyres can hold.** The controller steers to the kinematic radius of the lean, so the tyres
  must supply `g·tan(lean)`. The design curve alone asks for the mechanical `spec.maxLeanDeg` at 90 km/h: 58° on the
  stock bike needs 1.6 g from a tyre whose edge grip there is under 0.9, and a held steer key low-sided the bike at
  80–140 km/h in the dry. The target is therefore clamped to `Input.GripLeanLimitDeg`, which the controller computes
  every step with `TireModel.HoldableLeanDeg(wetness, surfaceGrip, gripLeanUtilisation)`: the lean at which
  `tan(lean) = 0.9 · mu(lean)` (bisection, because the edge-grip penalty lowers mu as the lean grows). Stock tyre:
  **47.0° warm and dry, 43.7° cold, 36.0° wet, 31.7° wet and cold or on wet paint**; the catalog ranges from 45.4°
  (vespo) to 47.8° (corsa) warm. `spec.maxLeanDeg` remains the mechanical limit (self-righting scale, frame
  clearance, the legacy weather limit `maxLean·sqrt(grip)`), reachable only with a far stickier tyre (mu above
  about 2.5 for 58° once the edge-grip penalty is counted). The limit
  follows a change of grip with `GripLeanLimitTimeConstantS` (0.25 s) so a painted line crossed in milliseconds does
  not twitch the target. `lean.limitLeanToGrip = false` restores the old behaviour (expert: grip is the rider's job).
* **Command lag, no dead time**: at speed (fades in 8..16 m/s) the lean target follows the bars through a first-order
  lag `LeanCommandLagS` (0.08 s – bar effort building the roll moment). The roll starts in the commanded direction on
  the very first step.
* **Countersteer** (design §6.3): a steer step flicks the **front wheel** the other way (`CountersteerSteerDeg` 2.5°
  per unit step at 16 m/s, × (16 m/s / v)², decaying with `CountersteerTimeConstantS`), which moves the contact
  patches out from under the bike and lets it fall into the turn. The bike itself does **not** lean the wrong way
  first (a real one does not either); the old wrong-way lean pulse is an option (`CountersteerLeanRad`, 0 by default)
  and the 90 ms delay line is gone.
* **Roll torque** (units of m·g·h): cascaded angle→rate controller `kd_eff·(clamp(kp/kd·err, ±maxRate) - rate)`
  with `kp = LeanStiffness·spec.leanResponse·(1+StiffnessSpeedGain·v/vHigh)`,
  `kd = LeanDampingGain·spec.leanDamping·(1+DampingSpeedGain·v/vHigh)`, rate limit
  `spec.leanRateDegPerS·RatePeakFactor/(1+RateSpeedGain·v/vHigh)`; plus the progressive self-righting
  `-(0.15·u + 0.85·u³)` (u = lean/maxLean, fed forward at the target so it only shapes the approach and
  resists going past the limit) and `OverLeanStiffness` beyond the lean limit. Saturated at `TorqueLimit`
  (2.2 m·g·h) at speed, `LowSpeedTorqueLimit` (0.6) at standstill; `AirborneAuthority` in the air.
* **Rate gain bounded by the rigid body.** The torque is applied once per 100 Hz step to a Rigidbody whose own roll
  inertia is small (25 kg·m² at 275 kg), so the per-step loop gain is `kd·m·g·h·dt / I_roll`: 1.8–2.15 at top speed
  on the three fast bikes, above 2 with any Handling upgrade – a 50 Hz bang-bang between the torque limits. The
  controller passes `Rigidbody.inertiaTensor.z` (`Input.RollInertiaKgM2`) and the model caps the applied gain at
  `RateLoopMaxStepGain` (0.8) × the dead-beat gain `I/(m·g·h·dt)` (1.20 for the stock bike; the rate demand keeps the
  nominal `kp/kd` ratio). `LeanResponseSimulator` passes the same inertia, so the tests measure the bounded loop.
* **Walking pace** (below `spec.lowSpeedStabilityMs`). Default `LowSpeedAssist = 1` is the design §6.2 walking mode:
  the controller keeps holding the bike up, the lean target fades to zero and the bars steer the front wheel directly,
  with a torque limit of 0.6 m·g·h (the rider's own balance: a lean past ~37° still goes over). `LowSpeedAssist = 0`
  is expert mode: the controller **and its damping** fade out (`LowSpeedDamping` 0.1), the bike topples at the pace of
  gravity (30° after 1.1 s from 2°, against 0.95 s for the free pendulum; with the damper left in it took 3.5 s) and
  `-LowSpeedSteerTorque·steer` lets the rider catch it by steering into the fall. `LowSpeedInstability` (default 0) is
  a difficulty knob on top. In either mode the rider's **feet come down** below `FootDownSpeedMs` (1 m/s): an upright
  hold limited to `FootDownMaxTorque` (0.35 m·g·h, ~20° of lean), so braking to a stop does not end in a topple.
* **Grip authority**: the roll torque stands for moments the tyres produce, so everything the tyres would have to
  generate (tracking, self-righting, the over-lean spring, the bar push) and the yaw assist are multiplied by
  `GripAuthority` = 1 up to a combined slip of `GripFadeSlipStart` (1.2; 1.0 = friction peak) falling to 0 at
  `GripFadeSlipEnd` (2.2). A sliding tyre leaves the bike to gravity, so low grip + lean ends in a real fall
  (over-lean low-side / Fall / ExtremeLean in the Crash area) instead of a held drift. The front's slip always counts;
  the rear's is weighted by `|lean| / RearSlipLeanFullDeg` (20°) because a wheelspin launch or a locked rear brake in a
  straight line does not take the balance away. The feet-down hold is the rider's legs and does not fade.
* **Expert mode** (design §6.3): `InvertSteerAtSpeed` flips the sign of the bar input above `InvertSteerSpeedMs`
  (30 km/h, blended over `InvertSteerBlendMs`); only the input mapping changes (`Output.MappedSteer`).
* **Reverse**: fades and gains use |v|, but the kinematic yaw and the lean-following steer use the signed speed; the
  yaw assist is withdrawn while rolling backwards.
* **Steer angle**: direct `steer·maxSteerDeg·steerResponse/(1+v/vLow)` at walking pace, blending
  (vLow..2.5·vLow) into the lean-following geometric angle `atan(wheelbase·g·tan(lean)/v²)` plus the
  counter-flick.
* **Yaw assist ("tyre camber thrust")**: torque `YawAssistGain·I_yaw/τ·(v·κ_lean - yawRate)` capped at
  `YawAssistLimit·m·g·h`, about the world vertical, so the bike turns at the kinematic radius of its lean even when
  WheelCollider slip is imperfect. `LateralComShiftM = HangOffFraction·h·sin(lean)` (the one hang-off knob).
* **`LeanModel.BalanceSteer`**: the steer-into-the-fall reflex of scripted riders (`BikeTestRig.BalanceSteer`, the
  Scenes scenario runner). It is right at walking pace in expert mode and a positive-feedback loop at speed (steer
  follows lean, lean target follows steer: every catalog bike ran to full lean within a second), so it fades out
  between 2 and 4 m/s; with the bars centred the controller holds the bike upright by itself.

### TireModel
`mu = lerp(tireGripDry, tireGripWet, wetness) · surfaceGrip · f_load · f_lean · f_warm` (never below 0.05; one formula
for `FrictionCoefficient` and `Evaluate`), where `surfaceGrip` is the **surface-type** factor only and `wetness` is
the **local** wetness of the surface sample. The weather's wet-grip multiplier is already inside the sample, so the
controller strips it with `TireModel.SurfaceTypeGrip(sample, localWeatherGrip)` and rain is counted once (through
`wetness`). The multiplier inside the sample is the *local* one: `TireModel.LocalWeatherGrip(weatherGrip,
weatherWetness, localWetness) = lerp(1, weatherGrip, localWetness / weatherWetness)`, which is exactly what
Environment's `SurfaceProvider` builds for a tunnel deck (35 % of the wetness, grip lerped by 0.35). (Stripped with
the global multiplier, asphalt in a tunnel read as surface factor 1.40 and the wetness was forced back up to the
weather's.) `f_load = (load/ref)^-k` (doubling the load loses `tireLoadSensitivity`), `f_lean` = 1 up to 45°, 0.7 at
`maxLeanDeg`, then -0.03/deg to a 0.3 floor, `f_warm` 0.85→1 over `tireWarmupS` of rolling minus 5 % at
full wetness (`SetWarmup01` sets it directly). Emits `WheelFrictionCurve` values (extremum = mu, asymptote 0.75/0.8
mu, slips 0.2/0.6 and 0.25/0.6 **divided by the spec's tyre stiffness**, curve stiffness always 1), a combined-slip
estimate `sqrt((fs/fsExt)²+(ss/ssExt)²)` (1 = the peak on any tyre), the forward slip referred to a tyre of stiffness 1
(`WheelGrip.ReferredForwardSlip` = slip × stiffness, which the ABS and the traction control act on, so their thresholds
sit at the same share of the peak on every tyre),
`HoldableLeanDeg` (the lean limit above), `RearGripCarryingAll` (what the Wheelie area's traction limit uses) and `TireFrictionParams.Evaluate(slip)`, an approximation of the curve's
shape for the Core simulators and tests.

Grip is counted once. Unity multiplies a `WheelFrictionCurve`'s values by its `stiffness`, so handing
`front/rearTireStiffness` on as that factor scaled the peak: the entry bike (0.85) had 15 % less grip than the lean limit,
the braking figures and the garage assumed and low-sided with the stick held over, and tyre tier 3 gave +27 % instead
of +10 %. The stiffness now only steepens the curve (Pacejka's cornering stiffness): the peak is at a slip of 0.235 on
the Vespo, 0.2 on the reference tyre and 0.16 on a Corsa with tier 3 tyres, and its height is `mu` everywhere.

### WeightTransferModel
CoM = (lateral shift + rider.x, `cgHeight` + rider.y, `(cgRearFraction-0.5)·wb` + rider.z). The lateral shift is the
caller's when `Input.UseLateralShift` is set (the controller always supplies the lean model's hang-off, zero
included, so `lean.hangOffFraction` is the single knob and 0 really switches it off); stand-alone the model uses its
own `HangOffFraction · h · sin(lean)`. Loads (used by the Core simulators; the controller takes the real ones from
the WheelColliders): static split by CoM position, transfer `m·ax·h/wb`, clamped to [0, weight] with the
sum preserved. Also `LiftAccel`, `StoppieDecel`, tuck (automatic 40→55 m/s, given up again in proportion as the rider moves
back: `TuckFraction`, design §6.8; `weightBackTuckFraction` 0 = a rider sitting back is upright in the wind, so weight back never cuts
drag) and the CdA blend. The wheelie model's drag uses the same rule.
`ApplyRiderOffset` moves the combined CoM **1:1**; until it is called the controller maps the
`RiderWeight` input itself (`riderWeightShiftM` fore/aft, `riderWeightShiftHeightM` down when back).

### AbsModel
Per wheel, on the slip referred to a tyre of stiffness 1 (`WheelGrip.ReferredForwardSlip`). Slip ≥ the release threshold lets the brake go **completely** (towards zero at `ReleaseRate`; held where it
is once the slip is falling again, `RecoverySlipDrop`); slip ≤ `ReapplySlip` brings it back quickly to `HoldFraction`
(0.9) of the level that locked the wheel and then slowly (`SlowReapplyRate`) beyond it, probing for the limit. The
lever torque is a ceiling, never a floor. (The old floor of `1 − absStrength` of the lever torque was above the front
tyre's grip in the wet on every catalog bike, so a full front brake locked the wheel despite ABS.) `spec.absStrength`
is the quality of the system: the release threshold is interpolated from `WeakReleaseSlip` (0.20) at strength 0 to
`ReleaseSlip` (0.12, design §3.3) at 1, the release rate from half to full; 0 switches ABS off. Inert below
`MinSpeedMs` and when airborne. The rear uses `absStrength · rearStrengthFraction`. In the one-wheel model of the
tests (wheel inertia, friction curve, load transfer, 100 Hz ABS with 12 sub-steps) every catalog bike recovers on dry,
cold, wet and wet-paint surfaces with 70–85 % mean utilisation of the grip.

### PullOverModel
Rides the bike once the run is over without a crash (`SetRideOver`): throttle shut, brakes for `DecelMs2` (4 m/s², 70 %
front, eased off to nothing at 50° of lean), and the steer whose lean gives the road's curvature corrected towards the
held line (critically damped over the distance ridden in `PathTimeS`, 1.2 s). It returns an ordinary `RiderInput`; the
controller undoes the expert mode's inverted bars. Through the lean controller's plant every catalog bike stops from
100 km/h in about 96 m and stays within 1.6 m of its line in the tightest street turn from 150 km/h (80 % of the top speed on the Vespo).

### ChassisGeometry
Frame-box ground clearance at lean (`FrameEdgeClearanceM`, `MinFrameBottomM`), the suspension's extra cornering
compression (`CorneringCompressionM`) and the static sag as the builder sets it (`StaticSagM`).

### Simulators (Core, used by tests and for tuning)
`LongitudinalSimulator`: 1-D engine + loads + tyres + drag + rolling with grip, wheelie and stoppie caps. The
wheelie cap is the moment balance the controller really applies: `F = m·LiftAccel + R − D·aeroOffset/h − L·wb/h`
(drag 0.1 m above the CoM, lift at the front axle), not `m·LiftAccel + D + R`. `Reset`, `TimeToSpeed` and
`BrakingDistance` take `warmTires` (default true); the game starts every `ResetTo` on cold tyres.
`LeanResponseSimulator`: inverted-pendulum plant for the lean controller (gravity, centripetal term,
bicycle-model path curvature with lag, yaw assist); it hands the model the rigid body's roll inertia and, optionally,
a friction lean limit (`Settings.GripLeanLimitDeg`).

## 2. Measured numbers (stock `BikeSpec`, EditMode simulations)

Model predictions from the Core simulators (no WheelCollider). "Warm" = tyres at temperature, which is what the
design's reference numbers describe; "cold" = as every `ResetTo` leaves them (85 % grip, warming over 20 s of riding).
The Scenes scenario runner warms the tyres for its 0–100 and 100–0 measurements (`SetTyreWarmup(1)`).

| Quantity | Warm | Cold start | Target |
|---|---|---|---|
| 0–100 km/h | **3.00 s** (1st gear, wheelie/grip capped) | 3.54 s (grip-limited) | 3.0–3.6 s (design 3.0, scenario 16: 2.8–3.3) |
| 0–200 km/h | 6.66 s | 8.07 s | ≈ 7.5 s |
| Top speed | **292.8 km/h** in 6th at 13 230 rpm | same | 290–300 |
| 100–0 km/h, front brake only | **43.6 m** (ABS utilisation 0.7) | 51.4 m | 40–45 m |
| 100–0 km/h, both brakes | 38.4 m | 42.9 m | ≈ 38 m (scenario 16: 34–42) |

| Quantity | Model prediction | Target |
|---|---|---|
| 45° lean at 100 km/h | **0.49 s** (steer 0.62), overshoot 3 % | 0.45–0.6 s |
| Steer step +1 at 30 m/s | front wheel −0.71° at once; lean +0.6° after 0.03 s, +5.5° at 0.1 s, +16.9° at 0.2 s; never negative | wheel flicks away, roll starts the commanded way |
| Full-steer target at 100 / 144 / 216 km/h | design curve 58° / 58° / 45°, clamped to the holdable lean | ≤ holdable lean |
| Holdable lean (0.9 of peak friction) | 47.0° warm dry · 43.7° cold · 36.0° wet · 31.7° wet + cold · 38.2° dry metal plate | `tan(lean) ≤ 0.95·mu(lean)` for every catalog bike |
| Rate-loop step gain at top speed | ≤ 0.8 on every bike and Handling tier (unbounded: up to 2.5) | < 1 |
| Expert mode, 1.5 m/s, no input, 2° start | 30° after 1.11 s (free pendulum 0.95 s) | paced by gravity |
| Walking mode (default), 0–6 m/s | returns upright from 6°; from ≤ 30° at a stop | never falls by itself |
| Upshift without quickshifter (vespo, kestrel, strada) | peak drive after the shift = 1.00 × the locked torque of the new gear; no rev flare | ≤ 1.1 × |
| Automatic 2→1 downshift, same bikes | back-torque ≤ the engine braking of 1st | no chirp |
| ABS, full lever, wet / wet paint | longest lock < 0.25 s, utilisation 0.7–0.85, all six bikes, front and rear | wheel always recovers |

## 3. Tuning guide

All Inspector fields are on `MotorcycleController` (copied to the Core settings every step, so changes
apply live) and `MotorcycleBuilder.BuildSettings` (read once when the hierarchy is built).

**Feel**
* `lean.leanStiffness` (9) – quicker lean response; too high overshoots. `lean.leanDampingGain` (0.2) –
  more = calmer, slower (the applied gain is capped by `rateLoopMaxStepGain`, 0.8 of the rigid body's dead-beat gain;
  raise that only together with a smaller fixed time step). `lean.ratePeakFactor` (1.4) × `spec.leanRateDegPerS`
  caps the roll rate; `rateSpeedGain` (0.4) slows direction changes at speed (gyroscopic feel).
  `lean.leanCommandLagS` (0.08) – how softly a steer step turns in (no dead time).
* `lean.limitLeanToGrip` (on) / `gripLeanUtilisation` (0.9) – how much of the tyres' lateral grip a held steer input
  may use; 1 rides the limit, off lets the stick ask for the mechanical lean limit. `gripLeanLimitTimeConstantS` (0.25).
* `lean.authorityReferenceMs` (40) – speed above which the stick gets less lean per deflection; lower it
  for a calmer highway bike, but below about 35 the bars can no longer follow the tightest street turn at 200 km/h.
* `lean.countersteerSteerDeg` (2.5), `countersteerTimeConstantS` (0.1) – size and duration of the front-wheel
  counter-flick. `countersteerLeanRad` (0) – optional wrong-way lean pulse (0.3 = the bike visibly dips the other way
  first; unrealistic, off by default).
* `lean.lowSpeedAssist` (1 = design §6.2 walking mode; 0 = expert, balance by hand), `lowSpeedTorqueLimit` (0.6),
  `lowSpeedDamping` (0.1, expert: how much of the damper survives at a stop), `lowSpeedInstability` (0 = real
  gravity only; raise it to make walking-pace falls quicker than physics), `lowSpeedSteerTorque` (0.5, expert: bar
  authority to catch a fall), `footDownSpeedMs` (1; 0 = no feet), `footDownStiffness` / `Damping` / `MaxTorque`.
* `lean.gripFadeSlipStart/End` (1.2 / 2.2) – how soon a sliding tyre lets the bike fall; raise both for a more
  forgiving bike. `lean.rearSlipLeanFullDeg` (20). `lean.expertInvertSteer` + `expertInvertSpeedMs`.
* `stabilityAssist` – +25 % righting, 50° limit (design §3.3; the friction limit still applies below it). The limit is a
  cap: up to it the bars command the same lean as without the assist.
* `lean.yawAssistGain` (1) – 0 relies purely on WheelCollider lateral slip (the bike then runs wider than
  the kinematic radius); 2 is very "on rails".

**Performance**
* 0–100: `build.forceAppPointFraction` must stay near 0 for wheelies; the launch is shaped by
  `engine.clutchBiteIdleMultiple` (1.5) / `clutchFullIdleMultiple` (4.0) (lower = harder launch) and
  `clutchCapacityFactor` (1.6). Top speed is pure drag vs power (`spec.dragCdA`, `peakTorqueNm`, curve).
* Braking: `spec.frontBrakeTorqueNm`, `abs.releaseSlip` (0.12 at full strength) / `weakReleaseSlip` (0.20) /
  `reapplySlip` (0.06) – higher slip targets use more of the friction peak (shorter stops, more stoppie risk);
  `abs.holdFraction` (0.9) and `slowReapplyRate` (1/s) set how deep and how often it cycles; `releaseRate` (60/s),
  `reapplyRate` (20/s), `recoverySlipDrop`, `rearStrengthFraction`.
* Driveline: `reflectEngineInertia` (on; untick if a gear change visibly disturbs the rear wheel in your Unity
  version – `WheelCollider.mass` is written at run time), `drivelineAccelSmoothingS` (0.05), `engine.upshiftDwellS`
  (0.05), `tractionControl`.
* Grip: `tire.*` slips (for a tyre of stiffness 1; divided by `spec.front/rearTireStiffness`) and ratios map onto `WheelFrictionCurve`; `leanPenaltyAtMaxLean` (0.7)
  sets how much edge grip is left; `warmupStartFactor` (0.85).

**Hierarchy** (`build.*`): inertias (roll 25 / pitch 60 / yaw 48 kg·m² at 275 kg) – pitch inertia sets
how quickly a wheelie develops, roll inertia bounds the lean controller's rate gain; frame box width / lowest
bottom / `frameLeanClearanceDeg` (3) / `frameMinHeightM` and `frameFriction` (0.35, combined by Minimum: the value a
downed bike really slides on); substeps (5 m/s, 12/15) for WheelCollider stability at 100 Hz; anchor offsets; colours.

**Sampling**: `roadSampleInterval` (2 steps): one `IRoadNetwork.Sample` serves the tyres and the crosswind; a road
network that fills `RoadSample.Surface` (the real one) is used directly, otherwise `IWeatherState.SurfaceAt`.

**Aero**: `aeroCentreHeightOffsetM` (0.1) – drag above the CoM lifts the nose slightly at speed.
`aerodynamicLift` + `liftPointWheelbaseFraction` (1 = front axle): `0.5·ρ·spec.liftCoefficient·v²` along the bike's up
axis (design §6.8; −0.03 winglets ≈ −65 N at 60 m/s, steadier front, wheelies harder through the real moment balance).
`crosswind`, `crosswindMaxMs` (4), `crosswindNoiseHz` (0.12), `crosswindFadeS` (1.5), `sideCdA` (0.9): on
`RoadSample.OnBridge` a slow two-sine gust blows along the road's right vector; the air velocity seen by the bike is
`v − wind` and the drag uses the side area across the bike, about 85 N at 40 m/s in a full 4 m/s gust (design §5.7).

**Reset**: `spinUpWheelsOnReset`, `spinUpMaxSteps` (6), `spinUpMaxTorqueNm`, `spinUpToleranceFraction` (0.03).

**Landing effects** (requested by the Crash area): `landingJitterAmplitudeDeg` (4), `landingJitterHz` (9),
`landingSpeedLossS` (0.25).

**After the run** (`pullOver.*`): `decelMs2` (4), `frontShare` (0.7), `brakeReleaseLeanDeg` (50), `pathTimeS` (1.2),
`minPathM` (10), `maxLeanDeg` (42), `edgeMarginM` (1: how far inside the open lanes the held line stays).

**Rumble** (`RumbleDriver` + `PadVibration` on the bike; the saved `rumbleIntensity` overwrites `intensity`, and the saved
`expertSteering` overwrites `lean.expertInvertSteer`, both through `RiderAssistApplier`; `build.addRumbleDriver`): `intensity` slider, `tuning.*` (engine load → low
motor, tyre slip → high motor, bumps, gear-change, near-miss and police-threat pulses).

**Other**: `acceptAssistInput` – accept the WheelieSystem's assist shaping (there is no assist torque or pitch damping
in the controller); `riderShiftTimeS` (0.35) for the fallback rider-weight mapping;
`build.targetPositionZeroIsExtended` (see Limitations).

## 4. Public API (`MotorcycleController`)
`Spec`, `Telemetry`, `Body`, `RiderAnchor`, `HeadAnchor`, `ChaseAnchor`, `FrontWheel`, `RearWheel`,
`Velocity`, `IsCrashed`, `CurrentGripMultiplier` (the weather's), `LocalWeatherGripMultiplier` (at the bike's own
position), `ReflectedEngineInertia`, `LastInput`, `Engine`/`Lean`/`Tires`/`WeightTransfer`
(the live models), `LastLeanOutput`, `LastWeightOutput`, `RiderOffset`;
`SetInputSource(IRiderInputSource)`, `ResetTo(pos, rot, speed)` (sets the pose and assigns the velocity at once, so the
very next telemetry reports it with no ±v/dt acceleration spike; spins both wheels up to the road speed over a few
steps, during which slip and acceleration read as settled; resets every model, the crashed flag, the external rider
offset, the published wheelie info and the cached lean/weight outputs),
`ApplyRiderOffset(Vector3)`, `AddPitchTorque(float)` (+ nose up, applied next step; the single external pitch hook),
`ApplyAssistInput(rearBrake01, throttleScale01)` (one-shot input shaping for the next step, design §7.8),
`ApplyLanding(jitterS, speedLossFraction)` (design §7.6), `SetBodyMass(kg)` (mass **and** the explicit inertia
tensor; used by SetSpec and the crash system), `SetTyreWarmup(0..1)` (ResetTo leaves the tyres cold),
`static HeadingOf(Transform)`, `SetCrashed(bool)`, `SetRideOver(bool)` / `IsRideOver` (the run ended without a crash: the
bike stops by itself in its lane and the player's controls are read but ignored, because they work the summary screen;
cleared by `ResetTo`), `SetWheelieInfo(balancePointDeg, marginDeg, active)`,
`Configure(spec, build, visuals)`, `SetSpec(spec)`, `event TelemetryUpdated`; read-outs `CurrentCrosswindMs`,
`LastLiftForceN`, `LastSurfaceTypeGrip`, `SpinUpStepsLeft`, `LandingJitterLeftS`, `LandingSpeedToShedMs`. Registered as `IPlayerMotorcycle` in `Awake`.
`MotorcycleBuilder.Build(spec, parent, withVisuals = true[, settings])` returns a ready controller.
PlayMode: `BikeTestRig.CreateFlatGround`, `CreateBike`, `AttachScriptedInput`, `SimulateSeconds`,
`BalanceSteer` (faded out above walking pace), `HoldSpeedThrottle`, `TestWeather` (`SurfaceTypeGrip`,
`LocalWetnessScale` for a sheltered deck).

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
  returns null in a given Unity version the frame keeps the default friction (0.6). (Where a type name is needed, in
  the road and the physics test scene, an alias picks `PhysicsMaterial` or `PhysicMaterial` by `UNITY_6000_0_OR_NEWER`.) `frictionCombine` is set to
  Minimum through an inferred enum conversion (value 2 in both `PhysicMaterialCombine` and `PhysicsMaterialCombine`).
* `Rigidbody.angularDrag` is left at Unity's default (0.05/s) because the property name changed in Unity 6;
  this is negligible pitch damping compared with the gravity moment.
* `SetSpec` after the bike is built updates mass, power, grip and handling but not the built geometry
  (wheelbase, wheel radius, suspension); rebuild the bike for a different chassis.
* The combined-slip friction circle is the WheelCollider's own; `TireModel.CombinedSlip` is an estimate for
  telemetry and effects, not a force limiter.
* 0–100 km/h predicts 3.00 s on warm tyres and 3.54 s on the cold tyres every `ResetTo` leaves (design §6.6), which
  is outside design.md's 2.8–3.3 s scenario-16 window; the Scenes scenario runner therefore warms the tyres before
  its 0–100 and 100–0 measurements. The warm limit is the wheelie/grip ceiling of the stock spec geometry
  (cgRearFraction 0.48, cgHeight 0.62), not the launch model.
* **Lean angle vs the design table.** Design §6.9 lists a maximum lean of 55–60° "by lean clamp", but with the
  design's own tyre (mu 1.25, edge-grip factor 0.78 at 57°) a point-contact tyre holds `atan(mu)` ≈ 47–49°; 57° needs
  1.54 g. The lean a steer input commands is therefore limited by grip (47° warm on the stock tyre), and
  `spec.maxLeanDeg` is the mechanical limit only. Reaching the design's angles honestly needs a tyre-profile model
  (the contact patch moving round a wide tyre lowers the effective lean by 6–8°) plus a milder edge-grip penalty;
  `lean.limitLeanToGrip = false` restores the old clamp-only behaviour, in which a held full-steer input slides.
* **Expert mode crossover.** With `lowSpeedAssist = 0`, between roughly 0.6 and 0.9 × `lowSpeedStabilityMs` neither
  steering into the fall (walking pace) nor the fading-in lean controller balances the bike reliably; ride through
  that band. The default walking mode has no such band.
* **`WheelCollider.mass` at run time.** The driveline inertia is carried as wheel mass and written on gear changes and
  clutch lock/unlock. Unity documents the property as the wheel's own mass (its moment of inertia ½·m·r²); that a
  change does not disturb the wheel's rotation could not be confirmed without the editor. The PlayMode test
  `Driveline_EngineInertiaRidesOnTheRearWheelWhileTheClutchIsLocked` checks it; `reflectEngineInertia` switches it off.
* The yaw assist uses the estimate `m·wheelbase²/8` for the yaw inertia (70 kg·m² against the Rigidbody's 48 on the
  stock bike), so its time constant is about 0.17 s rather than `yawAssistTimeConstantS` 0.25 s.
* Telemetry is published before the step's forces are integrated (see §1): `architecture.md` says "after
  integration", which a `FixedUpdate` callback cannot be.
* `ScriptedInputSource` from `Runtime/Shared` is reused rather than a new type.
* **WheelCollider ray tilt.** The suspension ray is fixed to the frame, so at pitch θ the simulated hub of the
  grounded wheel sits `r·cos θ` above the road with the contact `r·sin θ` ahead of it: the bike pivots about a
  bike-fixed contact patch, which is exactly the pivot design §7.2 and `BalancePointModel` describe
  (`tan θ_b = a / h`). Counter-rotating the colliders would move the physics to a round-wheel pivot
  (`atan(a / (h − r))`, about 18° higher) and away from the design's numbers, so the physics is left as designed and
  only the picture is corrected: `WheelVisual.clampToGround` moves the visual hub back to one radius from the road,
  measured in the wheel's own plane (so a leaned wheel, whose hub is lower only because it is tilted, is left on the
  bike; the clamp used to lift it by r·(1 − cos lean), 9 cm at 45°). The cylinder tyres have a square shoulder, which
  still cuts into the road by half the tyre width × sin(lean) when leaned: an art limitation of the primitives.
* **Suspension rest point.** `JointSpring.targetPosition` is set to 1 − sag / travel, following the WheelCollider
  manual (1 = fully extended, 0 = fully compressed), so the wheel rests `sag` into its travel. The direction cannot be
  confirmed without the editor; the PlayMode test `Suspension_RestsWithSag_AndTravelLeftBothWays` checks it against
  the expected rest points (sag/travel = 0.34 front, 0.20 rear ± 0.10; the mirrored 0.66 / 0.80 fail), and
  `build.targetPositionZeroIsExtended` flips it if the wheels park at the wrong end.
* **Roll torque limit.** `TorqueLimit` stays at the design's 2.2 m·g·h (more than gravity's 1.0) at speed, so with
  gripping tyres the controller always wins; falls come from the grip-authority fade, not from a lower limit. The fade
  thresholds are the first thing to tune in PlayMode if low-sides come too early or too late. Because the lean target
  now respects the grip, a low-side needs the rider to overload the tyres (brake or throttle at the lean limit, a
  slippery patch mid-corner), not merely to hold the stick over.
* **Rumble output.** The legacy Input Manager has no vibration API, so `PadVibration` sends the motor values through
  XInput: Xbox-type pads on Windows 8 and later. Other pads and platforms stay still; `PadVibration.Motors` takes another
  `IPadMotors`. Which pad is in use is guessed from whose state changed last (`PadActivity`, Core).
* The crosswind needs an `IRoadNetwork` whose samples set `OnBridge`; without a road service there is no wind.
* Unity is not installed: none of the PlayMode scenarios has run. The new ones (ABS in the wet, shift without
  quickshifter, driveline inertia, traction control on a bare bike, sheltered surface, frame clearance, walking mode)
  and the tightened old ones assert the behaviour the Core models predict; their tolerances are the first thing to
  revisit in the editor.
