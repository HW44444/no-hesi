namespace NoHesi.Core
{
    /// <summary>How the front wheel came back down (design §7.6). None = no landing judged this step.</summary>
    public enum LandingQuality { None, Clean, Hard, Slam }

    /// <summary>
    /// Judges wheelie landings (design §7.6). It watches the front wheel: once it has been off the ground for long
    /// enough with the nose up and regains contact, the nose-down pitch rate at touchdown grades the landing
    /// (Clean below HardRateDegS, Hard up to SlamRateDegS, Slam above) and the peak front-suspension compression in the
    /// following CompressionWindowS can upgrade it (Hard from HardCompression01, Slam once bottomed). A Hard or Slam
    /// landing shakes the bars and costs speed (applied by the controller); landing leaned past CrashLeanDeg faster
    /// than the Hard rate, or a Slam while leaned past it or with the bars turned past CrashSteerDeg, washes the front
    /// out. Stateful, allocation-free; stepped once per physics step by the CrashDetector.
    /// </summary>
    public sealed class LandingModel
    {
        public struct Settings
        {
            /// <summary>The front wheel must have been off the ground at least this long (s) for its return to count as a landing.</summary>
            public float MinAirborneS;
            /// <summary>...and the nose must have been at least this high (deg) while it was up (ignores skips over bumps).</summary>
            public float MinPitchDeg;
            /// <summary>Nose-down pitch rate at touchdown (deg/s) from which the landing is Hard (design: 60).</summary>
            public float HardRateDegS;
            /// <summary>Nose-down pitch rate at touchdown (deg/s) above which the landing is a Slam (design: 140).</summary>
            public float SlamRateDegS;
            /// <summary>Peak front compression (0..1) in the window after touchdown from which the landing is Hard (design: 70 %).</summary>
            public float HardCompression01;
            /// <summary>Peak front compression from which the suspension counts as bottomed: a Slam (design: 95 %+).</summary>
            public float SlamCompression01;
            /// <summary>Seconds after touchdown over which the compression is watched (design: 0.1).</summary>
            public float CompressionWindowS;
            /// <summary>Steer jitter duration of a Hard / Slam landing (s; design: 0.2 / 0.5).</summary>
            public float HardJitterS, SlamJitterS;
            /// <summary>Fraction of the speed lost in a Hard / Slam landing (design: small / 8 %).</summary>
            public float HardSpeedLoss, SlamSpeedLoss;
            /// <summary>Lean (deg) beyond which a fast or slammed landing washes the front out (design: 20).</summary>
            public float CrashLeanDeg;
            /// <summary>Steer angle (deg) beyond which a Slam washes the front out (design: 8).</summary>
            public float CrashSteerDeg;

            public static Settings Default => new Settings
            {
                MinAirborneS = 0.1f,
                MinPitchDeg = 5f,
                HardRateDegS = 60f,
                SlamRateDegS = 140f,
                HardCompression01 = 0.7f,
                SlamCompression01 = 0.95f,
                CompressionWindowS = 0.1f,
                HardJitterS = 0.2f,
                SlamJitterS = 0.5f,
                HardSpeedLoss = 0.02f,
                SlamSpeedLoss = 0.08f,
                CrashLeanDeg = 20f,
                CrashSteerDeg = 8f,
            };
        }

        public struct Input
        {
            public bool FrontGrounded;
            public float PitchDeg;            // + nose up
            public float PitchRateDegS;       // + nose up
            public float LeanDeg;
            public float SteerDeg;
            /// <summary>Front suspension compression (0 = full extension, 1 = bottomed).</summary>
            public float SuspensionFront01;
        }

        /// <summary>What the step decided. Quality is None on every step without a verdict; a landing can produce two
        /// verdicts (at touchdown from the rate, and an upgrade after the compression window), and JitterS /
        /// SpeedLossFraction are what to apply for this verdict (the upgrade carries only the extra speed loss).</summary>
        public struct Output
        {
            public LandingQuality Quality;
            public float JitterS;
            public float SpeedLossFraction;
            /// <summary>The landing washes the front out: release the rider (low-side).</summary>
            public bool Washout;
        }

        public Settings Config;

        bool wasGrounded;
        float airborneS, maxPitchDeg, lastAirRateDegS;
        bool watching;
        float watchS, peakCompression;
        LandingQuality stageOne;
        float touchdownLeanDeg, touchdownSteerDeg;

        public LandingModel() : this(Settings.Default) { }
        public LandingModel(Settings settings) { Config = settings; Reset(); }

        /// <summary>Final quality of the most recent landing (after the compression window when it has elapsed).</summary>
        public LandingQuality LastQuality { get; private set; }
        /// <summary>Nose-down pitch rate (deg/s, positive) at the most recent touchdown.</summary>
        public float LastTouchdownRateDegS { get; private set; }
        /// <summary>Peak front compression seen in the window after the most recent touchdown.</summary>
        public float LastPeakCompression01 => peakCompression;
        /// <summary>True while the compression window after a touchdown is still running.</summary>
        public bool Watching => watching;

        public void Reset()
        {
            wasGrounded = true;
            airborneS = maxPitchDeg = lastAirRateDegS = 0f;
            watching = false;
            watchS = peakCompression = 0f;
            stageOne = LandingQuality.None;
            touchdownLeanDeg = touchdownSteerDeg = 0f;
            LastQuality = LandingQuality.None;
            LastTouchdownRateDegS = 0f;
        }

        public LandingQuality QualityFromRate(float noseDownRateDegS)
        {
            if (noseDownRateDegS > Config.SlamRateDegS) return LandingQuality.Slam;
            return noseDownRateDegS >= Config.HardRateDegS ? LandingQuality.Hard : LandingQuality.Clean;
        }

        public LandingQuality QualityFromCompression(float compression01)
        {
            if (compression01 >= Config.SlamCompression01) return LandingQuality.Slam;
            return compression01 >= Config.HardCompression01 ? LandingQuality.Hard : LandingQuality.Clean;
        }

        public float JitterS(LandingQuality q) => q == LandingQuality.Slam ? MathUtil.Max(0f, Config.SlamJitterS) : q == LandingQuality.Hard ? MathUtil.Max(0f, Config.HardJitterS) : 0f;
        public float SpeedLoss(LandingQuality q) => q == LandingQuality.Slam ? MathUtil.Clamp01(Config.SlamSpeedLoss) : q == LandingQuality.Hard ? MathUtil.Clamp01(Config.HardSpeedLoss) : 0f;

        /// <summary>Design §7.6 crash rules for a landing of quality 'q' that touched down at 'noseDownRateDegS'.</summary>
        public bool IsWashout(LandingQuality q, float noseDownRateDegS, float leanDeg, float steerDeg)
        {
            bool leaned = MathUtil.Abs(leanDeg) > Config.CrashLeanDeg;
            if (leaned && noseDownRateDegS > Config.HardRateDegS) return true;
            return q == LandingQuality.Slam && (leaned || MathUtil.Abs(steerDeg) > Config.CrashSteerDeg);
        }

        public Output Step(in Input i, float dt)
        {
            var o = default(Output);
            dt = MathUtil.Max(0f, dt);

            if (!i.FrontGrounded)
            {
                if (wasGrounded) { airborneS = 0f; maxPitchDeg = i.PitchDeg; }
                airborneS += dt;
                if (i.PitchDeg > maxPitchDeg) maxPitchDeg = i.PitchDeg;
                lastAirRateDegS = i.PitchRateDegS;
                wasGrounded = false;
                watching = false;                     // lifted again before the window closed: that touch was a hop
                return o;
            }

            if (!wasGrounded)
            {
                wasGrounded = true;
                if (airborneS >= Config.MinAirborneS && maxPitchDeg >= Config.MinPitchDeg)
                {
                    // The contact has already slowed the rotation on the first grounded step; the rate just before it is the landing rate.
                    float rate = MathUtil.Max(0f, -MathUtil.Min(lastAirRateDegS, i.PitchRateDegS));
                    LastTouchdownRateDegS = rate;
                    stageOne = QualityFromRate(rate);
                    LastQuality = stageOne;
                    touchdownLeanDeg = i.LeanDeg;
                    touchdownSteerDeg = i.SteerDeg;
                    watching = true;
                    watchS = 0f;
                    peakCompression = i.SuspensionFront01;
                    o.Quality = stageOne;
                    o.JitterS = JitterS(stageOne);
                    o.SpeedLossFraction = SpeedLoss(stageOne);
                    o.Washout = IsWashout(stageOne, rate, i.LeanDeg, i.SteerDeg);
                    return o;
                }
            }

            if (watching)
            {
                watchS += dt;
                if (i.SuspensionFront01 > peakCompression) peakCompression = i.SuspensionFront01;
                if (watchS >= Config.CompressionWindowS)
                {
                    watching = false;
                    var byCompression = QualityFromCompression(peakCompression);
                    if (byCompression > stageOne)
                    {
                        LastQuality = byCompression;
                        o.Quality = byCompression;
                        o.JitterS = JitterS(byCompression);
                        o.SpeedLossFraction = MathUtil.Max(0f, SpeedLoss(byCompression) - SpeedLoss(stageOne));
                        o.Washout = IsWashout(byCompression, LastTouchdownRateDegS, touchdownLeanDeg, touchdownSteerDeg);
                    }
                }
            }
            return o;
        }
    }
}
