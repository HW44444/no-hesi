using System.Collections.Generic;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Wheelie
{
    public class WheelieTrackerTests
    {
        const float Dt = 0.01f;
        const float Balance = 45f;

        /// <summary>Drives the tracker through a scripted telemetry sequence and records every event with its time.</summary>
        sealed class Script
        {
            public readonly WheelieTracker Tracker = new WheelieTracker();
            public readonly List<(float t, WheelieTracker.Event e)> Events = new List<(float, WheelieTracker.Event)>();
            public float T;
            public float Distance;
            public int Updates;
            public int Started;
            public int Ended;
            public WheelieResult? Result;

            public void Run(float seconds, System.Func<float, WheelieTracker.Input> input)
            {
                int steps = (int)System.Math.Round(seconds / Dt);
                for (int i = 0; i < steps; i++)
                {
                    var inp = input(T);
                    Distance += inp.SpeedMs * Dt;
                    inp.DistanceM = Distance;
                    if (inp.BalanceAngleDeg == 0f) inp.BalanceAngleDeg = Balance;
                    var e = Tracker.Step(inp, Dt);
                    T += Dt;
                    if (e != WheelieTracker.Event.None) Events.Add((T, e));
                    if (e == WheelieTracker.Event.Updated) Updates++;
                    if (e == WheelieTracker.Event.Started) Started++;
                    if (e == WheelieTracker.Event.Ended) { Ended++; Result = Tracker.LastResult; }
                }
            }
        }

        static WheelieTracker.Input Grounded(float speed = 20f) => new WheelieTracker.Input { FrontGrounded = true, PitchDeg = 0f, SpeedMs = speed };
        static WheelieTracker.Input Up(float pitch, float speed = 20f, float rate = 0f) => new WheelieTracker.Input { FrontGrounded = false, PitchDeg = pitch, SpeedMs = speed, PitchRateDegS = rate };

        [Test]
        public void ShortHop_IsNotAWheelie()
        {
            var s = new Script();
            s.Run(1f, t => Grounded());
            s.Run(0.12f, t => Up(20f));
            s.Run(1f, t => Grounded());
            Assert.AreEqual(0, s.Started);
            Assert.AreEqual(0, s.Ended);
            Assert.AreEqual(0, s.Updates);
            Assert.AreEqual(WheelieTracker.Phase.Idle, s.Tracker.CurrentPhase);
            Assert.False(s.Tracker.HasResult);
            Assert.AreEqual(0, s.Tracker.Count);
        }

        [Test]
        public void AirborneButLowPitch_IsNotAWheelie_UntilPitchExceedsStartAngle()
        {
            var s = new Script();
            s.Run(0.5f, t => Up(5f));
            Assert.AreEqual(0, s.Started, "5° is below the 8° start pitch");
            Assert.AreEqual(WheelieTracker.Phase.Lifting, s.Tracker.CurrentPhase);
            s.Run(0.02f, t => Up(9f));
            Assert.AreEqual(1, s.Started, "once the pitch passes 8° (airborne long enough) it starts at once");
            Assert.True(s.Tracker.IsActive);
        }

        [Test]
        public void FullWheelie_ProducesStartUpdatesAndEndWithCorrectNumbers()
        {
            var s = new Script();
            s.Run(1f, t => Grounded());
            // 4 s at 30°, 20 m/s, then touchdown at −40°/s with no speed loss.
            s.Run(4f, t => Up(30f));
            s.Run(0.5f, t => { var g = Grounded(); g.PitchDeg = 2f; g.PitchRateDegS = -40f; return g; });

            Assert.AreEqual(1, s.Started);
            Assert.AreEqual(1, s.Ended);
            Assert.AreEqual(1.15f, s.Events[0].t, 0.011f, "Started 0.15 s after the lift");
            Assert.AreEqual(WheelieTracker.Event.Started, s.Events[0].e);
            Assert.AreEqual(5.1f, s.Events[s.Events.Count - 1].t, 0.011f, "Ended 0.1 s after touchdown");
            Assert.AreEqual(WheelieTracker.Event.Ended, s.Events[s.Events.Count - 1].e);
            Assert.Greater(s.Updates, 380, "an Updated event every step while active");
            Assert.True(s.Result.HasValue);
            var r = s.Result.Value;
            Assert.AreEqual(80f, r.DistanceM, 0.5f, "distance from the lift to the touchdown");
            Assert.AreEqual(4f, r.DurationS, 0.02f);
            Assert.AreEqual(30f, r.MaxAngleDeg, 1e-4f);
            Assert.AreEqual(30f, r.AverageAngleDeg, 1e-3f);
            Assert.AreEqual(20f, r.AverageSpeedMs, 1e-3f);
            Assert.AreEqual(Balance, r.BalancePointDeg, 1e-3f);
            Assert.AreEqual(15f, r.AverageBalanceErrorDeg, 1e-3f, "|30 − 45| while above 15°");
            Assert.AreEqual(40f, r.LandingPitchRateDegS, 1e-4f, "nose-down rate at touchdown");
            Assert.AreEqual(1f - 40f / 60f, r.LandingQuality, 1e-4f);
            Assert.False(r.LoopedOut);
            Assert.AreEqual(0, r.Reward, "the tracker does not price the wheelie");
            Assert.AreEqual(WheelieTracker.Phase.Idle, s.Tracker.CurrentPhase);
            Assert.AreEqual(1, s.Tracker.Count);
        }

        [Test]
        public void BalanceError_OnlyCountsTimeAbove15Degrees()
        {
            var s = new Script();
            s.Run(1f, t => Up(10f));       // below 15°: not counted
            s.Run(1f, t => Up(35f));       // error 10
            s.Run(1f, t => Up(25f));       // error 20
            s.Run(0.3f, t => Grounded());
            var r = s.Result.Value;
            Assert.AreEqual(15f, r.AverageBalanceErrorDeg, 0.05f, "mean of 10 and 20 over the two counted seconds");
            Assert.AreEqual((10f + 35f + 25f) / 3f, r.AverageAngleDeg, 0.05f, "the average angle covers the whole wheelie");
            Assert.AreEqual(35f, r.MaxAngleDeg, 1e-4f);
        }

        [Test]
        public void LandingSpeedLoss_ReducesLandingQuality()
        {
            var s = new Script();
            s.Run(2f, t => Up(30f, 20f));
            // Touchdown at −30°/s, then the speed drops 2.5 m/s during the 0.1 s confirmation window.
            float t0 = -1f;
            s.Run(0.3f, t =>
            {
                if (t0 < 0f) t0 = t;
                var g = Grounded(t - t0 < 0.05f ? 20f : 17.5f);
                g.PitchRateDegS = -30f;
                return g;
            });
            var r = s.Result.Value;
            Assert.AreEqual(30f, r.LandingPitchRateDegS, 1e-4f);
            Assert.AreEqual(0.5f * 0.75f, r.LandingQuality, 1e-3f, "(1 − 30/60) × (1 − 0.5·2.5/5)");
        }

        [TestCase(0f, 0f, 1f)]
        [TestCase(60f, 0f, 0f)]
        [TestCase(120f, 0f, 0f)]
        [TestCase(30f, 0f, 0.5f)]
        [TestCase(0f, 5f, 0.5f)]
        [TestCase(0f, 50f, 0.5f)]
        [TestCase(30f, 2.5f, 0.375f)]
        [TestCase(-10f, -1f, 1f)]
        public void LandingQuality_Formula(float rate, float speedDelta, float expected)
        {
            Assert.AreEqual(expected, new WheelieTracker().LandingQuality(rate, speedDelta), 1e-4f);
        }

        [Test]
        public void BriefTouch_IsAHop_TheWheelieContinues()
        {
            var s = new Script();
            s.Run(2f, t => Up(30f));
            s.Run(0.05f, t => { var g = Grounded(); g.PitchRateDegS = -80f; return g; });   // 0.05 s < 0.1 s
            s.Run(2f, t => Up(30f));
            s.Run(0.3f, t => { var g = Grounded(); g.PitchRateDegS = -10f; return g; });
            Assert.AreEqual(1, s.Started);
            Assert.AreEqual(1, s.Ended);
            var r = s.Result.Value;
            Assert.AreEqual(4f, r.DurationS, 0.03f, "both halves count as one wheelie");
            Assert.AreEqual(81f, r.DistanceM, 1.5f);
            Assert.AreEqual(10f, r.LandingPitchRateDegS, 1e-4f, "the landing is the final touchdown, not the hop");
        }

        [Test]
        public void LoopOut_EndsTheWheelieImmediately_WithZeroLandingQuality()
        {
            var s = new Script();
            s.Run(1f, t => Up(30f));
            s.Run(1f, t => Up(50f));
            int before = s.Ended;
            s.Run(Dt, t => { var u = Up(66f, 20f, 120f); u.LoopOut = true; return u; });
            Assert.AreEqual(before + 1, s.Ended, "Ended on the loop-out step");
            var r = s.Result.Value;
            Assert.True(r.LoopedOut);
            Assert.AreEqual(0f, r.LandingQuality, 1e-6f);
            Assert.AreEqual(0f, r.LandingPitchRateDegS, 1e-6f);
            Assert.AreEqual(66f, r.MaxAngleDeg, 1e-4f);
            Assert.AreEqual(2.01f, r.DurationS, 0.02f);
            Assert.AreEqual(WheelieTracker.Phase.Idle, s.Tracker.CurrentPhase);
            // Still looping out next step: nothing more happens.
            s.Run(0.5f, t => { var u = Up(80f, 20f, 200f); u.LoopOut = true; u.Crashed = true; return u; });
            Assert.AreEqual(before + 1, s.Ended);
            Assert.AreEqual(0, s.Started - 1);
        }

        [Test]
        public void Crash_EndsTheWheelie_NotAsLoopOut()
        {
            var s = new Script();
            s.Run(2f, t => Up(30f));
            s.Run(Dt, t => { var u = Up(30f); u.Crashed = true; return u; });
            Assert.AreEqual(1, s.Ended);
            Assert.False(s.Result.Value.LoopedOut);
            Assert.AreEqual(0f, s.Result.Value.LandingQuality, 1e-6f);
            Assert.AreEqual(2f, s.Result.Value.DurationS, 0.02f);
            s.Run(1f, t => { var u = Up(30f); u.Crashed = true; return u; });
            Assert.AreEqual(1, s.Started, "no new wheelie while crashed");
        }

        [Test]
        public void LoopOutOrCrashBeforeCounting_ProducesNothing()
        {
            var s = new Script();
            s.Run(0.1f, t => Up(30f));
            s.Run(Dt, t => { var u = Up(30f); u.LoopOut = true; return u; });
            Assert.AreEqual(0, s.Started);
            Assert.AreEqual(0, s.Ended);
            Assert.AreEqual(WheelieTracker.Phase.Idle, s.Tracker.CurrentPhase);
            Assert.False(s.Tracker.HasResult);
        }

        [Test]
        public void TouchdownIsFlaggedForExactlyOneStep_WithItsRate()
        {
            var tracker = new WheelieTracker();
            for (int i = 0; i < 200; i++) tracker.Step(Up(30f), Dt);
            Assert.True(tracker.IsActive);
            Assert.False(tracker.TouchedDownThisStep);
            var g = Grounded(); g.PitchRateDegS = -95f;
            tracker.Step(g, Dt);
            Assert.True(tracker.TouchedDownThisStep);
            Assert.AreEqual(-95f, tracker.TouchdownPitchRateDegS, 1e-4f);
            tracker.Step(g, Dt);
            Assert.False(tracker.TouchedDownThisStep);
            Assert.False(tracker.FrontUp);
        }

        [Test]
        public void Progress_TracksTheWheelieLive()
        {
            var tracker = new WheelieTracker();
            float dist = 0f;
            for (int i = 0; i < 100; i++) { var g = Grounded(); dist += 20f * Dt; g.DistanceM = dist; tracker.Step(g, Dt); }
            Assert.False(tracker.Current.FrontUp);
            Assert.AreEqual(0f, tracker.Current.DistanceM, 1e-6f);
            for (int i = 0; i < 200; i++) { var u = Up(25f); dist += 20f * Dt; u.DistanceM = dist; u.BalanceAngleDeg = Balance; tracker.Step(u, Dt); }
            var p = tracker.Current;
            Assert.True(p.FrontUp);
            Assert.True(p.Counted);
            Assert.AreEqual(40f, p.DistanceM, 0.3f);
            Assert.AreEqual(2f, p.DurationS, 0.02f);
            Assert.AreEqual(2f, p.AirborneS, 0.02f);
            Assert.AreEqual(25f, p.MaxAngleDeg, 1e-4f);
            Assert.AreEqual(25f, p.AverageAngleDeg, 1e-3f);
            Assert.AreEqual(20f, p.AverageBalanceErrorDeg, 1e-3f);
            Assert.AreEqual(20f, p.AverageSpeedMs, 1e-3f);
        }

        [Test]
        public void ManyWheeliesInARow_DoNotLeakState()
        {
            var s = new Script();
            for (int n = 1; n <= 50; n++)
            {
                float hold = 0.5f + 0.05f * n;                 // 0.55 .. 3.0 s
                float pitch = 20f + n % 7;
                s.Run(0.5f, t => Grounded(25f));
                s.Run(hold, t => Up(pitch, 25f));
                s.Run(0.3f, t => { var g = Grounded(25f); g.PitchRateDegS = -20f; return g; });
                Assert.AreEqual(n, s.Ended, "wheelie " + n + " ended");
                var r = s.Result.Value;
                Assert.AreEqual(hold, r.DurationS, 0.02f, "duration of wheelie " + n);
                Assert.AreEqual(hold * 25f, r.DistanceM, 0.6f, "distance of wheelie " + n);
                Assert.AreEqual(pitch, r.MaxAngleDeg, 1e-4f);
                Assert.AreEqual(pitch, r.AverageAngleDeg, 1e-3f);
                Assert.AreEqual(1f - 20f / 60f, r.LandingQuality, 1e-4f);
            }
            Assert.AreEqual(50, s.Started);
            Assert.AreEqual(50, s.Tracker.Count);
            s.Tracker.Reset();
            Assert.AreEqual(0, s.Tracker.Count);
            Assert.False(s.Tracker.HasResult);
            Assert.AreEqual(WheelieTracker.Phase.Idle, s.Tracker.CurrentPhase);
        }

        [Test]
        public void ZeroOrNegativeDt_DoesNothing()
        {
            var tracker = new WheelieTracker();
            Assert.AreEqual(WheelieTracker.Event.None, tracker.Step(Up(30f), 0f));
            Assert.AreEqual(WheelieTracker.Event.None, tracker.Step(Up(30f), -0.01f));
            Assert.AreEqual(WheelieTracker.Phase.Idle, tracker.CurrentPhase);
        }

        [Test]
        public void CustomSettings_ChangeThresholds()
        {
            var cfg = WheelieTracker.Settings.Default;
            cfg.StartAirborneS = 0.5f;
            cfg.StartPitchDeg = 20f;
            cfg.EndGroundedS = 0.3f;
            var tracker = new WheelieTracker(cfg);
            int started = 0, ended = 0;
            for (int i = 0; i < 49; i++) if (tracker.Step(Up(30f), Dt) == WheelieTracker.Event.Started) started++;
            Assert.AreEqual(0, started);
            for (int i = 0; i < 5; i++) if (tracker.Step(Up(30f), Dt) == WheelieTracker.Event.Started) started++;
            Assert.AreEqual(1, started);
            for (int i = 0; i < 25; i++) if (tracker.Step(Grounded(), Dt) == WheelieTracker.Event.Ended) ended++;
            Assert.AreEqual(0, ended, "0.25 s on the ground is still a hop with EndGroundedS = 0.3");
            for (int i = 0; i < 10; i++) if (tracker.Step(Grounded(), Dt) == WheelieTracker.Event.Ended) ended++;
            Assert.AreEqual(1, ended);
        }
    }
}
