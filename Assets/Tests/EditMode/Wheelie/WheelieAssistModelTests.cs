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

        [Test]
        public void PinnedThrottle_StillLoopsOut_TheAssistIsASafetyNetNotAnAutopilot()
        {
            // Design §7.8: with the throttle pinned the assist cannot fully prevent a loop-out. First-gear thrust of a
            // litre bike is about 1.3 × weight; even with the 60 % brake and 40 % of the throttle left, thrust wins.
            var spec = new BikeSpec { massKg = 200f, riderMassKg = 78f, wheelbaseM = 1.42f, cgHeightM = 0.58f, cgRearFraction = 0.66f / 1.42f };
            var bp = new BalancePointModel(spec);
            var detector = new LoopOutDetector(bp);
            var a = Assist();
            float balance = bp.BalanceAngleDeg(0f);
            float fullThrust = 1.3f * bp.WeightN;
            const float dt = 0.01f;
            float pitch = 0f, rate = 0f;
            bool looped = false;
            for (int i = 0; i < 1000 && !looped; i++)
            {
                var o = a.Shape(pitch, balance, pitch > 0.5f);
                bp.Step(ref pitch, ref rate, fullThrust * o.ThrottleScale, o.RearBrake * bp.MaxRearBrakeForceN, 15f, 0f, dt);
                looped = detector.Step(pitch, rate, 0f, dt);
            }
            Assert.IsTrue(looped, "pinned throttle beats the assist; pitch ended at " + pitch);
        }

        [Test]
        public void CustomSettings_AreHonoured()
        {
            var a = new WheelieAssistModel(new WheelieAssistModel.Settings { StartFraction = 0.8f, MaxBrake = 0.3f, ThrottleCutFraction = 0.5f });
            Assert.AreEqual(0.8f * Balance, a.StartPitchDeg(Balance), 1e-4f);
            var o = a.Shape(Balance, Balance, true);
            Assert.AreEqual(0.3f, o.RearBrake, 1e-4f);
            Assert.AreEqual(1f - 0.5f * 0.3f, o.ThrottleScale, 1e-4f);
            Assert.AreEqual(0f, a.BrakeFraction(30f, 0f), 1e-6f, "no balance angle: no assist");
        }
    }
}
