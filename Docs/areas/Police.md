# Police area – run rules, threat, pursuit, difficulty

Owner files: `Assets/Scripts/Core/Police/`, `Assets/Scripts/Runtime/Police/`, `Assets/Tests/EditMode/Police/`,
`Assets/Tests/PlayMode/Police/`. Design sources: `Docs/design.md` §2.4/§2.5 (fail conditions, summary), §10
(police and failure), §11 (progressive difficulty), §16 scenario 13.

## 1. Design

Every decision is an engine-independent Core class with EditMode tests; the MonoBehaviours read sensors and apply.

```
MotorcycleController.FixedUpdate (−100) → Telemetry (speed, lean, odometer, crashed)
CrashSystem (60)                         → RunEvents.Crashed
RunDirector.FixedUpdate (100):
    speed/lean/odometer from GameServices.Player; distance from the road network (DistanceAlong − start, never
    decreasing), else the odometer, else ∫speed
    until a crash: RunAccounting.AdvanceRide → distance → DifficultyRamp.Step (the crash camera counts as nothing)
    RunRules.Step (minimum × wet-road factor, climbing toward the bike's own cap) → verdict
    Economy.LiveMoney every 0.1 s (RunMoney for the HUD); milestone toasts
    verdict Crashed → EndRun(Crashed); threat 1 or stationary → BeginCaught() → caughtDelayS → EndRun(Caught)
    EndRun: Economy.BuildSummary, IsNewBestDistance vs SaveData.stats, RunEvents.RunEnded (SaveSystem persists), clock frozen, the bike stops by itself (SetRideOver)
PoliceSystem.FixedUpdate (110):
    ThreatModel.Step(speed, IRunClock.MinimumSpeedMs, enforced, elapsed); pinned at 1 by a crash and by the CAUGHT overlay
    → RunDirector.SetPoliceThreat, RunEvents.PoliceThreatChanged (Δ > 0.02), "SPEED UP" / "POLICE CLOSING" toasts
    tier ≥ 2 → pursuers up to the tier's count, spawned clear of traffic; they stay until threat < despawnThreat
    per car: traffic around it + lanes that go on → PursuitBrain.Step → lane numbers re-based → PoliceVehicle.Apply
    brain Caught → RunDirector.BeginCaught(); after RunEnded the cars pull up behind the rider while threat and sirens fade
RunDirector.Update: Pause (Time.timeScale 0 toggle, PauseChanged event, AudioListener.pause) and Restart (run credited, scene reload)
```

### Core (`NoHesi.Core.Police`)

