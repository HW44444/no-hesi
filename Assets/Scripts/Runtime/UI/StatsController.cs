using System;
using NoHesi.Core;
using NoHesi.Core.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Stats screen (design §13.2): lifetime totals and personal bests from the save, plus the last run.
    /// Read-only overlay opened from the main menu.
    /// </summary>
    [DefaultExecutionOrder(410)]
    public sealed class StatsController : MonoBehaviour
    {
        [Header("Layout")]
        [Tooltip("Panel width (px at 1920×1080).")] public float panelWidth = 1100f;
        [Tooltip("Font size of the rows.")] public float fontSize = 26f;
        [Tooltip("Title font size.")] public float titleFontSize = 52f;

        VisualElement overlay;
        UiNavigation.FocusGroup group;
        Action onClose;
        bool visible;
        int rowCount;

        public bool IsVisible => visible;
        /// <summary>Stat rows on the screen (tests).</summary>
        public int RowCount => rowCount;

        void OnDisable() { if (visible) Hide(); }

        public void Show(Action onCloseCallback = null)
        {
            var ui = UiRoot.EnsureExists();
            if (ui == null || !ui.IsReady) return;
            if (visible) Hide();
            onClose = onCloseCallback;
            rowCount = 0;

            var save = GameServices.Save;
            var data = save != null ? save.Data : null;
            var stats = data != null && data.stats != null ? data.stats : new PlayerStats();
            var units = data != null && data.settings != null ? data.settings.speedUnit : SpeedUnit.Kmh;
            var last = data != null ? data.lastRun : null;

            overlay = UiStyle.MakeOverlay(new Color(0.01f, 0.01f, 0.03f, 0.9f));
            var panel = UiStyle.MakePanel(32f, UiStyle.PanelBgSolid, 12f);
            panel.style.width = panelWidth;
            panel.style.maxWidth = Length.Percent(96f); panel.style.maxHeight = Length.Percent(96f);
            panel.Add(UiStyle.MakeLabel("STATS", titleFontSize, UiStyle.Magenta, FontStyle.Bold));

            var columns = UiStyle.Row();
            columns.style.alignItems = Align.FlexStart;
            columns.style.marginTop = 10;

            var bests = Column(columns, "PERSONAL BESTS");
            Row(bests, "Best distance", HudFormat.FormatDistanceWithUnit(stats.bestDistanceM, units), UiStyle.Amber);
            Row(bests, "Top speed", HudFormat.FormatSpeedWithUnit(stats.topSpeedMs, units), UiStyle.Amber);
            Row(bests, "Longest wheelie", HudFormat.FormatShortDistance(stats.bestWheelieM, units), UiStyle.Amber);
            Row(bests, "Longest wheelie time", HudFormat.FormatDuration(stats.bestWheelieS), UiStyle.Amber);
            Row(bests, "Best combo", stats.bestNearMissCombo >= 2 ? stats.bestNearMissCombo.ToString() : "-", UiStyle.Amber);
            Row(bests, "Best payout", HudFormat.FormatMoney(stats.bestMoney), UiStyle.Amber);

            var life = Column(columns, "LIFETIME");
            Row(life, "Runs", stats.runs.ToString(), UiStyle.Text);
            Row(life, "Distance ridden", HudFormat.FormatDistanceWithUnit(stats.totalDistanceM, units), UiStyle.Text);
            Row(life, "Money earned", HudFormat.FormatMoney(stats.totalEarned), UiStyle.Green);
            Row(life, "Wallet", HudFormat.FormatMoney(data != null ? data.money : 0L), UiStyle.Green);
            Row(life, "Near misses", stats.totalNearMisses.ToString(), UiStyle.Text);
            Row(life, "Lane splits", stats.totalLaneSplits.ToString(), UiStyle.Text);
            Row(life, "Crashes", stats.totalCrashes.ToString(), UiStyle.Text);
            Row(life, "Loop-outs", stats.totalLoopOuts.ToString(), UiStyle.Text);
            panel.Add(columns);

            var lastPanel = UiStyle.MakePanel(16f, UiStyle.PanelBg, 10f);
            lastPanel.style.marginTop = 14;
            lastPanel.Add(UiStyle.MakeLabel("LAST RUN", fontSize * 0.8f, UiStyle.Magenta, FontStyle.Bold));
            if (last != null && last.HasRun)
            {
                Row(lastPanel, "Distance", HudFormat.FormatDistanceWithUnit(last.distanceM, units), UiStyle.Text);
                Row(lastPanel, "Money", HudFormat.FormatMoney(last.money), UiStyle.Green);
                Row(lastPanel, "Ended", CauseLabel(last.cause), UiStyle.Text);
                Row(lastPanel, "Seed", last.seed.ToString(), UiStyle.TextDim);
            }
            else lastPanel.Add(UiStyle.MakeLabel("No run finished yet.", fontSize * 0.85f, UiStyle.TextDim));
            panel.Add(lastPanel);

            var footer = UiStyle.Row();
            footer.style.justifyContent = Justify.FlexEnd;
            footer.style.marginTop = 14;
            var back = UiStyle.MakeButton("Back", Close, fontSize, 160f);
            footer.Add(back);
            panel.Add(footer);

            overlay.Add(panel);
            ui.MenuLayer.Add(overlay);
            if (ui.Navigation != null)
            {
                group = ui.Navigation.Push("stats", Close);
                ui.Navigation.Add(group, back);
            }
            visible = true;
        }

        public void Hide()
        {
            if (!visible) return;
            visible = false;
            var ui = UiRoot.Current;
            if (ui != null && ui.Navigation != null && group != null) ui.Navigation.Pop(group);
            group = null;
            if (overlay != null) overlay.RemoveFromHierarchy();
            overlay = null;
        }

        void Close()
        {
            var cb = onClose;
            onClose = null;
            Hide();
            cb?.Invoke();
        }

        VisualElement Column(VisualElement parent, string title)
        {
            var c = UiStyle.MakePanel(16f, UiStyle.PanelBg, 10f);
            c.style.flexGrow = 1; c.style.flexBasis = 0;
            c.style.marginRight = 12;
            c.Add(UiStyle.MakeLabel(title, fontSize * 0.8f, UiStyle.Magenta, FontStyle.Bold));
            parent.Add(c);
            return c;
        }

        void Row(VisualElement parent, string label, string value, Color valueColor)
        {
            var row = UiStyle.Row(3f);
            row.style.justifyContent = Justify.SpaceBetween;
            row.Add(UiStyle.MakeLabel(label, fontSize * 0.9f, UiStyle.TextDim));
            row.Add(UiStyle.MakeLabel(value, fontSize, valueColor, FontStyle.Bold, TextAnchor.MiddleRight));
            parent.Add(row);
            rowCount++;
        }

        /// <summary>Readable form of the save's lastRun.cause.</summary>
        public static string CauseLabel(string cause)
        {
            switch (cause)
            {
                case "crash": return "Crashed";
                case "caught": return "Caught by the police";
                case "quit": return "Quit to the menu";
                default: return "-";
            }
        }
    }
}
