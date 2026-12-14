using NoHesi.Core;
using NoHesi.Core.Audio;
using NUnit.Framework;

namespace NoHesi.Tests.Audio
{
    public class SynthTests
    {
        const int Sr = 44100;

        static void AssertBounded(float[] b, float limit = 1f)
        {
            for (int i = 0; i < b.Length; i++)
            {
                Assert.IsFalse(float.IsNaN(b[i]) || float.IsInfinity(b[i]), $"non-finite sample at {i}");
                Assert.LessOrEqual(MathUtil.Abs(b[i]), limit + 1e-5f, $"sample {i} = {b[i]} exceeds {limit}");
            }
        }

        [Test]
        public void NoiseRng_IsDeterministicAndUniform()
        {
            var a = new NoiseRng(42); var b = new NoiseRng(42);
            double sum = 0; int n = 20000;
            float min = 1f, max = 0f;
            for (int i = 0; i < n; i++)
            {
                float x = a.Next01();
                Assert.AreEqual(x, b.Next01());
                Assert.GreaterOrEqual(x, 0f); Assert.Less(x, 1f);
                sum += x; if (x < min) min = x; if (x > max) max = x;
            }
            Assert.AreEqual(0.5, sum / n, 0.02);
            Assert.Less(min, 0.01f); Assert.Greater(max, 0.99f);
        }

        [Test]
        public void Sine_HasUnitPeakAndExpectedRms()
        {
            var b = new float[Sr];
            Synth.Sine(b, 440f, Sr);
            AssertBounded(b);
            Assert.AreEqual(1f, Synth.Peak(b), 1e-3f);
            Assert.AreEqual(0.7071f, Synth.Rms(b), 0.01f);
        }

        [Test]
        public void Sine_ReturnsContinuousPhase()
        {
            var a = new float[1000]; var b = new float[1000];
            float ph = Synth.Sine(a, 123.4f, Sr);
            Synth.Sine(b, 123.4f, Sr, 1f, ph);
            // b[0] should be the sample that would follow a[999]
            var whole = new float[2000];
            Synth.Sine(whole, 123.4f, Sr);
            Assert.AreEqual(whole[1000], b[0], 1e-4f);
            Assert.AreEqual(whole[1999], b[999], 1e-3f);
        }

        [Test]
        public void Saw_IsBoundedAndRampsWithoutAliasingSpikes()
        {
            var b = new float[Sr];
            Synth.Saw(b, 100f, Sr);
            AssertBounded(b, 1.05f);
            // Inside a cycle the saw rises by 2/period per sample.
            float perSample = 2f * 100f / Sr;
            int rising = 0;
            for (int i = 100; i < 300; i++) if (b[i] - b[i - 1] > 0f) rising++;
            Assert.Greater(rising, 190);
            Assert.AreEqual(perSample, b[200] - b[199], 1e-4f);
        }

        [Test]
        public void Pulse_DutyControlsMean()
        {
            var b = new float[Sr];
            Synth.Pulse(b, 100f, Sr, 0.25f);
            AssertBounded(b, 1.1f);
            double sum = 0; for (int i = 0; i < b.Length; i++) sum += b[i];
            Assert.AreEqual(0.25 * 1 + 0.75 * -1, sum / b.Length, 0.02);
        }

        [Test]
        public void PinkAndBrownNoise_AreBoundedAndHaveLowFrequencyEmphasis()
        {
            var pink = new float[Sr * 2]; var brown = new float[Sr * 2]; var white = new float[Sr * 2];
            Synth.PinkNoise(pink, 1); Synth.BrownNoise(brown, 2); Synth.WhiteNoise(white, 3);
            AssertBounded(pink, 1.2f); AssertBounded(brown); AssertBounded(white);
            // Average adjacent-sample difference is a proxy for high-frequency content: white > pink > brown.
            Assert.Greater(MeanStep(white), MeanStep(pink));
            Assert.Greater(MeanStep(pink), MeanStep(brown));
            Assert.Greater(Synth.Rms(pink), 0.05f);
            Assert.Greater(Synth.Rms(brown), 0.05f);
        }

