namespace NoHesi.Core
{
    /// <summary>Per-run wheelie statistics kept by the WheelieSystem for the RunDirector and the summary screen.</summary>
    public sealed class WheelieStats
    {
        /// <summary>Wheelies that reached the counted state (including ones that looped out).</summary>
        public int Count;
        public int LoopOuts;
        /// <summary>Landings with quality at or above CleanLandingQuality.</summary>
        public int CleanLandings;
        public int SlamLandings;
        public float LongestDistanceM;
        public float LongestDurationS;
        public float TotalDistanceM;
        public float TotalDurationS;
        public float MaxAngleDeg;
        public long TotalReward;
        public long BestReward;
        /// <summary>Landing quality from which a landing counts as clean.</summary>
        public float CleanLandingQuality = 0.75f;
        /// <summary>Landing quality at or below which a landing counts as a slam.</summary>
        public float SlamLandingQuality = 0.25f;

        public void Reset()
        {
            Count = LoopOuts = CleanLandings = SlamLandings = 0;
            LongestDistanceM = LongestDurationS = TotalDistanceM = TotalDurationS = MaxAngleDeg = 0f;
            TotalReward = BestReward = 0;
        }

        /// <summary>Credits a finished wheelie (its Reward field must already be filled in).</summary>
        public void Record(in WheelieResult r)
        {
            Count++;
            if (r.LoopedOut) LoopOuts++;
            else if (r.LandingQuality >= CleanLandingQuality) CleanLandings++;
            else if (r.LandingQuality <= SlamLandingQuality) SlamLandings++;
            float dist = MathUtil.Max(0f, r.DistanceM);
            float dur = MathUtil.Max(0f, r.DurationS);
            TotalDistanceM += dist;
            TotalDurationS += dur;
            if (dist > LongestDistanceM) LongestDistanceM = dist;
            if (dur > LongestDurationS) LongestDurationS = dur;
            if (r.MaxAngleDeg > MaxAngleDeg) MaxAngleDeg = r.MaxAngleDeg;
            TotalReward += r.Reward;
            if (r.Reward > BestReward) BestReward = r.Reward;
        }

        /// <summary>A loop-out that happened before the wheelie was counted (nothing else to record).</summary>
        public void RecordUncountedLoopOut() { LoopOuts++; }

        /// <summary>Copies the wheelie fields into a run summary.</summary>
        public void CopyTo(RunSummary summary)
        {
            if (summary == null) return;
            summary.wheelieCount = Count;
            summary.loopOuts = LoopOuts;
            summary.longestWheelieM = LongestDistanceM;
            summary.longestWheelieS = LongestDurationS;
            summary.totalWheelieM = TotalDistanceM;
            summary.maxWheelieAngleDeg = MaxAngleDeg;
            summary.moneyWheelies = TotalReward;
        }
    }
}
