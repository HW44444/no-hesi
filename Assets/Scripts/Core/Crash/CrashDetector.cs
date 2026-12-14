namespace NoHesi.Core
{
    /// <summary>
    /// Stateful release detector stepped once per physics step with telemetry-like sensor values. It keeps the
    /// timers and slip histories that the pure CrashSeverity.ReleaseDecision table needs (time over the lean
    /// limit with both wheels down, a sliding front tyre, a rear grip snap, a slide at extreme lean), judges wheelie
    /// landings through the LandingModel (design §7.6) and returns the decision for the step.
    ///
    /// Slip units: the telemetry's combined slip is normalised by the friction curve's extremum slip (TireModel), so
    /// 1.0 means the tyre is working AT its grip peak, which is normal in a hard corner, and sliding only starts well
    /// past it (the curve's asymptote sits near 2.4). Every slip threshold here is therefore above 1: the design's
    /// lateral-slip percentages (§8.2) divided by the 25 % peak slip.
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
            /// <summary>Combined slip of the front / rear tyre (telemetry FrontSlip / RearSlip; 1 = at the friction peak).</summary>
            public float FrontSlip;
            public float RearSlip;
            /// <summary>Pitch rate (deg/s, + nose up), steer angle (deg) and front suspension compression (0..1) for the landing judge.</summary>
            public float PitchRateDegS;
            public float SteerDeg;
            public float SuspensionFront01;
            /// <summary>The mounted rider's head or torso touched a solid object this step, and how fast relative to it (m/s).</summary>
            public bool RiderContact;
            public float RiderContactSpeedMs;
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
            /// <summary>Front slip at or above this is sliding, not peak operation (design: 40 % lateral slip = 1.6 × the peak slip).</summary>
            public float FrontSlipSlide;
            /// <summary>Seconds the front must stay at or above FrontSlipSlide before it is a washout (a few steps, not one sample).</summary>
            public float FrontSlipHoldS;
            /// <summary>Rear slip at or above this (while leaned past HighSideLeanDeg) arms the high-side detector (design: 30 % = 1.2 × peak).</summary>
            public float RearSlipHigh;
            /// <summary>Rear slip at or below this within RearSnapWindowS of being high is a grip snap (design: 10 % = 0.4 × peak).</summary>
            public float RearSlipLow;
            public float RearSnapWindowS;
            /// <summary>Slip of either tyre at or above this while leaned past Thresholds.ExtremeLeanDeg runs the extreme-lean timer (design: 35 % = 1.4 × peak).</summary>
            public float ExtremeLeanSlip;
            /// <summary>Wheelie landing judge (design §7.6).</summary>
            public LandingModel.Settings Landing;
            /// <summary>Pitch (deg, nose up) that is a loop-out even without a wheelie system.</summary>
            public float LoopOutPitchDeg;

            public static Settings Default => new Settings
            {
                Thresholds = ReleaseThresholds.Default,
                FrontSlipSlide = 1.6f,
                FrontSlipHoldS = 0.05f,
                RearSlipHigh = 1.2f,
                RearSlipLow = 0.4f,
                RearSnapWindowS = 0.1f,
                ExtremeLeanSlip = 1.4f,
                Landing = LandingModel.Settings.Default,
                LoopOutPitchDeg = 82f,
            };
        }

        public Settings Config;

        readonly LandingModel landing = new LandingModel();
        float overLeanGroundedS;
        float frontSlideS;
        float extremeLeanSlideS;
        float sinceRearHighS;
        bool rearArmed;
        ReleaseInputs lastInputs;
        ReleaseKind lastDecision;
        LandingModel.Output lastLanding;

        public CrashDetector() : this(Settings.Default) { }
        public CrashDetector(Settings settings) { Config = settings; Reset(); }

        /// <summary>The signals handed to the decision table on the last step (for HUD/debug and tests).</summary>
        public ReleaseInputs LastInputs => lastInputs;
        public ReleaseKind LastDecision => lastDecision;
        public float OverLeanGroundedS => overLeanGroundedS;
        /// <summary>Seconds the front tyre has been continuously sliding (at or above FrontSlipSlide).</summary>
        public float FrontSlideS => frontSlideS;
        /// <summary>Seconds a tyre has been sliding while leaned past the extreme-lean angle.</summary>
        public float ExtremeLeanSlideS => extremeLeanSlideS;
        /// <summary>The landing judge (last quality, touchdown rate, peak compression).</summary>
        public LandingModel Landing => landing;
        /// <summary>The landing verdict of the last step (Quality None on steps without one): the caller applies its jitter and speed loss.</summary>
        public LandingModel.Output LastLanding => lastLanding;
        public bool HighSideArmed => rearArmed && sinceRearHighS <= Config.RearSnapWindowS;

        public void Reset()
        {
            overLeanGroundedS = 0f;
            frontSlideS = 0f;
            extremeLeanSlideS = 0f;
            sinceRearHighS = float.MaxValue;
            rearArmed = false;
            lastInputs = default;
            lastDecision = ReleaseKind.None;
            lastLanding = default;
            landing.Reset();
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

            // Front washout: the tyre is sliding (well past its friction peak) and stays there for a few steps. A tyre
            // working at its peak in a quick turn-in reads about 1.0 and never gets here.
            if (i.FrontGrounded && i.FrontSlip >= Config.FrontSlipSlide) frontSlideS += dt;
            else frontSlideS = 0f;
            bool frontWashout = frontSlideS > 0f && frontSlideS >= Config.FrontSlipHoldS;

            // Extreme lean: either tyre sliding while the bike is leaned past the extreme-lean angle.
            bool sliding = (i.FrontGrounded && i.FrontSlip >= Config.ExtremeLeanSlip) || (i.RearGrounded && i.RearSlip >= Config.ExtremeLeanSlip);
            if (sliding && lean > t.ExtremeLeanDeg) extremeLeanSlideS += dt;
            else extremeLeanSlideS = 0f;

            // Wheelie landing (design §7.6).
            landing.Config = Config.Landing;
            lastLanding = landing.Step(new LandingModel.Input
            {
                FrontGrounded = i.FrontGrounded,
                PitchDeg = i.PitchDeg,
                PitchRateDegS = i.PitchRateDegS,
                LeanDeg = i.LeanDeg,
                SteerDeg = i.SteerDeg,
                SuspensionFront01 = i.SuspensionFront01,
            }, dt);

            // High-side: rear sliding while leaned, then grip returns almost at once.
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
                FrontWashout = frontWashout,
                RearSlipSnap = rearSnap,
                LoopOut = i.PitchDeg > Config.LoopOutPitchDeg,
                ExtremeLeanSlideS = extremeLeanSlideS,
                LandingWashout = lastLanding.Washout,
                RiderContact = i.RiderContact,
                RiderContactSpeedMs = i.RiderContactSpeedMs,
            };
            lastDecision = CrashSeverity.ReleaseDecision(in lastInputs, in t);
            return lastDecision;
        }
    }
}
