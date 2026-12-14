using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Crash
{
    public class ReleaseDecisionTests
    {
        static ReleaseInputs Riding(float speed = 30f, float lean = 20f, float maxLean = 58f) => new ReleaseInputs
        {
            SpeedMs = speed, LeanDeg = lean, MaxLeanDeg = maxLean,
        };

        [Test]
        public void NominalRiding_NoRelease()
        {
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(Riding()));
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(Riding(lean: 57f)));
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(Riding(lean: -63f)), "6 deg over the limit but not for long enough");
        }

        [TestCase(6.1f, true)]
        [TestCase(6.0f, false)]
        [TestCase(0f, false)]
        [TestCase(40f, true)]
        public void CollisionImpulse_ThresholdIsSixMetresPerSecond(float impulse, bool expected)
        {
            var i = Riding(); i.ImpulsePerKg = impulse;
            Assert.AreEqual(expected ? ReleaseKind.Collision : ReleaseKind.None, CrashSeverity.ReleaseDecision(i));
        }

        [TestCase(9.1f, true, true)]
        [TestCase(9.0f, true, false)]
        [TestCase(20f, false, false)]
        public void ClosingSpeed_OnlyCountsIntoSolidObjects(float closing, bool solid, bool expected)
        {
            var i = Riding(); i.ClosingSpeedMs = closing; i.HitSolidObject = solid;
            Assert.AreEqual(expected ? ReleaseKind.Collision : ReleaseKind.None, CrashSeverity.ReleaseDecision(i));
        }

        [Test]
        public void OverLeanWithBothWheelsDown_IsLowSide_AfterTheGraceTime()
        {
            var i = Riding(lean: 65f); i.OverLeanGroundedS = 0.05f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i));
            i.OverLeanGroundedS = 0.11f;
            Assert.AreEqual(ReleaseKind.LowSide, CrashSeverity.ReleaseDecision(i));
            i.LeanDeg = -65f;
            Assert.AreEqual(ReleaseKind.LowSide, CrashSeverity.ReleaseDecision(i), "sign independent");
            i.LeanDeg = 63.9f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "inside the margin is not a low-side");
        }

        [TestCase(70.1f, true)]
        [TestCase(-70.1f, true)]
        [TestCase(69.9f, false)]
        public void LeanPastSeventy_IsAFall(float lean, bool expected)
        {
            var i = Riding(lean: lean);
            Assert.AreEqual(expected ? ReleaseKind.Fall : ReleaseKind.None, CrashSeverity.ReleaseDecision(i));
        }

        [Test]
        public void FrontSlipSpike_IsLowSide_OnlyWhenLeanedAndMoving()
        {
            var i = Riding(lean: 40f); i.FrontSlipSpike = true;
            Assert.AreEqual(ReleaseKind.LowSide, CrashSeverity.ReleaseDecision(i));
            i.LeanDeg = 30f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "35 deg needed");
            i.LeanDeg = 40f; i.SpeedMs = 2f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "walking pace slip is noise");
        }

        [Test]
        public void RearSlipSnap_IsHighSide_OnlyWhenLeaned()
        {
            var i = Riding(lean: 32f); i.RearSlipSnap = true;
            Assert.AreEqual(ReleaseKind.HighSide, CrashSeverity.ReleaseDecision(i));
            i.LeanDeg = -32f;
            Assert.AreEqual(ReleaseKind.HighSide, CrashSeverity.ReleaseDecision(i));
            i.LeanDeg = 25f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i));
        }

        [Test]
        public void LoopOut_FlagWins_OverLeanCauses()
        {
            var i = Riding(lean: 75f); i.LoopOut = true; i.RearSlipSnap = true;
            Assert.AreEqual(ReleaseKind.LoopOut, CrashSeverity.ReleaseDecision(i));
        }

        [Test]
        public void PriorityOrder_CollisionOverEverything_FallOverSlip_HighSideOverLowSide()
        {
            var i = Riding(lean: 75f); i.LoopOut = true; i.ImpulsePerKg = 10f; i.RearSlipSnap = true; i.FrontSlipSpike = true; i.OverLeanGroundedS = 1f;
            Assert.AreEqual(ReleaseKind.Collision, CrashSeverity.ReleaseDecision(i));
            i.ImpulsePerKg = 0f;
            Assert.AreEqual(ReleaseKind.LoopOut, CrashSeverity.ReleaseDecision(i));
            i.LoopOut = false;
            Assert.AreEqual(ReleaseKind.Fall, CrashSeverity.ReleaseDecision(i));
            i.LeanDeg = 66f;
            Assert.AreEqual(ReleaseKind.HighSide, CrashSeverity.ReleaseDecision(i));
            i.RearSlipSnap = false;
            Assert.AreEqual(ReleaseKind.LowSide, CrashSeverity.ReleaseDecision(i), "front washout");
            i.FrontSlipSpike = false;
            Assert.AreEqual(ReleaseKind.LowSide, CrashSeverity.ReleaseDecision(i), "over-lean with both wheels down");
            i.OverLeanGroundedS = 0f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i));
        }

        [Test]
        public void CustomThresholds_AreHonoured()
        {
            var t = ReleaseThresholds.Default;
            t.CollisionImpulsePerKg = 12f;
            t.FallLeanDeg = 80f;
            var i = Riding(lean: 75f); i.ImpulsePerKg = 10f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i, t));
            i.ImpulsePerKg = 13f;
            Assert.AreEqual(ReleaseKind.Collision, CrashSeverity.ReleaseDecision(i, t));
        }

        [TestCase(ReleaseKind.LowSide, CrashCause.LowSide)]
        [TestCase(ReleaseKind.HighSide, CrashCause.HighSide)]
        [TestCase(ReleaseKind.Collision, CrashCause.Collision)]
        [TestCase(ReleaseKind.LoopOut, CrashCause.LoopOut)]
        [TestCase(ReleaseKind.Fall, CrashCause.Fall)]
        public void ToCrashCause_Maps(ReleaseKind kind, CrashCause cause)
        {
            Assert.AreEqual(cause, CrashSeverity.ToCrashCause(kind));
        }
    }

    public class CrashDetectorTests
    {
        const float Dt = 0.01f;
        const float MaxLean = 58f;

        static CrashDetector.Input Riding(float speed = 30f, float lean = 20f, float frontSlip = 0.1f, float rearSlip = 0.15f) => new CrashDetector.Input
        {
            SpeedMs = speed, LeanDeg = lean, PitchDeg = 2f, FrontGrounded = true, RearGrounded = true, FrontSlip = frontSlip, RearSlip = rearSlip,
        };

        [Test]
        public void ThousandsOfNominalSteps_NeverRelease()
        {
            var d = new CrashDetector();
            for (int k = 0; k < 20000; k++)
            {
                float t = k * Dt;
                var i = Riding(speed: 20f + 30f * MathUtil.Abs(MathUtil.Sin(t * 0.1f)), lean: 55f * MathUtil.Sin(t * 0.7f), frontSlip: 0.3f * MathUtil.Abs(MathUtil.Sin(t * 3f)), rearSlip: 0.5f * MathUtil.Abs(MathUtil.Sin(t * 2f)));
                Assert.AreEqual(ReleaseKind.None, d.Step(in i, MaxLean, Dt), "step " + k);
            }
        }

        [Test]
        public void OverLean_NeedsBothWheelsDownForOverATenthOfASecond()
        {
            var d = new CrashDetector();
            var i = Riding(lean: 66f);
            int steps = 0;
            ReleaseKind k = ReleaseKind.None;
            while (k == ReleaseKind.None && steps < 100) { k = d.Step(in i, MaxLean, Dt); steps++; }
            Assert.AreEqual(ReleaseKind.LowSide, k);
            Assert.That(steps, Is.InRange(11, 12), "0.1 s at 100 Hz plus one step");

            d.Reset();
            i.FrontGrounded = false;
            for (int n = 0; n < 200; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in i, MaxLean, Dt), "front in the air never counts");
            Assert.AreEqual(0f, d.OverLeanGroundedS, 1e-6f);
        }

        [Test]
        public void OverLeanTimer_ResetsWhenTheLeanComesBack()
        {
            var d = new CrashDetector();
            var over = Riding(lean: 66f);
            var ok = Riding(lean: 50f);
            for (int n = 0; n < 8; n++) d.Step(in over, MaxLean, Dt);
            d.Step(in ok, MaxLean, Dt);
            Assert.AreEqual(0f, d.OverLeanGroundedS, 1e-6f);
            for (int n = 0; n < 8; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in over, MaxLean, Dt));
        }

        [Test]
        public void Fall_IsImmediate()
        {
            var d = new CrashDetector();
            var i = Riding(speed: 3f, lean: 75f);
            Assert.AreEqual(ReleaseKind.Fall, d.Step(in i, MaxLean, Dt));
        }

        [Test]
        public void FrontSlipSpike_WhileLeaned_IsLowSide()
        {
            var d = new CrashDetector();
            var grip = Riding(lean: 45f, frontSlip: 0.2f);
            for (int n = 0; n < 50; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in grip, MaxLean, Dt));
            var spike = Riding(lean: 45f, frontSlip: 1.2f);
            Assert.AreEqual(ReleaseKind.LowSide, d.Step(in spike, MaxLean, Dt));
        }

        [Test]
        public void FrontSlipSpike_NeedsAPriorGripState_AndAShortWindow()
        {
            var d = new CrashDetector();
            var spike = Riding(lean: 45f, frontSlip: 1.2f);
            for (int n = 0; n < 50; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in spike, MaxLean, Dt), "already sliding from the start is not a spike");

            d.Reset();
            var grip = Riding(lean: 45f, frontSlip: 0.2f);
            var middle = Riding(lean: 45f, frontSlip: 0.6f);
            for (int n = 0; n < 20; n++) d.Step(in grip, MaxLean, Dt);
            for (int n = 0; n < 30; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in middle, MaxLean, Dt));   // 0.3 s of moderate slip
            Assert.AreEqual(ReleaseKind.None, d.Step(in spike, MaxLean, Dt), "the slide built up slowly; the tyre model handles it");
        }

        [Test]
        public void FrontSlipSpike_Upright_IsIgnored()
        {
            var d = new CrashDetector();
            var grip = Riding(lean: 10f, frontSlip: 0.2f);
            for (int n = 0; n < 50; n++) d.Step(in grip, MaxLean, Dt);
            var spike = Riding(lean: 10f, frontSlip: 1.2f);
            Assert.AreEqual(ReleaseKind.None, d.Step(in spike, MaxLean, Dt));
        }

        [Test]
        public void RearGripSnap_WhileLeaned_IsHighSide()
        {
            var d = new CrashDetector();
            var sliding = Riding(lean: 40f, rearSlip: 0.9f);
            for (int n = 0; n < 30; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in sliding, MaxLean, Dt));
            Assert.IsTrue(d.HighSideArmed);
            var gripped = Riding(lean: 40f, rearSlip: 0.05f);
            Assert.AreEqual(ReleaseKind.HighSide, d.Step(in gripped, MaxLean, Dt));
        }

        [Test]
        public void RearGripSnap_SlowRecovery_IsNotAHighSide()
        {
            var d = new CrashDetector();
            var sliding = Riding(lean: 40f, rearSlip: 0.9f);
            var easing = Riding(lean: 40f, rearSlip: 0.4f);
            var gripped = Riding(lean: 40f, rearSlip: 0.05f);
            for (int n = 0; n < 30; n++) d.Step(in sliding, MaxLean, Dt);
            for (int n = 0; n < 20; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in easing, MaxLean, Dt));   // 0.2 s easing out
            Assert.AreEqual(ReleaseKind.None, d.Step(in gripped, MaxLean, Dt));
            Assert.IsFalse(d.HighSideArmed);
        }

        [Test]
        public void RearGripSnap_Upright_IsNotAHighSide()
        {
            var d = new CrashDetector();
            var sliding = Riding(lean: 10f, rearSlip: 0.9f);
            for (int n = 0; n < 30; n++) d.Step(in sliding, MaxLean, Dt);
            var gripped = Riding(lean: 10f, rearSlip: 0.05f);
            Assert.AreEqual(ReleaseKind.None, d.Step(in gripped, MaxLean, Dt), "a wheelspin launch is not a high-side");
        }

        [Test]
        public void CollisionInputs_PassStraightThrough()
        {
            var d = new CrashDetector();
            var i = Riding(); i.ImpulsePerKg = 7f;
            Assert.AreEqual(ReleaseKind.Collision, d.Step(in i, MaxLean, Dt));
            Assert.AreEqual(7f, d.LastInputs.ImpulsePerKg, 1e-6f);
            d.Reset();
            i = Riding(); i.ClosingSpeedMs = 12f; i.HitSolidObject = true;
            Assert.AreEqual(ReleaseKind.Collision, d.Step(in i, MaxLean, Dt));
            d.Reset();
            i.HitSolidObject = false;
            Assert.AreEqual(ReleaseKind.None, d.Step(in i, MaxLean, Dt));
        }

        [Test]
        public void LoopOutFallback_PitchPastHardAngle()
        {
            var d = new CrashDetector();
            var i = Riding(); i.PitchDeg = 83f; i.FrontGrounded = false;
            Assert.AreEqual(ReleaseKind.LoopOut, d.Step(in i, MaxLean, Dt));
            d.Reset();
            i.PitchDeg = 70f;
            Assert.AreEqual(ReleaseKind.None, d.Step(in i, MaxLean, Dt), "below the fallback angle the wheelie system decides");
        }

        [Test]
        public void Reset_ClearsHistories()
        {
            var d = new CrashDetector();
            var sliding = Riding(lean: 40f, rearSlip: 0.9f);
            for (int n = 0; n < 5; n++) d.Step(in sliding, MaxLean, Dt);
            var over = Riding(lean: 66f);
            for (int n = 0; n < 5; n++) d.Step(in over, MaxLean, Dt);
            d.Reset();
            Assert.AreEqual(0f, d.OverLeanGroundedS, 1e-6f);
            Assert.IsFalse(d.HighSideArmed);
            Assert.AreEqual(ReleaseKind.None, d.LastDecision);
            var gripped = Riding(lean: 40f, rearSlip: 0.05f);
            Assert.AreEqual(ReleaseKind.None, d.Step(in gripped, MaxLean, Dt));
        }
    }
}
