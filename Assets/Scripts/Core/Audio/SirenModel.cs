using System;

namespace NoHesi.Core.Audio
{
    /// <summary>
    /// Siren decisions: which pattern (wail or yelp) a pursuit vehicle plays for its intensity, the level
    /// of the distant "someone is coming" siren from the police threat, its crescendo while the rider is being
    /// caught (threat held at 1), and the global muffling low-pass the design applies to everything but the
    /// sirens at high threat.
    /// </summary>
    public sealed class SirenModel
    {
        [Serializable]
        public struct Settings
        {
            /// <summary>Threat (0..1) at which the distant siren starts and at which it reaches full gain.</summary>
            public float DistantStartThreat, DistantFullThreat;
            /// <summary>Distant siren maximum gain.</summary>
            public float DistantMaxGain;
            /// <summary>Caught crescendo (design §2.4): gain the siren swells to while the threat meter is full, and the seconds it takes.</summary>
            public float CaughtGain, CaughtRampS;
            /// <summary>Pursuit vehicle siren gain (per emitter, before 3D attenuation).</summary>
            public float PursuitGain;
            /// <summary>Emitter intensity above which the siren switches from wail to yelp.</summary>
            public float YelpIntensity;
            /// <summary>Hysteresis on the yelp switch so a jittery intensity does not flip patterns.</summary>
            public float YelpHysteresis;
            /// <summary>Threat above which the global low-pass starts and where it is strongest.</summary>
            public float MuffleStartThreat, MuffleFullThreat;
            /// <summary>Global low-pass cutoff (Hz) at full muffle; 22 kHz = none.</summary>
            public float MuffleCutoffHz;
            /// <summary>Smoothing rate (1/s) for gains.</summary>
            public float Smoothing;
            /// <summary>Distant siren pitch wobble: ±semitone fraction and rate (Hz), simulating distance/doppler drift.</summary>
            public float DistantPitchWobble, DistantWobbleHz;

            public static Settings Default => new Settings
            {
                DistantStartThreat = 0.4f, DistantFullThreat = 0.8f,
                DistantMaxGain = 0.35f,
                CaughtGain = 0.75f, CaughtRampS = 1.8f,
                PursuitGain = 0.55f,
                YelpIntensity = 0.65f, YelpHysteresis = 0.08f,
                MuffleStartThreat = 0.7f, MuffleFullThreat = 1f,
                MuffleCutoffHz = 1800f,
                Smoothing = 4f,
                DistantPitchWobble = 0.03f, DistantWobbleHz = 0.15f,
            };
        }

        public enum Pattern { Wail, Yelp }

        /// <summary>Threat at and above which the meter counts as full (caught).</summary>
        const float FullThreat = 0.999f;

        readonly Settings cfg;
        float threat, distantGain, caught, muffle, wobblePhase, distantPitch = 1f;
        bool yelp;

        public SirenModel() : this(Settings.Default) { }
        public SirenModel(Settings settings) { cfg = settings; Reset(); }

        public Settings Config => cfg;
        public float Threat => threat;
        /// <summary>Smoothed gain of the distant 2D siren.</summary>
        public float DistantGain => distantGain;
        public float DistantPitch => distantPitch;
        /// <summary>0..1 progress of the caught crescendo.</summary>
        public float Caught01 => caught;
        /// <summary>0..1 muffle amount; <see cref="GlobalCutoffHz"/> converts it to a low-pass cutoff.</summary>
        public float Muffle => muffle;
        public float GlobalCutoffHz => MathUtil.Lerp(22000f, cfg.MuffleCutoffHz, muffle);
        public bool DistantAudible => distantGain > 0.005f;

        public void Reset() { threat = 0f; distantGain = 0f; caught = 0f; muffle = 0f; wobblePhase = 0f; distantPitch = 1f; yelp = false; }

        public void SetThreat(float t) { threat = MathUtil.Clamp01(t); }

        /// <summary>Unsmoothed distant siren gain for a threat level, before the caught crescendo.</summary>
        public float TargetDistantGain(float t) => cfg.DistantMaxGain * MathUtil.SmoothStep(MathUtil.InverseLerp(cfg.DistantStartThreat, cfg.DistantFullThreat, t));

        public float TargetMuffle(float t) => MathUtil.InverseLerp(cfg.MuffleStartThreat, cfg.MuffleFullThreat, t);

        /// <summary>Pattern for an emitter intensity, with hysteresis kept per model (call for the model's own emitter) or stateless via <see cref="PatternFor"/>.</summary>
        public Pattern PatternFor(float intensity, bool currentlyYelp)
        {
            if (currentlyYelp) return intensity < cfg.YelpIntensity - cfg.YelpHysteresis ? Pattern.Wail : Pattern.Yelp;
            return intensity > cfg.YelpIntensity + cfg.YelpHysteresis ? Pattern.Yelp : Pattern.Wail;
        }

        /// <summary>Gain for a pursuit emitter that has its siren on (0 if off).</summary>
        public float PursuitGainFor(bool sirenOn, float intensity) => sirenOn ? cfg.PursuitGain * MathUtil.Lerp(0.7f, 1f, MathUtil.Clamp01(intensity)) : 0f;

        public void Step(float dt)
        {
            dt = MathUtil.Max(0f, dt);
            // The crescendo builds while the meter is full and falls back twice as fast.
            float rate = dt / MathUtil.Max(0.05f, cfg.CaughtRampS);
            caught = threat >= FullThreat ? MathUtil.Clamp01(caught + rate) : MathUtil.Clamp01(caught - 2f * rate);
            float target = MathUtil.Lerp(TargetDistantGain(threat), MathUtil.Max(cfg.CaughtGain, cfg.DistantMaxGain), caught * caught);
            distantGain = MathUtil.Damp(distantGain, target, cfg.Smoothing, dt);
            muffle = MathUtil.Damp(muffle, TargetMuffle(threat), cfg.Smoothing, dt);
            wobblePhase += cfg.DistantWobbleHz * dt;
            if (wobblePhase >= 1f) wobblePhase -= MathUtil.Floor(wobblePhase);
            distantPitch = 1f + cfg.DistantPitchWobble * MathUtil.Sin(wobblePhase * MathUtil.TwoPi);
            yelp = PatternFor(threat, yelp) == Pattern.Yelp;
        }

        /// <summary>Pattern the distant siren uses (follows threat with hysteresis).</summary>
        public Pattern DistantPattern => yelp ? Pattern.Yelp : Pattern.Wail;
    }
}
