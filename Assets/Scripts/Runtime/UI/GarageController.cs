using System;
using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.UI;
using NoHesi.Progression;
using UnityEngine;
using UnityEngine.UIElements;
using RunConditions = NoHesi.Core.Scenes.RunConditions;

namespace NoHesi.UI
{
    /// <summary>
    /// Garage (design §13.2): the owned bikes as a horizontal carousel (previous / next and one chip per bike),
    /// the focused bike's nine stat bars (power, torque, weight, acceleration, top speed, braking, handling, lean
    /// response, wheelie) with their measured values, its fitted upgrades and the equipped gear, Select, and the
    /// camera-mode and assist toggles for the next run. Driven by <see cref="ShopService"/> (ownership, selection)
    /// and the saved <see cref="GameSettingsData"/>; opened as an overlay from the main menu. The chip of the bike
    /// on show keeps a magenta marker ring, whatever has the keyboard / gamepad highlight.
    /// </summary>
    [DefaultExecutionOrder(410)]
    public sealed class GarageController : MonoBehaviour
    {
        [Header("Layout")]
        [Tooltip("Panel width (px at 1920×1080).")] public float panelWidth = 1500f;
        [Tooltip("Panel height (px); capped at 96 % of the screen. The part between the carousel and Back scrolls when it does not fit.")] public float panelHeight = 1030f;
        [Tooltip("Font size of body text.")] public float fontSize = 24f;
        [Tooltip("Title font size.")] public float titleFontSize = 52f;
        [Tooltip("Width of a stat bar (px).")] public float statBarWidth = 360f;

        ShopService service;
        VisualElement overlay, body;
        VisualElement chips;
        Label walletLabel, statusLabel;
        UiNavigation.FocusGroup group;
        Action onClose;
        bool visible;
        readonly List<string> owned = new List<string>(8);
        readonly Dictionary<string, BikeStats> statsCache = new Dictionary<string, BikeStats>(8);
        string focusedId = "";

        public bool IsVisible => visible;
        /// <summary>Id of the bike shown in the detail panel.</summary>
        public string FocusedBikeId => focusedId;
        /// <summary>Owned bikes in carousel order.</summary>
        public IReadOnlyList<string> OwnedBikes => owned;

        void OnDisable() { if (visible) Hide(); }

        void EnsureService()
        {
            if (service != null) return;
            service = GameServices.Get<ShopService>() ?? new ShopService();
        }

        static GameSettingsData Settings()
        {
            var save = GameServices.Save;
            return save != null && save.Data != null ? save.Data.settings : null;
        }

        // ------------------------------------------------------------------ show / hide

        public void Show(Action onCloseCallback = null)
        {
            var ui = UiRoot.EnsureExists();
            if (ui == null || !ui.IsReady) return;
            if (visible) Hide();
            EnsureService();
            service.Refresh();
            onClose = onCloseCallback;
            focusedId = service.Data.selectedBikeId;

            overlay = UiStyle.MakeOverlay(new Color(0.01f, 0.01f, 0.03f, 0.9f));
            var panel = UiStyle.MakePanel(28f, UiStyle.PanelBgSolid, 12f);
            panel.style.width = panelWidth; panel.style.height = panelHeight;
            panel.style.maxWidth = Length.Percent(96f); panel.style.maxHeight = Length.Percent(96f);
            panel.style.flexDirection = FlexDirection.Column;

            var header = UiStyle.Row();
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.flexShrink = 0;
            header.Add(UiStyle.MakeLabel("GARAGE", titleFontSize, UiStyle.Magenta, FontStyle.Bold));
            walletLabel = UiStyle.MakeLabel("", titleFontSize * 0.7f, UiStyle.Green, FontStyle.Bold);
            header.Add(walletLabel);
            panel.Add(header);
            statusLabel = UiStyle.MakeLabel("", fontSize * 0.8f, UiStyle.TextDim);
            statusLabel.style.flexShrink = 0;
            panel.Add(statusLabel);

            body = UiStyle.Column();
            body.style.flexGrow = 1; body.style.flexShrink = 1;
            body.style.minHeight = 0;
            panel.Add(body);

            overlay.Add(panel);
            ui.MenuLayer.Add(overlay);
            visible = true;
            Rebuild();
        }

