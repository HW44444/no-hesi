using System;

namespace NoHesi.Core.Audio
{
    /// <summary>
    /// Recipes for every sound the game uses, written into caller-owned buffers with <see cref="Synth"/>.
    /// Engine-independent: the Runtime <c>ProceduralAudio</c> cache wraps each recipe in an AudioClip.
    /// This file is the asset swap point: replacing a recipe (or overriding its clip name in
    /// <c>ProceduralAudio</c>) with authored audio changes the sound without touching the players.
    /// All loop recipes produce buffers that join seamlessly; all one-shots end at silence.
    /// Outputs are bounded in [-1, 1].
    /// </summary>
    public static class SynthClips
    {
        public const int DefaultSampleRate = 44100;

        /// <summary>Default reference fundamental the engine layers are rendered at; pitch = f / reference at runtime.
        /// Chosen so an inline four spans pitch 0.18 (idle) .. 2.0 (redline), inside Unity's ±3 pitch range.</summary>
        public const float EngineRefHz = 240f;

        /// <summary>Reference drone fundamental for traffic vehicles.</summary>
        public const float DroneRefHz = 60f;

        // ------------------------------------------------------------------ engine layers

        /// <summary>
        /// Low-order engine layer: polyBLEP saw at the reference fundamental with a mild second harmonic,
        /// run through a resonant "airbox" low-pass so it stays warm when pitched down to idle.
        /// Loops exactly (integer cycles).
        /// </summary>
        public static void EngineLow(float[] buffer, int sampleRate) => EngineLow(buffer, sampleRate, EngineRefHz);

        public static void EngineLow(float[] buffer, int sampleRate, float refHz)
        {
            float f = Synth.LoopFrequency(refHz, buffer.Length / (float)sampleRate, sampleRate);
            Synth.Fill(buffer, 0f);
            Synth.Saw(buffer, f, sampleRate, 0.8f);
            Synth.Pulse(buffer, f, sampleRate, 0.35f, 0.25f, 0.5f);
            var airbox = Biquad.Create(BiquadType.LowPass, 9f * refHz, 1.4f, sampleRate);
            PrimeAndProcess(ref airbox, buffer);
            Synth.SoftClip(buffer, 1.3f);
            Synth.Normalize(buffer, 0.9f);
        }

        /// <summary>
        /// Mid harmonic layer: partials 2..6 of the reference with a peak around the exhaust note; brighter
        /// than the low layer so its gain controls throttle "bark". Loops exactly.
        /// </summary>
        public static void EngineMid(float[] buffer, int sampleRate) => EngineMid(buffer, sampleRate, EngineRefHz);

        public static void EngineMid(float[] buffer, int sampleRate, float refHz)
        {
            float f = Synth.LoopFrequency(refHz, buffer.Length / (float)sampleRate, sampleRate);
            Synth.Fill(buffer, 0f);
            Synth.Saw(buffer, f * 2f, sampleRate, 0.55f);
            Synth.Sine(buffer, f * 3f, sampleRate, 0.35f, 0.25f);
            Synth.Sine(buffer, f * 4f, sampleRate, 0.25f, 0.5f);
            Synth.Sine(buffer, f * 6f, sampleRate, 0.12f, 0.75f);
            var bp = Biquad.Create(BiquadType.Peak, 14f * refHz, 1.0f, sampleRate, 6f);
            PrimeAndProcess(ref bp, buffer);
            Synth.SoftClip(buffer, 1.1f);
            Synth.Normalize(buffer, 0.85f);
        }

        /// <summary>Sub-octave exhaust rumble: low-passed pulse at half the reference. Loops exactly.</summary>
        public static void ExhaustRumble(float[] buffer, int sampleRate) => ExhaustRumble(buffer, sampleRate, EngineRefHz);

        public static void ExhaustRumble(float[] buffer, int sampleRate, float refHz)
        {
            float f = Synth.LoopFrequency(refHz * 0.5f, buffer.Length / (float)sampleRate, sampleRate);
            Synth.Fill(buffer, 0f);
            Synth.Pulse(buffer, f, sampleRate, 0.22f, 0.9f);
            Synth.Sine(buffer, f, sampleRate, 0.4f);
            var lp = Biquad.Create(BiquadType.LowPass, 2.4f * refHz, 0.9f, sampleRate);
            PrimeAndProcess(ref lp, buffer);
            Synth.SoftClip(buffer, 1.5f);
            Synth.Normalize(buffer, 0.9f);
        }

