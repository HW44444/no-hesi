# Wheelie area – balance point, rider weight, loop-out, scoring

Owner files: `Assets/Scripts/Core/Wheelie/`, `Assets/Scripts/Runtime/Wheelie/`, `Assets/Tests/EditMode/Wheelie/`,
`Assets/Tests/PlayMode/Wheelie/`.

## 1. Design

Nothing here makes the bike wheelie. The rear `WheelCollider` pushes the contact patch forward a full `cgHeight`
below the centre of mass and gravity does the rest (see `Docs/areas/Physics.md`, `forceAppPointFraction = 0`).
This area *describes* the wheelie so that the HUD, the assist, the loop-out detector and the money can reason
about it, and it moves the one thing the rider controls besides throttle and brake: the centre of mass.

```
MotorcycleController.FixedUpdate (order -100)  →  Telemetry, LastInput
WheelieSystem.FixedUpdate (order 50):
    rider weight  → smoothed (0.3 s full travel) → BalancePointModel.RiderOffset → controller.ApplyRiderOffset
    balance point → BalancePointModel.BalanceAngleDeg / MarginDeg → controller.SetWheelieInfo (→ telemetry, HUD)
    loop-out      → LoopOutDetector.Step (timed §7.5 rule, hard angle, moment balance) → RunEvents.RaiseCrashed(LoopOut) once (+ controller.SetCrashed)
    tracking      → WheelieTracker.Step → RunEvents.WheelieStarted / WheelieEnded(WheelieResult with Reward)
    assist        → WheelieAssistModel.Shape → controller.ApplyAssistInput(rearBrake, throttleScale) (front up only; input shaping, no torque)
    lift bias     → debug aid only, off by default (applyLiftBias): nothing in the code produces a wheelie
    landing       → hard touchdown nudges the rider offset forward for 0.3 s; the suspension does the rest
    stats         → WheelieStats (count, loop-outs, longest, total distance, money) for the RunDirector
```

### BalancePointModel (Core)

Pivot `P` = rear contact patch. In the bike frame the combined CoM sits `a` ahead of and `h` above `P`:

```
a = cgRearFraction·wheelbase + z_rider        z_rider = riderWeightShiftM · ease · riderRangeScale · w
h = cgHeightM + y_rider                       y_rider = −riderWeightShiftHeightM · ease · riderRangeScale · clamp01(−w)
```
(`w` = rider weight −1 back .. +1 forward, `ease` = `spec.wheelieEase`; the same offset is handed to
`ApplyRiderOffset`, which the physics applies 1:1 to `Rigidbody.centerOfMass`.)

With the bike rotated nose-up by `θ` about `P`:

```
x(θ) = a·cos θ − h·sin θ = d·sin(θ_b − θ)      forward distance of the CoM from P
y(θ) = a·sin θ + h·cos θ = d·cos(θ_b − θ)      height of the CoM above P
d = sqrt(a² + h²),   tan θ_b = a / h            balance angle (x(θ_b) = 0)
```

Moments about `P`, positive nose-up (`NetMomentNm`):

