using System;
using System.Collections.Generic;

namespace NoHesi.Core
{
    /// <summary>Geometry tunables of the centreline. Metres unless stated.</summary>
    [Serializable]
    public sealed class RoadSplineSettings
    {
        /// <summary>Integration and table step. Segment lengths are rounded to a multiple of it.</summary>
        public float StepM = 1f;
        public float LaneWidth = 3.6f;
        /// <summary>Half width of the central median between the two carriageways.</summary>
        public float MedianHalfWidth = 1.5f;
        /// <summary>Length of the taper zone in which a lane is added or removed.</summary>
        public float TaperLengthM = 60f;
        /// <summary>Fraction of a curve over which the curvature ramps in (and out) linearly (clothoid style).</summary>
        public float CurveEaseFraction = 0.25f;
        /// <summary>Fraction of a bridge/overpass over which the deck ramps up (and down).</summary>
        public float DeckRampFraction = 0.2f;
        /// <summary>Distance value of the first sample. Negative so road exists behind the start pose at distance 0.</summary>
        public float StartDistance = -150f;
        /// <summary>World X of the first sample.</summary>
        public float StartX = 0f;
        /// <summary>World Z of the first sample. Defaults to StartDistance so that distance 0 sits at the origin facing +Z.</summary>
        public float StartZ = -150f;
        /// <summary>Heading of the first sample in radians, 0 = +Z, increasing clockwise (towards +X).</summary>
        public float StartHeadingRad = 0f;
        public float StartElevation = 0f;
    }

    /// <summary>Everything the runtime needs at one distance along the centreline. Allocation free.</summary>
    public struct RoadSplineSample
    {
        public bool Valid;
        public float Distance;
        public float X, Z;                 // centreline (median centre) in the horizontal plane
        public float Elevation;            // road surface elevation including deck lift
        public float GroundElevation;      // terrain elevation (without deck lift)
        public float HeadingRad;           // 0 = +Z, clockwise positive
        public float Curvature;            // 1/m, + = right
        public float GradeRad;             // slope of the road surface
        public int SegmentIndex;
        public RoadSegmentKind Kind;
        public float SegmentT;             // 0..1 along the segment
        public int LaneCount;              // integer lanes in the direction of travel
        public float LanesF;               // continuous lane count across tapers
        public float InnerEdge;            // offset (to the right of the centreline) of the carriageway edge next to the median
        public float OuterEdge;            // offset of the outer carriageway edge
        public float CenterOffset;         // offset of the centre of the LaneCount integer lanes
        public float TaperT;               // 0..1 progress through a lane taper, 0 outside
        public bool InTaper;
        public LaneSide ChangeSide;        // side of the lane change in this segment (None otherwise)
        public float DeckHeight;           // current lift above ground (bridges/overpasses)

        public float ForwardX => MathUtil.Sin(HeadingRad);
        public float ForwardZ => MathUtil.Cos(HeadingRad);
        public float RightX => MathUtil.Cos(HeadingRad);
        public float RightZ => -MathUtil.Sin(HeadingRad);
        public float CarriagewayWidth => OuterEdge - InnerEdge;
    }

    /// <summary>
    /// Centreline built by integrating heading and curvature along the segment plan with clothoid
    /// style curvature easing, plus elevation from grade and deck profiles. Keeps a per-step table
    /// so sampling and projection are O(1)/O(window) and allocation free.
    /// </summary>
    public sealed class RoadSpline
    {
        struct Segment
        {
            public RoadSegmentPlan Plan;
            public float Start;
            public float Length;
            public int FirstSample;
            public int InsetStart;   // closed lanes between median and inner edge at the start
            public int InsetEnd;
            public LaneSide EffectiveSide;
        }

        readonly RoadSplineSettings settings;
        readonly List<Segment> segments = new List<Segment>(64);
        readonly List<float> xs = new List<float>(4096);
        readonly List<float> zs = new List<float>(4096);
        readonly List<float> headings = new List<float>(4096);
        readonly List<float> curvatures = new List<float>(4096);
        readonly List<float> groundElevs = new List<float>(4096);
        readonly List<float> elevs = new List<float>(4096);
        readonly List<float> grades = new List<float>(4096);
        int cachedSegment;
        int cachedProjection;

