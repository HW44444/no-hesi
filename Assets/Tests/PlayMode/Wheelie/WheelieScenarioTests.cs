using System.Collections;
using System.Collections.Generic;
using NoHesi.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode
{
    /// <summary>
    /// Wheelie scenarios 8–11 (design.md §16 / wheelie brief) on the real Rigidbody + WheelCollider bike with the
    /// WheelieSystem attached, plus checks of the system's wiring. Everything is built in code and destroyed after.
    /// Runs inside Unity's PlayMode test runner; compile-checked only outside it.
    /// </summary>
    public class WheelieScenarioTests
    {
        GameObject ground;
        MotorcycleController bike;
        WheelieSystem wheelie;
        ScriptedInputSource input;
        readonly List<CrashInfo> crashes = new List<CrashInfo>();
        readonly List<WheelieResult> results = new List<WheelieResult>();
        int started;

        [SetUp]
        public void SetUp()
        {
            ground = BikeTestRig.CreateFlatGround(2000f);
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
            crashes.Clear();
            results.Clear();
            started = 0;
            RunEvents.Crashed += OnCrashed;
            RunEvents.WheelieEnded += OnWheelieEnded;
            RunEvents.WheelieStarted += OnWheelieStarted;
        }

        [TearDown]
        public void TearDown()
        {
            RunEvents.Crashed -= OnCrashed;
            RunEvents.WheelieEnded -= OnWheelieEnded;
            RunEvents.WheelieStarted -= OnWheelieStarted;
            if (bike != null) BikeTestRig.Destroy(bike.gameObject);
            BikeTestRig.Destroy(ground);
            bike = null; wheelie = null; input = null; ground = null;
        }

        void OnCrashed(CrashInfo c) => crashes.Add(c);
        void OnWheelieEnded(WheelieResult r) => results.Add(r);
        void OnWheelieStarted() => started++;

        void Spawn(float speedMs, BikeSpec spec = null)
        {
            var pos = new Vector3(0f, 0.05f, 0f);
            bike = BikeTestRig.CreateBike(spec ?? new BikeSpec(), pos);
            input = BikeTestRig.AttachScriptedInput(bike);
            wheelie = bike.gameObject.AddComponent<WheelieSystem>();
            wheelie.syncAssistWithSettings = false;
            bike.ResetTo(pos, Quaternion.identity, speedMs);
        }

        static RiderInput LiftInput(MotorcycleTelemetry t) => new RiderInput { Throttle = 1f, RiderWeight = -1f, Steer = BikeTestRig.BalanceSteer(t) };

        // 8 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario8_WheelieInitiation_WeightBackFullThrottleLiftsPast15Degrees()
        {
            Spawn(8f);
            input.Next = new RiderInput { Throttle = 0.25f };
            yield return BikeTestRig.SimulateSeconds(0.3f);
            Assert.AreEqual(1, bike.Telemetry.Gear, "8 m/s puts the stock bike in first");
            Assert.Greater(bike.Telemetry.SpeedMs, 6f);

            float liftTime = -1f, pastFifteen = -1f, maxPitch = 0f;
            yield return BikeTestRig.SimulateSeconds(2f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = LiftInput(tm);
                maxPitch = Mathf.Max(maxPitch, tm.PitchDeg);
                if (liftTime < 0f && !tm.FrontGrounded && tm.RearGrounded) liftTime = t;
                if (!tm.FrontGrounded && tm.PitchDeg > 15f) { pastFifteen = t; return false; }
                return true;
            });
            Assert.Greater(liftTime, 0f, "the front wheel must leave the ground; max pitch " + maxPitch);
            Assert.Greater(pastFifteen, 0f, "pitch must exceed 15° within 2 s; max pitch " + maxPitch);
            Assert.LessOrEqual(pastFifteen, 2f);
            Assert.AreEqual(-1f, wheelie.RiderWeightApplied, 0.05f, "the rider has moved fully back by now");
            Assert.Less(bike.RiderOffset.z, -0.1f, "the CoM offset comes from the WheelieSystem");
            Assert.Greater(wheelie.BalanceAngleDeg, 25f);
            Assert.Less(wheelie.BalanceAngleDeg, 60f);
            Assert.AreEqual(wheelie.BalanceAngleDeg, bike.Telemetry.BalancePointDeg, 0.5f, "balance point published into telemetry");
            Assert.IsTrue(bike.Telemetry.WheelieActive, "telemetry flags the wheelie");
            Assert.AreEqual(0, crashes.Count, "no crash during initiation");
        }

        // 9 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario9_HoldingTheBalancePoint_ThrottleControllerKeepsPitchNearTarget()
        {
            Spawn(8f);
            input.Next = new RiderInput { Throttle = 0.25f };
            yield return BikeTestRig.SimulateSeconds(0.3f);
            bool lifted = false;
            yield return BikeTestRig.SimulateSeconds(3f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = LiftInput(tm);
                if (!tm.FrontGrounded && tm.PitchDeg > 15f) { lifted = true; return false; }
                return true;
            });
            Assert.IsTrue(lifted, "the wheelie must start first");

            // Proportional throttle (plus a little rate damping) toward balance − 6°, rider kept back.
            const float k = 0.06f, kd = 0.008f;
            float Target() => wheelie.BalanceAngleDeg - 6f;
            RiderInput Hold(MotorcycleTelemetry tm) => new RiderInput
            {
                Throttle = Mathf.Clamp01(0.5f + k * (Target() - tm.PitchDeg) - kd * tm.PitchRateDegS),
                RiderWeight = -1f,
                Steer = BikeTestRig.BalanceSteer(tm),
            };

            // Let the controller bring the pitch into the band (it has 2 s to do so).
            bool inBand = false;
            yield return BikeTestRig.SimulateSeconds(2f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = Hold(tm);
                if (Mathf.Abs(tm.PitchDeg - Target()) < 8f) { inBand = true; return false; }
                return true;
            });
            Assert.IsTrue(inBand, "pitch should reach the target band; pitch " + bike.Telemetry.PitchDeg + " target " + Target());

            float minPitch = float.MaxValue, maxPitch = float.MinValue;
            int groundedSteps = 0, steps = 0;
            yield return BikeTestRig.SimulateSeconds(3f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = Hold(tm);
                minPitch = Mathf.Min(minPitch, tm.PitchDeg);
                maxPitch = Mathf.Max(maxPitch, tm.PitchDeg);
                if (tm.FrontGrounded) groundedSteps++;
                steps++;
                return true;
            });
            float target = Target();
            Assert.GreaterOrEqual(steps, 290);
            Assert.AreEqual(0, groundedSteps, "the front stays up for the whole 3 s");
            Assert.LessOrEqual(maxPitch, target + 12f, "pitch stays within +12° of the target " + target);
            Assert.GreaterOrEqual(minPitch, target - 12f, "pitch stays within −12° of the target " + target);
            Assert.AreEqual(0, crashes.Count, "no loop-out while holding");
            Assert.IsTrue(wheelie.WheelieActive);
            Assert.Greater(wheelie.Progress.DurationS, 3f);
            Assert.Greater(wheelie.LiveRewardEstimate(), 0, "the live estimate prices the wheelie in progress");
        }

        // 10 --------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario10_Recovery_ThrottleOffAndRearBrakeReturnsPitchBelowBalance()
        {
            var spec = new BikeSpec();
            Spawn(0f, spec);
            float balance = wheelie.Balance.BalanceAngleDeg(0f);
            float pitch0 = balance + 6f;
            // Unity: a positive rotation about X pitches the nose DOWN, so nose-up is Euler(-pitch). The root origin
            // sits on the ground at mid-wheelbase; raising it by wb/2·sin(pitch) keeps the rear wheel at its static sag.
            var rot = Quaternion.Euler(-pitch0, 0f, 0f);
            var pos = new Vector3(0f, 0.05f + 0.5f * spec.wheelbaseM * Mathf.Sin(pitch0 * Mathf.Deg2Rad), 0f);
            bike.ResetTo(pos, rot, 0f);
            bike.Body.AddForce(Vector3.forward * 8f, ForceMode.VelocityChange);
            bike.Body.angularVelocity = -Vector3.right * (15f * Mathf.Deg2Rad);     // +15°/s nose-up (telemetry sign)
            input.Next = new RiderInput { Throttle = 0f, RearBrake = 1f };
            yield return new WaitForFixedUpdate();
            Assert.Greater(bike.Telemetry.PitchDeg, balance + 3f, "starts past the balance point; pitch " + bike.Telemetry.PitchDeg);

            float recovered = -1f, maxPitch = 0f;
            yield return BikeTestRig.SimulateSeconds(1.5f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Throttle = 0f, RearBrake = t < 0.5f ? 1f : 0f, Steer = BikeTestRig.BalanceSteer(tm) };
                maxPitch = Mathf.Max(maxPitch, tm.PitchDeg);
                if (recovered < 0f && tm.PitchDeg < balance) recovered = t;
                return true;
            });
            Assert.Greater(recovered, 0f, "cutting the throttle and tapping the rear brake brings the pitch back below balance; max pitch " + maxPitch);
            Assert.LessOrEqual(recovered, 1.5f);
            Assert.AreEqual(0, crashes.Count, "no crash during the recovery");
            Assert.IsFalse(bike.IsCrashed);
            Assert.IsFalse(wheelie.LoopOutRaised);
            Assert.Less(maxPitch, wheelie.LoopOut.LoopOutAngleDeg(0f));
        }

        // 11 --------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario11_LoopOut_HeldThrottleWithWeightBackRaisesCrashedLoopOut()
        {
            Spawn(8f);
            input.Next = new RiderInput { Throttle = 0.25f };
            yield return BikeTestRig.SimulateSeconds(0.3f);
            float crashTime = -1f, maxPitch = 0f;
            yield return BikeTestRig.SimulateSeconds(5f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = LiftInput(tm);
                maxPitch = Mathf.Max(maxPitch, tm.PitchDeg);
                if (crashes.Count > 0) { crashTime = t; return false; }
                return true;
            });
            Assert.Greater(crashTime, 0f, "holding full throttle with the rider back must loop out within 5 s; max pitch " + maxPitch);
            Assert.AreEqual(1, crashes.Count, "the loop-out is raised exactly once");
            Assert.AreEqual(CrashCause.LoopOut, crashes[0].Cause);
            Assert.IsTrue(crashes[0].WasWheelie);
            Assert.Greater(crashes[0].PitchDeg, wheelie.BalanceAngleDeg, "crash pitch is past the balance point");
            Assert.IsTrue(bike.IsCrashed, "the controller is told it crashed");
            Assert.IsTrue(wheelie.LoopOutRaised);
            Assert.AreEqual(1, wheelie.Stats.LoopOuts);
            if (results.Count > 0)
            {
                Assert.IsTrue(results[0].LoopedOut);
                Assert.AreEqual(0, results[0].Reward, "a loop-out forfeits the money");
            }
            yield return BikeTestRig.SimulateSeconds(1f, t => { input.Next = LiftInput(bike.Telemetry); return true; });
            Assert.AreEqual(1, crashes.Count, "no second crash event");
            Assert.AreEqual(0f, bike.Telemetry.ThrottleApplied, 1e-4f, "no drive after the loop-out");
        }

        // Wiring -----------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator RiderWeight_IsSmoothedAndAppliedToTheCentreOfMass()
        {
            var spec = new BikeSpec();
            Spawn(0f, spec);
            yield return BikeTestRig.SimulateSeconds(0.3f);
            Assert.AreSame(wheelie, GameServices.Get<WheelieSystem>());
            Assert.AreEqual(0f, wheelie.RiderWeightApplied, 1e-4f);
            float neutralZ = bike.Body.centerOfMass.z;
            float neutralY = bike.Body.centerOfMass.y;
            input.Next = new RiderInput { RiderWeight = -1f };
            yield return BikeTestRig.SimulateSeconds(0.1f);
            Assert.Less(wheelie.RiderWeightApplied, -0.3f, "the rider starts moving at once");
            Assert.Greater(wheelie.RiderWeightApplied, -0.9f, "...but takes ~0.3 s to get all the way back");
            yield return BikeTestRig.SimulateSeconds(0.4f);
            Assert.AreEqual(-1f, wheelie.RiderWeightApplied, 1e-3f);
            float expectedZ = -spec.riderWeightShiftM * Mathf.Max(0.1f, spec.wheelieEase);
            float expectedY = -spec.riderWeightShiftHeightM * Mathf.Max(0.1f, spec.wheelieEase);
            Assert.AreEqual(expectedZ, bike.RiderOffset.z, 1e-3f, "offset range = spec × wheelieEase");
            Assert.AreEqual(expectedY, bike.RiderOffset.y, 1e-3f);
            Assert.AreEqual(neutralZ + expectedZ, bike.Body.centerOfMass.z, 2e-3f, "the controller moves the CoM 1:1");
            Assert.AreEqual(neutralY + expectedY, bike.Body.centerOfMass.y, 2e-3f);
            Assert.Less(wheelie.BalanceAngleDeg, wheelie.Balance.BalanceAngleDeg(0f), "leaning back lowers the balance angle");
            Assert.AreEqual(wheelie.BalanceAngleDeg, bike.Telemetry.BalancePointDeg, 0.5f);
            Assert.AreEqual(wheelie.BalanceAngleDeg - bike.Telemetry.PitchDeg, bike.Telemetry.BalanceMarginDeg, 0.5f);

            input.Next = new RiderInput { RiderWeight = 1f };
            yield return BikeTestRig.SimulateSeconds(0.6f);
            Assert.AreEqual(1f, wheelie.RiderWeightApplied, 1e-3f);
            Assert.AreEqual(-expectedZ, bike.RiderOffset.z, 1e-3f);
            Assert.AreEqual(0f, bike.RiderOffset.y, 1e-3f, "no tuck when forward");
        }

        [UnityTest]
        public IEnumerator AssistToggle_FlipsTheAssistAndSettingsSyncIsOptional()
        {
            Spawn(0f);
            yield return BikeTestRig.SimulateSeconds(0.1f);
            Assert.IsFalse(wheelie.AssistEnabled);
            input.Next = new RiderInput { WheelieAssistToggle = true };
            yield return BikeTestRig.SimulateSeconds(0.05f);
            Assert.IsTrue(wheelie.AssistEnabled, "RiderInput.WheelieAssistToggle switches the assist on");
            input.Next = new RiderInput { WheelieAssistToggle = true };
            yield return BikeTestRig.SimulateSeconds(0.05f);
            Assert.IsFalse(wheelie.AssistEnabled, "...and off again");
            wheelie.SetAssist(true);
            Assert.IsTrue(wheelie.AssistEnabled);
            yield return BikeTestRig.SimulateSeconds(0.2f);
            Assert.AreEqual(0f, wheelie.LastAssistBrake, 1e-4f, "no assist brake while the front wheel is on the ground");
            Assert.AreEqual(1f, wheelie.LastAssistThrottleScale, 1e-4f, "...and the throttle is untouched");
        }

        [UnityTest]
        public IEnumerator WheelieEnded_IsRaisedWithMoney_WhenTheFrontComesBackDown()
        {
            Spawn(8f);
            input.Next = new RiderInput { Throttle = 0.25f };
            yield return BikeTestRig.SimulateSeconds(0.3f);
            bool lifted = false;
            yield return BikeTestRig.SimulateSeconds(3f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = LiftInput(tm);
                if (!tm.FrontGrounded && tm.PitchDeg > 15f) { lifted = true; return false; }
                return true;
            });
            Assert.IsTrue(lifted);
            // Keep it up a little longer, then close the throttle and tap the rear brake to land.
            yield return BikeTestRig.SimulateSeconds(0.5f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Throttle = Mathf.Clamp01(0.5f + 0.06f * (wheelie.BalanceAngleDeg - 8f - tm.PitchDeg)), RiderWeight = -1f, Steer = BikeTestRig.BalanceSteer(tm) };
                return true;
            });
            Assert.GreaterOrEqual(started, 1, "WheelieStarted was raised");
            float endTime = -1f;
            yield return BikeTestRig.SimulateSeconds(4f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Throttle = 0f, RearBrake = 0.6f, RiderWeight = 0.5f, Steer = BikeTestRig.BalanceSteer(tm) };
                if (results.Count > 0) { endTime = t; return false; }
                return true;
            });
            Assert.Greater(endTime, 0f, "WheelieEnded must be raised once the front wheel has been down for 0.1 s");
            var r = results[0];
            Assert.IsFalse(r.LoopedOut);
            Assert.Greater(r.DistanceM, 3f, "distance travelled with the front up");
            Assert.Greater(r.DurationS, 0.5f);
            Assert.Greater(r.MaxAngleDeg, 15f);
            Assert.Greater(r.AverageSpeedMs, 5f);
            Assert.Greater(r.BalancePointDeg, 20f);
            Assert.GreaterOrEqual(r.LandingQuality, 0f);
            Assert.LessOrEqual(r.LandingQuality, 1f);
            Assert.Greater(r.Reward, 0, "a landed wheelie pays");
            Assert.AreEqual(1, wheelie.Stats.Count);
            Assert.AreEqual(r.Reward, wheelie.Stats.TotalReward);
            Assert.AreEqual(r.DistanceM, wheelie.Stats.LongestDistanceM, 1e-4f);
            Assert.IsTrue(wheelie.HasResult);
            Assert.AreEqual(0, crashes.Count);
            yield return new WaitForFixedUpdate();      // SetWheelieInfo lands in the controller's next telemetry
            Assert.IsFalse(bike.Telemetry.WheelieActive, "telemetry no longer flags a wheelie");
        }
    }
}
