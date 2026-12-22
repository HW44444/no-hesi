namespace NoHesi.Core
{
    /// <summary>
    /// Shared combo multiplier for near misses and lane splits (design.md §9.5/§9.6): consecutive
    /// tricks within <see cref="WindowS"/> raise the multiplier by <see cref="StepGain"/> per step, capped
    /// at <see cref="MaxMultiplier"/>. The three come from the economy in force (<see cref="Economy.Default"/>) unless set
    /// here, so the chain the traffic detectors pay by and the one the HUD shows always follow the same rules.
    /// Allocation-free; call <see cref="Register"/> with the run time.
    /// </summary>
    public sealed class ComboTracker
    {
        float? windowS, stepGain, maxMultiplier;

        public float WindowS { get => windowS ?? Economy.Default.Settings.ComboWindowS; set => windowS = value; }
        public float StepGain { get => stepGain ?? Economy.Default.Settings.ComboStepGain; set => stepGain = value; }
        public float MaxMultiplier { get => maxMultiplier ?? Economy.Default.Settings.ComboMaxMultiplier; set => maxMultiplier = value; }

        public int Streak { get; private set; }
        public int BestStreak { get; private set; }
        public float LastEventTimeS { get; private set; } = float.NegativeInfinity;

        /// <summary>Multiplier for a trick registered at <paramref name="nowS"/> (the first trick of a chain pays ×1).</summary>
        public float Register(float nowS)
        {
            if (nowS - LastEventTimeS <= WindowS) Streak++; else Streak = 1;
            if (Streak > BestStreak) BestStreak = Streak;
            LastEventTimeS = nowS;
            return Multiplier;
        }

        /// <summary>Current multiplier: 1 + StepGain·(streak − 1), capped.</summary>
        public float Multiplier => Streak <= 1 ? 1f : MathUtil.Min(MaxMultiplier, 1f + StepGain * (Streak - 1));

        /// <summary>Seconds left before the chain breaks (0 when idle).</summary>
        public float Remaining(float nowS) => Streak == 0 ? 0f : MathUtil.Max(0f, WindowS - (nowS - LastEventTimeS));

        public void Reset() { Streak = 0; BestStreak = 0; LastEventTimeS = float.NegativeInfinity; }
    }

    /// <summary>
    /// Accumulator the run director fills while a run is in progress. The Economy turns it into a
    /// <see cref="RunSummary"/> at the end and can quote the live wallet delta during the run.
    /// Plain fields so the HUD can read it without copies.
    /// </summary>
    public sealed class RunStats
    {
        public float DistanceM;
        public float DurationS;
        public float TopSpeedMs;
        public float MaxLeanDeg;
        public int NearMisses;
        public int LaneSplits;
        public int WheelieCount;
        public int LoopOuts;
        public float LongestWheelieM;
        public float LongestWheelieS;
        public float TotalWheelieM;
        public float MaxWheelieAngleDeg;
        public long WheelieMoney;
        public long NearMissMoney;
        public long LaneSplitMoney;
        public float PoliceThreatAtEnd;
        /// <summary>Minimum speed in force at the end, and how long the rider had been below it.</summary>
        public float MinimumSpeedMs, BelowMinimumS;
        public RunEndReason EndReason;
        public CrashCause CrashCause;
        public float CrashSpeedMs;
        public string CrashObjectTag = "";
        public string BikeId = "";
        public int RunSeed;
        public readonly ComboTracker Combo = new ComboTracker();

        public float AverageSpeedMs => DurationS > 1e-3f ? DistanceM / DurationS : 0f;

        public void Reset()
        {
            DistanceM = DurationS = TopSpeedMs = MaxLeanDeg = 0f;
            NearMisses = LaneSplits = WheelieCount = LoopOuts = 0;
            LongestWheelieM = LongestWheelieS = TotalWheelieM = MaxWheelieAngleDeg = 0f;
            WheelieMoney = NearMissMoney = LaneSplitMoney = 0;
            PoliceThreatAtEnd = MinimumSpeedMs = BelowMinimumS = 0f;
            EndReason = RunEndReason.None;
            CrashCause = CrashCause.Collision;
            CrashSpeedMs = 0f;
            CrashObjectTag = "";
            BikeId = "";
            RunSeed = 0;
            Combo.Reset();
        }

        /// <summary>Per-step bookkeeping: distance, time, top speed and lean.</summary>
        public void Advance(float dt, float speedMs, float leanDeg)
        {
            if (dt <= 0f) return;
            DurationS += dt;
            DistanceM += MathUtil.Max(0f, speedMs) * dt;
            if (speedMs > TopSpeedMs) TopSpeedMs = speedMs;
            float lean = MathUtil.Abs(leanDeg);
            if (lean > MaxLeanDeg) MaxLeanDeg = lean;
        }
    }
}
