using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Environment
{
    public class RainModelTests
    {
        [Test]
        public void ApparentIntensityIsMonotonicInSpeedAndClamped()
        {
            var m = new RainModel();
            float prev = -1f;
            for (float v = 0f; v <= 120f; v += 2.5f)
            {
                float r = m.ApparentIntensity(0.3f, v);
                Assert.GreaterOrEqual(r, prev - 1e-6f, $"not monotonic at {v} m/s");
                Assert.LessOrEqual(r, 1f);
                prev = r;
            }
            Assert.AreEqual(0.3f, m.ApparentIntensity(0.3f, 0f), 1e-5f, "factor 1 at rest");
            Assert.AreEqual(0.9f, m.ApparentIntensity(0.3f, Units.KmhToMs(300f)), 1e-4f, "3.0× at 300 km/h");
            Assert.AreEqual(0.9f, m.ApparentIntensity(0.3f, 120f), 1e-4f, "saturates at the last key");
            Assert.AreEqual(1f, m.ApparentIntensity(1f, 80f), 1e-6f, "clamped to 1");
            Assert.AreEqual(0f, m.ApparentIntensity(0f, 80f), 1e-6f);
            Assert.AreEqual(m.ApparentIntensity(0.5f, 30f), m.ApparentIntensity(0.5f, -30f), 1e-6f, "uses speed magnitude");
        }

        [Test]
        public void SpeedScalesApparentIntensityPerDesignTable()
        {
            // Design §5.6 table: 1.0 / 1.6 / 2.4 / 3.0 at 0 / 100 / 200 / 300 km/h; peak visor coverage at R_app = 3.0.
            var m = new RainModel();
            Assert.AreEqual(1f, m.SpeedFactor.Evaluate(0f), 1e-4f);
            Assert.AreEqual(1.6f, m.SpeedFactor.Evaluate(Units.KmhToMs(100f)), 1e-3f);
            Assert.AreEqual(2.4f, m.SpeedFactor.Evaluate(Units.KmhToMs(200f)), 1e-3f);
            Assert.AreEqual(3f, m.SpeedFactor.Evaluate(Units.KmhToMs(300f)), 1e-3f);
            Assert.AreEqual(3f, m.SpeedFactor.Evaluate(120f), 1e-4f, "never above the design peak");
        }

        [Test]
        public void WetnessReachesSaturationAfterNinetySecondsOfHeavyRain()
        {
            var m = new RainModel { BaseRain = 1f, SpeedMs = 20f };
            m.Reset();
            for (int i = 0; i < 9000; i++) m.Step(0.01f);
            Assert.GreaterOrEqual(m.Wetness, 0.95f);
            Assert.LessOrEqual(m.Wetness, 1f);
        }

        [Test]
        public void WettingTimeConstantIsFifteenSeconds()
        {
            var m = new RainModel { BaseRain = 1f };
            m.Reset();
            for (int i = 0; i < 1500; i++) m.Step(0.01f);
            Assert.AreEqual(1f - MathUtil.Exp(-1f), m.Wetness, 0.01f, "after one time constant wetness is 1 - 1/e");
        }

        [Test]
        public void WetRoadDriesInTunnelOverFiveMinutes()
        {
            var m = new RainModel { BaseRain = 1f };
            m.Reset();
            m.SetWetness(1f);
            m.InTunnel = true;
            for (int i = 0; i < 30000; i++) m.Step(0.01f);
            Assert.LessOrEqual(m.Wetness, 0.1f);
            Assert.AreEqual(0f, m.EffectiveIntensity, 1e-6f, "no rain inside the tunnel");
            Assert.AreEqual(0f, m.LocalRain);
        }

        [Test]
        public void DryingTimeConstantIsNinetySeconds()
        {
            var m = new RainModel { BaseRain = 0f };
            m.Reset();
            m.SetWetness(1f);
            for (int i = 0; i < 9000; i++) m.Step(0.01f);
            Assert.AreEqual(MathUtil.Exp(-1f), m.Wetness, 0.01f);
        }

        [Test]
        public void WetnessTracksBaseRainNotSpeed()
        {
            var slow = new RainModel { BaseRain = 0.4f, SpeedMs = 0f };
            var fast = new RainModel { BaseRain = 0.4f, SpeedMs = 80f };
            slow.Reset(); fast.Reset();
            for (int i = 0; i < 6000; i++) { slow.Step(0.01f); fast.Step(0.01f); }
            Assert.AreEqual(slow.Wetness, fast.Wetness, 1e-5f);
            Assert.AreEqual(0.4f, slow.Wetness, 0.01f, "wetness settles at the base rain strength");
            Assert.Greater(fast.EffectiveIntensity, slow.EffectiveIntensity);
        }

        [Test]
        public void GripIsBoundedAndNonIncreasingInWetness()
        {
            var m = new RainModel();
            m.Reset();
            float prev = 2f;
            for (float w = 0f; w <= 1f; w += 0.02f)
            {
                m.SetWetness(w);
                Assert.LessOrEqual(m.GripMultiplier, prev + 1e-6f);
                Assert.That(m.GripMultiplier, Is.InRange(0.62f - 1e-4f, 1f));
                prev = m.GripMultiplier;
            }
            m.SetWetness(0f); Assert.AreEqual(1f, m.GripMultiplier, 1e-6f);
            m.SetWetness(0.5f); Assert.AreEqual(0.8f, m.GripMultiplier, 1e-5f);
            m.SetWetness(1f); Assert.AreEqual(0.62f, m.GripMultiplier, 1e-5f);
        }

        [Test]
        public void VisorDropletsFollowIntensityAndSpeed()
        {
            var m = new RainModel { BaseRain = 1f, SpeedMs = 0f };
            m.Step(0.01f);
            Assert.AreEqual(0.4f, m.VisorDroplets, 1e-4f);
            m.SpeedMs = 80f; m.Step(0.01f);
            Assert.AreEqual(1f, m.VisorDroplets, 1e-4f);
            m.SpeedMs = 40f; m.Step(0.01f);
            Assert.AreEqual(0.7f, m.VisorDroplets, 1e-4f);
            m.BaseRain = 0f; m.Step(0.01f);
            Assert.AreEqual(0f, m.VisorDroplets, 1e-6f);
        }

        [Test]
        public void VisibilityStaysWithinBounds()
        {
            var m = new RainModel();
            foreach (var night in new[] { false, true })
            {
                for (float r = 0f; r <= 1f; r += 0.1f)
                {
                    for (float v = 0f; v <= 100f; v += 25f)
                    {
                        m.BaseRain = r; m.SpeedMs = v; m.IsNight = night; m.Step(0.01f);
                        Assert.That(m.Visibility, Is.InRange(0.2f, 1f));
                    }
                }
            }
            m.BaseRain = 0f; m.SpeedMs = 0f; m.IsNight = false; m.Step(0.01f);
            Assert.AreEqual(1f, m.Visibility, 1e-6f);
            m.IsNight = true; m.Step(0.01f);
            Assert.AreEqual(0.75f, m.Visibility, 1e-6f);
            m.BaseRain = 1f; m.Step(0.01f);
            Assert.AreEqual(0.2f, m.Visibility, 1e-6f, "1 - 0.55 - 0.25 = 0.2 at the floor");
            m.IsNight = false; m.Step(0.01f);
            Assert.AreEqual(0.45f, m.Visibility, 1e-6f);
        }

        [Test]
        public void StableOverLongRunsWithVaryingInputs()
        {
            var m = new RainModel();
            var rnd = new System.Random(3);
            for (int i = 0; i < 200000; i++)
            {
                if (i % 5000 == 0) { m.BaseRain = (float)rnd.NextDouble(); m.InTunnel = rnd.NextDouble() < 0.2; }
                m.SpeedMs = (float)(rnd.NextDouble() * 90.0);
                m.Step(0.01f);
                Assert.That(m.Wetness, Is.InRange(0f, 1f));
                Assert.That(m.EffectiveIntensity, Is.InRange(0f, 1f));
                Assert.That(m.GripMultiplier, Is.InRange(0.62f - 1e-4f, 1f));
                Assert.That(m.VisorDroplets, Is.InRange(0f, 1f));
            }
        }

        [Test]
        public void ResetClearsState()
        {
            var m = new RainModel { BaseRain = 1f, SpeedMs = 50f };
            for (int i = 0; i < 1000; i++) m.Step(0.01f);
            m.Reset();
            Assert.AreEqual(0f, m.Wetness);
            Assert.AreEqual(1f, m.GripMultiplier);
            Assert.AreEqual(1f, m.Visibility);
            Assert.AreEqual(0f, m.VisorDroplets);
        }
    }
}
