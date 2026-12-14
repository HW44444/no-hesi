using System;
using System.Collections.Generic;

namespace NoHesi.Core
{
    /// <summary>Tunables of the layout generator. All distances in metres, grades in degrees.</summary>
    [Serializable]
    public sealed class RoadLayoutSettings
    {
        public float FirstSegmentLengthM = 450f;
        public int StartLanes = 3;
        public float MinLaneDropSpacingM = 400f;
        public float LaneDropsPerKmAtMinDifficulty = 0.15f;
        public float LaneDropsPerKmAtMaxDifficulty = 0.6f;
        public float LowLaneProbabilityAtMin = 0.2f;
        public float LowLaneProbabilityAtMax = 0.55f;
        /// <summary>Speed used for the lean-angle curvature cap.</summary>
        public float DesignSpeedMs = 60f;
        /// <summary>Lean angle the bike must never need at the design speed.</summary>
        public float MaxLeanDeg = 50f;
        /// <summary>Fraction of the safe curvature cap used at difficulty 0 (curves get tighter with difficulty).</summary>
        public float CurvatureFractionAtMin = 0.35f;
        public float CurvatureFractionAtMax = 1.0f;
        public float MaxCurveTurnDeg = 110f;
        public float StraightMinM = 200f, StraightMaxM = 500f;
        public float CurveMinM = 250f, CurveMaxM = 600f;
        public float SCurveMinM = 400f, SCurveMaxM = 700f;
        public float HillMinM = 300f, HillMaxM = 500f;
        public float HillGradeMinDeg = 3f, HillGradeMaxDeg = 7f;
        public float LaneDropMinM = 240f, LaneDropMaxM = 320f;
        public float LaneGainMinM = 200f, LaneGainMaxM = 280f;
        public float TunnelMinM = 300f, TunnelMaxM = 600f;
        public float BridgeMinM = 400f, BridgeMaxM = 800f;
        public float BridgeHeightMinM = 8f, BridgeHeightMaxM = 14f;
        public float OverpassMinM = 300f, OverpassMaxM = 500f;
        public float OverpassHeightMinM = 6f, OverpassHeightMaxM = 10f;
        /// <summary>Tunnels and bridges are limited to this many lanes per direction.</summary>
        public int MaxLanesInTunnelOrBridge = 3;
        /// <summary>Dips are only generated while the road stays at least this high above the start level (keeps it above the sea plane).</summary>
        public float MinGroundElevationM = 3f;
        /// <summary>Hills are only generated while the road stays below this height above the start level.</summary>
        public float MaxGroundElevationM = 120f;
        public float StraightSpeedHintMs = 50f;
        public float ComfortLeanDeg = 35f;
    }

    /// <summary>
    /// Seeded generator of the road plan. Produces segments in order; the plan is cached so
    /// GetNext(i) for an already generated index returns the same record. A plan can be injected
    /// with SetPlan for tests and test scenes; generation continues procedurally after it.
    /// </summary>
    public sealed class RoadLayoutGenerator
    {
        readonly List<RoadSegmentPlan> plans = new List<RoadSegmentPlan>(256);
        readonly List<float> starts = new List<float>(256);
        Random rng;
        int seed;
        float cumulativeLength;
        float lastLaneDropEnd = float.NegativeInfinity;
        float dropDebt;
        int targetLanes;
        int leftInset;   // closed lanes between the median and the inner edge (grows with Left drops)
        float groundElevation;   // net height of the road above the start level after the last segment

        public RoadLayoutSettings Settings { get; }
        public int Seed => seed;
        public int Count => plans.Count;
        public IReadOnlyList<RoadSegmentPlan> Plans => plans;

        public RoadLayoutGenerator(int seed, RoadLayoutSettings settings = null)
        {
            Settings = settings ?? new RoadLayoutSettings();
            Reset(seed);
        }

