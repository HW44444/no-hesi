using System.Collections.Generic;

namespace NoHesi.Core.Scenes
{
    /// <summary>Layout of the dedicated physics test track (design.md §16): a long flat straight followed by a constant-radius loop and a tail straight.</summary>
    public sealed class PhysicsTestTrackSettings
    {
        /// <summary>Flat straight from distance 0 to the loop (m).</summary>
        public float StraightLengthM = 3000f;
        /// <summary>Road that exists behind the start pose (must match RoadNetwork.startBehindM).</summary>
        public float StartBehindM = 150f;
        /// <summary>Radius of the loop section (m). Clamped so the curvature stays under the lean-limit cap.</summary>
        public float LoopRadiusM = 320f;
        /// <summary>Total turn of the loop (deg, positive = right).</summary>
        public float LoopTurnDeg = 270f;
        /// <summary>Straight after the loop (m).</summary>
        public float TailStraightM = 600f;
        /// <summary>Lanes in the direction of travel (1..4).</summary>
        public int Lanes = 3;
        /// <summary>Fraction of the curve over which the spline eases curvature in and out (must match RoadNetwork.curveEaseFraction).</summary>
        public float CurveEaseFraction = 0.25f;
        /// <summary>Design speed used for the curvature cap (m/s).</summary>
        public float DesignSpeedMs = 60f;
        /// <summary>Maximum lean used for the curvature cap (deg).</summary>
        public float MaxLeanDeg = 50f;
        /// <summary>Speed hint stored on the straights (m/s).</summary>
        public float SpeedHintMs = 60f;
    }

    /// <summary>
    /// Builds the injected RoadNetwork plan for the physics test scene and answers where its sections are.
    /// The spline eases curvature linearly over the first and last CurveEaseFraction of a curve, so the mean
    /// curvature is K·(1 − ease): the loop length is chosen so the total turn equals LoopTurnDeg and the middle
    /// (1 − 2·ease) of the loop is at exactly the requested radius.
    /// </summary>
    public static class PhysicsTestTrack
    {
        public static float CurvatureCap(PhysicsTestTrackSettings s)
            => RoadLayoutGenerator.MaxSafeCurvature(MathUtil.Max(1f, s.DesignSpeedMs), MathUtil.Clamp(s.MaxLeanDeg, 5f, 80f));

        /// <summary>Loop radius after clamping to the curvature cap (m).</summary>
        public static float EffectiveRadiusM(PhysicsTestTrackSettings s)
        {
            float cap = CurvatureCap(s);
            float minRadius = cap > 0f ? 1f / cap : 1f;
            return MathUtil.Max(MathUtil.Max(10f, s.LoopRadiusM), minRadius);
        }

        /// <summary>Curvature of the loop (1/m, + right).</summary>
        public static float LoopCurvature(PhysicsTestTrackSettings s)
        {
            float k = 1f / EffectiveRadiusM(s);
            return s.LoopTurnDeg < 0f ? -k : k;
        }

        /// <summary>Mean curvature over the eased curve as a fraction of the peak.</summary>
        public static float MeanCurvatureFraction(PhysicsTestTrackSettings s) => 1f - MathUtil.Clamp(s.CurveEaseFraction, 0f, 0.5f);

        /// <summary>Length of the loop segment so the total turn equals LoopTurnDeg (m).</summary>
        public static float LoopLengthM(PhysicsTestTrackSettings s)
        {
            float turnRad = MathUtil.Abs(s.LoopTurnDeg) * MathUtil.Deg2Rad;
            if (turnRad < 1e-4f) return 20f;
            float mean = MeanCurvatureFraction(s);
            if (mean < 0.05f) mean = 0.05f;
            return MathUtil.Max(20f, turnRad * EffectiveRadiusM(s) / mean);
        }

        /// <summary>Distance along the road where the loop starts (= end of the straight).</summary>
        public static float LoopStartM(PhysicsTestTrackSettings s) => MathUtil.Max(20f, s.StraightLengthM);
        public static float LoopEndM(PhysicsTestTrackSettings s) => LoopStartM(s) + LoopLengthM(s);
        /// <summary>Distance along the road where the planned track ends (the generator continues procedurally after it).</summary>
        public static float EndM(PhysicsTestTrackSettings s) => LoopEndM(s) + MathUtil.Max(20f, s.TailStraightM);
        /// <summary>Total planned road length including the part behind the start.</summary>
        public static float TotalLengthM(PhysicsTestTrackSettings s) => EndM(s) + MathUtil.Max(0f, s.StartBehindM);

        /// <summary>Builds the plan into <paramref name="into"/> (cleared first; allocated when null).</summary>
        public static List<RoadSegmentPlan> Build(PhysicsTestTrackSettings s, List<RoadSegmentPlan> into = null)
        {
            if (s == null) s = new PhysicsTestTrackSettings();
            if (into == null) into = new List<RoadSegmentPlan>(3);
            into.Clear();
            int lanes = MathUtil.Clamp(s.Lanes, 1, 4);
            float hint = MathUtil.Max(5f, s.SpeedHintMs);
            into.Add(RoadSegmentPlan.Straight(MathUtil.Max(0f, s.StartBehindM) + LoopStartM(s), lanes, hint));
            into.Add(RoadSegmentPlan.Curve(LoopLengthM(s), LoopCurvature(s), lanes, hint));
            into.Add(RoadSegmentPlan.Straight(MathUtil.Max(20f, s.TailStraightM), lanes, hint));
            return into;
        }
    }
}
