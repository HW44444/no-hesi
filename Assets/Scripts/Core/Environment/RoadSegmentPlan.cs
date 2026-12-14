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
        Overpass
    }

    /// <summary>Which side of the carriageway a lane is removed from (or added to).</summary>
    public enum LaneSide { None, Left, Right }

    /// <summary>
    /// Road archetype classes of design §5.3 / §9.2. Every kind the layout generator emits today is a stretch of
    /// median-separated highway (straights, curves, hills, lane changes, tunnels, bridges, overpasses); city streets
    /// and coastal boulevards, the archetypes that carry oncoming traffic, are not generated. Keeping the rule here
    /// lets the traffic and road systems agree on where oncoming lanes are populated.
    /// </summary>
    public static class RoadArchetype
    {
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
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Design §9.2: oncoming traffic exists on city streets and boulevards, never on a median-separated highway.</summary>
        public static bool HasOncomingTraffic(RoadSegmentKind kind) => !IsHighway(kind);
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

        public bool IsCurve => Kind == RoadSegmentKind.CurveLeft || Kind == RoadSegmentKind.CurveRight || Kind == RoadSegmentKind.SCurve;
        public bool IsLaneChange => Kind == RoadSegmentKind.LaneDrop || Kind == RoadSegmentKind.LaneGain;
        public bool IsElevated => Kind == RoadSegmentKind.Bridge || Kind == RoadSegmentKind.Overpass;
        public bool IsTunnel => Kind == RoadSegmentKind.Tunnel;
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

        public static RoadSegmentPlan HillOrDip(RoadSegmentKind kind, float lengthM, float peakGradeDeg, int lanes, float speedHintMs = 45f) => new RoadSegmentPlan
        {
            Kind = kind, LengthM = lengthM, GradeChangeDeg = kind == RoadSegmentKind.Dip ? -MathUtil.Abs(peakGradeDeg) : MathUtil.Abs(peakGradeDeg),
            LanesStart = lanes, LanesEnd = lanes, LaneDropSide = LaneSide.None, SpeedHintMs = speedHintMs
        };
    }
}
