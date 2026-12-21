namespace NoHesi.Core
{
    /// <summary>
    /// Money for one wheelie (design §7.9):
    ///   money = distance · MoneyPerMeter · angleFactor · speedFactor + durationBonus
    ///   angleFactor = lerp(1, 2, (avgAngle − 15°) / (balance − 15°))      clamped
    ///   speedFactor = lerp(1, 1.5, (avgSpeed − 60 km/h) / 140 km/h)       clamped
    ///   durationBonus = 50 per full 5 s, max 400
    /// A loop-out forfeits everything, and so does a wheelie that ended in any other crash (it was never landed); a
    /// slam landing (quality at or below SlamLandingQuality, which the tracker maps to the design's 140°/s) halves it,
    /// and the wheelie assist pays 60 % (§7.8). The defaults equal the Progression Economy's so both agree.
    /// </summary>
    public sealed class WheelieScorer
    {
        public struct Settings
        {
            public float MoneyPerMeter;
            public float AngleFactorMax;
            public float AngleStartDeg;
            public float SpeedFactorMax;
            public float SpeedStartKmh;
            public float SpeedRangeKmh;
            public float DurationBlockS;
            public long DurationBonusPerBlock;
            public long DurationBonusMax;
            /// <summary>Landing quality at or below which the landing is a slam.</summary>
            public float SlamLandingQuality;
            public float SlamPayoutScale;
            /// <summary>Payout multiplier while the wheelie assist is on.</summary>
            public float AssistPayoutScale;
            /// <summary>Balance point assumed when the result carries none.</summary>
            public float DefaultBalancePointDeg;
            /// <summary>Average angle assumed as a fraction of the max angle when the result carries no average.</summary>
            public float AverageFromMaxFraction;

            public static Settings Default => new Settings
            {
                MoneyPerMeter = 2f,
                AngleFactorMax = 2f,
                AngleStartDeg = 15f,
                SpeedFactorMax = 1.5f,
                SpeedStartKmh = 60f,
                SpeedRangeKmh = 140f,
                DurationBlockS = 5f,
                DurationBonusPerBlock = 50,
                DurationBonusMax = 400,
                SlamLandingQuality = 0.25f,
                SlamPayoutScale = 0.5f,
                AssistPayoutScale = 0.6f,
                DefaultBalancePointDeg = 47f,
                AverageFromMaxFraction = 0.75f,
            };
        }

        /// <summary>Every factor that went into a reward, for HUD toasts and the run summary.</summary>
        public struct Breakdown
        {
            public bool LoopedOut;
            /// <summary>Ended by a crash that was not a loop-out: nothing is paid.</summary>
            public bool Crashed;
            public float AngleFactor;
            public float SpeedFactor;
            public long DurationBonus;
            public float LandingScale;
            public float AssistScale;
            public double DistanceMoney;      // distance · rate · angle · speed, before scaling
            public long Total;
        }

        Settings cfg;

        public WheelieScorer() : this(Settings.Default) { }
        public WheelieScorer(Settings settings) { cfg = settings; }

        public Settings Config { get => cfg; set => cfg = value; }

        public float AngleFactor(float averageAngleDeg, float balancePointDeg)
        {
            float span = MathUtil.Max(1f, balancePointDeg - cfg.AngleStartDeg);
            return MathUtil.Lerp(1f, cfg.AngleFactorMax, (averageAngleDeg - cfg.AngleStartDeg) / span);
        }

        public float SpeedFactor(float averageSpeedMs)
        {
            float kmh = Units.MsToKmh(averageSpeedMs);
            return MathUtil.Lerp(1f, cfg.SpeedFactorMax, (kmh - cfg.SpeedStartKmh) / MathUtil.Max(1f, cfg.SpeedRangeKmh));
        }

        public long DurationBonus(float durationS)
        {
            if (cfg.DurationBlockS <= 0f) return 0;
            long blocks = (long)MathUtil.Floor(MathUtil.Max(0f, durationS) / cfg.DurationBlockS);
            long bonus = blocks * cfg.DurationBonusPerBlock;
            return bonus < cfg.DurationBonusMax ? bonus : cfg.DurationBonusMax;
        }

        /// <summary>A landed wheelie whose touchdown was a slam. Loop-outs and crashes were never landed and are not slams.</summary>
        public bool IsSlam(in WheelieResult r) => !r.LoopedOut && !r.Crashed && r.LandingQuality <= cfg.SlamLandingQuality;

        public Breakdown Score(in WheelieResult r, bool assistOn = false)
        {
            var b = new Breakdown { LoopedOut = r.LoopedOut, Crashed = r.Crashed, LandingScale = 1f, AssistScale = 1f };
            if (r.LoopedOut || r.Crashed) return b;
            float avgAngle = r.AverageAngleDeg > 0f ? r.AverageAngleDeg : r.MaxAngleDeg * cfg.AverageFromMaxFraction;
            float balance = r.BalancePointDeg > 0f ? r.BalancePointDeg : cfg.DefaultBalancePointDeg;
            b.AngleFactor = AngleFactor(avgAngle, balance);
            b.SpeedFactor = r.AverageSpeedMs > 0f ? SpeedFactor(r.AverageSpeedMs) : 1f;
            b.DurationBonus = DurationBonus(r.DurationS);
            b.DistanceMoney = MathUtil.Max(0f, r.DistanceM) * (double)cfg.MoneyPerMeter * b.AngleFactor * b.SpeedFactor;
            if (IsSlam(r)) b.LandingScale = MathUtil.Clamp01(cfg.SlamPayoutScale);
            if (assistOn) b.AssistScale = MathUtil.Clamp01(cfg.AssistPayoutScale);
            double raw = (b.DistanceMoney + b.DurationBonus) * b.LandingScale * b.AssistScale;
            b.Total = RoundMoney(raw);
            return b;
        }

        public long Reward(in WheelieResult r, bool assistOn = false) => Score(r, assistOn).Total;

        static long RoundMoney(double raw) => raw <= 0 ? 0 : (long)System.Math.Round(raw, System.MidpointRounding.AwayFromZero);
    }
}
