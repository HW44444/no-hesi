using System;

namespace NoHesi.Core.Audio
{
    /// <summary>Exhaust character of a bike, chosen from its engine layout (design §14: twin thump, triple howl, inline-four scream, V4 bark).</summary>
    public enum EngineCharacter { Twin, Triple, InlineFour, V4 }

    /// <summary>
    /// Maps engine state (rpm, throttle, gear-shift state, limiter) to the pitch and gain of the four
    /// procedural engine layers plus the intake-noise gain, low-pass cutoff, exhaust pops, gear clacks and
    /// limiter stutter. Pure maths, stepped once per frame by <c>EngineAudio</c>. Deterministic (pop timing
    /// uses its own seeded rng) and allocation-free after construction.
    /// </summary>
    public sealed class EngineSoundModel
    {
        public const int LayerCount = 4;
        public const int LayerLow = 0;       // fundamental saw (rendered at SynthClips.EngineRefHz)
        public const int LayerMid = 1;       // harmonics 2..6 (rendered at EngineRefHz: pitch is the same ratio)
        public const int LayerRumble = 2;    // sub-octave exhaust (rendered at EngineRefHz/2)
        public const int LayerIntake = 3;    // intake noise (pitch follows rpm slightly)

        [Serializable]
        public struct Settings
        {
            /// <summary>Combustion events per crank revolution (4-stroke: cylinders / 2).</summary>
            public float FiringsPerRev;
            /// <summary>Fundamental (Hz) the engine clips are rendered at; layer pitch = fundamental / ReferenceHz. Keep idle..redline inside pitch 0.1..3.</summary>
            public float ReferenceHz;
            /// <summary>Gains interpolate: at idle the rumble dominates, at redline the mid layer.</summary>
            public float LowGainIdle, LowGainRedline;
            public float MidGainIdle, MidGainRedline;
            public float RumbleGainIdle, RumbleGainRedline;
            /// <summary>Extra mid gain added at full throttle (brightness).</summary>
            public float ThrottleBrightness;
            /// <summary>Overall level at closed throttle relative to full throttle (engine braking is quieter).</summary>
            public float ClosedThrottleLevel;
            /// <summary>Intake noise gain at full throttle and redline.</summary>
            public float IntakeGainMax;
            /// <summary>Low-pass cutoff (Hz) at closed throttle / idle and at full throttle / redline.</summary>
            public float LowpassClosedHz, LowpassOpenHz;
            /// <summary>Gain multiplier during the ignition cut of a shift and how fast it recovers afterwards (1/s).</summary>
            public float ShiftDipGain, ShiftRecoveryRate;
            /// <summary>Length of that cut (s) without a quickshifter, and the fraction of it a full quickshifter saves (design §14: 50 ms, shortened).</summary>
            public float ShiftCutS, QuickshiftCutReduction;
            /// <summary>Exhaust pops of a quickshifted full-throttle upshift (the unburnt charge of the cut); 0 = none.</summary>
            public int QuickshiftPops;
            /// <summary>Throttle must fall from above 'PopThrottleFrom' to below 'PopThrottleTo' within 'PopWindowS' to arm pops.</summary>
            public float PopThrottleFrom, PopThrottleTo, PopWindowS;
            /// <summary>Rpm fraction (of redline) above which a throttle close pops.</summary>
            public float PopMinRpmFraction;
            /// <summary>Pops per throttle close (min..max) spread over 0.1–0.4 s.</summary>
            public int PopCountMin, PopCountMax;
            public float PopGainMin, PopGainMax;
            /// <summary>Limiter stutter rate (Hz) and depth (0..1 of gain removed on the off half).</summary>
            public float StutterHz, StutterDepth;
            /// <summary>Exponential smoothing rate for gains (1/s); pitch is not smoothed (rpm is already physical).</summary>
            public float GainSmoothing;
            /// <summary>Intake pitch spread: pitch = 1 + IntakePitchSpread·rpmFraction.</summary>
            public float IntakePitchSpread;
            /// <summary>Pitch multiplier applied to all layers (lets a twin render at a lower reference without re-synthesis).</summary>
            public float PitchScale;

