using NoHesi.Core;
using NoHesi.Core.Traffic;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>
    /// Watches the player's bike against every active traffic vehicle with an oriented-box test in the
    /// vehicle's road frame (vehicle box vs bike width) and credits near misses through the Core
    /// <see cref="NearMissTracker"/>, the lean of the bike included: a pass with lateral gap under 0.9 m at closing speed over 8 m/s,
    /// without contact, pays once per vehicle (cooldown) with the Economy formula and raises RunEvents.NearMiss.
    /// </summary>
    public sealed class NearMissDetector : MonoBehaviour
    {
        [Header("Rules")]
        public ProximityTuning rules = new ProximityTuning();
        [Tooltip("Vehicles further than this from the bike are not tested (m).")] public float checkRadiusM = 40f;
        [Tooltip("Half length of the bike for the alongside test (m).")] public float bikeHalfLengthM = 1.05f;
        [Tooltip("Height of the handlebars and the rider's shoulders above the road (m): with the bike leaned over, this is what comes closest to a car, up to the car's own height.")] public float bikeBarHeightM = 1.1f;
        [Tooltip("Vehicles more than this far above/below the bike (overpasses) are ignored (m).")] public float maxHeightDifferenceM = 3f;
        [Tooltip("A physical contact within this many seconds voids the encounter (s).")] public float contactMemoryS = 0.5f;
        [Tooltip("Encounter slots (simultaneous vehicles alongside).")] public int trackerCapacity = 48;

        [Header("Startle (design §9.3)")]
        [Tooltip("Buzzed drivers may startle: a 30 % chance (BrainTuning.startleChance) of a 0.2 s brake tap; WorldAudio honks on the near-miss event.")] public bool startleDrivers = true;
        [Tooltip("Lateral gap below which a pass startles the driver (m). Design: 0.5.")] public float startleGapM = 0.5f;
        [Tooltip("Relative speed above which a pass startles the driver (m/s). Design: 40 km/h.")] public float startleRelativeSpeedMs = 40f / 3.6f;

        NearMissTracker tracker;
        ProximitySettings settings;
        TrafficManager manager;

        public int Count { get; private set; }
        public long TotalReward { get; private set; }
        public NearMissInfo LastInfo { get; private set; }
        public NearMissTracker Tracker => tracker;
        /// <summary>Drivers that actually startled (brake tap) this run.</summary>
        public int Startles { get; private set; }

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
            Count = 0; TotalReward = 0; Startles = 0;
            TrafficRewards.ResetCombo();
        }

        void Start()
        {
            ResolveManager();
        }

        void ResolveManager()
        {
            if (manager != null) return;
            manager = GameServices.Get<TrafficManager>();
            if (manager == null) manager = FindFirstObjectByType<TrafficManager>();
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
                v.LocalOffsetOf(bikePos, out _, out float longitudinal);
                bool alongside = Mathf.Abs(longitudinal) < v.Archetype.HalfLength + bikeHalfLengthM && Mathf.Abs(delta.y) < maxHeightDifferenceM;
                float gap = v.SideGapTo(bikePos, player.Transform.up, bikeHalfWidth, bikeBarHeightM);
                float closing = Mathf.Abs(Vector3.Dot(bikeVel - v.Velocity, v.Forward));
                bool contact = crashed || now - v.LastPlayerContactTime < contactMemoryS;
                // Startle: the brain rolls its chance once per pass (cooldown), so calling every step while alongside is fine.
                if (startleDrivers && alongside && !contact && gap < startleGapM && closing > startleRelativeSpeedMs && v.Brain.Startle()) Startles++;
                if (tracker.Update(v.Id, alongside, gap, closing, contact, now, out var info))
                {
                    info.PlayerSpeedMs = bikeVel.magnitude;
                    info.VehicleType = v.Archetype.Name;
                    info.VehicleId = v.Id;
                    info.SideSign = Vector3.Dot(delta, Vector3.Cross(player.Transform.forward, Vector3.up)) >= 0f ? 1f : -1f;   // delta points from the vehicle to the bike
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