        public RoadSplineSettings Settings => settings;
        public float StepM => settings.StepM;
        public float LaneWidth => settings.LaneWidth;
        public float MedianHalfWidth => settings.MedianHalfWidth;
        public float StartDistance => settings.StartDistance;
        public int SegmentCount => segments.Count;
        public int SampleCount => xs.Count;
        /// <summary>Distance of the last integrated sample.</summary>
        public float EndDistance => settings.StartDistance + (xs.Count - 1) * settings.StepM;
        public float TotalLength => xs.Count == 0 ? 0f : EndDistance - settings.StartDistance;

        public RoadSpline(RoadSplineSettings settings = null)
        {
            this.settings = settings ?? new RoadSplineSettings();
            if (this.settings.StepM < 0.25f) this.settings.StepM = 0.25f;
            xs.Add(this.settings.StartX);
            zs.Add(this.settings.StartZ);
            headings.Add(this.settings.StartHeadingRad);
            curvatures.Add(0f);
            groundElevs.Add(this.settings.StartElevation);
            elevs.Add(this.settings.StartElevation);
            grades.Add(0f);
        }

        public RoadSegmentPlan PlanOf(int index) => segments[index].Plan;
        public float SegmentStart(int index) => segments[index].Start;
        public float SegmentLength(int index) => segments[index].Length;
        public float SegmentEnd(int index) => segments[index].Start + segments[index].Length;
        /// <summary>Number of closed lanes between the median and the inner edge at the end of the segment.</summary>
        public int InsetLanesAtEnd(int index) => segments[index].InsetEnd;
        /// <summary>Side the lane change actually happened on (a Left gain with no inset becomes a Right gain).</summary>
        public LaneSide EffectiveChangeSide(int index) => segments[index].EffectiveSide;

        /// <summary>Integrates one more segment onto the end of the centreline. Returns its index.</summary>
        public int AppendSegment(RoadSegmentPlan plan)
        {
            float step = settings.StepM;
            int steps = Math.Max(2, (int)(plan.LengthM / step + 0.5f));
            plan.LanesStart = MathUtil.Clamp(plan.LanesStart < 1 ? 1 : plan.LanesStart, 1, 4);
            plan.LanesEnd = MathUtil.Clamp(plan.LanesEnd < 1 ? plan.LanesStart : plan.LanesEnd, 1, 4);
            var seg = new Segment
            {
                Plan = plan,
                Start = EndDistance,
                Length = steps * step,
                FirstSample = xs.Count - 1
            };
            int prevInset = segments.Count > 0 ? segments[segments.Count - 1].InsetEnd : 0;
            seg.InsetStart = prevInset;
            seg.InsetEnd = prevInset;
            seg.EffectiveSide = LaneSide.None;
            if (plan.Kind == RoadSegmentKind.LaneDrop && plan.LanesEnd < plan.LanesStart)
            {
                seg.EffectiveSide = plan.LaneDropSide == LaneSide.Left ? LaneSide.Left : LaneSide.Right;
                if (seg.EffectiveSide == LaneSide.Left) seg.InsetEnd = prevInset + (plan.LanesStart - plan.LanesEnd);
            }
            else if (plan.Kind == RoadSegmentKind.LaneGain && plan.LanesEnd > plan.LanesStart)
            {
                int added = plan.LanesEnd - plan.LanesStart;
                seg.EffectiveSide = plan.LaneDropSide == LaneSide.Left && prevInset >= added ? LaneSide.Left : LaneSide.Right;
                if (seg.EffectiveSide == LaneSide.Left) seg.InsetEnd = prevInset - added;
            }
            seg.Plan = plan;
            segments.Add(seg);

            float h = headings[headings.Count - 1];
            float x = xs[xs.Count - 1];
            float z = zs[zs.Count - 1];
            float ge = groundElevs[groundElevs.Count - 1];
            float L = seg.Length;
            for (int i = 1; i <= steps; i++)
            {
                float sMid = (i - 0.5f) * step;
                float sEnd = i * step;
                float kMid = CurvatureProfile(plan, sMid / L);
                h += kMid * step;
                x += MathUtil.Sin(h) * step;
                z += MathUtil.Cos(h) * step;
                float gMid = GroundGradeProfile(plan, sMid / L);
                ge += MathUtil.Tan(gMid) * step;
                float tEnd = sEnd / L;
                float lift = LiftProfile(plan, tEnd, L, out float liftSlope);
                float gEnd = GroundGradeProfile(plan, tEnd);
                xs.Add(x);
                zs.Add(z);
                headings.Add(h);
                curvatures.Add(CurvatureProfile(plan, tEnd));
                groundElevs.Add(ge);
                elevs.Add(ge + lift);
                grades.Add(MathUtil.Atan(MathUtil.Tan(gEnd) + liftSlope));
            }
            return segments.Count - 1;
        }