| Class | Role |
|---|---|
| `RunRulesSettings` / `RunRules` | Minimum-speed curve `v_min = base + (cap − base)·(1 − e^−(t'/τ + d/D))` with `t'` = time after the grace period. The defaults are the shipped design §10.2 curve: 10 s grace, then 80 → 200 km/h with τ = 240 s and no distance term (≈128 km/h two minutes in, the red speedometer tick); `Design` is the same without the grace shift (scenario 13 numbers), `Gentle` a slower one with a distance term. `BikeCapMs` lowers the end point for a slow bike; `MinSpeedMultiplier` scales the result (wet road, optional difficulty), never above the cap. `WetScale(grip, exponent)` = grip^exponent. **Who decides about slow riding:** the threat meter, when there is one. The director then turns `SlowTimerEnabled` off, so nobody is caught before the bar on the HUD is full. The slow timer is the stand-in without a PoliceSystem (or with `caughtAtFullThreat` off): accrues `1 + boost·clamp01(deficit/scale)` seconds per second below the minimum, drains at `RecoveryRate`, limit 12 → 6 s over 480 s. Stationary rule, always on: below 1 m/s for 8 s after grace (the meter is full after 5.3 s, so it never comes first either). `BelowMinimumS`: real seconds under the minimum since the police last had nothing on the rider, for the summary. Crash: `NotifyCrashed()` → verdict `Crashed` after `CrashResolutionDelayS` (2.5 s crash cam). `Step(dt, speed, elapsed, distance)` returns the latched `RunEndReason`. |
| `ThreatSettings` / `ThreatModel` | Design §10.3 meter: `+k_rise·clamp((v_min − v)/40 km/h, 0, 1.5)` below the minimum, `−k_fall` above (full in 8 s at 40 km/h under, empty in 4 s), only while enforced. Combined threat = `max(deficit, proximity·weight·gate(deficit)) + timePressure`, clamped 0..1; a crash (`NotifyCrashed`) or a catch (`NotifyCaught`) pins it at 1. The proximity and time-pressure terms are optional extensions of §10.3 and ship **off** (`ProximityWeight` 0, `TimePressureMax` 0, in Core as in the Inspector), so the shipped meter is the design's pure rise/fall formula and a compliant rider's meter sits at exactly 0. When enabled: proximity is 1 at ≤ 10 m from the nearest engaged pursuer, 0 at ≥ 150 m, gated by the deficit meter (`ProximityGateThreat`, 0.45) so cars let a rider go once they are back above the minimum; time pressure creeps to at most `TimePressureMax` with τ = 600 s. Tiers with 0.05 hysteresis on the way down: 0 none (< 0.15), 1 sirens distant, 2 patrol car behind (≥ 0.45), 3 multiple cars (≥ 0.75); `DesiredPursuers` = 0/0/1/3. |
| `DifficultySettings` / `DifficultyRamp` | Design §11: `clamp(0.6·(1 − e^−t/300) + 0.4·(1 − e^−d/15 km), 0, cap)·scale` (`Evaluate`). The stepper never decreases and rises at most `MaxRisePerS` (0.003 = 3 % per 10 s), so even a 216 km/h rider feels a tide, not a step. Only the value is made here. What it does (density, mistakes, headways, lane drops, rain) is tuned where it is applied: TrafficManager, RoadNetwork and WeatherSystem read `IRunClock.Difficulty01`. `MinSpeedMultiplier` 1 → 1.1 is an optional knob, off by default because design §11 keeps the minimum a function of time alone. "Chill" = `Scale` 0.6. |
| `PursuitSettings` / `PursuitInputs` / `PursuitLane` / `PursuitBrain` | One pursuit car on road coordinates; see "How a patrol car drives" below. |
| `RunAccounting` / `RunStatsSnapshot` | Credits events into `RunStats`: the Traffic and Wheelie areas already price their events (combo, assist penalty) in the struct's `Reward`; when it is filled it is trusted (and the stats combo is advanced for the HUD), otherwise the Economy formula pays. Loop-outs always forfeit. `AdvanceRide` stops at a crash, so the tumbling bike's roll is not the rider's lean and the slide costs no average speed. `CrossedMilestone` reports the first milestone crossed by a distance step. `RunStatsSnapshot` is the HUD's one-copy view of the run. |
| `ConfirmPress` | Two presses within a window, for the restart button. |

#### How a patrol car drives (`PursuitBrain`)

All gaps to the rider are **bumper gaps**: from the car's nose to the bike's tail (centre distance − 3.5 m).

