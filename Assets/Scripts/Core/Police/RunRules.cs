using System;

namespace NoHesi.Core.Police
{
    /// <summary>
    /// Tunables of the run's fail rules (design §10.2 / §2.4 and the Police brief). All SI.
    /// The field defaults are a gentle reference curve (20 s grace, 12 m/s rising with run time and
    /// distance toward 45 m/s) used by the EditMode tests; the Runtime's RunRulesTuning ships the
    /// design curve (10 s grace, 80 → 200 km/h, τ = 240 s, no distance term), which
    /// <see cref="Design"/> reproduces without the grace shift. The slow timer, stationary rule and
    /// crash resolution delay are the same in both.
    /// </summary>
    [Serializable]
    public sealed class RunRulesSettings
    {
        /// <summary>No minimum speed is enforced for this long after the run starts (s).</summary>
        public float GracePeriodS = 20f;
        /// <summary>Minimum speed the moment the grace period ends (m/s).</summary>
        public float BaseMinSpeedMs = 12f;
        /// <summary>Hard ceiling of the minimum speed (m/s), multipliers included.</summary>
        public float CapMinSpeedMs = 45f;
        /// <summary>Time constant of the exponential approach toward the cap (s), counted after the grace period.</summary>
        public float TimeConstantS = 600f;
        /// <summary>Distance constant of the approach toward the cap (m); 0 or less disables the distance term.</summary>
        public float DistanceConstantM = 30000f;
        /// <summary>Speed deficit at which the slow timer accrues at its fastest (m/s).</summary>
        public float DeficitScaleMs = 10f;
        /// <summary>Extra accrual rate at full deficit: rate = 1 + boost · clamp01(deficit / scale).</summary>
        public float DeficitBoostMax = 0.5f;
        /// <summary>Drain rate of the slow timer while riding at or above the minimum (1 = drains as fast as it filled).</summary>
        public float RecoveryRate = 0.5f;
        /// <summary>Slow-timer limit right after the grace period (s).</summary>
        public float SlowLimitEarlyS = 12f;
        /// <summary>Slow-timer limit once the run is long (s).</summary>
        public float SlowLimitLateS = 6f;
        /// <summary>Seconds after the grace period over which the limit tightens linearly from early to late.</summary>
        public float SlowLimitTightenOverS = 480f;
        /// <summary>Speeds below this count as stationary (m/s).</summary>
        public float StationarySpeedMs = 1f;
        /// <summary>Being stationary for this long after the grace period ends the run (s).</summary>
        public float StationaryLimitS = 8f;
        /// <summary>Delay between the crash and the run end, for the crash camera (s).</summary>
        public float CrashResolutionDelayS = 2.5f;

        /// <summary>The raw curve of design §10.2: 80 km/h at t = 0, 200 km/h cap, τ = 240 s, no grace shift, no distance term.
        /// (The design's 10 s "no threat" grace lives in the threat meter; here it would shift the curve.)</summary>
        public static RunRulesSettings Design => new RunRulesSettings
        {
            GracePeriodS = 0f,
            BaseMinSpeedMs = Units.KmhToMs(80f),
            CapMinSpeedMs = Units.KmhToMs(200f),
            TimeConstantS = 240f,
            DistanceConstantM = 0f,
        };

        public RunRulesSettings Clone() => (RunRulesSettings)MemberwiseClone();
    }

    /// <summary>
    /// Minimum-speed curve, slow timer, stationary rule and crash resolution: everything that decides
    /// when a run is over, as a pure stepper. The RunDirector feeds it the player's speed every physics
    /// step and ends the run with the verdict it returns. Allocation-free.
    /// </summary>
    public sealed class RunRules
    {
        readonly RunRulesSettings s;
        float minSpeedMultiplier = 1f;
        float lastElapsed;
        bool crashed;
        RunEndReason verdict;

        public RunRules() : this(new RunRulesSettings()) { }
        public RunRules(RunRulesSettings settings) { s = settings ?? new RunRulesSettings(); Reset(); }

        public RunRulesSettings Settings => s;

        /// <summary>External multiplier on the minimum speed (difficulty ramp); the cap still applies. Clamped to ≥ 0.</summary>
        public float MinSpeedMultiplier
        {
            get => minSpeedMultiplier;
            set => minSpeedMultiplier = value < 0f ? 0f : value;
        }

        // ------------------------------------------------------------------ pure curve

        /// <summary>Seconds of enforced running (elapsed minus grace, never negative).</summary>
        public float EnforcedTimeS(float elapsedS) => MathUtil.Max(0f, elapsedS - s.GracePeriodS);

        /// <summary>0..1 progress from the base toward the cap: 1 − e^−(t'/τ + d/D).</summary>
        public float Progress(float elapsedS, float distanceM)
        {
            float x = 0f;
            if (s.TimeConstantS > 0f) x += EnforcedTimeS(elapsedS) / s.TimeConstantS;
            if (s.DistanceConstantM > 0f) x += MathUtil.Max(0f, distanceM) / s.DistanceConstantM;
            return 1f - MathUtil.Exp(-x);
        }

