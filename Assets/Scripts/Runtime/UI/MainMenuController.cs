using NoHesi.Core;
using NoHesi.Core.UI;
using NoHesi.Progression;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Main menu (design §13.2): "NO HESI" title, Ride / Shop / Settings / Quit, wallet, selected bike card
    /// with rating bars, best distance and lifetime stats. Scenes load through <see cref="UiScenes"/>; when
    /// the shop scene is not in the build the shop opens as an overlay in this scene instead.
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

        VisualElement layer;
        UiNavigation.FocusGroup group;
        SettingsController settings;
        ShopController shop;
        Label walletLabel, bestLabel;
        bool built;

        public bool IsBuilt => built;

        void OnEnable() { Build(); }
        void OnDisable() { Teardown(); }

        void Build()
        {
            var ui = UiRoot.EnsureExists();
            if (ui == null || !ui.IsReady) return;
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
            var shopB = UiStyle.MakeButton("Shop", OpenShop, buttonFontSize, 360f);
            var settingsB = UiStyle.MakeButton("Settings", OpenSettings, buttonFontSize, 360f);
            var quit = UiStyle.MakeButton("Quit", Quit, buttonFontSize, 360f);
            foreach (var b in new[] { ride, shopB, settingsB, quit }) { b.style.alignSelf = Align.FlexStart; left.Add(b); }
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

            var stats = data != null ? data.stats : new PlayerStats();
            bestLabel = UiStyle.MakeLabel("Best distance  " + HudFormat.FormatDistanceWithUnit(stats.bestDistanceM, units), cardFontSize, UiStyle.Amber, FontStyle.Bold);
            bestLabel.style.marginTop = 18;
            card.Add(bestLabel);
            card.Add(UiStyle.MakeLabel(stats.runs + " runs  ·  " + HudFormat.FormatDistanceWithUnit(stats.totalDistanceM, units) + " ridden  ·  " + HudFormat.FormatMoney(stats.totalEarned) + " earned", cardFontSize * 0.75f, UiStyle.TextDim));
            right.Add(card);
            layer.Add(right);

            if (ui.Navigation != null)
            {
                group = ui.Navigation.Push("main-menu", null);
                ui.Navigation.Add(group, ride); ui.Navigation.Add(group, shopB); ui.Navigation.Add(group, settingsB); ui.Navigation.Add(group, quit);
            }
            built = true;
        }

        void Teardown()
        {
            if (!built) return;
            built = false;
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
            if (shop == null) { shop = GetComponent<ShopController>(); if (shop == null) { shop = gameObject.AddComponent<ShopController>(); shop.startVisible = false; } }
            shop.Show(Refresh);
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
