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
        public void FrontWashout_IsLowSide_OnlyWhenLeanedAndMoving()
        {
            var i = Riding(lean: 40f); i.FrontWashout = true;
            Assert.AreEqual(ReleaseKind.LowSide, CrashSeverity.ReleaseDecision(i));
            i.LeanDeg = 31f;
            Assert.AreEqual(ReleaseKind.LowSide, CrashSeverity.ReleaseDecision(i), "design §8.2: front slip with lean above 30°");
            i.LeanDeg = -31f;
            Assert.AreEqual(ReleaseKind.LowSide, CrashSeverity.ReleaseDecision(i));
            i.LeanDeg = 30f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "more than 30° needed");
            i.LeanDeg = 40f; i.SpeedMs = 2f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "walking pace slip is noise");
        }

        [Test]
        public void RearSlipSnap_IsHighSide_OnlyWhenLeaned()
        {
            var i = Riding(lean: 36f); i.RearSlipSnap = true;
            Assert.AreEqual(ReleaseKind.HighSide, CrashSeverity.ReleaseDecision(i));
            i.LeanDeg = -36f;
            Assert.AreEqual(ReleaseKind.HighSide, CrashSeverity.ReleaseDecision(i));
            i.LeanDeg = 34f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "design §8.2: a grip snap is a high-side only while leaned past 35°; at 34° it is still ridable");
            i.LeanDeg = 25f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i));
        }

        [Test]
        public void LeanGates_MatchTheDesign()
        {
            var t = ReleaseThresholds.Default;
            Assert.AreEqual(30f, t.FrontSlipLeanDeg, 1e-6f, "front washout: lean > 30°");
            Assert.AreEqual(35f, t.HighSideLeanDeg, 1e-6f, "high-side: leaned > 35°");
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
            var i = Riding(lean: 75f); i.LoopOut = true; i.ImpulsePerKg = 10f; i.RearSlipSnap = true; i.FrontWashout = true; i.OverLeanGroundedS = 1f;
            Assert.AreEqual(ReleaseKind.Collision, CrashSeverity.ReleaseDecision(i));
            i.ImpulsePerKg = 0f;
            Assert.AreEqual(ReleaseKind.LoopOut, CrashSeverity.ReleaseDecision(i));
            i.LoopOut = false;
            Assert.AreEqual(ReleaseKind.Fall, CrashSeverity.ReleaseDecision(i));
            i.LeanDeg = 66f;
            Assert.AreEqual(ReleaseKind.HighSide, CrashSeverity.ReleaseDecision(i));
            i.RearSlipSnap = false;
            Assert.AreEqual(ReleaseKind.LowSide, CrashSeverity.ReleaseDecision(i), "front washout");
            i.FrontWashout = false;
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

        [Test]
        public void ExtremeLean_NeedsLeanPastFifty_AndASlideForFifteenHundredths()
        {
            var i = Riding(lean: 52f); i.ExtremeLeanSlideS = 0.14f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "not long enough");
            i.ExtremeLeanSlideS = 0.15f;
            Assert.AreEqual(ReleaseKind.ExtremeLean, CrashSeverity.ReleaseDecision(i));
            i.LeanDeg = -52f;
            Assert.AreEqual(ReleaseKind.ExtremeLean, CrashSeverity.ReleaseDecision(i), "sign independent");
            i.LeanDeg = 49f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "a slide at 49° is the tyre model's business");
            i.LeanDeg = 52f; i.SpeedMs = 2f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "walking pace slip is noise");
            i.SpeedMs = 30f; i.FrontWashout = true;
            Assert.AreEqual(ReleaseKind.LowSide, CrashSeverity.ReleaseDecision(i), "a front washout is named first");
        }

        [Test]
        public void LandingWashout_IsALowSide_WhenMoving()
        {
            var i = Riding(lean: 25f); i.LandingWashout = true;
            Assert.AreEqual(ReleaseKind.LowSide, CrashSeverity.ReleaseDecision(i));
            i.SpeedMs = 1f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "dropping the front at walking pace is not a washout");
        }

        [Test]
        public void RiderContact_IsACollision_FromOneMetrePerSecond()
        {
            var i = Riding(); i.RiderContact = true; i.RiderContactSpeedMs = 0.5f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "leaning on a barrier at a standstill is a nudge");
            i.RiderContactSpeedMs = 1f;
            Assert.AreEqual(ReleaseKind.Collision, CrashSeverity.ReleaseDecision(i), "the helmet clipping a mirror ends the run even though the frame missed");
            i.RiderContact = false; i.RiderContactSpeedMs = 40f;
            Assert.AreEqual(ReleaseKind.None, CrashSeverity.ReleaseDecision(i), "the speed alone means nothing without a contact");
            i.RiderContact = true; i.LoopOut = true;
            Assert.AreEqual(ReleaseKind.Collision, CrashSeverity.ReleaseDecision(i), "collisions outrank everything");
        }

        [TestCase(ReleaseKind.ExtremeLean, CrashCause.ExtremeLean)]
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
                // Both tyres swing all the way up to (and a little past) their friction peak, as in hard cornering.
                var i = Riding(speed: 20f + 30f * MathUtil.Abs(MathUtil.Sin(t * 0.1f)), lean: 55f * MathUtil.Sin(t * 0.7f), frontSlip: 1.1f * MathUtil.Abs(MathUtil.Sin(t * 3f)), rearSlip: 1.15f * MathUtil.Abs(MathUtil.Sin(t * 2f)));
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
        public void FrontSliding_WhileLeaned_IsLowSide_AfterTheHoldTime()
        {
            var d = new CrashDetector();
            var grip = Riding(lean: 45f, frontSlip: 0.2f);
            for (int n = 0; n < 50; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in grip, MaxLean, Dt));
            var slide = Riding(lean: 45f, frontSlip: 2.0f);
            int steps = 0;
            ReleaseKind k = ReleaseKind.None;
            while (k == ReleaseKind.None && steps < 100) { k = d.Step(in slide, MaxLean, Dt); steps++; }
            Assert.AreEqual(ReleaseKind.LowSide, k);
            Assert.That(steps, Is.InRange(5, 6), "0.05 s of sliding at 100 Hz, never a single sample");
            Assert.IsTrue(d.LastInputs.FrontWashout);
        }

        [Test]
        public void FrontAtItsGripPeak_InAFastFlick_IsNotAWashout()
        {
            // Combined slip is normalised by the friction curve's extremum slip: 1.0 is the tyre AT its peak, the normal
            // state in a hard corner. Going from grip-light to the peak within a step, deep in a lean, must never release.
            var d = new CrashDetector();
            var light = Riding(lean: 10f, frontSlip: 0.2f);
            for (int n = 0; n < 20; n++) d.Step(in light, MaxLean, Dt);
            var peak = Riding(lean: 50f, frontSlip: 1.0f);
            for (int n = 0; n < 500; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in peak, MaxLean, Dt), "step " + n);
            var justPast = Riding(lean: 50f, frontSlip: 1.35f);
            for (int n = 0; n < 500; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in justPast, MaxLean, Dt), "a little past the peak is still not sliding; step " + n);
            Assert.AreEqual(0f, d.FrontSlideS, 1e-6f);
        }

        [Test]
        public void FrontSliding_MustBeContinuous_AndNeedsTheWheelOnTheGround()
        {
            var d = new CrashDetector();
            var slide = Riding(lean: 45f, frontSlip: 2.0f);
            var grip = Riding(lean: 45f, frontSlip: 0.8f);
            for (int round = 0; round < 20; round++)
            {
                for (int n = 0; n < 3; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in slide, MaxLean, Dt), "0.03 s blips are below the hold time");
                Assert.AreEqual(ReleaseKind.None, d.Step(in grip, MaxLean, Dt));
                Assert.AreEqual(0f, d.FrontSlideS, 1e-6f, "gripping again clears the timer");
            }
            var airborne = slide; airborne.FrontGrounded = false;
            for (int n = 0; n < 50; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in airborne, MaxLean, Dt), "a wheel in the air has no slip to speak of");
        }

        [Test]
        public void FrontSliding_Upright_IsIgnored()
        {
            var d = new CrashDetector();
            var slide = Riding(lean: 10f, frontSlip: 2.0f);
            for (int n = 0; n < 50; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in slide, MaxLean, Dt), "a locked front in a straight line is the ABS's problem");
        }

        [Test]
        public void ExtremeLean_RearSlidingPastFiftyDegrees_ReleasesAfterFifteenHundredths()
        {
            var d = new CrashDetector();
            var slide = Riding(lean: 53f, frontSlip: 0.9f, rearSlip: 1.5f);
            int steps = 0;
            ReleaseKind k = ReleaseKind.None;
            while (k == ReleaseKind.None && steps < 100) { k = d.Step(in slide, MaxLean, Dt); steps++; }
            Assert.AreEqual(ReleaseKind.ExtremeLean, k);
            Assert.That(steps, Is.InRange(15, 16), "0.15 s at 100 Hz");

            d.Reset();
            var shallower = Riding(lean: 48f, frontSlip: 0.9f, rearSlip: 1.5f);
            for (int n = 0; n < 200; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in shallower, MaxLean, Dt), "below 50° a rear slide is ridden out");
            Assert.AreEqual(0f, d.ExtremeLeanSlideS, 1e-6f);

            d.Reset();
            var atPeak = Riding(lean: 55f, frontSlip: 1.0f, rearSlip: 1.1f);
            for (int n = 0; n < 500; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in atPeak, MaxLean, Dt), "tyres at their peak at 55° is just fast cornering");
        }

        [Test]
        public void RiderContact_PassesThrough_AsACollision()
        {
            var d = new CrashDetector();
            var i = Riding(); i.RiderContact = true; i.RiderContactSpeedMs = 25f;
            Assert.AreEqual(ReleaseKind.Collision, d.Step(in i, MaxLean, Dt));
            Assert.IsTrue(d.LastInputs.RiderContact);
            d.Reset();
            i.RiderContactSpeedMs = 0.2f;
            Assert.AreEqual(ReleaseKind.None, d.Step(in i, MaxLean, Dt));
        }

        // Wheelie landings (design §7.6) through the detector ----------------------------------------

        static CrashDetector.Input Wheelie(float pitch, float pitchRate, float lean = 0f) => new CrashDetector.Input
        {
            SpeedMs = 30f, LeanDeg = lean, PitchDeg = pitch, PitchRateDegS = pitchRate, FrontGrounded = false, RearGrounded = true,
            FrontSlip = 0f, RearSlip = 0.3f, SuspensionFront01 = 0f,
        };

        static CrashDetector.Input Touchdown(float pitchRate, float lean = 0f, float steer = 0f, float compression = 0.4f) => new CrashDetector.Input
        {
            SpeedMs = 30f, LeanDeg = lean, PitchDeg = 0.5f, PitchRateDegS = pitchRate, SteerDeg = steer, FrontGrounded = true, RearGrounded = true,
            FrontSlip = 0.2f, RearSlip = 0.3f, SuspensionFront01 = compression,
        };

        [Test]
        public void Landing_LeanedPastTwenty_FasterThanSixtyDegPerSecond_WashesTheFrontOut()
        {
            var d = new CrashDetector();
            var up = Wheelie(30f, -100f, lean: 25f);
            for (int n = 0; n < 50; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in up, MaxLean, Dt));
            var down = Touchdown(-100f, lean: 25f);
            Assert.AreEqual(ReleaseKind.LowSide, d.Step(in down, MaxLean, Dt), "leaned 25° at 100°/s: the front washes out");
            Assert.IsTrue(d.LastInputs.LandingWashout);
            Assert.AreEqual(LandingQuality.Hard, d.LastLanding.Quality);
        }

        [Test]
        public void Landing_SlamAtOneFifty_LeanedThirty_IsACrash_UprightItOnlyShakesTheBars()
        {
            var d = new CrashDetector();
            var up = Wheelie(40f, -150f, lean: 30f);
            for (int n = 0; n < 50; n++) d.Step(in up, MaxLean, Dt);
            var leaned = Touchdown(-150f, lean: 30f);
            Assert.AreEqual(ReleaseKind.LowSide, d.Step(in leaned, MaxLean, Dt), "the finding's case: 150°/s leaned 30°");

            d.Reset();
            up = Wheelie(40f, -150f);
            for (int n = 0; n < 50; n++) d.Step(in up, MaxLean, Dt);
            var straight = Touchdown(-150f);
            Assert.AreEqual(ReleaseKind.None, d.Step(in straight, MaxLean, Dt), "upright and straight a Slam is survivable");
            Assert.AreEqual(LandingQuality.Slam, d.LastLanding.Quality);
            Assert.AreEqual(0.5f, d.LastLanding.JitterS, 1e-5f);
            Assert.AreEqual(0.08f, d.LastLanding.SpeedLossFraction, 1e-5f);
            Assert.AreEqual(LandingQuality.None, StepAndGetLanding(d, Touchdown(-5f)), "the verdict is reported once");
        }

        static LandingQuality StepAndGetLanding(CrashDetector d, CrashDetector.Input i)
        {
            d.Step(in i, MaxLean, Dt);
            return d.LastLanding.Quality;
        }

        [Test]
        public void Landing_Clean_NoEffectsAndNoCrash_EvenLeaned()
        {
            var d = new CrashDetector();
            var up = Wheelie(25f, -30f, lean: 28f);
            for (int n = 0; n < 50; n++) d.Step(in up, MaxLean, Dt);
            var down = Touchdown(-30f, lean: 28f);
            Assert.AreEqual(ReleaseKind.None, d.Step(in down, MaxLean, Dt), "set down gently, the lean does not matter");
            Assert.AreEqual(LandingQuality.Clean, d.LastLanding.Quality);
            Assert.AreEqual(0f, d.LastLanding.JitterS, 1e-6f);
            Assert.AreEqual(0f, d.LastLanding.SpeedLossFraction, 1e-6f);
        }

        [Test]
        public void RearGripSnap_WhileLeaned_IsHighSide()
        {
            var d = new CrashDetector();
            var sliding = Riding(lean: 40f, rearSlip: 1.5f);
            for (int n = 0; n < 30; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in sliding, MaxLean, Dt));
            Assert.IsTrue(d.HighSideArmed);
            var gripped = Riding(lean: 40f, rearSlip: 0.05f);
            Assert.AreEqual(ReleaseKind.HighSide, d.Step(in gripped, MaxLean, Dt));
        }

        [Test]
        public void RearGripSnap_BetweenThirtyAndThirtyFiveDegrees_IsRiddenOut_AFrontSlideThereIsNot()
        {
            // Design §8.2: the high-side needs more than 35° of lean, the front washout more than 30°. Easing off a spinning
            // rear at 32° must not end the run; a front that keeps sliding at 32° does.
            var d = new CrashDetector();
            var sliding = Riding(lean: 32f, rearSlip: 1.5f);
            for (int n = 0; n < 30; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in sliding, MaxLean, Dt));
            Assert.IsFalse(d.HighSideArmed, "not even armed below 35°");
            var gripped = Riding(lean: 32f, rearSlip: 0.05f);
            Assert.AreEqual(ReleaseKind.None, d.Step(in gripped, MaxLean, Dt));

            d.Reset();
            var frontSlide = Riding(lean: 32f, frontSlip: 2.0f);
            ReleaseKind k = ReleaseKind.None;
            for (int n = 0; n < 20 && k == ReleaseKind.None; n++) k = d.Step(in frontSlide, MaxLean, Dt);
            Assert.AreEqual(ReleaseKind.LowSide, k, "the front washing out at 32° is a low-side");
        }

        [Test]
        public void RearGripSnap_SlowRecovery_IsNotAHighSide()
        {
            var d = new CrashDetector();
            var sliding = Riding(lean: 40f, rearSlip: 1.5f);
            var easing = Riding(lean: 40f, rearSlip: 0.8f);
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
            var sliding = Riding(lean: 10f, rearSlip: 1.5f);
            for (int n = 0; n < 30; n++) d.Step(in sliding, MaxLean, Dt);
            var gripped = Riding(lean: 10f, rearSlip: 0.05f);
            Assert.AreEqual(ReleaseKind.None, d.Step(in gripped, MaxLean, Dt), "a wheelspin launch is not a high-side");
        }

        [Test]
        public void RearAtItsPeak_ThenEasingOff_NeverArmsTheHighSide()
        {
            // Rolling off the throttle mid-corner takes the rear from its grip peak to nearly no slip within a step or
            // two. Nothing slid, so nothing can snap back.
            var d = new CrashDetector();
            var peak = Riding(lean: 45f, rearSlip: 1.0f);
            for (int n = 0; n < 50; n++) Assert.AreEqual(ReleaseKind.None, d.Step(in peak, MaxLean, Dt));
            Assert.IsFalse(d.HighSideArmed);
            var off = Riding(lean: 45f, rearSlip: 0.05f);
            Assert.AreEqual(ReleaseKind.None, d.Step(in off, MaxLean, Dt));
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
            var sliding = Riding(lean: 40f, rearSlip: 1.5f);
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
