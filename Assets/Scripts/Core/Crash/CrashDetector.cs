namespace NoHesi.Core
{
    /// <summary>
    /// Stateful release detector stepped once per physics step with telemetry-like sensor values. It keeps the
    /// timers and slip histories that the pure CrashSeverity.ReleaseDecision table needs (time over the lean
    /// limit with both wheels down, a front slip spike, a rear grip snap) and returns the decision for the step.
    /// Allocation-free; Reset() after a respawn.
    /// </summary>
    public sealed class CrashDetector
    {
        public struct Input
        {
            public float SpeedMs;
            public float LeanDeg;
            public float PitchDeg;
            public bool FrontGrounded;
            public bool RearGrounded;
            /// <summary>Combined slip of the front / rear tyre (telemetry FrontSlip / RearSlip, 0..1+).</summary>
            public float FrontSlip;
            public float RearSlip;
            /// <summary>Velocity change from a collision this step (|impulse| / mass, m/s); 0 without contact.</summary>
            public float ImpulsePerKg;
            /// <summary>Relative speed into the other object along the contact normal (m/s).</summary>
            public float ClosingSpeedMs;
            /// <summary>The contact was with a Traffic, Police or Environment object.</summary>
            public bool HitSolidObject;
        }

        public struct Settings
        {
            public ReleaseThresholds Thresholds;
            /// <summary>Front slip at or below this counts as "gripping" (the low state before a spike).</summary>
            public float FrontSlipLow;
            /// <summary>Front slip at or above this is a spike when the tyre was gripping less than FrontSlipSpikeWindowS ago.</summary>
            public float FrontSlipSpike;
            public float FrontSlipSpikeWindowS;
            /// <summary>Rear slip at or above this (while leaned past HighSideLeanDeg) arms the high-side detector.</summary>
            public float RearSlipHigh;
            /// <summary>Rear slip at or below this within RearSnapWindowS of being high is a grip snap.</summary>
            public float RearSlipLow;
            public float RearSnapWindowS;
            /// <summary>Pitch (deg, nose up) that is a loop-out even without a wheelie system.</summary>
            public float LoopOutPitchDeg;

            public static Settings Default => new Settings
            {
                Thresholds = ReleaseThresholds.Default,
                FrontSlipLow = 0.35f,
                FrontSlipSpike = 0.9f,
                FrontSlipSpikeWindowS = 0.15f,
                RearSlipHigh = 0.7f,
                RearSlipLow = 0.15f,
                RearSnapWindowS = 0.1f,
                LoopOutPitchDeg = 82f,
            };
        }

        public Settings Config;

        float overLeanGroundedS;
        float sinceFrontLowS;
        bool frontSeenLow;
        float sinceRearHighS;
        bool rearArmed;
        ReleaseInputs lastInputs;
        ReleaseKind lastDecision;

        public CrashDetector() : this(Settings.Default) { }
        public CrashDetector(Settings settings) { Config = settings; Reset(); }

        /// <summary>The signals handed to the decision table on the last step (for HUD/debug and tests).</summary>
        public ReleaseInputs LastInputs => lastInputs;
        public ReleaseKind LastDecision => lastDecision;
        public float OverLeanGroundedS => overLeanGroundedS;
        public bool HighSideArmed => rearArmed && sinceRearHighS <= Config.RearSnapWindowS;

        public void Reset()
        {
            overLeanGroundedS = 0f;
            sinceFrontLowS = float.MaxValue;
            frontSeenLow = false;
            sinceRearHighS = float.MaxValue;
            rearArmed = false;
            lastInputs = default;
            lastDecision = ReleaseKind.None;
        }

        /// <summary>Advances the histories by dt and returns the release decision for this step.</summary>
        public ReleaseKind Step(in Input i, float maxLeanDeg, float dt)
        {
            var t = Config.Thresholds;
            float lean = MathUtil.Abs(i.LeanDeg);
            dt = MathUtil.Max(0f, dt);

            // Time beyond the lean limit with both wheels on the ground.
            if (i.FrontGrounded && i.RearGrounded && lean > maxLeanDeg + t.LowSideLeanMarginDeg) overLeanGroundedS += dt;
            else overLeanGroundedS = 0f;

            // Front washout: slip jumps from gripping to saturated within a short window.
            bool frontSpike = false;
            if (i.FrontGrounded)
            {
                if (sinceFrontLowS < float.MaxValue) sinceFrontLowS += dt;
                if (i.FrontSlip <= Config.FrontSlipLow) { sinceFrontLowS = 0f; frontSeenLow = true; }
                else if (frontSeenLow && i.FrontSlip >= Config.FrontSlipSpike && sinceFrontLowS <= Config.FrontSlipSpikeWindowS) frontSpike = true;
            }
            else { sinceFrontLowS = float.MaxValue; frontSeenLow = false; }

            // High-side: rear slip high while leaned, then grip returns almost at once.
            bool rearSnap = false;
            if (i.RearGrounded)
            {
                if (sinceRearHighS < float.MaxValue) sinceRearHighS += dt;
                if (i.RearSlip >= Config.RearSlipHigh && lean > t.HighSideLeanDeg) { sinceRearHighS = 0f; rearArmed = true; }
                else if (rearArmed && i.RearSlip <= Config.RearSlipLow)
                {
                    if (sinceRearHighS <= Config.RearSnapWindowS) rearSnap = true;
                    rearArmed = false;
                }
                else if (sinceRearHighS > Config.RearSnapWindowS) rearArmed = false;
            }
            else { sinceRearHighS = float.MaxValue; rearArmed = false; }

            lastInputs = new ReleaseInputs
            {
                ImpulsePerKg = i.ImpulsePerKg,
                ClosingSpeedMs = i.ClosingSpeedMs,
                HitSolidObject = i.HitSolidObject,
                SpeedMs = i.SpeedMs,
                LeanDeg = i.LeanDeg,
                MaxLeanDeg = maxLeanDeg,
                OverLeanGroundedS = overLeanGroundedS,
                FrontSlipSpike = frontSpike,
                RearSlipSnap = rearSnap,
                LoopOut = i.PitchDeg > Config.LoopOutPitchDeg,
            };
            lastDecision = CrashSeverity.ReleaseDecision(in lastInputs, in t);
            return lastDecision;
        }
    }
}
