using System;

namespace NoHesi.Core.Audio
{
    /// <summary>
    /// Deterministic 32-bit LCG/xorshift noise source for the synthesiser. Engine-independent and
    /// allocation-free; the same seed always produces the same noise so generated clips are reproducible.
    /// </summary>
    public struct NoiseRng
    {
        uint state;

        public NoiseRng(int seed) { state = (uint)seed * 2654435761u + 0x9E3779B9u; if (state == 0) state = 1; }

        public uint NextUInt()
        {
            uint x = state;
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            state = x;
            return x;
        }

        /// <summary>Uniform in [0,1).</summary>
        public float Next01() => (NextUInt() >> 8) * (1f / 16777216f);

        /// <summary>Uniform in [-1,1).</summary>
        public float NextSigned() => Next01() * 2f - 1f;

        public float Range(float min, float max) => min + (max - min) * Next01();
    }

    /// <summary>
    /// One-pole low/high-pass filter (6 dB/oct). Cheap, stable for any cutoff below Nyquist.
    /// </summary>
    public struct OnePole
    {
        float a;      // smoothing coefficient
        float lp;     // low-pass state

        public static OnePole LowPass(float cutoffHz, float sampleRate)
        {
            var f = new OnePole();
            f.SetCutoff(cutoffHz, sampleRate);
            return f;
        }

        public void SetCutoff(float cutoffHz, float sampleRate)
        {
            cutoffHz = MathUtil.Clamp(cutoffHz, 1f, sampleRate * 0.49f);
            a = 1f - MathUtil.Exp(-MathUtil.TwoPi * cutoffHz / sampleRate);
        }

        public float Low(float x) { lp += a * (x - lp); return lp; }
        public float High(float x) { lp += a * (x - lp); return x - lp; }
        public void Reset() { lp = 0f; }
    }

    public enum BiquadType { LowPass, HighPass, BandPass, Notch, Peak }

    /// <summary>
    /// Direct-form-I biquad (RBJ cookbook coefficients). Used for resonant engine "airbox", helmet
    /// resonance, squeal and the bandpassed impact resonators.
    /// </summary>
    public struct Biquad
    {
        float b0, b1, b2, a1, a2;
        float x1, x2, y1, y2;

        public static Biquad Create(BiquadType type, float freqHz, float q, float sampleRate, float peakGainDb = 0f)
        {
            var f = new Biquad();
            f.Set(type, freqHz, q, sampleRate, peakGainDb);
            return f;
        }

        public void Set(BiquadType type, float freqHz, float q, float sampleRate, float peakGainDb = 0f)
        {
            freqHz = MathUtil.Clamp(freqHz, 1f, sampleRate * 0.49f);
            q = MathUtil.Max(0.05f, q);
            float w0 = MathUtil.TwoPi * freqHz / sampleRate;
            float cos = MathUtil.Cos(w0), sin = MathUtil.Sin(w0);
            float alpha = sin / (2f * q);
            float a0;
            switch (type)
            {
                case BiquadType.HighPass:
                    b0 = (1f + cos) * 0.5f; b1 = -(1f + cos); b2 = (1f + cos) * 0.5f;
                    a0 = 1f + alpha; a1 = -2f * cos; a2 = 1f - alpha;
                    break;
                case BiquadType.BandPass:
                    b0 = alpha; b1 = 0f; b2 = -alpha;
                    a0 = 1f + alpha; a1 = -2f * cos; a2 = 1f - alpha;
                    break;
                case BiquadType.Notch:
                    b0 = 1f; b1 = -2f * cos; b2 = 1f;
                    a0 = 1f + alpha; a1 = -2f * cos; a2 = 1f - alpha;
                    break;
                case BiquadType.Peak:
                {
                    float A = MathUtil.Pow(10f, peakGainDb / 40f);
                    b0 = 1f + alpha * A; b1 = -2f * cos; b2 = 1f - alpha * A;
                    a0 = 1f + alpha / A; a1 = -2f * cos; a2 = 1f - alpha / A;
                    break;
                }
                default:
                    b0 = (1f - cos) * 0.5f; b1 = 1f - cos; b2 = (1f - cos) * 0.5f;
                    a0 = 1f + alpha; a1 = -2f * cos; a2 = 1f - alpha;
                    break;
            }
            float inv = 1f / a0;
            b0 *= inv; b1 *= inv; b2 *= inv; a1 *= inv; a2 *= inv;
        }

