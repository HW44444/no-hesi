using NoHesi.Core;
using NoHesi.Core.UI;
using NoHesi.Progression;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Main menu (design §13.2): "NO HESI" title, Ride / Garage / Shop / Stats / Settings / Quit, wallet,
    /// selected bike card with rating bars and best distance. Garage (owned-bike carousel), Stats and Settings
    /// open as overlays; scenes load through <see cref="UiScenes"/>, and when the shop scene is not in the
    /// build the shop opens as an overlay in this scene instead. If the save could not be loaded normally (reset,
    /// restored from the backup, or not readable), a notice with an OK button says so here (design §12.6), since the
    /// load happened in the boot scene where nothing could show it.
    /// </summary>
    [DefaultExecutionOrder(410)]
    public sealed class MainMenuController : MonoBehaviour
    {
        [Header("Scenes")]
        [Tooltip("Scene loaded by Ride.")] public string gameplaySceneName = UiScenes.Gameplay;
        [Tooltip("Scene loaded by Shop (not loadable → in-scene ShopController overlay).")] public string shopSceneName = UiScenes.Shop;
        [Tooltip("Always open the shop as an overlay in this scene instead of loading the shop scene.")] public bool shopAsOverlay = false;

        [Header("Text")]
        [Tooltip("Title text.")] public string title = "NO HESI";
        [Tooltip("Subtitle under the title.")] public string subtitle = "no hesitation";
        [Tooltip("Title font size.")] public float titleFontSize = 140f;
        [Tooltip("Button font size.")] public float buttonFontSize = 34f;
        [Tooltip("Card font size.")] public float cardFontSize = 26f;

        [Header("Notices")]
        [Tooltip("Show a dismissible notice when the save could not be loaded normally (the SaveSystem's pending notice and its title: reset, restored from the backup, or not opened).")] public bool showSaveRecoveryNotice = true;

        VisualElement layer;
        UiNavigation.FocusGroup group;
        SettingsController settings;
        ShopController shop;
        GarageController garage;
        StatsController stats;
        Label walletLabel, bestLabel;
        VisualElement notice;
        UiNavigation.FocusGroup noticeGroup;
        string pendingNotice, pendingNoticeTitle;
        bool built;

        public bool IsBuilt => built;
        /// <summary>True while the notice about the save is on screen.</summary>
        public bool IsNoticeShown => notice != null;
        /// <summary>Title of the notice waiting for its OK ("" when there is none).</summary>
        public string NoticeTitle => pendingNotice != null ? pendingNoticeTitle : "";

        void OnEnable() { Build(); }
        void OnDisable() { Teardown(); }

        void Build()
        {
            var ui = UiRoot.EnsureExists();
            if (ui == null || !ui.IsReady) return;
            // A rebuild (Refresh after an overlay closes) puts the highlight back on the button that opened it.
            int keep = built && group != null ? group.Index : 0;
            Teardown();
            layer = ui.CreateLayer("main-menu", ui.MenuLayer);
            layer.pickingMode = PickingMode.Position;
            layer.style.backgroundColor = new Color(0.01f, 0.01f, 0.03f, 0.35f);
            layer.style.flexDirection = FlexDirection.Row;

            // ---- left: title + buttons ----
            var left = UiStyle.Column();
            left.style.flexGrow = 1;
            left.style.justifyContent = Justify.Center;
            left.style.paddingLeft = 120;
            var t = UiStyle.MakeLabel(title, titleFontSize, UiStyle.Magenta, FontStyle.Bold);
            t.style.letterSpacing = 12;
            left.Add(t);
            var st = UiStyle.MakeLabel(subtitle, buttonFontSize, UiStyle.Cyan);
            st.style.marginTop = -16; st.style.marginBottom = 40;
            left.Add(st);
            var ride = UiStyle.MakeButton("Ride", Ride, buttonFontSize, 360f);
            var garageB = UiStyle.MakeButton("Garage", OpenGarage, buttonFontSize, 360f);
            var shopB = UiStyle.MakeButton("Shop", OpenShop, buttonFontSize, 360f);
            var statsB = UiStyle.MakeButton("Stats", OpenStats, buttonFontSize, 360f);
            var settingsB = UiStyle.MakeButton("Settings", OpenSettings, buttonFontSize, 360f);
            var quit = UiStyle.MakeButton("Quit", Quit, buttonFontSize, 360f);
            foreach (var b in new[] { ride, garageB, shopB, statsB, settingsB, quit }) { b.style.alignSelf = Align.FlexStart; left.Add(b); }
            layer.Add(left);

            // ---- right: wallet + bike card ----
            var right = UiStyle.Column();
            right.style.justifyContent = Justify.Center;
            right.style.paddingRight = 120;
            right.style.minWidth = 520;
            var card = UiStyle.MakePanel(24f, UiStyle.PanelBg, 12f);
            card.style.minWidth = 460;
            var save = GameServices.Save;
            var data = save != null ? save.Data : null;
            walletLabel = UiStyle.MakeLabel(HudFormat.FormatMoney(data != null ? data.money : 0L), cardFontSize * 1.8f, UiStyle.Green, FontStyle.Bold);
            card.Add(UiStyle.MakeLabel("WALLET", cardFontSize * 0.8f, UiStyle.TextDim, FontStyle.Bold));
            card.Add(walletLabel);

            BikeSpec spec = null;
            try { spec = CurrentBikeProvider.GetSelectedSpec(); } catch (System.Exception) { spec = null; }
            if (spec == null) spec = new BikeSpec();
            var name = UiStyle.MakeLabel(spec.displayName, cardFontSize * 1.4f, UiStyle.Cyan, FontStyle.Bold);
            name.style.marginTop = 16;
            card.Add(name);
            card.Add(UiStyle.MakeLabel(spec.manufacturerStyle, cardFontSize * 0.85f, UiStyle.TextDim));
            RatingBar(card, "Acceleration", spec.ratingAcceleration);
            RatingBar(card, "Top speed", spec.ratingTopSpeed);
            RatingBar(card, "Braking", spec.ratingBraking);
            RatingBar(card, "Handling", spec.ratingHandling);
            RatingBar(card, "Wheelie", spec.ratingWheelie);
            var units = data != null ? data.settings.speedUnit : SpeedUnit.Kmh;
            card.Add(UiStyle.MakeLabel("Top speed " + HudFormat.FormatSpeedWithUnit(Units.KmhToMs(spec.topSpeedKmh), units), cardFontSize * 0.85f, UiStyle.TextDim));

            var playerStats = data != null ? data.stats : new PlayerStats();
            bestLabel = UiStyle.MakeLabel("Best distance  " + HudFormat.FormatDistanceWithUnit(playerStats.bestDistanceM, units), cardFontSize, UiStyle.Amber, FontStyle.Bold);
            bestLabel.style.marginTop = 18;
            card.Add(bestLabel);
            right.Add(card);
            layer.Add(right);

            if (ui.Navigation != null)
            {
                group = ui.Navigation.Push("main-menu", null);
                ui.Navigation.Add(group, ride); ui.Navigation.Add(group, garageB); ui.Navigation.Add(group, shopB);
                ui.Navigation.Add(group, statsB); ui.Navigation.Add(group, settingsB); ui.Navigation.Add(group, quit);
                ui.Navigation.SetIndex(group, keep);
            }
            built = true;
            ShowSaveRecoveryNotice(ui);
        }

        /// <summary>
        /// The save is loaded in the boot scene, where no screen exists; if that load was not a normal one, the notice is still
        /// pending and is shown here until the player acknowledges it.
        /// </summary>
        void ShowSaveRecoveryNotice(UiRoot ui)
        {
            if (!showSaveRecoveryNotice) return;
            var saveSystem = SaveSystem.Instance;
            if (pendingNotice == null && saveSystem != null && saveSystem.ConsumeRecoveryNotice(out string noticeTitle, out string message) && !string.IsNullOrEmpty(message)) { pendingNotice = message; pendingNoticeTitle = noticeTitle ?? ""; }
            if (pendingNotice == null || notice != null) return;

            notice = UiStyle.MakeOverlay(UiStyle.Overlay);
            var panel = UiStyle.MakePanel(32f, UiStyle.PanelBgSolid, 12f);
            panel.style.alignItems = Align.Center;
            panel.style.maxWidth = 900;
            panel.Add(UiStyle.MakeLabel(pendingNoticeTitle, cardFontSize * 1.5f, UiStyle.Amber, FontStyle.Bold, TextAnchor.MiddleCenter));
            var text = UiStyle.MakeLabel(pendingNotice, cardFontSize, UiStyle.Text, FontStyle.Normal, TextAnchor.MiddleCenter);
            text.style.whiteSpace = WhiteSpace.Normal; text.style.marginTop = 12; text.style.marginBottom = 18;
            panel.Add(text);
            var ok = UiStyle.MakeButton("OK", DismissNotice, buttonFontSize, 200f);
            panel.Add(ok);
            notice.Add(panel);
            ui.MenuLayer.Add(notice);
            if (ui.Navigation != null)
            {
                noticeGroup = ui.Navigation.Push("save-notice", DismissNotice);
                ui.Navigation.Add(noticeGroup, ok);
            }
        }

        void DismissNotice()
        {
            pendingNotice = null;
            RemoveNotice();
        }

        void RemoveNotice()
        {
            var ui = UiRoot.Current;
            if (ui != null && ui.Navigation != null && noticeGroup != null) ui.Navigation.Pop(noticeGroup);
            noticeGroup = null;
            if (notice != null) notice.RemoveFromHierarchy();
            notice = null;
        }

        void Teardown()
        {
            if (!built) return;
            built = false;
            RemoveNotice();          // rebuilt with the menu while it has not been acknowledged
            var ui = UiRoot.Current;
            if (ui != null && ui.Navigation != null && group != null) ui.Navigation.Pop(group);
            group = null;
            if (layer != null) layer.RemoveFromHierarchy();
            layer = null;
        }

        void RatingBar(VisualElement parent, string label, float rating)
        {
            var row = UiStyle.Row(2f);
            var l = UiStyle.MakeLabel(label, cardFontSize * 0.8f, UiStyle.TextDim);
            l.style.minWidth = 150;
            var bar = UiStyle.MakeBar(240f, 10f, UiStyle.Cyan, UiStyle.BarTrack);
            UiStyle.SetBar(bar, HudFormat.Rating01(rating));
            row.Add(l); row.Add(bar);
            parent.Add(row);
        }

        /// <summary>Re-reads the wallet and bests (after the shop overlay closes).</summary>
        public void Refresh()
        {
            if (built) Build();
        }

        public void Ride() => UiScenes.SaveAndLoad(gameplaySceneName);

        public void OpenShop()
        {
            if (!shopAsOverlay && UiScenes.CanLoad(shopSceneName) && !string.IsNullOrEmpty(shopSceneName)) { UiScenes.SaveAndLoad(shopSceneName); return; }
            // startVisible is read in the shop's Start, so clearing it here keeps the overlay from being built twice.
            if (shop == null) { shop = GetComponent<ShopController>(); if (shop == null) { shop = gameObject.AddComponent<ShopController>(); shop.startVisible = false; } }
            shop.Show(Refresh);
        }

        public void OpenGarage()
        {
            if (garage == null) { garage = GetComponent<GarageController>(); if (garage == null) garage = gameObject.AddComponent<GarageController>(); }
            garage.Show(Refresh);
        }

        public void OpenStats()
        {
            if (stats == null) { stats = GetComponent<StatsController>(); if (stats == null) stats = gameObject.AddComponent<StatsController>(); }
            stats.Show();
        }

        public void OpenSettings()
        {
            if (settings == null) { settings = GetComponent<SettingsController>(); if (settings == null) settings = gameObject.AddComponent<SettingsController>(); }
            settings.Show(Refresh);
        }

        public void Quit()
        {
            var save = GameServices.Save;
            if (save != null) save.Save();
            Application.Quit();
        }
    }
}
