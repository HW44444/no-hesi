using System;

namespace NoHesi.Core
{
    /// <summary>Archetype of one road segment produced by the layout generator.</summary>
    public enum RoadSegmentKind
    {
        Straight,
        CurveLeft,
        CurveRight,
        SCurve,
        Hill,
        Dip,
        LaneDrop,
        LaneGain,
        Tunnel,
        Bridge,
        Overpass,
        /// <summary>City street (design §5.3): 1–2 lanes, the tightest turns, 90° intersections with traffic lights, oncoming traffic.</summary>
        CityStreet,
        /// <summary>Coastal boulevard (design §5.3): 2 lanes, wide curves, palm rows, storefronts, pedestrian crossings, oncoming traffic.</summary>
        Boulevard,
        /// <summary>Interchange ramp (design §5.3): 1–2 lanes, a tight spiral with an elevation change that connects the highway to a street district.</summary>
        Ramp
    }

    /// <summary>Which side of the carriageway a lane is removed from (or added to).</summary>
    public enum LaneSide { None, Left, Right }

    /// <summary>
    /// Road archetype rules of design §5.3 / §9.2 shared by the generator, the mesh builder, the city dressing and
    /// the traffic system. Highway kinds (straights, curves, hills, lane changes, tunnels, bridges, overpasses and
    /// the interchange ramps) are two carriageways separated by a median barrier without oncoming traffic. City
    /// streets and coastal boulevards are streets: no median barrier, oncoming traffic, intersections, and a lane
    /// range of their own that the generator only reaches through lane-reduction segments and a ramp.
    /// </summary>
    public static class RoadArchetype
    {
        /// <summary>True for city streets and coastal boulevards.</summary>
        public static bool IsStreet(RoadSegmentKind kind) => kind == RoadSegmentKind.CityStreet || kind == RoadSegmentKind.Boulevard;

        /// <summary>True for highway kinds: two carriageways separated by a median barrier, no oncoming traffic.</summary>
        public static bool IsHighway(RoadSegmentKind kind)
        {
            switch (kind)
            {
                case RoadSegmentKind.Straight:
                case RoadSegmentKind.CurveLeft:
                case RoadSegmentKind.CurveRight:
                case RoadSegmentKind.SCurve:
                case RoadSegmentKind.Hill:
                case RoadSegmentKind.Dip:
                case RoadSegmentKind.LaneDrop:
                case RoadSegmentKind.LaneGain:
                case RoadSegmentKind.Tunnel:
                case RoadSegmentKind.Bridge:
                case RoadSegmentKind.Overpass:
                case RoadSegmentKind.Ramp:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Design §9.2: oncoming traffic exists on city streets and boulevards, never on a median-separated highway.</summary>
        public static bool HasOncomingTraffic(RoadSegmentKind kind) => IsStreet(kind);

        /// <summary>Fewest lanes per direction of an archetype (design §5.3 table).</summary>
        public static int MinLanes(RoadSegmentKind kind) => kind == RoadSegmentKind.Boulevard ? 2 : 1;

        /// <summary>Most lanes per direction of an archetype (design §5.3 table): streets, boulevards and ramps stop at 2.</summary>
        public static int MaxLanes(RoadSegmentKind kind)
            => kind == RoadSegmentKind.CityStreet || kind == RoadSegmentKind.Boulevard || kind == RoadSegmentKind.Ramp ? 2 : 4;

        /// <summary>True when a lane count is inside the archetype's range.</summary>
        public static bool FitsLanes(RoadSegmentKind kind, int lanes) => lanes >= MinLanes(kind) && lanes <= MaxLanes(kind);

        /// <summary>The coastal boulevard runs along the shore: ocean on the left, the city on the right.</summary>
        public static bool IsCoastal(RoadSegmentKind kind) => kind == RoadSegmentKind.Boulevard;

        /// <summary>
        /// Whether the intersections of a street archetype have a cross street on that side: city streets cross on
        /// both sides (four-way), the boulevard only on its city side (a T junction; the shore is on the left).
        /// </summary>
        public static bool HasCrossStreet(RoadSegmentKind kind, LaneSide side)
        {
            if (side == LaneSide.None) return false;
            if (kind == RoadSegmentKind.CityStreet) return true;
            return kind == RoadSegmentKind.Boulevard && side == LaneSide.Right;
        }
    }

    /// <summary>
    /// Where the intersections of a street segment sit (design §5.3: 90° intersections with traffic lights on city
    /// streets, pedestrian crossings on the boulevard). Pure arithmetic on the plan so the mesh builder, the city
    /// dressing and tests agree: intersections are IntersectionSpacingM apart, centred in the segment and never
    /// closer than EndMarginM to its ends.
    /// </summary>
    public static class RoadIntersections
    {
        /// <summary>No intersection centre is closer than this to either end of its segment, metres.</summary>
        public const float EndMarginM = 45f;

        /// <summary>Number of intersections on a segment of the given built length (0 for highway kinds).</summary>
        public static int Count(RoadSegmentPlan plan, float lengthM)
        {
            if (!RoadArchetype.IsStreet(plan.Kind) || plan.IntersectionSpacingM <= 0f) return 0;
            float usable = lengthM - 2f * EndMarginM;
            if (usable < 0f) return 0;
            return 1 + (int)(usable / plan.IntersectionSpacingM);
        }

        /// <summary>Distance from the segment start to the centre of intersection i (0-based, i &lt; Count).</summary>
        public static float Offset(RoadSegmentPlan plan, float lengthM, int i)
        {
            int n = Count(plan, lengthM);
            if (n <= 0) return lengthM * 0.5f;
            float first = (lengthM - (n - 1) * plan.IntersectionSpacingM) * 0.5f;
            return first + MathUtil.Clamp(i, 0, n - 1) * plan.IntersectionSpacingM;
        }

        /// <summary>
        /// Distance from an offset along the segment to the nearest intersection centre (+∞ when the segment has
        /// none). The city dressing keeps buildings out of the cross streets with it.
        /// </summary>
        public static float DistanceToNearest(RoadSegmentPlan plan, float lengthM, float offsetM)
        {
            int n = Count(plan, lengthM);
            float best = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                float d = MathUtil.Abs(Offset(plan, lengthM, i) - offsetM);
                if (d < best) best = d;
            }
            return best;
        }
    }

