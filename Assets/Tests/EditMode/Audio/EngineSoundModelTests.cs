using NoHesi.Core;
using NoHesi.Core.Audio;
using NUnit.Framework;

namespace NoHesi.Tests.Audio
{
    public class EngineSoundModelTests
    {
        const float Dt = 1f / 60f;
        const float Idle = 1300f, Redline = 14500f;

        static EngineSoundModel Make() => new EngineSoundModel(Idle, Redline);

        static EngineSoundModel.Input In(float rpm, float throttle, bool shifting = false, int gear = 1, float cut = 0f)
            => new EngineSoundModel.Input { Rpm = rpm, Throttle = throttle, IsShifting = shifting, Gear = gear, RevLimiterCut = cut };

        static void Settle(EngineSoundModel m, EngineSoundModel.Input i, int steps = 120) { for (int s = 0; s < steps; s++) m.Step(i, Dt); }

        [Test]
        public void Fundamental_IsRpmOver60TimesFiringsPerRev()
        {
            var m = Make();
            Assert.AreEqual(6000f / 60f * 2f, m.Fundamental(6000f), 1e-3f);
            var twin = new EngineSoundModel(Idle, Redline, EngineSoundModel.Settings.For(EngineCharacter.Twin));
            Assert.AreEqual(6000f / 60f, twin.Fundamental(6000f), 1e-3f);
        }

        [Test]
        public void Pitch_IsMonotonicInRpm_ForEveryLayer()
        {
            var m = Make();
            float[] prev = new float[EngineSoundModel.LayerCount];
            for (int i = 0; i < prev.Length; i++) prev[i] = -1f;
            m.Step(In(Idle, 0.5f), Dt);
            float lowIdle = m.LayerPitch(EngineSoundModel.LayerLow), midIdle = m.LayerPitch(EngineSoundModel.LayerMid);
            float rumbleIdle = m.LayerPitch(EngineSoundModel.LayerRumble), intakeIdle = m.LayerPitch(EngineSoundModel.LayerIntake);
            for (float rpm = 0f; rpm <= Redline + 2000f; rpm += 250f)
            {
                m.Step(In(rpm, 0.5f), Dt);
                for (int l = 0; l < EngineSoundModel.LayerCount; l++)
                {
                    Assert.GreaterOrEqual(m.LayerPitch(l), prev[l], $"layer {l} pitch fell at {rpm} rpm");
                    prev[l] = m.LayerPitch(l);
                }
            }
            // Not just "never falls": the tonal layers follow the rpm in proportion, the intake opens up by its spread.
            m.Step(In(Redline, 0.5f), Dt);
            const float ratio = Redline / Idle;
            Assert.AreEqual(ratio, m.LayerPitch(EngineSoundModel.LayerLow) / lowIdle, ratio * 0.01f);
            Assert.AreEqual(ratio, m.LayerPitch(EngineSoundModel.LayerMid) / midIdle, ratio * 0.01f);
            Assert.AreEqual(ratio, m.LayerPitch(EngineSoundModel.LayerRumble) / rumbleIdle, ratio * 0.01f);
            Assert.AreEqual(1f + m.Config.IntakePitchSpread, m.LayerPitch(EngineSoundModel.LayerIntake) / intakeIdle, 0.01f);
        }

        [Test]
        public void Pitch_AtReferenceFundamentalIsOne()
        {
            var m = Make();
            float rpm = m.Config.ReferenceHz * 60f / 2f;   // fundamental = reference
            m.Step(In(rpm, 0.5f), Dt);
            Assert.AreEqual(1f, m.LayerPitch(EngineSoundModel.LayerLow), 1e-4f);
            Assert.AreEqual(1f, m.LayerPitch(EngineSoundModel.LayerRumble), 1e-4f);
            Assert.AreEqual(SynthClips.EngineRefHz, m.FundamentalHz, 1e-3f);
            Assert.AreEqual(SynthClips.EngineRefHz, m.Config.ReferenceHz);
        }

        [TestCase(EngineCharacter.InlineFour, 1300f, 14500f)]
        [TestCase(EngineCharacter.V4, 1300f, 14000f)]
        [TestCase(EngineCharacter.Triple, 1200f, 12500f)]
        [TestCase(EngineCharacter.Twin, 1100f, 11000f)]
        public void Pitch_StaysInsideUnityRange_FromIdleToRedline(EngineCharacter c, float idle, float redline)
        {
            var m = new EngineSoundModel(idle, redline, EngineSoundModel.Settings.For(c));
            m.Step(In(idle, 0f), Dt);
            Assert.GreaterOrEqual(m.LayerPitch(EngineSoundModel.LayerLow), 0.08f);
            m.Step(In(redline, 1f), Dt);
            Assert.LessOrEqual(m.LayerPitch(EngineSoundModel.LayerLow), 3f);
            Assert.LessOrEqual(m.LayerPitch(EngineSoundModel.LayerIntake), 3f);
        }

