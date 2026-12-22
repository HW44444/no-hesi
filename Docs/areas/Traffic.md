# Traffic area

AI vehicles, spawning, lane-drop merging, driver mistakes, and the near-miss / lane-split proximity
rewards. Owner folders: `Assets/Scripts/Core/Traffic`, `Assets/Scripts/Runtime/Traffic`,
`Assets/Tests/EditMode/Traffic`, `Assets/Tests/PlayMode/Traffic`.

## 1. Design

### Core (`NoHesi.Core.Traffic`, no UnityEngine)

| Class | Role |
|---|---|
| `TrafficRng` | xorshift32 struct (`NextFloat`, `Range`, `RangeInt`, `Chance`, `Gaussian`, `NextSeed`). Every traffic decision is seeded, so the same seed and inputs reproduce the same traffic. |
| `VehicleCatalog` / `VehicleArchetype` | Nine archetypes: Motorcycle, SmartCar, CompactCar, Sedan, SportsCar, SUV, Pickup, BoxTruck, SemiTruck. Each carries size, mass, cruise speed mean/min/max, max accel, comfort and emergency braking, lane-change willingness and duration, preferred lane (`LanePreference`), the minimum lane count for voluntary changes (trucks need 3), follow headway, mistake scale, merge lookahead (180–350 m, trucks longest), wheel radius, spray scale, spawn weight and a palette. `SpawnWeight(id, difficulty, laneCount, isStreet)` scales sports cars/motorcycles ×1→3 and trucks ×1→2 with difficulty and removes semis from 1-lane roads, city streets and boulevards; `Pick`, `PickSpawnLane` (slow archetypes keep right, fast ones left), `Find(string)` by enum or display name. |
| `IdmModel` | Improved Intelligent Driver Model with the constant-acceleration heuristic of the ACC model (formulas in the class comment). `s* = s0 + vT + vΔv / (2√(a·b))`, `s` is bumper-to-bumper, infinite gap = free road. Three consequences to know when tuning: the equilibrium gap is exactly `s0 + vT` (`EquilibriumGap`); a desired speed below the current speed never brakes harder than `ComfortBrakeMs2`; a short gap at matched speed (somebody merged in) is reopened with at most about `ComfortBrakeMs2`, and not at all behind a leader that pulls away at 5 m/s or more, while a real threat still brakes up to the emergency limit. |
| `TrafficBrain` | Pure per-vehicle decision model. `Step(in BrainInputs, dt)` → `BrainOutput` (acceleration, lane, target lane, eased lateral blend 0→1, lateral offset, signal, brake lights, state, mistake). States `Cruise`, `Follow`, `ChangingLane`, `Merging`, `Mistake`, `Brake`. Details below. |
| `LaneRegistry` / `LaneFrame` | Allocation-free registry rebuilt every step (`Clear`, `Add`, `Build`). Lanes are numbered by `LaneFrame` from the median (local index + lanes closed on the left, `InsetLanes`), so vehicles on the two sides of a Left drop or gain agree on them. Every entry has a lateral position, a half width and the lateral position its manoeuvre is heading for. Two kinds of question: `Query` / `GapsAt` = who *occupies* a lane (anyone whose body is in it; used for gap acceptance and spawning), and `Sense` = who is *in my way* (bodies in the corridor I sweep). `Sense` fills `BrainInputs`: the leader in the way now, the one where the manoeuvre leads (`PathLeader`), a merger that claims a place ahead (`Claim`), and the occupancy of the own and adjacent lanes. A bike squeezing past beside a car is therefore not its leader, but nobody changes lane into it. |
| `SpawnPolicy` | Density 6 → 16 veh/km/lane with difficulty, speed σ 6 % → 18 %. The density holds for the road from the player to `SpawnAheadMaxM` (420 m): `TargetAhead` over `AheadWindowM`, plus a separate `TargetBehind`; `CountsAhead` leaves out fast vehicles that will never come into view. `SampleSpawnOffset`: the first fill (run start, teleport) uses the whole window, every later vehicle enters 420–580 m ahead or 140–230 m behind. `TryFitSpeed` decides whether a spawn fits: a 1 s headway plus the distance needed to lose the speed difference at comfortable braking, to the vehicle ahead (it may start at the leader's speed) and for the one behind. Despawn 250 m behind / 600 m ahead. |
| `ProximityRules` + trackers | `IsNearMiss(gap, closing)`: lateral gap < 0.9 m at closing > 8 m/s; `NearMissTier` 0–4 (tight < 0.5 m, insane < 0.25 m, +1 above 20 m/s closing). `SideGap` takes the smaller of the gaps at the tyres and at bar height. `IsLaneSplit`: both gaps < 1.4 m for ≥ 4 m of travel with ≥ 30 km/h speed advantage, between two vehicles that overlap lengthwise by ≥ 1 m (`LongitudinalOverlap`). `NearMissTracker` keeps one encounter per vehicle while alongside and credits its best-paying instant (gap and closing speed of the same step) once the vehicle has passed; contact at any time, the last step included, voids it; per-vehicle cooldown 3 s. `LaneSplitTracker` accumulates travel between a pair and credits once per pair with a 5 s cooldown. |
| `VehicleAttitude` | Body roll of cars and trucks (out of the turn) and lean of motorcycles (into it, by the balancing angle). |

### What a driver does (`TrafficBrain`)

* **Lane change.** Signals for `SignalTimeS` (1.2 s) before any lateral motion, then blends over the archetype's `LaneChangeDurationS` (~2.5 s) with a smoothstep ease. It is cancelled while signalling, and eased back while the raw progress is below `AbortBlendMax`, if the target gap collapses. Sideways speed is limited to `MaxLateralSlope` × speed: slow vehicles change lane slowly, standing ones not at all. Behind a stopped obstacle no change starts without `PullOutRoomM` of room to steer out.
* **Overtaking.** Evaluated every `OvertakeEvalIntervalS` when the leader is slower than desired by `OvertakeSpeedDeficitMs` and within `OvertakeHeadwayFactor` headways, with probability willingness × (1 + `WillingnessGainAtMax` × difficulty); left first, then right, never into a lane that ends ahead, never on roads narrower than the archetype's minimum.
* **Lane drops.** Inside its merge lookahead a vehicle in the ending lane enters `Merging`: it signals and claims a place (`ClaimsTargetLane`). Zip rule: of two vehicles beside each other the one further back yields, whether it is the merger (it drops in behind the vehicle ahead of it in the target lane) or the through vehicle (it opens a gap for the claim); both brake no harder than comfortable. Accepted gaps shrink with urgency (`MergeMinGapFactor` right at the taper); over the second half of the way an unlucky merger slows to `MergeSlowdownFactor` × cruise (hazards below `HazardSpeedMs`). Within `MergeForceDistanceM` it moves over regardless of the gap, the player included, unless another *vehicle* is right beside it, or is closing from behind too fast to brake comfortably: then it brakes and goes in behind. A merger that finds no gap brakes in time to stop `MergeStopMarginM` past the start of the taper, and a vehicle that still ends up outside its new lane drops back before it eases over (`LaneEndYieldOffsetM`). Neighbours that see a signal into their lane just ahead ease off by `CourtesyFactor`.
* **Changing lane counts.** `ShiftLanes(delta, laneCount)` renumbers the lanes. The vehicle keeps its position; if its lane no longer exists it eases over to the nearest one, as in a lane change.
* **Mistakes.** A Poisson process at `lerp(MistakeRateAtMin, MistakeRateAtMax, difficulty²)` × archetype scale per minute, never two at once (`MistakeCooldownS`): BrakeCheck, Drift (the body reaches `DriftIntrusionM` over the line for `DriftHoldS`; only toward a lane that is clear beside it), SuddenSlow, LateSignal, Unsignalled.
* **Brake.** Braking for a stopped obstacle ahead such as crash debris; hazard lights once it has nearly stopped behind it. Also a startle tap (design §9.3): the NearMissDetector calls `Startle()` when the player passes within 0.5 m at over 40 km/h relative, the brain rolls `StartleChance` (30 %) once per pass and taps the brake for `StartleBrakeS` (0.2 s) at `StartleDecelMs2` (3 m/s²).
* **Lane splitting (design §9.1).** A Motorcycle that is held up and cannot overtake moves onto the lane line (`LaneSplitChance` per evaluation, `LaneSplitRampS`) if the line is free beside it, and filters between the two rows at up to `LaneSplitSpeedAdvantageMs` more than the slowest vehicle next to it. A body too wide to pass (a truck) stops it. It moves back when its lane is free ahead or after `LaneSplitHoldS`, once there is room beside it.

### Runtime (`NoHesi.Traffic`)

* **`TrafficManager`** (`DefaultExecutionOrder -50`, registers `GameServices.Register<TrafficManager>` in `Awake`). Pools per archetype (`prewarmVehicles` built up front, hard cap `maxVehicles`). Every `FixedUpdate`: samples the player's road position, reads difficulty from `GameServices.Run` (0 when absent, `difficultyOverride` for tests), despawns outside the window, caches upcoming lane drops, rebuilds the same-direction and oncoming registries, spawns toward the density targets and steps every brain with what `LaneRegistry.Sense` finds. The player is an obstacle with id −1 at the bike's real lateral position and, across the centre line, a head-on one for the oncoming drivers; after `RunEvents.Crashed` the released rider ragdoll (`CrashSystem.Ragdoll`) is a stopped obstacle with id −2 at its pelvis. The first step of a run, and the first after a teleport of more than `teleportDistanceM`, fills the road in one go; after that vehicles only enter out of view. The spawn point is drawn first, then an archetype that fits its lane count and street kind; never into a lane that ends within the archetype's lookahead, never inside the player exclusion zone. Oncoming lanes are populated only where `RoadNetwork.HasOncomingTrafficAt` holds at the spawn point (design §9.2). Public: `Active`, `ActiveCount`, `FindNearest(position, maxDist)`, `SpawnSpecific(archetype, distanceAlong, lane, speed, oncoming)`, `Release`, `DespawnAll`, `SetAnchorDistance`, `Difficulty`, `PlayerDistance`, `Policy`, `Registry`.
* **`TrafficVehicle`** — kinematic interpolated `Rigidbody` + `BoxCollider`, layer Traffic, tag Traffic, `ContinuousSpeculative`. Moves along the road by `DistanceAlong` + lane: position = lerp(lane centre, target lane centre, blend) + offset; the nose follows the slope of the driven path (and stays there when it stops half way through a lane change); roll or lean from the lateral acceleration of the curve and the manoeuvre. All of it is taken from world positions, which are continuous where the lane count changes. There the brain's lane index is shifted by the change in closed lanes next to the median, for drops and gains and both carriageways. Without a manager it steps itself on a free road (`StepStandalone`). `Update` drives blinking signals (1.5 Hz), brake lights, headlights (night/rain), spinning wheels and, near the player, tyre spray when wet. Collision reports with the bike stamp `LastPlayerContactTime` when there was an impulse or the surfaces really met (`contactSeparationM`).
* **`VehicleBuilder` / `VehicleVisuals`** — primitive bodies (bike, car, truck layouts) from `PrimitiveFactory`, emissive head/tail/signal lamps, `SprayAnchor` (a non-turning transform behind the rear axle that carries the spray emitter), `AddCollider`, and a `LODGroup`: full detail to `lodDistanceM` (150 m for every size at a 60° field of view and LOD bias 1), then one box. The lamps belong to both levels, so lights and signals stay visible to `cullDistanceM`.
* **`NearMissDetector`** / **`LaneSplitDetector`** — resolve the manager through `GameServices` (then `FindObjectOfType`), test the bike, lean included (`SideGapTo`, `bikeBarHeightM`), against nearby vehicles in the vehicle's / road's frame each `FixedUpdate`, feed the Core trackers (the metres of a lane split are measured along the road, so they are the same in a wheelie), pay through `TrafficRewards` (`Economy.Default` + a shared `ComboTracker`) and raise `RunEvents.NearMiss` / `RunEvents.LaneSplit`. Counters and the shared combo reset on `RunEvents.RunStarted` from the detectors' own per-scene subscriptions (`TrafficRewards.ResetCombo`); the NearMissDetector also startles buzzed drivers (`startleDrivers`, `startleGapM` 0.5, `startleRelativeSpeedMs` 40 km/h).
* **`Carriageway`** — traffic's questions about the cross-section, asked of any `IRoadNetwork` (`SampleOpposite`, `ClosedLanesAt`, `MedianWidthM`, `LaneTaperLengthM`, `SegmentKindAt`): either carriageway by direction, street or highway, taper length with a fallback. The interface's defaults describe a stand-in road: one carriageway, no streets, and lanes that only change on the right.
* **Police cars.** The Police area reports each of its cars in every physics step (`TrafficManager.ReportPoliceCar`); a report is a vehicle in the `LaneRegistry` for one step, so civilians follow it, brake for it and never change lane into it. With the siren on (`LaneEntry.Siren`) a driver within `sirenRangeM` ahead of it in the same lane reacts after `sirenReactionS` (up to twice that, per driver), signals and moves to the right lane, or else the left, once the normal gap rules allow it; the lane must not end nor have a siren coming too. Without a gap it keeps its lane and pace. Nobody overtakes into a lane with a siren coming.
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
| `mergeForceDistanceM` | Forced merge distance before the taper start (waits only for a vehicle right beside). | 10–25 |
| `mergeStopMarginM` | How far past the taper start a merger without a gap plans to stop. | 0–15 |
| `mergeStopUrgency` | How late it brakes for that stop (0 = comfortable braking, 1 = emergency only). Too low disturbs the zip merge. | 0.3–0.7 |
| `laneEndYieldOffsetM` | Outside its new lane by more than this, a vehicle waits for the one beside it. | 0.2–1 |
| `brain.sirenReactionS`, `TrafficManager.sirenRangeM` | How soon, and from how far, drivers clear the lane for a police car. 0 s = they ignore sirens. | 0.4–1.5 / 40–100 |
| `laneDropPassedM` | Drops further behind are ignored. | 30–60 |
| `hazardSpeedMs` | Hazards below this speed while waiting to merge or behind a stopped obstacle. | 2–5 |
| `courtesyFactor` | Speed factor when letting a signalling neighbour in. | 0.85–0.95 |
| `mistakeRateAtMin` / `mistakeRateAtMax` | Mistakes per vehicle per minute at difficulty 0 / 1. | 0.02–0.1 / 0.3–0.8 |
| `mistakeCooldownS` | Minimum spacing between a vehicle's mistakes. | 3–8 |
| `brakeCheckS` / `brakeCheckDecelMs2` | Brake-check duration and deceleration. | 0.7–1.5 / 2.5–4 |
| `driftRampS` / `driftHoldS` / `driftIntrusionM` / `driftClearGapM` | Drift envelope, how far the body reaches over the line, and the clearance required on that side. | 1.2–2.5 / 1.5–3 / 0.2–0.6 / 6–12 |
| `suddenSlowS` / `suddenSlowFactor` | Sudden slow-down. | 2–4 / 0.6–0.8 |
| `lateSignalTimeS` / `recklessGapFactor` | Late-signal time and gap factor of reckless changes. | 0.2–0.5 / 0.4–0.7 |
| `brakeLightThresholdMs2` | Brake lights below this acceleration. | −0.4 to −1 |
| `startleChance` / `startleBrakeS` / `startleDecelMs2` / `startleCooldownS` | Startle reaction to a close pass (design: 30 %, 0.2 s, 3 m/s²); one roll per pass. | 0.3 / 0.2 / 3 / 3 |
| `obstacleSpeedMs` | Leaders slower than this are stopped obstacles (Brake state). | 1–3 |
| `laneSplitChance` / `laneSplitHoldS` / `laneSplitRampS` / `laneSplitLaneFraction` | Motorcycle lane splitting: chance per evaluation when held up, hold time, ramp, offset (0.5 = on the line). | 0.3–0.7 / 5–12 / 1–2 / 0.5 |
| `laneSplitSpeedAdvantageMs` / `laneSplitLookaheadM` | Filtering speed over the slowest vehicle beside the line, and how far ahead counts. | 3–8 / 30–60 |
| `maxLateralSlope` | Metres sideways per metre driven, at most. | 0.2–0.4 |
| `minLaneChangeSpeedMs` / `pullOutRoomM` | Below this speed, or behind a stopped obstacle, a change needs this much room ahead. | 2–5 / 10–15 |

### SpawnTuning (`TrafficManager.spawn`)
| Field | Effect | Typical |
|---|---|---|
| `densityAtMin` / `densityAtMax` | veh/km/lane at difficulty 0 / 1 (design §11). | 6 / 16 |
| `speedVariationAtMin` / `AtMax` | Cruise σ as a fraction of the mean. | 0.06 / 0.18 |
| `spawnAheadMinM` | Nearest spawn ahead during the first fill. | 90 |
| `spawnAheadMaxM` / `spawnEdgeMarginM` | Nothing appears closer ahead after the first fill; replacements enter from here to the margin before `despawnAheadM`. Keep it beyond what the rider can make out. | 420 / 20 |
| `spawnBehindMinM` / `MaxM` / `spawnBehindShare` | Spawn window behind (faster vehicles only) and its share while both sides are short. | 140 / 230 / 0.2 |
| `despawnBehindM` / `despawnAheadM` | Pool outside this window (design §9.7: 250 behind). | 250 / 600 |
| `minSpawnHeadwayS` / `minSpawnGapM` | Spawn gap rule (max of both; braking distance for a speed difference comes on top of the headway). | 1 / 10 |
| `spawnSpeedMarginMs` / `minSpawnSpeedFraction` | Start speed behind a slow leader, and how slow is still worth spawning. | 2 / 0.6 |
| `playerExclusionM` | No spawns this close to the bike. | 40–60 |
| `oncomingShare` / `oncomingSpawnAheadM` / `oncomingDespawnBehindM` | Oncoming population. | 0.15 / 450 / 80 |
| `speedClampSigma` | Clamp of the Gaussian speed draw. | 2 |

### TrafficManager
| Field | Effect | Typical |
|---|---|---|
| `prewarmVehicles` / `maxVehicles` | Pool size and hard cap (design §9.7: 120). | 60 / 120 |
| `spawnAutomatically` | Off for scripted scenes/tests. | on |
| `maxSpawnsPerStep` / `spawnAttempts` | Spawn work per physics step after the first fill. | 2 / 6 |
| `semiStreetLookaheadM` | No semis this close before a street district. | 600 |
| `teleportDistanceM` | Jump of the player that triggers a new first fill. | 50 |
| `lodDistanceM` / `cullDistanceM` | Box LOD and culling distances. | 150 / 900 |
| `seed` | Traffic seed. | any |
| `difficultyOverride` | ≥ 0 overrides the run clock. | −1 |
| `oncomingEnabled` | Populate the other carriageway. | on |
| `oncomingOnStreetsOnly` | Only where the road archetype at the spawn point (450–570 m ahead) carries oncoming traffic (design §9.2): the city streets and boulevards of a street district, never the highway. Off = every segment with an opposite carriageway. | on |
| `ragdollIsObstacle` / `debrisLengthM` / `debrisWidthM` | The crashed rider on the road is an obstacle for followers (Brake state). | on / 1.8 / 1 |
| `courtesyLookBehindM` / `courtesyLookAheadM` | Who counts as "signalling into my lane". | 10 / 60 |
| `laneDropLookaheadM` | Drop cache beyond the spawn window. | 450 |
| `laneDropTaperM` | Taper length for a road that does not state its own (`RoadNetwork.taperLengthM` is read directly). | 60 |
| `playerLengthM` / `playerWidthM` / `playerBrakeMs2` / `playerIsObstacle` | Bike as an obstacle for the drivers around it. | 2.1 / 0.8 / 8 / on |
| `followClearanceM` / `sideClearanceM` | Side room below which somebody ahead is followed, and below which somebody alongside is braked for. | 0.45 / 0.2 |

### TrafficVehicle
`rollDegPerMs2` 0.45, `maxRollDeg` 4, `maxBikeLeanDeg` 45, `yawFromLateralGain` 1, `lateralVelocitySmoothing` 12 (1/s), `rollSmoothing` 6 (1/s), `blinkHz` 1.5, `headlightsOnlyAtNight`, `sprayEnabled`, `sprayMinWetness` 0.05, `sprayMinSpeedMs` 4, `sprayRangeM` 150, `contactSeparationM` 0.01.

### ProximityTuning (`NearMissDetector.rules`, `LaneSplitDetector.rules`)
| Field | Effect | Typical |
|---|---|---|
| `bikeWidthM` | Bike width for the gap tests. | 0.7 |
| `nearMissMaxGapM` / `nearMissMinClosingMs` | Near-miss thresholds (brief: 0.9 m, 8 m/s). | 0.9 / 8 |
| `nearMissTightGapM` / `nearMissInsaneGapM` / `nearMissFastClosingMs` | Tier thresholds. | 0.5 / 0.25 / 20 |
| `nearMissCooldownS` / `encounterStaleS` | Per-vehicle cooldown and stale drop. | 3 / 1 |
| `laneSplitMaxGapM` / `laneSplitMinTravelM` | Lane-split thresholds (brief: 1.4 m, 4 m). | 1.4 / 4 |
| `laneSplitMinSpeedAdvantageMs` | Design: 30 km/h faster than the slower car. | 8.33 |
| `laneSplitMinOverlapM` | Lengthwise overlap of the two vehicles (design §9.5). | 1 |
| `laneSplitCooldownS` | Per-pair cooldown. | 5 |
| Detector fields | `checkRadiusM`, `bikeHalfLengthM`, `bikeBarHeightM` 1.1, `maxHeightDifferenceM`, `contactMemoryS`, `trackerCapacity` / `pairCapacity`. | defaults |

## 3. Tests

* EditMode (dotnet + Unity): `VehicleCatalogTests`, `SpawnPolicyTests` (spawn windows and gap rule for every pair of archetypes, and the density ahead of a player at 30–75 m/s with nothing appearing in view), `TrafficBrainTests` (IDM properties, following, lane changes, merges at Left and Right drops, a leader braking across a drop, no sideways jump at any lane-count change, mistakes, startle, Brake and hazards, a crash scene with mixed traffic, a close bike pass, motorcycle filtering, determinism, 10-minute mixed-traffic stability), `LaneRegistryTests`, `SirenYieldTests` (one signalled change out of the lane, left when the right is taken, none when boxed in, nobody pulls out in front of a siren, five minutes of a police car working through dense traffic without a collision), `ProximityRulesTests`. `TrafficSimHarness` runs them over the same `LaneFrame` / `LaneRegistry.Sense` as the runtime.
* PlayMode (Unity only, compile-checked here): `TrafficLaneChangePlayTests` (scenario 14), `TrafficLaneDropPlayTests` (scenario 15; and position and yaw across every kind of lane drop and gain in both directions of travel), `TrafficSpawnerPlayTests` (first fill, no pop-in, no overlap), `TrafficProximityPlayTests` (one near miss per pass, none with contact, lane split only between overlapping vehicles) and `TrafficOncomingPlayTests` (no oncoming vehicle on a highway while the archetype gate is on, oncoming vehicles on a city street that drive toward the player) with `TrafficTestPlayer` as the bike stand-in.

## 4. Limitations

* **Rare overlap at a forced merge.** A random stress test of dense traffic (3,698 scenes, about 92 hours) still had one pair of bodies touching: a motorcycle squeezing in beside a slow box truck at the taper. `TrafficOverlapTests` pins the scenes that used to fail; re-run a larger random sweep after changing merge or lane-split rules.
* Oncoming vehicles follow, overtake and brake like the others but do not look ahead for lane drops: one whose lane ends eases over without looking for a gap. This only happens on the highway's far carriageway. They exist only on a road with `HasOppositeCarriageway` (Environment's `RoadNetwork`). With `oncomingOnStreetsOnly` the manager asks for the archetype (`SegmentKindAt`) of the spawn point, so oncoming cars appear on the city streets and boulevards of a street district (design §5.3) and the highway's other carriageway stays empty behind its median barrier; a car spawned near the start of a district may drive out onto the highway's far carriageway before it passes the player. Traffic drives straight through intersections (the main road always has green) and nothing enters from the cross streets.
* A vehicle without a manager (standalone) uses the sample flag with a fixed 120 m lane-drop distance (`TrafficManager.FallbackLaneDropDistanceM`).
* The startle reaction is a brake tap only (design §9.3); there is no swerve. The horn comes from the Audio area's WorldAudio reacting to the near-miss event (its own chance), not from the brain's `Startled` flag. The debris obstacle is the rider's pelvis only; the bike wreck stays registered as the player.
* Near-miss tiers are computed by `ProximityRules` but money comes from Progression's `Economy` formula; tiers are available for UI/audio through `NearMissInfo.GapM`/`ClosingSpeedMs`.
* `LaneSplitInfo.GapM` is the vehicle-to-vehicle width (both gaps plus the bike width), not a single side gap.
* A vehicle more than halfway through a lane change goes through with it even if the player rides into the gap.
* The LOD distance scales with the quality preset's LOD bias and the camera's field of view, as every LODGroup does.
* Vehicle visuals are primitives with a two-level LOD; no wheel suspension or damage.
