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
    ground speed  → |horizontal CoM velocity|, integrated to a ground distance (never a speed along the pitched bike)
    rider weight  → smoothed (0.35 s full travel / spec.wheelieControlAuthority) → BalancePointModel.RiderOffset → controller.ApplyRiderOffset
    balance point → BalancePointModel.BalanceAngleDeg / MarginDeg → controller.SetWheelieInfo (→ telemetry, HUD)
    loop-out      → LoopOutDetector.Step (timed §7.5 rule, hard angle, moment balance) → RunEvents.RaiseCrashed(LoopOut) once (+ controller.SetCrashed)
    tracking      → WheelieTracker.Step → RunEvents.WheelieStarted / WheelieEnded(WheelieResult with Reward)
    assist        → WheelieAssistModel.Shape(pitch, rate, balance, throttle) → controller.ApplyAssistInput(rearBrake, throttleScale) (front up only; input shaping, no torque)
    lift bias     → debug aid only, off by default (applyLiftBias): nothing in the code produces a wheelie
    landing       → hard touchdown nudges the rider offset forward for 0.3 s; a stopped front wheel shakes the bars (TankSlapperRule → controller.ApplyLanding)
```

### BalancePointModel (Core)

Pivot `P` = rear contact patch. In the bike frame the combined CoM sits `a` ahead of and `h` above `P`:

```
a = cgRearFraction·wheelbase + z_rider        z_rider = range(w) · ease · riderRangeScale · w
                                              range(w) = riderWeightShiftM for w < 0 (back), riderWeightShiftForwardM for w > 0
h = cgHeightM + y_rider − squat               y_rider = −riderWeightShiftHeightM · ease · riderRangeScale · clamp01(−w)
                                              squat   = rearSquatScale · (m·g − staticRearLoad) / rearSpringN   (≤ travel left)
