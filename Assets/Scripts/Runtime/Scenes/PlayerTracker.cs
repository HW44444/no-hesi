using NoHesi.Core;
using NoHesi.Core.Scenes;
using UnityEngine;

namespace NoHesi.Scenes
{
    /// <summary>
    /// Follows the player along the road every frame: keeps the road generated ahead, releases it behind, and ends
    /// the run as a crash when the bike falls off the world or stays off the drivable surface for too long
    /// (<see cref="WorldBoundsModel"/>). Runs before the RoadNetwork's own Update so the guarantee is honoured in the same frame.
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
        [Tooltip("Seconds off the carriageway before the run ends.")] public float offRoadGraceS = 3f;
        [Tooltip("Lateral allowance beyond the carriageway half width (m).")] public float offRoadMarginM = 4f;
        [Tooltip("Height above/below the road surface that counts as off the surface (m).")] public float maxHeightAboveRoadM = 6f;
        [Tooltip("Toast shown when the bike leaves the world.")] public string fellMessage = "OFF THE ROAD";

        readonly WorldBoundsModel model = new WorldBoundsModel();
        IRoadNetwork road;
        IPlayerMotorcycle player;
        MotorcycleController controller;
        bool raised;

        public WorldBoundsModel Model => model;
        public float PlayerDistance { get; private set; }
        public bool HasRoad => road != null;
        public bool HasPlayer => player != null;
        public bool CrashRaised => raised;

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
            if (road == null) road = GameServices.Road;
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
                float halfWidth = s.Valid ? Mathf.Max(1, s.LaneCount) * s.LaneWidth * 0.5f : 0f;
                float height = s.Valid ? Vector3.Dot(pos - s.Center, s.Up.sqrMagnitude > 0.5f ? s.Up : Vector3.up) : 0f;
                verdict = model.Step(Time.deltaTime, pos.y, s.Valid, s.LateralOffset, halfWidth, height);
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
                Severity = verdict == WorldBoundsModel.Verdict.Fell ? 1f : 0.6f,
                ObjectTag = "World"
            };
            RunEvents.RaiseCrashed(info);
            if (controller != null && !controller.IsCrashed) controller.SetCrashed(true);
            if (!string.IsNullOrEmpty(fellMessage)) RunEvents.RaiseNotification(fellMessage);
        }
    }
}
