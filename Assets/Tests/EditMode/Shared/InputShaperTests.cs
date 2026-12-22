using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Shared
{
    /// <summary>Input shaping of design §3.2: keyboard ramps, gamepad dead zones and curve, and how the two sources combine.</summary>
    public class InputShaperTests
    {
        const float Dt = 1f / 120f;

        static void Run(InputShaper s, RawControls raw, float seconds, InputFeel? feel = null)
        {
            var f = feel ?? InputFeel.Default;
            int steps = (int)System.Math.Round(seconds / Dt);
            for (int i = 0; i < steps; i++) s.Step(in raw, in f, Dt);
        }

        // ------------------------------------------------------------------ design values

        [Test]
        public void DefaultFeel_IsTheDesignDocument()
        {
            var f = InputFeel.Default;
            Assert.AreEqual(3.0f, 1f / f.SteerRiseS, 1e-3f, "keyboard steer ramps at 3.0 units/s");
            Assert.AreEqual(6.0f, 1f / f.SteerFallS, 1e-3f, "and returns at 6.0 units/s");
            Assert.AreEqual(0.25f, f.ThrottleRiseS, 1e-6f);
            Assert.AreEqual(0.1f, f.ThrottleFallS, 1e-6f);
            Assert.AreEqual(0.12f, f.StickDeadzone, 1e-6f);
            Assert.AreEqual(0.05f, f.TriggerDeadzone, 1e-6f);
            Assert.AreEqual(1.6f, f.SteerCurvePower, 1e-6f);
        }

        // ------------------------------------------------------------------ keyboard

        [Test]
        public void KeyboardSteer_ATapIsASmallImpulse_NotFullLock()
        {
            var s = new InputShaper();
            Run(s, new RawControls { KeySteer = 1f }, 0.05f);
            Assert.AreEqual(0.15f, s.Steer, 0.03f, "50 ms at 3 units/s");
            Assert.Less(s.Steer, 0.25f);
            Run(s, new RawControls(), 0.05f);
            Assert.AreEqual(0f, s.Steer, 1e-4f, "released: back at centre within the time it was held (returns twice as fast)");
        }

        [Test]
        public void KeyboardSteer_ReachesFullLockInAThirdOfASecond_AndReturnsInASixth()
        {
            var s = new InputShaper();
            Run(s, new RawControls { KeySteer = -1f }, 0.30f);
            Assert.That(s.Steer, Is.InRange(-0.95f, -0.85f), "not yet full after 0.30 s");
            Run(s, new RawControls { KeySteer = -1f }, 0.05f);
            Assert.AreEqual(-1f, s.Steer, 1e-4f, "full after 0.333 s");
            Run(s, new RawControls(), 0.10f);
            Assert.AreEqual(-0.4f, s.Steer, 0.03f, "0.10 s of return at 6 units/s");
            Run(s, new RawControls(), 0.08f);
            Assert.AreEqual(0f, s.Steer, 1e-4f);
        }

        [Test]
        public void KeyboardSteer_Reversal_ReturnsAtTheFallRate_ThenRisesAtTheRiseRate()
        {
            var s = new InputShaper();
            Run(s, new RawControls { KeySteer = 1f }, 0.4f);
            Assert.AreEqual(1f, s.Steer, 1e-4f);
            // Right to left: 1/6 s back to centre, then 1/3 s out to full left.
            Run(s, new RawControls { KeySteer = -1f }, 1f / 6f);
            Assert.AreEqual(0f, s.Steer, 0.03f, "centre after the fall time, not after the (slower) rise time");
            Run(s, new RawControls { KeySteer = -1f }, 1f / 6f);
            Assert.AreEqual(-0.5f, s.Steer, 0.03f);
            Run(s, new RawControls { KeySteer = -1f }, 0.2f);
            Assert.AreEqual(-1f, s.Steer, 1e-4f);
        }

        [Test]
        public void KeyboardSteer_Reversal_WithinOneLongStep_SpendsTheRestOfTheStepRising()
        {
            var s = new InputShaper();
            var f = InputFeel.Default;
            var right = new RawControls { KeySteer = 1f };
            s.Step(in right, in f, 0.1f);
            Assert.AreEqual(0.3f, s.Steer, 1e-4f);
            var left = new RawControls { KeySteer = -1f };
            s.Step(in left, in f, 0.1f);   // 0.05 s back to centre at 6/s, 0.05 s out at 3/s
            Assert.AreEqual(-0.15f, s.Steer, 1e-4f);
        }

        [Test]
        public void KeyboardSteer_BothKeysHeld_IsCentre()
        {
            var s = new InputShaper();
            Run(s, new RawControls { KeySteer = 1f }, 0.2f);
            Run(s, new RawControls { KeySteer = 0f }, 0.2f);
            Assert.AreEqual(0f, s.Steer, 1e-4f);
        }

        [Test]
        public void KeyboardThrottle_OpensInAQuarterSecond_ClosesInATenth()
        {
            var s = new InputShaper();
            Run(s, new RawControls { KeyThrottle = true }, 0.125f);
            Assert.AreEqual(0.5f, s.Throttle, 0.04f, "a short tap is a measured blip");
            Run(s, new RawControls { KeyThrottle = true }, 0.13f);
            Assert.AreEqual(1f, s.Throttle, 1e-4f);
            Run(s, new RawControls(), 0.05f);
            Assert.AreEqual(0.5f, s.Throttle, 0.09f);
            Run(s, new RawControls(), 0.06f);
            Assert.AreEqual(0f, s.Throttle, 1e-4f, "closed 0.1 s after the key is released");
        }

        [Test]
        public void KeyboardBrakes_RampSeparately()
        {
            var s = new InputShaper();
            Run(s, new RawControls { KeyFrontBrake = true }, 0.2f);
            Assert.AreEqual(1f, s.FrontBrake, 1e-4f);
            Assert.AreEqual(0f, s.RearBrake, "the rear brake has its own state");
            Run(s, new RawControls { KeyRearBrake = true }, 0.075f);
            Assert.AreEqual(0.5f, s.RearBrake, 0.07f);
            Assert.Less(s.FrontBrake, 0.4f, "front releasing while the rear applies");
            Run(s, new RawControls(), 0.2f);
            Assert.AreEqual(0f, s.FrontBrake); Assert.AreEqual(0f, s.RearBrake);
        }

        [Test]
        public void KeyboardWeight_IsNearlyImmediate_SoTheRidersOwnShiftTimeIsTheOnlyLag()
        {
            var s = new InputShaper();
            Run(s, new RawControls { KeyWeight = -1f }, 0.1f);
            Assert.AreEqual(-1f, s.RiderWeight, 1e-4f, "full request within 0.1 s; the body's 0.35 s travel is the wheelie system's");
            Run(s, new RawControls { KeyWeight = 1f }, 0.2f);
            Assert.AreEqual(1f, s.RiderWeight, 1e-4f);
            Run(s, new RawControls(), 0.1f);
            Assert.AreEqual(0f, s.RiderWeight, 1e-4f);
        }

        // ------------------------------------------------------------------ gamepad

        [Test]
        public void Pad_ReleasingAnAnalogueControl_TakesEffectInTheSameFrame()
        {
            // The pad value used to be written into the keyboard's ramped state, so letting go of a trigger or the
            // weight stick kept feeding throttle / weight for the keyboard's release time.
            var s = new InputShaper();
            var f = InputFeel.Default;
            var held = new RawControls { PadThrottle = 1f, PadFrontBrake = 1f, PadSteer = 1f, PadWeight = -1f, PadRearBrake = 1f };
            Run(s, held, 0.5f);
            Assert.AreEqual(1f, s.Throttle); Assert.AreEqual(1f, s.FrontBrake); Assert.AreEqual(1f, s.RearBrake);
            Assert.AreEqual(1f, s.Steer, 1e-5f); Assert.AreEqual(-1f, s.RiderWeight, 1e-5f);
            var released = new RawControls();
            s.Step(in released, in f, Dt);
            Assert.AreEqual(0f, s.Throttle, "throttle chop");
            Assert.AreEqual(0f, s.FrontBrake);
            Assert.AreEqual(0f, s.RearBrake);
            Assert.AreEqual(0f, s.Steer);
            Assert.AreEqual(0f, s.RiderWeight, "weight stick back to centre");
        }

        [Test]
        public void Pad_IsNotSmoothed_AHalfPullIsAHalfPullAtOnce()
        {
            var s = new InputShaper();
            var f = InputFeel.Default;
            var raw = new RawControls { PadThrottle = 0.525f };
            s.Step(in raw, in f, Dt);
            Assert.AreEqual(0.5f, s.Throttle, 1e-4f, "(0.525 − 0.05) / 0.95");
            raw.PadThrottle = 0.2f;
            s.Step(in raw, in f, Dt);
            Assert.AreEqual(0.15f / 0.95f, s.Throttle, 1e-4f, "easing off follows the trigger exactly");
        }

        [Test]
        public void Pad_DoesNotDisturbTheKeyboardRamp_AndViceVersa()
        {
            var s = new InputShaper();
            // Keyboard throttle half open, then a full trigger pull and release: the keyboard state is where it was.
            Run(s, new RawControls { KeyThrottle = true }, 0.125f);
            float keyLevel = s.Throttle;
            Run(s, new RawControls { KeyThrottle = true, PadThrottle = 1f }, Dt);
            Assert.AreEqual(1f, s.Throttle, "the larger request wins");
            var f = InputFeel.Default;
            var keyOnly = new RawControls { KeyThrottle = true };
            s.Step(in keyOnly, in f, 0f);
            Assert.AreEqual(keyLevel + Dt / 0.25f, s.Throttle, 1e-3f, "the keyboard ramp carried on by itself underneath");
        }

        [Test]
        public void Pad_AStickDriftingJustPastTheDeadzone_DoesNotLockTheKeysOut()
        {
            var s = new InputShaper();
            Run(s, new RawControls { KeySteer = -1f, PadSteer = 0.14f }, 0.4f);
            Assert.AreEqual(-1f, s.Steer, 1e-4f, "the larger deflection wins, whichever device it comes from");
            Run(s, new RawControls { KeyWeight = 1f, PadWeight = -0.13f }, 0.2f);
            Assert.AreEqual(1f, s.RiderWeight, 1e-4f);
        }

        [TestCase(0f, 0f)]
        [TestCase(0.119f, 0f)]
        [TestCase(-0.119f, 0f)]
        [TestCase(1f, 1f)]
        [TestCase(-1f, -1f)]
        [TestCase(1.3f, 1f)]
        [TestCase(0.56f, 0.5f)]
        [TestCase(-0.56f, -0.5f)]
        public void Deadzone_IsZeroInside_RescaledOutside(float raw, float expected)
            => Assert.AreEqual(expected, InputShaper.Deadzone(raw, 0.12f), 1e-4f);

        [Test]
        public void Deadzone_DegenerateInputs_AreSafe()
        {
            Assert.AreEqual(0f, InputShaper.Deadzone(float.NaN, 0.12f));
            Assert.AreEqual(0f, InputShaper.Deadzone(1f, 1f), "a dead zone of 1 leaves no travel: released, not a division by zero");
            Assert.AreEqual(0f, InputShaper.Deadzone(1f, 5f));
            Assert.AreEqual(0.4f, InputShaper.Deadzone(0.4f, 0f), 1e-6f);
            Assert.AreEqual(0.4f, InputShaper.Deadzone(0.4f, -1f), 1e-6f, "a negative dead zone is none");
            Assert.AreEqual(0.4f, InputShaper.Deadzone(0.4f, float.NaN), 1e-6f);
        }

        [Test]
        public void SteerCurve_IsSignTimesMagnitudeToThePower()
        {
            float half = InputShaper.Deadzone(0.56f, 0.12f);
            Assert.AreEqual(System.Math.Pow(half, 1.6), InputShaper.Shape(0.56f, 0.12f, 1.6f), 1e-4f);
            Assert.AreEqual(-System.Math.Pow(half, 1.6), InputShaper.Shape(-0.56f, 0.12f, 1.6f), 1e-4f, "odd symmetry");
            Assert.AreEqual(1f, InputShaper.Shape(1f, 0.12f, 1.6f), 1e-5f, "full lock stays full lock");
            Assert.AreEqual(0f, InputShaper.Shape(0.05f, 0.12f, 1.6f));
            Assert.AreEqual(half, InputShaper.Shape(0.56f, 0.12f, 1f), 1e-6f, "power 1 is linear");
            Assert.AreEqual(half, InputShaper.Shape(0.56f, 0.12f, 0f), 1e-6f, "an unset power is linear, not a constant 1");
            Assert.Less(InputShaper.Shape(0.56f, 0.12f, 1.6f), half, "finer control around centre");
        }

        [Test]
        public void Trigger_UsesItsOwnDeadzone_AndANegativeRestIsReleased()
        {
            Assert.AreEqual(0f, InputShaper.Trigger(0.04f, 0.05f));
            Assert.Greater(InputShaper.Trigger(0.08f, 0.05f), 0f, "0.08 is past the trigger dead zone (it would be inside the stick's 0.12)");
            Assert.AreEqual(0f, InputShaper.Trigger(-1f, 0.05f), "some drivers rest a trigger at −1");
            Assert.AreEqual(1f, InputShaper.Trigger(1f, 0.05f), 1e-6f);

            var s = new InputShaper();
            var f = InputFeel.Default;
            var raw = new RawControls { PadThrottle = 0.08f, PadFrontBrake = -1f, PadSteer = 0.08f };
            s.Step(in raw, in f, Dt);
            Assert.Greater(s.Throttle, 0f);
            Assert.AreEqual(0f, s.FrontBrake);
            Assert.AreEqual(0f, s.Steer, "the stick dead zone is the wider one");
        }

        [Test]
        public void RearBrake_OnAnAnalogueAxis_IsProportional()
        {
            var s = new InputShaper();
            var f = InputFeel.Default;
            var raw = new RawControls { PadRearBrake = 0.525f };
            s.Step(in raw, in f, Dt);
            Assert.AreEqual(0.5f, s.RearBrake, 1e-4f, "a trigger bound to the rear brake feathers it; it is not a thresholded button");
        }

        // ------------------------------------------------------------------ axes used as buttons

        [Test]
        public void AxisButton_PressesOnce_AndNeedsARealReleaseBeforeTheNextPress()
        {
            var a = new AxisButton();
            Assert.IsFalse(a.Step("JoyAxis3", 0f, 0.5f, 0.15f));
            Assert.IsTrue(a.Step("JoyAxis3", 0.52f, 0.5f, 0.15f), "crossed the threshold");
            Assert.IsTrue(a.Held);
            foreach (float noise in new[] { 0.49f, 0.51f, 0.45f, 0.53f, 0.36f, 1f })
                Assert.IsFalse(a.Step("JoyAxis3", noise, 0.5f, 0.15f), "a trigger hovering at the threshold is one gear change (" + noise + ")");
            Assert.IsTrue(a.Held);
            Assert.IsFalse(a.Step("JoyAxis3", 0.34f, 0.5f, 0.15f));
            Assert.IsFalse(a.Held, "released below threshold minus hysteresis");
            Assert.IsFalse(a.Step("JoyAxis3", 0.45f, 0.5f, 0.15f), "a new press needs the full threshold");
            Assert.IsTrue(a.Step("JoyAxis3", 0.6f, 0.5f, 0.15f));
        }

        [Test]
        public void AxisButton_TheFirstSampleOfAnAxis_IsItsRestingState_NotAPress()
        {
            var a = new AxisButton();
            Assert.IsFalse(a.Step("JoyAxis3", 1f, 0.5f, 0.15f), "resting past the threshold");
            Assert.IsTrue(a.Held, "but it does count as held");
            Assert.IsFalse(a.Step("JoyAxis3", 0f, 0.5f, 0.15f));
            Assert.IsTrue(a.Step("JoyAxis3", 1f, 0.5f, 0.15f));

            // The capture screen binds the action while the d-pad is still held: that must not fire the action.
            Assert.IsFalse(a.Step("JoyAxis3", 0f, 0.5f, 0.15f));
            Assert.IsFalse(a.Step("-JoyAxis7", 1f, 0.5f, 0.15f), "rebound to an axis that is held");
            Assert.IsFalse(a.Step("-JoyAxis7", 0f, 0.5f, 0.15f));
            Assert.IsTrue(a.Step("-JoyAxis7", 1f, 0.5f, 0.15f));

            a.Reset();
            Assert.IsFalse(a.Held);
            Assert.IsFalse(a.Step("-JoyAxis7", 1f, 0.5f, 0.15f), "first sample again");
        }

        [Test]
        public void AxisButton_UnboundOrDegenerate_IsReleased()
        {
            var a = new AxisButton();
            a.Step("JoyAxis3", 1f, 0.5f, 0.15f);
            Assert.IsFalse(a.Step("", 1f, 0.5f, 0.15f));
            Assert.IsFalse(a.Held, "unbinding releases");
            Assert.IsFalse(a.Step(null, 1f, 0.5f, 0.15f));
            Assert.IsFalse(a.Held);

            a.Step("JoyAxis3", 0f, 0.2f, 0.5f);
            Assert.IsTrue(a.Step("JoyAxis3", 0.3f, 0.2f, 0.5f));
            a.Step("JoyAxis3", 0f, 0.2f, 0.5f);
            Assert.IsFalse(a.Held, "a hysteresis wider than the threshold still releases at rest");
            a.Step("JoyAxis3", 1f, 0.5f, 0.1f);
            a.Step("JoyAxis3", float.NaN, 0.5f, 0.1f);
            Assert.IsFalse(a.Held, "NaN reads as released");
        }

        // ------------------------------------------------------------------ robustness

        [Test]
        public void ZeroOrNegativeDt_HoldsTheKeyboardState_AndStillReadsThePad()
        {
            var s = new InputShaper();
            var f = InputFeel.Default;
            Run(s, new RawControls { KeyThrottle = true, KeySteer = 1f }, 0.1f);
            float t = s.Throttle, st = s.Steer;
            var raw = new RawControls { KeyThrottle = true, KeySteer = 1f, PadFrontBrake = 1f };
            s.Step(in raw, in f, 0f);
            Assert.AreEqual(t, s.Throttle); Assert.AreEqual(st, s.Steer);
            Assert.AreEqual(1f, s.FrontBrake, 1e-6f);
            s.Step(in raw, in f, -0.5f);
            Assert.AreEqual(t, s.Throttle);
            s.Step(in raw, in f, float.NaN);
            Assert.AreEqual(t, s.Throttle);
            Assert.IsFalse(float.IsNaN(s.Steer));
        }

        [Test]
        public void ZeroRampTimes_SnapWithoutNaN()
        {
            var s = new InputShaper();
            var f = new InputFeel();   // every time 0, no dead zones, no curve
            var raw = new RawControls { KeyThrottle = true, KeySteer = -1f, KeyWeight = 1f, KeyFrontBrake = true, PadSteer = 0.3f };
            s.Step(in raw, in f, Dt);
            Assert.AreEqual(1f, s.Throttle); Assert.AreEqual(-1f, s.Steer); Assert.AreEqual(1f, s.RiderWeight); Assert.AreEqual(1f, s.FrontBrake);
            var none = new RawControls { PadSteer = 0.3f };
            s.Step(in none, in f, Dt);
            Assert.AreEqual(0f, s.Throttle);
            Assert.AreEqual(0.3f, s.Steer, 1e-6f, "no dead zone and no curve: the raw stick");
        }

        [Test]
        public void Reset_ReleasesEverything()
        {
            var s = new InputShaper();
            Run(s, new RawControls { KeyThrottle = true, KeySteer = 1f, KeyWeight = -1f, KeyFrontBrake = true, KeyRearBrake = true }, 0.5f);
            s.Reset();
            Assert.AreEqual(0f, s.Throttle); Assert.AreEqual(0f, s.Steer); Assert.AreEqual(0f, s.RiderWeight);
            Assert.AreEqual(0f, s.FrontBrake); Assert.AreEqual(0f, s.RearBrake);
            var f = InputFeel.Default;
            var none = new RawControls();
            s.Step(in none, in f, Dt);
            Assert.AreEqual(0f, s.Throttle, "nothing left in the ramps");
        }

        [Test]
        public void Outputs_StayInRange_ForOutOfRangeDevices()
        {
            var s = new InputShaper();
            var f = InputFeel.Default;
            var raw = new RawControls { PadSteer = -7f, PadThrottle = 3f, PadFrontBrake = 9f, PadWeight = 4f, PadRearBrake = 2f, KeySteer = 5f, KeyWeight = -5f };
            for (int i = 0; i < 200; i++) s.Step(in raw, in f, Dt);
            Assert.That(s.Steer, Is.InRange(-1f, 1f));
            Assert.AreEqual(1f, s.Throttle); Assert.AreEqual(1f, s.FrontBrake); Assert.AreEqual(1f, s.RearBrake);
            Assert.That(s.RiderWeight, Is.InRange(-1f, 1f));
        }
    }
}
