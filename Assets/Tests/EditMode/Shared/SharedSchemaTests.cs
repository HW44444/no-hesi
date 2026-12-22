using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Shared
{
    /// <summary>
    /// The shared run / save schema: fields other areas rely on being there, and that the personal bests of design
    /// §2.5 / §12.6 (best combo, best single-run payout) travel from the run into the save and through a save file.
    /// </summary>
    public class SharedSchemaTests
    {
        [Test]
        public void RunSummary_CarriesTheBestCombo_OfTheRunsNearMissesAndLaneSplits()
        {
            var economy = Economy.Default;
            var stats = new RunStats();
            stats.Reset();
            // Three tricks inside the combo window, a pause, then two more: the best chain is 3.
            economy.RecordNearMiss(stats, new NearMissInfo { GapM = 0.4f, ClosingSpeedMs = 30f, PlayerSpeedMs = 60f }, 10.0f);
            economy.RecordLaneSplit(stats, new LaneSplitInfo { GapM = 1.0f, PlayerSpeedMs = 60f, LengthM = 12f }, 10.8f);
            economy.RecordNearMiss(stats, new NearMissInfo { GapM = 0.4f, ClosingSpeedMs = 30f, PlayerSpeedMs = 60f }, 11.5f);
            economy.RecordNearMiss(stats, new NearMissInfo { GapM = 0.4f, ClosingSpeedMs = 30f, PlayerSpeedMs = 60f }, 60f);
            economy.RecordNearMiss(stats, new NearMissInfo { GapM = 0.4f, ClosingSpeedMs = 30f, PlayerSpeedMs = 60f }, 61f);
            var summary = economy.BuildSummary(stats);
            Assert.AreEqual(3, summary.bestCombo);
            Assert.AreEqual(4, summary.nearMisses);

            stats.Reset();
            Assert.AreEqual(0, economy.BuildSummary(stats).bestCombo, "a new run starts without a chain");
        }

        [Test]
        public void RunSummary_CarriesTheSpeedAndTheObjectOfTheCrash_AndANewRunForgetsThem()
        {
            var economy = Economy.Default;
            var stats = new RunStats();
            stats.Reset();
            stats.EndReason = RunEndReason.Crashed;
            stats.CrashSpeedMs = 65f; stats.CrashObjectTag = "Traffic";
            var summary = economy.BuildSummary(stats);
            Assert.AreEqual(65f, summary.crashSpeedMs);
            Assert.AreEqual("Traffic", summary.crashObjectTag);
            stats.Reset();
            economy.BuildSummary(stats, summary);   // the director reuses one summary object
            Assert.AreEqual(0f, summary.crashSpeedMs);
            Assert.AreEqual("", summary.crashObjectTag);
        }

        [Test]
        public void PlayerStats_KeepTheBestPayoutAndTheBestCombo_AcrossRuns()
        {
            var economy = Economy.Default;
            var save = Economy.NewGame();
            economy.ApplyRunToSave(save, new RunSummary { endReason = RunEndReason.Crashed, moneyTotal = 900, bestCombo = 4, distanceM = 1000f });
            Assert.AreEqual(900, save.stats.bestMoney);
            Assert.AreEqual(4, save.stats.bestNearMissCombo);
            economy.ApplyRunToSave(save, new RunSummary { endReason = RunEndReason.Caught, moneyTotal = 300, bestCombo = 9, distanceM = 500f });
            Assert.AreEqual(900, save.stats.bestMoney, "a smaller payout does not lower the best");
            Assert.AreEqual(9, save.stats.bestNearMissCombo);
            economy.ApplyRunToSave(save, new RunSummary { endReason = RunEndReason.Crashed, moneyTotal = 2500, bestCombo = 2, distanceM = 500f });
            Assert.AreEqual(2500, save.stats.bestMoney);
            Assert.AreEqual(9, save.stats.bestNearMissCombo, "a shorter chain does not lower the best");
            Assert.AreEqual(900 + 300 + 2500, save.stats.totalEarned);
        }

        [Test]
        public void PlayerStats_BestPayoutAndCombo_SurviveASaveFile_AndReadTheDesignDocumentShape()
        {
            var save = Economy.NewGame();
            save.stats.bestMoney = 9120;
            save.stats.bestNearMissCombo = 9;
            var back = SaveSerializer.Deserialize(SaveSerializer.Serialize(save));
            Assert.IsNotNull(back);
            Assert.AreEqual(9120, back.stats.bestMoney);
            Assert.AreEqual(9, back.stats.bestNearMissCombo);

            // Design §12.6 sample.
            var design = SaveSerializer.Deserialize(@"{ ""version"": 1, ""money"": 5, ""stats"": { ""bestMoney"": 9120, ""bestNearMissCombo"": 9 } }");
            Assert.IsNotNull(design);
            Assert.AreEqual(9120, design.stats.bestMoney);
            Assert.AreEqual(9, design.stats.bestNearMissCombo);

            // A save written before the fields existed reads as "no best yet".
            var old = SaveSerializer.Deserialize(@"{ ""version"": 2, ""money"": 5, ""stats"": { ""runs"": 3 } }");
            Assert.IsNotNull(old);
            Assert.AreEqual(0, old.stats.bestMoney);
            Assert.AreEqual(0, old.stats.bestNearMissCombo);
            Assert.AreEqual(3, old.stats.runs);
        }

        [Test]
        public void SaveData_Helpers_GrowOnDemand()
        {
            var d = new SaveData();
            Assert.AreEqual(SaveData.CurrentVersion, d.version);
            Assert.AreEqual("", d.GetEquipped(GearSlot.Boots), "nothing equipped yet: empty, not an exception");
            d.SetEquipped(GearSlot.Boots, "boots.black");
            Assert.AreEqual("boots.black", d.GetEquipped(GearSlot.Boots));
            Assert.AreEqual("", d.GetEquipped(GearSlot.Helmet));
            d.SetEquipped(GearSlot.Helmet, null);
            Assert.AreEqual("", d.GetEquipped(GearSlot.Helmet));

            var up = d.GetUpgrades("kestrel650");
            up.SetLevel(UpgradeCategory.Tires, 2);
            Assert.AreSame(up, d.GetUpgrades("kestrel650"), "one row per bike");
            Assert.AreEqual(2, d.GetUpgrades("kestrel650").GetLevel(UpgradeCategory.Tires));
            Assert.AreEqual(0, up.GetLevel(UpgradeCategory.Engine));
            foreach (UpgradeCategory c in System.Enum.GetValues(typeof(UpgradeCategory)))
            {
                up.SetLevel(c, 3);
                Assert.AreEqual(3, up.GetLevel(c), c.ToString());
            }
        }

        [Test]
        public void LastRun_CauseSpelling_AndBindingOverrides()
        {
            Assert.AreEqual("crash", LastRunData.CauseOf(RunEndReason.Crashed));
            Assert.AreEqual("caught", LastRunData.CauseOf(RunEndReason.Caught));
            Assert.AreEqual("quit", LastRunData.CauseOf(RunEndReason.Quit));
            Assert.AreEqual("", LastRunData.CauseOf(RunEndReason.None));
            Assert.IsFalse(new LastRunData().HasRun);
            Assert.IsTrue(new LastRunData { cause = "crash" }.HasRun);

            var s = new GameSettingsData();
            Assert.IsNull(GameSettingsData.GetBinding(s.bindings, "Throttle"), "no override: the default applies");
            GameSettingsData.SetBinding(s.bindings, "Throttle", "UpArrow");
            GameSettingsData.SetBinding(s.bindings, "Throttle", "W");
            Assert.AreEqual(1, s.bindings.Count, "one row per action");
            Assert.AreEqual("W", GameSettingsData.GetBinding(s.bindings, "Throttle"));
            GameSettingsData.SetBinding(s.bindings, "Throttle", "");
            Assert.AreEqual(0, s.bindings.Count, "an empty value removes the override");
            GameSettingsData.SetBinding(null, "Throttle", "W");
            GameSettingsData.SetBinding(s.bindings, "", "W");
            Assert.AreEqual(0, s.bindings.Count);
            Assert.AreEqual(GraphicsTier.High, new GameSettingsData { graphicsTier = GraphicsTier.High }.EffectiveRainTier);
            Assert.AreEqual(GraphicsTier.Low, new GameSettingsData { graphicsTier = GraphicsTier.High, rainQuality = RainQuality.Low }.EffectiveRainTier);
        }
    }
}
