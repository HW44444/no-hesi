using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests
{
    public class MathUtilTests
    {
        [Test] public void Clamp_Clamps() { Assert.AreEqual(1f, MathUtil.Clamp(5f, 0f, 1f)); Assert.AreEqual(0f, MathUtil.Clamp(-5f, 0f, 1f)); }
        [Test] public void WrapAngle_Wraps() { Assert.AreEqual(-170f, MathUtil.WrapAngle(190f), 1e-4f); Assert.AreEqual(170f, MathUtil.WrapAngle(-190f), 1e-4f); }
        [Test] public void SmoothDamp_ConvergesWithoutOvershoot()
        {
            float v = 0f, x = 0f;
            for (int i = 0; i < 400; i++) { x = MathUtil.SmoothDamp(x, 10f, ref v, 0.3f, 0.01f); Assert.LessOrEqual(x, 10f + 1e-3f); }
            Assert.AreEqual(10f, x, 0.05f);
        }
        [Test] public void Curve_InterpolatesAndClamps()
        {
            var c = new Curve((0f, 0f), (10f, 1f), (20f, 0.5f));
            Assert.AreEqual(0.5f, c.Evaluate(5f), 1e-5f);
            Assert.AreEqual(0.75f, c.Evaluate(15f), 1e-5f);
            Assert.AreEqual(0f, c.Evaluate(-5f));
            Assert.AreEqual(0.5f, c.Evaluate(99f));
        }
        [Test] public void Units_RoundTrip() { Assert.AreEqual(100f, Units.MsToKmh(Units.KmhToMs(100f)), 1e-3f); Assert.AreEqual(62.137f, Units.MsToMph(Units.KmhToMs(100f)), 0.01f); }
        [Test] public void BikeSpec_RpmFromSpeed_IsMonotonicInGear()
        {
            var s = new BikeSpec();
            float r1 = s.GroundSpeedToRpm(20f, 1), r2 = s.GroundSpeedToRpm(20f, 6);
            Assert.Greater(r1, r2);
            Assert.Greater(s.EngineTorque(10000f, 1f), 0f);
            Assert.Less(s.EngineTorque(10000f, 0f), 0f);
        }
    }
}
