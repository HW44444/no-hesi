using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Traffic;
using UnityEngine;

namespace NoHesi.Traffic
{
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

        [Header("Population")]
        [Tooltip("Vehicles built at start-up and kept in the pools.")] public int prewarmVehicles = 60;
        [Tooltip("Hard cap on vehicles ever built (design §9.7: 120).")] public int maxVehicles = 120;
        [Tooltip("Spawn automatically around the player to reach the density target. Off for scripted tests.")] public bool spawnAutomatically = true;
        [Tooltip("Spawns attempted per physics step at most.")] public int maxSpawnsPerStep = 2;
        [Tooltip("Spawn placement attempts per vehicle before giving up this step.")] public int spawnAttempts = 6;
        [Tooltip("Seed of every traffic decision (lane, speed, colour, brains). Same seed and inputs = same traffic.")] public int seed = 1234;
        [Tooltip("Overrides the run clock's difficulty when ≥ 0 (tests, debug). −1 = use GameServices.Run (0 when absent).")] public float difficultyOverride = -1f;
        [Tooltip("Also populate the oncoming carriageway (visual pressure only).")] public bool oncomingEnabled = true;
        [Tooltip("Spawn oncoming traffic only where the road archetype carries it (design §9.2: city streets and boulevards; highways are median-separated). The spawn point ahead is tested, so the cars are already coming when the player reaches the street. Off = every segment, as long as the road exposes an oncoming carriageway.")] public bool oncomingOnStreetsOnly = true;

        [Header("Policy (design §9.7 / §11)")]
        public SpawnTuning spawn = new SpawnTuning();

        [Header("Driver brains")]
        public BrainTuning brain = new BrainTuning();

        [Header("Neighbours")]
        [Tooltip("A neighbour signalling into my lane counts when it is at most this far behind me (m).")] public float courtesyLookBehindM = 10f;
        [Tooltip("…and at most this far ahead of me (m).")] public float courtesyLookAheadM = 60f;
        [Tooltip("Lane drops are cached this far beyond the spawn window so trucks can merge early (m).")] public float laneDropLookaheadM = 450f;
        [Tooltip("Length of a lane-drop taper; must match the road network's taper length (m). The integer lane count switches at its midpoint.")] public float laneDropTaperM = 60f;
        [Tooltip("Length of the player's bike as seen by followers (m).")] public float playerLengthM = 2.1f;
        [Tooltip("Register the player's bike as an obstacle so traffic behind it keeps a headway.")] public bool playerIsObstacle = true;

        [Header("Crash debris")]
        [Tooltip("After a crash, register the released rider ragdoll (Crash area's RiderRagdoll) as a stopped obstacle so the traffic behind brakes for it (design §9.3 Brake state).")] public bool ragdollIsObstacle = true;
        [Tooltip("Length of the fallen rider along the road as seen by followers (m).")] public float debrisLengthM = 1.8f;

        readonly List<TrafficVehicle>[] pools = new List<TrafficVehicle>[VehicleCatalog.Count];
        readonly List<TrafficVehicle> active = new List<TrafficVehicle>(128);
        readonly List<RoadEvent> events = new List<RoadEvent>(32);
        readonly float[] dropStarts = new float[MaxDrops];
        readonly bool[] dropOnLeft = new bool[MaxDrops];
        int dropCount;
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
        int playerLane;
        float playerSpeed;
        bool hasPlayer;
        int laneCountAtPlayer = 3;
        bool playerCrashed;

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
        void OnRunStarted() { playerCrashed = false; }

        void Initialise()
        {
            if (initialised) return;
            initialised = true;
            policy = new SpawnPolicy(spawn.ToSettings());
            brainSettings = brain.ToSettings();
            rng = new TrafficRng(seed);
            registry = new LaneRegistry(Mathf.Max(32, maxVehicles + 8));
            oncomingRegistry = new LaneRegistry(Mathf.Max(32, maxVehicles / 2 + 8));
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
            var v = TrafficVehicle.Create(a, poolRoot, nextId++, brainSettings, rng.RangeInt(0, 64));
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
            if (road == null) return laneCountAtPlayer;
            if (oncoming) return Mathf.Max(1, OppositeCarriageway.LaneCount(road, distance));
            var s = road.SampleAt(distance);
            return s.Valid ? s.LaneCount : laneCountAtPlayer;
        }

