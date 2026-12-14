using NoHesi.Core;
using NoHesi.Core.Traffic;
using NUnit.Framework;

namespace NoHesi.Tests.Traffic
{
    public class SpawnPolicyTests
    {
        readonly SpawnPolicy policy = new SpawnPolicy(new SpawnPolicySettings());

        [TestCase(0f, 6f)]
        [TestCase(0.5f, 11f)]
        [TestCase(1f, 16f)]
        [TestCase(1.7f, 16f)]
        [TestCase(-1f, 6f)]
        public void DensityIsLinearAndClamped(float difficulty, float expected)
        {
            Assert.AreEqual(expected, policy.DensityPerKmPerLane(difficulty), 1e-4f);
        }

        [Test]
        public void DensityAndSpeedVariationAreMonotonic()
        {
            float prevD = -1f, prevV = -1f;
            for (float d = 0f; d <= 1.0001f; d += 0.05f)
            {
                float dens = policy.DensityPerKmPerLane(d), var = policy.SpeedVariation(d);
                Assert.GreaterOrEqual(dens, prevD); Assert.GreaterOrEqual(var, prevV);
                prevD = dens; prevV = var;
            }
            Assert.AreEqual(0.06f, policy.SpeedVariation(0f), 1e-5f);
            Assert.AreEqual(0.18f, policy.SpeedVariation(1f), 1e-5f);
        }

        [Test]
        public void TargetCountFollowsDensityLanesAndWindow()
        {
            // window = 420 ahead + 140 behind = 560 m; 6 veh/km/lane × 3 lanes × 0.56 km = 10.08 → 10
            Assert.AreEqual(10, policy.TargetCount(0f, 3));
            // 16 × 3 × 0.56 = 26.88 → 27
            Assert.AreEqual(27, policy.TargetCount(1f, 3));
            Assert.AreEqual(policy.TargetCount(0.5f, 1) * 3, policy.TargetCount(0.5f, 3), 1);
            Assert.AreEqual((int)MathUtil.Round(27 * 0.15f), policy.OncomingTargetCount(1f, 3));
        }

        [Test]
        public void CruiseSpeedSamplesStayInRangeAndCentreOnTheMean()
        {
            var a = VehicleCatalog.Get(VehicleArchetypeId.Sedan);
            var rng = new TrafficRng(42);
            double sum = 0; int n = 20000; float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                float v = policy.SampleCruiseSpeed(a, 0.5f, ref rng);
                sum += v; if (v < min) min = v; if (v > max) max = v;
                Assert.That(v, Is.InRange(a.CruiseSpeedMinMs * 0.9f, a.CruiseSpeedMaxMs * 1.1f));
            }
            Assert.AreEqual(a.CruiseSpeedMeanMs, sum / n, a.CruiseSpeedMeanMs * 0.01f);
            Assert.Less(max - min, a.CruiseSpeedMeanMs * 0.12f * 2f * 2f + 0.1f, "clamped to ±2σ");
            Assert.Greater(max - min, a.CruiseSpeedMeanMs * 0.12f * 2f, "spread actually used");
        }

        [Test]
        public void SpeedSpreadGrowsWithDifficulty()
        {
            var a = VehicleCatalog.Get(VehicleArchetypeId.CompactCar);
            Assert.Less(Spread(a, 0f), Spread(a, 1f));
        }

        float Spread(VehicleArchetype a, float d)
        {
            var rng = new TrafficRng(9);
            double sum = 0, sq = 0; int n = 5000;
            for (int i = 0; i < n; i++) { float v = policy.SampleCruiseSpeed(a, d, ref rng); sum += v; sq += v * v; }
            double mean = sum / n;
            return (float)System.Math.Sqrt(sq / n - mean * mean);
        }

        [Test]
        public void RequiredGapAndDespawnRules()
        {
            Assert.AreEqual(10f, policy.RequiredSpawnGap(5f), 1e-5f, "absolute floor");
            Assert.AreEqual(30f, policy.RequiredSpawnGap(30f), 1e-5f, "1 s headway");
            Assert.IsTrue(policy.ShouldDespawn(-251f));
            Assert.IsFalse(policy.ShouldDespawn(-249f));
            Assert.IsTrue(policy.ShouldDespawn(601f));
            Assert.IsFalse(policy.ShouldDespawn(599f));
            Assert.IsTrue(policy.InsidePlayerExclusion(20f));
            Assert.IsTrue(policy.InsidePlayerExclusion(-20f));
            Assert.IsFalse(policy.InsidePlayerExclusion(60f));
            Assert.IsTrue(policy.ShouldDespawnOncoming(-81f));
            Assert.IsFalse(policy.ShouldDespawnOncoming(300f));
        }

        [Test]
        public void SpawnOffsetsLandInsideTheWindows()
        {
            var rng = new TrafficRng(5);
            int behind = 0;
            for (int i = 0; i < 5000; i++)
            {
                float o = policy.SampleSpawnOffset(ref rng, true);
                if (o < 0f) { behind++; Assert.That(-o, Is.InRange(50f, 140f)); }
                else Assert.That(o, Is.InRange(90f, 420f));
            }
            Assert.AreEqual(1000, behind, 150, "about 20 % behind");
            for (int i = 0; i < 500; i++) Assert.Greater(policy.SampleSpawnOffset(ref rng, false), 0f);
        }
    }
}