```
(`w` = rider weight −1 back .. +1 forward, `ease` = `spec.wheelieEase`; the rider offset is handed to
`ApplyRiderOffset`, which the physics applies 1:1 to the combined centre of mass.)

*Asymmetric reach* (design §6.4: +0.14 m forward, −0.16 m back): the tank and the bars stop the rider sooner than
the seat does, so the spec carries two ranges. `riderWeightShiftForwardM` ≤ 0 means "same as back".

*Rear squat.* `MotorcycleBuilder` puts the CoM `cgHeightM` above the ground at the static sag. With the front up
the rear wheel carries the whole weight instead of `(1 − cgRearFraction)` of it, so its spring gives another
`cgRearFraction·m·g / rearSpringN` (stock: 1295 N / 55 kN/m = 23.5 mm) and the contact patch moves that much
closer to the CoM. Everything that describes the bike *in a wheelie* (`WheelieCgHeightM`, balance angle, `x(θ)`,
`y(θ)`, the moments, the inertia) uses the squatted height; `CgHeightM` and the lift threshold `g·a/h` keep the
static geometry (both wheels are still down when the front unloads). The stock balance point moves from 47.9° to
49.0° (back: 38.9° → 40.2°), which is where the HUD tick, the assist and the loop-out threshold now sit.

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
| rear brake | `−min(F_rb, F_rb,max)·y(θ)·rearBrakeAuthority` | the tyre pulls the pivot back; `F_rb,max = min(rearBrakeTorqueNm / r, μ·m·g)` with μ = the tyre model's grip at the whole weight, load sensitivity included (`MaxTractionForceN`; stock 1.155, not 1.25) |
| aero | `+D·c_aero·cos θ`, `D = ½ρ·CdA·v²` | drag acts `c_aero` (0.1 m, the controller's `aeroCentreHeightOffsetM`) above the CoM; `CdA` follows the controller's tuck rule (`WeightTransferModel.TuckFraction`, `Posture`): weight back = upright |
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

Numbers for the stock `BikeSpec` (a0 0.686 m, h0 0.62 m, squat 23.5 mm): neutral θ_b 49.0°, back (−0.25 m,
−0.08 m) 40.2°, forward (+0.22 m) 56.6°; lift thresholds (static geometry) 1.11 g / 0.81 g / 1.46 g. design.md's
reference bike (a 0.66, h 0.58, ranges −0.16 / +0.14 m) with a rigid suspension (`rearSquatScale = 0`): 48.7° /
1.14 g, back 40.7° / 0.86 g, forward 54.1° / 1.38 g, the design table exactly (EditMode tests check all of these).

`ConfirmS = 0` calls the loop-out on the first step past the offset (still only while rotating nose-up); it can
never fire below the offset, and a negative value behaves like 0.

### WheelieTracker (Core)

`Idle → Lifting` when the front leaves the ground; `→ Active` (event `Started`) once it has been airborne **with
the rear wheel on the ground** for `StartAirborneS` (0.5 s, design §7.9) and pitch exceeds `StartPitchDeg` (8°): a
jump with both wheels in the air does not count towards it (once a wheelie has counted, the rear skipping over a
crest does not interrupt it); `Updated` every step; `Ended`
when the front has been back down for `EndGroundedS` (0.1 s) and the landing judge has decided (below), or at once on a
loop-out or crash. A touch shorter
than 0.1 s is a hop: the wheelie continues, and a lift that has not counted yet keeps its airborne time (the
unloaded front skips along the ground as it comes up). Lifts that never reach `Active` produce nothing, with one
exception: a loop-out. Going over backwards is a wheelie however short, so it ends as a counted, looped-out
wheelie (`Ended` without `Started`; the `WheelieSystem` raises the matching `WheelieStarted` first so listeners
always see the pair, and the run summary's loop-out count sees it). The result carries distance and duration from
the lift to the touchdown, max angle, time-averaged angle, ground speed and balance point, the average
`|pitch − balance|` while pitch > 15°, the nose-down rate at touchdown (the more nose-down of the last airborne
and the first grounded step, as the Crash area's `LandingModel` takes it), `LoopedOut`, `Crashed` (ended by any
other crash) and

```
landingQuality = rateQuality(rate) × (1 − 0.5·clamp01(speedLost/5 m/s))
rateQuality    = 1 at 0°/s → 0.75 at 60°/s (Clean | Hard) → 0.25 at 140°/s (Hard | Slam) → 0 at 180°/s
```
where `speedLost` is the speed drop during the 0.1 s confirmation window. The two rates are the design's §7.6
bands and the Crash area's `LandingModel` defaults (a test asserts they are equal), so "quality ≤ 0.25" in the
economy is exactly a design Slam. In the 1-D model a held wheelie lands at about 118°/s when the
rider rolls off to 10 % throttle and 138°/s with the throttle shut (both Hard, paid in full); shutting the
throttle and stamping on the rear brake lands at about 190°/s (Slam, half). Loop-outs and crashes give quality 0.

*The landing judge.* The pitch rate is half of design §7.6; the other half is the fork bottoming in the 0.1 s after the
touchdown, which the Crash area's `LandingModel` watches. `Input.LandingJudgePending` holds the end of the wheelie while
the judge is watching this touchdown, and its verdict caps the quality (`QualityCap`: Slam ≤ 0.25, Hard ≤ 0.75). So a
landing the fork upgrades to a Slam pays half, and the event comes about 0.02 s later than without a judge.
Distance, duration and the landing rate are still those of the touchdown; a washout inside the window ends the wheelie as
`Crashed`, a hop continues it. Without a crash system the rate decides alone.

*The end of the run.* A wheelie still going when the run ends without a crash (caught, quit, restart, closing the game)
ends with it: `RunDirector.EndRun` calls `WheelieSystem.EndForRun()` before it builds the summary, and `EndNow()` closes the
tracker. A front wheel already down has landed and is paid by its touchdown rate; one still in the air never landed, so it
counts (number, distance, duration, bests) but pays nothing, exactly like a wheelie cut short by a crash. Nothing
is tracked after that until the next run or `ResetTo`.

### WheelieScorer (Core)

The formula and its numbers live in the Progression area's `Economy` (`PriceWheelie`, tuned on the SaveSystem's
`economyTuning`) and nowhere else; the scorer adds the assist's share and asks `Economy.Default` on every call, so the
toast, the HUD's live estimate and the run summary always agree. design §7.9:
`money = distance·2·angleFactor·speedFactor + durationBonus`; `angleFactor = lerp(1, 2, (θ_avg − 15°)/(θ_b − 15°))`,
`speedFactor = lerp(1, 1.5, (v_avg − 60 km/h)/140 km/h)`, `durationBonus = 50 per full 5 s (max 400)`.
A loop-out pays 0, and so does a wheelie that ended in any other crash (`WheelieResult.Crashed`: it was never
landed; `Economy.Reward` forfeits it the same way, so `RunAccounting`'s fallback agrees). A slam landing (quality
≤ 0.25, i.e. > 140°/s) pays half, the assist pays 60 % (§7.8). The worked example (180 m, 6.2 s, 32°, θ_b 48.7°,
105 km/h) gives 679 (the design text rounds the factors and says 676). `Score()` returns the full breakdown for
toasts.

### WheelieAssistModel (Core)

Input shaping as design §7.8, no hidden torque: once the pitch passes `StartFraction · θ_b` (0.9) the assist asks
for rear brake `b = clamp((θ − 0.9·θ_b)/(0.1·θ_b), 0, MaxBrake)` (0.6) and scales the rider's throttle by
`1 − ThrottleCutFraction·b` (1 = cut by the same fraction). `WheelieSystem` hands both to
`MotorcycleController.ApplyAssistInput`, which merges them into the rider's input before anything consumes it
(`RearBrake = max(rider, assist)`, `Throttle *= scale`), so the brake light, the engine note and the rear wheel
show what is really stabilising the wheelie. It never adds thrust, so it cannot push past the balance point.
Nothing happens with the front wheel down.

*Anticipation.* The `θ` in the formula is the pitch the bike will have `LeadS` (0.3 s) from now at its present
nose-up rate: `θ + LeadS · max(0, θ̇) · leadFactor(throttle)`. A wheelie comes up at 80–100°/s, so the 10 % band
in front of the balance point is crossed in about 0.05 s; fed the raw pitch, the formula starts braking when the
bike already has the momentum to go over and only delays the loop-out by 0.05–0.1 s (measured on the real
`EngineModel`: weight back, 80 % throttle, loop-out at 1.61 s without and 1.68 s with the bare assist). With the
lead the brake comes in as the nose rises and the bike settles, overdamped, at about 0.95·θ_b: design §3.3's "caps
the pitch angle just short of the balance point". `EveryBike_AnyThrottleUpTo95Percent_NeverLoopsOutWithTheAssist`
runs the stock spec and all six catalog bikes, rider back and neutral, 70–95 % throttle, on the 1-D model.

*Safety net, not autopilot.* `leadFactor` is 1 up to `PinnedThrottle` (0.95) and falls to 0 at full throttle, so a
rider who keeps the throttle pinned gets the bare formula back and still loops out
(`PinnedThrottle_StillLoopsOut…`, every bike that can loop out at all), which is design §7.8's deliberate limit.
Keyboard throttle ramps to 1.0 and stays there, so a keyboard rider has to tap, as the design intends (§3.2).

### TankSlapperRule (Core)

Design §7.4: the front brake does nothing in a wheelie except stop the front wheel (and the WheelCollider's own
damping spins it down in a long wheelie). `WheelieSystem` samples the front wheel's rim speed on every airborne
step; at touchdown, if it is below `StoppedSpeedFraction` (0.3) of the ground speed (and the bike is doing more
than `MinGroundSpeedMs`, 5 m/s), it asks the controller for `JitterS` (0.3 s) of steer shake through
`ApplyLanding(jitterS, 0)`. It never shortens a longer shake already running (the Crash area's Slam: 0.5 s).
Purely feel: no speed loss, no crash.

### WheelieSystem (Runtime)

`[DefaultExecutionOrder(50)]`, `GetComponent<MotorcycleController>()` in `Awake` (falls back to
`GameServices.Player`), registers itself as `GameServices.Get<WheelieSystem>()`. Reads `Telemetry` and `LastInput`
every FixedUpdate. Loop-out raises `RunEvents.Crashed` with `Cause = LoopOut, WasWheelie = true, Severity =
0.5 + v/40` (gear protection taken off) exactly once, and (Inspector toggle) calls `SetCrashed(true)` so the drive stops even without the
Crash system. A `Crashed` event raised by anyone else ends the wheelie too: as a loop-out when its cause is
`LoopOut` (the crash system's own pitch rule got there first: forfeited, `LoopedOut`, no second event), otherwise
as `Crashed` (unpaid, no WHEELIE toast). `ResetTo` on the controller (odometer going backwards, or crashed → not
crashed) resets the per-wheelie state; `RunEvents.RunStarted` also clears the last result.

*Speed and distance.* A wheelie is paid on distance over the ground. A speed measured along the bike's forward
axis reads `v·cos θ` in a wheelie (15 % short at 32°, 24 % at the stock weight-back balance point), which is how
the controller's telemetry used to be measured. The system therefore takes its own ground speed from the
Rigidbody (horizontal speed of the CoM, `GroundSpeedMs`) and integrates its own distance for the tracker, the
money and the loop-out's `CrashInfo.SpeedMs` / severity, whatever axis the speedometer uses.

*Telemetry flag.* `Telemetry.WheelieActive` is the **counted** wheelie (`tracker.IsActive`): it is what pays the
near-miss wheelie bonus and what crash records call `WasWheelie`, so a front wheel that is merely unloaded for a
step must not set it. The HUD gauge fades in on `!FrontGrounded && RearGrounded` (design §7.7: "while the front
wheel is off the ground") or the flag. The assist state comes from the Inspector, is overridden by
`GameSettingsData.wheelieAssist` when a save service exists, and `RiderInput.WheelieAssistToggle` flips it at
runtime (written back to the settings, toast through `RunEvents.Notification`). The rear brake is applied by
the controller; nothing here duplicates it. No allocations per step (structs only).

## 2. Tuning guide (`WheelieSystem` Inspector)

**Rider weight**
* `riderShiftTimeS` (0.35, design §6.4) – seconds to cross the full −1..+1 range. Shorter = snappier corrections.
  Divided per bike by `spec.wheelieControlAuthority` (catalog 0.85–1.2: the small bikes let the rider move
  faster, the hyperbike slower).
* `balance.riderRangeScale` (1) – global multiplier on the rider range; per bike use `spec.riderWeightShiftM`
  (back, 0.23–0.33 m), `spec.riderWeightShiftForwardM` (forward, 0.22 m), `spec.riderWeightShiftHeightM`
  (0.07–0.085 m) and `spec.wheelieEase`.
* `balance.rearSquatScale` (1) – how much of the predicted rear-spring squat lowers the described CoM. If the
  editor shows the bike balancing above the HUD tick, raise it (PhysX may load the tilted spring harder than the
  linear estimate); 0 = the design's rigid geometry.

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
  still rotating nose-up for the confirm time. Raise the time for a more forgiving game; 0 = on the first step
  past the offset.
* `balance.loopOutHardAngleDeg` (75) – absolute cap, immediate.
* `balance.loopOutWhenBrakeCannotRecover` (on) – also call it the moment the model's moment balance says the full
  rear brake cannot reverse the rotation (only matters for bikes with a weak rear brake or `rearBrakeAuthority` < 1).
* `balance.recoverableMarginDeg` (8) / `recoverableRateLimitDegS` (60) – the `IsRecoverable` flag for the HUD.
* `requireRearGroundedForLoopOut` (off) – ignore pitched-up jumps: while the rear wheel is in the air nothing is
  decided and nothing is remembered for the touchdown.
* `raiseCrashOnLoopOut` / `setControllerCrashedOnLoopOut` – event and drive cut.

**Assist** (`assist.*`)
* `startFraction` (0.9) – fraction of the balance angle where the assist starts braking; lower = earlier, gentler.
* `maxBrake` (0.6) – largest rear brake it applies (reached at the balance point); 1 would make it an autopilot.
* `throttleCutFraction` (1) – how much of the brake fraction is also cut from the throttle.
* `leadS` (0.3) – anticipation. 0.25 already holds the rider-back case in the model, 0.3 is what the neutral
  position needs. The real rear brake goes through the rear ABS and the tyre: if the assist overshoots in the
  editor raise it, if it parks the nose too low lower it. 0 = the bare design formula (delays a loop-out, cannot
  stop one).
* `pinnedThrottle` (0.95) – rider throttle above which the anticipation fades out (gone at 1.0). 1 = never fades:
  the assist then also holds a pinned throttle on most bikes (autopilot).
* `MotorcycleController.acceptAssistInput` – master switch on the controller side. `scoring.assistPayoutScale` (0.6).

**Tracking** (`tracking.*`): `startAirborneS` (0.5), `startPitchDeg` (8), `endGroundedS` (0.1),
`balanceErrorMinPitchDeg` (15), `landingCleanRateDegS` (60) / `landingSlamRateDegS` (140) – the §7.6 bands in
deg/s; keep them equal to the Crash area's `LandingModel` rates – `landingSpeedDeltaScaleMs` (5),
`landingSpeedDeltaWeight` (0.5). `waitForLandingJudge` (on): pay only after the crash system has judged the fork.

**Scoring**: `scoring.assistPayoutScale` (0.6). The §7.9 constants are on the SaveSystem (`economyTuning`, Wheelies).
Leave its `wheelieSlamLandingQuality` at 0.25 and move the slam *rate* here instead.

**Landing**: `landingNudgeRateDegS` (60) – nose-down rate from which the rider is thrown forward;
`landingNudgeFullRateDegS` (140), `landingNudgeM` (0.08), `landingNudgeDurationS` (0.3).
`tankSlapper.enabled` (on), `stoppedSpeedFraction` (0.3), `minGroundSpeedMs` (5), `jitterS` (0.3); the shake's
amplitude and frequency are the controller's `landingJitterAmplitudeDeg` / `landingJitterHz`.

**Model constants that must match the physics**: `balance.pitchInertiaPer275Kg` =
`MotorcycleBuilder.BuildSettings.pitchInertia` (60), `balance.aeroCentreAboveComM` =
`MotorcycleController.aeroCentreHeightOffsetM` (0.1), `balance.airDensity` = `airDensity` (1.2).

## 3. Public API

`WheelieSystem`: `Controller`, `Balance` (BalancePointModel), `Tracker`, `Scorer`, `Assist`,
`AssistEnabled`, `SetAssist(bool)`, `ToggleAssist()`, `RiderWeightApplied`, `BalanceAngleDeg`, `MarginDeg`,
`LoopOutAngleDeg`, `WheelieActive` (counted), `FrontUp`, `GroundSpeedMs`, `Progress` (live distance/duration/angles),
`LastResult`, `HasResult`, `LoopOut` (LoopOutDetector), `LastAssistBrake`, `LastAssistThrottleScale`,
`LastLiftBiasNm`, `LoopOutRaised`, `LandingNudgeM`, `LastTankSlapperS`, `LiveRewardEstimate()`, `ResetState()`,
`ResetRun()`, `Bind(MotorcycleController)`.
Events: `RunEvents.WheelieStarted`, `RunEvents.WheelieEnded(WheelieResult)` (with `Reward`, `AverageAngleDeg`,
`AverageSpeedMs`, `BalancePointDeg`, `LoopedOut`, `Crashed` filled; always paired with a `WheelieStarted`),
`RunEvents.Crashed(CrashInfo{Cause = LoopOut})`.
Telemetry: `BalancePointDeg`, `BalanceMarginDeg`, `WheelieActive` (counted wheelie) via
`MotorcycleController.SetWheelieInfo`.
Shared data appended by this area: `WheelieResult.Crashed`, `BikeSpec.riderWeightShiftForwardM`;
`BikeSpec.wheelieControlAuthority` now has a consumer (the rider's shift time).

There is no per-run statistics object here any more (`WheelieStats` is gone): the run summary is built by the
RunDirector from `RunStats` through `RunAccounting.CreditWheelie` on `WheelieEnded`, which is the single source
of truth for counts, loop-outs and wheelie money.

## 4. Tests

EditMode (`Tools/CoreTests/test.sh --filter FullyQualifiedName~NoHesi.Tests.Wheelie`, 116 tests): geometry
(scenario 1, rigid and with the rear squat), lift thresholds (2), loop-out / brake recovery integration (3), the
design table from one spec with the asymmetric rider range, every moment's sign, rider direction effects,
recoverable/loop-out flags, ease scaling, the per-bike shift time, a 5000-step closed-loop hold; the detector's
timed rule including a zero confirm time; the tracker's full sequences (0.5 s start, jumps, hops while lifting
and while active, loop-out before and after counting, crash, crash inside the landing window, 50 wheelies in a row)
the landing judge (a fork that bottoms after the touchdown makes it a Slam, an older verdict does not count, a crash
while it is watching) and the landing bands (139°/s pays in full, 141°/s pays half, by the scorer and by `Economy.Default`); the scorer's
worked example (cross-checked against `Economy.Default.Reward`) and the unpaid crash; the assist's envelope, its
anticipation and the pinned-throttle fade; the tank-slapper rule.

`WheelieSim` (test helper) is a one-degree-of-freedom wheelie built from the real Core classes: `BalancePointModel`
moments, `EngineModel` thrust (locked clutch), the spec's rear brake, `LoopOutDetector`, `WheelieAssistModel`,
`WheelieTracker`, `WheelieScorer`, wired the way `WheelieSystem` wires them. The drive is capped at `MaxTractionForceN` ×
`GripScale` (0.85 = tyres as cold as every run starts). On it:
* `BikeCatalogTests`: the starter bike pinned in first with the weight back makes a counted, full wheelie from at least a
  third of the start speeds between 7 and 72 km/h, warm and cold, and never lifts with a neutral rider.
* `WheelieAssistModelTests`: 80 % throttle with the weight back loops out alone and with the bare formula, and is
  held just short of balance with the anticipation; no bike loops out at ≤ 95 % throttle with the assist; every
  bike that can loop out still does with the throttle pinned; an assisted wheelie pays 60 %.
* `WheelieScenarioModelTests`: the PlayMode scenarios 8, 9, 11 and the `WheelieEnded` test replayed with the same
  input scripts and controller gains (a throttle-only hold loops out; throttle + rear brake holds within ±8° of
  the target), and the landing bands end to end (roll off: Hard, full money; rear brake: Slam, half).

PlayMode (`Assets/Tests/PlayMode/Wheelie/WheelieScenarioTests.cs`): scenarios 8 (initiation; the telemetry flag
stays off while the front is merely unloaded), 9 (hold with throttle and rear brake; the tracked speed is the
horizontal CoM speed), 10 (recovery from balance + 6° with throttle off and rear brake), 11 (loop-out raises `Crashed(LoopOut)`
within 5 s and exactly one `WheelieStarted` / `WheelieEnded(LoopedOut)` pair), plus rider-weight smoothing/CoM
application with the shorter forward reach, the assist toggle, a full `WheelieEnded` with money, the front brake
stopping the front wheel in the air and the landing asking for the 0.3 s shake, a crash during a wheelie (unpaid),
a loop-out called by another system (ends as a loop-out) and the rear-grounded option not remembering a
pitched-up jump. Scenario 10 spawns the bike already pitched past balance
(`Quaternion.Euler(−pitch, 0, 0)` at `y = wb/2·sin(pitch)` so the rear wheel sits at its static sag) with an 8 m/s
velocity and a 15°/s nose-up rate.

## 5. Limitations and deviations from design.md

* Unity is not installed here: the PlayMode scenarios are compile-checked only; `WheelieScenarioModelTests` runs
  their scripts on the 1-D model instead. They are written against the stock `BikeSpec` without raising
  `wheelieEase`; if the real WheelCollider bike lifts later than the model predicts, raise `wheelieEase` in the
  test spec (allowed by the brief) rather than in the catalog.
* WheelColliders at high pitch tilt their suspension ray with the bike, so the rear wheel's contact geometry past
  ~45° is approximate; the hard angle (75°) is the backstop that fires before the frame touches down, and
  scenario 11 depends on the loop-out being called by the timed rule or that backstop.
* The rear squat is the linear-spring estimate (the whole weight on the rear spring: stock 49.0°). What the
  WheelCollider's spring really carries with the bike tilted is engine behaviour and unverified here: if PhysX
  projects the spring force onto the ground normal the spring is loaded by `weight / cos θ` and the stock bike
  balances at about 50.3° (`balance.rearSquatScale` ≈ 2.1 describes that); a real swingarm would carry less
  (`weight · cos θ`, about 48.2°). The default sits between the two, at most ~1.3° from either; one look at the
  HUD tick against a held wheelie in the editor settles the scale. The lift threshold keeps the static geometry; the real front wheel leaves
  the ground a little earlier (about 1.05 g for the stock bike) because the fork extends and pitches the bike a
  couple of degrees before the tyre lets go.
* The model treats the normal force as `m·g` (no vertical CoM acceleration) and ignores the wheels' spin
  inertia; the rear-brake lever is `y(θ)`, so the design's `M_rb,max = 0.5·m·g·h` corresponds to
  `rearBrakeAuthority ≈ 0.66` with the stock 650 Nm brake (`F_rb,max·h ≈ 0.76·m·g·h`). The default keeps the
  physical value since the brake is applied by the real WheelCollider; the authority only scales what the model
  *reports* (recovery estimates). For the same reason `spec.wheelieControlAuthority` is **not** wired into the
  described brake moment: it would make the description disagree with the Rigidbody. It scales the rider's shift
  time instead, which is real.
* **Rider-motion moment (`M_rider_rate`, design §7.2) is not modelled.** The weight shift acts only through the
  position of the CoM (`Rigidbody.centerOfMass`), which is the lasting effect. The transient was left out on
  purpose: (1) for a move that starts and ends at rest its net angular impulse is zero; (2) the reaction on the
  bike while the rider accelerates forward is nose-*up* (the rider pushes the bike back above the pivot), the
  opposite of the sign the design formula gives, so one of realism or the design text would have to lose;
  (3) the specs' combined-CoM ranges (0.22–0.27 m) imply the rider's own body moving about 0.9 m, which would
  make a physically scaled kick (tens of °/s) dominate the control. "Pumping" a wheelie down therefore works
  through the CoM moving forward (balance point up, restoring moment up), not through a kick.
* **Rider range of the stock data.** The design's −0.16 / +0.14 m (§6.4) reproduces its §7.3 table on its own
  reference bike (test `DesignTable_RiderBackAndForwardAngles`). The stock `BikeSpec` and the catalog keep the
  wider 0.23–0.27 m back / 0.22 m forward: with the stock geometry (a0 0.686 m, h0 0.62 m instead of 0.66 / 0.58)
  the design range would put the weight-back lift threshold at 0.97 g, right on the first-gear thrust at 8 m/s,
  and the required "weight back lifts within 1.5 s" scenarios would become marginal. The asymmetry is the design's.
* The assist's brake is the real rear brake, so how firmly it holds the nose depends on `spec.rearBrakeTorqueNm`,
  the rear ABS and the rear tyre's grip; the Core tests use the spec's brake force without ABS. `assist.leadS`
  needs a PlayMode look.
* Ground speed is tracked here so the money never depends on the controller's speed convention. The HUD speed and
  the RunDirector's minimum-speed rule read `Telemetry.SpeedMs`, which is the Physics area's: measured along the
  pitched bike it would show 78 km/h for a 110 km/h wheelie at 45° (the Physics area measures it along the
  horizontal heading for that reason).
* `WheelieSystem` cuts the drive itself on a loop-out and ends the wheelie on any external `RunEvents.Crashed`;
  `CrashSystem` processes a `Crashed(LoopOut)` it did not raise without re-raising it and keeps its severity, and
  reads `LoopOutRaised` to name a silent `SetCrashed(true)` correctly.
* Landing quality for money (`WheelieTracker.LandingQuality`, the Slam halving) is this area's; the landing's
  physical consequences (bar shake, speed loss, washout crash of design §7.6) are judged by the Crash area's
  `LandingModel` from the same telemetry. Both use the 60 / 140 °/s bands for the pitch rate; the Crash area can
  additionally upgrade a landing from the fork's compression, which the money does not see (its stand-in is the
  speed lost in the 0.1 s after touchdown).
* The tank-slapper needs the front WheelCollider to really spin down in the air (front brake torque, or
  `wheelDampingRate` over a few seconds); that is engine behaviour and unverified here.
