using NoHesi.Core;
using NoHesi.Core.Audio;
using NUnit.Framework;

namespace NoHesi.Tests.Audio
{
    /// <summary>Real-time engine voice (design §14): per-cylinder pulse train, firing order per engine layout, airbox band-pass, intake noise.</summary>
    public class EngineSynthTests
    {
        const int Sr = 48000;

        static float[] Render(EngineCharacter c, float rpm, float throttle, float gain = 0.8f, float intake = 0f, float seconds = 0.5f, float rpm01 = 0.5f, float lowpassHz = 9000f)
        {
            var synth = new EngineSynth(EngineSynth.Voice.For(c));
            synth.SetTargets(rpm, throttle, rpm01, gain, intake, lowpassHz);
            var warm = new float[Sr / 5];
            synth.Render(warm, 1, Sr);                     // let the DC blocker and filters settle
            var b = new float[(int)(seconds * Sr)];
            synth.Render(b, 1, Sr);
            return b;
        }

        /// <summary>Normalised autocorrelation at a lag (1 = perfectly periodic with that period).</summary>
        static float Autocorr(float[] b, float lagSamples)
        {
            int lag = (int)(lagSamples + 0.5f);
            double num = 0, den = 0;
            for (int i = 0; i + lag < b.Length; i++) { num += b[i] * b[i + lag]; den += b[i] * b[i]; }
            return den > 0 ? (float)(num / den) : 0f;
        }

        /// <summary>Energy between the harmonics of the engine cycle relative to the energy on them (dB). 'cycleHz' must be a whole number for a 1 s render.</summary>
        static float InharmonicDb(float[] b, int cycleHz)
        {
            double total = 0;
            for (int i = 0; i < b.Length; i++) total += b[i] * (double)b[i];
            total /= b.Length;
            double harmonic = 0;
            for (int hz = 0; hz <= Sr / 2; hz += cycleHz)
            {
                double w = 2.0 * System.Math.PI * hz / Sr, c = 2.0 * System.Math.Cos(w), s1 = 0, s2 = 0;
                for (int i = 0; i < b.Length; i++) { double s0 = b[i] + c * s1 - s2; s2 = s1; s1 = s0; }
                double power = (s1 * s1 + s2 * s2 - c * s1 * s2) / ((double)b.Length * b.Length);
                harmonic += hz == 0 ? power : 2.0 * power;
            }
            return (float)(10.0 * System.Math.Log10(System.Math.Max(1e-12, total - harmonic) / harmonic));
        }

        // The limits lie between a band-limited firing edge and a naive one, which is some 20 dB worse. A residual of the
        // wrong size (this pulse steps by 1, the textbook polyBLEP is written for a step of 2) is as bad as a naive edge.
        [TestCase(3120f, -40f)]
        [TestCase(14520f, -38f)]
        public void FiringEdge_IsBandLimited_NoInharmonicWhistle(float rpm, float maxDb)
        {
            var b = Render(EngineCharacter.InlineFour, rpm, 1f, 0.6f, 0f, 1f, 0.9f, 20000f);
            Assert.Less(InharmonicDb(b, (int)(rpm / 120f + 0.5f)), maxDb);
        }

        [TestCase(EngineCharacter.Twin, 2)]
        [TestCase(EngineCharacter.Triple, 3)]
        [TestCase(EngineCharacter.InlineFour, 4)]
        [TestCase(EngineCharacter.V4, 4)]
        public void Voice_HasTheLayoutsCylinderCount_AndAscendingFiringOrder(EngineCharacter c, int cylinders)
        {
            var v = EngineSynth.Voice.For(c);
            Assert.AreEqual(cylinders, v.Cylinders);
            Assert.AreEqual(cylinders * 0.5f, v.FiringsPerRev, 1e-6f, "RPM/60 · cylinders/2 firings per second");
            Assert.AreEqual(0f, v.Offset(0), 0f);
            for (int i = 1; i < v.Cylinders; i++)
            {
                Assert.Greater(v.Offset(i), v.Offset(i - 1), "firing order ascends through the 720° cycle");
                Assert.Less(v.Offset(i), 1f);
            }
            Assert.Less(v.PulseWidthOpen, v.PulseWidthClosed, "an open throttle sharpens the pulse");
            Assert.Greater(v.AirboxRedlineHz, v.AirboxIdleHz);
        }

        [TestCase(EngineCharacter.Twin)]
        [TestCase(EngineCharacter.Triple)]
        [TestCase(EngineCharacter.InlineFour)]
        [TestCase(EngineCharacter.V4)]
        public void Output_IsBoundedAudible_AndRepeatsEveryEngineCycle(EngineCharacter c)
        {
            float rpm = 6000f;
            var b = Render(c, rpm, 0.8f);
            for (int i = 0; i < b.Length; i++)
            {
                Assert.IsFalse(float.IsNaN(b[i]) || float.IsInfinity(b[i]));
                Assert.LessOrEqual(MathUtil.Abs(b[i]), 1f);
            }
            Assert.Greater(Synth.Rms(b), 0.02f, "audible");
            float cycleLag = Sr / (rpm / 120f);                         // one 720° cycle
            Assert.Greater(Autocorr(b, cycleLag), 0.9f, "periodic with the engine cycle");
        }