* **Closing in.** Target speed = rider + 25 m/s from 100 m away, down to + 5 m/s inside 20 m, at least 35 m/s, at most 65 m/s (234 km/h). A car dispatched 160 m back is within 80 m after 4 s and within 20 m after about 9 s.
* **Holding off.** On top of that the speed never exceeds the one from which the car could still stop behind the rider if they braked at 10 m/s² right now: `v² ≤ 2·b_car·(gap − holdOff + v_rider²/(2·b_rider))`. It settles 3 m behind a slow rider and about 7 m behind one at 145 km/h, and stops behind a rider who brakes to a halt even on a single lane.
* **Steering around.** When contact is due within 1.2 s all the same (the rider crashes, or cuts in), or while the car is beside or ahead of the rider, it is `Evading`: it takes the nearest free lane clear of the rider, on the side it is already on, keeps the rider's pace until it is out of their way, then drops back at 4 m/s and returns once it is behind them.
* **Traffic.** `PursuitInputs.AddVehicle` sorts civilians and other pursuers into the car's lane and its two neighbours. The car follows its leader (5 m + 0.5 s) and compares the average speed the three lanes allow over the next 6 s, with a bias of 2 m/s per lane toward the rider's lane. It never enters a lane where somebody is alongside. Early in a run (6 vehicles per km and lane) it keeps up with a 120 km/h rider; at 16 per km a rider who splits lanes shakes it off.
* **Lanes that end** are left beforehand (`FirstLane` / `LastLane`); `ShiftLanes` renumbers where a lane opens or closes at the median, without moving the car.
* **Catch.** Nose within 8 m, within 0.75 lane of the rider, rider below the minimum, for 2 s (drains ×2 when broken); reported once.
* **Leaving.** `Withdraw()` (siren off, 9 m/s slower than the rider, `Lost` at 160 m or after 20 s); `Reengage()` resumes. `Lost` also at 280 m, inside the 300 m of road kept behind the player.

### Runtime (`NoHesi.Police`)