        /// <summary>Intake roar: pink noise band-passed around 500 Hz–2 kHz, made seamless.</summary>
        public static void IntakeNoise(float[] buffer, int sampleRate, int seed = 101)
        {
            var src = Scratch(buffer, sampleRate, 0.05f);
            Synth.PinkNoise(src, seed);
            var hp = Biquad.Create(BiquadType.HighPass, 450f, 0.7f, sampleRate);
            var lp = Biquad.Create(BiquadType.LowPass, 2200f, 0.8f, sampleRate);
            hp.Process(src); lp.Process(src);
            FinishNoiseLoop(src, buffer, 0.9f);
        }

        // ------------------------------------------------------------------ bike beds

        /// <summary>
        /// Wind bed: white noise from 60 Hz to 8 kHz. Deliberately brighter than it is ever heard: the runtime low-pass
        /// (<see cref="WindModel.TargetCutoff"/>) shapes it with speed, which it can only do below the clip's own band edge.
        /// </summary>
        public static void WindLoop(float[] buffer, int sampleRate, int seed = 202)
        {
            var src = Scratch(buffer, sampleRate, 0.08f);
            Synth.WhiteNoise(src, seed);
            var lp = Biquad.Create(BiquadType.LowPass, 8000f, 0.6f, sampleRate);
            lp.Process(src);
            var hp = Biquad.Create(BiquadType.HighPass, 60f, 0.7f, sampleRate);
            hp.Process(src);
            FinishNoiseLoop(src, buffer, 0.9f);
        }

        /// <summary>Helmet resonance (design §14): the shell's narrow band around 180 Hz excited by the wind; first person only.</summary>
        public static void HelmetBoomLoop(float[] buffer, int sampleRate, int seed = 1717)
        {
            var src = Scratch(buffer, sampleRate, 0.1f);
            Synth.WhiteNoise(src, seed);
            var bp = Biquad.Create(BiquadType.BandPass, 180f, 4f, sampleRate);
            bp.Process(src);
            var skirt = Biquad.Create(BiquadType.BandPass, 180f, 4f, sampleRate);    // a second pass: one alone leaves a hiss above the band
            skirt.Process(src);
            FinishNoiseLoop(src, buffer, 0.9f);
        }

        /// <summary>Free-spinning front wheel at its reference speed: tread hum (two partials) under a hiss that beats once per turn. Seamless.</summary>
        public static void WheelWhirrLoop(float[] buffer, int sampleRate, int seed = 1818)
        {
            float seconds = buffer.Length / (float)sampleRate;
            var src = Scratch(buffer, sampleRate, 0.05f);
            Synth.WhiteNoise(src, seed);
            var bp = Biquad.Create(BiquadType.BandPass, 1500f, 1.2f, sampleRate);
            bp.Process(src);
            Flutter(src, buffer.Length, sampleRate, 16f, 0.45f);
            FinishNoiseLoop(src, buffer, 0.6f);
            float f = Synth.LoopFrequency(320f, seconds, sampleRate);
            Synth.Sine(buffer, f, sampleRate, 0.22f);
            Synth.Sine(buffer, f * 2f, sampleRate, 0.12f, 0.3f);
            Synth.Normalize(buffer, 0.85f);
        }

        /// <summary>Tyre rolling bed: brown noise between 80 Hz and 1.2 kHz with a slow amplitude flutter.</summary>
        public static void TyreRollLoop(float[] buffer, int sampleRate, int seed = 303)
        {
            var src = Scratch(buffer, sampleRate, 0.08f);
            Synth.BrownNoise(src, seed);
            var hp = Biquad.Create(BiquadType.HighPass, 80f, 0.7f, sampleRate);
            var lp = Biquad.Create(BiquadType.LowPass, 1200f, 0.7f, sampleRate);
            hp.Process(src); lp.Process(src);
            Flutter(src, buffer.Length, sampleRate, 7f, 0.15f);
            FinishNoiseLoop(src, buffer, 0.9f);
        }

