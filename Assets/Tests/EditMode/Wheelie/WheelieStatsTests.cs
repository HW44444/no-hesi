using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Wheelie
{
    public class WheelieStatsTests
    {
        [Test]
        public void Record_AccumulatesAndTracksBests()
        {
            var s = new WheelieStats();
            s.Record(new WheelieResult { DistanceM = 50f, DurationS = 2f, MaxAngleDeg = 30f, LandingQuality = 0.9f, Reward = 120 });
            s.Record(new WheelieResult { DistanceM = 180f, DurationS = 6.2f, MaxAngleDeg = 44f, LandingQuality = 0.5f, Reward = 676 });
            s.Record(new WheelieResult { DistanceM = 20f, DurationS = 8f, MaxAngleDeg = 25f, LandingQuality = 0.1f, Reward = 30 });
            s.Record(new WheelieResult { DistanceM = 90f, DurationS = 3f, MaxAngleDeg = 70f, LoopedOut = true, Reward = 0 });
            Assert.AreEqual(4, s.Count);
            Assert.AreEqual(1, s.LoopOuts);
            Assert.AreEqual(1, s.CleanLandings);
            Assert.AreEqual(1, s.SlamLandings);
            Assert.AreEqual(180f, s.LongestDistanceM, 1e-6f);
            Assert.AreEqual(8f, s.LongestDurationS, 1e-6f);
            Assert.AreEqual(340f, s.TotalDistanceM, 1e-4f);
            Assert.AreEqual(19.2f, s.TotalDurationS, 1e-4f);
            Assert.AreEqual(70f, s.MaxAngleDeg, 1e-6f);
            Assert.AreEqual(826, s.TotalReward);
            Assert.AreEqual(676, s.BestReward);
        }

        [Test]
        public void UncountedLoopOut_OnlyBumpsLoopOuts()
        {
            var s = new WheelieStats();
            s.RecordUncountedLoopOut();
            Assert.AreEqual(1, s.LoopOuts);
            Assert.AreEqual(0, s.Count);
        }

        [Test]
        public void CopyTo_FillsTheRunSummary_AndResetClears()
        {
            var s = new WheelieStats();
            s.Record(new WheelieResult { DistanceM = 180f, DurationS = 6.2f, MaxAngleDeg = 44f, LandingQuality = 0.5f, Reward = 676 });
            s.Record(new WheelieResult { DistanceM = 10f, DurationS = 1f, MaxAngleDeg = 60f, LoopedOut = true });
            var summary = new RunSummary();
            s.CopyTo(summary);
            Assert.AreEqual(2, summary.wheelieCount);
            Assert.AreEqual(1, summary.loopOuts);
            Assert.AreEqual(180f, summary.longestWheelieM, 1e-6f);
            Assert.AreEqual(6.2f, summary.longestWheelieS, 1e-6f);
            Assert.AreEqual(190f, summary.totalWheelieM, 1e-4f);
            Assert.AreEqual(60f, summary.maxWheelieAngleDeg, 1e-6f);
            Assert.AreEqual(676, summary.moneyWheelies);
            s.CopyTo(null);
            s.Reset();
            Assert.AreEqual(0, s.Count);
            Assert.AreEqual(0, s.LoopOuts);
            Assert.AreEqual(0f, s.TotalDistanceM, 1e-6f);
            Assert.AreEqual(0, s.TotalReward);
            Assert.AreEqual(0, s.BestReward);
        }

        [Test]
        public void NegativeNumbers_AreIgnored()
        {
            var s = new WheelieStats();
            s.Record(new WheelieResult { DistanceM = -5f, DurationS = -1f, Reward = 0, LandingQuality = 0.5f });
            Assert.AreEqual(0f, s.TotalDistanceM, 1e-6f);
            Assert.AreEqual(0f, s.LongestDistanceM, 1e-6f);
            Assert.AreEqual(0f, s.TotalDurationS, 1e-6f);
        }
    }
}