        // ---------------------------------------------------------------- step

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            var road = GameServices.Road;
            TrackPlayer(road);
            Difficulty = difficultyOverride >= 0f ? Mathf.Clamp01(difficultyOverride) : (GameServices.TryGet<IRunClock>(out var run) ? Mathf.Clamp01(run.Difficulty01) : 0f);

            Despawn();
            CacheLaneDrops(road);
            BuildRegistries();
            if (spawnAutomatically && road != null && hasPlayer) SpawnToTarget(road);
            StepVehicles(road, dt);
        }

        void TrackPlayer(IRoadNetwork road)
        {
            hasPlayer = false;
            if (road == null || !GameServices.TryGet<IPlayerMotorcycle>(out var player) || player.Transform == null) return;
            var s = road.Sample(player.Transform.position);
            if (!s.Valid) return;
            hasPlayer = true;
            playerDistance = s.DistanceAlong;
            playerLane = s.NearestLane;
            playerSpeed = Vector3.Dot(player.Velocity, s.Forward);
            laneCountAtPlayer = s.LaneCount;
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

        void BuildRegistries()
        {
            registry.Clear(LaneRegistry.MaxLanes);
            oncomingRegistry.Clear(LaneRegistry.MaxLanes);
            for (int i = 0; i < active.Count; i++)
            {
                var v = active[i];
                var o = v.LastOutput;
                var e = new LaneEntry
                {
                    Id = v.Id, Lane = v.Brain.Lane, TargetLane = v.Brain.TargetLane, MovingLaterally = v.Brain.IsMovingLaterally,
                    Signalling = v.Brain.IsSignalling, ClaimsTargetLane = o.ClaimsTargetLane, DriftDirection = o.DriftDirection,
                    Distance = v.IsOncoming ? -v.DistanceAlong : v.DistanceAlong, Speed = v.SpeedMs, Length = v.Archetype.LengthM
                };
                v.RegistryIndex = v.IsOncoming ? oncomingRegistry.Add(in e) : registry.Add(in e);
            }
            if (playerIsObstacle && hasPlayer)
            {
                registry.Add(new LaneEntry { Id = -1, Lane = playerLane, TargetLane = playerLane, Distance = playerDistance, Speed = Mathf.Max(0f, playerSpeed), Length = playerLengthM });
            }
            if (ragdollIsObstacle && playerCrashed) RegisterDebris(GameServices.Road);
            registry.Build();
            oncomingRegistry.Build();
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
            if (!s.Valid || Mathf.Abs(s.LateralOffset) > s.LaneCount * Mathf.Max(0.1f, s.LaneWidth) * 0.5f + 1f) return;   // thrown clear of the carriageway
            float speed = Mathf.Max(0f, Vector3.Dot(pelvis.GetPointVelocity(pelvis.worldCenterOfMass), s.Forward));
            registry.Add(new LaneEntry { Id = -2, Lane = s.NearestLane, TargetLane = s.NearestLane, Distance = s.DistanceAlong, Speed = speed, Length = debrisLengthM });
        }

        void SpawnToTarget(IRoadNetwork road)
        {
            int same = 0, oncoming = 0;
            for (int i = 0; i < active.Count; i++) { if (active[i].IsOncoming) oncoming++; else same++; }
            int target = policy.TargetCount(Difficulty, laneCountAtPlayer);
            int budget = Mathf.Max(1, maxSpawnsPerStep);
            while (same < target && budget > 0)
            {
                budget--;
                if (TrySpawnSameDirection(road)) same++;
            }
            if (oncomingEnabled && OppositeCarriageway.Available(road))
            {
                int targetOnc = policy.OncomingTargetCount(Difficulty, laneCountAtPlayer);
                while (oncoming < targetOnc && budget > 0)
                {
                    budget--;
                    if (TrySpawnOncoming(road)) oncoming++;
                }
            }
        }

        bool TrySpawnSameDirection(IRoadNetwork road)
        {
            var a = VehicleCatalog.Pick(ref rng, Difficulty, laneCountAtPlayer);
            float cruise = policy.SampleCruiseSpeed(a, Difficulty, ref rng);
            bool allowBehind = cruise > playerSpeed * 1.05f;
            for (int attempt = 0; attempt < Mathf.Max(1, spawnAttempts); attempt++)
            {
                float offset = policy.SampleSpawnOffset(ref rng, allowBehind);
                if (policy.InsidePlayerExclusion(offset)) continue;
                float d = playerDistance + offset;
                var s = road.SampleAt(d);
                if (!s.Valid) continue;
                int lane = VehicleCatalog.PickSpawnLane(a, s.LaneCount, ref rng);
                // Never drop a vehicle into a lane that ends within its merge lookahead.
                if (LaneEndsAhead(d, lane, s.LaneCount, a.MergeLookaheadM)) lane = s.LaneDropsOnLeft ? Mathf.Min(lane + 1, s.LaneCount - 1) : Mathf.Max(lane - 1, 0);
                if (LaneEndsAhead(d, lane, s.LaneCount, a.MergeLookaheadM)) continue;
                // Traffic ahead of the player should not be faster than what it would run into; spawn speed is the cruise speed capped by the leader.
                float speed = cruise;
                if (!registry.IsGapFree(lane, d, a.LengthM, policy.RequiredSpawnGap(speed), out _, out _)) continue;
                var v = Acquire(a);
                if (v == null) return false;
                v.Spawn(d, lane, speed, cruise, s.LaneCount, false, rng.NextSeed());
                active.Add(v);
                v.RegistryIndex = registry.Add(new LaneEntry { Id = v.Id, Lane = lane, TargetLane = lane, Distance = d, Speed = speed, Length = a.LengthM });
                registry.Build();
                return true;
            }
            return false;
        }

        bool TrySpawnOncoming(IRoadNetwork road)
        {
            float d = playerDistance + spawn.oncomingSpawnAheadM + rng.Range(0f, 120f);
            // Design §9.2: oncoming traffic belongs to city streets and boulevards; a highway's other carriageway is behind the median barrier.
            if (oncomingOnStreetsOnly && !OppositeCarriageway.HasOncomingTraffic(road, d)) return false;
            int laneCount = OppositeCarriageway.LaneCount(road, d);
            if (laneCount < 1) return false;
            var a = VehicleCatalog.Pick(ref rng, Difficulty, laneCount);
            float cruise = policy.SampleCruiseSpeed(a, Difficulty, ref rng);
            int lane = VehicleCatalog.PickSpawnLane(a, laneCount, ref rng);
            if (!oncomingRegistry.IsGapFree(lane, -d, a.LengthM, policy.RequiredSpawnGap(cruise), out _, out _)) return false;
            var v = Acquire(a);
            if (v == null) return false;
            v.Spawn(d, lane, cruise, cruise, laneCount, true, rng.NextSeed());
            active.Add(v);
            v.RegistryIndex = oncomingRegistry.Add(new LaneEntry { Id = v.Id, Lane = lane, TargetLane = lane, Distance = -d, Speed = cruise, Length = a.LengthM });
            oncomingRegistry.Build();
            return true;
        }

        bool LaneEndsAhead(float d, int lane, int laneCount, float lookahead)
        {
            if (!NextDrop(d, out float distance, out bool onLeft)) return false;
            if (distance > lookahead) return false;
            return onLeft ? lane == 0 : lane == laneCount - 1;
        }

        /// <summary>Next cached lane drop ahead of a distance (taper start relative; negative inside the taper up to the midpoint).</summary>
        bool NextDrop(float d, out float distance, out bool onLeft)
        {
            distance = float.PositiveInfinity; onLeft = false;
            float halfTaper = laneDropTaperM * 0.5f;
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
                int idx = v.RegistryIndex;
                int lane = v.Brain.Lane;
                int laneCount = v.LaneCountHere;
                var inp = new BrainInputs
                {
                    Speed = v.SpeedMs,
                    LaneCount = laneCount,
                    LaneWidthM = v.LaneWidthHere,
                    Difficulty01 = Difficulty,
                    LaneDropDistanceM = float.PositiveInfinity,
                    Left = LaneGaps.Missing,
                    Right = LaneGaps.Missing,
                    GapAhead = float.PositiveInfinity
                };
                if (idx >= 0)
                {
                    var own = reg.QueryOwnLane(idx);
                    inp.GapAhead = own.GapAhead;
                    inp.LeaderSpeed = own.AheadSpeed;
                    if (lane > 0) inp.Left = reg.Query(idx, lane - 1);
                    if (lane < laneCount - 1) inp.Right = reg.Query(idx, lane + 1);
                    inp.NeighbourSignallingIn = reg.SignallingInto(idx, lane, courtesyLookBehindM, courtesyLookAheadM);
                }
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
