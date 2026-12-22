using System;

namespace NoHesi.Core.Audio
{
    /// <summary>
    /// Real-time engine voice (design §14): a per-cylinder pulse train with the bike's cylinder count and firing
    /// order, a resonant "airbox" band-pass, throttle-dependent intake noise and a final low-pass. Each cylinder
    /// contributes a pulse-windowed saw (band-limited at its leading edge) every 720° of crank; uneven firing
    /// orders therefore produce their own sub-harmonics (the twin's thump, the V4's bark) while even ones sum to
    /// a clean tone at the firing frequency (the triple's howl, the inline four's scream).
    /// The main thread calls <see cref="SetTargets"/>; the audio thread calls <see cref="Render"/>, which smooths
    /// every parameter per sample, never allocates and has no data-dependent loops beyond the cylinder count.
    /// </summary>
    public sealed class EngineSynth
    {
        /// <summary>Tone of one engine layout.</summary>
        public struct Voice
        {
            public int Cylinders;                              // 1..4
            public float Offset0, Offset1, Offset2, Offset3;   // firing positions in the 720° cycle, 0..1, ascending
            /// <summary>Fraction of the cycle a cylinder's exhaust pulse lasts at closed and at full throttle (narrower = brighter).</summary>
            public float PulseWidthClosed, PulseWidthOpen;
            /// <summary>Cylinder-to-cylinder level difference (0..0.5): gives even-firing engines their half-order rumble.</summary>
            public float CylinderSpread;
            /// <summary>Airbox resonance: centre frequency at idle and at the redline (Hz), Q, and how much of it is mixed in (0..1).</summary>
            public float AirboxIdleHz, AirboxRedlineHz, AirboxQ, AirboxMix;
            /// <summary>Intake noise band: centre at idle and at the redline (Hz) and Q.</summary>
            public float IntakeIdleHz, IntakeRedlineHz, IntakeQ;

            public float Offset(int cylinder)
            {
                switch (cylinder) { case 0: return Offset0; case 1: return Offset1; case 2: return Offset2; default: return Offset3; }
            }

            /// <summary>Firing events per crank revolution (cylinders / 2 for a four-stroke).</summary>
            public float FiringsPerRev => Cylinders * 0.5f;

            public static Voice For(EngineCharacter character)
            {
                switch (character)
                {
                    case EngineCharacter.Twin:
                        // 270° crank parallel twin: fires at 0° and 270° of 720° (270 / 450 intervals): the thump.
                        return new Voice
                        {
                            Cylinders = 2, Offset0 = 0f, Offset1 = 270f / 720f,
                            PulseWidthClosed = 0.34f, PulseWidthOpen = 0.20f, CylinderSpread = 0.10f,
                            AirboxIdleHz = 190f, AirboxRedlineHz = 620f, AirboxQ = 2.2f, AirboxMix = 0.55f,
                            IntakeIdleHz = 500f, IntakeRedlineHz = 1300f, IntakeQ = 1.1f,
                        };
                    case EngineCharacter.Triple:
                        // 120° crank triple: even 240° intervals: the howl.
                        return new Voice
                        {
                            Cylinders = 3, Offset0 = 0f, Offset1 = 1f / 3f, Offset2 = 2f / 3f,
                            PulseWidthClosed = 0.30f, PulseWidthOpen = 0.16f, CylinderSpread = 0.14f,
                            AirboxIdleHz = 260f, AirboxRedlineHz = 900f, AirboxQ = 2.8f, AirboxMix = 0.6f,
                            IntakeIdleHz = 650f, IntakeRedlineHz = 1700f, IntakeQ = 1.3f,
                        };
                    case EngineCharacter.V4:
                        // Twin-pulse V4: 0° – 90° – 290° – 380°: two close pairs per cycle: the bark.
                        return new Voice
                        {
                            Cylinders = 4, Offset0 = 0f, Offset1 = 90f / 720f, Offset2 = 290f / 720f, Offset3 = 380f / 720f,
                            PulseWidthClosed = 0.24f, PulseWidthOpen = 0.13f, CylinderSpread = 0.08f,
                            AirboxIdleHz = 280f, AirboxRedlineHz = 1050f, AirboxQ = 2.4f, AirboxMix = 0.5f,
                            IntakeIdleHz = 750f, IntakeRedlineHz = 2100f, IntakeQ = 1.2f,
                        };
                    default:
                        // 180° crank inline four: even 180° intervals: the scream.
                        return new Voice
                        {
                            Cylinders = 4, Offset0 = 0f, Offset1 = 0.25f, Offset2 = 0.5f, Offset3 = 0.75f,
                            PulseWidthClosed = 0.26f, PulseWidthOpen = 0.12f, CylinderSpread = 0.12f,
                            AirboxIdleHz = 320f, AirboxRedlineHz = 1350f, AirboxQ = 3.2f, AirboxMix = 0.6f,
                            IntakeIdleHz = 800f, IntakeRedlineHz = 2400f, IntakeQ = 1.3f,
                        };
                }
            }
        }