* **`RunDirector : MonoBehaviour, IRunClock`** (order 100; registers `IRunClock` and `RunDirector`). `StartRun()` resets everything, seeds the run, samples the road start, caps the minimum speed at `minSpeedTopSpeedShare` (0.8) of the bike's own top speed (132 km/h on the starter bike), raises `RunStarted` (+ "RIDE" toast). `autoStart` starts once a player is registered (after `autoStartDelayS`). Subscribes to `NearMiss`, `LaneSplit`, `WheelieStarted/Ended`, `Crashed` (crash cause into the stats; a player flagged crashed without an event counts as a Collision). From the crash on, time, distance, speed and lean stand still. `EndRun(reason)` runs exactly once; it first closes a wheelie still in the air (`WheelieSystem.EndForRun`, so its distance and bests are in the summary) and, unless the rider has crashed, hands the bike to `MotorcycleController.SetRideOver`, which stops it in its lane while the keys and the stick work the summary. `EndRunEarly()` is for every early exit (restart, quit to the menu, closing the game) and keeps the outcome the run already has: Caught during the overlay, Crashed during the crash camera, else Quit. While `RunDirector.RunIsOver` the crash system and the `PlayerTracker` announce nothing over the summary; `BeginCaught()` starts the 2 s CAUGHT overlay (Notification) with the threat held at 1, then `EndRun(Caught)`. `caughtAtFullThreat` (on) is the design's "threat 1.0 = caught" rule (§10.3). The summary gets the minimum in force and the seconds spent below it ("Caught below 140 km/h for 11 s"). On a wet road the minimum is multiplied by grip^`wetMinSpeedExponent`, gliding at `wetMinSpeedRatePerS`. `SetPoliceThreat` is written by the PoliceSystem (0 without one). `chillMode` scales difficulty by 0.6 and money by 0.5; with `chillFromSettings` (on) it is read from the saved settings (Settings menu > Chill, design §11) in `Awake`. Pause: `TogglePause/SetPaused/IsPaused/PauseChanged`, `Time.timeScale` 0 with the previous scale restored, optional `AudioListener.pause`. Restart: `Restart()` first ends a live run, so it is credited and saved as on Quit, then reloads `gameplaySceneName` or the active scene with `timeScale` 1. Input: rising edges of `RiderInput.Pause/Restart` read from `GameServices.Input.Current` (the controller consumes one-shots in FixedUpdate). During a live run the restart button must be pressed twice within `restartConfirmS` (1.5 s; the first press raises a toast), after a crash or catch once. While paused the director consumes with `Read()` itself but ignores the Restart hotkey: the pause menu has its own confirmation (design §13.2). `Snapshot(ref RunStatsSnapshot)` / `GetSnapshot()` for the HUD; `Stats`, `Rules`, `Ramp`, `Summary`, `IsBelowMinimum`, `SpeedDeficitMs`, `SlowTimer01`, `MinimumEnforced`, `PursuitTier`, `PursuerCount`. `ApplyTuning()` rebuilds the Core models from the Inspector values.
* **`PoliceSystem`** (order 110; registers `PoliceSystem`). Owns the `ThreatModel`, a pool of `maxPursuers` (3) `PoliceVehicle`s built at Start under `PolicePool`, one `PursuitBrain` each, and a seeded `TrafficRng` for spawn placement. Spawns one car per step toward the tier's count (re-engaging a withdrawing car first), 120–200 m behind the player (+12 m spacing), already at chase speed, in the lane nearest to the player's that has room between the civilians (falls back to 60 m behind where the road does not reach further). Cars on the road stay until the threat is below `despawnThreat` (0.2). Lanes are compared across the road counted from the median (`Carriageway.InsetLanes`), so "the rider's lane" means the same physical lane on both sides of a lane change. Siren: each car implements `ISirenEmitter : NoHesi.Audio.ISirenSource` and is registered in `ISirenSourceRegistry` (created and registered here if PoliceAudio has not); `Intensity` = threat. Every car is reported to the `TrafficManager` each step (`ReportPoliceCar`), so civilians see it as a vehicle and make way for its siren (`Docs/areas/Traffic.md`). Events: `PoliceThreatChanged` on |Δ| > 0.02, `Notification` "SPEED UP" (meter rising past tier 1 while slow) and "POLICE CLOSING" (tier 2), re-armed below 0.1. A crash pins the threat at 1; with `pursueAfterCrash` the cars drive to the scene and stop `sceneStandoffM` further back than usual, behind the bike or the thrown rider, whichever lies further back. After `RunEnded` they keep driving and pull up while the threat and the sirens fade over `sirenFadeS`; the strobes stay on.
* **`PoliceVehicle`** — kinematic interpolated Rigidbody + BoxCollider, layer Police, tag Police (if defined). Primitive black-and-white sedan (black bonnet/boot, white doors and roof, tinted cabin, emissive head/tail lights, four cylinder wheels). The LODGroup's far level is a dark body with a white cabin that keeps the light bar and lamps. Light bar: red and blue lenses that swap between a lit emissive and a dark material in a double-flash pattern at `strobeHz` at any distance, each with a point `Light` (intensity 6, range 18 m) that runs only within `lightRangeM` (100 m) of the player. `Apply(sample, distanceAlong, laneFloat, speed, dt)` places it on the road sample (`MovePosition/MoveRotation`) with the nose along its path.
* **`PoliceTuning.cs`** — `RunRulesTuning`, `ThreatTuning`, `DifficultyTuning`, `PursuitTuning`, `PoliceVisualTuning`: serializable Inspector mirrors with a tooltip on every field and `ToSettings()`. Their defaults come from the Core settings classes, so the EditMode tests run on the shipped values.

### Bootstrap

Add `RunDirector` and `PoliceSystem` to any object; no wiring. They resolve the player, road, input, save and traffic through `GameServices` and tolerate their absence (no road = no pursuit cars, threat only; no player = the rider is stationary and the run ends after grace + 8 s; no PoliceSystem = threat 0, and the slow timer decides).

## 2. Tuning guide

