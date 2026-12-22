using NoHesi.Core;
using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class MinimapMathTests
    {
        [Test]
        public void Heading_FromForward()
        {
            Assert.AreEqual(0f, MinimapMath.HeadingRad(0f, 1f), 1e-6f);
            Assert.AreEqual(MathUtil.Pi * 0.5f, MinimapMath.HeadingRad(1f, 0f), 1e-6f);
            Assert.AreEqual(-MathUtil.Pi * 0.5f, MinimapMath.HeadingRad(-1f, 0f), 1e-6f);
            Assert.AreEqual(0f, MinimapMath.HeadingRad(0f, 0f));
        }

        [Test]
        public void Project_AheadIsUp_RightIsRight_ForAnyHeading()
        {
            for (float h = -MathUtil.Pi; h <= MathUtil.Pi; h += 0.1f)
            {
                float fx = MathUtil.Sin(h), fz = MathUtil.Cos(h);
                float rx = MathUtil.Cos(h), rz = -MathUtil.Sin(h);
                MinimapMath.Project(fx * 10f, fz * 10f, h, 2f, 100f, 150f, out float px, out float py);
                Assert.AreEqual(100f, px, 1e-3f); Assert.AreEqual(130f, py, 1e-3f);
                MinimapMath.Project(rx * 10f, rz * 10f, h, 2f, 100f, 150f, out px, out py);
                Assert.AreEqual(120f, px, 1e-3f); Assert.AreEqual(150f, py, 1e-3f);
            }
        }

        [Test] public void Project_Zero_IsCenter() { MinimapMath.Project(0f, 0f, 1.2f, 3f, 64f, 90f, out float px, out float py); Assert.AreEqual(64f, px, 1e-6f); Assert.AreEqual(90f, py, 1e-6f); }

        [Test]
        public void Extent_ScalesWithSpeed()
        {
            Assert.AreEqual(110f, MinimapMath.ExtentM(0f, 110f, 420f, 80f), 1e-5f);
            Assert.AreEqual(420f, MinimapMath.ExtentM(80f, 110f, 420f, 80f), 1e-5f);
            Assert.AreEqual(420f, MinimapMath.ExtentM(500f, 110f, 420f, 80f), 1e-5f);
            Assert.AreEqual(265f, MinimapMath.ExtentM(-40f, 110f, 420f, 80f), 1e-4f);
            Assert.AreEqual(420f, MinimapMath.ExtentM(10f, 110f, 420f, 0f), 1e-5f);
        }

        [Test] public void PixelsPerMeter() { Assert.AreEqual(0.5f, MinimapMath.PixelsPerMeter(100f, 200f), 1e-6f); Assert.AreEqual(0f, MinimapMath.PixelsPerMeter(100f, 0f)); }
        [Test]
        public void Lanes_NarrowAlongEveryTaper()
        {
            // 3 lanes, one drops at 100-160 m, another at 300-360 m, one comes back at 500-560 m.
            float[] start = { 100f, 300f, 500f, 9999f }, change = { -1f, -1f, 1f, -1f };
            float At(float d) => MinimapMath.LanesAt(3f, start, change, 3, 60f, d);
            Assert.AreEqual(3f, At(0f)); Assert.AreEqual(3f, At(100f));
            Assert.AreEqual(2.5f, At(130f), 1e-5f, "half way through the taper");
            Assert.AreEqual(2f, At(200f), 1e-5f); Assert.AreEqual(1f, At(400f), 1e-5f); Assert.AreEqual(2f, At(600f), 1e-5f);
            Assert.AreEqual(1f, MinimapMath.LanesAt(1f, start, change, 2, 60f, 1000f), "never less than one lane");
            Assert.IsFalse(float.IsNaN(MinimapMath.LanesAt(3f, start, change, 3, 0f, 100f)), "a taper without length is a step");
            float prev = float.MaxValue;
            for (float d = 80f; d < 180f; d += 5f) { float w = MinimapMath.RoadWidthPx(At(d), 3.6f, 0.5f, 2f, 14f); Assert.LessOrEqual(w, prev); prev = w; }
        }

        [Test] public void PlayerCenter() { Assert.AreEqual(100f, MinimapMath.PlayerCenterY(200f, 0f), 1e-6f); Assert.AreEqual(155f, MinimapMath.PlayerCenterY(200f, 0.55f), 1e-4f); Assert.AreEqual(200f, MinimapMath.PlayerCenterY(200f, 2f), 1e-6f); }

        [Test]
        public void Inside_And_Clamp()
        {
            Assert.IsTrue(MinimapMath.Inside(10f, 10f, 100f));
            Assert.IsFalse(MinimapMath.Inside(-1f, 10f, 100f));
            Assert.IsTrue(MinimapMath.Inside(-1f, 10f, 100f, 2f));
            Assert.IsFalse(MinimapMath.Inside(50f, 101f, 100f));
            float x = -30f, y = 500f;
            MinimapMath.ClampToPanel(ref x, ref y, 100f, 4f);
            Assert.AreEqual(4f, x); Assert.AreEqual(96f, y);
        }

        [Test]
        public void RoadWidth_ClampedAndGrowsWithLanes()
        {
            float w1 = MinimapMath.RoadWidthPx(1, 3.6f, 0.5f), w3 = MinimapMath.RoadWidthPx(3, 3.6f, 0.5f);
            Assert.Greater(w3, w1);
            Assert.AreEqual(2f, MinimapMath.RoadWidthPx(1, 3.6f, 0.01f));
            Assert.AreEqual(14f, MinimapMath.RoadWidthPx(4, 3.6f, 10f));
            Assert.AreEqual(MinimapMath.RoadWidthPx(1, 3.6f, 0.5f), MinimapMath.RoadWidthPx(0, 3.6f, 0.5f));
        }
    }
}
