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
    /// Cross-system behaviour of the scene bootstraps that only shows up once a scene has run for a few frames: the
    /// menu camera keeps orbiting a showcase bike that is built exactly once, the saved v-sync / frame cap survive a
    /// scene's Awake, and a gameplay scene without the camera subsystem still has an audio listener. Runs only inside
    /// Unity's PlayMode test runner (compile-checked outside it).
    /// </summary>
    public class SceneBootstrapIntegrationTests
    {
        readonly List<GameObject> before = new List<GameObject>();
        GameObject bootstrapGo;
        SaveSystem save;
        string savePath;
        int savedVSync, savedFrameRate, savedQuality;

        [SetUp]
        public void SetUp()
        {
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
            Time.timeScale = 1f;
            savedVSync = QualitySettings.vSyncCount;
            savedFrameRate = Application.targetFrameRate;
            savedQuality = QualitySettings.GetQualityLevel();
            before.Clear();
            before.AddRange(SceneManager.GetActiveScene().GetRootGameObjects());

            savePath = Path.Combine(Application.temporaryCachePath, "nohesi_scene_integration_test_" + Random.Range(1000, 9999) + ".json");
            var saveGo = new GameObject("SaveSystem");
            saveGo.SetActive(false);
            save = saveGo.AddComponent<SaveSystem>();
            save.loadOnAwake = false;
            save.persistAcrossScenes = false;
            save.saveOnQuit = false;
            save.saveOnPause = false;
            save.SavePath = savePath;
            saveGo.SetActive(true);
            save.Load();
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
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
            if (QualitySettings.GetQualityLevel() != savedQuality) QualitySettings.SetQualityLevel(savedQuality, true);
            QualitySettings.vSyncCount = savedVSync;
            Application.targetFrameRate = savedFrameRate;
            bootstrapGo = null; save = null;
        }

        T Spawn<T>(System.Action<T> configure) where T : BootstrapBase
        {
            bootstrapGo = new GameObject(typeof(T).Name);
            bootstrapGo.SetActive(false);
            var b = bootstrapGo.AddComponent<T>();
            configure(b);
            bootstrapGo.SetActive(true);   // Awake → Build
            return b;
        }

        [UnityTest]
        public IEnumerator MainMenu_ShowcaseBikeIsBuiltOnce_AndTheCameraKeepsOrbiting()
        {
            var menu = Spawn<MainMenuBootstrap>(m =>
            {
                m.buildCity = false;              // the floor is enough of a backdrop for the test
                m.applyDisplaySettings = false;
                m.orbitDegPerS = 30f;
            });
            Assert.IsNotNull(menu.Showcase, "showcase built");
            var builtInAwake = menu.Showcase.Bike;
            Assert.IsNotNull(builtInAwake, "the bootstrap builds the bike during Awake");
            Assert.AreSame(menu.Showcase.transform, menu.OrbitCam.target, "the camera orbits the showcase object, not the replaceable bike");

            yield return null;   // BikeShowcase.Start
            yield return null;   // a destroyed first bike would be gone by now
            Assert.IsTrue(builtInAwake != null, "the bike built in Awake was not destroyed by Start");
            Assert.AreSame(builtInAwake, menu.Showcase.Bike, "Start did not build a second bike");
            Assert.AreEqual(1, menu.Showcase.GetComponentsInChildren<MotorcycleController>(true).Length, "exactly one showcase bike exists");

            Vector3 first = menu.OrbitCam.transform.position;
            for (int i = 0; i < 20; i++) yield return null;
            Vector3 later = menu.OrbitCam.transform.position;
            Assert.IsTrue(menu.OrbitCam.target != null, "the orbit target is still alive");
            Assert.Greater(Vector3.Distance(first, later), 0.01f, "the menu camera is still orbiting after the first frames");
            Vector3 toBike = menu.Showcase.transform.position - later;
            toBike.y = 0f;
            Assert.AreEqual(menu.orbitRadiusM, toBike.magnitude, 0.2f, "at the orbit radius from the bike");

            // A rebuild (selection change) replaces the bike; the camera target survives it.
            menu.Showcase.Rebuild();
            yield return null;
            yield return null;
            Assert.IsTrue(menu.OrbitCam.target != null, "the orbit target survives a rebuild of the bike");
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator SavedVSyncAndFrameCap_SurviveASceneBootstrap()
        {
            save.Data.settings.vsync = false;
            save.Data.settings.targetFrameRate = 60;
            QualitySettings.vSyncCount = 1;
            Application.targetFrameRate = -1;

            var menu = Spawn<MainMenuBootstrap>(m => { m.buildCity = false; m.showBike = false; });
            Assert.AreSame(save, menu.Save, "the bootstrap uses the existing save");
            Assert.AreEqual(0, QualitySettings.vSyncCount, "saved v-sync choice applied by the scene bootstrap");
            Assert.AreEqual(60, Application.targetFrameRate, "saved frame cap applied by the scene bootstrap");
            yield return null;
            yield return null;
            Assert.AreEqual(0, QualitySettings.vSyncCount, "and still in force after the first frames");
            Assert.AreEqual(60, Application.targetFrameRate);
        }

        [UnityTest]
        public IEnumerator Gameplay_WithoutTheCameraSubsystem_StillHasAnAudioListener()
        {
            var game = Spawn<GameplayBootstrap>(g =>
            {
                g.seed = 4242;
                g.applyDisplaySettings = false;
                g.enableCamera = false;
                g.enableAudio = true;
                g.enableTraffic = false;
                g.enableCity = false;
                g.enableRainEffects = false;
                g.enablePolice = false;
                g.enableDifficultyApplier = false;
                g.enableUi = false;
                g.enableDamageVisual = false;
                g.bikeVisuals = false;
                g.forceWeather = true;
                g.forcedWeather = WeatherKind.Clear;
                g.forceTimeOfDay = true;
                g.forcedTimeOfDay = TimeOfDayPreset.Day;
                g.autoWeather = false;
            });
            yield return null;
            Assert.IsNotNull(game.Audio, "audio rig built");
            Assert.IsNotNull(game.Listener, "the bootstrap settled a listener");
            Assert.AreSame(game.Bike.gameObject, game.Listener.gameObject, "without a camera the listener rides on the bike");
            Assert.AreEqual(1, Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Length, "exactly one listener in the scene");
        }

        [UnityTest]
        public IEnumerator Gameplay_TrafficUsesTheRoadsTaperLength()
        {
            var game = Spawn<GameplayBootstrap>(g =>
            {
                g.seed = 4242;
                g.applyDisplaySettings = false;
                g.enableCamera = false;
                g.enableAudio = false;
                g.enableTraffic = true;
                g.prewarmVehicles = 0;
                g.enableCity = false;
                g.enableRainEffects = false;
                g.enablePolice = false;
                g.enableDifficultyApplier = false;
                g.enableUi = false;
                g.enableDamageVisual = false;
                g.bikeVisuals = false;
                g.forceWeather = true;
                g.forcedWeather = WeatherKind.Clear;
                g.autoWeather = false;
                g.startRunAutomatically = false;
            });
            yield return null;
            Assert.IsNotNull(game.Traffic, "traffic built");
            Assert.AreEqual(game.Road.taperLengthM, game.Traffic.laneDropTaperM, 1e-6f, "traffic's lane-drop taper is the road's taper length");
        }
    }
}
