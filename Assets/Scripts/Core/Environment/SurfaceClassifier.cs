namespace NoHesi.Core
{
    /// <summary>
    /// Maps a position on the carriageway and the segment kind to a surface type and builds the
    /// SurfaceState the tyre model consumes. Painted lines sit on every lane boundary (including the
    /// two edges); bridge and overpass decks are concrete; everything else is asphalt.
    /// </summary>
    public static class SurfaceClassifier
    {
        /// <summary>Half width of a painted lane line, metres.</summary>
        public const float LineHalfWidth = 0.08f;
        /// <summary>Extra grip lost on a wet painted line (fraction at full wetness).</summary>
        public const float WetPaintPenalty = 0.15f;

        /// <summary>True when lateral (signed offset from the centre of laneCount lanes) lies on a lane boundary line.</summary>
        public static bool IsOnPaintedLine(float lateralFromCenter, int laneCount, float laneWidth, float lineHalfWidth = LineHalfWidth)
        {
            if (laneCount < 1 || laneWidth <= 0f) return false;
            float halfWidth = laneCount * laneWidth * 0.5f;
            if (lateralFromCenter < -halfWidth - lineHalfWidth || lateralFromCenter > halfWidth + lineHalfWidth) return false;
            // Boundaries at -halfWidth + k * laneWidth, k = 0..laneCount.
            float rel = (lateralFromCenter + halfWidth) / laneWidth;
            float nearest = MathUtil.Round(rel);
            float dist = MathUtil.Abs(rel - nearest) * laneWidth;
            return dist <= lineHalfWidth;
        }

        /// <summary>Surface type at a lateral position on a segment of the given kind.</summary>
        public static SurfaceType Classify(RoadSegmentKind kind, float lateralFromCenter, int laneCount, float laneWidth, bool offCarriageway = false)
        {
            if (offCarriageway) return SurfaceType.Concrete;
            if (IsOnPaintedLine(lateralFromCenter, laneCount, laneWidth)) return SurfaceType.PaintedLine;
            if (kind == RoadSegmentKind.Bridge || kind == RoadSegmentKind.Overpass) return SurfaceType.Concrete;
            return SurfaceType.Asphalt;
        }

        /// <summary>Roughness for a surface type (0 smooth .. 1 very bumpy).</summary>
        public static float Roughness(SurfaceType type)
        {
            switch (type)
            {
                case SurfaceType.Concrete: return 0.18f;
                case SurfaceType.PaintedLine: return 0.05f;
                case SurfaceType.Metal: return 0.3f;
                case SurfaceType.Gravel: return 0.7f;
                case SurfaceType.Grass: return 0.6f;
                case SurfaceType.Curb: return 0.5f;
                default: return 0.1f;
            }
        }

        /// <summary>Builds the surface state: base grip of the type × the weather grip multiplier, with an extra wet-paint penalty.</summary>
        public static SurfaceState Build(SurfaceType type, float wetness, float weatherGripMultiplier)
        {
            wetness = MathUtil.Clamp01(wetness);
            float grip = SurfaceState.BaseGrip(type) * MathUtil.Clamp(weatherGripMultiplier, 0.05f, 1.5f);
            if (type == SurfaceType.PaintedLine) grip *= 1f - WetPaintPenalty * wetness;
            return new SurfaceState { Type = type, Wetness = wetness, GripMultiplier = grip, Roughness = Roughness(type) };
        }
    }
}
