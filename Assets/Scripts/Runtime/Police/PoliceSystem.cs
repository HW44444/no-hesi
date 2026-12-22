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
    /// player that chase along the road with a <see cref="PursuitBrain"/> each, pass civilian traffic,
    /// run sirens the Audio area hears through <see cref="ISirenSourceRegistry"/>, and catch the rider when
    /// they sit within the catch distance for the hold time while the rider is below the minimum speed.
    /// Pursuers withdraw once the threat drops below the despawn threshold. After a crash or a catch they pull up
    /// behind the rider and the sirens fade out while the summary is open.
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
        [Tooltip("Pursuers react to traffic up to this far ahead (m). They close in on it at up to 40 m/s, so give them room.")] public float trafficLookaheadM = 200f;
        [Tooltip("Pursuers watch for traffic coming up from behind within this distance before changing lane (m).")] public float trafficLookbackM = 60f;
        [Tooltip("Pursuers leave a lane that ends within this many seconds of driving…")] public float laneLookaheadS = 3.5f;
        [Tooltip("…plus this distance (m).")] public float laneLookaheadMinM = 40f;
        [Tooltip("Spacing between pursuers spawned one after the other, and between the spots tried when the first is taken (m).")] public float spawnSpacingM = 12f;
        [Tooltip("Spots tried per step to place a pursuer clear of the traffic.")] [Range(1, 10)] public int spawnAttempts = 4;
        [Tooltip("Keep pursuers after a crash so they arrive at the scene (they never catch a crashed rider).")] public bool pursueAfterCrash = true;
        [Tooltip("Extra distance kept from the bike and the fallen rider once the run is decided by a crash or over (m).")] public float sceneStandoffM = 8f;
        [Tooltip("Seconds over which the threat and the sirens fade out after the run has ended.")] public float sirenFadeS = 2.5f;

        [Header("Visuals")]
        [Tooltip("Look of the procedural patrol cars.")] public PoliceVisualTuning visuals = new PoliceVisualTuning();

        [Header("Events")]
        [Tooltip("RunEvents.PoliceThreatChanged is raised when the threat moved by more than this since the last event.")] public float threatEventDelta = 0.02f;
        [Tooltip("Raise warning toasts.")] public bool notify = true;
        [Tooltip("Toast when the rider drops below the minimum and the meter starts rising.")] public string speedUpMessage = "SPEED UP";
        [Tooltip("Toast when a patrol car is dispatched (tier 2).")] public string closingMessage = "POLICE CLOSING";
        [Tooltip("Toasts re-arm once the threat falls below this.")] [Range(0f, 1f)] public float notifyResetThreat = 0.1f;

        ThreatModel model;
        PursuitSettings settings;
        PursuitBrain[] brains;
        int[] lanes, insets;        // per car: lane count and lanes closed next to the median where it is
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
        bool runOver;
        float runOverS, threatAtEnd;
        CrashSystem crash;
        bool riderOnRoad;
        float riderDistance, riderSpeed, riderRoadLane;   // riderRoadLane counts from the median, so it means the same lane all along the road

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
            lanes = new int[n]; insets = new int[n];
            settings = pursuit.ToSettings(visuals.bodySize.z);
            for (int i = 0; i < n; i++) brains[i] = new PursuitBrain(settings);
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
            RunEvents.RunEnded += OnRunEnded;
        }

        void OnDisable()
        {
            RunEvents.RunStarted -= OnRunStarted;
            RunEvents.Crashed -= OnCrashed;
            RunEvents.RunEnded -= OnRunEnded;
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
            runOver = false;
        }

        void OnCrashed(CrashInfo info)
        {
            model.NotifyCrashed();
        }

        /// <summary>The run is over but the world goes on behind the summary: the cars pull up behind the rider and the sirens die away.</summary>
        void OnRunEnded(RunSummary summary)
        {
            runOver = true;
            runOverS = 0f;
            threatAtEnd = director != null ? director.PoliceThreat : model.Threat;
        }

        // ------------------------------------------------------------------ step

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (director == null) director = GameServices.Get<RunDirector>();
            IRunClock run = director != null ? director : GameServices.Run;
            if (run == null || (!run.IsRunning && !runOver)) return;
            if (!built) BuildPool();

            var player = GameServices.Player;
            var road = GameServices.Road;
            if (player != null && player.IsCrashed && !model.HasCrashed) model.NotifyCrashed();
            if (!runOver && director != null && director.IsCaughtPending && !model.IsPinned) model.NotifyCaught();
            SenseRider(road, player);

            float t;
            if (runOver)
            {
                runOverS += dt;
                t = threatAtEnd * Mathf.Clamp01(1f - runOverS / Mathf.Max(0.01f, sirenFadeS));
                if (director != null) director.SetPoliceThreat(t, 0, activeCount);
                PublishThreat(t);
            }
            else
            {
                t = StepThreat(run, player, dt);
                Dispatch(road, run.MinimumSpeedMs, t);
            }
            StepCars(road, t, dt);
        }

        /// <summary>
        /// Where the rider is on the road. After a crash the bike and the thrown rider can lie far apart: whoever is
        /// further back is the one the cars have to stop behind.
        /// </summary>
        void SenseRider(IRoadNetwork road, IPlayerMotorcycle player)
        {
            // Off the road (or gone): the cars make for the last place the rider was seen.
            riderOnRoad = false;
            riderSpeed = 0f;
            if (road == null || player == null || player.Transform == null) return;
            var s = road.Sample(player.Transform.position);
            if (!s.Valid) return;
            Vector3 velocity = player.Velocity;
            if (model.HasCrashed)
            {
                if (crash == null) crash = GameServices.Get<CrashSystem>();
                var ragdoll = crash != null ? crash.Ragdoll : null;
                if (ragdoll != null && ragdoll.IsReleased && ragdoll.Pelvis != null)
                {
                    var pelvis = ragdoll.Pelvis;
                    var fallen = road.Sample(pelvis.position);
                    if (fallen.Valid && fallen.DistanceAlong < s.DistanceAlong) { s = fallen; velocity = pelvis.GetPointVelocity(pelvis.worldCenterOfMass); }
                }
            }
            riderOnRoad = true;
            riderDistance = s.DistanceAlong;
            riderSpeed = Vector3.Dot(velocity, s.Forward);
            float lane = s.LateralOffset / Mathf.Max(0.1f, s.LaneWidth) + (Mathf.Max(1, s.LaneCount) - 1) * 0.5f;
            riderRoadLane = lane + Carriageway.InsetLanes(road, s.DistanceAlong);
        }

        float StepThreat(IRunClock run, IPlayerMotorcycle player, float dt)
        {
            nearestGap = float.PositiveInfinity;
            int engaged = 0;
            for (int i = 0; i < brains.Length; i++)
            {
                if (!brains[i].IsEngaged) continue;
                engaged++;
                nearestGap = Mathf.Min(nearestGap, Mathf.Abs(brains[i].GapToPlayerM));
            }
            model.SetPursuit(engaged > 0 ? nearestGap : -1f, engaged);
            float speed = player != null ? Mathf.Max(0f, player.Telemetry.SpeedMs) : 0f;
            float t = model.Step(dt, speed, run.MinimumSpeedMs, director == null || director.MinimumEnforced, run.ElapsedS);
            if (director != null) director.SetPoliceThreat(t, model.TierIndex, activeCount);
            PublishThreat(t);
            if (!notify) return t;
            if (!speedUpShown && model.BelowMinimum && t >= model.Settings.Tier1Threshold && !model.IsPinned)
            {
                speedUpShown = true;
                if (!string.IsNullOrEmpty(speedUpMessage)) RunEvents.RaiseNotification(speedUpMessage);
            }
            if (!closingShown && model.TierIndex >= 2 && !model.IsPinned)
            {
                closingShown = true;
                if (!string.IsNullOrEmpty(closingMessage)) RunEvents.RaiseNotification(closingMessage);
            }
            if (t < notifyResetThreat) { speedUpShown = false; closingShown = false; }
            return t;
        }

        void PublishThreat(float t)
        {
            if (lastRaisedThreat >= 0f && Mathf.Abs(t - lastRaisedThreat) <= threatEventDelta && (t > 0f || lastRaisedThreat <= 0f)) return;
            lastRaisedThreat = t;
            RunEvents.RaisePoliceThreatChanged(t);
        }

        void Dispatch(IRoadNetwork road, float minSpeed, float t)
        {
            int engaged = EngagedPursuers, desired = 0;
            if (spawnPursuers && riderOnRoad && (!model.HasCrashed || pursueAfterCrash))
                desired = settings.DesiredPursuers(t, Mathf.Min(model.DesiredPursuers(), vehicles.Length), engaged);
            if (engaged < desired)
            {
                if (!ReengageNearest()) SpawnOne(road, minSpeed);
            }
            else if (engaged > desired) WithdrawFarthest();
        }

        void StepCars(IRoadNetwork road, float t, float dt)
        {
            if (activeCount == 0) return;
            bool belowMin = !runOver && model.BelowMinimum && !model.IsPinned;
            var traffic = GameServices.Get<TrafficManager>();
            for (int i = 0; i < brains.Length; i++)
            {
                var b = brains[i];
                if (!b.IsActive) continue;
                if (road == null) { Despawn(i); continue; }
                var inputs = PursuitInputs.Free(riderDistance, riderSpeed, riderRoadLane - insets[i], lanes[i], belowMin);
                inputs.StandoffM = runOver || model.HasCrashed ? sceneStandoffM : 0f;
                LimitToOpenLanes(road, i, ref inputs);
                SenseTraffic(traffic, b.DistanceAlong, i, insets[i], b.Lane, b.SpeedMs, ref inputs);
                bool caughtNow = b.Step(in inputs, dt);
                if (caughtNow && director != null) director.BeginCaught();
                if (b.Lost || !FollowRoad(road, i, dt)) { Despawn(i); continue; }
                vehicles[i].SetIntensity(t);
                vehicles[i].SetSiren(!b.Withdrawing && t > 0f);
                if (traffic == null) continue;
                // The drivers see the cars like any other vehicle, and make way for a siren.
                traffic.ReportPoliceCar(new PoliceCarReport
                {
                    DistanceAlong = b.DistanceAlong, SpeedMs = b.SpeedMs, Lane = b.LaneFloat, TargetLane = b.TargetLane, InsetLanes = insets[i],
                    LengthM = settings.CarLengthM, WidthM = visuals.bodySize.x, BrakeMs2 = settings.BrakeMs2, Siren = vehicles[i].SirenOn
                });
            }
        }

        /// <summary>
        /// Moves the car's body to its brain's position. Where the integer lane count switches, lane 0 may be another lane
        /// than before (the road closes and opens lanes next to the median too): the lanes closed there say by how much
        /// the numbers shift. False when there is no road under the car any more.
        /// </summary>
        bool FollowRoad(IRoadNetwork road, int i, float dt)
        {
            if (road == null) return false;
            var b = brains[i];
            var s = road.SampleAt(b.DistanceAlong);
            if (!s.Valid) return false;
            int inset = Carriageway.InsetLanes(road, b.DistanceAlong);
            if (inset != insets[i]) b.ShiftLanes(insets[i] - inset);
            insets[i] = inset;
            lanes[i] = Mathf.Max(1, s.LaneCount);
            vehicles[i].Apply(in s, b.DistanceAlong, b.LaneFloat, b.SpeedMs, dt);
            return true;
        }

        /// <summary>Restricts the lanes to those that still exist where the car will be shortly, so it merges before a lane ends.</summary>
        void LimitToOpenLanes(IRoadNetwork road, int i, ref PursuitInputs inputs)
        {
            float ahead = brains[i].DistanceAlong + brains[i].SpeedMs * laneLookaheadS + laneLookaheadMinM;
            var s = road.SampleAt(ahead);
            if (!s.Valid) return;
            int shift = Carriageway.InsetLanes(road, ahead) - insets[i];
            int first = Mathf.Max(inputs.FirstLane, shift), last = Mathf.Min(inputs.LastLane, shift + Mathf.Max(1, s.LaneCount) - 1);
            if (first <= last) { inputs.FirstLane = first; inputs.LastLane = last; }
        }

        /// <summary>Fills in the traffic around a car: civilians and the other pursuers.</summary>
        void SenseTraffic(TrafficManager traffic, float distance, int self, int inset, int lane, float speed, ref PursuitInputs inputs)
        {
            float half = settings.CarLengthM * 0.5f;
            if (traffic != null)
            {
                var list = traffic.Active;
                for (int k = 0; k < list.Count; k++)
                {
                    var v = list[k];
                    if (v == null || !v.IsActive || v.IsOncoming) continue;
                    float offset = v.DistanceAlong - distance;
                    if (offset > trafficLookaheadM || offset < -trafficLookbackM) continue;
                    int shift = v.InsetLanesHere - inset;
                    inputs.AddVehicle(settings, lane, speed, offset, v.SpeedMs, half + v.Archetype.HalfLength, v.Brain.LateralLanes + shift, v.Brain.HeadingLanes + shift);
                }
            }
            for (int k = 0; k < brains.Length; k++)
            {
                var o = brains[k];
                if (k == self || !o.IsActive) continue;
                float offset = o.DistanceAlong - distance;
                if (offset > trafficLookaheadM || offset < -trafficLookbackM) continue;
                int shift = insets[k] - inset;
                // Two cars exactly side by side in one lane: the later one in the list gives way.
                if (offset == 0f && k > self) offset = -1e-3f;
                inputs.AddVehicle(settings, lane, speed, offset, o.SpeedMs, 2f * half, o.LaneFloat + shift, o.TargetLane + shift);
            }
        }

        /// <summary>Puts a car on the road behind the rider, in the lane nearest to theirs that has room for it.</summary>
        void SpawnOne(IRoadNetwork road, float minSpeed)
        {
            int slot = -1;
            for (int i = 0; i < brains.Length && slot < 0; i++) if (!brains[i].IsActive) slot = i;
            if (road == null || slot < 0) return;
            var b = brains[slot];
            var traffic = GameServices.Get<TrafficManager>();
            float behind = b.SpawnOffsetBehind(rng.NextFloat()) + activeCount * spawnSpacingM;
            for (int attempt = 0; attempt < Mathf.Max(1, spawnAttempts); attempt++, behind += spawnSpacingM)
            {
                float at = riderDistance - behind;
                var s = road.SampleAt(at);
                if (!s.Valid)
                {
                    // The road does not reach that far back (the start of a run): come closer.
                    at = riderDistance - settings.SpawnBehindMinM * 0.5f - attempt * spawnSpacingM;
                    s = road.SampleAt(at);
                    if (!s.Valid) return;
                }
                int count = Mathf.Max(1, s.LaneCount), inset = Carriageway.InsetLanes(road, at);
                float speed = b.SpawnSpeed(minSpeed, riderSpeed, riderDistance - at);
                int near = Mathf.Clamp(Mathf.RoundToInt(riderRoadLane - inset), 0, count - 1);
                for (int k = 0; k < 2 * count; k++)
                {
                    int lane = near + ((k & 1) == 0 ? k / 2 : -(k / 2 + 1));   // near, near - 1, near + 1, near - 2, …
                    if (lane < 0 || lane >= count) continue;
                    var inputs = PursuitInputs.Free(riderDistance, riderSpeed, lane, count, false);
                    SenseTraffic(traffic, at, slot, inset, lane, speed, ref inputs);
                    if (inputs.Here.Blocked) continue;
                    speed = Mathf.Min(speed, b.FollowSpeed(in inputs.Here));
                    b.Reset(at, speed, lane);
                    insets[slot] = inset; lanes[slot] = count;
                    vehicles[slot].Spawn(in s, at, lane, speed);
                    vehicles[slot].SetIntensity(model.Threat);
                    registry?.Register(vehicles[slot]);
                    activeCount++;
                    return;
                }
            }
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
