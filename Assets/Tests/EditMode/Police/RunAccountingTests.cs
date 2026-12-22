using NoHesi.Core;
using NoHesi.Core.Police;
using NUnit.Framework;

namespace NoHesi.Tests.Police
{
    public class RunAccountingTests
    {
        static Economy E => Economy.Default;

        [Test]
        public void ACrash_EndsTheRide_ForLeanSpeedAndTime()
        {
            var stats = new RunStats();
            for (int i = 0; i < 100; i++) Assert.IsTrue(RunAccounting.AdvanceRide(stats, 0.1f, 40f, -48f, crashed: false));
            float average = stats.AverageSpeedMs;
            for (int i = 0; i < 25; i++) Assert.IsFalse(RunAccounting.AdvanceRide(stats, 0.1f, 60f - i, 180f, crashed: true));
            Assert.AreEqual(48f, stats.MaxLeanDeg, 1e-4f, "the tumbling bike's roll is not the rider's lean");
            Assert.AreEqual(40f, stats.TopSpeedMs, 1e-4f);
            Assert.AreEqual(10f, stats.DurationS, 1e-3f);
            Assert.AreEqual(average, stats.AverageSpeedMs, 1e-6f, "the slide does not cost average speed");
        }

        [Test]
        public void TheSummary_CarriesTheSpeedNotHeld_AndForHowLong()
        {
            var stats = new RunStats { EndReason = RunEndReason.Caught, MinimumSpeedMs = 38.9f, BelowMinimumS = 11f, PoliceThreatAtEnd = 1f };
            var summary = E.BuildSummary(stats);
            Assert.AreEqual(38.9f, summary.minimumSpeedMs); Assert.AreEqual(11f, summary.belowMinimumS);
            stats.Reset();
            Assert.AreEqual(0f, stats.MinimumSpeedMs); Assert.AreEqual(0f, stats.BelowMinimumS);
        }

        [Test]
        public void ConfirmPress_ActsOnTheSecondPressInTime()
        {
            var c = new ConfirmPress();
            Assert.IsFalse(c.Press(10f, 1.5f), "a single press only arms");
            Assert.IsTrue(c.IsArmed(11f));
            Assert.IsTrue(c.Press(11f, 1.5f));
            Assert.IsFalse(c.Press(11.1f, 1.5f), "a confirmed press does not confirm the next");
            Assert.IsFalse(c.Press(20f, 1.5f), "too late: armed afresh");
            Assert.IsTrue(c.Press(21.4f, 1.5f));
            Assert.IsTrue(c.Press(30f, 0f), "no window = no confirmation");
        }

        [Test]
        public void NearMiss_WithAPricedEvent_TrustsTheReward()
        {
            var stats = new RunStats();
            var n = new NearMissInfo { GapM = 0.3f, ClosingSpeedMs = 20f, PlayerSpeedMs = 40f, Reward = 123 };
            long paid = RunAccounting.CreditNearMiss(E, stats, in n, 10f, false);
            Assert.AreEqual(123, paid);
            Assert.AreEqual(1, stats.NearMisses);
            Assert.AreEqual(123, stats.NearMissMoney);
            Assert.AreEqual(1, stats.Combo.Streak, "the combo follows for the HUD");
        }

        [Test]
        public void NearMiss_WithoutAReward_UsesTheEconomyFormula()
        {
            var stats = new RunStats();
            var n = new NearMissInfo { GapM = 0.3f, ClosingSpeedMs = 20f, PlayerSpeedMs = 40f };
            long paid = RunAccounting.CreditNearMiss(E, stats, in n, 10f, false);
            Assert.AreEqual(E.Reward(in n, 1f, false), paid);
            Assert.Greater(paid, 0);
            Assert.AreEqual(1, stats.NearMisses);
            Assert.AreEqual(paid, stats.NearMissMoney);
            long second = RunAccounting.CreditNearMiss(E, stats, in n, 11f, false);
            Assert.Greater(second, paid, "the second within the combo window pays more");
            Assert.AreEqual(2, stats.NearMisses);
        }

