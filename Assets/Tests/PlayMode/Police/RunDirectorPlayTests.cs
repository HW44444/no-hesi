using System.Collections;
using NoHesi.Core;
using NoHesi.Police;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.Police
{
    /// <summary>
    /// Run-rule scenarios of the Police area: flat ground, the reference bike, a RunDirector with short
    /// limits and scripted input. Executed inside Unity's PlayMode runner; compile-checked here.
    /// </summary>
    public class RunDirectorPlayTests
    {
        GameObject ground;
        GameObject directorGo;
        MotorcycleController bike;
        ScriptedInputSource input;
        RunDirector director;
        RunSummary ended;
        int endedCount;

        [SetUp]
        public void SetUp()
        {
            ground = BikeTestRig.CreateFlatGround(2500f);
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
            ended = null; endedCount = 0;
            RunEvents.RunEnded += OnEnded;
        }

        [TearDown]
        public void TearDown()
        {
            RunEvents.RunEnded -= OnEnded;
            if (director != null) director.SetPaused(false);
            Time.timeScale = 1f;
            if (directorGo != null) BikeTestRig.Destroy(directorGo);
            if (bike != null) BikeTestRig.Destroy(bike.gameObject);
            BikeTestRig.Destroy(ground);
            director = null; directorGo = null; bike = null; input = null; ground = null;
        }

        void OnEnded(RunSummary s) { ended = s; endedCount++; }

        void SpawnBike(float speedMs)
        {
            bike = BikeTestRig.CreateBike(new BikeSpec(), new Vector3(0f, 0.05f, 0f));
            input = BikeTestRig.AttachScriptedInput(bike);
            bike.ResetTo(new Vector3(0f, 0.05f, 0f), Quaternion.identity, speedMs);
        }

        RunDirector SpawnDirector(float graceS, float stationaryLimitS, float slowLimitS, float crashDelayS, float caughtDelayS)
        {
            directorGo = new GameObject("RunDirector");
            directorGo.SetActive(false);
            director = directorGo.AddComponent<RunDirector>();
            director.autoStart = false;
            director.notify = false;
            director.handlePause = false;
            director.handleRestart = false;
            director.caughtDelayS = caughtDelayS;
            director.rules.gracePeriodS = graceS;
            director.rules.stationaryLimitS = stationaryLimitS;
            director.rules.slowLimitEarlyS = slowLimitS;
            director.rules.slowLimitLateS = slowLimitS;
            director.rules.crashResolutionDelayS = crashDelayS;
            director.rules.baseMinSpeedMs = 12f;
            director.rules.capMinSpeedMs = 20f;
            director.distanceSource = RunDirector.DistanceSource.Odometer;
            directorGo.SetActive(true);
            director.ApplyTuning();
            return director;
        }

        // ------------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator StationaryBike_AfterTheGracePeriod_IsCaughtWithinTheLimit()
        {
            SpawnBike(0f);
            const float grace = 2f, stationary = 3f, caughtDelay = 0.5f;
            SpawnDirector(grace, stationary, 6f, 2.5f, caughtDelay);
            yield return BikeTestRig.SimulateSeconds(0.3f);
            director.StartRun();
            Assert.IsTrue(director.IsRunning);
            Assert.IsTrue(GameServices.Run == (IRunClock)director, "registered as the run clock");

            float t = 0f, endedAt = -1f;
            yield return BikeTestRig.SimulateSeconds(15f, time =>
            {
                t = time;
                input.Next = RiderInput.None;
                if (ended != null) { endedAt = time; return false; }
                return true;
            });
            Assert.IsNotNull(ended, "a stationary bike must be caught");
            Assert.AreEqual(RunEndReason.Caught, ended.endReason);
            Assert.AreEqual(1, endedCount, "RunEnded is raised exactly once");
            Assert.IsFalse(director.IsRunning);
            Assert.IsTrue(director.IsEnded);
            float expected = grace + stationary + caughtDelay;
            Assert.LessOrEqual(endedAt, expected + 0.6f, "caught within the configured limit; took " + endedAt);
            Assert.GreaterOrEqual(endedAt, grace + stationary * 0.5f, "never before the grace and a sensible share of the limit");
            Assert.AreEqual(director.ElapsedS, ended.durationS, 0.05f);
            Assert.Less(ended.distanceM, 5f);
        }

        // ------------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator BikeHeldAt25Ms_NeverEndsTheRunIn40Seconds()
        {
            SpawnBike(25f);
            SpawnDirector(2f, 3f, 6f, 2.5f, 0.5f);
            director.StartRun();
            float minSpeedSeen = float.MaxValue;
            yield return BikeTestRig.SimulateSeconds(40f, time =>
            {
                var t = bike.Telemetry;
                input.Next = new RiderInput
                {
                    Throttle = BikeTestRig.HoldSpeedThrottle(25f, t.SpeedMs),
                    Steer = BikeTestRig.BalanceSteer(t),
                };
                if (time > 2f && t.SpeedMs < minSpeedSeen) minSpeedSeen = t.SpeedMs;
                return true;
            });
            Assert.IsNull(ended, "a rider at 25 m/s is never caught (minimum 12 → 20 m/s)");
            Assert.IsTrue(director.IsRunning);
            Assert.Greater(minSpeedSeen, director.MinimumSpeedMs, "the scripted rider stayed above the minimum");
            Assert.AreEqual(40f, director.ElapsedS, 0.2f);
            Assert.Greater(director.DistanceM, 25f * 40f * 0.75f, "distance accrues from the odometer");
            Assert.Greater(director.Stats.TopSpeedMs, 20f);
            Assert.Greater(director.RunMoney, 0, "money accrues live");
            Assert.AreEqual(0f, director.PoliceThreat, "no police system in this scene");
            var snap = director.GetSnapshot();
            Assert.IsTrue(snap.IsRunning && snap.MinimumEnforced && !snap.IsEnded);
            Assert.AreEqual(director.DistanceM, snap.DistanceM, 1e-3f);
        }

        // ------------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Crash_EndsTheRunCrashed_AfterTheResolutionDelay()
        {
            SpawnBike(20f);
            const float crashDelay = 1f;
            SpawnDirector(2f, 3f, 6f, crashDelay, 0.5f);
            director.StartRun();
            yield return BikeTestRig.SimulateSeconds(1f, _ =>
            {
                input.Next = new RiderInput { Throttle = 0.3f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) };
                return true;
            });
            Assert.IsNull(ended);
            float crashAt = director.ElapsedS;
            RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.LoopOut, SpeedMs = 20f, Severity = 0.7f, ObjectTag = "" });
            Assert.IsTrue(director.HasCrashed);
            float endedAt = -1f;
            yield return BikeTestRig.SimulateSeconds(5f, time =>
            {
                input.Next = RiderInput.None;
                if (ended != null) { endedAt = time; return false; }
                return true;
            });
            Assert.IsNotNull(ended, "a crash ends the run");
            Assert.AreEqual(RunEndReason.Crashed, ended.endReason);
            Assert.AreEqual(CrashCause.LoopOut, ended.crashCause);
            Assert.AreEqual(20f, ended.crashSpeedMs, 1e-3f, "the summary quotes the speed of the crash event");
            Assert.AreEqual(crashDelay, endedAt, 0.1f, "after the crash resolution delay");
            Assert.AreEqual(crashAt, ended.durationS, 0.03f, "the crash camera is not part of the ride");
            Assert.Less(ended.maxLeanDeg, 45f, "nor is the lean of the falling bike");
            Assert.AreEqual(1, endedCount);
            Assert.AreEqual(RunEndReason.Crashed, director.EndReason);
            // A second crash or caught verdict changes nothing.
            RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.Collision });
            director.EndRun(RunEndReason.Caught);
            yield return BikeTestRig.SimulateSeconds(0.2f);
            Assert.AreEqual(1, endedCount);
            Assert.AreEqual(RunEndReason.Crashed, director.EndReason);
        }

        // ------------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator AfterACaughtRun_TheBikeStopsByItself_AndTheMenuKeysDoNotRideIt()
        {
            SpawnBike(28f);
            SpawnDirector(30f, 10f, 10f, 2.5f, 0.2f);
            director.StartRun();
            Assert.IsFalse(bike.IsRideOver);
            yield return BikeTestRig.SimulateSeconds(0.5f);
            director.BeginCaught();
            // D held to reach the Shop button, W and Space too: the summary's keys are throttle, steering and brake.
            float maxLean = 0f;
            yield return BikeTestRig.SimulateSeconds(14f, _ =>
            {
                input.Next = new RiderInput { Throttle = 1f, Steer = director.IsEnded ? 1f : 0f, RiderWeight = -1f };
                if (director.IsEnded) maxLean = Mathf.Max(maxLean, Mathf.Abs(bike.Telemetry.LeanDeg));
                return true;
            });
            Assert.AreEqual(RunEndReason.Caught, director.EndReason);
            Assert.IsTrue(bike.IsRideOver);
            Assert.IsFalse(bike.IsCrashed);
            Assert.Less(Mathf.Abs(bike.Telemetry.SpeedMs), 0.5f, "stopped");
            Assert.Less(maxLean, 5f, "upright on a straight road");
            bike.ResetTo(new Vector3(0f, 0.05f, 0f), Quaternion.identity, 10f);
            Assert.IsFalse(bike.IsRideOver, "a respawn hands the controls back");
        }

        // ------------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator EndRunEarly_KeepsTheOutcomeTheRunAlreadyHas()
        {
            SpawnBike(20f);
            SpawnDirector(30f, 10f, 10f, 2.5f, 2f);
            director.StartRun();
            yield return BikeTestRig.SimulateSeconds(0.2f);
            director.EndRunEarly();
            Assert.AreEqual(RunEndReason.Quit, ended.endReason);
            director.StartRun();
            yield return BikeTestRig.SimulateSeconds(0.2f);
            director.BeginCaught();
            director.EndRunEarly();
            Assert.AreEqual(RunEndReason.Caught, ended.endReason);
            director.StartRun();
            yield return BikeTestRig.SimulateSeconds(0.2f);
            RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.Collision, SpeedMs = 20f, ObjectTag = "Traffic" });
            director.EndRunEarly();
            Assert.AreEqual(RunEndReason.Crashed, ended.endReason, "quitting during the crash camera is still a crash");
            Assert.AreEqual(3, endedCount);
        }

        // ------------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator ASinglePressOfRestart_OnlyAsks_DuringALiveRun()
        {
            var before = GameServices.Input;
            SpawnBike(20f);
            // A source of its own that the bike does not read: the press stays visible until the director has seen it.
            var buttons = new ScriptedInputSource();
            GameServices.Register<IRiderInputSource>(buttons);
            string toast = "";
            void OnToast(string s) { toast = s; }
            RunEvents.Notification += OnToast;
            try
            {
                SpawnDirector(30f, 10f, 10f, 2.5f, 0.5f);
                director.handleRestart = true;
                director.notify = true;
                director.StartRun();
                yield return BikeTestRig.SimulateSeconds(0.5f);
                buttons.Next = new RiderInput { Restart = true };
                yield return null;
                yield return null;
                yield return BikeTestRig.SimulateSeconds(0.2f);
                Assert.IsTrue(director != null && director.IsRunning, "the run goes on");
                Assert.IsNull(ended);
                Assert.AreEqual(director.restartConfirmMessage, toast, "and the rider is asked");
            }
            finally
            {
                RunEvents.Notification -= OnToast;
                if (before != null) GameServices.Register<IRiderInputSource>(before); else GameServices.Unregister<IRiderInputSource>();
            }
        }

        // ------------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Pause_FreezesTheClock_AndResumes()
        {
            SpawnBike(0f);
            SpawnDirector(30f, 10f, 10f, 2.5f, 0.5f);
            director.StartRun();
            yield return BikeTestRig.SimulateSeconds(0.5f);
            float before = director.ElapsedS;
            bool? changed = null;
            director.PauseChanged += p => changed = p;
            director.SetPaused(true);
            Assert.IsTrue(director.IsPaused);
            Assert.AreEqual(0f, Time.timeScale);
            Assert.AreEqual(true, changed);
            // Real frames pass but no physics steps do.
            for (int i = 0; i < 10; i++) yield return null;
            Assert.AreEqual(before, director.ElapsedS, 1e-4f, "the clock is frozen while paused");
            director.SetPaused(false);
            Assert.IsFalse(director.IsPaused);
            Assert.AreEqual(1f, Time.timeScale);
            yield return BikeTestRig.SimulateSeconds(0.3f);
            Assert.Greater(director.ElapsedS, before + 0.2f);
        }
    }
}
