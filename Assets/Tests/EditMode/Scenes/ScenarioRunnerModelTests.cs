using System;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NUnit.Framework;

namespace NoHesi.Tests.Scenes
{
    /// <summary>
    /// Drives the scenario scripts with synthetic bike traces (simple kinematic plants) and checks the measured
    /// numbers, the phase logic, the inputs produced and the pass rules.
    /// </summary>
    public class ScenarioRunnerModelTests
    {
        const float Dt = 0.01f;

        static ScenarioTelemetry Grounded(float speed, float lean = 0f, float pitch = 0f, float distance = 0f) => new ScenarioTelemetry
        {
            SpeedMs = speed, LeanDeg = lean, PitchDeg = pitch, DistanceM = distance, FrontGrounded = true, BalancePointDeg = 47f
        };

        // ---------------------------------------------------------------- catalog

        [Test]
        public void Catalog_HasTwelveScenariosInEnumOrder()
        {
            Assert.AreEqual(12, ScenarioCatalog.Count);
            for (int i = 0; i < ScenarioCatalog.Count; i++)
            {
                Assert.AreEqual((ScenarioKind)i, ScenarioCatalog.All[i].Kind);
                Assert.IsFalse(string.IsNullOrEmpty(ScenarioCatalog.All[i].Name));
                Assert.Greater(ScenarioCatalog.All[i].TimeoutS, 0f);
                Assert.AreSame(ScenarioCatalog.All[i], ScenarioCatalog.Get((ScenarioKind)i));
            }
            Assert.IsTrue(ScenarioCatalog.Get(ScenarioKind.WetTraction).Wet);
            Assert.IsTrue(ScenarioCatalog.Get(ScenarioKind.LowSide).GripStep);
            Assert.IsFalse(ScenarioCatalog.Get(ScenarioKind.LowSide).Wet, "it starts on the dry: the wet patch comes in the middle");
            Assert.IsTrue(ScenarioCatalog.Get(ScenarioKind.Collision120).NeedsWall);
            Assert.AreEqual(33.33f, ScenarioCatalog.Get(ScenarioKind.Collision120).StartSpeedMs, 0.01f);
            Assert.AreSame(ScenarioCatalog.All[0], ScenarioCatalog.Get((ScenarioKind)99), "out-of-range falls back to the first");
        }

        [Test]
        public void Catalog_SteeringScenariosRunOnTheOpenArea_AndTheStraightLineOnesOnTheRoad()
        {
            // A held lean at 100 km/h leaves a 3-lane carriageway (5.4 m from the centre lane to its edge) in under 2 s.
            foreach (var kind in new[] { ScenarioKind.Cornering100, ScenarioKind.CountersteerStep, ScenarioKind.MaxLean, ScenarioKind.LowSide })
                Assert.IsTrue(ScenarioCatalog.Get(kind).NeedsOpenArea, kind + " needs the skid pad");
            foreach (var kind in new[] { ScenarioKind.Acceleration0To100, ScenarioKind.Braking100To0, ScenarioKind.LowSpeedBalance, ScenarioKind.WetTraction,
                         ScenarioKind.WheelieInitiation, ScenarioKind.BalanceHold, ScenarioKind.LoopOut, ScenarioKind.Collision120 })
                Assert.IsFalse(ScenarioCatalog.Get(kind).NeedsOpenArea, kind + " stays on the straight");
            // The wall is across the road: a scenario cannot need both.
            foreach (var def in ScenarioCatalog.All) Assert.IsFalse(def.NeedsWall && def.NeedsOpenArea, def.Name);
        }

        [Test]
        public void Catalog_ReferenceAndLeanScenariosRunOnWarmTyres()
        {
            // Design §6.6: tyres spawn at 85 % grip. The design's reference numbers (§6.9: 0-100, 100-0, max lean)
            // and the wet stop that is compared with the dry one are those of a bike that has been ridden.
            foreach (var kind in new[] { ScenarioKind.Acceleration0To100, ScenarioKind.Braking100To0, ScenarioKind.WetTraction,
                         ScenarioKind.Cornering100, ScenarioKind.CountersteerStep, ScenarioKind.MaxLean, ScenarioKind.LowSide })
                Assert.IsTrue(ScenarioCatalog.Get(kind).WarmTyres, kind + " runs on warm tyres");
            foreach (var kind in new[] { ScenarioKind.LowSpeedBalance, ScenarioKind.WheelieInitiation, ScenarioKind.BalanceHold, ScenarioKind.LoopOut,
                         ScenarioKind.Collision120 })
                Assert.IsFalse(ScenarioCatalog.Get(kind).WarmTyres, kind + " runs on the tyres as spawned");
        }