        static float MeanStep(float[] b)
        {
            double s = 0; for (int i = 1; i < b.Length; i++) s += MathUtil.Abs(b[i] - b[i - 1]);
            return (float)(s / (b.Length - 1));
        }

        [Test]
        public void OnePole_LowPassAttenuatesHighFrequencyMoreThanLow()
        {
            var lo = new float[Sr]; var hi = new float[Sr];
            Synth.Sine(lo, 100f, Sr); Synth.Sine(hi, 8000f, Sr);
            var f1 = OnePole.LowPass(500f, Sr); var f2 = OnePole.LowPass(500f, Sr);
            for (int i = 0; i < Sr; i++) { lo[i] = f1.Low(lo[i]); hi[i] = f2.Low(hi[i]); }
            float rmsLo = Synth.Rms(lo), rmsHi = Synth.Rms(hi);
            Assert.Greater(rmsLo, 0.6f);
            Assert.Less(rmsHi, 0.1f);
        }

        [TestCase(BiquadType.LowPass, 100f, 8000f)]
        [TestCase(BiquadType.HighPass, 8000f, 100f)]
        public void Biquad_PassesPassbandAndRejectsStopband(BiquadType type, float passHz, float stopHz)
        {
            var pass = new float[Sr]; var stop = new float[Sr];
            Synth.Sine(pass, passHz, Sr); Synth.Sine(stop, stopHz, Sr);
            var f1 = Biquad.Create(type, 1000f, 0.707f, Sr); var f2 = Biquad.Create(type, 1000f, 0.707f, Sr);
            f1.Process(pass); f2.Process(stop);
            Assert.Greater(Synth.Rms(pass), 0.6f);
            Assert.Less(Synth.Rms(stop), 0.05f);
        }

        [Test]
        public void Biquad_BandPassPeaksAtCentre()
        {
            float c = 0f, lo = 0f, hi = 0f;
            foreach (var (hz, idx) in new[] { (1000f, 0), (200f, 1), (5000f, 2) })
            {
                var b = new float[Sr]; Synth.Sine(b, hz, Sr);
                var f = Biquad.Create(BiquadType.BandPass, 1000f, 4f, Sr); f.Process(b);
                float r = Synth.Rms(b);
                if (idx == 0) c = r; else if (idx == 1) lo = r; else hi = r;
            }
            Assert.Greater(c, lo * 3f); Assert.Greater(c, hi * 3f);
        }

        [Test]
        public void Biquad_IsStableOverLongInput()
        {
            var b = new float[Sr * 20];
            Synth.WhiteNoise(b, 9);
            var f = Biquad.Create(BiquadType.Peak, 3000f, 10f, Sr, 12f);
            f.Process(b);
            AssertBounded(b, 10f);
            Assert.Less(Synth.Peak(b), 6f);
        }

        [Test]
        public void ExpDecay_EndsNearZeroAndIsMonotonic()
        {
            var b = new float[Sr]; Synth.Fill(b, 1f);
            Synth.ExpDecay(b, 0.1f, Sr);
            Assert.AreEqual(1f, b[0], 1e-6f);
            for (int i = 1; i < b.Length; i++) Assert.LessOrEqual(b[i], b[i - 1]);
            Assert.Less(b[b.Length - 1], 1e-3f);
        }

        [Test]
        public void AttackRelease_StartsAndEndsAtZero()
        {
            var b = new float[Sr]; Synth.Fill(b, 1f);
            Synth.AttackRelease(b, 0.05f, 0.1f, Sr);
            Assert.Less(b[0], 0.01f);
            Assert.AreEqual(0f, b[b.Length - 1], 1e-6f);
            Assert.AreEqual(1f, b[Sr / 2], 1e-6f);
        }