        /// <summary>Seconds over which parameter changes are smoothed inside Render.</summary>
        public const float SmoothingS = 0.012f;

        Voice voice;
        // targets (written by the main thread, read by the audio thread; single floats, so tearing is not possible)
        volatile float tCycleHz, tThrottle, tRpm01, tGain, tIntakeGain, tLowpassHz = 9000f;
        // audio-thread state
        float cycleHz, throttle, rpm01, gain, intakeGain, lowpassHz = 9000f;
        double phase;                 // double: a float phase would wander by a fraction of a sample over a second
        float dcIn, dcOut;
        float abLow, abBand, inLow, inBand, lpState;
        uint noise = 0x9E3779B9u;
        bool primed;

        public EngineSynth() : this(Voice.For(EngineCharacter.InlineFour)) { }
        public EngineSynth(Voice voice) { SetVoice(voice); }

        public Voice CurrentVoice => voice;
        /// <summary>Gain the tone is currently heading for (0 = silent).</summary>
        public float TargetGain => tGain;
        /// <summary>Firing frequency the synth is heading for (Hz).</summary>
        public float TargetFiringHz => tCycleHz * voice.Cylinders;

        /// <summary>Changes the engine layout (call from the main thread while the gain is 0, or accept a click).</summary>
        public void SetVoice(Voice v)
        {
            if (v.Cylinders < 1) v.Cylinders = 1;
            if (v.Cylinders > 4) v.Cylinders = 4;
            v.PulseWidthClosed = MathUtil.Clamp(v.PulseWidthClosed, 0.02f, 1f);
            v.PulseWidthOpen = MathUtil.Clamp(v.PulseWidthOpen, 0.02f, 1f);
            v.AirboxQ = MathUtil.Max(0.5f, v.AirboxQ);
            v.IntakeQ = MathUtil.Max(0.5f, v.IntakeQ);
            voice = v;
        }

        /// <summary>
        /// Main thread, every frame: crank speed, applied throttle (0..1), rpm as a fraction of idle..redline,
        /// the tone's output gain (already including the mix channel, shift dip and limiter stutter), the intake
        /// noise gain and the final low-pass cutoff (Hz).
        /// </summary>
        public void SetTargets(float rpm, float throttle01, float rpmFraction01, float toneGain, float intakeNoiseGain, float lowpassCutoffHz)
        {
            tCycleHz = MathUtil.Clamp(rpm, 0f, 30000f) / 120f;
            tThrottle = MathUtil.Clamp01(throttle01);
            tRpm01 = MathUtil.Clamp01(rpmFraction01);
            tGain = MathUtil.Clamp(toneGain, 0f, 2f);
            tIntakeGain = MathUtil.Clamp(intakeNoiseGain, 0f, 2f);
            tLowpassHz = MathUtil.Clamp(lowpassCutoffHz, 60f, 20000f);
        }

        /// <summary>Clears the oscillator and filter state (the next block starts from the targets without a glide).</summary>
        public void Reset()
        {
            phase = 0.0; dcIn = dcOut = 0f;
            abLow = abBand = inLow = inBand = lpState = 0f;
            noise = 0x9E3779B9u;
            primed = false;
        }

