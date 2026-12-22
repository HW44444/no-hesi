namespace NoHesi.Core.UI
{
    /// <summary>
    /// The way a reward popup takes from the event on the road to its place by the money (design §13.1), without ever
    /// covering the middle of the screen, which the design keeps clear (the central 40 % × 40 %): a popup that starts there
    /// is moved to the nearest side of it, and one whose straight way home would cross it goes around the corner. All
    /// positions are the label's top left corner in panel pixels (y down); the size is the label's.
    /// </summary>
    public static class PopupFlight
    {
        /// <summary>Share of the width and height in the middle of the screen that stays clear.</summary>
        public const float ClearFraction = 0.4f;

        /// <summary>The label positions that would cover the clear zone: the zone, grown by the label's size to the left and up.</summary>
        static void Forbidden(float w, float h, float labelW, float labelH, out float left, out float top, out float right, out float bottom)
        {
            float margin = (1f - ClearFraction) * 0.5f;
            left = w * margin - labelW; right = w * (1f - margin);
            top = h * margin - labelH; bottom = h * (1f - margin);
        }

        /// <summary>True when a label at this position covers part of the clear zone.</summary>
        public static bool Covers(float x, float y, float w, float h, float labelW, float labelH)
        {
            Forbidden(w, h, labelW, labelH, out float l, out float t, out float r, out float b);
            return x > l + 0.01f && x < r - 0.01f && y > t + 0.01f && y < b - 0.01f;
        }

        /// <summary>Puts a start position on the screen and out of the clear zone (sideways or down, whichever is nearer).</summary>
        public static void ClampStart(ref float x, ref float y, float w, float h, float labelW, float labelH)
        {
            x = MathUtil.Clamp(x, 0f, MathUtil.Max(0f, w - labelW));
            y = MathUtil.Clamp(y, 0f, MathUtil.Max(0f, h - labelH));
            if (!Covers(x, y, w, h, labelW, labelH)) return;
            Forbidden(w, h, labelW, labelH, out float l, out _, out float r, out float b);
            float toLeft = x - l, toRight = r - x, down = b - y;
            if (down <= toLeft && down <= toRight) y = b;
            else x = toLeft <= toRight ? l : r;
        }

        /// <summary>
        /// Position with 'remaining01' of the way still to go (1 = at the start, 0 = in its place). The place (endX, endY) is
        /// expected outside the clear zone, as the money readout is.
        /// </summary>
        public static void Position(float startX, float startY, float endX, float endY, float w, float h, float labelW, float labelH, float remaining01, out float x, out float y)
        {
            float remaining = MathUtil.Clamp01(remaining01);
            ClampStart(ref startX, ref startY, w, h, labelW, labelH);
            if (!Crosses(startX, startY, endX, endY, w, h, labelW, labelH))
            {
                x = MathUtil.Lerp(endX, startX, remaining);
                y = MathUtil.Lerp(endY, startY, remaining);
                return;
            }
            Forbidden(w, h, labelW, labelH, out float l, out float t, out float r, out float b);
            // Up the right side and along the top, or along the bottom and up the left side: the shorter one that is clear.
            bool overOk = !Crosses(startX, startY, r, t, w, h, labelW, labelH) && !Crosses(r, t, endX, endY, w, h, labelW, labelH);
            bool underOk = !Crosses(startX, startY, l, b, w, h, labelW, labelH) && !Crosses(l, b, endX, endY, w, h, labelW, labelH);
            float over = Distance(startX, startY, r, t) + Distance(r, t, endX, endY);
            float under = Distance(startX, startY, l, b) + Distance(l, b, endX, endY);
            bool goOver = overOk && (!underOk || over <= under);
            float cornerX = goOver ? r : l, cornerY = goOver ? t : b;
            float first = Distance(startX, startY, cornerX, cornerY), second = Distance(cornerX, cornerY, endX, endY);
            float left = remaining * (first + second);
            if (left > second)
            {
                float k = (left - second) / MathUtil.Max(1e-3f, first);
                x = MathUtil.Lerp(cornerX, startX, k); y = MathUtil.Lerp(cornerY, startY, k);
            }
            else
            {
                float k = left / MathUtil.Max(1e-3f, second);
                x = MathUtil.Lerp(endX, cornerX, k); y = MathUtil.Lerp(endY, cornerY, k);
            }
        }

        static float Distance(float ax, float ay, float bx, float by) => MathUtil.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));

        /// <summary>True when the straight line between two label positions passes through the clear zone (slab test).</summary>
        static bool Crosses(float ax, float ay, float bx, float by, float w, float h, float labelW, float labelH)
        {
            Forbidden(w, h, labelW, labelH, out float l, out float t, out float r, out float b);
            float enter = 0f, leave = 1f;
            return Slab(ax, bx - ax, l + 0.01f, r - 0.01f, ref enter, ref leave) && Slab(ay, by - ay, t + 0.01f, b - 0.01f, ref enter, ref leave) && enter < leave;
        }

        static bool Slab(float from, float delta, float min, float max, ref float enter, ref float leave)
        {
            if (MathUtil.Abs(delta) < 1e-6f) return from > min && from < max;
            float a = (min - from) / delta, b = (max - from) / delta;
            if (a > b) { float s = a; a = b; b = s; }
            enter = MathUtil.Max(enter, a);
            leave = MathUtil.Min(leave, b);
            return enter < leave;
        }
    }
}