            public static Settings Default => new Settings
            {
                FiringsPerRev = 2f,
                ReferenceHz = SynthClips.EngineRefHz,
                LowGainIdle = 0.55f, LowGainRedline = 0.75f,
                MidGainIdle = 0.08f, MidGainRedline = 0.55f,
                RumbleGainIdle = 0.8f, RumbleGainRedline = 0.25f,
                ThrottleBrightness = 0.35f,
                ClosedThrottleLevel = 0.55f,
                IntakeGainMax = 0.7f,
                LowpassClosedHz = 900f, LowpassOpenHz = 9000f,
                ShiftDipGain = 0.05f, ShiftRecoveryRate = 35f,
                ShiftCutS = 0.05f, QuickshiftCutReduction = 0.6f, QuickshiftPops = 1,
                PopThrottleFrom = 0.6f, PopThrottleTo = 0.15f, PopWindowS = 0.25f,
                PopMinRpmFraction = 0.6f,
                PopCountMin = 1, PopCountMax = 4,
                PopGainMin = 0.35f, PopGainMax = 0.9f,
                StutterHz = 24f, StutterDepth = 0.85f,
                GainSmoothing = 20f,
                IntakePitchSpread = 0.6f,
                PitchScale = 1f,
            };

            /// <summary>Default settings for an engine character (firings per rev, tonal balance).</summary>
            public static Settings For(EngineCharacter character)
            {
                var s = Default;
                switch (character)
                {
                    case EngineCharacter.Twin:
                        s.FiringsPerRev = 1f; s.ReferenceHz = 120f; s.RumbleGainIdle = 0.95f; s.RumbleGainRedline = 0.45f; s.MidGainRedline = 0.4f; s.LowpassOpenHz = 6500f;
                        break;
                    case EngineCharacter.Triple:
                        s.FiringsPerRev = 1.5f; s.ReferenceHz = 180f; s.MidGainRedline = 0.6f; s.ThrottleBrightness = 0.4f; s.LowpassOpenHz = 8000f;
                        break;
                    case EngineCharacter.V4:
                        s.FiringsPerRev = 2f; s.RumbleGainIdle = 0.9f; s.MidGainRedline = 0.65f; s.ThrottleBrightness = 0.45f; s.LowpassOpenHz = 10000f;
                        break;
                    default:
                        break;
                }
                return s;
            }
        }

        public struct Input
        {
            public float Rpm;
            public float Throttle;         // 0..1 applied (after the shift, limiter and traction cuts)
            public bool IsShifting;
            public int Gear;
            public float RevLimiterCut;    // 0..1
            public float Quickshifter01;   // 0 = clutch shift, 1 = full quickshifter
        }

        /// <summary>Per-frame events; the MonoBehaviour fires one-shots for these.</summary>
        public struct Events
        {
            public bool ShiftClack;        // a gear change began this step
            public float ClutchChirp;      // 0..1 clutch / driveline chirp of that change (0 with a full quickshifter)
            public bool Pop;               // an exhaust pop fires this step
            public float PopGain;          // 0..1
        }

        readonly Settings cfg;
        readonly float idleRpm, redlineRpm;
        readonly float[] pitch = new float[LayerCount];
        readonly float[] gain = new float[LayerCount];
        readonly float[] targetGain = new float[LayerCount];
        readonly float[] smoothGain = new float[LayerCount];

        float shiftDip = 1f;
        float shiftCutLeft;
        bool wasShifting;
        int lastGear;
        float stutterPhase;
        float lowpassHz;
        float intakeGain;
        float overallLevel, smoothLevel;
        float fundamentalHz;
        float throttleWasHigh = -1f;     // time since throttle last exceeded PopThrottleFrom (negative = never)
        int popsPending;
        float popTimer;
        float popSpacing;
        NoiseRng rng;
        Events events;

        public EngineSoundModel(float idleRpm, float redlineRpm) : this(idleRpm, redlineRpm, Settings.Default) { }

        public EngineSoundModel(float idleRpm, float redlineRpm, Settings settings, int seed = 7)
        {
            this.idleRpm = MathUtil.Max(100f, idleRpm);
            this.redlineRpm = MathUtil.Max(this.idleRpm + 100f, redlineRpm);
            cfg = settings;
            if (cfg.PitchScale <= 0f) cfg.PitchScale = 1f;
            if (cfg.ReferenceHz <= 0f) cfg.ReferenceHz = SynthClips.EngineRefHz;
            rng = new NoiseRng(seed);
            Reset();
        }

        public Settings Config => cfg;
        public float IdleRpm => idleRpm;
        public float RedlineRpm => redlineRpm;