        /// <summary>Minimum speed at this point of the run (m/s), multiplier applied, never above the cap.</summary>
        public float MinimumSpeedMs(float elapsedS, float distanceM)
        {
            float raw = s.BaseMinSpeedMs + (s.CapMinSpeedMs - s.BaseMinSpeedMs) * Progress(elapsedS, distanceM);
            float v = raw * minSpeedMultiplier;
            return MathUtil.Min(v, MathUtil.Max(s.CapMinSpeedMs, 0f));
        }

        /// <summary>True once the grace period is over.</summary>
        public bool IsEnforced(float elapsedS) => elapsedS >= s.GracePeriodS;

        /// <summary>Slow-timer limit at this run time (s): generous early, tighter later.</summary>
        public float SlowLimitS(float elapsedS)
        {
            float t = s.SlowLimitTightenOverS > 0f ? EnforcedTimeS(elapsedS) / s.SlowLimitTightenOverS : 1f;
            return MathUtil.Lerp(s.SlowLimitEarlyS, s.SlowLimitLateS, t);
        }

        /// <summary>How far below the minimum the rider is (m/s, 0 when at or above it or during grace).</summary>
        public float Deficit(float speedMs, float elapsedS, float distanceM)
        {
            if (!IsEnforced(elapsedS)) return 0f;
            return MathUtil.Max(0f, MinimumSpeedMs(elapsedS, distanceM) - speedMs);
        }

        /// <summary>Accrual rate of the slow timer for a deficit: 1 + boost · clamp01(deficit / scale).</summary>
        public float AccrualRate(float deficitMs)
        {
            float scale = MathUtil.Max(0.01f, s.DeficitScaleMs);
            return 1f + MathUtil.Max(0f, s.DeficitBoostMax) * MathUtil.Clamp01(deficitMs / scale);
        }

        // ------------------------------------------------------------------ state

        /// <summary>Seconds accumulated below the minimum (drains while above it).</summary>
        public float SlowTimerS { get; private set; }
        /// <summary>Seconds spent stationary after the grace period.</summary>
        public float StationaryTimerS { get; private set; }
        /// <summary>Seconds since the crash was reported.</summary>
        public float CrashTimerS { get; private set; }
        public bool HasCrashed => crashed;
        /// <summary>The verdict, latched once reached. None while the run may continue.</summary>
        public RunEndReason Verdict => verdict;
        public bool IsOver => verdict != RunEndReason.None;
        /// <summary>Slow timer as a fraction of the current limit (HUD meter).</summary>
        public float SlowTimer01 => MathUtil.Clamp01(SlowTimerS / MathUtil.Max(0.01f, SlowLimitS(lastElapsed)));
        public float StationaryTimer01 => MathUtil.Clamp01(StationaryTimerS / MathUtil.Max(0.01f, s.StationaryLimitS));
        /// <summary>Deficit at the last step (m/s).</summary>
        public float LastDeficitMs { get; private set; }
        public float LastMinimumSpeedMs { get; private set; }

        public void Reset()
        {
            SlowTimerS = 0f; StationaryTimerS = 0f; CrashTimerS = 0f;
            LastDeficitMs = 0f; LastMinimumSpeedMs = 0f; lastElapsed = 0f;
            crashed = false;
            verdict = RunEndReason.None;
        }

        /// <summary>Reports a crash: the run ends as Crashed after the resolution delay. Idempotent.</summary>
        public void NotifyCrashed()
        {
            if (crashed || verdict != RunEndReason.None) return;
            crashed = true;
            CrashTimerS = 0f;
        }

        /// <summary>
        /// Advances the rules by one step. Returns the verdict (None while the run goes on). Once a verdict is
        /// reached it is latched and the timers freeze.
        /// </summary>
        public RunEndReason Step(float dt, float speedMs, float elapsedS, float distanceM)
        {
            if (verdict != RunEndReason.None) return verdict;
            if (dt <= 0f) return verdict;
            lastElapsed = elapsedS;

            if (crashed)
            {
                CrashTimerS += dt;
                if (CrashTimerS >= s.CrashResolutionDelayS) verdict = RunEndReason.Crashed;
                return verdict;
            }

            float vmin = MinimumSpeedMs(elapsedS, distanceM);
            LastMinimumSpeedMs = vmin;
            bool enforced = IsEnforced(elapsedS);
            float deficit = enforced ? MathUtil.Max(0f, vmin - speedMs) : 0f;
            LastDeficitMs = deficit;

            if (deficit > 0f) SlowTimerS += dt * AccrualRate(deficit);
            else SlowTimerS = MathUtil.Max(0f, SlowTimerS - dt * MathUtil.Max(0f, s.RecoveryRate));

            if (enforced && speedMs < s.StationarySpeedMs) StationaryTimerS += dt;
            else StationaryTimerS = 0f;

            if (SlowTimerS >= SlowLimitS(elapsedS) || StationaryTimerS >= s.StationaryLimitS) verdict = RunEndReason.Caught;
            return verdict;
        }
    }
}
