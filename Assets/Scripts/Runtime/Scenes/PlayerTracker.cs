using NoHesi.Core;
using NoHesi.Core.Scenes;
using NoHesi.Environment;
using UnityEngine;

namespace NoHesi.Scenes
{
    /// <summary>
    /// Follows the player along the road every frame: keeps the road generated ahead, releases it behind, and ends
    /// the run as a crash when the bike falls off the world or stays off the drivable surface for too long
    /// (<see cref="WorldBoundsModel"/>). The drivable surface is the whole paved cross-section of the road: both
    /// carriageways, the median between them and, at an intersection, the cross-street stubs. Moving into an oncoming
    /// lane of a city street or boulevard is riding (design §9.2), not leaving the road. Runs before the RoadNetwork's
    /// own Update so the guarantee is honoured in the same frame.
    /// </summary>
    [DefaultExecutionOrder(-255)]
    public sealed class PlayerTracker : MonoBehaviour
    {
        [Header("Streaming")]
        [Tooltip("Road guaranteed ahead of the player every frame (m).")] public float aheadM = 800f;
        [Tooltip("Road released this far behind the player (m).")] public float behindM = 300f;

        [Header("World bounds")]
        [Tooltip("End the run as a crash when the bike falls below the floor or leaves the road.")] public bool endRunOnFall = true;
        [Tooltip("Altitude below which the bike has fallen off the world (m).")] public float floorY = -50f;
        [Tooltip("Apply the off-road rule (design §2.4: off the surface for more than the grace period).")] public bool offRoadRule = true;
        [Tooltip("Seconds off the drivable surface before the run ends.")] public float offRoadGraceS = 3f;
        [Tooltip("Lateral allowance beyond the outer lane edge on either side of the road (m): the shoulder and the barrier. Past it the bike is over the barrier.")] public float offRoadMarginM = 4f;
        [Tooltip("Height above/below the road surface that counts as off the surface (m).")] public float maxHeightAboveRoadM = 6f;
        [Tooltip("Crash severity (0..1) of riding off the road, before the equipped gear takes its share off.")] [Range(0f, 1f)] public float offRoadSeverity = 0.6f;
        [Tooltip("Crash severity (0..1) of falling out of the world, before the equipped gear takes its share off.")] [Range(0f, 1f)] public float fellSeverity = 1f;
        [Tooltip("Toast shown when the bike leaves the world.")] public string fellMessage = "OFF THE ROAD";

        readonly WorldBoundsModel model = new WorldBoundsModel();
        IRoadNetwork road;
        RoadNetwork network;            // the same road when it is the procedural network: gives the full cross-section
        RoadSplineSample crossSection;
        IPlayerMotorcycle player;
        MotorcycleController controller;
        bool raised;

        public WorldBoundsModel Model => model;
        public float PlayerDistance { get; private set; }
        public bool HasRoad => road != null;
        public bool HasPlayer => player != null;
        public bool CrashRaised => raised;
        /// <summary>Signed distance of the player from the road centreline at the last check (m, + = right); the carriageway centre for a road that is not a RoadNetwork.</summary>
        public float OffsetFromCentreline { get; private set; }
        /// <summary>Reach of the drivable surface either side of the centreline at the last check (m, margin not included).</summary>
        public DrivableExtent Drivable { get; private set; }

        void OnEnable() { RunEvents.RunStarted += OnRunStarted; }
        void OnDisable() { RunEvents.RunStarted -= OnRunStarted; }

        void OnRunStarted()
        {
            model.Reset();
            raised = false;
        }

        void ApplyTuning()
        {
            model.FloorY = floorY;
            model.OffRoadGraceS = offRoadGraceS;
            model.OffRoadMarginM = offRoadMarginM;
            model.MaxHeightAboveRoadM = maxHeightAboveRoadM;
        }

        void Update()
        {
            if (road == null)
            {
                road = GameServices.Road;
                network = road as RoadNetwork;
            }
            if (player == null)
            {
                player = GameServices.Player;
                controller = player as MotorcycleController;
            }
            if (player == null || player.Transform == null) return;
            Vector3 pos = player.Transform.position;
            RoadSample s = default;
            if (road != null)
            {
                s = road.Sample(pos);
                if (s.Valid)
                {
                    PlayerDistance = s.DistanceAlong;
                    road.EnsureGenerated(s.DistanceAlong + aheadM);
                    road.ReleaseBefore(s.DistanceAlong - behindM);
                }
            }
            if (!endRunOnFall || raised || player.IsCrashed) return;
            ApplyTuning();
            WorldBoundsModel.Verdict verdict;
            if (offRoadRule && road != null)
            {
                float height = s.Valid ? Vector3.Dot(pos - s.Center, s.Up.sqrMagnitude > 0.5f ? s.Up : Vector3.up) : 0f;
                float offset = s.LateralOffset;
                DrivableExtent extent;
                var spline = network != null ? network.Spline : null;
                if (s.Valid && spline != null && spline.SampleAt(s.DistanceAlong, ref crossSection))
                {
                    // RoadSample.LateralOffset is measured from the centre of the player's carriageway; the road is
                    // mirrored about its centreline, so that is what the limits are taken from.
                    int seg = crossSection.SegmentIndex;
                    offset = s.LateralOffset + crossSection.CenterOffset;
                    var profile = network.profile;
                    extent = WorldBoundsModel.Drivable(crossSection.OuterEdge, spline.PlanOf(seg), spline.SegmentLength(seg), s.DistanceAlong - spline.SegmentStart(seg),
                        profile.shoulderWidth, profile.crossStreetWidthM, profile.crossStreetLengthM);
                }
                else
                {
                    // A road that only reports its carriageway: symmetric about the carriageway centre.
                    float halfWidth = s.Valid ? Mathf.Max(1, s.LaneCount) * s.LaneWidth * 0.5f : 0f;
                    extent = new DrivableExtent { LeftM = halfWidth, RightM = halfWidth };
                }
                OffsetFromCentreline = offset;
                Drivable = extent;
                verdict = model.Step(Time.deltaTime, pos.y, s.Valid, offset, extent.LeftM, extent.RightM, height);
            }
            else verdict = model.Step(Time.deltaTime, pos.y, true, 0f, 1f, 0f);
            if (verdict != WorldBoundsModel.Verdict.None) RaiseCrash(verdict);
        }

        void RaiseCrash(WorldBoundsModel.Verdict verdict)
        {
            raised = true;
            var t = player.Telemetry;
            var info = new CrashInfo
            {
                Cause = CrashCause.Fall,
                SpeedMs = player.Velocity.magnitude,
                ImpulseNs = 0f,
                ImpactAngleDeg = 90f,
                LeanDeg = t.LeanDeg,
                PitchDeg = t.PitchDeg,
                WasWheelie = t.WheelieActive,
                // Whoever announces a crash puts the gear protection into the severity (the crash system keeps the number as it is).
                Severity = CrashSeverity.ApplyProtection(verdict == WorldBoundsModel.Verdict.Fell ? fellSeverity : offRoadSeverity, CrashSystem.GearProtection01()),
                ObjectTag = CrashInfo.WorldBoundsTag
            };
            RunEvents.RaiseCrashed(info);
            if (controller != null && !controller.IsCrashed) controller.SetCrashed(true);
            if (!string.IsNullOrEmpty(fellMessage) && !Police.RunDirector.RunIsOver) RunEvents.RaiseNotification(fellMessage);
        }
    }
}
