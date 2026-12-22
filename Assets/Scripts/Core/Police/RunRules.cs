using System;

namespace NoHesi.Core.Police
{
    /// <summary>
    /// Tunables of the run's fail rules (design §10.2 / §2.4 and the Police brief). All SI.
    /// The field defaults are the shipped values (10 s grace, 80 → 200 km/h, τ = 240 s, no distance term):
    /// the Runtime's RunRulesTuning starts from them. <see cref="Design"/> is the same curve without the
    /// grace shift, <see cref="Gentle"/> a slower one that also climbs with distance.
    /// </summary>
    [Serializable]
    public sealed class RunRulesSettings
    {
        /// <summary>No minimum speed is enforced for this long after the run starts (s).</summary>
        public float GracePeriodS = 10f;
        /// <summary>Minimum speed the moment the grace period ends (m/s).</summary>
        public float BaseMinSpeedMs = 80f / 3.6f;
        /// <summary>Hard ceiling of the minimum speed (m/s), multipliers included.</summary>
        public float CapMinSpeedMs = 200f / 3.6f;
        /// <summary>Time constant of the exponential approach toward the cap (s), counted after the grace period.</summary>
        public float TimeConstantS = 240f;
        /// <summary>Distance constant of the approach toward the cap (m); 0 or less disables the distance term.</summary>
        public float DistanceConstantM = 0f;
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
        };

        /// <summary>A gentler curve: 20 s grace, 12 m/s rising with run time (τ = 600 s) and distance (30 km) toward 45 m/s.</summary>
        public static RunRulesSettings Gentle => new RunRulesSettings
        {
            GracePeriodS = 20f,
            BaseMinSpeedMs = 12f,
            CapMinSpeedMs = 45f,
            TimeConstantS = 600f,
            DistanceConstantM = 30000f,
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

        /// <summary>
        /// False while the police threat meter decides about slow riding (design §10.3): the slow timer then stays
        /// empty, so a run never ends as Caught before the meter the player can see is full. The stationary rule stays on.
        /// </summary>
        public bool SlowTimerEnabled { get; set; } = true;

        /// <summary>Lowers the end point of the climb for a slow bike (m/s); +∞ = the settings' cap alone decides. Set per run.</summary>
        public float BikeCapMs { get; set; } = float.PositiveInfinity;

        /// <summary>What the minimum climbs toward and never exceeds (m/s): the settings' cap or the bike's own, whichever is lower.</summary>
        public float EffectiveCapMs => MathUtil.Max(0f, MathUtil.Min(s.CapMinSpeedMs, BikeCapMs));

        /// <summary>True while the police still hold something against the rider (threat above 0): <see cref="BelowMinimumS"/> keeps counting instead of starting over.</summary>
        public bool PressureHeld { get; set; }

        /// <summary>External multiplier on the minimum speed (difficulty, wet road); the cap still applies. Clamped to ≥ 0.</summary>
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
            float cap = EffectiveCapMs;
            float start = MathUtil.Min(s.BaseMinSpeedMs, cap);
            float raw = start + (cap - start) * Progress(elapsedS, distanceM);
            return MathUtil.Min(raw * minSpeedMultiplier, cap);
        }

        /// <summary>
        /// Share of the dry minimum asked for on a road with this grip multiplier: grip^exponent. The speed a corner can be
        /// ridden at goes with the square root of the grip (exponent 0.5), so the minimum stays rideable in the rain.
        /// </summary>
        public static float WetScale(float gripMultiplier, float exponent)
            => exponent <= 0f ? 1f : MathUtil.Pow(MathUtil.Clamp(gripMultiplier, 0.05f, 1f), exponent);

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

        /// <summary>Real seconds spent below the minimum since the police last had nothing on the rider (quoted by the run summary).</summary>
        public float BelowMinimumS { get; private set; }
        /// <summary>Slow timer: seconds accumulated below the minimum, weighted by the deficit (drains while above it; stays 0 while <see cref="SlowTimerEnabled"/> is off).</summary>
        public float SlowTimerS { get; private set; }
        /// <summary>Seconds spent stationary after the grace period.</summary>
        public float StationaryTimerS { get; private set; }
        /// <summary>Seconds since the crash was reported.</summary>
        public float CrashTimerS { get; private set; }
        public bool HasCrashed => crashed;
        /// <summary>The verdict, latched once reached. None while the run may continue.</summary>
        public RunEndReason Verdict => verdict;
        public bool IsOver => verdict != RunEndReason.None;
        /// <summary>Slow timer as a fraction of the current limit.</summary>
        public float SlowTimer01 => MathUtil.Clamp01(SlowTimerS / MathUtil.Max(0.01f, SlowLimitS(lastElapsed)));
        public float StationaryTimer01 => MathUtil.Clamp01(StationaryTimerS / MathUtil.Max(0.01f, s.StationaryLimitS));
        /// <summary>Deficit at the last step (m/s).</summary>
        public float LastDeficitMs { get; private set; }
        public float LastMinimumSpeedMs { get; private set; }

        public void Reset()
        {
            SlowTimerS = 0f; StationaryTimerS = 0f; CrashTimerS = 0f; BelowMinimumS = 0f;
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

            if (deficit > 0f) BelowMinimumS += dt;
            else if (!PressureHeld && SlowTimerS <= 0f) BelowMinimumS = 0f;

            if (!SlowTimerEnabled) SlowTimerS = 0f;
            else if (deficit > 0f) SlowTimerS += dt * AccrualRate(deficit);
            else SlowTimerS = MathUtil.Max(0f, SlowTimerS - dt * MathUtil.Max(0f, s.RecoveryRate));

            if (enforced && speedMs < s.StationarySpeedMs) StationaryTimerS += dt;
            else StationaryTimerS = 0f;

            if (SlowTimerS >= SlowLimitS(elapsedS) || StationaryTimerS >= s.StationaryLimitS) verdict = RunEndReason.Caught;
            return verdict;
        }
    }
}
