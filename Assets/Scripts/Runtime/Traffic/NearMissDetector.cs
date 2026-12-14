using NoHesi.Core;
using NoHesi.Core.Traffic;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>
    /// Watches the player's bike against every active traffic vehicle with an oriented-box test in the
    /// vehicle's road frame (vehicle box vs bike width) and credits near misses through the Core
    /// <see cref="NearMissTracker"/>: a pass with lateral gap under 0.9 m at closing speed over 8 m/s,
    /// without contact, pays once per vehicle (cooldown) with the Economy formula and raises RunEvents.NearMiss.
    /// </summary>
    public sealed class NearMissDetector : MonoBehaviour
    {
        [Header("Rules")]
        public ProximityTuning rules = new ProximityTuning();
        [Tooltip("Vehicles further than this from the bike are not tested (m).")] public float checkRadiusM = 40f;
        [Tooltip("Half length of the bike for the alongside test (m).")] public float bikeHalfLengthM = 1.05f;
        [Tooltip("Vehicles more than this far above/below the bike (overpasses) are ignored (m).")] public float maxHeightDifferenceM = 3f;
        [Tooltip("A physical contact within this many seconds voids the encounter (s).")] public float contactMemoryS = 0.5f;
        [Tooltip("Encounter slots (simultaneous vehicles alongside).")] public int trackerCapacity = 48;

        NearMissTracker tracker;
        ProximitySettings settings;
        TrafficManager manager;

        public int Count { get; private set; }
        public long TotalReward { get; private set; }
        public NearMissInfo LastInfo { get; private set; }
        public NearMissTracker Tracker => tracker;

        void Awake()
        {
            settings = rules.ToSettings();
            tracker = new NearMissTracker(settings, Mathf.Max(4, trackerCapacity));
        }

        void OnEnable()
        {
            RunEvents.RunStarted += OnRunStarted;
        }

        void OnDisable()
        {
            RunEvents.RunStarted -= OnRunStarted;
        }

        void OnRunStarted()
        {
            tracker.Reset();
            Count = 0; TotalReward = 0;
        }

        void Start()
        {
            ResolveManager();
        }

        void ResolveManager()
        {
            if (manager != null) return;
            manager = GameServices.Get<TrafficManager>();
            if (manager == null) manager = FindObjectOfType<TrafficManager>();
        }

        void FixedUpdate()
        {
            ResolveManager();
            if (manager == null || !GameServices.TryGet<IPlayerMotorcycle>(out var player) || player.Transform == null) return;
            float now = Time.time;
            tracker.Tick(now);
            Vector3 bikePos = player.Body != null ? player.Body.position : player.Transform.position;
            Vector3 bikeVel = player.Velocity;
            float bikeHalfWidth = settings.BikeWidthM * 0.5f;
            bool crashed = player.IsCrashed;
            bool wheelie = player.Telemetry.WheelieActive;
            float radiusSq = checkRadiusM * checkRadiusM;
            var vehicles = manager.Active;
            for (int i = 0; i < vehicles.Count; i++)
            {
                var v = vehicles[i];
                if (!v.IsActive) continue;
                Vector3 delta = bikePos - v.Body.position;
                if (delta.sqrMagnitude > radiusSq) continue;
                v.LocalOffsetOf(bikePos, out float lateral, out float longitudinal);
                bool alongside = Mathf.Abs(longitudinal) < v.Archetype.HalfLength + bikeHalfLengthM && Mathf.Abs(delta.y) < maxHeightDifferenceM;
                float gap = Mathf.Abs(lateral) - v.Archetype.HalfWidth - bikeHalfWidth;
                float closing = Mathf.Abs(Vector3.Dot(bikeVel - v.Velocity, v.Forward));
                bool contact = crashed || now - v.LastPlayerContactTime < contactMemoryS;
                if (tracker.Update(v.Id, alongside, gap, closing, contact, now, out var info))
                {
                    info.PlayerSpeedMs = bikeVel.magnitude;
                    info.VehicleType = v.Archetype.Name;
                    TrafficRewards.NearMissReward(ref info, now, wheelie);
                    Count++;
                    TotalReward += info.Reward;
                    LastInfo = info;
                    RunEvents.RaiseNearMiss(info);
                }
            }
        }
    }
}