        [Test]
        public void Adsr_SustainLevelHoldsBetweenDecayAndRelease()
        {
            var b = new float[Sr]; Synth.Fill(b, 1f);
            Synth.Adsr(b, 0.01f, 0.05f, 0.4f, 0.1f, Sr);
            Assert.AreEqual(0.4f, b[Sr / 2], 1e-5f);
            Assert.AreEqual(0f, b[b.Length - 1], 1e-6f);
            Assert.Less(b[0], 0.01f);
        }

        [Test]
        public void SoftClip_KeepsOutputStrictlyInsideUnitRange()
        {
            var b = new float[100];
            for (int i = 0; i < b.Length; i++) b[i] = (i - 50) * 1f;
            Synth.SoftClip(b, 2f);
            AssertBounded(b);
            for (int i = 1; i < b.Length; i++) Assert.Greater(b[i], b[i - 1]);
        }

        [Test]
        public void Normalize_SetsPeakAndLeavesSilenceAlone()
        {
            var b = new float[100]; b[10] = 0.2f; b[20] = -0.5f;
            Synth.Normalize(b, 0.9f);
            Assert.AreEqual(0.9f, Synth.Peak(b), 1e-6f);
            var s = new float[100]; Synth.Normalize(s, 0.9f);
            Assert.AreEqual(0f, Synth.Peak(s));
        }

        [TestCase(100f, 1f)]
        [TestCase(50f, 2f)]
        [TestCase(1800f, 0.5f)]
        [TestCase(0.3f, 2f)]
        public void LoopLength_HoldsWholeCycles(float hz, float seconds)
        {
            int n = Synth.LoopLength(hz, seconds, Sr);
            float f = Synth.LoopFrequency(hz, seconds, Sr);
            float cycles = f * n / Sr;
            Assert.AreEqual(MathUtil.Round(cycles), cycles, 1e-3f);
            Assert.AreEqual(hz, f, hz * 0.05f + 0.01f);
            Assert.GreaterOrEqual(n, 64);
        }

        [Test]
        public void SineLoop_OfWholeCycles_IsSeamless()
        {
            int n = Synth.LoopLength(440f, 1f, Sr);
            float f = Synth.LoopFrequency(440f, 1f, Sr);
            var b = new float[n];
            Synth.Sine(b, f, Sr);
            float step = MathUtil.Abs(b[0] - b[n - 1]);
            Assert.LessOrEqual(step, Synth.MaxAdjacentStep(b) * 1.05f + 1e-4f);
        }

        [Test]
        public void MakeSeamless_JoinsNoiseLoopContinuously()
        {
            int fade = Sr / 20;
            var src = new float[Sr + fade];
            Synth.WhiteNoise(src, 5);
            var lp = Biquad.Create(BiquadType.LowPass, 300f, 0.7f, Sr);
            lp.Process(src);
            var b = new float[Sr];
            Synth.MakeSeamless(src, b);
            float seam = MathUtil.Abs(b[0] - b[b.Length - 1]);
            Assert.LessOrEqual(seam, Synth.MaxAdjacentStep(b) * 1.05f + 1e-4f);
            // The loop point is the original continuation: last = source[n-1], first = source[n].
            Assert.AreEqual(src[Sr - 1], b[Sr - 1], 1e-6f);
            Assert.AreEqual(src[Sr], b[0], 1e-6f);
            // Outside the fade the samples are untouched.
            Assert.AreEqual(src[fade + 10], b[fade + 10], 1e-6f);
            Assert.Throws<System.ArgumentException>(() => Synth.MakeSeamless(new float[10], new float[10]));
        }

        [Test]
        public void SweepSine_IsBoundedAndPhaseContinuous()
        {
            var b = new float[Sr];
            Synth.SweepSine(b, 200f, 2000f, Sr);
            AssertBounded(b);
            // Max step for a 2 kHz sine at 44.1 kHz is 2*sin(pi*f/sr) ≈ 0.284; nothing should jump more than that.
            Assert.Less(Synth.MaxAdjacentStep(b), 0.3f);
        }
    }
}
