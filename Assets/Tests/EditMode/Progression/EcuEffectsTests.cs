using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Progression
{
    /// <summary>ECU upgrade effects of design §12.4 as the engine model applies them: throttle map sharpness, traction control, launch control, softer limiter.</summary>
    public class EcuEffectsTests
    {
        const float Dt = 0.01f;

        static BikeSpec Stock() => BikeCatalog.Get(BikeCatalog.Raiton1000R);

        [Test]
        public void ThrottleMap_StockIsSoft_TierOneIsLinear_EndpointsAreFixed()
        {
            foreach (var id in BikeCatalog.Ids) Assert.AreEqual(0.8f, BikeCatalog.Get(id).throttleMapSharpness, 1e-6f, id + " ships the soft stock map");
            var stock = Stock();
            var t1 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Ecu, 1);
            Assert.AreEqual(1f, t1.throttleMapSharpness, 1e-6f, "design: 0.8 → 1.0 at tier 1");
            Assert.AreEqual(0f, stock.MapThrottle(0f), 0f);
            Assert.AreEqual(1f, stock.MapThrottle(1f), 0f);
            Assert.AreEqual(MathUtil.Pow(0.5f, 1.25f), stock.MapThrottle(0.5f), 1e-5f);
            Assert.AreEqual(0.5f, t1.MapThrottle(0.5f), 1e-6f);
            for (float t = 0.05f; t < 1f; t += 0.05f)
            {
                Assert.Less(stock.MapThrottle(t), t1.MapThrottle(t), "the stock map is softer at part throttle " + t);
                Assert.Greater(stock.MapThrottle(t + 0.02f), stock.MapThrottle(t), "monotonic");
            }
            Assert.AreEqual(0.5f, new BikeSpec().MapThrottle(0.5f), 0f, "a default spec is linear");
            var already = stock.Clone(); already.throttleMapSharpness = 1.2f;
            Assert.AreEqual(1.2f, UpgradeCatalog.ApplyOne(already, UpgradeCategory.Ecu, 1).throttleMapSharpness, 1e-6f, "the upgrade never dulls a sharper map");
        }

        [Test]
        public void ThrottleMap_ChangesPartThrottleTorqueInTheEngine_NotFullThrottle()
        {
            var stock = Stock();
            var t1 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Ecu, 1);
            t1.torqueCurve = stock.torqueCurve.Clone();   // isolate the map from the dip smoothing
            float speed = 30f;
            float Torque(BikeSpec spec, float throttle)
            {
                var e = new EngineModel(spec) { Automatic = false };
                e.ResetToSpeed(speed);
                for (int i = 0; i < 20; i++) e.Step(throttle, 0f, false, false, speed / spec.wheelRadiusM, true, Dt);
                Assert.IsTrue(e.ClutchLocked);
                return e.EngineTorqueNm;
            }
            Assert.AreEqual(Torque(stock, 1f), Torque(t1, 1f), 1e-3f, "wide open is the same engine");
            Assert.Less(Torque(stock, 0.5f), Torque(t1, 0.5f) - 1f, "the sharp map gives more torque at half throttle");
        }

        [Test]
        public void TractionControl_OnlyOnTierThree_CutsThrottleAboveFifteenPercentSlip()
        {
            var stock = Stock();
            Assert.AreEqual(0f, stock.tractionControlSlip, "no TC on a stock bike");
            Assert.AreEqual(0f, UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Ecu, 2).tractionControlSlip);
            var t3 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Ecu, 3);
            Assert.AreEqual(0.15f, t3.tractionControlSlip, 1e-6f, "design: TC limits rear slip to 15 %");

            float speed = 25f;
            EngineModel Run(BikeSpec spec, float slip, bool enabled, bool grounded = true)
            {
                var e = new EngineModel(spec) { Automatic = false, TractionControlEnabled = enabled };
                e.ResetToSpeed(speed);
                for (int i = 0; i < 60; i++)
                {
                    e.RearSlip = slip;
                    e.Step(1f, 0f, false, false, speed / spec.wheelRadiusM, grounded, Dt);
                }
                return e;
            }
            var below = Run(t3, 0.10f, true);
            Assert.AreEqual(0f, below.TractionControlCut, 1e-4f, "no intervention below the target");
            Assert.Greater(below.DriveTorqueNm, 100f);

            var half = Run(t3, 0.20f, true);
            Assert.AreEqual(0.5f, half.TractionControlCut, 0.02f, "halfway through the 10 % band the cut is half");
            Assert.Less(half.DriveTorqueNm, below.DriveTorqueNm * 0.7f);

            var spinning = Run(t3, 0.40f, true);
            Assert.AreEqual(1f, spinning.TractionControlCut, 0.01f);
            Assert.Less(spinning.ThrottleApplied, 0.02f);
            Assert.LessOrEqual(spinning.DriveTorqueNm, 0f, "a full cut leaves engine braking only");

            Assert.AreEqual(0f, Run(t3, -0.40f, false).TractionControlCut, 0f, "switched off in Settings");
            Assert.AreEqual(1f, Run(t3, -0.40f, true).TractionControlCut, 0.01f, "the slip sign does not matter");
            Assert.AreEqual(0f, Run(stock, 0.40f, true).TractionControlCut, 0f, "a bike without the ECU has no TC");
            Assert.AreEqual(0f, Run(t3, 0.40f, true, grounded: false).TractionControlCut, 1e-4f, "airborne rear wheel: nothing to control");

            // The cut is smoothed, not a step: one step after the slip appears it is only part way.
            var e1 = new EngineModel(t3) { Automatic = false };
            e1.ResetToSpeed(speed);
            e1.RearSlip = 0.40f;
            e1.Step(1f, 0f, false, false, speed / t3.wheelRadiusM, true, Dt);
            Assert.Greater(e1.TractionControlCut, 0.1f);
            Assert.Less(e1.TractionControlCut, 0.6f);
            e1.Reset();
            Assert.AreEqual(0f, e1.TractionControlCut, 0f);
            Assert.AreEqual(0f, e1.RearSlip, 0f);
        }

        /// <summary>Full-throttle time to a speed from a standstill; staged = clutch in and throttle pinned for two seconds first, then the clutch is let go.</summary>
        static float Launch(BikeSpec spec, float toKmh, bool staged)
        {
            var sim = new LongitudinalSimulator(spec);
            sim.Reset(0f);
            if (staged) for (int i = 0; i < 400; i++) sim.Engine.Step(1f, 1f, false, false, 0f, true, 0.005f);
            while (sim.Speed < Units.KmhToMs(toKmh) && sim.Time < 30f) sim.Step(1f, 0f, 0f);
            return sim.Time;
        }

        [Test]
        public void LaunchControl_TierThree_HoldsTheLaunchRpmWhileTheRiderWaits()
        {
            foreach (var id in BikeCatalog.Ids)
            {
                var stock = BikeCatalog.Get(id);
                var t3 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Ecu, 3);
                Assert.AreEqual(0f, stock.launchControlRpm, id);
                Assert.That(t3.launchControlRpm / t3.redlineRpm, Is.InRange(0.449f, 0.751f), id);
                Assert.Greater(t3.limiterSoftBandScale, stock.limiterSoftBandScale, id + ": rev limiter softer");

                // Clutch in, throttle pinned: the revs settle at the launch rpm instead of screaming on the limiter.
                EngineModel Wait(BikeSpec spec)
                {
                    var e = new EngineModel(spec) { Automatic = false };
                    for (int i = 0; i < 300; i++) e.Step(1f, 1f, false, false, 0f, true, Dt);
                    return e;
                }
                var with = Wait(t3);
                var without = Wait(stock);
                Assert.IsTrue(with.LaunchControlActive, id);
                Assert.IsFalse(without.LaunchControlActive, id);
                Assert.LessOrEqual(with.Rpm, t3.launchControlRpm + 1f, id + ": never past the launch rpm");
                Assert.Greater(with.Rpm, t3.launchControlRpm - 700f, id + ": waiting just below it");
                Assert.Greater(without.Rpm, stock.redlineRpm * 0.95f, id + ": without it the engine hits the limiter");

                Assert.Less(Launch(t3, 60f, true), Launch(t3, 60f, false) - 0.1f, id + ": and letting go from there beats opening the throttle from idle");

                // Never a disadvantage: from idle it leaves the launch alone, and a staged one is as quick as dumping the clutch on the limiter.
                var t2 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Ecu, 2);
                foreach (float kmh in new[] { 60f, 100f })
                {
                    Assert.LessOrEqual(Launch(t3, kmh, false), Launch(t2, kmh, false) + 0.011f, id + ": from idle to " + kmh);
                    Assert.LessOrEqual(Launch(t3, kmh, true), Launch(t2, kmh, true) + 0.011f, id + ": staged to " + kmh);
                }
            }
            // The clutch bites higher on the bikes whose launch is short of torque; on the others the front wheel is the limit.
            float Fraction(string id) { var s = UpgradeCatalog.ApplyOne(BikeCatalog.Get(id), UpgradeCategory.Ecu, 3); return s.launchControlRpm / s.redlineRpm; }
            Assert.AreEqual(0.75f, Fraction("vespo400"), 1e-3f);
            Assert.AreEqual(0.45f, Fraction("raiton1000r"), 1e-3f);
            var eased = new EngineModel(UpgradeCatalog.ApplyOne(Stock(), UpgradeCategory.Ecu, 3)) { Automatic = false };
            for (int i = 0; i < 300; i++) eased.Step(0.5f, 1f, false, false, 0f, true, Dt);
            Assert.IsFalse(eased.LaunchControlActive, "part throttle pulls away normally");
        }

        [Test]
        public void LaunchControl_ArmsOnlyAtLowSpeed_AndHandsOverWithoutOverrevving()
        {
            var t3 = UpgradeCatalog.ApplyOne(Stock(), UpgradeCategory.Ecu, 3);

            // Arms only at low speed: a roll-on in first gear above the launch speed is unaffected.
            var rolling = new EngineModel(t3) { Automatic = false };
            float fast = t3.launchControlMaxSpeedMs + 6f;
            rolling.ResetToSpeed(fast);
            for (int i = 0; i < 50; i++) rolling.Step(1f, 0f, false, false, fast / t3.wheelRadiusM, true, Dt);
            Assert.IsFalse(rolling.LaunchControlActive);

            // A full launch hooks up and hands over to the locked drive without ever exceeding the redline.
            var sim = new LongitudinalSimulator(t3);
            sim.Reset(0f);
            float maxRpm = 0f;
            while (sim.Time < 6f) { sim.Step(1f, 0f, 0f); maxRpm = MathUtil.Max(maxRpm, sim.Rpm); }
            Assert.Greater(sim.Speed, 20f, "the bike is well under way after six seconds");
            Assert.LessOrEqual(maxRpm, t3.redlineRpm * 1.03f);
        }

        [Test]
        public void SofterLimiter_StartsCuttingNoEarlierThanStock_AndReachesTheFullCutLater()
        {
            var stock = Stock();
            var t3 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Ecu, 3);
            float band = EngineModel.Settings.Default.LimiterSoftBandRpm;
            float stockStart = stock.redlineRpm - band;
            float t3Start = t3.redlineRpm - band * t3.limiterSoftBandScale;
            foreach (var id in BikeCatalog.Ids)
            {
                var s = UpgradeCatalog.ApplyOne(BikeCatalog.Get(id), UpgradeCategory.Ecu, 3);
                Assert.GreaterOrEqual(s.redlineRpm - band * s.limiterSoftBandScale, s.redlineRpm * EngineModel.Settings.Default.UpshiftRpmFraction - 1f, id + ": the cut never starts below the automatic upshift");
                Assert.Greater(s.limiterSoftBandScale, 1.2f, id + ": and the limiter is still softer");
            }
            Assert.GreaterOrEqual(t3Start, stockStart - 1f, "the wider band starts no lower than the stock limiter");
            Assert.Greater(t3.redlineRpm, stock.redlineRpm);
        }

        [Test]
        public void TierDescriptions_NameThePhysicalEffects()
        {
            StringAssert.Contains("Throttle map sharpness 1.0", UpgradeCatalog.TierDescription(UpgradeCategory.Ecu, 1));
            StringAssert.Contains("Quickshifter", UpgradeCatalog.TierDescription(UpgradeCategory.Ecu, 2));
            string t3 = UpgradeCatalog.TierDescription(UpgradeCategory.Ecu, 3);
            StringAssert.Contains("Launch control", t3);
            StringAssert.Contains("traction control", t3);
            StringAssert.Contains("15 %", t3);
            Assert.AreEqual("Launch & traction control", UpgradeCatalog.TierName(UpgradeCategory.Ecu, 3));
        }
    }
}