        public void Hide()
        {
            if (!visible) return;
            visible = false;
            PopGroup();
            if (overlay != null) overlay.RemoveFromHierarchy();
            overlay = null; body = null; chips = null;
        }

        void Close()
        {
            var cb = onClose;
            onClose = null;
            Hide();
            var save = GameServices.Save;
            if (save != null) save.Save();
            cb?.Invoke();
        }

        void PopGroup()
        {
            var ui = UiRoot.Current;
            if (ui != null && ui.Navigation != null && group != null) ui.Navigation.Pop(group);
            group = null;
        }

        void Nav(VisualElement e) { var ui = UiRoot.Current; if (group != null && ui != null && ui.Navigation != null) ui.Navigation.Add(group, e); }

        // ------------------------------------------------------------------ carousel

        /// <summary>Moves the carousel by one bike (wraps).</summary>
        public void Step(int direction)
        {
            if (owned.Count == 0) return;
            int idx = owned.IndexOf(focusedId);
            idx = ((idx + direction) % owned.Count + owned.Count) % owned.Count;
            Focus(owned[idx]);
        }

        public void Focus(string bikeId)
        {
            if (string.IsNullOrEmpty(bikeId)) return;
            focusedId = bikeId;
            if (visible) Rebuild();
        }

        void SelectFocused()
        {
            var r = service.SelectBike(focusedId);
            if (statusLabel != null)
            {
                statusLabel.text = r == PurchaseResult.Success ? "Selected " + NameOf(focusedId) : ShopService.Describe(r, NameOf(focusedId));
                statusLabel.style.color = r == PurchaseResult.Success ? UiStyle.Green : UiStyle.Danger;
            }
            Rebuild();
        }

        string NameOf(string id)
        {
            for (int i = 0; i < service.Bikes.Count; i++) if (service.Bikes[i].Id == id) return service.Bikes[i].Name;
            return id;
        }

        BikeStats StatsOf(in ShopService.BikeRow row)
        {
            string key = BikeStatsCalculator.CacheKey(row.Id, service.Data.GetUpgrades(row.Id));
            if (!statsCache.TryGetValue(key, out var stats))
            {
                stats = BikeStatsCalculator.Compute(row.Spec ?? CurrentBikeProvider.GetStockSpec(row.Id));
                statsCache[key] = stats;
            }
            return stats;
        }

        // ------------------------------------------------------------------ build

        /// <summary>
        /// Rebuilds the screen for the focused bike. The focus group is kept and the highlight returns to the index
        /// it had (the carousel keeps its item count while stepping), so pressing ► twice steps twice instead of
        /// landing back on ◄; a disabled control at that index hands the highlight to the next usable one.
        /// </summary>
        void Rebuild()
        {
            if (body == null) return;
            service.Refresh();
            var ui = UiRoot.Current;
            var nav = ui != null ? ui.Navigation : null;
            int keep = group != null ? group.Index : 0;
            body.Clear();
            if (nav != null)
            {
                if (group == null) group = nav.Push("garage", Close);
                else nav.ClearItems(group);
            }
            BuildBody();
            if (nav != null && group != null) nav.SetIndex(group, keep);
        }

