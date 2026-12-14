using NoHesi.Core;
using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class GaugeMathTests
    {
        [TestCase(14500f, 16000f)]
        [TestCase(11000f, 12000f)]
        [TestCase(9000f, 10000f)]
        [TestCase(0f, 1000f)]
        public void DialMax_RoundsUpToThousand(float redline, float expected) => Assert.AreEqual(expected, GaugeMath.DialMaxRpm(redline), 1e-3f);

        [Test] public void DialMax_AlwaysAboveRedline() { for (float r = 3000f; r <= 20000f; r += 137f) Assert.Greater(GaugeMath.DialMaxRpm(r), r); }

        [Test]
        public void RpmFraction_ClampsAndIsMonotonic()
        {
            Assert.AreEqual(0f, GaugeMath.RpmFraction(-100f, 16000f));
            Assert.AreEqual(1f, GaugeMath.RpmFraction(99999f, 16000f));
            Assert.AreEqual(0.5f, GaugeMath.RpmFraction(8000f, 16000f), 1e-6f);
            Assert.AreEqual(0f, GaugeMath.RpmFraction(5000f, 0f));
            Assert.AreEqual(0f, GaugeMath.RpmFraction(float.NaN, 16000f));
            float prev = -1f;
            for (float r = 0f; r <= 20000f; r += 50f) { float f = GaugeMath.RpmFraction(r, 16000f); Assert.GreaterOrEqual(f, prev); prev = f; }
        }

        [Test]
        public void Angle_SweepsClockwise()
        {
            Assert.AreEqual(-135f, GaugeMath.AngleDeg(0f, -135f, 270f), 1e-5f);
            Assert.AreEqual(0f, GaugeMath.AngleDeg(0.5f, -135f, 270f), 1e-5f);
            Assert.AreEqual(135f, GaugeMath.AngleDeg(1f, -135f, 270f), 1e-5f);
            Assert.AreEqual(135f, GaugeMath.AngleDeg(7f, -135f, 270f), 1e-5f);
        }

        [Test]
        public void PointOnArc_PanelCoordinates()
        {
            GaugeMath.PointOnArc(100f, 100f, 50f, 0f, out float x, out float y);
            Assert.AreEqual(100f, x, 1e-4f); Assert.AreEqual(50f, y, 1e-4f);      // up
            GaugeMath.PointOnArc(100f, 100f, 50f, 90f, out x, out y);
            Assert.AreEqual(150f, x, 1e-4f); Assert.AreEqual(100f, y, 1e-4f);     // right
            GaugeMath.PointOnArc(100f, 100f, 50f, 180f, out x, out y);
            Assert.AreEqual(100f, x, 1e-4f); Assert.AreEqual(150f, y, 1e-4f);     // down
            GaugeMath.PointOnArc(100f, 100f, 50f, -90f, out x, out y);
            Assert.AreEqual(50f, x, 1e-4f); Assert.AreEqual(100f, y, 1e-4f);      // left
        }

        [Test] public void ArcSegments_Count() { Assert.AreEqual(45, GaugeMath.ArcSegments(270f, 6f)); Assert.AreEqual(1, GaugeMath.ArcSegments(0f)); Assert.AreEqual(2, GaugeMath.ArcSegments(7f, 6f)); Assert.AreEqual(45, GaugeMath.ArcSegments(-270f, 6f)); }

        [Test]
        public void LimiterFlash_SquareWave()
        {
            Assert.IsFalse(GaugeMath.LimiterFlash(0f, 0.1f));
            Assert.IsTrue(GaugeMath.LimiterFlash(1f, 0.01f, 8f));
            Assert.IsFalse(GaugeMath.LimiterFlash(1f, 0.07f, 8f));
            int on = 0;
            for (int i = 0; i < 1000; i++) if (GaugeMath.LimiterFlash(1f, i * 0.001f, 8f)) on++;
            Assert.AreEqual(500, on, 20);
        }

        [Test] public void RedlineBlend_Ramp() { Assert.AreEqual(0f, GaugeMath.RedlineBlend(5000f, 14500f)); Assert.AreEqual(0.5f, GaugeMath.RedlineBlend(13775f, 14500f), 1e-3f); Assert.AreEqual(1f, GaugeMath.RedlineBlend(15000f, 14500f)); Assert.AreEqual(0f, GaugeMath.RedlineBlend(5000f, 0f)); }
    }

    public class WheelieGaugeMathTests
    {
        [Test]
        public void NormalizedPitch_Basics()
        {
            Assert.AreEqual(0.5f, WheelieGaugeMath.NormalizedPitch(24f, 48f), 1e-6f);
            Assert.AreEqual(0f, WheelieGaugeMath.NormalizedPitch(-5f, 48f));
            Assert.AreEqual(0f, WheelieGaugeMath.NormalizedPitch(30f, 0f));
            Assert.AreEqual(0f, WheelieGaugeMath.NormalizedPitch(float.NaN, 48f));
            Assert.AreEqual(1.25f, WheelieGaugeMath.NormalizedPitch(60f, 48f), 1e-6f);
        }

        [Test] public void PitchFromMargin() => Assert.AreEqual(40f, WheelieGaugeMath.PitchFromMargin(48f, 8f), 1e-6f);

        [Test]
        public void Marker_And_Tick()
        {
            Assert.AreEqual(1f / 1.3f, WheelieGaugeMath.BalanceTick01(), 1e-6f);
            Assert.AreEqual(WheelieGaugeMath.BalanceTick01(), WheelieGaugeMath.Marker01(1f), 1e-6f);  // marker at balance point sits on the tick
            Assert.AreEqual(1f, WheelieGaugeMath.Marker01(5f));
            Assert.AreEqual(0f, WheelieGaugeMath.Marker01(0f));
            Assert.AreEqual(0f, WheelieGaugeMath.Marker01(1f, 0f));
        }

        [TestCase(0f, BalanceZone.Safe)]
        [TestCase(0.849f, BalanceZone.Safe)]
        [TestCase(0.85f, BalanceZone.Caution)]
        [TestCase(0.99f, BalanceZone.Caution)]
        [TestCase(1.0f, BalanceZone.Danger)]
        [TestCase(1.5f, BalanceZone.Danger)]
        public void Zones(float n, BalanceZone expected) => Assert.AreEqual(expected, WheelieGaugeMath.Zone(n));

        [Test]
        public void ColorBlend_IsMonotonicAndHitsAnchors()
        {
            Assert.AreEqual(0f, WheelieGaugeMath.ColorBlend(0f));
            Assert.AreEqual(0f, WheelieGaugeMath.ColorBlend(0.6f), 1e-6f);
            Assert.AreEqual(1f, WheelieGaugeMath.ColorBlend(0.85f), 1e-6f);
            Assert.AreEqual(2f, WheelieGaugeMath.ColorBlend(1f), 1e-6f);
            Assert.AreEqual(2f, WheelieGaugeMath.ColorBlend(1.4f), 1e-6f);
            float prev = -1f;
            for (float n = 0f; n <= 1.5f; n += 0.001f) { float b = WheelieGaugeMath.ColorBlend(n); Assert.GreaterOrEqual(b, prev - 1e-6f); prev = b; }
        }

        [Test]
        public void Visibility_FadesInFastAndOutSlow()
        {
            float a = 0f;
            int stepsIn = 0;
            while (a < 1f && stepsIn < 1000) { a = WheelieGaugeMath.StepVisibility(a, true, 0.01f); stepsIn++; }
            Assert.AreEqual(10, stepsIn, 1);
            int stepsOut = 0;
            while (a > 0f && stepsOut < 1000) { a = WheelieGaugeMath.StepVisibility(a, false, 0.01f); stepsOut++; }
            Assert.AreEqual(60, stepsOut, 1);
            Assert.AreEqual(0f, WheelieGaugeMath.StepVisibility(0f, false, -1f));
        }
    }
}