        [Test]
        public void EvenFiringEngines_SoundAtTheFiringFrequency_UnevenOnesKeepTheirSubHarmonics()
        {
            float rpm = 6000f;
            float cycleLag = Sr / (rpm / 120f);
            // Even firing with (nearly) equal cylinders: the waveform repeats every firing interval.
            var four = EngineSynth.Voice.For(EngineCharacter.InlineFour); four.CylinderSpread = 0f;
            var s4 = new EngineSynth(four);
            s4.SetTargets(rpm, 0.8f, 0.5f, 0.8f, 0f, 9000f);
            s4.Render(new float[Sr / 5], 1, Sr);
            var b4 = new float[Sr / 2];
            s4.Render(b4, 1, Sr);
            Assert.Greater(Autocorr(b4, cycleLag / 4f), 0.9f, "an inline four repeats every 180° of crank: RPM/60 · 2 Hz");

            // The 270° twin fires at uneven 270° / 450° intervals: it does not repeat at half a cycle.
            var twin = Render(EngineCharacter.Twin, rpm, 0.8f);
            Assert.Less(Autocorr(twin, cycleLag / 2f), 0.75f, "the twin's thump: uneven firing");
            // The twin-pulse V4 does not repeat at a quarter cycle the way the inline four does.
            var v4 = Render(EngineCharacter.V4, rpm, 0.8f);
            Assert.Less(Autocorr(v4, cycleLag / 4f), Autocorr(b4, cycleLag / 4f) - 0.2f, "the V4's bark differs from the four's scream at the same rpm");
            // The default inline four keeps a little cylinder-to-cylinder spread (half-order rumble).
            var four2 = Render(EngineCharacter.InlineFour, rpm, 0.8f);
            Assert.Less(Autocorr(four2, cycleLag / 4f), Autocorr(b4, cycleLag / 4f));
        }

        [Test]
        public void Pitch_FollowsRpm()
        {
            var lo = Render(EngineCharacter.Triple, 3000f, 0.6f);
            var hi = Render(EngineCharacter.Triple, 9000f, 0.6f);
            Assert.Greater(Autocorr(lo, Sr / (3000f / 120f)), 0.9f);
            Assert.Greater(Autocorr(hi, Sr / (9000f / 120f)), 0.9f);
            Assert.Less(Autocorr(hi, Sr / (3000f / 120f) * 0.37f), 0.9f, "not periodic at an unrelated lag");
        }

        [Test]
        public void Throttle_MakesItLouderAndBrighter_ZeroGainIsSilent()
        {
            float Brightness(float[] b) { double d = 0, e = 0; for (int i = 1; i < b.Length; i++) { float x = b[i] - b[i - 1]; d += x * x; e += b[i] * b[i]; } return (float)(d / (e + 1e-12)); }
            // The sound model opens the low-pass with the throttle (900 Hz closed … 9 kHz open) and raises the level.
            var closed = Render(EngineCharacter.InlineFour, 8000f, 0f, lowpassHz: 900f);
            var open = Render(EngineCharacter.InlineFour, 8000f, 1f, lowpassHz: 9000f);
            Assert.Greater(Synth.Rms(open), Synth.Rms(closed) * 1.2f);
            Assert.Greater(Brightness(open), Brightness(closed) * 1.3f, "the open throttle lets the harmonics through");
            // At the same filter setting the throttle alone still raises the level (load).
            Assert.Greater(Synth.Rms(Render(EngineCharacter.InlineFour, 8000f, 1f)), Synth.Rms(Render(EngineCharacter.InlineFour, 8000f, 0f)) * 1.1f);
            var silent = Render(EngineCharacter.InlineFour, 8000f, 1f, gain: 0f);
            Assert.Less(Synth.Peak(silent), 1e-4f);
        }

        [Test]
        public void IntakeNoise_AddsAperiodicEnergy()
        {
            var tone = Render(EngineCharacter.InlineFour, 6000f, 1f, gain: 0f, intake: 0f);
            var noisy = Render(EngineCharacter.InlineFour, 6000f, 1f, gain: 0f, intake: 1f);
            Assert.Less(Synth.Peak(tone), 1e-4f);
            Assert.Greater(Synth.Rms(noisy), 0.01f);
            Assert.Less(Autocorr(noisy, Sr / (6000f / 120f)), 0.5f, "noise does not repeat with the engine cycle");
        }

