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
    RunStats.Advance → DifficultyRamp.Step → RunRules.MinSpeedMultiplier → RunRules.Step → verdict
    Economy.LiveMoney every 0.1 s (RunMoney for the HUD); milestone toasts
    verdict Crashed → EndRun(Crashed); verdict Caught → BeginCaught() → caughtDelayS → EndRun(Caught)
    EndRun: Economy.BuildSummary, IsNewBestDistance vs SaveData.stats, RunEvents.RunEnded (SaveSystem persists), clock frozen
PoliceSystem.FixedUpdate (110):
    ThreatModel.Step(speed, IRunClock.MinimumSpeedMs, enforced, elapsed) with the nearest engaged pursuer's gap
    → RunDirector.SetPoliceThreat, RunEvents.PoliceThreatChanged (Δ > 0.02), "SPEED UP" / "POLICE CLOSING" toasts
    tier ≥ 2 → pursuers to the tier's count: PursuitBrain.Step per car → PoliceVehicle.Apply (kinematic MovePosition)
    brain Caught → RunDirector.BeginCaught(); threat < despawnThreat → cars withdraw (drop back, siren off) and despawn
DifficultyApplier.FixedUpdate (−60): publishes DifficultyOutputs (+ Changed event) from the director's ramp
RunDirector.Update: Pause (Time.timeScale 0 toggle, PauseChanged event, AudioListener.pause) and Restart (scene reload)
```

### Core (`NoHesi.Core.Police`)

| Class | Role |
|---|---|
| `RunRulesSettings` / `RunRules` | Minimum-speed curve `v_min = base + (cap − base)·(1 − e^−(t'/τ + d/D))` with `t'` = time after the grace period; the external `MinSpeedMultiplier` from the difficulty ramp scales it but the cap always holds. The Runtime's `RunRulesTuning` ships the design §10.2 curve: 10 s grace, then 80 → 200 km/h with τ = 240 s and no distance term (≈128 km/h two minutes in, the red speedometer tick). `RunRulesSettings.Design` is the same curve without the grace shift (scenario 13 numbers); the Core field defaults (12 m/s after 20 s, τ = 600 s, D = 30 km, cap 45 m/s) are a gentle reference curve used by the EditMode tests. Slow timer: accrues `1 + boost·clamp01(deficit/scale)` seconds per second below the minimum, drains at `RecoveryRate` above it; the limit tightens linearly from `SlowLimitEarlyS` (12) to `SlowLimitLateS` (6) over `SlowLimitTightenOverS` (480 s) after grace. Stationary rule: below 1 m/s for 8 s after grace. Crash: `NotifyCrashed()` → verdict `Crashed` after `CrashResolutionDelayS` (2.5 s crash cam). `Step(dt, speed, elapsed, distance)` returns the latched `RunEndReason`; `SlowTimer01` is the HUD meter. |
| `ThreatSettings` / `ThreatModel` | Design §10.3 meter: `+k_rise·clamp((v_min − v)/40 km/h, 0, 1.5)` below the minimum, `−k_fall` above (full in 8 s at 40 km/h under, empty in 4 s), only while enforced. Combined threat = `max(deficit, proximity·weight·gate(deficit)) + timePressure`, clamped 0..1; a crash pins it at 1. The proximity and time-pressure terms are optional extensions of §10.3 and ship **off** (`ThreatTuning.proximityWeight` 0, `timePressureMax` 0), so the shipped meter is the design's pure rise/fall formula and a compliant rider's meter sits at exactly 0. When enabled: proximity is 1 at ≤ 10 m from the nearest engaged pursuer, 0 at ≥ 150 m, gated by the deficit meter (`ProximityGateThreat`, 0.45) so cars let a rider go once they are back above the minimum; time pressure creeps to at most `TimePressureMax` with τ = 600 s. Tiers with 0.05 hysteresis on the way down: 0 none (< 0.15), 1 sirens distant, 2 patrol car behind (≥ 0.45), 3 multiple cars (≥ 0.75); `DesiredPursuers` = 0/0/1/3. |
| `DifficultySettings` / `DifficultyOutputs` / `DifficultyRamp` | Design §11: `clamp(0.6·(1 − e^−t/300) + 0.4·(1 − e^−d/15 km), 0, cap)·scale` (`Evaluate`). The stepper never decreases and rises at most `MaxRisePerS` (0.003 = 3 % per 10 s), so even a 216 km/h rider feels a tide, not a step; it catches up to the formula whenever the slope is gentle. `Derive` fills the §11 table: density 6 → 16 veh/km/lane (`TrafficDensityMultiplier` 1 → 2.67), lane drops 0.15 → 0.6 /km (`LaneDropFrequencyMultiplier` 1 → 4), low-lane probability 0.2 → 0.55, mistake rate 0.05 → 0.5 /veh/min (ease-in d²), speed σ 0.06 → 0.18, sports ×1 → 3, trucks ×1 → 2, headway 1 → 0.6 (`AiAggressiveness` = d), rain 0.15 → 0.4, `MinSpeedMultiplier` 1 → 1.1. "Chill" = `Scale` 0.6. |
| `PursuitSettings` / `PursuitInputs` / `PursuitBrain` | One pursuit car on road coordinates: target lane = the player's lane (0.6 lanes/s), target speed = `min(player + 5, 55 m/s)`, never below the hold-off gap (matches speed), drops back when ahead, slows behind civilians (`gap − 8 m` over a 0.8 s headway), acceleration 6 / braking 9 m/s². Catch: within 6 m behind, in the lane (±0.75 lane), while the player is below the minimum, for 2 s (timer drains ×2 when broken); reported once. `Withdraw()` breaks off (siren off, −9 m/s below the player, `Lost` at 160 m behind or after 20 s); `Reengage()` resumes. `Lost` also at 450 m behind. Spawn helpers: 120–200 m behind, `min + 3 m/s`. |
| `RunAccounting` / `RunStatsSnapshot` | Credits events into `RunStats`: the Traffic and Wheelie areas already price their events (combo, assist penalty) in the struct's `Reward`; when it is filled it is trusted (and the stats combo is advanced for the HUD), otherwise the Economy formula pays. Loop-outs always forfeit. `CrossedMilestone` reports the first milestone crossed by a distance step. `RunStatsSnapshot` is the HUD's one-copy view of the run. |

### Runtime (`NoHesi.Police`)

* **`RunDirector : MonoBehaviour, IRunClock`** (order 100; registers `IRunClock` and `RunDirector`). `StartRun()` resets everything, seeds the run, samples the road start, raises `RunStarted` (+ "RIDE" toast). `autoStart` starts once a player is registered (after `autoStartDelayS`). Subscribes to `NearMiss`, `LaneSplit`, `WheelieStarted/Ended`, `Crashed` (crash cause into the stats; a player flagged crashed without an event counts as a Collision). `EndRun(reason)` runs exactly once; `BeginCaught()` starts the 2 s CAUGHT overlay (Notification) before `EndRun(Caught)`; `caughtAtFullThreat` (on) is the design's "threat 1.0 = caught" rule (§10.3), with the slow timer, the stationary rule and the pursuers' catch rule as backstops. `SetPoliceThreat` is written by the PoliceSystem (0 without one). `chillMode` scales difficulty by 0.6 and money by 0.5; with `chillFromSettings` (on) it is read from `GameSettingsData.chill` (the Settings menu's Chill option, design §11) in `Awake`. Pause: `TogglePause/SetPaused/IsPaused/PauseChanged`, `Time.timeScale` 0 with the previous scale restored, optional `AudioListener.pause`. Restart: `Restart()` reloads `gameplaySceneName` or the active scene with `timeScale` 1. Input: rising edges of `RiderInput.Pause/Restart` read from `GameServices.Input.Current` (the controller consumes one-shots in FixedUpdate); while paused the director consumes with `Read()` itself but ignores the Restart hotkey, so the pause menu's confirm-on-second-press owns the destructive actions (design §13.2). `Snapshot(ref RunStatsSnapshot)` / `GetSnapshot()` for the HUD; `Stats`, `Rules`, `Ramp`, `Summary`, `IsBelowMinimum`, `SpeedDeficitMs`, `SlowTimer01`, `MinimumEnforced`, `PursuitTier`, `PursuerCount`. `ApplyTuning()` rebuilds the Core models from the Inspector values.
* **`PoliceSystem`** (order 110; registers `PoliceSystem`). Owns the `ThreatModel`, a pool of `maxPursuers` (3) `PoliceVehicle`s built at Start under `PolicePool`, one `PursuitBrain` each, and a seeded `TrafficRng` for spawn placement. Spawns one car per step toward the tier's count (re-engaging a withdrawing car first), 120–200 m behind the player (+12 m spacing) in the player's lane at `min + 3 m/s`, on a valid road sample (falls back to 60 m behind). Civilian avoidance reads `TrafficManager.Active` (same lane within 80 m) plus other pursuers. Siren: each car implements `ISirenEmitter : NoHesi.Audio.ISirenSource` and is registered in `ISirenSourceRegistry` (created and registered here if PoliceAudio has not); `Intensity` = threat. Events: `PoliceThreatChanged` on |Δ| > 0.02, `Notification` "SPEED UP" (meter rising past tier 1 while slow) and "POLICE CLOSING" (tier 2), re-armed below 0.1. A crash pins the threat at 1; with `pursueAfterCrash` the cars still arrive at the scene but never catch.
* **`PoliceVehicle`** — kinematic interpolated Rigidbody + BoxCollider, layer Police, tag Police (if defined). Primitive black-and-white sedan (black bonnet/boot, white doors and roof, tinted cabin, emissive head/tail lights, four cylinder wheels, a LODGroup with a coarse box). Light bar: red and blue lenses that swap between a lit emissive and a dark material in a double-flash pattern at `strobeHz`, each with a point `Light` (intensity 6, range 18 m); both run only within `lightRangeM` (100 m) of the player. `Apply(distanceAlong, laneFloat, speed, road, dt)` places it on the road sample (`MovePosition/MoveRotation`).
* **`DifficultyApplier`** (order −60; registers `DifficultyApplier`). Reads the director's ramp (or derives from `IRunClock.Difficulty01` with its own tuning) and exposes `Outputs` + `Changed`. What it found to push into: nothing. `TrafficManager` (density, σ, headways, mistakes, spawn weights), `RoadNetwork` (lane drops, low-lane probability, curvature) and `WeatherSystem` (rain probability) all read `IRunClock.Difficulty01` directly and build their policies once from their own Inspector tuning, which already mirrors the §11 table; the ramp reaches them through `Difficulty01`, which the RunDirector serves from this same `DifficultyRamp`.
* **`PoliceTuning.cs`** — `RunRulesTuning`, `ThreatTuning`, `DifficultyTuning`, `PursuitTuning`, `PoliceVisualTuning`: serializable Inspector mirrors with a tooltip on every field and `ToSettings()`.

### Bootstrap

Add `RunDirector`, `PoliceSystem` and optionally `DifficultyApplier` to any object; no wiring. They resolve the player, road, input, save and traffic through `GameServices` and tolerate their absence (no road = no pursuit cars, threat only; no player = the rider is stationary and the run ends after grace + 8 s; no PoliceSystem = threat 0).

## 2. Tuning guide

### RunRulesTuning (`RunDirector.rules`)
| Field | Effect | Typical |
|---|---|---|
| `gracePeriodS` | No minimum enforced for this long (and the slow/stationary timers stay at 0). Design §10.3: 10. | 10–30 |
| `baseMinSpeedMs` / `capMinSpeedMs` | Minimum when grace ends / hard ceiling (multipliers included). Design §10.2 (shipped): 22.2 → 55.6 m/s = 80 → 200 km/h. A gentler curve: 12 → 45. | 10–22 / 40–56 |
| `timeConstantS` / `distanceConstantM` | How fast the minimum climbs with run time / distance (exponential approach). Larger = gentler. Shipped: 240 s and no distance term (0). | 240–800 / 0 or 20–40 km |
| `deficitScaleMs` / `deficitBoostMax` | Slow-timer accrual rate = 1 + boost·clamp01(deficit/scale). Boost 0 = pure time under the minimum. | 10 / 0.3–0.8 |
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
| `speedAdvantageMs` / `maxPatrolSpeedMs` | Chase speed = player + advantage, capped (55 m/s = 198 km/h: above that the rider outruns them). | 3–8 / 50–60 |
| `accelMs2` / `brakeMs2` | Car dynamics. | 5–8 / 8–10 |
| `laneChangeLanesPerS` | Lateral rate into the player's lane. | 0.4–0.8 |
| `catchDistanceM` / `catchHoldS` / `catchLaneToleranceLanes` / `catchDrainRate` | Catch rule (brief: 6 m for 2 s). | 6 / 2 / 0.75 / 2 |
| `holdOffGapM` / `dropBackMs` | No ramming; dropping back after overshooting. | 3 / 3 |
| `trafficFollowGapM` / `trafficHeadwayS` | Civilian avoidance. | 8 / 0.8 |
| `spawnBehindMinM` / `spawnBehindMaxM` / `spawnSpeedAboveMinMs` | Spawn window and speed (brief: 120–200 m). | 120 / 200 / 3 |
| `lostBehindM` / `despawnThreat` | Give-up distance; threat below which cars withdraw (brief: 0.2). | 400–500 / 0.2 |
| `withdrawDropBackMs` / `withdrawDespawnM` / `withdrawTimeoutS` | Withdrawal: speed below the player, despawn distance, timeout. | 9 / 160 / 20 |

### DifficultyTuning (`RunDirector.difficulty`)
`timeWeight` 0.6, `timeTauS` 300, `distanceWeight` 0.4, `distanceTauM` 15 000, `cap` 1, `maxRisePerS` 0.003 (3 %/10 s; 0 = unlimited), and the §11 end points (`densityAtMin/Max`, `laneDropsPerKmAtMin/Max`, `lowLaneProbabilityAtMin/Max`, `mistakeRateAtMin/Max`, `speedVariationAtMin/Max`, `sportsWeightAtMax`, `truckWeightAtMax`, `headwayScaleAtMax`, `rainProbabilityAtMin/Max`, `minSpeedMultiplierAtMax` 1.1). `RunDirector.chillMode` applies `chillDifficultyScale` (0.6) and `chillMoneyScale` (0.5); `chillFromSettings` (on) takes the flag from `GameSettingsData.chill`.

### RunDirector
`applyDifficultyToMinSpeed` (on), `caughtAtFullThreat` (on), `autoStart` / `autoStartDelayS`, `caughtDelayS` (2), `seed` (0 = random), `distanceSource` (Auto), `moneyRefreshS` (0.1), `handlePause` / `handleRestart` / `pauseAudioListener`, `gameplaySceneName` (empty = active scene), `notify`, `startMessage`, `caughtMessage`.

### PoliceSystem / PoliceVisualTuning
`spawnPursuers`, `maxPursuers` (3), `seed`, `trafficLookaheadM` (80), `spawnSpacingM` (12), `pursueAfterCrash`, `threatEventDelta` (0.02), `notify`, `speedUpMessage`, `closingMessage`, `notifyResetThreat` (0.1). Visuals: `bodySize` (1.9 × 1.45 × 4.9), colours, `strobeHz` (2.5), `lightRangeM` (100), `lightIntensity` (6), `lightRangeOfPointLightM` (18), `lensEmissive` (6), `wheelRadiusM`, `useLod`.

## 3. Tests

EditMode (dotnet + Unity, 74 tests): `RunRulesTests` (base at grace end, gradual rise, monotonic in time and distance over 2 h, cap with multipliers, design scenario 13 numbers, limit tightening, the 5 s stop at 60 s that must not end the run, the limit that does, accrual boost bounds, recovery rate, stationary rule and grace, crash delay and latching, an hour of alternating dips that never ends), `ThreatModelTests` (scenario 13: 1.0 in 8 s ± 0.1 at 40 km/h under and 0 in 4 s, 5.3 s at 60 under and the clamp, rate table, no rise during grace, crash pin, proximity table and gating, let-go when fast, time pressure bounds, tier thresholds and hysteresis without flapping, 100 000 random steps in range), `DifficultyRampTests` (formula values, monotonic and capped, cap/scale, the 3 %-per-10 s rate limit at 216 km/h over 30 minutes, catch-up, the §11 table at both ends, ease-in mistakes, monotone outputs), `PursuitBrainTests` (closing, hold-off, catch after the hold time, never through the rider, fast rider outruns, speed targets, civilian following, lane following and clamping, catch drain, same-lane rule, withdraw and re-engage, timeout, spawn windows, 10-minute random chase stability), `RunAccountingTests` (priced vs unpriced events, loop-out forfeit, milestones).

PlayMode (Unity only, compile-checked here): `RunDirectorPlayTests` — a stationary reference bike is caught (RunEnded once, `Caught`) within grace + stationary limit + caught delay; a bike held at 25 m/s by scripted input never ends the run in 40 s (distance, top speed and live money accrue, snapshot consistent); a scripted `RunEvents.Crashed` ends the run `Crashed` with the cause after the resolution delay and later verdicts change nothing; pause freezes the clock and resumes. `PoliceSystemPlayTests` (procedural `RoadNetwork` + a road-following stub player) — a slow rider raises the threat, gets a patrol car 60–230 m behind in their lane with the siren registered and the Police layer, and is caught; a rider who accelerates sees the chase break off and the cars withdraw and despawn; a crash pins the threat at 1 and ends the run `Crashed`.

## 4. Limitations

* Pursuit cars are the Police area's own `PoliceVehicle`s, not `TrafficManager.SpawnSpecific` vehicles: a pooled `TrafficVehicle` is driven by the civilian `TrafficBrain` (IDM cruise, overtakes, merges) and despawned by the manager's window, so it cannot chase at `player + 5` in the player's lane or honour the catch rule. The `TrafficManager` is used read-only (`Active`) for civilian avoidance; without it pursuers ignore traffic (they are kinematic and will pass through cars).
* The police cars do not interact with the `LaneRegistry`, so civilian drivers do not yield to them, and the cars do not avoid oncoming traffic (they never leave their carriageway).
* The threat meter reaching 1.0 ends the run as Caught (design §10.3); the slow timer (12 → 6 s), the stationary rule and a pursuer's catch rule remain as backstops. Because the meter fills in 8 s at 40 km/h under the minimum, the pursuit cars are mostly a visual escalation (tier 2 at 0.45): turning `caughtAtFullThreat` off makes the catch rule decisive again. The design's "off-road for 3 s" fail condition is not implemented: the road has barriers and leaving it ends in a crash.
* `RunDirector` takes the crash cause from `RunEvents.Crashed`; a controller flagged crashed without an event is recorded as a Collision.
* Chill mode is read from `GameSettingsData.chill` at scene start (`chillFromSettings`); the field exists in the shared settings, but Progression's `SaveSerializer` maps fields explicitly and the UI's `SettingsController` has no Chill row yet, so until those areas add them the option neither persists across sessions nor has a menu toggle (it does apply within a session once the field is set). The money halving is applied to the summary and the live figure, not inside the Economy.
* Pause/restart detect rising edges of `RiderInput.Pause/Restart` on `Current`; when no motorcycle controller consumes the one-shot latches of `LegacyInputSource` (no player in the scene) a second press cannot be detected until something calls `Read()`. While paused the director consumes the input itself.
* Pursuers spawn only where the road network has generated road behind the player (falls back to 60 m behind). Lane indices follow the road sample's `NearestLane`; across a lane drop a pursuer clamps to the new lane count.
* Strobe point lights are real `Light` components (two per car, at most six); on the Low preset a bootstrap may set `lightIntensity` to 0 to keep only the emissive lenses.
* The EditMode numbers assume `fixedDeltaTime` ≈ 0.01; the models are frame-rate independent but the tests quote tolerances for that step.