        /// <summary>Signed curvature at normalised position t of a segment (clothoid style ramps).</summary>
        public float CurvatureProfile(RoadSegmentPlan plan, float t)
        {
            float K = plan.Curvature;
            float e = MathUtil.Clamp(settings.CurveEaseFraction, 0.01f, 0.5f);
            switch (plan.Kind)
            {
                case RoadSegmentKind.CurveLeft:
                case RoadSegmentKind.CurveRight:
                case RoadSegmentKind.CityStreet:   // a turning street, a sweeping boulevard and the ramp spiral are single eased turns
                case RoadSegmentKind.Boulevard:
                case RoadSegmentKind.Ramp:
                    if (t < e) return K * (t / e);
                    if (t > 1f - e) return K * ((1f - t) / e);
                    return K;
                case RoadSegmentKind.SCurve:
                {
                    float r = e * 0.5f;
                    if (t < r) return K * (t / r);
                    if (t < 0.5f - r) return K;
                    if (t < 0.5f + r) return K * (1f - 2f * (t - (0.5f - r)) / (2f * r));
                    if (t < 1f - r) return -K;
                    return -K * ((1f - t) / r);
                }
                default:
                    return 0f;
            }
        }

        /// <summary>Ground grade (radians) at normalised position t: a smooth bump for hills, dips and interchange ramps, zero otherwise.</summary>
        public static float GroundGradeProfile(RoadSegmentPlan plan, float t)
        {
            if (plan.Kind != RoadSegmentKind.Hill && plan.Kind != RoadSegmentKind.Dip && plan.Kind != RoadSegmentKind.Ramp) return 0f;
            float shape = t < 0.5f ? MathUtil.SmoothStep(t * 2f) : MathUtil.SmoothStep(2f - t * 2f);
            return plan.GradeChangeDeg * MathUtil.Deg2Rad * shape;
        }

        /// <summary>Deck lift above ground at normalised position t and its slope d(lift)/ds.</summary>
        public float LiftProfile(RoadSegmentPlan plan, float t, float lengthM, out float slope)
        {
            slope = 0f;
            if (!plan.IsElevated || plan.DeckHeightM <= 0f) return 0f;
            float r = MathUtil.Clamp(settings.DeckRampFraction, 0.02f, 0.5f);
            float H = plan.DeckHeightM;
            float rampLen = r * lengthM;
            if (t < r)
            {
                float u = t / r;
                slope = H * 6f * u * (1f - u) / rampLen;
                return H * MathUtil.SmoothStep(u);
            }
            if (t > 1f - r)
            {
                float u = (1f - t) / r;
                slope = -H * 6f * u * (1f - u) / rampLen;
                return H * MathUtil.SmoothStep(u);
            }
            return H;
        }

