using NoHesi.Core;
using NoHesi.Core.Audio;
using NUnit.Framework;

namespace NoHesi.Tests.Audio
{
    /// <summary>The mix's last stage: transparent below the threshold, never at or above full scale, and clean once it has settled.</summary>
    public class OutputLimiterTests
    {
        const int Sr = 48000;

        static float[] Tone(float amp, float seconds, int channels = 2, float hz = 440f)
        {
            int n = (int)(seconds * Sr);
            var b = new float[n * channels];
            for (int i = 0; i < n; i++)
                for (int c = 0; c < channels; c++) b[i * channels + c] = amp * MathUtil.Sin(MathUtil.TwoPi * hz * i / Sr) * (c == 0 ? 1f : 0.5f);
            return b;
        }

        [Test]
        public void SoftKnee_IsIdentityBelowTheKnee_MonotonicSmoothAndBelowOne()
        {
            const float knee = 0.8f;
            float prev = -1f;
            for (float x = -4f; x <= 4f; x += 0.001f)
            {
                float y = OutputLimiter.SoftKnee(x, knee);
                Assert.Greater(y, prev, "monotonic");
                Assert.Less(y, 1f);
                if (MathUtil.Abs(x) <= knee) Assert.AreEqual(x, y, 0f);
                Assert.AreEqual(-y, OutputLimiter.SoftKnee(-x, knee), 1e-6f, "symmetric");
                prev = y;
            }
            float slope = (OutputLimiter.SoftKnee(knee + 1e-3f, knee) - knee) / 1e-3f;
            Assert.AreEqual(1f, slope, 0.02f, "no corner at the knee");
        }

        [Test]
        public void QuietMix_PassesUntouched()
        {
            var l = new OutputLimiter();
            var a = Tone(0.75f, 0.2f); var b = (float[])a.Clone();
            l.Process(b, 2, Sr);
            for (int i = 0; i < a.Length; i++) Assert.AreEqual(a[i], b[i], 0f);
            Assert.AreEqual(1f, l.CurrentGain, 0f);
        }

        [Test]
        public void Overload_IsHeldBelowFullScale_AndTurnedDownRatherThanClipped()
        {
            var l = new OutputLimiter();
            l.Configure(0.8f, 0.002f, 0.25f);
            var b = Tone(2f, 1f);
            l.Process(b, 2, Sr);
            Assert.Less(Synth.Peak(b), 1f);
            Assert.Less(l.CurrentGain, 0.5f);
            // Settled: still the same sine (a clipped one would hold far less of its energy in the fundamental).
            double re = 0, im = 0, e = 0;
            int from = Sr / 2, n = Sr / 2 - (Sr / 2) % (Sr / 40);
            for (int i = 0; i < n; i++)
            {
                double x = b[(from + i) * 2], w = 2.0 * System.Math.PI * 440.0 * i / Sr;
                re += x * System.Math.Cos(w); im += x * System.Math.Sin(w); e += x * x;
            }
            double fundamental = 2.0 * (re * re + im * im) / n;
            Assert.Greater(fundamental / e, 0.995);
            // Linked channels: the image does not move.
            for (int i = from; i < from + 200; i++) if (MathUtil.Abs(b[i * 2]) < 0.79f) Assert.AreEqual(b[i * 2] * 0.5f, b[i * 2 + 1], 1e-3f);
        }

        [Test]
        public void Gain_RecoversAfterThePeak()
        {
            var l = new OutputLimiter();
            l.Process(Tone(3f, 0.2f), 2, Sr);
            Assert.Less(l.CurrentGain, 0.4f);
            l.Process(Tone(0.3f, 2f), 2, Sr);
            Assert.AreEqual(1f, l.CurrentGain, 0.01f);
        }

        [Test]
        public void Process_ToleratesDegenerateBuffers()
        {
            var l = new OutputLimiter();
            Assert.DoesNotThrow(() => l.Process(null, 2, Sr));
            Assert.DoesNotThrow(() => l.Process(new float[7], 2, Sr));
            Assert.DoesNotThrow(() => l.Process(new float[8], 0, Sr));
            Assert.DoesNotThrow(() => l.Process(new float[8], 2, 0));
        }

        [Test]
        public void GainToMillibels_IsTwoThousandPerDecade()
        {
            Assert.AreEqual(0f, MixMath.GainToMillibels(1f), 1e-3f);
            Assert.AreEqual(-2000f, MixMath.GainToMillibels(0.1f), 0.5f);
            Assert.AreEqual(-602f, MixMath.GainToMillibels(0.5f), 0.5f);
            Assert.AreEqual(-10000f, MixMath.GainToMillibels(0f), 0f);
            Assert.AreEqual(0f, MixMath.GainToMillibels(3f), 0f, "never boosts");
        }
    }
}
