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
    }
}
