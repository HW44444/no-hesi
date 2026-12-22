using System;
using System.Collections.Generic;
using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Core.UI;
using NoHesi.Progression;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Settings screen (design §13.2). Gameplay: units, camera, the assists (automatic gearbox, ABS, stability,
    /// wheelie assist, traction control), chill, minimap. Graphics: quality preset (Low … Ultra), resolution,
    /// fullscreen, vsync, frame cap, motion blur, rain quality. Audio: master, engine, environment, effects, UI
    /// and ambience volumes. Controls: steer sensitivity, weight inversion and a rebinding table with
    /// "press a key" capture for the keyboard and button / axis capture for the gamepad.
    /// Every change is written to <see cref="GameSettingsData"/>, saved (debounced), and pushed to the live systems
    /// (<see cref="LegacyInputSource"/>, <see cref="RiderCamera"/>, <see cref="WheelieSystem"/>,
    /// <see cref="RiderAssistApplier"/>, <see cref="AudioSettingsApplier"/>, QualitySettings / Screen).
    /// Usable standalone (main menu) and on top of the pause menu.
    /// </summary>
    [DefaultExecutionOrder(410)]
    public sealed class SettingsController : MonoBehaviour
    {
        [Header("Layout")]
        [Tooltip("Panel width (px at 1920×1080).")] public float panelWidth = 1100f;
        [Tooltip("Panel height (px); the content scrolls inside.")] public float panelHeight = 940f;
        [Tooltip("Row font size.")] public float rowFontSize = 24f;
        [Tooltip("Title font size.")] public float titleFontSize = 48f;
        [Tooltip("Width of a keyboard binding button (px).")] public float keyButtonWidth = 230f;
        [Tooltip("Width of a gamepad binding button (px).")] public float padButtonWidth = 250f;

        [Header("Ranges")]
        [Tooltip("Lowest steer sensitivity on the slider.")] public float steerSensitivityMin = 0.5f;
        [Tooltip("Highest steer sensitivity on the slider.")] public float steerSensitivityMax = 2.0f;
        [Tooltip("Slider snapping step for volumes.")] public float volumeStep = 0.05f;
        [Tooltip("Frame-rate caps cycled by the frame cap button (0 = unlimited).")] public int[] frameCaps = { 60, 120, 144, 0 };
        [Tooltip("Smallest width offered by the resolution row (px); smaller display modes are skipped.")] public int minResolutionWidth = 1024;

        [Header("Behaviour")]
        [Tooltip("Apply the saved graphics/vsync/frame cap to Unity when this component starts (the boot scene normally does this).")] public bool applySavedOnStart = false;
        [Tooltip("Write the save file after changes (off: only when the screen closes).")] public bool saveOnEveryChange = true;
        [Tooltip("Seconds of inactivity before a change is written (slider drags are coalesced into one write).")] public float saveDebounceS = 0.5f;
        [Tooltip("Show the rebinding table.")] public bool showBindings = true;

        [Header("Rebinding capture")]
        [Tooltip("Seconds a 'press a key' capture waits before it gives up (unscaled).")] public float captureTimeoutS = 6f;
        [Tooltip("Axis movement from its resting value that counts as the captured axis.")] [Range(0.2f, 0.95f)] public float captureAxisThreshold = 0.6f;
        [Tooltip("Key that cancels a capture (it cannot be bound through the capture).")] public KeyCode captureCancelKey = KeyCode.Escape;
        [Tooltip("Gamepad buttons polled during a capture (JoystickButton0 … this many).")] [Range(1, 20)] public int captureButtonCount = 20;

        enum CaptureKind { None, Key, Pad }

        VisualElement overlay;
        ScrollView content;
        Button valueUnits, valueCamera, valueGraphics, valueFrameCap, valueResolution, valueRain;
        Label statusLabel;
        UiNavigation.FocusGroup group;
        Action onClose;
        bool visible;
        bool dirty;
        float dirtyTimer;
        AudioSettingsApplier audioApplier;

        // rebinding
        InputBindings bindings;
        bool ownsBindings;
        CaptureKind capture;
        string captureAction;
        Button captureButton;
        string captureOriginalText;
        float captureTimer;
        bool captureArmed;
        bool resumeNavigationWhenReleased;
        readonly Dictionary<string, Button> keyButtons = new Dictionary<string, Button>(24);
        readonly Dictionary<string, Button> padButtons = new Dictionary<string, Button>(24);
        static KeyCode[] bindableKeys;
        static string[] captureAxes;
        float[] axisBaseline;

        // resolution list (distinct sizes of the display's modes)
        int[] resWidths = new int[0], resHeights = new int[0];

        public bool IsVisible => visible;
        /// <summary>True while a "press a key" / gamepad capture is waiting for input.</summary>
        public bool IsCapturing => capture != CaptureKind.None;

        void Start()
        {
            if (applySavedOnStart) ApplyToSystems(CurrentSettings());
        }

        void OnDisable() { if (visible) Hide(); FlushSave(); }

        void OnDestroy()
        {
            if (ownsBindings && bindings != null) Destroy(bindings);
        }

        void Update()
        {
            if (capture != CaptureKind.None) UpdateCapture();
            else if (resumeNavigationWhenReleased && !Input.anyKey) ResumeNavigation();

            if (!dirty) return;
            dirtyTimer -= Time.unscaledDeltaTime;
            if (dirtyTimer <= 0f) FlushSave();
        }

        void FlushSave()
        {
            if (!dirty) return;
            dirty = false;
            var save = GameServices.Save;
            if (save != null) save.Save();
            if (statusLabel != null && visible) statusLabel.text = "Saved";
        }

        static GameSettingsData CurrentSettings()
        {
            var save = GameServices.Save;
            return save != null && save.Data != null ? save.Data.settings : new GameSettingsData();
        }

        // ------------------------------------------------------------------ show / hide

        public void Show(Action onCloseCallback = null)
        {
            var ui = UiRoot.EnsureExists();
            if (ui == null || !ui.IsReady) return;
            if (visible) Hide();
            onClose = onCloseCallback;
            var s = CurrentSettings();
            audioApplier = FindFirstObjectByType<AudioSettingsApplier>();
            BuildResolutionList();

            overlay = UiStyle.MakeOverlay(UiStyle.Overlay);
            var panel = UiStyle.MakePanel(28f, UiStyle.PanelBgSolid, 12f);
            panel.style.width = panelWidth; panel.style.height = panelHeight;
            panel.style.maxHeight = Length.Percent(96f);
            panel.style.flexDirection = FlexDirection.Column;
            var title = UiStyle.MakeLabel("SETTINGS", titleFontSize, UiStyle.Cyan, FontStyle.Bold);
            panel.Add(title);
            statusLabel = UiStyle.MakeLabel("", rowFontSize * 0.8f, UiStyle.TextDim);
            panel.Add(statusLabel);
            content = UiStyle.MakeScrollView();
            content.style.marginTop = 8;
            panel.Add(content);

            group = ui.Navigation != null ? ui.Navigation.Push("settings", Close) : null;

            // ---- Gameplay ----
            Section("GAMEPLAY");
            valueUnits = CycleRow("Units", SettingsMath.UnitsLabel(s.speedUnit), () => { var d = CurrentSettings(); d.speedUnit = SettingsMath.NextUnit(d.speedUnit); valueUnits.text = SettingsMath.UnitsLabel(d.speedUnit); Commit(d); });
            valueCamera = CycleRow("Camera", SettingsMath.CameraModeLabel(s.cameraMode), () => { var d = CurrentSettings(); d.cameraMode = SettingsMath.NextCameraMode(d.cameraMode); valueCamera.text = SettingsMath.CameraModeLabel(d.cameraMode); Commit(d); });
            ToggleRow("Automatic gearbox", s.autoGearbox, v => { var d = CurrentSettings(); d.autoGearbox = v; Commit(d); });
            ToggleRow("ABS", s.abs, v => { var d = CurrentSettings(); d.abs = v; Commit(d); });
            ToggleRow("Stability assist", s.stabilityAssist, v => { var d = CurrentSettings(); d.stabilityAssist = v; Commit(d); });
            ToggleRow("Wheelie assist", s.wheelieAssist, v => { var d = CurrentSettings(); d.wheelieAssist = v; Commit(d); });
            ToggleRow("Traction control (bikes with the tier 3 ECU)", s.tractionControl, v => { var d = CurrentSettings(); d.tractionControl = v; Commit(d); });
            ToggleRow("Chill mode (easier, half money; from the next run)", s.chill, v => { var d = CurrentSettings(); d.chill = v; Commit(d); });
            ToggleRow("Show minimap", s.showMinimap, v => { var d = CurrentSettings(); d.showMinimap = v; Commit(d); });

            // ---- Graphics ----
            Section("GRAPHICS");
            valueGraphics = CycleRow("Quality preset", SettingsMath.GraphicsTierLabel(s.graphicsTier), () => { var d = CurrentSettings(); d.graphicsTier = SettingsMath.NextGraphicsTier(d.graphicsTier); valueGraphics.text = SettingsMath.GraphicsTierLabel(d.graphicsTier); Commit(d); });
            valueResolution = CycleRow("Resolution", SettingsMath.ResolutionLabel(s.resolutionWidth, s.resolutionHeight), NextResolution);
            ToggleRow("Fullscreen", s.fullscreen, v => { var d = CurrentSettings(); d.fullscreen = v; Commit(d); DisplaySettingsApplier.ApplyResolution(d); });
            ToggleRow("VSync", s.vsync, v => { var d = CurrentSettings(); d.vsync = v; Commit(d); });
            valueFrameCap = CycleRow("Frame cap", FrameCapLabel(s.targetFrameRate), () => { var d = CurrentSettings(); d.targetFrameRate = NextFrameCap(d.targetFrameRate); valueFrameCap.text = FrameCapLabel(d.targetFrameRate); Commit(d); });
            ToggleRow("Motion blur", s.motionBlur, v => { var d = CurrentSettings(); d.motionBlur = v; Commit(d); });
            valueRain = CycleRow("Rain quality", SettingsMath.RainQualityLabel(s.rainQuality), () => { var d = CurrentSettings(); d.rainQuality = SettingsMath.NextRainQuality(d.rainQuality); valueRain.text = SettingsMath.RainQualityLabel(d.rainQuality); Commit(d); });

            // ---- Audio ----
            Section("AUDIO");
            SliderRow("Master volume", 0f, 1f, s.masterVolume, v => { var d = CurrentSettings(); d.masterVolume = SettingsMath.Snap(v, 0f, 1f, volumeStep); Commit(d); });
            SliderRow("Engine volume", 0f, 1f, s.engineVolume, v => { var d = CurrentSettings(); d.engineVolume = SettingsMath.Snap(v, 0f, 1f, volumeStep); Commit(d); });
            SliderRow("Environment volume (wind, rain, traffic)", 0f, 1f, s.environmentVolume, v => { var d = CurrentSettings(); d.environmentVolume = SettingsMath.Snap(v, 0f, 1f, volumeStep); Commit(d); });
            SliderRow("Effects volume", 0f, 1f, s.effectsVolume, v => { var d = CurrentSettings(); d.effectsVolume = SettingsMath.Snap(v, 0f, 1f, volumeStep); Commit(d); });
            SliderRow("UI volume", 0f, 1f, s.uiVolume, v => { var d = CurrentSettings(); d.uiVolume = SettingsMath.Snap(v, 0f, 1f, volumeStep); Commit(d); });
            SliderRow("Music / ambience volume", 0f, 1f, s.musicVolume, v => { var d = CurrentSettings(); d.musicVolume = SettingsMath.Snap(v, 0f, 1f, volumeStep); Commit(d); });

            // ---- Controls ----
            Section("CONTROLS");
            SliderRow("Steer sensitivity", steerSensitivityMin, steerSensitivityMax, s.steerSensitivity, v => { var d = CurrentSettings(); d.steerSensitivity = SettingsMath.Snap(v, steerSensitivityMin, steerSensitivityMax, 0.05f); Commit(d); });
            ToggleRow("Invert rider weight", s.invertRiderWeight, v => { var d = CurrentSettings(); d.invertRiderWeight = v; Commit(d); });
            if (showBindings) BuildBindings();

            var buttons = UiStyle.Row();
            buttons.style.justifyContent = Justify.FlexEnd;
            buttons.style.marginTop = 12;
            buttons.style.flexShrink = 0;
            var reset = UiStyle.MakeButton("Reset defaults", ResetDefaults, rowFontSize, 200f);
            var back = UiStyle.MakeButton("Back", Close, rowFontSize, 160f);
            buttons.Add(reset); buttons.Add(back);
            panel.Add(buttons);
            Nav(reset); Nav(back);

            overlay.Add(panel);
            ui.MenuLayer.Add(overlay);
            visible = true;
        }

        public void Hide()
        {
            if (!visible) return;
            visible = false;
            CancelCapture();
            ResumeNavigation();
            var ui = UiRoot.Current;
            if (ui != null && ui.Navigation != null && group != null) ui.Navigation.Pop(group);
            group = null;
            if (overlay != null) overlay.RemoveFromHierarchy();
            overlay = null;
            keyButtons.Clear(); padButtons.Clear();
            dirty = true;
            FlushSave();
        }

        void Close()
        {
            var cb = onClose;
            onClose = null;
            Hide();
            cb?.Invoke();
        }

        // ------------------------------------------------------------------ rows

        void Section(string text)
        {
            var l = UiStyle.MakeLabel(text, rowFontSize * 0.9f, UiStyle.Magenta, FontStyle.Bold);
            l.style.marginTop = 14; l.style.marginBottom = 4;
            content.Add(l);
        }

        VisualElement RowBase(string label)
        {
            var row = UiStyle.Row();
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.minHeight = rowFontSize * 2f;
            row.Add(UiStyle.MakeLabel(label, rowFontSize, UiStyle.Text));
            content.Add(row);
            return row;
        }

        /// <summary>A row whose value is a button that cycles through the options; the button text is the value.</summary>
        Button CycleRow(string label, string value, Action onCycle)
        {
            var row = RowBase(label);
            var b = UiStyle.MakeButton(value, onCycle, rowFontSize, 300f);
            row.Add(b);
            Nav(b);
            return b;
        }

        void ToggleRow(string label, bool value, Action<bool> onChange)
        {
            var row = RowBase(label);
            var t = UiStyle.MakeToggle("", value, onChange, rowFontSize);
            row.Add(t);
            Nav(t);
        }

        void SliderRow(string label, float min, float max, float value, Action<float> onChange)
        {
            var row = RowBase(label);
            var s = UiStyle.MakeSlider("", min, max, value, onChange, rowFontSize);
            row.Add(s);
            Nav(s);
        }

        void Nav(VisualElement e) { if (group != null && UiRoot.Current != null && UiRoot.Current.Navigation != null) UiRoot.Current.Navigation.Add(group, e); }

        // ------------------------------------------------------------------ resolution

        void BuildResolutionList()
        {
            var modes = Screen.resolutions;
            var w = new List<int>(16); var h = new List<int>(16);
            if (modes != null)
            {
                for (int i = 0; i < modes.Length; i++)
                {
                    int mw = modes[i].width, mh = modes[i].height;
                    if (mw < minResolutionWidth) continue;
                    bool seen = false;
                    for (int k = 0; k < w.Count; k++) if (w[k] == mw && h[k] == mh) { seen = true; break; }
                    if (!seen) { w.Add(mw); h.Add(mh); }
                }
            }
            resWidths = w.ToArray(); resHeights = h.ToArray();
        }

        void NextResolution()
        {
            var d = CurrentSettings();
            int idx = SettingsMath.NextResolutionIndex(resWidths, resHeights, d.resolutionWidth, d.resolutionHeight);
            if (idx < 0) { d.resolutionWidth = 0; d.resolutionHeight = 0; }
            else { d.resolutionWidth = resWidths[idx]; d.resolutionHeight = resHeights[idx]; }
            valueResolution.text = SettingsMath.ResolutionLabel(d.resolutionWidth, d.resolutionHeight);
            Commit(d);
            DisplaySettingsApplier.ApplyResolution(d);
        }

        // ------------------------------------------------------------------ bindings

        // Keyboard action of each row and the gamepad action shown beside it (null = none).
        static readonly string[] rowKeyActions =
        {
            "Throttle", "FrontBrake", "RearBrake", "SteerLeft", "SteerRight", "WeightForward", "WeightBack",
            "ShiftUp", "ShiftDown", "Clutch", "CameraToggle", "WheelieAssist", "LookBack", "UnitsToggle", "Pause", "Restart",
        };
        static readonly string[] rowPadActions =
        {
            "Throttle", "FrontBrake", "RearBrake", "Steer", null, "Weight", null,
            "ShiftUp", "ShiftDown", null, "CameraToggle", "WheelieAssist", "LookBack", "UnitsToggle", "Pause", "Restart",
        };

        /// <summary>The bindings being edited: the live input source's working copy, or a private one built from the save.</summary>
        InputBindings EditableBindings()
        {
            if (GameServices.Input is LegacyInputSource src && src.bindings != null)
            {
                if (ownsBindings && bindings != null) Destroy(bindings);
                ownsBindings = false;
                bindings = src.bindings;
                return bindings;
            }
            if (bindings == null || !ownsBindings)
            {
                bindings = InputBindings.CreateDefault();
                ownsBindings = true;
                bindings.ApplyOverrides(CurrentSettings());
            }
            return bindings;
        }

        void BuildBindings()
        {
            var b = EditableBindings();
            keyButtons.Clear(); padButtons.Clear();
            var head = UiStyle.Row();
            head.style.justifyContent = Justify.FlexEnd;
            var hk = UiStyle.MakeLabel("KEYBOARD", rowFontSize * 0.7f, UiStyle.TextDim, FontStyle.Bold, TextAnchor.MiddleCenter);
            hk.style.width = keyButtonWidth + 8f;
            var hp = UiStyle.MakeLabel("GAMEPAD", rowFontSize * 0.7f, UiStyle.TextDim, FontStyle.Bold, TextAnchor.MiddleCenter);
            hp.style.width = padButtonWidth + 8f;
            head.Add(hk); head.Add(hp);
            content.Add(head);

            for (int i = 0; i < rowKeyActions.Length; i++)
            {
                string keyAction = rowKeyActions[i], padAction = rowPadActions[i];
                var row = RowBase(InputBindings.ActionLabel(keyAction));
                var right = UiStyle.Row();
                Button kb = null;
                kb = UiStyle.MakeButton(KeyName(b.GetKey(keyAction)), () => BeginCapture(CaptureKind.Key, keyAction, kb), rowFontSize * 0.85f, keyButtonWidth);
                kb.style.width = keyButtonWidth;
                right.Add(kb); Nav(kb);
                keyButtons[keyAction] = kb;
                if (padAction != null)
                {
                    Button pb = null;
                    pb = UiStyle.MakeButton(PadName(b, padAction), () => BeginCapture(CaptureKind.Pad, padAction, pb), rowFontSize * 0.85f, padButtonWidth);
                    pb.style.width = padButtonWidth;
                    right.Add(pb); Nav(pb);
                    padButtons[padAction] = pb;
                }
                else right.Add(UiStyle.Spacer(padButtonWidth + 8f, 1f));
                row.Add(right);
            }

            var foot = UiStyle.Row();
            foot.style.justifyContent = Justify.SpaceBetween;
            foot.style.marginTop = 6;
            var note = UiStyle.MakeLabel("Select a binding, then press the new key or gamepad button, or move the axis. " + KeyName(captureCancelKey) + " cancels.", rowFontSize * 0.7f, UiStyle.TextDim);
            note.style.whiteSpace = WhiteSpace.Normal;
            note.style.flexShrink = 1;
            foot.Add(note);
            var resetB = UiStyle.MakeButton("Reset bindings", ResetBindings, rowFontSize * 0.85f, 220f);
            foot.Add(resetB); Nav(resetB);
            content.Add(foot);
        }

        void RefreshBindingButtons()
        {
            var b = EditableBindings();
            foreach (var kv in keyButtons) kv.Value.text = KeyName(b.GetKey(kv.Key));
            foreach (var kv in padButtons) kv.Value.text = PadName(b, kv.Key);
        }

        void ResetBindings()
        {
            CancelCapture();
            var d = CurrentSettings();
            if (d.bindings != null) d.bindings.Clear();
            if (d.gamepadBindings != null) d.gamepadBindings.Clear();
            ReloadLiveBindings(d);
            RefreshBindingButtons();
            Commit(d);
            if (statusLabel != null) statusLabel.text = "Bindings restored";
        }

        /// <summary>Rebuilds the working bindings from the asset defaults plus the settings' overrides.</summary>
        void ReloadLiveBindings(GameSettingsData d)
        {
            if (GameServices.Input is LegacyInputSource src) { src.ReloadBindings(d); return; }
            if (ownsBindings && bindings != null) Destroy(bindings);
            bindings = null; ownsBindings = false;
            EditableBindings();
        }

        // ---- capture ----

        void BeginCapture(CaptureKind kind, string action, Button button)
        {
            if (button == null) return;
            CancelCapture();
            capture = kind;
            captureAction = action;
            captureButton = button;
            captureOriginalText = button.text;
            captureTimer = Mathf.Max(1f, captureTimeoutS);
            captureArmed = false;
            button.text = kind == CaptureKind.Key ? "Press a key…" : (InputBindings.IsPadAxisAction(action) ? AxisPrompt(action) : "Button or axis…");
            button.style.color = UiStyle.Amber;
            if (statusLabel != null) statusLabel.text = "Waiting for input (" + KeyName(captureCancelKey) + " cancels)";
            var ui = UiRoot.Current;
            if (ui != null && ui.Navigation != null) ui.Navigation.Suspended = true;
            resumeNavigationWhenReleased = false;
            EnsureCaptureTables();
        }

        static string AxisPrompt(string action)
        {
            switch (action)
            {
                case "Steer": return "Push right…";
                case "Weight": return "Push forward…";
                default: return "Press the control…";
            }
        }

        void EnsureCaptureTables()
        {
            if (bindableKeys == null)
            {
                var all = (KeyCode[])Enum.GetValues(typeof(KeyCode));
                var list = new List<KeyCode>(all.Length);
                for (int i = 0; i < all.Length; i++)
                    if (all[i] != KeyCode.None && all[i] < KeyCode.Mouse0 && !list.Contains(all[i])) list.Add(all[i]);
                bindableKeys = list.ToArray();
            }
            if (captureAxes == null)
            {
                captureAxes = new string[BindingText.GenericAxisCount];
                for (int i = 0; i < captureAxes.Length; i++) captureAxes[i] = BindingText.GenericAxisStem + (i + 1);
            }
            if (axisBaseline == null || axisBaseline.Length != captureAxes.Length) axisBaseline = new float[captureAxes.Length];
        }

        void UpdateCapture()
        {
            captureTimer -= Time.unscaledDeltaTime;
            if (captureTimer <= 0f || Input.GetKeyDown(captureCancelKey)) { CancelCapture(); if (statusLabel != null) statusLabel.text = "Binding unchanged"; return; }
            // The press that opened the capture (Enter, gamepad A, mouse) must be released before anything is taken;
            // the axes' resting values are sampled at that moment (triggers rest at -1 on some pads).
            if (!captureArmed)
            {
                if (Input.anyKey) return;
                captureArmed = true;
                for (int i = 0; i < captureAxes.Length; i++) axisBaseline[i] = LegacyInputSource.SafeAxis(captureAxes[i]);
                return;
            }

            if (capture == CaptureKind.Key)
            {
                for (int i = 0; i < bindableKeys.Length; i++)
                {
                    if (!Input.GetKeyDown(bindableKeys[i])) continue;
                    FinishKeyCapture(bindableKeys[i]);
                    return;
                }
                return;
            }

            if (!InputBindings.IsPadAxisAction(captureAction))
            {
                int n = Mathf.Clamp(captureButtonCount, 1, 20);
                for (int i = 0; i < n; i++)
                {
                    var code = KeyCode.JoystickButton0 + i;
                    if (!Input.GetKeyDown(code)) continue;
                    FinishPadCapture(code, "");
                    return;
                }
            }
            for (int i = 0; i < captureAxes.Length; i++)
            {
                float delta = LegacyInputSource.SafeAxis(captureAxes[i]) - axisBaseline[i];
                if (Mathf.Abs(delta) < captureAxisThreshold) continue;
                FinishPadCapture(KeyCode.None, BindingText.SignedAxis(captureAxes[i], delta < 0f));
                return;
            }
        }

        void FinishKeyCapture(KeyCode key)
        {
            var d = CurrentSettings();
            var b = EditableBindings();
            string action = captureAction;
            // A key drives one action: the action that had it takes this action's old key (a swap).
            KeyCode previous = b.GetKey(action);
            for (int i = 0; i < InputBindings.KeyActions.Length; i++)
            {
                string other = InputBindings.KeyActions[i];
                if (other != action && b.GetKey(other) == key) b.RebindKey(d, other, previous);
            }
            b.RebindKey(d, action, key);
            EndCapture();
            RefreshBindingButtons();
            Commit(d);
            if (statusLabel != null) statusLabel.text = InputBindings.ActionLabel(action) + " → " + KeyName(key);
        }

        void FinishPadCapture(KeyCode button, string signedAxis)
        {
            var d = CurrentSettings();
            var b = EditableBindings();
            string action = captureAction;
            RebindPadExclusive(b, d, action, button, signedAxis);
            EndCapture();
            RefreshBindingButtons();
            Commit(d);
            if (statusLabel != null) statusLabel.text = InputBindings.ActionLabel(action) + " → " + PadName(b, action);
        }

        /// <summary>
        /// Binds a gamepad control the way keys are bound: a control drives one action, and the action that had it
        /// takes this action's old one. Both changes are stored in the settings.
        /// </summary>
        public static void RebindPadExclusive(InputBindings b, GameSettingsData d, string action, KeyCode button, string signedAxis)
        {
            if (b == null) return;
            string previous = b.PadToText(action);
            b.RebindPad(d, action, button, signedAxis);
            string bound = b.PadToText(action);
            SwapClashingPad(b, d, InputBindings.PadButtonActions, action, bound, previous);
            SwapClashingPad(b, d, InputBindings.PadAxisActions, action, bound, previous);
        }

        /// <summary>
        /// Gives <paramref name="previous"/> to every listed action that is on the control just bound to
        /// <paramref name="action"/>. An analogue action cannot take a button; it keeps its axis then, because an
        /// unbound throttle or steering axis would be worse than a shared one.
        /// </summary>
        static void SwapClashingPad(InputBindings b, GameSettingsData d, string[] actions, string action, string bound, string previous)
        {
            for (int i = 0; i < actions.Length; i++)
            {
                string other = actions[i];
                if (other == action || !PadBindingMath.Clash(action, bound, other, b.PadToText(other))) continue;
                if (BindingText.TryParseButton(previous, out int index))
                {
                    if (!InputBindings.IsPadAxisAction(other)) b.RebindPad(d, other, KeyCode.JoystickButton0 + index, "");
                }
                else if (BindingText.TryParseAxis(previous, out string axis)) b.RebindPad(d, other, KeyCode.None, axis);
            }
        }

        void CancelCapture()
        {
            if (capture == CaptureKind.None) return;
            if (captureButton != null) captureButton.text = captureOriginalText;
            EndCapture();
        }

        void EndCapture()
        {
            if (captureButton != null) captureButton.style.color = UiStyle.Text;
            capture = CaptureKind.None;
            captureButton = null;
            captureAction = null;
            // Navigation comes back once the captured key is released, so it does not also move the highlight.
            resumeNavigationWhenReleased = true;
        }

        void ResumeNavigation()
        {
            resumeNavigationWhenReleased = false;
            var ui = UiRoot.Current;
            if (ui != null && ui.Navigation != null) ui.Navigation.Suspended = false;
        }

        static string PadName(InputBindings b, string action)
        {
            var button = b.GetPadButton(action);
            if (button != KeyCode.None) return KeyName(button);
            string axis = b.GetPadAxis(action);
            if (string.IsNullOrEmpty(axis)) return "-";
            string plain = BindingText.StripSign(axis);
            string shown = plain.StartsWith(BindingText.GenericAxisStem, StringComparison.Ordinal) ? "Axis " + plain.Substring(BindingText.GenericAxisStem.Length) : plain;
            if (BindingText.IsInverted(axis)) return shown + " (−)";
            return InputBindings.IsPadAxisAction(action) ? shown : shown + " (+)";
        }

        static string KeyName(KeyCode k)
        {
            switch (k)
            {
                case KeyCode.None: return "-";
                case KeyCode.JoystickButton0: return "Pad A";
                case KeyCode.JoystickButton1: return "Pad B";
                case KeyCode.JoystickButton2: return "Pad X";
                case KeyCode.JoystickButton3: return "Pad Y";
                case KeyCode.JoystickButton4: return "LB";
                case KeyCode.JoystickButton5: return "RB";
                case KeyCode.JoystickButton6: return "Back";
                case KeyCode.JoystickButton7: return "Start";
                case KeyCode.JoystickButton8: return "L stick click";
                case KeyCode.JoystickButton9: return "R stick click";
                case KeyCode.UpArrow: return "Up";
                case KeyCode.DownArrow: return "Down";
                case KeyCode.LeftArrow: return "Left";
                case KeyCode.RightArrow: return "Right";
                case KeyCode.LeftShift: return "L Shift";
                case KeyCode.RightShift: return "R Shift";
                case KeyCode.LeftControl: return "L Ctrl";
                case KeyCode.RightControl: return "R Ctrl";
                default:
                    int pad = InputBindings.PadButtonIndex(k);
                    return pad >= 0 ? "Pad " + pad : k.ToString();
            }
        }

        // ------------------------------------------------------------------ apply

        void Commit(GameSettingsData d)
        {
            var save = GameServices.Save;
            if (save != null && save.Data != null && !ReferenceEquals(save.Data.settings, d)) save.Data.settings = d;
            ApplyToSystems(d);
            if (saveOnEveryChange) { dirty = true; dirtyTimer = saveDebounceS; }
            if (statusLabel != null) statusLabel.text = "Changed";
        }

        void ResetDefaults()
        {
            CancelCapture();
            var save = GameServices.Save;
            var fresh = new GameSettingsData();
            if (save != null && save.Data != null) save.Data.settings = fresh;
            ReloadLiveBindings(fresh);
            Commit(fresh);
            DisplaySettingsApplier.ApplyResolution(fresh);
            // Rebuild the rows from the fresh settings; the highlight stays on the button that was pressed.
            int keep = group != null ? group.Index : 0;
            var cb = onClose;
            Hide();
            Show(cb);
            var ui = UiRoot.Current;
            if (ui != null && ui.Navigation != null && group != null) ui.Navigation.SetIndex(group, keep);
            if (statusLabel != null) statusLabel.text = "Defaults restored";
        }

        /// <summary>Pushes the settings into the live systems that read them (safe with any of them missing).</summary>
        public void ApplyToSystems(GameSettingsData s)
        {
            if (s == null) return;
            DisplaySettingsApplier.Apply(s);

            if (GameServices.Input is LegacyInputSource input)
            {
                input.steerSensitivity = s.steerSensitivity;
                input.invertRiderWeight = s.invertRiderWeight;
            }
            var cam = RiderCamera.Current;
            if (cam != null && cam.Mode != s.cameraMode) cam.SetMode(s.cameraMode);
            var wheelie = GameServices.Get<WheelieSystem>();
            if (wheelie != null && wheelie.AssistEnabled != s.wheelieAssist) wheelie.SetAssist(s.wheelieAssist);
            RiderAssistApplier.ApplyNow();
            if (audioApplier == null) audioApplier = FindFirstObjectByType<AudioSettingsApplier>();
            if (audioApplier != null) audioApplier.Apply(s);
        }

        string FrameCapLabel(int cap) => cap <= 0 ? "Unlimited" : cap.ToString() + " fps";

        int NextFrameCap(int current)
        {
            if (frameCaps == null || frameCaps.Length == 0) return 60;
            int idx = Array.IndexOf(frameCaps, current);
            return frameCaps[(idx + 1 + frameCaps.Length) % frameCaps.Length];
        }
    }

    /// <summary>
    /// Applies the display part of <see cref="GameSettingsData"/> to Unity. <see cref="Apply"/> (the Settings
    /// screen, on every change): the quality level of the preset, vsync and frame cap, the same values the scene
    /// bootstraps apply at scene start. <see cref="ApplyPresetExtras"/>: the project ships three quality levels,
    /// so the Ultra preset is the top level with the LOD bias and (built-in pipeline) shadow distance scaled up;
    /// the unscaled values are put back before the level changes and when the application quits, so the scaling
    /// never accumulates (QualitySettings edits persist in the Editor). <see cref="ApplyResolution"/>: resolution
    /// and fullscreen, only when the player changes them (Unity itself restores the last screen mode at launch).
    /// </summary>
    public static class DisplaySettingsApplier
    {
        static bool ultraApplied, quitHooked;
        static float baseLodBias, baseShadowDistance;

        /// <summary>True while the Ultra scales are on top of the current quality level.</summary>
        public static bool UltraApplied => ultraApplied;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            ultraApplied = false; quitHooked = false;
        }

        /// <summary>Quality level (with the Ultra extras), vsync and frame cap.</summary>
        public static void Apply(GameSettingsData s)
        {
            if (s == null) return;
            int levels = QualitySettings.names != null ? QualitySettings.names.Length : 0;
            if (levels > 0)
            {
                int level = SettingsMath.QualityLevelFor(s.graphicsTier, levels);
                if (QualitySettings.GetQualityLevel() != level)
                {
                    RestoreUltra();                       // the scaled values belong to the level being left
                    QualitySettings.SetQualityLevel(level, true);
                }
            }
            ApplyPresetExtras(s);
            QualitySettings.vSyncCount = s.vsync ? 1 : 0;
            Application.targetFrameRate = s.vsync ? -1 : (s.targetFrameRate > 0 ? s.targetFrameRate : -1);
        }

        /// <summary>
        /// The Ultra preset's extras on top of the active quality level. Does nothing unless that level is the one
        /// the saved preset maps to (a scene whose bootstrap was told not to touch the display keeps its level and
        /// gets no extras), and never changes the level, vsync or frame cap itself.
        /// </summary>
        public static void ApplyPresetExtras(GameSettingsData s)
        {
            if (s == null) return;
            int levels = QualitySettings.names != null ? QualitySettings.names.Length : 0;
            bool wantUltra = s.graphicsTier == GraphicsTier.Ultra && levels > 0
                             && QualitySettings.GetQualityLevel() == SettingsMath.QualityLevelFor(GraphicsTier.Ultra, levels);
            if (!wantUltra) { RestoreUltra(); return; }
            if (ultraApplied) return;
            baseLodBias = QualitySettings.lodBias;
            baseShadowDistance = QualitySettings.shadowDistance;
            QualitySettings.lodBias = baseLodBias * SettingsMath.UltraLodBiasScale;
            QualitySettings.shadowDistance = baseShadowDistance * SettingsMath.UltraShadowDistanceScale;
            ultraApplied = true;
            if (!quitHooked) { quitHooked = true; Application.quitting += RestoreUltra; }
        }

        /// <summary>Switches to the saved resolution (0 × 0 = the display's native one) and fullscreen mode.</summary>
        public static void ApplyResolution(GameSettingsData s)
        {
            if (s == null) return;
            bool native = s.resolutionWidth <= 0 || s.resolutionHeight <= 0;
            int w = native ? Screen.currentResolution.width : s.resolutionWidth;
            int h = native ? Screen.currentResolution.height : s.resolutionHeight;
            if (w <= 0 || h <= 0) return;
            if (Screen.width == w && Screen.height == h && Screen.fullScreen == s.fullscreen) return;
            Screen.SetResolution(w, h, s.fullscreen);
        }

        static void RestoreUltra()
        {
            if (!ultraApplied) return;
            QualitySettings.lodBias = baseLodBias;
            QualitySettings.shadowDistance = baseShadowDistance;
            ultraApplied = false;
        }
    }
}
