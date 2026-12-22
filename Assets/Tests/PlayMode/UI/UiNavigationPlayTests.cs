using System.Collections;
using NoHesi.Core;
using NoHesi.Core.UI;
using NoHesi.Police;
using NoHesi.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace NoHesi.Tests.PlayMode.UI
{
    /// <summary>
    /// Keyboard / gamepad behaviour of the menus through the real event path (the panel's navigation events and
    /// <see cref="UiNavigation"/>'s own actions) and the HUD bindings that need a road or a run: one activation
    /// per Submit, shop tabs inside the focus group, the highlight surviving rebuilds, the input lock-out of a new
    /// screen, the upcoming strip's lane-drop side, the odometer after the run is credited, the personal-best
    /// badges, the toast column staying above the screen centre and a HUD that is disabled and enabled again.
    /// </summary>
    public class UiNavigationPlayTests
    {
        GameObject uiGo, playerGo, hudGo, screenGo;
        UiRoot ui;
        HudTestPlayer player;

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
            if (screenGo != null) Object.DestroyImmediate(screenGo);
            if (hudGo != null) Object.DestroyImmediate(hudGo);
            if (playerGo != null) Object.DestroyImmediate(playerGo);
            if (uiGo != null) Object.DestroyImmediate(uiGo);
            if (UiRoot.Current != null) Object.DestroyImmediate(UiRoot.Current.gameObject);
            screenGo = null; hudGo = null; playerGo = null; uiGo = null; ui = null; player = null;
            Time.timeScale = 1f;
            GameServices.Clear();
            RunEvents.ClearAll();
        }

        MemorySaveService RegisterSave(long money = 0)
        {
            var save = new MemorySaveService();
            save.data.money = money;
            GameServices.Register<ISaveService>(save);
            return save;
        }

        HudController SpawnHud(float speedMs)
        {
            playerGo = new GameObject("Player");
            player = playerGo.AddComponent<HudTestPlayer>();
            player.telemetry.SpeedMs = speedMs;
            player.telemetry.Gear = 3;
            player.telemetry.Rpm = 8000f;
            GameServices.Register<IPlayerMotorcycle>(player);
            hudGo = new GameObject("HUD");
            var hud = hudGo.AddComponent<HudController>();
            hud.Bind(player);
            return hud;
        }

        /// <summary>What the panel's event system sends to the focused element for Enter / gamepad A.</summary>
        static void SendPanelSubmit(VisualElement target)
        {
            using (var evt = NavigationSubmitEvent.GetPooled())
            {
                evt.target = target;
                target.SendEvent(evt);
            }
        }

        static Button FindButton(UiNavigation.FocusGroup group, string text)
        {
            foreach (var item in group.Items) if (item is Button b && b.text == text) return b;
            return null;
        }

        // ------------------------------------------------------------------ submit

        [UnityTest]
        public IEnumerator Submit_ActivatesAButtonAndAToggleExactlyOnce()
        {
            yield return null;
            int clicks = 0, changes = 0;
            var button = UiStyle.MakeButton("Go", () => clicks++);
            var toggle = UiStyle.MakeToggle("Assist", false, _ => changes++);
            ui.MenuLayer.Add(button); ui.MenuLayer.Add(toggle);
            var nav = ui.Navigation;
            var group = nav.Push("test", null);
            nav.Add(group, button); nav.Add(group, toggle);
            yield return null;
            Assert.AreSame(button, nav.Highlighted(group));
            Assert.AreSame(button, button.focusController.focusedElement, "the highlighted control has the panel focus");

            // The panel's own submit (Input Manager 'Submit' = Return / joystick button 0) must not reach the control
            // while a group is active: UiNavigation acts on the same key press itself.
            SendPanelSubmit(button);
            yield return null;
            Assert.AreEqual(0, clicks, "the built-in NavigationSubmitEvent is swallowed");
            nav.SubmitActive();
            Assert.AreEqual(1, clicks, "one press, one activation");

            nav.SetIndex(group, 1);
            Assert.AreSame(toggle, nav.Highlighted(group));
            SendPanelSubmit(toggle);
            yield return null;
            Assert.IsFalse(toggle.value, "a toggle is not flipped by the swallowed event");
            Assert.AreEqual(0, changes);
            nav.SubmitActive();
            Assert.IsTrue(toggle.value, "one press flips it once (two would leave it unchanged)");
            Assert.AreEqual(1, changes);

            // Still swallowed while navigation is suspended (rebinding capture): the focused binding button must not
            // be re-triggered by the Enter / pad A press that is being captured.
            nav.SetIndex(group, 0);
            nav.Suspended = true;
            SendPanelSubmit(button);
            yield return null;
            Assert.AreEqual(1, clicks);
            nav.Suspended = false;
            nav.Pop(group);
            button.RemoveFromHierarchy(); toggle.RemoveFromHierarchy();
        }

        [UnityTest]
        public IEnumerator Push_MovesTheHighlightOffTheOpener_AndPopRestoresIt()
        {
            yield return null;
            var opener = UiStyle.MakeButton("Open", () => { });
            var inner = UiStyle.MakeButton("Inner", () => { });
            ui.MenuLayer.Add(opener);
            var nav = ui.Navigation;
            var below = nav.Push("below", null);
            nav.Add(below, opener);
            yield return null;
            Assert.IsTrue(UiStyle.IsHighlighted(opener));

            // The overlay's controls are added before it is attached, as the screens do.
            var above = nav.Push("above", null);
            nav.Add(above, inner);
            Assert.IsFalse(UiStyle.IsHighlighted(opener), "the covered screen's button loses the highlight");
            Assert.AreNotSame(opener, opener.focusController.focusedElement, "and the panel focus");
            ui.MenuLayer.Add(inner);
            yield return null; yield return null;
            Assert.AreSame(inner, inner.focusController.focusedElement, "focus reaches the control once it is in the panel");

            nav.Pop(above);
            Assert.IsTrue(UiStyle.IsHighlighted(opener));
            Assert.AreSame(opener, opener.focusController.focusedElement);
            nav.Pop(below);
            opener.RemoveFromHierarchy(); inner.RemoveFromHierarchy();
        }

        [UnityTest]
        public IEnumerator NewGroup_IgnoresInputUntilItsLockoutHasPassed()
        {
            yield return null;
            var nav = ui.Navigation;
            var button = UiStyle.MakeButton("A", () => { });
            ui.MenuLayer.Add(button);
            var group = nav.Push("locked", null, 0, 0.3f);
            nav.Add(group, button);
            Assert.IsFalse(nav.IsArmed(group), "a screen that just opened does not accept input");
            yield return null;
            Assert.IsFalse(nav.IsArmed(group));
            float t = 0f;
            while (t < 0.6f) { yield return null; t += Time.unscaledDeltaTime; }
            Assert.IsTrue(nav.IsArmed(group), "armed after the lock-out with no key held");
            nav.Pop(group);
            button.RemoveFromHierarchy();
        }

        [UnityTest]
        public IEnumerator Highlight_SkipsDisabledItems_AndAMarkerSurvivesFocusChanges()
        {
            yield return null;
            var nav = ui.Navigation;
            var a = UiStyle.MakeButton("A", () => { });
            var b = UiStyle.MakeButton("B", () => { });
            var c = UiStyle.MakeButton("C", () => { });
            UiStyle.SetButtonEnabled(a, false);
            ui.MenuLayer.Add(a); ui.MenuLayer.Add(b); ui.MenuLayer.Add(c);
            var group = nav.Push("skip", null);
            nav.Add(group, a); nav.Add(group, b); nav.Add(group, c);
            Assert.AreSame(b, nav.Highlighted(group), "the highlight starts on the first usable item, not a disabled one");
            nav.SetIndex(group, 0);
            Assert.AreSame(b, nav.Highlighted(group), "SetIndex on a disabled item moves on to the next usable one");

            // The magenta marker (active tab, focused bike) is not wiped when the keyboard focus passes over the button.
            UiStyle.SetMarked(b, true);
            yield return null;
            nav.SetIndex(group, 2);
            Assert.AreSame(c, nav.Highlighted(group));
            yield return null;
            Assert.IsTrue(UiStyle.IsMarked(b));
            Assert.AreEqual(UiStyle.Magenta, b.style.borderLeftColor.value, "marker ring back after the focus left");
            Assert.AreEqual(UiStyle.Cyan, c.style.borderLeftColor.value, "highlight ring on the current item");
            nav.Pop(group);
            a.RemoveFromHierarchy(); b.RemoveFromHierarchy(); c.RemoveFromHierarchy();
        }

        // ------------------------------------------------------------------ shop / garage

        [UnityTest]
        public IEnumerator Shop_TabsAndBackBelongToTheFocusGroup_AndTabsSwitchFromTheKeyboardPath()
        {
            RegisterSave(200000);
            screenGo = new GameObject("Shop");
            var shop = screenGo.AddComponent<ShopController>();
            shop.menuSceneName = "";
            yield return null;
            Assert.IsTrue(shop.IsVisible, "startVisible shows the shop from Start");
            var nav = ui.Navigation;
            var group = nav.Active;
            Assert.IsNotNull(group);

            // Every button of the screen can be reached: each one is an item of the active group.
            var buttons = ui.MenuLayer.Query<Button>().ToList();
            Assert.Greater(buttons.Count, 6);
            foreach (var b in buttons) Assert.IsTrue(group.Items.Contains(b), "'" + b.text + "' is navigable");
            Assert.IsNotNull(FindButton(group, "Upgrades"));
            Assert.IsNotNull(FindButton(group, "Rider gear"));
            Assert.IsNotNull(FindButton(group, "Back"));

            // Highlight the Upgrades tab and submit, as a pad player would.
            nav.SetIndex(group, group.Items.IndexOf(FindButton(group, "Upgrades")));
            nav.SubmitActive();
            Assert.AreEqual(ShopController.Tab.Upgrades, shop.CurrentTab);
            Assert.AreSame(group, nav.Active, "the group is kept across the rebuild (no re-push, no new lock-out)");
            Assert.AreEqual("Upgrades", ((Button)nav.Highlighted(group)).text, "the highlight stays on the tab that was pressed");
            Assert.IsTrue(UiStyle.IsMarked(FindButton(group, "Upgrades")), "active tab marked");
            Assert.IsFalse(UiStyle.IsMarked(FindButton(group, "Motorcycles")));
            foreach (var b in ui.MenuLayer.Query<Button>().ToList()) Assert.IsTrue(group.Items.Contains(b), "'" + b.text + "' is navigable on the Upgrades tab");

            // The shoulder-button path.
            shop.StepTab(1);
            Assert.AreEqual(ShopController.Tab.Gear, shop.CurrentTab);
            shop.StepTab(1);
            Assert.AreEqual(ShopController.Tab.Motorcycles, shop.CurrentTab, "wraps");
            shop.StepTab(-1);
            Assert.AreEqual(ShopController.Tab.Gear, shop.CurrentTab);

            // Cancel is Back.
            nav.CancelActive();
            Assert.IsFalse(shop.IsVisible);
            Assert.IsNull(nav.Active);
        }

        [UnityTest]
        public IEnumerator Shop_BuyingAnUpgradeKeepsTheHighlightOnItsRow()
        {
            RegisterSave(500000);
            screenGo = new GameObject("Shop");
            var shop = screenGo.AddComponent<ShopController>();
            shop.menuSceneName = "";
            shop.initialTab = ShopController.Tab.Upgrades;
            yield return null;
            var nav = ui.Navigation;
            var group = nav.Active;
            int first = shop.HeaderItemCount;
            Assert.Greater(group.Items.Count, first + 3, "one Buy per upgrade track");
            int third = first + 2;
            nav.SetIndex(group, third);
            Assert.AreEqual("Buy", ((Button)nav.Highlighted(group)).text);
            nav.SubmitActive();                 // ShopService.Changed rebuilds the tab
            Assert.AreSame(group, nav.Active);
            Assert.AreEqual(third, group.Index, "the highlight is not thrown back to the top of the list");
            Assert.AreEqual("Buy", ((Button)nav.Highlighted(group)).text);
        }

        [UnityTest]
        public IEnumerator Shop_OpenedFromTheMainMenu_IsBuiltOnce()
        {
            RegisterSave(1000);
            screenGo = new GameObject("Menu");
            var menu = screenGo.AddComponent<MainMenuController>();
            menu.shopAsOverlay = true;
            yield return null;
            var nav = ui.Navigation;
            menu.OpenShop();
            var shop = screenGo.GetComponent<ShopController>();
            Assert.IsTrue(shop.IsVisible);
            var group = nav.Active;
            Assert.AreEqual(2, nav.Depth, "main menu + one shop group");
            yield return null; yield return null;   // Start of the freshly added component runs here
            Assert.AreSame(group, nav.Active, "Start did not build the overlay a second time");
            Assert.AreEqual(2, nav.Depth);
            Assert.AreEqual(1, ui.MenuLayer.Query<Label>().Where(l => l.text == "SHOP").ToList().Count, "one shop overlay");
            // Back returns to the main menu with the highlight on the button that opened the shop.
            nav.CancelActive();
            Assert.IsFalse(shop.IsVisible);
            Assert.AreEqual("main-menu", nav.Active.Name);
        }

        [UnityTest]
        public IEnumerator Garage_SteppingTwiceStepsTwice_TheHighlightStaysOnTheArrow()
        {
            var save = RegisterSave(0);
            save.data.ownedBikeIds.Add(BikeCatalog.Kestrel650);
            save.data.ownedBikeIds.Add(BikeCatalog.Strada900);
            screenGo = new GameObject("Garage");
            var garage = screenGo.AddComponent<GarageController>();
            yield return null;
            garage.Show();
            yield return null;
            var nav = ui.Navigation;
            var group = nav.Active;
            Assert.AreEqual("garage", group.Name);
            Assert.AreEqual(3, garage.OwnedBikes.Count);
            string start = garage.FocusedBikeId;

            int next = group.Items.IndexOf(FindButton(group, "►"));
            Assert.GreaterOrEqual(next, 0);
            nav.SetIndex(group, next);
            nav.SubmitActive();
            Assert.AreSame(group, nav.Active, "the group survives the rebuild");
            Assert.AreEqual("►", ((Button)nav.Highlighted(group)).text, "still on the next-bike arrow");
            string afterOne = garage.FocusedBikeId;
            Assert.AreNotEqual(start, afterOne);
            nav.SubmitActive();
            Assert.AreNotEqual(start, garage.FocusedBikeId, "a second press steps on instead of stepping back");
            Assert.AreNotEqual(afterOne, garage.FocusedBikeId);
            nav.SubmitActive();
            Assert.AreEqual(start, garage.FocusedBikeId, "three bikes: the third press wraps");

            // The chip of the bike on show carries the marker, whatever is highlighted.
            int marked = 0;
            foreach (var item in group.Items) if (UiStyle.IsMarked(item)) marked++;
            Assert.AreEqual(1, marked);
            garage.Hide();
        }

        [UnityTest]
        public IEnumerator Garage_WithOneBike_DoesNotOpenOnTheDisabledArrow()
        {
            RegisterSave(0);
            screenGo = new GameObject("Garage");
            var garage = screenGo.AddComponent<GarageController>();
            yield return null;
            garage.Show();
            yield return null;
            var nav = ui.Navigation;
            var highlighted = nav.Highlighted(nav.Active);
            Assert.IsNotNull(highlighted);
            Assert.IsTrue(highlighted.enabledSelf, "the highlight is on a control that does something");
            garage.Hide();
        }

        // ------------------------------------------------------------------ HUD: upcoming strip

        [UnityTest]
        public IEnumerator Hud_Upcoming_LeftLaneDropPointsRight_FromBeyondTheSampleLookahead()
        {
            var road = new StubRoad();
            // A left-side drop 400 m ahead: the player's own sample (150 m lookahead) does not know its side yet.
            road.features.Add(new StubRoad.Feature { Start = 400f, End = 520f, Kind = UpcomingEventFormat.KindLaneDrop, Magnitude = 1f, DropsOnLeft = true });
            GameServices.Register<IRoadNetwork>(road);
            var hud = SpawnHud(40f);
            yield return null;
            Assert.IsFalse(road.Sample(Vector3.zero).LaneDropsOnLeft, "precondition: the side is not visible from the player's position");
            hud.ForceTextRefresh();
            Assert.AreEqual("LANE ENDS", hud.UpcomingLabel(0));
            Assert.AreEqual(UpcomingEventFormat.Glyph(UpcomingArrow.MergeRight), hud.UpcomingGlyph(0), "the left lane ends: merge right");

            // The side is asked once per event, not every text tick.
            int calls = road.sampleAtCalls;
            for (int i = 0; i < 10; i++) hud.ForceTextRefresh();
            Assert.AreEqual(calls, road.sampleAtCalls);

            // A right-side drop takes the row's place: the glyph follows even though the kind is the same.
            road.features.Clear();
            road.features.Add(new StubRoad.Feature { Start = 300f, End = 420f, Kind = UpcomingEventFormat.KindLaneDrop, Magnitude = 2f, DropsOnLeft = false });
            hud.ForceTextRefresh();
            Assert.AreEqual(UpcomingEventFormat.Glyph(UpcomingArrow.MergeLeft), hud.UpcomingGlyph(0));
            Assert.AreEqual("LANES END", hud.UpcomingLabel(0), "two lanes: the label follows the magnitude");
        }

        [UnityTest]
        public IEnumerator Hud_Upcoming_RelabelsConsecutiveCurves_AndDropsTheSegmentThePlayerIsIn()
        {
            var road = new StubRoad();
            road.features.Add(new StubRoad.Feature { Start = 100f, End = 300f, Kind = UpcomingEventFormat.KindLeftCurve, Magnitude = 0.02f });
            road.features.Add(new StubRoad.Feature { Start = 350f, End = 600f, Kind = UpcomingEventFormat.KindLeftCurve, Magnitude = 0.001f });
            GameServices.Register<IRoadNetwork>(road);
            var hud = SpawnHud(40f);
            yield return null;
            hud.ForceTextRefresh();
            Assert.AreEqual("TIGHT LEFT", hud.UpcomingLabel(0));
            Assert.AreEqual("LEFT SWEEPER", hud.UpcomingLabel(1));

            // Inside the first curve: it is no longer "upcoming"; the sweeper moves up and gets its own label.
            playerGo.transform.position = new Vector3(0f, 0f, 150f);
            hud.ForceTextRefresh();
            Assert.AreEqual("LEFT SWEEPER", hud.UpcomingLabel(0), "row 0 is relabelled although the kind did not change");
            Assert.AreEqual("", hud.UpcomingLabel(1), "the curve the bike is in is not listed at 0 m");

            // Inside the last one: nothing ahead.
            playerGo.transform.position = new Vector3(0f, 0f, 400f);
            hud.ForceTextRefresh();
            Assert.AreEqual("", hud.UpcomingLabel(0));
        }

        [UnityTest]
        public IEnumerator Hud_Minimap_DrawsTheTapers_AndIsNotFilledWhenHiddenBySetting()
        {
            var save = RegisterSave();
            var road = new StubRoad();
            road.features.Add(new StubRoad.Feature { Start = 50f, End = 200f, Kind = UpcomingEventFormat.KindLaneDrop, Magnitude = 1f });
            GameServices.Register<IRoadNetwork>(road);
            var hud = SpawnHud(40f);
            hud.minimapRefreshHz = 1000f;
            yield return null; yield return null;
            Assert.Greater(hud.Minimap.Centerline.Count, 10, "the centreline is fetched while the map is shown");
            var map = hud.Minimap;
            Assert.AreEqual(map.Centerline.Count, map.Lanes.Count, "a width for every point");
            for (int i = 0; i < map.Centerline.Count; i++)
            {
                float expected = 3f - Mathf.Clamp01((map.Centerline[i].z - 50f) / hud.minimapTaperFallbackM);
                Assert.AreEqual(expected, map.Lanes[i], 0.01f, "lanes at " + map.Centerline[i].z + " m: three, narrowing to two along the taper");
            }

            // Switched off in Settings: no more sampling or filling.
            save.data.settings.showMinimap = false;
            hud.ForceTextRefresh();
            hud.Minimap.Centerline.Clear();
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(0, hud.Minimap.Centerline.Count, "a hidden minimap is not updated");
        }

        // ------------------------------------------------------------------ HUD: odometer, re-enable, toasts

        [UnityTest]
        public IEnumerator Hud_Odometer_DoesNotCountTheRunTwiceWhenItIsCredited()
        {
            var save = RegisterSave();
            save.data.stats.totalDistanceM = 100000f;
            var hud = SpawnHud(40f);
            var clock = new StubRunClock { IsRunning = true, DistanceM = 12400f };
            hud.BindRunClock(clock);
            yield return null;
            hud.ForceTextRefresh();
            Assert.AreEqual("112.4", hud.OdometerText);

            // RunEnded: the SaveSystem adds the run to the lifetime total while the clock keeps the run's distance.
            clock.IsRunning = false;
            save.data.stats.totalDistanceM += clock.DistanceM;
            hud.ForceTextRefresh();
            Assert.AreEqual("112.4", hud.OdometerText, "the finished run is not added a second time");
        }

        [UnityTest]
        public IEnumerator Hud_Wallet_DoesNotShowThePayoutTwiceWhenItIsCredited()
        {
            var save = RegisterSave(5000);
            var hud = SpawnHud(40f);
            var clock = new StubRunClock { IsRunning = true, DistanceM = 1000f };
            hud.BindRunClock(clock);
            yield return null;
            hud.ForceTextRefresh();
            Assert.AreEqual(HudFormat.FormatMoney(5000), hud.WalletText);
            clock.IsRunning = false;
            save.data.money += 1000;            // RunEnded: the SaveSystem credits the run while the HUD still shows "+$1,000"
            hud.ForceTextRefresh();
            Assert.AreEqual(HudFormat.FormatMoney(5000), hud.WalletText);
            RunEvents.RaiseRunStarted();
            hud.ForceTextRefresh();
            Assert.AreEqual(HudFormat.FormatMoney(6000), hud.WalletText, "the next run starts from the credited wallet");
        }

        [UnityTest]
        public IEnumerator Hud_DisabledAndEnabledAgain_ShowsTheCurrentValues()
        {
            var hud = SpawnHud(100f / 3.6f);
            hud.SetUnits(SpeedUnit.Mph);
            yield return null;
            hud.ForceTextRefresh();
            Assert.AreEqual("62", hud.SpeedText);
            Assert.AreEqual("3", hud.GearText);

            hudGo.SetActive(false);
            hudGo.SetActive(true);
            yield return null;
            Assert.IsTrue(hud.IsBuilt);
            hud.ForceTextRefresh();
            Assert.AreEqual("62", hud.SpeedText, "not the fresh label's placeholder 0");
            Assert.AreEqual("3", hud.GearText, "not the placeholder N");
            Assert.IsNotNull(hud.Root.panel);
        }

        [UnityTest]
        public IEnumerator Hud_ToastColumn_StaysAboveTheCentreOfTheScreen()
        {
            var hud = SpawnHud(0f);
            yield return null;
            for (int i = 0; i < 6; i++) hud.Toast("NOTICE " + i, ToastKind.Info);
            for (int i = 0; i < 4; i++) hud.Reward("NEAR MISS " + i, ToastKind.NearMiss, 50);
            Assert.AreEqual(10, hud.ToastCount, "all of them are alive");
            for (int i = 0; i < 4; i++) yield return null;

            int visible = 0;
            foreach (var child in hud.ToastColumn.Children()) if (child.style.display.value != DisplayStyle.None) visible++;
            Assert.AreEqual(hud.toastMaxVisible, visible, "only the newest toasts are drawn");

            // Geometry, once the panel has laid the column out: its bottom edge is above the central 40 % (which starts at 30 %).
            var column = hud.ToastColumn.worldBound;
            var screen = ui.Root.worldBound;
            if (!float.IsNaN(column.height) && column.height > 1f && screen.height > 1f)
            {
                Assert.LessOrEqual(column.yMax, screen.yMin + screen.height * 0.30f + 1f);
                Assert.GreaterOrEqual(column.yMin, screen.yMin - 1f, "and it does not run off the top");
            }
        }

        [UnityTest]
        public IEnumerator Hud_Upcoming_CountsInFeetInMphMode()
        {
            var road = new StubRoad();
            road.features.Add(new StubRoad.Feature { Start = 100f, End = 300f, Kind = UpcomingEventFormat.KindTunnel, Magnitude = 200f });
            GameServices.Register<IRoadNetwork>(road);
            var hud = SpawnHud(40f);
            hud.SetUnits(SpeedUnit.Kmh);
            yield return null;
            hud.ForceTextRefresh();
            Assert.AreEqual("100 m", hud.UpcomingDistance(0));
            hud.SetUnits(SpeedUnit.Mph);
            hud.ForceTextRefresh();
            Assert.AreEqual("350 ft", hud.UpcomingDistance(0));
        }

        [UnityTest]
        public IEnumerator Hud_ADestroyedBikeIsForgotten_AndItsReplacementIsPickedUp()
        {
            var hud = SpawnHud(100f / 3.6f);
            hud.SetUnits(SpeedUnit.Kmh);
            yield return null;
            hud.ForceTextRefresh();
            Assert.AreEqual("100", hud.SpeedText);
            Object.Destroy(playerGo);
            yield return null; yield return null;       // no exception from a dead reference
            hud.ForceTextRefresh();
            Assert.AreEqual("0", hud.SpeedText);
            playerGo = new GameObject("Player 2");
            var second = playerGo.AddComponent<HudTestPlayer>();
            second.telemetry.SpeedMs = 50f / 3.6f;
            GameServices.Register<IPlayerMotorcycle>(second);
            hud.ForceTextRefresh();
            Assert.AreEqual("50", hud.SpeedText);
        }

        RunDirector SpawnDirector()
        {
            screenGo = new GameObject("RunDirector");
            screenGo.SetActive(false);
            var director = screenGo.AddComponent<RunDirector>();
            director.autoStart = false; director.chillFromSettings = false;
            director.handlePause = false; director.handleRestart = false;
            director.caughtDelayS = 0.8f;
            screenGo.SetActive(true);
            return director;
        }

        [UnityTest]
        public IEnumerator Hud_CaughtOverlay_ShowsFromTheVerdictToTheEndOfTheRun()
        {
            var director = SpawnDirector();
            var hud = SpawnHud(30f);
            yield return null;
            director.StartRun();
            yield return null; yield return null;
            Assert.AreEqual(0f, hud.CaughtOverlayAlpha);
            director.BeginCaught();
            float t = 0f;
            while (t < 0.5f) { yield return null; t += Time.unscaledDeltaTime; }
            Assert.IsTrue(director.IsCaughtPending, "precondition: still inside the delay");
            Assert.AreEqual(1f, hud.CaughtOverlayAlpha, 1e-3f, "the overlay is up while the verdict is pending");
            t = 0f;
            while (t < 1.5f) { yield return null; t += Time.unscaledDeltaTime; }
            Assert.IsTrue(director.IsEnded);
            Assert.AreEqual(0f, hud.CaughtOverlayAlpha, 1e-3f, "gone once the summary takes over");
        }

        [UnityTest]
        public IEnumerator Hud_RewardPopup_ShowsWhatChillModePays_AndNothingAfterTheRun()
        {
            var director = SpawnDirector();
            director.chillMode = true; director.chillMoneyScale = 0.5f;
            var hud = SpawnHud(30f);
            yield return null;
            director.StartRun();
            hud.ForceTextRefresh();
            RunEvents.RaiseNearMiss(new NearMissInfo { Reward = 80 });
            yield return null;
            Assert.AreEqual(1, hud.RewardCount);
            StringAssert.EndsWith("+$40", hud.RewardText, "half money in chill mode, like the run total");
            director.EndRun(RunEndReason.Crashed);
            RunEvents.RaiseLaneSplit(new LaneSplitInfo { Reward = 50 });
            Assert.AreEqual(1, hud.RewardCount, "a trick after the end of the run is not paid and not shown");
        }

        [Test]
        public void MeshBuffer_WindsEveryShapeClockwiseOnScreen()
        {
            var mesh = new UiMeshBuffer(512, 1024);
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                mesh.AddLine(new Vector2(50f, 50f), new Vector2(50f + 30f * Mathf.Cos(a), 50f + 30f * Mathf.Sin(a)), 4f, Color.white);
                Assert.IsTrue(mesh.AllClockwise(), "line in direction " + i * 45 + " degrees");
            }
            mesh.AddRect(0f, 0f, 10f, 5f, Color.white); Assert.IsTrue(mesh.AllClockwise(), "rect");
            mesh.AddDisc(new Vector2(20f, 20f), 5f, Color.white); Assert.IsTrue(mesh.AllClockwise(), "disc");
            mesh.AddArc(50f, 50f, 40f, 8f, -135f, 135f, Color.white, 30); Assert.IsTrue(mesh.AllClockwise(), "arc");
            mesh.AddTriangle(new Vector2(0f, 0f), new Vector2(0f, 10f), new Vector2(10f, 0f), Color.white);
            Assert.IsFalse(mesh.AllClockwise(), "the check does see a triangle wound the other way");
        }

        // ------------------------------------------------------------------ pause menu, rebinding

        [UnityTest]
        public IEnumerator PauseMenu_ComesBackWhenReEnabledWhilePaused_AndNeverLeavesTimeFrozen()
        {
            screenGo = new GameObject("Pause");
            var pause = screenGo.AddComponent<PauseMenuController>();
            pause.handleInputWithoutDirector = false;
            yield return null;
            pause.SetPaused(true);
            Assert.IsTrue(pause.IsShown);
            screenGo.SetActive(false);
            Assert.IsFalse(pause.IsShown);
            screenGo.SetActive(true);
            Assert.IsTrue(pause.IsShown, "the game is still paused, so the menu is back");
            Object.Destroy(screenGo);
            yield return null; yield return null;
            Assert.AreEqual(1f, Time.timeScale, "a destroyed pause menu does not leave the game frozen");
        }

        [UnityTest]
        public IEnumerator EndOfARebindingCapture_WaitsForReleaseBeforeNavigating()
        {
            yield return null;
            var nav = ui.Navigation;
            var button = UiStyle.MakeButton("A", () => { });
            ui.MenuLayer.Add(button);
            var group = nav.Push("capture", null, 0, 0f);
            nav.Add(group, button);
            yield return null; yield return null;
            Assert.IsTrue(nav.IsArmed(group));
            nav.Suspended = true;
            nav.Suspended = false;
            Assert.IsFalse(nav.IsArmed(group), "a stick still deflected from the capture is not a new press");
            yield return null; yield return null;
            Assert.IsTrue(nav.IsArmed(group), "armed again once everything is released");
            nav.Pop(group);
            button.RemoveFromHierarchy();
        }

        [UnityTest]
        public IEnumerator ClosingADialog_LeavesTheScreenUnderneathLockedUntilThePressIsReleased()
        {
            // Escape in Settings over the pause menu: the same GetKeyDown must not also resume the run.
            yield return null;
            var nav = ui.Navigation;
            int cancelled = 0;
            var under = nav.Push("pause", () => cancelled++, 0, 0f);
            yield return null; yield return null;
            Assert.IsTrue(nav.IsArmed(under));
            UiNavigation.FocusGroup dialog = null;
            dialog = nav.Push("settings", () => nav.Pop(dialog), 0, 0f);
            nav.CancelActive();
            Assert.AreSame(under, nav.Active);
            Assert.AreEqual(0, cancelled);
            Assert.IsFalse(nav.IsArmed(under), "the press that closed the dialog is still down");
            yield return null; yield return null;
            Assert.IsTrue(nav.IsArmed(under), "armed again once every control is released");
            nav.Pop(under);
        }

        [Test]
        public void RebindingAPadControl_SwapsItWithTheActionThatHadIt()
        {
            var b = InputBindings.CreateDefault();
            var d = new GameSettingsData();
            // RB (shift up by default) goes to the camera: shift up gets the camera's old button.
            KeyCode oldCamera = b.GetPadButton("CameraToggle"), rb = b.GetPadButton("ShiftUp");
            SettingsController.RebindPadExclusive(b, d, "CameraToggle", rb, "");
            Assert.AreEqual(rb, b.GetPadButton("CameraToggle"));
            Assert.AreEqual(oldCamera, b.GetPadButton("ShiftUp"));
            // Both sides are in the save.
            var reloaded = InputBindings.CreateDefault();
            reloaded.ApplyOverrides(d);
            Assert.AreEqual(rb, reloaded.GetPadButton("CameraToggle"));
            Assert.AreEqual(oldCamera, reloaded.GetPadButton("ShiftUp"));
            // D-pad up (wheelie assist) to pause: the assist gets Start; d-pad down (units) is another control and stays.
            KeyCode start = b.GetPadButton("Pause");
            SettingsController.RebindPadExclusive(b, d, "Pause", KeyCode.None, InputAxes.WheelieAssist);
            Assert.AreEqual(start, b.GetPadButton("WheelieAssist"));
            Assert.AreEqual(InputAxes.UnitsToggle, b.GetPadAxis("UnitsToggle"));
            // The throttle trigger given to a button action: the throttle cannot take a button and keeps its axis.
            SettingsController.RebindPadExclusive(b, d, "ShiftDown", KeyCode.None, "JoyAxis10");
            Assert.AreEqual(InputAxes.Throttle, b.GetPadAxis("Throttle"));
            Object.DestroyImmediate(b); Object.DestroyImmediate(reloaded);
        }

        // ------------------------------------------------------------------ run summary

        [UnityTest]
        public IEnumerator RunSummary_BadgesTheBestsTheRunBeat_AgainstTheBestsAtRunStart()
        {
            var save = RegisterSave();
            save.data.stats.topSpeedMs = 60f;
            save.data.stats.bestWheelieM = 200f;
            save.data.stats.bestWheelieS = 9f;
            save.data.stats.bestDistanceM = 50000f;
            screenGo = new GameObject("Summary");
            var summary = screenGo.AddComponent<RunSummaryController>();
            summary.showDelayS = 0f;
            yield return null;
            RunEvents.RaiseRunStarted();

            // The run: faster than ever, wheelies shorter than the best. The SaveSystem credits it before the screen exists.
            var run = new RunSummary { endReason = RunEndReason.Crashed, distanceM = 8000f, topSpeedMs = 75f, wheelieCount = 3, longestWheelieM = 95f, longestWheelieS = 3f, totalWheelieM = 195f, nearMisses = 12, bestCombo = 5, moneyTotal = 900 };
            save.data.stats.topSpeedMs = 75f;
            save.data.stats.bestMoney = 900;
            save.data.stats.bestNearMissCombo = 5;
            RunEvents.RaiseRunEnded(run);
            yield return null; yield return null;
            Assert.IsTrue(summary.IsShown);
            Assert.AreEqual(BeatenBests.TopSpeed | BeatenBests.Payout | BeatenBests.Combo, summary.Beaten);

            var labels = ui.MenuLayer.Query<Label>().ToList();
            bool topSpeedBadge = false, wheelieMetres = false, combo = false, zeroKm = false;
            foreach (var l in labels)
            {
                if (l.text.Contains("NEW TOP SPEED")) topSpeedBadge = true;
                if (l.text.Contains("195 m total")) wheelieMetres = true;
                if (l.text.Contains("best combo 5")) combo = true;
                if (l.text.Contains("0.0 km") || l.text.Contains("0.1 km")) zeroKm = true;
            }
            Assert.IsTrue(topSpeedBadge, "a beaten top speed is acknowledged");
            Assert.IsTrue(wheelieMetres, "wheelie distances are written in metres");
            Assert.IsTrue(combo, "near misses carry the best combo");
            Assert.IsFalse(zeroKm, "no wheelie reads as 0.0 km");

            Assert.IsFalse(ui.Navigation.IsArmed(ui.Navigation.Active), "the buttons are locked right after the screen appears");
            summary.Hide();
        }
    }
}