        [TestCase(0f, 0f)]
        [TestCase(1300f, 0f)]
        [TestCase(5000f, 0.5f)]
        [TestCase(14500f, 1f)]
        [TestCase(20000f, 1f)]
        [TestCase(14500f, 0f)]
        public void Gains_AreBounded01_AfterSettling(float rpm, float throttle)
        {
            var m = Make();
            Settle(m, In(rpm, throttle));
            for (int l = 0; l < EngineSoundModel.LayerCount; l++)
            {
                Assert.GreaterOrEqual(m.LayerGain(l), 0f);
                Assert.LessOrEqual(m.LayerGain(l), 1f);
            }
            Assert.GreaterOrEqual(m.IntakeGain, 0f); Assert.LessOrEqual(m.IntakeGain, 1f);
            Assert.Greater(m.LayerGain(EngineSoundModel.LayerLow), 0.05f, "engine must never be silent while running");
        }

        [Test]
        public void Gains_StayBoundedOverThousandsOfRandomSteps()
        {
            var m = Make();
            var rng = new NoiseRng(3);
            for (int i = 0; i < 20000; i++)
            {
                var inp = In(rng.Range(0f, 16000f), rng.Next01(), rng.Next01() < 0.05f, (int)rng.Range(0f, 6.99f), rng.Next01() < 0.1f ? rng.Next01() : 0f);
                m.Step(inp, rng.Range(0.001f, 0.05f));
                for (int l = 0; l < EngineSoundModel.LayerCount; l++)
                {
                    float g = m.LayerGain(l);
                    Assert.IsFalse(float.IsNaN(g));
                    Assert.GreaterOrEqual(g, 0f); Assert.LessOrEqual(g, 1f);
                    Assert.Greater(m.LayerPitch(l), 0f);
                }
                Assert.GreaterOrEqual(m.LowpassCutoffHz, m.Config.LowpassClosedHz - 1f);
                Assert.LessOrEqual(m.LowpassCutoffHz, m.Config.LowpassOpenHz + 1f);
            }
        }

        [Test]
        public void Throttle_IncreasesMidGainIntakeGainAndLowpass()
        {
            var closed = Make(); var open = Make();
            Settle(closed, In(8000f, 0f)); Settle(open, In(8000f, 1f));
            Assert.Greater(open.LayerGain(EngineSoundModel.LayerMid), closed.LayerGain(EngineSoundModel.LayerMid));
            Assert.Greater(open.IntakeGain, closed.IntakeGain);
            Assert.AreEqual(0f, closed.IntakeGain, 1e-3f);
            Assert.Greater(open.LowpassCutoffHz, closed.LowpassCutoffHz * 2f);
        }

        [Test]
        public void Rpm_ShiftsBalanceFromRumbleToMid()
        {
            var low = Make(); var high = Make();
            Settle(low, In(Idle, 0.5f)); Settle(high, In(Redline, 0.5f));
            Assert.Greater(low.LayerGain(EngineSoundModel.LayerRumble), high.LayerGain(EngineSoundModel.LayerRumble));
            Assert.Greater(high.LayerGain(EngineSoundModel.LayerMid), low.LayerGain(EngineSoundModel.LayerMid));
        }

        [Test]
        public void Shift_DipsGainThenRecovers_AndClacksOnce()
        {
            var m = Make();
            Settle(m, In(9000f, 0.8f));
            float before = m.LayerGain(EngineSoundModel.LayerLow);
            m.Step(In(9000f, 0.8f, shifting: true, gear: 2), Dt);
            Assert.IsTrue(m.LastEvents.ShiftClack);
            float dipped = m.LayerGain(EngineSoundModel.LayerLow);
            Assert.Less(dipped, before * 0.1f, "design §14: the cut is a silence");
            int clacks = 0;
            for (int i = 0; i < 6; i++) { m.Step(In(9000f, 0.8f, shifting: true, gear: 2), Dt); if (m.LastEvents.ShiftClack) clacks++; }
            Assert.AreEqual(0, clacks, "clack must fire once per shift");
            Settle(m, In(9000f, 0.8f, gear: 2), 90);
            Assert.AreEqual(before, m.LayerGain(EngineSoundModel.LayerLow), 0.03f);
            Assert.AreEqual(1f, m.ShiftDip, 0.02f);
        }