        [Test]
        public void Streaming_IsContinuousAcrossBlocks_AndInterleavesEveryChannel()
        {
            var a = new EngineSynth(); var b = new EngineSynth();
            a.SetTargets(7000f, 0.7f, 0.5f, 0.8f, 0.3f, 8000f);
            b.SetTargets(7000f, 0.7f, 0.5f, 0.8f, 0.3f, 8000f);
            var whole = new float[4096];
            a.Render(whole, 1, Sr);
            var part = new float[1024];
            for (int block = 0; block < 4; block++)
            {
                b.Render(part, 1, Sr);
                for (int i = 0; i < part.Length; i++) Assert.AreEqual(whole[block * 1024 + i], part[i], 0f, $"block {block} sample {i}");
            }
            var stereo = new float[2048];
            var c = new EngineSynth();
            c.SetTargets(7000f, 0.7f, 0.5f, 0.8f, 0.3f, 8000f);
            c.Render(stereo, 2, Sr);
            for (int i = 0; i < 1024; i++) { Assert.AreEqual(whole[i], stereo[i * 2], 0f); Assert.AreEqual(stereo[i * 2], stereo[i * 2 + 1], 0f); }

            // Additive rendering adds to what is there.
            var d = new EngineSynth();
            d.SetTargets(7000f, 0.7f, 0.5f, 0.8f, 0.3f, 8000f);
            var add = new float[1024];
            for (int i = 0; i < add.Length; i++) add[i] = 0.1f;
            d.Render(add, 1, Sr, additive: true);
            for (int i = 0; i < add.Length; i++) Assert.AreEqual(whole[i] + 0.1f, add[i], 1e-6f);
        }

        [Test]
        public void ParameterChanges_GlideInsteadOfStepping()
        {
            var s = new EngineSynth();
            s.SetTargets(5000f, 0.5f, 0.4f, 0f, 0f, 9000f);
            s.Render(new float[2048], 1, Sr);
            s.SetTargets(5000f, 0.5f, 0.4f, 1f, 0f, 9000f);
            var b = new float[4096];
            s.Render(b, 1, Sr);
            var head = new float[256]; var tail = new float[1024];
            System.Array.Copy(b, head, 256); System.Array.Copy(b, b.Length - 1024, tail, 0, 1024);
            Assert.Less(Synth.Rms(head), Synth.Rms(tail) * 0.6f, "the gain ramps up over a few milliseconds");
            Assert.AreEqual(1f, s.TargetGain, 0f);
            Assert.AreEqual(5000f / 60f * 2f, s.TargetFiringHz, 1e-3f, "inline four: RPM/60 · 2");
        }

        [TestCase(0f)]
        [TestCase(300f)]
        [TestCase(18000f)]
        [TestCase(90000f)]
        public void ExtremeRpm_StaysFiniteAndBounded(float rpm)
        {
            foreach (EngineCharacter c in System.Enum.GetValues(typeof(EngineCharacter)))
            {
                var s = new EngineSynth(EngineSynth.Voice.For(c));
                s.SetTargets(rpm, 1f, 1f, 2f, 2f, 20000f);
                var b = new float[Sr / 4];
                s.Render(b, 1, Sr);
                for (int i = 0; i < b.Length; i++) { Assert.IsFalse(float.IsNaN(b[i]) || float.IsInfinity(b[i]), $"{c} at {rpm}"); Assert.LessOrEqual(MathUtil.Abs(b[i]), 1f); }
            }
        }

        [Test]
        public void Reset_ReplaysTheSameSamples_AndBadBuffersAreIgnored()
        {
            var s = new EngineSynth();
            s.SetTargets(6000f, 0.6f, 0.5f, 0.7f, 0.2f, 7000f);
            var a = new float[1024]; var b = new float[1024];
            s.Render(a, 1, Sr);
            s.Reset();
            s.Render(b, 1, Sr);
            for (int i = 0; i < a.Length; i++) Assert.AreEqual(a[i], b[i], 0f);
            Assert.DoesNotThrow(() => s.Render(null, 1, Sr));
            Assert.DoesNotThrow(() => s.Render(new float[8], 0, Sr));
            Assert.DoesNotThrow(() => s.Render(new float[8], 2, 0));
        }

        [Test]
        public void OverallLevel_OfTheSoundModel_FollowsThrottleShiftAndLimiter()
        {
            var m = new EngineSoundModel(1300f, 14500f);
            for (int i = 0; i < 120; i++) m.Step(new EngineSoundModel.Input { Rpm = 8000f, Throttle = 0f, Gear = 3 }, 1f / 60f);
            float closed = m.OverallLevel;
            for (int i = 0; i < 120; i++) m.Step(new EngineSoundModel.Input { Rpm = 8000f, Throttle = 1f, Gear = 3 }, 1f / 60f);
            float open = m.OverallLevel;
            Assert.AreEqual(m.Config.ClosedThrottleLevel, closed, 0.01f, "closed throttle is quieter but never silent");
            Assert.AreEqual(1f, open, 0.01f);
            m.Step(new EngineSoundModel.Input { Rpm = 8000f, Throttle = 1f, Gear = 3, IsShifting = true }, 1f / 60f);
            Assert.Less(m.OverallLevel, open * 0.5f, "the shift cut dips the level");
            m.Reset();
            Assert.AreEqual(0f, m.OverallLevel, 0f);
        }
    }
}
