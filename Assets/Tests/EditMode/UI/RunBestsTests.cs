using NoHesi.Core;
using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class RunBestsTests
    {
        static BestsSnapshot Before() => BestsSnapshot.From(new PlayerStats { topSpeedMs = 70f, bestWheelieM = 120f, bestWheelieS = 6f, bestMoney = 5000, bestNearMissCombo = 4 });

        [Test]
        public void Snapshot_CopiesTheSaveBests()
        {
            var b = Before();
            Assert.IsTrue(b.Valid);
            Assert.AreEqual(70f, b.TopSpeedMs);
            Assert.AreEqual(120f, b.WheelieM);
            Assert.AreEqual(6f, b.WheelieS);
            Assert.AreEqual(5000, b.Money);
            Assert.AreEqual(4, b.Combo);
            Assert.IsFalse(BestsSnapshot.From(null).Valid);
        }

        [Test]
        public void NothingBeaten_NoBadges()
        {
            var s = new RunSummary { topSpeedMs = 70f, wheelieCount = 2, longestWheelieM = 120f, longestWheelieS = 6f, moneyTotal = 5000, bestCombo = 4 };
            Assert.AreEqual(BeatenBests.None, RunBests.Beaten(s, Before()), "equalling a best does not beat it");
            Assert.AreEqual(0, RunBests.Labels(BeatenBests.None, new string[RunBests.MaxLabels]));
            Assert.AreEqual(BeatenBests.None, RunBests.Beaten(null, Before()));
        }

        [Test]
        public void EachBest_IsDetectedOnItsOwn()
        {
            var before = Before();
            Assert.AreEqual(BeatenBests.TopSpeed, RunBests.Beaten(new RunSummary { topSpeedMs = 71f }, before));
            Assert.AreEqual(BeatenBests.WheelieDistance, RunBests.Beaten(new RunSummary { wheelieCount = 1, longestWheelieM = 130f, longestWheelieS = 3f }, before));
            Assert.AreEqual(BeatenBests.WheelieTime, RunBests.Beaten(new RunSummary { wheelieCount = 1, longestWheelieM = 60f, longestWheelieS = 7f }, before));
            Assert.AreEqual(BeatenBests.Payout, RunBests.Beaten(new RunSummary { moneyTotal = 5001 }, before));
            Assert.AreEqual(BeatenBests.Combo, RunBests.Beaten(new RunSummary { bestCombo = 5 }, before));
            Assert.AreEqual(BeatenBests.Distance, RunBests.Beaten(new RunSummary { IsNewBestDistance = true }, before));
            Assert.AreEqual(BeatenBests.None, RunBests.Beaten(new RunSummary { wheelieCount = 0, longestWheelieM = 999f, longestWheelieS = 99f }, before), "no wheelie, no wheelie best");
        }

        [Test]
        public void WithoutASnapshot_OnlyTheDistanceFlagCounts()
        {
            var s = new RunSummary { IsNewBestDistance = true, topSpeedMs = 99f, wheelieCount = 3, longestWheelieM = 500f, longestWheelieS = 20f, moneyTotal = 99999, bestCombo = 12 };
            Assert.AreEqual(BeatenBests.Distance, RunBests.Beaten(s, default));
            s.IsNewBestDistance = false;
            Assert.AreEqual(BeatenBests.None, RunBests.Beaten(s, default));
        }

        [Test]
        public void FirstRun_ACombosOfOneOrAZeroPayoutAreNotBests()
        {
            var fresh = BestsSnapshot.From(new PlayerStats());
            var s = new RunSummary { topSpeedMs = 40f, bestCombo = 1, moneyTotal = 0 };
            Assert.AreEqual(BeatenBests.TopSpeed, RunBests.Beaten(s, fresh));
            s.bestCombo = 2; s.moneyTotal = 10;
            Assert.AreEqual(BeatenBests.TopSpeed | BeatenBests.Combo | BeatenBests.Payout, RunBests.Beaten(s, fresh));
        }

        [Test]
        public void Labels_AreLiterals_InDisplayOrder_OneWheelieBadge()
        {
            var into = new string[RunBests.MaxLabels];
            var all = BeatenBests.Distance | BeatenBests.TopSpeed | BeatenBests.WheelieDistance | BeatenBests.WheelieTime | BeatenBests.Payout | BeatenBests.Combo;
            int n = RunBests.Labels(all, into);
            Assert.AreEqual(5, n, "a longer and a longer-lasting wheelie share a badge");
            Assert.AreEqual("NEW BEST DISTANCE", into[0]);
            Assert.AreEqual("NEW TOP SPEED", into[1]);
            Assert.AreEqual("NEW LONGEST WHEELIE", into[2]);
            Assert.AreEqual("NEW BEST COMBO", into[3]);
            Assert.AreEqual("NEW BEST PAYOUT", into[4]);
            var again = new string[RunBests.MaxLabels];
            RunBests.Labels(all, again);
            Assert.AreSame(into[2], again[2], "no allocation");
            Assert.AreEqual(1, RunBests.Labels(BeatenBests.WheelieTime, into));
            Assert.AreEqual("NEW LONGEST WHEELIE TIME", into[0]);
            Assert.AreEqual(2, RunBests.Labels(all, new string[2]), "a short buffer is not overrun");
            Assert.AreEqual(0, RunBests.Labels(all, null));
        }

        [Test]
        public void Economy_FillsTheBestComboTheSummaryShows()
        {
            var stats = new RunStats();
            stats.Combo.Register(1f); stats.Combo.Register(2f); stats.Combo.Register(3f);   // a chain of three
            stats.Combo.Register(20f);                                                     // broken, a new chain of one
            var summary = new Economy(new EconomySettings()).BuildSummary(stats);
            Assert.AreEqual(3, summary.bestCombo);
            summary.nearMisses = 4;
            Assert.AreEqual("4  (best combo 3)", HudFormat.FormatCountWithCombo(summary.nearMisses, summary.bestCombo));
        }
    }
}
