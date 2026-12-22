using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Police;
using NoHesi.Core.UI;
using NoHesi.Police;
using NoHesi.Traffic;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// In-run HUD (design §13.1): digital speedometer with unit label and minimum-speed readout, gear,
    /// tachometer arc with redline zone, odometer and run distance, wallet and animated run money with
    /// combo, minimap drawn from the road centreline (rotates with the heading, orange lane-drop tapers, traffic /
    /// police markers), upcoming-turn strip, police warning (pulsing red/blue border, threat bar, SPEED UP),
    /// wheelie balance gauge (visible only while the front wheel is up; purely descriptive), notification
    /// toasts (top centre, above the central 40 % of the screen the design keeps clear), reward popups that fly
    /// in beside the money readout, and a rain/visor droplet overlay. Gauges repaint every frame; text is coalesced at
    /// <see cref="textRefreshHz"/> and only rebuilt when a displayed value changes, through int→string caches.
    /// Resolves every dependency through GameServices and tolerates each one being absent.
    /// </summary>
    [DefaultExecutionOrder(400)]
    public sealed class HudController : MonoBehaviour
    {
        [Header("Refresh")]
        [Tooltip("Text update rate (Hz). Gauges update every frame regardless.")] public float textRefreshHz = 30f;
        [Tooltip("Seconds between attempts to resolve missing services (player, road, run clock…).")] public float serviceRetryS = 0.5f;

        [Header("Layout (reference 1920×1080 pixels)")]
        [Tooltip("Distance of the HUD groups from the screen edges.")] public float edgeMargin = 36f;
        [Tooltip("Speed digits font size.")] public float speedFontSize = 112f;
        [Tooltip("Unit / small label font size.")] public float smallFontSize = 24f;
        [Tooltip("Gear label font size.")] public float gearFontSize = 60f;
        [Tooltip("Keep only speed, police warning and wheelie gauge (design 'Minimal HUD'). Overwritten from the saved setting while useSavedMinimalHud is on and there is a save.")] public bool minimalHud = false;
        [Tooltip("Follow the saved 'Minimal HUD' setting (off: the value above, or the one set with SetMinimalHud).")] public bool useSavedMinimalHud = true;
        [Tooltip("Read the speed unit from the saved settings every text tick (off: the unit set with SetUnits).")] public bool useSavedUnits = true;
        [Tooltip("Flip MPH / KM/H when the units action is pressed during a run (RiderInput.UnitsToggle, design §3.1) and store it in the save.")] public bool handleUnitsToggle = true;
        [Tooltip("Toast the new unit when it is toggled in-run.")] public bool toastUnitsToggle = true;

        [Header("Tachometer")]
        [Tooltip("Diameter of the tachometer arc (px). 280 on a 36 px margin keeps the dial just below the central 40 % of the screen (which ends 324 px above the bottom edge).")] public float tachSizePx = 280f;
        [Tooltip("Ring thickness (px).")] public float tachThicknessPx = 10f;
        [Tooltip("Angle of 0 rpm, degrees clockwise from 12 o'clock.")] public float tachStartDeg = -135f;
        [Tooltip("Sweep of the dial (degrees).")] public float tachSweepDeg = 270f;
        [Tooltip("Headroom above the redline shown on the dial (fraction).")] public float tachHeadroom = 0.08f;
        [Tooltip("Fraction of the redline where the sweep colour starts turning red.")] [Range(0.5f, 1f)] public float redlineWarnFraction = 0.9f;
        [Tooltip("Limiter flash frequency (Hz).")] public float limiterFlashHz = 8f;

        [Header("Minimap")]
        [Tooltip("Minimap square size (px).")] public float minimapSizePx = 240f;
        [Tooltip("Half-extent shown at rest (m).")] public float minimapExtentMinM = 160f;
        [Tooltip("Half-extent shown at speed (m). The road ahead of the marker is (1 + look-ahead) × this: 650 with look-ahead 0.55 is the design's 1 km.")] public float minimapExtentMaxM = 650f;
        [Tooltip("Speed at which the extent reaches its maximum (m/s).")] public float minimapExtentSpeedMs = 70f;
        [Tooltip("How far down the player marker sits (0 = centre, 1 = bottom edge).")] [Range(0f, 0.9f)] public float minimapLookAhead = 0.55f;
        [Tooltip("Road sampled this far behind the player (m).")] public float minimapBehindM = 120f;
        [Tooltip("Centreline sample spacing (m).")] public float minimapStepM = 10f;
        [Tooltip("Centreline refresh rate (Hz); markers and rotation update every frame.")] public float minimapRefreshHz = 10f;
        [Tooltip("Lane-drop taper length drawn for a road that does not state its own (m).")] public float minimapTaperFallbackM = 60f;

        [Header("Upcoming events")]
        [Tooltip("Lookahead for the upcoming strip (m).")] public float upcomingLookaheadM = 600f;
        [Tooltip("Distance readout rounding (m).")] public float upcomingDistanceStepM = 10f;
        [Tooltip("Distance readout rounding in MPH mode, where the strip counts in feet (ft).")] public float upcomingDistanceStepFt = 50f;
        [Tooltip("Distance at which the next event is drawn at full brightness (m).")] public float upcomingUrgentM = 300f;
        [Tooltip("A strip row asks the road for the lane-drop side again when its event has moved by more than this (m), i.e. when the row shows another taper.")] public float upcomingDropResampleM = 5f;
        [Tooltip("Events nearer than this (m) are no longer listed: the road reports the curve / tunnel / taper the bike is already in at 0 m for its whole length.")] public float upcomingMinAheadM = 5f;

        [Header("Police warning")]
        [Tooltip("Threat above which the POLICE tag and meter show.")] [Range(0f, 1f)] public float policeTagAbove = 0.4f;
        [Tooltip("Threat above which the border strobes red/blue.")] [Range(0f, 1f)] public float policeStrobeAbove = 0.7f;
        [Tooltip("Pulse rate of the border and SPEED UP text (Hz).")] public float policePulseHz = 1.5f;
        [Tooltip("Strobe rate at high threat (Hz).")] public float policeStrobeHz = 4f;
        [Tooltip("Border width (px).")] public float policeBorderPx = 12f;

        [Header("Caught overlay (design §10.4)")]
        [Tooltip("Show the full-screen CAUGHT overlay between the police verdict and the run summary (RunDirector.caughtDelayS). The run is decided by then, so it may cover the road.")] public bool showCaughtOverlay = true;
        [Tooltip("Text of the overlay.")] public string caughtText = "CAUGHT";
        [Tooltip("Font size of the overlay text.")] public float caughtFontSize = 170f;
        [Tooltip("Opacity of the dark tint behind the text.")] [Range(0f, 1f)] public float caughtTintAlpha = 0.55f;
        [Tooltip("Fade-in of the overlay (s, unscaled).")] public float caughtFadeInS = 0.25f;
        [Tooltip("Fade-out of the overlay once the run has ended and the summary takes over (s, unscaled).")] public float caughtFadeOutS = 0.4f;

        [Header("Wheelie gauge")]
        [Tooltip("Gauge height (px). Design: 80.")] public float gaugeHeightPx = 80f;
        [Tooltip("Gauge width (px).")] public float gaugeWidthPx = 30f;
        [Tooltip("θ/θ_b where the marker turns amber.")] public float gaugeCautionAt = 0.85f;
        [Tooltip("θ/θ_b where the marker turns red (the balance point).")] public float gaugeDangerAt = 1.0f;
        [Tooltip("θ/θ_b at the top of the gauge.")] public float gaugeTop = 1.3f;
        [Tooltip("Fade-in when the front wheel lifts (s).")] public float gaugeFadeInS = 0.1f;
        [Tooltip("Fade-out after touchdown (s).")] public float gaugeFadeOutS = 0.6f;
        [Tooltip("Fraction of the bike lean the gauge rotates with (reads naturally in first person).")] [Range(0f, 1f)] public float gaugeLeanFollow = 0.5f;

        [Header("Money")]
        [Tooltip("Fraction of the remaining money difference counted per second.")] public float moneyCountFraction = 4f;
        [Tooltip("Minimum counting rate (units per second).")] public float moneyMinRate = 60f;

        [Header("Toasts (notifications, top centre)")]
        [Tooltip("Toasts kept alive at once (older ones are dropped).")] public int toastCapacity = 6;
        [Tooltip("Newest toasts drawn at once. Three rows of the default font fit above the central 40 % of the screen.")] [Range(1, 6)] public int toastMaxVisible = 3;
        [Tooltip("Seconds a toast stays fully visible.")] public float toastHoldS = 1.0f;
        [Tooltip("Fade-out seconds (design: 1.5 s total).")] public float toastFadeS = 0.5f;
        [Tooltip("Toast font size.")] public float toastFontSize = 34f;
        [Tooltip("Bottom edge of the toast column (fraction of the screen height from the top). The column grows upward from here, so it never enters the central 40 % × 40 % the design reserves for the road (which starts at 0.30).")] [Range(0.1f, 0.3f)] public float toastBottomFraction = 0.29f;

        [Header("Reward popups (beside the money, top left)")]
        [Tooltip("Show reward popups for near misses, lane splits and wheelies.")] public bool showRewardPopups = true;
        [Tooltip("Reward popups drawn at once under the money readout.")] [Range(1, 6)] public int rewardMaxVisible = 3;
        [Tooltip("Reward popup font size.")] public float rewardFontSize = 26f;
        [Tooltip("Seconds a popup takes to fly from the event on the road to its place by the money (unscaled).")] public float rewardFlyInS = 0.4f;
        [Tooltip("Start relative to the resting place (px, +x right, +y down) of a popup whose event has no place on the screen (no camera, or pushed from code).")] public Vector2 rewardFlyFromPx = new Vector2(260f, 110f);
        [Tooltip("Distance beside the bike (m) a near-miss popup comes from when the passed vehicle is not known any more.")] public float nearMissSideM = 1.5f;

        [Header("Visor / rain overlay")]
        [Tooltip("Draw a droplet overlay whose opacity follows IWeatherState.VisorDroplets.")] public bool visorOverlay = true;
        [Tooltip("Overlay opacity at full droplet coverage.")] [Range(0f, 1f)] public float visorMaxAlpha = 0.5f;
        [Tooltip("Show only in third person when the camera's HelmetOverlay exists (it draws the first-person droplets itself).")] public bool visorThirdPersonOnlyWithHelmetOverlay = true;
        [Tooltip("Generated droplet texture size (px, square).")] public int visorTextureSize = 256;
        [Tooltip("Droplets baked into the texture.")] public int visorDropletCount = 180;
        [Tooltip("Seed of the droplet layout.")] public int visorSeed = 11;

        // ---- services ----
        IPlayerMotorcycle player;
        IRunClock run;
        RunDirector director;
        IRoadNetwork road;
        IWeatherState weather;
        ISaveService save;
        TrafficManager traffic;
        PoliceSystem policeSystem;
        float serviceTimer;

        // ---- elements ----
        VisualElement root, topLeft, topLeftColumn, topRight, bottomCenter, bottomLeft, policeWidget, policeBorder, visor, toastColumn, caughtOverlay;
        Label walletLabel, runMoneyLabel, comboLabel;
        Label speedLabel, unitLabel, gearLabel, rpmLabel, minLabel, minCaption, runDistLabel, runDistUnit, odoLabel, odoUnit;
        Label policeTag, speedUpLabel, caughtLabel;
        VisualElement threatBar;
        Label[] upGlyph, upText, upDist, upUnit;
        VisualElement[] upRows;
        TachometerElement tach;
        MinimapElement minimap;
        WheelieGaugeElement gauge;
        /// <summary>Lane changes on the stretch the minimap shows: where each taper starts (m) and the lanes it adds (+) or drops (−).</summary>
        readonly float[] taperStarts = new float[12], taperChanges = new float[12];

        /// <summary>The labels of one toast queue and what each currently shows (so text is only rebuilt on change).</summary>
        sealed class ToastView
        {
            public Label[] Labels;
            public string[] Text;
            public int[] Repeats;
            public long[] Amount;
            public float[] Fly;
        }
        ToastView toastView, rewardView;
        Texture2D visorTexture;

        // ---- models ----
        readonly IntStringCache intCache = new IntStringCache(2500);
        readonly CountUpAnimator moneyAnim = new CountUpAnimator();
        ToastQueue toasts, rewards;
        readonly List<RoadEvent> events = new List<RoadEvent>(16);
        RunStatsSnapshot snapshot;
        SpeedUnit units = SpeedUnit.Kmh;
        BikeSpec lastSpec;
        float dialMaxRpm = 16000f;
        float textTimer, minimapTimer;
        float gaugeAlpha, caughtAlpha;
        int lastSpeed = -1, lastGear = -1, lastRpmHundreds = -1, lastMin = -1, lastRunTenths = -1, lastOdoTenths = -1, lastComboTenths = -1;
        long lastWallet = long.MinValue, lastRunMoneyShown = long.MinValue;
        SpeedUnit lastUnits = (SpeedUnit)(-1);
        bool lastDigitsAmber, lastMinVisible = true;
        const int UpcomingRows = 2;
        readonly string[] lastUpGlyph = new string[UpcomingRows], lastUpLabel = new string[UpcomingRows];
        readonly int[] lastUpDist = new int[UpcomingRows], lastUpTint = new int[UpcomingRows];
        readonly float[] upDropAtM = new float[UpcomingRows];
        readonly bool[] upDropOnLeft = new bool[UpcomingRows], upRowShown = new bool[UpcomingRows];
        bool built;
        bool minimapShown = true;
        float odoBaseM;
        bool odoBaseSet;
        long walletBase;            // the wallet at the start of the run
        bool walletBaseSet;
        bool settingsSaveDirty;
        MotorcycleController unitsSource;
        bool pendingUnitsToggle, prevPolledUnitsToggle;

        public VisualElement Root => root;
        public string SpeedText => speedLabel != null ? speedLabel.text : "";
        public string GearText => gearLabel != null ? gearLabel.text : "";
        /// <summary>Odometer readout: lifetime distance at the start of the run plus the run's distance, in the display unit.</summary>
        public string OdometerText => odoLabel != null ? odoLabel.text : "";
        /// <summary>Wallet readout: the money at the start of the run (the run's own is beside it).</summary>
        public string WalletText => walletLabel != null ? walletLabel.text : "";
        /// <summary>The notification toast column (its bottom edge sits above the screen centre).</summary>
        public VisualElement ToastColumn => toastColumn;
        public SpeedUnit DisplayUnit => units;
        public MinimapElement Minimap => minimap;
        public WheelieGaugeElement WheelieGauge => gauge;
        public TachometerElement Tachometer => tach;
        public float WheelieGaugeAlpha => gaugeAlpha;
        /// <summary>Notification toasts and reward popups alive right now.</summary>
        public int ToastCount => (toasts != null ? toasts.Count : 0) + (rewards != null ? rewards.Count : 0);
        /// <summary>Reward popups (near miss / lane split / wheelie) alive right now.</summary>
        public int RewardCount => rewards != null ? rewards.Count : 0;
        public bool IsBuilt => built;
        /// <summary>Opacity of the CAUGHT overlay (0 = hidden).</summary>
        public float CaughtOverlayAlpha => caughtAlpha;
        /// <summary>Text of the newest reward popup label on screen, with repeats and amount ("" = none).</summary>
        public string RewardText
        {
            get
            {
                if (rewardView == null) return "";
                for (int i = rewardView.Labels.Length - 1; i >= 0; i--) if (rewardView.Text[i] != null) return rewardView.Labels[i].text;
                return "";
            }
        }
        /// <summary>Distance text of an upcoming-strip row with its unit ("" while the row is hidden).</summary>
        public string UpcomingDistance(int row) => upRows != null && row >= 0 && row < upRows.Length && upRowShown[row] ? upDist[row].text + upUnit[row].text : "";
        /// <summary>Glyph of an upcoming-strip row ("" while the row is hidden).</summary>
        public string UpcomingGlyph(int row) => upRows != null && row >= 0 && row < upRows.Length && upRowShown[row] ? upGlyph[row].text : "";
        /// <summary>Label of an upcoming-strip row ("" while the row is hidden).</summary>
        public string UpcomingLabel(int row) => upRows != null && row >= 0 && row < upRows.Length && upRowShown[row] ? upText[row].text : "";
        /// <summary>True while the unit toggled in-run has not been written to the save file yet (the write waits until the run is paused or over).</summary>
        public bool HasUnsavedSettings => settingsSaveDirty;

        void Awake()
        {
            toasts = new ToastQueue(Mathf.Max(1, toastCapacity));
            rewards = new ToastQueue(Mathf.Max(1, toastCapacity));
            ApplyTimings();
            intCache.Prewarm();
        }

        /// <summary>Hands the timing fields to the models. Every frame, so edits in the Inspector (or right after AddComponent) take effect.</summary>
        void ApplyTimings()
        {
            toasts.HoldS = rewards.HoldS = toastHoldS;
            toasts.FadeS = rewards.FadeS = toastFadeS;
            moneyAnim.FractionPerSecond = moneyCountFraction;
            moneyAnim.MinUnitsPerSecond = moneyMinRate;
        }

        void OnEnable()
        {
            RunEvents.Notification += OnNotification;
            RunEvents.NearMiss += OnNearMiss;
            RunEvents.LaneSplit += OnLaneSplit;
            RunEvents.WheelieEnded += OnWheelieEnded;
            RunEvents.RunStarted += OnRunStarted;
            RunEvents.RunEnded += OnRunEnded;
            Build();
        }

        void OnDisable()
        {
            RunEvents.Notification -= OnNotification;
            RunEvents.NearMiss -= OnNearMiss;
            RunEvents.LaneSplit -= OnLaneSplit;
            RunEvents.WheelieEnded -= OnWheelieEnded;
            RunEvents.RunStarted -= OnRunStarted;
            RunEvents.RunEnded -= OnRunEnded;
            BindUnitsSource(null);
            FlushSettingsSave(true);
            if (root != null) root.RemoveFromHierarchy();
            if (toastColumn != null) toastColumn.RemoveFromHierarchy();
            root = null; toastColumn = null; built = false;
        }

        void OnDestroy()
        {
            if (visorTexture != null) Destroy(visorTexture);
        }

        // ------------------------------------------------------------------ public API

        /// <summary>Binds a specific bike (tests, split views); otherwise GameServices.Player is used.</summary>
        public void Bind(IPlayerMotorcycle p) { player = p; lastSpec = null; ResolveServices(); }
        public void BindRunClock(IRunClock clock) { run = clock; }

        /// <summary>Fixes the display unit (and stops reading it from the save).</summary>
        public void SetUnits(SpeedUnit unit) { units = unit; useSavedUnits = false; }

        /// <summary>Rebuilds every text now (tests; otherwise texts refresh at textRefreshHz).</summary>
        public void ForceTextRefresh() { ResolveServices(); UpdateTexts(Time.unscaledDeltaTime); }

        /// <summary>Fixes the minimal HUD on or off (and stops reading it from the save).</summary>
        public void SetMinimalHud(bool minimal) { useSavedMinimalHud = false; minimalHud = minimal; ApplyVisibility(); }

        // ------------------------------------------------------------------ build

        void Build()
        {
            var ui = UiRoot.EnsureExists();
            if (ui == null || !ui.IsReady) return;
            if (root != null) root.RemoveFromHierarchy();
            root = ui.CreateLayer("hud", ui.HudLayer);
            // The elements below are new: every "last shown" value must be forgotten, or values that did not change
            // since the previous build (re-enabled HUD) would stay at the labels' placeholder texts.
            ResetDisplayCaches();

            // --- police border (behind everything else in the HUD) ---
            policeBorder = new VisualElement { pickingMode = PickingMode.Ignore };
            UiStyle.Absolute(policeBorder, 0, 0, 0, 0);
            UiStyle.SetBorder(policeBorder, policeBorderPx, UiStyle.Transparent);
            root.Add(policeBorder);

            // --- visor droplets ---
            visor = new VisualElement { pickingMode = PickingMode.Ignore };
            UiStyle.Absolute(visor, 0, 0, 0, 0);
            if (visorOverlay)
            {
                if (visorTexture != null) Destroy(visorTexture);
                visorTexture = HelmetOverlay.GenerateDroplets(Mathf.Clamp(visorTextureSize, 32, 1024), Mathf.Max(1, visorDropletCount), visorSeed, 2f, 7f);
                visor.style.backgroundImage = new StyleBackground(visorTexture);
            }
            visor.style.opacity = 0f;
            root.Add(visor);

            // --- top-left: money, with the reward popups stacked under it ---
            topLeftColumn = UiStyle.Column();
            UiStyle.Absolute(topLeftColumn, left: edgeMargin, top: edgeMargin);
            topLeftColumn.style.alignItems = Align.FlexStart;
            topLeft = UiStyle.MakePanel(14f, UiStyle.PanelBg);
            topLeft.style.flexDirection = FlexDirection.Row;
            topLeft.style.alignItems = Align.Center;
            walletLabel = UiStyle.MakeLabel("$0", 40f, UiStyle.Text, FontStyle.Bold);
            runMoneyLabel = UiStyle.MakeLabel("+$0", 30f, UiStyle.Green, FontStyle.Bold);
            runMoneyLabel.style.marginLeft = 14;
            comboLabel = UiStyle.MakeLabel("", 26f, UiStyle.Magenta, FontStyle.Bold);
            comboLabel.style.marginLeft = 12;
            topLeft.Add(walletLabel); topLeft.Add(runMoneyLabel); topLeft.Add(comboLabel);
            topLeftColumn.Add(topLeft);
            rewardView = MakeToastView(topLeftColumn, Mathf.Min(rewards.Capacity, Mathf.Max(1, rewardMaxVisible)), rewardFontSize, 6f, TextAnchor.MiddleLeft);
            root.Add(topLeftColumn);

            // --- top-right: upcoming strip ---
            topRight = UiStyle.MakePanel(12f, UiStyle.PanelBg);
            UiStyle.Absolute(topRight, right: edgeMargin, top: edgeMargin);
            topRight.style.minWidth = 300;
            upRows = new VisualElement[UpcomingRows]; upGlyph = new Label[UpcomingRows]; upText = new Label[UpcomingRows]; upDist = new Label[UpcomingRows]; upUnit = new Label[UpcomingRows];
            for (int i = 0; i < UpcomingRows; i++)
            {
                var row = UiStyle.Row(4f);
                row.style.justifyContent = Justify.FlexEnd;
                upGlyph[i] = UiStyle.MakeLabel("", i == 0 ? 36f : 28f, UiStyle.Cyan, FontStyle.Bold);
                upGlyph[i].style.minWidth = 56; upGlyph[i].style.unityTextAlign = TextAnchor.MiddleCenter;
                upText[i] = UiStyle.MakeLabel("", i == 0 ? 28f : 22f, UiStyle.Text, FontStyle.Bold);
                upText[i].style.marginLeft = 8; upText[i].style.marginRight = 14;
                upDist[i] = UiStyle.MakeLabel("", i == 0 ? 28f : 22f, UiStyle.Text, FontStyle.Normal, TextAnchor.MiddleRight);
                upDist[i].style.minWidth = 70;
                upUnit[i] = UiStyle.MakeLabel(" m", i == 0 ? 22f : 18f, UiStyle.TextDim);
                row.Add(upGlyph[i]); row.Add(upText[i]); row.Add(upDist[i]); row.Add(upUnit[i]);
                topRight.Add(row);
                upRows[i] = row;
                UiStyle.SetVisible(row, false);
            }
            root.Add(topRight);

            // --- bottom-centre: tachometer + speed + gear + distances ---
            bottomCenter = new VisualElement { pickingMode = PickingMode.Ignore };
            UiStyle.Absolute(bottomCenter, bottom: edgeMargin);
            bottomCenter.style.left = Length.Percent(50f);
            bottomCenter.style.translate = new Translate(Length.Percent(-50f), 0f, 0f);
            bottomCenter.style.flexDirection = FlexDirection.Row;
            bottomCenter.style.alignItems = Align.FlexEnd;

            var dial = new VisualElement { pickingMode = PickingMode.Ignore };
            dial.style.width = tachSizePx; dial.style.height = tachSizePx;
            dial.style.alignItems = Align.Center; dial.style.justifyContent = Justify.Center;
            tach = new TachometerElement { Thickness = tachThicknessPx, StartDeg = tachStartDeg, SweepDeg = tachSweepDeg };
            UiStyle.Absolute(tach, 0, 0, 0, 0);
            dial.Add(tach);
            var speedColumn = UiStyle.Column();
            speedColumn.style.alignItems = Align.Center;
            speedLabel = UiStyle.MakeLabel("0", speedFontSize, UiStyle.Text, FontStyle.Bold, TextAnchor.MiddleCenter);
            unitLabel = UiStyle.MakeLabel("KM/H", smallFontSize, UiStyle.TextDim, FontStyle.Bold, TextAnchor.MiddleCenter);
            unitLabel.style.marginTop = -10;
            rpmLabel = UiStyle.MakeLabel("0", smallFontSize * 0.9f, UiStyle.TextDim, FontStyle.Normal, TextAnchor.MiddleCenter);
            var rpmRow = UiStyle.Row();
            var rpmUnit = UiStyle.MakeLabel("00 rpm", smallFontSize * 0.9f, UiStyle.TextDim);
            rpmRow.Add(rpmLabel); rpmRow.Add(rpmUnit);
            speedColumn.Add(speedLabel); speedColumn.Add(unitLabel); speedColumn.Add(rpmRow);
            dial.Add(speedColumn);
            bottomCenter.Add(dial);

            var sideColumn = UiStyle.Column();
            sideColumn.style.marginLeft = 10; sideColumn.style.marginBottom = 20;
            sideColumn.style.alignItems = Align.FlexStart;
            gearLabel = UiStyle.MakeLabel("N", gearFontSize, UiStyle.Cyan, FontStyle.Bold);
            var minRow = UiStyle.Row();
            minCaption = UiStyle.MakeLabel("MIN ", smallFontSize * 0.85f, UiStyle.Danger, FontStyle.Bold);
            minLabel = UiStyle.MakeLabel("0", smallFontSize, UiStyle.Danger, FontStyle.Bold);
            minRow.Add(minCaption); minRow.Add(minLabel);
            var runRow = UiStyle.Row();
            runRow.Add(UiStyle.MakeLabel("RUN ", smallFontSize * 0.85f, UiStyle.TextDim));
            runDistLabel = UiStyle.MakeLabel("0.0", smallFontSize, UiStyle.Text, FontStyle.Bold);
            runDistUnit = UiStyle.MakeLabel(" km", smallFontSize * 0.85f, UiStyle.TextDim);
            runRow.Add(runDistLabel); runRow.Add(runDistUnit);
            var odoRow = UiStyle.Row();
            odoRow.Add(UiStyle.MakeLabel("ODO ", smallFontSize * 0.85f, UiStyle.TextDim));
            odoLabel = UiStyle.MakeLabel("0.0", smallFontSize, UiStyle.Text);
            odoUnit = UiStyle.MakeLabel(" km", smallFontSize * 0.85f, UiStyle.TextDim);
            odoRow.Add(odoLabel); odoRow.Add(odoUnit);
            sideColumn.Add(gearLabel); sideColumn.Add(minRow); sideColumn.Add(runRow); sideColumn.Add(odoRow);
            bottomCenter.Add(sideColumn);
            root.Add(bottomCenter);

            // --- bottom-left: minimap ---
            bottomLeft = UiStyle.MakePanel(6f, UiStyle.PanelBg, 10f);
            UiStyle.Absolute(bottomLeft, left: edgeMargin, bottom: edgeMargin);
            minimap = new MinimapElement { LookAheadFraction = minimapLookAhead };
            minimap.style.width = minimapSizePx; minimap.style.height = minimapSizePx;
            minimap.style.overflow = Overflow.Hidden;
            bottomLeft.Add(minimap);
            root.Add(bottomLeft);

            // --- left: police widget ---
            policeWidget = UiStyle.MakePanel(12f, UiStyle.PanelBg);
            UiStyle.Absolute(policeWidget, left: edgeMargin);
            policeWidget.style.top = Length.Percent(42f);
            policeTag = UiStyle.MakeLabel("POLICE", 34f, UiStyle.Danger, FontStyle.Bold);
            threatBar = UiStyle.MakeBar(220f, 14f, UiStyle.Danger, UiStyle.BarTrack);
            threatBar.style.marginTop = 6;
            speedUpLabel = UiStyle.MakeLabel("▲ SPEED UP ▲", 30f, UiStyle.Amber, FontStyle.Bold);
            speedUpLabel.style.marginTop = 6;
            policeWidget.Add(policeTag); policeWidget.Add(threatBar); policeWidget.Add(speedUpLabel);
            UiStyle.SetVisible(policeWidget, false);
            root.Add(policeWidget);

            // --- bottom-right: wheelie gauge ---
            gauge = new WheelieGaugeElement { Tick01 = WheelieGaugeMath.BalanceTick01(gaugeTop) };
            UiStyle.Absolute(gauge, right: edgeMargin + 40f, bottom: edgeMargin + 60f);
            gauge.style.width = gaugeWidthPx; gauge.style.height = gaugeHeightPx;
            gauge.style.opacity = 0f;
            root.Add(gauge);

            // --- CAUGHT overlay (above the rest of the HUD, below the menus) ---
            caughtOverlay = new VisualElement { pickingMode = PickingMode.Ignore };
            UiStyle.Absolute(caughtOverlay, 0, 0, 0, 0);
            caughtOverlay.style.backgroundColor = new Color(0f, 0.01f, 0.06f, caughtTintAlpha);
            caughtOverlay.style.alignItems = Align.Center; caughtOverlay.style.justifyContent = Justify.Center;
            caughtLabel = UiStyle.MakeLabel(caughtText, caughtFontSize, UiStyle.Danger, FontStyle.Bold, TextAnchor.MiddleCenter);
            caughtLabel.style.letterSpacing = caughtFontSize * 0.08f;
            caughtOverlay.Add(caughtLabel);
            caughtAlpha = 0f;
            UiStyle.SetVisible(caughtOverlay, false);
            root.Add(caughtOverlay);

            // --- toasts (top layer): a column whose bottom edge is fixed above the screen centre and that grows upward ---
            if (toastColumn != null) toastColumn.RemoveFromHierarchy();
            toastColumn = UiStyle.Column();
            toastColumn.pickingMode = PickingMode.Ignore;
            UiStyle.Absolute(toastColumn, left: 0, right: 0);
            toastColumn.style.bottom = Length.Percent((1f - Mathf.Clamp01(toastBottomFraction)) * 100f);
            toastColumn.style.alignItems = Align.Center;
            toastView = MakeToastView(toastColumn, Mathf.Min(toasts.Capacity, Mathf.Max(1, toastMaxVisible)), toastFontSize, 8f, TextAnchor.MiddleCenter);
            ui.ToastLayer.Add(toastColumn);

            built = true;
            ApplyVisibility();
            ResolveServices();
            UpdateTexts(0f);
        }

        /// <summary>Hidden labels (oldest first, top to bottom) for the newest toasts of one queue.</summary>
        ToastView MakeToastView(VisualElement parent, int rows, float fontSize, float padding, TextAnchor align)
        {
            var view = new ToastView { Labels = new Label[rows], Text = new string[rows], Repeats = new int[rows], Amount = new long[rows], Fly = new float[rows] };
            for (int i = 0; i < rows; i++)
            {
                var l = UiStyle.MakeLabel("", fontSize, UiStyle.Text, FontStyle.Bold, align);
                l.style.opacity = 0f;
                l.style.marginTop = 4;
                l.style.backgroundColor = UiStyle.PanelBg;
                UiStyle.SetPadding(l, padding); UiStyle.SetRadius(l, 6f);
                l.style.paddingLeft = padding * 2f + 2f; l.style.paddingRight = padding * 2f + 2f;
                UiStyle.SetVisible(l, false);
                parent.Add(l);
                view.Labels[i] = l;
            }
            return view;
        }

        void ResetDisplayCaches()
        {
            lastSpeed = -1; lastGear = -1; lastRpmHundreds = -1; lastMin = -1; lastRunTenths = -1; lastOdoTenths = -1; lastComboTenths = -1;
            lastWallet = long.MinValue; lastRunMoneyShown = long.MinValue;
            lastUnits = (SpeedUnit)(-1);
            lastDigitsAmber = false; lastMinVisible = true;
            minimapShown = true;
            for (int i = 0; i < UpcomingRows; i++)
            {
                lastUpGlyph[i] = null; lastUpLabel[i] = null; lastUpDist[i] = -1; lastUpTint[i] = -1;
                upDropAtM[i] = float.NegativeInfinity; upDropOnLeft[i] = false; upRowShown[i] = false;
            }
        }

        void ApplyVisibility()
        {
            if (!built) return;
            if (useSavedMinimalHud && save != null && save.Data != null) minimalHud = save.Data.settings.minimalHud;
            bool full = !minimalHud;
            UiStyle.SetVisible(topLeftColumn, full);
            UiStyle.SetVisible(topRight, full);
            SetMinimapShown(full && (save == null || save.Data == null || save.Data.settings.showMinimap));
            UiStyle.SetVisible(tach, full);
            UiStyle.SetVisible(rpmLabel.parent, full);
            UiStyle.SetVisible(runDistLabel.parent, full);
            UiStyle.SetVisible(odoLabel.parent, full);
        }

        void SetMinimapShown(bool show)
        {
            if (show == minimapShown) return;
            minimapShown = show;
            UiStyle.SetVisible(bottomLeft, show);
        }

        // ------------------------------------------------------------------ services

        static bool Destroyed(object service) => service is Object o && o == null;

        /// <summary>
        /// Lets go of services whose Unity object is gone. Held through an interface they do not compare equal to
        /// null, so a bike that was destroyed and rebuilt would throw here every frame and never be replaced.
        /// </summary>
        void ForgetDestroyedServices()
        {
            if (Destroyed(player)) { player = null; lastSpec = null; }
            if (Destroyed(run)) run = null;
            if (Destroyed(road)) road = null;
            if (Destroyed(weather)) weather = null;
            if (Destroyed(save)) save = null;
        }

        void ResolveServices()
        {
            ForgetDestroyedServices();
            if (player == null) player = GameServices.Player;
            if (run == null) run = GameServices.Run;
            if (director == null) director = GameServices.Get<RunDirector>();
            if (road == null) road = GameServices.Road;
            if (weather == null) weather = GameServices.Weather;
            if (save == null) save = GameServices.Save;
            if (!odoBaseSet) CaptureOdometerBase();
            if (!walletBaseSet) CaptureWalletBase();
            if (traffic == null) traffic = GameServices.Get<TrafficManager>();
            if (policeSystem == null) policeSystem = GameServices.Get<PoliceSystem>();
            if (player != null && !ReferenceEquals(player.Spec, lastSpec))
            {
                lastSpec = player.Spec;
                dialMaxRpm = GaugeMath.DialMaxRpm(lastSpec != null ? lastSpec.redlineRpm : 14000f, tachHeadroom);
                if (tach != null) tach.RedlineFraction = GaugeMath.RpmFraction(lastSpec != null ? lastSpec.redlineRpm : 14000f, dialMaxRpm);
            }
            if (isActiveAndEnabled) BindUnitsSource(player as MotorcycleController);
            ShowPendingSaveNotice();
        }

        /// <summary>
        /// The odometer is the lifetime distance at the start of the run plus the run's distance. The base is taken
        /// once: the SaveSystem adds the run to the lifetime total the moment the run ends, while the run clock keeps
        /// its distance, so reading the live total would count the finished run twice behind the summary screen.
        /// </summary>
        void CaptureOdometerBase()
        {
            if (save == null || save.Data == null || save.Data.stats == null) return;
            odoBaseM = save.Data.stats.totalDistanceM;
            odoBaseSet = true;
        }

        /// <summary>
        /// The wallet is shown as it was at the start of the run, with the run's money beside it, for the same reason: the
        /// SaveSystem adds the payout to the wallet the moment the run ends, and "$6,000 +$1,000" would show it twice.
        /// </summary>
        void CaptureWalletBase()
        {
            if (save == null || save.Data == null) return;
            walletBase = save.Data.money;
            walletBaseSet = true;
        }

        /// <summary>A save that had to be reset at boot is announced here when the player reaches a run before any menu (design §12.6).</summary>
        void ShowPendingSaveNotice()
        {
            var saveSystem = NoHesi.Progression.SaveSystem.Instance;
            if (saveSystem == null || !saveSystem.RecoveryNoticePending || toasts == null) return;
            if (saveSystem.ConsumeRecoveryNotice(out string message) && !string.IsNullOrEmpty(message)) toasts.Push(message, Time.unscaledTime, ToastKind.Info);
        }

        // ------------------------------------------------------------------ units action

        /// <summary>
        /// The controller consumes the one-shot buttons in FixedUpdate, so the press is read from its LastInput in
        /// the telemetry callback (every physics step) rather than polled per frame, where it could be missed.
        /// </summary>
        void BindUnitsSource(MotorcycleController controller)
        {
            if (ReferenceEquals(controller, unitsSource)) return;
            if (unitsSource != null) unitsSource.TelemetryUpdated -= OnTelemetryForUnits;
            unitsSource = controller;
            if (unitsSource != null) unitsSource.TelemetryUpdated += OnTelemetryForUnits;
        }

        void OnTelemetryForUnits(MotorcycleTelemetry t)
        {
            if (unitsSource != null && unitsSource.LastInput.UnitsToggle) pendingUnitsToggle = true;
        }

        void PollUnitsToggle()
        {
            if (!handleUnitsToggle) { pendingUnitsToggle = false; return; }
            if (unitsSource == null)
            {
                // No controller reads the input (stub players, tests): edge-detect the live value instead.
                var input = GameServices.Input;
                bool held = input != null && input.Current.UnitsToggle;
                if (held && !prevPolledUnitsToggle) pendingUnitsToggle = true;
                prevPolledUnitsToggle = held;
            }
            if (!pendingUnitsToggle) return;
            pendingUnitsToggle = false;
            ToggleUnits();
        }

        /// <summary>
        /// Flips MPH / KM/H: in the saved settings when the HUD follows them, else just on this HUD. The setting
        /// changes at once; the save file is written when the run is paused or over (<see cref="FlushSettingsSave"/>),
        /// not in the middle of the ride, where a synchronous file write is a frame hitch at speed.
        /// </summary>
        public void ToggleUnits()
        {
            if (useSavedUnits && save != null && save.Data != null && save.Data.settings != null)
            {
                save.Data.settings.speedUnit = SettingsMath.NextUnit(save.Data.settings.speedUnit);
                units = save.Data.settings.speedUnit;
                settingsSaveDirty = true;
            }
            else units = SettingsMath.NextUnit(units);
            if (toastUnitsToggle && toasts != null) toasts.Push(Units.SpeedLabel(units), Time.unscaledTime, ToastKind.Info);
            if (built) UpdateTexts(0f);
        }

        /// <summary>
        /// Writes a setting changed from the HUD once no run is being ridden (paused, ended, or no run clock at
        /// all); <paramref name="force"/> writes regardless (the HUD is going away).
        /// </summary>
        void FlushSettingsSave(bool force)
        {
            if (!settingsSaveDirty) return;
            if (!force && run != null && run.IsRunning && Time.timeScale > 0f) return;
            settingsSaveDirty = false;
            if (save != null) save.Save();
        }

        /// <summary>The SaveSystem writes the file when it credits the run, and that write carries the changed setting.</summary>
        void OnRunEnded(RunSummary summary)
        {
            var saveSystem = NoHesi.Progression.SaveSystem.Instance;
            if (settingsSaveDirty && saveSystem != null && saveSystem.autoSaveOnRunEnd && ReferenceEquals(save, saveSystem)) settingsSaveDirty = false;
        }

        // ------------------------------------------------------------------ per frame

        void Update()
        {
            if (!built) { Build(); if (!built) return; }
            float dt = Time.unscaledDeltaTime;
            float now = Time.unscaledTime;
            ForgetDestroyedServices();
            ApplyTimings();
            serviceTimer += dt;
            if (serviceTimer >= serviceRetryS) { serviceTimer = 0f; ResolveServices(); }

            MotorcycleTelemetry tel = player != null ? player.Telemetry : default;
            float speed = player != null ? Mathf.Abs(tel.SpeedMs) : 0f;

            PollUnitsToggle();
            FlushSettingsSave(false);
            UpdateTachometer(in tel, now);
            UpdateWheelieGauge(in tel, dt);
            UpdatePolice(speed, now);
            UpdateCaughtOverlay(dt, now);
            UpdateMinimap(speed, dt);
            UpdateVisor(speed);
            UpdateToasts(now);

            textTimer += dt;
            float period = 1f / Mathf.Max(1f, textRefreshHz);
            if (textTimer >= period)
            {
                UpdateTexts(textTimer);
                textTimer = 0f;
            }
        }

        void UpdateTachometer(in MotorcycleTelemetry tel, float now)
        {
            if (tach == null) return;
            float redline = lastSpec != null ? lastSpec.redlineRpm : 14000f;
            tach.Fraction = GaugeMath.RpmFraction(tel.Rpm, dialMaxRpm);
            tach.RedlineBlend = GaugeMath.RedlineBlend(tel.Rpm, redline, redlineWarnFraction);
            tach.Flash = GaugeMath.LimiterFlash(tel.RevLimiterCut, now, limiterFlashHz);
            tach.MarkDirtyRepaint();
        }

        void UpdateWheelieGauge(in MotorcycleTelemetry tel, float dt)
        {
            if (gauge == null) return;
            // Design §7.7: visible while the front wheel is off the ground (rear still down). WheelieActive is the counted
            // wheelie (0.5 s up), so the gauge does not wait for it.
            bool active = player != null && (tel.WheelieActive || (!tel.FrontGrounded && tel.RearGrounded)) && !tel.IsCrashed;
            gaugeAlpha = WheelieGaugeMath.StepVisibility(gaugeAlpha, active, dt, gaugeFadeInS, gaugeFadeOutS);
            gauge.style.opacity = gaugeAlpha;
            if (gaugeAlpha <= 0f) return;
            float pitch = tel.BalancePointDeg > 0.01f ? WheelieGaugeMath.PitchFromMargin(tel.BalancePointDeg, tel.BalanceMarginDeg) : tel.PitchDeg;
            float n = WheelieGaugeMath.NormalizedPitch(pitch, tel.BalancePointDeg > 0.01f ? tel.BalancePointDeg : (lastSpec != null ? lastSpec.balancePointDeg : 45f));
            gauge.Marker01 = WheelieGaugeMath.Marker01(n, gaugeTop);
            gauge.Tick01 = WheelieGaugeMath.BalanceTick01(gaugeTop);
            gauge.ColorBlend = WheelieGaugeMath.ColorBlend(n, gaugeCautionAt, gaugeDangerAt);
            gauge.style.rotate = new Rotate(new Angle(tel.LeanDeg * gaugeLeanFollow, AngleUnit.Degree));
            gauge.MarkDirtyRepaint();
        }

        void UpdatePolice(float speed, float now)
        {
            float threat = run != null ? run.PoliceThreat : (policeSystem != null ? policeSystem.Threat : 0f);
            bool enforced, below;
            if (director != null) { enforced = director.MinimumEnforced; below = director.IsBelowMinimum; }
            else if (run != null) { enforced = run.IsRunning && run.MinimumSpeedMs > 0f; below = enforced && speed < run.MinimumSpeedMs; }
            else { enforced = false; below = false; }
            var s = PoliceWarningModel.Evaluate(threat, below, enforced, now, policeTagAbove, policeStrobeAbove, policePulseHz, policeStrobeHz);

            UiStyle.SetVisible(policeWidget, s.Visible);
            if (s.Visible)
            {
                UiStyle.SetVisible(policeTag, s.ShowTag);
                UiStyle.SetVisible(threatBar, s.ShowTag || threat > 0.001f);
                UiStyle.SetBar(threatBar, s.ThreatBar);
                UiStyle.SetVisible(speedUpLabel, s.ShowSpeedUp);
                speedUpLabel.style.opacity = 0.55f + 0.45f * s.Pulse01;
            }
            Color border = s.StrobeActive ? (s.StrobeBlue ? UiStyle.PoliceBlue : UiStyle.Danger) : UiStyle.Danger;
            UiStyle.SetBorderColor(policeBorder, UiStyle.WithAlpha(border, s.BorderAlpha));
            if (s.DigitsAmber != lastDigitsAmber)
            {
                lastDigitsAmber = s.DigitsAmber;
                speedLabel.style.color = s.DigitsAmber ? UiStyle.Amber : UiStyle.Text;
            }
        }

        /// <summary>Design §10.4: the CAUGHT overlay from the verdict until the run ends and the summary takes over; the text strobes red / blue.</summary>
        void UpdateCaughtOverlay(float dt, float now)
        {
            if (caughtOverlay == null) return;
            bool active = showCaughtOverlay && director != null && director.IsCaughtPending;
            if (!active && caughtAlpha <= 0f) return;
            bool wasHidden = caughtAlpha <= 0f;
            caughtAlpha = WheelieGaugeMath.StepVisibility(caughtAlpha, active, dt, caughtFadeInS, caughtFadeOutS);
            caughtOverlay.style.opacity = caughtAlpha;
            float phase = now * policeStrobeHz * 0.5f;
            caughtLabel.style.color = phase - Mathf.Floor(phase) < 0.5f ? UiStyle.Danger : UiStyle.PoliceBlue;
            if (wasHidden != caughtAlpha <= 0f) UiStyle.SetVisible(caughtOverlay, caughtAlpha > 0f);
        }

        void UpdateMinimap(float speed, float dt)
        {
            // Hidden (minimal HUD or the "Show minimap" setting): nothing to sample, fill or repaint.
            if (minimap == null || minimalHud || !minimapShown) return;
            if (player == null) return;
            var t = player.Transform;
            if (t == null) return;
            Vector3 pos = t.position;
            Vector3 fwd = t.forward;
            minimap.PlayerPosition = pos;
            minimap.HeadingRad = MinimapMath.HeadingRad(fwd.x, fwd.z);
            minimap.ExtentM = MinimapMath.ExtentM(speed, minimapExtentMinM, minimapExtentMaxM, minimapExtentSpeedMs);

            minimapTimer += dt;
            if (road != null && minimapTimer >= 1f / Mathf.Max(1f, minimapRefreshHz))
            {
                minimapTimer = 0f;
                var sample = road.Sample(pos);
                if (sample.Valid) minimap.LaneWidthM = sample.LaneWidth;
                FillMinimapRoad(sample.Valid ? sample.DistanceAlong : 0f, minimap.ExtentM * 2f);
            }

            int n = 0;
            if (traffic != null)
            {
                var active = traffic.Active;
                for (int i = 0; i < active.Count && n < minimap.Traffic.Length; i++)
                {
                    var v = active[i];
                    if (v == null) continue;
                    minimap.Traffic[n++] = v.transform.position;
                }
            }
            minimap.TrafficCount = n;
            int p = 0;
            if (policeSystem != null)
            {
                for (int i = 0; i < policeSystem.PoolSize && p < minimap.Police.Length; i++)
                {
                    var v = policeSystem.GetVehicle(i);
                    if (v == null || !v.IsActive) continue;
                    minimap.Police[p++] = v.transform.position;
                }
            }
            minimap.PoliceCount = p;
            minimap.MarkDirtyRepaint();
        }

        /// <summary>
        /// The road on the minimap: the centreline and how many lanes it has at each point. The lanes come from the count at
        /// the near end and the lane changes the road announces from there on, each spread over the length of its taper.
        /// </summary>
        void FillMinimapRoad(float along, float ahead)
        {
            float step = Mathf.Max(1f, minimapStepM), behind = Mathf.Max(0f, minimapBehindM);
            // At the very start of the road there is less of it behind the bike: begin where it begins, so the points keep their distances.
            var first = road.SampleAt(along - behind);
            while (!first.Valid && behind > 0f) { behind = Mathf.Max(0f, behind - step); first = road.SampleAt(along - behind); }
            road.GetCenterline(along, behind, ahead, step, minimap.Centerline);
            minimap.Lanes.Clear();
            float from = along - behind;
            float taper = road.LaneTaperLengthM > 0f ? road.LaneTaperLengthM : minimapTaperFallbackM;
            int lanes = first.Valid ? first.LaneCount : 3;
            events.Clear();
            road.GetUpcomingEvents(from, behind + ahead, events);
            int changes = 0;
            for (int i = 0; i < events.Count && changes < taperStarts.Length; i++)
            {
                bool drop = events[i].Kind == UpcomingEventFormat.KindLaneDrop;
                if (!drop && events[i].Kind != UpcomingEventFormat.KindLaneGain) continue;
                float change = drop ? -events[i].Magnitude : events[i].Magnitude;
                if (events[i].DistanceAheadM <= 0f)
                {
                    // The road reports the stretch it is in at 0 m for its whole length: count what is left of the change, if anything.
                    var after = road.SampleAt(from + taper);
                    if (!after.Valid || after.LaneCount == lanes) continue;
                    change = after.LaneCount - lanes;
                }
                taperStarts[changes] = from + events[i].DistanceAheadM;
                taperChanges[changes++] = change;
            }
            for (int i = 0; i < minimap.Centerline.Count; i++) minimap.Lanes.Add(MinimapMath.LanesAt(lanes, taperStarts, taperChanges, changes, taper, from + i * step));
        }

        void UpdateVisor(float speed)
        {
            if (visor == null || !visorOverlay) return;
            float amount = weather != null ? weather.VisorDroplets : 0f;
            bool show = amount > 0.01f;
            if (show && visorThirdPersonOnlyWithHelmetOverlay)
            {
                var cam = RiderCamera.Current;
                if (cam != null && cam.Overlay != null && cam.Mode == CameraMode.FirstPerson) show = false;
            }
            visor.style.opacity = show ? Mathf.Clamp01(amount) * visorMaxAlpha : 0f;
        }

        void UpdateToasts(float now)
        {
            DrawToasts(toasts, toastView, now, 0f, Vector2.zero);
            DrawToasts(rewards, rewardView, now, rewardFlyInS, rewardFlyFromPx);
        }

        /// <summary>
        /// Shows the newest toasts of a queue in its labels (oldest of them first). The queue may hold more than
        /// there are labels; the older ones age out unseen. With <paramref name="flyS"/> &gt; 0 a new toast flies in
        /// from where its event is on the screen, or without one from <paramref name="flyFrom"/> beside its place.
        /// </summary>
        void DrawToasts(ToastQueue queue, ToastView view, float now, float flyS, Vector2 flyFrom)
        {
            if (view == null || queue == null) return;
            queue.Step(now);
            int count = queue.Count;
            int first = queue.FirstVisible(view.Labels.Length);
            for (int i = 0; i < view.Labels.Length; i++)
            {
                var l = view.Labels[i];
                int index = first + i;
                if (index >= count)
                {
                    if (view.Text[i] != null) { view.Text[i] = null; l.style.opacity = 0f; UiStyle.SetVisible(l, false); }
                    continue;
                }
                var t = queue.Get(index);
                if (!ReferenceEquals(view.Text[i], t.Text) || view.Repeats[i] != t.Repeats || view.Amount[i] != t.Amount)
                {
                    view.Text[i] = t.Text; view.Repeats[i] = t.Repeats; view.Amount[i] = t.Amount;
                    l.text = ComposeToast(t);
                    l.style.color = ToastColor(t.Kind);
                    UiStyle.SetVisible(l, true);
                    view.Fly[i] = -1f;
                }
                l.style.opacity = t.Alpha;
                float fly = ToastQueue.FlyOffset01(t.FlyAge, flyS);
                if (fly == view.Fly[i]) continue;
                view.Fly[i] = fly;
                if (fly <= 0f || !t.HasOrigin) { l.style.translate = new Translate(flyFrom.x * fly, flyFrom.y * fly, 0f); continue; }
                // Its place is where the layout puts it, which is known one frame after the label came up: until then it is not drawn.
                float labelW = l.layout.width, labelH = l.layout.height;
                if (!(labelW > 1f) || !(labelH > 1f)) { l.style.opacity = 0f; view.Fly[i] = -1f; continue; }
                Vector2 home = l.parent.LocalToWorld(l.layout.position);
                Rect screen = root.worldBound;
                PopupFlight.Position(t.OriginX - labelW * 0.5f, t.OriginY - labelH * 0.5f, home.x, home.y, screen.width, screen.height, labelW, labelH, fly, out float x, out float y);
                l.style.translate = new Translate(x - home.x, y - home.y, 0f);
            }
        }

        static string ComposeToast(in Toast t)
        {
            string s = t.Text;
            if (t.Repeats > 1) s = s + " ×" + t.Repeats;
            if (t.Amount != 0) s = s + "   " + HudFormat.FormatMoneyDelta(t.Amount);
            return s;
        }

        static Color ToastColor(ToastKind k)
        {
            switch (k)
            {
                case ToastKind.NearMiss: return UiStyle.Cyan;
                case ToastKind.LaneSplit: return UiStyle.Magenta;
                case ToastKind.Wheelie: return UiStyle.Amber;
                case ToastKind.Milestone: return UiStyle.Green;
                case ToastKind.Police:
                case ToastKind.Warning: return UiStyle.Danger;
                default: return UiStyle.Text;
            }
        }

        // ------------------------------------------------------------------ text (30 Hz)

        void UpdateTexts(float dt)
        {
            if (!built) return;
            if (useSavedUnits && save != null && save.Data != null) units = save.Data.settings.speedUnit;
            if (units != lastUnits)
            {
                lastUnits = units;
                unitLabel.text = Units.SpeedLabel(units);
                string dl = units == SpeedUnit.Mph ? " mi" : " km";
                runDistUnit.text = dl; odoUnit.text = dl;
                lastSpeed = -1; lastMin = -1; lastRunTenths = -1; lastOdoTenths = -1;
                for (int i = 0; i < UpcomingRows; i++) { lastUpDist[i] = -1; upUnit[i].text = UpcomingEventFormat.DistanceSuffix(units); }
            }

            MotorcycleTelemetry tel = player != null ? player.Telemetry : default;
            int sp = HudFormat.SpeedValue(tel.SpeedMs, units);
            if (sp != lastSpeed) { lastSpeed = sp; speedLabel.text = intCache.Get(sp); }
            int gear = tel.Gear;
            if (gear != lastGear) { lastGear = gear; gearLabel.text = HudFormat.GearLabel(gear); }
            int rpmH = (int)(Mathf.Max(0f, tel.Rpm) / 100f);
            if (rpmH != lastRpmHundreds) { lastRpmHundreds = rpmH; rpmLabel.text = intCache.Get(rpmH); }

            // Minimum speed readout.
            bool minVisible = false;
            float minSpeed = 0f;
            if (director != null) { minVisible = director.MinimumEnforced; minSpeed = director.MinimumSpeedMs; }
            else if (run != null) { minVisible = run.IsRunning && run.MinimumSpeedMs > 0f; minSpeed = run.MinimumSpeedMs; }
            if (minVisible != lastMinVisible) { lastMinVisible = minVisible; UiStyle.SetVisible(minLabel.parent, minVisible); }
            if (minVisible)
            {
                int mv = HudFormat.SpeedValue(minSpeed, units);
                if (mv != lastMin) { lastMin = mv; minLabel.text = intCache.Get(mv); }
            }

            // Distances.
            float runDist = run != null ? run.DistanceM : tel.DistanceM;
            int rt = HudFormat.DistanceTenths(runDist, units);
            if (rt != lastRunTenths) { lastRunTenths = rt; runDistLabel.text = HudFormat.FormatTenths(rt); }
            float total = odoBaseM + runDist;
            int ot = HudFormat.DistanceTenths(total, units);
            if (ot != lastOdoTenths) { lastOdoTenths = ot; odoLabel.text = HudFormat.FormatTenths(ot); }

            // Money.
            // Beside a run's money the wallet is the one the run started with; without a run clock it is live.
            long wallet = run != null && walletBaseSet ? walletBase : save != null && save.Data != null ? save.Data.money : 0L;
            if (wallet != lastWallet) { lastWallet = wallet; walletLabel.text = HudFormat.FormatMoney(wallet); }
            long runMoney = run != null ? run.RunMoney : 0L;
            moneyAnim.SetTarget(runMoney);
            moneyAnim.Step(dt);
            if (moneyAnim.Displayed != lastRunMoneyShown) { lastRunMoneyShown = moneyAnim.Displayed; runMoneyLabel.text = HudFormat.FormatMoneyDelta(moneyAnim.Displayed); }

            // Combo.
            float combo = 1f;
            if (director != null) { director.Snapshot(ref snapshot); combo = snapshot.ComboMultiplier; }
            int ct = (int)Mathf.Round(combo * 10f);
            if (ct != lastComboTenths)
            {
                lastComboTenths = ct;
                if (ct <= 10) comboLabel.text = "";
                else comboLabel.text = "×" + HudFormat.FormatTenths(ct);
            }

            // Upcoming events.
            UpdateUpcoming();

            // The layout follows the settings (they can change in the pause menu).
            if (useSavedMinimalHud && save != null && save.Data != null && save.Data.settings.minimalHud != minimalHud) ApplyVisibility();
            if (!minimalHud && save != null && save.Data != null) SetMinimapShown(save.Data.settings.showMinimap);
        }

        void UpdateUpcoming()
        {
            if (upRows == null) return;
            int shown = 0;
            if (road != null && player != null && !minimalHud)
            {
                var t = player.Transform;
                if (t != null)
                {
                    var sample = road.Sample(t.position);
                    if (sample.Valid)
                    {
                        events.Clear();
                        road.GetUpcomingEvents(sample.DistanceAlong, upcomingLookaheadM, events);
                        for (int i = 0; i < events.Count && shown < upRows.Length; i++)
                        {
                            var ev = events[i];
                            // Not the segment the bike is already in (reported at 0 m for its whole length).
                            if (!UpcomingEventFormat.IsUpcoming(ev.Kind, ev.DistanceAheadM, upcomingLookaheadM, upcomingMinAheadM)) continue;
                            bool laneDrop = ev.Kind == UpcomingEventFormat.KindLaneDrop;
                            bool dropsOnLeft = laneDrop && LaneDropOnLeft(shown, sample.DistanceAlong + ev.DistanceAheadM);
                            // Both are literals: compared by reference every tick, so a second curve of the same kind
                            // but another radius class, or a drop on the other side, replaces the text.
                            string glyph = UpcomingEventFormat.Glyph(UpcomingEventFormat.ArrowFor(ev.Kind, dropsOnLeft));
                            string label = UpcomingEventFormat.Label(ev.Kind, ev.Magnitude);
                            if (!ReferenceEquals(lastUpGlyph[shown], glyph)) { lastUpGlyph[shown] = glyph; upGlyph[shown].text = glyph; }
                            if (!ReferenceEquals(lastUpLabel[shown], label)) { lastUpLabel[shown] = label; upText[shown].text = label; }
                            int tint = laneDrop ? 1 : 0;
                            if (tint != lastUpTint[shown]) { lastUpTint[shown] = tint; upGlyph[shown].style.color = laneDrop ? UiStyle.Amber : UiStyle.Cyan; }
                            int d = UpcomingEventFormat.DistanceDisplay(ev.DistanceAheadM, units, upcomingDistanceStepM, upcomingDistanceStepFt);
                            if (d != lastUpDist[shown]) { lastUpDist[shown] = d; upDist[shown].text = intCache.Get(d); }
                            upRows[shown].style.opacity = 0.55f + 0.45f * UpcomingEventFormat.Urgency(ev.DistanceAheadM, upcomingUrgentM);
                            if (!upRowShown[shown]) { upRowShown[shown] = true; UiStyle.SetVisible(upRows[shown], true); }
                            shown++;
                        }
                    }
                }
            }
            for (int i = shown; i < upRows.Length; i++)
            {
                if (!upRowShown[i]) continue;
                upRowShown[i] = false;
                upDropAtM[i] = float.NegativeInfinity;
                UiStyle.SetVisible(upRows[i], false);
            }
        }

        /// <summary>
        /// Side of the lane drop at a distance along the road. The player's own sample only looks 150 m ahead and
        /// the strip lists events from much further, so the side is sampled at the taper itself, once per event
        /// (re-sampled when the row shows a different taper).
        /// </summary>
        bool LaneDropOnLeft(int row, float atDistanceM)
        {
            if (Mathf.Abs(atDistanceM - upDropAtM[row]) > upcomingDropResampleM)
            {
                upDropAtM[row] = atDistanceM;
                var at = road.SampleAt(atDistanceM + 1f);
                upDropOnLeft[row] = at.Valid && at.LaneDropsOnLeft;
            }
            return upDropOnLeft[row];
        }

        // ------------------------------------------------------------------ events

        void OnRunStarted()
        {
            moneyAnim.Snap(0); lastRunMoneyShown = long.MinValue;
            if (save == null) save = GameServices.Save;
            CaptureOdometerBase();
            CaptureWalletBase();
        }

        void OnNotification(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            // The verdict has its own full-screen overlay; the same word as a toast on top of it would only repeat it.
            if (showCaughtOverlay && director != null && director.IsCaughtPending && text == director.caughtMessage) return;
            toasts.Push(text, Time.unscaledTime, ToastKinds.ForNotification(text));
        }

        // Rewards go beside the money readout (design §13.1), not into the centre column: in dense traffic they
        // come several a second, exactly when the middle of the screen has to stay readable.
        void OnNearMiss(NearMissInfo n)
        {
            if (!RewardsCount) return;
            // From the vehicle that was passed; it is behind the camera already when the bike is fast.
            Vector3 at = PlayerPoint(n.SideSign * nearMissSideM);
            if (n.SideSign != 0f && traffic != null)
            {
                var active = traffic.Active;
                for (int i = 0; i < active.Count; i++) if (active[i] != null && active[i].Id == n.VehicleId) { at = active[i].transform.position; break; }
            }
            PushReward("NEAR MISS", ToastKind.NearMiss, Paid(n.Reward), at, n.SideSign);
        }

        void OnLaneSplit(LaneSplitInfo l) { if (RewardsCount) PushReward("LANE SPLIT", ToastKind.LaneSplit, Paid(l.Reward), PlayerPoint(0f), 0f); }

        /// <summary>A point beside the bike (m to its right).</summary>
        Vector3 PlayerPoint(float rightM)
        {
            var t = player != null ? player.Transform : null;
            return t != null ? t.position + t.right * rightM : Vector3.zero;
        }

        /// <summary>
        /// Pushes a reward popup that flies in from a world position. An event behind the camera has no place on the screen:
        /// it comes in from the edge on the side it was on.
        /// </summary>
        void PushReward(string text, ToastKind kind, long amount, Vector3 world, float side)
        {
            var rider = RiderCamera.Current;
            var cam = rider != null ? rider.Camera : Camera.main;
            Rect screen = root != null ? root.worldBound : default;
            if (cam == null || player == null || !(screen.width > 1f) || !(screen.height > 1f)) { rewards.Push(text, Time.unscaledTime, kind, amount); return; }
            Vector3 v = cam.WorldToViewportPoint(world);
            if (v.z <= 0.1f) v = new Vector3(side < 0f ? 0f : side > 0f ? 1f : 0.5f, 0.15f, 1f);
            rewards.Push(text, Time.unscaledTime, kind, amount, Mathf.Clamp01(v.x) * screen.width, (1f - Mathf.Clamp01(v.y)) * screen.height);
        }

        void OnWheelieEnded(WheelieResult w)
        {
            // Ended by a crash or a loop-out: nothing was landed, nothing is paid, and the crash system announces it.
            if (!RewardsCount || w.Crashed || w.LoopedOut) return;
            PushReward("WHEELIE", ToastKind.Wheelie, Paid(w.Reward), PlayerPoint(0f), 0f);
        }

        /// <summary>Popups on, and the run (when a director keeps one) still pays: tricks after its end are not credited.</summary>
        bool RewardsCount => showRewardPopups && (director == null || !director.IsEnded);

        /// <summary>What the player really gets: in chill mode the director scales the run money, and the popup has to add up with it.</summary>
        long Paid(long reward) => director != null && director.chillMode ? (long)System.Math.Round(reward * (double)director.chillMoneyScale) : reward;

        /// <summary>Pushes a notification toast (top centre) from code (tests, other systems without RunEvents).</summary>
        public void Toast(string text, ToastKind kind = ToastKind.Info, long amount = 0) => toasts.Push(text, Time.unscaledTime, kind, amount);

        /// <summary>Pushes a reward popup (beside the money readout) from code.</summary>
        public void Reward(string text, ToastKind kind, long amount) => rewards.Push(text, Time.unscaledTime, kind, amount);
    }
}
