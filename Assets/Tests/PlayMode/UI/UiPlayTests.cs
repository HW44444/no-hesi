using System.Collections;
using NoHesi.Core;
using NoHesi.Core.UI;
using NoHesi.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.UI
{
    /// <summary>
    /// UI Toolkit scenarios of the UI area: the runtime document, the HUD bound to a stub bike, the wheelie
    /// gauge, toasts and the pause overlay. Executed inside Unity's PlayMode runner; compile-checked here.
    /// Every object is created in code and destroyed in teardown.
    /// </summary>
    public class UiPlayTests
    {
        GameObject uiGo, playerGo, hudGo;
        UiRoot ui;
        HudTestPlayer player;
        HudController hud;

        [SetUp]
        public void SetUp()
        {
            GameServices.Clear();
            RunEvents.ClearAll();
            if (UiRoot.Current != null) Object.DestroyImmediate(UiRoot.Current.gameObject);     // left by another fixture
            uiGo = new GameObject("UiRoot");
            ui = uiGo.AddComponent<UiRoot>();
        }

        [TearDown]
        public void TearDown()
        {
            // DestroyImmediate: the framework runs the next SetUp in this same frame, and a UiRoot that is only marked for
            // destruction is still UiRoot.Current, so the next test's root would destroy itself.
            if (hudGo != null) Object.DestroyImmediate(hudGo);
            if (playerGo != null) Object.DestroyImmediate(playerGo);
            if (uiGo != null) Object.DestroyImmediate(uiGo);
            if (UiRoot.Current != null) Object.DestroyImmediate(UiRoot.Current.gameObject);
            hudGo = null; playerGo = null; uiGo = null; hud = null; player = null; ui = null;
            Time.timeScale = 1f;
            GameServices.Clear();
            RunEvents.ClearAll();
        }

        void SpawnPlayer(float speedMs)
        {
            playerGo = new GameObject("Player");
            player = playerGo.AddComponent<HudTestPlayer>();
            player.telemetry.SpeedMs = speedMs;
            player.telemetry.Gear = 3;
            player.telemetry.Rpm = 8000f;
            GameServices.Register<IPlayerMotorcycle>(player);
        }

        HudController SpawnHud()
        {
            hudGo = new GameObject("HUD");
            hud = hudGo.AddComponent<HudController>();
            return hud;
        }

        [UnityTest]
        public IEnumerator UiRoot_CreatesDocumentWithRootElement()
        {
            yield return null;
            Assert.IsNotNull(ui.Document, "UIDocument created");
            Assert.IsNotNull(ui.Panel, "PanelSettings created in code");
            Assert.AreEqual(UnityEngine.UIElements.PanelScaleMode.ScaleWithScreenSize, ui.Panel.scaleMode);
            Assert.AreEqual(new Vector2Int(1920, 1080), ui.Panel.referenceResolution);
            Assert.AreEqual(0.5f, ui.Panel.match, 1e-4f);
            Assert.IsTrue(ui.IsReady, "root visual element exists");
            Assert.IsNotNull(ui.HudLayer); Assert.IsNotNull(ui.MenuLayer); Assert.IsNotNull(ui.ToastLayer);
            Assert.AreSame(ui.Root, ui.HudLayer.parent);
            Assert.AreSame(ui, UiRoot.Current);
            Assert.AreSame(ui, UiRoot.EnsureExists(), "EnsureExists returns the existing root");
        }

        [UnityTest]
        public IEnumerator Hud_ShowsSpeed100_ForKmh()
        {
            SpawnPlayer(100f / 3.6f);
            var h = SpawnHud();
            h.Bind(player);
            h.SetUnits(SpeedUnit.Kmh);
            yield return null;
            Assert.IsTrue(h.IsBuilt, "HUD built its elements");
            for (int i = 0; i < 10; i++) yield return null;   // > one 30 Hz text tick
            Assert.AreEqual("100", h.SpeedText);
            Assert.AreEqual("3", h.GearText);
            Assert.IsNotNull(h.Root.panel, "HUD is attached to the live panel");
            Assert.AreEqual(1f, h.Tachometer.RedlineFraction * GaugeMath.DialMaxRpm(player.spec.redlineRpm) / player.spec.redlineRpm, 1e-3f);

            h.SetUnits(SpeedUnit.Mph);
            h.ForceTextRefresh();
            Assert.AreEqual("62", h.SpeedText);
        }

        [UnityTest]
        public IEnumerator Hud_WheelieGauge_FadesInWhileActiveAndDescribesBalance()
        {
            SpawnPlayer(20f);
            var h = SpawnHud();
            h.Bind(player);
            yield return null;
            Assert.AreEqual(0f, h.WheelieGaugeAlpha, 1e-4f);
            player.telemetry.WheelieActive = true;
            player.telemetry.BalancePointDeg = 48f;
            player.telemetry.BalanceMarginDeg = 6f;     // pitch 42° → 0.875 → caution zone
            player.telemetry.PitchDeg = 42f;
            float t = 0f;
            while (t < 0.5f) { yield return null; t += Time.unscaledDeltaTime; }
            Assert.AreEqual(1f, h.WheelieGaugeAlpha, 1e-3f, "gauge fully visible after fade-in");
            Assert.AreEqual(WheelieGaugeMath.Marker01(0.875f), h.WheelieGauge.Marker01, 1e-3f);
            Assert.Greater(h.WheelieGauge.ColorBlend, 0.99f);
            Assert.Less(h.WheelieGauge.ColorBlend, 2f);
            // The gauge never writes back into the telemetry.
            Assert.AreEqual(42f, player.telemetry.PitchDeg, 1e-6f);
            Assert.AreEqual(6f, player.telemetry.BalanceMarginDeg, 1e-6f);
            player.telemetry.WheelieActive = false;
            t = 0f;
            while (t < 1.2f) { yield return null; t += Time.unscaledDeltaTime; }
            Assert.AreEqual(0f, h.WheelieGaugeAlpha, 1e-3f, "gauge faded out after touchdown");
        }

        [UnityTest]
        public IEnumerator Hud_ToastsAppearAndExpire()
        {
            SpawnPlayer(0f);
            var h = SpawnHud();
            h.toastHoldS = 0.2f; h.toastFadeS = 0.2f;
            yield return null;
            RunEvents.RaiseNotification("RIDE");
            RunEvents.RaiseNearMiss(new NearMissInfo { Reward = 40 });
            yield return null;
            Assert.AreEqual(2, h.ToastCount);
            Assert.AreEqual(1, h.RewardCount, "the near miss is a reward popup by the money, the notification a centre toast");
            float t = 0f;
            while (t < 1.5f) { yield return null; t += Time.unscaledDeltaTime; }
            Assert.AreEqual(0, h.ToastCount, "toasts expired");
        }

        [UnityTest]
        public IEnumerator Hud_MinimalSetting_KeepsOnlySpeedPoliceAndWheelie_Live()
        {
            var save = RegisterSave();
            SpawnPlayer(30f);
            var h = SpawnHud();
            yield return null;
            Assert.AreEqual(UnityEngine.UIElements.DisplayStyle.Flex, h.Tachometer.style.display.value);
            save.data.settings.minimalHud = true;                 // switched on in the pause menu
            h.ForceTextRefresh();
            Assert.IsTrue(h.minimalHud);
            Assert.AreEqual(UnityEngine.UIElements.DisplayStyle.None, h.Tachometer.style.display.value);
            Assert.AreEqual("108", h.SpeedText, "the speed stays");
            save.data.settings.minimalHud = false;
            h.ForceTextRefresh();
            Assert.AreEqual(UnityEngine.UIElements.DisplayStyle.Flex, h.Tachometer.style.display.value);
            h.SetMinimalHud(true);
            h.ForceTextRefresh();
            Assert.IsTrue(h.minimalHud, "set from code: the save is no longer asked");
        }

        [UnityTest]
        public IEnumerator Hud_SurvivesWithoutAnyServices()
        {
            var h = SpawnHud();
            for (int i = 0; i < 5; i++) yield return null;
            Assert.IsTrue(h.IsBuilt);
            Assert.AreEqual("0", h.SpeedText);
            Assert.AreEqual("N", h.GearText);
        }

        [UnityTest]
        public IEnumerator PauseMenu_ShowsOnPauseAndHidesOnResume_WithoutDirector()
        {
            var go = new GameObject("Pause");
            var pause = go.AddComponent<PauseMenuController>();
            pause.handleInputWithoutDirector = false;
            yield return null;
            pause.SetPaused(true);
            yield return null;
            Assert.IsTrue(pause.IsShown);
            Assert.AreEqual(0f, Time.timeScale, 1e-6f);
            Assert.IsNotNull(ui.Navigation.Active);
            Assert.AreEqual("pause", ui.Navigation.Active.Name);
            pause.Resume();
            yield return null;
            Assert.IsFalse(pause.IsShown);
            Assert.AreEqual(1f, Time.timeScale, 1e-6f);
            Assert.IsNull(ui.Navigation.Active);
            Object.DestroyImmediate(go);
        }

        [UnityTest]
        public IEnumerator RunSummary_ShowsAfterRunEnded()
        {
            var go = new GameObject("Summary");
            var summary = go.AddComponent<RunSummaryController>();
            summary.showDelayS = 0.05f;
            yield return null;
            RunEvents.RaiseRunEnded(new RunSummary { endReason = RunEndReason.Crashed, crashCause = CrashCause.LoopOut, distanceM = 12400f, moneyTotal = 3995, moneyDistance = 1364, IsNewBestDistance = true });
            float t = 0f;
            while (t < 0.5f) { yield return null; t += Time.unscaledDeltaTime; }
            Assert.IsTrue(summary.IsShown);
            Assert.AreEqual(3995, summary.Current.moneyTotal);
            Assert.AreEqual("summary", ui.Navigation.Active.Name);
            summary.Hide();
            yield return null;
            Assert.IsFalse(summary.IsShown);
            Object.DestroyImmediate(go);
        }
            // ------------------------------------------------------------------ menus (design §13.2)

        MemorySaveService RegisterSave(long money = 0)
        {
            var save = new MemorySaveService();
            save.data.money = money;
            GameServices.Register<ISaveService>(save);
            return save;
        }

        static void Press(UnityEngine.UIElements.VisualElement button) => ((System.Action)button.userData)();

        [UnityTest]
        public IEnumerator MainMenu_OffersGarageAndStats_AndOpensThemAsOverlays()
        {
            var save = RegisterSave(50000);
            save.data.ownedBikeIds.Add(BikeCatalog.Kestrel650);
            save.data.stats.runs = 7; save.data.stats.bestDistanceM = 12400f;
            save.data.lastRun = new LastRunData { seed = 5, distanceM = 800f, money = 120, cause = "quit" };
            var go = new GameObject("Menu");
            var menu = go.AddComponent<MainMenuController>();
            yield return null;
            Assert.IsTrue(menu.IsBuilt);
            Assert.AreEqual("main-menu", ui.Navigation.Active.Name);
            Assert.AreEqual(6, ui.Navigation.Active.Items.Count, "Ride, Garage, Shop, Stats, Settings, Quit");
            Assert.AreEqual("Garage", ((UnityEngine.UIElements.Button)ui.Navigation.Active.Items[1]).text);
            Assert.AreEqual("Stats", ((UnityEngine.UIElements.Button)ui.Navigation.Active.Items[3]).text);

            menu.OpenGarage();
            yield return null;
            var garage = go.GetComponent<GarageController>();
            Assert.IsNotNull(garage);
            Assert.IsTrue(garage.IsVisible);
            Assert.AreEqual("garage", ui.Navigation.Active.Name);
            Assert.AreEqual(2, garage.OwnedBikes.Count, "the carousel holds the owned bikes");
            Assert.AreEqual(BikeCatalog.StarterBikeId, garage.FocusedBikeId, "opens on the selected bike");
            garage.Step(1);
            Assert.AreEqual(BikeCatalog.Kestrel650, garage.FocusedBikeId);
            garage.Step(1);
            Assert.AreEqual(BikeCatalog.StarterBikeId, garage.FocusedBikeId, "the carousel wraps");
            garage.Focus(BikeCatalog.Kestrel650);
            // The Select button of the focused bike selects it for the next run.
            UnityEngine.UIElements.Button select = null;
            foreach (var item in ui.Navigation.Active.Items) if (item is UnityEngine.UIElements.Button b && b.text == "Select") select = b;
            Assert.IsNotNull(select, "an unselected owned bike offers Select");
            Press(select);
            Assert.AreEqual(BikeCatalog.Kestrel650, save.data.selectedBikeId);
            // The next-run assist toggles write the saved settings.
            UnityEngine.UIElements.Toggle firstToggle = null;
            foreach (var item in ui.Navigation.Active.Items) if (firstToggle == null && item is UnityEngine.UIElements.Toggle t) firstToggle = t;
            Assert.IsNotNull(firstToggle);
            Assert.IsTrue(save.data.settings.autoGearbox);
            firstToggle.value = false;
            Assert.IsFalse(save.data.settings.autoGearbox, "automatic gearbox toggled for the next run");
            ui.Navigation.Active.OnCancel();
            yield return null;
            Assert.IsFalse(garage.IsVisible);
            Assert.AreEqual("main-menu", ui.Navigation.Active.Name);
            Assert.Greater(save.saves, 0, "closing the garage writes the save");

            menu.OpenStats();
            yield return null;
            var stats = go.GetComponent<StatsController>();
            Assert.IsTrue(stats.IsVisible);
            Assert.AreEqual("stats", ui.Navigation.Active.Name);
            Assert.GreaterOrEqual(stats.RowCount, 16, "bests, lifetime totals and the last run");
            Assert.AreEqual("Quit to the menu", StatsController.CauseLabel("quit"));
            ui.Navigation.Active.OnCancel();
            yield return null;
            Assert.IsFalse(stats.IsVisible);
            Object.DestroyImmediate(go);
        }

        [UnityTest]
        public IEnumerator Shop_BuyingABikeNeedsASecondPress_AndListsTheComparison()
        {
            var save = RegisterSave(200000);
            var go = new GameObject("Shop");
            var shop = go.AddComponent<ShopController>();
            shop.menuSceneName = "";
            yield return null;
            Assert.IsTrue(shop.IsVisible);
            Assert.AreEqual(ShopController.Tab.Motorcycles, shop.CurrentTab);
            // After the tab buttons and Back the items follow the roster: the owned starter bike's Select, the Kestrel's Buy, ...
            int first = shop.HeaderItemCount;
            Assert.AreEqual(4, first, "three tabs and Back lead the focus group");
            var buy = (UnityEngine.UIElements.Button)ui.Navigation.Active.Items[first + 1];
            Assert.AreEqual("Buy", buy.text);
            Assert.AreSame(buy, ui.Navigation.Highlighted(ui.Navigation.Active), "opens on the first usable content control (the starter's Selected button is disabled)");
            Press(buy);
            Assert.IsFalse(save.data.OwnsBike(BikeCatalog.Kestrel650), "one press does not spend the money");
            Assert.AreEqual(200000, save.data.money);
            StringAssert.StartsWith("Confirm", buy.text);
            // Pressing another bike's Buy moves the confirmation there.
            var buy2 = (UnityEngine.UIElements.Button)ui.Navigation.Active.Items[first + 2];
            Press(buy2);
            Assert.AreEqual("Buy", buy.text);
            StringAssert.StartsWith("Confirm", buy2.text);
            Press(buy2);
            Assert.IsTrue(save.data.OwnsBike(BikeCatalog.Strada900), "the second press buys");
            Assert.Less(save.data.money, 200000);
            yield return null;

            // An armed confirmation lapses back to Buy.
            shop.confirmTimeoutS = 0.5f;
            buy = (UnityEngine.UIElements.Button)ui.Navigation.Active.Items[first + 1];
            Press(buy);
            StringAssert.StartsWith("Confirm", buy.text);
            float t = 0f;
            while (t < 1f) { yield return null; t += Time.unscaledDeltaTime; }
            Assert.AreEqual("Buy", buy.text);
            Assert.IsFalse(save.data.OwnsBike(BikeCatalog.Kestrel650));
            Object.DestroyImmediate(go);
        }

        [UnityTest]
        public IEnumerator Settings_ListsAssistsGraphicsAudioAndRebinding_AndCaptureSuspendsNavigation()
        {
            var save = RegisterSave();
            var go = new GameObject("Settings");
            var settings = go.AddComponent<SettingsController>();
            yield return null;
            settings.Show();
            yield return null;
            Assert.IsTrue(settings.IsVisible);
            var items = ui.Navigation.Active.Items;
            int toggles = 0, sliders = 0, buttons = 0;
            foreach (var item in items)
            {
                if (item is UnityEngine.UIElements.Toggle) toggles++;
                else if (item is UnityEngine.UIElements.Slider) sliders++;
                else if (item is UnityEngine.UIElements.Button) buttons++;
            }
            Assert.GreaterOrEqual(toggles, 11, "assists, chill, minimap, fullscreen, vsync, motion blur, invert");
            Assert.GreaterOrEqual(sliders, 7, "six volumes and the steer sensitivity");
            Assert.GreaterOrEqual(buttons, 6 + 16 + 12, "cycle rows, a keyboard binding per action and the gamepad bindings");

            // A slider and a toggle carry explicit geometry for their parts, with or without the theme.
            UnityEngine.UIElements.Slider slider = null;
            foreach (var item in items) if (slider == null && item is UnityEngine.UIElements.Slider s) slider = s;
            var dragger = UnityEngine.UIElements.UQueryExtensions.Q(slider, className: UnityEngine.UIElements.BaseSlider<float>.draggerUssClassName);
            Assert.IsNotNull(dragger);
            Assert.Greater(dragger.style.width.value.value, 4f, "the dragger has a real size");

            // Selecting a keyboard binding starts a capture: navigation is suspended until it ends.
            UnityEngine.UIElements.Button binding = null;
            foreach (var item in items) if (binding == null && item is UnityEngine.UIElements.Button b && b.text == "W") binding = b;
            Assert.IsNotNull(binding, "the throttle key is listed");
            Press(binding);
            Assert.IsTrue(settings.IsCapturing);
            Assert.IsTrue(ui.Navigation.Suspended);
            StringAssert.StartsWith("Press a key", binding.text);
            settings.Hide();
            Assert.IsFalse(settings.IsCapturing);
            Assert.IsFalse(ui.Navigation.Suspended);
            Assert.Greater(save.saves, 0);
            Object.DestroyImmediate(go);
        }

        [UnityTest]
        public IEnumerator Hud_UnitsToggle_FlipsTheSavedUnit()
        {
            var save = RegisterSave();
            SpawnPlayer(27.78f);
            var h = SpawnHud();
            h.Bind(player);
            yield return null;
            h.ForceTextRefresh();
            Assert.AreEqual(SpeedUnit.Kmh, h.DisplayUnit);
            Assert.AreEqual("100", h.SpeedText);
            // During a run the setting flips at once but the file write waits: no disk hitch at speed.
            var clock = new StubRunClock { IsRunning = true };
            h.BindRunClock(clock);
            h.ToggleUnits();
            Assert.AreEqual(SpeedUnit.Mph, save.data.settings.speedUnit, "stored in the save data");
            Assert.AreEqual(SpeedUnit.Mph, h.DisplayUnit);
            Assert.AreEqual("62", h.SpeedText);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(0, save.saves, "not written while the run is being ridden");
            Assert.IsTrue(h.HasUnsavedSettings);
            clock.IsRunning = false;
            yield return null; yield return null;
            Assert.AreEqual(1, save.saves, "written once the run is over");
            Assert.IsFalse(h.HasUnsavedSettings);
            // Paused counts as not riding.
            clock.IsRunning = true;
            h.ToggleUnits();
            Assert.AreEqual(SpeedUnit.Kmh, save.data.settings.speedUnit);
            yield return null;
            Assert.AreEqual(1, save.saves);
            Time.timeScale = 0f;
            yield return null; yield return null;
            Assert.AreEqual(2, save.saves, "written while paused");
            Time.timeScale = 1f;
            // And a HUD that goes away never loses the change.
            h.ToggleUnits();
            hudGo.SetActive(false);
            Assert.AreEqual(3, save.saves);
        }
    }
}