        /// <summary>Clears the plan and restarts the random sequence from the seed.</summary>
        public void Reset(int newSeed)
        {
            seed = newSeed;
            rng = new Random(newSeed);
            plans.Clear();
            starts.Clear();
            cumulativeLength = 0f;
            lastLaneDropEnd = float.NegativeInfinity;
            dropDebt = 0f;
            targetLanes = Settings.StartLanes;
            leftInset = 0;
            groundElevation = 0f;
        }

        /// <summary>Net ground elevation at the end of the plan (hills add, dips subtract).</summary>
        public float GroundElevationAtEnd => groundElevation;

        /// <summary>Net elevation change of a hill or dip: length × tan(peak grade) × 0.5 (mean of the smooth bump).</summary>
        public static float ElevationChange(RoadSegmentPlan p)
        {
            if (p.Kind != RoadSegmentKind.Hill && p.Kind != RoadSegmentKind.Dip) return 0f;
            return p.LengthM * MathUtil.Tan(p.GradeChangeDeg * MathUtil.Deg2Rad) * 0.5f;
        }

        /// <summary>Closed lanes currently sitting between the median and the inner edge.</summary>
        public int LeftInsetLanes => leftInset;

        /// <summary>Replaces the plan with a fixed list. Generation continues procedurally past the list.</summary>
        public void SetPlan(IList<RoadSegmentPlan> plan)
        {
            Reset(seed);
            if (plan == null) return;
            for (int i = 0; i < plan.Count; i++) Append(Sanitise(plan[i]));
        }

        /// <summary>Maximum curvature a bike at speedMs can take without exceeding maxLeanDeg (flat road).</summary>
        public static float MaxSafeCurvature(float speedMs, float maxLeanDeg)
        {
            float v = MathUtil.Max(1f, speedMs);
            return MathUtil.Gravity * MathUtil.Tan(maxLeanDeg * MathUtil.Deg2Rad) / (v * v);
        }

        /// <summary>Start distance of a generated segment relative to the first segment's start.</summary>
        public float StartOf(int index) => starts[index];

        /// <summary>Returns the plan at index, generating up to it using difficulty01 for new records.</summary>
        public RoadSegmentPlan GetNext(int index, float difficulty01)
        {
            if (index < 0) index = 0;
            while (plans.Count <= index) Append(Generate(plans.Count, MathUtil.Clamp01(difficulty01)));
            return plans[index];
        }

        void Append(RoadSegmentPlan p)
        {
            starts.Add(cumulativeLength);
            plans.Add(p);
            cumulativeLength += p.LengthM;
            groundElevation += ElevationChange(p);
            if (p.Kind == RoadSegmentKind.LaneDrop)
            {
                lastLaneDropEnd = cumulativeLength;
                if (p.LaneDropSide == LaneSide.Left) leftInset += MathUtil.Clamp(p.LanesStart - p.LanesEnd, 0, 4);
            }
            else if (p.Kind == RoadSegmentKind.LaneGain && p.LaneDropSide == LaneSide.Left)
            {
                leftInset -= MathUtil.Clamp(p.LanesEnd - p.LanesStart, 0, 4);
            }
        }

        RoadSegmentPlan Sanitise(RoadSegmentPlan p)
        {
            p.LanesStart = MathUtil.Clamp(p.LanesStart < 1 ? Settings.StartLanes : p.LanesStart, 1, 4);
            p.LanesEnd = MathUtil.Clamp(p.LanesEnd < 1 ? p.LanesStart : p.LanesEnd, 1, 4);
            if (p.LengthM < 20f) p.LengthM = 20f;
            if (p.Kind == RoadSegmentKind.LaneDrop && p.LaneDropSide == LaneSide.None) p.LaneDropSide = LaneSide.Right;
            if (p.Kind == RoadSegmentKind.LaneGain && (p.LaneDropSide == LaneSide.None || (p.LaneDropSide == LaneSide.Left && leftInset < p.LanesEnd - p.LanesStart)))
                p.LaneDropSide = LaneSide.Right;
            return p;
        }

