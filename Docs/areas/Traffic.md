# Traffic area

AI vehicles, spawning, lane-drop merging, driver mistakes, and the near-miss / lane-split proximity
rewards. Owner folders: `Assets/Scripts/Core/Traffic`, `Assets/Scripts/Runtime/Traffic`,
`Assets/Tests/EditMode/Traffic`, `Assets/Tests/PlayMode/Traffic`.

## 1. Design

### Core (`NoHesi.Core.Traffic`, no UnityEngine)

| Class | Role |
|---|---|
| `TrafficRng` | xorshift32 struct (`NextFloat`, `Range`, `RangeInt`, `Chance`, `Gaussian`, `NextSeed`). Every traffic decision is seeded, so the same seed and inputs reproduce the same traffic. |
| `VehicleCatalog` / `VehicleArchetype` | Nine archetypes: Motorcycle, SmartCar, CompactCar, Sedan, SportsCar, SUV, Pickup, BoxTruck, SemiTruck. Each carries size, mass, cruise speed mean/spread/min/max, max accel, comfort and emergency braking, lane-change willingness and duration, preferred lane (`LanePreference`), the minimum lane count for voluntary changes (trucks need 3), follow headway, mistake scale, merge lookahead (180–350 m, trucks longest), wheel radius, spray scale, spawn weight and a palette. `SpawnWeight(id, difficulty, laneCount)` scales sports cars/motorcycles ×1→3 and trucks ×1→2 with difficulty, removes semis from 1-lane roads; `Pick`, `PickSpawnLane` (slow archetypes keep right, fast ones left), `Find(string)` by enum or display name. |
| `IdmModel` | Intelligent Driver Model. `a = a_max (1 − (v/v0)^δ − (s*/s)²)` with `s* = s0 + vT + vΔv / (2√(a_max b))`; `s` is bumper-to-bumper, `s*` floored at `s0`, infinite gap = free road. `EquilibriumGap(v, s0, T)` for tests. |
| `TrafficBrain` | Pure per-vehicle decision model. `Step(in BrainInputs, dt)` → `BrainOutput` (acceleration, lane, target lane, eased lateral blend 0→1, drift offset, signal, brake lights, state, mistake). States `Cruise`, `Follow`, `ChangingLane`, `Merging`, `Mistake`, `Brake` (hard braking for a stopped obstacle ahead such as crash debris, or a startle tap). Startle (design §9.3): `Startle()` is called by the NearMissDetector when the player passes within 0.5 m at over 40 km/h relative; the brain rolls `StartleChance` (30 %) once per pass (`StartleCooldownS`) and, when it hits, taps the brake for `StartleBrakeS` (0.2 s) at `StartleDecelMs2` (3 m/s²) with `BrainOutput.Startled` set (WorldAudio honks on the near-miss event). Lane splitting (design §9.1): an archetype with `LaneSplits` (the Motorcycle) that is held up and cannot overtake rides the lane line (`LaneSplitLaneFraction` 0.5 of a lane toward the overtaking side, `LaneSplitChance` per evaluation, at most `LaneSplitHoldS`, ramped over `LaneSplitRampS`) while still following its leader with IDM; it stays registered in its own lane (an 0.8 m bike on the line fits between lane-centred cars) and any lane change, mistake or a clearing road ends the split (`BrainOutput.LaneSplitting`). A lane change signals for `SignalTimeS` (1.2 s) before any lateral motion, then blends over the archetype's `LaneChangeDurationS` (~2.5 s) with a smoothstep ease; it is aborted (blend eases back) while the raw progress is below `AbortBlendMax` if the target gap collapses. Voluntary overtakes are evaluated every `OvertakeEvalIntervalS` when the leader is slower than desired by `OvertakeSpeedDeficitMs` and within `OvertakeHeadwayFactor` headways, with probability willingness × (1 + `WillingnessGainAtMax` × difficulty); left first, then right, never into a lane that ends ahead, never on roads narrower than the archetype's minimum. Lane drops: when `LaneDropDistanceM` is inside the archetype's merge lookahead the vehicle in the ending lane enters `Merging`: it signals, claims the target lane (`ClaimsTargetLane`, so followers there yield), matches the target lane leader's speed, accepts gaps that shrink with urgency (`MergeMinGapFactor` right at the taper), slows to `MergeSlowdownFactor` × cruise when nobody lets it in (hazards below `HazardSpeedMs`) and is forced across within `MergeForceDistanceM`. Neighbours that see a signal into their lane just ahead ease off by `CourtesyFactor`. Mistakes are a Poisson process at `lerp(MistakeRateAtMin, MistakeRateAtMax, difficulty²)` × archetype scale per minute, never two at once (`MistakeCooldownS`): BrakeCheck, Drift (only toward a clear lane), SuddenSlow, LateSignal, Unsignalled. Acceleration = min(IDM in own lane, IDM in target lane while moving). `RequestLaneChange(lane, force)` and `ShiftLanes(delta, laneCount)` (lane indices shift when a Left drop removes lane 0). |
| `LaneRegistry` | Allocation-free lane-sorted registry rebuilt every step (`Clear`, `Add`, `Build`; pooled per-lane index lists, insertion sort). Vehicles are listed in their target lane while moving or claiming, and in the drift lane while drifting. `Query(index, lane)` → `LaneGaps` (bumper gaps and speeds ahead/behind, +∞ when empty), `SignallingInto`, `IsGapFree` for spawns. Up to 4 lanes. |
| `SpawnPolicy` | Density 6 → 16 veh/km/lane with difficulty, speed σ 6 % → 18 %, spawn windows (90–420 m ahead, 50–140 m behind for 20 % of spawns), despawn 250 m behind / 600 m ahead, headway/gap minimums, player exclusion zone, oncoming share and windows. `TargetCount(difficulty, lanes)`, `SampleCruiseSpeed` (Gaussian clamped to ±2σ and the archetype's min/max), `RequiredSpawnGap`, `ShouldDespawn`. |
| `ProximityRules` + trackers | `IsNearMiss(gap, closing)`: lateral gap < 0.9 m at closing > 8 m/s; `NearMissTier` 0–4 (tight < 0.5 m, insane < 0.25 m, +1 above 20 m/s closing). `IsLaneSplit`: both gaps < 1.4 m for ≥ 4 m of travel with ≥ 30 km/h speed advantage. `NearMissTracker` keeps one encounter per vehicle while alongside and credits it once the vehicle has passed (contact voids it; per-vehicle cooldown 3 s). `LaneSplitTracker` accumulates travel between a pair and credits once per pair with a 5 s cooldown. |

### Runtime (`NoHesi.Traffic`)

* **`TrafficManager`** (`DefaultExecutionOrder -50`, registers `GameServices.Register<TrafficManager>` in `Awake`). Pools per archetype (`prewarmVehicles` built up front, hard cap `maxVehicles`). Every `FixedUpdate`: samples the player's road position (`road.Sample`), reads difficulty from `GameServices.Run` (0 when absent, `difficultyOverride` for tests), despawns outside the window, caches upcoming lane drops (`GetUpcomingEvents` kind `LaneDrop`, side from the sample flag), rebuilds the same-direction and oncoming registries (the player is an obstacle with id −1; after `RunEvents.Crashed` the released rider ragdoll from the Crash area's `CrashSystem.Ragdoll` is a stopped obstacle with id −2 at its pelvis, so followers enter `Brake` for the debris), spawns toward the density target (oncoming lanes only where `RoadNetwork.HasOncomingTrafficAt` says the archetype at the spawn point carries oncoming traffic, design §9.2: city streets and boulevards, none on the median-separated highway) (gap-checked, never in a lane that ends within the archetype's lookahead, never inside the player exclusion zone), then feeds every brain its neighbour gaps and lane-drop distance and steps it. Public: `Active`, `ActiveCount`, `FindNearest(position, maxDist)`, `SpawnSpecific(archetype, distanceAlong, lane, speed, oncoming)`, `Release`, `DespawnAll`, `SetAnchorDistance`, `Difficulty`, `PlayerDistance`, `Policy`, `Registry`.
* **`TrafficVehicle`** — kinematic interpolated `Rigidbody` + `BoxCollider`, layer Traffic, tag Traffic, `ContinuousSpeculative`. Moves along the road by `DistanceAlong` + lane: position = lerp(lane centre, target lane centre, blend) + drift, yaw from the smoothed lateral velocity, roll from `v²·curvature`, applied with `MovePosition`/`MoveRotation`. Oncoming vehicles use the opposite carriageway sample. When the integer lane count changes under the vehicle the brain's lane index is shifted (Left drops shift down; lane gains keep the geometrically nearest index). Without a manager it steps itself on a free road (`StepStandalone`). `Update` drives blinking signals (1.5 Hz), brake lights, headlights (night/rain), spinning wheels and wheel spray when wet. Collisions with the bike stamp `LastPlayerContactTime`.
* **`VehicleBuilder` / `VehicleVisuals`** — primitive bodies (bike, car, truck layouts) from `PrimitiveFactory`, emissive head/tail/signal materials, a `LODGroup` with a coarse box fallback, `AddCollider`.
* **`NearMissDetector`** / **`LaneSplitDetector`** — resolve the manager through `GameServices` (then `FindObjectOfType`), test the bike against nearby vehicles in the vehicle's / road's frame each `FixedUpdate`, feed the Core trackers, pay through `TrafficRewards` (`Economy.Default` + a shared `ComboTracker`) and raise `RunEvents.NearMiss` / `RunEvents.LaneSplit`. Counters and the shared combo reset on `RunEvents.RunStarted` from the detectors' own per-scene subscriptions (`TrafficRewards.ResetCombo`); the NearMissDetector also startles buzzed drivers (`startleDrivers`, `startleGapM` 0.5, `startleRelativeSpeedMs` 40 km/h).
* **`OppositeCarriageway`** / **`VehicleSprayBinding`** — soft links to the Environment area (`RoadNetwork.SampleOpposite` / `OppositeLaneCount` / `HasOncomingTrafficAt`, `RainEffects.VehicleSpray`) bound once by name so Traffic compiles and runs on its own; without them oncoming traffic and spray are simply off.
* **`TrafficTuning`** — `BrainTuning`, `SpawnTuning`, `ProximityTuning`: serializable Inspector mirrors of the Core settings (every field tooltipped).

### Bootstrap

Add `TrafficManager`, `NearMissDetector` and `LaneSplitDetector` to any object; no wiring needed. They need `IRoadNetwork` and `IPlayerMotorcycle` to do anything and tolerate their absence.

## 2. Tuning guide

### BrainTuning (`TrafficManager.brain`)
| Field | Effect | Typical |
|---|---|---|
| `jamDistanceM` | IDM s0, standstill bumper gap. | 1.5–3 |
| `idmDelta` | IDM exponent. | 4 |
| `signalTimeS` | Signal before lateral motion. Brief requires ≥ 1.2. | 1.2–2 |
| `abortBlendMax` | Raw progress below which a change can still abort. | 0.3–0.6 |
| `gapAheadHeadwayS` / `gapBehindHeadwayS` | Target-lane acceptance headways. | 1.0–1.5 / 1.2–2 |
| `overtakeEvalIntervalS` | Overtake decision cadence. | 1–3 |
| `overtakeSpeedDeficitMs` | Leader slower by this → consider overtaking. | 1.5–4 |
| `overtakeHeadwayFactor` | Leader must be within this many headways. | 2–3 |
| `farLeaderGapM` | Lane with a leader further than this counts as free. | 60–120 |
| `returnToPreferredChance` | Chance to drift back to the preferred lane. | 0.1–0.5 |
| `headwayScaleAtMax` | Headway at difficulty 1 (tailgating). | 0.5–0.8 |
| `willingnessGainAtMax` | Lane-change willingness gain at difficulty 1. | 0.5–1.5 |
| `mergeMinGapFactor` | Gap acceptance at the taper (fraction of normal). | 0.3–0.5 |
| `mergeSlowdownFactor` | Speed while waiting at the taper. | 0.4–0.7 |
| `mergeForceDistanceM` | Forced merge distance before the taper start. | 10–25 |
| `laneDropPassedM` | Drops further behind are ignored. | 30–60 |
| `mergeMatchLeaderWithinM` | Match target-lane leader within this. | 60–100 |
| `hazardSpeedMs` | Hazards below this speed while waiting. | 2–5 |
| `courtesyFactor` | Speed factor when letting a signalling neighbour in. | 0.85–0.95 |
| `mistakeRateAtMin` / `mistakeRateAtMax` | Mistakes per vehicle per minute at difficulty 0 / 1. | 0.02–0.1 / 0.3–0.8 |
| `mistakeCooldownS` | Minimum spacing between a vehicle's mistakes. | 3–8 |
| `brakeCheckS` / `brakeCheckDecelMs2` | Brake-check duration and deceleration. | 0.7–1.5 / 2.5–4 |
| `driftRampS` / `driftHoldS` / `driftLaneFraction` / `driftClearGapM` | Drift envelope and the clearance required on that side. | 0.4–0.8 / 0.5–1.5 / 0.3–0.6 / 6–12 |
| `suddenSlowS` / `suddenSlowFactor` | Sudden slow-down. | 2–4 / 0.6–0.8 |
| `lateSignalTimeS` / `recklessGapFactor` | Late-signal time and gap factor of reckless changes. | 0.2–0.5 / 0.4–0.7 |
| `brakeLightThresholdMs2` | Brake lights below this acceleration. | −0.4 to −1 |
| `startleChance` / `startleBrakeS` / `startleDecelMs2` / `startleCooldownS` | Startle reaction to a close pass (design: 30 %, 0.2 s, 3 m/s²); one roll per pass. | 0.3 / 0.2 / 3 / 3 |
| `obstacleSpeedMs` | Leaders slower than this are stopped obstacles (Brake state). | 1–3 |
| `laneSplitChance` / `laneSplitHoldS` / `laneSplitRampS` / `laneSplitLaneFraction` | Motorcycle lane splitting: chance per evaluation when held up, hold time, ramp, offset (0.5 = on the line). | 0.3–0.7 / 5–12 / 1–2 / 0.5 |

### SpawnTuning (`TrafficManager.spawn`)
| Field | Effect | Typical |
|---|---|---|
| `densityAtMin` / `densityAtMax` | veh/km/lane at difficulty 0 / 1 (design §11). | 6 / 16 |
| `speedVariationAtMin` / `AtMax` | Cruise σ as a fraction of the mean. | 0.06 / 0.18 |
| `spawnAheadMinM` / `MaxM` | Spawn window ahead. Keep the min above the bike's braking distance from view. | 90 / 420 |
| `spawnBehindMinM` / `MaxM` / `spawnBehindShare` | Spawn window behind and its share. | 50 / 140 / 0.2 |
| `despawnBehindM` / `despawnAheadM` | Pool outside this window (design §9.7: 250 behind). | 250 / 600 |
| `minSpawnHeadwayS` / `minSpawnGapM` | Spawn gap rule (max of both). | 1 / 10 |
| `playerExclusionM` | No spawns this close to the bike. | 40–60 |
| `oncomingShare` / `oncomingSpawnAheadM` / `oncomingDespawnBehindM` | Oncoming population. | 0.15 / 450 / 80 |
| `speedClampSigma` | Clamp of the Gaussian speed draw. | 2 |

### TrafficManager
| Field | Effect | Typical |
|---|---|---|
| `prewarmVehicles` / `maxVehicles` | Pool size and hard cap (design §9.7: 120). | 60 / 120 |
| `spawnAutomatically` | Off for scripted scenes/tests. | on |
| `maxSpawnsPerStep` / `spawnAttempts` | Spawn work per physics step. | 2 / 6 |
| `seed` | Traffic seed. | any |
| `difficultyOverride` | ≥ 0 overrides the run clock. | −1 |
| `oncomingEnabled` | Populate the other carriageway. | on |
| `oncomingOnStreetsOnly` | Only where the road archetype at the spawn point (450–570 m ahead) carries oncoming traffic (design §9.2): the city streets and boulevards of a street district, never the highway. Off = every segment with an opposite carriageway. | on |
| `ragdollIsObstacle` / `debrisLengthM` | The crashed rider on the road is an obstacle for followers (Brake state). | on / 1.8 |
| `courtesyLookBehindM` / `courtesyLookAheadM` | Who counts as "signalling into my lane". | 10 / 60 |
| `laneDropLookaheadM` | Drop cache beyond the spawn window. | 450 |
| `laneDropTaperM` | Must equal `RoadNetwork.taperLengthM`. | 60 |
| `playerLengthM` / `playerIsObstacle` | Bike as an obstacle for followers. | 2.1 / on |

### TrafficVehicle
`rollDegPerLateralG` 0.45, `maxRollDeg` 4, `yawFromLateralGain` 1, `lateralVelocitySmoothing` 12 (1/s), `blinkHz` 1.5, `headlightsOnlyAtNight`, `sprayEnabled`, `sprayMinWetness` 0.05, `sprayMinSpeedMs` 4.

### ProximityTuning (`NearMissDetector.rules`, `LaneSplitDetector.rules`)
| Field | Effect | Typical |
|---|---|---|
| `bikeWidthM` | Bike width for the gap tests. | 0.7 |
| `nearMissMaxGapM` / `nearMissMinClosingMs` | Near-miss thresholds (brief: 0.9 m, 8 m/s). | 0.9 / 8 |
| `nearMissTightGapM` / `nearMissInsaneGapM` / `nearMissFastClosingMs` | Tier thresholds. | 0.5 / 0.25 / 20 |
| `nearMissCooldownS` / `encounterStaleS` | Per-vehicle cooldown and stale drop. | 3 / 1 |
| `laneSplitMaxGapM` / `laneSplitMinTravelM` | Lane-split thresholds (brief: 1.4 m, 4 m). | 1.4 / 4 |
| `laneSplitMinSpeedAdvantageMs` | Design: 30 km/h faster than the slower car. | 8.33 |
| `laneSplitCooldownS` | Per-pair cooldown. | 5 |
| Detector fields | `checkRadiusM`, `bikeHalfLengthM`, `maxHeightDifferenceM`, `contactMemoryS`, `trackerCapacity` / `pairCapacity`. | defaults |

## 3. Tests

* EditMode (dotnet + Unity): `VehicleCatalogTests`, `SpawnPolicyTests`, `IdmModel`/`TrafficBrainTests` (free-road and equilibrium gaps, follow stability over 60 s, signal ≥ 1.2 s before motion, ease curve, abort/commit, forced change, difficulty effects, 3→2 Right and Left drop merges with traffic without overlaps, merger slows then is forced, mistake rates and recovery, startle chance/tap/cooldown, Brake state for a stopped obstacle, motorcycle lane splitting (and never for cars), determinism, 10-minute mixed-traffic stability), `LaneRegistryTests`, `ProximityRulesTests`.
* PlayMode (Unity only, compile-checked here): `TrafficLaneChangePlayTests` (scenario 14), `TrafficLaneDropPlayTests` (scenario 15) and `TrafficOncomingPlayTests` (no oncoming vehicle on a highway while the archetype gate is on, oncoming vehicles on a city street that drive toward the player) with `TrafficTestPlayer` as the bike stand-in.

## 4. Limitations

* The registry supports at most 4 lanes and indexes by brain lane; across a Left lane drop indices of vehicles before and after the midpoint alias for the few steps in which they straddle the switch.
* Oncoming vehicles only cruise and follow; they never change lanes or merge, and they exist only when the road exposes `SampleOpposite` / `OppositeLaneCount` (Environment's `RoadNetwork`). `IRoadNetwork` has no opposite-carriageway API, so the link is by name. With `oncomingOnStreetsOnly` the manager asks `HasOncomingTrafficAt` for the spawn point, so oncoming cars appear on the city streets and boulevards of a street district (design §5.3) and the highway's other carriageway stays empty behind its median barrier; a car spawned near the start of a district may drive out onto the highway's far carriageway before it passes the player. Traffic drives straight through intersections (the main road always has green) and nothing enters from the cross streets. A stand-in road without the method counts as a street.
* A vehicle without a manager (standalone) uses the sample flag with a fixed 120 m lane-drop distance (`TrafficManager.FallbackLaneDropDistanceM`).
* The startle reaction is a brake tap only (design §9.3); there is no swerve. The horn comes from the Audio area's WorldAudio reacting to the near-miss event (its own chance), not from the brain's `Startled` flag. A lane-splitting motorcycle is not registered in the neighbour lane, so a car there does not react to it (the bike fits beside lane-centred cars by design). The debris obstacle is the rider's pelvis only; the bike wreck stays registered as the player.
* Near-miss tiers are computed by `ProximityRules` but money comes from Progression's `Economy` formula; tiers are available for UI/audio through `NearMissInfo.GapM`/`ClosingSpeedMs`.
* `LaneSplitInfo.GapM` is the vehicle-to-vehicle width (both gaps plus the bike width), not a single side gap.
* `laneDropTaperM` must be kept equal to the road's taper length; the manager cannot read it through `IRoadNetwork`.
* Vehicle visuals are primitives with a two-level LOD; no wheel suspension or damage.
