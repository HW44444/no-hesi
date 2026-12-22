using System.Collections.Generic;

namespace NoHesi.Core.Scenes
{
    /// <summary>Layout of the dedicated physics test track (design.md §16): a long flat straight followed by a constant-radius loop and a tail straight, with a flat skid pad beside the straight.</summary>
    public sealed class PhysicsTestTrackSettings
    {
        /// <summary>Flat straight from distance 0 to the loop (m).</summary>
        public float StraightLengthM = 3000f;
        /// <summary>Road that exists behind the start pose (must match RoadNetwork.startBehindM).</summary>
        public float StartBehindM = 150f;
        /// <summary>
        /// The straight is planned as pieces of this length (m, whole metres; 0 = one piece). Each piece is its own
        /// road segment, so the RoadNetwork builds only the pieces near the start pose at once, streams the rest and
        /// can cull them separately.
        /// </summary>
        public float StraightPieceM = 500f;
        /// <summary>Radius of the loop section (m). Raised to the curvature cap when smaller: 408 m at the road's own limits (216 km/h, 42° of lean).</summary>
        public float LoopRadiusM = 410f;
        /// <summary>
        /// Total turn of the loop (deg, positive = right), clamped to ±<see cref="PhysicsTestTrack.MaxLoopTurnDeg"/>:
        /// past a half turn the tail heads back towards the main straight and would cross it at grade.
        /// </summary>
        public float LoopTurnDeg = 180f;
        /// <summary>Straight after the loop (m).</summary>
        public float TailStraightM = 600f;
        /// <summary>Lanes in the direction of travel (1..4).</summary>
        public int Lanes = 3;
        /// <summary>Fraction of the curve over which the spline eases curvature in and out (must match RoadNetwork.curveEaseFraction).</summary>
        public float CurveEaseFraction = 0.25f;
        /// <summary>Design speed used for the curvature cap (m/s).</summary>
        public float DesignSpeedMs = 60f;
        /// <summary>Maximum lean used for the curvature cap (deg); the bootstrap passes the road layout's own limit, which this default equals.</summary>
        public float MaxLeanDeg = 42f;
        /// <summary>Speed hint stored on the straights (m/s).</summary>
        public float SpeedHintMs = 60f;
        /// <summary>Edge length of the square skid pad the steering scenarios run on (m).</summary>
        public float SkidPadSizeM = 600f;
        /// <summary>Gap between the outer edge of the road's cross-section (verge included) and the skid pad (m).</summary>
        public float SkidPadGapM = 30f;
    }

    /// <summary>
    /// The flat open area beside the main straight, in the track's world frame (distance 0 at the origin, the straight
    /// along +Z, +X to its right). The steering scenarios start at (<see cref="StartX"/>, <see cref="StartZ"/>) heading +Z
    /// and steer right, so the start pose sits near the pad's −X edge with most of the pad ahead of it and to its right.
    /// </summary>
    public struct SkidPadLayout
    {
        public float CenterX, CenterZ;
        public float SizeXM, SizeZM;
        public float StartX, StartZ;

        public float MinX => CenterX - SizeXM * 0.5f;
        public float MaxX => CenterX + SizeXM * 0.5f;
        public float MinZ => CenterZ - SizeZM * 0.5f;
        public float MaxZ => CenterZ + SizeZM * 0.5f;

        public bool Contains(float x, float z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;

        /// <summary>Distance from a point to the nearest pad edge (m): positive inside, negative outside.</summary>
        public float EdgeDistanceM(float x, float z)
        {
            float dx = MathUtil.Min(x - MinX, MaxX - x);
            float dz = MathUtil.Min(z - MinZ, MaxZ - z);
            if (dx >= 0f && dz >= 0f) return MathUtil.Min(dx, dz);
            float ox = dx < 0f ? -dx : 0f, oz = dz < 0f ? -dz : 0f;
            return -MathUtil.Sqrt(ox * ox + oz * oz);
        }
    }

    /// <summary>
    /// Builds the injected RoadNetwork plan for the physics test scene and answers where its sections are.
    /// The spline eases curvature linearly over the first and last CurveEaseFraction of a curve, so the mean
    /// curvature is K·(1 − ease): the loop length is chosen so the total turn equals the (clamped) LoopTurnDeg and
    /// the middle (1 − 2·ease) of the loop is at exactly the requested radius.
    /// </summary>
    public static class PhysicsTestTrack
    {
        /// <summary>Largest loop turn (deg): a half turn. The tail then runs parallel to the main straight, two radii away.</summary>
        public const float MaxLoopTurnDeg = 180f;
        /// <summary>Shortest straight piece (m): a remainder below this is merged into the piece before it.</summary>
        public const float MinStraightPieceM = 50f;
        /// <summary>Start pose of the skid pad as a fraction of its width from the −X edge.</summary>
        public const float SkidPadStartXFraction = 0.15f;
        /// <summary>Start pose of the skid pad as a fraction of its length from the −Z edge.</summary>
        public const float SkidPadStartZFraction = 0.3f;

        public static float CurvatureCap(PhysicsTestTrackSettings s)
            => RoadLayoutGenerator.MaxSafeCurvature(MathUtil.Max(1f, s.DesignSpeedMs), MathUtil.Clamp(s.MaxLeanDeg, 5f, 80f));

