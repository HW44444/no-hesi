namespace NoHesi.Core
{
    /// <summary>
    /// Anti-lock modulation for one wheel. When the measured longitudinal slip passes the release threshold the brake
    /// is let go completely (towards zero, at a finite rate) until the wheel has spun back up; it is then re-applied
    /// quickly to just below the level that locked the wheel and slowly beyond it, probing for the grip limit, the way a
    /// real modulator builds pressure. So the wheel always recovers, whatever the surface: the lever torque is a ceiling,
    /// never a floor. <c>absStrength</c> (0..1, BikeSpec) is the quality of the system: a weaker one lets more slip build
    /// before it reacts and releases more slowly; 0 switches it off. Inert below a minimum speed, so the bike can come to
    /// a complete stop, and while the wheel is in the air.
    /// </summary>
    public sealed class AbsModel : ISimModel
    {
        public struct Settings
        {
            /// <summary>Slip magnitude at which a full-strength system releases the brake (design §3.3: keep slip below 12 %).</summary>
            public float ReleaseSlip;
            /// <summary>Release threshold of a system of vanishing strength; the threshold in use is interpolated by absStrength.</summary>
            public float WeakReleaseSlip;
            /// <summary>Slip magnitude below which the brake is re-applied.</summary>
            public float ReapplySlip;
            /// <summary>Release rate at full strength (fraction of full brake per second); half of it at vanishing strength.</summary>
            public float ReleaseRate;
            /// <summary>Re-apply rate up to the hold level (fraction of full brake per second).</summary>
            public float ReapplyRate;
            /// <summary>After a release the brake is re-applied quickly up to this fraction of the level that locked the wheel.</summary>
            public float HoldFraction;
            /// <summary>Re-apply rate beyond the hold level (fraction per second): the slow build that finds the limit again.</summary>
            public float SlowReapplyRate;
            /// <summary>While releasing, a slip that fell by at least this since the last step means the wheel is spinning back
            /// up: the remaining brake is held instead of released further.</summary>
            public float RecoverySlipDrop;
            /// <summary>Speed (m/s) below which ABS does not intervene.</summary>
            public float MinSpeedMs;

            public static Settings Default => new Settings
            {
                ReleaseSlip = 0.12f,
                WeakReleaseSlip = 0.2f,
                ReapplySlip = 0.06f,
                ReleaseRate = 60f,
                ReapplyRate = 20f,
                HoldFraction = 0.9f,
                SlowReapplyRate = 1f,
                RecoverySlipDrop = 0.005f,
                MinSpeedMs = 2f,
            };
        }

        Settings cfg;
        float fraction = 1f;
        float lockFraction = 1f;
        bool releasing;
        float prevSlip;
        float inSlip, inSpeed, inStrength;
        bool inGrounded;

        public AbsModel() : this(Settings.Default) { }
        public AbsModel(Settings settings) { cfg = settings; Reset(); }

        public Settings Config { get => cfg; set => cfg = value; }
        /// <summary>Current brake torque fraction 0..1 to apply.</summary>
        public float BrakeFraction => fraction;
        public bool IsReleasing => releasing;
        /// <summary>Brake fraction at which the wheel last started to lock (1 = no lock remembered).</summary>
        public float LockFraction => lockFraction;

        public void Reset() { fraction = 1f; lockFraction = 1f; releasing = false; prevSlip = 0f; inSlip = inSpeed = inStrength = 0f; inGrounded = true; }

        /// <summary>Slip at which a system of the given strength releases the brake.</summary>
        public float ReleaseSlipFor(float absStrength) => MathUtil.Lerp(cfg.WeakReleaseSlip, cfg.ReleaseSlip, MathUtil.Clamp01(absStrength));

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
                lockFraction = 1f;
                prevSlip = inSlip;
                fraction = MathUtil.MoveTowards(fraction, 1f, cfg.ReapplyRate * dt);
                return;
            }
            float release = ReleaseSlipFor(inStrength);
            float reapply = MathUtil.Min(cfg.ReapplySlip, release * 0.75f);
            if (inSlip >= release)
            {
                if (!releasing) lockFraction = fraction;      // the level that was too much for this surface
                releasing = true;
            }
            else if (inSlip <= reapply) releasing = false;

            if (releasing)
            {
                // Dump pressure only while the slip is still building (or the wheel is locked); once the wheel is spinning
                // back up, hold what is left so the next build starts from a useful level instead of from nothing.
                bool recovering = inSlip < prevSlip - cfg.RecoverySlipDrop;
                if (!recovering) fraction = MathUtil.MoveTowards(fraction, 0f, cfg.ReleaseRate * MathUtil.Lerp(0.5f, 1f, inStrength) * dt);
            }
            else
            {
                float hold = lockFraction * MathUtil.Clamp01(cfg.HoldFraction);
                if (fraction < hold) fraction = MathUtil.MoveTowards(fraction, hold, cfg.ReapplyRate * dt);
                else fraction = MathUtil.MoveTowards(fraction, 1f, cfg.SlowReapplyRate * dt);
                if (fraction >= 1f) lockFraction = 1f;         // the whole lever fits the grip again
            }
            fraction = MathUtil.Clamp01(fraction);
            prevSlip = inSlip;
        }
    }
}
