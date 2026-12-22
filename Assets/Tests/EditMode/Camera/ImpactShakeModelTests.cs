using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Camera
{
    public class ImpactShakeModelTests
    {
        const float Dt = 1f / 120f;

        static void Peak(float severity, out float offset, out float roll)
        {
            var m = new ImpactShakeModel();
            m.Begin(severity);
            offset = roll = 0f;
            for (int i = 0; i < 120; i++)
            {
                m.Step(Dt);
                offset = MathUtil.Max(offset, m.Offset.Magnitude);
                roll = MathUtil.Max(roll, MathUtil.Abs(m.RollDeg));
            }
        }

        [Test]
        public void GrowsWithSeverity_AndStaysBounded()
        {
            float prev = -1f;
            for (float sev = 0f; sev <= 1.001f; sev += 0.1f)
            {
                Peak(sev, out float offset, out float roll);
                Assert.Greater(offset, prev, "monotonic in the severity");
                Assert.LessOrEqual(offset, 0.15f * 1.4143f * sev + 1e-5f, "each axis within the amplitude");
                Assert.LessOrEqual(roll, 3.5f * sev + 1e-4f);
                prev = offset;
            }
            Assert.Greater(prev, 0.08f, "a full crash is clearly felt");
            Peak(0f, out float none, out float noRoll);
            Assert.AreEqual(0f, none);
            Assert.AreEqual(0f, noRoll);
            Peak(5f, out float over, out _);
            Assert.AreEqual(prev, over, 1e-5f, "the severity is clamped to 1");
        }

        [Test]
        public void DiesOutCompletely()
        {
            var m = new ImpactShakeModel();
            m.Begin(1f);
            float prev = m.Envelope01;
            Assert.AreEqual(1f, prev, 1e-6f);
            while (m.Envelope01 > 0f) { m.Step(Dt); Assert.LessOrEqual(m.Envelope01, prev); prev = m.Envelope01; }
            for (int i = 0; i < 10; i++) { m.Step(Dt); Assert.AreEqual(0f, m.Offset.Magnitude); Assert.AreEqual(0f, m.RollDeg); }
        }

        [Test]
        public void ZeroDt_Holds_AndEndStops()
        {
            var m = new ImpactShakeModel();
            m.Begin(0.8f);
            m.Step(0.05f);
            var o = m.Offset;
            m.Step(0f);
            Assert.AreEqual(0f, CamVec3.Distance(o, m.Offset));
            m.End();
            Assert.AreEqual(0f, m.Offset.Magnitude);
        }
    }
}
