namespace NoHesi.Core
{
    /// <summary>
    /// The optional wheelie assist as input shaping (design §7.8): once the pitch passes StartFraction × balance the
    /// assist applies rear brake b = clamp((θ − 0.9·θb) / (0.1·θb), 0, MaxBrake) and multiplies the throttle by (1 − b).
    /// It never adds thrust, so it cannot push past the balance point, and because the brake is capped at MaxBrake and
    /// the throttle is only scaled, a player who keeps the stick back with the throttle pinned can still loop out: a
    /// safety net, not an autopilot. There is no hidden torque; the rear brake light, the engine note and the rear wheel
    /// show exactly what is holding the wheelie.
    /// </summary>
    public sealed class WheelieAssistModel
    {
        public struct Settings
        {
            /// <summary>The assist starts acting at this fraction of the balance angle (design: 0.9).</summary>
            public float StartFraction;
            /// <summary>Largest rear brake the assist applies (design: 0.6).</summary>
            public float MaxBrake;
            /// <summary>The throttle is multiplied by (1 − ThrottleCutFraction × b); 1 = the design's 'reduced by the same fraction'.</summary>
            public float ThrottleCutFraction;

            public static Settings Default => new Settings
            {
                StartFraction = 0.9f,
                MaxBrake = 0.6f,
                ThrottleCutFraction = 1f,
            };
        }

        public struct Output
        {
            /// <summary>Rear brake 0..MaxBrake the assist asks for (combined with the rider's by max).</summary>
            public float RearBrake;
            /// <summary>Multiplier for the rider's throttle (1 = untouched).</summary>
            public float ThrottleScale;
            public bool Active => RearBrake > 0f;
        }

        Settings cfg;

        public WheelieAssistModel() : this(Settings.Default) { }
        public WheelieAssistModel(Settings settings) { cfg = settings; }

        public Settings Config { get => cfg; set => cfg = value; }

        /// <summary>Pitch (deg) at which the assist starts: StartFraction × balance.</summary>
        public float StartPitchDeg(float balanceAngleDeg) => MathUtil.Max(0f, cfg.StartFraction) * balanceAngleDeg;

        /// <summary>Rear brake fraction for a pitch and balance angle: 0 below the start pitch, MaxBrake at the balance point.</summary>
        public float BrakeFraction(float pitchDeg, float balanceAngleDeg)
        {
            if (balanceAngleDeg <= 1e-3f) return 0f;
            float start = StartPitchDeg(balanceAngleDeg);
            float span = MathUtil.Max(1e-3f, balanceAngleDeg - start);
            return MathUtil.Clamp((pitchDeg - start) / span, 0f, MathUtil.Clamp01(cfg.MaxBrake));
        }

        /// <summary>Full shaping for the step. Nothing happens while the front wheel is on the ground.</summary>
        public Output Shape(float pitchDeg, float balanceAngleDeg, bool frontUp)
        {
            if (!frontUp) return new Output { RearBrake = 0f, ThrottleScale = 1f };
            float b = BrakeFraction(pitchDeg, balanceAngleDeg);
            return new Output
            {
                RearBrake = b,
                ThrottleScale = MathUtil.Clamp01(1f - MathUtil.Clamp01(cfg.ThrottleCutFraction) * b),
            };
        }
    }
}
