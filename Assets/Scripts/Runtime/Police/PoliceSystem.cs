using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Core.Police;
using NoHesi.Core.Traffic;
using NoHesi.Traffic;
using UnityEngine;

namespace NoHesi.Police
{
    /// <summary>
    /// Drives the <see cref="ThreatModel"/> from the RunDirector's state every physics step, publishes the
    /// threat (RunDirector.SetPoliceThreat, RunEvents.PoliceThreatChanged, warning toasts) and fields
    /// pursuit cars at tier 2 and above: procedural <see cref="PoliceVehicle"/>s spawned 120–200 m behind the
    /// player that chase along the road with a <see cref="PursuitBrain"/> each, slow for civilian traffic,
    /// run sirens the Audio area hears through <see cref="ISirenSourceRegistry"/>, and catch the rider when
    /// they sit within the catch distance for the hold time while the rider is below the minimum speed.
    /// Pursuers withdraw once the threat drops below the despawn threshold.
    /// </summary>
    [DefaultExecutionOrder(110)]
    [DisallowMultipleComponent]
    public sealed class PoliceSystem : MonoBehaviour
    {
        [Header("Threat")]
        [Tooltip("Threat meter tunables (design §10.3).")] public ThreatTuning threat = new ThreatTuning();

        [Header("Pursuit")]
        [Tooltip("Field pursuit cars at tier 2 and above (needs a road network and a player).")] public bool spawnPursuers = true;
        [Tooltip("Size of the patrol-car pool (built at Start, never grows).")] [Range(1, 8)] public int maxPursuers = 3;
        [Tooltip("Pursuit behaviour tunables.")] public PursuitTuning pursuit = new PursuitTuning();
        [Tooltip("Seed of the spawn placement draws.")] public int seed = 777;
        [Tooltip("Civilian traffic ahead of a pursuer within this distance slows it (m).")] public float trafficLookaheadM = 80f;
        [Tooltip("Spacing between pursuers spawned on the same step window (m).")] public float spawnSpacingM = 12f;
        [Tooltip("Keep pursuers after a crash so they arrive at the scene (they never catch a crashed rider).")] public bool pursueAfterCrash = true;

        [Header("Visuals")]
        [Tooltip("Look of the procedural patrol cars.")] public PoliceVisualTuning visuals = new PoliceVisualTuning();

        [Header("Events")]
        [Tooltip("RunEvents.PoliceThreatChanged is raised when the threat moved by more than this since the last event.")] public float threatEventDelta = 0.02f;
        [Tooltip("Raise warning toasts.")] public bool notify = true;
        [Tooltip("Toast when the rider drops below the minimum and the meter starts rising.")] public string speedUpMessage = "SPEED UP";
        [Tooltip("Toast when a patrol car is dispatched (tier 2).")] public string closingMessage = "POLICE CLOSING";
        [Tooltip("Toasts re-arm once the threat falls below this.")] [Range(0f, 1f)] public float notifyResetThreat = 0.1f;

        ThreatModel model;
        PursuitBrain[] brains;
        PoliceVehicle[] vehicles;
        int activeCount;
        TrafficRng rng;
        RunDirector director;
        ISirenSourceRegistry registry;
        SirenSourceRegistry ownRegistry;
        Transform poolRoot;
        bool built;
        float lastRaisedThreat = -1f;
        bool speedUpShown, closingShown;
        float nearestGap = float.PositiveInfinity;

        public ThreatModel Model { get { EnsureModel(); return model; } }
        public float Threat => model != null ? model.Threat : 0f;
        public PursuitTier Tier => model != null ? model.Tier : PursuitTier.None;
        /// <summary>Cars on the road, chasing or withdrawing.</summary>
        public int ActivePursuers => activeCount;
        /// <summary>Cars still chasing.</summary>
        public int EngagedPursuers
        {
            get
            {
                int n = 0;
                if (brains != null) for (int i = 0; i < brains.Length; i++) if (brains[i].IsEngaged) n++;
                return n;
            }
        }
        public bool IsPursuing => EngagedPursuers > 0;
        /// <summary>Gap of the nearest pursuer to the player (m, +∞ when none).</summary>
        public float NearestPursuerGapM => nearestGap;
        public int PoolSize => vehicles != null ? vehicles.Length : 0;
        public PoliceVehicle GetVehicle(int index) => vehicles != null && index >= 0 && index < vehicles.Length ? vehicles[index] : null;
        public PursuitBrain GetBrain(int index) => brains != null && index >= 0 && index < brains.Length ? brains[index] : null;

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            EnsureModel();
            GameServices.Register<PoliceSystem>(this);
        }

        void EnsureModel()
        {
            if (model != null) return;
            model = new ThreatModel(threat.ToSettings());
            int n = Mathf.Clamp(maxPursuers, 1, 8);
            brains = new PursuitBrain[n];
            var ps = pursuit.ToSettings();
            for (int i = 0; i < n; i++) brains[i] = new PursuitBrain(ps);
            vehicles = new PoliceVehicle[n];
            rng = new TrafficRng(seed);
        }

