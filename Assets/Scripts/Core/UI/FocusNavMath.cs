namespace NoHesi.Core.UI
{
    /// <summary>A menu navigation direction (keyboard arrows / WASD, d-pad, left stick).</summary>
    public enum NavDirection { None = 0, Up = -1, Down = 1, Left = -2, Right = 2 }

    /// <summary>Screen rectangle of a focusable element in panel pixels (y down).</summary>
    public struct NavRect
    {
        public float X, Y, W, H;

        public NavRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }

        /// <summary>False until the element has been laid out (zero or NaN size).</summary>
        public bool Valid => W > 0f && H > 0f && !float.IsNaN(X) && !float.IsNaN(Y) && !float.IsNaN(W) && !float.IsNaN(H);
    }

    /// <summary>
    /// Which element a menu highlight moves to. Two strategies, both pure index arithmetic over the items of
    /// one focus group:
    /// <list type="bullet">
    /// <item><see cref="NextSpatial"/>: from the laid-out rectangles, the nearest usable item in the pressed
    /// direction (what the player sees: tab rows, card grids of any width, two-column forms).</item>
    /// <item><see cref="NextLinear"/>: reading order with wrap-around, optionally as a fixed-column grid; used
    /// before the first layout pass and when nothing lies in the pressed direction, so every item stays
    /// reachable.</item>
    /// </list>
    /// Disabled / hidden items are skipped by both. Nothing allocates.
    /// </summary>
    public static class FocusNavMath
    {
        /// <summary>Weight of sideways misalignment against forward distance when ranking candidates.</summary>
        public const float OrthoWeight = 2f;
        /// <summary>A candidate that does not overlap the current item sideways may be at most this many times further sideways than forward (plus the current item's own size).</summary>
        public const float ConeSlope = 2f;
        /// <summary>Pixels two rectangles may overlap along the pressed direction and still count as one after the other (layout rounding).</summary>
        public const float EdgeTolerance = 1f;

        static bool Usable(bool[] enabled, int i) => enabled == null || (i < enabled.Length && enabled[i]);

        /// <summary>
        /// The usable index at or after <paramref name="preferred"/> (clamped into range, wrapping past the end).
        /// With nothing usable the clamped index itself comes back; -1 for an empty list.
        /// </summary>
        public static int FirstEnabled(bool[] enabled, int count, int preferred)
        {
            if (count <= 0) return -1;
            if (preferred < 0) preferred = 0;
            if (preferred >= count) preferred = count - 1;
            for (int k = 0; k < count; k++)
            {
                int i = (preferred + k) % count;
                if (Usable(enabled, i)) return i;
            }
            return preferred;
        }

        /// <summary>
        /// Reading-order movement. <paramref name="columns"/> ≤ 1: a list, Up / Left = previous, Down / Right =
        /// next, wrapping at both ends. <paramref name="columns"/> &gt; 1: a grid filled row by row; Left / Right
        /// step through the reading order, Up / Down stay in the column (a short last row gives its last item) and
        /// wrap between the first and the last row. Unusable items are stepped over; with nothing else usable the
        /// current index comes back.
        /// </summary>
        public static int NextLinear(int current, int count, NavDirection dir, int columns, bool[] enabled)
        {
            if (count <= 0) return -1;
            if (current < 0) current = 0;
            if (current >= count) current = count - 1;
            if (dir == NavDirection.None) return current;
            int next = current;
            for (int tries = 0; tries < count; tries++)
            {
                next = StepOnce(next, count, dir, columns);
                if (next == current) return current;
                if (Usable(enabled, next)) return next;
            }
            return current;
        }

        static int StepOnce(int i, int count, NavDirection dir, int columns)
        {
            bool vertical = dir == NavDirection.Up || dir == NavDirection.Down;
            if (columns <= 1 || !vertical)
            {
                int step = dir == NavDirection.Up || dir == NavDirection.Left ? -1 : 1;
                return ((i + step) % count + count) % count;
            }
            int lastRow = (count - 1) / columns;
            if (dir == NavDirection.Down)
            {
                int n = i + columns;
                if (n < count) return n;
                return i / columns < lastRow ? count - 1 : i % columns;
            }
            int up = i - columns;
            if (up >= 0) return up;
            up = lastRow * columns + i % columns;
            return up < count ? up : count - 1;
        }

        /// <summary>
        /// The nearest usable item in the pressed direction, judged from the rectangles. A candidate must start
        /// at or beyond the current item's far edge (a wide control in the row above a narrow one is not "to its
        /// left"); it is ranked by forward gap plus <see cref="OrthoWeight"/> × the
        /// sideways gap (0 when the two overlap sideways), then by centre offset, then by closeness in list
        /// order. Candidates far off to the side (outside <see cref="ConeSlope"/>) are ignored. When nothing
        /// lies that way the move wraps to the far end of the same row / column. Returns the current index when
        /// there is nowhere to go, and -1 when the current item has no layout yet (use <see cref="NextLinear"/>).
        /// </summary>
        public static int NextSpatial(NavRect[] rects, bool[] enabled, int count, int current, NavDirection dir)
        {
            if (rects == null || count <= 0 || count > rects.Length || current < 0 || current >= count || dir == NavDirection.None) return -1;
            NavRect c = rects[current];
            if (!c.Valid) return -1;
            bool horizontal = dir == NavDirection.Left || dir == NavDirection.Right;
            float sign = dir == NavDirection.Right || dir == NavDirection.Down ? 1f : -1f;

            Forward(c, horizontal, sign, out _, out float curFar, out _);
            Ortho(c, horizontal, out float curOa, out float curOb);
            float curOrthoCentre = (curOa + curOb) * 0.5f;
            float curOrthoSize = curOb - curOa;

            int best = -1;
            float bestScore = float.MaxValue, bestOffset = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (i == current || !Usable(enabled, i)) continue;
                NavRect r = rects[i];
                if (!r.Valid) continue;
                Forward(r, horizontal, sign, out float near, out _, out _);
                if (near < curFar - EdgeTolerance) continue;                      // overlaps or lies behind: not "that way"
                Ortho(r, horizontal, out float oa, out float ob);
                float primaryGap = MathUtil.Max(0f, near - curFar);
                float orthoGap = MathUtil.Max(0f, MathUtil.Max(oa - curOb, curOa - ob));
                if (orthoGap > ConeSlope * primaryGap + curOrthoSize) continue;   // far off to the side
                float score = primaryGap + OrthoWeight * orthoGap;
                float offset = MathUtil.Abs((oa + ob) * 0.5f - curOrthoCentre);
                if (Better(score, offset, i, bestScore, bestOffset, best, current)) { best = i; bestScore = score; bestOffset = offset; }
            }
            if (best >= 0) return best;

            // Nothing that way: wrap to the far end of the same row / column (items overlapping sideways, self included).
            Forward(c, horizontal, sign, out float selfNear, out _, out _);
            float bestNear = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (i == current || !Usable(enabled, i)) continue;
                NavRect r = rects[i];
                if (!r.Valid) continue;
                Ortho(r, horizontal, out float oa, out float ob);
                if (MathUtil.Min(ob, curOb) - MathUtil.Max(oa, curOa) <= 0f) continue;   // another row / column
                Forward(r, horizontal, sign, out float near, out _, out _);
                if (near >= selfNear - 0.01f) continue;                                  // not behind the current item
                float offset = MathUtil.Abs((oa + ob) * 0.5f - curOrthoCentre);
                if (Better(near, offset, i, bestNear, bestOffset, best, current)) { best = i; bestNear = near; bestOffset = offset; }
            }
            return best >= 0 ? best : current;
        }

        /// <summary>
        /// The move the menus use: spatial when the layout can answer and finds another item, otherwise reading
        /// order (the grid form only while there is no layout yet), so a press always goes somewhere when any
        /// other usable item exists.
        /// </summary>
        public static int Next(NavRect[] rects, bool[] enabled, int count, int current, NavDirection dir, int columns)
        {
            if (count <= 0) return -1;
            int spatial = NextSpatial(rects, enabled, count, current, dir);
            if (spatial >= 0 && spatial != current) return spatial;
            return NextLinear(current, count, dir, spatial < 0 ? columns : 0, enabled);
        }

        static bool Better(float score, float offset, int index, float bestScore, float bestOffset, int best, int current)
        {
            const float eps = 0.01f;
            if (best < 0) return true;
            if (score < bestScore - eps) return true;
            if (score > bestScore + eps) return false;
            if (offset < bestOffset - eps) return true;
            if (offset > bestOffset + eps) return false;
            return MathUtil.Abs(index - current) < MathUtil.Abs(best - current);
        }

        /// <summary>Extent of a rectangle along the pressed direction, mirrored so "further that way" is always larger.</summary>
        static void Forward(in NavRect r, bool horizontal, float sign, out float near, out float far, out float centre)
        {
            float a = horizontal ? r.X : r.Y;
            float b = a + (horizontal ? r.W : r.H);
            if (sign > 0f) { near = a; far = b; } else { near = -b; far = -a; }
            centre = (near + far) * 0.5f;
        }

        static void Ortho(in NavRect r, bool horizontal, out float a, out float b)
        {
            a = horizontal ? r.Y : r.X;
            b = a + (horizontal ? r.H : r.W);
        }
    }

    /// <summary>
    /// Key repeat for a held direction: the press moves at once, then again after <see cref="DelayS"/> and every
    /// <see cref="IntervalS"/> while it stays held. Feed it the direction read this frame.
    /// </summary>
    public sealed class NavRepeat
    {
        /// <summary>Seconds a direction is held before it starts repeating.</summary>
        public float DelayS = 0.4f;
        /// <summary>Seconds between repeats.</summary>
        public float IntervalS = 0.12f;

        NavDirection held;
        float timer;

        public NavDirection Held => held;

        /// <summary>Returns the direction to move by this frame, or None.</summary>
        public NavDirection Step(NavDirection dir, float dt)
        {
            if (dir == NavDirection.None) { held = NavDirection.None; return NavDirection.None; }
            if (dir != held) { held = dir; timer = MathUtil.Max(0f, DelayS); return dir; }
            timer -= MathUtil.Max(0f, dt);
            if (timer > 0f) return NavDirection.None;
            timer = MathUtil.Max(0.02f, IntervalS);
            return dir;
        }

        /// <summary>Forgets the held direction (the next press moves at once).</summary>
        public void Reset() { held = NavDirection.None; timer = 0f; }

        /// <summary>Marks a direction as already held, so it does not count as a new press (it still repeats after the delay).</summary>
        public void Prime(NavDirection dir) { held = dir; timer = MathUtil.Max(0f, DelayS); }
    }

    /// <summary>
    /// Input lock-out for a screen that has just opened: nothing is accepted until <c>lockoutS</c> have passed
    /// and every navigation, submit and cancel control has been seen released. Keeps the keys the player is
    /// still holding from the ride (brake on Space, steering on A / D) and the press that opened the screen
    /// from acting on it.
    /// </summary>
    public sealed class NavInputGate
    {
        bool armed = true;
        float remaining;

        /// <summary>True once input is accepted.</summary>
        public bool Armed => armed;

        /// <summary>Closes the gate for at least <paramref name="lockoutS"/> seconds.</summary>
        public void Close(float lockoutS) { armed = false; remaining = MathUtil.Max(0f, lockoutS); }

        /// <summary>Opens the gate at once.</summary>
        public void Open() { armed = true; remaining = 0f; }

        /// <summary>Advances the lock-out. <paramref name="anyHeld"/>: a navigation / submit / cancel control is down this frame. Returns <see cref="Armed"/>.</summary>
        public bool Step(float dt, bool anyHeld)
        {
            if (armed) return true;
            remaining -= MathUtil.Max(0f, dt);
            if (remaining <= 0f && !anyHeld) armed = true;
            return armed;
        }
    }
}
