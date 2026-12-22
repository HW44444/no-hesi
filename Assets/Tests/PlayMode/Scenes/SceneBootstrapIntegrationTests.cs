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
        float savedVolume;

        [SetUp]
        public void SetUp()
        {
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
            Time.timeScale = 1f;
            savedVSync = QualitySettings.vSyncCount;
            savedFrameRate = Application.targetFrameRate;
            savedQuality = QualitySettings.GetQualityLevel();
            savedVolume = AudioListener.volume;
            SceneTestUtil.Snapshot(before);
            save = SceneTestUtil.CreateTempSave("nohesi_scene_integration_test_", out savePath, true);
        }

        [TearDown]
        public void TearDown()
        {
            SceneTestUtil.DestroyScene(bootstrapGo, before, save, savePath);
            if (QualitySettings.GetQualityLevel() != savedQuality) QualitySettings.SetQualityLevel(savedQuality, true);
            QualitySettings.vSyncCount = savedVSync;
            Application.targetFrameRate = savedFrameRate;
            AudioListener.volume = savedVolume;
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

        // ------------------------------------------------------------------ boot

        [UnityTest]
        public IEnumerator Boot_AppliesTheSavedPlan_AndStaysPutWhenAskedTo()
        {
            save.Data.settings.vsync = false;
            save.Data.settings.targetFrameRate = 72;
            save.Data.settings.masterVolume = 0.35f;
            QualitySettings.vSyncCount = 1;
            Application.targetFrameRate = -1;
            AudioListener.volume = 1f;

            var boot = Spawn<BootBootstrap>(b =>
            {
                b.loadNextScene = false;      // the test scene is not the build's scene list
                b.warmAudioClips = false;     // synthesising every clip is the audio area's test
            });
            Assert.AreSame(save, boot.Save, "the boot scene uses the existing save");
            Assert.IsTrue(save.IsLoaded);
            Assert.AreEqual(0, boot.AppliedPlan.VSyncCount);
            Assert.AreEqual(72, boot.AppliedPlan.TargetFrameRate);
            Assert.AreEqual(0, QualitySettings.vSyncCount, "saved v-sync applied");
            Assert.AreEqual(72, Application.targetFrameRate, "saved frame cap applied");
            Assert.AreEqual(0.35f, AudioListener.volume, 1e-4f, "saved master volume applied");
            Assert.IsNotNull(Camera.main, "the splash camera exists");
            for (int i = 0; i < 5; i++) yield return null;
            Assert.IsFalse(boot.HasLoadedNextScene, "no scene change with loadNextScene off");
            Assert.AreEqual(72, Application.targetFrameRate, "still in force after the first frames");
        }

        // ------------------------------------------------------------------ shop

        static Renderer HelmetOf(RiderRagdoll rider)
        {
            var helmet = rider.Head.Find("Helmet");
            return helmet != null ? helmet.GetComponent<Renderer>() : null;
        }

        [UnityTest]
        public IEnumerator Shop_RegistersItsService_AndShowsEquippedGearOnTheRider()
        {
            save.Data.money = 1000000L;
            var shop = Spawn<ShopBootstrap>(b => b.applyDisplaySettings = false);
            Assert.IsNotNull(shop.Service, "shop service created");
            Assert.AreSame(shop.Service, GameServices.Get<ShopService>(), "and registered for the UI");
            Assert.IsNotNull(shop.Shop, "shop screen built");
            Assert.IsNotNull(shop.Showcase.Bike, "the selected bike is on the floor");
            yield return null;
            yield return null;

            var rider = shop.Showcase.Rider;
            Assert.IsNotNull(rider, "the rider sits on the showcase bike");
            Assert.IsTrue(rider.IsMounted, "mounted (kinematic, posed)");
            Assert.IsTrue(rider.transform.IsChildOf(shop.Showcase.Bike.transform), "on this bike");
            var helmetRenderer = HelmetOf(rider);
            Assert.IsNotNull(helmetRenderer, "helmet visual");

            // Pick a helmet that is not the equipped one and has a different colour.
            string equipped = save.Data.GetEquipped(GearSlot.Helmet);
            var current = GearCatalog.Get(equipped) ?? GearCatalog.Get(GearCatalog.DefaultFor(GearSlot.Helmet));
            var helmets = new List<GearItem>();
            GearCatalog.GetBySlot(GearSlot.Helmet, helmets);
            GearItem other = null;
            foreach (var h in helmets) if (h.id != current.id && h.colorHex != current.colorHex) { other = h; break; }
            Assert.IsNotNull(other, "the catalogue has a second helmet colour");
            Assert.IsTrue(ColorUtility.TryParseHtmlString(other.colorHex, out var otherColor));
            Assert.IsTrue(ColorUtility.TryParseHtmlString(current.colorHex, out var currentColor));
            var before = helmetRenderer.sharedMaterial;
            Assert.AreSame(PrimitiveFactory.Lit(currentColor, 0.8f, 0.2f), before, "the rider wears the equipped helmet");

            if (!save.Data.OwnsGear(other.id)) Assert.AreEqual(PurchaseResult.Success, shop.Service.BuyGear(other.id), "bought " + other.name);
            if (save.Data.GetEquipped(GearSlot.Helmet) != other.id) Assert.AreEqual(PurchaseResult.Success, shop.Service.EquipGear(other.id), "equipped " + other.name);
            yield return null;
            yield return null;
            Assert.AreSame(rider, shop.Showcase.Rider, "the rider is recoloured, not rebuilt");
            Assert.AreSame(PrimitiveFactory.Lit(otherColor, 0.8f, 0.2f), helmetRenderer.sharedMaterial, "the newly equipped helmet shows on the rider at once");

            // A different bike gets its own rider; the service goes away with the scene.
            shop.Showcase.Rebuild();
            yield return null;
            yield return null;
            Assert.IsNotNull(shop.Showcase.Rider);
            Assert.AreNotSame(rider, shop.Showcase.Rider);
            Assert.IsTrue(shop.Showcase.Rider.IsMounted);
            Object.DestroyImmediate(bootstrapGo);
            bootstrapGo = null;
            Assert.IsNull(GameServices.Get<ShopService>(), "unregistered when the shop scene goes");
        }

        // ------------------------------------------------------------------ free-ride conditions (design §2.2)

        GameplayBootstrap SpawnLightGameplay(System.Action<GameplayBootstrap> configure)
        {
            return Spawn<GameplayBootstrap>(g =>
            {
                g.seed = 4242;
                g.applyDisplaySettings = false;
                g.enableCamera = false;
                g.enableAudio = false;
                g.enableTraffic = false;
                g.enableCity = false;
                g.enableRainEffects = false;
                g.enablePolice = false;
                g.enableDifficultyApplier = false;
                g.enableUi = false;
                g.enableDamageVisual = false;
                g.bikeVisuals = false;
                g.autoWeather = false;
                g.startRunAutomatically = false;
                configure?.Invoke(g);
            });
        }

        [Test]
        public void RunConditionIndices_MatchTheRuntimeEnums()
        {
            Assert.AreEqual(RunConditions.TimeOfDayCount, System.Enum.GetValues(typeof(TimeOfDayPreset)).Length);
            Assert.AreEqual(RunConditions.WeatherCount, System.Enum.GetValues(typeof(WeatherKind)).Length);
            for (int i = 0; i < RunConditions.TimeOfDayCount; i++) Assert.AreEqual(((TimeOfDayPreset)i).ToString(), RunConditions.TimeOfDayLabel(i));
            for (int i = 0; i < RunConditions.WeatherCount; i++) Assert.AreEqual(((WeatherKind)i).ToString(), RunConditions.WeatherLabel(i));
        }

        [UnityTest]
        public IEnumerator Gameplay_StartsWithTheConditionsThePlayerPicked()
        {
            save.Data.settings.startTimeOfDay = (int)TimeOfDayPreset.Night;
            save.Data.settings.startWeather = (int)WeatherKind.Rain;
            var game = SpawnLightGameplay(null);
            yield return null;
            Assert.AreEqual(TimeOfDayPreset.Night, game.ResolvedTimeOfDay, "free ride: the chosen time of day");
            Assert.AreEqual(WeatherKind.Rain, game.ResolvedWeather, "free ride: the chosen weather");
            Assert.IsTrue(game.FreeRideConditions);
            Assert.AreEqual(WeatherKind.Rain, game.Weather.Kind, "the weather system starts in it");
        }

        /// <summary>Removes the scene a test built and keeps the save, as a scene change would.</summary>
        void LeaveScene()
        {
            SceneTestUtil.DestroyBuilt(bootstrapGo, before, save);
            bootstrapGo = null;
        }

        [UnityTest]
        public IEnumerator Gameplay_RollsTheConditions_InCareer_AndTheRollDoesNotDependOnOverrides()
        {
            // Career (nothing chosen): the seeded, weighted roll with the bootstrap's default weights.
            var probeGo = new GameObject("GameplayBootstrap (defaults)");
            probeGo.SetActive(false);   // never awake: only its field initialisers are read
            var probe = probeGo.AddComponent<GameplayBootstrap>();
            var roller = new SeededRoller(4242);
            int rolledTime = roller.Pick(probe.timeOfDayWeights);
            int rolledWeather = roller.Pick(probe.weatherWeights);
            Object.DestroyImmediate(probeGo);

            var game = SpawnLightGameplay(null);
            yield return null;
            Assert.AreEqual((TimeOfDayPreset)rolledTime, game.ResolvedTimeOfDay);
            Assert.AreEqual((WeatherKind)rolledWeather, game.ResolvedWeather);
            Assert.IsFalse(game.FreeRideConditions);
            float rainStrength = game.ResolvedRainStrength;
            LeaveScene();
            yield return null;

            // One condition chosen: the other is still the same roll, and so is the rain strength.
            int chosenTime = (rolledTime + 1) % RunConditions.TimeOfDayCount;
            save.Data.settings.startTimeOfDay = chosenTime;
            var second = SpawnLightGameplay(null);
            yield return null;
            Assert.AreSame(save, second.Save);
            Assert.AreEqual((TimeOfDayPreset)chosenTime, second.ResolvedTimeOfDay);
            Assert.AreEqual((WeatherKind)rolledWeather, second.ResolvedWeather, "the weather roll is unchanged by the time-of-day choice");
            Assert.AreEqual(rainStrength, second.ResolvedRainStrength, 1e-6f);
            Assert.IsTrue(second.FreeRideConditions);
            LeaveScene();
            yield return null;

            // The Inspector override beats the player's choice (debugging, tests), and the choice can be ignored altogether.
            var forcedTime = (TimeOfDayPreset)((chosenTime + 1) % RunConditions.TimeOfDayCount);
            var third = SpawnLightGameplay(g => { g.forceTimeOfDay = true; g.forcedTimeOfDay = forcedTime; });
            Assert.AreEqual(forcedTime, third.ResolvedTimeOfDay);
            Assert.IsFalse(third.FreeRideConditions, "the only chosen condition was overridden");
            LeaveScene();
            yield return null;
            var fourth = SpawnLightGameplay(g => g.usePlayerConditions = false);
            Assert.AreEqual((TimeOfDayPreset)rolledTime, fourth.ResolvedTimeOfDay, "career roll with the player's choice switched off");
        }

        // ------------------------------------------------------------------ motion blur binding

        [UnityTest]
        public IEnumerator MotionBlur_WithoutADrivenVolume_TheSpeedLinesTakeOver()
        {
            save.Data.settings.motionBlur = true;
            save.Data.settings.graphicsTier = GraphicsTier.Medium;

            // Binding switched off in the bootstrap: the driver must emit speed lines although the setting says "blur on".
            var game = SpawnLightGameplay(g => { g.enableCamera = true; g.enableMotionBlurVolume = false; });
            yield return null;
            var driver = game.RiderCam.GetComponent<MotionBlurDriver>();
            Assert.IsNotNull(driver);
            Assert.IsNull(game.MotionBlurBinder);
            Assert.IsTrue(driver.speedLinesAlways, "no volume, so the speed lines are the speed effect");
            LeaveScene();
            yield return null;

            // Binding on: bound to a URP volume inside Unity with URP, or (without URP) standing down in favour of the lines.
            var second = SpawnLightGameplay(g => { g.enableCamera = true; g.enableMotionBlurVolume = true; });
            for (int i = 0; i < 3; i++) yield return null;
            var binder = second.MotionBlurBinder;
            var secondDriver = second.RiderCam.GetComponent<MotionBlurDriver>();
            Assert.IsNotNull(binder);
            if (!binder.IsBound)
            {
                Assert.IsTrue(binder.SpeedLinesForced, "without URP the binder hands over to the speed lines");
                Assert.IsTrue(secondDriver.speedLinesAlways);
                yield break;
            }
            Assert.IsFalse(binder.SpeedLinesForced, "a driven volume leaves the driver's fallback rule alone");
            Assert.IsFalse(secondDriver.speedLinesAlways);
            Assert.IsTrue(MotionBlurDriver.BlurEnabled, "blur allowed on Medium with the setting on");
            Assert.IsTrue(binder.PostProcessingOn, "post-processing runs while blur is allowed");

            // Setting off (or the Low tier): the pass is switched off, not left running with nothing to do.
            save.Data.settings.motionBlur = false;
            for (int i = 0; i < 3; i++) yield return null;
            Assert.IsFalse(MotionBlurDriver.BlurEnabled);
            Assert.IsFalse(binder.PostProcessingOn, "no post-processing pass when blur is not allowed");
            Assert.AreEqual(0f, binder.AppliedIntensity, 1e-6f);
            save.Data.settings.motionBlur = true;
            save.Data.settings.graphicsTier = GraphicsTier.Low;
            for (int i = 0; i < 3; i++) yield return null;
            Assert.IsFalse(binder.PostProcessingOn, "nor on the Low tier");
            save.Data.settings.graphicsTier = GraphicsTier.High;
            for (int i = 0; i < 3; i++) yield return null;
            Assert.IsTrue(binder.PostProcessingOn);

            // A disabled binder drives nothing: the lines stand in until it is enabled again.
            binder.enabled = false;
            Assert.IsTrue(binder.SpeedLinesForced);
            Assert.IsTrue(secondDriver.speedLinesAlways);
            Assert.IsFalse(binder.PostProcessingOn);
            binder.enabled = true;
            Assert.IsFalse(secondDriver.speedLinesAlways, "the driver's own setting is restored");
        }
    }
}