        void Start()
        {
            director = GameServices.Get<RunDirector>();
            registry = GameServices.Get<ISirenSourceRegistry>();
            if (registry == null)
            {
                ownRegistry = new SirenSourceRegistry();
                registry = ownRegistry;
                GameServices.Register<ISirenSourceRegistry>(ownRegistry);
            }
            BuildPool();
            // Cars spawned before Start (a run started on the first physics step) join the registry now.
            for (int i = 0; i < brains.Length; i++) if (brains[i].IsActive && vehicles[i] != null) registry.Register(vehicles[i]);
        }

        void BuildPool()
        {
            if (built) return;
            built = true;
            poolRoot = new GameObject("PolicePool").transform;
            poolRoot.SetParent(transform, false);
            for (int i = 0; i < vehicles.Length; i++) vehicles[i] = PoliceVehicle.Create(poolRoot, i, visuals);
        }

        void OnEnable()
        {
            RunEvents.RunStarted += OnRunStarted;
            RunEvents.Crashed += OnCrashed;
        }

        void OnDisable()
        {
            RunEvents.RunStarted -= OnRunStarted;
            RunEvents.Crashed -= OnCrashed;
        }

        void OnDestroy()
        {
            DespawnAll();
            if (ownRegistry != null && ReferenceEquals(GameServices.Get<ISirenSourceRegistry>(), ownRegistry)) GameServices.Unregister<ISirenSourceRegistry>();
            if (ReferenceEquals(GameServices.Get<PoliceSystem>(), this)) GameServices.Unregister<PoliceSystem>();
        }

        void OnRunStarted()
        {
            model.Reset();
            DespawnAll();
            lastRaisedThreat = -1f;
            speedUpShown = closingShown = false;
            nearestGap = float.PositiveInfinity;
        }

        void OnCrashed(CrashInfo info)
        {
            model.NotifyCrashed();
        }

        // ------------------------------------------------------------------ step

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (director == null) director = GameServices.Get<RunDirector>();
            IRunClock run = director != null ? director : GameServices.Run;
            if (run == null || !run.IsRunning) return;
            if (!built) BuildPool();

            var player = GameServices.Player;
            var road = GameServices.Road;
            float speed = 0f;
            bool crashed = model.HasCrashed;
            bool havePlayerRoad = false;
            float playerDistance = 0f; int playerLane = 0; int laneCountAtPlayer = 1;
            if (player != null)
            {
                speed = Mathf.Max(0f, player.Telemetry.SpeedMs);
                if (player.IsCrashed && !crashed) { model.NotifyCrashed(); crashed = true; }
                if (road != null && player.Transform != null)
                {
                    var s = road.Sample(player.Transform.position);
                    if (s.Valid) { havePlayerRoad = true; playerDistance = s.DistanceAlong; playerLane = s.NearestLane; laneCountAtPlayer = Mathf.Max(1, s.LaneCount); }
                }
            }
            float vmin = run.MinimumSpeedMs;
            bool enforced = director != null ? director.MinimumEnforced : true;

            // ---- threat
            nearestGap = float.PositiveInfinity;
            int engagedNow = 0;
            for (int i = 0; i < brains.Length; i++)
            {
                if (!brains[i].IsEngaged) continue;
                engagedNow++;
                float g = Mathf.Abs(brains[i].GapToPlayerM);
                if (g < nearestGap) nearestGap = g;
            }
            model.SetPursuit(engagedNow > 0 ? nearestGap : -1f, engagedNow);
            float t = model.Step(dt, speed, vmin, enforced, run.ElapsedS);
            if (director != null) director.SetPoliceThreat(t, model.TierIndex, activeCount);

            if (lastRaisedThreat < 0f || Mathf.Abs(t - lastRaisedThreat) > threatEventDelta || (t <= 0f && lastRaisedThreat > 0f))
            {
                lastRaisedThreat = t;
                RunEvents.RaisePoliceThreatChanged(t);
            }
            if (notify)
            {
                if (!speedUpShown && model.BelowMinimum && t >= model.Settings.Tier1Threshold && !crashed)
                {
                    speedUpShown = true;
                    if (!string.IsNullOrEmpty(speedUpMessage)) RunEvents.RaiseNotification(speedUpMessage);
                }
                if (!closingShown && model.TierIndex >= 2 && !crashed)
                {
                    closingShown = true;
                    if (!string.IsNullOrEmpty(closingMessage)) RunEvents.RaiseNotification(closingMessage);
                }
                if (t < notifyResetThreat) { speedUpShown = false; closingShown = false; }
            }

            // ---- pursuers
            int desired = 0;
            if (spawnPursuers && havePlayerRoad && t >= pursuit.despawnThreat && (!crashed || pursueAfterCrash))
                desired = Mathf.Min(model.DesiredPursuers(), vehicles.Length);
            int engaged = EngagedPursuers;
            if (engaged < desired)
            {
                if (!ReengageNearest()) SpawnOne(road, playerDistance, playerLane, vmin);
            }
            else if (engaged > desired) WithdrawFarthest();

