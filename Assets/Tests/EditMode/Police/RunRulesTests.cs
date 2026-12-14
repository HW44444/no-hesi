using NoHesi.Core;
using NoHesi.Core.Police;
using NUnit.Framework;

namespace NoHesi.Tests.Police
{
    public class RunRulesTests
    {
        const float Dt = 0.01f;

        static RunRules Default() => new RunRules(new RunRulesSettings());

        // ------------------------------------------------------------------ minimum speed curve

        [Test]
        public void MinimumSpeed_StartsAtBase_WhenGraceEnds()
        {
            var r = Default();
            float grace = r.Settings.GracePeriodS;
            Assert.AreEqual(r.Settings.BaseMinSpeedMs, r.MinimumSpeedMs(0f, 0f), 1e-4f, "flat at the base during grace");
            Assert.AreEqual(r.Settings.BaseMinSpeedMs, r.MinimumSpeedMs(grace, 0f), 1e-4f);
            Assert.IsFalse(r.IsEnforced(grace - 0.01f));
            Assert.IsTrue(r.IsEnforced(grace));
            Assert.AreEqual(0f, r.Deficit(0f, grace * 0.5f, 0f), "no deficit during grace");
        }

        [Test]
        public void MinimumSpeed_RisesGradually_AndNeverExceedsCap()
        {
            var r = Default();
            float cap = r.Settings.CapMinSpeedMs;
            float prev = -1f;
            for (float t = 0f; t <= 7200f; t += 1f)
            {
                float d = t * 50f;   // 180 km/h average
                float v = r.MinimumSpeedMs(t, d);
                Assert.GreaterOrEqual(v, prev - 1e-5f, $"non-decreasing at t={t}");
                Assert.LessOrEqual(v, cap + 1e-5f, $"capped at t={t}");
                prev = v;
            }
            // "Very gradually": in the first minute after grace at 90 km/h the minimum rises less than 5 m/s (18 km/h).
            float grace = r.Settings.GracePeriodS;
            Assert.Less(r.MinimumSpeedMs(grace + 60f, 60f * 25f) - r.MinimumSpeedMs(grace, 0f), 5f);
            // After five minutes at 100 km/h it is still well under 120 km/h.
            Assert.Less(Units.MsToKmh(r.MinimumSpeedMs(grace + 300f, 300f * 27.8f)), 120f);
            // Yet it does approach the cap over a long run.
            Assert.Greater(r.MinimumSpeedMs(3600f, 100000f), cap * 0.95f);
        }

        [Test]
        public void MinimumSpeed_MonotonicInDistanceAlone()
        {
            var r = Default();
            float prev = -1f;
            for (float d = 0f; d <= 100000f; d += 100f)
            {
                float v = r.MinimumSpeedMs(30f, d);
                Assert.GreaterOrEqual(v, prev - 1e-5f);
                prev = v;
            }
            Assert.Greater(r.MinimumSpeedMs(30f, 20000f), r.MinimumSpeedMs(30f, 0f), "distance raises the minimum");
        }

        [Test]
        public void MinimumSpeed_Multiplier_ScalesButRespectsCap()
        {
            var r = Default();
            float v0 = r.MinimumSpeedMs(100f, 1000f);
            r.MinSpeedMultiplier = 1.1f;
            Assert.AreEqual(v0 * 1.1f, r.MinimumSpeedMs(100f, 1000f), 1e-4f);
            r.MinSpeedMultiplier = 100f;
            Assert.AreEqual(r.Settings.CapMinSpeedMs, r.MinimumSpeedMs(100f, 1000f), 1e-4f);
            r.MinSpeedMultiplier = -5f;
            Assert.AreEqual(0f, r.MinSpeedMultiplier, "negative multipliers clamp to 0");
        }