        /// <summary>Dry squeal: resonant tone near 1.8 kHz with vibrato and a noise component. Loops exactly.</summary>
        public static void SquealLoop(float[] buffer, int sampleRate, int seed = 404)
        {
            float seconds = buffer.Length / (float)sampleRate;
            float f = Synth.LoopFrequency(1800f, seconds, sampleRate);
            float vib = Synth.LoopFrequency(6f, seconds, sampleRate);
            Synth.Fill(buffer, 0f);
            // Vibrato by phase modulation with an integer number of vibrato cycles so the loop stays exact.
            double ph = 0.0, vph = 0.0;
            for (int i = 0; i < buffer.Length; i++)
            {
                double angle = (ph + Math.Sin(vph * 2.0 * Math.PI) * 0.004) * 2.0 * Math.PI;
                buffer[i] = 0.7f * (float)Math.Sin(angle) + 0.25f * (float)Math.Sin(2.0 * angle);
                ph += f / (double)sampleRate; if (ph >= 1.0) ph -= 1.0;
                vph += vib / (double)sampleRate; if (vph >= 1.0) vph -= 1.0;
            }
            var noiseSrc = Scratch(buffer, sampleRate, 0.03f);
            Synth.WhiteNoise(noiseSrc, seed, 0.35f);
            var bp = Biquad.Create(BiquadType.BandPass, 1800f, 6f, sampleRate);
            bp.Process(noiseSrc);
            var noise = new float[buffer.Length];
            Synth.MakeSeamless(noiseSrc, noise);
            for (int i = 0; i < buffer.Length; i++) buffer[i] += noise[i];
            Synth.SoftClip(buffer, 1.2f);
            Synth.Normalize(buffer, 0.85f);
        }

        /// <summary>Wet tyre hiss replacing the squeal on wet roads: white noise 3–7 kHz.</summary>
        public static void HissLoop(float[] buffer, int sampleRate, int seed = 505)
        {
            var src = Scratch(buffer, sampleRate, 0.05f);
            Synth.WhiteNoise(src, seed);
            var hp = Biquad.Create(BiquadType.HighPass, 3000f, 0.7f, sampleRate);
            var lp = Biquad.Create(BiquadType.LowPass, 7000f, 0.7f, sampleRate);
            hp.Process(src); lp.Process(src);
            FinishNoiseLoop(src, buffer, 0.8f);
        }

        /// <summary>Rain on the helmet: dense crackle (sparse impulses through a bright band-pass) over a pink bed.</summary>
        public static void RainLoop(float[] buffer, int sampleRate, int seed = 606)
        {
            var src = Scratch(buffer, sampleRate, 0.05f);
            var rng = new NoiseRng(seed);
            float density = 900f / sampleRate; // ~900 drops/s
            for (int i = 0; i < src.Length; i++)
                if (rng.Next01() < density) src[i] = rng.Range(0.3f, 1f) * (rng.Next01() < 0.5f ? -1f : 1f);
            var bp = Biquad.Create(BiquadType.BandPass, 3500f, 1.2f, sampleRate);
            bp.Process(src);
            var bed = new float[src.Length];
            Synth.PinkNoise(bed, seed + 1, 0.25f);
            var hp = Biquad.Create(BiquadType.HighPass, 1200f, 0.7f, sampleRate);
            hp.Process(bed);
            for (int i = 0; i < src.Length; i++) src[i] += bed[i];
            FinishNoiseLoop(src, buffer, 0.9f);
        }

        // ------------------------------------------------------------------ world

        /// <summary>Distant traffic hum: brown+pink bed low-passed at 400 Hz with slow swell.</summary>
        public static void TrafficHumLoop(float[] buffer, int sampleRate, int seed = 707)
        {
            var src = Scratch(buffer, sampleRate, 0.1f);
            Synth.BrownNoise(src, seed, 0.7f);
            Synth.PinkNoise(src, seed + 1, 0.4f);
            var lp = Biquad.Create(BiquadType.LowPass, 400f, 0.7f, sampleRate);
            lp.Process(src);
            Flutter(src, buffer.Length, sampleRate, 0.4f, 0.2f);
            FinishNoiseLoop(src, buffer, 0.9f);
        }

