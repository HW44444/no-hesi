using System.Collections;
using System.Collections.Generic;
using System.IO;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NoHesi.Progression;
using NoHesi.Scenes;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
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
            before.Clear();
            before.AddRange(SceneManager.GetActiveScene().GetRootGameObjects());

            // A save system on a temp file: default settings (no assists beyond the shipped defaults), never the player's save.
            savePath = Path.Combine(Application.temporaryCachePath, "nohesi_scene_gate_test_" + Random.Range(1000, 9999) + ".json");
            var saveGo = new GameObject("SaveSystem");
            saveGo.SetActive(false);
            save = saveGo.AddComponent<SaveSystem>();
            save.loadOnAwake = false;
            save.persistAcrossScenes = false;
            save.saveOnQuit = false;
            save.saveOnPause = false;
            save.SavePath = savePath;
            saveGo.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            foreach (var go in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (go != null && !before.Contains(go)) Object.Destroy(go);
            }
            if (save != null && save.gameObject != null) Object.Destroy(save.gameObject);
            try { if (File.Exists(savePath)) File.Delete(savePath); } catch (IOException) { }
            try { if (File.Exists(savePath + ".bak")) File.Delete(savePath + ".bak"); } catch (IOException) { }
            GameServices.Clear();
            RunEvents.ClearAll();
            bootstrap = null; bootstrapGo = null; save = null;
        }

        PhysicsTestBootstrap SpawnScene()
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
            bootstrapGo.SetActive(true);                  // Awake → Build
            return bootstrap;
        }

        /// <summary>Runs one of the scene's scripted scenarios to completion and returns its measurements.</summary>
        IEnumerator RunScenario(ScenarioKind kind, System.Action<ScenarioMetrics> onDone)
        {
            var runner = bootstrap.Runner;
            int runsBefore = runner.Board.Get(kind).Runs;
            runner.Run(kind);
            float limit = ScenarioCatalog.Get(kind).TimeoutS + runner.settleBeforeStartS + 5f;
            yield return BikeTestRig.SimulateSeconds(limit, _ => runner.Board.Get(kind).Runs == runsBefore);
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
    }
}
