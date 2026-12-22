namespace NoHesi.Core.Police
{
    /// <summary>
    /// Credits gameplay events into a <see cref="RunStats"/>. The Traffic and Wheelie areas already price
    /// their events (combo, assist penalty) and put the money in the event struct; when that field is
    /// filled it is trusted, otherwise the Economy formula is used so nothing ever goes unpaid.
    /// </summary>
    public static class RunAccounting
    {
        public static long CreditNearMiss(Economy economy, RunStats stats, in NearMissInfo n, float nowS, bool duringWheelie)
        {
            if (stats == null) return 0;
            if (n.Reward > 0)
            {
                stats.Combo.Register(nowS);
                stats.NearMisses++;
                stats.NearMissMoney += n.Reward;
                return n.Reward;
            }
            return (economy ?? Economy.Default).RecordNearMiss(stats, in n, nowS, duringWheelie);
        }

        public static long CreditLaneSplit(Economy economy, RunStats stats, in LaneSplitInfo l, float nowS)
        {
            if (stats == null) return 0;
            if (l.Reward > 0)
            {
                stats.Combo.Register(nowS);
                stats.LaneSplits++;
                stats.LaneSplitMoney += l.Reward;
                return l.Reward;
            }
            return (economy ?? Economy.Default).RecordLaneSplit(stats, in l, nowS);
        }

        public static long CreditWheelie(Economy economy, RunStats stats, in WheelieResult w)
        {
            if (stats == null) return 0;
            if (w.Reward > 0 && !w.LoopedOut)
            {
                stats.WheelieCount++;
                stats.TotalWheelieM += MathUtil.Max(0f, w.DistanceM);
                if (w.DistanceM > stats.LongestWheelieM) stats.LongestWheelieM = w.DistanceM;
                if (w.DurationS > stats.LongestWheelieS) stats.LongestWheelieS = w.DurationS;
                if (w.MaxAngleDeg > stats.MaxWheelieAngleDeg) stats.MaxWheelieAngleDeg = w.MaxAngleDeg;
                stats.WheelieMoney += w.Reward;
                return w.Reward;
            }
            return (economy ?? Economy.Default).RecordWheelie(stats, in w);
        }

        /// <summary>
        /// Per-step bookkeeping of a run. A crash ends the ride: the slide and tumble that follow it (the crash camera)
        /// count neither as lean, speed nor time. Returns true while the ride goes on.
        /// </summary>
        public static bool AdvanceRide(RunStats stats, float dt, float speedMs, float leanDeg, bool crashed)
        {
            if (stats == null || crashed) return false;
            stats.Advance(dt, speedMs, leanDeg);
            return true;
        }

        /// <summary>True when the distance just crossed a milestone; reports which one and its reward.</summary>
        public static bool CrossedMilestone(Economy economy, float previousDistanceM, float distanceM, out float atKm, out long reward)
        {
            atKm = 0f; reward = 0;
            var e = economy ?? Economy.Default;
            if (distanceM <= previousDistanceM) return false;
            if (!e.NextMilestone(previousDistanceM, out float km, out long money)) return false;
            if (Units.MetersToKm(distanceM) < km) return false;
            atKm = km; reward = money;
            return true;
        }
    }

    /// <summary>Everything the HUD shows about the run, copied in one go (no references into the director).</summary>
    public struct RunStatsSnapshot
    {
        public bool HasStarted;
        public bool IsRunning;
        public bool IsPaused;
        public bool IsEnded;
        public RunEndReason EndReason;
        public float ElapsedS;
        public float DistanceM;
        public float SpeedMs;
        public float TopSpeedMs;
        public float AverageSpeedMs;
        public float MinimumSpeedMs;
        public bool MinimumEnforced;
        /// <summary>Seconds of grace left (0 once enforced).</summary>
        public float GraceRemainingS;
        public float SpeedDeficitMs;
        /// <summary>Slow timer as a fraction of its limit (0 while the threat meter decides instead).</summary>
        public float SlowTimer01;
        public float PoliceThreat;
        public int PursuitTier;
        public int PursuerCount;
        public float Difficulty01;
        public long RunMoney;
        public int NearMisses;
        public int LaneSplits;
        public int Wheelies;
        public int LoopOuts;
        public float LongestWheelieM;
        public float ComboMultiplier;
        public float ComboRemainingS;
        public float NextMilestoneKm;
        public long NextMilestoneReward;
        public bool HasCrashed;
    }
}