        /// <summary>Per-vehicle engine drone at the drone reference: low-passed pulse + sub sine. Loops exactly.</summary>
        public static void VehicleDrone(float[] buffer, int sampleRate)
        {
            float f = Synth.LoopFrequency(DroneRefHz, buffer.Length / (float)sampleRate, sampleRate);
            Synth.Fill(buffer, 0f);
            Synth.Pulse(buffer, f, sampleRate, 0.3f, 0.6f);
            Synth.Saw(buffer, f * 2f, sampleRate, 0.25f);
            Synth.Sine(buffer, f, sampleRate, 0.4f);
            var lp = Biquad.Create(BiquadType.LowPass, 500f, 1.1f, sampleRate);
            PrimeAndProcess(ref lp, buffer);
            Synth.SoftClip(buffer, 1.2f);
            Synth.Normalize(buffer, 0.85f);
        }

        /// <summary>Pass-by whoosh: band-passed noise whose centre falls from 2 kHz to 300 Hz, AR enveloped.</summary>
        public static void Whoosh(float[] buffer, int sampleRate, int seed = 808)
        {
            Synth.Fill(buffer, 0f);
            Synth.WhiteNoise(buffer, seed);
            int n = buffer.Length;
            var bp = Biquad.Create(BiquadType.BandPass, 2000f, 2f, sampleRate);
            int block = Math.Max(1, sampleRate / 200);
            for (int i = 0; i < n; i++)
            {
                if (i % block == 0)
                {
                    float t = i / (float)n;
                    bp.Set(BiquadType.BandPass, MathUtil.Lerp(2000f, 300f, t), 2f, sampleRate);
                }
                buffer[i] = bp.Process(buffer[i]);
            }
            Synth.AttackRelease(buffer, 0.08f, 0.25f, sampleRate);
            Synth.Normalize(buffer, 0.9f);
        }

        // ------------------------------------------------------------------ sirens

