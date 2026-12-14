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
            uiGo = new GameObject("UiRoot");
            ui = uiGo.AddComponent<UiRoot>();
        }

        [TearDown]
        public void TearDown()
        {
            if (hudGo != null) Object.Destroy(hudGo);
            if (playerGo != null) Object.Destroy(playerGo);
            if (uiGo != null) Object.Destroy(uiGo);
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
            float t = 0f;
            while (t < 1.5f) { yield return null; t += Time.unscaledDeltaTime; }
            Assert.AreEqual(0, h.ToastCount, "toasts expired");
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
            Object.Destroy(go);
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
            Object.Destroy(go);
        }
    }
}
