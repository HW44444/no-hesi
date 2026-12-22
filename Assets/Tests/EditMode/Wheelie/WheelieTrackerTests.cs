using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Police;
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
        public void APopShorterThanHalfASecond_IsNotAWheelie()
        {
            // Design §7.9: a wheelie counts once the front has been off the ground for 0.5 s (and pitch > 8°).
            Assert.AreEqual(0.5f, WheelieTracker.Settings.Default.StartAirborneS, 1e-6f);
            Assert.AreEqual(8f, WheelieTracker.Settings.Default.StartPitchDeg, 1e-6f);
            var s = new Script();
            s.Run(1f, t => Grounded());
            s.Run(0.45f, t => Up(25f));
            Assert.AreEqual(WheelieTracker.Phase.Lifting, s.Tracker.CurrentPhase);
            Assert.True(s.Tracker.FrontUp, "the front is up (the HUD gauge shows)...");
            Assert.False(s.Tracker.IsActive, "...but it does not count yet");
            s.Run(1f, t => Grounded());
            Assert.AreEqual(0, s.Started);
            Assert.AreEqual(0, s.Ended);
            Assert.False(s.Tracker.HasResult, "no event, no money");
            Assert.AreEqual(0, s.Tracker.Count);
        }

        [Test]
        public void ASkipOfTheFrontWheelWhileLifting_DoesNotRestartTheLift()
        {
            // The unloaded front skips along the ground as it comes up: touches shorter than EndGroundedS do not reset the
            // 0.5 s, they just do not count towards it.
            var s = new Script();
            s.Run(0.3f, t => Up(6f));
            s.Run(0.05f, t => Grounded());
            Assert.AreEqual(WheelieTracker.Phase.Lifting, s.Tracker.CurrentPhase, "a 0.05 s touch is a hop");
            Assert.False(s.Tracker.FrontUp);
            s.Run(0.15f, t => Up(12f));
            Assert.AreEqual(0, s.Started, "0.45 s airborne in total: not yet");
            s.Run(0.1f, t => Up(14f));
            Assert.AreEqual(1, s.Started, "0.5 s airborne in total, the touch not included");
            s.Run(1f, t => Up(30f));
            s.Run(0.3f, t => Grounded());
            Assert.AreEqual(1, s.Ended);
            Assert.AreEqual(1.55f, s.Result.Value.DurationS, 0.03f, "the duration is the time in the air, from the first lift");
            Assert.AreEqual(32f, s.Result.Value.DistanceM, 0.6f, "the distance runs from the first lift to the touchdown (1.6 s at 20 m/s)");

            // A touch as long as EndGroundedS ends the lift for good.
            var u = new Script();
            u.Run(0.3f, t => Up(12f));
            u.Run(0.12f, t => Grounded());
            Assert.AreEqual(WheelieTracker.Phase.Idle, u.Tracker.CurrentPhase);
            u.Run(0.3f, t => Up(12f));
            Assert.AreEqual(0, u.Started, "the 0.5 s start again from the new lift");
        }

        [Test]
        public void AJump_IsNotAWheelie_FlightDoesNotCountTowardsTheStart()
        {
            // Both wheels off the ground, nose up 12° for a whole second: a jump, not a wheelie.
            var s = new Script();
            s.Run(1f, t => Grounded());
            s.Run(1f, t => { var u = Up(12f); u.RearAirborne = true; return u; });
            Assert.AreEqual(0, s.Started, "flight does not make a wheelie");
            Assert.AreEqual(WheelieTracker.Phase.Lifting, s.Tracker.CurrentPhase);
            Assert.AreEqual(0f, s.Tracker.Current.AirborneS, 1e-6f);
            // The rear lands with the front still up: from here it is a wheelie in the making.
            s.Run(0.45f, t => Up(12f));
            Assert.AreEqual(0, s.Started);
            s.Run(0.1f, t => Up(12f));
            Assert.AreEqual(1, s.Started, "0.5 s with the rear on the ground");

            // Once counted, the rear skipping over a crest does not interrupt it.
            s.Run(0.2f, t => { var u = Up(25f); u.RearAirborne = true; return u; });
            Assert.True(s.Tracker.IsActive);
            s.Run(1f, t => Up(25f));
            s.Run(0.3f, t => Grounded());
            Assert.AreEqual(1, s.Ended);
            Assert.AreEqual(2.75f, s.Result.Value.DurationS, 0.03f, "the whole time the front was up, from the first lift");
        }

        [Test]
        public void AirborneButLowPitch_IsNotAWheelie_UntilPitchExceedsStartAngle()
        {
            var s = new Script();
            s.Run(0.6f, t => Up(5f));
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
            Assert.AreEqual(1.5f, s.Events[0].t, 0.011f, "Started 0.5 s after the lift");
            Assert.AreEqual(WheelieTracker.Event.Started, s.Events[0].e);
            Assert.AreEqual(5.1f, s.Events[s.Events.Count - 1].t, 0.011f, "Ended 0.1 s after touchdown");
            Assert.AreEqual(WheelieTracker.Event.Ended, s.Events[s.Events.Count - 1].e);
            Assert.Greater(s.Updates, 345, "an Updated event every step while active");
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
            Assert.AreEqual(1f - 0.25f * 40f / 60f, r.LandingQuality, 1e-4f, "a clean landing: between 1 (no rate) and 0.75 (60°/s)");
            Assert.False(r.LoopedOut);
            Assert.False(r.Crashed);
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
            Assert.AreEqual(0.875f * 0.75f, r.LandingQuality, 1e-3f, "(1 − 0.25·30/60) × (1 − 0.5·2.5/5)");
        }

        [TestCase(0f, 0f, 1f)]
        [TestCase(30f, 0f, 0.875f)]
        [TestCase(60f, 0f, 0.75f)]          // Clean / Hard boundary (design §7.6)
        [TestCase(100f, 0f, 0.5f)]
        [TestCase(140f, 0f, 0.25f)]         // Hard / Slam boundary
        [TestCase(180f, 0f, 0f)]
        [TestCase(400f, 0f, 0f)]
        [TestCase(0f, 5f, 0.5f)]
        [TestCase(0f, 50f, 0.5f)]
        [TestCase(60f, 2.5f, 0.5625f)]
        [TestCase(-10f, -1f, 1f)]
        public void LandingQuality_Formula(float rate, float speedDelta, float expected)
        {
            Assert.AreEqual(expected, new WheelieTracker().LandingQuality(rate, speedDelta), 1e-4f);
        }

        [Test]
        public void LandingQuality_FollowsTheDesignBands_OnlyASlamHalvesTheMoney()
        {
            // Design §7.6: Clean < 60°/s, Hard 60–140°/s, Slam > 140°/s; §7.9: only a Slam halves the wheelie's money.
            var tracker = new WheelieTracker();
            var scorer = new WheelieScorer();
            Assert.AreEqual(60f, tracker.Config.LandingCleanRateDegS, 1e-6f);
            Assert.AreEqual(140f, tracker.Config.LandingSlamRateDegS, 1e-6f);
            Assert.AreEqual(LandingModel.Settings.Default.HardRateDegS, tracker.Config.LandingCleanRateDegS, 1e-6f, "the same bands as the Crash area's landing model");
            Assert.AreEqual(LandingModel.Settings.Default.SlamRateDegS, tracker.Config.LandingSlamRateDegS, 1e-6f);
            Assert.AreEqual(WheelieTracker.SlamLandingQuality, new EconomySettings().WheelieSlamLandingQuality, 1e-6f, "the economy's slam threshold is the tracker's slam quality");

            WheelieResult Landed(float rate) => new WheelieResult
            {
                DistanceM = 100f, DurationS = 3f, AverageAngleDeg = 30f, BalancePointDeg = 45f, AverageSpeedMs = 20f,
                LandingPitchRateDegS = rate, LandingQuality = tracker.LandingQuality(rate, 0f),
            };
            long full = scorer.Reward(Landed(10f));
            Assert.Greater(full, 0);
            Assert.GreaterOrEqual(tracker.LandingQuality(59f, 0f), WheelieTracker.CleanLandingQuality, "59°/s is still clean");
            Assert.Less(tracker.LandingQuality(61f, 0f), WheelieTracker.CleanLandingQuality, "61°/s is hard");
            foreach (float rate in new[] { 0f, 45f, 60f, 100f, 132f, 139f })
            {
                Assert.False(scorer.IsSlam(Landed(rate)), rate + "°/s is not a slam");
                Assert.AreEqual(full, scorer.Reward(Landed(rate)), rate + "°/s pays in full");
                Assert.AreEqual(full, Economy.Default.Reward(Landed(rate)), "the economy agrees at " + rate);
            }
            foreach (float rate in new[] { 141f, 160f, 185f, 300f })
            {
                Assert.True(scorer.IsSlam(Landed(rate)), rate + "°/s is a slam");
                Assert.AreEqual((full + 1) / 2, scorer.Reward(Landed(rate)), 1, rate + "°/s pays half");
                Assert.AreEqual(scorer.Reward(Landed(rate)), Economy.Default.Reward(Landed(rate)), "the economy agrees at " + rate);
            }
            float prev = 1.01f;
            for (float rate = 0f; rate <= 250f; rate += 5f)
            {
                float q = tracker.LandingQuality(rate, 0f);
                Assert.LessOrEqual(q, prev, "quality never rises with the rate (" + rate + ")");
                prev = q;
            }

            // The bands are tunable in deg/s.
            var cfg = tracker.Config; cfg.LandingCleanRateDegS = 40f; cfg.LandingSlamRateDegS = 100f; tracker.Config = cfg;
            Assert.AreEqual(0.75f, tracker.LandingQuality(40f, 0f), 1e-4f);
            Assert.AreEqual(0.25f, tracker.LandingQuality(100f, 0f), 1e-4f);
            cfg.LandingCleanRateDegS = 0f; cfg.LandingSlamRateDegS = 0f; tracker.Config = cfg;
            Assert.False(float.IsNaN(tracker.LandingQuality(50f, 0f)), "degenerate bands are floored");
        }

        [Test]
        public void TouchdownRate_IsTheMoreNoseDownOfTheLastAirborneAndTheFirstGroundedStep()
        {
            // The contact has already slowed the rotation by the time the first grounded step is reported.
            var s = new Script();
            s.Run(2f, t => Up(30f, 20f, -150f));
            s.Run(0.3f, t => { var g = Grounded(); g.PitchRateDegS = -60f; return g; });
            Assert.AreEqual(150f, s.Result.Value.LandingPitchRateDegS, 1e-4f);
            Assert.LessOrEqual(s.Result.Value.LandingQuality, WheelieTracker.SlamLandingQuality, "a slam, although the first grounded step only saw 60°/s");

            var u = new Script();
            u.Run(2f, t => Up(30f, 20f, 40f));      // still rising on the last airborne step (a kerb)
            u.Run(0.3f, t => { var g = Grounded(); g.PitchRateDegS = -90f; return g; });
            Assert.AreEqual(90f, u.Result.Value.LandingPitchRateDegS, 1e-4f);
        }

        /// <summary>A 2 s wheelie landed at 'rate' °/s in front of a real landing judge that sees 'compression' in the fork; the
        /// judge is read the way the WheelieSystem reads it, one step behind. Returns the result and the seconds from the
        /// touchdown to the end.</summary>
        static WheelieResult LandBeforeTheJudge(float rate, float compression, out float endedAfterS)
        {
            var tracker = new WheelieTracker();
            var judge = new LandingModel();
            float distance = 0f;
            endedAfterS = 0f;
            for (int i = 0; i < 400; i++)
            {
                bool up = i < 200;
                var input = new WheelieTracker.Input
                {
                    FrontGrounded = !up, PitchDeg = up ? 30f : 1f, PitchRateDegS = up ? 0f : -rate, SpeedMs = 20f, DistanceM = distance += 20f * Dt, BalanceAngleDeg = Balance,
                    LandingJudgePending = judge.Watching, JudgedLanding = judge.LastQuality,
                };
                if (tracker.Step(input, Dt) == WheelieTracker.Event.Ended) { endedAfterS = (i - 200) * Dt; return tracker.LastResult; }
                judge.Step(new LandingModel.Input { FrontGrounded = !up, PitchDeg = input.PitchDeg, PitchRateDegS = input.PitchRateDegS, SuspensionFront01 = up ? 0f : i > 206 ? compression : 0.3f }, Dt);
            }
            Assert.Fail("the wheelie never ended");
            return default;
        }

        [Test]
        public void ForkBottomingAfterTheTouchdown_IsASlam_AndPaysHalf()
        {
            // 100°/s is Hard by the rate; the fork bottoms 0.07 s later, which design §7.6 calls a Slam.
            var hard = LandBeforeTheJudge(100f, 0.5f, out float hardAfter);
            Assert.AreEqual(0.5f, hard.LandingQuality, 1e-4f, "no upgrade: the rate decides");
            var slam = LandBeforeTheJudge(100f, 1f, out float slamAfter);
            Assert.AreEqual(WheelieTracker.SlamLandingQuality, slam.LandingQuality, 1e-6f);
            Assert.AreEqual(hard.DistanceM, slam.DistanceM, 1e-3f, "waiting for the judge adds no distance");
            Assert.AreEqual(hard.DurationS, slam.DurationS, 1e-4f, "nor time");
            var scorer = new WheelieScorer();
            Assert.IsTrue(scorer.IsSlam(slam));
            Assert.AreEqual(scorer.Reward(hard) * 0.5, scorer.Reward(slam), 1.0, "a slam pays half");
            Assert.AreEqual(hardAfter, slamAfter, 1e-4f);
            Assert.LessOrEqual(slamAfter, LandingModel.Settings.Default.CompressionWindowS + 0.03f, "paid as soon as the judge has decided");

            var clean = LandBeforeTheJudge(20f, 0.8f, out _);
            Assert.AreEqual(WheelieTracker.CleanLandingQuality, clean.LandingQuality, 1e-6f, "a soft touchdown on a hard-pressed fork is a Hard landing at best");
            Assert.IsFalse(scorer.IsSlam(clean));
        }

        [Test]
        public void LandingVerdict_IsOnlyBelievedWhenTheJudgeWatchedThisTouchdown()
        {
            var s = new Script();
            s.Run(2f, t => { var i = Up(30f); i.JudgedLanding = LandingQuality.Slam; return i; });
            s.Run(0.3f, t => { var g = Grounded(); g.PitchRateDegS = -20f; g.JudgedLanding = LandingQuality.Slam; return g; });
            Assert.Greater(s.Result.Value.LandingQuality, WheelieTracker.CleanLandingQuality, "last landing's Slam does not count again");

            // A crash while the judge is still watching: the wheelie was never landed.
            var c = new Script();
            c.Run(2f, t => Up(30f));
            c.Run(0.15f, t => { var g = Grounded(); g.LandingJudgePending = true; return g; });
            Assert.AreEqual(0, c.Ended, "held for the verdict");
            c.Run(0.02f, t => { var g = Grounded(); g.LandingJudgePending = true; g.Crashed = true; return g; });
            Assert.AreEqual(1, c.Ended);
            Assert.IsTrue(c.Result.Value.Crashed);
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
            Assert.True(s.Result.Value.Crashed, "flagged as ended by a crash");
            Assert.AreEqual(0f, s.Result.Value.LandingQuality, 1e-6f);
            Assert.AreEqual(2f, s.Result.Value.DurationS, 0.02f);
            s.Run(1f, t => { var u = Up(30f); u.Crashed = true; return u; });
            Assert.AreEqual(1, s.Started, "no new wheelie while crashed");

            // It was never landed: nothing is paid (it used to be priced as a slam and paid half), by the scorer and the economy alike.
            var r = s.Result.Value;
            Assert.Greater(r.DistanceM, 30f);
            Assert.AreEqual(0, new WheelieScorer().Reward(r));
            Assert.True(new WheelieScorer().Score(r).Crashed);
            Assert.False(new WheelieScorer().IsSlam(r), "not a slam landing either");
            Assert.AreEqual(0, Economy.Default.Reward(r));
            r.Crashed = false; r.LandingQuality = 1f;
            Assert.Greater(new WheelieScorer().Reward(r), 0, "the same wheelie landed cleanly would have paid");
        }

        [Test]
        public void CrashJustAfterTouchdown_StillForfeitsTheWheelie()
        {
            // Touchdown, then a crash inside the 0.1 s confirmation window (the landing washed the front out).
            var s = new Script();
            s.Run(2f, t => Up(30f));
            s.Run(0.05f, t => { var g = Grounded(); g.PitchRateDegS = -160f; return g; });
            Assert.AreEqual(0, s.Ended);
            s.Run(Dt, t => { var g = Grounded(); g.Crashed = true; return g; });
            Assert.AreEqual(1, s.Ended);
            Assert.True(s.Result.Value.Crashed);
            Assert.False(s.Result.Value.LoopedOut);
            Assert.AreEqual(0, new WheelieScorer().Reward(s.Result.Value));
        }

        [Test]
        public void LoopOutCalledBySomeoneElse_EndsTheWheelieAsALoopOut()
        {
            // The WheelieSystem passes LoopOut for the step in which another system's Crashed(LoopOut) arrived.
            var s = new Script();
            s.Run(2f, t => Up(40f));
            s.Run(Dt, t => { var u = Up(83f, 20f, 150f); u.LoopOut = true; return u; });
            Assert.AreEqual(1, s.Ended);
            Assert.True(s.Result.Value.LoopedOut);
            Assert.False(s.Result.Value.Crashed, "a loop-out is not also 'another crash'");
            Assert.AreEqual(0, new WheelieScorer().Reward(s.Result.Value));
        }

        [Test]
        public void CrashBeforeCounting_ProducesNothing()
        {
            var s = new Script();
            s.Run(0.1f, t => Up(30f));
            s.Run(Dt, t => { var u = Up(30f); u.Crashed = true; return u; });
            Assert.AreEqual(0, s.Started);
            Assert.AreEqual(0, s.Ended);
            Assert.AreEqual(WheelieTracker.Phase.Idle, s.Tracker.CurrentPhase);
            Assert.False(s.Tracker.HasResult);
            Assert.AreEqual(0, s.Tracker.Count);
        }

        [Test]
        public void LoopOutBeforeCounting_StillEndsAsALoopedOutWheelie()
        {
            // Going over backwards within the first half second is a wheelie however short: it must reach the run summary's
            // loop-out count, so it ends (once) as a counted, looped-out wheelie with no money.
            var s = new Script();
            s.Run(0.3f, t => Up(40f, 20f, 200f));
            Assert.AreEqual(0, s.Started);
            s.Run(Dt, t => { var u = Up(76f, 20f, 200f); u.LoopOut = true; return u; });
            Assert.AreEqual(0, s.Started, "the tracker reports the end only; the WheelieSystem raises the matching Started");
            Assert.AreEqual(1, s.Ended);
            Assert.AreEqual(1, s.Tracker.Count);
            var r = s.Result.Value;
            Assert.True(r.LoopedOut);
            Assert.False(r.Crashed);
            Assert.AreEqual(76f, r.MaxAngleDeg, 1e-4f);
            Assert.AreEqual(0.31f, r.DurationS, 0.02f);
            Assert.AreEqual(0, new WheelieScorer().Reward(r));
            Assert.AreEqual(WheelieTracker.Phase.Idle, s.Tracker.CurrentPhase);
            s.Run(0.5f, t => { var u = Up(85f, 20f, 200f); u.Crashed = true; return u; });
            Assert.AreEqual(1, s.Ended, "exactly once");

            // A loop-out flag with the tracker idle (nothing was lifting) starts nothing.
            var idle = new Script();
            idle.Run(Dt, t => { var u = Up(80f); u.LoopOut = true; return u; });
            Assert.AreEqual(WheelieTracker.Phase.Idle, idle.Tracker.CurrentPhase);
            Assert.AreEqual(0, idle.Ended);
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
                Assert.AreEqual(1f - 0.25f * 20f / 60f, r.LandingQuality, 1e-4f);
            }
            Assert.AreEqual(50, s.Started);
            Assert.AreEqual(50, s.Tracker.Count);
            s.Tracker.Reset();
            Assert.AreEqual(0, s.Tracker.Count);
            Assert.False(s.Tracker.HasResult);
            Assert.AreEqual(WheelieTracker.Phase.Idle, s.Tracker.CurrentPhase);
        }

        [Test]
        public void EndNow_RecordsAWheelieInTheAir_WithoutALanding()
        {
            var s = new Script();
            s.Run(3f, t => Up(30f));
            Assert.AreEqual(1, s.Started);
            Assert.IsTrue(s.Tracker.EndNow());
            var r = s.Tracker.LastResult;
            Assert.AreEqual(3f, r.DurationS, 0.02f);
            Assert.AreEqual(60f, r.DistanceM, 0.5f);
            Assert.AreEqual(30f, r.MaxAngleDeg, 1e-3f);
            Assert.AreEqual(Balance, r.BalancePointDeg, 1e-2f);
            Assert.IsTrue(r.Crashed, "never landed: priced like one that ended in a crash");
            Assert.IsFalse(r.LoopedOut);
            Assert.AreEqual(0, new WheelieScorer().Reward(in r));
            Assert.AreEqual(WheelieTracker.Phase.Idle, s.Tracker.CurrentPhase);
            Assert.IsFalse(s.Tracker.EndNow(), "only once");
            Assert.AreEqual(1, s.Tracker.Count);

            // The bests and the count of the run see it.
            var stats = new RunStats();
            Assert.AreEqual(0, RunAccounting.CreditWheelie(null, stats, in r));
            Assert.AreEqual(1, stats.WheelieCount);
            Assert.AreEqual(0, stats.LoopOuts);
            Assert.AreEqual(r.DistanceM, stats.LongestWheelieM, 1e-3f);
            Assert.AreEqual(r.DurationS, stats.LongestWheelieS, 1e-3f);
        }

        [Test]
        public void EndNow_DuringTheConfirmationOfALanding_PaysTheLandedWheelie()
        {
            var s = new Script();
            s.Run(3f, t => Up(30f, 20f, -20f));
            // Down for 0.05 s: not confirmed yet, and the landing judge is still watching the fork.
            s.Run(0.05f, t => { var g = Grounded(); g.LandingJudgePending = true; g.JudgedLanding = LandingQuality.Slam; return g; });
            Assert.AreEqual(0, s.Ended);
            Assert.IsTrue(s.Tracker.EndNow());
            var r = s.Tracker.LastResult;
            Assert.IsFalse(r.Crashed);
            Assert.AreEqual(20f, r.LandingPitchRateDegS, 1e-3f);
            Assert.Greater(r.LandingQuality, WheelieTracker.CleanLandingQuality, "judged by its own touchdown, not by an older verdict");
            Assert.AreEqual(3f, r.DurationS, 0.02f);
            Assert.Greater(new WheelieScorer().Reward(in r), 0);
        }

        [Test]
        public void EndNow_DropsALiftThatHadNotCounted()
        {
            var s = new Script();
            Assert.IsFalse(s.Tracker.EndNow());
            s.Run(0.3f, t => Up(20f));
            Assert.IsFalse(s.Tracker.EndNow());
            Assert.IsFalse(s.Tracker.HasResult);
            Assert.AreEqual(0, s.Tracker.Count);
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