    /// <summary>
    /// One record of the road plan. Pure data: the spline integrates it into geometry and the
    /// runtime builds meshes from it. Distances in metres, curvature in 1/m (right positive),
    /// grades in degrees.
    /// </summary>
    [Serializable]
    public struct RoadSegmentPlan
    {
        public RoadSegmentKind Kind;
        /// <summary>Arc length of the segment measured in the horizontal plane.</summary>
        public float LengthM;
        /// <summary>Peak curvature in 1/m, + = turning right. S-curves use +Curvature then -Curvature.</summary>
        public float Curvature;
        /// <summary>Peak ground grade in degrees reached in the middle of a Hill (+) or Dip (-).</summary>
        public float GradeChangeDeg;
        /// <summary>Height of the deck above ground for Bridge/Overpass segments; 0 otherwise.</summary>
        public float DeckHeightM;
        /// <summary>Lanes per direction at the start of the segment (1..4).</summary>
        public int LanesStart;
        /// <summary>Lanes per direction at the end of the segment (1..4).</summary>
        public int LanesEnd;
        /// <summary>Side on which a lane is removed (LaneDrop) or added (LaneGain).</summary>
        public LaneSide LaneDropSide;
        /// <summary>Advisory speed for traffic and the HUD, m/s.</summary>
        public float SpeedHintMs;
        /// <summary>Spacing of the intersections along a CityStreet/Boulevard segment, metres; 0 = none (see <see cref="RoadIntersections"/>).</summary>
        public float IntersectionSpacingM;

        public bool IsCurve => Kind == RoadSegmentKind.CurveLeft || Kind == RoadSegmentKind.CurveRight || Kind == RoadSegmentKind.SCurve;
        public bool IsLaneChange => Kind == RoadSegmentKind.LaneDrop || Kind == RoadSegmentKind.LaneGain;
        public bool IsElevated => Kind == RoadSegmentKind.Bridge || Kind == RoadSegmentKind.Overpass;
        public bool IsTunnel => Kind == RoadSegmentKind.Tunnel;
        /// <summary>City street or coastal boulevard (design §5.3): oncoming traffic, intersections, no median barrier.</summary>
        public bool IsStreet => RoadArchetype.IsStreet(Kind);
        /// <summary>Kinds whose Curvature is a single eased turn: the highway curves, a turning street or boulevard, and the ramp spiral.</summary>
        public bool IsSingleTurn => Kind == RoadSegmentKind.CurveLeft || Kind == RoadSegmentKind.CurveRight || IsStreet || Kind == RoadSegmentKind.Ramp;
        /// <summary>Design §9.2: whether this segment's oncoming carriageway carries traffic (see <see cref="RoadArchetype"/>).</summary>
        public bool HasOncomingTraffic => RoadArchetype.HasOncomingTraffic(Kind);

        public static RoadSegmentPlan Straight(float lengthM, int lanes, float speedHintMs = 50f) => new RoadSegmentPlan
        {
            Kind = RoadSegmentKind.Straight, LengthM = lengthM, LanesStart = lanes, LanesEnd = lanes, LaneDropSide = LaneSide.None, SpeedHintMs = speedHintMs
        };

