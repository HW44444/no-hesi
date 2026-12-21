namespace NoHesi.Core
{
    /// <summary>
    /// Gamepad rumble intensity from telemetry (design §3.2): a low-frequency motor driven by engine load (rpm fraction ×
    /// throttle) and the road (suspension compression changes), a high-frequency motor driven by tyre slip, plus short
    /// pulses for gear changes, near misses and police threat. Everything is scaled by the player's intensity slider. The Runtime
    /// RumbleDriver samples this every frame and hands the two motor values to whatever input backend can vibrate.
    /// </summary>
    public sealed class RumbleModel
    {
        public struct Settings
        {
            /// <summary>Low-frequency motor at full throttle and redline.</summary>
            public float EngineLowMax;
            /// <summary>Engine rumble grows with the rpm fraction from this value (idle hum is nothing).</summary>
            public float EngineRpmStart;
            /// <summary>High-frequency motor at a combined tyre slip of SlipFull (1 = friction peak).</summary>
            public float SlipHighMax;
            public float SlipStart, SlipFull;
            /// <summary>Low-frequency motor per unit of suspension compression change per second (bumps).</summary>
            public float BumpGain;
            /// <summary>Pulse amplitude and duration (s) for a near miss and for a police threat above ThreatPulseLevel.</summary>
            public float NearMissPulse, NearMissPulseS;
            public float ThreatPulse, ThreatPulseS, ThreatPulseLevel;
            /// <summary>Pulse amplitude and duration (s) of a gear change (design §3.2: a short pulse on gear change).</summary>
            public float ShiftPulse, ShiftPulseS;
            /// <summary>Exponential smoothing rate (1/s) of the continuous terms.</summary>
            public float Smoothing;

            public static Settings Default => new Settings
            {
                EngineLowMax = 0.35f,
                EngineRpmStart = 0.3f,
                SlipHighMax = 0.8f,
                SlipStart = 0.6f,
                SlipFull = 1.6f,
                BumpGain = 0.25f,
                NearMissPulse = 0.6f, NearMissPulseS = 0.12f,
                ThreatPulse = 0.5f, ThreatPulseS = 0.25f, ThreatPulseLevel = 0.7f,
                ShiftPulse = 0.3f, ShiftPulseS = 0.06f,
                Smoothing = 14f,
            };
        }

        public struct Input
        {
            public float RpmFraction;        // rpm / redline, 0..1
            public float Throttle;           // 0..1 applied
            public float FrontSlip, RearSlip;
            public float SuspensionFront01, SuspensionRear01;
            public float Threat01;
            public bool NearMiss;            // a near miss happened since the last step
            public bool GearChanged;         // the gearbox changed gear since the last step
            public bool Crashed;
        }

        public struct Output
        {
            /// <summary>Low-frequency (left) motor 0..1.</summary>
            public float Low;
            /// <summary>High-frequency (right) motor 0..1.</summary>
            public float High;
        }

        public Settings Config;
        float lowSmoothed, highSmoothed;
        float prevFront, prevRear;
        bool hasPrev;
        float pulseTimer, pulseAmplitude;
        bool threatArmed = true;
        Output last;

        public RumbleModel() : this(Settings.Default) { }
        public RumbleModel(Settings settings) { Config = settings; Reset(); }

        public Output Last => last;

        public void Reset()
        {
            lowSmoothed = highSmoothed = 0f;
            prevFront = prevRear = 0f;
            hasPrev = false;
            pulseTimer = pulseAmplitude = 0f;
            threatArmed = true;
            last = default;
        }

        /// <summary>Engine term: load × rpm above the start fraction.</summary>
        public float EngineTerm(float rpmFraction, float throttle)
        {
            float r = MathUtil.InverseLerp(Config.EngineRpmStart, 1f, MathUtil.Clamp01(rpmFraction));
            return Config.EngineLowMax * r * MathUtil.Clamp01(throttle);
        }

        /// <summary>Slip term: the worse tyre, from SlipStart to SlipFull.</summary>
        public float SlipTerm(float frontSlip, float rearSlip)
        {
            float s = MathUtil.Max(MathUtil.Abs(frontSlip), MathUtil.Abs(rearSlip));
            return Config.SlipHighMax * MathUtil.InverseLerp(Config.SlipStart, Config.SlipFull, s);
        }

        /// <summary>Advances one frame; 'intensity' is the player's slider (0 disables everything).</summary>
        public Output Step(in Input i, float intensity, float dt)
        {
            dt = MathUtil.Max(0f, dt);
            float bump = 0f;
            if (hasPrev && dt > 0f)
                bump = Config.BumpGain * (MathUtil.Abs(i.SuspensionFront01 - prevFront) + MathUtil.Abs(i.SuspensionRear01 - prevRear)) / dt;
            prevFront = i.SuspensionFront01; prevRear = i.SuspensionRear01; hasPrev = true;

            float lowTarget = i.Crashed ? 0f : MathUtil.Clamp01(EngineTerm(i.RpmFraction, i.Throttle) + bump);
            float highTarget = i.Crashed ? 0f : MathUtil.Clamp01(SlipTerm(i.FrontSlip, i.RearSlip));
            float k = MathUtil.Clamp01(Config.Smoothing * dt);
            lowSmoothed += (lowTarget - lowSmoothed) * k;
            highSmoothed += (highTarget - highSmoothed) * k;

            // Pulses: a gear change and a near miss always fire; the threat pulse fires once when the threat crosses its level.
            if (i.GearChanged && !i.Crashed) StartPulse(Config.ShiftPulse, Config.ShiftPulseS);
            if (i.NearMiss) StartPulse(Config.NearMissPulse, Config.NearMissPulseS);
            if (i.Threat01 >= Config.ThreatPulseLevel) { if (threatArmed) { StartPulse(Config.ThreatPulse, Config.ThreatPulseS); threatArmed = false; } }
            else threatArmed = true;
            float pulse = 0f;
            if (pulseTimer > 0f) { pulse = pulseAmplitude; pulseTimer -= dt; }

            float scale = MathUtil.Clamp01(intensity);
            last = new Output
            {
                Low = MathUtil.Clamp01(lowSmoothed + pulse) * scale,
                High = MathUtil.Clamp01(highSmoothed + pulse) * scale,
            };
            return last;
        }

        void StartPulse(float amplitude, float seconds)
        {
            if (amplitude <= 0f || seconds <= 0f) return;
            if (amplitude > pulseAmplitude || pulseTimer <= 0f) pulseAmplitude = amplitude;
            pulseTimer = MathUtil.Max(pulseTimer, seconds);
        }
    }
}