        [Test]
        public void LaneSplit_BothPaths()
        {
            var stats = new RunStats();
            var priced = new LaneSplitInfo { GapM = 1.5f, PlayerSpeedMs = 40f, LengthM = 6f, Reward = 20 };
            Assert.AreEqual(20, RunAccounting.CreditLaneSplit(E, stats, in priced, 1f));
            var unpriced = new LaneSplitInfo { GapM = 1.5f, PlayerSpeedMs = 40f, LengthM = 6f };
            long paid = RunAccounting.CreditLaneSplit(E, stats, in unpriced, 50f);
            Assert.AreEqual(E.Reward(in unpriced, 1f), paid);
            Assert.AreEqual(2, stats.LaneSplits);
            Assert.AreEqual(20 + paid, stats.LaneSplitMoney);
        }

        [Test]
        public void Wheelie_WithAReward_IsCreditedAsPriced()
        {
            var stats = new RunStats();
            var w = new WheelieResult { DistanceM = 120f, DurationS = 4f, MaxAngleDeg = 40f, LandingQuality = 0.8f, Reward = 300 };
            Assert.AreEqual(300, RunAccounting.CreditWheelie(E, stats, in w));
            Assert.AreEqual(1, stats.WheelieCount);
            Assert.AreEqual(300, stats.WheelieMoney);
            Assert.AreEqual(120f, stats.LongestWheelieM);
            Assert.AreEqual(4f, stats.LongestWheelieS);
            Assert.AreEqual(40f, stats.MaxWheelieAngleDeg);
            Assert.AreEqual(120f, stats.TotalWheelieM);
            Assert.AreEqual(0, stats.LoopOuts);
        }

        [Test]
        public void Wheelie_LoopOut_PaysNothing_AndCountsTheLoopOut()
        {
            var stats = new RunStats();
            var w = new WheelieResult { DistanceM = 50f, DurationS = 2f, MaxAngleDeg = 60f, LoopedOut = true, Reward = 999 };
            Assert.AreEqual(0, RunAccounting.CreditWheelie(E, stats, in w), "a loop-out forfeits even a filled reward");
            Assert.AreEqual(1, stats.WheelieCount);
            Assert.AreEqual(1, stats.LoopOuts);
            Assert.AreEqual(0, stats.WheelieMoney);
        }

        [Test]
        public void Wheelie_WithoutAReward_UsesTheEconomy()
        {
            var stats = new RunStats();
            var w = new WheelieResult { DistanceM = 200f, DurationS = 6f, MaxAngleDeg = 40f, LandingQuality = 0.9f, AverageAngleDeg = 35f, AverageSpeedMs = 30f, BalancePointDeg = 47f };
            long paid = RunAccounting.CreditWheelie(E, stats, in w);
            Assert.AreEqual(E.Reward(in w), paid);
            Assert.Greater(paid, 0);
        }

        [Test]
        public void NullStats_PayNothing()
        {
            var n = new NearMissInfo { Reward = 10 };
            Assert.AreEqual(0, RunAccounting.CreditNearMiss(E, null, in n, 0f, false));
            var l = new LaneSplitInfo { Reward = 10 };
            Assert.AreEqual(0, RunAccounting.CreditLaneSplit(E, null, in l, 0f));
            var w = new WheelieResult { Reward = 10 };
            Assert.AreEqual(0, RunAccounting.CreditWheelie(E, null, in w));
        }

        [Test]
        public void Milestones_CrossedExactlyOnce()
        {
            Assert.IsFalse(RunAccounting.CrossedMilestone(E, 4000f, 4999f, out _, out _));
            Assert.IsTrue(RunAccounting.CrossedMilestone(E, 4999f, 5000f, out float km, out long reward));
            Assert.AreEqual(5f, km); Assert.AreEqual(200, reward);
            Assert.IsFalse(RunAccounting.CrossedMilestone(E, 5000f, 5001f, out _, out _), "not again");
            Assert.IsTrue(RunAccounting.CrossedMilestone(E, 9990f, 10010f, out km, out reward));
            Assert.AreEqual(10f, km); Assert.AreEqual(500, reward);
            Assert.IsFalse(RunAccounting.CrossedMilestone(E, 6000f, 5000f, out _, out _), "going backwards never crosses");
            Assert.IsFalse(RunAccounting.CrossedMilestone(E, 50000f, 60000f, out _, out _), "all done");
        }

        [Test]
        public void Milestones_SkippingOneInAStep_ReportsTheFirstOne()
        {
            Assert.IsTrue(RunAccounting.CrossedMilestone(E, 4000f, 12000f, out float km, out long reward));
            Assert.AreEqual(5f, km); Assert.AreEqual(200, reward);
        }
    }
}