### RunRulesTuning (`RunDirector.rules`)
| Field | Effect | Typical |
|---|---|---|
| `gracePeriodS` | No minimum enforced for this long (and the slow/stationary timers stay at 0). Design §10.3: 10. | 10–30 |
| `baseMinSpeedMs` / `capMinSpeedMs` | Minimum when grace ends / what it climbs toward (multipliers included). Design §10.2 (shipped): 22.2 → 55.6 m/s = 80 → 200 km/h. A gentler curve: 12 → 45. A slow bike climbs toward `minSpeedTopSpeedShare` of its top speed instead. | 10–22 / 40–56 |
| `timeConstantS` / `distanceConstantM` | How fast the minimum climbs with run time / distance (exponential approach). Larger = gentler. Shipped: 240 s and no distance term (0). | 240–800 / 0 or 20–40 km |
| `deficitScaleMs` / `deficitBoostMax` | Slow timer (only without the threat rule): accrual rate = 1 + boost·clamp01(deficit/scale). Boost 0 = pure time under the minimum. | 10 / 0.3–0.8 |
| `recoveryRate` | Timer drain rate while above the minimum (1 = symmetric). | 0.3–1 |
| `slowLimitEarlyS` / `slowLimitLateS` / `slowLimitTightenOverS` | Seconds under the minimum allowed right after grace / deep into the run / seconds over which it tightens. | 10–15 / 5–8 / 300–600 |
| `stationarySpeedMs` / `stationaryLimitS` | Stationary rule. | 1 / 6–10 |
| `crashResolutionDelayS` | Crash → RunEnded delay for the crash camera (design 2.5). | 2–3 |

### ThreatTuning (`PoliceSystem.threat`)
| Field | Effect | Typical |
|---|---|---|
| `riseRatePerS` / `fallRatePerS` | Meter speed (design 1/8 and 1/4). | 0.1–0.2 / 0.2–0.5 |
| `deficitScaleMs` / `deficitClampMax` | One unit of deficit (design 40 km/h) and the clamp (1.5). | 11.1 / 1.5 |
| `proximityNearM` / `proximityFarM` / `proximityWeight` / `proximityGateThreat` | How much a close pursuer feeds the meter and when (gate: full at a deficit meter ≥ 0.45, fading to 0). Weight 0 (shipped) = the pure §10.3 formula. | 10 / 150 / 0 (0.6–0.9 to enable) / 0.3–0.5 |
| `timePressureMax` / `timePressureTauS` | Slow baseline pressure (keep below `tier1Threshold`). 0 (shipped) keeps a compliant rider at exactly 0. | 0 (≤ 0.1 to enable) / 600 |
| `tier1/2/3Threshold`, `tierHysteresis` | Sirens / patrol car / multiple cars; drop hysteresis. | 0.15 / 0.45 / 0.75, 0.05 |
| `pursuersAtTier2` / `pursuersAtTier3` | Cars fielded (capped by `maxPursuers`). | 1 / 2–3 |

### PursuitTuning (`PoliceSystem.pursuit`)
| Field | Effect | Typical |
|---|---|---|
| `speedAdvantageMs` / `farAdvantageMs`, `advantageNearM` / `advantageFarM` | Closing speed near / far from the rider, and the bumper gaps where each applies. | 3–8 / 15–30, 20 / 100 |
| `minPursuitSpeedMs` / `maxPatrolSpeedMs` | Slowest chase on a clear road (arrival at a stopped rider) / top speed (65 m/s = 234 km/h: above that the rider outruns them). | 30–40 / 55–70 |
| `accelMs2` / `brakeMs2` | Car dynamics. | 5–8 / 9–10 |
| `riderBrakeMs2` | Braking the cars expect of the rider. Above `brakeMs2` they keep more distance at speed; well below it they tailgate and have to swerve when the rider brakes. | 9–11 |
| `holdOffGapM` / `riderLengthM` / `dropBackMs` | Closest gap / bike length for the gaps / dropping back after overshooting. | 2–4 / 2.1 / 3–6 |
| `laneChangeLanesPerS` / `evadeLanesPerS` / `lateralAccelLanesPerS2` / `fullLateralSpeedMs` | Lateral rate normally / out of the rider's way, how fast it builds up, and the speed below which it shrinks. | 0.6–1 / 1.3 / 2.5 / 8 |
| `riderClearanceLanes` / `evadeHorizonS` | Lateral room for passing the rider / how early the car steers around them. | 0.5 / 1–1.5 |
| `passGainMs` / `passHorizonS` / `riderLaneBiasMs` | When another lane is worth it. Keep the bias above the gain. | 1.5 / 4–8 / 2 |
| `laneChangeMarginM` / `laneChangeMarginS` | Room needed beside the car before it moves over. | 2 / 0.7 |
| `trafficFollowGapM` / `trafficHeadwayS` / `obstacleReachLanes` | Distance to a civilian ahead / when a vehicle counts as being in a lane. | 5–8 / 0.5–0.8 / 0.6 |
| `catchDistanceM` / `catchHoldS` / `catchLaneToleranceLanes` / `catchDrainRate` | Catch rule (bumper gap). | 8 / 2 / 0.75 / 2 |
| `spawnBehindMinM` / `spawnBehindMaxM` / `spawnSpeedAboveMinMs` | Spawn window and least speed (brief: 120–200 m). | 120 / 200 / 3 |
| `lostBehindM` / `despawnThreat` | Give-up distance (keep it inside the 300 m of road behind the player); threat below which cars withdraw (brief: 0.2). | 250–290 / 0.2 |
| `withdrawDropBackMs` / `withdrawDespawnM` / `withdrawTimeoutS` | Withdrawal: speed below the player, despawn distance, timeout. | 9 / 160 / 20 |

