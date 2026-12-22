namespace NoHesi.Core.Audio
{
    /// <summary>
    /// Weather one-shots (design §5.6 / §14): thunder that arrives after its lightning flash by distance / speed of
    /// sound, quieter and duller the further away it struck, and the individual ticks of rain droplets on the
    /// visor in first person, at a rate that follows the apparent rain. Deterministic for a seed, fixed queue,
    /// no allocation after construction. The Runtime plays what <see cref="Step"/> reports.
    /// </summary>
    public sealed class WeatherAudioModel
    {
        public struct Settings
        {
            /// <summary>Speed of sound (m/s): the thunder delay is distance / this.</summary>
            public float SpeedOfSoundMs;
            /// <summary>Strike distances (m) at which the thunder is loudest and at which it has faded to the far gain.</summary>
            public float NearDistanceM, FarDistanceM;
            public float NearGain, FarGain;
            /// <summary>Low-pass cutoff of a near crack and of a distant rumble (Hz).</summary>
            public float NearCutoffHz, FarCutoffHz;
            /// <summary>Playback pitch range of a strike (random, lower = bigger).</summary>
            public float PitchMin, PitchMax;
            /// <summary>Visor ticks per second at full rain in first person.</summary>
            public float TicksPerSecondAtFull;
            /// <summary>Rain amount below which no tick plays.</summary>
            public float TickMinAmount;
            public float TickGainMin, TickGainMax;
            /// <summary>Most ticks reported by one step (a hitch never fires a burst).</summary>
            public int MaxTicksPerStep;

            public static Settings Default => new Settings
            {
                SpeedOfSoundMs = 343f,
                NearDistanceM = 300f, FarDistanceM = 4000f,
                NearGain = 1f, FarGain = 0.25f,
                NearCutoffHz = 6000f, FarCutoffHz = 500f,
                PitchMin = 0.8f, PitchMax = 1.15f,
                TicksPerSecondAtFull = 16f, TickMinAmount = 0.03f,
                TickGainMin = 0.25f, TickGainMax = 1f,
                MaxTicksPerStep = 3,
            };
        }

        /// <summary>A thunderclap that is due now.</summary>
        public struct Thunder
        {
            public float DistanceM;
            public float Gain;        // 0..1
            public float CutoffHz;
            public float Pitch;
        }

        /// <summary>A droplet tick that is due now.</summary>
        public struct Tick
        {
            public float Gain;        // 0..1
            public float Pan;         // -1..1
            public int Variant;       // 0..VariantCount-1: which of the pooled pitches to use
        }

        public const int MaxPendingThunder = 8;

        Settings cfg;
        readonly float[] pendingDelay = new float[MaxPendingThunder];
        readonly float[] pendingDistance = new float[MaxPendingThunder];
        int pendingCount;
        readonly Thunder[] dueThunder = new Thunder[MaxPendingThunder];
        int dueThunderCount;
        readonly Tick[] dueTicks;
        int dueTickCount;
        float tickBudget;
        NoiseRng rng;
        readonly int seed;
        readonly int variantCount;

        public WeatherAudioModel() : this(Settings.Default, 3, 31) { }

        public WeatherAudioModel(Settings settings, int tickVariants, int seed)
        {
            cfg = settings;
            variantCount = tickVariants < 1 ? 1 : tickVariants;
            dueTicks = new Tick[settings.MaxTicksPerStep < 1 ? 1 : settings.MaxTicksPerStep];
            this.seed = seed;
            rng = new NoiseRng(seed);
        }

        public Settings Config { get => cfg; set => cfg = value; }
        /// <summary>Strikes whose thunder has not arrived yet.</summary>
        public int PendingThunder => pendingCount;
        public int DueThunderCount => dueThunderCount;
        public Thunder DueThunder(int i) => dueThunder[i];
        public int DueTickCount => dueTickCount;
        public Tick DueTick(int i) => dueTicks[i];
        public int VariantCount => variantCount;

        /// <summary>Seconds between a flash at this distance and its thunder.</summary>
        public float ThunderDelayS(float distanceM) => MathUtil.Max(0f, distanceM) / MathUtil.Max(1f, cfg.SpeedOfSoundMs);

        /// <summary>0 at the near distance (and closer) … 1 at the far distance (and beyond).</summary>
        public float Distance01(float distanceM) => MathUtil.Clamp01(MathUtil.InverseLerp(cfg.NearDistanceM, cfg.FarDistanceM, distanceM));

        public float ThunderGain(float distanceM) => MathUtil.Lerp(cfg.NearGain, cfg.FarGain, MathUtil.Sqrt(Distance01(distanceM)));
        public float ThunderCutoffHz(float distanceM) => MathUtil.Lerp(cfg.NearCutoffHz, cfg.FarCutoffHz, MathUtil.Sqrt(Distance01(distanceM)));

        /// <summary>A lightning flash at this distance: its thunder is queued. When the queue is full the latest-arriving strike is dropped.</summary>
        public void OnLightning(float distanceM)
        {
            distanceM = MathUtil.Max(0f, distanceM);
            float delay = ThunderDelayS(distanceM);
            if (pendingCount < MaxPendingThunder)
            {
                pendingDelay[pendingCount] = delay; pendingDistance[pendingCount] = distanceM; pendingCount++;
                return;
            }
            int latest = 0;
            for (int i = 1; i < pendingCount; i++) if (pendingDelay[i] > pendingDelay[latest]) latest = i;
            if (delay < pendingDelay[latest]) { pendingDelay[latest] = delay; pendingDistance[latest] = distanceM; }
        }

        /// <summary>
        /// Advances the timers. <paramref name="visorDroplets01"/> is the weather's visor droplet value (apparent rain);
        /// ticks are only produced in first person. Read the Due* members afterwards.
        /// </summary>
        public void Step(float dt, float visorDroplets01, bool firstPerson)
        {
            dueThunderCount = 0; dueTickCount = 0;
            if (dt <= 0f) return;

            for (int i = pendingCount - 1; i >= 0; i--)
            {
                pendingDelay[i] -= dt;
                if (pendingDelay[i] > 0f) continue;
                float d = pendingDistance[i];
                dueThunder[dueThunderCount++] = new Thunder
                {
                    DistanceM = d,
                    Gain = ThunderGain(d),
                    CutoffHz = ThunderCutoffHz(d),
                    Pitch = rng.Range(cfg.PitchMin, cfg.PitchMax),
                };
                int last = --pendingCount;
                pendingDelay[i] = pendingDelay[last]; pendingDistance[i] = pendingDistance[last];
            }

            float amount = MathUtil.Clamp01(visorDroplets01);
            if (!firstPerson || amount < cfg.TickMinAmount) { tickBudget = 0f; return; }
            // Poisson-like: the expected count accumulates, each whole unit fires one tick with random gain and pan,
            // and the remainder is jittered so the ticks never fall into a regular rhythm.
            tickBudget += cfg.TicksPerSecondAtFull * amount * dt;
            while (tickBudget >= 1f && dueTickCount < dueTicks.Length)
            {
                tickBudget -= 1f;
                dueTicks[dueTickCount++] = new Tick
                {
                    Gain = MathUtil.Lerp(cfg.TickGainMin, cfg.TickGainMax, rng.Next01() * rng.Next01()) * (0.5f + 0.5f * amount),
                    Pan = rng.NextSigned() * 0.8f,
                    Variant = (int)(rng.Next01() * variantCount) % variantCount,
                };
                tickBudget -= rng.Next01() * 0.6f;      // jitter: the next one comes a little later
            }
            if (tickBudget > 1f) tickBudget = 1f;
        }

        /// <summary>
        /// Level (0..1) of the rain bed for an apparent rain intensity. IWeatherState.RainIntensity counts drops per second on a
        /// linear scale where only a downpour at 300 km/h is 1 (at a standstill it is 0.33). Many drops are incoherent noise,
        /// whose amplitude goes with the square root of their number, hence the exponent of 0.5: the same downpour is 0.58 at a
        /// standstill and 0.73 at 100 km/h instead of all but vanishing under the engine.
        /// </summary>
        public static float RainBedLevel(float rainIntensity01, float exponent)
            => MathUtil.Pow(MathUtil.Clamp01(rainIntensity01), MathUtil.Clamp(exponent, 0.1f, 4f));

        public void Reset()
        {
            pendingCount = 0; dueThunderCount = 0; dueTickCount = 0; tickBudget = 0f;
            rng = new NoiseRng(seed);
        }
    }
}
