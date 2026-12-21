using System.Globalization;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NoHesi.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.Scenes
{
    /// <summary>
    /// Interactive driver of the twelve repeatable physics scenarios in the PhysicsTest scene. Shows a UI Toolkit
    /// list (one row per scenario with its target and the latest verdict), a console of headline results and a
    /// live readout; runs the selected scenario through <see cref="ScenarioRunnerModel"/> by scripting a
    /// <see cref="ScriptedInputSource"/> every physics step, logs the result to the screen and Debug.Log, and
    /// resets the bike (pose, speed, wheelie and crash state, weather, wall) between runs. While idle the bike is
    /// handed back to the scene's input source so the track can be ridden by hand.
    /// </summary>
    [DefaultExecutionOrder(40)]
    public sealed class ScenarioRunner : MonoBehaviour
    {
        [Header("Scripts")]
        [Tooltip("Pass/fail thresholds and script gains of every scenario (design §16 defaults).")] public ScenarioThresholds thresholds = new ScenarioThresholds();
        [Tooltip("Seconds the bike settles on its suspension after a reset before the script starts.")] public float settleBeforeStartS = 0.3f;
        [Tooltip("Seconds between the end of one queued scenario and the reset for the next (run all).")] public float pauseBetweenRunsS = 1.5f;
        [Tooltip("Hand the bike to the scene's input source (keyboard/gamepad) while no scenario runs.")] public bool manualControlWhenIdle = true;
        [Tooltip("Write every headline to Debug.Log as well as the on-screen console.")] public bool logToConsole = true;

        [Header("Start pose")]
        [Tooltip("Distance along the road where every scenario starts (m).")] public float startDistanceM = 0f;
        [Tooltip("Lane of the start pose: -1 = rightmost, -2 = centre, otherwise an index from the left.")] public int startLane = -2;
        [Tooltip("Lift of the reset pose above the road surface (m).")] public float startLiftM = 0.02f;

        [Header("Wet scenarios")]
        [Tooltip("Grip multiplier of the wet road registered for wet scenarios (design: 0.62 of dry).")] [Range(0.05f, 1f)] public float wetGripMultiplier = 0.62f;
        [Tooltip("Road wetness registered for wet scenarios (0..1).")] [Range(0f, 1f)] public float wetWetness = 1f;

        [Header("Collision wall")]
        [Tooltip("Width of the wall across the road (m).")] public float wallWidthM = 14f;
        [Tooltip("Height of the wall (m).")] public float wallHeightM = 1f;
        [Tooltip("Thickness of the wall (m).")] public float wallThicknessM = 1f;
        [Tooltip("Colour of the wall.")] public Color wallColor = new Color(0.75f, 0.75f, 0.72f);

        [Header("Keys")]
        [Tooltip("Run the highlighted scenario.")] public KeyCode runKey = KeyCode.Return;
        [Tooltip("Run every scenario in order.")] public KeyCode runAllKey = KeyCode.F5;
        [Tooltip("Abort the running scenario (and the queue).")] public KeyCode abortKey = KeyCode.Backspace;
        [Tooltip("Move the highlight up.")] public KeyCode upKey = KeyCode.PageUp;
        [Tooltip("Move the highlight down.")] public KeyCode downKey = KeyCode.PageDown;
        [Tooltip("Show/hide the panel.")] public KeyCode togglePanelKey = KeyCode.F1;

        [Header("Panel")]
        [Tooltip("Build the UI Toolkit panel (off for headless tests).")] public bool buildUi = true;
        [Tooltip("Panel width (px at 1920x1080).")] public float panelWidthPx = 560f;
        [Tooltip("Row font size.")] public float rowFontSize = 18f;
        [Tooltip("Console lines kept on screen.")] public int consoleLines = 8;
        [Tooltip("Live readout refresh rate while a scenario runs (Hz).")] public float readoutHz = 5f;

        // ---- wiring ----
        MotorcycleController controller;
        WheelieSystem wheelie;
        CrashSystem crash;
        IRoadNetwork road;
        IRiderInputSource idleInput;
        readonly ScriptedInputSource scripted = new ScriptedInputSource();
        ScenarioRunnerModel model;
        ScenarioBoard board;
        ScenarioWeather wetWeather;
        IWeatherState liveWeather;
        bool wetRegistered;
        GameObject wall;

        // ---- state ----
        int selected;
        bool armed;             // reset done, waiting for the settle timer
        float settleTimer;
        float betweenTimer;
        bool betweenPending;
        ScenarioKind pendingKind;
        Vector3 startPos;
        Quaternion startRot = Quaternion.identity;
        bool scriptedBound;
        string lastHeadline = "";

        // ---- ui ----
        VisualElement layer, panel;
        Label title, summary, status, readout;
        Label[] rowMarkers;
        VisualElement[] rows;
        Label[] console;
        float readoutTimer;
        int lastPhase = -1;
        bool panelVisible = true;

        public ScenarioRunnerModel Model => model;
        public ScenarioBoard Board => board;
        public bool IsRunning => model != null && (model.IsRunning || armed);
        public bool QueueActive => board != null && board.QueueActive;
        public int SelectedIndex => selected;
        public ScenarioKind Selected => (ScenarioKind)selected;
        public string LastHeadline => lastHeadline;
        public MotorcycleController Controller => controller;
        public GameObject Wall => wall;

        void Awake()
        {
            model = new ScenarioRunnerModel(thresholds);
            board = new ScenarioBoard(Mathf.Max(1, consoleLines));
            wetWeather = ScenarioWeather.Wet(wetGripMultiplier, wetWetness);
        }

        void Start()
        {
            Resolve();
            if (buildUi) BuildUi();
        }

        void OnDisable()
        {
            if (model != null && model.IsRunning) model.Abort();
            RestoreWeather();
            HandBackControl();
        }

        void OnDestroy()
        {
            if (wall != null) Destroy(wall);
            if (layer != null) layer.RemoveFromHierarchy();
        }

        /// <summary>Binds the bike explicitly (otherwise GameServices.Player is used).</summary>
        public void Bind(MotorcycleController bike)
        {
            controller = bike;
            scriptedBound = false;
            if (controller != null)
            {
                wheelie = controller.GetComponent<WheelieSystem>();
                crash = controller.GetComponent<CrashSystem>();
            }
        }

        bool Resolve()
        {
            if (controller == null) Bind(GameServices.Player as MotorcycleController);
            if (road == null) road = GameServices.Road;
            if (idleInput == null) idleInput = GameServices.Input;
            if (controller != null && wheelie == null) wheelie = controller.GetComponent<WheelieSystem>();
            if (controller != null && crash == null) crash = controller.GetComponent<CrashSystem>();
            return controller != null;
        }

        // ------------------------------------------------------------------ control

        /// <summary>Selects a row without running it.</summary>
        public void Select(int index) { selected = Mathf.Clamp(index, 0, ScenarioCatalog.Count - 1); RefreshRows(); }

        /// <summary>Runs one scenario now (aborts whatever was running).</summary>
        public void Run(ScenarioKind kind)
        {
            board.QueueOne(kind);
            selected = (int)kind;
            StartNextQueued();
        }

        /// <summary>Runs every scenario in catalogue order.</summary>
        public void RunAll()
        {
            board.QueueAll();
            StartNextQueued();
        }

        /// <summary>Stops the running scenario and empties the queue; the bike is handed back to manual control.</summary>
        public void Abort()
        {
            bool wasRunning = model.IsRunning || armed || betweenPending;
            model.Abort();
            armed = false;
            betweenPending = false;
            board.CancelQueue();
            RestoreWeather();
            HandBackControl();
            if (wasRunning) SetStatus("aborted");
            RefreshRows();
        }

        /// <summary>Clears every recorded result and the console.</summary>
        public void ClearResults()
        {
            board.Clear();
            RefreshRows();
            RefreshConsole();
            SetStatus("idle");
        }

        void StartNextQueued()
        {
            if (!board.TryDequeue(out var kind)) { HandBackControl(); RefreshRows(); return; }
            if (!Resolve()) { board.CancelQueue(); SetStatus("no bike"); return; }
            pendingKind = kind;
            betweenPending = false;
            ResetBikeFor(ScenarioCatalog.Get(kind));
            armed = true;
            settleTimer = Mathf.Max(0f, settleBeforeStartS);
            selected = (int)kind;
            lastPhase = -1;
            SetStatus("resetting");
            RefreshRows();
        }

        void ResetBikeFor(ScenarioDefinition def)
        {
            if (model.IsRunning) model.Abort();
            ResolveStartPose();
            if (!scriptedBound) { controller.SetInputSource(scripted); scriptedBound = true; }
            scripted.Next = RiderInput.None;
            if (crash != null) crash.ResetState();
            controller.ResetTo(startPos, startRot, Mathf.Max(0f, def.StartSpeedMs));
            // The 0-100 and 100-0 figures of design §6.9 are those of warm tyres; a reset leaves them cold (85 % grip).
            if (def.Kind == ScenarioKind.Acceleration0To100 || def.Kind == ScenarioKind.Braking100To0) controller.SetTyreWarmup(1f);
            if (wheelie != null) wheelie.ResetState();
            if (def.Wet) RegisterWet(); else RestoreWeather();
            PlaceWall(def);
        }

        void ResolveStartPose()
        {
            if (!BootstrapUtil.TryStartPose(road, startDistanceM, startLane, startLiftM, out startPos, out startRot))
            {
                startPos = new Vector3(0f, startLiftM, startDistanceM);
                startRot = Quaternion.identity;
            }
        }

        void PlaceWall(ScenarioDefinition def)
        {
            if (!def.NeedsWall)
            {
                if (wall != null) wall.SetActive(false);
                return;
            }
            Vector3 forward = startRot * Vector3.forward;
            Vector3 up = startRot * Vector3.up;
            Vector3 centre = startPos + forward * def.WallDistanceM + up * (wallHeightM * 0.5f - startLiftM);
            if (wall == null)
            {
                wall = PrimitiveFactory.Box("ScenarioWall", transform, Vector3.zero, new Vector3(wallWidthM, wallHeightM, wallThicknessM), PrimitiveFactory.Lit(wallColor, 0.2f), true, Layers.Environment);
                wall.transform.SetParent(null, true);
            }
            wall.transform.SetPositionAndRotation(centre, startRot);
            wall.SetActive(true);
        }

        void RegisterWet()
        {
            if (wetRegistered) return;
            wetWeather.GripMultiplier = Mathf.Clamp(wetGripMultiplier, 0.05f, 1f);
            wetWeather.Wetness = Mathf.Clamp01(wetWetness);
            liveWeather = GameServices.Weather;
            GameServices.Register<IWeatherState>(wetWeather);
            wetRegistered = true;
        }

        void RestoreWeather()
        {
            if (!wetRegistered) return;
            wetRegistered = false;
            if (ReferenceEquals(GameServices.Weather, wetWeather))
            {
                if (liveWeather != null) GameServices.Register<IWeatherState>(liveWeather);
                else GameServices.Unregister<IWeatherState>();
            }
            liveWeather = null;
        }

        void HandBackControl()
        {
            if (!manualControlWhenIdle || controller == null || !scriptedBound) return;
            if (idleInput == null) idleInput = GameServices.Input;
            scripted.Next = RiderInput.None;
            controller.SetInputSource(idleInput);
            scriptedBound = false;
        }

        // ------------------------------------------------------------------ stepping

        void FixedUpdate()
        {
            if (controller == null && !Resolve()) return;
            float dt = Time.fixedDeltaTime;

            if (betweenPending)
            {
                betweenTimer -= dt;
                if (betweenTimer <= 0f) StartNextQueued();
                return;
            }

            if (armed)
            {
                settleTimer -= dt;
                scripted.Next = RiderInput.None;
                if (settleTimer > 0f) return;
                armed = false;
                model.Start(pendingKind);
                SetStatus("running");
            }

            if (!model.IsRunning) return;

            var t = controller.Telemetry;
            var s = new ScenarioTelemetry
            {
                SpeedMs = t.SpeedMs,
                LeanDeg = t.LeanDeg,
                LeanRateDegS = t.LeanRateDegS,
                PitchDeg = t.PitchDeg,
                PitchRateDegS = t.PitchRateDegS,
                DistanceM = t.DistanceM,
                BalancePointDeg = t.BalancePointDeg,
                FrontSlip = t.FrontSlip,
                RearSlip = t.RearSlip,
                FrontGrounded = t.FrontGrounded,
                RearGrounded = t.RearGrounded,
                Crashed = controller.IsCrashed || (crash != null && crash.HasCrashed),
                LoopOut = wheelie != null && wheelie.LoopOutRaised
            };
            scripted.Next = model.Step(in s, dt);
            if (model.IsComplete) OnComplete();
        }

        void OnComplete()
        {
            var result = model.Result;
            board.Record(in result);
            lastHeadline = result.Headline ?? "";
            if (logToConsole) Debug.Log("[Scenario] " + lastHeadline);
            scripted.Next = RiderInput.None;
            RefreshRows();
            RefreshConsole();
            if (summary != null) summary.text = board.SummaryLine();
            if (board.QueueActive)
            {
                betweenPending = true;
                betweenTimer = Mathf.Max(0f, pauseBetweenRunsS);
                SetStatus(result.Passed ? "pass, next queued" : "fail, next queued");
            }
            else
            {
                RestoreWeather();
                HandBackControl();
                SetStatus(result.Passed ? "pass" : "fail");
            }
        }

        // ------------------------------------------------------------------ keys and readout

        void Update()
        {
            if (Input.GetKeyDown(togglePanelKey)) { panelVisible = !panelVisible; if (panel != null) panel.style.display = panelVisible ? DisplayStyle.Flex : DisplayStyle.None; }
            if (Input.GetKeyDown(upKey)) Select(selected - 1);
            if (Input.GetKeyDown(downKey)) Select(selected + 1);
            if (Input.GetKeyDown(runKey)) Run(Selected);
            if (Input.GetKeyDown(runAllKey)) RunAll();
            if (Input.GetKeyDown(abortKey)) Abort();

            if (readout == null) return;
            if (!model.IsRunning && !armed) return;
            readoutTimer -= Time.unscaledDeltaTime;
            if (model.IsRunning && model.Phase != lastPhase) { lastPhase = model.Phase; readoutTimer = 0f; }
            if (readoutTimer > 0f) return;
            readoutTimer = 1f / Mathf.Max(0.5f, readoutHz);
            var t = controller != null ? controller.Telemetry : default;
            var c = CultureInfo.InvariantCulture;
            readout.text = (model.IsRunning ? model.PhaseName : "settling") + "  t=" + model.ElapsedS.ToString("0.0", c) + " s  "
                           + (t.SpeedMs * 3.6f).ToString("0", c) + " km/h  lean " + t.LeanDeg.ToString("0.0", c) + "  pitch " + t.PitchDeg.ToString("0.0", c)
                           + "  gear " + t.Gear.ToString(c) + "  " + t.Rpm.ToString("0", c) + " rpm";
        }

        // ------------------------------------------------------------------ ui

        void BuildUi()
        {
            var uiRoot = UiRoot.EnsureExists();
            if (uiRoot == null || uiRoot.Root == null) return;
            layer = uiRoot.CreateLayer("scenario-layer", uiRoot.MenuLayer != null ? uiRoot.MenuLayer : uiRoot.Root);
            panel = UiStyle.MakePanel(12f, UiStyle.PanelBg, 10f);
            panel.pickingMode = PickingMode.Position;
            panel.style.position = Position.Absolute;
            panel.style.left = 24; panel.style.top = 24;
            panel.style.width = panelWidthPx;
            panel.style.flexDirection = FlexDirection.Column;
            layer.Add(panel);

            title = UiStyle.MakeLabel("PHYSICS TEST SCENARIOS", rowFontSize + 8f, UiStyle.Cyan, FontStyle.Bold);
            panel.Add(title);
            summary = UiStyle.MakeLabel(board.SummaryLine(), rowFontSize, UiStyle.TextDim);
            panel.Add(summary);

            var buttons = UiStyle.Row(4f);
            buttons.pickingMode = PickingMode.Position;
            buttons.Add(UiStyle.MakeButton("RUN ALL", RunAll, rowFontSize, 120f));
            buttons.Add(UiStyle.MakeButton("ABORT", Abort, rowFontSize, 100f));
            buttons.Add(UiStyle.MakeButton("CLEAR", ClearResults, rowFontSize, 100f));
            panel.Add(buttons);

            int n = ScenarioCatalog.Count;
            rows = new VisualElement[n];
            rowMarkers = new Label[n];
            for (int i = 0; i < n; i++)
            {
                var def = ScenarioCatalog.All[i];
                int index = i;
                var row = UiStyle.Row(2f);
                row.pickingMode = PickingMode.Position;
                UiStyle.SetBorder(row, 1f, UiStyle.Transparent);
                UiStyle.SetRadius(row, 4f);
                row.style.paddingLeft = 4; row.style.paddingRight = 4;
                row.RegisterCallback<MouseDownEvent>(_ => Select(index));
                var runButton = UiStyle.MakeButton("RUN", () => Run((ScenarioKind)index), rowFontSize - 2f, 60f);
                runButton.style.height = rowFontSize * 1.6f;
                row.Add(runButton);
                var col = UiStyle.Column();
                col.style.flexGrow = 1;
                col.Add(UiStyle.MakeLabel(def.Name, rowFontSize, UiStyle.Text, FontStyle.Bold));
                col.Add(UiStyle.MakeLabel(def.Target, rowFontSize - 4f, UiStyle.TextDim));
                row.Add(col);
                var marker = UiStyle.MakeLabel("", rowFontSize, UiStyle.TextDim, FontStyle.Bold, TextAnchor.MiddleRight);
                marker.style.minWidth = 56f;
                row.Add(marker);
                rows[i] = row;
                rowMarkers[i] = marker;
                panel.Add(row);
            }

            status = UiStyle.MakeLabel("idle", rowFontSize, UiStyle.Amber, FontStyle.Bold);
            status.style.marginTop = 6;
            panel.Add(status);
            readout = UiStyle.MakeLabel("", rowFontSize - 3f, UiStyle.TextDim);
            panel.Add(readout);

            var consolePanel = UiStyle.MakePanel(6f, UiStyle.PanelBgSolid, 6f);
            consolePanel.style.marginTop = 6;
            console = new Label[Mathf.Max(1, consoleLines)];
            for (int i = 0; i < console.Length; i++)
            {
                console[i] = UiStyle.MakeLabel("", rowFontSize - 3f, UiStyle.TextDim);
                console[i].style.whiteSpace = WhiteSpace.Normal;
                consolePanel.Add(console[i]);
            }
            panel.Add(consolePanel);
            var hint = UiStyle.MakeLabel(KeyHint(), rowFontSize - 5f, UiStyle.TextDim);
            hint.style.marginTop = 4;
            panel.Add(hint);
            RefreshRows();
        }

        string KeyHint()
        {
            return runKey + " run   " + runAllKey + " run all   " + abortKey + " abort   " + upKey + "/" + downKey + " select   " + togglePanelKey + " panel";
        }

        void RefreshRows()
        {
            if (rows == null) return;
            for (int i = 0; i < rows.Length; i++)
            {
                UiStyle.SetBorderColor(rows[i], i == selected ? UiStyle.Cyan : UiStyle.Transparent);
                var e = board.Get((ScenarioKind)i);
                string marker = ScenarioBoard.Marker(in e);
                if (rowMarkers[i].text != marker) rowMarkers[i].text = marker;
                rowMarkers[i].style.color = !e.HasResult ? UiStyle.TextDim : (e.Last.Passed ? UiStyle.Green : UiStyle.Danger);
            }
        }

        void RefreshConsole()
        {
            if (console == null) return;
            int count = board.LogCount;
            for (int i = 0; i < console.Length; i++)
            {
                string line = i < count ? board.LogLine(i) : "";
                if (console[i].text != line) console[i].text = line;
                if (i < count)
                {
                    bool pass = line.EndsWith("PASS", System.StringComparison.Ordinal);
                    console[i].style.color = pass ? UiStyle.Green : UiStyle.Danger;
                }
            }
        }

        void SetStatus(string text)
        {
            if (status != null && status.text != text) status.text = text;
        }
    }
}
