using System.Collections;
using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NoHesi.Progression;
using NoHesi.Scenes;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode
{
    /// <summary>
    /// Design §16.1 scenario 16, the gate for physics tuning changes: the physics test scene built by its bootstrap,
    /// the stock reference bike with its real wheelie and crash systems, and the design's reference numbers as hard
    /// limits (unlike the wider windows of the in-scene <see cref="ScenarioThresholds"/> defaults, which exist for
    /// interactive tuning). The straight-line part is driven by this test; acceleration, braking, wheelie initiation
    /// and loop-out are the scene's own <see cref="ScenarioRunner"/> scripts, so the gate measures exactly what the
    /// tuning panel shows. Runs only inside Unity's PlayMode test runner (compile-checked outside it).
    /// </summary>
    public class BikeSceneScenarioTests
    {
        // Design §16.1 row 16 / §6.9 reference numbers.
        const float StraightSpeedKmh = 100f;
        const float StraightHoldS = 10f;
        const float StraightMaxLeanDeg = 2f;
        const float AccelMinS = 2.8f, AccelMaxS = 3.3f;
        const float BrakeMinM = 34f, BrakeMaxM = 42f;
        const float LiftWithinS = 1.5f;
        const float LoopOutWithinS = 4f;

        readonly List<GameObject> before = new List<GameObject>();
        GameObject bootstrapGo;
        PhysicsTestBootstrap bootstrap;
        SaveSystem save;
        string savePath;

        [SetUp]
        public void SetUp()
        {
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
            Time.timeScale = 1f;
            SceneTestUtil.Snapshot(before);
            // A save system on a temp file: default settings (no assists beyond the shipped defaults), never the player's save.
            save = SceneTestUtil.CreateTempSave("nohesi_scene_gate_test_", out savePath, false);
        }

        [TearDown]
        public void TearDown()
        {
            SceneTestUtil.DestroyScene(bootstrapGo, before, save, savePath);
            bootstrap = null; bootstrapGo = null; save = null;
        }

        PhysicsTestBootstrap SpawnScene(System.Action<PhysicsTestBootstrap> configure = null)
        {
            bootstrapGo = new GameObject("PhysicsTestBootstrap");
            bootstrapGo.SetActive(false);
            bootstrap = bootstrapGo.AddComponent<PhysicsTestBootstrap>();
            bootstrap.bikeId = BikeCatalog.Raiton1000R;   // the reference litre bike
            bootstrap.stockSpec = true;
            bootstrap.bikeVisuals = false;
            bootstrap.enableWheelie = true;
            bootstrap.enableCrash = true;
            bootstrap.enableCamera = false;
            bootstrap.enableMotionBlurVolume = false;
            bootstrap.enableHud = false;                  // also keeps the runner's panel off
            bootstrap.enableAudio = false;
            bootstrap.enableScenarioRunner = true;
            bootstrap.applyDisplaySettings = false;       // leave the test runner's quality level and frame pacing alone
            configure?.Invoke(bootstrap);
            bootstrapGo.SetActive(true);                  // Awake → Build
            return bootstrap;
        }

        /// <summary>Runs one of the scene's scripted scenarios to completion and returns its measurements. 'perStep' is called after every physics step while it runs.</summary>
        IEnumerator RunScenario(ScenarioKind kind, System.Action<ScenarioMetrics> onDone, System.Action perStep = null)
        {
            var runner = bootstrap.Runner;
            int runsBefore = runner.Board.Get(kind).Runs;
            runner.Run(kind);
            float limit = ScenarioCatalog.Get(kind).TimeoutS + runner.settleBeforeStartS + 5f;
            yield return BikeTestRig.SimulateSeconds(limit, _ =>
            {
                if (runner.Board.Get(kind).Runs != runsBefore) return false;
                perStep?.Invoke();
                return true;
            });
            var entry = runner.Board.Get(kind);
            Assert.AreEqual(runsBefore + 1, entry.Runs, kind + " did not finish within " + limit + " s");
            onDone(entry.Last.Metrics);
        }

        [UnityTest]
        public IEnumerator Bike_RidesUprightAndWheeliesInScene()
        {
            SpawnScene();
            yield return null;   // Start of every component
            var bike = bootstrap.Bike;
            var road = bootstrap.Road;
            Assert.IsNotNull(bike, "bike built");
            Assert.IsNotNull(road, "test track built");
            Assert.IsNotNull(bootstrap.Runner, "scenario runner built");
            Assert.IsNotNull(bootstrap.Wheelie, "wheelie system on the bike");
            Assert.IsNotNull(bootstrap.Crash, "crash system on the bike");
            Assert.AreEqual(BikeCatalog.Raiton1000R, bike.Spec.id, "the stock reference bike");
            Assert.IsTrue(bootstrap.Crash.Ragdoll != null && bootstrap.Crash.Ragdoll.IsMounted, "rider mounted");

            // ---- 1. Straight line: 10 s at 100 km/h, hands off the bars, lean under 2 degrees throughout.
            float target = Units.KmhToMs(StraightSpeedKmh);
            Assert.IsTrue(BootstrapUtil.TryStartPose(road, 0f, -2, 0.02f, out var pos, out var rot), "start pose on the track");
            var input = new ScriptedInputSource();
            bike.SetInputSource(input);
            bike.ResetTo(pos, rot, target);
            yield return BikeTestRig.SimulateSeconds(0.5f, _ =>
            {
                input.Next = new RiderInput { Throttle = BikeTestRig.HoldSpeedThrottle(target, bike.Telemetry.SpeedMs) };
                return true;
            });
            float startLateral = road.Sample(bike.transform.position).LateralOffset;
            float maxLean = 0f, minSpeed = float.MaxValue, maxSpeed = 0f;
            yield return BikeTestRig.SimulateSeconds(StraightHoldS, _ =>
            {
                var t = bike.Telemetry;
                input.Next = new RiderInput { Throttle = BikeTestRig.HoldSpeedThrottle(target, t.SpeedMs) };
                maxLean = Mathf.Max(maxLean, Mathf.Abs(t.LeanDeg));
                minSpeed = Mathf.Min(minSpeed, t.SpeedMs);
                maxSpeed = Mathf.Max(maxSpeed, t.SpeedMs);
                return true;
            });
            Assert.IsFalse(bike.IsCrashed, "no crash on the straight");
            Assert.Less(maxLean, StraightMaxLeanDeg, "lean over 10 s at 100 km/h (max " + maxLean.ToString("0.00") + " deg)");
            Assert.That(Units.MsToKmh(minSpeed), Is.GreaterThan(StraightSpeedKmh - 5f), "held 100 km/h (min " + Units.MsToKmh(minSpeed).ToString("0.0") + ")");
            Assert.That(Units.MsToKmh(maxSpeed), Is.LessThan(StraightSpeedKmh + 5f), "held 100 km/h (max " + Units.MsToKmh(maxSpeed).ToString("0.0") + ")");
            var endSample = road.Sample(bike.transform.position);
            Assert.IsTrue(endSample.Valid, "still on the track");
            Assert.Less(Mathf.Abs(endSample.LateralOffset - startLateral), endSample.LaneWidth, "held its line: drifted " + (endSample.LateralOffset - startLateral).ToString("0.00") + " m sideways");

            // ---- 2. 0–100 km/h from standstill.
            ScenarioMetrics accel = default;
            yield return RunScenario(ScenarioKind.Acceleration0To100, m => accel = m);
            Assert.IsFalse(accel.Crashed, "no crash during the launch");
            Assert.That(accel.TimeTo100S, Is.InRange(AccelMinS, AccelMaxS), "0-100 km/h time (s)");

            // ---- 3. 100–0 km/h braking distance.
            ScenarioMetrics brake = default;
            yield return RunScenario(ScenarioKind.Braking100To0, m => brake = m);
            Assert.IsFalse(brake.Crashed, "no crash under braking");
            Assert.That(brake.StoppingDistanceM, Is.InRange(BrakeMinM, BrakeMaxM), "100-0 km/h stopping distance (m)");

            // ---- 4. Full throttle in 1st with the weight back lifts the front wheel within 1.5 s.
            ScenarioMetrics lift = default;
            yield return RunScenario(ScenarioKind.WheelieInitiation, m => lift = m);
            Assert.GreaterOrEqual(lift.LiftTimeS, 0f, "the front wheel lifted");
            Assert.LessOrEqual(lift.LiftTimeS, LiftWithinS, "front wheel lift time (s)");
            Assert.IsFalse(lift.Crashed, "the wheelie was set down again without a crash");

            // ---- 5. Throttle held, no brake: loop-out, and the ragdoll leaves the bike, within 4 s.
            ScenarioMetrics loop = default;
            yield return RunScenario(ScenarioKind.LoopOut, m => loop = m);
            Assert.IsTrue(loop.LoopedOut || loop.Crashed, "the bike looped out");
            Assert.That(loop.CrashTimeS, Is.InRange(0f, LoopOutWithinS), "loop-out time (s)");
            yield return BikeTestRig.SimulateSeconds(0.2f);   // the crash system releases the rider on the step after the loop-out
            Assert.IsTrue(bootstrap.Crash.HasCrashed, "the crash system processed the loop-out");
            Assert.IsTrue(bootstrap.Crash.Ragdoll.IsReleased, "the ragdoll was released");
            Assert.AreEqual(CrashCause.LoopOut, bootstrap.Crash.LastCrash.Cause, "cause of the crash");
        }

        // ------------------------------------------------------------------ the scene around the scripts

        [UnityTest]
        public IEnumerator Track_IsBuiltInPieces_WithTheSkidPadClearOfIt()
        {
            SpawnScene();
            var road = bootstrap.Road;
            // Only the pieces of the straight that start within initialBuildAheadM exist after Awake (two with the defaults), not all 3 km.
            Assert.AreEqual(2, road.LiveSegmentCount, "pieces built during scene start");
            Assert.Less(road.BuiltEndDistance, bootstrap.straightLengthM * 0.5f, "the far end of the straight streams in later");
            yield return null;
            for (int i = 0; i < 12; i++) yield return null;
            Assert.Greater(road.LiveSegmentCount, 2, "the rest follows one piece per frame");

            Assert.IsNotNull(bootstrap.SkidPad, "skid pad built");
            Assert.IsNotNull(bootstrap.Ground, "safety ground built");
            var pad = bootstrap.PadLayout;
            Assert.AreSame(bootstrap.PadRoad, GameServices.Road, "the registered road is the pad-aware one");
            Assert.IsTrue(bootstrap.Runner.hasOpenArea, "the runner knows the open area");

            // The start pose on the pad: far from the road, on the pad's collider, and asphalt for the tyres.
            var start = new Vector3(pad.StartX, 0f, pad.StartZ);
            Assert.Greater(Mathf.Abs(road.Sample(start).LateralOffset), 100f, "well away from the carriageway");
            Assert.IsTrue(Physics.Raycast(start + Vector3.up * 2f, Vector3.down, out var hit, 5f, 1 << Layers.Road), "ground under the pad start pose");
            Assert.AreSame(bootstrap.SkidPad, hit.collider.gameObject);
            Assert.AreEqual(0f, hit.point.y, 0.01f, "the pad is level with the road surface");
            Assert.AreEqual(SurfaceType.Asphalt, GameServices.Road.Sample(start).Surface.Type, "asphalt on the pad");
            Assert.AreNotEqual(SurfaceType.Asphalt, road.Sample(start).Surface.Type, "the bare road network calls everything off its lanes shoulder");
            Assert.Greater(GameServices.Road.Sample(start).Surface.GripMultiplier, road.Sample(start).Surface.GripMultiplier, "and gives it the shoulder's lower grip");
            Assert.AreEqual(road.Sample(road.SampleAt(100f).LaneCenter(1) + Vector3.right * 0.9f).Surface.GripMultiplier, GameServices.Road.Sample(start).Surface.GripMultiplier, 1e-4f,
                "the pad grips like the middle of a lane on the straight");
            // On the road itself the decorator changes nothing.
            var onRoad = road.SampleAt(100f).LaneCenter(1);
            Assert.AreEqual(road.Sample(onRoad).Surface.Type, GameServices.Road.Sample(onRoad).Surface.Type);
            // Off the pad and off the verge there is still ground to land on.
            Assert.IsTrue(Physics.Raycast(new Vector3(pad.MinX - 200f, 2f, pad.CenterZ), Vector3.down, out hit, 5f, 1 << Layers.Road), "safety ground beyond the pad");
            Assert.AreSame(bootstrap.Ground, hit.collider.gameObject);
            Assert.Less(hit.point.y, -0.05f, "below the verge");
        }

        [UnityTest]
        public IEnumerator SteeringScenarios_RunOnTheSkidPad_AndNeverMeetABarrier()
        {
            SpawnScene();
            yield return null;
            var runner = bootstrap.Runner;
            var bike = bootstrap.Bike;
            var pad = bootstrap.PadLayout;
            Time.timeScale = 4f;   // the scripts are stepped in FixedUpdate: more steps per frame, same physics

            foreach (var kind in new[] { ScenarioKind.Cornering100, ScenarioKind.CountersteerStep, ScenarioKind.MaxLean })
            {
                float minEdge = float.MaxValue;
                bool sawRun = false;
                ScenarioMetrics m = default;
                yield return RunScenario(kind, r => m = r, () =>
                {
                    if (!runner.Model.IsRunning) return;
                    sawRun = true;
                    var p = bike.transform.position;
                    minEdge = Mathf.Min(minEdge, pad.EdgeDistanceM(p.x, p.z));
                });
                Assert.IsTrue(runner.StartedOnOpenArea, kind + " starts on the skid pad");
                Assert.IsTrue(sawRun, kind + " ran");
                Assert.Greater(minEdge, 20f, kind + " stayed on the pad (closest to an edge: " + minEdge.ToString("0") + " m)");
                if (bootstrap.Crash.HasCrashed)
                    Assert.AreNotEqual(CrashCause.Collision, bootstrap.Crash.LastCrash.Cause, kind + " must not end against a solid object");
                if (kind == ScenarioKind.Cornering100)
                {
                    Assert.IsFalse(m.Crashed, "the held 0.6 steer at 100 km/h is ridden out, not crashed");
                    Assert.Greater(m.SteadyLeanDeg, 5f, "a steady lean was measured over the last two seconds (" + m.SteadyLeanDeg.ToString("0.0") + " deg)");
                    Assert.Less(m.SteadyLeanDeg, 60f);
                    Assert.Greater(Mathf.Abs(bike.transform.position.x - pad.StartX), 20f, "the bike went tens of metres sideways, which no carriageway has");
                }
            }

            // Straight-line scenarios stay on the road.
            ScenarioMetrics accel = default;
            yield return RunScenario(ScenarioKind.Acceleration0To100, r => accel = r);
            Assert.IsFalse(runner.StartedOnOpenArea, "acceleration starts on the straight");
            Assert.Less(Mathf.Abs(runner.StartPosition.x), 15f);

            // With the open area switched off the steering scripts fall back to the road start pose.
            runner.useOpenArea = false;
            runner.Run(ScenarioKind.Cornering100);
            Assert.IsFalse(runner.StartedOnOpenArea);
            runner.Abort();
        }

        [UnityTest]
        public IEnumerator LowSide_CrashesOnTheWetPatch_AndPutsTheAbsAndTheWeatherBack()
        {
            SpawnScene();
            yield return null;
            var runner = bootstrap.Runner;
            var live = GameServices.Weather;
            float abs = bootstrap.Bike.Spec.absStrength;
            Assert.Greater(abs, 0f);
            bool sawStep = false;
            ScenarioMetrics m = default;
            yield return RunScenario(ScenarioKind.LowSide, r => m = r, () =>
            {
                if (!runner.Model.IsRunning) return;
                Assert.AreEqual(runner.Model.GripStepActive, runner.WetWeatherActive, "dry until the wet patch");
                Assert.AreEqual(runner.Model.GripStepActive ? 0f : abs, bootstrap.Bike.Spec.absStrength, 1e-6f);
                sawStep |= runner.Model.GripStepActive;
            });
            Assert.IsTrue(sawStep);
            Assert.IsTrue(m.Crashed, "a leaned bike on a wet patch with the front wheel locked goes down");
            Assert.GreaterOrEqual(Mathf.Abs(m.LeanAtCrashDeg), runner.thresholds.LowSidePassMinLeanDeg);
            Assert.AreEqual(abs, bootstrap.Bike.Spec.absStrength, 1e-6f);
            Assert.IsFalse(runner.AbsSwitchedOff);
            Assert.AreSame(live, GameServices.Weather);
        }

        [UnityTest]
        public IEnumerator WetScenario_SwapsTheWeatherForTheRun_AndRestoresIt()
        {
            SpawnScene();
            yield return null;
            var runner = bootstrap.Runner;
            var live = GameServices.Weather;
            Assert.AreSame(bootstrap.Weather, live, "the scene's weather system is registered");
            Time.timeScale = 4f;

            bool sawWet = false;
            float gripDuringRun = 0f;
            ScenarioMetrics wet = default;
            yield return RunScenario(ScenarioKind.WetTraction, r => wet = r, () =>
            {
                if (!runner.Model.IsRunning) return;
                Assert.IsTrue(runner.WetWeatherActive);
                Assert.IsInstanceOf<ScenarioWeather>(GameServices.Weather, "the wet state replaces the weather system while the script runs");
                sawWet = true;
                gripDuringRun = GameServices.Weather.GripMultiplier;
            });
            Assert.IsTrue(sawWet);
            Assert.AreEqual(runner.wetGripMultiplier, gripDuringRun, 1e-4f);
            Assert.AreSame(live, GameServices.Weather, "the live weather is back once the scenario is over");
            Assert.IsFalse(runner.WetWeatherActive);
            Assert.GreaterOrEqual(wet.StoppingDistanceM, 0f, "the wet stop was measured");

            // An abort in the middle of a wet run restores it too.
            runner.Run(ScenarioKind.WetTraction);
            yield return BikeTestRig.SimulateSeconds(1f);
            Assert.IsInstanceOf<ScenarioWeather>(GameServices.Weather);
            runner.Abort();
            Assert.AreSame(live, GameServices.Weather);
        }

        [UnityTest]
        public IEnumerator CollisionWall_StandsOnlyWhileItsScenarioRuns()
        {
            SpawnScene();
            yield return null;
            var runner = bootstrap.Runner;
            Time.timeScale = 4f;
            Assert.IsFalse(runner.WallActive, "no wall before the collision scenario");

            bool wallWhileRunning = false;
            ScenarioMetrics hit = default;
            yield return RunScenario(ScenarioKind.Collision120, r => hit = r, () => { if (runner.Model.IsRunning) wallWhileRunning |= runner.WallActive; });
            Assert.IsTrue(wallWhileRunning, "the wall stands across the road during the run");
            Assert.IsTrue(hit.Crashed, "the bike hit it");
            Assert.GreaterOrEqual(hit.ImpactSpeedMs, 25f, "impact speed (m/s)");
            Assert.AreEqual(CrashCause.Collision, bootstrap.Crash.LastCrash.Cause);
            Assert.IsFalse(runner.WallActive, "the wall is gone once the bike is handed back");

            // Aborting the scenario removes it as well, and Reset Bike puts a rideable bike back on the start line.
            runner.Run(ScenarioKind.Collision120);
            yield return BikeTestRig.SimulateSeconds(0.5f);
            Assert.IsTrue(runner.WallActive);
            runner.Abort();
            Assert.IsFalse(runner.WallActive, "abort removes the wall");
            runner.ResetBikeToStart();
            yield return BikeTestRig.SimulateSeconds(0.2f);
            Assert.IsFalse(bootstrap.Bike.IsCrashed, "reset clears the crash");
            Assert.IsFalse(bootstrap.Crash.HasCrashed);
            Assert.Less(Mathf.Abs(bootstrap.Road.Sample(bootstrap.Bike.transform.position).DistanceAlong), 5f, "back at the start line");
        }

        [UnityTest]
        [Timeout(600000)]
        public IEnumerator RunAll_CompletesEveryScenario_AndLeavesTheSceneClean()
        {
            SpawnScene();
            yield return null;
            var runner = bootstrap.Runner;
            var live = GameServices.Weather;
            Time.timeScale = 6f;
            runner.pauseBetweenRunsS = 0.2f;

            float budget = 0f;
            foreach (var def in ScenarioCatalog.All) budget += def.TimeoutS + runner.settleBeforeStartS + runner.pauseBetweenRunsS + 1f;
            runner.RunAll();
            bool solidHitOutsideTheCollision = false;
            yield return BikeTestRig.SimulateSeconds(budget, _ =>
            {
                if (runner.Model.IsRunning && runner.Model.Kind != ScenarioKind.Collision120 && bootstrap.Crash.HasCrashed && bootstrap.Crash.LastCrash.Cause == CrashCause.Collision)
                    solidHitOutsideTheCollision = true;
                return runner.IsRunning || runner.QueueActive || runner.Board.Completed() < ScenarioCatalog.Count;
            });

            Assert.AreEqual(ScenarioCatalog.Count, runner.Board.Completed(), "every scenario produced a result: " + runner.Board.SummaryLine());
            Assert.AreEqual(ScenarioCatalog.Count, runner.Board.TotalRuns());
            Assert.IsFalse(solidHitOutsideTheCollision, "only the collision scenario may end against a solid object");
            Assert.IsTrue(runner.Board.Get(ScenarioKind.Collision120).Last.Metrics.Crashed, "the collision scenario hit its wall");
            Assert.IsFalse(runner.Board.Get(ScenarioKind.Cornering100).Last.Metrics.Crashed, "cornering is not a crash scenario");
            Assert.IsFalse(runner.IsRunning);
            Assert.IsFalse(runner.QueueActive);
            Assert.IsFalse(runner.WallActive, "no wall left on the straight");
            Assert.AreSame(live, GameServices.Weather, "dry weather restored after the last wet scenario");

            // CLEAR empties the board; nothing is running, so the status may say so.
            runner.ClearResults();
            Assert.AreEqual(0, runner.Board.Completed());
            Assert.AreEqual(0, runner.Board.TotalRuns());
        }

        [UnityTest]
        public IEnumerator ReferenceAssists_IgnoreTheSavedAssists_AndAreRestoredAfterwards()
        {
            // A player who rides with every assist changed from the defaults.
            save.Load();
            var settings = save.Data.settings;
            settings.wheelieAssist = true;
            settings.stabilityAssist = true;
            settings.autoGearbox = false;
            settings.abs = false;
            var applier = save.GetComponent<RiderAssistApplier>();
            Assert.IsNotNull(applier, "the save system carries the assist applier");
            Assert.IsTrue(applier.applyAssists);

            SpawnScene();
            yield return null;
            yield return BikeTestRig.SimulateSeconds(0.5f);   // several applier checks
            var bike = bootstrap.Bike;
            float stockAbs = CurrentBikeProvider.GetStockSpec(BikeCatalog.Raiton1000R).absStrength;
            Assert.IsFalse(bootstrap.Wheelie.AssistEnabled, "wheelie assist off whatever the save says");
            Assert.IsTrue(bike.automaticGearbox, "automatic gearbox (the scripts never shift)");
            Assert.IsFalse(bike.stabilityAssist, "no lean cap from the stability assist");
            Assert.IsTrue(bike.tractionControl);
            Assert.AreEqual(stockAbs, bike.Spec.absStrength, 1e-6f, "ABS as the stock spec has it");
            Assert.IsFalse(applier.applyAssists, "the applier stands down for the test scene");
            Assert.IsTrue(save.Data.settings.wheelieAssist, "the saved settings themselves are untouched");

            Object.DestroyImmediate(bootstrapGo);
            bootstrapGo = null;
            Assert.IsTrue(applier.applyAssists, "and applies again in the scenes that follow");
        }

        [UnityTest]
        public IEnumerator SavedAssists_ApplyWhenReferenceAssistsAreOff()
        {
            save.Load();
            save.Data.settings.wheelieAssist = true;
            save.Data.settings.stabilityAssist = true;
            save.Data.settings.expertSteering = true;
            save.Data.settings.rumbleIntensity = 0.25f;
            SpawnScene(b => b.referenceAssists = false);
            yield return null;
            yield return BikeTestRig.SimulateSeconds(0.5f);
            Assert.IsTrue(bootstrap.Wheelie.AssistEnabled, "the saved wheelie assist");
            Assert.IsTrue(bootstrap.Bike.stabilityAssist, "the saved stability assist");
            Assert.IsTrue(bootstrap.Bike.lean.expertInvertSteer, "the saved Expert steering");
            Assert.AreEqual(0.25f, bootstrap.Bike.GetComponent<RumbleDriver>().intensity, 1e-6f, "the saved rumble intensity");
            save.Data.settings.rumbleIntensity = 0f;
            yield return BikeTestRig.SimulateSeconds(0.5f);
            Assert.AreEqual(0f, bootstrap.Bike.GetComponent<RumbleDriver>().intensity, "a change reaches the bike without a new scene");
        }
    }
}