        void BuildBody()
        {
            walletLabel.text = HudFormat.FormatMoney(service.Money);

            owned.Clear();
            ShopService.BikeRow focused = default;
            bool found = false;
            for (int i = 0; i < service.Bikes.Count; i++)
            {
                var row = service.Bikes[i];
                if (!row.Owned) continue;
                owned.Add(row.Id);
                if (row.Id == focusedId) { focused = row; found = true; }
            }
            if (!found)
            {
                for (int i = 0; i < service.Bikes.Count; i++) if (service.Bikes[i].Owned && service.Bikes[i].Selected) { focused = service.Bikes[i]; found = true; break; }
                if (!found) for (int i = 0; i < service.Bikes.Count; i++) if (service.Bikes[i].Owned) { focused = service.Bikes[i]; found = true; break; }
                focusedId = found ? focused.Id : "";
            }

            // ---- carousel strip: previous, one chip per owned bike, next
            var strip = UiStyle.Row();
            strip.style.flexShrink = 0;
            strip.style.justifyContent = Justify.Center;
            strip.style.marginTop = 6; strip.style.marginBottom = 10;
            var prev = UiStyle.MakeButton("◄", () => Step(-1), fontSize * 1.2f, 70f);
            var next = UiStyle.MakeButton("►", () => Step(1), fontSize * 1.2f, 70f);
            UiStyle.SetButtonEnabled(prev, owned.Count > 1);
            UiStyle.SetButtonEnabled(next, owned.Count > 1);
            strip.Add(prev); Nav(prev);
            chips = UiStyle.Row();
            chips.style.flexWrap = Wrap.Wrap;
            chips.style.justifyContent = Justify.Center;
            chips.style.flexShrink = 1;
            for (int i = 0; i < service.Bikes.Count; i++)
            {
                var row = service.Bikes[i];
                if (!row.Owned) continue;
                string id = row.Id;
                var chip = UiStyle.MakeButton(row.Name + (row.Selected ? "  ●" : ""), () => Focus(id), fontSize * 0.9f, 190f);
                UiStyle.SetMarked(chip, row.Id == focusedId);
                chip.style.color = row.Selected ? UiStyle.Cyan : UiStyle.Text;
                chips.Add(chip); Nav(chip);
            }
            strip.Add(chips);
            strip.Add(next); Nav(next);
            body.Add(strip);

            if (!found)
            {
                body.Add(UiStyle.MakeLabel("No bikes in the garage.", fontSize, UiStyle.TextDim));
                AddFooter();
                return;
            }

            var columns = UiStyle.Row();
            columns.style.alignItems = Align.FlexStart;
            columns.style.flexShrink = 0;

            // ---- left: the bike and its nine stat bars
            var left = UiStyle.MakePanel(18f, UiStyle.PanelBg, 10f);
            left.style.flexGrow = 1; left.style.marginRight = 16;
            var nameRow = UiStyle.Row();
            nameRow.style.justifyContent = Justify.SpaceBetween;
            nameRow.Add(UiStyle.MakeLabel(focused.Name, fontSize * 1.6f, focused.Selected ? UiStyle.Cyan : UiStyle.Text, FontStyle.Bold));
            nameRow.Add(UiStyle.MakeLabel(focused.Selected ? "SELECTED" : "IN THE GARAGE", fontSize * 0.75f, focused.Selected ? UiStyle.Cyan : UiStyle.Green, FontStyle.Bold));
            left.Add(nameRow);
            left.Add(UiStyle.MakeLabel(focused.Class, fontSize * 0.85f, UiStyle.TextDim));
            var desc = UiStyle.MakeLabel(focused.Description, fontSize * 0.75f, UiStyle.TextDim);
            desc.style.whiteSpace = WhiteSpace.Normal; desc.style.marginTop = 4; desc.style.marginBottom = 10;
            left.Add(desc);
            var stats = StatsOf(focused);
            var settings = Settings();
            var units = settings != null ? settings.speedUnit : SpeedUnit.Kmh;
            for (int s = 0; s < BikeStatsCalculator.StatCount; s++)
            {
                var stat = (BikeStat)s;
                var row = UiStyle.Row(3f);
                var l = UiStyle.MakeLabel(BikeStatsCalculator.Name(stat), fontSize * 0.85f, UiStyle.Text);
                l.style.width = 190;
                var bar = UiStyle.MakeBar(statBarWidth, 12f, UiStyle.Cyan, UiStyle.BarTrack);
                UiStyle.SetBar(bar, stats.Bar(stat));
                var v = UiStyle.MakeLabel(BikeCompareFormat.StatValue(stats, stat, units), fontSize * 0.8f, UiStyle.TextDim);
                v.style.marginLeft = 14;
                row.Add(l); row.Add(bar); row.Add(v);
                left.Add(row);
            }
            var select = UiStyle.MakeButton(focused.Selected ? "Selected" : "Select", SelectFocused, fontSize * 1.1f, 240f);
            UiStyle.SetButtonEnabled(select, !focused.Selected);
            select.style.alignSelf = Align.FlexStart;
            select.style.marginTop = 14;
            left.Add(select); Nav(select);
            columns.Add(left);

            // ---- right: upgrades, gear, next-run options
            var right = UiStyle.Column();
            right.style.width = 520; right.style.flexShrink = 0;

            var upPanel = UiStyle.MakePanel(16f, UiStyle.PanelBg, 10f);
            upPanel.style.marginBottom = 12;
            upPanel.Add(UiStyle.MakeLabel("UPGRADES", fontSize * 0.8f, UiStyle.Magenta, FontStyle.Bold));
            var state = service.Data.GetUpgrades(focused.Id);
            for (int c = 0; c < UpgradeCatalog.CategoryCount; c++)
            {
                var cat = (UpgradeCategory)c;
                int level = state.GetLevel(cat);
                var row = UiStyle.Row(2f);
                var l = UiStyle.MakeLabel(UpgradeCatalog.Name(cat), fontSize * 0.8f, UiStyle.Text);
                l.style.width = 150;
                row.Add(l);
                for (int p = 1; p <= UpgradeCatalog.MaxLevel; p++)
                {
                    var pip = new VisualElement { pickingMode = PickingMode.Ignore };
                    pip.style.width = 22; pip.style.height = 10; pip.style.marginRight = 4;
                    pip.style.backgroundColor = p <= level ? UiStyle.Cyan : UiStyle.BarTrack;
                    UiStyle.SetRadius(pip, 3f);
                    row.Add(pip);
                }
                var tier = UiStyle.MakeLabel(level > 0 ? UpgradeCatalog.TierName(cat, level) : "Stock", fontSize * 0.7f, UiStyle.TextDim);
                tier.style.marginLeft = 8;
                row.Add(tier);
                upPanel.Add(row);
            }
            right.Add(upPanel);

            var gearPanel = UiStyle.MakePanel(16f, UiStyle.PanelBg, 10f);
            gearPanel.style.marginBottom = 12;
            gearPanel.Add(UiStyle.MakeLabel("RIDER GEAR", fontSize * 0.8f, UiStyle.Magenta, FontStyle.Bold));
            for (int slot = 0; slot < GearCatalog.WearableSlotCount; slot++)
            {
                var item = CurrentBikeProvider.GetEquipped((GearSlot)slot);
                var row = UiStyle.Row(2f);
                var l = UiStyle.MakeLabel(((GearSlot)slot).ToString(), fontSize * 0.8f, UiStyle.TextDim);
                l.style.width = 150;
                row.Add(l);
                row.Add(UiStyle.MakeLabel(item != null ? item.name : "-", fontSize * 0.8f, UiStyle.Text));
                gearPanel.Add(row);
            }
            right.Add(gearPanel);

            var runPanel = UiStyle.MakePanel(16f, UiStyle.PanelBg, 10f);
            runPanel.Add(UiStyle.MakeLabel("NEXT RUN", fontSize * 0.8f, UiStyle.Magenta, FontStyle.Bold));
            if (settings != null)
            {
                Button camera = null;
                camera = OptionButton(runPanel, "Camera", SettingsMath.CameraModeLabel(settings.cameraMode), () =>
                {
                    var d = Settings(); if (d == null) return;
                    d.cameraMode = SettingsMath.NextCameraMode(d.cameraMode);
                    camera.text = SettingsMath.CameraModeLabel(d.cameraMode);
                    Commit();
                });
                OptionToggle(runPanel, "Automatic gearbox", settings.autoGearbox, v => { var d = Settings(); if (d != null) { d.autoGearbox = v; Commit(); } });
                OptionToggle(runPanel, "ABS", settings.abs, v => { var d = Settings(); if (d != null) { d.abs = v; Commit(); } });
                OptionToggle(runPanel, "Stability assist", settings.stabilityAssist, v => { var d = Settings(); if (d != null) { d.stabilityAssist = v; Commit(); } });
                OptionToggle(runPanel, "Wheelie assist", settings.wheelieAssist, v => { var d = Settings(); if (d != null) { d.wheelieAssist = v; Commit(); } });
                // Free-ride start conditions (design §2.2): "Random" keeps the weighted career roll of the gameplay bootstrap.
                Button timeOfDay = null, weather = null;
                timeOfDay = UiStyle.MakeButton("Time: " + RunConditions.TimeOfDayLabel(settings.startTimeOfDay), () =>
                {
                    var d = Settings(); if (d == null) return;
                    d.startTimeOfDay = RunConditions.Next(d.startTimeOfDay, RunConditions.TimeOfDayCount);
                    timeOfDay.text = "Time: " + RunConditions.TimeOfDayLabel(d.startTimeOfDay);
                    Commit();
                }, fontSize * 0.85f, 180f);
                weather = UiStyle.MakeButton("Weather: " + RunConditions.WeatherLabel(settings.startWeather), () =>
                {
                    var d = Settings(); if (d == null) return;
                    d.startWeather = RunConditions.Next(d.startWeather, RunConditions.WeatherCount);
                    weather.text = "Weather: " + RunConditions.WeatherLabel(d.startWeather);
                    Commit();
                }, fontSize * 0.85f, 180f);
                var conditions = UiStyle.Row();
                conditions.style.justifyContent = Justify.SpaceBetween;
                conditions.Add(timeOfDay); Nav(timeOfDay);
                conditions.Add(weather); Nav(weather);
                runPanel.Add(conditions);
            }
            else runPanel.Add(UiStyle.MakeLabel("No save service: options unavailable.", fontSize * 0.75f, UiStyle.TextDim));
            right.Add(runPanel);
            columns.Add(right);
            // The right column (upgrades, gear, next-run options) is taller than the panel on some aspect ratios:
            // without the scroll view its last row would lie over the Back button.
            var scroll = UiStyle.MakeScrollView();
            scroll.contentContainer.Add(columns);
            body.Add(scroll);
            AddFooter();
        }