        /// <summary>Loop radius after clamping to the curvature cap (m).</summary>
        public static float EffectiveRadiusM(PhysicsTestTrackSettings s)
        {
            float cap = CurvatureCap(s);
            float minRadius = cap > 0f ? 1f / cap : 1f;
            return MathUtil.Max(MathUtil.Max(10f, s.LoopRadiusM), minRadius);
        }

        /// <summary>Loop turn after clamping to ±<see cref="MaxLoopTurnDeg"/> (deg, + right).</summary>
        public static float EffectiveTurnDeg(PhysicsTestTrackSettings s) => MathUtil.Clamp(s.LoopTurnDeg, -MaxLoopTurnDeg, MaxLoopTurnDeg);

        /// <summary>Curvature of the loop (1/m, + right).</summary>
        public static float LoopCurvature(PhysicsTestTrackSettings s)
        {
            float k = 1f / EffectiveRadiusM(s);
            return s.LoopTurnDeg < 0f ? -k : k;
        }

        /// <summary>Mean curvature over the eased curve as a fraction of the peak.</summary>
        public static float MeanCurvatureFraction(PhysicsTestTrackSettings s) => 1f - MathUtil.Clamp(s.CurveEaseFraction, 0f, 0.5f);

        /// <summary>Length of the loop segment so the total turn equals the clamped LoopTurnDeg (m).</summary>
        public static float LoopLengthM(PhysicsTestTrackSettings s)
        {
            float turnRad = MathUtil.Abs(EffectiveTurnDeg(s)) * MathUtil.Deg2Rad;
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

        /// <summary>Length of the main straight including the road behind the start pose (m).</summary>
        public static float StraightTotalM(PhysicsTestTrackSettings s) => MathUtil.Max(0f, s.StartBehindM) + LoopStartM(s);

        /// <summary>Length of a full straight piece in whole metres (the spline rounds a segment to its step, so a fractional piece would shift the loop); 0 = the straight is one piece.</summary>
        public static float StraightPieceLengthM(PhysicsTestTrackSettings s)
            => s.StraightPieceM > 0f ? MathUtil.Max(MinStraightPieceM, MathUtil.Floor(s.StraightPieceM)) : 0f;

        /// <summary>Number of plan segments the main straight is split into (= plan index of the loop).</summary>
        public static int StraightPieceCount(PhysicsTestTrackSettings s)
        {
            float piece = StraightPieceLengthM(s);
            if (piece <= 0f) return 1;
            float remaining = StraightTotalM(s);
            int n = 1;
            while (remaining > piece + MinStraightPieceM) { remaining -= piece; n++; }
            return n;
        }

        /// <summary>Builds the plan into <paramref name="into"/> (cleared first; allocated when null): the straight pieces, the loop, the tail.</summary>
        public static List<RoadSegmentPlan> Build(PhysicsTestTrackSettings s, List<RoadSegmentPlan> into = null)
        {
            if (s == null) s = new PhysicsTestTrackSettings();
            if (into == null) into = new List<RoadSegmentPlan>(StraightPieceCount(s) + 2);
            into.Clear();
            int lanes = MathUtil.Clamp(s.Lanes, 1, 4);
            float hint = MathUtil.Max(5f, s.SpeedHintMs);
            float piece = StraightPieceLengthM(s);
            float remaining = StraightTotalM(s);
            if (piece > 0f)
            {
                while (remaining > piece + MinStraightPieceM)
                {
                    into.Add(RoadSegmentPlan.Straight(piece, lanes, hint));
                    remaining -= piece;
                }
            }
            into.Add(RoadSegmentPlan.Straight(remaining, lanes, hint));
            into.Add(RoadSegmentPlan.Curve(LoopLengthM(s), LoopCurvature(s), lanes, hint));
            into.Add(RoadSegmentPlan.Straight(MathUtil.Max(20f, s.TailStraightM), lanes, hint));
            return into;
        }

        /// <summary>
        /// Where the skid pad lies. <paramref name="roadHalfWidthM"/> is the distance from the road's centreline (the
        /// middle of the median) to the outer edge of everything the road builds on one side: median, lanes, shoulder,
        /// barrier and verge. The pad is on the side the loop turns away from (a right-hand loop puts it on the left),
        /// so neither the loop nor the tail comes near it, and it starts level with the start pose.
        /// </summary>
        public static SkidPadLayout SkidPad(PhysicsTestTrackSettings s, float roadHalfWidthM)
        {
            if (s == null) s = new PhysicsTestTrackSettings();
            float size = MathUtil.Max(100f, s.SkidPadSizeM);
            float gap = MathUtil.Max(0f, s.SkidPadGapM);
            float side = s.LoopTurnDeg >= 0f ? -1f : 1f;
            var pad = new SkidPadLayout
            {
                SizeXM = size,
                SizeZM = size,
                CenterX = side * (MathUtil.Max(0f, roadHalfWidthM) + gap + size * 0.5f),
                CenterZ = size * 0.5f
            };
            pad.StartX = pad.MinX + size * SkidPadStartXFraction;
            pad.StartZ = pad.MinZ + size * SkidPadStartZFraction;
            return pad;
        }
    }
}
