using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Progression
{
    /// <summary>The save's lastRun record (design §12.6) is filled when a run is credited.</summary>
    public class LastRunTests
    {
        [TestCase(RunEndReason.Crashed, "crash")]
        [TestCase(RunEndReason.Caught, "caught")]
        [TestCase(RunEndReason.Quit, "quit")]
        [TestCase(RunEndReason.None, "")]
        public void CauseSpelling(RunEndReason reason, string expected) => Assert.AreEqual(expected, LastRunData.CauseOf(reason));

        [Test]
        public void ApplyRunToSave_RecordsSeedDistanceMoneyAndCause()
        {
            var economy = new Economy(new EconomySettings());
            var stats = new RunStats { DistanceM = 12400f, DurationS = 310f, RunSeed = 918273645, EndReason = RunEndReason.Crashed, WheelieMoney = 981, NearMissMoney = 610, LaneSplitMoney = 340 };
            var summary = economy.BuildSummary(stats);
            Assert.AreEqual(918273645, summary.seed, "the summary carries the run seed");

            var save = Economy.NewGame();
            Assert.IsFalse(save.lastRun.HasRun, "a new game has no last run");
            economy.ApplyRunToSave(save, summary);
            Assert.IsTrue(save.lastRun.HasRun);
            Assert.AreEqual(918273645, save.lastRun.seed);
            Assert.AreEqual(12400f, save.lastRun.distanceM, 1e-3f);
            Assert.AreEqual(summary.moneyTotal, save.lastRun.money);
            Assert.AreEqual("crash", save.lastRun.cause);
            Assert.AreEqual(summary.moneyTotal, save.money);

            // A quit run is credited too and replaces the record.
            var quit = economy.BuildSummary(new RunStats { DistanceM = 800f, DurationS = 30f, RunSeed = 7, EndReason = RunEndReason.Quit });
            long before = save.money;
            economy.ApplyRunToSave(save, quit);
            Assert.AreEqual("quit", save.lastRun.cause);
            Assert.AreEqual(7, save.lastRun.seed);
            Assert.AreEqual(before + quit.moneyTotal, save.money);
            Assert.AreEqual(2, save.stats.runs);
            Assert.AreEqual(1, save.stats.totalCrashes, "only the crashed run counts as a crash");

            // The record survives the file.
            var back = SaveSerializer.Deserialize(SaveSerializer.Serialize(save));
            Assert.AreEqual("quit", back.lastRun.cause);
            Assert.AreEqual(800f, back.lastRun.distanceM, 1e-3f);
        }

        [Test]
        public void EnsureValid_RestoresMissingContainers()
        {
            var d = new SaveData { lastRun = null };
            d.settings.bindings = null; d.settings.gamepadBindings = null;
            Economy.EnsureValid(d);
            Assert.IsNotNull(d.lastRun);
            Assert.IsNotNull(d.settings.bindings);
            Assert.IsNotNull(d.settings.gamepadBindings);
        }
    }
}
