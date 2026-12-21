using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Wheelie
{
    /// <summary>
    /// The PlayMode wheelie scenarios (WheelieScenarioTests 8, 9, 11 and the WheelieEnded test) replayed on the
    /// one-degree-of-freedom model with the same input scripts and the same controller gains. Unity is not available
    /// outside the editor, so this is what keeps those scripts honest: a controller that cannot hold the model's bike
    /// will not hold the Rigidbody's either.
    /// </summary>
    public class WheelieScenarioModelTests
    {
        // The gains of WheelieScenarioTests.Hold.
        const float ThrottleBase = 0.5f, ThrottlePerDeg = 0.06f, ThrottlePerDegS = 0.008f, BrakePerDeg = 0.05f, BrakePerDegS = 0.01f;

        static void Lift(WheelieSim sim, float untilPitchDeg = 15f, float maxSeconds = 3f)
        {
            int steps = (int)(maxSeconds / WheelieSim.Dt);
            for (int i = 0; i < steps; i++)
            {
                sim.Step(1f, 0f, -1f);
                if (!sim.FrontGrounded && sim.PitchDeg > untilPitchDeg) return;
            }
        }

        static void HoldStep(WheelieSim sim, float targetDeg, bool withRearBrake)
        {
            float throttle = MathUtil.Clamp01(ThrottleBase + ThrottlePerDeg * (targetDeg - sim.PitchDeg) - ThrottlePerDegS * sim.PitchRateDegS);
            float brake = withRearBrake ? MathUtil.Clamp01(BrakePerDeg * (sim.PitchDeg - targetDeg) + BrakePerDegS * sim.PitchRateDegS) : 0f;
            sim.Step(throttle, brake, -1f);
        }

        [Test]
        public void Scenario8_WeightBackFullThrottle_LiftsPast15DegreesWithinTwoSeconds()
        {
            var sim = new WheelieSim().Settle();
            Assert.AreEqual(1, sim.Engine.Gear, "8 m/s puts the stock bike in first");
            float t0 = sim.TimeS;
            Lift(sim, 15f, 2f);
            Assert.Greater(sim.PitchDeg, 15f, "the front comes up past 15°");
            Assert.Less(sim.TimeS - t0, 2f);
            Assert.AreEqual(-1f, sim.RiderWeight, 1e-3f, "the rider is fully back by then");
            Assert.IsFalse(sim.LoopedOut);
        }

        [Test]
        public void Scenario9_ThrottleAndRearBrakeController_HoldsNearTheTarget_ThrottleAloneLoopsOut()
        {
            // Throttle only: by the time the controller has closed the throttle the bike is still rotating at 80°/s a few
            // degrees short of balance, and engine braking cannot stop it.
            var open = new WheelieSim().Settle();
            Lift(open);
            for (int i = 0; i < 500 && !open.LoopedOut; i++) HoldStep(open, open.BalanceDeg - 6f, false);
            Assert.IsTrue(open.LoopedOut, "a throttle-only hold cannot catch the stock bike coming up at 80–90°/s");

            // With the rear brake in the loop (what a rider does) it holds.
            var sim = new WheelieSim().Settle();
            Lift(sim);
            float entryRate = sim.PitchRateDegS;
            Assert.Greater(entryRate, 60f, "the hold starts with the bike still rotating up fast");
            bool inBand = false;
            for (int i = 0; i < 200 && !inBand; i++)
            {
                HoldStep(sim, sim.BalanceDeg - 6f, true);
                inBand = MathUtil.Abs(sim.PitchDeg - (sim.BalanceDeg - 6f)) < 8f;
            }
            Assert.IsTrue(inBand, "reaches the band within 2 s");
            float min = float.MaxValue, max = float.MinValue;
            int grounded = 0;
            for (int i = 0; i < 300; i++)
            {
                HoldStep(sim, sim.BalanceDeg - 6f, true);
                min = MathUtil.Min(min, sim.PitchDeg);
                max = MathUtil.Max(max, sim.PitchDeg);
                if (sim.FrontGrounded) grounded++;
            }
            float target = sim.BalanceDeg - 6f;
            Assert.IsFalse(sim.LoopedOut, "no loop-out while holding; max pitch " + max);
            Assert.AreEqual(0, grounded, "the front stays up for the whole 3 s");
            Assert.LessOrEqual(max, target + 8f, "well inside the PlayMode scenario's ±12° band (max " + max + ", target " + target + ")");
            Assert.GreaterOrEqual(min, target - 8f, "min " + min + ", target " + target);
            Assert.Less(max, sim.BalanceDeg, "and it never crosses the balance point");
            Assert.IsTrue(sim.Tracker.IsActive);
            Assert.Greater(sim.Tracker.Current.DurationS, 3f);
        }

        [Test]
        public void Scenario11_HeldThrottleWithWeightBack_LoopsOutWithinFiveSeconds_AndEndsTheWheelieOnce()
        {
            var sim = new WheelieSim().Settle();
            float t0 = sim.TimeS;
            sim.Run(5f, 1f, 0f, -1f);
            Assert.IsTrue(sim.LoopedOut);
            Assert.Less(sim.LoopOutTimeS - t0, 5f);
            Assert.Greater(sim.LoopOutPitchDeg, sim.BalanceDeg, "called past the balance point");
            Assert.AreEqual(1, sim.Ended, "one WheelieEnded for the loop-out");
            Assert.IsTrue(sim.Result.LoopedOut);
            Assert.AreEqual(0, sim.Result.Reward, "a loop-out forfeits the money");
            for (int i = 0; i < 100; i++) sim.Step(1f, 0f, -1f);
            Assert.AreEqual(1, sim.Ended, "and no second one afterwards");
        }

        [Test]
        public void WheelieEnded_HoldHalfASecondThenRollOff_LandsAndPays()
        {
            var sim = new WheelieSim().Settle();
            Lift(sim);
            for (int i = 0; i < 50; i++) HoldStep(sim, sim.BalanceDeg - 8f, true);
            Assert.IsFalse(sim.LoopedOut, "the half-second hold does not loop out; pitch " + sim.PitchDeg);
            Assert.AreEqual(1, sim.Started, "the wheelie has counted by now (front up for more than 0.5 s)");
            for (int i = 0; i < 400 && sim.Ended == 0; i++) sim.Step(0.1f, 0f, 0.5f);
            Assert.AreEqual(1, sim.Ended, "rolling off brings the front down and ends the wheelie");
            var r = sim.Result;
            Assert.IsFalse(r.LoopedOut);
            Assert.IsFalse(r.Crashed);
            Assert.Greater(r.DistanceM, 3f);
            Assert.Greater(r.DurationS, 0.5f);
            Assert.Greater(r.MaxAngleDeg, 15f);
            Assert.Greater(r.LandingPitchRateDegS, 0f);
            Assert.Greater(r.Reward, 0, "a landed wheelie pays");
        }

        [Test]
        public void Landing_RollingOffIsHardButPaysInFull_StampingOnTheRearBrakeIsASlamAndPaysHalf()
        {
            WheelieSim Held()
            {
                var sim = new WheelieSim().Settle();
                Lift(sim);
                for (int i = 0; i < 300; i++) HoldStep(sim, sim.BalanceDeg - 6f, true);
                return sim;
            }

            var gentle = Held();
            for (int i = 0; i < 400 && gentle.Ended == 0; i++) gentle.Step(0.1f, 0f, -1f);
            Assert.AreEqual(1, gentle.Ended);
            Assert.Less(gentle.Result.LandingPitchRateDegS, 140f, "rolling off to 10 % throttle lands below the slam rate");
            Assert.Greater(gentle.Result.LandingQuality, WheelieTracker.SlamLandingQuality);
            Assert.IsFalse(gentle.Scorer.IsSlam(gentle.Result));
            Assert.AreEqual(1f, gentle.Scorer.Score(gentle.Result).LandingScale, 1e-6f, "paid in full (it used to be halved from 45°/s)");

            var stamped = Held();
            for (int i = 0; i < 400 && stamped.Ended == 0; i++) stamped.Step(0f, 0.6f, -1f);
            Assert.AreEqual(1, stamped.Ended);
            Assert.Greater(stamped.Result.LandingPitchRateDegS, 140f, "throttle shut and 60 % rear brake slams the front down");
            Assert.IsTrue(stamped.Scorer.IsSlam(stamped.Result));
            Assert.AreEqual(0.5f, stamped.Scorer.Score(stamped.Result).LandingScale, 1e-6f, "design §7.9: a Slam halves the money");
            Assert.Greater(stamped.Result.Reward, 0);
            Assert.Less(stamped.Result.Reward, gentle.Result.Reward);
        }
    }
}
