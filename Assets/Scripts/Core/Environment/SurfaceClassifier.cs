namespace NoHesi.Core
{
    /// <summary>
    /// Maps a position on the carriageway and the segment kind to a surface type and builds the
    /// SurfaceState the tyre model consumes. Painted lines sit on every lane boundary (including the
    /// two edges); bridge and overpass decks are concrete with a metal expansion grate across the
    /// deck at every joint; everything else is asphalt. Grip factors follow design §6.6
    /// (asphalt 1.0, painted line 0.85, concrete 0.95, metal grate 0.7, wet painted line 0.55).
    /// </summary>
    public static class SurfaceClassifier
    {
        /// <summary>Half width of a painted lane line, metres.</summary>
        public const float LineHalfWidth = 0.08f;
        /// <summary>Extra grip lost on a wet painted line (fraction at full wetness): 0.85 · (1 − 0.35) = 0.55, design §6.6.</summary>
        public const float WetPaintPenalty = 0.35f;
        /// <summary>Spacing of the expansion joints along a bridge or overpass deck, metres.</summary>
        public const float DeckJointSpacingM = 24f;
        /// <summary>Half width (along the road) of the metal grate covering a deck joint, metres.</summary>
        public const float DeckJointHalfWidth = 0.35f;

        /// <summary>True when a distance along the road lies on a deck expansion joint (joints every DeckJointSpacingM, the first at half a spacing).</summary>
        public static bool IsOnDeckJoint(float distanceAlong, float jointSpacingM = DeckJointSpacingM, float jointHalfWidth = DeckJointHalfWidth)
        {
            if (jointSpacingM <= 0f || jointHalfWidth <= 0f) return false;
            float phase = distanceAlong - jointSpacingM * MathUtil.Floor(distanceAlong / jointSpacingM);   // 0..spacing
            return MathUtil.Abs(phase - jointSpacingM * 0.5f) <= jointHalfWidth;
        }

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

        /// <summary>Surface type at a lateral position on a segment of the given kind (no deck joints).</summary>
        public static SurfaceType Classify(RoadSegmentKind kind, float lateralFromCenter, int laneCount, float laneWidth, bool offCarriageway = false)
            => Classify(kind, lateralFromCenter, laneCount, laneWidth, offCarriageway, float.NaN);

        /// <summary>
        /// Surface type at a position on a segment of the given kind. On bridge and overpass decks the metal
        /// expansion grate at each joint (every DeckJointSpacingM along the road) spans the whole carriageway and
        /// takes precedence over the painted lines; pass NaN for distanceAlong to ignore joints.
        /// </summary>
        public static SurfaceType Classify(RoadSegmentKind kind, float lateralFromCenter, int laneCount, float laneWidth, bool offCarriageway, float distanceAlong)
        {
            if (offCarriageway) return SurfaceType.Concrete;
            bool deck = kind == RoadSegmentKind.Bridge || kind == RoadSegmentKind.Overpass;
            if (deck && !float.IsNaN(distanceAlong) && IsOnDeckJoint(distanceAlong)) return SurfaceType.Metal;
            if (IsOnPaintedLine(lateralFromCenter, laneCount, laneWidth)) return SurfaceType.PaintedLine;
            if (deck) return SurfaceType.Concrete;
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