        /// <summary>Index of the segment containing distance, or -1 outside the built range. Caches the last hit.</summary>
        public int FindSegment(float distance)
        {
            int n = segments.Count;
            if (n == 0) return -1;
            if (distance < segments[0].Start || distance > segments[n - 1].Start + segments[n - 1].Length) return -1;
            int c = cachedSegment < n ? cachedSegment : n - 1;
            if (Contains(c, distance)) return c;
            if (c + 1 < n && Contains(c + 1, distance)) { cachedSegment = c + 1; return c + 1; }
            if (c - 1 >= 0 && Contains(c - 1, distance)) { cachedSegment = c - 1; return c - 1; }
            int lo = 0, hi = n - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (segments[mid].Start <= distance) lo = mid; else hi = mid - 1;
            }
            cachedSegment = lo;
            return lo;
        }

        bool Contains(int i, float d)
        {
            var s = segments[i];
            if (d < s.Start) return false;
            if (i == segments.Count - 1) return d <= s.Start + s.Length;
            return d < s.Start + s.Length;
        }

        /// <summary>Fills the sample at a distance. Returns false (sample.Valid = false) outside the built range.</summary>
        public bool SampleAt(float distance, ref RoadSplineSample sample)
        {
            int seg = FindSegment(distance);
            if (seg < 0) { sample.Valid = false; return false; }
            float step = settings.StepM;
            float fi = (distance - settings.StartDistance) / step;
            int i0 = (int)fi;
            if (i0 < 0) i0 = 0;
            if (i0 >= xs.Count - 1) i0 = xs.Count - 2;
            float f = MathUtil.Clamp01(fi - i0);
            int i1 = i0 + 1;

            sample.Valid = true;
            sample.Distance = distance;
            sample.X = xs[i0] + (xs[i1] - xs[i0]) * f;
            sample.Z = zs[i0] + (zs[i1] - zs[i0]) * f;
            sample.HeadingRad = headings[i0] + (headings[i1] - headings[i0]) * f;
            sample.Curvature = curvatures[i0] + (curvatures[i1] - curvatures[i0]) * f;
            sample.GroundElevation = groundElevs[i0] + (groundElevs[i1] - groundElevs[i0]) * f;
            sample.Elevation = elevs[i0] + (elevs[i1] - elevs[i0]) * f;
            sample.GradeRad = grades[i0] + (grades[i1] - grades[i0]) * f;
            sample.DeckHeight = sample.Elevation - sample.GroundElevation;
            FillLanes(seg, distance, ref sample);
            return true;
        }

        void FillLanes(int segIndex, float distance, ref RoadSplineSample sample)
        {
            var seg = segments[segIndex];
            var plan = seg.Plan;
            float L = seg.Length;
            float s = MathUtil.Clamp(distance - seg.Start, 0f, L);
            sample.SegmentIndex = segIndex;
            sample.Kind = plan.Kind;
            sample.SegmentT = L > 0f ? s / L : 0f;
            sample.ChangeSide = seg.EffectiveSide;

            float p = 0f;
            bool inTaper = false;
            if (seg.EffectiveSide != LaneSide.None)
            {
                float taperLen = MathUtil.Min(settings.TaperLengthM, L);
                float taperStart = MathUtil.Max(0f, L * 0.5f - taperLen * 0.5f);
                if (s <= taperStart) p = 0f;
                else if (s >= taperStart + taperLen) p = 1f;
                else { p = MathUtil.SmoothStep((s - taperStart) / taperLen); inTaper = true; }
            }
            float lw = settings.LaneWidth;
            float lanesF = plan.LanesStart + (plan.LanesEnd - plan.LanesStart) * p;
            float insetF = seg.InsetStart + (seg.InsetEnd - seg.InsetStart) * p;
            int laneCount = p < 0.5f ? plan.LanesStart : plan.LanesEnd;
            sample.LanesF = lanesF;
            sample.LaneCount = laneCount;
            sample.InnerEdge = settings.MedianHalfWidth + insetF * lw;
            sample.OuterEdge = sample.InnerEdge + lanesF * lw;
            sample.TaperT = p;
            sample.InTaper = inTaper;
            // Anchor the integer lanes on the side that does not move so surviving lanes keep their positions.
            if (seg.EffectiveSide == LaneSide.Left) sample.CenterOffset = sample.OuterEdge - laneCount * lw * 0.5f;
            else sample.CenterOffset = sample.InnerEdge + laneCount * lw * 0.5f;
        }

