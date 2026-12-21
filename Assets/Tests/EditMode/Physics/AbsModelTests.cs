using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Physics
{
    public class AbsModelTests
    {
        const float Dt = 0.01f;

        [Test]
        public void ZeroStrength_NeverIntervenes()
        {
            var abs = new AbsModel();
            for (int i = 0; i < 200; i++) Assert.AreEqual(1f, abs.Step(0.9f, 20f, true, 0f, Dt), 1e-6f);
        }

        [TestCase(1f)]
        [TestCase(0.6f)]
        [TestCase(0.3f)]
        public void HighSlip_ReleasesAllTheWay_WhateverTheStrength_ThenReapplies(float strength)
        {
            var abs = new AbsModel();
            for (int i = 0; i < 50; i++) abs.Step(0.5f, 20f, true, strength, Dt);
            Assert.IsTrue(abs.IsReleasing);
            Assert.AreEqual(0f, abs.BrakeFraction, 1e-6f, "the lever torque is a ceiling, never a floor: a locked wheel is let go completely");
            float prev = abs.BrakeFraction;
            for (int i = 0; i < 150; i++)
            {
                float f = abs.Step(0.02f, 20f, true, strength, Dt);
                Assert.GreaterOrEqual(f, prev - 1e-6f, "re-applies monotonically");
                prev = f;
            }
            Assert.AreEqual(1f, abs.BrakeFraction, 1e-4f);
            Assert.IsFalse(abs.IsReleasing);
            Assert.AreEqual(1f, abs.LockFraction, 1e-6f, "the whole lever fits the grip again: the remembered lock level is cleared");
        }

        [Test]
        public void Strength_IsHowEarlyAndHowFastTheSystemReacts()
        {
            var cfg = AbsModel.Settings.Default;
            var abs = new AbsModel();
            Assert.AreEqual(cfg.ReleaseSlip, abs.ReleaseSlipFor(1f), 1e-6f);
            Assert.AreEqual(0.12f, cfg.ReleaseSlip, 1e-6f, "design: keep the slip below 12 %");
            Assert.AreEqual(cfg.WeakReleaseSlip, abs.ReleaseSlipFor(0f), 1e-6f);
            Assert.Greater(abs.ReleaseSlipFor(0.5f), abs.ReleaseSlipFor(0.7f));
            float between = 0.5f * (abs.ReleaseSlipFor(1f) + abs.ReleaseSlipFor(0.5f));
            var strong = new AbsModel(); var weak = new AbsModel();
            strong.Step(between, 20f, true, 1f, Dt);
            weak.Step(between, 20f, true, 0.5f, Dt);
            Assert.IsTrue(strong.IsReleasing, "the strong system already releases at this slip");
            Assert.IsFalse(weak.IsReleasing, "the weak one lets more slip build first");
            strong.Reset(); weak.Reset();
            strong.Step(0.6f, 20f, true, 1f, Dt);
            weak.Step(0.6f, 20f, true, 0.3f, Dt);
            Assert.Less(strong.BrakeFraction, weak.BrakeFraction, "and it lets go faster");
        }

        [Test]
        public void Reapply_ComesBackQuicklyToJustBelowTheLockLevel_ThenSlowly()
        {
            var cfg = AbsModel.Settings.Default;
            var abs = new AbsModel();
            for (int i = 0; i < 3; i++) abs.Step(0.5f, 20f, true, 1f, Dt);       // locks at the full lever
            Assert.AreEqual(1f, abs.LockFraction, 1e-6f);
            for (int i = 0; i < 10; i++) abs.Step(0.5f, 20f, true, 1f, Dt);
            Assert.AreEqual(0f, abs.BrakeFraction, 1e-6f);
            int stepsToHold = 0;
            while (abs.BrakeFraction < cfg.HoldFraction - 1e-4f && stepsToHold < 500) { abs.Step(0.02f, 20f, true, 1f, Dt); stepsToHold++; }
            Assert.AreEqual(cfg.HoldFraction, abs.BrakeFraction, 1e-4f);
            Assert.LessOrEqual(stepsToHold * Dt, cfg.HoldFraction / cfg.ReapplyRate + 2f * Dt, "fast up to the hold level");
            float before = abs.BrakeFraction;
            abs.Step(0.02f, 20f, true, 1f, Dt);
            Assert.AreEqual(cfg.SlowReapplyRate * Dt, abs.BrakeFraction - before, 1e-5f, "slow beyond it");
            // A second lock at 0.95 lowers the remembered level.
            while (abs.BrakeFraction < 0.95f) abs.Step(0.02f, 20f, true, 1f, Dt);
            abs.Step(0.5f, 20f, true, 1f, Dt);
            Assert.AreEqual(0.95f, abs.LockFraction, 0.011f);
        }

        [Test]
        public void Releasing_HoldsWhatIsLeftOnceTheWheelIsSpinningBackUp()
        {
            var abs = new AbsModel();
            abs.Step(0.3f, 20f, true, 1f, Dt);                 // slip past the threshold: the first dump
            float low = abs.BrakeFraction;
            Assert.That(low, Is.InRange(0.05f, 0.95f), "partly released after one step");
            abs.Step(0.25f, 20f, true, 1f, Dt);                // recovering but still above the re-apply slip
            Assert.IsTrue(abs.IsReleasing);
            Assert.AreEqual(low, abs.BrakeFraction, 1e-6f, "held, not released further");
            abs.Step(0.25f, 20f, true, 1f, Dt);                // stalled at that slip: dump again
            Assert.Less(abs.BrakeFraction, low);
            var locked = new AbsModel();
            for (int i = 0; i < 10; i++) locked.Step(1f, 20f, true, 1f, Dt);
            Assert.AreEqual(0f, locked.BrakeFraction, 1e-6f, "a wheel that stays locked is released completely");
        }

        [Test]
        public void Hysteresis_StaysReleasedBetweenThresholds()
        {
            var abs = new AbsModel();
            for (int i = 0; i < 20; i++) abs.Step(0.5f, 20f, true, 1f, Dt);
            Assert.IsTrue(abs.IsReleasing);
            abs.Step(0.09f, 20f, true, 1f, Dt);   // between reapply (0.06) and release (0.12)
            Assert.IsTrue(abs.IsReleasing);
            abs.Step(0.04f, 20f, true, 1f, Dt);
            Assert.IsFalse(abs.IsReleasing);
        }

        [Test]
        public void BelowMinSpeedOrAirborne_FullBrakeIsRestored()
        {
            var abs = new AbsModel();
            for (int i = 0; i < 20; i++) abs.Step(0.5f, 20f, true, 1f, Dt);
            Assert.Less(abs.BrakeFraction, 0.5f);
            for (int i = 0; i < 100; i++) abs.Step(0.5f, 1f, true, 1f, Dt);
            Assert.AreEqual(1f, abs.BrakeFraction, 1e-4f, "ABS is off at walking pace so the bike can stop");
            for (int i = 0; i < 20; i++) abs.Step(0.5f, 20f, true, 1f, Dt);
            for (int i = 0; i < 100; i++) abs.Step(0.5f, 20f, false, 1f, Dt);
            Assert.AreEqual(1f, abs.BrakeFraction, 1e-4f, "no modulation while the wheel is in the air");
        }

        [Test]
        public void Output_AlwaysWithinZeroOne()
        {
            var abs = new AbsModel();
            var rng = new System.Random(7);
            for (int i = 0; i < 5000; i++)
            {
                float f = abs.Step((float)rng.NextDouble(), (float)rng.NextDouble() * 40f, rng.Next(4) != 0, (float)rng.NextDouble(), Dt);
                Assert.GreaterOrEqual(f, 0f);
                Assert.LessOrEqual(f, 1f);
            }
        }
        /// <summary>
        /// One braked wheel on a bike: the wheel's own inertia, the tyre force from the friction curve at the wheel's slip,
        /// the load from the weight transfer of the deceleration, and the ABS sampled at the 100 Hz physics step with the
        /// wheel integrated in 12 sub-steps (the WheelCollider's). Returns the stopping distance from 100 km/h.
        /// </summary>
        static float BrakeOneWheel(BikeSpec spec, bool rear, float wetness, float surfaceGrip, bool warm, float strengthScale, out float longestLockS, out float meanUtilisation, out int recoveries)
        {
            var tyre = new TireModel(spec);
            if (warm) tyre.SetWarmup01(1f);
            var weight = new WeightTransferModel(spec);
            var abs = new AbsModel();
            float r = spec.wheelRadiusM, m = spec.TotalMassKg;
            float wheelInertia = 0.5f * (rear ? spec.rearWheelMassKg : spec.frontWheelMassKg) * r * r;
            float brakeTorque = rear ? spec.rearBrakeTorqueNm : spec.frontBrakeTorqueNm;
            float strength = spec.absStrength * strengthScale;
            float v = Units.KmhToMs(100f), w = v / r, x = 0f, accel = 0f;
            float lockS = 0f, utilisationSum = 0f;
            int n = 0;
            bool wasAbove = false;
            longestLockS = 0f; recoveries = 0;
            const int Sub = 12;
            while (v > 3f && n < 4000)
            {
                float slip = (v - w * r) / v;
                float fraction = abs.Step(slip, v, true, strength, Dt);
                if (slip >= abs.ReleaseSlipFor(strength)) wasAbove = true;
                else if (wasAbove && slip <= abs.Config.ReapplySlip) { wasAbove = false; recoveries++; }
                var loads = weight.Compute(new WeightTransferModel.Input { LongitudinalAccel = accel, SpeedMs = v });
                float load = rear ? loads.RearLoadN : loads.FrontLoadN;
                var grip = tyre.Evaluate(load, rear ? tyre.RearReferenceLoadN : tyre.FrontReferenceLoadN, 0f, wetness, surfaceGrip, 1f, 0f, 0f);
                float forceSum = 0f;
                for (int k = 0; k < Sub; k++)
                {
                    float h = Dt / Sub;
                    slip = (v - w * r) / v;
                    float force = grip.Forward.Evaluate(slip) * load;
                    w = MathUtil.Clamp(w + (force * r - brakeTorque * fraction) / wheelInertia * h, 0f, v / r);
                    v -= force / m * h;
                    x += v * h;
                    forceSum += force;
                }
                accel = -(forceSum / Sub) / m;
                if ((v - w * r) / v > 0.5f) { lockS += Dt; if (lockS > longestLockS) longestLockS = lockS; } else lockS = 0f;
                utilisationSum += (forceSum / Sub) / (grip.Mu * load + 1e-3f);
                n++;
            }
            meanUtilisation = utilisationSum / MathUtil.Max(1, n);
            Assert.Less(n, 4000, "the bike must stop");
            return x;
        }

        [Test]
        public void FullBrake_OnAnySurface_TheWheelAlwaysRecovers_EveryCatalogBike()
        {
            // Wet, wet paint and cold tyres are where the old floor of (1 - absStrength) x lever torque exceeded the grip and
            // pinned the wheel locked. Full lever from 100 km/h, front and rear.
            foreach (var id in BikeCatalog.Ids)
            {
                var spec = BikeCatalog.Get(id);
                foreach (var (wetness, surface, warm, name) in new[] { (0f, 1f, true, "dry warm"), (0f, 1f, false, "dry cold"), (1f, 1f, false, "wet"), (1f, 0.55f, false, "wet paint") })
                {
                    foreach (bool rear in new[] { false, true })
                    {
                        BrakeOneWheel(spec, rear, wetness, surface, warm, rear ? 0.6f : 1f, out float lockS, out float utilisation, out int recoveries);
                        string what = $"{id} {(rear ? "rear" : "front")} {name}";
                        Assert.Less(lockS, 0.25f, what + ": the wheel must never stay locked");
                        Assert.Greater(recoveries, 2, what + ": the slip must come back below the re-apply threshold, again and again");
                        Assert.Greater(utilisation, 0.55f, what + ": and the cycle still uses most of the grip");
                    }
                }
            }
        }

        [Test]
        public void WithoutAbs_TheSameBrakeLocksTheWheel()
        {
            var spec = BikeCatalog.Get(BikeCatalog.Raiton1000R);
            BrakeOneWheel(spec, false, 1f, 1f, false, 0f, out float lockS, out _, out int recoveries);
            Assert.Greater(lockS, 1f, "no ABS on a wet road: the front locks and stays locked (the model's reason to exist)");
            Assert.AreEqual(0, recoveries);
        }
    }
}
