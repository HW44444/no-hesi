namespace NoHesi.Core
{
    /// <summary>
    /// Simple anti-lock modulation for one wheel. When the measured longitudinal slip exceeds the
    /// release threshold the brake fraction is pulled down towards (1 - absStrength); once slip
    /// recovers it is re-applied at a finite rate. Disabled below a minimum speed so the bike can
    /// come to a complete stop, and inert when the spec's absStrength is zero.
    /// </summary>
    public sealed class AbsModel : ISimModel
    {
        public struct Settings
        {
            /// <summary>Slip magnitude at which the brake is released.</summary>
            public float ReleaseSlip;
            /// <summary>Slip magnitude below which the brake is re-applied.</summary>
            public float ReapplySlip;
            /// <summary>Release rate (fraction of full brake per second).</summary>
            public float ReleaseRate;
            /// <summary>Re-apply rate (fraction of full brake per second).</summary>
            public float ReapplyRate;
            /// <summary>Speed (m/s) below which ABS does not intervene.</summary>
            public float MinSpeedMs;

            public static Settings Default => new Settings
            {
                ReleaseSlip = 0.14f,
                ReapplySlip = 0.08f,
                ReleaseRate = 30f,
                ReapplyRate = 8f,
                MinSpeedMs = 2f,
            };
        }

        Settings cfg;
        float fraction = 1f;
        bool releasing;
        float inSlip, inSpeed, inStrength;
        bool inGrounded;

        public AbsModel() : this(Settings.Default) { }
        public AbsModel(Settings settings) { cfg = settings; Reset(); }

        public Settings Config { get => cfg; set => cfg = value; }
        /// <summary>Current brake torque fraction 0..1 to apply.</summary>
        public float BrakeFraction => fraction;
        public bool IsReleasing => releasing;

        public void Reset() { fraction = 1f; releasing = false; inSlip = inSpeed = inStrength = 0f; inGrounded = true; }

        public void SetInputs(float slipMagnitude, float speedMs, bool grounded, float absStrength)
        {
            inSlip = MathUtil.Abs(slipMagnitude);
            inSpeed = MathUtil.Abs(speedMs);
            inGrounded = grounded;
            inStrength = MathUtil.Clamp01(absStrength);
        }

        public float Step(float slipMagnitude, float speedMs, bool grounded, float absStrength, float dt)
        {
            SetInputs(slipMagnitude, speedMs, grounded, absStrength);
            Step(dt);
            return fraction;
        }

        public void Step(float dt)
        {
            if (inStrength <= 0f || inSpeed < cfg.MinSpeedMs || !inGrounded)
            {
                releasing = false;
                fraction = MathUtil.MoveTowards(fraction, 1f, cfg.ReapplyRate * dt);
                return;
            }
            if (inSlip >= cfg.ReleaseSlip) releasing = true;
            else if (inSlip <= cfg.ReapplySlip) releasing = false;

            float floor = 1f - inStrength;
            if (releasing) fraction = MathUtil.MoveTowards(fraction, floor, cfg.ReleaseRate * dt);
            else fraction = MathUtil.MoveTowards(fraction, 1f, cfg.ReapplyRate * dt);
            fraction = MathUtil.Clamp01(fraction);
        }
    }
}