| Term | Expression | Why |
|---|---|---|
| gravity | `−m·g·x(θ) = −m·g·d·sin(θ_b − θ)` | restoring below `θ_b`, tipping beyond it (the loop-out) |
| drive | `+F_drive·y(θ)` | the tyre pushes the pivot forward below the CoM; equivalent to the design's `m·a_x·y(θ)` with `a_x = F/m` |
| rear brake | `−min(F_rb, F_rb,max)·y(θ)·rearBrakeAuthority` | the tyre pulls the pivot back; `F_rb,max = min(rearBrakeTorqueNm / r, μ·m·g)` |
| aero | `+D·c_aero·cos θ`, `D = ½ρ·CdA·v²` | drag acts `c_aero` (0.1 m, the controller's `aeroCentreHeightOffsetM`) above the CoM |
| damping | `−c·θ̇` | the Rigidbody's angular drag (0.05/s × 60 kg·m² ≈ 3 Nm·s) |

Derivation of the drive term: take moments about the CoM. The ground force `F` (forward) acts at `P`, `y(θ)`
below the CoM → nose-up `F·y`. The normal force `N ≈ m·g` acts at `P`, `x(θ)` behind the CoM → nose-down
`N·x`. Drag acts at the aero centre, `c_aero·cos θ` above the CoM → nose-up. So `I·θ̈ = F·y − m·g·x + D·c_aero·cos θ`,
which is the design's `m·a_x·y − m·g·x − M_rb − M_aero` once `F = m·a_x + F_rb + D` is substituted (the
rear-brake force appears with the same lever `y(θ)` as the drive, and the drag's own `D·y` cancels against
the lever change). The brake lever is therefore `y(θ)` (≈ `h` at low pitch), not the wheel radius: the brake
torque between wheel and swingarm is internal to the rigid body; what pitches the bike is the ground force it
produces. The inertia about the pivot is `I_P = I_cm + m·d²` with `I_cm` = the builder's pitch inertia.

