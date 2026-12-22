using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class FocusNavMathTests
    {
        static bool[] All(int n) { var e = new bool[n]; for (int i = 0; i < n; i++) e[i] = true; return e; }

        // ------------------------------------------------------------------ first usable

        [Test]
        public void FirstEnabled_SkipsDisabledWrapsAndClamps()
        {
            var e = new[] { false, true, false, true };
            Assert.AreEqual(1, FocusNavMath.FirstEnabled(e, 4, 0), "a disabled first item hands over to the next usable one");
            Assert.AreEqual(1, FocusNavMath.FirstEnabled(e, 4, 1));
            Assert.AreEqual(3, FocusNavMath.FirstEnabled(e, 4, 2));
            Assert.AreEqual(3, FocusNavMath.FirstEnabled(e, 4, 99), "clamped to the last item");
            Assert.AreEqual(1, FocusNavMath.FirstEnabled(e, 4, -5));
            Assert.AreEqual(1, FocusNavMath.FirstEnabled(new[] { false, true, false, false }, 4, 2), "wraps past the end");
            Assert.AreEqual(2, FocusNavMath.FirstEnabled(new bool[4], 4, 2), "nothing usable: stays where it was asked to be");
            Assert.AreEqual(-1, FocusNavMath.FirstEnabled(e, 0, 0));
            Assert.AreEqual(2, FocusNavMath.FirstEnabled(null, 4, 2), "no mask = everything usable");
        }

        // ------------------------------------------------------------------ reading order

        [Test]
        public void Linear_List_WrapsBothWays()
        {
            var e = All(4);
            Assert.AreEqual(1, FocusNavMath.NextLinear(0, 4, NavDirection.Down, 0, e));
            Assert.AreEqual(0, FocusNavMath.NextLinear(3, 4, NavDirection.Down, 0, e));
            Assert.AreEqual(3, FocusNavMath.NextLinear(0, 4, NavDirection.Up, 0, e));
            Assert.AreEqual(2, FocusNavMath.NextLinear(1, 4, NavDirection.Right, 0, e), "right = next in a list");
            Assert.AreEqual(0, FocusNavMath.NextLinear(1, 4, NavDirection.Left, 0, e));
            Assert.AreEqual(2, FocusNavMath.NextLinear(2, 4, NavDirection.None, 0, e));
        }

        [Test]
        public void Linear_SkipsDisabled_AndStaysWhenAlone()
        {
            var e = new[] { true, false, false, true };
            Assert.AreEqual(3, FocusNavMath.NextLinear(0, 4, NavDirection.Down, 0, e));
            Assert.AreEqual(0, FocusNavMath.NextLinear(3, 4, NavDirection.Down, 0, e));
            Assert.AreEqual(3, FocusNavMath.NextLinear(0, 4, NavDirection.Up, 0, e));
            var only = new[] { false, true, false };
            Assert.AreEqual(1, FocusNavMath.NextLinear(1, 3, NavDirection.Down, 0, only), "the only usable item keeps the highlight");
            Assert.AreEqual(1, FocusNavMath.NextLinear(1, 3, NavDirection.Up, 0, only));
            Assert.AreEqual(0, FocusNavMath.NextLinear(0, 1, NavDirection.Down, 0, All(1)));
            Assert.AreEqual(-1, FocusNavMath.NextLinear(0, 0, NavDirection.Down, 0, null));
        }

        [Test]
        public void Linear_Grid_KeepsTheColumn()
        {
            // 3 columns, 8 items:  0 1 2 / 3 4 5 / 6 7
            var e = All(8);
            Assert.AreEqual(4, FocusNavMath.NextLinear(1, 8, NavDirection.Down, 3, e));
            Assert.AreEqual(7, FocusNavMath.NextLinear(4, 8, NavDirection.Down, 3, e));
            Assert.AreEqual(1, FocusNavMath.NextLinear(7, 8, NavDirection.Down, 3, e), "bottom row wraps to the top of its column");
            Assert.AreEqual(7, FocusNavMath.NextLinear(5, 8, NavDirection.Down, 3, e), "a short last row gives its last item");
            Assert.AreEqual(6, FocusNavMath.NextLinear(0, 8, NavDirection.Up, 3, e), "top row wraps to the bottom of its column");
            Assert.AreEqual(7, FocusNavMath.NextLinear(2, 8, NavDirection.Up, 3, e), "missing cell in the last row: its last item");
            Assert.AreEqual(3, FocusNavMath.NextLinear(2, 8, NavDirection.Right, 3, e), "left / right follow the reading order");
            Assert.AreEqual(7, FocusNavMath.NextLinear(0, 8, NavDirection.Left, 3, e));
        }

        [Test]
        public void Linear_EveryItemIsReachable_WithRandomMasks()
        {
            var rng = new System.Random(7);
            for (int trial = 0; trial < 300; trial++)
            {
                int n = 1 + rng.Next(12);
                var e = new bool[n];
                int usable = 0;
                for (int i = 0; i < n; i++) { e[i] = rng.Next(3) != 0; if (e[i]) usable++; }
                if (usable == 0) continue;
                int at = FocusNavMath.FirstEnabled(e, n, 0);
                var seen = new bool[n];
                for (int step = 0; step < n * 2; step++)
                {
                    Assert.IsTrue(e[at], "never rests on an unusable item");
                    seen[at] = true;
                    at = FocusNavMath.NextLinear(at, n, NavDirection.Down, 0, e);
                }
                for (int i = 0; i < n; i++) Assert.AreEqual(e[i], seen[i], "Down visits exactly the usable items");
            }
        }

        // ------------------------------------------------------------------ spatial

        /// <summary>The shop: a header with Back at the right, three tabs at the left, then cards 4 per row (their buttons at the right of each card).</summary>
        static NavRect[] ShopLayout(out int tabs, out int back, out int cards)
        {
            var r = new NavRect[4 + 6];
            tabs = 0; back = 3; cards = 4;
            r[0] = new NavRect(64, 110, 220, 55);
            r[1] = new NavRect(292, 110, 220, 55);
            r[2] = new NavRect(520, 110, 220, 55);
            r[3] = new NavRect(1692, 40, 160, 55);
            for (int i = 0; i < 6; i++)
            {
                int col = i % 4, row = i / 4;
                r[4 + i] = new NavRect(60 + col * 416 + 240, 560 + row * 440, 140, 50);
            }
            return r;
        }

        [Test]
        public void Spatial_Grid_FollowsWhatIsOnScreen_NotAColumnCount()
        {
            var r = ShopLayout(out int tabs, out int back, out int cards);
            var e = All(r.Length);
            // Four cards per row on screen: Down from the first card is the fifth, whatever "columns" a caller believed in.
            Assert.AreEqual(cards + 4, FocusNavMath.NextSpatial(r, e, r.Length, cards + 0, NavDirection.Down));
            Assert.AreEqual(cards + 1, FocusNavMath.NextSpatial(r, e, r.Length, cards + 0, NavDirection.Right));
            Assert.AreEqual(cards + 2, FocusNavMath.NextSpatial(r, e, r.Length, cards + 3, NavDirection.Left));
            Assert.AreEqual(cards + 0, FocusNavMath.NextSpatial(r, e, r.Length, cards + 4, NavDirection.Up));
            Assert.AreEqual(cards + 0, FocusNavMath.NextSpatial(r, e, r.Length, cards + 3, NavDirection.Right), "the row wraps");
            Assert.AreEqual(cards + 5, FocusNavMath.NextSpatial(r, e, r.Length, cards + 4, NavDirection.Left), "the short row wraps inside itself");
        }

        [Test]
        public void Spatial_TabsAndBackAreReachableFromTheCards()
        {
            var r = ShopLayout(out int tabs, out int back, out int cards);
            var e = All(r.Length);
            int fromFirst = FocusNavMath.NextSpatial(r, e, r.Length, cards + 0, NavDirection.Up);
            Assert.That(fromFirst, Is.InRange(tabs, tabs + 2), "Up from the first card reaches the tab row");
            Assert.AreEqual(back, FocusNavMath.NextSpatial(r, e, r.Length, cards + 3, NavDirection.Up), "Up from the last column reaches Back");
            Assert.AreEqual(tabs + 1, FocusNavMath.NextSpatial(r, e, r.Length, tabs + 0, NavDirection.Right));
            Assert.AreEqual(tabs + 2, FocusNavMath.NextSpatial(r, e, r.Length, tabs + 1, NavDirection.Right));
            Assert.AreEqual(tabs + 0, FocusNavMath.NextSpatial(r, e, r.Length, tabs + 1, NavDirection.Left));
            int down = FocusNavMath.NextSpatial(r, e, r.Length, tabs + 1, NavDirection.Down);
            Assert.That(down, Is.GreaterThanOrEqualTo(cards), "Down from a tab enters the cards");

            // Every control can be reached from every other one with the four directions (plus the reading-order fallback).
            for (int start = 0; start < r.Length; start++)
            {
                var seen = new bool[r.Length];
                var queue = new System.Collections.Generic.Queue<int>();
                queue.Enqueue(start); seen[start] = true;
                while (queue.Count > 0)
                {
                    int at = queue.Dequeue();
                    foreach (var d in new[] { NavDirection.Up, NavDirection.Down, NavDirection.Left, NavDirection.Right })
                    {
                        int to = FocusNavMath.Next(r, e, r.Length, at, d, 0);
                        Assert.That(to, Is.InRange(0, r.Length - 1));
                        if (!seen[to]) { seen[to] = true; queue.Enqueue(to); }
                    }
                }
                for (int i = 0; i < r.Length; i++) Assert.IsTrue(seen[i], "item " + i + " reachable from " + start);
            }
        }

        [Test]
        public void Spatial_SkipsDisabledAndUnlaidOutItems()
        {
            var r = ShopLayout(out _, out _, out int cards);
            var e = All(r.Length);
            e[cards + 1] = false;
            Assert.AreEqual(cards + 2, FocusNavMath.NextSpatial(r, e, r.Length, cards + 0, NavDirection.Right), "a disabled Buy is stepped over");
            e[cards + 1] = true;
            r[cards + 1] = default;
            Assert.AreEqual(cards + 2, FocusNavMath.NextSpatial(r, e, r.Length, cards + 0, NavDirection.Right), "an item without layout is not a candidate");
        }

        [Test]
        public void Spatial_Form_StaysInItsColumn_AndIgnoresFarAwayDiagonals()
        {
            // Settings: right-aligned controls, one per row; lower down two binding buttons per row; Back under the list.
            var r = new[]
            {
                new NavRect(700, 100, 300, 50),   // 0 units
                new NavRect(960, 160, 40, 40),    // 1 toggle
                new NavRect(580, 220, 420, 40),   // 2 slider
                new NavRect(500, 900, 230, 44),   // 3 key binding (far below)
                new NavRect(742, 900, 250, 44),   // 4 pad binding
                new NavRect(840, 1000, 160, 50),  // 5 back
            };
            var e = All(r.Length);
            Assert.AreEqual(1, FocusNavMath.NextSpatial(r, e, r.Length, 0, NavDirection.Down));
            Assert.AreEqual(2, FocusNavMath.NextSpatial(r, e, r.Length, 1, NavDirection.Down));
            Assert.AreEqual(0, FocusNavMath.NextSpatial(r, e, r.Length, 1, NavDirection.Up));
            Assert.AreEqual(1, FocusNavMath.NextSpatial(r, e, r.Length, 1, NavDirection.Left), "a toggle 700 px above the bindings does not jump to them sideways");
            Assert.AreEqual(4, FocusNavMath.NextSpatial(r, e, r.Length, 3, NavDirection.Right));
            Assert.AreEqual(3, FocusNavMath.NextSpatial(r, e, r.Length, 4, NavDirection.Left));
            Assert.AreEqual(5, FocusNavMath.NextSpatial(r, e, r.Length, 4, NavDirection.Down));
            Assert.AreEqual(0, FocusNavMath.NextSpatial(r, e, r.Length, 5, NavDirection.Down), "the column wraps to its top");
            Assert.AreEqual(5, FocusNavMath.NextSpatial(r, e, r.Length, 0, NavDirection.Up), "and to its bottom");
            // Left on the toggle has nowhere to go spatially: the combined move falls back to reading order.
            Assert.AreEqual(0, FocusNavMath.Next(r, e, r.Length, 1, NavDirection.Left, 0));
        }

        [Test]
        public void Spatial_TiesGoToTheNearestInListOrder()
        {
            // Rows scrolled out of a list are all pinned to the same sliver under the viewport: the next one in order wins.
            var r = new[]
            {
                new NavRect(100, 100, 200, 40),
                new NavRect(100, 150, 200, 40),
                new NavRect(100, 200, 200, 1),
                new NavRect(100, 200, 200, 1),
                new NavRect(100, 200, 200, 1),
            };
            var e = All(r.Length);
            Assert.AreEqual(2, FocusNavMath.NextSpatial(r, e, r.Length, 1, NavDirection.Down));
            // And above the viewport: the one just before the current row.
            var up = new[]
            {
                new NavRect(100, 99, 200, 1),
                new NavRect(100, 99, 200, 1),
                new NavRect(100, 99, 200, 1),
                new NavRect(100, 100, 200, 40),
            };
            Assert.AreEqual(2, FocusNavMath.NextSpatial(up, All(4), 4, 3, NavDirection.Up));
        }

        [Test]
        public void Spatial_NeedsLayout_AndTheCombinedMoveFallsBack()
        {
            var r = new NavRect[4];   // nothing laid out yet
            var e = All(4);
            Assert.AreEqual(-1, FocusNavMath.NextSpatial(r, e, 4, 0, NavDirection.Down));
            Assert.AreEqual(1, FocusNavMath.Next(r, e, 4, 0, NavDirection.Down, 0), "reading order until the first layout pass");
            Assert.AreEqual(2, FocusNavMath.Next(r, e, 4, 0, NavDirection.Down, 2), "with the group's columns");
            Assert.AreEqual(-1, FocusNavMath.NextSpatial(null, e, 4, 0, NavDirection.Down));
            Assert.AreEqual(-1, FocusNavMath.NextSpatial(r, e, 9, 0, NavDirection.Down), "count beyond the buffer");
            Assert.AreEqual(-1, FocusNavMath.Next(r, e, 0, 0, NavDirection.Down, 0));
            Assert.IsFalse(new NavRect(0, 0, float.NaN, 10).Valid);
            Assert.IsFalse(new NavRect(0, 0, 0, 10).Valid);
            Assert.IsTrue(new NavRect(-5, -5, 1, 1).Valid);
        }

        [Test]
        public void Spatial_LoneItemStaysPut()
        {
            var r = new[] { new NavRect(10, 10, 100, 40) };
            foreach (var d in new[] { NavDirection.Up, NavDirection.Down, NavDirection.Left, NavDirection.Right })
            {
                Assert.AreEqual(0, FocusNavMath.NextSpatial(r, All(1), 1, 0, d));
                Assert.AreEqual(0, FocusNavMath.Next(r, All(1), 1, 0, d, 0));
            }
        }

        // ------------------------------------------------------------------ key repeat

        [Test]
        public void Repeat_PressMovesOnce_ThenAfterTheDelay_ThenAtTheInterval()
        {
            var rep = new NavRepeat { DelayS = 0.4f, IntervalS = 0.1f };
            Assert.AreEqual(NavDirection.Down, rep.Step(NavDirection.Down, 0.016f), "the press itself");
            int moves = 0;
            float t = 0f;
            while (t < 0.39f) { if (rep.Step(NavDirection.Down, 0.01f) != NavDirection.None) moves++; t += 0.01f; }
            Assert.AreEqual(0, moves, "nothing during the delay");
            moves = 0;
            for (int i = 0; i < 100; i++) if (rep.Step(NavDirection.Down, 0.01f) != NavDirection.None) moves++;
            Assert.That(moves, Is.InRange(9, 11), "one move per interval while held (1 s at 0.1 s)");
            Assert.AreEqual(NavDirection.None, rep.Step(NavDirection.None, 0.01f));
            Assert.AreEqual(NavDirection.Up, rep.Step(NavDirection.Up, 0.01f), "a new press moves at once");
            Assert.AreEqual(NavDirection.Left, rep.Step(NavDirection.Left, 0.01f), "changing direction counts as a press");
        }

        [Test]
        public void Repeat_PrimedDirectionIsNotANewPress()
        {
            var rep = new NavRepeat { DelayS = 0.4f, IntervalS = 0.1f };
            rep.Prime(NavDirection.Left);
            Assert.AreEqual(NavDirection.Left, rep.Held);
            Assert.AreEqual(NavDirection.None, rep.Step(NavDirection.Left, 0.1f), "a key that was already down does not move the highlight");
            rep.Reset();
            Assert.AreEqual(NavDirection.Left, rep.Step(NavDirection.Left, 0.1f));
            var zero = new NavRepeat { DelayS = 0f, IntervalS = 0f };
            zero.Step(NavDirection.Down, 0.01f);
            int moves = 0;
            for (int i = 0; i < 100; i++) if (zero.Step(NavDirection.Down, 0.001f) != NavDirection.None) moves++;
            Assert.Less(moves, 10, "a zero interval is floored, it does not move every frame");
        }

        // ------------------------------------------------------------------ input lock-out

        [Test]
        public void Gate_WaitsForTheLockout_AndForTheKeysToBeReleased()
        {
            var gate = new NavInputGate();
            Assert.IsTrue(gate.Armed, "a gate that was never closed accepts input");
            gate.Close(0.5f);
            Assert.IsFalse(gate.Armed);
            // Brake (Space) held for a second after the crash: the lock-out time passes, the gate stays shut.
            for (int i = 0; i < 100; i++) Assert.IsFalse(gate.Step(0.01f, true));
            Assert.IsTrue(gate.Step(0.01f, false), "opens on the first frame with everything released");
            Assert.IsTrue(gate.Step(0.01f, true), "and stays open");

            gate.Close(0.5f);
            for (int i = 0; i < 49; i++) Assert.IsFalse(gate.Step(0.01f, false), "released keys do not shorten the lock-out");
            gate.Step(0.01f, false);
            Assert.IsTrue(gate.Step(0.01f, false));

            gate.Close(0f);
            Assert.IsFalse(gate.Step(0f, true), "no lock-out still waits for the release");
            Assert.IsTrue(gate.Step(0f, false));
            gate.Close(10f);
            gate.Open();
            Assert.IsTrue(gate.Armed);
            gate.Close(-3f);
            Assert.IsTrue(gate.Step(-1f, false), "negative values are treated as zero");
        }
    }
}