### DifficultyTuning (`RunDirector.difficulty`)
`timeWeight` 0.6, `timeTauS` 300, `distanceWeight` 0.4, `distanceTauM` 15 000, `cap` 1, `maxRisePerS` 0.003 (3 %/10 s; 0 = unlimited), `minSpeedMultiplierAtMax` 1.1 (used only with `applyDifficultyToMinSpeed`). The §11 end points (density, lane drops, mistakes, speed variation, spawn weights, headways, rain) are on the TrafficManager, RoadNetwork and WeatherSystem. `RunDirector.chillMode` applies `chillDifficultyScale` (0.6) and `chillMoneyScale` (0.5); `chillFromSettings` (on) takes the flag from `GameSettingsData.chill`.

### RunDirector
`minSpeedTopSpeedShare` (0.8; 0 = every bike rides the full curve), `wetMinSpeedExponent` (0.5; 0 = dry curve in the rain) / `wetMinSpeedRatePerS` (0.02), `applyDifficultyToMinSpeed` (off), `caughtAtFullThreat` (on), `autoStart` / `autoStartDelayS`, `caughtDelayS` (2), `seed` (0 = random), `distanceSource` (Auto), `moneyRefreshS` (0.1), `handlePause` / `handleRestart` / `restartConfirmS` (1.5) / `pauseAudioListener`, `gameplaySceneName` (empty = active scene), `notify`, `startMessage`, `caughtMessage`, `restartConfirmMessage`.

### PoliceSystem / PoliceVisualTuning
`spawnPursuers`, `maxPursuers` (3), `seed`, `trafficLookaheadM` (200) / `trafficLookbackM` (60), `laneLookaheadS` (3.5) / `laneLookaheadMinM` (40), `spawnSpacingM` (12) / `spawnAttempts` (4), `pursueAfterCrash`, `sceneStandoffM` (8), `sirenFadeS` (2.5), `threatEventDelta` (0.02), `notify`, `speedUpMessage`, `closingMessage`, `notifyResetThreat` (0.1). Visuals: `bodySize` (width, height, length: 1.9 × 1.45 × 4.9), colours, `strobeHz` (2.5), `lightRangeM` (100), `lightIntensity` (6), `lightRangeOfPointLightM` (18), `lensEmissive` (6), `wheelRadiusM`, `yawSmoothing`, `useLod` / `lodScreenHeight` / `cullScreenHeight`.

## 3. Tests