        /// <summary>
        /// Audio thread: writes the engine into an interleaved buffer (every channel gets the same signal).
        /// With <paramref name="additive"/> the signal is added to what the buffer holds, otherwise it replaces it.
        /// </summary>
        public void Render(float[] data, int channels, int sampleRate, bool additive = false)
        {
            if (data == null || channels < 1 || sampleRate < 1000) return;
            int frames = data.Length / channels;
            if (frames <= 0) return;
            if (!primed)
            {
                cycleHz = tCycleHz; throttle = tThrottle; rpm01 = tRpm01; gain = tGain; intakeGain = tIntakeGain; lowpassHz = tLowpassHz;
                primed = true;
            }
            float sr = sampleRate;
            float k = 1f - (float)Math.Exp(-1.0 / (SmoothingS * sr));
            float dcR = 1f - 2f * MathUtil.Pi * 18f / sr;                 // 18 Hz DC blocker
            float maxFc = sr / 6.5f;                                      // Chamberlin SVF stability bound
            var v = voice;                                               // one copy per block: the main thread may swap the layout
            int n = v.Cylinders < 1 ? 1 : (v.Cylinders > 4 ? 4 : v.Cylinders);
            float o0 = v.Offset0, o1 = v.Offset1, o2 = v.Offset2, o3 = v.Offset3;
            float spread = MathUtil.Clamp(v.CylinderSpread, 0f, 0.5f);
            float norm = 1f / (1f + (n - 1) * 0.3f);
            float abQ = 1f / MathUtil.Max(0.5f, v.AirboxQ), inQ = 1f / MathUtil.Max(0.5f, v.IntakeQ);
            float widthClosed = MathUtil.Clamp(v.PulseWidthClosed, 0.02f, 1f), widthOpen = MathUtil.Clamp(v.PulseWidthOpen, 0.02f, 1f);
            float airboxMix = MathUtil.Clamp01(v.AirboxMix);
            float tc = tCycleHz, tt = tThrottle, tr = tRpm01, tg = tGain, ti = tIntakeGain, tl = tLowpassHz;

            for (int f = 0; f < frames; f++)
            {
                cycleHz += (tc - cycleHz) * k;
                throttle += (tt - throttle) * k;
                rpm01 += (tr - rpm01) * k;
                gain += (tg - gain) * k;
                intakeGain += (ti - intakeGain) * k;
                lowpassHz += (tl - lowpassHz) * k;

                float inc = cycleHz / sr;
                if (inc > 0.45f) inc = 0.45f;
                phase += inc;
                if (phase >= 1.0) phase -= 1.0;

                // ---- per-cylinder pulse train
                float ph = (float)phase;
                float width = widthClosed + (widthOpen - widthClosed) * throttle;
                float invWidth = 1f / width;
                float s = Pulse(ph - o0, inc, invWidth);
                if (n > 1) s += Pulse(ph - o1, inc, invWidth) * (1f - spread);
                if (n > 2) s += Pulse(ph - o2, inc, invWidth) * (1f + spread * 0.5f);
                if (n > 3) s += Pulse(ph - o3, inc, invWidth) * (1f - spread * 0.5f);
                s *= norm * (0.55f + 0.45f * throttle);

                // ---- DC blocker (the pulses are one-sided)
                float hp = s - dcIn + dcR * dcOut;
                dcIn = s; dcOut = hp;

                // ---- airbox resonance (state-variable band-pass)
                float abHz = v.AirboxIdleHz + (v.AirboxRedlineHz - v.AirboxIdleHz) * rpm01;
                if (abHz > maxFc) abHz = maxFc;
                float abF = SvfCoefficient(abHz, sr);
                abLow += abF * abBand;
                float abHigh = hp - abLow - abQ * abBand;
                abBand += abF * abHigh;
                float tone = hp * (1f - airboxMix) + abBand * airboxMix;

                // ---- intake noise (white through a band-pass that climbs with rpm)
                noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
                float white = (noise & 0xFFFFFF) * (2f / 16777216f) - 1f;
                float inHz = v.IntakeIdleHz + (v.IntakeRedlineHz - v.IntakeIdleHz) * rpm01;
                if (inHz > maxFc) inHz = maxFc;
                float inF = SvfCoefficient(inHz, sr);
                inLow += inF * inBand;
                float inHigh = white - inLow - inQ * inBand;
                inBand += inF * inHigh;

                float mix = tone * gain + inBand * intakeGain * 0.5f;

                // ---- final low-pass (opens with throttle; the mix clamps it under police pressure)
                float lpW = MathUtil.TwoPi * lowpassHz / sr;
                lpState += (mix - lpState) * (lpW / (1f + lpW));
                float y = lpState;

                // ---- soft clip into [-1, 1]
                if (y > 1f) y = 1f; else if (y < -1f) y = -1f;
                y = y * (1.5f - 0.5f * y * y);

                int b = f * channels;
                if (additive) for (int c = 0; c < channels; c++) data[b + c] += y;
                else for (int c = 0; c < channels; c++) data[b + c] = y;
            }
            // Flush denormals so a silent engine costs nothing in the filters.
            if (Math.Abs(abBand) < 1e-20f) abBand = 0f;
            if (Math.Abs(abLow) < 1e-20f) abLow = 0f;
            if (Math.Abs(lpState) < 1e-20f) lpState = 0f;
        }

        /// <summary>2·sin(π·fc/sr) by its two-term series: exact to 2e-4 below the stability bound, and no library call per sample.</summary>
        static float SvfCoefficient(float hz, float sampleRate)
        {
            float x = MathUtil.Pi * hz / sampleRate;
            return 2f * (x - x * x * x * (1f / 6f));
        }

        /// <summary>
        /// One cylinder's exhaust pulse at cycle position <paramref name="p"/> since it fired (wrapped into 0..1):
        /// jumps to 1 at the firing and decays linearly to 0 over the pulse width. The jump is band-limited with a
        /// polyBLEP of one sample either side. The residual is half the textbook one, which is written for the
        /// -1..+1 step of a full-scale saw; this step is 0..1, so the two sides meet at 0.5 on the firing itself.
        /// </summary>
        static float Pulse(float p, float inc, float invWidth)
        {
            if (p < 0f) p += 1f;
            float x = p * invWidth;
            float v = x < 1f ? 1f - x : 0f;
            if (inc > 0f)
            {
                if (p < inc) { float t = p / inc; v += 0.5f * (t + t - t * t - 1f); }
                else if (p > 1f - inc) { float t = (p - 1f) / inc; v += 0.5f * (t * t + t + t + 1f); }
            }
            return v;
        }
    }
}