        // ---------------------------------------------------------------- lifecycle

        [Test]
        public void StepBeforeStart_ReturnsNoInput_AndAbortStops()
        {
            var m = new ScenarioRunnerModel();
            var input = m.Step(Grounded(0f), Dt);
            Assert.AreEqual(0f, input.Throttle);
            Assert.IsFalse(m.IsRunning);
            m.Start(ScenarioKind.Acceleration0To100);
            Assert.IsTrue(m.IsRunning);
            Assert.AreEqual(ScenarioKind.Acceleration0To100, m.Kind);
            m.Abort();
            Assert.IsFalse(m.IsRunning);
            Assert.IsFalse(m.IsComplete);
            Assert.AreEqual(0f, m.Step(Grounded(0f), Dt).Throttle);
        }

        [Test]
        public void Timeout_CompletesWithTimedOutFlag()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.LoopOut);
            float timeout = ScenarioCatalog.Get(ScenarioKind.LoopOut).TimeoutS;
            int steps = 0;
            while (m.IsRunning && steps < 100000) { m.Step(Grounded(8f), Dt); steps++; }
            Assert.IsTrue(m.IsComplete);
            Assert.IsTrue(m.Metrics.TimedOut);
            Assert.AreEqual(timeout, m.ElapsedS, Dt * 1.5f);
            Assert.IsFalse(m.Result.Passed);
            StringAssert.Contains("FAIL", m.Result.Headline);
        }

        // ---------------------------------------------------------------- acceleration

        [TestCase(9f, true)]
        [TestCase(12f, false)]
        [TestCase(6f, false)]
        public void Acceleration_MeasuresTheInterpolatedCrossingTime(float accel, bool expectPass)
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.Acceleration0To100);
            float v = 0f, t = 0f;
            while (m.IsRunning)
            {
                var input = m.Step(Grounded(v), Dt);
                if (m.IsRunning)
                {
                    Assert.AreEqual(1f, input.Throttle);
                    Assert.AreEqual(m.Thresholds.AccelRiderWeight, input.RiderWeight, 1e-6f);
                }
                v += accel * Dt; t += Dt;
            }
            float expected = ScenarioRunnerModel.Kmh100Ms / accel;
            Assert.AreEqual(expected, m.Metrics.TimeTo100S, 0.0101f);
            Assert.AreEqual(expectPass, m.Result.Passed);
            StringAssert.Contains("0-100 km/h in", m.Result.Headline);
            StringAssert.Contains(expectPass ? "PASS" : "FAIL", m.Result.Headline);
        }

        [Test]
        public void Acceleration_BalanceSteerOpposesNothingAtZeroLean_AndFollowsLean()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.Acceleration0To100);
            Assert.AreEqual(0f, m.Step(Grounded(1f), Dt).Steer, 1e-6f);
            var leaned = Grounded(1f, lean: 5f);
            leaned.LeanRateDegS = 10f;
            Assert.AreEqual(0.08f * 5f + 0.02f * 10f, m.Step(leaned, Dt).Steer, 1e-5f);
            var hard = Grounded(1f, lean: 40f);
            Assert.AreEqual(1f, m.Step(hard, Dt).Steer, 1e-6f, "clamped");
        }

        // ---------------------------------------------------------------- braking

        static float RunBraking(ScenarioRunnerModel m, ScenarioKind kind, float decel, out bool brakedDuringSettle)
        {
            m.Start(kind);
            float v = 27.78f, x = 0f, t = 0f;
            brakedDuringSettle = false;
            while (m.IsRunning)
            {
                var input = m.Step(Grounded(v, distance: x), Dt);
                if (t < m.Thresholds.BrakeSettleS - Dt && input.FrontBrake > 0f) brakedDuringSettle = true;
                bool braking = input.FrontBrake > 0.5f;
                if (braking) v = Math.Max(0f, v - decel * Dt);
                x += v * Dt; t += Dt;
            }
            return m.Metrics.StoppingDistanceM;
        }

        [Test]
        public void Braking_MeasuresDistanceFromBrakeApplication()
        {
            var m = new ScenarioRunnerModel();
            float d = RunBraking(m, ScenarioKind.Braking100To0, 10f, out bool early);
            Assert.IsFalse(early, "no brake during the settle phase");
            float expected = (27.78f * 27.78f - 0.5f * 0.5f) / (2f * 10f);
            Assert.AreEqual(expected, d, 0.6f);
            Assert.AreEqual(m.Thresholds.BrakeSettleS, m.Metrics.BrakeStartS, Dt * 1.5f);
            Assert.IsTrue(m.Result.Passed);
            Assert.AreEqual(1, m.Phase);
            Assert.AreEqual("braking", m.PhaseName);
        }

        [Test]
        public void Braking_TooLongOrTooShortFails_AndWetHasItsOwnWindow()
        {
            var m = new ScenarioRunnerModel();
            RunBraking(m, ScenarioKind.Braking100To0, 6f, out _);
            Assert.Greater(m.Metrics.StoppingDistanceM, m.Thresholds.BrakePassMaxM);
            Assert.IsFalse(m.Result.Passed);
            RunBraking(m, ScenarioKind.Braking100To0, 20f, out _);
            Assert.Less(m.Metrics.StoppingDistanceM, m.Thresholds.BrakePassMinM);
            Assert.IsFalse(m.Result.Passed);
            RunBraking(m, ScenarioKind.WetTraction, 6f, out _);
            Assert.IsTrue(m.Result.Passed, "64 m wet stop passes");
            StringAssert.Contains("wet stop", m.Result.Headline);
            RunBraking(m, ScenarioKind.WetTraction, 12f, out _);
            Assert.IsFalse(m.Result.Passed, "a wet stop as short as a dry one fails");
        }

        // ---------------------------------------------------------------- low speed

        [Test]
        public void LowSpeedBalance_PassesOnlyWhenItSurvivesTheWholeDurationUpright()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.LowSpeedBalance);
            while (m.IsRunning)
            {
                var input = m.Step(Grounded(1.5f, lean: 3f), Dt);
                if (m.IsRunning) { Assert.Greater(input.Throttle, 0f); Assert.Greater(input.Steer, 0f, "steers into the fall"); }
            }
            Assert.IsTrue(m.Metrics.TimedOut);
            Assert.IsTrue(m.Result.Passed);
            Assert.AreEqual(3f, m.Metrics.MaxLeanDeg, 1e-5f);

            m.Start(ScenarioKind.LowSpeedBalance);
            while (m.IsRunning) m.Step(Grounded(2f, lean: -20f), Dt);
            Assert.IsFalse(m.Result.Passed, "too much lean");

            m.Start(ScenarioKind.LowSpeedBalance);
            var crashed = Grounded(2f); crashed.Crashed = true;
            m.Step(crashed, Dt);
            Assert.IsTrue(m.IsComplete);
            Assert.IsFalse(m.Result.Passed);
            Assert.IsTrue(m.Metrics.Crashed);
        }

        // ---------------------------------------------------------------- cornering

        [Test]
        public void Cornering_HoldsSteerAfterSettling_AndAveragesTheLastTwoSeconds()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.Cornering100);
            float lean = 0f, t = 0f;
            while (m.IsRunning)
            {
                var input = m.Step(Grounded(27.78f, lean: lean), Dt);
                if (m.IsRunning)
                {
                    if (t < m.Thresholds.CorneringSettleS - Dt) Assert.AreEqual(0f, input.Steer, 1e-6f);
                    else if (t > m.Thresholds.CorneringSettleS + Dt) Assert.AreEqual(m.Thresholds.CorneringSteer, input.Steer, 1e-6f);
                }
                float target = input.Steer > 0.5f ? 30f : 0f;
                lean += (target - lean) * (1f - (float)Math.Exp(-8f * Dt));
                t += Dt;
            }
            Assert.AreEqual(30f, m.Metrics.SteadyLeanDeg, 0.2f);
            Assert.IsTrue(m.Result.Passed);
            Assert.AreEqual(m.Thresholds.CorneringSettleS + m.Thresholds.CorneringHoldS, m.ElapsedS, 0.03f);
        }

        [Test]
        public void Cornering_SteadyLeanIsTheMeanOfTheWindowSamples_FromTheFirstOne()
        {
            // A lean that ramps linearly through the averaging window: the mean is the mid-window value, with no
            // bias from dividing a sum of n samples by the time of n-1 steps, and no spike on the first sample.
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.Cornering100);
            var th = m.Thresholds;
            float windowStart = th.CorneringSettleS + th.CorneringHoldS - th.CorneringAverageWindowS;
            float t = 0f, sum = 0f, firstInWindow = -1f;
            int n = 0;
            while (m.IsRunning)
            {
                t += Dt;   // the model's clock after this step
                float lean = 20f + 5f * Math.Max(0f, t - windowStart);
                m.Step(Grounded(27.78f, lean: lean), Dt);
                if (m.Metrics.SteadyLeanDeg >= 0f)
                {
                    if (firstInWindow < 0f) { firstInWindow = m.Metrics.SteadyLeanDeg; Assert.AreEqual(lean, firstInWindow, 1e-3f, "the first sample is its own mean"); }
                    sum += lean; n++;
                    Assert.AreEqual(sum / n, m.Metrics.SteadyLeanDeg, 0.01f, "running mean after " + n + " samples");
                }
            }
            Assert.Greater(n, 150, "about two seconds of samples");
            Assert.AreEqual(25f, m.Metrics.SteadyLeanDeg, 0.1f, "20 deg rising 5 deg/s over 2 s averages 25 deg");
        }

        // ---------------------------------------------------------------- countersteer

        [Test]
        public void Countersteer_DetectsTheOppositeInitialRoll()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.CountersteerStep);
            float t = 0f, stepAt = -1f;
            while (m.IsRunning)
            {
                float lean = 0.4f;   // slight residual lean before the step
                if (stepAt >= 0f)
                {
                    float since = t - stepAt;
                    lean = since < 0.1f ? 0.4f - 20f * since : 0.4f + Math.Min(30f, 60f * (since - 0.1f));
                }
                var input = m.Step(Grounded(30f, lean: lean), Dt);
                if (m.IsRunning && input.Steer >= 0.99f && stepAt < 0f) stepAt = t;
                t += Dt;
            }
            Assert.AreEqual(1f, stepAt, 0.02f, "step after the settle phase");
            Assert.AreEqual(-2f, m.Metrics.MinLeanAfterStepDeg, 0.3f, "relative to the lean at the step");
            Assert.AreEqual(30f, m.Metrics.LeanAfterStepDeg, 0.5f);
            Assert.IsTrue(m.Result.Passed);

            m.Start(ScenarioKind.CountersteerStep);
            t = 0f;
            while (m.IsRunning) { m.Step(Grounded(30f, lean: t > 1f ? 30f : 0f), Dt); t += Dt; }
            Assert.IsFalse(m.Result.Passed, "no counter-lean phase");
        }

        // ---------------------------------------------------------------- max lean

        [Test]
        public void MaxLean_RampsSteerThenHolds_AndRecordsTheMaximum()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.MaxLean);
            float t = 0f, lastSteer = 0f;
            float settle = m.Thresholds.MaxLeanSettleS, ramp = m.Thresholds.MaxLeanRampS;
            while (m.IsRunning)
            {
                var input = m.Step(Grounded(27.78f, lean: 52f * lastSteer), Dt);
                if (m.IsRunning)
                {
                    if (t < settle - Dt) Assert.AreEqual(0f, input.Steer, 1e-6f);
                    else if (t > settle + 2 * Dt && t < settle + ramp - 2 * Dt) Assert.AreEqual((t - settle) / ramp, input.Steer, 0.02f);
                    else if (t > settle + ramp + 2 * Dt) Assert.AreEqual(1f, input.Steer, 1e-6f);
                    Assert.GreaterOrEqual(input.Steer, lastSteer - 1e-5f, "steer never decreases");
                    lastSteer = input.Steer;
                }
                t += Dt;
            }
            Assert.AreEqual(52f, m.Metrics.MaxLeanDeg, 0.6f);
            Assert.IsTrue(m.Result.Passed);
            Assert.AreEqual(2, m.Phase);

            m.Start(ScenarioKind.MaxLean);
            var crashed = Grounded(27.78f, lean: 61f); crashed.Crashed = true;
            m.Step(Grounded(27.78f, lean: 35f), Dt);
            m.Step(crashed, Dt);
            Assert.IsTrue(m.IsComplete);
            Assert.AreEqual(61f, m.Metrics.MaxLeanDeg, 1e-5f);
            Assert.IsFalse(m.Result.Passed, "an angle reached by crashing (falling over, hitting something) is not a held lean");
            StringAssert.Contains("crashed", m.Result.Headline);
        }

        // ---------------------------------------------------------------- wheelies

        [Test]
        public void WheelieInitiation_RecordsLiftTime_ThenLandsTheBike()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.WheelieInitiation);
            float t = 0f, pitch = 0f;
            bool sawLanding = false;
            while (m.IsRunning)
            {
                var s = Grounded(10f, pitch: pitch);
                s.FrontGrounded = t < 0.8f;
                var input = m.Step(s, Dt);
                if (m.IsRunning)
                {
                    if (m.Phase == 0) { Assert.AreEqual(1f, input.Throttle); Assert.AreEqual(-1f, input.RiderWeight); }
                    else { Assert.AreEqual(0f, input.Throttle); Assert.Greater(input.RearBrake, 0f); sawLanding = true; }
                }
                if (t >= 0.8f) pitch = Math.Min(35f, pitch + 40f * Dt);
                t += Dt;
            }
            Assert.IsTrue(sawLanding);
            Assert.AreEqual(0.8f, m.Metrics.LiftTimeS, 0.03f);
            Assert.IsTrue(m.Result.Passed);
            Assert.AreEqual(35f, m.Metrics.MaxPitchDeg, 1e-4f);
            StringAssert.Contains("front lifted at", m.Result.Headline);
        }

        [Test]
        public void WheelieInitiation_LateLiftFails_AndHopsDoNotCount()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.WheelieInitiation);
            float t = 0f;
            while (m.IsRunning)
            {
                var s = Grounded(10f);
                // 5 ms hops every 0.1 s, then a real lift at 2.5 s
                s.FrontGrounded = t < 2.5f ? ((int)(t * 1000f) % 100) >= 5 : false;
                s.PitchDeg = t > 2.5f ? 25f : 0f;
                m.Step(s, Dt);
                t += Dt;
            }
            Assert.AreEqual(2.5f, m.Metrics.LiftTimeS, 0.05f);
            Assert.IsFalse(m.Result.Passed);
        }

        [Test]
        public void BalanceHold_LiftsThenModulatesThrottleAroundTheTarget()
        {
            var m = new ScenarioRunnerModel();
            var th = m.Thresholds;
            m.Start(ScenarioKind.BalanceHold);
            float t = 0f, pitch = 0f;
            float minThrottle = 1f, maxThrottle = 0f;
            bool brakeSeen = false;
            while (m.IsRunning)
            {
                var s = Grounded(12f, pitch: pitch);
                s.FrontGrounded = t < 0.5f;
                s.PitchRateDegS = 0f;
                var input = m.Step(s, Dt);
                if (m.IsRunning && m.Phase == 1)
                {
                    float target = 47f - th.BalanceHoldTargetMarginDeg;
                    float expected = MathUtil.Clamp01(th.BalanceHoldThrottleBase + th.BalanceHoldThrottlePerDeg * (target - pitch));
                    Assert.AreEqual(expected, input.Throttle, 1e-5f);
                    if (pitch > 47f - th.BalanceHoldBrakeMarginDeg) { Assert.AreEqual(th.BalanceHoldRearBrake, input.RearBrake, 1e-6f); brakeSeen = true; }
                    else Assert.AreEqual(0f, input.RearBrake);
                    minThrottle = Math.Min(minThrottle, input.Throttle); maxThrottle = Math.Max(maxThrottle, input.Throttle);
                }
                if (t >= 0.5f) pitch = 30f + 17f * (float)Math.Sin((t - 0.5f) * 1.5f);   // wander 13..47 around the target
                t += Dt;
            }
            Assert.IsTrue(brakeSeen);
            Assert.Less(minThrottle, 0.3f);
            Assert.Greater(maxThrottle, 0.7f);
            Assert.AreEqual(ScenarioCatalog.Get(ScenarioKind.BalanceHold).TimeoutS - 0.5f, m.Metrics.FrontUpS, 0.05f);
            Assert.IsTrue(m.Result.Passed);

            m.Start(ScenarioKind.BalanceHold);
            var loop = Grounded(12f, pitch: 70f); loop.FrontGrounded = false; loop.LoopOut = true;
            m.Step(loop, Dt);
            Assert.IsTrue(m.IsComplete);
            Assert.IsTrue(m.Metrics.LoopedOut);
            Assert.IsFalse(m.Result.Passed);
        }

        [Test]
        public void BalanceHold_UsesTheDefaultBalanceWhenTelemetryHasNone()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.BalanceHold);
            var s = Grounded(12f, pitch: 40f);
            s.BalancePointDeg = 0f;
            s.FrontGrounded = false;
            for (int i = 0; i < 20; i++) m.Step(s, Dt);
            Assert.AreEqual(1, m.Phase, "40 deg is past default 45 - 12");
            float target = m.Thresholds.BalanceHoldDefaultBalanceDeg - m.Thresholds.BalanceHoldTargetMarginDeg;
            var input = m.Step(s, Dt);
            Assert.AreEqual(MathUtil.Clamp01(0.5f + 0.06f * (target - 40f)), input.Throttle, 1e-5f);
        }

        [Test]
        public void LoopOut_PassesWhenTheCrashComesInTime()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.LoopOut);
            float t = 0f;
            while (m.IsRunning)
            {
                var s = Grounded(9f, pitch: Math.Min(80f, t * 30f));
                s.FrontGrounded = t < 0.3f;
                s.Crashed = t >= 2.6f;
                var input = m.Step(s, Dt);
                if (m.IsRunning) { Assert.AreEqual(1f, input.Throttle); Assert.AreEqual(0f, input.RearBrake); Assert.AreEqual(-1f, input.RiderWeight); }
                t += Dt;
            }
            Assert.AreEqual(2.6f, m.Metrics.CrashTimeS, 0.02f);
            Assert.IsTrue(m.Result.Passed);
            StringAssert.Contains("looped out at", m.Result.Headline);
        }

        // ---------------------------------------------------------------- crashes

        [Test]
        public void Collision_RecordsThePreImpactSpeed_AndSettlesBeforeCompleting()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.Collision120);
            float t = 0f;
            while (m.IsRunning)
            {
                var s = Grounded(t < 3f ? 33.3f : 2f);
                s.Crashed = t >= 3f;
                var input = m.Step(s, Dt);
                if (m.IsRunning && t < 3f) Assert.Greater(input.Throttle, 0f);
                if (m.IsRunning && t > 3f) Assert.AreEqual(0f, input.Throttle);
                t += Dt;
            }
            Assert.AreEqual(3f, m.Metrics.CrashTimeS, 0.02f);
            Assert.AreEqual(33.3f, m.Metrics.ImpactSpeedMs, 1e-3f, "speed of the step before the crash");
            Assert.AreEqual(3f + m.Thresholds.CollisionSettleAfterCrashS, m.ElapsedS, 0.03f);
            Assert.IsTrue(m.Result.Passed);
            StringAssert.Contains("impact at 120 km/h", m.Result.Headline);
        }

        [Test]
        public void LowSide_LeansOnTheDry_ThenBrakesOnAWetPatchWithoutAbs()
        {
            var m = new ScenarioRunnerModel();
            var th = m.Thresholds;
            m.Start(ScenarioKind.LowSide);
            float t = 0f, stepAt = -1f, lean = 0f;
            while (m.IsRunning)
            {
                if (t > 0.5f && lean > -45f) lean -= 60f * Dt;
                var s = Grounded(25f, lean: lean);
                s.Crashed = stepAt >= 0f && t >= stepAt + 0.2f;
                var input = m.Step(s, Dt);
                if (m.IsRunning && t > 0.5f + Dt)
                {
                    Assert.AreEqual(1f, input.Steer);
                    Assert.AreEqual(m.GripStepActive ? th.LowSideFrontBrake : 0f, input.FrontBrake, 1e-6f, "the brake comes with the wet patch");
                    Assert.AreEqual(-lean >= th.LowSideGripStepLeanDeg, m.GripStepActive);
                    if (m.GripStepActive && stepAt < 0f) stepAt = t;
                }
                else Assert.IsFalse(m.GripStepActive);
                t += Dt;
            }
            Assert.Greater(stepAt, 0f);
            Assert.LessOrEqual(m.Metrics.LeanAtCrashDeg, -th.LowSideGripStepLeanDeg);
            Assert.IsTrue(m.Result.Passed);
            Assert.IsFalse(m.GripStepActive, "over with the run");

            // A bike that never leans that far still gets its wet patch instead of circling until the timeout.
            m.Start(ScenarioKind.LowSide);
            for (t = 0f; t < th.LowSideSettleS + th.LowSideLeanTimeoutS + 0.1f; t += Dt) m.Step(Grounded(25f, lean: 20f), Dt);
            Assert.IsTrue(m.GripStepActive);

            m.Start(ScenarioKind.LowSide);
            var upright = Grounded(25f, lean: 3f); upright.Crashed = true;
            m.Step(upright, Dt);
            Assert.IsFalse(m.Result.Passed, "a crash while upright is not a low-side");
        }

        [Test]
        public void LowSide_IsAGuaranteedFall_ForTheTyreModel()
        {
            var th = new ScenarioThresholds();
            var def = ScenarioCatalog.Get(ScenarioKind.LowSide);
            foreach (var id in new[] { BikeCatalog.StarterBikeId, BikeCatalog.Raiton1000R })
            {
                var spec = BikeCatalog.Get(id);
                var tyres = new TireModel(spec);
                tyres.SetWarmup01(1f);
                float step = th.LowSideGripStepLeanDeg;
                Assert.Less(tyres.HoldableLeanDeg(1f, 1f, 1f), step, id + ": a wet tyre cannot hold the lean, even used to the last bit");

                // The dry lean really gets there within the time the script gives it...
                float dry = tyres.HoldableLeanDeg(0f, 1f, new LeanModel(spec).Config.GripLeanUtilisation);
                var sim = new LeanResponseSimulator(spec, new LeanModel(spec));
                var cfg = sim.Config; cfg.GripLeanLimitDeg = dry; sim.Config = cfg;
                sim.Reset(def.StartSpeedMs);
                float reached = -1f;
                for (float t = 0f; t < th.LowSideLeanTimeoutS && reached < 0f; t += cfg.Dt) { sim.Step(1f); if (sim.LeanDeg >= step) reached = t; }
                Assert.Greater(reached, 0f, id + ": the full-steer lean gets past " + step + " deg (limit " + dry + ", got " + sim.LeanDeg + ")");

                // ...and the front brake locks the front wheel there, with the whole weight of the bike on it.
                float weight = spec.TotalMassKg * MathUtil.Gravity;
                float mu = tyres.FrictionCoefficient(weight, tyres.FrontReferenceLoadN, step, 1f, 1f);
                Assert.Greater(spec.frontBrakeTorqueNm * th.LowSideFrontBrake, mu * weight * spec.wheelRadiusM, id + ": without ABS the front locks");
                // A locked wheel's slip is far past the point where the crash system calls a front washout (lean gate 30 deg).
                Assert.Greater(1f / new TireModel(spec).Config.ForwardExtremumSlip, CrashDetector.Settings.Default.FrontSlipSlide);
                Assert.Greater(step, CrashDetector.Settings.Default.Thresholds.FrontSlipLeanDeg);
            }
        }

        // ---------------------------------------------------------------- pass rules and robustness

        [Test]
        public void Evaluate_PinsTheDesignWindows()
        {
            var t = new ScenarioThresholds();
            var ok = ScenarioMetrics.Empty; ok.TimeTo100S = 3.0f;
            Assert.IsTrue(ScenarioRunnerModel.Evaluate(ScenarioKind.Acceleration0To100, ok, t));
            ok.TimeTo100S = 3.7f;
            Assert.IsFalse(ScenarioRunnerModel.Evaluate(ScenarioKind.Acceleration0To100, ok, t));
            var brake = ScenarioMetrics.Empty; brake.StoppingDistanceM = 38f;
            Assert.IsTrue(ScenarioRunnerModel.Evaluate(ScenarioKind.Braking100To0, brake, t));
            Assert.IsFalse(ScenarioRunnerModel.Evaluate(ScenarioKind.WetTraction, brake, t));
            var collide = ScenarioMetrics.Empty; collide.Crashed = true; collide.ImpactSpeedMs = 20f;
            Assert.IsFalse(ScenarioRunnerModel.Evaluate(ScenarioKind.Collision120, collide, t));
            collide.ImpactSpeedMs = 33f;
            Assert.IsTrue(ScenarioRunnerModel.Evaluate(ScenarioKind.Collision120, collide, t));
            Assert.IsFalse(ScenarioRunnerModel.Evaluate((ScenarioKind)42, collide, t));
            var lean = ScenarioMetrics.Empty; lean.MaxLeanDeg = 48f;
            Assert.IsTrue(ScenarioRunnerModel.Evaluate(ScenarioKind.MaxLean, lean, t));
            lean.Crashed = true;
            Assert.IsFalse(ScenarioRunnerModel.Evaluate(ScenarioKind.MaxLean, lean, t), "max lean must be held, not crashed through");
            lean.Crashed = false; lean.MaxLeanDeg = 39f;
            Assert.IsFalse(ScenarioRunnerModel.Evaluate(ScenarioKind.MaxLean, lean, t));
        }

        [Test]
        public void Headline_NamesTheScenarioAndVerdictForEveryKind()
        {
            var t = new ScenarioThresholds();
            for (int i = 0; i < ScenarioCatalog.Count; i++)
            {
                var kind = (ScenarioKind)i;
                string h = ScenarioRunnerModel.BuildHeadline(kind, ScenarioMetrics.Empty, false, t);
                StringAssert.StartsWith(ScenarioCatalog.Get(kind).Name, h);
                StringAssert.EndsWith("FAIL", h);
                StringAssert.EndsWith("PASS", ScenarioRunnerModel.BuildHeadline(kind, ScenarioMetrics.Empty, true, t));
            }
        }

        [Test]
        public void RandomTelemetry_NeverProducesNaNOrUnclampedInput_ForEveryScenario()
        {
            var rng = new Random(99);
            for (int k = 0; k < ScenarioCatalog.Count; k++)
            {
                var m = new ScenarioRunnerModel();
                m.Start((ScenarioKind)k);
                int steps = 0;
                while (m.IsRunning && steps < 5000)
                {
                    var s = new ScenarioTelemetry
                    {
                        SpeedMs = (float)rng.NextDouble() * 90f,
                        LeanDeg = (float)(rng.NextDouble() * 160f - 80f),
                        LeanRateDegS = (float)(rng.NextDouble() * 400f - 200f),
                        PitchDeg = (float)(rng.NextDouble() * 90f),
                        PitchRateDegS = (float)(rng.NextDouble() * 200f - 100f),
                        DistanceM = steps * 0.3f,
                        BalancePointDeg = (float)rng.NextDouble() * 60f,
                        FrontGrounded = rng.NextDouble() > 0.3,
                        Crashed = steps > 4000 && rng.NextDouble() > 0.99
                    };
                    var input = m.Step(s, Dt);
                    Assert.IsFalse(float.IsNaN(input.Throttle) || float.IsNaN(input.Steer) || float.IsNaN(input.FrontBrake) || float.IsNaN(input.RearBrake) || float.IsNaN(input.RiderWeight));
                    Assert.IsTrue(input.Throttle >= 0f && input.Throttle <= 1f && input.Steer >= -1f && input.Steer <= 1f && input.RiderWeight >= -1f && input.RiderWeight <= 1f);
                    steps++;
                }
                Assert.IsTrue(m.IsComplete, "scenario " + k + " completes");
                var metrics = m.Metrics;
                Assert.IsFalse(float.IsNaN(metrics.MaxLeanDeg) || float.IsNaN(metrics.FrontUpS) || float.IsNaN(metrics.SteadyLeanDeg));
                Assert.IsNotNull(m.Result.Headline);
            }
        }

        [Test]
        public void Restart_ClearsEveryMeasurement()
        {
            var m = new ScenarioRunnerModel();
            m.Start(ScenarioKind.Acceleration0To100);
            float v = 0f;
            while (m.IsRunning) { m.Step(Grounded(v), Dt); v += 10f * Dt; }
            Assert.Greater(m.Metrics.TimeTo100S, 0f);
            m.Start(ScenarioKind.Acceleration0To100);
            Assert.AreEqual(-1f, m.Metrics.TimeTo100S);
            Assert.AreEqual(0f, m.Metrics.MaxSpeedMs);
            Assert.AreEqual(0f, m.ElapsedS);
            Assert.AreEqual(0, m.Phase);
            Assert.IsFalse(m.IsComplete);
        }
    }
}
