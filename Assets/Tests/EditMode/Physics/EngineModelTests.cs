using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Physics
{
    public class EngineModelTests
    {
        const float Dt = 0.01f;

        static BikeSpec Spec() => new BikeSpec();

        [TestCase(1, 20f)]
        [TestCase(3, 40f)]
        [TestCase(6, 70f)]
        public void Rpm_TracksWheelSpeedInGear(int gear, float speedMs)
        {
            var spec = Spec();
            var e = new EngineModel(spec) { Automatic = false };
            e.ResetToSpeed(speedMs);
            // manual: force the requested gear (bounded: a refused shift must not hang the test)
            for (int k = 0; k < 8 && e.Gear < gear; k++) e.Step(0.3f, 0f, true, false, speedMs / spec.wheelRadiusM, true, Dt);
            for (int k = 0; k < 8 && e.Gear > gear; k++) e.Step(0.3f, 0f, false, true, speedMs / spec.wheelRadiusM, true, Dt);
            for (int i = 0; i < 100; i++) e.Step(0.3f, 0f, false, false, speedMs / spec.wheelRadiusM, true, Dt);
            Assert.AreEqual(gear, e.Gear);
            Assert.IsTrue(e.ClutchLocked, "clutch should lock at speed");
            Assert.AreEqual(spec.GroundSpeedToRpm(speedMs, gear), e.Rpm, 1f);
        }

        [Test]
        public void Automatic_ShiftsThroughEveryGearFromStandstillToTopSpeed()
        {
            var spec = Spec();
            var sim = new LongitudinalSimulator(spec);
            sim.Reset(0f);
            int lastGear = sim.Gear;
            int shifts = 0;
            Assert.AreEqual(1, lastGear);
            while (sim.Time < 60f)
            {
                sim.Step(1f, 0f, 0f);
                if (sim.Gear != lastGear)
                {
                    Assert.AreEqual(lastGear + 1, sim.Gear, "gears must go up one at a time at t=" + sim.Time);
                    Assert.Greater(sim.Rpm, spec.redlineRpm * 0.5f, "upshift should happen near the top of the rev range");
                    lastGear = sim.Gear;
                    shifts++;
                }
                if (sim.Time > 20f && sim.Accel < 0.005f) break;
            }
            Assert.AreEqual(spec.GearCount, lastGear, "should reach top gear");
            Assert.AreEqual(spec.GearCount - 1, shifts);
            Assert.Greater(sim.Speed * 3.6f, 285f);
        }

        [Test]
        public void RevLimiter_CapsRpmWhenFreeRevving()
        {
            var spec = Spec();
            var e = new EngineModel(spec);
            float maxRpm = 0f;
            for (int i = 0; i < 400; i++)
            {
                e.Step(1f, 1f, false, false, 0f, true, Dt);   // clutch pulled
                if (e.Rpm > maxRpm) maxRpm = e.Rpm;
            }
            Assert.LessOrEqual(maxRpm, spec.redlineRpm * 1.03f);
            Assert.GreaterOrEqual(maxRpm, spec.redlineRpm - e.Config.LimiterSoftBandRpm - 50f, "engine should reach the limiter band");
            Assert.Greater(e.RevLimiterCut, 0f);
        }

        [Test]
        public void RevLimiter_CutsTorqueAboveRedlineWhenWheelDriven()
        {
            var spec = Spec();
            var e = new EngineModel(spec) { Automatic = false };   // the automatic box would shift away from the redline
            e.ResetToSpeed(30f);
            float wheelRadS = spec.redlineRpm * 1.02f / spec.OverallRatio(e.Gear) * Units.RpmToRadS;
            for (int i = 0; i < 50; i++) e.Step(1f, 0f, false, false, wheelRadS, true, Dt);
            Assert.AreEqual(1f, e.RevLimiterCut, 1e-3f);
            Assert.LessOrEqual(e.DriveTorqueNm, 0f, "only engine braking above redline");
        }

        [Test]
        public void ClosedThrottle_ProducesEngineBraking_OpenThrottle_Drives()
        {
            var spec = Spec();
            var e = new EngineModel(spec);
            e.ResetToSpeed(25f);
            float wheelRadS = 25f / spec.wheelRadiusM;
            for (int i = 0; i < 20; i++) e.Step(0f, 0f, false, false, wheelRadS, true, Dt);
            Assert.Less(e.DriveTorqueNm, 0f);
            Assert.Less(e.EngineTorqueNm, 0f);
            for (int i = 0; i < 20; i++) e.Step(1f, 0f, false, false, wheelRadS, true, Dt);
            Assert.Greater(e.DriveTorqueNm, 0f);
            Assert.Greater(e.ThrottleApplied, 0.9f);
        }

        [Test]
        public void WheelPower_NeverExceedsPeakPowerTimesEfficiency()
        {
            var spec = Spec();
            float limit = spec.PeakPowerWatts * spec.drivelineEfficiency * 1.05f;
            var e = new EngineModel(spec) { Automatic = false };
            for (int gear = 1; gear <= spec.GearCount; gear++)
            {
                for (float speed = 0f; speed < 95f; speed += 1.5f)
                {
                    float wheelRadS = speed / spec.wheelRadiusM;
                    e.ResetToSpeed(speed);
                    for (int k = 0; k < 8 && e.Gear < gear; k++) e.Step(0f, 0f, true, false, wheelRadS, true, Dt);
                    for (int k = 0; k < 8 && e.Gear > gear; k++) e.Step(0f, 0f, false, true, wheelRadS, true, Dt);
                    if (e.Gear != gear) continue; // downshift refused (would over-rev)
                    for (int i = 0; i < 150; i++)
                    {
                        e.Step(1f, 0f, false, false, wheelRadS, true, Dt);
                        float power = e.DriveTorqueNm * wheelRadS;
                        Assert.LessOrEqual(power, limit, $"gear {gear} speed {speed} step {i} rpm {e.Rpm}");
                    }
                }
            }
        }

        [Test]
        public void Idle_NeverStalls_AtStandstillOrWithClutch()
        {
            var spec = Spec();
            var e = new EngineModel(spec);
            for (int i = 0; i < 1000; i++)
            {
                float throttle = (i / 100) % 2 == 0 ? 0f : 1f;    // blips
                e.Step(throttle, 0f, false, false, 0f, true, Dt);
                Assert.GreaterOrEqual(e.Rpm, spec.idleRpm * 0.8f, "step " + i);
                Assert.IsFalse(float.IsNaN(e.Rpm));
            }
            for (int i = 0; i < 300; i++) e.Step(0f, 0f, false, false, 0f, true, Dt);
            Assert.AreEqual(spec.idleRpm, e.Rpm, 60f);
            Assert.AreEqual(0f, e.DriveTorqueNm, 1e-3f, "no creep at idle");
        }

        [Test]
        public void Launch_FromStandstill_AcceleratesAndLocksClutch()
        {
            var spec = Spec();
            var e = new EngineModel(spec);
            float wheelRadS = 0f;
            float inertiaAtWheel = spec.TotalMassKg * spec.wheelRadiusM * spec.wheelRadiusM;   // bike mass seen at the wheel
            bool everSlipping = false;
            for (int i = 0; i < 300; i++)
            {
                e.Step(1f, 0f, false, false, wheelRadS, true, Dt);
                if (!e.ClutchLocked && e.DriveTorqueNm > 0f) everSlipping = true;
                if (i < 299) wheelRadS += e.DriveTorqueNm / inertiaAtWheel * Dt;
            }
            float speed = wheelRadS * spec.wheelRadiusM;
            Assert.IsTrue(everSlipping, "the clutch must slip during the launch");
            Assert.IsTrue(e.ClutchLocked, "clutch should lock once rolling");
            Assert.Greater(speed, 8f, "should be moving briskly after 3 s");
            Assert.AreEqual(spec.WheelRadSToRpm(wheelRadS, e.Gear), e.Rpm, 1f);
        }

        [Test]
        public void Manual_ShiftInputsChangeGear_AndOverrevDownshiftIsRefused()
        {
            var spec = Spec();
            var e = new EngineModel(spec) { Automatic = false };
            e.ResetToSpeed(0f);
            Assert.AreEqual(1, e.Gear);
            e.Step(0f, 0f, true, false, 0f, true, Dt);
            Assert.AreEqual(2, e.Gear);
            Assert.IsTrue(e.IsShifting);
            Assert.AreEqual(1f, e.LastShiftDirection);
            for (int i = 0; i < 20; i++) e.Step(0f, 0f, false, false, 0f, true, Dt);
            Assert.IsFalse(e.IsShifting);
            e.Step(0f, 0f, false, true, 0f, true, Dt);
            Assert.AreEqual(1, e.Gear);
            // Neutral only at standstill
            e.Step(0f, 0f, false, true, 0f, true, Dt);
            Assert.AreEqual(0, e.Gear);
            e.Step(0f, 0f, true, false, 0f, true, Dt);
            Assert.AreEqual(1, e.Gear);
            e.Step(0f, 0f, false, true, 10f / spec.wheelRadiusM, true, Dt);
            Assert.AreEqual(1, e.Gear, "neutral is refused while moving");

            // Over-rev protection: top gear near top speed, a downshift would exceed 1.05 x redline
            float overSpeed = spec.redlineRpm * 1.06f / spec.OverallRatio(spec.GearCount - 1) * Units.RpmToRadS * spec.wheelRadiusM;
            e.ResetToSpeed(overSpeed);
            Assert.AreEqual(spec.GearCount, e.Gear);
            float wheelRadS = overSpeed / spec.wheelRadiusM;
            e.Step(0f, 0f, false, true, wheelRadS, true, Dt);
            Assert.AreEqual(spec.GearCount, e.Gear, "downshift refused: it would over-rev the engine");
            // ...but a downshift that stays below the limit is accepted
            float okSpeed = spec.redlineRpm * 0.9f / spec.OverallRatio(spec.GearCount - 1) * Units.RpmToRadS * spec.wheelRadiusM;
            e.ResetToSpeed(okSpeed);
            e.Step(0f, 0f, false, true, okSpeed / spec.wheelRadiusM, true, Dt);
            Assert.AreEqual(e.Gear, spec.GearCount - 1);
        }

        [Test]
        public void ResetToSpeed_PicksGearBelowRedline()
        {
            var spec = Spec();
            var e = new EngineModel(spec);
            foreach (float v in new[] { 0f, 5f, 15f, 30f, 50f, 75f })
            {
                e.ResetToSpeed(v);
                Assert.GreaterOrEqual(e.Gear, 1);
                float rpm = spec.GroundSpeedToRpm(v, e.Gear);
                if (e.Gear < spec.GearCount) Assert.LessOrEqual(rpm, spec.redlineRpm * 0.8f + 1f, "speed " + v);
                else Assert.LessOrEqual(rpm, spec.redlineRpm * 1.03f, "top gear near top speed may sit above 80%");
                if (e.Gear > 1) Assert.Greater(spec.GroundSpeedToRpm(v, e.Gear - 1), spec.redlineRpm * 0.8f, "lowest gear that fits is chosen");
                if (v > 3f) { Assert.IsTrue(e.ClutchLocked); Assert.AreEqual(rpm, e.Rpm, 1f); }
                else Assert.AreEqual(spec.idleRpm, e.Rpm, 1f, "idling at standstill");
            }
        }

        [Test]
        public void Airborne_RpmIntegratesWithInertiaAndStaysBounded()
        {
            var spec = Spec();
            var e = new EngineModel(spec);
            e.ResetToSpeed(20f);
            float wheelRadS = 20f / spec.wheelRadiusM;
            float wheelInertia = 0.5f * spec.rearWheelMassKg * spec.wheelRadiusM * spec.wheelRadiusM;   // free wheel in the air
            for (int i = 0; i < 200; i++)
            {
                e.Step(1f, 0f, false, false, wheelRadS, false, Dt);
                wheelRadS += e.DriveTorqueNm / wheelInertia * Dt;
                Assert.IsFalse(e.ClutchLocked, "clutch unlocks while the rear wheel is in the air");
                Assert.LessOrEqual(e.Rpm, spec.redlineRpm * 1.03f);
                Assert.IsFalse(float.IsNaN(e.Rpm));
            }
            Assert.Greater(e.Rpm, spec.redlineRpm * 0.9f, "the free rear wheel is spun up to the limiter");
            Assert.AreEqual(e.Rpm, spec.WheelRadSToRpm(wheelRadS, e.Gear), spec.redlineRpm * 0.05f, "the wheel follows the engine through the slipping clutch");
        }

        [Test]
        public void Quickshifter_ZeroCutsTorqueDuringShift()
        {
            var spec = Spec();
            spec.quickshifter = 0f;
            var e = new EngineModel(spec) { Automatic = false };
            e.ResetToSpeed(20f);
            float wheelRadS = 20f / spec.wheelRadiusM;
            for (int i = 0; i < 20; i++) e.Step(1f, 0f, false, false, wheelRadS, true, Dt);
            Assert.Greater(e.DriveTorqueNm, 0f);
            e.Step(1f, 0f, true, false, wheelRadS, true, Dt);
            Assert.IsTrue(e.IsShifting);
            Assert.AreEqual(0f, e.DriveTorqueNm, 1e-3f);
            for (int i = 0; i < 30; i++) e.Step(1f, 0f, false, false, wheelRadS, true, Dt);
            Assert.Greater(e.DriveTorqueNm, 0f, "torque returns after the shift");
        }
        // ------------------------------------------------------------------ shift cut (design §6.7)

        /// <summary>Puts a manual-box engine in a gear at a wheel speed, clutch locked, at the given throttle.</summary>
        static EngineModel InGear(BikeSpec spec, int gear, float wheelRadS, float throttle)
        {
            var e = new EngineModel(spec) { Automatic = false };
            e.ResetToSpeed(wheelRadS * spec.wheelRadiusM);
            for (int k = 0; k < 8 && e.Gear < gear; k++) e.Step(throttle, 0f, true, false, wheelRadS, true, Dt);
            for (int k = 0; k < 8 && e.Gear > gear; k++) e.Step(throttle, 0f, false, true, wheelRadS, true, Dt);
            for (int k = 0; k < 60; k++) e.Step(throttle, 0f, false, false, wheelRadS, true, Dt);
            Assert.AreEqual(gear, e.Gear);
            Assert.IsTrue(e.ClutchLocked);
            return e;
        }

        [Test]
        public void Upshift_WithoutQuickshifter_CutsTheIgnition_MatchesTheRevs_AndReengagesWithoutASurge()
        {
            foreach (var id in BikeCatalog.Ids)
            {
                var spec = BikeCatalog.Get(id);
                if (spec.quickshifter >= 1f) continue;                 // vespo, kestrel (0) and strada (0.5)
                float wheelRadS = spec.redlineRpm * 0.93f / spec.OverallRatio(1) * Units.RpmToRadS;
                var e = InGear(spec, 1, wheelRadS, 1f);
                float rpmBefore = e.Rpm;
                float lockedSecond = spec.EngineTorque(spec.WheelRadSToRpm(wheelRadS, 2), spec.MapThrottle(1f)) * spec.OverallRatio(2) * spec.drivelineEfficiency;
                float peak = 0f, maxRpm = 0f;
                e.Step(1f, 0f, true, false, wheelRadS, true, Dt);
                Assert.IsTrue(e.ShiftCutActive, id);
                int cutSteps = 0;
                for (int k = 0; k < 80; k++)
                {
                    if (e.IsShifting)
                    {
                        cutSteps++;
                        Assert.LessOrEqual(e.ThrottleApplied, spec.quickshifter + 1e-4f, id + ": ignition cut to the quickshifter fraction");
                        Assert.LessOrEqual(e.DriveTorqueNm, spec.quickshifter * lockedSecond * 1.3f + 1e-3f, id + ": only that fraction of the torque passes");
                    }
                    peak = MathUtil.Max(peak, e.DriveTorqueNm);
                    maxRpm = MathUtil.Max(maxRpm, e.Rpm);
                    e.Step(1f, 0f, false, false, wheelRadS, true, Dt);
                }
                Assert.Greater(cutSteps, 5, id);
                Assert.LessOrEqual(maxRpm, rpmBefore + 1f, id + ": the engine does not flare into the limiter with the clutch open");
                Assert.LessOrEqual(peak, lockedSecond * 1.1f, id + ": drive after the shift is the locked full-throttle torque of the new gear, not a clutch dump (" + peak + " vs " + lockedSecond + ")");
                Assert.IsTrue(e.ClutchLocked, id + ": re-locked");
                Assert.AreEqual(spec.WheelRadSToRpm(wheelRadS, 2), e.Rpm, 1f, id);
                Assert.AreEqual(lockedSecond, e.DriveTorqueNm, lockedSecond * 0.02f, id + ": full drive is back");
            }
        }

        [Test]
        public void Downshift_WithoutQuickshifter_IsRevMatched_NoBackTorqueKickAtTheRearWheel()
        {
            foreach (var id in BikeCatalog.Ids)
            {
                var spec = BikeCatalog.Get(id);
                if (spec.quickshifter >= 1f) continue;
                float wheelRadS = Units.KmhToMs(55f) / spec.wheelRadiusM;
                var e = InGear(spec, 2, wheelRadS, 0f);
                float engineBrakingFirst = spec.engineBrakingNm * spec.OverallRatio(1) * spec.drivelineEfficiency;   // the most a locked engine can hold back
                float worst = 0f;
                e.Step(0f, 0f, false, true, wheelRadS, true, Dt);
                for (int k = 0; k < 80; k++)
                {
                    worst = MathUtil.Min(worst, e.DriveTorqueNm);
                    e.Step(0f, 0f, false, false, wheelRadS, true, Dt);
                }
                Assert.AreEqual(1, e.Gear, id);
                Assert.IsTrue(e.ClutchLocked, id);
                Assert.GreaterOrEqual(worst, -engineBrakingFirst * 1.05f, id + ": back-torque never exceeds the engine braking of the new gear (" + worst + " Nm); the old clutch dump was several times the rear tyre's grip");
                Assert.Less(e.DriveTorqueNm, 0f, id + ": engine braking in first afterwards");
                Assert.AreEqual(spec.WheelRadSToRpm(wheelRadS, 1), e.Rpm, 1f, id + ": the blip brought the revs up to the lower gear");
            }
        }

        [Test]
        public void PartialQuickshifter_PassesItsFractionDuringTheShift_FullOneNeverCuts()
        {
            var half = Spec(); half.quickshifter = 0.5f;
            float wheelRadS = 30f / half.wheelRadiusM;
            var e = InGear(half, 2, wheelRadS, 1f);
            e.Step(1f, 0f, true, false, wheelRadS, true, Dt);
            Assert.IsTrue(e.ShiftCutActive);
            Assert.AreEqual(0.5f, e.ClutchEngagement, 1e-4f);
            Assert.AreEqual(0.5f * e.EngineTorqueNm * half.OverallRatio(3) * half.drivelineEfficiency, e.DriveTorqueNm, 1e-2f);
            Assert.Greater(e.DriveTorqueNm, 0f);

            var full = Spec();                                           // quickshifter 1
            var q = InGear(full, 2, wheelRadS, 1f);
            q.Step(1f, 0f, true, false, wheelRadS, true, Dt);
            Assert.IsTrue(q.IsShifting);
            Assert.IsFalse(q.ShiftCutActive, "a full quickshifter needs no cut");
            Assert.IsTrue(q.ClutchLocked);
            Assert.Greater(q.ThrottleApplied, 0.9f);

            var lever = Spec(); lever.quickshifter = 0f;
            var c = InGear(lever, 2, wheelRadS, 1f);
            c.Step(1f, 1f, true, false, wheelRadS, true, Dt);
            Assert.IsFalse(c.ShiftCutActive, "with the lever pulled the rider is in charge: the engine free-revs");
            Assert.AreEqual(0f, c.DriveTorqueNm, 1e-3f);
        }

        // ------------------------------------------------------------------ driveline inertia and the automatic box

        [Test]
        public void ReflectedInertia_IsEngineInertiaTimesRatioSquared_OnlyWhileTheClutchIsLocked()
        {
            var spec = Spec();
            for (int gear = 1; gear <= spec.GearCount; gear++)
            {
                float wheelRadS = spec.redlineRpm * 0.5f / spec.OverallRatio(gear) * Units.RpmToRadS;
                var e = InGear(spec, gear, wheelRadS, 0.3f);
                float ratio = spec.OverallRatio(gear);
                Assert.AreEqual(spec.engineInertia * ratio * ratio, e.ReflectedInertiaKgM2, 1e-3f, "gear " + gear);
            }
            float bareWheel = 0.5f * spec.rearWheelMassKg * spec.wheelRadiusM * spec.wheelRadiusM;
            var first = InGear(spec, 1, 60f, 0.3f);
            Assert.Greater(first.ReflectedInertiaKgM2, 10f * bareWheel, "in first gear the engine dominates the wheel's inertia: without it wheelspin builds an order of magnitude too fast");
            first.Step(0.3f, 1f, false, false, 60f, true, Dt);           // clutch pulled
            Assert.IsFalse(first.ClutchLocked);
            Assert.AreEqual(0f, first.ReflectedInertiaKgM2, 1e-6f, "an open clutch disconnects the engine");
            var launch = new EngineModel(spec);
            launch.Step(1f, 0f, false, false, 0f, true, Dt);
            Assert.AreEqual(0f, launch.ReflectedInertiaKgM2, 1e-6f, "a slipping launch clutch too");
            var air = InGear(spec, 2, 60f, 0.3f);
            air.Step(0.3f, 0f, false, false, 60f, false, Dt);
            Assert.AreEqual(0f, air.ReflectedInertiaKgM2, 1e-6f, "and a rear wheel in the air");
        }

        [Test]
        public void LaunchControl_BitesHigher_OnlyOnceTheRevsHaveReachedTheLaunchRpm()
        {
            var plain = new BikeSpec();
            var spec = new BikeSpec { launchControlRpm = 9000f };
            float Capacity(EngineModel e, float throttle, float clutch) { e.Step(throttle, clutch, false, false, 0f, true, Dt); return e.ClutchEngagement; }

            // From idle with the lever out: the same clutch as a bike without launch control, step for step.
            var a = new EngineModel(plain); var b = new EngineModel(spec);
            for (int i = 0; i < 40; i++) Assert.AreEqual(Capacity(a, 1f, 0f), Capacity(b, 1f, 0f), 1e-5f, "step " + i);
            Assert.IsTrue(b.LaunchControlActive);

            // Staged: the revs wait at the launch rpm, and when the lever comes out they stay up there instead of being pulled down to the bite point.
            var staged = new EngineModel(spec);
            for (int i = 0; i < 200; i++) staged.Step(1f, 1f, false, false, 0f, true, Dt);
            Assert.That(staged.Rpm, Is.InRange(9000f - 700f, 9001f));
            for (int i = 0; i < 40; i++) staged.Step(1f, 0f, false, false, 0f, true, Dt);
            Assert.Greater(staged.Rpm, spec.idleRpm * staged.Config.ClutchFullIdleMultiple + 1000f, "far above the ordinary bite");
            Assert.Greater(staged.DriveTorqueNm, 0f);

            // Easing the throttle lets go of it: the next launch from idle is an ordinary one again.
            for (int i = 0; i < 600; i++) staged.Step(0f, 0f, false, false, 0f, true, Dt);
            Assert.IsFalse(staged.LaunchControlActive);
            Assert.Less(staged.Rpm, 3000f);
            float first = Capacity(staged, 1f, 0f);
            for (int i = 0; i < 60; i++) staged.Step(1f, 0f, false, false, 0f, true, Dt);
            Assert.Less(staged.Rpm, spec.idleRpm * staged.Config.ClutchFullIdleMultiple + 500f, "the ordinary bite holds the revs down (" + first + ")");
        }

        [Test]
        public void AutomaticUpshift_IsNeverInsideTheSoftLimiterBand()
        {
            // A band wider than the 5 % above the upshift point used to take the drive away before the box shifted.
            foreach (float scale in new[] { 1f, 2f, 4f, 8f })
            {
                var spec = new BikeSpec { limiterSoftBandScale = scale };
                var e = new EngineModel(spec);
                float bandStart = spec.redlineRpm - e.Config.LimiterSoftBandRpm * scale;
                float expected = MathUtil.Min(spec.redlineRpm * e.Config.UpshiftRpmFraction, bandStart);
                float RadS(float rpm) => rpm / spec.OverallRatio(1) * Units.RpmToRadS;
                for (int i = 0; i < 100; i++) e.Step(1f, 0f, false, false, RadS(expected - 100f), true, Dt);
                Assert.AreEqual(1, e.Gear, "below the upshift point, band x" + scale);
                Assert.AreEqual(0f, e.RevLimiterCut, 1e-6f);
                float cut = 0f;
                for (int i = 0; i < 100 && e.Gear == 1; i++) { cut = MathUtil.Max(cut, e.RevLimiterCut); e.Step(1f, 0f, false, false, RadS(expected + 10f), true, Dt); }
                Assert.AreEqual(2, e.Gear, "band x" + scale);
                Assert.Less(cut, 0.05f, "shifted before the limiter bit, band x" + scale);
            }
        }

        [Test]
        public void AutomaticUpshift_NeedsTheRpmToStayHigh_AOneSampleSpikeDoesNotChangeGear()
        {
            var spec = Spec();
            var e = new EngineModel(spec);
            float cruise = spec.redlineRpm * 0.7f / spec.OverallRatio(2) * Units.RpmToRadS;
            float spike = spec.redlineRpm * 0.97f / spec.OverallRatio(2) * Units.RpmToRadS;
            e.ResetToSpeed(cruise * spec.wheelRadiusM);
            int gear = e.Gear;
            for (int k = 0; k < 60; k++) e.Step(1f, 0f, false, false, spec.redlineRpm * 0.7f / spec.OverallRatio(gear) * Units.RpmToRadS, true, Dt);
            Assert.AreEqual(gear, e.Gear);
            float high = spec.redlineRpm * 0.97f / spec.OverallRatio(gear) * Units.RpmToRadS;
            float low = spec.redlineRpm * 0.7f / spec.OverallRatio(gear) * Units.RpmToRadS;
            for (int k = 0; k < 20; k++)
            {
                e.Step(1f, 0f, false, false, high, true, Dt);            // one sample above the threshold (a wheelspin spike)
                e.Step(1f, 0f, false, false, low, true, Dt);
                e.Step(1f, 0f, false, false, low, true, Dt);
            }
            Assert.AreEqual(gear, e.Gear, "isolated spikes never shift");
            int steps = 0;
            while (e.Gear == gear && steps < 50) { e.Step(1f, 0f, false, false, high, true, Dt); steps++; }
            Assert.AreEqual(gear + 1, e.Gear, "sustained rpm above the threshold does");
            Assert.That(steps * Dt, Is.InRange(e.Config.UpshiftDwellS - Dt, e.Config.UpshiftDwellS + 2f * Dt));
            Assert.Greater(spike, cruise);
        }
    }
}
