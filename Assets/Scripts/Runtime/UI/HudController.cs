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
    /// combo, minimap drawn from the road centreline (rotates with the heading, traffic / police / lane-drop
    /// markers), upcoming-turn strip, police warning (pulsing red/blue border, threat bar, SPEED UP),
    /// wheelie balance gauge (visible only while the front wheel is up; purely descriptive), toasts and
    /// reward popups, and a rain/visor droplet overlay. Gauges repaint every frame; text is coalesced at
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
        [Tooltip("Keep only speed, police warning and wheelie gauge (design 'Minimal HUD').")] public bool minimalHud = false;
        [Tooltip("Read the speed unit from the saved settings every text tick (off: the unit set with SetUnits).")] public bool useSavedUnits = true;
        [Tooltip("Flip MPH / KM/H when the units action is pressed during a run (RiderInput.UnitsToggle, design §3.1) and store it in the save.")] public bool handleUnitsToggle = true;
        [Tooltip("Toast the new unit when it is toggled in-run.")] public bool toastUnitsToggle = true;

        [Header("Tachometer")]
        [Tooltip("Diameter of the tachometer arc (px).")] public float tachSizePx = 300f;
        [Tooltip("Ring thickness (px).")] public float tachThicknessPx = 10f;
        [Tooltip("Angle of 0 rpm, degrees clockwise from 12 o'clock.")] public float tachStartDeg = -135f;
        [Tooltip("Sweep of the dial (degrees).")] public float tachSweepDeg = 270f;
        [Tooltip("Headroom above the redline shown on the dial (fraction).")] public float tachHeadroom = 0.08f;
        [Tooltip("Fraction of the redline where the sweep colour starts turning red.")] [Range(0.5f, 1f)] public float redlineWarnFraction = 0.9f;
        [Tooltip("Limiter flash frequency (Hz).")] public float limiterFlashHz = 8f;

        [Header("Minimap")]
        [Tooltip("Minimap square size (px).")] public float minimapSizePx = 240f;
        [Tooltip("Half-extent shown at rest (m).")] public float minimapExtentMinM = 160f;
        [Tooltip("Half-extent shown at speed (m). Design: ~1 km of road ahead.")] public float minimapExtentMaxM = 520f;
        [Tooltip("Speed at which the extent reaches its maximum (m/s).")] public float minimapExtentSpeedMs = 70f;
        [Tooltip("How far down the player marker sits (0 = centre, 1 = bottom edge).")] [Range(0f, 0.9f)] public float minimapLookAhead = 0.55f;
        [Tooltip("Road sampled this far behind the player (m).")] public float minimapBehindM = 120f;
        [Tooltip("Centreline sample spacing (m).")] public float minimapStepM = 10f;
        [Tooltip("Centreline refresh rate (Hz); markers and rotation update every frame.")] public float minimapRefreshHz = 10f;

        [Header("Upcoming events")]
        [Tooltip("Lookahead for the upcoming strip (m).")] public float upcomingLookaheadM = 600f;
        [Tooltip("Distance readout rounding (m).")] public float upcomingDistanceStepM = 10f;
        [Tooltip("Distance at which the next event is drawn at full brightness (m).")] public float upcomingUrgentM = 300f;

        [Header("Police warning")]
        [Tooltip("Threat above which the POLICE tag and meter show.")] [Range(0f, 1f)] public float policeTagAbove = 0.4f;
        [Tooltip("Threat above which the border strobes red/blue.")] [Range(0f, 1f)] public float policeStrobeAbove = 0.7f;
        [Tooltip("Pulse rate of the border and SPEED UP text (Hz).")] public float policePulseHz = 1.5f;
        [Tooltip("Strobe rate at high threat (Hz).")] public float policeStrobeHz = 4f;
        [Tooltip("Border width (px).")] public float policeBorderPx = 12f;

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

        [Header("Toasts")]
        [Tooltip("Toasts on screen at once.")] public int toastCapacity = 6;
        [Tooltip("Seconds a toast stays fully visible.")] public float toastHoldS = 1.0f;
        [Tooltip("Fade-out seconds (design: 1.5 s total).")] public float toastFadeS = 0.5f;
        [Tooltip("Toast font size.")] public float toastFontSize = 34f;
        [Tooltip("Vertical position of the toast column (fraction of screen height from the top).")] [Range(0f, 0.5f)] public float toastTopFraction = 0.13f;
        [Tooltip("Show reward popups for near misses, lane splits and wheelies.")] public bool showRewardPopups = true;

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
        VisualElement root, topLeft, topRight, bottomCenter, bottomLeft, policeWidget, policeBorder, visor, toastColumn;
        Label walletLabel, runMoneyLabel, comboLabel;
        Label speedLabel, unitLabel, gearLabel, rpmLabel, minLabel, minCaption, runDistLabel, runDistUnit, odoLabel, odoUnit;
        Label policeTag, speedUpLabel;
        VisualElement threatBar;
        Label[] upGlyph, upText, upDist, upUnit;
        VisualElement[] upRows;
        TachometerElement tach;
        MinimapElement minimap;
        WheelieGaugeElement gauge;
        Label[] toastLabels;
        string[] toastShownText;
        int[] toastShownRepeats;
        long[] toastShownAmount;
        Texture2D visorTexture;

        // ---- models ----
        readonly IntStringCache intCache = new IntStringCache(2500);
        readonly CountUpAnimator moneyAnim = new CountUpAnimator();
        ToastQueue toasts;
        readonly List<RoadEvent> events = new List<RoadEvent>(16);
        RunStatsSnapshot snapshot;
        SpeedUnit units = SpeedUnit.Kmh;
        BikeSpec lastSpec;
        float dialMaxRpm = 16000f;
        float textTimer, minimapTimer;
        float gaugeAlpha;
        int lastSpeed = -1, lastGear = -1, lastRpmHundreds = -1, lastMin = -1, lastRunTenths = -1, lastOdoTenths = -1, lastComboTenths = -1;
        long lastWallet = long.MinValue, lastRunMoneyShown = long.MinValue;
        SpeedUnit lastUnits = (SpeedUnit)(-1);
        bool lastDigitsAmber, lastMinVisible = true;
        readonly string[] lastUpKind = new string[2];
        readonly int[] lastUpDist = { -1, -1 };
        bool built;
        MotorcycleController unitsSource;
        bool pendingUnitsToggle, prevPolledUnitsToggle;

        public VisualElement Root => root;
        public string SpeedText => speedLabel != null ? speedLabel.text : "";
        public string GearText => gearLabel != null ? gearLabel.text : "";
        public SpeedUnit DisplayUnit => units;
        public MinimapElement Minimap => minimap;
        public WheelieGaugeElement WheelieGauge => gauge;
        public TachometerElement Tachometer => tach;
        public float WheelieGaugeAlpha => gaugeAlpha;
        public int ToastCount => toasts != null ? toasts.Count : 0;
        public bool IsBuilt => built;

        void Awake()
        {
            toasts = new ToastQueue(Mathf.Max(1, toastCapacity)) { HoldS = toastHoldS, FadeS = toastFadeS };
            moneyAnim.FractionPerSecond = moneyCountFraction;
            moneyAnim.MinUnitsPerSecond = moneyMinRate;
            intCache.Prewarm();
        }

        void OnEnable()
        {
            RunEvents.Notification += OnNotification;
            RunEvents.NearMiss += OnNearMiss;
            RunEvents.LaneSplit += OnLaneSplit;
            RunEvents.WheelieEnded += OnWheelieEnded;
            RunEvents.RunStarted += OnRunStarted;
            Build();
        }

        void OnDisable()
        {
            RunEvents.Notification -= OnNotification;
            RunEvents.NearMiss -= OnNearMiss;
            RunEvents.LaneSplit -= OnLaneSplit;
            RunEvents.WheelieEnded -= OnWheelieEnded;
            RunEvents.RunStarted -= OnRunStarted;
            BindUnitsSource(null);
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

        public void SetMinimalHud(bool minimal) { minimalHud = minimal; ApplyVisibility(); }

        // ------------------------------------------------------------------ build

        void Build()
        {
            var ui = UiRoot.EnsureExists();
            if (ui == null || !ui.IsReady) return;
            if (root != null) root.RemoveFromHierarchy();
            root = ui.CreateLayer("hud", ui.HudLayer);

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
                visorTexture = HelmetOverlay.GenerateDroplets(Mathf.Clamp(visorTextureSize, 32, 1024), Mathf.Max(1, visorDropletCount), visorSeed, 2f, 7f);
                visor.style.backgroundImage = new StyleBackground(visorTexture);
            }
            visor.style.opacity = 0f;
            root.Add(visor);

            // --- top-left: money ---
            topLeft = UiStyle.MakePanel(14f, UiStyle.PanelBg);
            UiStyle.Absolute(topLeft, left: edgeMargin, top: edgeMargin);
            topLeft.style.flexDirection = FlexDirection.Row;
            topLeft.style.alignItems = Align.Center;
            walletLabel = UiStyle.MakeLabel("$0", 40f, UiStyle.Text, FontStyle.Bold);
            runMoneyLabel = UiStyle.MakeLabel("+$0", 30f, UiStyle.Green, FontStyle.Bold);
            runMoneyLabel.style.marginLeft = 14;
            comboLabel = UiStyle.MakeLabel("", 26f, UiStyle.Magenta, FontStyle.Bold);
            comboLabel.style.marginLeft = 12;
            topLeft.Add(walletLabel); topLeft.Add(runMoneyLabel); topLeft.Add(comboLabel);
            root.Add(topLeft);

            // --- top-right: upcoming strip ---
            topRight = UiStyle.MakePanel(12f, UiStyle.PanelBg);
            UiStyle.Absolute(topRight, right: edgeMargin, top: edgeMargin);
            topRight.style.minWidth = 300;
            upRows = new VisualElement[2]; upGlyph = new Label[2]; upText = new Label[2]; upDist = new Label[2]; upUnit = new Label[2];
            for (int i = 0; i < 2; i++)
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
            speedUpLabel = UiStyle.MakeLabel("SPEED UP", 30f, UiStyle.Amber, FontStyle.Bold);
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

            // --- toasts (top layer) ---
            if (toastColumn != null) toastColumn.RemoveFromHierarchy();
            toastColumn = UiStyle.Column();
            toastColumn.pickingMode = PickingMode.Ignore;
            UiStyle.Absolute(toastColumn, left: 0, right: 0);
            toastColumn.style.top = Length.Percent(toastTopFraction * 100f);
            toastColumn.style.alignItems = Align.Center;
            int cap = toasts.Capacity;
            toastLabels = new Label[cap]; toastShownText = new string[cap]; toastShownRepeats = new int[cap]; toastShownAmount = new long[cap];
            for (int i = 0; i < cap; i++)
            {
                var l = UiStyle.MakeLabel("", toastFontSize, UiStyle.Text, FontStyle.Bold, TextAnchor.MiddleCenter);
                l.style.opacity = 0f;
                l.style.marginBottom = 4;
                l.style.backgroundColor = UiStyle.PanelBg;
                UiStyle.SetPadding(l, 8f); UiStyle.SetRadius(l, 6f);
                l.style.paddingLeft = 18; l.style.paddingRight = 18;
                toastColumn.Add(l);
                toastLabels[i] = l;
            }
            ui.ToastLayer.Add(toastColumn);

            built = true;
            ApplyVisibility();
            ResolveServices();
            UpdateTexts(0f);
        }

        void ApplyVisibility()
        {
            if (!built) return;
            bool full = !minimalHud;
            UiStyle.SetVisible(topLeft, full);
            UiStyle.SetVisible(topRight, full);
            UiStyle.SetVisible(bottomLeft, full && (save == null || save.Data == null || save.Data.settings.showMinimap));
            UiStyle.SetVisible(tach, full);
            UiStyle.SetVisible(rpmLabel.parent, full);
            UiStyle.SetVisible(runDistLabel.parent, full);
            UiStyle.SetVisible(odoLabel.parent, full);
        }

        // ------------------------------------------------------------------ services

        void ResolveServices()
        {
            if (player == null) player = GameServices.Player;
            if (run == null) run = GameServices.Run;
            if (director == null) director = GameServices.Get<RunDirector>();
            if (road == null) road = GameServices.Road;
            if (weather == null) weather = GameServices.Weather;
            if (save == null) save = GameServices.Save;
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

        /// <summary>Flips MPH / KM/H: in the saved settings (written at once) when the HUD follows them, else just on this HUD.</summary>
        public void ToggleUnits()
        {
            if (useSavedUnits && save != null && save.Data != null && save.Data.settings != null)
            {
                save.Data.settings.speedUnit = SettingsMath.NextUnit(save.Data.settings.speedUnit);
                units = save.Data.settings.speedUnit;
                save.Save();
            }
            else units = SettingsMath.NextUnit(units);
            if (toastUnitsToggle && toasts != null) toasts.Push(Units.SpeedLabel(units), Time.unscaledTime, ToastKind.Info);
            if (built) UpdateTexts(0f);
        }

        // ------------------------------------------------------------------ per frame

        void Update()
        {
            if (!built) { Build(); if (!built) return; }
            float dt = Time.unscaledDeltaTime;
            float now = Time.unscaledTime;
            serviceTimer += dt;
            if (serviceTimer >= serviceRetryS) { serviceTimer = 0f; ResolveServices(); }

            MotorcycleTelemetry tel = player != null ? player.Telemetry : default;
            float speed = player != null ? Mathf.Abs(tel.SpeedMs) : 0f;

            PollUnitsToggle();
            UpdateTachometer(in tel, now);
            UpdateWheelieGauge(in tel, dt);
            UpdatePolice(speed, now);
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

        void UpdateMinimap(float speed, float dt)
        {
            if (minimap == null || minimalHud) return;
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
                float along = sample.Valid ? sample.DistanceAlong : 0f;
                if (sample.Valid) { minimap.LaneCount = sample.LaneCount; minimap.LaneWidthM = sample.LaneWidth; }
                float ahead = minimap.ExtentM * 2f;
                road.GetCenterline(along, minimapBehindM, ahead, Mathf.Max(1f, minimapStepM), minimap.Centerline);
                // Hazards: upcoming lane drops as orange markers.
                events.Clear();
                road.GetUpcomingEvents(along, ahead, events);
                int h = 0;
                for (int i = 0; i < events.Count && h < minimap.Hazards.Length; i++)
                {
                    if (events[i].Kind != UpcomingEventFormat.KindLaneDrop) continue;
                    var hs = road.SampleAt(along + events[i].DistanceAheadM);
                    if (hs.Valid) minimap.Hazards[h++] = hs.Center;
                }
                minimap.HazardCount = h;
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
            if (toastLabels == null) return;
            toasts.Step(now);
            int count = toasts.Count;
            for (int i = 0; i < toastLabels.Length; i++)
            {
                var l = toastLabels[i];
                if (i >= count)
                {
                    if (toastShownText[i] != null) { toastShownText[i] = null; l.style.opacity = 0f; UiStyle.SetVisible(l, false); }
                    continue;
                }
                var t = toasts.Get(i);
                if (!ReferenceEquals(toastShownText[i], t.Text) || toastShownRepeats[i] != t.Repeats || toastShownAmount[i] != t.Amount)
                {
                    toastShownText[i] = t.Text; toastShownRepeats[i] = t.Repeats; toastShownAmount[i] = t.Amount;
                    l.text = ComposeToast(t);
                    l.style.color = ToastColor(t.Kind);
                    UiStyle.SetVisible(l, true);
                }
                l.style.opacity = t.Alpha;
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
            float total = (save != null && save.Data != null ? save.Data.stats.totalDistanceM : 0f) + runDist;
            int ot = HudFormat.DistanceTenths(total, units);
            if (ot != lastOdoTenths) { lastOdoTenths = ot; odoLabel.text = HudFormat.FormatTenths(ot); }

            // Money.
            long wallet = save != null && save.Data != null ? save.Data.money : 0L;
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

            // Minimap visibility follows the setting.
            if (!minimalHud && save != null && save.Data != null) UiStyle.SetVisible(bottomLeft, save.Data.settings.showMinimap);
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
                            if (!UpcomingEventFormat.IsRelevant(ev.Kind, ev.DistanceAheadM, upcomingLookaheadM)) continue;
                            int d = UpcomingEventFormat.DistanceRounded(ev.DistanceAheadM, upcomingDistanceStepM);
                            if (!string.Equals(lastUpKind[shown], ev.Kind))
                            {
                                lastUpKind[shown] = ev.Kind;
                                upGlyph[shown].text = UpcomingEventFormat.Glyph(UpcomingEventFormat.ArrowFor(ev.Kind, sample.LaneDropsOnLeft));
                                upText[shown].text = UpcomingEventFormat.Label(ev.Kind, ev.Magnitude);
                                upGlyph[shown].style.color = ev.Kind == UpcomingEventFormat.KindLaneDrop ? UiStyle.Amber : UiStyle.Cyan;
                            }
                            if (d != lastUpDist[shown]) { lastUpDist[shown] = d; upDist[shown].text = intCache.Get(d); }
                            upRows[shown].style.opacity = 0.55f + 0.45f * UpcomingEventFormat.Urgency(ev.DistanceAheadM, upcomingUrgentM);
                            UiStyle.SetVisible(upRows[shown], true);
                            shown++;
                        }
                    }
                }
            }
            for (int i = shown; i < upRows.Length; i++)
            {
                if (lastUpKind[i] != null || lastUpDist[i] >= 0) { lastUpKind[i] = null; lastUpDist[i] = -1; UiStyle.SetVisible(upRows[i], false); }
            }
        }

        // ------------------------------------------------------------------ events

        void OnRunStarted() { moneyAnim.Snap(0); lastRunMoneyShown = long.MinValue; }

        void OnNotification(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            ToastKind kind = ToastKind.Info;
            if (text == "CAUGHT" || text == "SPEED UP" || text.Contains("POLICE")) kind = ToastKind.Police;
            else if (text.Contains("KM") || text.Contains("MI ") || text.Contains("MILESTONE")) kind = ToastKind.Milestone;
            toasts.Push(text, Time.unscaledTime, kind);
        }

        void OnNearMiss(NearMissInfo n) { if (showRewardPopups) toasts.Push("NEAR MISS", Time.unscaledTime, ToastKind.NearMiss, n.Reward); }
        void OnLaneSplit(LaneSplitInfo l) { if (showRewardPopups) toasts.Push("LANE SPLIT", Time.unscaledTime, ToastKind.LaneSplit, l.Reward); }

        void OnWheelieEnded(WheelieResult w)
        {
            if (!showRewardPopups) return;
            if (w.LoopedOut) toasts.Push("LOOP OUT", Time.unscaledTime, ToastKind.Warning);
            else if (w.Crashed) return;     // ended by a crash: nothing was landed, nothing is paid
            else toasts.Push("WHEELIE", Time.unscaledTime, ToastKind.Wheelie, w.Reward);
        }

        /// <summary>Pushes a toast from code (tests, other systems without RunEvents).</summary>
        public void Toast(string text, ToastKind kind = ToastKind.Info, long amount = 0) => toasts.Push(text, Time.unscaledTime, kind, amount);
    }
}