        [Test]
        public void DesignCurve_Scenario13_MatchesDesignNumbers()
        {
            var r = new RunRules(RunRulesSettings.Design);
            Assert.AreEqual(80f, Units.MsToKmh(r.MinimumSpeedMs(0f, 0f)), 1e-3f, "v_base at t = 0");
            Assert.AreEqual(128f, Units.MsToKmh(r.MinimumSpeedMs(120f, 0f)), 1f, "~128 km/h after 2 minutes");
            Assert.AreEqual(80f + 120f * (1f - MathUtil.Exp(-1f)), Units.MsToKmh(r.MinimumSpeedMs(240f, 0f)), 1e-2f, "exact formula at τ");
            Assert.AreEqual(158f, Units.MsToKmh(r.MinimumSpeedMs(240f, 0f)), 3f, "~158 after 4");
            Assert.AreEqual(180f, Units.MsToKmh(r.MinimumSpeedMs(420f, 0f)), 3f, "~180 after 7");
            Assert.Less(Units.MsToKmh(r.MinimumSpeedMs(100000f, 0f)), 200.0001f, "approaches 200 from below");
            float prev = -1f;
            for (float t = 0f; t < 3000f; t += 0.5f) { float v = r.MinimumSpeedMs(t, 0f); Assert.GreaterOrEqual(v, prev); prev = v; }
        }

        // ------------------------------------------------------------------ slow timer

        [Test]
        public void SlowLimit_TightensOverTime_AndStaysBetweenLateAndEarly()
        {
            var r = Default();
            float prev = float.MaxValue;
            for (float t = 0f; t <= 3600f; t += 5f)
            {
                float lim = r.SlowLimitS(t);
                Assert.LessOrEqual(lim, prev + 1e-5f, "non-increasing");
                Assert.LessOrEqual(lim, r.Settings.SlowLimitEarlyS + 1e-5f);
                Assert.GreaterOrEqual(lim, r.Settings.SlowLimitLateS - 1e-5f);
                prev = lim;
            }
            Assert.AreEqual(r.Settings.SlowLimitEarlyS, r.SlowLimitS(r.Settings.GracePeriodS), 1e-4f);
            Assert.AreEqual(r.Settings.SlowLimitLateS, r.SlowLimitS(r.Settings.GracePeriodS + r.Settings.SlowLimitTightenOverS), 1e-4f);
        }

        [Test]
        public void BriefSlowdown_FiveSecondsAtSixtySeconds_DoesNotEndTheRun()
        {
            var r = Default();
            float t = 0f, d = 0f;
            RunEndReason verdict = RunEndReason.None;
            // 60 s riding well above the minimum, then 5 s stopped dead (the worst deficit), then fast again.
            while (t < 60f) { verdict = r.Step(Dt, 30f, t, d); t += Dt; d += 30f * Dt; }
            Assert.AreEqual(RunEndReason.None, verdict);
            float peakTimer = 0f;
            while (t < 65f) { verdict = r.Step(Dt, 0f, t, d); t += Dt; if (r.SlowTimerS > peakTimer) peakTimer = r.SlowTimerS; }
            Assert.AreEqual(RunEndReason.None, verdict, "a 5 s stop at 60 s must not end the run");
            Assert.Greater(peakTimer, 5f, "the timer accrued at least real time");
            Assert.Less(peakTimer, r.SlowLimitS(65f), "but stayed under the limit");
            while (t < 100f) { verdict = r.Step(Dt, 30f, t, d); t += Dt; d += 30f * Dt; }
            Assert.AreEqual(RunEndReason.None, verdict);
            Assert.AreEqual(0f, r.SlowTimerS, 1e-4f, "the timer recovers fully while fast");
            Assert.AreEqual(0f, r.StationaryTimerS, 1e-4f);
        }

