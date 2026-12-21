using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Wheelie
{
    public class WheelieAssistModelTests
    {
        const float Balance = 48f;

        static WheelieAssistModel Assist() => new WheelieAssistModel();

        [Test]
        public void NothingHappens_WhileTheFrontIsOnTheGround()
        {
            var a = Assist();
            var o = a.Shape(Balance + 5f, Balance, false);
            Assert.AreEqual(0f, o.RearBrake, 1e-6f);
            Assert.AreEqual(1f, o.ThrottleScale, 1e-6f);
            Assert.IsFalse(o.Active);
        }

        [Test]
        public void StartsAtNinetyPercentOfTheBalanceAngle()
        {
            var a = Assist();
            Assert.AreEqual(0.9f * Balance, a.StartPitchDeg(Balance), 1e-4f);
            Assert.AreEqual(0f, a.BrakeFraction(0.9f * Balance - 0.1f, Balance), 1e-6f, "below 0.9·θb: nothing");
            Assert.AreEqual(0f, a.BrakeFraction(10f, Balance), 1e-6f);
            Assert.Greater(a.BrakeFraction(0.9f * Balance + 0.5f, Balance), 0f, "just past it: some brake");
        }

        [Test]
        public void BrakeFollowsTheDesignFormula_AndIsCappedAtSixtyPercent()
        {
            var a = Assist();
            // b = clamp((θ − 0.9θb) / (0.1θb), 0, 0.6)
            float theta = 0.95f * Balance;
            float expected = (theta - 0.9f * Balance) / (0.1f * Balance);
            Assert.AreEqual(expected, a.BrakeFraction(theta, Balance), 1e-4f, "half way to balance: b = 0.5");
            Assert.AreEqual(0.5f, expected, 1e-4f);
            Assert.AreEqual(0.6f, a.BrakeFraction(Balance, Balance), 1e-4f, "capped at 0.6 at the balance point");
            Assert.AreEqual(0.6f, a.BrakeFraction(Balance + 20f, Balance), 1e-4f, "...and beyond it");
        }

        [Test]
        public void ThrottleIsReducedByTheSameFraction()
        {
            var a = Assist();
            var o = a.Shape(0.95f * Balance, Balance, true);
            Assert.AreEqual(0.5f, o.RearBrake, 1e-4f);
            Assert.AreEqual(0.5f, o.ThrottleScale, 1e-4f, "throttle × (1 − b)");
            Assert.IsTrue(o.Active);
            var full = a.Shape(Balance + 5f, Balance, true);
            Assert.AreEqual(0.6f, full.RearBrake, 1e-4f);
            Assert.AreEqual(0.4f, full.ThrottleScale, 1e-4f, "even at full assist 40 % of the throttle survives: a pinned throttle can still loop out");
        }

        [Test]
        public void NeverAddsThrust_SoItCannotPushPastTheBalancePoint()
        {
            var a = Assist();
            for (float pitch = -10f; pitch <= 90f; pitch += 2.5f)
            {
                var o = a.Shape(pitch, Balance, true);
                Assert.LessOrEqual(o.ThrottleScale, 1f, "pitch " + pitch);
                Assert.GreaterOrEqual(o.ThrottleScale, 0f);
                Assert.GreaterOrEqual(o.RearBrake, 0f);
                Assert.LessOrEqual(o.RearBrake, 0.6f);
            }
        }

        [Test]
        public void WithTheBrake_TheModelBringsTheNoseDown_FromJustPastBalance()
        {
            var spec = new BikeSpec { massKg = 200f, riderMassKg = 78f, wheelbaseM = 1.42f, cgHeightM = 0.58f, cgRearFraction = 0.66f / 1.42f };
            var bp = new BalancePointModel(spec);
            var a = Assist();
            float balance = bp.BalanceAngleDeg(0f);
            float pitch = balance + 2f, rate = 10f;
            const float dt = 0.01f;
            float hold = bp.RequiredDriveForceToHold(balance - 6f, 0f);     // the player holds a wheelie-sustaining throttle
            float maxPitch = pitch;
            for (int i = 0; i < 300; i++)
            {
                var o = a.Shape(pitch, balance, true);
                float drive = hold * o.ThrottleScale;
                float brake = o.RearBrake * bp.MaxRearBrakeForceN;
                bp.Step(ref pitch, ref rate, drive, brake, 15f, 0f, dt);
                maxPitch = MathUtil.Max(maxPitch, pitch);
            }
            Assert.Less(maxPitch, balance + 12f, "the assist's brake and throttle cut keep the bike out of the loop-out band; peaked at " + maxPitch);
            Assert.Less(pitch, balance, "and the nose is below balance after 3 s: " + pitch);
        }

        // ---------------------------------------------------------------- anticipation (pitch-rate lead)

        [Test]
        public void Anticipation_ActsOnThePitchTheBikeIsAboutToReach()
        {
            var a = Assist();
            Assert.AreEqual(0.3f, a.Config.LeadS, 1e-6f);
            Assert.AreEqual(0.95f, a.Config.PinnedThrottle, 1e-6f);
            Assert.AreEqual(20f + 0.3f * 80f, a.AnticipatedPitchDeg(20f, 80f, 0.5f), 1e-4f, "θ + lead·θ̇");
            Assert.AreEqual(20f, a.AnticipatedPitchDeg(20f, -80f, 0.5f), 1e-4f, "a nose-down rate is never anticipated: the assist does not let go early");
            Assert.AreEqual(20f, a.AnticipatedPitchDeg(20f, 0f, 0.5f), 1e-4f);

            // Coming up at 80°/s the brake is already on at 20°, long before 0.9·θb = 43.2°.
            var rising = a.Shape(20f, 80f, Balance, 0.8f, true);
            Assert.Greater(rising.RearBrake, 0f);
            Assert.Less(rising.ThrottleScale, 1f);
            Assert.AreEqual(a.BrakeFraction(44f, Balance), rising.RearBrake, 1e-4f, "the design formula, evaluated 0.3 s ahead");
            var steady = a.Shape(20f, 0f, Balance, 0.8f, true);
            Assert.AreEqual(0f, steady.RearBrake, 1e-6f, "the same pitch held steady: nothing");
            Assert.AreEqual(a.Shape(20f, Balance, true).RearBrake, steady.RearBrake, 1e-6f, "the three-argument form is the bare formula");
            Assert.IsFalse(a.Shape(20f, 80f, Balance, 0.8f, false).Active, "front wheel down: nothing, whatever the rate");

            // Still capped and still never adding thrust.
            var violent = a.Shape(45f, 400f, Balance, 0.5f, true);
            Assert.AreEqual(0.6f, violent.RearBrake, 1e-4f);
            Assert.AreEqual(0.4f, violent.ThrottleScale, 1e-4f);
        }

        [Test]
        public void APinnedThrottle_SwitchesTheAnticipationOff()
        {
            var a = Assist();
            Assert.AreEqual(1f, a.LeadFactor(0f), 1e-6f);
            Assert.AreEqual(1f, a.LeadFactor(0.8f), 1e-6f);
            Assert.AreEqual(1f, a.LeadFactor(0.95f), 1e-5f, "full anticipation up to the pinned threshold");
            Assert.AreEqual(0.5f, a.LeadFactor(0.975f), 1e-4f, "fading out above it");
            Assert.AreEqual(0f, a.LeadFactor(1f), 1e-6f, "gone at full throttle");
            Assert.AreEqual(0f, a.LeadFactor(3f), 1e-6f, "input is clamped");
            Assert.AreEqual(20f, a.AnticipatedPitchDeg(20f, 80f, 1f), 1e-4f, "pinned: the bare design formula");
            Assert.AreEqual(0f, a.Shape(20f, 80f, Balance, 1f, true).RearBrake, 1e-6f);

            var never = new WheelieAssistModel(new WheelieAssistModel.Settings { StartFraction = 0.9f, MaxBrake = 0.6f, ThrottleCutFraction = 1f, LeadS = 0.3f, PinnedThrottle = 1f });
            Assert.AreEqual(1f, never.LeadFactor(1f), 1e-6f, "PinnedThrottle = 1: the anticipation never fades");
            var none = new WheelieAssistModel(new WheelieAssistModel.Settings { StartFraction = 0.9f, MaxBrake = 0.6f, ThrottleCutFraction = 1f, LeadS = 0f, PinnedThrottle = 0.95f });
            Assert.AreEqual(20f, none.AnticipatedPitchDeg(20f, 80f, 0.5f), 1e-4f, "LeadS = 0: no anticipation at all");
        }

        // ---------------------------------------------------------------- the assist on a real engine (design §3.3 / §7.8)

        static WheelieSim Ride(BikeSpec spec, float throttle, float riderWeight, bool assist, float seconds = 8f, float leadS = -1f)
        {
            var sim = new WheelieSim(spec) { AssistOn = assist };
            if (leadS >= 0f) { var cfg = sim.Assist.Config; cfg.LeadS = leadS; sim.Assist.Config = cfg; }
            sim.Settle();
            return sim.Run(seconds, throttle, 0f, riderWeight);
        }

        [Test]
        public void SteadyThrottle_ThatLoopsOutUnassisted_IsHeldJustShortOfTheBalancePoint()
        {
            // The stock bike with the rider back: 80 % throttle goes over in about a second and a half on its own.
            var alone = Ride(new BikeSpec(), 0.8f, -1f, false);
            Assert.IsTrue(alone.LoopedOut, "without the assist 80 % throttle with the weight back loops out");
            Assert.Less(alone.LoopOutTimeS, 3f);

            var held = Ride(new BikeSpec(), 0.8f, -1f, true);
            float balance = held.BalanceDeg;
            Assert.IsFalse(held.LoopedOut, "the assist holds it; max pitch " + held.MaxPitchDeg + " balance " + balance);
            Assert.Less(held.MaxPitchDeg, balance, "it never even reaches the balance point");
            Assert.Greater(held.PitchDeg, 0.85f * balance, "and it does not kill the wheelie: the nose stays just short of balance (" + held.PitchDeg + ")");
            Assert.Less(MathUtil.Abs(held.PitchRateDegS), 2f, "settled, not oscillating");
            Assert.Greater(held.LastAssistBrake, 0.1f, "held by the rear brake and the throttle cut");
            Assert.Less(held.LastAssistBrake, 0.6f, "inside the assist's authority, not on its cap");
            Assert.IsTrue(held.Tracker.IsActive, "the wheelie is still going after 8 s");

            // The bare design formula (no anticipation) only delays the same loop-out by a few hundredths of a second:
            // the 10 % band in front of the balance point is crossed in about 0.05 s at 80–90°/s.
            var bare = Ride(new BikeSpec(), 0.8f, -1f, true, 8f, 0f);
            Assert.IsTrue(bare.LoopedOut, "without the lead the assist cannot stop it");
            Assert.Less(bare.LoopOutTimeS - alone.LoopOutTimeS, 0.3f);
        }

        [Test]
        public void EveryBike_AnyThrottleUpTo95Percent_NeverLoopsOutWithTheAssist()
        {
            int rescued = 0;
            var specs = new System.Collections.Generic.List<BikeSpec> { new BikeSpec() };
            foreach (var id in BikeCatalog.Ids) specs.Add(BikeCatalog.Get(id));
            foreach (var spec in specs)
            {
                foreach (float weight in new[] { -1f, 0f })
                {
                    foreach (float throttle in new[] { 0.7f, 0.8f, 0.9f, 0.95f })
                    {
                        string what = spec.id + " weight " + weight + " throttle " + throttle;
                        var alone = Ride(spec, throttle, weight, false);
                        var held = Ride(spec, throttle, weight, true);
                        Assert.IsFalse(held.LoopedOut, what + ": looped out at " + held.LoopOutTimeS + " s with the assist on");
                        Assert.Less(held.MaxPitchDeg, held.BalanceDeg + 1f, what + ": the assist does not let it past the balance point");
                        if (alone.LoopedOut)
                        {
                            rescued++;
                            Assert.Greater(held.PitchDeg, 0.8f * held.BalanceDeg, what + ": still a wheelie, just short of balance");
                        }
                    }
                }
            }
            Assert.GreaterOrEqual(rescued, 20, "the sweep really contains loop-outs for the assist to prevent");
        }

        [Test]
        public void PinnedThrottle_StillLoopsOut_TheAssistIsASafetyNetNotAnAutopilot()
        {
            // Design §7.8: with the throttle pinned above 0.95 the assist cannot fully prevent a loop-out. Stock first gear
            // makes about 0.97 g at 8 m/s rising to 1.4 g at the torque peak, against a 0.81 g lift threshold with the weight back.
            int cases = 0;
            var specs = new System.Collections.Generic.List<BikeSpec> { new BikeSpec() };
            foreach (var id in BikeCatalog.Ids) specs.Add(BikeCatalog.Get(id));
            foreach (var spec in specs)
            {
                foreach (float weight in new[] { -1f, 0f })
                {
                    var alone = Ride(spec, 1f, weight, false);
                    if (!alone.LoopedOut) continue;         // this bike cannot loop out in that position at all
                    cases++;
                    var pinned = Ride(spec, 1f, weight, true);
                    Assert.IsTrue(pinned.LoopedOut, spec.id + " weight " + weight + ": a pinned throttle beats the assist; pitch ended at " + pinned.PitchDeg);
                    Assert.GreaterOrEqual(pinned.LoopOutTimeS, alone.LoopOutTimeS - 0.011f, "the assist still never makes it worse");
                }
            }
            Assert.GreaterOrEqual(cases, 8);
            var stock = Ride(new BikeSpec(), 1f, -1f, true);
            Assert.IsTrue(stock.LoopedOut);
            Assert.AreEqual(1, stock.Ended, "the looped-out wheelie ends exactly once");
            Assert.IsTrue(stock.Result.LoopedOut);
            Assert.AreEqual(0, stock.Result.Reward);
        }

        [Test]
        public void AssistedWheelie_Pays60Percent()
        {
            // Hold with the assist for 4 s, roll off, land: the money is 60 % of what the scorer gives the same result unassisted.
            var sim = new WheelieSim { AssistOn = true };
            sim.Settle().Run(4f, 0.8f, 0f, -1f);
            Assert.IsFalse(sim.LoopedOut);
            for (int i = 0; i < 400 && sim.Ended == 0; i++) sim.Step(0.1f, 0f, -1f);
            Assert.AreEqual(1, sim.Ended, "rolling off the throttle lands it");
            Assert.IsFalse(sim.Result.LoopedOut);
            long unassisted = sim.Scorer.Reward(sim.Result, false);
            Assert.Greater(unassisted, 0);
            Assert.AreEqual(unassisted * 0.6, sim.Result.Reward, 1.0, "design §7.8: wheelie money × 0.6 with the assist on");
        }

        [Test]
        public void CustomSettings_AreHonoured()
        {
            var a = new WheelieAssistModel(new WheelieAssistModel.Settings { StartFraction = 0.8f, MaxBrake = 0.3f, ThrottleCutFraction = 0.5f, LeadS = 0.1f, PinnedThrottle = 0.5f });
            Assert.AreEqual(0.8f * Balance, a.StartPitchDeg(Balance), 1e-4f);
            var o = a.Shape(Balance, Balance, true);
            Assert.AreEqual(0.3f, o.RearBrake, 1e-4f);
            Assert.AreEqual(1f - 0.5f * 0.3f, o.ThrottleScale, 1e-4f);
            Assert.AreEqual(0f, a.BrakeFraction(30f, 0f), 1e-6f, "no balance angle: no assist");
            Assert.AreEqual(10f + 0.1f * 50f, a.AnticipatedPitchDeg(10f, 50f, 0.5f), 1e-4f, "full lead up to the custom pinned threshold");
            Assert.AreEqual(10f + 0.1f * 50f * 0.5f, a.AnticipatedPitchDeg(10f, 50f, 0.75f), 1e-4f, "half way between 0.5 and 1: half the lead");
        }
    }
}
