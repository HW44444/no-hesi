using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Physics
{
    public class AbsModelTests
    {
        const float Dt = 0.01f;

        [Test]
        public void ZeroStrength_NeverIntervenes()
        {
            var abs = new AbsModel();
            for (int i = 0; i < 200; i++) Assert.AreEqual(1f, abs.Step(0.9f, 20f, true, 0f, Dt), 1e-6f);
        }

        [Test]
        public void HighSlip_ReleasesTowardsFloor_ThenReapplies()
        {
            var abs = new AbsModel();
            float strength = 0.6f;
            for (int i = 0; i < 50; i++) abs.Step(0.5f, 20f, true, strength, Dt);
            Assert.IsTrue(abs.IsReleasing);
            Assert.AreEqual(1f - strength, abs.BrakeFraction, 1e-4f, "released down to 1 - strength");
            float prev = abs.BrakeFraction;
            for (int i = 0; i < 100; i++)
            {
                float f = abs.Step(0.02f, 20f, true, strength, Dt);
                Assert.GreaterOrEqual(f, prev - 1e-6f, "re-applies monotonically");
                prev = f;
            }
            Assert.AreEqual(1f, abs.BrakeFraction, 1e-4f);
            Assert.IsFalse(abs.IsReleasing);
        }

        [Test]
        public void Hysteresis_StaysReleasedBetweenThresholds()
        {
            var abs = new AbsModel();
            for (int i = 0; i < 20; i++) abs.Step(0.5f, 20f, true, 1f, Dt);
            Assert.IsTrue(abs.IsReleasing);
            abs.Step(0.11f, 20f, true, 1f, Dt);   // between reapply (0.08) and release (0.14)
            Assert.IsTrue(abs.IsReleasing);
            abs.Step(0.05f, 20f, true, 1f, Dt);
            Assert.IsFalse(abs.IsReleasing);
        }

        [Test]
        public void BelowMinSpeedOrAirborne_FullBrakeIsRestored()
        {
            var abs = new AbsModel();
            for (int i = 0; i < 20; i++) abs.Step(0.5f, 20f, true, 1f, Dt);
            Assert.Less(abs.BrakeFraction, 0.5f);
            for (int i = 0; i < 100; i++) abs.Step(0.5f, 1f, true, 1f, Dt);
            Assert.AreEqual(1f, abs.BrakeFraction, 1e-4f, "ABS is off at walking pace so the bike can stop");
            for (int i = 0; i < 20; i++) abs.Step(0.5f, 20f, true, 1f, Dt);
            for (int i = 0; i < 100; i++) abs.Step(0.5f, 20f, false, 1f, Dt);
            Assert.AreEqual(1f, abs.BrakeFraction, 1e-4f, "no modulation while the wheel is in the air");
        }

        [Test]
        public void Output_AlwaysWithinZeroOne()
        {
            var abs = new AbsModel();
            var rng = new System.Random(7);
            for (int i = 0; i < 5000; i++)
            {
                float f = abs.Step((float)rng.NextDouble(), (float)rng.NextDouble() * 40f, rng.Next(4) != 0, (float)rng.NextDouble(), Dt);
                Assert.GreaterOrEqual(f, 0f);
                Assert.LessOrEqual(f, 1f);
            }
        }
    }
}
