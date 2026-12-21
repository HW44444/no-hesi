namespace NoHesi.Core
{
    /// <summary>
    /// The optional wheelie assist as input shaping (design §7.8 / §3.3): once the pitch passes StartFraction × balance the
    /// assist applies rear brake b = clamp((θ − 0.9·θb) / (0.1·θb), 0, MaxBrake) and multiplies the throttle by (1 − b).
    ///
    /// θ here is the pitch the bike will have LeadS seconds from now at its present nose-up rate (θ + LeadS·max(0, θ̇)).
    /// A wheelie comes up at 80–100°/s, so the 10 % band in front of the balance point is crossed in about 0.05 s: without
    /// the anticipation the brake arrives when the bike already has the momentum to go over and the assist merely delays
    /// the loop-out. With it the assist starts easing the bike off early and settles it just short of the balance point
    /// (design §3.3: 'caps the pitch angle just short of the balance point').
    ///
    /// It stays a safety net, not an autopilot (design §7.8): it never adds thrust, the brake is capped at MaxBrake, the
    /// throttle is only scaled, and a throttle pinned above PinnedThrottle switches the anticipation off again (fading out
    /// between PinnedThrottle and 1), so a rider who keeps it pinned still loops out. There is no hidden torque; the rear
    /// brake light, the engine note and the rear wheel show exactly what is holding the wheelie.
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
            /// <summary>Anticipation (s): the assist acts on the pitch the bike will reach this far ahead at its present
            /// nose-up rate. 0 = the bare design formula, which cannot stop a wheelie that comes up at speed.</summary>
            public float LeadS;
            /// <summary>Rider throttle above which the anticipation fades out (gone at 1): a pinned throttle defeats the
            /// assist (design: 0.95). 1 or more = the anticipation never fades.</summary>
            public float PinnedThrottle;

            public static Settings Default => new Settings
            {
                StartFraction = 0.9f,
                MaxBrake = 0.6f,
                ThrottleCutFraction = 1f,
                LeadS = 0.3f,
                PinnedThrottle = 0.95f,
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

        /// <summary>Rear brake fraction for a pitch and balance angle (the design formula): 0 below the start pitch,
        /// MaxBrake at the balance point.</summary>
        public float BrakeFraction(float pitchDeg, float balanceAngleDeg)
        {
            if (balanceAngleDeg <= 1e-3f) return 0f;
            float start = StartPitchDeg(balanceAngleDeg);
            float span = MathUtil.Max(1e-3f, balanceAngleDeg - start);
            return MathUtil.Clamp((pitchDeg - start) / span, 0f, MathUtil.Clamp01(cfg.MaxBrake));
        }

        /// <summary>How much of the anticipation is left for a rider throttle: 1 up to PinnedThrottle, 0 at full throttle.</summary>
        public float LeadFactor(float riderThrottle)
        {
            float pinned = cfg.PinnedThrottle;
            if (pinned >= 1f) return 1f;
            return MathUtil.Clamp01((1f - MathUtil.Clamp01(riderThrottle)) / MathUtil.Max(1e-3f, 1f - pinned));
        }

        /// <summary>The pitch (deg) the assist acts on: where the bike will be LeadS from now if it keeps rotating nose-up at
        /// this rate. A nose-down rate is never anticipated (the assist does not let go early).</summary>
        public float AnticipatedPitchDeg(float pitchDeg, float pitchRateDegS, float riderThrottle)
            => pitchDeg + MathUtil.Max(0f, cfg.LeadS) * LeadFactor(riderThrottle) * MathUtil.Max(0f, pitchRateDegS);

        /// <summary>The bare design formula for a pitch, without anticipation. Nothing happens while the front wheel is on the ground.</summary>
        public Output Shape(float pitchDeg, float balanceAngleDeg, bool frontUp) => Shape(pitchDeg, 0f, balanceAngleDeg, 0f, frontUp);

        /// <summary>Full shaping for the step from the pitch, its rate (deg/s, + nose up) and the rider's own throttle.
        /// Nothing happens while the front wheel is on the ground.</summary>
        public Output Shape(float pitchDeg, float pitchRateDegS, float balanceAngleDeg, float riderThrottle, bool frontUp)
        {
            if (!frontUp) return new Output { RearBrake = 0f, ThrottleScale = 1f };
            float b = BrakeFraction(AnticipatedPitchDeg(pitchDeg, pitchRateDegS, riderThrottle), balanceAngleDeg);
            return new Output
            {
                RearBrake = b,
                ThrottleScale = MathUtil.Clamp01(1f - MathUtil.Clamp01(cfg.ThrottleCutFraction) * b),
            };
        }
    }
}
