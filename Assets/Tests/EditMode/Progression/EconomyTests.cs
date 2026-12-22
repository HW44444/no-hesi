using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Progression
{
    public class EconomyTests
    {
        static Economy E => Economy.Default;

        // ------------------------------------------------------------------ distance

        [TestCase(0f, 1f)]
        [TestCase(120f, 1f)]
        [TestCase(144f, 1.1f)]
        [TestCase(180f, 1.25f)]
        [TestCase(240f, 1.5f)]
        [TestCase(300f, 1.5f)]
        public void SpeedBonus_MatchesDesignCurve(float avgKmh, float expected)
        {
            Assert.AreEqual(expected, E.SpeedBonus(Units.KmhToMs(avgKmh)), 1e-4f);
        }

        [Test]
        public void SpeedBonus_IsMonotonicAndBounded()
        {
            float prev = -1f;
            for (float kmh = 0f; kmh <= 400f; kmh += 1f)
            {
                float b = E.SpeedBonus(Units.KmhToMs(kmh));
                Assert.GreaterOrEqual(b, prev); Assert.GreaterOrEqual(b, 1f); Assert.LessOrEqual(b, 1.5f);
                prev = b;
            }
        }

        [Test]
        public void DistanceMoney_WorkedExample_12_4Km_At144()
        {
            Assert.AreEqual(1364, E.DistanceMoney(12400f, Units.KmhToMs(144f)));
            Assert.AreEqual(800, E.DistanceMoney(8000f, Units.KmhToMs(100f)), "cautious 8 km run ≈ $1,000 with milestones");
            Assert.AreEqual(0, E.DistanceMoney(0f, 10f));
            Assert.AreEqual(0, E.DistanceMoney(-5f, 10f));
        }

        [TestCase(0f, 0L)]
        [TestCase(4999f, 0L)]
        [TestCase(5000f, 200L)]
        [TestCase(9999f, 200L)]
        [TestCase(10000f, 700L)]
        [TestCase(12400f, 700L)]
        [TestCase(20000f, 1700L)]
        [TestCase(40000f, 4200L)]
        [TestCase(100000f, 4200L)]
        public void MilestoneMoney_IsCumulative(float distanceM, long expected)
        {
            Assert.AreEqual(expected, E.MilestoneMoney(distanceM));
        }

        [Test]
        public void NextMilestone_ReportsTheUpcomingThreshold()
        {
            Assert.IsTrue(E.NextMilestone(0f, out float km, out long reward)); Assert.AreEqual(5f, km); Assert.AreEqual(200, reward);
            Assert.IsTrue(E.NextMilestone(12400f, out km, out reward)); Assert.AreEqual(20f, km); Assert.AreEqual(1000, reward);
            Assert.IsFalse(E.NextMilestone(40000f, out km, out reward)); Assert.AreEqual(0, reward);
        }

        // ------------------------------------------------------------------ wheelies

        [Test]
        public void Wheelie_WorkedExample_676Dollars()
        {
            var w = new WheelieResult { DistanceM = 180f, DurationS = 6.2f, AverageAngleDeg = 32f, BalancePointDeg = 48.7f, AverageSpeedMs = Units.KmhToMs(105f), MaxAngleDeg = 40f, LandingQuality = 0.8f };
            Assert.AreEqual(1.50f, E.WheelieAngleFactor(32f, 48.7f), 0.01f);
            Assert.AreEqual(1.16f, E.WheelieSpeedFactor(Units.KmhToMs(105f)), 0.01f);
            Assert.AreEqual(50, E.WheelieDurationBonus(6.2f));
            Assert.AreEqual(676, E.Reward(w), 5, "design example (rounded factors give 676, exact 679)");
        }

        [Test]
        public void Wheelie_FactorsClampAtTheirEnds()
        {
            Assert.AreEqual(1f, E.WheelieAngleFactor(10f, 48f));
            Assert.AreEqual(1f, E.WheelieAngleFactor(15f, 48f));
            Assert.AreEqual(2f, E.WheelieAngleFactor(48f, 48f));
            Assert.AreEqual(2f, E.WheelieAngleFactor(70f, 48f));
            Assert.AreEqual(1f, E.WheelieSpeedFactor(0f));
            Assert.AreEqual(1f, E.WheelieSpeedFactor(Units.KmhToMs(60f)));
            Assert.AreEqual(1.5f, E.WheelieSpeedFactor(Units.KmhToMs(200f)), 1e-5f);
            Assert.AreEqual(1.5f, E.WheelieSpeedFactor(Units.KmhToMs(300f)), 1e-5f);
        }

        [TestCase(0f, 0L)]
        [TestCase(4.99f, 0L)]
        [TestCase(5f, 50L)]
        [TestCase(14.1f, 100L)]
        [TestCase(40f, 400L)]
        [TestCase(90f, 400L)]
        public void Wheelie_DurationBonus_50PerFiveSecondsCappedAt400(float duration, long expected)
        {
            Assert.AreEqual(expected, E.WheelieDurationBonus(duration));
        }

        [Test]
        public void Wheelie_LoopOutForfeits_SlamHalves()
        {
            var w = new WheelieResult { DistanceM = 100f, DurationS = 3f, AverageAngleDeg = 30f, BalancePointDeg = 45f, AverageSpeedMs = 20f, LandingQuality = 0.9f };
            long clean = E.Reward(w);
            Assert.Greater(clean, 0);
            var looped = w; looped.LoopedOut = true;
            Assert.AreEqual(0, E.Reward(looped));
            var slam = w; slam.LandingQuality = 0.1f;
            Assert.AreEqual(clean / 2, E.Reward(slam), 1);
        }

        [Test]
        public void Wheelie_MissingAveragesFallBackGracefully()
        {
            var sparse = new WheelieResult { DistanceM = 100f, DurationS = 2f, MaxAngleDeg = 40f, LandingQuality = 1f };
            long r = E.Reward(sparse);
            // avg = 30° (0.75 · max), balance 47°, speed factor 1 → 100·2·(1 + 15/32) = 293.75
            Assert.AreEqual(294, r);
            var zero = new WheelieResult();
            Assert.AreEqual(0, E.Reward(zero));
        }

        [Test]
        public void Wheelie_RewardIsMonotonicInDistanceAngleAndSpeed()
        {
            long prev = -1;
            for (float d = 0f; d <= 500f; d += 10f)
            {
                long r = E.Reward(new WheelieResult { DistanceM = d, AverageAngleDeg = 30f, BalancePointDeg = 47f, AverageSpeedMs = 25f, LandingQuality = 1f });
                Assert.GreaterOrEqual(r, prev); prev = r;
            }
            prev = -1;
            for (float a = 0f; a <= 60f; a += 1f)
            {
                long r = E.Reward(new WheelieResult { DistanceM = 100f, AverageAngleDeg = a, BalancePointDeg = 47f, AverageSpeedMs = 25f, LandingQuality = 1f });
                Assert.GreaterOrEqual(r, prev); prev = r;
            }
            prev = -1;
            for (float v = 0f; v <= 90f; v += 1f)
            {
                long r = E.Reward(new WheelieResult { DistanceM = 100f, AverageAngleDeg = 30f, BalancePointDeg = 47f, AverageSpeedMs = v, LandingQuality = 1f });
                Assert.GreaterOrEqual(r, prev); prev = r;
            }
        }

        // ------------------------------------------------------------------ near misses

        [TestCase(0.6f, 1f)]
        [TestCase(0.9f, 1f)]
        [TestCase(0.375f, 1.5f)]
        [TestCase(0.15f, 2f)]
        [TestCase(0.05f, 2f)]
        public void NearMiss_ProximityFactor(float gap, float expected)
        {
            Assert.AreEqual(expected, E.NearMissProximityFactor(gap), 1e-4f);
        }

        [Test]
        public void NearMiss_DesignFormula()
        {
            Assert.AreEqual(25, E.Reward(new NearMissInfo { GapM = 0.6f, ClosingSpeedMs = Units.KmhToMs(40f) }));
            Assert.AreEqual(25, E.Reward(new NearMissInfo { GapM = 0.6f, ClosingSpeedMs = Units.KmhToMs(20f) }), "below 40 km/h the speed term is clamped at 1");
            Assert.AreEqual(38, E.Reward(new NearMissInfo { GapM = 0.6f, ClosingSpeedMs = Units.KmhToMs(90f) }), "25 · 1.5 = 37.5 rounds up");
            Assert.AreEqual(100, E.Reward(new NearMissInfo { GapM = 0.15f, ClosingSpeedMs = Units.KmhToMs(140f) }), "25 · 2 · 2");
            Assert.AreEqual(100, E.Reward(new NearMissInfo { GapM = 0.15f, ClosingSpeedMs = -Units.KmhToMs(140f) }), "sign of closing speed is irrelevant");
            Assert.AreEqual(50, E.Reward(new NearMissInfo { GapM = 0.6f, ClosingSpeedMs = Units.KmhToMs(40f) }, 2f), "combo ×2");
            Assert.AreEqual(65, E.Reward(new NearMissInfo { GapM = 0.6f, ClosingSpeedMs = Units.KmhToMs(40f) }, 1f, true), "+$40 no-hands bonus");
            Assert.AreEqual(25, E.Reward(new NearMissInfo { GapM = 0.6f, ClosingSpeedMs = Units.KmhToMs(40f) }, 0.5f), "combo never reduces");
        }

        [Test]
        public void NearMiss_AveragesAbout38WithTypicalEncounters()
        {
            // The design's worked example quotes 14 near misses averaging $38: a typical encounter at ~0.5 m and ~60 km/h relative.
            long r = E.Reward(new NearMissInfo { GapM = 0.5f, ClosingSpeedMs = Units.KmhToMs(60f) });
            Assert.AreEqual(38, r, 3);
        }

        // ------------------------------------------------------------------ lane splits

        [Test]
        public void LaneSplit_DesignFormula_TighterPaysMore()
        {
            float bw = E.Settings.LaneSplitBikeWidthM;
            Assert.AreEqual(25, E.Reward(new LaneSplitInfo { GapM = bw }), "zero clearance → $25");
            Assert.AreEqual(25, E.Reward(new LaneSplitInfo { GapM = 0f }), "overlapping bodies still clamp at $25");
            Assert.AreEqual(10, E.Reward(new LaneSplitInfo { GapM = bw + 1.4f }), "1.4 m clearance → $10");
            Assert.AreEqual(10, E.Reward(new LaneSplitInfo { GapM = bw + 5f }), "wider than the window still pays the floor");
            Assert.AreEqual(18, E.Reward(new LaneSplitInfo { GapM = bw + 0.7f }), "17.5 rounds up");
            Assert.AreEqual(20, E.Reward(new LaneSplitInfo { GapM = bw + 1.4f }, 2f), "combo ×2");
            Assert.AreEqual(0.7f, E.LaneSplitClearance(bw + 0.7f), 1e-5f);
            long prev = long.MaxValue;
            for (float gap = 0f; gap <= 3f; gap += 0.05f)
            {
                long r = E.Reward(new LaneSplitInfo { GapM = gap });
                Assert.LessOrEqual(r, prev); prev = r;
            }
        }

        // ------------------------------------------------------------------ combo

        [Test]
        public void Combo_BuildsByTenPercentWithinTwoSeconds_CapsAtTwo_AndResets()
        {
            var c = new ComboTracker();
            Assert.AreEqual(1f, c.Register(10f), 1e-5f);
            Assert.AreEqual(1.1f, c.Register(11f), 1e-5f);
            Assert.AreEqual(1.2f, c.Register(12.5f), 1e-5f);
            Assert.AreEqual(3, c.Streak);
            for (int i = 0; i < 20; i++) c.Register(13f + i * 0.5f);
            Assert.AreEqual(2f, c.Multiplier, 1e-5f, "capped");
            Assert.AreEqual(23, c.BestStreak);
            Assert.AreEqual(1f, c.Register(100f), 1e-5f, "a gap over 2 s starts over");
            Assert.AreEqual(1, c.Streak);
            Assert.AreEqual(23, c.BestStreak, "best streak survives the reset");
            Assert.AreEqual(1.5f, c.Remaining(100.5f), 1e-5f);
            Assert.AreEqual(0f, c.Remaining(105f));
            c.Reset();
            Assert.AreEqual(0, c.Streak); Assert.AreEqual(0, c.BestStreak); Assert.AreEqual(1f, c.Multiplier);
        }

        [Test]
        public void Combo_IsSharedBetweenNearMissesAndLaneSplits()
        {
            var stats = new RunStats();
            long a = E.RecordNearMiss(stats, new NearMissInfo { GapM = 0.6f, ClosingSpeedMs = Units.KmhToMs(40f) }, 0f);
            long b = E.RecordLaneSplit(stats, new LaneSplitInfo { GapM = E.Settings.LaneSplitBikeWidthM + 1.4f }, 1f);
            long c = E.RecordNearMiss(stats, new NearMissInfo { GapM = 0.6f, ClosingSpeedMs = Units.KmhToMs(40f) }, 2f);
            Assert.AreEqual(25, a);
            Assert.AreEqual(11, b, "second trick: $10 × 1.1");
            Assert.AreEqual(30, c, "third trick: $25 × 1.2");
            Assert.AreEqual(2, stats.NearMisses); Assert.AreEqual(1, stats.LaneSplits);
            Assert.AreEqual(55, stats.NearMissMoney); Assert.AreEqual(11, stats.LaneSplitMoney);
            Assert.AreEqual(3, stats.Combo.BestStreak);
        }

        // ------------------------------------------------------------------ run summary

        static RunStats DesignExampleRun()
        {
            var stats = new RunStats { BikeId = "raiton1000r", EndReason = RunEndReason.Crashed, CrashCause = CrashCause.Collision };
            // 12.4 km in 5 m 10 s at a constant 40 m/s (= 144 km/h); 0.1 s steps keep the float sums within a metre.
            for (int i = 0; i < 3100; i++) stats.Advance(0.1f, 40f, 20f);
            // Three wheelies worth $676 + $210 + $95 (we inject the money through the recorded results' effect).
            stats.WheelieMoney = 676 + 210 + 95; stats.WheelieCount = 3; stats.LongestWheelieM = 180f; stats.LongestWheelieS = 6.2f; stats.TotalWheelieM = 260f;
            stats.NearMissMoney = 610; stats.NearMisses = 14;
            stats.LaneSplitMoney = 340; stats.LaneSplits = 22;
            return stats;
        }

        [Test]
        public void BuildSummary_WorkedExample_Is3995()
        {
            var stats = DesignExampleRun();
            Assert.AreEqual(12400f, stats.DistanceM, 1f);
            Assert.AreEqual(310f, stats.DurationS, 0.05f);
            Assert.AreEqual(144f, Units.MsToKmh(stats.AverageSpeedMs), 0.1f);
            var s = E.BuildSummary(stats);
            Assert.AreEqual(1364, s.moneyDistance, 1);
            Assert.AreEqual(981, s.moneyWheelies);
            Assert.AreEqual(610, s.moneyNearMisses);
            Assert.AreEqual(340, s.moneyLaneSplits);
            Assert.AreEqual(700, s.moneyLongRunBonus);
            Assert.AreEqual(3995, s.moneyTotal, 1);
            Assert.AreEqual(s.moneyTotal, E.LiveMoney(stats));
            Assert.AreEqual(RunEndReason.Crashed, s.endReason);
            Assert.AreEqual("raiton1000r", s.bikeId);
            Assert.AreEqual(40f, s.topSpeedMs, 1e-3f);
            Assert.AreEqual(20f, s.maxLeanDeg, 1e-3f);
            Assert.AreEqual(14, s.nearMisses); Assert.AreEqual(22, s.laneSplits); Assert.AreEqual(3, s.wheelieCount);
            Assert.AreEqual(180f, s.longestWheelieM); Assert.AreEqual(6.2f, s.longestWheelieS);
        }

        [Test]
        public void BuildSummary_FillsAnExistingTarget_AndResetClears()
        {
            var stats = DesignExampleRun();
            var target = new RunSummary { IsNewBestDistance = true };
            var same = E.BuildSummary(stats, target);
            Assert.AreSame(target, same);
            Assert.IsFalse(target.IsNewBestDistance, "best flags are decided by ApplyRunToSave");
            stats.Reset();
            Assert.AreEqual(0f, stats.DistanceM); Assert.AreEqual(0, stats.WheelieMoney); Assert.AreEqual(0, stats.Combo.Streak);
            Assert.AreEqual(0, E.BuildSummary(stats).moneyTotal);
        }

        [Test]
        public void RecordWheelie_UpdatesBests_AndLiveMoneyTracksEverything()
        {
            var stats = new RunStats();
            for (int i = 0; i < 100; i++) stats.Advance(0.1f, 30f, 0f);   // 300 m in 10 s
            long r1 = E.RecordWheelie(stats, new WheelieResult { DistanceM = 50f, DurationS = 2f, AverageAngleDeg = 25f, BalancePointDeg = 47f, AverageSpeedMs = 25f, MaxAngleDeg = 35f, LandingQuality = 1f });
            long r2 = E.RecordWheelie(stats, new WheelieResult { DistanceM = 80f, DurationS = 6f, AverageAngleDeg = 25f, BalancePointDeg = 47f, AverageSpeedMs = 25f, MaxAngleDeg = 30f, LandingQuality = 1f, LoopedOut = true });
            Assert.Greater(r1, 0); Assert.AreEqual(0, r2);
            Assert.AreEqual(2, stats.WheelieCount); Assert.AreEqual(1, stats.LoopOuts);
            Assert.AreEqual(80f, stats.LongestWheelieM); Assert.AreEqual(6f, stats.LongestWheelieS); Assert.AreEqual(35f, stats.MaxWheelieAngleDeg); Assert.AreEqual(130f, stats.TotalWheelieM);
            Assert.AreEqual(r1, stats.WheelieMoney);
            Assert.AreEqual(E.DistanceMoney(stats.DistanceM, stats.AverageSpeedMs) + r1, E.LiveMoney(stats));
        }

        [Test]
        public void ApplyRunToSave_CreditsMoneyAndStats_AndFlagsBests()
        {
            var save = Economy.NewGame();
            var summary = E.BuildSummary(DesignExampleRun());
            E.ApplyRunToSave(save, summary);
            Assert.AreEqual(summary.moneyTotal, save.money);
            Assert.IsTrue(summary.IsNewBestDistance);
            Assert.AreEqual(1, save.stats.runs);
            Assert.AreEqual(12400f, save.stats.bestDistanceM, 1f);
            Assert.AreEqual(12400f, save.stats.totalDistanceM, 1f);
            Assert.AreEqual(180f, save.stats.bestWheelieM);
            Assert.AreEqual(40f, save.stats.topSpeedMs, 1e-3f);
            Assert.AreEqual(14, save.stats.totalNearMisses); Assert.AreEqual(22, save.stats.totalLaneSplits);
            Assert.AreEqual(1, save.stats.totalCrashes);
            Assert.AreEqual(summary.moneyTotal, save.stats.totalEarned);

            var shorter = new RunSummary { distanceM = 5000f, moneyTotal = 100, endReason = RunEndReason.Caught, topSpeedMs = 10f };
            E.ApplyRunToSave(save, shorter);
            Assert.IsFalse(shorter.IsNewBestDistance);
            Assert.AreEqual(summary.moneyTotal + 100, save.money);
            Assert.AreEqual(2, save.stats.runs); Assert.AreEqual(1, save.stats.totalCrashes);
            Assert.AreEqual(12400f, save.stats.bestDistanceM, 1f); Assert.AreEqual(40f, save.stats.topSpeedMs, 1e-3f);
            Assert.AreEqual(17400f, save.stats.totalDistanceM, 1f);
        }

        // ------------------------------------------------------------------ new game & validation

        [Test]
        public void NewGame_SeedsStarterBikeAndDefaultOutfit()
        {
            var d = Economy.NewGame();
            Assert.AreEqual(0, d.money);
            Assert.AreEqual(SaveData.CurrentVersion, d.version);
            Assert.AreEqual(BikeCatalog.StarterBikeId, d.selectedBikeId);
            CollectionAssert.AreEqual(new[] { BikeCatalog.StarterBikeId }, d.ownedBikeIds);
            Assert.AreEqual(GearCatalog.WearableSlotCount, d.equippedGearIds.Count);
            Assert.AreEqual("helmet.black", d.GetEquipped(GearSlot.Helmet));
            Assert.AreEqual("jacket.black", d.GetEquipped(GearSlot.Jacket));
            Assert.AreEqual("pants.jeans", d.GetEquipped(GearSlot.Pants));
            Assert.AreEqual("gloves.black", d.GetEquipped(GearSlot.Gloves));
            Assert.AreEqual("boots.black", d.GetEquipped(GearSlot.Boots));
            Assert.AreEqual(5, d.ownedGearIds.Count);
            Assert.IsNotNull(Economy.ResolveSelectedSpec(d));
            Assert.AreEqual(BikeCatalog.StarterBikeId, Economy.ResolveSelectedSpec(d).id);
        }

        [Test]
        public void EnsureValid_RepairsBrokenReferences()
        {
            var d = new SaveData { money = -50, selectedBikeId = "ghost", ownedBikeIds = null, upgrades = null, ownedGearIds = null, equippedGearIds = null, settings = null, stats = null };
            Economy.EnsureValid(d);
            Assert.AreEqual(0, d.money);
            Assert.AreEqual(BikeCatalog.StarterBikeId, d.selectedBikeId);
            Assert.IsNotNull(d.settings); Assert.IsNotNull(d.stats);
            var e = new SaveData();
            e.ownedBikeIds.Add("corsav4s"); e.ownedBikeIds.Add("not-a-bike"); e.selectedBikeId = "hyperion1400r";
            e.upgrades.Add(new BikeUpgradeState { bikeId = "corsav4s", engine = 9, tires = -1 });
            e.upgrades.Add(new BikeUpgradeState { bikeId = "zzz", engine = 1 });
            e.ownedGearIds.Add("helmet.neon"); e.ownedGearIds.Add("junk");
            e.SetEquipped(GearSlot.Helmet, "jacket.pink");          // wrong slot
            e.SetEquipped(GearSlot.Jacket, "jacket.pink");          // not owned
            e.equippedGearIds.Add("extra"); e.equippedGearIds.Add("extra2");
            Economy.EnsureValid(e);
            Assert.AreEqual(BikeCatalog.StarterBikeId, e.selectedBikeId, "unowned selection falls back to the starter");
            CollectionAssert.AreEquivalent(new[] { BikeCatalog.StarterBikeId, "corsav4s" }, e.ownedBikeIds);
            Assert.AreEqual(1, e.upgrades.Count);
            Assert.AreEqual(3, e.upgrades[0].engine); Assert.AreEqual(0, e.upgrades[0].tires);
            Assert.IsFalse(e.ownedGearIds.Contains("junk")); Assert.IsTrue(e.ownedGearIds.Contains("helmet.neon"));
            Assert.AreEqual("helmet.black", e.GetEquipped(GearSlot.Helmet));
            Assert.AreEqual("jacket.black", e.GetEquipped(GearSlot.Jacket));
            Assert.AreEqual(GearCatalog.WearableSlotCount, e.equippedGearIds.Count);
            Economy.EnsureValid(null);
        }

        // ------------------------------------------------------------------ shop

        [Test]
        public void BuyBike_PathsAndFunds()
        {
            var d = Economy.NewGame();
            Assert.AreEqual(PurchaseResult.InvalidId, E.BuyBike(d, "nope"));
            Assert.AreEqual(PurchaseResult.InvalidId, E.BuyBike(null, "kestrel650"));
            Assert.AreEqual(PurchaseResult.AlreadyOwned, E.BuyBike(d, BikeCatalog.StarterBikeId));
            Assert.AreEqual(PurchaseResult.InsufficientFunds, E.BuyBike(d, "kestrel650"));
            d.money = 9499;
            Assert.AreEqual(PurchaseResult.InsufficientFunds, E.BuyBike(d, "kestrel650"));
            Assert.AreEqual(9499, d.money, "a rejected purchase changes nothing");
            d.money = 9500;
            Assert.AreEqual(PurchaseResult.Success, E.BuyBike(d, "kestrel650"));
            Assert.AreEqual(0, d.money);
            Assert.IsTrue(d.OwnsBike("kestrel650"));
            Assert.AreEqual("kestrel650", d.selectedBikeId, "buying selects");
            Assert.AreEqual(PurchaseResult.AlreadyOwned, E.BuyBike(d, "kestrel650"));
            Assert.IsTrue(E.CanAfford(d, 0)); Assert.IsFalse(E.CanAfford(d, 1)); Assert.IsFalse(E.CanAfford(d, -1)); Assert.IsFalse(E.CanAfford(null, 0));
        }

        [Test]
        public void SelectBike_RequiresOwnership()
        {
            var d = Economy.NewGame();
            Assert.AreEqual(PurchaseResult.InvalidId, E.SelectBike(d, "x"));
            Assert.AreEqual(PurchaseResult.NotOwned, E.SelectBike(d, "corsav4s"));
            Assert.AreEqual(BikeCatalog.StarterBikeId, d.selectedBikeId);
            d.money = 85000;
            Assert.AreEqual(PurchaseResult.Success, E.BuyBike(d, "corsav4s"));
            Assert.AreEqual(PurchaseResult.Success, E.SelectBike(d, BikeCatalog.StarterBikeId));
            Assert.AreEqual(BikeCatalog.StarterBikeId, d.selectedBikeId);
            Assert.AreEqual(PurchaseResult.Success, E.SelectBike(d, "corsav4s"));
            Assert.AreEqual("corsav4s", d.selectedBikeId);
        }

        [Test]
        public void BuyUpgrade_TiersPricesAndMaxLevel()
        {
            var d = Economy.NewGame();
            Assert.AreEqual(PurchaseResult.InvalidId, E.BuyUpgrade(d, "nope", UpgradeCategory.Engine));
            Assert.AreEqual(PurchaseResult.NotOwned, E.BuyUpgrade(d, "raiton1000r", UpgradeCategory.Engine));
            Assert.AreEqual(480, E.NextUpgradePrice(d, BikeCatalog.StarterBikeId, UpgradeCategory.Engine));
            Assert.AreEqual(PurchaseResult.InsufficientFunds, E.BuyUpgrade(d, BikeCatalog.StarterBikeId, UpgradeCategory.Engine));
            d.money = 480 + 900 + 1500;
            Assert.AreEqual(PurchaseResult.Success, E.BuyUpgrade(d, BikeCatalog.StarterBikeId, UpgradeCategory.Engine));
            Assert.AreEqual(1, d.GetUpgrades(BikeCatalog.StarterBikeId).engine);
            Assert.AreEqual(900, E.NextUpgradePrice(d, BikeCatalog.StarterBikeId, UpgradeCategory.Engine));
            Assert.AreEqual(PurchaseResult.Success, E.BuyUpgrade(d, BikeCatalog.StarterBikeId, UpgradeCategory.Engine));
            Assert.AreEqual(PurchaseResult.Success, E.BuyUpgrade(d, BikeCatalog.StarterBikeId, UpgradeCategory.Engine));
            Assert.AreEqual(0, d.money);
            Assert.AreEqual(3, d.GetUpgrades(BikeCatalog.StarterBikeId).engine);
            Assert.AreEqual(0, E.NextUpgradePrice(d, BikeCatalog.StarterBikeId, UpgradeCategory.Engine));
            Assert.AreEqual(PurchaseResult.MaxLevel, E.BuyUpgrade(d, BikeCatalog.StarterBikeId, UpgradeCategory.Engine));
            Assert.AreEqual(0, d.GetUpgrades(BikeCatalog.StarterBikeId).brakes, "other categories untouched");
            var spec = Economy.ResolveSelectedSpec(d);
            Assert.AreEqual(BikeCatalog.Get(BikeCatalog.StarterBikeId).peakTorqueNm * 1.18f, spec.peakTorqueNm, 1e-3f, "resolved spec carries the upgrade");
        }

        [Test]
        public void BuyGear_PiecesEquipImmediately_OutfitsUnlockPieces()
        {
            var d = Economy.NewGame();
            Assert.AreEqual(PurchaseResult.InvalidId, E.BuyGear(d, "helmet.nope"));
            Assert.AreEqual(PurchaseResult.AlreadyOwned, E.BuyGear(d, "helmet.black"));
            Assert.AreEqual(PurchaseResult.InsufficientFunds, E.BuyGear(d, "helmet.neon"));
            d.money = 800;
            Assert.AreEqual(PurchaseResult.Success, E.BuyGear(d, "helmet.neon"));
            Assert.AreEqual(0, d.money);
            Assert.AreEqual("helmet.neon", d.GetEquipped(GearSlot.Helmet));
            d.money = 8000;
            Assert.AreEqual(PurchaseResult.Success, E.BuyGear(d, "outfit.purerace"));
            Assert.AreEqual(0, d.money);
            Assert.IsTrue(d.OwnsGear("outfit.purerace"));
            foreach (var piece in GearCatalog.Get("outfit.purerace").pieceIds) Assert.IsTrue(d.OwnsGear(piece), piece);
            Assert.AreEqual("helmet.carbon", d.GetEquipped(GearSlot.Helmet));
            Assert.AreEqual("jacket.racehump", d.GetEquipped(GearSlot.Jacket));
            Assert.AreEqual("boots.race", d.GetEquipped(GearSlot.Boots));
            Assert.IsTrue(E.IsOutfitEquipped(d, "outfit.purerace"));
            Assert.IsFalse(E.IsOutfitEquipped(d, "outfit.stealth"));
            Assert.AreEqual(PurchaseResult.AlreadyOwned, E.BuyGear(d, "helmet.carbon"), "pieces came with the outfit");
        }

        [Test]
        public void EquipGear_OwnershipSlotsAndOutfits()
        {
            var d = Economy.NewGame();
            Assert.AreEqual(PurchaseResult.InvalidId, E.EquipGear(d, "zzz"));
            Assert.AreEqual(PurchaseResult.NotOwned, E.EquipGear(d, "helmet.neon"));
            d.ownedGearIds.Add("helmet.neon");
            Assert.AreEqual(PurchaseResult.Success, E.EquipGear(d, "helmet.neon"));
            Assert.AreEqual("helmet.neon", d.GetEquipped(GearSlot.Helmet));
            Assert.AreEqual(PurchaseResult.Success, E.EquipGear(d, "helmet.black"));
            Assert.AreEqual("helmet.black", d.GetEquipped(GearSlot.Helmet));
            Assert.AreEqual("jacket.black", d.GetEquipped(GearSlot.Jacket), "other slots unaffected");
            d.ownedGearIds.Add("outfit.vicenights");
            Assert.AreEqual(PurchaseResult.Success, E.EquipGear(d, "outfit.vicenights"));
            Assert.IsTrue(E.IsOutfitEquipped(d, "outfit.vicenights"));
            Assert.IsTrue(d.OwnsGear("jacket.pink"), "equipping an owned outfit also unlocks its pieces");
        }

        [Test]
        public void Protection_DragAndVisor_FollowEquippedGear()
        {
            var d = Economy.NewGame();
            float stock = Economy.GetProtection(d);
            Assert.Greater(stock, 0.3f); Assert.Less(stock, 0.8f);
            Assert.AreEqual(1f, Economy.GetDragMultiplier(d), 1e-5f);
            Assert.AreEqual(1f, Economy.GetVisorAperture(d));
            d.ownedGearIds.Add("outfit.purerace");
            E.EquipGear(d, "outfit.purerace");
            float race = Economy.GetProtection(d);
            Assert.Greater(race, stock);
            Assert.Greater(race, 0.85f);
            Assert.Less(Economy.GetDragMultiplier(d), 1f);
            Assert.Less(Economy.GetVisorAperture(d), 1f);
            var spec = Economy.ResolveSelectedSpec(d);
            Assert.Less(spec.dragCdA, BikeCatalog.Get(d.selectedBikeId).dragCdA, "race gear lowers CdA");
            float raceTop = SaveSerializerTestUtil.TopSpeedKmh(spec, out _), stockTop = SaveSerializerTestUtil.TopSpeedKmh(BikeCatalog.Get(d.selectedBikeId), out _);
            Assert.AreEqual(raceTop / stockTop, spec.topSpeedKmh / BikeCatalog.Get(d.selectedBikeId).topSpeedKmh, 0.005f, "and the listed top speed rises as much as the bike really gains");
            d.ownedGearIds.Add("helmet.retro"); d.ownedGearIds.Add("boots.hitops"); d.ownedGearIds.Add("jacket.denim");
            E.EquipGear(d, "helmet.retro"); E.EquipGear(d, "boots.hitops"); E.EquipGear(d, "jacket.denim");
            Assert.Less(Economy.GetProtection(d), stock);
            Assert.Greater(Economy.GetVisorAperture(d), 1f);
            // Weighted exactly: helmet 0.4·0.45 + jacket 0.25·0.30 + pants 0.15·0.90 + gloves 0.1·0.70 + boots 0.1·0.20
            Assert.AreEqual(0.4f * 0.45f + 0.25f * 0.30f + 0.15f * 0.90f + 0.1f * 0.70f + 0.1f * 0.20f, Economy.GetProtection(d), 1e-5f);
            Assert.AreEqual(0f, Economy.GetProtection(null)); Assert.AreEqual(1f, Economy.GetDragMultiplier(null));
        }

        [Test]
        public void Shop_AcceptsAnySpellingOfAnId_AndStoresTheCatalogs()
        {
            var d = Economy.NewGame();
            d.money = 9500 + 760;
            Assert.AreEqual(PurchaseResult.Success, E.BuyBike(d, "KESTREL650"));
            Assert.IsTrue(d.OwnsBike("kestrel650"));
            Assert.AreEqual("kestrel650", d.selectedBikeId);
            Assert.AreEqual(PurchaseResult.AlreadyOwned, E.BuyBike(d, "kestrel650"), "not sold twice");
            Assert.AreEqual(PurchaseResult.Success, E.BuyUpgrade(d, "Kestrel650", UpgradeCategory.Engine));
            Assert.AreEqual(1, d.GetUpgrades("kestrel650").engine);
            Assert.AreEqual(1430, E.NextUpgradePrice(d, "KESTREL650", UpgradeCategory.Engine));
            Assert.AreEqual(PurchaseResult.Success, E.SelectBike(d, "VESPO400"));
            Assert.AreEqual("vespo400", d.selectedBikeId);
            Assert.AreEqual(1, d.upgrades.Count, "one row per bike, whatever the spelling");
        }

        [Test]
        public void Shop_ChargesThePriceItIsGiven()
        {
            // The shop shows an asset catalog's price; it must also be the one that is paid.
            var d = Economy.NewGame();
            d.money = 6000;
            Assert.AreEqual(PurchaseResult.InsufficientFunds, E.BuyBike(d, "kestrel650"));
            Assert.AreEqual(PurchaseResult.InsufficientFunds, E.BuyBike(d, "kestrel650", 6001));
            Assert.AreEqual(PurchaseResult.Success, E.BuyBike(d, "kestrel650", 5000));
            Assert.AreEqual(1000, d.money);
            Assert.AreEqual(UpgradeCatalog.Price(10000, UpgradeCategory.Brakes, 1), E.NextUpgradePrice(d, "kestrel650", UpgradeCategory.Brakes, 10000));
            Assert.AreEqual(PurchaseResult.Success, E.BuyUpgrade(d, "kestrel650", UpgradeCategory.Brakes, 10000));
            Assert.AreEqual(200, d.money, "8 % of 10 000");
            Assert.AreEqual(PurchaseResult.InsufficientFunds, E.BuyBike(d, "strada900", -5), "a negative price buys nothing");
            Assert.AreEqual(200, d.money);
        }

        [Test]
        public void ApplyRunToSave_IgnoresDamagedNumbers()
        {
            var save = Economy.NewGame();
            save.stats.totalDistanceM = 1000f;
            E.ApplyRunToSave(save, new RunSummary { distanceM = float.NaN, topSpeedMs = float.PositiveInfinity, longestWheelieM = float.NaN, moneyTotal = -5 });
            Assert.AreEqual(1000f, save.stats.totalDistanceM, 0f);
            Assert.AreEqual(0f, save.stats.topSpeedMs, 0f);
            Assert.AreEqual(0, save.money);
            Assert.AreEqual(1, save.stats.runs);
        }

        [Test]
        public void Default_CanBeReplaced_AndEveryComboChainFollowsIt()
        {
            var early = new ComboTracker();        // e.g. the traffic detectors' chain, created long before the save system
            var original = Economy.Default;
            try
            {
                Economy.Default = new Economy(new EconomySettings { NearMissBase = 50f, ComboWindowS = 5f, ComboStepGain = 0.5f, ComboMaxMultiplier = 1.8f });
                Assert.AreEqual(50, Economy.Default.Reward(new NearMissInfo { GapM = 0.6f, ClosingSpeedMs = 5f }));
                early.Register(0f);
                Assert.AreEqual(1.5f, early.Register(4f), 1e-5f, "inside the longer window, with the larger step");
                Assert.AreEqual(1.8f, early.Register(8f), 1e-5f, "capped");
                Assert.AreEqual(5f, early.Remaining(8f), 1e-5f);
                early.WindowS = 1f;
                Assert.AreEqual(1f, early.Register(10f), 1e-5f, "a value set on the tracker itself wins");
            }
            finally { Economy.Default = original; }
            Assert.AreSame(original, Economy.Default);
            Economy.Default = null;
            Assert.IsNotNull(Economy.Default);
            Assert.AreEqual(25f, Economy.Default.Settings.NearMissBase, "null = the design defaults");
            Economy.Default = original;
        }

        [Test]
        public void Settings_CustomInstanceChangesFormulas()
        {
            var custom = new Economy(new EconomySettings { DistanceMoneyPerKm = 200f });
            Assert.AreEqual(2728, custom.DistanceMoney(12400f, Units.KmhToMs(144f)));
            Assert.AreEqual(1364, Economy.Default.DistanceMoney(12400f, Units.KmhToMs(144f)), "the default is untouched");
            Assert.IsNotNull(new Economy(null).Settings);
        }
    }
}