        void AddFooter()
        {
            var footer = UiStyle.Row();
            footer.style.justifyContent = Justify.FlexEnd;
            footer.style.flexShrink = 0;
            footer.style.marginTop = 10;
            var back = UiStyle.MakeButton("Back", Close, fontSize, 160f);
            footer.Add(back); Nav(back);
            body.Add(footer);
        }

        Button OptionButton(VisualElement parent, string label, string value, Action onPress)
        {
            var row = UiStyle.Row();
            row.style.justifyContent = Justify.SpaceBetween;
            row.Add(UiStyle.MakeLabel(label, fontSize * 0.85f, UiStyle.Text));
            var b = UiStyle.MakeButton(value, onPress, fontSize * 0.85f, 220f);
            row.Add(b); Nav(b);
            parent.Add(row);
            return b;
        }

        void OptionToggle(VisualElement parent, string label, bool value, Action<bool> onChange)
        {
            var row = UiStyle.Row();
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.minHeight = fontSize * 1.8f;
            row.Add(UiStyle.MakeLabel(label, fontSize * 0.85f, UiStyle.Text));
            var t = UiStyle.MakeToggle("", value, onChange, fontSize * 0.85f);
            row.Add(t); Nav(t);
            parent.Add(row);
        }

        /// <summary>Stores the next-run options (the save is written when the screen closes) and applies the assists to a live bike.</summary>
        void Commit()
        {
            RiderAssistApplier.ApplyNow();
            if (statusLabel != null) { statusLabel.text = "Next-run options updated"; statusLabel.style.color = UiStyle.TextDim; }
        }
    }
}
