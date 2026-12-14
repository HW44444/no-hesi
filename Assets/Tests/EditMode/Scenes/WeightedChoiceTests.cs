using NoHesi.Core.Scenes;
using NUnit.Framework;

namespace NoHesi.Tests.Scenes
{
    public class WeightedChoiceTests
    {
        [Test]
        public void Total_IgnoresNegativeWeights()
        {
            Assert.AreEqual(6f, WeightedChoice.Total(new[] { 1f, -5f, 2f, 3f }), 1e-6f);
            Assert.AreEqual(0f, WeightedChoice.Total(null));
            Assert.AreEqual(0f, WeightedChoice.Total(new float[0]));
        }

        [TestCase(0f, 0)]
        [TestCase(0.09f, 0)]
        [TestCase(0.1f, 1)]
        [TestCase(0.39f, 1)]
        [TestCase(0.4f, 2)]
        [TestCase(0.999f, 2)]
        [TestCase(1f, 2)]
        [TestCase(1.5f, 2)]
        [TestCase(-1f, 0)]
        public void Pick_MapsRollOntoCumulativeIntervals(float roll, int expected)
        {
            var w = new[] { 1f, 3f, 6f };
            Assert.AreEqual(expected, WeightedChoice.Pick(w, roll));
        }

        [Test]
        public void Pick_NeverReturnsAZeroWeightEntry()
        {
            var w = new[] { 0f, 2f, 0f, 1f, 0f };
            for (int i = 0; i <= 1000; i++)
            {
                int idx = WeightedChoice.Pick(w, i / 1000f);
                Assert.IsTrue(idx == 1 || idx == 3, "roll " + i + " picked " + idx);
            }
        }

        [Test]
        public void Pick_WithNoPositiveWeight_ReturnsZero()
        {
            Assert.AreEqual(0, WeightedChoice.Pick(new[] { 0f, 0f }, 0.5f));
            Assert.AreEqual(0, WeightedChoice.Pick(new[] { -1f, -2f }, 0.5f));
            Assert.AreEqual(0, WeightedChoice.Pick(null, 0.5f));
            Assert.AreEqual(0, WeightedChoice.Pick(new float[0], 0.5f));
        }

        [Test]
        public void Pick_IsMonotonicInTheRoll()
        {
            var w = new[] { 2f, 1f, 0f, 4f, 3f };
            int prev = -1;
            for (int i = 0; i <= 10000; i++)
            {
                int idx = WeightedChoice.Pick(w, i / 10000f);
                Assert.GreaterOrEqual(idx, prev);
                prev = idx;
            }
        }

        [Test]
        public void Probability_MatchesWeights()
        {
            var w = new[] { 1f, 1f, 2f };
            Assert.AreEqual(0.25f, WeightedChoice.Probability(w, 0), 1e-6f);
            Assert.AreEqual(0.5f, WeightedChoice.Probability(w, 2), 1e-6f);
            Assert.AreEqual(0f, WeightedChoice.Probability(w, 5));
            Assert.AreEqual(0f, WeightedChoice.Probability(new[] { 0f }, 0));
        }

        [Test]
        public void SeededRoller_SampleFrequenciesFollowTheWeights()
        {
            var w = new[] { 0.5f, 0.3f, 0f, 0.2f };
            var counts = new int[4];
            var roller = new SeededRoller(1234);
            const int n = 200000;
            for (int i = 0; i < n; i++) counts[roller.Pick(w)]++;
            Assert.AreEqual(0, counts[2], "zero weight never chosen");
            Assert.AreEqual(0.5f, counts[0] / (float)n, 0.01f);
            Assert.AreEqual(0.3f, counts[1] / (float)n, 0.01f);
            Assert.AreEqual(0.2f, counts[3] / (float)n, 0.01f);
        }

        [Test]
        public void SeededRoller_IsDeterministicPerSeed_AndDiffersBetweenSeeds()
        {
            var a = new SeededRoller(77);
            var b = new SeededRoller(77);
            var c = new SeededRoller(78);
            bool anyDifferent = false;
            for (int i = 0; i < 100; i++)
            {
                float ra = a.NextRoll(), rb = b.NextRoll(), rc = c.NextRoll();
                Assert.AreEqual(ra, rb);
                Assert.GreaterOrEqual(ra, 0f); Assert.Less(ra, 1f);
                if (ra != rc) anyDifferent = true;
            }
            Assert.IsTrue(anyDifferent);
            Assert.AreEqual(77, a.Seed);
        }

        [Test]
        public void SeededRoller_RangeStaysInsideBounds()
        {
            var r = new SeededRoller(5);
            for (int i = 0; i < 10000; i++)
            {
                float v = r.Range(-3f, 9f);
                Assert.GreaterOrEqual(v, -3f);
                Assert.Less(v, 9f);
            }
        }

        [Test]
        public void SeededRoller_DerivedSeedsAreStableAndDistinct()
        {
            var r = new SeededRoller(2024);
            int road = r.DeriveSeed(1), traffic = r.DeriveSeed(2), weather = r.DeriveSeed(3);
            Assert.AreEqual(road, new SeededRoller(2024).DeriveSeed(1));
            Assert.AreNotEqual(road, traffic);
            Assert.AreNotEqual(traffic, weather);
            Assert.AreNotEqual(0, road);
            Assert.AreNotEqual(new SeededRoller(2025).DeriveSeed(1), road);
        }
    }
}
