using System;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Progression
{
    public class UpgradeCatalogTests
    {
        static BikeSpec Stock() => BikeCatalog.Get("raiton1000r");

        static readonly UpgradeCategory[] Categories = (UpgradeCategory[])Enum.GetValues(typeof(UpgradeCategory));

        [Test]
        public void Apply_NeverMutatesTheInput()
        {
            var stock = Stock();
            var snapshot = SaveSerializerTestUtil.Fingerprint(stock);
            var full = new BikeUpgradeState { bikeId = stock.id, engine = 3, ecu = 3, suspension = 3, brakes = 3, tires = 3, handling = 3 };
            var upgraded = UpgradeCatalog.Apply(stock, full);
            Assert.AreNotSame(stock, upgraded);
            Assert.AreEqual(snapshot, SaveSerializerTestUtil.Fingerprint(stock), "input spec was modified");
            Assert.AreNotEqual(snapshot, SaveSerializerTestUtil.Fingerprint(upgraded));
            Assert.AreNotSame(stock.torqueCurve, upgraded.torqueCurve);
            Assert.AreNotSame(stock.gearRatios, upgraded.gearRatios);
        }

        [Test]
        public void Apply_NullState_OrLevelZero_IsAStockClone()
        {
            var stock = Stock();
            var a = UpgradeCatalog.Apply(stock, null);
            var b = UpgradeCatalog.Apply(stock, new BikeUpgradeState { bikeId = stock.id });
            Assert.AreEqual(SaveSerializerTestUtil.Fingerprint(stock), SaveSerializerTestUtil.Fingerprint(a));
            Assert.AreEqual(SaveSerializerTestUtil.Fingerprint(stock), SaveSerializerTestUtil.Fingerprint(b));
            Assert.IsNull(UpgradeCatalog.Apply(null, null));
        }

        [Test]
        public void Apply_ClampsLevelsOutsideRange()
        {
            var stock = Stock();
            var over = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Engine, 9);
            var max = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Engine, 3);
            Assert.AreEqual(max.peakTorqueNm, over.peakTorqueNm, 1e-5f);
            var under = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Engine, -2);
            Assert.AreEqual(stock.peakTorqueNm, under.peakTorqueNm, 1e-5f);
        }

        [Test]
        public void Engine_TorqueScalesByDesignPercentages_AndTier3RaisesRedline()
        {
            var stock = Stock();
            float[] gains = { 1.06f, 1.12f, 1.18f };
            for (int t = 1; t <= 3; t++)
            {
                var s = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Engine, t);
                Assert.AreEqual(stock.peakTorqueNm * gains[t - 1], s.peakTorqueNm, 1e-3f, "tier " + t);
                Assert.AreEqual(stock.peakPowerHp * gains[t - 1], s.peakPowerHp, 1e-3f, "tier " + t);
                Assert.AreEqual(t == 3 ? stock.redlineRpm + 300f : stock.redlineRpm, s.redlineRpm, 1e-3f);
                // Torque at every rpm rises by exactly the tier gain.
                for (float rpm = 2000f; rpm < stock.redlineRpm; rpm += 1000f)
                    Assert.AreEqual(stock.EngineTorque(rpm, 1f) * gains[t - 1], s.EngineTorque(rpm, 1f), 1e-3f);
            }
            var t3 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Engine, 3);
            Assert.Greater(BikeCatalog.EstimateTopSpeedMs(t3), BikeCatalog.EstimateTopSpeedMs(stock));
            Assert.Greater(t3.topSpeedKmh, stock.topSpeedKmh);
            Assert.AreEqual(stock.topSpeedKmh * MathUtil.Pow(1.18f, 1f / 3f), t3.topSpeedKmh, 0.01f);
        }

        [Test]
        public void Ecu_SmoothsDipsNeverLowersTorque_AddsQuickshifter_ThenHeadroom()
        {
            var stock = BikeCatalog.Get("vespo400");            // has no quickshifter and a 0.14 s shift
            Assert.AreEqual(0f, stock.quickshifter);
            var t1 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Ecu, 1);
            var t2 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Ecu, 2);
            var t3 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Ecu, 3);
            for (float rpm = stock.idleRpm; rpm <= stock.redlineRpm; rpm += 250f)
            {
                Assert.GreaterOrEqual(t1.EngineTorque(rpm, 1f), stock.EngineTorque(rpm, 1f) - 1e-4f, "t1 at " + rpm);
                Assert.GreaterOrEqual(t2.EngineTorque(rpm, 1f), t1.EngineTorque(rpm, 1f) - 1e-4f, "t2 at " + rpm);
                Assert.GreaterOrEqual(t3.EngineTorque(rpm, 1f), t2.EngineTorque(rpm, 1f) - 1e-4f, "t3 at " + rpm);
            }
            Assert.AreEqual(stock.quickshifter, t1.quickshifter);
            Assert.AreEqual(stock.shiftTimeS, t1.shiftTimeS);
            Assert.AreEqual(1f, t2.quickshifter);
            Assert.AreEqual(0.05f, t2.shiftTimeS, 1e-6f);
            Assert.AreEqual(stock.redlineRpm, t2.redlineRpm);
            Assert.AreEqual(stock.redlineRpm + 200f, t3.redlineRpm, 1e-3f);
            Assert.Less(t3.engineBrakingNm, stock.engineBrakingNm);
            // Peak torque key is untouched (the curve is normalised to 1 at the peak).
            Assert.AreEqual(1f, Max(t3.torqueCurve.keysY), 1e-6f);
            // A real dip (interior key below its neighbours' mean) is raised at tier 1 and fully filled at tier 3.
            var dipped = stock.Clone();
            dipped.torqueCurve = new Curve((2000f, 0.6f), (4000f, 0.5f), (6000f, 0.9f), (8000f, 1f), (10500f, 0.8f));
            var d1 = UpgradeCatalog.ApplyOne(dipped, UpgradeCategory.Ecu, 1);
            var d3 = UpgradeCatalog.ApplyOne(dipped, UpgradeCategory.Ecu, 3);
            Assert.AreEqual(0.625f, d1.torqueCurve.keysY[1], 1e-5f);
            Assert.AreEqual(0.75f, d3.torqueCurve.keysY[1], 1e-5f);
            Assert.AreEqual(0.8f, d3.torqueCurve.keysY[4], 1e-5f, "end keys are never changed");
        }

        static float Max(float[] a) { float m = float.MinValue; foreach (var v in a) m = MathUtil.Max(m, v); return m; }

        [Test]
        public void Suspension_SpringAndDamperGainsMatchDesign()
        {
            var stock = Stock();
            float[] spring = { 1.10f, 1.20f, 1.30f }, damper = { 1.15f, 1.30f, 1.45f };
            for (int t = 1; t <= 3; t++)
            {
                var s = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Suspension, t);
                Assert.AreEqual(stock.frontSpringN * spring[t - 1], s.frontSpringN, 1e-2f);
                Assert.AreEqual(stock.rearSpringN * spring[t - 1], s.rearSpringN, 1e-2f);
                Assert.AreEqual(stock.frontDamperNs * damper[t - 1], s.frontDamperNs, 1e-2f);
                Assert.AreEqual(stock.rearDamperNs * damper[t - 1], s.rearDamperNs, 1e-2f);
                Assert.GreaterOrEqual(s.frontTravelM, stock.frontTravelM);
                float tau = BikeStatsCalculator.TauLean(s) / BikeStatsCalculator.TauLean(stock);
                Assert.AreEqual(1f - 0.05f * t, tau, 0.02f, "design: τ_lean −5/−10/−15 %, tier " + t);
                Assert.AreEqual(stock.leanResponse, s.leanResponse, "the roll-rate cap does it, not the stiffness");
            }
        }

        [Test]
        public void Brakes_TorqueRises_AndTheAbsStepsInLater_ByTier()
        {
            var stock = Stock();
            float[] gain = { 1.10f, 1.20f, 1.30f };
            for (int t = 1; t <= 3; t++)
            {
                var s = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Brakes, t);
                Assert.AreEqual(stock.frontBrakeTorqueNm * gain[t - 1], s.frontBrakeTorqueNm, 1e-2f);
                Assert.AreEqual(stock.rearBrakeTorqueNm * gain[t - 1], s.rearBrakeTorqueNm, 1e-2f);
                Assert.Less(s.absStrength, stock.absStrength, "a sport ABS intervenes later");
                Assert.Greater(s.absStrength, 0f, "but is never switched off (0 = no ABS)");
            }
            var none = stock.Clone(); none.absStrength = 0f;
            Assert.AreEqual(0f, UpgradeCatalog.ApplyOne(none, UpgradeCategory.Brakes, 3).absStrength, "a bike without ABS does not get one");
        }

        [Test]
        public void Tires_GripMatchesDesignTargets_FromStockReferenceValues()
        {
            // Design table: μ_peak 1.25 → 1.29 / 1.33 / 1.38, wet floor 0.62 → 0.66 / 0.69 / 0.72.
            var reference = Stock().Clone();
            reference.tireGripDry = 1.25f; reference.tireGripWet = 0.62f; reference.tireWarmupS = 20f;
            float[] dry = { 1.29f, 1.33f, 1.38f }, wet = { 0.66f, 0.69f, 0.72f };
            for (int t = 1; t <= 3; t++)
            {
                var s = UpgradeCatalog.ApplyOne(reference, UpgradeCategory.Tires, t);
                Assert.AreEqual(dry[t - 1], s.tireGripDry, 0.005f, "dry tier " + t);
                Assert.AreEqual(wet[t - 1], s.tireGripWet, 0.005f, "wet tier " + t);
                Assert.Less(s.tireWarmupS, reference.tireWarmupS);
                Assert.Greater(s.frontTireStiffness, reference.frontTireStiffness);
            }
            Assert.AreEqual(13f, UpgradeCatalog.ApplyOne(reference, UpgradeCategory.Tires, 3).tireWarmupS, 1e-4f, "tier 3 warms up 35 % faster");
        }

        [Test]
        public void Handling_LeanRateSteeringAndMass()
        {
            var stock = Stock();
            var t1 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Handling, 1);
            var t2 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Handling, 2);
            var t3 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Handling, 3);
            Assert.Greater(t1.leanDamping, stock.leanDamping, "steering damper");
            Assert.AreEqual(stock.leanResponse / stock.leanDamping, t1.leanResponse / t1.leanDamping, 1e-5f, "damper and response rise together, so the damper does not slow the lean");
            Assert.AreEqual(stock.massKg, t1.massKg);
            Assert.Less(t2.frontWheelMassKg, stock.frontWheelMassKg, "lighter wheels");
            Assert.Less(t2.massKg, stock.massKg);
            Assert.AreEqual(stock.leanRateDegPerS * 1.35f, t3.leanRateDegPerS, 1e-3f, "race geometry: 35 % higher roll-rate cap");
            Assert.AreEqual(stock.selfRightingGain * 1.1f, t3.selfRightingGain, 1e-5f);
            Assert.AreEqual(stock.massKg - 5f, t3.massKg, 1e-5f);
            Assert.Greater(t3.steerResponse, stock.steerResponse);
            Assert.Greater(t3.countersteerGain, stock.countersteerGain);
            // Lean response measured by the Physics simulator is at least 10 % quicker at tier 3 (design scenario 5).
            float stockT = SaveSerializerTestUtil.TimeToLean(stock, 45f, Units.KmhToMs(100f));
            float t3T = SaveSerializerTestUtil.TimeToLean(t3, 45f, Units.KmhToMs(100f));
            Assert.LessOrEqual(t3T, stockT * 0.9f + 1e-4f, "stock " + stockT + " s vs tier 3 " + t3T + " s");
        }

        [Test]
        public void EveryCategory_IsMonotonicAcrossTiers_OnEveryBike()
        {
            foreach (var stock in BikeCatalog.All)
            {
                foreach (var c in Categories)
                {
                    BikeSpec prev = stock;
                    for (int t = 1; t <= 3; t++)
                    {
                        var s = UpgradeCatalog.ApplyOne(stock, c, t);
                        switch (c)
                        {
                            case UpgradeCategory.Engine: Assert.Greater(s.peakTorqueNm, prev.peakTorqueNm, stock.id); Assert.GreaterOrEqual(s.redlineRpm, prev.redlineRpm); break;
                            case UpgradeCategory.Ecu: Assert.LessOrEqual(s.shiftTimeS, prev.shiftTimeS); Assert.GreaterOrEqual(s.quickshifter, prev.quickshifter); Assert.GreaterOrEqual(s.redlineRpm, prev.redlineRpm); break;
                            case UpgradeCategory.Suspension: Assert.Greater(s.frontSpringN, prev.frontSpringN); Assert.Greater(s.rearDamperNs, prev.rearDamperNs); Assert.Greater(s.leanRateDegPerS, prev.leanRateDegPerS); break;
                            case UpgradeCategory.Brakes: Assert.Greater(s.frontBrakeTorqueNm, prev.frontBrakeTorqueNm); Assert.Less(s.absStrength, prev.absStrength); Assert.Greater(s.absStrength, 0f); break;
                            case UpgradeCategory.Tires: Assert.Greater(s.tireGripDry, prev.tireGripDry); Assert.Greater(s.tireGripWet, prev.tireGripWet); Assert.Less(s.tireWarmupS, prev.tireWarmupS); break;
                            case UpgradeCategory.Handling: Assert.Greater(s.leanRateDegPerS, prev.leanRateDegPerS); Assert.GreaterOrEqual(s.steerResponse, prev.steerResponse); Assert.LessOrEqual(s.massKg, prev.massKg); break;
                        }
                        prev = s;
                    }
                }
            }
        }

        [Test]
        public void Upgrades_OnlyTouchTheirOwnFields()
        {
            var stock = Stock();
            var engine = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Engine, 3);
            Assert.AreEqual(stock.frontBrakeTorqueNm, engine.frontBrakeTorqueNm);
            Assert.AreEqual(stock.tireGripDry, engine.tireGripDry);
            Assert.AreEqual(stock.massKg, engine.massKg);
            var brakes = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Brakes, 3);
            Assert.AreEqual(stock.peakTorqueNm, brakes.peakTorqueNm);
            Assert.AreEqual(stock.leanRateDegPerS, brakes.leanRateDegPerS);
        }

        [Test]
        public void FullBuild_ComposesEveryCategory_AndIsFasterInTheSimulator()
        {
            var stock = Stock();
            var state = new BikeUpgradeState { bikeId = stock.id, engine = 3, ecu = 3, suspension = 3, brakes = 3, tires = 3, handling = 3 };
            var full = UpgradeCatalog.Apply(stock, state);
            Assert.AreEqual(stock.peakTorqueNm * 1.18f, full.peakTorqueNm, 1e-3f);
            Assert.AreEqual(stock.redlineRpm + 500f, full.redlineRpm, 1e-3f, "engine +300 and ECU +200 headroom stack");
            Assert.AreEqual(stock.massKg - 5f, full.massKg, 1e-4f);
            var stockSim = new LongitudinalSimulator(stock);
            var fullSim = new LongitudinalSimulator(full);
            Assert.Less(fullSim.TimeToSpeed(0f, Units.KmhToMs(200f)), stockSim.TimeToSpeed(0f, Units.KmhToMs(200f)));
            Assert.Greater(fullSim.TopSpeed(), stockSim.TopSpeed());
        }

        [TestCase(48000L, 3840L, 7200L, 12000L)]
        [TestCase(140000L, 11200L, 21000L, 35000L)]
        [TestCase(9500L, 760L, 1430L, 2380L)]
        public void Price_IsEightFifteenTwentyFivePercent_RoundedToTens(long bikePrice, long t1, long t2, long t3)
        {
            foreach (var c in Categories)
            {
                Assert.AreEqual(t1, UpgradeCatalog.Price(bikePrice, c, 1), c.ToString());
                Assert.AreEqual(t2, UpgradeCatalog.Price(bikePrice, c, 2), c.ToString());
                Assert.AreEqual(t3, UpgradeCatalog.Price(bikePrice, c, 3), c.ToString());
                Assert.Greater(UpgradeCatalog.Price(bikePrice, c, 3), UpgradeCatalog.Price(bikePrice, c, 1));
            }
            Assert.AreEqual(t1 + t2 + t3, UpgradeCatalog.CumulativePrice(bikePrice, UpgradeCategory.Engine, 3));
        }

        [Test]
        public void Price_StarterBikeUsesTheMinimumValue_AndInvalidLevelsAreFree()
        {
            Assert.AreEqual(480, UpgradeCatalog.Price(0, UpgradeCategory.Engine, 1));
            Assert.AreEqual(900, UpgradeCatalog.Price(0, UpgradeCategory.Engine, 2));
            Assert.AreEqual(1500, UpgradeCatalog.Price(0, UpgradeCategory.Engine, 3));
            Assert.AreEqual(480, UpgradeCatalog.Price("vespo400", UpgradeCategory.Tires, 1));
            Assert.AreEqual(0, UpgradeCatalog.Price(48000, UpgradeCategory.Engine, 0));
            Assert.AreEqual(0, UpgradeCatalog.Price(48000, UpgradeCategory.Engine, 4));
            Assert.AreEqual(0, UpgradeCatalog.Price("unknown", UpgradeCategory.Engine, 1));
        }

        [Test]
        public void Names_AndDescriptions_ExistForEveryTier()
        {
            foreach (var c in Categories)
            {
                Assert.IsFalse(string.IsNullOrEmpty(UpgradeCatalog.Name(c)));
                for (int t = 1; t <= 3; t++)
                {
                    Assert.IsFalse(string.IsNullOrEmpty(UpgradeCatalog.TierName(c, t)));
                    Assert.IsFalse(string.IsNullOrEmpty(UpgradeCatalog.TierDescription(c, t)));
                }
            }
            Assert.AreEqual(UpgradeCatalog.TierName(UpgradeCategory.Engine, 1), UpgradeCatalog.TierName(UpgradeCategory.Engine, 0), "clamped");
        }

        [Test]
        public void TierDescriptions_NameOnlyEffectsTheTierHas()
        {
            string t1 = UpgradeCatalog.TierDescription(UpgradeCategory.Handling, 1);
            StringAssert.Contains("teering damper +15 %", t1);
            StringAssert.DoesNotContain("kg", t1, "tier 1 takes no weight off");
            string t2 = UpgradeCatalog.TierDescription(UpgradeCategory.Handling, 2);
            StringAssert.Contains("−2.5 kg", t2); StringAssert.Contains("lighter wheels", t2);
            StringAssert.Contains("self-righting", UpgradeCatalog.TierDescription(UpgradeCategory.Handling, 3));
            StringAssert.DoesNotContain("dips", UpgradeCatalog.TierDescription(UpgradeCategory.Ecu, 1), "the stock curves have no dips to fill");
            foreach (var c in Categories) for (int t = 1; t <= 3; t++) StringAssert.DoesNotContain("0 kg", UpgradeCatalog.TierDescription(c, t).Replace("10 kg", ""));
        }

        [Test]
        public void Ratings_FollowTheTrackThatChangesThem_AndStayWithinTen()
        {
            var stock = BikeCatalog.Get("kestrel650");
            BikeSpec T3(UpgradeCategory c) => UpgradeCatalog.ApplyOne(stock, c, 3);
            Assert.Greater(T3(UpgradeCategory.Engine).ratingAcceleration, stock.ratingAcceleration + 0.5f);
            Assert.Greater(T3(UpgradeCategory.Engine).ratingTopSpeed, stock.ratingTopSpeed);
            Assert.Greater(T3(UpgradeCategory.Engine).ratingWheelie, stock.ratingWheelie + 0.5f);
            Assert.Greater(T3(UpgradeCategory.Brakes).ratingBraking, stock.ratingBraking + 0.4f);
            Assert.Greater(T3(UpgradeCategory.Tires).ratingBraking, stock.ratingBraking + 0.3f);
            Assert.Greater(T3(UpgradeCategory.Handling).ratingHandling, stock.ratingHandling + 1f);
            Assert.Greater(T3(UpgradeCategory.Suspension).ratingHandling, stock.ratingHandling + 0.5f);
            Assert.AreEqual(stock.ratingBraking, T3(UpgradeCategory.Engine).ratingBraking, 0f, "an engine does not brake");
            foreach (var bike in BikeCatalog.All)
            {
                var full = UpgradeCatalog.Apply(bike, new BikeUpgradeState { engine = 3, ecu = 3, suspension = 3, brakes = 3, tires = 3, handling = 3 });
                foreach (float r in new[] { full.ratingAcceleration, full.ratingTopSpeed, full.ratingBraking, full.ratingHandling, full.ratingWheelie })
                    Assert.LessOrEqual(r, 10f, bike.id);
            }
        }

        [Test]
        public void Settings_CanBeReplaced_AndNullRestoresDefaults()
        {
            var custom = new UpgradeCatalog.Settings { EngineTorqueGain = new[] { 0.5f, 0.6f, 0.7f } };
            try
            {
                UpgradeCatalog.Current = custom;
                Assert.AreEqual(Stock().peakTorqueNm * 1.5f, UpgradeCatalog.ApplyOne(Stock(), UpgradeCategory.Engine, 1).peakTorqueNm, 1e-3f);
            }
            finally { UpgradeCatalog.Current = null; }
            Assert.AreEqual(0.06f, UpgradeCatalog.Current.EngineTorqueGain[0]);
        }
    }
}
