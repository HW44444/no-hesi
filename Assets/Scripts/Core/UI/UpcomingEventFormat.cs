namespace NoHesi.Core.UI
{
    public enum UpcomingArrow { None, Left, Right, Straight, MergeLeft, MergeRight, Tunnel, Bridge }

    /// <summary>
    /// Maps road events (kind string + magnitude from IRoadNetwork.GetUpcomingEvents) to HUD glyphs and
    /// labels. All returned strings are literals, so the HUD never allocates when the next event changes.
    /// </summary>
    public static class UpcomingEventFormat
    {
        public const string KindLeftCurve = "LeftCurve";
        public const string KindRightCurve = "RightCurve";
        public const string KindLaneDrop = "LaneDrop";
        public const string KindLaneGain = "LaneGain";
        public const string KindTunnel = "Tunnel";
        public const string KindBridge = "Bridge";
        public const string KindOverpass = "Overpass";

        /// <summary>Curvature (1/m) above which a curve is "tight" (radius below 150 m).</summary>
        public const float TightCurvature = 1f / 150f;
        /// <summary>Curvature (1/m) below which a curve is a "sweeper" (radius above 400 m).</summary>
        public const float SweeperCurvature = 1f / 400f;

        public static UpcomingArrow ArrowFor(string kind, bool dropsOnLeft = false)
        {
            switch (kind)
            {
                case KindLeftCurve: return UpcomingArrow.Left;
                case KindRightCurve: return UpcomingArrow.Right;
                case KindLaneDrop: return dropsOnLeft ? UpcomingArrow.MergeRight : UpcomingArrow.MergeLeft;
                case KindLaneGain: return UpcomingArrow.Straight;
                case KindTunnel: return UpcomingArrow.Tunnel;
                case KindBridge: return UpcomingArrow.Bridge;
                case KindOverpass: return UpcomingArrow.Bridge;
                default: return UpcomingArrow.None;
            }
        }

        /// <summary>Unicode glyph for the arrow (fonts shipped with Unity cover these).</summary>
        public static string Glyph(UpcomingArrow arrow)
        {
            switch (arrow)
            {
                case UpcomingArrow.Left: return "◄";
                case UpcomingArrow.Right: return "►";
                case UpcomingArrow.Straight: return "▲";
                case UpcomingArrow.MergeLeft: return "◄▲";
                case UpcomingArrow.MergeRight: return "▲►";
                case UpcomingArrow.Tunnel: return "∩";
                case UpcomingArrow.Bridge: return "═";
                default: return "";
            }
        }

        /// <summary>Radius class label for a curvature (1/m).</summary>
        public static string CurveClass(float curvature)
        {
            curvature = MathUtil.Abs(curvature);
            if (curvature >= TightCurvature) return "TIGHT";
            if (curvature <= SweeperCurvature) return "SWEEPER";
            return "CURVE";
        }

        public static string Label(string kind, float magnitude)
        {
            switch (kind)
            {
                case KindLeftCurve: return LeftLabel(magnitude);
                case KindRightCurve: return RightLabel(magnitude);
                case KindLaneDrop: return magnitude >= 2f ? "LANES END" : "LANE ENDS";
                case KindLaneGain: return "LANE OPENS";
                case KindTunnel: return "TUNNEL";
                case KindBridge: return "BRIDGE";
                case KindOverpass: return "OVERPASS";
                default: return "";
            }
        }

        static string LeftLabel(float curvature)
        {
            string c = CurveClass(curvature);
            return c == "TIGHT" ? "TIGHT LEFT" : (c == "SWEEPER" ? "LEFT SWEEPER" : "LEFT CURVE");
        }

        static string RightLabel(float curvature)
        {
            string c = CurveClass(curvature);
            return c == "TIGHT" ? "TIGHT RIGHT" : (c == "SWEEPER" ? "RIGHT SWEEPER" : "RIGHT CURVE");
        }

        /// <summary>Distance rounded to a step (10 m by default) for the "180 m" readout; never negative.</summary>
        public static int DistanceRounded(float meters, float stepM = 10f)
        {
            if (stepM <= 0f) stepM = 1f;
            if (meters < 0f || float.IsNaN(meters)) meters = 0f;
            return (int)(MathUtil.Floor(meters / stepM + 0.5f) * stepM);
        }

        /// <summary>Unit suffix of the strip's distances, with the leading space (" m" / " ft").</summary>
        public static string DistanceSuffix(SpeedUnit unit) => unit == SpeedUnit.Mph ? " ft" : " m";

        /// <summary>
        /// Distance as the strip shows it: metres rounded to <paramref name="stepM"/>, or in MPH mode feet rounded to
        /// <paramref name="stepFt"/> (the units setting affects every distance on the HUD, design §13.1).
        /// </summary>
        public static int DistanceDisplay(float meters, SpeedUnit unit, float stepM = 10f, float stepFt = 50f)
            => unit == SpeedUnit.Mph ? DistanceRounded(meters * HudFormat.FeetPerMeter, stepFt) : DistanceRounded(meters, stepM);

        /// <summary>Urgency 0..1 for a distance (1 at 0 m, 0 at farM and beyond) — drives the strip's highlight.</summary>
        public static float Urgency(float meters, float farM = 300f)
        {
            if (farM <= 0f) return 1f;
            return 1f - MathUtil.Clamp01(meters / farM);
        }

        /// <summary>True when an event of a known kind lies within the lookahead (and not behind the player).</summary>
        public static bool IsRelevant(string kind, float distanceM, float lookaheadM)
        {
            if (string.IsNullOrEmpty(kind) || distanceM > lookaheadM || distanceM < -1f) return false;
            return ArrowFor(kind) != UpcomingArrow.None;
        }

        /// <summary>
        /// True when an event is still ahead: relevant and further than <paramref name="minAheadM"/>. The road
        /// reports the curve / tunnel / bridge / taper the player is already inside at 0 m for its whole length;
        /// those are no longer "upcoming" and are left out of the strip and off the minimap.
        /// </summary>
        public static bool IsUpcoming(string kind, float distanceM, float lookaheadM, float minAheadM)
        {
            if (float.IsNaN(distanceM) || distanceM <= minAheadM) return false;
            return IsRelevant(kind, distanceM, lookaheadM);
        }
    }
}
