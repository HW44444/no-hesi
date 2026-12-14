using NoHesi.Core;
using NoHesi.Core.Police;
using NUnit.Framework;

namespace NoHesi.Tests.Police
{
    public class DifficultyRampTests
    {
        static DifficultySettings S => new DifficultySettings();

        [Test]
        public void Evaluate_MatchesTheDesignFormula()
        {
            var s = S;
            Assert.AreEqual(0f, DifficultyRamp.Evaluate(s, 0f, 0f), 1e-6f);
            Assert.AreEqual(0.6f * (1f - MathUtil.Exp(-1f)), DifficultyRamp.Evaluate(s, 300f, 0f), 1e-5f);
            Assert.AreEqual(0.4f * (1f - MathUtil.Exp(-1f)), DifficultyRamp.Evaluate(s, 0f, 15000f), 1e-5f);
            Assert.AreEqual(0.6f * (1f - MathUtil.Exp(-2f)) + 0.4f * (1f - MathUtil.Exp(-0.5f)), DifficultyRamp.Evaluate(s, 600f, 7500f), 1e-5f);
            Assert.AreEqual(0f, DifficultyRamp.Evaluate(s, -10f, -10f), 1e-6f, "negative inputs clamp");
        }

        [Test]
        public void Evaluate_IsMonotonicInTimeAndDistance_AndCapped()
        {
            var s = S;
            float prev = -1f;
            for (float t = 0f; t <= 7200f; t += 10f)
            {
                float d = DifficultyRamp.Evaluate(s, t, 0f);
                Assert.GreaterOrEqual(d, prev - 1e-6f); Assert.LessOrEqual(d, 1f);
                prev = d;
            }
            prev = -1f;
            for (float km = 0f; km <= 200f; km += 0.5f)
            {
                float d = DifficultyRamp.Evaluate(s, 0f, km * 1000f);
                Assert.GreaterOrEqual(d, prev - 1e-6f); Assert.LessOrEqual(d, 1f);
                prev = d;
            }
            Assert.AreEqual(1f, DifficultyRamp.Evaluate(s, 1e7f, 1e9f), 1e-4f, "asymptote is exactly the cap");
        }

        [Test]
        public void Cap_AndScale_Apply()
        {
            var capped = new DifficultySettings { Cap = 0.8f };
            Assert.AreEqual(0.8f, DifficultyRamp.Evaluate(capped, 1e7f, 1e9f), 1e-4f);
            var chill = new DifficultySettings { Scale = 0.6f };
            Assert.AreEqual(0.6f, DifficultyRamp.Evaluate(chill, 1e7f, 1e9f), 1e-4f);
            Assert.AreEqual(0.6f * DifficultyRamp.Evaluate(S, 300f, 5000f), DifficultyRamp.Evaluate(chill, 300f, 5000f), 1e-5f);
        }

        [Test]
        public void Stepper_NeverDecreases_AndNeverRisesMoreThan3PercentPer10Seconds()
        {
            // A very fast rider (60 m/s = 216 km/h) pushes the formula's slope above 3 %/10 s at the start; the live ramp stays subtle.
            var r = new DifficultyRamp(S);
            const float dt = 0.01f;
            float t = 0f, d = 0f, prev = 0f;
            float windowStart = 0f;
            int steps = (int)(1800f / dt);
            for (int i = 0; i < steps; i++)
            {
                t += dt; d += 60f * dt;
                float cur = r.Step(dt, t, d);
                Assert.GreaterOrEqual(cur, prev, $"decreased at t={t}");
                Assert.LessOrEqual(cur, 1f);
                prev = cur;
                if ((i + 1) % 1000 == 0)
                {
                    Assert.LessOrEqual(cur - windowStart, 0.03f + 1e-4f, $"rose too fast in the 10 s before t={t}");
                    windowStart = cur;
                }
            }
            Assert.Greater(r.Current, 0.95f, "after 30 minutes at speed the ramp is near the cap");
            Assert.AreEqual(r.Target, r.Current, 0.02f, "the rate limit only delays, it never loses the target");
        }

        [Test]
        public void Stepper_CatchesUpToTheFormula_WhenTheSlopeIsGentle()
        {
            var r = new DifficultyRamp(S);
            const float dt = 0.01f;
            float t = 0f, d = 0f;
            for (int i = 0; i < 60000; i++) { t += dt; d += 20f * dt; r.Step(dt, t, d); }
            Assert.AreEqual(DifficultyRamp.Evaluate(S, t, d), r.Current, 1e-3f, "a 72 km/h rider never trips the limiter for long");
        }

        [Test]
        public void Stepper_WithoutRateLimit_EqualsTheFormula()
        {
            var r = new DifficultyRamp(new DifficultySettings { MaxRisePerS = 0f });
            r.Step(1f, 1000f, 30000f);
            Assert.AreEqual(DifficultyRamp.Evaluate(S, 1000f, 30000f), r.Current, 1e-6f);
            r.Step(1f, 10f, 10f);
            Assert.AreEqual(DifficultyRamp.Evaluate(S, 1000f, 30000f), r.Current, 1e-6f, "never decreases even if the inputs do");
        }

