using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Environment
{
    public class RainModelTests
    {
        [Test]
        public void ApparentIntensityIsMonotonicInSpeedOnTheDesignScale()
        {
            var m = new RainModel();
            float prev = -1f;
            for (float v = 0f; v <= 120f; v += 2.5f)
            {
                float r = m.ApparentIntensity(0.3f, v);
                Assert.GreaterOrEqual(r, prev - 1e-6f, $"not monotonic at {v} m/s");
                Assert.LessOrEqual(r, 0.9f + 1e-4f);
                prev = r;
            }
            Assert.AreEqual(0.3f, m.ApparentIntensity(0.3f, 0f), 1e-5f, "factor 1 at rest");
            Assert.AreEqual(0.9f, m.ApparentIntensity(0.3f, Units.KmhToMs(300f)), 1e-4f, "3.0× at 300 km/h");
            Assert.AreEqual(0.9f, m.ApparentIntensity(0.3f, 120f), 1e-4f, "saturates at the last key");
            Assert.AreEqual(3f, m.ApparentIntensity(1f, Units.KmhToMs(300f)), 1e-3f, "a downpour at top speed is R_app = 3.0");
            Assert.AreEqual(3f, m.ApparentIntensity(5f, 200f), 1e-3f, "the storm strength is clamped to 1");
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
            Assert.AreEqual(3f, m.PeakSpeedFactor, 1e-6f);
        }

        [Test]
        public void EffectiveIntensityKeepsFollowingTheSpeedInEveryStorm()
        {
            // Normalised by the 3.0 peak: no storm saturates below top speed, so particles, audio and visibility always react.
            foreach (float storm in new[] { 0.3f, 0.56f, 0.8f, 1f })
            {
                var m = new RainModel { BaseRain = storm };
                float prev = -1f;
                for (float kmh = 0f; kmh <= 300f; kmh += 20f)
                {
                    m.SpeedMs = Units.KmhToMs(kmh); m.Step(0f);
                    Assert.Greater(m.EffectiveIntensity, prev + 1e-3f, $"storm {storm}: still rising at {kmh} km/h");
                    Assert.AreEqual(m.ApparentRain / 3f, m.EffectiveIntensity, 1e-4f);
                    prev = m.EffectiveIntensity;
                }
                Assert.AreEqual(storm, m.EffectiveIntensity, 1e-3f, "at 300 km/h the intensity is the storm's own strength");
                m.SpeedMs = 0f; m.Step(0f);
                Assert.AreEqual(storm / 3f, m.EffectiveIntensity, 1e-4f);
            }
        }

        [Test]
        public void ATunnelStopsTheRainButNotTheOpenAirIntensity()
        {
            var m = new RainModel { BaseRain = 0.8f, SpeedMs = 40f };
            m.Step(0f);
            float open = m.EffectiveIntensity;
            Assert.Greater(open, 0f);
            Assert.AreEqual(open, m.OpenAirIntensity, 1e-6f);
            m.InTunnel = true; m.Step(0f);
            Assert.AreEqual(0f, m.EffectiveIntensity);
            Assert.AreEqual(0f, m.ApparentRain);
            Assert.AreEqual(open, m.OpenAirIntensity, 1e-6f, "the rain outside goes on");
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
        public void WetnessIntegratesTheDesignEquation()
        {
            // Design §5.6: dW/dt = R / 25 − (1 − R) / 90.
            var m = new RainModel { BaseRain = 1f };
            m.Reset();
            for (int i = 0; i < 1250; i++) m.Step(0.01f);
            Assert.AreEqual(0.5f, m.Wetness, 0.005f, "half wet after 12.5 s of downpour");
            for (int i = 0; i < 1300; i++) m.Step(0.01f);
            Assert.AreEqual(1f, m.Wetness, 1e-4f, "soaked after 25 s");
            Assert.AreEqual(0.6f / 25f - 0.4f / 90f, m.WetnessRate(0.6f), 1e-6f);
            Assert.AreEqual(1f / 25f, m.WetnessRate(1f), 1e-6f);
            Assert.AreEqual(-1f / 90f, m.WetnessRate(0f), 1e-6f);
        }

        [Test]
        public void EveryRealStormSoaksTheRoadAndADrizzleDoesNot()
        {
            float previous = 0f;
            foreach (float storm in new[] { 0.8f, 0.6f, 0.4f, 0.3f })
            {
                var m = new RainModel { BaseRain = storm };
                m.Reset();
                float t = 0f;
                while (m.Wetness < 1f && t < 400f) { m.Step(0.01f); t += 0.01f; }
                Assert.AreEqual(1f, m.Wetness, 1e-4f, $"storm {storm} soaks the road");
                Assert.Greater(t, previous, "lighter rain takes longer");
                previous = t;
            }
            var drizzle = new RainModel { BaseRain = 0.2f };
            drizzle.SetWetness(0.5f);
            for (int i = 0; i < 60000; i++) drizzle.Step(0.01f);
            Assert.AreEqual(0f, drizzle.Wetness, 1e-4f, "a 0.2 drizzle dries faster than it wets");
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
        public void ASoakedRoadDriesInNinetySeconds()
        {
            var m = new RainModel { BaseRain = 0f };
            m.Reset();
            m.SetWetness(1f);
            for (int i = 0; i < 4500; i++) m.Step(0.01f);
            Assert.AreEqual(0.5f, m.Wetness, 0.005f);
            for (int i = 0; i < 4550; i++) m.Step(0.01f);
            Assert.AreEqual(0f, m.Wetness, 1e-4f);
        }

        [Test]
        public void WetnessTracksBaseRainNotSpeed()
        {
            var slow = new RainModel { BaseRain = 0.4f, SpeedMs = 0f };
            var fast = new RainModel { BaseRain = 0.4f, SpeedMs = 80f };
            slow.Reset(); fast.Reset();
            for (int i = 0; i < 6000; i++) { slow.Step(0.01f); fast.Step(0.01f); }
            Assert.AreEqual(slow.Wetness, fast.Wetness, 1e-5f);
            Assert.AreEqual(60f * slow.WetnessRate(0.4f), slow.Wetness, 0.005f, "60 s of a 0.4 storm");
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
            // Design §5.6: R_app drives the droplets, peak coverage at R_app = 3.0.
            m.Step(0.01f);
            Assert.AreEqual(1f / 3f, m.VisorDroplets, 1e-4f);
            m.SpeedMs = Units.KmhToMs(300f); m.Step(0.01f);
            Assert.AreEqual(1f, m.VisorDroplets, 1e-4f);
            m.SpeedMs = Units.KmhToMs(200f); m.Step(0.01f);
            Assert.AreEqual(0.8f, m.VisorDroplets, 1e-3f);
            m.BaseRain = 0f; m.Step(0.01f);
            Assert.AreEqual(0f, m.VisorDroplets, 1e-6f);
        }

        [Test]
        public void VisibilityStaysWithinBounds()
        {
            var m = new RainModel();
            foreach (var night in new[] { 0f, 0.5f, 1f })
            {
                for (float r = 0f; r <= 1f; r += 0.1f)
                {
                    for (float v = 0f; v <= 100f; v += 25f)
                    {
                        m.BaseRain = r; m.SpeedMs = v; m.Night01 = night; m.Step(0.01f);
                        Assert.That(m.Visibility, Is.InRange(0.2f, 1f));
                    }
                }
            }
            m.BaseRain = 0f; m.SpeedMs = 0f; m.Night01 = 0f; m.Step(0.01f);
            Assert.AreEqual(1f, m.Visibility, 1e-6f);
            m.Night01 = 1f; m.Step(0.01f);
            Assert.AreEqual(0.75f, m.Visibility, 1e-6f);
            m.BaseRain = 1f; m.SpeedMs = 100f; m.Step(0.01f);
            Assert.AreEqual(0.2f, m.Visibility, 1e-6f, "1 - 0.55 - 0.25 = 0.2 at the floor");
            m.Night01 = 0f; m.Step(0.01f);
            Assert.AreEqual(0.45f, m.Visibility, 1e-6f, "downpour at top speed");
            m.SpeedMs = 0f; m.Step(0.01f);
            Assert.AreEqual(1f - 0.55f * (0.5f + 0.5f / 3f), m.Visibility, 1e-5f, "at a standstill the falling rain's own share remains");
        }

        [Test]
        public void VisibilityChangesContinuouslyThroughNightfall()
        {
            // The night loss follows the daylight; a step at the night threshold would snap the fog in one frame.
            var day = new DayCycleModel();
            var m = new RainModel();
            float prev = -1f;
            for (float t = 0.7f; t <= 0.8f; t += 0.0001f)   // 0.43 s of a 72-minute day per sample
            {
                m.Night01 = day.NeonFactor(t); m.Step(0f);
                if (prev >= 0f) Assert.Less(MathUtil.Abs(m.Visibility - prev), 0.002f, $"step at {t}");
                prev = m.Visibility;
            }
            Assert.AreEqual(0.75f, prev, 1e-4f);
        }

        [Test]
        public void TruckSprayCostsThirtyPercentVisibilityRightBehindTheTruck()
        {
            // Design §5.6: spray briefly reduces visibility behind trucks by 30 %.
            var m = new RainModel { BaseRain = 0f, SpeedMs = 30f };
            m.SetWetness(1f);
            m.SprayOcclusion = 1f; m.Step(0.01f);
            Assert.AreEqual(0.7f, m.Visibility, 1e-5f, "full occlusion on a dry-sky wet road: 1 − 0.3");
            m.SprayOcclusion = 0.5f; m.Step(0.01f);
            Assert.AreEqual(0.85f, m.Visibility, 1e-5f, "the term scales with the occlusion");
            m.SprayOcclusion = 0f; m.Step(0.01f);
            Assert.AreEqual(1f, m.Visibility, 1e-5f);
            m.SprayOcclusion = 5f; m.Night01 = 1f; m.BaseRain = 1f; m.Step(0.01f);
            Assert.AreEqual(0.2f, m.Visibility, 1e-5f, "clamped to the floor, occlusion clamped to 1");
        }

        [Test]
        public void SprayOcclusionConeFollowsTheTruck()
        {
            var m = new RainModel();
            float halfW = 1.275f;   // semi
            Assert.AreEqual(1f, m.SprayOcclusionFor(0.5f, 0f, halfW, 25f, 1f), 0.05f, "right behind the bumper, on axis, wet, at speed");
            Assert.AreEqual(0f, m.SprayOcclusionFor(m.SprayConeLengthM, 0f, halfW, 25f, 1f), 1e-6f, "the cone ends");
            Assert.AreEqual(0f, m.SprayOcclusionFor(-3f, 0f, halfW, 25f, 1f), 1e-6f, "a truck behind the player throws no spray at them");
            Assert.AreEqual(0f, m.SprayOcclusionFor(5f, 0f, halfW, 25f, 0f), 1e-6f, "dry road, no spray");
            Assert.AreEqual(0f, m.SprayOcclusionFor(5f, 0f, halfW, 0f, 1f), 1e-6f, "a stopped truck throws no spray");
            Assert.AreEqual(0f, m.SprayOcclusionFor(5f, halfW + 0.08f * 5f + 0.1f, halfW, 25f, 1f), 1e-6f, "outside the widening cone");
            Assert.Greater(m.SprayOcclusionFor(20f, halfW + 1f, halfW, 25f, 1f), 0f, "the cone widens with distance");
            float near = m.SprayOcclusionFor(5f, 0f, halfW, 25f, 1f), far = m.SprayOcclusionFor(20f, 0f, halfW, 25f, 1f);
            Assert.Greater(near, far, "fades with distance");
            Assert.Greater(m.SprayOcclusionFor(5f, 0f, halfW, 25f, 1f), m.SprayOcclusionFor(5f, 0f, halfW, 10f, 1f), "stronger at speed");
            Assert.Greater(m.SprayOcclusionFor(5f, 0f, halfW, 25f, 1f), m.SprayOcclusionFor(5f, 0f, halfW, 25f, 0.4f), "stronger on a wetter road");
            for (float b = -5f; b < 60f; b += 0.7f) for (float l = -6f; l < 6f; l += 0.9f) Assert.That(m.SprayOcclusionFor(b, l, halfW, 30f, 0.9f), Is.InRange(0f, 1f));
        }

        [Test]
        public void StandingWaterCollectsAboveWetness0Point8()
        {
            // Design §5.6: standing water patches in the lane ruts when W > 0.8.
            var m = new RainModel();
            m.SetWetness(0f); Assert.AreEqual(0f, m.StandingWater01, 1e-6f);
            m.SetWetness(0.8f); Assert.AreEqual(0f, m.StandingWater01, 1e-6f, "nothing at the threshold");
            m.SetWetness(0.9f); Assert.AreEqual(0.5f, m.StandingWater01, 1e-5f);
            m.SetWetness(1f); Assert.AreEqual(1f, m.StandingWater01, 1e-6f);
            Assert.AreEqual(0.5f, m.StandingWaterFor(0.9f), 1e-5f);
            var rain = new RainModel { BaseRain = 1f, SpeedMs = 20f };
            rain.Reset();
            float t = 0f;
            while (rain.StandingWater01 <= 0f && t < 200f) { rain.Step(0.01f); t += 0.01f; }
            Assert.AreEqual(20f, t, 0.1f, "water stands once wetness passes 0.8: 0.8 × 25 s of downpour");
            var storm = new RainModel { BaseRain = 0.4f };
            for (int i = 0; i < 12000; i++) storm.Step(0.01f);
            Assert.AreEqual(1f, storm.StandingWater01, 1e-3f, "a moderate storm puts water in the ruts too, it just takes longer");
            rain.BaseRain = 0f;
            for (int i = 0; i < 3000; i++) rain.Step(0.01f);
            Assert.AreEqual(0f, rain.StandingWater01, 1e-6f, "drains with the road");
            rain.Reset();
            Assert.AreEqual(0f, rain.StandingWater01);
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
