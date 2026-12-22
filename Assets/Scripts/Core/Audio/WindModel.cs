using System;

namespace NoHesi.Core.Audio
{
    /// <summary>
    /// Wind noise against the rider: gain grows with the cube of speed (aerodynamic pressure × velocity) and the
    /// low-pass cutoff opens in proportion to it. In first person the helmet shell muffles the wind (its cutoff still
    /// rises with speed, but only to <c>HelmetCutoffHz</c>), it is louder, and a second layer, the shell's own low
    /// resonance, booms with it. A stereo flutter appears above a threshold speed. Pure maths for <c>BikeAudio</c>.
    /// </summary>
    public sealed class WindModel
    {
        [Serializable]
        public struct Settings
        {
            /// <summary>Speed (m/s) at which the wind gain reaches 1 in third person.</summary>
            public float FullGainSpeedMs;
            /// <summary>Gain multiplier in first person (helmet cam).</summary>
            public float FirstPersonBoost;
            /// <summary>Low-pass cutoff (Hz) at rest and at full-gain speed.</summary>
            public float CutoffMinHz, CutoffMaxHz;
            /// <summary>Low-pass cutoff at full-gain speed in first person (helmet muffling, Hz).</summary>
            public float HelmetCutoffHz;
            /// <summary>Gain of the helmet resonance layer relative to the wind gain, in first person only.</summary>
            public float HelmetResonance;
            /// <summary>Speed (m/s) above which the stereo flutter starts and the speed at which it is fully developed.</summary>
            public float FlutterStartMs, FlutterFullMs;
            /// <summary>Flutter rate (Hz) and pan depth (0..1).</summary>
            public float FlutterHz, FlutterDepth;
            /// <summary>Pitch multiplier at rest and at full-gain speed.</summary>
            public float PitchMin, PitchMax;
            /// <summary>Gain reduction when the rider tucks (0..1 of the gain removed).</summary>
            public float TuckReduction;
            /// <summary>Smoothing rate for gain changes (1/s).</summary>
            public float Smoothing;

            public static Settings Default => new Settings
            {
                FullGainSpeedMs = 70f,
                FirstPersonBoost = 2.2f,
                CutoffMinHz = 250f, CutoffMaxHz = 6000f,
                HelmetCutoffHz = 1800f, HelmetResonance = 0.8f,
                FlutterStartMs = 41.7f, FlutterFullMs = 75f,
                FlutterHz = 11f, FlutterDepth = 0.35f,
                PitchMin = 0.7f, PitchMax = 1.35f,
                TuckReduction = 0.3f,
                Smoothing = 12f,
            };
        }

        readonly Settings cfg;
        float gain, resonance, pan, cutoff, pitch, flutterPhase;

        public WindModel() : this(Settings.Default) { }
        public WindModel(Settings settings) { cfg = settings; Reset(); }

        public Settings Config => cfg;
        public float Gain => gain;
        /// <summary>Smoothed gain 0..1 of the helmet resonance layer (0 in third person).</summary>
        public float ResonanceGain => resonance;
        /// <summary>Stereo pan -1..1 from the flutter (0 = centre).</summary>
        public float Pan => pan;
        public float CutoffHz => cutoff;
        public float Pitch => pitch;

        public void Reset() { gain = 0f; resonance = 0f; pan = 0f; cutoff = cfg.CutoffMinHz; pitch = cfg.PitchMin; flutterPhase = 0f; }

        /// <summary>Instantaneous (unsmoothed) wind gain for a speed and view; cubic in speed, clamped to 0..1.</summary>
        public float TargetGain(float speedMs, bool firstPerson, float tuck01 = 0f)
        {
            float x = MathUtil.Clamp01(MathUtil.Abs(speedMs) / MathUtil.Max(1f, cfg.FullGainSpeedMs));
            float g = x * x * x;
            if (firstPerson) g *= cfg.FirstPersonBoost;
            g *= 1f - cfg.TuckReduction * MathUtil.Clamp01(tuck01);
            return MathUtil.Clamp01(g);
        }

        /// <summary>Effective low-pass cutoff (Hz) for a speed and view.</summary>
        public float TargetCutoff(float speedMs, bool firstPerson)
        {
            float x = MathUtil.Clamp01(MathUtil.Abs(speedMs) / MathUtil.Max(1f, cfg.FullGainSpeedMs));
            float max = firstPerson ? MathUtil.Min(cfg.CutoffMaxHz, cfg.HelmetCutoffHz) : cfg.CutoffMaxHz;
            return MathUtil.Lerp(cfg.CutoffMinHz, max, x);
        }

        /// <summary>Flutter amount 0..1 for a speed.</summary>
        public float FlutterAmount(float speedMs) => MathUtil.InverseLerp(cfg.FlutterStartMs, cfg.FlutterFullMs, MathUtil.Abs(speedMs));

        public void Step(float speedMs, bool firstPerson, float tuck01, float dt)
        {
            dt = MathUtil.Max(0f, dt);
            float x = MathUtil.Clamp01(MathUtil.Abs(speedMs) / MathUtil.Max(1f, cfg.FullGainSpeedMs));
            float target = TargetGain(speedMs, firstPerson, tuck01);
            gain = MathUtil.Damp(gain, target, cfg.Smoothing, dt);
            resonance = MathUtil.Damp(resonance, firstPerson ? MathUtil.Clamp01(target * cfg.HelmetResonance) : 0f, cfg.Smoothing, dt);
            cutoff = MathUtil.Damp(cutoff, TargetCutoff(speedMs, firstPerson), cfg.Smoothing, dt);
            pitch = MathUtil.Lerp(cfg.PitchMin, cfg.PitchMax, x);
            float flutter = FlutterAmount(speedMs);
            if (flutter > 0f)
            {
                flutterPhase += cfg.FlutterHz * dt;
                if (flutterPhase >= 1f) flutterPhase -= MathUtil.Floor(flutterPhase);
                pan = MathUtil.Sin(flutterPhase * MathUtil.TwoPi) * cfg.FlutterDepth * flutter;
            }
            else { pan = MathUtil.Damp(pan, 0f, cfg.Smoothing, dt); flutterPhase = 0f; }
        }
    }
}