        float Range(float min, float max) => min + (max - min) * (float)rng.NextDouble();
        bool Chance(float p) => rng.NextDouble() < p;

        RoadSegmentPlan Generate(int index, float d)
        {
            var s = Settings;
            if (index == 0) return RoadSegmentPlan.Straight(s.FirstSegmentLengthM, MathUtil.Clamp(s.StartLanes, 1, 4), s.StraightSpeedHintMs);

            var prev = plans[index - 1];
            int lanes = prev.LanesEnd;
            float prevLen = prev.LengthM;

            // Lane-drop pressure: expected drops per km rises with difficulty.
            float dropsPerKm = MathUtil.Lerp(s.LaneDropsPerKmAtMinDifficulty, s.LaneDropsPerKmAtMaxDifficulty, d);
            dropDebt += dropsPerKm * prevLen * 0.001f;

            // Re-roll the desired lane count occasionally so the road alternates between wide and narrow stretches.
            if (prev.IsLaneChange || Chance(0.15f))
            {
                float lowP = MathUtil.Lerp(s.LowLaneProbabilityAtMin, s.LowLaneProbabilityAtMax, d);
                targetLanes = Chance(lowP) ? (Chance(0.35f) ? 1 : 2) : (Chance(0.5f) ? 3 : 4);
            }

            bool dropAllowed = lanes > 1 && !prev.IsLaneChange && (cumulativeLength - lastLaneDropEnd) >= s.MinLaneDropSpacingM;
            if (dropAllowed && Chance(MathUtil.Clamp01(dropDebt)))
            {
                dropDebt -= 1f;   // may go negative: the next drop has to be earned again
                var side = Chance(0.5f) ? LaneSide.Left : LaneSide.Right;
                return RoadSegmentPlan.LaneDrop(Range(s.LaneDropMinM, s.LaneDropMaxM), lanes, side, s.StraightSpeedHintMs * 0.85f);
            }

            bool gainAllowed = lanes < 4 && !prev.IsLaneChange;
            if (gainAllowed && lanes < targetLanes && Chance(lanes == 1 ? 0.6f : 0.35f))
            {
                var side = leftInset > 0 && Chance(0.8f) ? LaneSide.Left : LaneSide.Right;
                return RoadSegmentPlan.LaneGain(Range(s.LaneGainMinM, s.LaneGainMaxM), lanes, side, s.StraightSpeedHintMs * 0.9f);
            }

            float roll = (float)rng.NextDouble();
            RoadSegmentKind kind;
            if (roll < 0.28f) kind = RoadSegmentKind.Straight;
            else if (roll < 0.44f) kind = RoadSegmentKind.CurveLeft;
            else if (roll < 0.60f) kind = RoadSegmentKind.CurveRight;
            else if (roll < 0.68f) kind = RoadSegmentKind.SCurve;
            else if (roll < 0.75f) kind = RoadSegmentKind.Hill;
            else if (roll < 0.80f) kind = RoadSegmentKind.Dip;
            else if (roll < 0.87f) kind = RoadSegmentKind.Tunnel;
            else if (roll < 0.94f) kind = RoadSegmentKind.Bridge;
            else kind = RoadSegmentKind.Overpass;

            // Keep the same special kind from repeating back to back and respect lane limits of enclosed roads.
            if ((kind == RoadSegmentKind.Tunnel || kind == RoadSegmentKind.Bridge || kind == RoadSegmentKind.Overpass) && (prev.Kind == kind || lanes > s.MaxLanesInTunnelOrBridge))
                kind = RoadSegmentKind.Straight;

            float maxSafe = MaxSafeCurvature(s.DesignSpeedMs, s.MaxLeanDeg);
            float curvMag = maxSafe * MathUtil.Lerp(s.CurvatureFractionAtMin, s.CurvatureFractionAtMax, d) * Range(0.55f, 1f);
            curvMag = MathUtil.Min(curvMag, maxSafe);

            switch (kind)
            {
                case RoadSegmentKind.CurveLeft:
                case RoadSegmentKind.CurveRight:
                {
                    float len = Range(s.CurveMinM, s.CurveMaxM);
                    // Clothoid easing means the mean curvature is 0.75 of the peak; cap the total turn angle.
                    float maxLen = (s.MaxCurveTurnDeg * MathUtil.Deg2Rad) / MathUtil.Max(1e-5f, curvMag * 0.75f);
                    if (len > maxLen) len = maxLen;
                    float signed = kind == RoadSegmentKind.CurveRight ? curvMag : -curvMag;
                    return RoadSegmentPlan.Curve(len, signed, lanes, CurveSpeedHint(curvMag));
                }
                case RoadSegmentKind.SCurve:
                {
                    float len = Range(s.SCurveMinM, s.SCurveMaxM);
                    float signed = Chance(0.5f) ? curvMag : -curvMag;
                    return new RoadSegmentPlan
                    {
                        Kind = RoadSegmentKind.SCurve, LengthM = len, Curvature = signed, LanesStart = lanes, LanesEnd = lanes,
                        LaneDropSide = LaneSide.None, SpeedHintMs = CurveSpeedHint(curvMag)
                    };
                }
                case RoadSegmentKind.Hill:
                case RoadSegmentKind.Dip:
                {
                    var hill = RoadSegmentPlan.HillOrDip(kind, Range(s.HillMinM, s.HillMaxM), Range(s.HillGradeMinDeg, s.HillGradeMaxDeg), lanes, s.StraightSpeedHintMs * 0.9f);
                    float change = ElevationChange(hill);
                    bool fits = groundElevation + change >= s.MinGroundElevationM - 1e-3f && groundElevation + change <= s.MaxGroundElevationM + 1e-3f;
                    if (!fits)
                    {
                        // Flip the direction if that fits, otherwise fall back to a straight.
                        var flipped = RoadSegmentPlan.HillOrDip(kind == RoadSegmentKind.Hill ? RoadSegmentKind.Dip : RoadSegmentKind.Hill, hill.LengthM, MathUtil.Abs(hill.GradeChangeDeg), lanes, hill.SpeedHintMs);
                        float fc = ElevationChange(flipped);
                        if (groundElevation + fc >= s.MinGroundElevationM - 1e-3f && groundElevation + fc <= s.MaxGroundElevationM + 1e-3f) return flipped;
                        return RoadSegmentPlan.Straight(hill.LengthM, lanes, s.StraightSpeedHintMs);
                    }
                    return hill;
                }
                case RoadSegmentKind.Tunnel:
                    return RoadSegmentPlan.Tunnel(Range(s.TunnelMinM, s.TunnelMaxM), lanes, s.StraightSpeedHintMs * 0.9f);
                case RoadSegmentKind.Bridge:
                    return RoadSegmentPlan.Elevated(kind, Range(s.BridgeMinM, s.BridgeMaxM), Range(s.BridgeHeightMinM, s.BridgeHeightMaxM), lanes, s.StraightSpeedHintMs);
                case RoadSegmentKind.Overpass:
                    return RoadSegmentPlan.Elevated(kind, Range(s.OverpassMinM, s.OverpassMaxM), Range(s.OverpassHeightMinM, s.OverpassHeightMaxM), lanes, s.StraightSpeedHintMs * 0.95f);
                default:
                    return RoadSegmentPlan.Straight(Range(s.StraightMinM, s.StraightMaxM), lanes, s.StraightSpeedHintMs);
            }
        }

        float CurveSpeedHint(float curvature)
        {
            if (curvature < 1e-6f) return Settings.StraightSpeedHintMs;
            float v = MathUtil.Sqrt(MathUtil.Gravity * MathUtil.Tan(Settings.ComfortLeanDeg * MathUtil.Deg2Rad) / curvature);
            return MathUtil.Clamp(v, 20f, Settings.StraightSpeedHintMs);
        }
    }
}
