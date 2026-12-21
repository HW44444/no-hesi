namespace NoHesi.Core
{
    /// <summary>
    /// Stateful loop-out decision (design §7.5): a loop-out is called when the pitch has been past balance + OffsetDeg
    /// while still rotating nose-up for ConfirmS, when the pitch passes the hard angle, or when the model's own moment
    /// balance says the rear brake can no longer stop the rotation (BalancePointModel.IsLoopOut). A rider who crosses
    /// the offset while already bringing the nose down is never crashed by a fixed angle; the maths decides.
    /// Stepped once per physics step by the WheelieSystem; Reset() after a respawn.
    /// </summary>
    public sealed class LoopOutDetector
    {
        public struct Settings
        {
            /// <summary>Pitch past the balance angle (deg) from which the confirmation timer runs (design: 12).</summary>
            public float OffsetDeg;
            /// <summary>Seconds past the offset with a nose-up pitch rate before the loop-out is called (design: 0.2).
            /// Zero (or less) calls it on the first step past the offset; it never fires below the offset.</summary>
            public float ConfirmS;

            public static Settings Default => new Settings { OffsetDeg = 12f, ConfirmS = 0.2f };
        }

        readonly BalancePointModel model;
        Settings cfg;
        float overS;
        bool loopedOut;

        public LoopOutDetector(BalancePointModel model) : this(model, Settings.Default) { }
        public LoopOutDetector(BalancePointModel model, Settings settings) { this.model = model; cfg = settings; }

        public Settings Config { get => cfg; set => cfg = value; }
        public BalancePointModel Model => model;
        /// <summary>Seconds spent past balance + OffsetDeg while rotating nose-up.</summary>
        public float OverS => overS;
        /// <summary>Latched once Step returned true; Reset clears it.</summary>
        public bool LoopedOut => loopedOut;

        /// <summary>Pitch (deg) of the HUD's red band: balance + OffsetDeg, capped by the hard angle.</summary>
        public float LoopOutAngleDeg(float riderWeight) => MathUtil.Min(model.BalanceAngleDeg(riderWeight) + cfg.OffsetDeg, model.Config.LoopOutHardAngleDeg);

        public void Reset() { overS = 0f; loopedOut = false; }

        /// <summary>Advances the timer and returns true on the step the loop-out is called (and every step after until Reset).</summary>
        public bool Step(float pitchDeg, float pitchRateDegS, float riderWeight, float dt)
        {
            if (loopedOut) return true;
            dt = MathUtil.Max(0f, dt);
            if (model.IsLoopOut(pitchDeg, pitchRateDegS, riderWeight)) { loopedOut = true; return true; }
            float balance = model.BalanceAngleDeg(riderWeight);
            bool past = pitchDeg > balance + cfg.OffsetDeg && pitchRateDegS > 0f;
            if (!past) { overS = 0f; return false; }
            overS += dt;
            // Only a bike that is past the offset right now can be called: a zero confirm time means 'on the first step
            // past it', never 'always'.
            if (overS >= MathUtil.Max(0f, cfg.ConfirmS)) { loopedOut = true; return true; }
            return false;
        }
    }
}
