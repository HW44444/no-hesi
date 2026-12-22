using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Wheelie
{
    public class WheelieScorerTests
    {
        static readonly WheelieScorer S = new WheelieScorer();

        /// <summary>design.md §7.9 worked example: 180 m, 6.2 s, 32° average, θ_b 48.7°, 105 km/h.</summary>
        static WheelieResult Example() => new WheelieResult
        {
            DistanceM = 180f, DurationS = 6.2f, AverageAngleDeg = 32f, BalancePointDeg = 48.7f,
            AverageSpeedMs = Units.KmhToMs(105f), MaxAngleDeg = 40f, LandingQuality = 0.8f, LandingPitchRateDegS = 12f,
        };

        [Test]
        public void WorkedExample_Pays679_DesignRoundsTo676()
        {
            var w = Example();
            Assert.AreEqual(1.5045f, Economy.Default.WheelieAngleFactor(32f, 48.7f), 1e-3f);
            Assert.AreEqual(1.1607f, Economy.Default.WheelieSpeedFactor(Units.KmhToMs(105f)), 1e-3f);
            Assert.AreEqual(50, Economy.Default.WheelieDurationBonus(6.2f));
            Assert.AreEqual(679, S.Reward(w), "180·2·1.5045·1.1607 + 50 = 678.65");
            Assert.AreEqual(676, S.Reward(w), 5, "the design text rounds the factors to 1.50 and 1.16");
            Assert.AreEqual(Economy.Default.Reward(w), S.Reward(w), "the Progression economy prices it the same");
            var b = S.Score(w);
            Assert.False(b.LoopedOut);
            Assert.AreEqual(1f, b.LandingScale, 1e-6f);
            Assert.AreEqual(1f, b.AssistScale, 1e-6f);
            Assert.AreEqual(628.65, b.DistanceMoney, 0.1);
            Assert.AreEqual(679, b.Total);
        }

        [Test]
        public void LoopOut_PaysNothing()
        {
            var w = Example();
            w.LoopedOut = true;
            w.DistanceM = 5000f;
            Assert.AreEqual(0, S.Reward(w));
            Assert.True(S.Score(w).LoopedOut);
            Assert.AreEqual(0, S.Score(w).Total);
        }

        [Test]
        public void EndedByACrash_PaysNothing_AndIsNotASlam()
        {
            var w = Example();
            w.Crashed = true;
            w.LandingQuality = 0f;             // what the tracker reports for a wheelie that was never landed
            Assert.AreEqual(0, S.Reward(w));
            Assert.AreEqual(0, S.Reward(w, assistOn: true));
            var b = S.Score(w);
            Assert.True(b.Crashed);
            Assert.False(b.LoopedOut);
            Assert.AreEqual(0, b.Total);
            Assert.False(S.IsSlam(w));
            Assert.AreEqual(0, Economy.Default.Reward(w), "the Progression economy forfeits it too");
            w.LoopedOut = true;
            Assert.False(S.IsSlam(w), "a loop-out is not a slam landing either");
        }

        [Test]
        public void SlamLanding_HalvesThePayout()
        {
            var w = Example();
            w.LandingQuality = 0.25f;
            Assert.True(S.IsSlam(w));
            Assert.AreEqual(339, S.Reward(w), "678.65 × 0.5 = 339.3");
            Assert.AreEqual(0.5f, S.Score(w).LandingScale, 1e-6f);
            w.LandingQuality = 0.26f;
            Assert.False(S.IsSlam(w));
            Assert.AreEqual(679, S.Reward(w));
            w.LandingQuality = 0f;
            Assert.AreEqual(339, S.Reward(w));
        }

        [Test]
        public void Assist_Pays60Percent()
        {
            var w = Example();
            Assert.AreEqual(407, S.Reward(w, assistOn: true), "678.65 × 0.6 = 407.2");
            Assert.AreEqual(0.6f, S.Score(w, true).AssistScale, 1e-6f);
            w.LandingQuality = 0.1f;
            Assert.AreEqual(204, S.Reward(w, assistOn: true), "slam and assist stack: 678.65 × 0.5 × 0.6 = 203.6");
        }

        [TestCase(0f, 0L)]
        [TestCase(4.99f, 0L)]
        [TestCase(5f, 50L)]
        [TestCase(9.99f, 50L)]
        [TestCase(10f, 100L)]
        [TestCase(39.9f, 350L)]
        [TestCase(40f, 400L)]
        [TestCase(100f, 400L)]
        [TestCase(-3f, 0L)]
        public void DurationBonus_50PerFullFiveSeconds_Max400(float duration, long expected)
        {
            Assert.AreEqual(expected, Economy.Default.WheelieDurationBonus(duration));
        }

        [Test]
        public void AngleFactor_ClampsBetween1And2_AndIsMonotonic()
        {
            Assert.AreEqual(1f, Economy.Default.WheelieAngleFactor(5f, 48f), 1e-6f);
            Assert.AreEqual(1f, Economy.Default.WheelieAngleFactor(15f, 48f), 1e-6f);
            Assert.AreEqual(1.5f, Economy.Default.WheelieAngleFactor(31.5f, 48f), 1e-5f);
            Assert.AreEqual(2f, Economy.Default.WheelieAngleFactor(48f, 48f), 1e-6f);
            Assert.AreEqual(2f, Economy.Default.WheelieAngleFactor(80f, 48f), 1e-6f);
            float prev = Economy.Default.WheelieAngleFactor(0f, 48f);
            for (float a = 1f; a <= 60f; a += 1f)
            {
                float cur = Economy.Default.WheelieAngleFactor(a, 48f);
                Assert.GreaterOrEqual(cur, prev);
                prev = cur;
            }
            Assert.AreEqual(2f, Economy.Default.WheelieAngleFactor(20f, 15f), 1e-6f, "a degenerate balance point (span floored to 1°) still yields a clamped factor");
        }

        [Test]
        public void SpeedFactor_ClampsBetween1And1_5()
        {
            Assert.AreEqual(1f, Economy.Default.WheelieSpeedFactor(0f), 1e-6f);
            Assert.AreEqual(1f, Economy.Default.WheelieSpeedFactor(Units.KmhToMs(60f)), 1e-5f);
            Assert.AreEqual(1.25f, Economy.Default.WheelieSpeedFactor(Units.KmhToMs(130f)), 1e-4f);
            Assert.AreEqual(1.5f, Economy.Default.WheelieSpeedFactor(Units.KmhToMs(200f)), 1e-5f);
            Assert.AreEqual(1.5f, Economy.Default.WheelieSpeedFactor(Units.KmhToMs(300f)), 1e-5f);
        }

        [Test]
        public void MissingAverages_FallBackLikeTheEconomy()
        {
            var w = new WheelieResult { DistanceM = 100f, DurationS = 2f, MaxAngleDeg = 40f, LandingQuality = 1f };
            // avg = 0.75 × 40 = 30°, balance 47° → (30 − 15)/32 = 0.46875 → 1.46875; speed factor 1 → 293.75
            Assert.AreEqual(294, S.Reward(w));
            Assert.AreEqual(Economy.Default.Reward(w), S.Reward(w));
            var b = S.Score(w);
            Assert.AreEqual(1.46875f, b.AngleFactor, 1e-5f);
            Assert.AreEqual(1f, b.SpeedFactor, 1e-6f);
        }

        [Test]
        public void DistanceAndEdgeCases()
        {
            var w = new WheelieResult { DistanceM = 0f, DurationS = 12f, AverageAngleDeg = 30f, BalancePointDeg = 47f, LandingQuality = 1f };
            Assert.AreEqual(100, S.Reward(w), "no distance, two duration blocks");
            w.DistanceM = -50f;
            Assert.AreEqual(100, S.Reward(w), "negative distance counts as zero");
            w = new WheelieResult { DistanceM = 10f, DurationS = 1f, AverageAngleDeg = 10f, BalancePointDeg = 47f, AverageSpeedMs = 10f, LandingQuality = 1f };
            Assert.AreEqual(20, S.Reward(w), "10 m × 2 with both factors at 1");
            Assert.AreEqual(0, S.Reward(default));
        }

        [Test]
        public void CustomSettings_AreApplied()
        {
            var custom = new Economy(new EconomySettings { WheelieMoneyPerMeter = 4f, WheelieDurationBonusPerBlock = 100 });
            var s = new WheelieScorer(0.5f, custom);
            var w = new WheelieResult { DistanceM = 10f, DurationS = 5f, AverageAngleDeg = 10f, BalancePointDeg = 47f, LandingQuality = 1f };
            Assert.AreEqual(140, s.Reward(w));
            Assert.AreEqual(70, s.Reward(w, true));
            Assert.AreSame(custom, s.Prices);
        }

        [Test]
        public void TunedEconomy_PricesTheLiveEstimateAndTheRunSummaryAlike()
        {
            // The SaveSystem installs its tuned economy after the wheelie system has built its scorer: no copy may be kept.
            var original = Economy.Default;
            var w = Example();
            try
            {
                Economy.Default = new Economy(new EconomySettings { WheelieMoneyPerMeter = 6f, WheelieSlamPayoutScale = 0.25f });
                Assert.AreEqual(1936, S.Reward(w), "3 × 628.65 + 50");
                Assert.AreEqual(Economy.Default.Reward(w), S.Reward(w));
                w.LandingQuality = 0.1f;
                Assert.AreEqual(484, S.Reward(w), "the tuned slam share");
            }
            finally { Economy.Default = original; }
            Assert.AreEqual(339, S.Reward(w), "the design defaults are back");
        }
    }
}
