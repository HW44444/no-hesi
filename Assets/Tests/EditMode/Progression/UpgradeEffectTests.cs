using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Progression
{
    /// <summary>
    /// What the player pays for, measured on the road instead of read from spec fields: every tier of every track on every
    /// bike against the tier before it (design §12.4).
    /// </summary>
    public class UpgradeEffectTests
    {
        static float Seconds(BikeSpec spec, float toKmh) => new LongitudinalSimulator(spec).TimeToSpeed(0f, Units.KmhToMs(toKmh), 60f);

        /// <summary>A speed every upgraded or stock version of the bike reaches after shifting several times.</summary>
        static float HighSpeedKmh(BikeSpec stock) => MathUtil.Min(200f, 0.8f * stock.topSpeedKmh);

        static void EachTier(UpgradeCategory category, System.Action<string, BikeSpec, BikeSpec, BikeSpec, int> check)
        {
            foreach (var stock in BikeCatalog.All)
            {
                var previous = stock;
                for (int tier = 1; tier <= UpgradeCatalog.MaxLevel; tier++)
                {
                    var spec = UpgradeCatalog.ApplyOne(stock, category, tier);
                    check(stock.id + " " + category + " " + tier, stock, previous, spec, tier);
                    previous = spec;
                }
            }
        }

        [Test]
        public void Brakes_EveryTierStopsShorter_AtTheWheelAndInTheShop()
        {
            EachTier(UpgradeCategory.Brakes, (what, stock, previous, spec, tier) =>
            {
                foreach (float wetness in new[] { 0f, 1f })
                {
                    float before = SaveSerializerTestUtil.FrontWheelStop(previous, 100f, wetness, out _);
                    float after = SaveSerializerTestUtil.FrontWheelStop(spec, 100f, wetness, out _);
                    Assert.Less(after, before - 0.2f, what + " wetness " + wetness + ": full-lever stop from 100 km/h");
                }
                foreach (var (wetness, surface, warm, road) in new[] { (0f, 1f, true, "dry"), (0f, 1f, false, "dry, cold tyres"), (1f, 1f, false, "wet"), (1f, 0.55f, false, "wet paint") })
                {
                    SaveSerializerTestUtil.FrontWheelStop(spec, 100f, wetness, out float lockS, surface, warm);
                    Assert.Less(lockS, 0.25f, what + " " + road + ": the later ABS still never lets the wheel stay locked");
                }
                float shopBefore = BikeStatsCalculator.Compute(previous).Braking100To0M, shopAfter = BikeStatsCalculator.Compute(spec).Braking100To0M;
                Assert.Less(shopAfter, shopBefore - 0.5f, what + ": the shop and garage number");
            });
            foreach (var stock in BikeCatalog.All)
            {
                float t0 = SaveSerializerTestUtil.FrontWheelStop(stock, 100f, 0f, out _);
                float t3 = SaveSerializerTestUtil.FrontWheelStop(UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Brakes, 3), 100f, 0f, out _);
                Assert.Less(t3, t0 * 0.965f, stock.id + ": the full set is worth at least 3.5 %");
            }
        }

        [Test]
        public void ShopBrakingNumber_ImprovesAsMuchAsTheWheelModelDoes()
        {
            // BikeStatsCalculator.AbsGripUtilisation is a straight line fitted to the wheel model; this keeps the two together
            // when either the ABS or the tyre curve changes. (The absolute figure is the design table's, checked in BikeStatsTests.)
            foreach (var stock in BikeCatalog.All)
            {
                float Shop(BikeSpec spec)
                {
                    var cfg = LongitudinalSimulator.Settings.Default;
                    cfg.AbsGripUtilisation = BikeStatsCalculator.AbsGripUtilisation(spec.absStrength);
                    return new LongitudinalSimulator(spec, cfg).BrakingDistance(Units.KmhToMs(100f), 1f, 0f);
                }
                float Wheel(BikeSpec spec) => SaveSerializerTestUtil.FrontWheelStop(spec, 100f, 0f, out _);
                for (int tier = 1; tier <= UpgradeCatalog.MaxLevel; tier++)
                {
                    var spec = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Brakes, tier);
                    Assert.AreEqual(Wheel(spec) / Wheel(stock), Shop(spec) / Shop(stock), 0.05f, stock.id + " brakes " + tier + ": front-brake stop relative to stock");
                }
            }
        }

        [Test]
        public void Ecu_NoTierIsSlower_AndTheQuickshifterIsWorthItOnEveryBike()
        {
            EachTier(UpgradeCategory.Ecu, (what, stock, previous, spec, tier) =>
            {
                float high = HighSpeedKmh(stock);
                Assert.LessOrEqual(Seconds(spec, 100f), Seconds(previous, 100f) + 0.03f, what + ": 0-100 km/h from idle");
                Assert.LessOrEqual(Seconds(spec, high), Seconds(previous, high) + 0.04f, what + ": 0-" + high + " km/h");
                Assert.GreaterOrEqual(SaveSerializerTestUtil.TopSpeedKmh(spec, out _), SaveSerializerTestUtil.TopSpeedKmh(previous, out _) - 0.2f, what + ": top speed with the automatic gearbox");
                if (tier == 2) Assert.Less(Seconds(spec, high), Seconds(previous, high) - 0.15f, what + ": shifts without the ignition cut");
            });
        }

        [Test]
        public void EngineAndEcu_InEveryCombination_NeverLowerTheTopSpeed()
        {
            foreach (var stock in BikeCatalog.All)
            {
                for (int engine = 0; engine <= 3; engine++)
                {
                    float previous = 0f;
                    foreach (int ecu in new[] { 0, 2, 3 })
                    {
                        var spec = UpgradeCatalog.Apply(stock, new BikeUpgradeState { engine = engine, ecu = ecu });
                        float top = SaveSerializerTestUtil.TopSpeedKmh(spec, out int gear);
                        string what = stock.id + " engine " + engine + " ecu " + ecu;
                        Assert.AreEqual(spec.GearCount, gear, what + ": the automatic box reaches top gear");
                        Assert.GreaterOrEqual(top, previous - 0.2f, what);
                        Assert.AreEqual(spec.topSpeedKmh, top, spec.topSpeedKmh * 0.02f, what + ": the listed figure stays honest");
                        previous = top;
                    }
                }
            }
        }

        [Test]
        public void Engine_EveryTierIsQuickerAndFaster()
        {
            EachTier(UpgradeCategory.Engine, (what, stock, previous, spec, tier) =>
            {
                float high = HighSpeedKmh(stock);
                Assert.Less(Seconds(spec, high), Seconds(previous, high) - 0.01f, what + ": 0-" + high + " km/h");
                Assert.Greater(SaveSerializerTestUtil.TopSpeedKmh(spec, out _), SaveSerializerTestUtil.TopSpeedKmh(previous, out _) + 1f, what + ": top speed");
                Assert.Greater(BikeStatsCalculator.PeakLiftRatio(spec, 1, 0f), BikeStatsCalculator.PeakLiftRatio(previous, 1, 0f) * 1.03f, what + ": lifts the front more easily");
            });
        }

        [Test]
        public void Tyres_EveryTierStopsShorter_AndHoldsMoreLeanInTheWet()
        {
            EachTier(UpgradeCategory.Tires, (what, stock, previous, spec, tier) =>
            {
                Assert.Less(BikeStatsCalculator.Compute(spec).Braking100To0M, BikeStatsCalculator.Compute(previous).Braking100To0M - 0.4f, what);
                foreach (float wetness in new[] { 0f, 1f })
                {
                    var better = new TireModel(spec); better.SetWarmup01(1f);
                    var worse = new TireModel(previous); worse.SetWarmup01(1f);
                    Assert.Greater(better.HoldableLeanDeg(wetness, 1f, 0.9f), worse.HoldableLeanDeg(wetness, 1f, 0.9f) + 0.2f, what + " wetness " + wetness);
                }
            });
        }

        [Test]
        public void SuspensionAndHandling_EveryTierLeansQuicker()
        {
            foreach (var category in new[] { UpgradeCategory.Suspension, UpgradeCategory.Handling })
            {
                EachTier(category, (what, stock, previous, spec, tier) =>
                    Assert.Less(BikeStatsCalculator.TauLean(spec), BikeStatsCalculator.TauLean(previous) - 0.005f, what + ": τ_lean"));
            }
            foreach (var stock in BikeCatalog.All)
            {
                float t0 = BikeStatsCalculator.TauLean(stock);
                Assert.Less(BikeStatsCalculator.TauLean(UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Handling, 3)), t0 * 0.88f, stock.id + ": race geometry, design −12 %");
            }
        }
    }
}