        /// <summary>Seconds after a shift begins until the dip has recovered to 90 %, and the time it spent silent.</summary>
        static void ShiftTiming(float quickshifter, out float silentS, out float recoveredS)
        {
            const float dt = 1f / 480f;
            var m = Make();
            var ride = In(9000f, 0.9f, gear: 2); ride.Quickshifter01 = quickshifter;
            Settle(m, ride);
            silentS = 0f; recoveredS = 0f;
            var shift = In(9000f, 0.9f, shifting: true, gear: 3); shift.Quickshifter01 = quickshifter;
            for (int i = 0; i < 480; i++)
            {
                shift.IsShifting = i * dt < 0.12f;            // the physics' shift time, the same for both
                m.Step(shift, dt);
                if (m.ShiftDip <= m.Config.ShiftDipGain + 1e-4f) silentS += dt;
                if (m.ShiftDip < 0.9f) recoveredS = (i + 1) * dt;
            }
        }

        [Test]
        public void ShiftCut_IsFiftyMilliseconds_AndAQuickshifterShortensIt()
        {
            ShiftTiming(0f, out float clutchCut, out float clutchDone);
            ShiftTiming(1f, out float quickCut, out float quickDone);
            Assert.AreEqual(0.05f, clutchCut, 0.005f, "design §14: 50 ms");
            Assert.AreEqual(0.02f, quickCut, 0.005f);
            Assert.Less(quickDone, clutchDone - 0.02f);
            Assert.Less(quickDone, 0.1f, "back on the power before the shift timer is even over");
        }

        [Test]
        public void ClutchChirp_BelongsToTheClutchShift()
        {
            foreach (float q in new[] { 0f, 0.5f, 1f })
            {
                var m = Make();
                var a = In(9000f, 0.9f, gear: 2); a.Quickshifter01 = q;
                Settle(m, a);
                Assert.AreEqual(0f, m.LastEvents.ClutchChirp, 0f);
                a.IsShifting = true; a.Gear = 3;
                m.Step(a, Dt);
                if (q >= 1f) Assert.AreEqual(0f, m.LastEvents.ClutchChirp, 0f, "no clutch, no chirp");
                else Assert.Greater(m.LastEvents.ClutchChirp, 0.2f * (1f - q));
            }
        }

        [Test]
        public void GearChangeWithoutShiftFlag_StillClacks()
        {
            var m = Make();
            Settle(m, In(7000f, 0.6f, gear: 1));
            m.Step(In(7000f, 0.6f, gear: 2), Dt);
            Assert.IsTrue(m.LastEvents.ShiftClack);
            m.Step(In(7000f, 0.6f, gear: 2), Dt);
            Assert.IsFalse(m.LastEvents.ShiftClack);
        }

        [Test]
        public void NeutralToFirst_DoesNotClack()
        {
            var m = Make();
            Settle(m, In(Idle, 0f, gear: 0));
            m.Step(In(Idle, 0f, gear: 1), Dt);
            Assert.IsFalse(m.LastEvents.ShiftClack);
        }

        [Test]
        public void Limiter_StuttersGainAtStutterRate()
        {
            var m = Make();
            Settle(m, In(Redline, 1f));
            float full = m.LayerGain(EngineSoundModel.LayerLow);
            int lowSteps = 0, highSteps = 0;
            float min = 1f, max = 0f;
            float dt = 1f / 480f;
            for (int i = 0; i < 480; i++)
            {
                m.Step(In(Redline, 1f, cut: 1f), dt);
                float g = m.LayerGain(EngineSoundModel.LayerLow);
                if (g < min) min = g; if (g > max) max = g;
                if (g < full * 0.5f) lowSteps++; else highSteps++;
            }
            Assert.Less(min, full * (1f - m.Config.StutterDepth) + 0.05f);
            Assert.Greater(lowSteps, 150); Assert.Greater(highSteps, 150);
            // Without the cut, no stutter.
            min = 1f; max = 0f;
            Settle(m, In(Redline, 1f), 60);
            for (int i = 0; i < 100; i++) { m.Step(In(Redline, 1f), dt); float g = m.LayerGain(EngineSoundModel.LayerLow); if (g < min) min = g; if (g > max) max = g; }
            Assert.Less(max - min, 0.02f);
        }

        [Test]
        public void ExhaustPops_FireOnThrottleCloseAtHighRpm_NotAtLowRpm()
        {
            var m = Make();
            Settle(m, In(12000f, 1f));
            int pops = 0;
            for (int i = 0; i < 60; i++) { m.Step(In(12000f, 0f), Dt); if (m.LastEvents.Pop) { pops++; Assert.Greater(m.LastEvents.PopGain, 0f); Assert.LessOrEqual(m.LastEvents.PopGain, 1f); } }
            Assert.GreaterOrEqual(pops, m.Config.PopCountMin);
            Assert.LessOrEqual(pops, m.Config.PopCountMax);

            var low = Make();
            Settle(low, In(3000f, 1f));
            int lowPops = 0;
            for (int i = 0; i < 60; i++) { low.Step(In(3000f, 0f), Dt); if (low.LastEvents.Pop) lowPops++; }
            Assert.AreEqual(0, lowPops);
        }

