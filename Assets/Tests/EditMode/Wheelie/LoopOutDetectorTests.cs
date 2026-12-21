using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Wheelie
{
    public class LoopOutDetectorTests
    {
        const float Dt = 0.01f;

        static BikeSpec ReferenceSpec() => new BikeSpec
        {
            massKg = 200f, riderMassKg = 78f, wheelbaseM = 1.42f, cgHeightM = 0.58f, cgRearFraction = 0.66f / 1.42f,
            wheelRadiusM = 0.32f, riderWeightShiftM = 0.16f, riderWeightShiftForwardM = 0.14f, riderWeightShiftHeightM = 0.06f, wheelieEase = 1f,
        };

        static LoopOutDetector Detector(out BalancePointModel model)
        {
            model = new BalancePointModel(ReferenceSpec());
            return new LoopOutDetector(model);
        }

        [Test]
        public void DesignRule_PastBalancePlusTwelve_RotatingUp_ForATenthOfASecondTwice()
        {
            var d = Detector(out var m);
            float b = m.BalanceAngleDeg(0f);
            int steps = 0;
            bool called = false;
            while (steps < 100 && !called) { called = d.Step(b + 13f, 20f, 0f, Dt); steps++; }
            Assert.IsTrue(called);
            Assert.AreEqual(20, steps, 1, "0.2 s past balance + 12 with a nose-up rate");
            Assert.IsTrue(d.LoopedOut, "latched");
            Assert.IsTrue(d.Step(b - 20f, -100f, 0f, Dt), "stays called until Reset");
            d.Reset();
            Assert.IsFalse(d.LoopedOut);
            Assert.AreEqual(0f, d.OverS, 1e-6f);
        }

        [Test]
        public void ARecoveringRider_PastTheOffset_IsNotCrashed()
        {
            var d = Detector(out var m);
            float b = m.BalanceAngleDeg(0f);
            for (int n = 0; n < 100; n++) Assert.IsFalse(d.Step(b + 18f, -40f, 0f, Dt), "nose coming down at balance + 18: the brake is winning");
            Assert.AreEqual(0f, d.OverS, 1e-6f, "the timer does not run while the rate is nose-down");
        }

        [Test]
        public void TheTimerResets_WhenTheRateFlipsBeforeConfirmation()
        {
            var d = Detector(out var m);
            float b = m.BalanceAngleDeg(0f);
            for (int n = 0; n < 15; n++) Assert.IsFalse(d.Step(b + 14f, 10f, 0f, Dt));
            Assert.Greater(d.OverS, 0.1f);
            Assert.IsFalse(d.Step(b + 14f, -5f, 0f, Dt));
            Assert.AreEqual(0f, d.OverS, 1e-6f, "a nose-down step clears the timer");
            for (int n = 0; n < 15; n++) Assert.IsFalse(d.Step(b + 14f, 10f, 0f, Dt), "the 0.2 s have to be continuous");
        }

        [Test]
        public void BelowTheOffset_NoTimer_WhateverTheRate()
        {
            var d = Detector(out var m);
            float b = m.BalanceAngleDeg(0f);
            for (int n = 0; n < 200; n++) Assert.IsFalse(d.Step(b + 11f, 150f, 0f, Dt));
            Assert.AreEqual(0f, d.OverS, 1e-6f);
        }

        [Test]
        public void ZeroConfirmTime_CallsItOnTheFirstStepPastTheOffset_AndNeverBelowIt()
        {
            var d = Detector(out var m);
            d.Config = new LoopOutDetector.Settings { OffsetDeg = 12f, ConfirmS = 0f };
            float b = m.BalanceAngleDeg(0f);
            Assert.IsFalse(d.Step(0f, 0f, 0f, Dt), "both wheels on the ground: nothing to call");
            for (int n = 0; n < 200; n++) Assert.IsFalse(d.Step(b + 11f, 150f, 0f, Dt), "below the offset, whatever the rate");
            Assert.IsFalse(d.Step(b + 13f, -20f, 0f, Dt), "past the offset but coming back down");
            Assert.IsFalse(d.Step(b + 13f, 0f, 0f, Dt), "past the offset but not rotating nose-up");
            Assert.IsFalse(d.LoopedOut);
            Assert.IsTrue(d.Step(b + 13f, 20f, 0f, Dt), "past the offset and still rotating up: immediate with a zero confirm time");
            Assert.IsTrue(d.LoopedOut);

            // A negative time is a data error and behaves like zero: it neither fires at rest nor disables the rule.
            var e = Detector(out var m2);
            e.Config = new LoopOutDetector.Settings { OffsetDeg = 12f, ConfirmS = -1f };
            Assert.IsFalse(e.Step(0f, 0f, 0f, Dt));
            Assert.IsFalse(e.Step(m2.BalanceAngleDeg(0f) + 5f, 50f, 0f, Dt));
            Assert.IsTrue(e.Step(m2.BalanceAngleDeg(0f) + 13f, 20f, 0f, Dt));
        }

        [Test]
        public void HardAngle_IsImmediate_AndTheRedBandIsBalancePlusOffsetCappedByIt()
        {
            var d = Detector(out var m);
            Assert.IsTrue(d.Step(76f, -100f, 0f, Dt), "past 75° at once, even coming back");
            d.Reset();
            float b = m.BalanceAngleDeg(0f);
            Assert.AreEqual(b + 12f, d.LoopOutAngleDeg(0f), 1e-4f);
            var cfg = d.Config; cfg.OffsetDeg = 60f; d.Config = cfg;
            Assert.AreEqual(75f, d.LoopOutAngleDeg(0f), 1e-4f, "capped by the hard angle");
        }

        [Test]
        public void Unrecoverable_ByTheMomentBalance_IsImmediate()
        {
            var d = Detector(out var m);
            var cfg = m.Config; cfg.RearBrakeAuthority = 0.2f; m.Config = cfg;
            float b = m.BalanceAngleDeg(0f);
            Assert.IsFalse(m.CanRearBrakeRecover(b + 11f, 0f, 0f), "a weak brake loses at balance + 11");
            Assert.IsTrue(d.Step(b + 11f, 5f, 0f, Dt), "below the timed offset but physically lost: called at once");
        }

        [Test]
        public void IntegratedWheelie_LeftAlonePastBalance_IsCalledByTheTimedRule_AndBrakedEarlyIsNot()
        {
            var d = Detector(out var m);
            float b = m.BalanceAngleDeg(0f);
            // Just past the balance point, throttle closed, no brake: gravity tips the bike over, slowly at first.
            float pitch = b + 1f, rate = 5f, t = 0f;
            bool called = false;
            while (t < 20f && !called)
            {
                m.Step(ref pitch, ref rate, 0f, 0f, 15f, 0f, Dt);
                t += Dt;
                called = d.Step(pitch, rate, 0f, Dt);
            }
            Assert.IsTrue(called, "a wheelie left alone past the balance point loops out");
            Assert.Less(pitch, m.Config.LoopOutHardAngleDeg, "called by the timed rule before the hard angle: " + pitch);
            Assert.Greater(pitch, b + d.Config.OffsetDeg, "and only past balance + offset");
            Assert.AreEqual(d.Config.ConfirmS, d.OverS, Dt + 1e-4f, "after the confirmation time, not before");

            d.Reset();
            pitch = b + 8f; rate = 50f; t = 0f;
            float brake = m.MaxRearBrakeForceN;
            for (int i = 0; i < 100; i++)
            {
                m.Step(ref pitch, ref rate, 0f, brake, 10f, 0f, Dt);
                Assert.IsFalse(d.Step(pitch, rate, 0f, Dt), "the design's 'always recoverable from balance + 8' case is never called; pitch " + pitch);
            }
            Assert.Less(rate, 0f, "the brake reversed the rotation");
        }

        [Test]
        public void IntegratedWheelie_ViolentHeldThrust_OutrunsTheTimer_AndIsCaughtByTheHardAngle()
        {
            // 1.5 g of thrust held from the ground: the bike rotates through balance + 12 at several hundred deg/s, far too
            // fast for a 0.2 s confirmation, so the hard angle is what calls it (on the first step past it).
            var d = Detector(out var m);
            float pitch = 0f, rate = 0f, t = 0f, previousPitch = 0f;
            float force = 1.5f * m.WeightN;
            bool called = false;
            while (t < 20f && !called)
            {
                previousPitch = pitch;
                m.Step(ref pitch, ref rate, force, 0f, 15f, 0f, Dt);
                t += Dt;
                called = d.Step(pitch, rate, 0f, Dt);
            }
            Assert.IsTrue(called, "held thrust loops out");
            Assert.Greater(pitch, m.Config.LoopOutHardAngleDeg, "called past the hard angle: " + pitch);
            Assert.LessOrEqual(previousPitch, m.Config.LoopOutHardAngleDeg, "on the very first step past it");
            Assert.Less(d.OverS, d.Config.ConfirmS, "the timed rule had not confirmed yet");
        }
    }
}
