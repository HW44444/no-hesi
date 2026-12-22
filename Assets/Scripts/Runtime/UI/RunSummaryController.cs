using NoHesi.Core;
using NoHesi.Core.UI;
using NoHesi.Police;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Run summary screen (design §2.5): shown after <see cref="RunEvents.RunEnded"/> with counting-up
    /// numbers for distance and every money line, the bonus breakdown (wheelies in metres / feet, near misses
    /// with the best combo), cause of failure, a badge for every personal best the run beat and Retry / Shop /
    /// Menu buttons. The save has already been credited and written by the SaveSystem when the event fires, so
    /// nothing here touches the wallet; for the same reason the personal bests are snapshotted when the run
    /// starts, because by the time the screen is built the save already holds the new ones. The buttons ignore
    /// input for <see cref="inputLockoutS"/> and until the riding keys are released, so a brake or steering key
    /// still held after the crash cannot dismiss the screen.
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
        [Tooltip("Seconds the buttons ignore keyboard / gamepad input after the screen appears (unscaled). They also wait for every navigation and submit key to be released: Space (brake) and A / D (steer) are menu keys too.")] public float inputLockoutS = 0.8f;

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
        BestsSnapshot bestsBefore;
        readonly string[] bestLabels = new string[RunBests.MaxLabels];

        public bool IsShown => shown;
        public RunSummary Current => current;
        /// <summary>Personal bests the shown run beat (distance, top speed, wheelie, combo, payout).</summary>
        public BeatenBests Beaten { get; private set; }

        void Awake()
        {
            for (int i = 0; i < moneyAnims.Length; i++) moneyAnims[i] = new CountUpAnimator();
        }

        void OnEnable()
        {
            RunEvents.RunEnded += OnRunEnded;
            RunEvents.RunStarted += CaptureBests;
            CaptureBests();
        }

        void OnDisable()
        {
            RunEvents.RunEnded -= OnRunEnded;
            RunEvents.RunStarted -= CaptureBests;
            if (shown) Hide();
            pending = null;
        }

        /// <summary>
        /// Remembers the save's personal bests as they are now (run start). The SaveSystem credits the run inside
        /// RunEnded, before this component hears of it, so afterwards the save can no longer tell which were beaten.
        /// </summary>
        public void CaptureBests()
        {
            var save = GameServices.Save;
            bestsBefore = save != null && save.Data != null ? BestsSnapshot.From(save.Data.stats) : default;
        }

        void OnRunEnded(RunSummary s)
        {
            if (!showOnRunEnded || s == null) return;
            pending = s;
            delayTimer = showDelayS;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            // The save service can appear after this component (a scene started without the boot scene).
            if (!bestsBefore.Valid && pending == null && !shown) CaptureBests();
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
            // Personal bests that were beaten (design §2.5), against the bests as they stood when the run started.
            Beaten = RunBests.Beaten(s, bestsBefore);
            int badges = RunBests.Labels(Beaten, bestLabels);
            if (badges > 0)
            {
                var badgeRow = UiStyle.Row();
                badgeRow.style.flexWrap = Wrap.Wrap;
                badgeRow.style.marginTop = 6;
                for (int i = 0; i < badges; i++)
                {
                    var badge = UiStyle.MakeLabel("★ " + bestLabels[i], rowFontSize, UiStyle.Amber, FontStyle.Bold);
                    badge.style.marginRight = 22;
                    badgeRow.Add(badge);
                }
                panel.Add(badgeRow);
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
            // Wheelies are tens to hundreds of metres: whole metres / feet, not the odometer's tenths of a kilometre.
            Stat(left, "Wheelies", s.wheelieCount.ToString() + (s.wheelieCount > 0 ? "  (" + HudFormat.FormatShortDistance(s.totalWheelieM, units) + " total)" : ""));
            if (s.wheelieCount > 0) Stat(left, "Longest wheelie", HudFormat.FormatShortDistance(s.longestWheelieM, units) + ", " + HudFormat.FormatDuration(s.longestWheelieS) + ", " + Mathf.RoundToInt(s.maxWheelieAngleDeg) + "° max");
            if (s.loopOuts > 0) Stat(left, "Loop-outs", s.loopOuts.ToString());
            Stat(left, "Near misses", HudFormat.FormatCountWithCombo(s.nearMisses, s.bestCombo));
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
                group = ui.Navigation.Push("summary", null, 3, Mathf.Max(0f, inputLockoutS));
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