        [Test]
        public void ExhaustPops_DoNotRepeatWhileThrottleStaysClosed()
        {
            var m = Make();
            Settle(m, In(12000f, 1f));
            int pops = 0;
            for (int i = 0; i < 600; i++) { m.Step(In(12000f, 0f), Dt); if (m.LastEvents.Pop) pops++; }
            Assert.LessOrEqual(pops, m.Config.PopCountMax);
        }

        [Test]
        public void ExhaustPops_AreNotArmedByTheGearboxCut()
        {
            // A bike without a quickshifter: the engine model cuts the applied throttle to 0 for the shift time.
            var m = Make();
            Settle(m, In(13000f, 1f, gear: 2));
            int pops = 0;
            for (int i = 0; i < 9; i++) { m.Step(In(12000f, 0f, shifting: true, gear: 3), Dt); if (m.LastEvents.Pop) pops++; }
            for (int i = 0; i < 60; i++) { m.Step(In(11000f, 1f, gear: 3), Dt); if (m.LastEvents.Pop) pops++; }
            Assert.AreEqual(0, pops);
            // The rider shutting the throttle right after it still pops: the cut has not used up the window.
            for (int i = 0; i < 60; i++) { m.Step(In(11000f, 0f, gear: 3), Dt); if (m.LastEvents.Pop) pops++; }
            Assert.GreaterOrEqual(pops, 1);
        }

        [Test]
        public void ExhaustPops_AreNotArmedByBouncingOffTheLimiter()
        {
            var m = Make();
            Settle(m, In(Redline, 1f));
            int pops = 0;
            for (int i = 0; i < 300; i++)
            {
                bool cut = i % 6 < 3;
                m.Step(In(Redline, cut ? 0f : 1f, cut: cut ? 1f : 0f), Dt);
                if (m.LastEvents.Pop) pops++;
            }
            Assert.AreEqual(0, pops);
        }

        [Test]
        public void QuickshiftedUpshift_PopsOnceAtHighRpm()
        {
            int Pops(float quickshifter, float rpm, float throttle, int toGear)
            {
                var m = Make();
                var ride = In(rpm, throttle, gear: 3); ride.Quickshifter01 = quickshifter;
                Settle(m, ride);
                int n = 0;
                for (int i = 0; i < 60; i++)
                {
                    var s = In(rpm, throttle, shifting: i < 7, gear: toGear); s.Quickshifter01 = quickshifter;
                    m.Step(s, Dt);
                    if (m.LastEvents.Pop) n++;
                }
                return n;
            }
            Assert.AreEqual(1, Pops(1f, 13000f, 1f, 4), "full-throttle quickshift");
            Assert.AreEqual(0, Pops(0f, 13000f, 1f, 4), "clutch shift");
            Assert.AreEqual(0, Pops(1f, 13000f, 1f, 2), "downshift");
            Assert.AreEqual(0, Pops(1f, 4000f, 1f, 4), "low rpm");
            Assert.AreEqual(0, Pops(1f, 13000f, 0.3f, 4), "part throttle");
        }

        [Test]
        public void CharacterFromStyle_ParsesCatalogStrings()
        {
            Assert.AreEqual(EngineCharacter.Twin, EngineSoundModel.CharacterFromStyle("entry twin"));
            Assert.AreEqual(EngineCharacter.Twin, EngineSoundModel.CharacterFromStyle("middleweight twin"));
            Assert.AreEqual(EngineCharacter.Triple, EngineSoundModel.CharacterFromStyle("naked triple"));
            Assert.AreEqual(EngineCharacter.InlineFour, EngineSoundModel.CharacterFromStyle("litre sport"));
            Assert.AreEqual(EngineCharacter.V4, EngineSoundModel.CharacterFromStyle("superbike"));
            Assert.AreEqual(EngineCharacter.InlineFour, EngineSoundModel.CharacterFromStyle("hyperbike"));
            Assert.AreEqual(EngineCharacter.InlineFour, EngineSoundModel.CharacterFromStyle(null));
        }

        [Test]
        public void Reset_RestoresInitialState()
        {
            var m = Make();
            Settle(m, In(12000f, 1f));
            m.Reset();
            Assert.AreEqual(0f, m.LayerGain(0));
            Assert.AreEqual(1f, m.ShiftDip);
            Assert.AreEqual(m.Config.LowpassClosedHz, m.LowpassCutoffHz);
        }
    }
}