        /// <summary>Integer lane count at a distance (1..4); returns fallback outside the built range.</summary>
        public int LaneCountAt(float distance, int fallback = 1)
        {
            int seg = FindSegment(distance);
            if (seg < 0) return fallback;
            var s = segments[seg];
            if (s.EffectiveSide == LaneSide.None) return s.Plan.LanesStart;
            float local = distance - s.Start;
            float taperLen = MathUtil.Min(settings.TaperLengthM, s.Length);
            float mid = MathUtil.Max(0f, s.Length * 0.5f - taperLen * 0.5f) + taperLen * 0.5f;
            return local < mid ? s.Plan.LanesStart : s.Plan.LanesEnd;
        }

        /// <summary>
        /// Distance along the centreline of the point nearest to (x,z), searched between minDistance and
        /// maxDistance. Uses a cached hint window first, then a strided coarse scan. Allocation free.
        /// </summary>
        public float ProjectXZ(float x, float z, float minDistance, float maxDistance, out float sqrDistance)
        {
            int n = xs.Count;
            sqrDistance = float.MaxValue;
            if (n < 2) return settings.StartDistance;
            float step = settings.StepM;
            int lo = (int)((minDistance - settings.StartDistance) / step);
            int hi = (int)((maxDistance - settings.StartDistance) / step) + 1;
            if (lo < 0) lo = 0;
            if (hi > n - 1) hi = n - 1;
            if (hi <= lo) { lo = 0; hi = n - 1; }

            const int window = 40;
            int best = -1;
            float bestD = float.MaxValue;
            int hint = cachedProjection;
            if (hint >= lo && hint <= hi)
            {
                int a = Math.Max(lo, hint - window), b = Math.Min(hi, hint + window);
                best = Nearest(x, z, a, b, 1, out bestD);
                // Accept only if the minimum is interior to the window (or the window touches the range end) and close enough.
                bool interior = (best > a || a == lo) && (best < b || b == hi);
                if (!interior || bestD > 60f * 60f) best = -1;
            }
            if (best < 0)
            {
                int stride = Math.Max(1, (hi - lo) / 400);
                int coarse = Nearest(x, z, lo, hi, stride, out _);
                best = Nearest(x, z, Math.Max(lo, coarse - stride), Math.Min(hi, coarse + stride), 1, out bestD);
            }
            cachedProjection = best;

            // Refine by projecting onto the better of the two neighbouring chords.
            float d = settings.StartDistance + best * step;
            float result = d;
            float bestSq = bestD;
            if (best + 1 <= hi) ProjectChord(x, z, best, best + 1, ref result, ref bestSq);
            if (best - 1 >= lo) ProjectChord(x, z, best - 1, best, ref result, ref bestSq);
            sqrDistance = bestSq;
            return result;
        }

        void ProjectChord(float x, float z, int i0, int i1, ref float result, ref float bestSq)
        {
            float ax = xs[i0], az = zs[i0];
            float bx = xs[i1] - ax, bz = zs[i1] - az;
            float len2 = bx * bx + bz * bz;
            if (len2 < 1e-8f) return;
            float t = ((x - ax) * bx + (z - az) * bz) / len2;
            t = MathUtil.Clamp01(t);
            float px = ax + bx * t - x, pz = az + bz * t - z;
            float sq = px * px + pz * pz;
            if (sq < bestSq)
            {
                bestSq = sq;
                result = settings.StartDistance + (i0 + t) * settings.StepM;
            }
        }

        int Nearest(float x, float z, int a, int b, int stride, out float bestSq)
        {
            int best = a;
            bestSq = float.MaxValue;
            for (int i = a; i <= b; i += stride)
            {
                float dx = xs[i] - x, dz = zs[i] - z;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            return best;
        }
    }
}
