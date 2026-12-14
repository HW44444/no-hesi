namespace NoHesi.Core
{
    /// <summary>
    /// The optional wheelie assist: a PD torque that steers the pitch toward a target a few degrees below the
    /// balance point. It is a safety net, not an autopilot: the nose-up authority is far below the gravity
    /// moment at the target (so it cannot hold a wheelie by itself and needs the player's throttle), it never
    /// pushes nose-up at or beyond the balance point, and it only acts while the front wheel is in the air.
    /// </summary>
    public sealed class WheelieAssistModel
    {
        public struct Settings
        {
            /// <summary>Target pitch sits this far below the balance angle (deg).</summary>
            public float MarginDeg;
            /// <summary>Proportional gain (Nm per deg of error).</summary>
            public float KpNmPerDeg;
            /// <summary>Derivative gain (Nm per deg/s of pitch rate).</summary>
            public float KdNmPerDegS;
            /// <summary>Largest nose-up torque as a fraction of m·g·h. Keep well below the gravity moment at the target.</summary>
            public float NoseUpAuthority;
            /// <summary>Largest nose-down torque as a fraction of m·g·h.</summary>
            public float NoseDownAuthority;
            /// <summary>No nose-up help below this throttle: a closed throttle means the player wants the front down.</summary>
            public float MinThrottleForNoseUp;

            public static Settings Default => new Settings
            {
                MarginDeg = 6f,
                KpNmPerDeg = 120f,
                KdNmPerDegS = 12f,
                NoseUpAuthority = 0.1f,
                NoseDownAuthority = 0.6f,
                MinThrottleForNoseUp = 0.05f,
            };
        }

        Settings cfg;

        public WheelieAssistModel() : this(Settings.Default) { }
        public WheelieAssistModel(Settings settings) { cfg = settings; }

        public Settings Config { get => cfg; set => cfg = value; }

        public float TargetPitchDeg(float balanceAngleDeg) => balanceAngleDeg - cfg.MarginDeg;

        /// <summary>Assist torque (Nm, + nose up) for the current state. 'mghNm' is m·g·h of the bike, 'authority' the spec's
        /// wheelieControlAuthority. Zero when the front wheel is on the ground.</summary>
        public float TorqueNm(float pitchDeg, float pitchRateDegS, float balanceAngleDeg, float throttle, bool frontUp, float mghNm, float authority = 1f)
        {
            if (!frontUp) return 0f;
            float target = TargetPitchDeg(balanceAngleDeg);
            float raw = cfg.KpNmPerDeg * (target - pitchDeg) - cfg.KdNmPerDegS * pitchRateDegS;
            float scale = MathUtil.Max(0f, authority) * MathUtil.Max(0f, mghNm);
            float noseUpMax = MathUtil.Max(0f, cfg.NoseUpAuthority) * scale;
            float noseDownMax = MathUtil.Max(0f, cfg.NoseDownAuthority) * scale;
            if (throttle < cfg.MinThrottleForNoseUp) noseUpMax = 0f;
            if (pitchDeg >= balanceAngleDeg) noseUpMax = 0f;           // never pushes past the balance point
            return MathUtil.Clamp(raw, -noseDownMax, noseUpMax);
        }
    }
}