        [Test]
        public void StayingUnderTheMinimum_ForTheLimit_EndsTheRunCaught()
        {
            var r = Default();
            float t = 0f, d = 0f;
            while (t < 60f) { r.Step(Dt, 30f, t, d); t += Dt; d += 30f * Dt; }
            float limitAtStart = r.SlowLimitS(60f);
            float vmin = r.MinimumSpeedMs(60f, d);
            float slowSpeed = vmin - 0.5f;   // just under: accrual ≈ real time
            float start = t;
            RunEndReason verdict = RunEndReason.None;
            while (t < start + 60f && verdict == RunEndReason.None) { verdict = r.Step(Dt, slowSpeed, t, d); t += Dt; d += slowSpeed * Dt; }
            Assert.AreEqual(RunEndReason.Caught, verdict);
            float took = t - start;
            // The limit tightens and the minimum keeps creeping up while slow, so the catch lands between
            // limit(end) / accrual(deficit at the end) and limit(start) / 1.
            float limitAtEnd = r.SlowLimitS(t);
            float lower = limitAtEnd / r.AccrualRate(r.LastDeficitMs);
            Assert.GreaterOrEqual(took, lower - 0.05f, "never before the timer could reach the limit");
            Assert.LessOrEqual(took, limitAtStart + 0.05f, "never after the generous early limit");
            Assert.AreEqual(limitAtEnd, took, 0.6f, "about one limit's worth of seconds");
            Assert.IsTrue(r.IsOver);
            // Latched: riding fast afterwards changes nothing.
            Assert.AreEqual(RunEndReason.Caught, r.Step(Dt, 60f, t, d));
        }

        [Test]
        public void DeeperDeficit_AccruesFaster_ButNeverMoreThanTheBoost()
        {
            var r = Default();
            Assert.AreEqual(1f, r.AccrualRate(0f), 1e-6f);
            float prev = 0f;
            for (float def = 0f; def <= 50f; def += 0.5f)
            {
                float a = r.AccrualRate(def);
                Assert.GreaterOrEqual(a, prev);
                Assert.LessOrEqual(a, 1f + r.Settings.DeficitBoostMax + 1e-6f);
                prev = a;
            }
            Assert.AreEqual(1f + r.Settings.DeficitBoostMax, r.AccrualRate(1000f), 1e-6f);
        }

        [Test]
        public void SlowTimer_RecoversAtTheRecoveryRate()
        {
            var r = Default();
            float grace = r.Settings.GracePeriodS;
            float t = grace;
            for (int i = 0; i < 400; i++) { r.Step(Dt, 0f, t, 0f); t += Dt; }   // 4 s stopped
            float timer = r.SlowTimerS;
            Assert.Greater(timer, 3.9f);
            for (int i = 0; i < 200; i++) { r.Step(Dt, 40f, t, 0f); t += Dt; }  // 2 s fast
            Assert.AreEqual(timer - 2f * r.Settings.RecoveryRate, r.SlowTimerS, 0.02f);
        }

        // ------------------------------------------------------------------ stationary

        [Test]
        public void StationaryBike_IsCaughtAfterTheStationaryLimit()
        {
            var r = Default();
            float t = 0f;
            RunEndReason verdict = RunEndReason.None;
            while (t < 120f && verdict == RunEndReason.None) { verdict = r.Step(Dt, 0f, t, 0f); t += Dt; }
            Assert.AreEqual(RunEndReason.Caught, verdict);
            float expected = r.Settings.GracePeriodS + r.Settings.StationaryLimitS;
            Assert.LessOrEqual(t, expected + 0.05f);
            Assert.GreaterOrEqual(t, r.Settings.GracePeriodS + r.Settings.StationaryLimitS * 0.5f, "never before a sensible share of the limit");
        }

        [Test]
        public void Stationary_DuringGrace_DoesNotCount()
        {
            var r = Default();
            float t = 0f;
            while (t < r.Settings.GracePeriodS - Dt) { Assert.AreEqual(RunEndReason.None, r.Step(Dt, 0f, t, 0f)); t += Dt; }
            Assert.AreEqual(0f, r.StationaryTimerS, 1e-5f);
            Assert.AreEqual(0f, r.SlowTimerS, 1e-5f);
        }

        [Test]
        public void Crawling_IsNotStationary_ButIsSlow()
        {
            var r = Default();
            float t = r.Settings.GracePeriodS;
            for (int i = 0; i < 300; i++) { r.Step(Dt, r.Settings.StationarySpeedMs + 0.5f, t, 0f); t += Dt; }
            Assert.AreEqual(0f, r.StationaryTimerS, 1e-5f);
            Assert.Greater(r.SlowTimerS, 2.9f);
        }

        // ------------------------------------------------------------------ crash

