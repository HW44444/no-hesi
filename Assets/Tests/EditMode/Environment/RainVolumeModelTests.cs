using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Environment
{
    /// <summary>The arithmetic behind the rain particles, with the default numbers of the RainEffects component.</summary>
    public class RainVolumeModelTests
    {
        const float Height = 16f, Eye = 1.2f, Fall = 11f, Accel = 0.6f * 9.81f, HalfBox = 20f, ExtraLead = 0.08f;

        [Test]
        public void FallTimeSolvesTheEquationOfMotion()
        {
            foreach (float a in new[] { 0f, 1f, Accel, 9.81f })
            {
                float t = RainVolumeModel.FallTimeS(Height, Fall, a);
                Assert.AreEqual(Height, Fall * t + 0.5f * a * t * t, 1e-3f, $"acceleration {a}");
            }
            Assert.AreEqual(0f, RainVolumeModel.FallTimeS(-1f, Fall, Accel), 1e-6f);
            Assert.Less(RainVolumeModel.FallTimeS(Height - Eye, Fall, Accel), RainVolumeModel.FallTimeS(Height, Fall, Accel));
        }

        [TestCase(0f)]
        [TestCase(44f)]
        [TestCase(80f)]
        [TestCase(95f)]
        public void DropsCrossEyeHeightAroundTheRiderAtAnySpeed(float speed)
        {
            foreach (float back in new[] { 0.5f, 1f, 1.5f })
            {
                float t = RainVolumeModel.FallTimeS(Height - Eye, Fall, Accel);
                float lead = back * t + ExtraLead;
                float front = RainVolumeModel.CrossingOffsetM(HalfBox, speed, lead, t, back);
                float rear = RainVolumeModel.CrossingOffsetM(-HalfBox, speed, lead, t, back);
                Assert.GreaterOrEqual(front, HalfBox - 1e-3f, "rain ahead of the rider");
                Assert.Less(rear, -8f, "and still some behind");
                Assert.AreEqual(speed * ExtraLead, 0.5f * (front + rear), 1e-3f);
            }
        }

        [Test]
        public void AShortFixedLeadWouldLeaveTheRainBehind()
        {
            // The defect this model replaces: 0.6 s of lead against a fall time of 1.05 s.
            float t = RainVolumeModel.FallTimeS(Height - Eye, Fall, Accel);
            Assert.AreEqual(1.05f, t, 0.02f);
            Assert.Less(RainVolumeModel.CrossingOffsetM(HalfBox, 55f, 0.6f, t, 1f), 0f);
        }

        [Test]
        public void OnlyFullIntensityFillsTheBudget()
        {
            float life = RainVolumeModel.FallTimeS(Height, Fall, Accel) + 0.05f;
            foreach (int budget in new[] { 300, 1200, 2200, 3000 })
            {
                foreach (float exponent in new[] { 0.6f, 1f, 1.5f })
                {
                    float prev = 0f;
                    for (int i = 1; i <= 100; i++)
                    {
                        float live = RainVolumeModel.DropsPerSecond(i / 100f, exponent, budget, life) * life;
                        Assert.Greater(live, prev, "more rain, more drops");
                        if (i < 100) Assert.Less(live, budget, "the cap is not reached below full intensity");
                        prev = live;
                    }
                    Assert.AreEqual(budget, prev, budget * 1e-3f);
                }
            }
            Assert.AreEqual(0f, RainVolumeModel.DropsPerSecond(0f, 0.6f, 1200, life));
            Assert.AreEqual(0f, RainVolumeModel.DropsPerSecond(1f, 0.6f, -5, life));
        }

        [Test]
        public void DropCountFollowsTheStormAndTheSpeed()
        {
            var m = new RainModel();
            float Live(float storm, float kmh) => RainVolumeModel.Density01(m.NormalisedIntensity(storm, Units.KmhToMs(kmh)), 0.6f) * 1200f;
            Assert.Greater(Live(1f, 0f), Live(0.3f, 0f) * 1.8f, "a downpour shows about twice the drops of a drizzle");
            Assert.Greater(Live(0.3f, 300f), Live(0.3f, 0f) * 1.8f, "and riding fast into it about doubles them");
            Assert.Greater(Live(0.3f, 0f), 200f, "a drizzle stays visible on Medium");
        }
    }
}