        /// <summary>Pitch multiplier for a layer relative to the clip rendered at its reference frequency.</summary>
        public float LayerPitch(int layer) => pitch[layer];
        /// <summary>Gain 0..1 for a layer (already includes shift dip and limiter stutter).</summary>
        public float LayerGain(int layer) => gain[layer];
        public float IntakeGain => intakeGain;
        /// <summary>
        /// Overall engine level 0..1 for a single-voice renderer (the real-time EngineSynth): the throttle level
        /// (closed throttle is quieter, never silent), smoothed, times the shift dip and the limiter stutter.
        /// </summary>
        public float OverallLevel => overallLevel;
        public float LowpassCutoffHz => lowpassHz;
        public float FundamentalHz => fundamentalHz;
        public float ShiftDip => shiftDip;
        public Events LastEvents => events;

        /// <summary>Rpm as a 0..1 fraction between idle and redline.</summary>
        public float RpmFraction(float rpm) => MathUtil.Clamp01((rpm - idleRpm) / (redlineRpm - idleRpm));

        /// <summary>Firing fundamental in Hz for an rpm (rpm/60 × firings per rev).</summary>
        public float Fundamental(float rpm) => MathUtil.Max(0f, rpm) / 60f * cfg.FiringsPerRev;

        /// <summary>Parses the catalog's manufacturerStyle text into an engine character ("twin", "triple", "V4", else inline four).</summary>
        public static EngineCharacter CharacterFromStyle(string style)
        {
            if (string.IsNullOrEmpty(style)) return EngineCharacter.InlineFour;
            string s = style.ToLowerInvariant();
            if (s.Contains("v4") || s.Contains("superbike")) return EngineCharacter.V4;
            if (s.Contains("twin")) return EngineCharacter.Twin;
            if (s.Contains("triple")) return EngineCharacter.Triple;
            return EngineCharacter.InlineFour;
        }

        public void Reset()
        {
            for (int i = 0; i < LayerCount; i++) { pitch[i] = 1f; gain[i] = 0f; targetGain[i] = 0f; smoothGain[i] = 0f; }
            shiftDip = 1f; shiftCutLeft = 0f; wasShifting = false; lastGear = 0; stutterPhase = 0f;
            lowpassHz = cfg.LowpassClosedHz; intakeGain = 0f; overallLevel = 0f; smoothLevel = 0f; fundamentalHz = Fundamental(idleRpm);
            throttleWasHigh = -1f; popsPending = 0; popTimer = 0f; popSpacing = 0.1f;
            events = default;
        }

