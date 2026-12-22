using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Traffic;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>One police car on the player's carriageway as its own system sees it (<see cref="TrafficManager.ReportPoliceCar"/>).</summary>
    public struct PoliceCarReport
    {
        public float DistanceAlong, SpeedMs;
        /// <summary>Fractional lane index where the car is, the lane it is heading for, and the lanes closed next to the median there.</summary>
        public float Lane;
        public int TargetLane, InsetLanes;
        public float LengthM, WidthM, BrakeMs2;
        public bool Siren;
    }

    /// <summary>
    /// Owns the traffic population: an object pool per archetype (pre-warmed), a spawn window around the
    /// player's distance along the road, a lane-sorted registry rebuilt every physics step (allocation
    /// free) that feeds each brain its neighbour gaps, difficulty from the run clock, despawning far
    /// behind/ahead, a share of oncoming traffic on the opposite carriageway of streets and boulevards, and a public surface for
    /// the police and detector systems. Registers itself with GameServices as TrafficManager.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class TrafficManager : MonoBehaviour
    {
        /// <summary>Lane-drop distance assumed when only the road sample's 150 m lookahead flag is available.</summary>
        public const float FallbackLaneDropDistanceM = 120f;
        const string EvLaneDrop = "LaneDrop";
        const int MaxDrops = 16;
        /// <summary>Registry ids of the reported police cars: vehicles like any other to the drivers, never the id of a civilian.</summary>
        const int PoliceIdBase = 1 << 20;

        [Header("Population")]
        [Tooltip("Vehicles built at start-up and kept in the pools.")] public int prewarmVehicles = 60;
        [Tooltip("Hard cap on vehicles ever built (design §9.7: 120).")] public int maxVehicles = 120;
        [Tooltip("Spawn automatically around the player to reach the density target. Off for scripted tests.")] public bool spawnAutomatically = true;
        [Tooltip("Spawns attempted per physics step at most (the first fill of a run is done in one step).")] public int maxSpawnsPerStep = 2;
        [Tooltip("Spawn placement attempts per vehicle before giving up this step.")] public int spawnAttempts = 6;
        [Tooltip("Seed of every traffic decision (lane, speed, colour, brains). Same seed and inputs = same traffic.")] public int seed = 1234;
        [Tooltip("Overrides the run clock's difficulty when ≥ 0 (tests, debug). −1 = use GameServices.Run (0 when absent).")] public float difficultyOverride = -1f;
        [Tooltip("Also populate the oncoming carriageway (visual pressure only).")] public bool oncomingEnabled = true;
        [Tooltip("Spawn oncoming traffic only where the road archetype carries it (design §9.2: city streets and boulevards; highways are median-separated). The spawn point ahead is tested, so the cars are already coming when the player reaches the street. Off = every segment, as long as the road exposes an oncoming carriageway.")] public bool oncomingOnStreetsOnly = true;

        [Tooltip("No semi spawns when the road becomes a city street or boulevard within this distance (m): design §9.1 keeps them out of town.")] public float semiStreetLookaheadM = 600f;
        [Tooltip("The player moving further than this along the road in one step counts as a teleport: the road around is filled afresh (m).")] public float teleportDistanceM = 50f;

        [Header("Visuals")]
        [Tooltip("Vehicles further away than this show the box LOD (design §15: 150 m at a 60° field of view; lamps stay visible).")] public float lodDistanceM = VehicleBuilder.DefaultLodDistanceM;
        [Tooltip("Vehicles further away than this are not drawn (m).")] public float cullDistanceM = VehicleBuilder.DefaultCullDistanceM;

        [Header("Policy (design §9.7 / §11)")]
        public SpawnTuning spawn = new SpawnTuning();

        [Header("Driver brains")]
        public BrainTuning brain = new BrainTuning();

        [Header("Neighbours")]
        [Tooltip("A neighbour signalling into my lane counts when it is at most this far behind me (m).")] public float courtesyLookBehindM = 10f;
        [Tooltip("…and at most this far ahead of me (m).")] public float courtesyLookAheadM = 60f;
        [Tooltip("Lane drops are cached this far beyond the spawn window so trucks can merge early (m).")] public float laneDropLookaheadM = 450f;
        [Tooltip("Length of a lane-drop taper; used for a road that does not state its own (m). The integer lane count switches at its midpoint.")] public float laneDropTaperM = 60f;
        [Tooltip("Length of the player's bike as seen by followers (m).")] public float playerLengthM = 2.1f;
        [Tooltip("Width of the player's bike as seen by the drivers around it (m).")] public float playerWidthM = 0.8f;
        [Tooltip("Braking the player is trusted with when a vehicle spawns ahead (m/s²).")] public float playerBrakeMs2 = 8f;
        [Tooltip("A driver follows whoever is ahead of the bumper unless there is this much room beside them (m).")] public float followClearanceM = 0.45f;
        [Tooltip("Room beside somebody already alongside that drivers accept without braking (m); also what a lane-splitting motorcycle needs.")] public float sideClearanceM = 0.2f;
        [Tooltip("Register the player's bike as an obstacle so traffic behind it keeps a headway.")] public bool playerIsObstacle = true;

        [Header("Police")]
        [Tooltip("Police cars with the siren on are heard by drivers up to this far ahead of them (m); how those react is brain.sirenReactionS.")] public float sirenRangeM = 70f;

        [Header("Crash debris")]
        [Tooltip("After a crash, register the released rider ragdoll (Crash area's RiderRagdoll) as a stopped obstacle so the traffic behind brakes for it (design §9.3 Brake state).")] public bool ragdollIsObstacle = true;
        [Tooltip("Length of the fallen rider along the road as seen by followers (m).")] public float debrisLengthM = 1.8f;
        [Tooltip("Width of the fallen rider across the road (m).")] public float debrisWidthM = 1f;

        readonly List<TrafficVehicle>[] pools = new List<TrafficVehicle>[VehicleCatalog.Count];
        readonly List<TrafficVehicle> active = new List<TrafficVehicle>(128);
        readonly List<RoadEvent> events = new List<RoadEvent>(32);
        readonly float[] dropStarts = new float[MaxDrops];
        readonly bool[] dropOnLeft = new bool[MaxDrops];
        readonly List<PoliceCarReport> policeCars = new List<PoliceCarReport>(8);
        int dropCount;
        float halfTaper;
        LaneRegistry registry;
        LaneRegistry oncomingRegistry;
        SpawnPolicy policy;
        TrafficBrainSettings brainSettings;
        TrafficRng rng;
        Transform poolRoot;
        int built;
        int nextId;
        bool initialised;

        float playerDistance;
        RoadSample playerSample;
        float playerSpeed, playerAccel;
        bool hasPlayer;
        bool playerCrashed;
        bool firstFill = true;
        LaneFrame frame = new LaneFrame(0, 3.6f);

        /// <summary>All active vehicles (both directions). Rows are reused; never cache across frames.</summary>
        public IReadOnlyList<TrafficVehicle> Active => active;
        public int ActiveCount => active.Count;
        public int BuiltCount => built;
        public float PlayerDistance => playerDistance;
        public bool HasPlayer => hasPlayer;
        public float Difficulty { get; private set; }
        public SpawnPolicy Policy { get { Initialise(); return policy; } }
        public TrafficBrainSettings BrainSettings { get { Initialise(); return brainSettings; } }
        public LaneRegistry Registry { get { Initialise(); return registry; } }

        void Awake()
        {
            GameServices.Register<TrafficManager>(this);
            Initialise();
        }

        void OnEnable()
        {
            RunEvents.Crashed += OnCrashed;
            RunEvents.RunStarted += OnRunStarted;
        }

        void OnDisable()
        {
            RunEvents.Crashed -= OnCrashed;
            RunEvents.RunStarted -= OnRunStarted;
        }

        void OnDestroy()
        {
            if (ReferenceEquals(GameServices.Get<TrafficManager>(), this)) GameServices.Unregister<TrafficManager>();
        }

        void OnCrashed(CrashInfo c) { playerCrashed = true; }
        void OnRunStarted() { playerCrashed = false; firstFill = true; }

        void Initialise()
        {
            if (initialised) return;
            initialised = true;
            policy = new SpawnPolicy(spawn.ToSettings());
            brainSettings = brain.ToSettings();
            rng = new TrafficRng(seed);
            registry = new LaneRegistry(Mathf.Max(32, maxVehicles + 8)) { FollowClearanceM = followClearanceM, SideClearanceM = sideClearanceM };
            oncomingRegistry = new LaneRegistry(Mathf.Max(32, maxVehicles / 2 + 8)) { FollowClearanceM = followClearanceM, SideClearanceM = sideClearanceM };
            poolRoot = new GameObject("TrafficPool").transform;
            poolRoot.SetParent(transform, false);
            for (int i = 0; i < pools.Length; i++) pools[i] = new List<TrafficVehicle>(32);
            Prewarm();
        }

        void Prewarm()
        {
            int total = Mathf.Clamp(prewarmVehicles, 0, maxVehicles);
            float weightSum = VehicleCatalog.TotalSpawnWeight(0.5f, 3);
            int made = 0;
            for (int i = 0; i < VehicleCatalog.Count && made < total; i++)
            {
                int n = Mathf.Max(2, Mathf.RoundToInt(total * VehicleCatalog.SpawnWeight((VehicleArchetypeId)i, 0.5f, 3) / weightSum));
                for (int k = 0; k < n && made < total; k++, made++) pools[i].Add(Build(VehicleCatalog.Get(i)));
            }
        }

        TrafficVehicle Build(VehicleArchetype a)
        {
            var v = TrafficVehicle.Create(a, poolRoot, nextId++, brainSettings, rng.RangeInt(0, 64), lodDistanceM, cullDistanceM);
            v.Manager = this;
            built++;
            return v;
        }

        TrafficVehicle Acquire(VehicleArchetype a)
        {
            var pool = pools[(int)a.Id];
            if (pool.Count > 0)
            {
                var v = pool[pool.Count - 1];
                pool.RemoveAt(pool.Count - 1);
                return v;
            }
            if (built >= maxVehicles) return null;
            return Build(a);
        }

        /// <summary>Returns a vehicle to its pool.</summary>
        public void Release(TrafficVehicle v)
        {
            if (v == null) return;
            int i = active.IndexOf(v);
            if (i >= 0) active.RemoveAt(i);
            v.Despawn();
            pools[(int)v.Archetype.Id].Add(v);
        }

        public void DespawnAll()
        {
            for (int i = active.Count - 1; i >= 0; i--) Release(active[i]);
        }

        /// <summary>
        /// Tells the drivers where a police car is. The police system calls it for each of its cars in every physics step
        /// (it runs after this one); a report counts for the next step only, so a car that is gone is forgotten by itself.
        /// </summary>
        public void ReportPoliceCar(in PoliceCarReport car) { policeCars.Add(car); }

        /// <summary>Anchor for the spawn window when no player is registered (tests).</summary>
        public void SetAnchorDistance(float distanceAlong) { playerDistance = distanceAlong; }

        // ---------------------------------------------------------------- public spawning

        /// <summary>Spawns a given archetype at a distance/lane/speed (police pursuit, tests). Returns null when the pool is exhausted.</summary>
        public TrafficVehicle SpawnSpecific(VehicleArchetypeId archetypeId, float distanceAlong, int lane, float speedMs, bool oncoming = false)
        {
            Initialise();
            var a = VehicleCatalog.Get(archetypeId);
            var v = Acquire(a);
            if (v == null) return null;
            int laneCount = LaneCountAt(distanceAlong, oncoming);
            v.Spawn(distanceAlong, Mathf.Clamp(lane, 0, laneCount - 1), speedMs, Mathf.Max(speedMs, 1f), laneCount, oncoming, rng.NextSeed());
            active.Add(v);
            return v;
        }

        /// <summary>String overload: archetype enum name or display name (case-insensitive). Unknown names fall back to Sedan.</summary>
        public TrafficVehicle SpawnSpecific(string archetypeId, float distanceAlong, int lane, float speedMs, bool oncoming = false)
        {
            var a = VehicleCatalog.Find(archetypeId) ?? VehicleCatalog.Get(VehicleArchetypeId.Sedan);
            return SpawnSpecific(a.Id, distanceAlong, lane, speedMs, oncoming);
        }

        /// <summary>Nearest active vehicle to a world position within maxDist, or null.</summary>
        public TrafficVehicle FindNearest(Vector3 position, float maxDist)
        {
            TrafficVehicle best = null;
            float bestSq = maxDist * maxDist;
            for (int i = 0; i < active.Count; i++)
            {
                var v = active[i];
                float sq = (v.Body.position - position).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = v; }
            }
            return best;
        }

        int LaneCountAt(float distance, bool oncoming)
        {
            var road = GameServices.Road;
            var s = road != null ? Carriageway.Sample(road, distance, oncoming) : default;
            return s.Valid ? s.LaneCount : (hasPlayer ? playerSample.LaneCount : 3);
        }

        // ---------------------------------------------------------------- step

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            var road = GameServices.Road;
            TrackPlayer(road, dt);
            Difficulty = difficultyOverride >= 0f ? Mathf.Clamp01(difficultyOverride) : (GameServices.TryGet<IRunClock>(out var run) ? Mathf.Clamp01(run.Difficulty01) : 0f);

            Despawn();
            CacheLaneDrops(road);
            BuildRegistries(road);
            if (spawnAutomatically && road != null && hasPlayer) SpawnToTarget(road);
            StepVehicles(road, dt);
        }

        void TrackPlayer(IRoadNetwork road, float dt)
        {
            bool had = hasPlayer;
            hasPlayer = false;
            if (road != null && GameServices.TryGet<IPlayerMotorcycle>(out var player) && player.Transform != null)
            {
                var s = road.Sample(player.Transform.position);
                if (s.Valid)
                {
                    float speed = Vector3.Dot(player.Velocity, s.Forward);
                    bool jumped = had && Mathf.Abs(s.DistanceAlong - playerDistance) > teleportDistanceM;
                    if (jumped) firstFill = true;
                    playerAccel = had && !jumped ? Mathf.Lerp(playerAccel, Mathf.Clamp((speed - playerSpeed) / dt, -12f, 12f), 0.2f) : 0f;
                    playerSpeed = speed;
                    playerDistance = s.DistanceAlong;
                    playerSample = s;
                    hasPlayer = true;
                }
            }
            frame = new LaneFrame(road != null ? Carriageway.InsetLanes(road, playerDistance) : 0, hasPlayer ? playerSample.LaneWidth : 3.6f);
        }

        void Despawn()
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var v = active[i];
                float offset = v.DistanceAlong - playerDistance;
                bool gone = v.IsOncoming ? policy.ShouldDespawnOncoming(offset) : policy.ShouldDespawn(offset);
                if (gone) Release(v);
            }
        }

        void CacheLaneDrops(IRoadNetwork road)
        {
            dropCount = 0;
            if (road == null) return;
            halfTaper = Carriageway.TaperLength(road, laneDropTaperM) * 0.5f;
            float from = playerDistance - spawn.despawnBehindM;
            float lookahead = spawn.despawnBehindM + spawn.despawnAheadM + laneDropLookaheadM;
            road.GetUpcomingEvents(from, lookahead, events);
            for (int i = 0; i < events.Count && dropCount < MaxDrops; i++)
            {
                var e = events[i];
                if (!string.Equals(e.Kind, EvLaneDrop)) continue;
                float start = from + e.DistanceAheadM;
                dropStarts[dropCount] = start;
                dropOnLeft[dropCount] = road.SampleAt(start + 1f).LaneDropsOnLeft;   // the sample flag describes the first unfinished taper ahead
                dropCount++;
            }
        }

        void BuildRegistries(IRoadNetwork road)
        {
            registry.Clear(LaneRegistry.MaxLanes, frame.LaneWidth);
            oncomingRegistry.Clear(LaneRegistry.MaxLanes, frame.LaneWidth);
            for (int i = 0; i < active.Count; i++) Register(active[i]);
            if (playerIsObstacle && hasPlayer) RegisterBody(road, -1, in playerSample, playerSpeed, playerAccel, playerLengthM, playerWidthM, playerBrakeMs2);
            if (ragdollIsObstacle && playerCrashed) RegisterDebris(road);
            RegisterPolice();
            registry.Build();
            oncomingRegistry.Build();
        }

        void Register(TrafficVehicle v)
        {
            var brain = v.Brain;
            var o = v.LastOutput;
            int inset = v.InsetLanesHere;
            var e = new LaneEntry
            {
                Id = v.Id, Lane = frame.Lane(brain.Lane, inset), TargetLane = frame.Lane(brain.TargetLane, inset), MovingLaterally = brain.IsMovingLaterally,
                Signalling = brain.IsSignalling, ClaimsTargetLane = o.ClaimsTargetLane, Squeezes = o.LaneSplitting, CanSplitLanes = v.Archetype.LaneSplits,
                Distance = v.IsOncoming ? -v.DistanceAlong : v.DistanceAlong, Speed = v.SpeedMs, Accel = o.Acceleration, Length = v.Archetype.LengthM,
                HalfWidth = v.Archetype.HalfWidth, Lateral = frame.Lateral(brain.LateralLanes, inset), HeadingLateral = frame.Lateral(brain.HeadingLanes, inset),
                BrakeMs2 = v.Archetype.ComfortBrakeMs2
            };
            v.RegistryIndex = (v.IsOncoming ? oncomingRegistry : registry).Add(in e);
        }

        /// <summary>
        /// Registers the bike or a fallen rider where its body is, on whichever carriageway that is: across the centre line
        /// it comes at the oncoming drivers head-on. Off the lanes it is in nobody's way.
        /// </summary>
        void RegisterBody(IRoadNetwork road, int id, in RoadSample s, float speed, float accel, float length, float width, float brakeMs2)
        {
            int inset = Carriageway.InsetLanes(road, s.DistanceAlong);
            float lateral = frame.Lateral(s.LateralOffset / Mathf.Max(0.1f, s.LaneWidth) + (s.LaneCount - 1) * 0.5f, inset);
            int lane = frame.Lane(s.NearestLane, inset);
            registry.Add(new LaneEntry
            {
                Id = id, Lane = lane, TargetLane = lane, Distance = s.DistanceAlong, Speed = Mathf.Max(0f, speed), Accel = accel,
                Length = length, HalfWidth = width * 0.5f, Lateral = lateral, HeadingLateral = lateral, BrakeMs2 = brakeMs2
            });
            // Both frames count outwards from their own edge of the median, so the other carriageway sees the mirror image.
            float medianEdge = -frame.Base * frame.LaneWidth;
            float mirrored = 2f * medianEdge - lateral - Carriageway.MedianWidth(road);
            if (mirrored + width * 0.5f <= medianEdge) return;
            lane = Mathf.FloorToInt(mirrored / frame.LaneWidth);
            oncomingRegistry.Add(new LaneEntry
            {
                Id = id, Lane = lane, TargetLane = lane, Distance = -s.DistanceAlong, Speed = -speed,
                Length = length, HalfWidth = width * 0.5f, Lateral = mirrored, HeadingLateral = mirrored, BrakeMs2 = brakeMs2
            });
        }

        /// <summary>The released rider on the road is a stopped obstacle (id −2) for the vehicles behind it; the bike itself stays registered as the player.</summary>
        void RegisterDebris(IRoadNetwork road)
        {
            if (road == null) return;
            var crash = GameServices.Get<CrashSystem>();
            var ragdoll = crash != null ? crash.Ragdoll : null;
            if (ragdoll == null || !ragdoll.IsReleased || ragdoll.Pelvis == null) return;
            var pelvis = ragdoll.Pelvis;
            var s = road.Sample(pelvis.position);
            if (!s.Valid) return;
            float speed = Vector3.Dot(pelvis.GetPointVelocity(pelvis.worldCenterOfMass), s.Forward);
            RegisterBody(road, -2, in s, speed, 0f, debrisLengthM, debrisWidthM, 0f);
        }

        void RegisterPolice()
        {
            registry.SirenRangeM = sirenRangeM;
            for (int i = 0; i < policeCars.Count; i++)
            {
                var c = policeCars[i];
                registry.Add(new LaneEntry
                {
                    Id = PoliceIdBase + i, Lane = frame.Lane(Mathf.RoundToInt(c.Lane), c.InsetLanes), TargetLane = frame.Lane(c.TargetLane, c.InsetLanes),
                    MovingLaterally = Mathf.Abs(c.TargetLane - c.Lane) > 0.05f, Distance = c.DistanceAlong, Speed = c.SpeedMs, Length = c.LengthM, HalfWidth = c.WidthM * 0.5f,
                    Lateral = frame.Lateral(c.Lane, c.InsetLanes), HeadingLateral = frame.Lateral(c.TargetLane, c.InsetLanes), BrakeMs2 = c.BrakeMs2, Siren = c.Siren
                });
            }
            policeCars.Clear();
        }

        // ---------------------------------------------------------------- spawning

        void SpawnToTarget(IRoadNetwork road)
        {
            int ahead = 0, behind = 0, oncoming = 0;
            for (int i = 0; i < active.Count; i++)
            {
                var v = active[i];
                float offset = v.DistanceAlong - playerDistance;
                if (v.IsOncoming) oncoming++;
                else if (offset < 0f) behind++;
                else if (policy.CountsAhead(offset, v.SpeedMs, playerSpeed)) ahead++;
            }
            float meanLanes = MeanLanesAhead(road);
            int targetAhead = policy.TargetAhead(Difficulty, meanLanes), targetBehind = policy.TargetBehind(Difficulty, playerSample.LaneCount);
            // Only the first fill may place vehicles in view, so it is completed at once; later ones enter at the edges.
            int budget = firstFill ? 2 * (targetAhead + targetBehind) : Mathf.Max(1, maxSpawnsPerStep);
            for (; budget > 0; budget--)
            {
                bool wantAhead = ahead < targetAhead, wantBehind = behind < targetBehind;
                if (!wantAhead && !wantBehind) break;
                bool back = wantBehind && (!wantAhead || rng.NextFloat() < spawn.spawnBehindShare);
                if (!TrySpawnSameDirection(road, back)) continue;
                if (back) behind++; else ahead++;
            }
            firstFill = false;
            if (!oncomingEnabled || !Carriageway.HasOppositeLanes(road)) return;
            int targetOncoming = policy.OncomingTargetCount(Difficulty, playerSample.LaneCount);
            for (budget = Mathf.Max(1, maxSpawnsPerStep); oncoming < targetOncoming && budget > 0; budget--)
                if (TrySpawnOncoming(road)) oncoming++;
        }

        /// <summary>Average lane count of the road the ahead target is sized for, so that a drop or gain in it changes the number of vehicles in time.</summary>
        float MeanLanesAhead(IRoadNetwork road)
        {
            const int Samples = 5;
            int sum = 0;
            for (int i = 0; i < Samples; i++)
            {
                var s = road.SampleAt(playerDistance + policy.AheadWindowM * (i + 0.5f) / Samples);
                sum += s.Valid ? s.LaneCount : playerSample.LaneCount;
            }
            return sum / (float)Samples;
        }

        bool TrySpawnSameDirection(IRoadNetwork road, bool behind)
        {
            for (int attempt = 0; attempt < Mathf.Max(1, spawnAttempts); attempt++)
            {
                float offset = policy.SampleSpawnOffset(ref rng, behind, firstFill);
                if (policy.InsidePlayerExclusion(offset)) continue;
                float d = playerDistance + offset;
                var s = road.SampleAt(d);
                if (!s.Valid) continue;
                var a = VehicleCatalog.Pick(ref rng, Difficulty, s.LaneCount, Carriageway.IsStreet(road, d) || Carriageway.IsStreet(road, d + semiStreetLookaheadM));
                float cruise = policy.SampleCruiseSpeed(a, Difficulty, ref rng);
                if (behind && cruise < playerSpeed * 1.05f) continue;   // it would never catch up
                int lane = VehicleCatalog.PickSpawnLane(a, s.LaneCount, ref rng);
                // Never drop a vehicle into a lane that ends within its merge lookahead.
                if (LaneEndsAhead(d, lane, s.LaneCount, a.MergeLookaheadM, out bool onLeft))
                {
                    lane += onLeft ? 1 : -1;
                    if (lane < 0 || lane >= s.LaneCount) continue;
                }
                var gaps = registry.GapsAt(frame.Lane(lane, Carriageway.InsetLanes(road, d)), d, a.LengthM);
                if (!policy.TryFitSpeed(in gaps, a, cruise, out float speed)) continue;
                if (Place(a, d, lane, speed, cruise, s.LaneCount, false)) return true;
            }
            return false;
        }

        bool TrySpawnOncoming(IRoadNetwork road)
        {
            float d = playerDistance + spawn.oncomingSpawnAheadM + rng.Range(0f, 120f);
            // Design §9.2: oncoming traffic belongs to city streets and boulevards; a highway's other carriageway is behind the median barrier.
            if (oncomingOnStreetsOnly && !Carriageway.HasOncomingTraffic(road, d)) return false;
            var s = Carriageway.Sample(road, d, true);
            if (!s.Valid) return false;
            var a = VehicleCatalog.Pick(ref rng, Difficulty, s.LaneCount, Carriageway.IsStreet(road, d));
            float cruise = policy.SampleCruiseSpeed(a, Difficulty, ref rng);
            int lane = VehicleCatalog.PickSpawnLane(a, s.LaneCount, ref rng);
            var gaps = oncomingRegistry.GapsAt(frame.Lane(lane, Carriageway.InsetLanes(road, d)), -d, a.LengthM);
            return policy.TryFitSpeed(in gaps, a, cruise, out float speed) && Place(a, d, lane, speed, cruise, s.LaneCount, true);
        }

        /// <summary>Takes a vehicle from the pool to the road and into the registry. False when the pool is exhausted.</summary>
        bool Place(VehicleArchetype a, float distance, int lane, float speed, float cruise, int laneCount, bool oncoming)
        {
            var v = Acquire(a);
            if (v == null) return false;
            v.Spawn(distance, lane, speed, cruise, laneCount, oncoming, rng.NextSeed());
            active.Add(v);
            Register(v);
            (oncoming ? oncomingRegistry : registry).Build();
            return true;
        }

        bool LaneEndsAhead(float d, int lane, int laneCount, float lookahead, out bool onLeft)
        {
            if (!NextDrop(d, out float distance, out onLeft) || distance > lookahead) return false;
            return onLeft ? lane == 0 : lane == laneCount - 1;
        }

        /// <summary>Next cached lane drop ahead of a distance (taper start relative; negative inside the taper up to the midpoint).</summary>
        bool NextDrop(float d, out float distance, out bool onLeft)
        {
            distance = float.PositiveInfinity; onLeft = false;
            for (int i = 0; i < dropCount; i++)
            {
                float rel = dropStarts[i] - d;
                if (rel + halfTaper <= 0f) continue;   // the integer lane count already switched here
                if (rel < distance) { distance = rel; onLeft = dropOnLeft[i]; }
            }
            return !float.IsInfinity(distance);
        }

        void StepVehicles(IRoadNetwork road, float dt)
        {
            for (int i = 0; i < active.Count; i++)
            {
                var v = active[i];
                if (!v.IsActive) continue;
                var reg = v.IsOncoming ? oncomingRegistry : registry;
                int laneCount = v.LaneCountHere;
                var inp = new BrainInputs
                {
                    Speed = v.SpeedMs,
                    LaneCount = laneCount,
                    LaneWidthM = v.LaneWidthHere,
                    Difficulty01 = Difficulty,
                    LaneDropDistanceM = float.PositiveInfinity
                };
                reg.Sense(v.RegistryIndex, v.Brain.Lane, laneCount, courtesyLookBehindM, courtesyLookAheadM, ref inp);
                if (!v.IsOncoming)
                {
                    if (road != null)
                    {
                        if (NextDrop(v.DistanceAlong, out float dist, out bool onLeft)) { inp.LaneDropDistanceM = dist; inp.LaneDropsOnLeft = onLeft; }
                    }
                    else if (v.LastSample.Valid && v.LastSample.LaneCountAhead < v.LastSample.LaneCount)
                    {
                        inp.LaneDropDistanceM = FallbackLaneDropDistanceM;
                        inp.LaneDropsOnLeft = v.LastSample.LaneDropsOnLeft;
                    }
                }
                v.Step(in inp, dt, road);
            }
        }
    }
}
