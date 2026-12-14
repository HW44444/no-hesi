using NoHesi.Core;
using NoHesi.Core.UI;
using NoHesi.Police;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Run summary screen (design §2.5): shown after <see cref="RunEvents.RunEnded"/> with counting-up
    /// numbers for distance and every money line, the bonus breakdown, cause of failure, a NEW BEST
    /// badge and Retry / Shop / Menu buttons. The save has already been written by the SaveSystem when the
    /// event fires, so nothing here touches the wallet.
    /// </summary>
    [DefaultExecutionOrder(410)]
    public sealed class RunSummaryController : MonoBehaviour
    {
        [Header("Scenes")]
        [Tooltip("Scene reloaded by Retry when there is no RunDirector (empty = reload the active scene).")] public string gameplaySceneName = "";
        [Tooltip("Scene loaded by the Shop button.")] public string shopSceneName = UiScenes.Shop;
        [Tooltip("Scene loaded by the Menu button.")] public string menuSceneName = UiScenes.MainMenu;

        [Header("Presentation")]
        [Tooltip("Seconds after the run ends before the summary appears (crash cam / CAUGHT overlay are handled by the director).")] public float showDelayS = 0.5f;
        [Tooltip("Fraction of the remaining difference the counters close per second.")] public float countFraction = 3f;
        [Tooltip("Minimum counting rate (units per second).")] public float countMinRate = 40f;
        [Tooltip("Title font size.")] public float titleFontSize = 56f;
        [Tooltip("Row font size.")] public float rowFontSize = 26f;
        [Tooltip("Show the summary automatically on RunEnded.")] public bool showOnRunEnded = true;

        readonly CountUpAnimator distAnim = new CountUpAnimator();
        readonly CountUpAnimator[] moneyAnims = new CountUpAnimator[6];
        readonly Label[] moneyLabels = new Label[6];
        readonly long[] moneyShown = new long[6];
        Label distLabel;
        int distShown = -1;
        VisualElement overlay;
        UiNavigation.FocusGroup group;
        RunSummary pending, current;
        float delayTimer;
        bool shown;
        SpeedUnit units = SpeedUnit.Kmh;

        public bool IsShown => shown;
        public RunSummary Current => current;

        void Awake()
        {
            for (int i = 0; i < moneyAnims.Length; i++) moneyAnims[i] = new CountUpAnimator();
        }

        void OnEnable() { RunEvents.RunEnded += OnRunEnded; }
        void OnDisable() { RunEvents.RunEnded -= OnRunEnded; if (shown) Hide(); pending = null; }

        void OnRunEnded(RunSummary s)
        {
            if (!showOnRunEnded || s == null) return;
            pending = s;
            delayTimer = showDelayS;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (pending != null)
            {
                delayTimer -= dt;
                if (delayTimer <= 0f) { var s = pending; pending = null; Show(s); }
            }
            if (!shown) return;
            if (distAnim.Step(dt) || distShown < 0)
            {
                int t = (int)distAnim.Displayed;
                if (t != distShown) { distShown = t; distLabel.text = HudFormat.FormatTenths(t); }
            }
            for (int i = 0; i < moneyAnims.Length; i++)
            {
                if (moneyLabels[i] == null) continue;
                if (moneyAnims[i].Step(dt) || moneyShown[i] != moneyAnims[i].Displayed)
                {
                    moneyShown[i] = moneyAnims[i].Displayed;
                    moneyLabels[i].text = HudFormat.FormatMoney(moneyShown[i]);
                }
            }
        }

        /// <summary>Builds and shows the screen for a summary (also usable without the event, e.g. tests).</summary>
        public void Show(RunSummary s)
        {
            var ui = UiRoot.EnsureExists();
            if (ui == null || !ui.IsReady || s == null) return;
            if (shown) Hide();
            current = s;
            var save = GameServices.Save;
            units = save != null && save.Data != null ? save.Data.settings.speedUnit : SpeedUnit.Kmh;

            overlay = UiStyle.MakeOverlay(UiStyle.Overlay);
            var panel = UiStyle.MakePanel(32f, UiStyle.PanelBgSolid, 12f);
            panel.style.width = 980;
            var title = UiStyle.MakeLabel(HudFormat.EndReasonTitle(s.endReason, s.crashCause), titleFontSize, s.endReason == RunEndReason.Caught ? UiStyle.PoliceBlue : UiStyle.Danger, FontStyle.Bold);
            panel.Add(title);
            var desc = UiStyle.MakeLabel(HudFormat.EndReasonDescription(s, units), rowFontSize, UiStyle.TextDim);
            desc.style.whiteSpace = WhiteSpace.Normal;
            panel.Add(desc);
            if (s.IsNewBestDistance)
            {
                var badge = UiStyle.MakeLabel("★ NEW BEST DISTANCE", rowFontSize, UiStyle.Amber, FontStyle.Bold);
                badge.style.marginTop = 6;
                panel.Add(badge);
            }

            var columns = UiStyle.Row();
            columns.style.alignItems = Align.FlexStart;
            columns.style.marginTop = 16;
            var left = UiStyle.Column(); left.style.flexGrow = 1; left.style.marginRight = 24;
            var right = UiStyle.Column(); right.style.flexGrow = 1;
            columns.Add(left); columns.Add(right);
            panel.Add(columns);

            // ---- run stats ----
            Header(left, "RUN");
            var distRow = StatRow(left, "Distance");
            distLabel = UiStyle.MakeLabel("0.0", rowFontSize, UiStyle.Text, FontStyle.Bold);
            distRow.Add(distLabel);
            distRow.Add(UiStyle.MakeLabel(" " + Units.DistanceLabel(units), rowFontSize * 0.8f, UiStyle.TextDim));
            distAnim.FractionPerSecond = countFraction; distAnim.MinUnitsPerSecond = countMinRate;
            distAnim.Snap(0); distAnim.SetTarget(HudFormat.DistanceTenths(s.distanceM, units)); distShown = -1;
            Stat(left, "Time", HudFormat.FormatDuration(s.durationS));
            Stat(left, "Top speed", HudFormat.FormatSpeedWithUnit(s.topSpeedMs, units));
            Stat(left, "Average speed", HudFormat.FormatSpeedWithUnit(s.averageSpeedMs, units));
            Stat(left, "Max lean", Mathf.RoundToInt(s.maxLeanDeg) + "°");

            Header(left, "BONUSES");
            Stat(left, "Wheelies", s.wheelieCount.ToString() + (s.wheelieCount > 0 ? "  (" + HudFormat.FormatDistanceWithUnit(s.totalWheelieM, units) + " total)" : ""));
            if (s.wheelieCount > 0) Stat(left, "Longest wheelie", HudFormat.FormatDistanceWithUnit(s.longestWheelieM, units) + ", " + HudFormat.FormatDuration(s.longestWheelieS) + ", " + Mathf.RoundToInt(s.maxWheelieAngleDeg) + "° max");
            if (s.loopOuts > 0) Stat(left, "Loop-outs", s.loopOuts.ToString());
            Stat(left, "Near misses", s.nearMisses.ToString());
            Stat(left, "Lane splits", s.laneSplits.ToString());

            // ---- money ----
            Header(right, "MONEY");
            MoneyRow(right, 0, "Distance", s.moneyDistance);
            MoneyRow(right, 1, "Wheelies", s.moneyWheelies);
            MoneyRow(right, 2, "Near misses", s.moneyNearMisses);
            MoneyRow(right, 3, "Lane splits", s.moneyLaneSplits);
            MoneyRow(right, 4, "Milestones", s.moneyLongRunBonus);
            var totalRow = MoneyRow(right, 5, "EARNED", s.moneyTotal);
            totalRow.style.marginTop = 8;
            moneyLabels[5].style.color = UiStyle.Green;
            moneyLabels[5].style.fontSize = rowFontSize * 1.3f;
            long wallet = save != null && save.Data != null ? save.Data.money : 0L;
            var walletRow = StatRow(right, "Wallet");
            walletRow.Add(UiStyle.MakeLabel(HudFormat.FormatMoney(wallet), rowFontSize, UiStyle.Cyan, FontStyle.Bold));
            if (save != null && save.Data != null)
            {
                Header(right, "BESTS");
                Stat(right, "Best distance", HudFormat.FormatDistanceWithUnit(save.Data.stats.bestDistanceM, units));
                Stat(right, "Top speed ever", HudFormat.FormatSpeedWithUnit(save.Data.stats.topSpeedMs, units));
                Stat(right, "Runs", save.Data.stats.runs.ToString());
            }

            // ---- buttons ----
            var buttons = UiStyle.Row();
            buttons.style.justifyContent = Justify.Center;
            buttons.style.marginTop = 20;
            var retry = UiStyle.MakeButton("Retry", Retry, rowFontSize + 2f, 220f);
            var shop = UiStyle.MakeButton("Shop", () => UiScenes.SaveAndLoad(shopSceneName), rowFontSize + 2f, 220f);
            var menu = UiStyle.MakeButton("Menu", () => UiScenes.SaveAndLoad(menuSceneName), rowFontSize + 2f, 220f);
            buttons.Add(retry); buttons.Add(shop); buttons.Add(menu);
            panel.Add(buttons);

            overlay.Add(panel);
            ui.MenuLayer.Add(overlay);
            if (ui.Navigation != null)
            {
                group = ui.Navigation.Push("summary", null, 3);
                ui.Navigation.Add(group, retry); ui.Navigation.Add(group, shop); ui.Navigation.Add(group, menu);
            }
            shown = true;
        }

        public void Hide()
        {
            if (!shown) return;
            shown = false;
            var ui = UiRoot.Current;
            if (ui != null && ui.Navigation != null && group != null) ui.Navigation.Pop(group);
            group = null;
            if (overlay != null) overlay.RemoveFromHierarchy();
            overlay = null;
            for (int i = 0; i < moneyLabels.Length; i++) moneyLabels[i] = null;
            distLabel = null;
        }

        void Retry()
        {
            Hide();
            var director = GameServices.Get<RunDirector>();
            if (director != null) director.Restart(); else UiScenes.TryLoad(gameplaySceneName);
        }

        void Header(VisualElement parent, string text)
        {
            var l = UiStyle.MakeLabel(text, rowFontSize * 0.85f, UiStyle.Magenta, FontStyle.Bold);
            l.style.marginTop = 10; l.style.marginBottom = 2;
            parent.Add(l);
        }

        VisualElement StatRow(VisualElement parent, string label)
        {
            var row = UiStyle.Row();
            row.style.justifyContent = Justify.SpaceBetween;
            var l = UiStyle.MakeLabel(label, rowFontSize, UiStyle.TextDim);
            l.style.flexGrow = 1;
            row.Add(l);
            parent.Add(row);
            return row;
        }

        void Stat(VisualElement parent, string label, string value)
        {
            var row = StatRow(parent, label);
            row.Add(UiStyle.MakeLabel(value, rowFontSize, UiStyle.Text, FontStyle.Bold, TextAnchor.MiddleRight));
        }

        VisualElement MoneyRow(VisualElement parent, int index, string label, long target)
        {
            var row = StatRow(parent, label);
            var v = UiStyle.MakeLabel("$0", rowFontSize, UiStyle.Text, FontStyle.Bold, TextAnchor.MiddleRight);
            row.Add(v);
            moneyLabels[index] = v;
            moneyShown[index] = long.MinValue;
            var a = moneyAnims[index];
            a.FractionPerSecond = countFraction; a.MinUnitsPerSecond = countMinRate;
            a.Snap(0); a.SetTarget(target);
            return row;
        }
    }
}