        [Test]
        public void Crash_EndsTheRunCrashed_AfterTheResolutionDelay()
        {
            var r = Default();
            float t = 0f;
            for (int i = 0; i < 500; i++) { r.Step(Dt, 30f, t, 0f); t += Dt; }
            r.NotifyCrashed();
            Assert.IsTrue(r.HasCrashed);
            float crashAt = t;
            RunEndReason verdict = RunEndReason.None;
            while (verdict == RunEndReason.None && t < crashAt + 10f) { verdict = r.Step(Dt, 0f, t, 0f); t += Dt; }
            Assert.AreEqual(RunEndReason.Crashed, verdict);
            Assert.AreEqual(r.Settings.CrashResolutionDelayS, t - crashAt, 0.02f);
            Assert.AreEqual(0f, r.SlowTimerS, 1e-5f, "a crashed rider is not slow, they are crashed");
        }

        [Test]
        public void Crash_AfterCaught_DoesNotChangeTheVerdict()
        {
            var r = Default();
            float t = 0f;
            RunEndReason verdict = RunEndReason.None;
            while (verdict == RunEndReason.None) { verdict = r.Step(Dt, 0f, t, 0f); t += Dt; }
            Assert.AreEqual(RunEndReason.Caught, verdict);
            r.NotifyCrashed();
            Assert.IsFalse(r.HasCrashed);
            Assert.AreEqual(RunEndReason.Caught, r.Step(Dt, 0f, t, 0f));
        }

        [Test]
        public void Reset_ClearsEverything()
        {
            var r = Default();
            float t = 0f;
            while (!r.IsOver) { r.Step(Dt, 0f, t, 0f); t += Dt; }
            r.Reset();
            Assert.IsFalse(r.IsOver);
            Assert.AreEqual(0f, r.SlowTimerS); Assert.AreEqual(0f, r.StationaryTimerS); Assert.AreEqual(0f, r.CrashTimerS);
            Assert.IsFalse(r.HasCrashed);
            Assert.AreEqual(RunEndReason.None, r.Step(Dt, 30f, 0f, 0f));
        }

        [Test]
        public void ZeroOrNegativeDt_IsIgnored()
        {
            var r = Default();
            Assert.AreEqual(RunEndReason.None, r.Step(0f, 0f, 100f, 0f));
            Assert.AreEqual(RunEndReason.None, r.Step(-1f, 0f, 100f, 0f));
            Assert.AreEqual(0f, r.SlowTimerS);
        }

        [Test]
        public void LongRun_AlternatingFastAndSlow_StaysBoundedAndNeverEnds()
        {
            // A rider who dips under the minimum for 2 s every 20 s over an hour is never caught and the timer stays bounded.
            var r = Default();
            float t = 0f, d = 0f, maxTimer = 0f;
            int steps = (int)(3600f / Dt);
            for (int i = 0; i < steps; i++)
            {
                float phase = t % 20f;
                float vmin = r.MinimumSpeedMs(t, d);
                float v = phase < 2f ? vmin * 0.5f : vmin + 10f;
                var verdict = r.Step(Dt, v, t, d);
                Assert.AreEqual(RunEndReason.None, verdict, $"ended at t={t}");
                if (r.SlowTimerS > maxTimer) maxTimer = r.SlowTimerS;
                t += Dt; d += v * Dt;
            }
            Assert.Less(maxTimer, r.Settings.SlowLimitLateS, "the timer always drains before the next dip");
            Assert.LessOrEqual(r.SlowTimer01, 1f);
        }

        [Test]
        public void SlowTimer01_IsAFractionOfTheCurrentLimit()
        {
            var r = Default();
            float t = r.Settings.GracePeriodS;
            Assert.AreEqual(0f, r.SlowTimer01);
            for (int i = 0; i < 300; i++) { r.Step(Dt, r.MinimumSpeedMs(t, 0f) - 0.1f, t, 0f); t += Dt; }
            Assert.AreEqual(r.SlowTimerS / r.SlowLimitS(t - Dt), r.SlowTimer01, 1e-3f);
            Assert.Greater(r.SlowTimer01, 0.2f);
            Assert.Less(r.SlowTimer01, 0.4f);
        }
    }
}
