using NoHesi.Core;
using NoHesi.Core.Traffic;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>
    /// Detects the bike riding between two vehicles in adjacent lanes: each step it finds the nearest
    /// vehicle alongside on the left and on the right (road frame, box edges vs bike width, lean included),
    /// feeds the Core <see cref="LaneSplitTracker"/> and, when the two vehicles overlap lengthwise by at least
    /// 1 m and both lateral gaps stayed under 1.4 m for at least 4 m of travel, pays the pair once with the
    /// Economy formula and raises RunEvents.LaneSplit.
    /// </summary>
    public sealed class LaneSplitDetector : MonoBehaviour
    {
        [Header("Rules")]
        public ProximityTuning rules = new ProximityTuning();
        [Tooltip("Vehicles further than this from the bike are not tested (m).")] public float checkRadiusM = 30f;
        [Tooltip("Half length of the bike for the alongside test (m).")] public float bikeHalfLengthM = 1.05f;
        [Tooltip("Height of the handlebars and the rider's shoulders above the road (m): with the bike leaned over, this is what comes closest to a car, up to the car's own height.")] public float bikeBarHeightM = 1.1f;
        [Tooltip("Vehicles more than this far above/below the bike are ignored (m).")] public float maxHeightDifferenceM = 3f;
        [Tooltip("Remembered vehicle pairs for the per-pair cooldown.")] public int pairCapacity = 16;

        LaneSplitTracker tracker;
        ProximitySettings settings;
        TrafficManager manager;

        public int Count { get; private set; }
        public long TotalReward { get; private set; }
        public LaneSplitInfo LastInfo { get; private set; }
        public LaneSplitTracker Tracker => tracker;
        /// <summary>True while the bike is currently between two vehicles (HUD hint).</summary>
        public bool Splitting => tracker != null && tracker.Active;

        void Awake()
        {
            settings = rules.ToSettings();
            tracker = new LaneSplitTracker(settings, Mathf.Max(2, pairCapacity));
        }

        void OnEnable() { RunEvents.RunStarted += OnRunStarted; }
        void OnDisable() { RunEvents.RunStarted -= OnRunStarted; }

        void OnRunStarted()
        {
            tracker.Reset();
            Count = 0; TotalReward = 0;
            TrafficRewards.ResetCombo();
        }

        void Start() { ResolveManager(); }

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
            float now = Time.time, dt = Time.fixedDeltaTime;
            Vector3 bikePos = player.Body != null ? player.Body.position : player.Transform.position;
            Vector3 bikeVel = player.Velocity;
            float bikeSpeed = bikeVel.magnitude;
            Vector3 right = player.Transform.right, forward = MotorcycleController.HeadingOf(player.Transform);   // along the ground, whatever the pitch
            var road = GameServices.Road;
            if (road != null)
            {
                var s = road.Sample(bikePos);
                if (s.Valid) { right = s.Right; forward = s.Forward; }
            }
            float bikeHalfWidth = settings.BikeWidthM * 0.5f;
            float radiusSq = checkRadiusM * checkRadiusM;

            int leftId = -1, rightId = -1;
            float leftGap = float.PositiveInfinity, rightGap = float.PositiveInfinity, leftSpeed = 0f, rightSpeed = 0f;
            float leftFront = 0f, leftRear = 0f, rightFront = 0f, rightRear = 0f;   // along the road, from the bike
            var vehicles = manager.Active;
            for (int i = 0; i < vehicles.Count; i++)
            {
                var v = vehicles[i];
                if (!v.IsActive) continue;
                Vector3 delta = v.Body.position - bikePos;
                if (delta.sqrMagnitude > radiusSq || Mathf.Abs(delta.y) > maxHeightDifferenceM) continue;
                v.LocalOffsetOf(bikePos, out _, out float longitudinal);
                if (Mathf.Abs(longitudinal) >= v.Archetype.HalfLength + bikeHalfLengthM) continue;
                float lateral = Vector3.Dot(delta, right);   // + = vehicle to the right of the bike
                float gap = v.SideGapTo(bikePos, player.Transform.up, bikeHalfWidth, bikeBarHeightM);
                float along = Vector3.Dot(delta, forward), front = along + v.Archetype.HalfLength, rear = along - v.Archetype.HalfLength;
                if (lateral < 0f) { if (gap < leftGap) { leftGap = gap; leftId = v.Id; leftSpeed = v.SpeedMs; leftFront = front; leftRear = rear; } }
                else { if (gap < rightGap) { rightGap = gap; rightId = v.Id; rightSpeed = v.SpeedMs; rightFront = front; rightRear = rear; } }
            }
            // Two staggered vehicles with a hole between them are a slalom, not a gap to split.
            bool between = leftId >= 0 && rightId >= 0 && ProximityRules.LongitudinalOverlap(leftFront, leftRear, rightFront, rightRear) >= settings.LaneSplitMinOverlapM;
            float slower = Mathf.Min(leftSpeed, rightSpeed);
            float travel = Mathf.Max(0f, Vector3.Dot(bikeVel, forward)) * dt;     // along the road: the pitched-up body axis reads short in a wheelie
            if (tracker.Update(between, leftId, rightId, leftGap, rightGap, bikeSpeed, slower, travel, now, out var info) && !player.IsCrashed)
            {
                TrafficRewards.LaneSplitReward(ref info, now);
                Count++;
                TotalReward += info.Reward;
                LastInfo = info;
                RunEvents.RaiseLaneSplit(info);
            }
        }
    }
}