            bool belowMin = model.BelowMinimum && !crashed;
            for (int i = 0; i < brains.Length; i++)
            {
                var b = brains[i];
                if (!b.IsActive) continue;
                int lanesHere = laneCountAtPlayer;
                if (road != null)
                {
                    var here = road.SampleAt(b.DistanceAlong);
                    if (here.Valid) lanesHere = Mathf.Max(1, here.LaneCount);
                }
                var inputs = new PursuitInputs
                {
                    PlayerDistanceAlong = playerDistance, PlayerSpeedMs = speed, PlayerLane = playerLane, LaneCount = lanesHere,
                    PlayerBelowMinimum = belowMin,
                    GapAheadM = GapAhead(b.DistanceAlong, b.LaneFloat, out float leaderSpeed), LeaderSpeedMs = leaderSpeed,
                };
                bool caughtNow = b.Step(in inputs, dt);
                var v = vehicles[i];
                v.Apply(b.DistanceAlong, b.LaneFloat, b.SpeedMs, road, dt);
                v.SetIntensity(t);
                v.SetSiren(!b.Withdrawing);
                if (caughtNow && director != null) director.BeginCaught();
                if (b.Lost) Despawn(i);
            }
        }

        float GapAhead(float distanceAlong, float laneFloat, out float leaderSpeed)
        {
            leaderSpeed = 0f;
            float best = float.PositiveInfinity;
            var tm = GameServices.Get<TrafficManager>();
            if (tm != null)
            {
                var list = tm.Active;
                for (int i = 0; i < list.Count; i++)
                {
                    var v = list[i];
                    if (v == null || !v.IsActive || v.IsOncoming) continue;
                    if (Mathf.Abs(v.Brain.Lane - laneFloat) > 0.6f) continue;
                    float gap = v.DistanceAlong - distanceAlong - v.Archetype.HalfLength - visuals.bodySize.z * 0.5f;
                    if (gap > 0f && gap < best && gap <= trafficLookaheadM) { best = gap; leaderSpeed = v.SpeedMs; }
                }
            }
            // Other pursuers in the same lane.
            for (int i = 0; i < brains.Length; i++)
            {
                var b = brains[i];
                if (!b.IsActive || b.DistanceAlong == distanceAlong) continue;
                if (Mathf.Abs(b.LaneFloat - laneFloat) > 0.6f) continue;
                float gap = b.DistanceAlong - distanceAlong - visuals.bodySize.z;
                if (gap > 0f && gap < best) { best = gap; leaderSpeed = b.SpeedMs; }
            }
            return best;
        }

        void SpawnOne(IRoadNetwork road, float playerDistance, int playerLane, float vmin)
        {
            if (road == null) return;
            int slot = -1;
            for (int i = 0; i < brains.Length; i++) if (!brains[i].IsActive) { slot = i; break; }
            if (slot < 0) return;
            var b = brains[slot];
            float behind = b.SpawnOffsetBehind(rng.NextFloat()) + activeCount * spawnSpacingM;
            float at = playerDistance - behind;
            var s = road.SampleAt(at);
            if (!s.Valid)
            {
                at = playerDistance - b.Settings.SpawnBehindMinM * 0.5f;
                s = road.SampleAt(at);
                if (!s.Valid) return;
            }
            int lane = Mathf.Clamp(playerLane, 0, Mathf.Max(0, s.LaneCount - 1));
            float spawnSpeed = b.SpawnSpeed(vmin);
            b.Reset(at, spawnSpeed, lane);
            vehicles[slot].Spawn(at, lane, spawnSpeed, road);
            vehicles[slot].SetIntensity(model.Threat);
            registry?.Register(vehicles[slot]);
            activeCount++;
        }

        void Despawn(int index)
        {
            if (!brains[index].IsActive) return;
            brains[index].Deactivate();
            registry?.Unregister(vehicles[index]);
            vehicles[index].Despawn();
            activeCount--;
        }

        void WithdrawFarthest()
        {
            int far = -1; float farGap = -1f;
            for (int i = 0; i < brains.Length; i++)
            {
                if (!brains[i].IsEngaged) continue;
                float g = Mathf.Abs(brains[i].GapToPlayerM);
                if (g > farGap) { farGap = g; far = i; }
            }
            if (far >= 0) brains[far].Withdraw();
        }

        bool ReengageNearest()
        {
            int near = -1; float nearGap = float.MaxValue;
            for (int i = 0; i < brains.Length; i++)
            {
                if (!brains[i].IsActive || !brains[i].Withdrawing) continue;
                float g = Mathf.Abs(brains[i].GapToPlayerM);
                if (g < nearGap) { nearGap = g; near = i; }
            }
            if (near < 0) return false;
            brains[near].Reengage();
            return true;
        }

        /// <summary>Withdraws every pursuer.</summary>
        public void DespawnAll()
        {
            if (brains == null) return;
            for (int i = 0; i < brains.Length; i++) if (brains[i].IsActive && vehicles[i] != null) Despawn(i);
            activeCount = 0;
        }
    }
}
