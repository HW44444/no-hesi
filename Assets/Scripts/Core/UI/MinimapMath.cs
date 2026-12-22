namespace NoHesi.Core.UI
{
    /// <summary>
    /// Projection of world-space points onto the minimap panel: the map is centred on the player,
    /// rotated so the player's heading points up, and scaled by speed (more road ahead when fast).
    /// Panel coordinates are y-down pixels inside the minimap element.
    /// </summary>
    public static class MinimapMath
    {
        /// <summary>Heading in radians from a world forward vector (x east, z north); 0 = +z, clockwise positive when viewed from above.</summary>
        public static float HeadingRad(float forwardX, float forwardZ)
        {
            if (MathUtil.Abs(forwardX) < 1e-6f && MathUtil.Abs(forwardZ) < 1e-6f) return 0f;
            return MathUtil.Atan2(forwardX, forwardZ);
        }

        /// <summary>Half-extent in metres shown around the player for a speed (lerp from minM at rest to maxM at speedMaxMs).</summary>
        public static float ExtentM(float speedMs, float minM, float maxM, float speedMaxMs)
        {
            if (speedMaxMs <= 0f) return maxM;
            return MathUtil.Lerp(minM, maxM, MathUtil.Abs(speedMs) / speedMaxMs);
        }

        public static float PixelsPerMeter(float halfSizePx, float extentM) => extentM <= 0f ? 0f : halfSizePx / extentM;

        /// <summary>Vertical centre of the player marker: pushed down so more of the map is ahead (lookAhead 0 = centre, 1 = bottom edge).</summary>
        public static float PlayerCenterY(float sizePx, float lookAheadFraction) => sizePx * (0.5f + 0.5f * MathUtil.Clamp01(lookAheadFraction));

        /// <summary>Projects a world offset from the player (dx east, dz north) into panel pixels.</summary>
        public static void Project(float dx, float dz, float headingRad, float pxPerM, float centerX, float centerY, out float px, out float py)
        {
            float c = MathUtil.Cos(headingRad), s = MathUtil.Sin(headingRad);
            float right = dx * c - dz * s;
            float ahead = dx * s + dz * c;
            px = centerX + right * pxPerM;
            py = centerY - ahead * pxPerM;
        }

        /// <summary>True when a projected point lies inside a square panel of the given size (with a margin in pixels).</summary>
        public static bool Inside(float px, float py, float sizePx, float marginPx = 0f)
            => px >= -marginPx && py >= -marginPx && px <= sizePx + marginPx && py <= sizePx + marginPx;

        /// <summary>Clamps a point to the panel edge (for off-map police/traffic markers that should still indicate a direction).</summary>
        public static void ClampToPanel(ref float px, ref float py, float sizePx, float inset)
        {
            px = MathUtil.Clamp(px, inset, sizePx - inset);
            py = MathUtil.Clamp(py, inset, sizePx - inset);
        }

        /// <summary>
        /// Lanes of the road at a distance, fractional inside a taper: the count at the start of the drawn stretch plus the
        /// changes on the way (negative = lanes dropped), each spread over its taper.
        /// </summary>
        public static float LanesAt(float lanesAtStart, float[] taperStartM, float[] laneChange, int count, float taperLengthM, float distanceM)
        {
            float lanes = lanesAtStart, length = MathUtil.Max(0.1f, taperLengthM);
            for (int i = 0; i < count; i++) lanes += laneChange[i] * MathUtil.Clamp01((distanceM - taperStartM[i]) / length);
            return MathUtil.Max(1f, lanes);
        }

        /// <summary>Road line width in pixels for the lane count (wider roads draw thicker) clamped to a sensible range.</summary>
        public static float RoadWidthPx(float laneCount, float laneWidthM, float pxPerM, float minPx = 2f, float maxPx = 14f)
        {
            float w = MathUtil.Max(1f, laneCount) * MathUtil.Max(0f, laneWidthM) * 2f * pxPerM;
            return MathUtil.Clamp(w, minPx, maxPx);
        }
    }
}