Useful outputs: `BalanceAngleDeg(w)`, `MarginDeg(pitch, w)`, `LiftAccelG(w) = a/h`, `RequiredDriveForceToHold(pitch, w, v)
= (m·g·x − M_aero)/y` (negative past balance: brake, don't drive), `MaxRearBrakeMomentNm`, `IsRecoverable`
(pitch < balance + 8° and rate < 60°/s), `CanRearBrakeRecover` / `NetMomentWithFullBrakeNm` (throttle shut, full
rear brake: can the rotation still be reversed?), `IsLoopOut` (the instantaneous cases only: pitch > 75°, or
still rotating nose-up where even the full rear brake leaves a nose-up net moment), `LiftBiasMomentNm` (debug aid)
and `Step()` which integrates the moment equation for tests and estimates.

### LoopOutDetector (Core)

The stateful loop-out decision of design §7.5. A loop-out is called when (a) the pitch has been past
`balance + OffsetDeg` (12°) **while still rotating nose-up** for `ConfirmS` (0.2 s, continuous), (b) the pitch passes
the hard angle (75°), or (c) `BalancePointModel.IsLoopOut` says the brake can no longer win. A rider who crosses the
offset while already bringing the nose down is never crashed by an angle alone: at balance + 18° the stock rear
brake still has 2.3× the gravity moment, so that wheelie is recoverable and the detector leaves it alone.
`LoopOutAngleDeg` (balance + offset, capped by the hard angle) is the HUD's red band. Latched until `Reset()`.

Numbers for the stock `BikeSpec` (a0 0.686 m, h0 0.62 m): neutral θ_b 47.9°, back (−0.25 m, −0.08 m) 38.9°,
forward 56.5°; lift thresholds 1.11 g / 0.81 g / 1.51 g. design.md's reference bike (a 0.66, h 0.58): 48.7°,
1.14 g, back 40.7°, forward 54.1° (EditMode tests check all of these).

### WheelieTracker (Core)

`Idle → Lifting` when the front leaves the ground; `→ Active` (event `Started`) once it has been airborne for
`StartAirborneS` (0.15 s) **and** pitch exceeds `StartPitchDeg` (8°); `Updated` every step; `Ended` when the
front has been back down for `EndGroundedS` (0.1 s), or at once on a loop-out or crash. A touch shorter than
0.1 s is a hop and the wheelie continues. Hops that never reach `Active` produce nothing. The result carries
distance and duration from the lift to the touchdown, max angle, time-averaged angle, speed and balance point,
the average `|pitch − balance|` while pitch > 15°, the nose-down rate at touchdown and

```
landingQuality = clamp01(1 − rate/60°/s) × (1 − 0.5·clamp01(speedLost/5 m/s))
```
where `speedLost` is the speed drop during the 0.1 s confirmation window. Loop-outs and crashes give quality 0.

### WheelieScorer (Core)

design §7.9, with the Progression economy's defaults so both price a wheelie identically:
`money = distance·2·angleFactor·speedFactor + durationBonus`; `angleFactor = lerp(1, 2, (θ_avg − 15°)/(θ_b − 15°))`,
`speedFactor = lerp(1, 1.5, (v_avg − 60 km/h)/140 km/h)`, `durationBonus = 50 per full 5 s (max 400)`.
A loop-out pays 0, a slam landing (quality ≤ 0.25) pays half, the assist pays 60 % (§7.8). The worked example
(180 m, 6.2 s, 32°, θ_b 48.7°, 105 km/h) gives 679 (the design text rounds the factors and says 676).
`Score()` returns the full breakdown for toasts.

### WheelieAssistModel (Core)

Input shaping exactly as design §7.8, no hidden torque: once the pitch passes `StartFraction · θ_b` (0.9) the assist
asks for rear brake `b = clamp((θ − 0.9·θ_b)/(0.1·θ_b), 0, MaxBrake)` (0.6) and scales the rider's throttle by
`1 − ThrottleCutFraction·b` (1 = cut by the same fraction). `WheelieSystem` hands both to
`MotorcycleController.ApplyAssistInput`, which merges them into the rider's input before anything consumes it
(`RearBrake = max(rider, assist)`, `Throttle *= scale`), so the brake light, the engine note and the rear wheel
show what is really stabilising the wheelie. It never adds thrust, so it cannot push past the balance point, and
because 40 % of the throttle survives at full assist a player who keeps it pinned still loops out (EditMode test
`PinnedThrottle_StillLoopsOut…`): a safety net, not an autopilot. Nothing happens with the front wheel down.

### WheelieSystem (Runtime)

`[DefaultExecutionOrder(50)]`, `GetComponent<MotorcycleController>()` in `Awake` (falls back to
`GameServices.Player`), registers itself as `GameServices.Get<WheelieSystem>()`. Reads `Telemetry` and `LastInput`
every FixedUpdate. Loop-out raises `RunEvents.Crashed` with `Cause = LoopOut, WasWheelie = true, Severity =
0.5 + v/40` exactly once, and (Inspector toggle) calls `SetCrashed(true)` so the drive stops even without the
Crash system; a `Crashed` event raised by anyone else ends the wheelie as a plain crash. `ResetTo` on the
controller (odometer going backwards, or crashed → not crashed) resets the per-wheelie state;
`RunEvents.RunStarted` also clears the statistics. The assist state comes from the Inspector, is overridden by
`GameSettingsData.wheelieAssist` when a save service exists, and `RiderInput.WheelieAssistToggle` flips it at
runtime (written back to the settings, toast through `RunEvents.Notification`). The rear brake is applied by
the controller; nothing here duplicates it. No allocations per step (structs only).

## 2. Tuning guide (`WheelieSystem` Inspector)

**Rider weight**
* `riderShiftTimeS` (0.3) – seconds to cross the full −1..+1 range. Shorter = snappier CoM pumping.
* `balance.riderRangeScale` (1) – global multiplier on the rider range; per bike use `spec.riderWeightShiftM`
  (0.23–0.27 m), `spec.riderWeightShiftHeightM` (0.07–0.085 m) and `spec.wheelieEase`.

**Making wheelies easier or harder per bike** (`BikeSpec`)
* `wheelieEase` (1 = stock litre bike) scales the rider's reach (fore/aft and height range) and nothing else.
  Wheelie character comes from real spec data through the moment balance (design §7.1): CoM position and height,
  torque curve, gearing, mass. The old ease-driven lift-bias torque (`(ease − 1)·liftBiasFraction·m·g·a0·throttle`
  near zero pitch) still exists as `applyLiftBias`, **off by default and a debug aid only**: with it on, lift
  thresholds no longer follow `a_x > g·a/h`.
* `cgRearFraction` / `cgHeightM` set the neutral balance angle `atan(a/h)` and the lift threshold `g·a/h`
  (`BikeCatalog` derives `cgRearFraction` from `balancePointDeg`). Lower `cgRearFraction` = easier lift but lower
  balance point (less margin).
* `rearBrakeTorqueNm` (650) – rear-brake authority for recovery (design: +10 % per Brakes tier).
* `balance.liftBiasFraction` (0.35) / `liftBiasFadeAngleDeg` (10) – only used while the `applyLiftBias` debug toggle is on.

**Loop-out**
* `balance.loopOutOffsetDeg` (12) + `loopOutConfirmS` (0.2) – the design's timed rule: past balance + offset and
  still rotating nose-up for the confirm time. Raise the time for a more forgiving game.
* `balance.loopOutHardAngleDeg` (75) – absolute cap, immediate.
* `balance.loopOutWhenBrakeCannotRecover` (on) – also call it the moment the model's moment balance says the full
  rear brake cannot reverse the rotation (only matters for bikes with a weak rear brake or `rearBrakeAuthority` < 1).
* `balance.recoverableMarginDeg` (8) / `recoverableRateLimitDegS` (60) – the `IsRecoverable` flag for the HUD.
* `requireRearGroundedForLoopOut` (off) – ignore pitched-up jumps.
* `raiseCrashOnLoopOut` / `setControllerCrashedOnLoopOut` – event and drive cut.

**Assist** (`assist.*`)
* `startFraction` (0.9) – fraction of the balance angle where the assist starts braking; lower = earlier, gentler.
* `maxBrake` (0.6) – largest rear brake it applies (reached at the balance point); 1 would make it an autopilot.
* `throttleCutFraction` (1) – how much of the brake fraction is also cut from the throttle.
* `MotorcycleController.acceptAssistInput` – master switch on the controller side. `scoring.assistPayoutScale` (0.6).

**Tracking** (`tracking.*`): `startAirborneS` (0.15), `startPitchDeg` (8), `endGroundedS` (0.1),
`balanceErrorMinPitchDeg` (15), `landingRateScaleDegS` (60), `landingSpeedDeltaScaleMs` (5),
`landingSpeedDeltaWeight` (0.5).

**Scoring** (`scoring.*`): the §7.9 constants; change them together with `EconomySettings` or the summary
screen will disagree with the toasts.

**Landing**: `landingNudgeRateDegS` (60) – nose-down rate from which the rider is thrown forward;
`landingNudgeFullRateDegS` (140), `landingNudgeM` (0.08), `landingNudgeDurationS` (0.3).

**Model constants that must match the physics**: `balance.pitchInertiaPer275Kg` =
`MotorcycleBuilder.BuildSettings.pitchInertia` (60), `balance.aeroCentreAboveComM` =
`MotorcycleController.aeroCentreHeightOffsetM` (0.1), `balance.airDensity` = `airDensity` (1.2).

## 3. Public API

`WheelieSystem`: `Controller`, `Balance` (BalancePointModel), `Tracker`, `Scorer`, `Assist`, `Stats` (WheelieStats),
`AssistEnabled`, `SetAssist(bool)`, `ToggleAssist()`, `RiderWeightApplied`, `BalanceAngleDeg`, `MarginDeg`,
`LoopOutAngleDeg`, `WheelieActive`, `FrontUp`, `Progress` (live distance/duration/angles), `LastResult`,
`HasResult`, `LoopOut` (LoopOutDetector), `LastAssistBrake`, `LastAssistThrottleScale`, `LastLiftBiasNm`, `LoopOutRaised`, `LandingNudgeM`, `LiveRewardEstimate()`,
`ResetState()`, `ResetRun()`, `Bind(MotorcycleController)`.
`WheelieStats`: `Count`, `LoopOuts`, `CleanLandings`, `SlamLandings`, `LongestDistanceM`, `LongestDurationS`,
`TotalDistanceM`, `TotalDurationS`, `MaxAngleDeg`, `TotalReward`, `BestReward`, `Record(in WheelieResult)`,
`RecordUncountedLoopOut()`, `CopyTo(RunSummary)`, `Reset()`.
Events: `RunEvents.WheelieStarted`, `RunEvents.WheelieEnded(WheelieResult)` (with `Reward`, `AverageAngleDeg`,
`AverageSpeedMs`, `BalancePointDeg` filled), `RunEvents.Crashed(CrashInfo{Cause = LoopOut})`.
Telemetry: `BalancePointDeg`, `BalanceMarginDeg`, `WheelieActive` via `MotorcycleController.SetWheelieInfo`.

## 4. Tests

EditMode (`Tools/CoreTests/test.sh --filter FullyQualifiedName~NoHesi.Tests.Wheelie`, 80 tests): geometry
(scenario 1), lift thresholds (2), loop-out / brake recovery integration (3), every moment's sign, rider
direction effects, recoverable/loop-out flags, ease scaling, a 5000-step closed-loop hold, the tracker's
full sequences (hops, hop tolerance, loop-out, crash, 50 wheelies in a row), the scorer's worked example
(cross-checked against `Economy.Default.Reward`), the assist's envelope and the stats.
PlayMode (`Assets/Tests/PlayMode/Wheelie/WheelieScenarioTests.cs`): scenarios 8 (initiation), 9 (hold with a
proportional throttle), 10 (recovery from balance + 6° with throttle off and rear brake), 11 (loop-out raises
`Crashed(LoopOut)` within 5 s), plus rider-weight smoothing/CoM application, the assist toggle and a full
`WheelieEnded` with money. Scenario 10 spawns the bike already pitched past balance (`Quaternion.Euler(−pitch, 0, 0)`
at `y = wb/2·sin(pitch)` so the rear wheel sits at its static sag) with an 8 m/s velocity and a 15°/s nose-up rate.

## 5. Limitations

* Unity is not installed here: the PlayMode scenarios are compile-checked only. They are written against the
  stock `BikeSpec` without raising `wheelieEase`; if the real WheelCollider bike lifts later than the 1-D model
  predicts, raise `wheelieEase` in the test spec (allowed by the brief) rather than in the catalog.
* WheelColliders at high pitch tilt their suspension ray with the bike, so the rear wheel's contact geometry past
  ~45° is approximate; the hard angle (75°) is the backstop that fires before the frame touches down, and
  scenario 11 depends on the loop-out being called by the timed rule or that backstop.
* The model treats the normal force as `m·g` (no vertical CoM acceleration) and ignores the wheels' spin
  inertia; the rear-brake lever is `y(θ)`, so the design's `M_rb,max = 0.5·m·g·h` corresponds to
  `rearBrakeAuthority ≈ 0.66` with the stock 650 Nm brake (`F_rb,max·h ≈ 0.76·m·g·h`). The default keeps the
  physical value since the brake is applied by the real WheelCollider; the authority only scales what the model
  *reports* (recovery estimates, HUD).
* The assist's brake is the real rear brake, so how firmly it holds the nose depends on `spec.rearBrakeTorqueNm`
  and the rear tyre's grip; the Core test uses the model's brake moment, the WheelCollider result needs a PlayMode look.
* `WheelieSystem` cuts the drive itself on a loop-out and ends the wheelie on any external `RunEvents.Crashed`;
  `CrashSystem` processes a `Crashed(LoopOut)` it did not raise without re-raising it and keeps its severity, and
  reads `LoopOutRaised` to name a silent `SetCrashed(true)` correctly.
* Landing quality for money (`WheelieTracker.LandingQuality`, the Slam halving) is this area's; the landing's
  physical consequences (bar shake, speed loss, washout crash of design §7.6) are judged by the Crash area's
  `LandingModel` from the same telemetry. The two use the same 60 / 140 °/s bands.
* The RunDirector is expected to read `WheelieSystem.Stats` (or `Economy.RecordWheelie` on `WheelieEnded`);
  the scorer and the economy use the same defaults so either path yields the same money.
* `compile.sh Physics Wheelie` (two areas) currently fails inside the script's MSBuild property quoting, not in
  the code; single-area and full builds work.