        /// <summary>
        /// Siren tone whose frequency sweeps fLo→fHi→fLo in a triangle over the buffer, with a detuned chorus
        /// voice. The sweep is scaled so a whole number of cycles fits: the loop is phase-exact.
        /// </summary>
        public static void SirenSweep(float[] buffer, int sampleRate, float fLo, float fHi)
        {
            int n = buffer.Length;
            double seconds = n / (double)sampleRate;
            double meanHz = 0.5 * (fLo + fHi);
            double cycles = Math.Max(1.0, Math.Round(meanHz * seconds));
            double scale = cycles / (meanHz * seconds);
            double lo = fLo * scale, hi = fHi * scale;
            // Chorus voice: detuned by ~0.6 % but also snapped to a whole number of cycles so the loop stays exact.
            double chorus = Math.Max(cycles + 1.0, Math.Round(cycles * 1.006)) / cycles;
            double ph = 0, ph2 = 0;
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)n;
                double tri = t < 0.5 ? t * 2.0 : 2.0 - t * 2.0;   // 0→1→0
                double f = lo + (hi - lo) * tri;
                float s = (float)Math.Sin(ph * 2.0 * Math.PI);
                float c = (float)Math.Sin(ph2 * 2.0 * Math.PI);
                // Mild saturation gives the brassy siren edge.
                float v = 0.65f * s + 0.25f * c;
                buffer[i] = v / (1f + MathUtil.Abs(v) * 0.4f);
                ph += f / sampleRate; if (ph >= 1.0) ph -= 1.0;
                ph2 += f * chorus / sampleRate; if (ph2 >= 1.0) ph2 -= 1.0;
            }
            Synth.Normalize(buffer, 0.85f);
        }

        public static void SirenWail(float[] buffer, int sampleRate) => SirenSweep(buffer, sampleRate, 640f, 1280f);
        public static void SirenYelp(float[] buffer, int sampleRate) => SirenSweep(buffer, sampleRate, 700f, 1400f);

        // ------------------------------------------------------------------ one-shots

        /// <summary>Metallic impact: noise burst plus decaying resonances at body and panel frequencies.</summary>
        public static void ImpactThud(float[] buffer, int sampleRate, int seed = 909)
        {
            Synth.Fill(buffer, 0f);
            var burst = new float[buffer.Length];
            Synth.WhiteNoise(burst, seed);
            var lp = Biquad.Create(BiquadType.LowPass, 700f, 0.8f, sampleRate);
            lp.Process(burst);
            Synth.ExpDecay(burst, 0.045f, sampleRate);
            Resonance(buffer, sampleRate, 75f, 0.9f, 0.18f);
            Resonance(buffer, sampleRate, 130f, 0.55f, 0.12f);
            Resonance(buffer, sampleRate, 1250f, 0.25f, 0.06f);
            Resonance(buffer, sampleRate, 2700f, 0.12f, 0.035f);
            for (int i = 0; i < buffer.Length; i++) buffer[i] += burst[i] * 0.9f;
            Synth.AttackRelease(buffer, 0.001f, 0.02f, sampleRate);
            Synth.SoftClip(buffer, 1.4f);
            Synth.Normalize(buffer, 0.95f);
        }

        /// <summary>
        /// Thunder: a sharp broadband crack, then a long low rumble (brown noise under 160 Hz) that swells a few
        /// times as the sound arrives from different parts of the channel, decaying over the clip. The playback
        /// low-pass turns it into a distant roll.
        /// </summary>
        public static void Thunder(float[] buffer, int sampleRate, int seed = 1515)
        {
            int n = buffer.Length;
            var rng = new NoiseRng(seed);
            // Crack: white noise through a 1.8 kHz low-pass with a fast decay, plus two later, weaker reports.
            var crack = new float[n];
            Synth.WhiteNoise(crack, seed);
            var crackLp = Biquad.Create(BiquadType.LowPass, 1800f, 0.7f, sampleRate);
            crackLp.Process(crack);
            float seconds = n / (float)sampleRate;
            float r1 = 0.12f + 0.1f * rng.Next01(), r2 = 0.3f + 0.2f * rng.Next01();
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sampleRate;
                float e = MathUtil.Exp(-t / 0.06f);
                if (t > r1) e += 0.55f * MathUtil.Exp(-(t - r1) / 0.09f);
                if (t > r2) e += 0.35f * MathUtil.Exp(-(t - r2) / 0.14f);
                crack[i] *= e;
            }
            // Rumble: brown noise, low-passed, with slow random swells and an overall decay.
            var rumble = new float[n];
            Synth.BrownNoise(rumble, seed + 1);
            var rumbleLp = Biquad.Create(BiquadType.LowPass, 160f, 0.8f, sampleRate);
            rumbleLp.Process(rumble);
            var rumbleHp = Biquad.Create(BiquadType.HighPass, 28f, 0.7f, sampleRate);
            rumbleHp.Process(rumble);
            Synth.Normalize(rumble, 1f);
            float f1 = 0.7f + 0.5f * rng.Next01(), f2 = 1.9f + 0.9f * rng.Next01(), ph1 = rng.Next01() * MathUtil.TwoPi, ph2 = rng.Next01() * MathUtil.TwoPi;
            float tau = seconds * 0.38f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sampleRate;
                float swell = 0.6f + 0.25f * MathUtil.Sin(MathUtil.TwoPi * f1 * t + ph1) + 0.15f * MathUtil.Sin(MathUtil.TwoPi * f2 * t + ph2);
                float build = MathUtil.Clamp01(t / 0.08f);
                buffer[i] = crack[i] * 0.9f + rumble[i] * swell * build * MathUtil.Exp(-t / tau) * 0.8f;
            }
            Synth.AttackRelease(buffer, 0.002f, seconds * 0.3f, sampleRate);
            Synth.SoftClip(buffer, 1.2f);
            Synth.Normalize(buffer, 0.95f);
        }

        /// <summary>One rain droplet on the visor: a 1 ms click through a bright band-pass with a short ring of the helmet shell.</summary>
        public static void DropletTick(float[] buffer, int sampleRate, int seed = 1616)
        {
            Synth.Fill(buffer, 0f);
            var click = new float[buffer.Length];
            Synth.WhiteNoise(click, seed);
            var bp = Biquad.Create(BiquadType.BandPass, 4200f, 1.4f, sampleRate);
            bp.Process(click);
            Synth.ExpDecay(click, 0.0025f, sampleRate);
            Resonance(buffer, sampleRate, 2300f, 0.5f, 0.006f);
            Resonance(buffer, sampleRate, 5200f, 0.25f, 0.003f);
            for (int i = 0; i < buffer.Length; i++) buffer[i] += click[i] * 1.2f;
            Synth.AttackRelease(buffer, 0.0003f, 0.004f, sampleRate);
            Synth.Normalize(buffer, 0.9f);
        }

        /// <summary>Metal scrape bed: bright band-passed noise with fast flutter; seamless.</summary>
        public static void ScrapeLoop(float[] buffer, int sampleRate, int seed = 1010)
        {
            var src = Scratch(buffer, sampleRate, 0.03f);
            Synth.WhiteNoise(src, seed);
            var bp = Biquad.Create(BiquadType.BandPass, 2600f, 1.5f, sampleRate);
            bp.Process(src);
            var pk = Biquad.Create(BiquadType.Peak, 4200f, 4f, sampleRate, 8f);
            pk.Process(src);
            Flutter(src, buffer.Length, sampleRate, 23f, 0.5f);
            FinishNoiseLoop(src, buffer, 0.9f);
        }

        /// <summary>Gear-change "clack": 8 ms click plus a short 1.5 kHz ring.</summary>
        public static void GearClack(float[] buffer, int sampleRate, int seed = 1111)
        {
            Synth.Fill(buffer, 0f);
            int click = Math.Min(buffer.Length, (int)(0.008f * sampleRate));
            var rng = new NoiseRng(seed);
            for (int i = 0; i < click; i++) buffer[i] = rng.NextSigned();
            Resonance(buffer, sampleRate, 1500f, 0.5f, 0.02f);
            Resonance(buffer, sampleRate, 520f, 0.35f, 0.03f);
            Synth.AttackRelease(buffer, 0f, 0.01f, sampleRate);
            Synth.Normalize(buffer, 0.9f);
        }

        /// <summary>Rubber chirp, 0.14 s: a squeal that falls from 2.1 to 1.3 kHz over a short band of noise (wheel touchdown, clutch bite).</summary>
        public static void TyreChirp(float[] buffer, int sampleRate, int seed = 1919)
        {
            Synth.Fill(buffer, 0f);
            Synth.WhiteNoise(buffer, seed, 0.8f);
            var bp = Biquad.Create(BiquadType.BandPass, 1700f, 2.5f, sampleRate);
            bp.Process(buffer);
            Synth.SweepSine(buffer, 2100f, 1300f, sampleRate, 0.5f);
            Synth.ExpDecay(buffer, 0.045f, sampleRate);
            Synth.AttackRelease(buffer, 0.004f, 0.02f, sampleRate);
            Synth.Normalize(buffer, 0.85f);
        }

        /// <summary>Exhaust pop: 60 ms low-passed noise burst.</summary>
        public static void ExhaustPop(float[] buffer, int sampleRate, int seed = 1212)
        {
            Synth.Fill(buffer, 0f);
            Synth.WhiteNoise(buffer, seed);
            var lp = Biquad.Create(BiquadType.LowPass, 320f, 1.2f, sampleRate);
            lp.Process(buffer);
            Synth.ExpDecay(buffer, 0.02f, sampleRate);
            Resonance(buffer, sampleRate, 110f, 0.6f, 0.04f);
            Synth.AttackRelease(buffer, 0f, 0.01f, sampleRate);
            Synth.Normalize(buffer, 0.95f);
        }

        /// <summary>Suspension bump: 60 Hz thump with a soft noise transient.</summary>
        public static void SuspensionBump(float[] buffer, int sampleRate, int seed = 1313)
        {
            Synth.Fill(buffer, 0f);
            Resonance(buffer, sampleRate, 60f, 1f, 0.07f);
            var burst = new float[buffer.Length];
            Synth.WhiteNoise(burst, seed, 0.4f);
            var lp = Biquad.Create(BiquadType.LowPass, 400f, 0.7f, sampleRate);
            lp.Process(burst);
            Synth.ExpDecay(burst, 0.015f, sampleRate);
            for (int i = 0; i < buffer.Length; i++) buffer[i] += burst[i];
            Synth.AttackRelease(buffer, 0.002f, 0.01f, sampleRate);
            Synth.Normalize(buffer, 0.9f);
        }

        /// <summary>Body/ragdoll thud: softer and higher than the suspension bump.</summary>
        public static void BodyThud(float[] buffer, int sampleRate, int seed = 1414)
        {
            Synth.Fill(buffer, 0f);
            Resonance(buffer, sampleRate, 110f, 0.8f, 0.05f);
            Resonance(buffer, sampleRate, 190f, 0.4f, 0.03f);
            var burst = new float[buffer.Length];
            Synth.WhiteNoise(burst, seed, 0.5f);
            var lp = Biquad.Create(BiquadType.LowPass, 900f, 0.7f, sampleRate);
            lp.Process(burst);
            Synth.ExpDecay(burst, 0.012f, sampleRate);
            for (int i = 0; i < buffer.Length; i++) buffer[i] += burst[i];
            Synth.AttackRelease(buffer, 0.001f, 0.01f, sampleRate);
            Synth.Normalize(buffer, 0.9f);
        }

        /// <summary>Two-tone square horn (traffic), 0.4 s.</summary>
        public static void Horn(float[] buffer, int sampleRate)
        {
            Synth.Fill(buffer, 0f);
            Synth.Pulse(buffer, 392f, sampleRate, 0.5f, 0.5f);
            Synth.Pulse(buffer, 494f, sampleRate, 0.5f, 0.5f);
            var lp = Biquad.Create(BiquadType.LowPass, 2500f, 0.8f, sampleRate);
            lp.Process(buffer);
            Synth.AttackRelease(buffer, 0.01f, 0.05f, sampleRate);
            Synth.Normalize(buffer, 0.8f);
        }

        /// <summary>UI blip: 880 Hz sine, 60 ms.</summary>
        public static void UiBlip(float[] buffer, int sampleRate)
        {
            Synth.Fill(buffer, 0f);
            Synth.Sine(buffer, 880f, sampleRate, 0.8f);
            Synth.AttackRelease(buffer, 0.003f, 0.03f, sampleRate);
            Synth.Normalize(buffer, 0.7f);
        }

        /// <summary>UI click (confirm): a 1.3 kHz tick with its octave, 40 ms.</summary>
        public static void UiClick(float[] buffer, int sampleRate)
        {
            Synth.Fill(buffer, 0f);
            Resonance(buffer, sampleRate, 1320f, 0.7f, 0.008f);
            Resonance(buffer, sampleRate, 2640f, 0.3f, 0.004f);
            Synth.AttackRelease(buffer, 0.0008f, 0.008f, sampleRate);
            Synth.Normalize(buffer, 0.7f);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Adds a decaying sine ("mode") of amplitude 'amp' and time constant 'tauS'.</summary>
        public static void Resonance(float[] buffer, int sampleRate, float freqHz, float amp, float tauS)
        {
            float k = MathUtil.Exp(-1f / (MathUtil.Max(1e-4f, tauS) * sampleRate));
            float g = amp, ph = 0f, inc = freqHz / sampleRate;
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] += g * MathUtil.Sin(ph * MathUtil.TwoPi);
                ph += inc; if (ph >= 1f) ph -= 1f;
                g *= k;
            }
        }

        /// <summary>Multiplies by 1 + depth·sin(2π·rateHz·t), with the rate snapped so it repeats exactly every 'loopSamples'.</summary>
        static void Flutter(float[] buffer, int loopSamples, int sampleRate, float rateHz, float depth)
        {
            float seconds = loopSamples / (float)sampleRate;
            float rate = Synth.LoopFrequency(rateHz, seconds, sampleRate);
            float ph = 0f;
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] *= 1f + depth * MathUtil.Sin(ph * MathUtil.TwoPi);
                ph += rate / sampleRate; if (ph >= 1f) ph -= 1f;
            }
        }

        /// <summary>Runs a filter over the buffer twice so its state at sample 0 matches the loop's steady state.</summary>
        static void PrimeAndProcess(ref Biquad filter, float[] buffer)
        {
            int prime = Math.Min(buffer.Length, 4096);
            for (int i = buffer.Length - prime; i < buffer.Length; i++) filter.Process(buffer[i]);
            filter.Process(buffer);
        }

        /// <summary>Zeroed scratch buffer longer than the output by the cross-fade length (see <see cref="Synth.MakeSeamless"/>).</summary>
        static float[] Scratch(float[] buffer, int sampleRate, float fadeSeconds)
            => new float[buffer.Length + Math.Max(8, (int)(fadeSeconds * sampleRate))];

        static void FinishNoiseLoop(float[] source, float[] buffer, float peak)
        {
            Synth.RemoveDc(source);
            Synth.MakeSeamless(source, buffer);
            Synth.Normalize(buffer, peak);
        }
    }
}