        [Test]
        public void DerivedOutputs_MatchTheDesignTable_AtBothEnds()
        {
            var lo = DifficultyRamp.Derive(S, 0f);
            var hi = DifficultyRamp.Derive(S, 1f);
            Assert.AreEqual(6f, lo.TrafficDensityPerKmPerLane, 1e-5f); Assert.AreEqual(16f, hi.TrafficDensityPerKmPerLane, 1e-5f);
            Assert.AreEqual(1f, lo.TrafficDensityMultiplier, 1e-5f); Assert.AreEqual(16f / 6f, hi.TrafficDensityMultiplier, 1e-5f);
            Assert.AreEqual(0.15f, lo.LaneDropsPerKm, 1e-5f); Assert.AreEqual(0.6f, hi.LaneDropsPerKm, 1e-5f);
            Assert.AreEqual(1f, lo.LaneDropFrequencyMultiplier, 1e-5f); Assert.AreEqual(4f, hi.LaneDropFrequencyMultiplier, 1e-4f);
            Assert.AreEqual(0.2f, lo.LowLaneProbability, 1e-5f); Assert.AreEqual(0.55f, hi.LowLaneProbability, 1e-5f);
            Assert.AreEqual(0.05f, lo.MistakeRatePerMinute, 1e-5f); Assert.AreEqual(0.5f, hi.MistakeRatePerMinute, 1e-5f);
            Assert.AreEqual(0.06f, lo.SpeedVariation, 1e-5f); Assert.AreEqual(0.18f, hi.SpeedVariation, 1e-5f);
            Assert.AreEqual(1f, lo.SportsSpawnWeight, 1e-5f); Assert.AreEqual(3f, hi.SportsSpawnWeight, 1e-5f);
            Assert.AreEqual(1f, lo.TruckSpawnWeight, 1e-5f); Assert.AreEqual(2f, hi.TruckSpawnWeight, 1e-5f);
            Assert.AreEqual(1f, lo.HeadwayScale, 1e-5f); Assert.AreEqual(0.6f, hi.HeadwayScale, 1e-5f);
            Assert.AreEqual(0f, lo.AiAggressiveness, 1e-5f); Assert.AreEqual(1f, hi.AiAggressiveness, 1e-5f);
            Assert.AreEqual(0.15f, lo.RainProbability, 1e-5f); Assert.AreEqual(0.4f, hi.RainProbability, 1e-5f);
            Assert.AreEqual(1f, lo.MinSpeedMultiplier, 1e-5f); Assert.AreEqual(1.1f, hi.MinSpeedMultiplier, 1e-5f);
        }

        [Test]
        public void MistakeRate_IsEaseIn()
        {
            float mid = DifficultyRamp.MistakeRate(S, 0.5f);
            Assert.Less(mid, 0.5f * (0.05f + 0.5f), "below the linear midpoint");
            Assert.AreEqual(0.05f + (0.5f - 0.05f) * 0.25f, mid, 1e-5f);
        }

        [Test]
        public void DerivedOutputs_AreMonotonic_InTheRightDirection()
        {
            var prev = DifficultyRamp.Derive(S, 0f);
            for (float d = 0.01f; d <= 1f; d += 0.01f)
            {
                var o = DifficultyRamp.Derive(S, d);
                Assert.GreaterOrEqual(o.TrafficDensityPerKmPerLane, prev.TrafficDensityPerKmPerLane);
                Assert.GreaterOrEqual(o.LaneDropsPerKm, prev.LaneDropsPerKm);
                Assert.GreaterOrEqual(o.MistakeRatePerMinute, prev.MistakeRatePerMinute);
                Assert.GreaterOrEqual(o.SpeedVariation, prev.SpeedVariation);
                Assert.GreaterOrEqual(o.MinSpeedMultiplier, prev.MinSpeedMultiplier);
                Assert.GreaterOrEqual(o.AiAggressiveness, prev.AiAggressiveness);
                Assert.LessOrEqual(o.HeadwayScale, prev.HeadwayScale, "headways shrink");
                prev = o;
            }
            var over = DifficultyRamp.Derive(S, 5f);
            Assert.AreEqual(1f, over.Difficulty01, "input is clamped");
        }

        [Test]
        public void Reset_ReturnsToZero()
        {
            var r = new DifficultyRamp(S);
            r.Step(1f, 1000f, 10000f);
            Assert.Greater(r.Current, 0f);
            r.Reset();
            Assert.AreEqual(0f, r.Current); Assert.AreEqual(0f, r.Target);
            Assert.AreEqual(6f, r.Outputs.TrafficDensityPerKmPerLane, 1e-5f);
        }
    }
}