        public float Process(float x)
        {
            float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            x2 = x1; x1 = x;
            y2 = y1; y1 = y;
            return y;
        }

        public void Process(float[] buffer)
        {
            for (int i = 0; i < buffer.Length; i++) buffer[i] = Process(buffer[i]);
        }

        public void Reset() { x1 = x2 = y1 = y2 = 0f; }
    }

    /// <summary>
    /// Pure-C# waveform and noise generators writing into caller-owned float buffers, plus the helpers
    /// that turn them into seamless loops and bounded one-shots. Everything is deterministic for a seed.
    /// Sample values are nominally in [-1, 1]; call <see cref="Normalize"/> or <see cref="Clamp"/> last.
    /// </summary>
    public static class Synth
    {
        // ------------------------------------------------------------------ oscillators
        // The phase accumulates in double precision: over a one-second loop a float phase drifts by a visible fraction of a
        // sample, which moves the last cycle against the first one and puts a small step on every pass of the loop.

        /// <summary>Adds a sine of 'amp' at 'freqHz' to the buffer, starting at 'phase01'. Returns the end phase.</summary>
        public static float Sine(float[] buffer, float freqHz, float sampleRate, float amp = 1f, float phase01 = 0f)
        {
            double inc = freqHz / (double)sampleRate;
            double ph = phase01 - MathUtil.Floor(phase01);
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] += amp * (float)Math.Sin(ph * 2.0 * Math.PI);
                ph += inc; if (ph >= 1.0) ph -= 1.0;
            }
            return (float)ph;
        }

        /// <summary>PolyBLEP residual that removes the aliasing step of a naive saw/pulse at a discontinuity.</summary>
        static float PolyBlep(float t, float dt)
        {
            if (t < dt) { t /= dt; return t + t - t * t - 1f; }
            if (t > 1f - dt) { t = (t - 1f) / dt; return t * t + t + t + 1f; }
            return 0f;
        }

        /// <summary>Adds a band-limited (polyBLEP) sawtooth rising from -1 to +1 per cycle. Returns the end phase.</summary>
        public static float Saw(float[] buffer, float freqHz, float sampleRate, float amp = 1f, float phase01 = 0f)
        {
            double inc = freqHz / (double)sampleRate;
            float dt = (float)inc;
            double phase = phase01 - MathUtil.Floor(phase01);
            for (int i = 0; i < buffer.Length; i++)
            {
                float ph = (float)phase;
                float naive = 2f * ph - 1f;
                buffer[i] += amp * (naive - PolyBlep(ph, dt));
                phase += inc; if (phase >= 1.0) phase -= 1.0;
            }
            return (float)phase;
        }

        /// <summary>Adds a band-limited pulse of 'duty' (0..1) built from two polyBLEP steps. Returns the end phase.</summary>
        public static float Pulse(float[] buffer, float freqHz, float sampleRate, float duty = 0.5f, float amp = 1f, float phase01 = 0f)
        {
            double inc = freqHz / (double)sampleRate;
            float dt = (float)inc;
            duty = MathUtil.Clamp(duty, 0.02f, 0.98f);
            double phase = phase01 - MathUtil.Floor(phase01);
            for (int i = 0; i < buffer.Length; i++)
            {
                float ph = (float)phase;
                float v = ph < duty ? 1f : -1f;
                v += PolyBlep(ph, dt);
                float t2 = ph + 1f - duty; if (t2 >= 1f) t2 -= 1f;
                v -= PolyBlep(t2, dt);
                buffer[i] += amp * v;
                phase += inc; if (phase >= 1.0) phase -= 1.0;
            }
            return (float)phase;
        }

        /// <summary>Adds a sine whose frequency sweeps linearly from 'fromHz' to 'toHz' over the buffer (phase-continuous).</summary>
        public static void SweepSine(float[] buffer, float fromHz, float toHz, float sampleRate, float amp = 1f)
        {
            float ph = 0f;
            int n = buffer.Length;
            float invN = n > 1 ? 1f / (n - 1) : 0f;
            for (int i = 0; i < n; i++)
            {
                float f = fromHz + (toHz - fromHz) * (i * invN);
                buffer[i] += amp * MathUtil.Sin(ph * MathUtil.TwoPi);
                ph += f / sampleRate; if (ph >= 1f) ph -= 1f;
            }
        }

        // ------------------------------------------------------------------ noise

        public static void WhiteNoise(float[] buffer, int seed, float amp = 1f)
        {
            var rng = new NoiseRng(seed);
            for (int i = 0; i < buffer.Length; i++) buffer[i] += amp * rng.NextSigned();
        }

        /// <summary>Paul Kellet's economy pink-noise filter (−3 dB/oct), normalised to roughly ±1.</summary>
        public static void PinkNoise(float[] buffer, int seed, float amp = 1f)
        {
            var rng = new NoiseRng(seed);
            float b0 = 0f, b1 = 0f, b2 = 0f, b3 = 0f, b4 = 0f, b5 = 0f, b6 = 0f;
            for (int i = 0; i < buffer.Length; i++)
            {
                float w = rng.NextSigned();
                b0 = 0.99886f * b0 + w * 0.0555179f;
                b1 = 0.99332f * b1 + w * 0.0750759f;
                b2 = 0.96900f * b2 + w * 0.1538520f;
                b3 = 0.86650f * b3 + w * 0.3104856f;
                b4 = 0.55000f * b4 + w * 0.5329522f;
                b5 = -0.7616f * b5 - w * 0.0168980f;
                float pink = b0 + b1 + b2 + b3 + b4 + b5 + b6 + w * 0.5362f;
                b6 = w * 0.115926f;
                buffer[i] += amp * pink * 0.11f;
            }
        }

        /// <summary>Leaky-integrated white noise (−6 dB/oct), normalised to roughly ±1.</summary>
        public static void BrownNoise(float[] buffer, int seed, float amp = 1f)
        {
            var rng = new NoiseRng(seed);
            float acc = 0f;
            for (int i = 0; i < buffer.Length; i++)
            {
                acc = 0.998f * acc + 0.02f * rng.NextSigned();
                buffer[i] += amp * MathUtil.Clamp(acc * 3.5f, -1f, 1f);
            }
        }

        // ------------------------------------------------------------------ envelopes and shaping

        /// <summary>Multiplies the buffer by an exponential decay exp(-t/tau).</summary>
        public static void ExpDecay(float[] buffer, float tauS, float sampleRate)
        {
            float k = MathUtil.Exp(-1f / (MathUtil.Max(1e-4f, tauS) * sampleRate));
            float g = 1f;
            for (int i = 0; i < buffer.Length; i++) { buffer[i] *= g; g *= k; }
        }

        /// <summary>Linear attack over 'attackS', hold, then linear release over 'releaseS' ending at zero.</summary>
        public static void AttackRelease(float[] buffer, float attackS, float releaseS, float sampleRate)
        {
            int n = buffer.Length;
            int a = MathUtil.Clamp((int)(attackS * sampleRate), 0, n);
            int r = MathUtil.Clamp((int)(releaseS * sampleRate), 0, n);
            for (int i = 0; i < a; i++) buffer[i] *= (i + 1f) / (a + 1f);
            for (int i = 0; i < r; i++) buffer[n - 1 - i] *= i / (float)r;
        }

        /// <summary>Linear ADSR envelope; sustain level applies between attack+decay and the release tail.</summary>
        public static void Adsr(float[] buffer, float attackS, float decayS, float sustain, float releaseS, float sampleRate)
        {
            int n = buffer.Length;
            int a = MathUtil.Clamp((int)(attackS * sampleRate), 0, n);
            int d = MathUtil.Clamp((int)(decayS * sampleRate), 0, n - a);
            int r = MathUtil.Clamp((int)(releaseS * sampleRate), 0, n - a - d);
            sustain = MathUtil.Clamp01(sustain);
            for (int i = 0; i < n; i++)
            {
                float g;
                if (i < a) g = (i + 1f) / (a + 1f);
                else if (i < a + d) g = MathUtil.Lerp(1f, sustain, (i - a + 1f) / (d + 1f));
                else if (i >= n - r) g = sustain * (n - 1 - i) / (float)MathUtil.Max(1, r);
                else g = sustain;
                buffer[i] *= g;
            }
        }

        /// <summary>Soft clipping tanh-style saturation keeping the output strictly inside (-1, 1).</summary>
        public static void SoftClip(float[] buffer, float drive = 1f)
        {
            for (int i = 0; i < buffer.Length; i++)
            {
                float x = buffer[i] * drive;
                buffer[i] = x / (1f + MathUtil.Abs(x));
            }
        }

        public static void Gain(float[] buffer, float g) { for (int i = 0; i < buffer.Length; i++) buffer[i] *= g; }

        public static void Clamp(float[] buffer)
        {
            for (int i = 0; i < buffer.Length; i++) buffer[i] = MathUtil.Clamp(buffer[i], -1f, 1f);
        }

        /// <summary>Scales the buffer so its peak magnitude equals 'peak' (0..1). Silent buffers are left alone.</summary>
        public static void Normalize(float[] buffer, float peak = 0.95f)
        {
            float max = 0f;
            for (int i = 0; i < buffer.Length; i++) { float a = MathUtil.Abs(buffer[i]); if (a > max) max = a; }
            if (max < 1e-6f) return;
            float g = MathUtil.Clamp01(peak) / max;
            for (int i = 0; i < buffer.Length; i++) buffer[i] *= g;
        }

        public static float Peak(float[] buffer)
        {
            float max = 0f;
            for (int i = 0; i < buffer.Length; i++) { float a = MathUtil.Abs(buffer[i]); if (a > max) max = a; }
            return max;
        }

        public static float Rms(float[] buffer)
        {
            if (buffer.Length == 0) return 0f;
            double s = 0;
            for (int i = 0; i < buffer.Length; i++) s += buffer[i] * (double)buffer[i];
            return (float)Math.Sqrt(s / buffer.Length);
        }

        public static void Fill(float[] buffer, float value) { for (int i = 0; i < buffer.Length; i++) buffer[i] = value; }

        /// <summary>Removes DC by subtracting the mean.</summary>
        public static void RemoveDc(float[] buffer)
        {
            if (buffer.Length == 0) return;
            double s = 0;
            for (int i = 0; i < buffer.Length; i++) s += buffer[i];
            float mean = (float)(s / buffer.Length);
            for (int i = 0; i < buffer.Length; i++) buffer[i] -= mean;
        }

        // ------------------------------------------------------------------ loops

        /// <summary>
        /// Number of samples that holds a whole number of cycles of 'freqHz' as close to 'seconds' as possible,
        /// so a periodic oscillator written into it loops without a phase jump (the exact loop frequency is
        /// then <see cref="LoopFrequency"/>). At least one cycle, at least 64 samples.
        /// </summary>
        public static int LoopLength(float freqHz, float seconds, float sampleRate)
        {
            float cycles = MathUtil.Max(1f, MathUtil.Round(freqHz * seconds));
            int n = (int)MathUtil.Round(cycles * sampleRate / MathUtil.Max(0.01f, freqHz));
            return Math.Max(64, n);
        }

        /// <summary>The frequency that fits exactly 'cycles' cycles into a buffer of 'length' samples.</summary>
        public static float LoopFrequency(float freqHz, float seconds, float sampleRate)
        {
            float cycles = MathUtil.Max(1f, MathUtil.Round(freqHz * seconds));
            int n = LoopLength(freqHz, seconds, sampleRate);
            return cycles * sampleRate / n;
        }

        /// <summary>
        /// Builds a seamless loop from a longer source: 'output' receives source[0..n) with the overflow
        /// source[n..n+F) cross-faded (equal power) into the head, where n = output.Length and
        /// F = source.Length - n (≥ 1). The last output sample is source[n-1] and the first is source[n], so
        /// played back to back the loop is sample-continuous. Intended for noise beds.
        /// </summary>
        public static void MakeSeamless(float[] source, float[] output)
        {
            int n = output.Length;
            int fade = source.Length - n;
            if (fade < 1) throw new ArgumentException("source must be longer than output by the fade length");
            for (int i = fade; i < n; i++) output[i] = source[i];
            for (int i = 0; i < fade; i++)
            {
                float t = i / (float)fade;                           // 0 at the loop point .. 1 at the end of the fade
                float wIn = MathUtil.Sin(t * MathUtil.Pi * 0.5f);    // head fades in
                float wOut = MathUtil.Cos(t * MathUtil.Pi * 0.5f);   // overflow fades out
                output[i] = source[i] * wIn + source[n + i] * wOut;
            }
        }

        /// <summary>Largest absolute difference between neighbouring samples inside the buffer.</summary>
        public static float MaxAdjacentStep(float[] buffer)
        {
            float max = 0f;
            for (int i = 1; i < buffer.Length; i++) { float d = MathUtil.Abs(buffer[i] - buffer[i - 1]); if (d > max) max = d; }
            return max;
        }
    }
}
