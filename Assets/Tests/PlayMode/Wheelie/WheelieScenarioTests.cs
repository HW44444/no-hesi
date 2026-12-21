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

        /// <summary>What a rider does to hold a wheelie: throttle toward the target with a little rate damping, and the rear
        /// brake as soon as the nose is above the target or still coming up fast. Throttle alone cannot catch the stock bike:
        /// it arrives at 15° rotating at 80–90°/s and engine braking does not stop that before the balance point (the same
        /// script loops out in the Core model, see the EditMode WheelieScenarioModelTests, which use these gains).</summary>
        RiderInput Hold(MotorcycleTelemetry tm, float targetDeg) => new RiderInput
        {
            Throttle = Mathf.Clamp01(0.5f + 0.06f * (targetDeg - tm.PitchDeg) - 0.008f * tm.PitchRateDegS),
            RearBrake = Mathf.Clamp01(0.05f * (tm.PitchDeg - targetDeg) + 0.01f * tm.PitchRateDegS),
            RiderWeight = -1f,
            Steer = BikeTestRig.BalanceSteer(tm),
        };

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
            bool countedAtLift = true;
            yield return BikeTestRig.SimulateSeconds(2f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = LiftInput(tm);
                maxPitch = Mathf.Max(maxPitch, tm.PitchDeg);
                if (liftTime < 0f && !tm.FrontGrounded && tm.RearGrounded) { liftTime = t; countedAtLift = tm.WheelieActive || wheelie.WheelieActive; }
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
            Assert.IsFalse(countedAtLift, "an unloaded front wheel is not a wheelie yet: telemetry WheelieActive (the near-miss wheelie bonus) waits for the 0.5 s");
            Assert.IsTrue(wheelie.FrontUp, "the wheelie system sees the front up");
            Assert.AreEqual(wheelie.WheelieActive, wheelie.Progress.Counted);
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

            // Throttle and rear brake toward balance − 6°, rider kept back.
            float Target() => wheelie.BalanceAngleDeg - 6f;

            // Let the controller bring the pitch into the band (it has 2 s to do so).
            bool inBand = false;
            yield return BikeTestRig.SimulateSeconds(2f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = Hold(tm, Target());
                if (Mathf.Abs(tm.PitchDeg - Target()) < 8f) { inBand = true; return false; }
                return true;
            });
            Assert.IsTrue(inBand, "pitch should reach the target band; pitch " + bike.Telemetry.PitchDeg + " target " + Target());

            float minPitch = float.MaxValue, maxPitch = float.MinValue;
            int groundedSteps = 0, steps = 0, speedSteps = 0, pitchedSteps = 0;
            yield return BikeTestRig.SimulateSeconds(3f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = Hold(tm, Target());
                minPitch = Mathf.Min(minPitch, tm.PitchDeg);
                maxPitch = Mathf.Max(maxPitch, tm.PitchDeg);
                if (tm.FrontGrounded) groundedSteps++;
                if (tm.PitchDeg > 20f)
                {
                    // The wheelie is scored on speed over the ground: the horizontal speed of the centre of mass, whatever the
                    // pitch (a speed measured along the pitched-up bike would read v·cos θ, 6–25 % short here).
                    pitchedSteps++;
                    Vector3 v = bike.Velocity;
                    float horizontal = Mathf.Sqrt(v.x * v.x + v.z * v.z);
                    if (Mathf.Abs(wheelie.GroundSpeedMs - horizontal) < 0.3f && wheelie.GroundSpeedMs > tm.SpeedMs - 0.3f) speedSteps++;
                }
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
            Assert.IsTrue(bike.Telemetry.WheelieActive, "telemetry flags the counted wheelie");
            Assert.Greater(wheelie.Progress.DurationS, 3f);
            Assert.Greater(pitchedSteps, 200, "the hold spends its time above 20°");
            Assert.Greater(speedSteps, pitchedSteps * 9 / 10, "ground speed feeds the wheelie, and it is never shorter than the speed along the bike");
            var progress = wheelie.Progress;
            Assert.AreEqual(progress.AverageSpeedMs * progress.DurationS, progress.DistanceM, 0.05f * progress.DistanceM + 0.5f, "distance and average speed are both over the ground");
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
            Assert.Greater(crashes[0].SpeedMs, 5f, "the crash carries the ground speed, not the speed along a bike standing on its tail");
            Assert.AreEqual(1, results.Count, "the loop-out ends the wheelie: exactly one WheelieEnded");
            Assert.AreEqual(1, started, "...paired with exactly one WheelieStarted");
            Assert.IsTrue(results[0].LoopedOut);
            Assert.IsFalse(results[0].Crashed);
            Assert.AreEqual(0, results[0].Reward, "a loop-out forfeits the money");
            Assert.IsTrue(wheelie.HasResult);
            Assert.IsTrue(wheelie.LastResult.LoopedOut);
            yield return BikeTestRig.SimulateSeconds(1f, t => { input.Next = LiftInput(bike.Telemetry); return true; });
            Assert.AreEqual(1, crashes.Count, "no second crash event");
            Assert.AreEqual(1, results.Count, "and no second WheelieEnded");
            Assert.AreEqual(1, started);
            Assert.IsFalse(bike.Telemetry.WheelieActive, "telemetry no longer flags a wheelie");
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
            Assert.Greater(wheelie.RiderWeightApplied, -0.9f, "...but takes 0.35 s (design §6.4) to cross the whole range, half of it to get back from neutral");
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
            Assert.AreEqual(spec.riderWeightShiftForwardM * Mathf.Max(0.1f, spec.wheelieEase), bike.RiderOffset.z, 1e-3f, "the forward range is the spec's own (shorter) one");
            Assert.Less(bike.RiderOffset.z, -expectedZ, "the rider reaches less far forward than back");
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
            // Keep it up a little longer (throttle and rear brake, as in scenario 9), then roll off and move forward to land.
            yield return BikeTestRig.SimulateSeconds(0.5f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = Hold(tm, wheelie.BalanceAngleDeg - 8f);
                return true;
            });
            Assert.AreEqual(0, crashes.Count, "the half-second hold does not loop out; pitch " + bike.Telemetry.PitchDeg);
            Assert.AreEqual(1, started, "WheelieStarted was raised once the front had been up for 0.5 s");
            float endTime = -1f;
            yield return BikeTestRig.SimulateSeconds(4f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Throttle = 0.1f, RiderWeight = 0.5f, Steer = BikeTestRig.BalanceSteer(tm) };
                if (results.Count > 0) { endTime = t; return false; }
                return true;
            });
            Assert.Greater(endTime, 0f, "WheelieEnded must be raised once the front wheel has been down for 0.1 s");
            var r = results[0];
            Assert.IsFalse(r.LoopedOut);
            Assert.IsFalse(r.Crashed);
            Assert.Greater(r.DistanceM, 3f, "distance travelled with the front up");
            Assert.Greater(r.DurationS, 0.5f);
            Assert.Greater(r.MaxAngleDeg, 15f);
            Assert.Greater(r.AverageSpeedMs, 5f);
            Assert.Greater(r.BalancePointDeg, 20f);
            Assert.GreaterOrEqual(r.LandingQuality, 0f);
            Assert.LessOrEqual(r.LandingQuality, 1f);
            Assert.Greater(r.Reward, 0, "a landed wheelie pays");
            Assert.AreEqual(wheelie.Scorer.Reward(r), r.Reward, "the event carries the scorer's money");
            Assert.IsTrue(wheelie.HasResult);
            Assert.AreEqual(r.Reward, wheelie.LastResult.Reward);
            Assert.AreEqual(r.DistanceM, wheelie.LastResult.DistanceM, 1e-4f);
            Assert.AreEqual(0, crashes.Count);
            yield return new WaitForFixedUpdate();      // SetWheelieInfo lands in the controller's next telemetry
            Assert.IsFalse(bike.Telemetry.WheelieActive, "telemetry no longer flags a wheelie");
            yield return BikeTestRig.SimulateSeconds(0.5f, t => { input.Next = new RiderInput { Throttle = 0.1f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) }; return true; });
            Assert.AreEqual(1, results.Count, "one wheelie, one WheelieEnded");
            Assert.AreEqual(1, started);
        }

        [UnityTest]
        public IEnumerator FrontBrakeInTheAir_StopsTheFrontWheel_AndTheLandingShakesTheBars()
        {
            // Design §7.4: the front brake does nothing in a wheelie except stop the front wheel; landing on it shakes the bars for 0.3 s.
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
            float rimSpeed = float.MaxValue;
            yield return BikeTestRig.SimulateSeconds(1f, t =>
            {
                var tm = bike.Telemetry;
                var hold = Hold(tm, wheelie.BalanceAngleDeg - 8f);
                hold.FrontBrake = 1f;
                input.Next = hold;
                rimSpeed = Mathf.Abs(bike.FrontWheel.rpm) * Units.RpmToRadS * bike.Spec.wheelRadiusM;
                return true;
            });
            Assert.AreEqual(0, crashes.Count, "the front brake does nothing to the wheelie itself; pitch " + bike.Telemetry.PitchDeg);
            Assert.IsFalse(bike.Telemetry.FrontGrounded, "still up after a second on the front brake");
            Assert.Less(rimSpeed, 0.3f * wheelie.GroundSpeedMs, "the front wheel has stopped in the air");
            Assert.AreEqual(0f, wheelie.LastTankSlapperS, 1e-6f);
            // Roll off and come down; the lever is released just before the wheel meets the road (it stays stopped in the air).
            yield return BikeTestRig.SimulateSeconds(4f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Throttle = 0.1f, RiderWeight = 0.5f, FrontBrake = tm.PitchDeg > 8f ? 1f : 0f, Steer = BikeTestRig.BalanceSteer(tm) };
                return results.Count == 0;
            });
            Assert.AreEqual(1, results.Count, "the wheelie landed");
            Assert.AreEqual(wheelie.tankSlapper.jitterS, wheelie.LastTankSlapperS, 1e-4f, "landing on the stopped wheel asked for the 0.3 s shake");
            Assert.Greater(wheelie.LastTankSlapperS, 0.25f);
        }

        [UnityTest]
        public IEnumerator CrashDuringAWheelie_EndsItUnpaid()
        {
            // Any crash that is not a loop-out: the wheelie was never landed, so it pays nothing (it used to be priced as a slam: half).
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
            yield return BikeTestRig.SimulateSeconds(1f, t => { input.Next = Hold(bike.Telemetry, wheelie.BalanceAngleDeg - 8f); return true; });
            Assert.IsTrue(wheelie.WheelieActive, "a counted wheelie is in progress; pitch " + bike.Telemetry.PitchDeg);
            Assert.AreEqual(0, results.Count);
            RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.Collision, SpeedMs = bike.Telemetry.SpeedMs, WasWheelie = true, Severity = 0.5f });
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, results.Count, "the crash ends the wheelie");
            Assert.IsTrue(results[0].Crashed);
            Assert.IsFalse(results[0].LoopedOut);
            Assert.Greater(results[0].DistanceM, 5f);
            Assert.AreEqual(0, results[0].Reward, "a wheelie that ended in a crash pays nothing");
            Assert.IsFalse(wheelie.LoopOutRaised);
            Assert.IsFalse(wheelie.WheelieActive);
            Assert.AreEqual(1, started);
        }

        [UnityTest]
        public IEnumerator LoopOutCalledBySomeoneElse_EndsTheWheelieAsALoopOut()
        {
            // The crash system has its own pitch rule; when it calls the loop-out first the wheelie must still end as one
            // (forfeited, counted in the summary, LOOP OUT on the HUD), not as a half-paid 'slam'.
            Spawn(8f);
            wheelie.balance.loopOutHardAngleDeg = 89f;      // this system would only call it at the very end...
            wheelie.balance.loopOutOffsetDeg = 80f;
            wheelie.balance.loopOutWhenBrakeCannotRecover = false;
            input.Next = new RiderInput { Throttle = 0.25f };
            yield return BikeTestRig.SimulateSeconds(0.3f);
            bool pastSixty = false;
            yield return BikeTestRig.SimulateSeconds(5f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = LiftInput(tm);
                if (tm.PitchDeg > 60f) { pastSixty = true; return false; }
                return true;
            });
            Assert.IsTrue(pastSixty, "held throttle takes the bike past 60°");
            Assert.AreEqual(0, crashes.Count, "nothing called yet");
            RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.LoopOut, SpeedMs = bike.Telemetry.SpeedMs, WasWheelie = true, Severity = 0.8f });
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, crashes.Count, "the wheelie system does not raise a second loop-out");
            Assert.IsTrue(wheelie.LoopOutRaised, "it adopts the external one");
            Assert.AreEqual(1, results.Count);
            Assert.IsTrue(results[0].LoopedOut, "ended as a loop-out");
            Assert.IsFalse(results[0].Crashed);
            Assert.AreEqual(0, results[0].Reward);
            Assert.AreEqual(1, started, "Started and Ended stay paired");
        }

        [UnityTest]
        public IEnumerator RequireRearGrounded_APitchedUpJumpIsNotRememberedForTheLanding()
        {
            // With the option on, a loop-out angle reached while the rear wheel is in the air must not be latched and fired at
            // touchdown once the bike has levelled out. Dropped from about a metre, nose 80° up, rotating nose-down at 160°/s.
            var spec = new BikeSpec();
            Spawn(0f, spec);
            wheelie.requireRearGroundedForLoopOut = true;
            var rot = Quaternion.Euler(-80f, 0f, 0f);
            bike.ResetTo(new Vector3(0f, 1.65f, 0f), rot, 0f);
            bike.Body.AddForce(Vector3.forward * 10f, ForceMode.VelocityChange);
            bike.Body.angularVelocity = Vector3.right * (160f * Mathf.Deg2Rad);     // nose-down (telemetry sign: negative pitch rate)
            input.Next = RiderInput.None;
            bool sawAirbornePastHardAngle = false, touchedDown = false;
            float touchdownPitch = 999f, afterTouchdown = 0f;
            yield return BikeTestRig.SimulateSeconds(2f, t =>
            {
                var tm = bike.Telemetry;
                if (!touchedDown && !tm.RearGrounded && tm.PitchDeg > wheelie.balance.loopOutHardAngleDeg) sawAirbornePastHardAngle = true;
                if (!touchedDown && tm.RearGrounded) { touchedDown = true; touchdownPitch = tm.PitchDeg; }
                if (!touchedDown) Assert.IsFalse(wheelie.LoopOut.LoopedOut, "nothing is decided, or remembered, while the rear wheel is in the air");
                else afterTouchdown += Time.fixedDeltaTime;
                return afterTouchdown < 0.2f;
            });
            Assert.IsTrue(sawAirbornePastHardAngle, "the bike really was past the hard angle in the air");
            Assert.IsTrue(touchedDown, "the rear wheel came down");
            Assert.Less(touchdownPitch, 60f, "levelled out before it landed; pitch " + touchdownPitch);
            Assert.AreEqual(0, crashes.Count, "no loop-out for a pitched-up jump");
            Assert.IsFalse(wheelie.LoopOutRaised);
            Assert.IsFalse(bike.IsCrashed);
        }
    }
}