        public void Step(in Input input, float dt)
        {
            dt = MathUtil.Max(0f, dt);
            events = default;
            float rpm = MathUtil.Max(0f, input.Rpm);
            float throttle = MathUtil.Clamp01(input.Throttle);
            float r = RpmFraction(rpm);

            // ---- pitch: fundamental relative to the rendered reference
            fundamentalHz = Fundamental(rpm);
            float refHz = cfg.ReferenceHz;
            float basePitch = MathUtil.Max(0.05f, fundamentalHz / refHz) * cfg.PitchScale;
            pitch[LayerLow] = basePitch;
            pitch[LayerMid] = basePitch;
            pitch[LayerRumble] = basePitch;      // clip rendered at ref/2 so the same ratio yields f/2
            pitch[LayerIntake] = 1f + cfg.IntakePitchSpread * r;

            // ---- shift dip + clack
            bool shiftStarted = input.IsShifting && !wasShifting;
            if (!shiftStarted && input.Gear != lastGear && lastGear != 0 && input.Gear != 0) shiftStarted = true;
            float quickshifter = MathUtil.Clamp01(input.Quickshifter01);
            bool upshift = shiftStarted && input.Gear > lastGear && lastGear > 0;
            if (shiftStarted)
            {
                shiftCutLeft = cfg.ShiftCutS * (1f - MathUtil.Clamp01(cfg.QuickshiftCutReduction) * quickshifter);
                events.ShiftClack = true;
                events.ClutchChirp = (1f - quickshifter) * MathUtil.Lerp(0.3f, 1f, r);
            }
            wasShifting = input.IsShifting;
            lastGear = input.Gear;
            // The cut is its own short silence, not the whole shift time: a clutch shift then stays on the closed-throttle
            // level for as long as the physics keep the throttle cut, a quickshifter is back on the power at once.
            if (shiftCutLeft > 0f) { shiftDip = cfg.ShiftDipGain; shiftCutLeft -= dt; }
            else shiftDip = MathUtil.Damp(shiftDip, 1f, cfg.ShiftRecoveryRate, dt);

            // ---- limiter stutter
            float stutter = 1f;
            float cut = MathUtil.Clamp01(input.RevLimiterCut);
            if (cut > 0.001f)
            {
                stutterPhase += cfg.StutterHz * dt;
                if (stutterPhase >= 1f) stutterPhase -= MathUtil.Floor(stutterPhase);
                float square = stutterPhase < 0.5f ? 1f : 0f;
                stutter = 1f - cfg.StutterDepth * cut * square;
            }
            else stutterPhase = 0f;

            // ---- level: throttle opens the mix, closed throttle is quieter but never silent
            float level = MathUtil.Lerp(cfg.ClosedThrottleLevel, 1f, throttle);
            float bright = cfg.ThrottleBrightness * throttle;
            targetGain[LayerLow] = MathUtil.Clamp01(MathUtil.Lerp(cfg.LowGainIdle, cfg.LowGainRedline, r) * level);
            targetGain[LayerMid] = MathUtil.Clamp01((MathUtil.Lerp(cfg.MidGainIdle, cfg.MidGainRedline, r) + bright * r) * level);
            targetGain[LayerRumble] = MathUtil.Clamp01(MathUtil.Lerp(cfg.RumbleGainIdle, cfg.RumbleGainRedline, r) * level);
            targetGain[LayerIntake] = MathUtil.Clamp01(cfg.IntakeGainMax * throttle * (0.3f + 0.7f * r));

            float mod = shiftDip * stutter;
            smoothLevel = MathUtil.Damp(smoothLevel, level, cfg.GainSmoothing, dt);
            overallLevel = MathUtil.Clamp01(smoothLevel * mod);
            for (int i = 0; i < LayerCount; i++)
            {
                smoothGain[i] = MathUtil.Damp(smoothGain[i], targetGain[i], cfg.GainSmoothing, dt);
                gain[i] = MathUtil.Clamp01(smoothGain[i] * mod);
            }
            intakeGain = gain[LayerIntake];

            // ---- low-pass opens with throttle and rpm
            float open = MathUtil.Clamp01(0.65f * throttle + 0.35f * r);
            lowpassHz = MathUtil.Lerp(cfg.LowpassClosedHz, cfg.LowpassOpenHz, open * open);

            // ---- exhaust pops on throttle close at high rpm
            // The applied throttle also drops to zero in the gearbox and limiter cuts. Those are not the rider closing the
            // throttle: they neither arm the pops nor use up the window.
            bool engineCut = input.IsShifting || cut > 0.05f;
            if (throttle > cfg.PopThrottleFrom) throttleWasHigh = 0f;
            else if (throttleWasHigh >= 0f && !engineCut) throttleWasHigh += dt;
            if (upshift && quickshifter >= 0.5f && throttle > cfg.PopThrottleFrom && r >= cfg.PopMinRpmFraction && popsPending == 0 && cfg.QuickshiftPops > 0)
            {
                popsPending = cfg.QuickshiftPops;
                popTimer = shiftCutLeft;                    // as the ignition comes back
                popSpacing = 0.05f;
            }
            else if (!engineCut && throttleWasHigh >= 0f && throttleWasHigh <= cfg.PopWindowS && throttle < cfg.PopThrottleTo && r >= cfg.PopMinRpmFraction && popsPending == 0)
            {
                popsPending = (int)rng.Range(cfg.PopCountMin, cfg.PopCountMax + 0.999f);
                if (popsPending < 1) popsPending = 1;
                popTimer = rng.Range(0.02f, 0.08f);
                popSpacing = rng.Range(0.1f, 0.4f) / popsPending;
                throttleWasHigh = -1f;
            }
            if (popsPending > 0)
            {
                popTimer -= dt;
                if (popTimer <= 0f)
                {
                    popsPending--;
                    events.Pop = true;
                    events.PopGain = rng.Range(cfg.PopGainMin, cfg.PopGainMax) * MathUtil.Lerp(0.6f, 1f, r);
                    popTimer = popSpacing * rng.Range(0.6f, 1.4f);
                }
            }
        }
    }
}
