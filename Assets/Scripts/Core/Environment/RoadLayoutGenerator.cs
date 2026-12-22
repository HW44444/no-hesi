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
        /// <summary>
        /// Lean angle the bike must never need at the design speed. Below what the warm tyres of every bike hold on a dry
        /// road (TireModel.HoldableLeanDeg at the controller's 90 % utilisation: 45° for the entry bike), so the lean the
        /// grip limiter allows is always enough for the tightest turn at the highest police minimum, and below what full steer
        /// commands there (LeanModel.Settings.AuthorityReferenceMs). Not true in the wet.
        /// </summary>
        public float MaxLeanDeg = 42f;
        /// <summary>Fraction of the safe curvature cap used at difficulty 0 (curves get tighter with difficulty).</summary>
        public float CurvatureFractionAtMin = 0.35f;
        public float CurvatureFractionAtMax = 1.0f;
        public float MaxCurveTurnDeg = 110f;
        /// <summary>The road's net heading stays within ± this of its start (a turn that would pass it goes the other way), so it never circles back over itself. At least 60.</summary>
        public float MaxNetHeadingDeg = 100f;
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

        // ---- Street districts (design §5.3): ramp → city street / coastal boulevard segments → ramp ----
        /// <summary>Street districts started per km of highway (0 = highway only). A district is wanted once this has accumulated to 1.</summary>
        public float StreetDistrictsPerKm = 0.12f;
        /// <summary>Head start of the first district as a fraction of the distance to it (0.6 = the first one is wanted after 40 % of the usual gap).</summary>
        public float StreetDebtAtStart = 0.6f;
        /// <summary>Street segments per district (between the two ramps).</summary>
        public int StreetDistrictMinSegments = 2, StreetDistrictMaxSegments = 4;
        /// <summary>Chance that a district entered with 2 lanes is a coastal boulevard instead of a city street.</summary>
        public float BoulevardChance = 0.45f;
        public float CityStreetMinM = 260f, CityStreetMaxM = 420f;
        public float BoulevardMinM = 320f, BoulevardMaxM = 520f;
        public float RampMinM = 180f, RampMaxM = 260f;
        /// <summary>Peak grade of an interchange ramp, degrees.</summary>
        public float RampGradeMinDeg = 3f, RampGradeMaxDeg = 5f;
        /// <summary>
        /// Speed of the lean-angle curvature cap on streets and ramps. The default is the highest police minimum
        /// speed (200 km/h), so the tightest street turn needs exactly MaxLeanDeg there and is still tighter than
        /// any highway curve (capped at DesignSpeedMs).
        /// </summary>
        public float StreetDesignSpeedMs = 200f / 3.6f;
        /// <summary>Chance that a street or boulevard segment turns.</summary>
        public float StreetCurveChance = 0.6f;
        /// <summary>City-street turns use this fraction range of the street curvature cap (the tightest turns of the world).</summary>
        public float CityTurnFractionMin = 0.8f, CityTurnFractionMax = 1f;
        /// <summary>Boulevard curves use this fraction range of the street curvature cap (wide curves).</summary>
        public float BoulevardTurnFractionMin = 0.3f, BoulevardTurnFractionMax = 0.55f;
        /// <summary>Largest heading change of one street segment, degrees.</summary>
        public float MaxStreetTurnDeg = 90f;
        /// <summary>Spacing of the 90° intersections on a city street, metres.</summary>
        public float CityIntersectionSpacingM = 110f;
        /// <summary>Spacing of the junctions / pedestrian crossings on a boulevard, metres.</summary>
        public float BoulevardIntersectionSpacingM = 170f;
        public float CityStreetSpeedHintMs = 25f, BoulevardSpeedHintMs = 33f, RampSpeedHintMs = 30f;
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
        float netHeadingRad;     // heading of the road's end relative to its start
        float groundElevation;   // net height of the road above the start level after the last segment
        float streetDebt;        // accumulated demand for a street district (one is wanted at ≥ 1)
        int districtRemaining;   // street segments still to emit in the current district
        RoadSegmentKind districtKind = RoadSegmentKind.CityStreet;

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
            netHeadingRad = 0f;
            streetDebt = MathUtil.Clamp01(Settings.StreetDebtAtStart);
            districtRemaining = 0;
            districtKind = RoadSegmentKind.CityStreet;
        }

        /// <summary>Net ground elevation at the end of the plan (hills add, dips subtract).</summary>
        public float GroundElevationAtEnd => groundElevation;

        /// <summary>Heading of the road at the end of the plan relative to its start, degrees (+ = right).</summary>
        public float NetHeadingDeg => netHeadingRad * MathUtil.Rad2Deg;

        /// <summary>Heading change of a segment in radians: single turns ease in and out, so the mean curvature is 0.75 of the peak; an S-curve cancels out.</summary>
        public static float HeadingChangeRad(RoadSegmentPlan p) => p.IsSingleTurn ? p.Curvature * 0.75f * p.LengthM : 0f;

        /// <summary>Turns the other way when the turn would take the net heading past MaxNetHeadingDeg.</summary>
        float SteerWithinHeading(float curvature, float lengthM)
        {
            float limit = MathUtil.Max(60f, Settings.MaxNetHeadingDeg) * MathUtil.Deg2Rad;
            float after = netHeadingRad + curvature * 0.75f * lengthM;
            return MathUtil.Abs(after) > limit && after * curvature > 0f ? -curvature : curvature;
        }

        /// <summary>Net elevation change of a hill, dip or ramp: length × tan(peak grade) × 0.5 (mean of the smooth bump).</summary>
        public static float ElevationChange(RoadSegmentPlan p)
        {
            if (p.Kind != RoadSegmentKind.Hill && p.Kind != RoadSegmentKind.Dip && p.Kind != RoadSegmentKind.Ramp) return 0f;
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

        /// <summary>
        /// Curvature cap of a segment kind: the lean limit at the highway design speed, or at the street design speed
        /// for city streets, boulevards and ramps (design §5.3: the streets have the tightest turns).
        /// </summary>
        public float CurvatureCap(RoadSegmentKind kind)
        {
            bool street = RoadArchetype.IsStreet(kind) || kind == RoadSegmentKind.Ramp;
            return MaxSafeCurvature(street ? MathUtil.Min(Settings.StreetDesignSpeedMs, Settings.DesignSpeedMs) : Settings.DesignSpeedMs, Settings.MaxLeanDeg);
        }

        /// <summary>True while the generator is inside a street district (between its entry and exit ramps).</summary>
        public bool InStreetDistrict => plans.Count > 0 && (RoadArchetype.IsStreet(plans[plans.Count - 1].Kind) || (plans[plans.Count - 1].Kind == RoadSegmentKind.Ramp && districtRemaining > 0));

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
            netHeadingRad += HeadingChangeRad(p);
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
            if (RoadArchetype.IsStreet(p.Kind) || p.Kind == RoadSegmentKind.Ramp)
            {
                // Streets, boulevards and ramps keep their lane count and stay inside the archetype's range (design §5.3).
                p.LanesStart = MathUtil.Clamp(p.LanesStart, RoadArchetype.MinLanes(p.Kind), RoadArchetype.MaxLanes(p.Kind));
                p.LanesEnd = p.LanesStart;
                p.LaneDropSide = LaneSide.None;
                if (p.IntersectionSpacingM < 0f || !RoadArchetype.IsStreet(p.Kind)) p.IntersectionSpacingM = 0f;
            }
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

            // Inside a street district (design §5.3): street segments at a constant lane count, then the exit ramp.
            bool inDistrict = RoadArchetype.IsStreet(prev.Kind) || (prev.Kind == RoadSegmentKind.Ramp && districtRemaining > 0);
            if (inDistrict)
            {
                if (districtRemaining > 0 && lanes <= RoadArchetype.MaxLanes(RoadSegmentKind.CityStreet))
                {
                    districtRemaining--;
                    return GenerateStreet(lanes);
                }
                districtRemaining = 0;
                return GenerateRamp(lanes, true);
            }

            // Street-district pressure. A district needs a road of at most 2 lanes, so a wider highway is first narrowed
            // through ordinary lane-reduction segments (design §5.2: no jump from a 4-lane highway to a street).
            streetDebt += MathUtil.Max(0f, s.StreetDistrictsPerKm) * prevLen * 0.001f;
            bool wantStreet = s.StreetDistrictsPerKm > 0f && streetDebt >= 1f;
            int streetLanes = RoadArchetype.MaxLanes(RoadSegmentKind.CityStreet);

            // Re-roll the desired lane count occasionally so the road alternates between wide and narrow stretches.
            if (wantStreet) targetLanes = Math.Min(targetLanes, streetLanes);
            else if (prev.IsLaneChange || Chance(0.15f))
            {
                float lowP = MathUtil.Lerp(s.LowLaneProbabilityAtMin, s.LowLaneProbabilityAtMax, d);
                targetLanes = Chance(lowP) ? (Chance(0.35f) ? 1 : 2) : (Chance(0.5f) ? 3 : 4);
            }

            bool gainAllowed = lanes < 4 && !prev.IsLaneChange;
            bool dropAllowed = lanes > 1 && !prev.IsLaneChange && (cumulativeLength - lastLaneDropEnd) >= s.MinLaneDropSpacingM;
            if (wantStreet)
            {
                // A street has no median barrier to fence off a closed lane next to the median, so that lane is reopened
                // first and the way down to the street's width closes lanes on the outside only.
                if (leftInset > 0 && gainAllowed)
                    return RoadSegmentPlan.LaneGain(Range(s.LaneGainMinM, s.LaneGainMaxM), lanes, LaneSide.Left, s.StraightSpeedHintMs * 0.9f);
                if (lanes <= streetLanes && leftInset == 0)
                {
                    streetDebt -= 1f;
                    int minSeg = Math.Max(1, s.StreetDistrictMinSegments), maxSeg = Math.Max(minSeg, s.StreetDistrictMaxSegments);
                    districtRemaining = minSeg + rng.Next(maxSeg - minSeg + 1);
                    districtKind = RoadArchetype.FitsLanes(RoadSegmentKind.Boulevard, lanes) && Chance(s.BoulevardChance) ? RoadSegmentKind.Boulevard : RoadSegmentKind.CityStreet;
                    return GenerateRamp(lanes, false);
                }
                if (dropAllowed && lanes > streetLanes)
                {
                    dropDebt -= 1f;   // the reduction that leads to the district counts against the ordinary drop budget
                    return RoadSegmentPlan.LaneDrop(Range(s.LaneDropMinM, s.LaneDropMaxM), lanes, LaneSide.Right, s.StraightSpeedHintMs * 0.85f);
                }
            }
            if (!wantStreet && dropAllowed && Chance(MathUtil.Clamp01(dropDebt)))
            {
                dropDebt -= 1f;   // may go negative: the next drop has to be earned again
                var side = Chance(0.5f) ? LaneSide.Left : LaneSide.Right;
                return RoadSegmentPlan.LaneDrop(Range(s.LaneDropMinM, s.LaneDropMaxM), lanes, side, s.StraightSpeedHintMs * 0.85f);
            }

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
                    float signed = SteerWithinHeading(kind == RoadSegmentKind.CurveRight ? curvMag : -curvMag, len);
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

        bool ElevationFits(float change)
            => groundElevation + change >= Settings.MinGroundElevationM - 1e-3f && groundElevation + change <= Settings.MaxGroundElevationM + 1e-3f;

        /// <summary>One city street or boulevard segment of the current district: straight or a single turn, with intersections.</summary>
        RoadSegmentPlan GenerateStreet(int lanes)
        {
            var s = Settings;
            var kind = districtKind == RoadSegmentKind.Boulevard && RoadArchetype.FitsLanes(RoadSegmentKind.Boulevard, lanes) ? RoadSegmentKind.Boulevard : RoadSegmentKind.CityStreet;
            bool boulevard = kind == RoadSegmentKind.Boulevard;
            float len = boulevard ? Range(s.BoulevardMinM, s.BoulevardMaxM) : Range(s.CityStreetMinM, s.CityStreetMaxM);
            float curvature = 0f;
            if (Chance(s.StreetCurveChance))
            {
                // City streets take the tightest turns of the world at any difficulty; boulevards sweep.
                float cap = CurvatureCap(kind);
                float mag = cap * (boulevard ? Range(s.BoulevardTurnFractionMin, s.BoulevardTurnFractionMax) : Range(s.CityTurnFractionMin, s.CityTurnFractionMax));
                mag = MathUtil.Clamp(mag, 0f, cap);
                if (mag > 1e-6f)
                {
                    float maxLen = (s.MaxStreetTurnDeg * MathUtil.Deg2Rad) / (mag * 0.75f);
                    if (len > maxLen) len = maxLen;
                    curvature = SteerWithinHeading(Chance(0.5f) ? mag : -mag, len);
                }
            }
            float hint = boulevard ? s.BoulevardSpeedHintMs : s.CityStreetSpeedHintMs;
            return RoadSegmentPlan.Street(kind, len, curvature, lanes, boulevard ? s.BoulevardIntersectionSpacingM : s.CityIntersectionSpacingM, hint);
        }

        /// <summary>
        /// The interchange ramp into (exit = false) or out of (exit = true) a street district: a tight spiral at the
        /// street curvature cap that descends into the city when there is height to lose and climbs back out of it;
        /// the grade flips, or the ramp stays level, when the ground-elevation bounds do not allow it.
        /// </summary>
        RoadSegmentPlan GenerateRamp(int lanes, bool exit)
        {
            var s = Settings;
            float len = Range(s.RampMinM, s.RampMaxM);
            float cap = CurvatureCap(RoadSegmentKind.Ramp);
            float curvature = SteerWithinHeading((Chance(0.5f) ? 1f : -1f) * cap * Range(0.85f, 1f), len);
            float grade = Range(s.RampGradeMinDeg, s.RampGradeMaxDeg);
            var ramp = RoadSegmentPlan.Ramp(len, curvature, exit ? grade : -grade, lanes, s.RampSpeedHintMs);
            if (!ElevationFits(ElevationChange(ramp)))
            {
                ramp.GradeChangeDeg = -ramp.GradeChangeDeg;
                if (!ElevationFits(ElevationChange(ramp))) ramp.GradeChangeDeg = 0f;
            }
            return ramp;
        }

        float CurveSpeedHint(float curvature)
        {
            if (curvature < 1e-6f) return Settings.StraightSpeedHintMs;
            float v = MathUtil.Sqrt(MathUtil.Gravity * MathUtil.Tan(Settings.ComfortLeanDeg * MathUtil.Deg2Rad) / curvature);
            return MathUtil.Clamp(v, 20f, Settings.StraightSpeedHintMs);
        }
    }
}
