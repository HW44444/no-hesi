using NoHesi.Core;
using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class UpcomingEventFormatTests
    {
        [TestCase("LeftCurve", UpcomingArrow.Left)]
        [TestCase("RightCurve", UpcomingArrow.Right)]
        [TestCase("LaneDrop", UpcomingArrow.MergeLeft)]
        [TestCase("LaneGain", UpcomingArrow.Straight)]
        [TestCase("Tunnel", UpcomingArrow.Tunnel)]
        [TestCase("Bridge", UpcomingArrow.Bridge)]
        [TestCase("Overpass", UpcomingArrow.Bridge)]
        [TestCase("Nonsense", UpcomingArrow.None)]
        [TestCase(null, UpcomingArrow.None)]
        public void Arrows(string kind, UpcomingArrow expected) => Assert.AreEqual(expected, UpcomingEventFormat.ArrowFor(kind));

        [Test] public void LaneDropSide() { Assert.AreEqual(UpcomingArrow.MergeRight, UpcomingEventFormat.ArrowFor("LaneDrop", true)); Assert.AreEqual(UpcomingArrow.MergeLeft, UpcomingEventFormat.ArrowFor("LaneDrop", false)); }

        [Test]
        public void Glyphs_NonEmptyForKnownArrows()
        {
            foreach (UpcomingArrow a in System.Enum.GetValues(typeof(UpcomingArrow)))
            {
                string g = UpcomingEventFormat.Glyph(a);
                if (a == UpcomingArrow.None) Assert.AreEqual("", g); else Assert.IsNotEmpty(g);
                Assert.AreSame(g, UpcomingEventFormat.Glyph(a));
            }
        }

        [TestCase(1f / 100f, "TIGHT")]
        [TestCase(1f / 150f, "TIGHT")]
        [TestCase(1f / 200f, "CURVE")]
        [TestCase(1f / 400f, "SWEEPER")]
        [TestCase(1f / 900f, "SWEEPER")]
        [TestCase(-1f / 100f, "TIGHT")]
        public void CurveClass(float curvature, string expected) => Assert.AreEqual(expected, UpcomingEventFormat.CurveClass(curvature));

        [Test]
        public void Labels()
        {
            Assert.AreEqual("TIGHT LEFT", UpcomingEventFormat.Label("LeftCurve", 0.02f));
            Assert.AreEqual("RIGHT SWEEPER", UpcomingEventFormat.Label("RightCurve", 0.001f));
            Assert.AreEqual("LEFT CURVE", UpcomingEventFormat.Label("LeftCurve", 0.004f));
            Assert.AreEqual("LANE ENDS", UpcomingEventFormat.Label("LaneDrop", 1f));
            Assert.AreEqual("LANES END", UpcomingEventFormat.Label("LaneDrop", 2f));
            Assert.AreEqual("TUNNEL", UpcomingEventFormat.Label("Tunnel", 300f));
            Assert.AreEqual("", UpcomingEventFormat.Label("Nope", 0f));
            Assert.AreSame(UpcomingEventFormat.Label("Tunnel", 1f), UpcomingEventFormat.Label("Tunnel", 2f));
        }

        [TestCase(184f, 180)]
        [TestCase(185f, 190)]
        [TestCase(0f, 0)]
        [TestCase(-20f, 0)]
        [TestCase(999f, 1000)]
        public void DistanceRounded(float m, int expected) => Assert.AreEqual(expected, UpcomingEventFormat.DistanceRounded(m));

        [Test] public void DistanceRounded_CustomStep() { Assert.AreEqual(150, UpcomingEventFormat.DistanceRounded(160f, 50f)); Assert.AreEqual(7, UpcomingEventFormat.DistanceRounded(7.2f, 0f)); }

        [TestCase(184f, SpeedUnit.Kmh, 180, " m")]
        [TestCase(600f, SpeedUnit.Kmh, 600, " m")]
        [TestCase(100f, SpeedUnit.Mph, 350, " ft")]     // 328 ft
        [TestCase(600f, SpeedUnit.Mph, 1950, " ft")]    // 1969 ft
        [TestCase(-3f, SpeedUnit.Mph, 0, " ft")]
        public void DistanceDisplay_FollowsTheUnits(float m, SpeedUnit unit, int expected, string suffix)
        {
            Assert.AreEqual(expected, UpcomingEventFormat.DistanceDisplay(m, unit));
            Assert.AreEqual(suffix, UpcomingEventFormat.DistanceSuffix(unit));
        }

        [Test]
        public void Urgency_And_Relevance()
        {
            Assert.AreEqual(1f, UpcomingEventFormat.Urgency(0f));
            Assert.AreEqual(0.5f, UpcomingEventFormat.Urgency(150f), 1e-6f);
            Assert.AreEqual(0f, UpcomingEventFormat.Urgency(900f));
            Assert.IsTrue(UpcomingEventFormat.IsRelevant("LeftCurve", 100f, 600f));
            Assert.IsFalse(UpcomingEventFormat.IsRelevant("LeftCurve", 700f, 600f));
            Assert.IsFalse(UpcomingEventFormat.IsRelevant("Unknown", 100f, 600f));
            Assert.IsFalse(UpcomingEventFormat.IsRelevant("", 100f, 600f));
            Assert.IsFalse(UpcomingEventFormat.IsRelevant("Tunnel", -5f, 600f));
        }
    
        [Test]
        public void IsUpcoming_LeavesOutTheSegmentThePlayerIsIn()
        {
            // The road reports the curve / tunnel the bike is already inside at 0 m for its whole length.
            Assert.IsFalse(UpcomingEventFormat.IsUpcoming("LeftCurve", 0f, 600f, 5f));
            Assert.IsFalse(UpcomingEventFormat.IsUpcoming("Tunnel", 5f, 600f, 5f));
            Assert.IsTrue(UpcomingEventFormat.IsUpcoming("Tunnel", 5.1f, 600f, 5f));
            Assert.IsTrue(UpcomingEventFormat.IsUpcoming("LaneDrop", 400f, 600f, 5f));
            Assert.IsFalse(UpcomingEventFormat.IsUpcoming("LaneDrop", 700f, 600f, 5f), "past the lookahead");
            Assert.IsFalse(UpcomingEventFormat.IsUpcoming("Unknown", 100f, 600f, 5f));
            Assert.IsFalse(UpcomingEventFormat.IsUpcoming("LaneDrop", float.NaN, 600f, 5f));
            Assert.IsTrue(UpcomingEventFormat.IsRelevant("LeftCurve", 0f, 600f), "IsRelevant itself still accepts 0 m");
        }

        [Test]
        public void LaneDrop_GlyphPointsAwayFromTheLaneThatEnds()
        {
            // A lane ending on the left sends the rider right, and the other way round.
            Assert.AreEqual("▲►", UpcomingEventFormat.Glyph(UpcomingEventFormat.ArrowFor(UpcomingEventFormat.KindLaneDrop, true)));
            Assert.AreEqual("◄▲", UpcomingEventFormat.Glyph(UpcomingEventFormat.ArrowFor(UpcomingEventFormat.KindLaneDrop, false)));
            // Labels of two curves of the same kind differ by radius class, and are distinct literals.
            Assert.AreNotSame(UpcomingEventFormat.Label("LeftCurve", 0.02f), UpcomingEventFormat.Label("LeftCurve", 0.001f));
            Assert.AreNotSame(UpcomingEventFormat.Label("LaneDrop", 1f), UpcomingEventFormat.Label("LaneDrop", 2f));
        }
}
}