EditMode (dotnet + Unity), on the shipped settings unless a test says otherwise: `RunRulesTests` (the shipped curve is the design's after the grace period and depends on time alone, design scenario 13 numbers, no catalog bike is asked for more than 80 % of its top speed, wet scale; **rules and threat meter together**: from 1 to 60 km/h under the minimum, early and late, the run never ends before the meter is full; stationary rule, seconds below the minimum; slow timer limits, accrual, recovery and an hour of alternating dips; crash delay and latching), `ThreatModelTests` (scenario 13: 1.0 in 8 s ± 0.1 at 40 km/h under and 0 in 4 s, the clamp, no rise during grace, pinned by a crash and by a catch, the optional extensions, tiers and hysteresis, random steps in range), `DifficultyRampTests` (formula, cap/scale, rate limit, catch-up, minimum-speed knob), `PursuitBrainTests` (a chase harness that fails on any contact between car, bike and civilians: closing in and catching from 5 to 40 m/s, how fast a car is in sight, the scene of a crash, hard braking with the car on the bumper or closing, stopping on a single lane at any moment of the approach, a crash right in front, getting out of the way when ahead or beside, passing and following civilians, blocked lanes, threading light and dense traffic, lanes that end, renumbering, dispatch, withdrawal, ten minutes behind an erratic rider for five seeds), `RunAccountingTests` (priced vs unpriced events, loop-out forfeit, milestones, nothing counts after a crash, confirm press).

PlayMode (Unity only, compile-checked here): `RunDirectorPlayTests` — a stationary bike is caught (RunEnded once) within grace + stationary limit + caught delay; a bike held at 25 m/s never ends the run in 40 s; a scripted crash ends the run after the resolution delay with the duration of the ride alone; one press of restart only asks; after a caught run the bike stops upright with the throttle and a steer key held; an early exit keeps Caught and Crashed; pause freezes the clock. `PoliceSystemPlayTests` (procedural `RoadNetwork` + a road-following stub player with a bike-sized collider) — a slow rider gets a patrol car behind in their lane with the siren registered and is caught at a full meter, with minimum and time in the summary; with the threat rule off the car's own catch rule ends the run after the hold time; no contact when the rider brakes hard with a car on the bumper; after the run the cars pull up, sirens and threat fade; no sideways jump over a kilometre of changing lanes; a rider who accelerates is let go; a crash pins the threat at 1.

## 4. Limitations

* Pursuit cars are the Police area's own `PoliceVehicle`s, not `TrafficManager.SpawnSpecific` vehicles: a pooled `TrafficVehicle` is driven by the civilian `TrafficBrain` and despawned by the manager's window, so it can neither chase nor honour the catch rule.
* Civilian drivers clear the lane for a siren only when they have a safe gap; boxed in, they stay and the car has to go around. The cars never leave their carriageway: a rider on the oncoming lanes is followed from the leftmost lane of their own side and cannot be caught there by the catch rule.
* At 40 km/h under the minimum the meter is full 4.4 s after the first car is sent, before it reaches the bumper; it closes in during the overlay. The catch rule decides a run only with `caughtAtFullThreat` off.
* `RunDirector` takes the crash cause from `RunEvents.Crashed`; a controller flagged crashed without an event is recorded as a Collision.
* Chill mode is read at scene start; changing it in the pause menu applies from the next run. The money halving is applied to the summary and the live figure, not inside the Economy.
* The off-road rule (design §2.4, more than 3 s off the road) lives in the Scenes area's `PlayerTracker`, which reports it as a crash.
* Pause/restart detect rising edges of `RiderInput.Pause/Restart` on `Current`; when no motorcycle controller consumes the one-shot latches of `LegacyInputSource` (no player in the scene) a second press cannot be detected until something calls `Read()`. While paused the director consumes the input itself.
* Pursuers spawn only where the road network has generated road behind the player (falls back to 60 m behind).
* Strobe point lights are real `Light` components (two per car, at most six); on the Low preset a bootstrap may set `lightIntensity` to 0 to keep only the emissive lenses.
* The EditMode numbers assume `fixedDeltaTime` ≈ 0.01; the models are frame-rate independent but the tests quote tolerances for that step.