        public static RoadSegmentPlan Curve(float lengthM, float curvature, int lanes, float speedHintMs = 40f) => new RoadSegmentPlan
        {
            Kind = curvature >= 0f ? RoadSegmentKind.CurveRight : RoadSegmentKind.CurveLeft, LengthM = lengthM, Curvature = curvature,
            LanesStart = lanes, LanesEnd = lanes, LaneDropSide = LaneSide.None, SpeedHintMs = speedHintMs
        };

        public static RoadSegmentPlan LaneDrop(float lengthM, int lanesStart, LaneSide side, float speedHintMs = 40f) => new RoadSegmentPlan
        {
            Kind = RoadSegmentKind.LaneDrop, LengthM = lengthM, LanesStart = lanesStart, LanesEnd = MathUtil.Clamp(lanesStart - 1, 1, 4),
            LaneDropSide = side == LaneSide.None ? LaneSide.Right : side, SpeedHintMs = speedHintMs
        };

        public static RoadSegmentPlan LaneGain(float lengthM, int lanesStart, LaneSide side, float speedHintMs = 45f) => new RoadSegmentPlan
        {
            Kind = RoadSegmentKind.LaneGain, LengthM = lengthM, LanesStart = lanesStart, LanesEnd = MathUtil.Clamp(lanesStart + 1, 1, 4),
            LaneDropSide = side == LaneSide.None ? LaneSide.Right : side, SpeedHintMs = speedHintMs
        };

        public static RoadSegmentPlan Elevated(RoadSegmentKind kind, float lengthM, float deckHeightM, int lanes, float speedHintMs = 45f) => new RoadSegmentPlan
        {
            Kind = kind, LengthM = lengthM, DeckHeightM = deckHeightM, LanesStart = lanes, LanesEnd = lanes, LaneDropSide = LaneSide.None, SpeedHintMs = speedHintMs
        };

        public static RoadSegmentPlan Tunnel(float lengthM, int lanes, float speedHintMs = 45f) => new RoadSegmentPlan
        {
            Kind = RoadSegmentKind.Tunnel, LengthM = lengthM, LanesStart = lanes, LanesEnd = lanes, LaneDropSide = LaneSide.None, SpeedHintMs = speedHintMs
        };

        /// <summary>
        /// A city street or coastal boulevard segment: lanes clamped to the archetype's range (design §5.3), an
        /// optional single turn (curvature 0 = straight) and intersections every intersectionSpacingM.
        /// </summary>
        public static RoadSegmentPlan Street(RoadSegmentKind kind, float lengthM, float curvature, int lanes, float intersectionSpacingM, float speedHintMs = 28f)
        {
            if (!RoadArchetype.IsStreet(kind)) kind = RoadSegmentKind.CityStreet;
            int l = MathUtil.Clamp(lanes, RoadArchetype.MinLanes(kind), RoadArchetype.MaxLanes(kind));
            return new RoadSegmentPlan
            {
                Kind = kind, LengthM = lengthM, Curvature = curvature, LanesStart = l, LanesEnd = l, LaneDropSide = LaneSide.None,
                SpeedHintMs = speedHintMs, IntersectionSpacingM = MathUtil.Max(0f, intersectionSpacingM)
            };
        }

        /// <summary>An interchange ramp: a tight spiral (curvature) with a smooth climb (+) or descent (−) peaking at gradeDeg in the middle.</summary>
        public static RoadSegmentPlan Ramp(float lengthM, float curvature, float gradeDeg, int lanes, float speedHintMs = 30f)
        {
            int l = MathUtil.Clamp(lanes, RoadArchetype.MinLanes(RoadSegmentKind.Ramp), RoadArchetype.MaxLanes(RoadSegmentKind.Ramp));
            return new RoadSegmentPlan
            {
                Kind = RoadSegmentKind.Ramp, LengthM = lengthM, Curvature = curvature, GradeChangeDeg = gradeDeg,
                LanesStart = l, LanesEnd = l, LaneDropSide = LaneSide.None, SpeedHintMs = speedHintMs
            };
        }

        public static RoadSegmentPlan HillOrDip(RoadSegmentKind kind, float lengthM, float peakGradeDeg, int lanes, float speedHintMs = 45f) => new RoadSegmentPlan
        {
            Kind = kind, LengthM = lengthM, GradeChangeDeg = kind == RoadSegmentKind.Dip ? -MathUtil.Abs(peakGradeDeg) : MathUtil.Abs(peakGradeDeg),
            LanesStart = lanes, LanesEnd = lanes, LaneDropSide = LaneSide.None, SpeedHintMs = speedHintMs
        };
    }
}
