using NoHesi.Core;
using NoHesi.Core.Scenes;
using NUnit.Framework;

namespace NoHesi.Tests.Scenes
{
    public class OrbitCameraModelTests
    {
        [Test]
        public void Reset_StartsAtTheStartAngleWrapped()
        {
            var m = new OrbitCameraModel { StartAngleDeg = 400f };
            m.Reset();
            Assert.AreEqual(40f, m.AngleDeg, 1e-4f);
            m.StartAngleDeg = -30f;
            m.Reset();
            Assert.AreEqual(330f, m.AngleDeg, 1e-4f);
            Assert.AreEqual(0f, m.TimeS);
        }

        [Test]
        public void Step_AdvancesByRateTimesDt_AndWraps()
        {
            var m = new OrbitCameraModel { StartAngleDeg = 350f, DegreesPerSecond = 10f };
            m.Reset();
            m.Step(0.5f);
            Assert.AreEqual(355f, m.AngleDeg, 1e-4f);
            m.Step(1f);
            Assert.AreEqual(5f, m.AngleDeg, 1e-3f);
            m.Step(0f);
            m.Step(-1f);
            m.Step(float.NaN);
            Assert.AreEqual(5f, m.AngleDeg, 1e-3f, "non-positive dt is ignored");
        }

        [Test]
        public void Offset_StaysOnTheRadiusForEveryAngle()
        {
            var m = new OrbitCameraModel { RadiusM = 6f, HeightBobM = 0f, DegreesPerSecond = 37f };
            m.Reset();
            for (int i = 0; i < 2000; i++)
            {
                m.Step(0.033f);
                m.Offset(out float x, out float y, out float z);
                Assert.AreEqual(6f, MathUtil.Sqrt(x * x + z * z), 1e-3f);
                Assert.AreEqual(m.HeightM, y, 1e-5f);
            }
        }

        [Test]
        public void Offset_MatchesTheAngleConvention()
        {
            var m = new OrbitCameraModel { RadiusM = 5f, StartAngleDeg = 0f, HeightBobM = 0f };
            m.Reset();
            m.Offset(out float x, out _, out float z);
            Assert.AreEqual(0f, x, 1e-5f); Assert.AreEqual(5f, z, 1e-5f);
            m.StartAngleDeg = 90f; m.Reset();
            m.Offset(out x, out _, out z);
            Assert.AreEqual(5f, x, 1e-5f); Assert.AreEqual(0f, z, 1e-5f);
        }

        [Test]
        public void Height_BobsWithinAmplitudeAndPeriod()
        {
            var m = new OrbitCameraModel { HeightM = 2f, HeightBobM = 0.4f, BobPeriodS = 8f };
            m.Reset();
            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < 8000; i++)
            {
                m.Step(0.01f);
                float h = m.Height();
                if (h < min) min = h;
                if (h > max) max = h;
            }
            Assert.AreEqual(1.6f, min, 1e-3f);
            Assert.AreEqual(2.4f, max, 1e-3f);
            m.Reset();
            m.Step(2f);
            Assert.AreEqual(2.4f, m.Height(), 1e-4f, "quarter period is the peak");
            m.Step(6f);
            Assert.AreEqual(2f, m.Height(), 1e-3f, "full period returns to the mean");
        }

        [Test]
        public void TinyRadiusIsClampedAndLongRunsStayFinite()
        {
            var m = new OrbitCameraModel { RadiusM = 0f, DegreesPerSecond = 1000f };
            m.Reset();
            for (int i = 0; i < 100000; i++)
            {
                m.Step(0.016f);
                Assert.GreaterOrEqual(m.AngleDeg, 0f);
                Assert.Less(m.AngleDeg, 360f);
            }
            m.Offset(out float x, out float y, out float z);
            Assert.IsFalse(float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z));
            Assert.AreEqual(0.1f, MathUtil.Sqrt(x * x + z * z), 1e-4f);
        }
    }
}
