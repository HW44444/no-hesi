using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Physics
{
    public class RumbleModelTests
    {
        const float Dt = 1f / 60f;

        static RumbleModel.Input Cruise() => new RumbleModel.Input { RpmFraction = 0.5f, Throttle = 0.3f, FrontSlip = 0.2f, RearSlip = 0.3f, SuspensionFront01 = 0.4f, SuspensionRear01 = 0.4f };

        static RumbleModel.Output Settle(RumbleModel m, RumbleModel.Input i, float intensity = 1f)
        {
            RumbleModel.Output o = default;
            for (int n = 0; n < 120; n++) o = m.Step(in i, intensity, Dt);
            return o;
        }

        [Test]
        public void Idle_IsSilent_AndFullThrottleAtRedlineRumblesTheLowMotor()
        {
            var m = new RumbleModel();
            var idle = Settle(m, new RumbleModel.Input { RpmFraction = 0.15f, Throttle = 0f });
            Assert.AreEqual(0f, idle.Low, 1e-4f);
            Assert.AreEqual(0f, idle.High, 1e-4f);
            var wot = Settle(m, new RumbleModel.Input { RpmFraction = 1f, Throttle = 1f });
            Assert.AreEqual(m.Config.EngineLowMax, wot.Low, 1e-3f);
            Assert.AreEqual(0f, wot.High, 1e-4f, "the engine does not drive the high motor");
        }

        [Test]
        public void Slip_DrivesTheHighMotor()
        {
            var m = new RumbleModel();
            var gripping = Settle(m, Cruise());
            Assert.Less(gripping.High, 0.01f);
            var sliding = Cruise(); sliding.RearSlip = m.Config.SlipFull;
            var o = Settle(m, sliding);
            Assert.AreEqual(m.Config.SlipHighMax, o.High, 1e-3f);
        }

        [Test]
        public void Bumps_AddToTheLowMotor_OnlyWhileTheSuspensionMoves()
        {
            var m = new RumbleModel();
            Settle(m, Cruise());
            float before = m.Last.Low;
            var bumped = Cruise(); bumped.SuspensionFront01 = 0.9f;
            var o = m.Step(in bumped, 1f, Dt);
            Assert.Greater(o.Low, before, "a sudden compression rumbles");
            var still = Settle(m, bumped);
            Assert.AreEqual(before, still.Low, 0.02f, "a held compression does not");
        }

        [Test]
        public void NearMiss_AndThreat_Pulse_ThenFade()
        {
            var m = new RumbleModel();
            Settle(m, Cruise());
            var nm = Cruise(); nm.NearMiss = true;
            var o = m.Step(in nm, 1f, Dt);
            Assert.GreaterOrEqual(o.High, m.Config.NearMissPulse - 1e-4f);
            var after = Settle(m, Cruise());
            Assert.Less(after.High, 0.05f, "the pulse is over");

            var threat = Cruise(); threat.Threat01 = 0.8f;
            o = m.Step(in threat, 1f, Dt);
            Assert.GreaterOrEqual(o.Low, m.Config.ThreatPulse - 1e-4f, "crossing the threat level pulses once");
            Settle(m, threat);
            Assert.Less(m.Last.Low - Settle(new RumbleModel(), Cruise()).Low, 0.05f, "...and does not keep pulsing while the threat stays high");
        }

        [Test]
        public void IntensitySlider_ScalesEverything_AndACrashSilencesTheContinuousTerms()
        {
            var full = Settle(new RumbleModel(), new RumbleModel.Input { RpmFraction = 1f, Throttle = 1f, RearSlip = 2f });
            var half = Settle(new RumbleModel(), new RumbleModel.Input { RpmFraction = 1f, Throttle = 1f, RearSlip = 2f }, 0.5f);
            var off = Settle(new RumbleModel(), new RumbleModel.Input { RpmFraction = 1f, Throttle = 1f, RearSlip = 2f }, 0f);
            Assert.AreEqual(0.5f * full.Low, half.Low, 1e-4f);
            Assert.AreEqual(0.5f * full.High, half.High, 1e-4f);
            Assert.AreEqual(0f, off.Low, 1e-6f); Assert.AreEqual(0f, off.High, 1e-6f);
            var crashed = Settle(new RumbleModel(), new RumbleModel.Input { RpmFraction = 1f, Throttle = 1f, RearSlip = 2f, Crashed = true });
            Assert.AreEqual(0f, crashed.Low, 1e-4f); Assert.AreEqual(0f, crashed.High, 1e-4f);
            Assert.LessOrEqual(full.Low, 1f); Assert.LessOrEqual(full.High, 1f);
        }

        [Test]
        public void GearChange_GivesAShortPulse_SmallerThanANearMiss()
        {
            var m = new RumbleModel();
            var baseline = Settle(m, Cruise());
            var shift = Cruise(); shift.GearChanged = true;
            var o = m.Step(in shift, 1f, Dt);
            Assert.GreaterOrEqual(o.Low, m.Config.ShiftPulse - 1e-4f, "design §3.2: a short pulse on gear change");
            Assert.GreaterOrEqual(o.High, m.Config.ShiftPulse - 1e-4f);
            Assert.Less(m.Config.ShiftPulse, m.Config.NearMissPulse, "gentler than a near miss");
            RumbleModel.Output after = default;
            int steps = (int)(m.Config.ShiftPulseS / Dt) + 2;
            var cruise = Cruise();
            for (int n = 0; n < steps; n++) after = m.Step(in cruise, 1f, Dt);
            Assert.AreEqual(baseline.Low, after.Low, 0.02f, "over within its few hundredths of a second");
            var crashed = Cruise(); crashed.GearChanged = true; crashed.Crashed = true;
            var silent = Settle(new RumbleModel(), crashed);
            Assert.AreEqual(0f, silent.Low, 1e-4f, "no shift kicks from a crashed bike");
            var cfg = m.Config; cfg.ShiftPulse = 0f; m.Config = cfg;
            Settle(m, Cruise());
            var none = m.Step(in shift, 1f, Dt);
            Assert.AreEqual(baseline.Low, none.Low, 0.02f, "0 switches the pulse off");
        }
    }
}
