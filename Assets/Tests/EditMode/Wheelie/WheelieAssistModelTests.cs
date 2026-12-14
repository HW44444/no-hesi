using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Wheelie
{
    public class WheelieAssistModelTests
    {
        const float Balance = 48f;
        const float Mgh = 1600f;

        static WheelieAssistModel Assist() => new WheelieAssistModel();

        [Test]
        public void NoTorque_WhileTheFrontIsOnTheGround()
        {
            var a = Assist();
            Assert.AreEqual(0f, a.TorqueNm(10f, 0f, Balance, 1f, false, Mgh), 1e-6f);
            Assert.AreEqual(0f, a.TorqueNm(60f, 100f, Balance, 1f, false, Mgh), 1e-6f);
        }

        [Test]
        public void Target_IsBalanceMinusMargin()
        {
            Assert.AreEqual(Balance - 6f, Assist().TargetPitchDeg(Balance), 1e-6f);
        }

        [Test]
        public void BelowTarget_PushesNoseUp_LimitedToSmallAuthority()
        {
            var a = Assist();
            float t = a.TorqueNm(Balance - 7f, 0f, Balance, 1f, true, Mgh);
            Assert.AreEqual(120f, t, 1e-4f, "1° below the target: Kp × 1");
            float capped = a.TorqueNm(Balance - 30f, 0f, Balance, 1f, true, Mgh);
            Assert.AreEqual(0.1f * Mgh, capped, 1e-4f, "nose-up is capped at 10 % of m·g·h");
            Assert.AreEqual(0.5f * 0.1f * Mgh, a.TorqueNm(Balance - 30f, 0f, Balance, 1f, true, Mgh, 0.5f), 1e-4f, "spec authority scales the cap");
        }

        [Test]
        public void AboveTarget_PushesNoseDown_WithLargerAuthority()
        {
            var a = Assist();
            float t = a.TorqueNm(Balance - 4f, 0f, Balance, 1f, true, Mgh);
            Assert.AreEqual(-240f, t, 1e-4f, "2° above the target: −Kp × 2");
            float capped = a.TorqueNm(Balance + 20f, 100f, Balance, 1f, true, Mgh);
            Assert.AreEqual(-0.6f * Mgh, capped, 1e-4f, "nose-down is capped at 60 % of m·g·h");
        }

        [Test]
        public void RateTerm_DampsTheMotion()
        {
            var a = Assist();
            float still = a.TorqueNm(Balance - 6f, 0f, Balance, 1f, true, Mgh);
            float risingFast = a.TorqueNm(Balance - 6f, 20f, Balance, 1f, true, Mgh);
            float falling = a.TorqueNm(Balance - 6f, -5f, Balance, 1f, true, Mgh);
            Assert.AreEqual(0f, still, 1e-6f);
            Assert.AreEqual(-240f, risingFast, 1e-4f, "−Kd × 20");
            Assert.AreEqual(60f, falling, 1e-4f, "+Kd × 5");
        }

        [Test]
        public void NeverPushesNoseUp_AtOrBeyondTheBalancePoint_OrWithTheThrottleClosed()
        {
            var a = Assist();
            Assert.LessOrEqual(a.TorqueNm(Balance, -500f, Balance, 1f, true, Mgh), 0f, "huge nose-down rate at balance would ask for nose-up; refused");
            Assert.LessOrEqual(a.TorqueNm(Balance + 5f, -500f, Balance, 1f, true, Mgh), 0f);
            Assert.AreEqual(0f, a.TorqueNm(Balance - 20f, 0f, Balance, 0f, true, Mgh), 1e-6f, "throttle closed: the player wants the front down");
            Assert.AreEqual(0f, a.TorqueNm(Balance - 20f, 0f, Balance, 0.04f, true, Mgh), 1e-6f);
            Assert.Greater(a.TorqueNm(Balance - 20f, 0f, Balance, 0.06f, true, Mgh), 0f);
            Assert.Less(a.TorqueNm(Balance - 2f, 0f, Balance, 0f, true, Mgh), 0f, "nose-down still works with the throttle closed");
        }

        [Test]
        public void CannotHoldAWheelieByItself()
        {
            var spec = new BikeSpec { massKg = 200f, riderMassKg = 78f, wheelbaseM = 1.42f, cgHeightM = 0.58f, cgRearFraction = 0.66f / 1.42f };
            var bp = new BalancePointModel(spec);
            var a = Assist();
            float balance = bp.BalanceAngleDeg(0f);
            float target = a.TargetPitchDeg(balance);
            float maxNoseUp = a.TorqueNm(target - 40f, 0f, balance, 1f, true, bp.MghNm, spec.wheelieControlAuthority);
            Assert.Less(maxNoseUp, -bp.GravityMomentNm(target, 0f), "the strongest nose-up help is weaker than gravity at the target");

            // Integrate with zero drive: the assist alone lets the front come down.
            float pitch = target, rate = 0f;
            const float dt = 0.01f;
            for (int i = 0; i < 300; i++)
            {
                float torque = a.TorqueNm(pitch, rate, balance, 1f, true, bp.MghNm, spec.wheelieControlAuthority);
                float accel = (bp.NetMomentNm(pitch, rate, 0f, 0f, 0f, 0f) + torque) / bp.PitchInertiaAboutPivot(0f) * MathUtil.Rad2Deg;
                rate += accel * dt;
                pitch += rate * dt;
            }
            Assert.Less(pitch, target - 5f, "without throttle the front falls despite the assist: " + pitch);
        }

        [Test]
        public void WithTheHoldingThrottle_TheAssistSettlesNearTheTarget_WithoutPassingBalance()
        {
            var spec = new BikeSpec { massKg = 200f, riderMassKg = 78f, wheelbaseM = 1.42f, cgHeightM = 0.58f, cgRearFraction = 0.66f / 1.42f };
            var bp = new BalancePointModel(spec);
            var a = Assist();
            float balance = bp.BalanceAngleDeg(0f);
            float target = a.TargetPitchDeg(balance);
            float hold = bp.RequiredDriveForceToHold(target, 0f);
            float pitch = target + 4f, rate = 15f;      // 2° under balance, still rotating up
            const float dt = 0.01f;
            float maxPitch = pitch;
            for (int i = 0; i < 600; i++)
            {
                float torque = a.TorqueNm(pitch, rate, balance, 1f, true, bp.MghNm, spec.wheelieControlAuthority);
                float accel = (bp.NetMomentNm(pitch, rate, hold, 0f, 0f, 0f) + torque) / bp.PitchInertiaAboutPivot(0f) * MathUtil.Rad2Deg;
                rate += accel * dt;
                pitch += rate * dt;
                maxPitch = MathUtil.Max(maxPitch, pitch);
            }
            Assert.Less(maxPitch, balance, "never pushed past the balance point");
            Assert.AreEqual(target, pitch, 1.5f, "settles close to the target within 6 s");
            Assert.Less(MathUtil.Abs(rate), 5f);
        }

        [Test]
        public void ZeroAuthorityOrMgh_GivesNoTorque()
        {
            var a = Assist();
            Assert.AreEqual(0f, a.TorqueNm(10f, 0f, Balance, 1f, true, 0f), 1e-6f);
            Assert.AreEqual(0f, a.TorqueNm(10f, 0f, Balance, 1f, true, Mgh, 0f), 1e-6f);
            var cfg = a.Config; cfg.KpNmPerDeg = 100f; a.Config = cfg;
            Assert.AreEqual(100f, a.TorqueNm(Balance - 7f, 0f, Balance, 1f, true, Mgh), 1e-4f);
        }
    }
}
