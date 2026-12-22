using System;

namespace NoHesi.Core.Audio
{
    /// <summary>
    /// The last stage of the mix. Every source sums straight into the listener (no AudioMixer asset exists), so a
    /// siren beside the bike on top of engine and wind would run past full scale and clip hard. Two stages:
    /// a peak follower turns the whole mix down smoothly while it stays above the threshold (channels linked, so
    /// the stereo image does not move), and a memoryless soft knee above the same threshold rounds off whatever is
    /// faster than that. Below the threshold the signal passes through untouched. Runs on the audio thread:
    /// no allocation, no library call per sample.
    /// </summary>
    public sealed class OutputLimiter
    {
        /// <summary>Peak level (0..1) above which the limiter acts, and the seconds its gain takes to come down and to recover.</summary>
        volatile float threshold = 0.8f, attackS = 0.002f, releaseS = 0.25f;
        float gain = 1f;

        /// <summary>Gain applied at the end of the last block (1 = not limiting).</summary>
        public float CurrentGain => gain;

        /// <summary>Sets the limiter (any thread): threshold 0.1..0.98, attack and release time constants in seconds.</summary>
        public void Configure(float thresholdLevel, float attackSeconds, float releaseSeconds)
        {
            threshold = MathUtil.Clamp(thresholdLevel, 0.1f, 0.98f);
            attackS = MathUtil.Clamp(attackSeconds, 0.0001f, 0.1f);
            releaseS = MathUtil.Clamp(releaseSeconds, 0.01f, 5f);
        }

        public void Reset() { gain = 1f; }

        /// <summary>Soft knee: identity up to the knee, then bends with slope 1 at the knee towards (never reaching) ±1.</summary>
        public static float SoftKnee(float x, float knee)
        {
            float a = x < 0f ? -x : x;
            if (a <= knee) return x;
            float room = 1f - knee;
            float u = (a - knee) / room;
            float y = knee + room * (u / (1f + u));
            return x < 0f ? -y : y;
        }

        /// <summary>Processes an interleaved buffer in place.</summary>
        public void Process(float[] data, int channels, int sampleRate)
        {
            if (data == null || channels < 1 || sampleRate < 1000) return;
            float t = threshold;
            float kDown = 1f - (float)Math.Exp(-1.0 / (attackS * sampleRate));
            float kUp = 1f - (float)Math.Exp(-1.0 / (releaseS * sampleRate));
            float g = gain;
            int end = data.Length - data.Length % channels;
            for (int i = 0; i < end; i += channels)
            {
                float peak = 0f;
                for (int c = 0; c < channels; c++)
                {
                    float a = data[i + c];
                    if (a < 0f) a = -a;
                    if (a > peak) peak = a;
                }
                float target = peak > t ? t / peak : 1f;
                g += (target - g) * (target < g ? kDown : kUp);
                for (int c = 0; c < channels; c++) data[i + c] = SoftKnee(data[i + c] * g, t);
            }
            gain = g;
        }
    }

    /// <summary>Unit conversions of the mix.</summary>
    public static class MixMath
    {
        /// <summary>Linear gain (0..1) to the millibels of Unity's reverb filter: 1 = 0 mB, 0.1 = -2000 mB, silence = -10000 mB.</summary>
        public static float GainToMillibels(float gain)
        {
            if (gain <= 1e-5f) return -10000f;
            return MathUtil.Clamp(2000f * (float)Math.Log10(gain), -10000f, 0f);
        }
    }
}
