using System.Collections;
using System.Collections.Generic;
using System.IO;
using NoHesi.Core;
using NoHesi.Progression;
using NoHesi.Scenes;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode
{
    /// <summary>
    /// Integration test of the gameplay bootstrap: an empty scene, one GameObject with GameplayBootstrap (traffic,
    /// city, rain and audio off so the test stays light), three seconds of full throttle. The player must move
    /// forward along the road, the HUD must exist, every core service must be registered and nothing may log an
    /// error. Runs only inside Unity's PlayMode test runner (compile-checked here).
    /// </summary>
    public class GameplayBootstrapTests
    {
        readonly List<GameObject> before = new List<GameObject>();
        GameObject bootstrapGo;
        GameplayBootstrap bootstrap;
        SaveSystem save;
        string savePath;

        [SetUp]
        public void SetUp()
        {
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
            Time.timeScale = 1f;
            before.Clear();
            before.AddRange(SceneManager.GetActiveScene().GetRootGameObjects());

            // A save system on a temp file so the test never touches the player's real save.
            savePath = Path.Combine(Application.temporaryCachePath, "nohesi_bootstrap_test_" + Random.Range(1000, 9999) + ".json");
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
            AudioListener.pause = false;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            // Destroy everything the bootstrap created (all of it lives at the scene root).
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

        GameplayBootstrap SpawnBootstrap(bool camera, bool ui, bool crash, bool wheelie, bool police)
        {
            bootstrapGo = new GameObject("GameplayBootstrap");
            bootstrapGo.SetActive(false);
            bootstrap = bootstrapGo.AddComponent<GameplayBootstrap>();
            bootstrap.seed = 4242;
            bootstrap.enableTraffic = false;
            bootstrap.enableCity = false;
            bootstrap.enableRainEffects = false;
            bootstrap.enableAudio = false;
            bootstrap.enableMotionBlurVolume = false;
            bootstrap.enableCamera = camera;
            bootstrap.enableUi = ui;
            bootstrap.enableCrash = crash;
            bootstrap.enableDamageVisual = false;
            bootstrap.enableWheelie = wheelie;
            bootstrap.enablePolice = police;
            bootstrap.enableDifficultyApplier = police;
            bootstrap.forceWeather = true;
            bootstrap.forcedWeather = WeatherKind.Clear;
            bootstrap.forceTimeOfDay = true;
            bootstrap.forcedTimeOfDay = TimeOfDayPreset.Day;
            bootstrap.autoWeather = false;
            bootstrap.bikeVisuals = false;
            bootstrap.startSpeedKmh = 60f;
            bootstrapGo.SetActive(true);   // Awake → Build
            return bootstrap;
        }

        [UnityTest]
        public IEnumerator FullThrottleForThreeSeconds_MovesThePlayerForward_WithHudAndNoErrors()
        {
            SpawnBootstrap(camera: true, ui: true, crash: true, wheelie: true, police: true);
            yield return null;   // Start → StartRun
            Assert.IsTrue(bootstrap.RunStarted, "the run starts from Start");
            Assert.IsNotNull(bootstrap.Bike, "bike built");
            Assert.IsNotNull(bootstrap.Road, "road built");
            Assert.IsNotNull(bootstrap.Director, "run director built");
            Assert.IsNotNull(bootstrap.Hud, "HUD built");
            Assert.IsNull(bootstrap.Traffic, "traffic disabled by the toggle");
            Assert.IsNull(bootstrap.City, "city disabled by the toggle");
            Assert.IsNull(bootstrap.Audio, "audio disabled by the toggle");
            Assert.AreSame(bootstrap.Bike, GameServices.Player, "player registered");
            Assert.AreSame(bootstrap.Road, GameServices.Road, "road registered");
            Assert.AreSame(bootstrap.Weather, GameServices.Weather, "weather registered");
            Assert.AreSame(bootstrap.Director, GameServices.Run, "run clock registered");
            Assert.IsNotNull(GameServices.Input, "input registered");
            Assert.IsNotNull(GameServices.Save, "save registered");
            Assert.AreEqual(WeatherKind.Clear, bootstrap.ResolvedWeather);
            Assert.AreEqual(TimeOfDayPreset.Day, bootstrap.ResolvedTimeOfDay);
            Assert.AreEqual(4242, bootstrap.ResolvedSeed);

            var startSample = bootstrap.Road.Sample(bootstrap.Bike.transform.position);
            Assert.IsTrue(startSample.Valid, "the bike starts on the road");
            float startDistance = startSample.DistanceAlong;
            Assert.Less(Mathf.Abs(startDistance - bootstrap.startDistanceM), 5f, "spawned at the start distance");

            var input = new ScriptedInputSource { Next = new RiderInput { Throttle = 1f, RiderWeight = 0.3f } };
            bootstrap.Bike.SetInputSource(input);
            yield return BikeTestRig.SimulateSeconds(3f, _ =>
            {
                var t = bootstrap.Bike.Telemetry;
                input.Next = new RiderInput { Throttle = 1f, RiderWeight = 0.3f, Steer = BikeTestRig.BalanceSteer(t) };
                return true;
            });

            var endSample = bootstrap.Road.Sample(bootstrap.Bike.transform.position);
            Assert.IsTrue(endSample.Valid, "still on the road after 3 s");
            float travelled = endSample.DistanceAlong - startDistance;
            Assert.Greater(travelled, 40f, "3 s of full throttle from 60 km/h covers well over 40 m (got " + travelled.ToString("0.0") + " m)");
            Assert.Greater(bootstrap.Bike.Telemetry.SpeedMs, Units.KmhToMs(60f) - 2f, "the bike did not slow down");
            Assert.IsFalse(bootstrap.Bike.IsCrashed, "no crash on a straight launch");
            Assert.Less(Mathf.Abs(bootstrap.Bike.Telemetry.LeanDeg), 15f, "upright");
            Assert.IsTrue(bootstrap.Director.IsRunning, "run still going");
            Assert.Greater(bootstrap.Director.DistanceM, 30f, "the run director counted the distance");
            Assert.IsNotNull(bootstrap.Hud.Root, "HUD root exists");
            Assert.IsTrue(bootstrap.Hud.IsBuilt, "HUD built its elements");
            Assert.IsNotNull(bootstrap.Tracker, "player tracker exists");
            Assert.IsTrue(bootstrap.Tracker.HasPlayer && bootstrap.Tracker.HasRoad, "tracker resolved its services");
            Assert.Greater(bootstrap.Road.EndDistance, endSample.DistanceAlong + 500f, "road streamed ahead of the player");
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator MinimalBootstrap_BuildsBikeAndRoadOnly_AndRollsAtTheStartSpeed()
        {
            SpawnBootstrap(camera: false, ui: false, crash: false, wheelie: false, police: false);
            yield return null;
            Assert.IsNull(bootstrap.RiderCam);
            Assert.IsNull(bootstrap.Hud);
            Assert.IsNull(bootstrap.Crash);
            Assert.IsNull(bootstrap.Wheelie);
            Assert.IsNull(bootstrap.Police);
            Assert.IsNotNull(bootstrap.Bike);
            Assert.IsNotNull(bootstrap.Director);
            float v0 = bootstrap.Bike.Telemetry.SpeedMs;
            Assert.Less(Mathf.Abs(v0 - Units.KmhToMs(60f)), 2f, "spawned rolling at 60 km/h");

            var input = new ScriptedInputSource();
            bootstrap.Bike.SetInputSource(input);
            yield return BikeTestRig.SimulateSeconds(1f, _ =>
            {
                input.Next = new RiderInput { Throttle = 0.3f, Steer = BikeTestRig.BalanceSteer(bootstrap.Bike.Telemetry) };
                return true;
            });
            Assert.Greater(bootstrap.Bike.Telemetry.SpeedMs, 5f, "still rolling");
            Assert.IsFalse(bootstrap.Bike.IsCrashed);
            LogAssert.NoUnexpectedReceived();
        }
    }
}
