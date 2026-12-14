using System;
using System.Collections.Generic;
using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Core.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Settings screen (design §13.2): units, camera mode, graphics tier (applies QualitySettings), volumes,
    /// steer sensitivity, wheelie assist, inverted rider weight, motion blur, vsync, frame cap and minimap.
    /// Every change is written to <see cref="GameSettingsData"/>, saved, and pushed to the live systems
    /// (<see cref="LegacyInputSource"/>, <see cref="RiderCamera"/>, <see cref="WheelieSystem"/>,
    /// <see cref="AudioSettingsApplier"/>). The current key bindings table is read from the input source's
    /// <see cref="InputBindings"/> (display only). Usable standalone (main menu) and on top of the pause menu.
    /// </summary>
    [DefaultExecutionOrder(410)]
    public sealed class SettingsController : MonoBehaviour
    {
        [Header("Layout")]
        [Tooltip("Panel width (px at 1920×1080).")] public float panelWidth = 1000f;
        [Tooltip("Panel height (px); the content scrolls inside.")] public float panelHeight = 900f;
        [Tooltip("Row font size.")] public float rowFontSize = 24f;
        [Tooltip("Title font size.")] public float titleFontSize = 48f;

        [Header("Ranges")]
        [Tooltip("Lowest steer sensitivity on the slider.")] public float steerSensitivityMin = 0.5f;
        [Tooltip("Highest steer sensitivity on the slider.")] public float steerSensitivityMax = 2.0f;
        [Tooltip("Slider snapping step for volumes.")] public float volumeStep = 0.05f;
        [Tooltip("Frame-rate caps cycled by the frame cap button (0 = unlimited).")] public int[] frameCaps = { 60, 120, 144, 0 };

        [Header("Behaviour")]
        [Tooltip("Apply the saved graphics/vsync/frame cap to Unity when this component starts (the boot scene normally does this).")] public bool applySavedOnStart = false;
        [Tooltip("Write the save file after changes (off: only when the screen closes).")] public bool saveOnEveryChange = true;
        [Tooltip("Seconds of inactivity before a change is written (slider drags are coalesced into one write).")] public float saveDebounceS = 0.5f;
        [Tooltip("Show the key bindings table.")] public bool showBindings = true;

        VisualElement overlay;
        ScrollView content;
        Button valueUnits, valueCamera, valueGraphics, valueFrameCap;
        Label statusLabel;
        UiNavigation.FocusGroup group;
        Action onClose;
        bool visible;
        bool dirty;
        float dirtyTimer;
        AudioSettingsApplier audioApplier;

        public bool IsVisible => visible;

        void Start()
        {
            if (applySavedOnStart) ApplyToSystems(CurrentSettings());
        }

        void OnDisable() { if (visible) Hide(); FlushSave(); }

        void Update()
        {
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

            overlay = UiStyle.MakeOverlay(UiStyle.Overlay);
            var panel = UiStyle.MakePanel(28f, UiStyle.PanelBgSolid, 12f);
            panel.style.width = panelWidth; panel.style.height = panelHeight;
            panel.style.flexDirection = FlexDirection.Column;
            var title = UiStyle.MakeLabel("SETTINGS", titleFontSize, UiStyle.Cyan, FontStyle.Bold);
            panel.Add(title);
            statusLabel = UiStyle.MakeLabel("", rowFontSize * 0.8f, UiStyle.TextDim);
            panel.Add(statusLabel);
            content = new ScrollView(ScrollViewMode.Vertical);
            content.style.flexGrow = 1;
            content.style.marginTop = 8;
            panel.Add(content);

            group = ui.Navigation != null ? ui.Navigation.Push("settings", Close) : null;

            // ---- Gameplay ----
            Section("GAMEPLAY");
            valueUnits = CycleRow("Units", SettingsMath.UnitsLabel(s.speedUnit), () => { var d = CurrentSettings(); d.speedUnit = SettingsMath.NextUnit(d.speedUnit); valueUnits.text = SettingsMath.UnitsLabel(d.speedUnit); Commit(d); });
            valueCamera = CycleRow("Camera", SettingsMath.CameraModeLabel(s.cameraMode), () => { var d = CurrentSettings(); d.cameraMode = SettingsMath.NextCameraMode(d.cameraMode); valueCamera.text = SettingsMath.CameraModeLabel(d.cameraMode); Commit(d); });
            SliderRow("Steer sensitivity", steerSensitivityMin, steerSensitivityMax, s.steerSensitivity, v => { var d = CurrentSettings(); d.steerSensitivity = SettingsMath.Snap(v, steerSensitivityMin, steerSensitivityMax, 0.05f); Commit(d); });
            ToggleRow("Wheelie assist", s.wheelieAssist, v => { var d = CurrentSettings(); d.wheelieAssist = v; Commit(d); });
            ToggleRow("Invert rider weight", s.invertRiderWeight, v => { var d = CurrentSettings(); d.invertRiderWeight = v; Commit(d); });
            ToggleRow("Show minimap", s.showMinimap, v => { var d = CurrentSettings(); d.showMinimap = v; Commit(d); });

            // ---- Graphics ----
            Section("GRAPHICS");
            valueGraphics = CycleRow("Quality", SettingsMath.GraphicsTierLabel(s.graphicsTier), () => { var d = CurrentSettings(); d.graphicsTier = SettingsMath.NextGraphicsTier(d.graphicsTier); valueGraphics.text = SettingsMath.GraphicsTierLabel(d.graphicsTier); Commit(d); });
            ToggleRow("Motion blur", s.motionBlur, v => { var d = CurrentSettings(); d.motionBlur = v; Commit(d); });
            ToggleRow("VSync", s.vsync, v => { var d = CurrentSettings(); d.vsync = v; Commit(d); });
            valueFrameCap = CycleRow("Frame cap", FrameCapLabel(s.targetFrameRate), () => { var d = CurrentSettings(); d.targetFrameRate = NextFrameCap(d.targetFrameRate); valueFrameCap.text = FrameCapLabel(d.targetFrameRate); Commit(d); });

            // ---- Audio ----
            Section("AUDIO");
            SliderRow("Master volume", 0f, 1f, s.masterVolume, v => { var d = CurrentSettings(); d.masterVolume = SettingsMath.Snap(v, 0f, 1f, volumeStep); Commit(d); });
            SliderRow("Engine volume", 0f, 1f, s.engineVolume, v => { var d = CurrentSettings(); d.engineVolume = SettingsMath.Snap(v, 0f, 1f, volumeStep); Commit(d); });
            SliderRow("Music / ambience volume", 0f, 1f, s.musicVolume, v => { var d = CurrentSettings(); d.musicVolume = SettingsMath.Snap(v, 0f, 1f, volumeStep); Commit(d); });

            // ---- Bindings ----
            if (showBindings) BuildBindings();

            var buttons = UiStyle.Row();
            buttons.style.justifyContent = Justify.FlexEnd;
            buttons.style.marginTop = 12;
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
            var ui = UiRoot.Current;
            if (ui != null && ui.Navigation != null && group != null) ui.Navigation.Pop(group);
            group = null;
            if (overlay != null) overlay.RemoveFromHierarchy();
            overlay = null;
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

        void BuildBindings()
        {
            Section("CONTROLS");
            var src = GameServices.Input as LegacyInputSource;
            var b = src != null ? src.bindings : null;
            if (b == null) b = InputBindings.CreateDefault();
            BindingRow("Throttle", b.throttle, b.throttleAlt, "Right trigger");
            BindingRow("Front brake", b.frontBrake, b.frontBrakeAlt, "Left trigger");
            BindingRow("Rear brake", b.rearBrake, b.rearBrakeAlt, KeyName(b.joyRearBrake));
            BindingRow("Steer", b.steerLeft, b.steerRight, "Left stick");
            BindingRow("Rider weight", b.riderForward, b.riderBack, "Left stick Y");
            BindingRow("Shift up / down", b.shiftUp, b.shiftDown, KeyName(b.joyShiftUp) + " / " + KeyName(b.joyShiftDown));
            BindingRow("Clutch", b.clutch, KeyCode.None, "");
            BindingRow("Camera", b.cameraToggle, KeyCode.None, KeyName(b.joyCameraToggle));
            BindingRow("Wheelie assist", b.wheelieAssistToggle, KeyCode.None, "");
            BindingRow("Look back", b.lookBack, KeyCode.None, "");
            BindingRow("Pause", b.pause, KeyCode.None, KeyName(b.joyPause));
            BindingRow("Restart", b.restart, KeyCode.None, KeyName(b.joyRestart));
            var note = UiStyle.MakeLabel("Bindings are edited in the InputBindings asset (Assets > Create > No Hesi > Input Bindings).", rowFontSize * 0.7f, UiStyle.TextDim);
            note.style.whiteSpace = WhiteSpace.Normal;
            content.Add(note);
        }

        void BindingRow(string action, KeyCode key, KeyCode alt, string pad)
        {
            var row = RowBase(action);
            string keys = KeyName(key) + (alt != KeyCode.None ? " / " + KeyName(alt) : "");
            var right = UiStyle.Row();
            var k = UiStyle.MakeLabel(keys, rowFontSize * 0.9f, UiStyle.Cyan, FontStyle.Bold, TextAnchor.MiddleRight);
            k.style.minWidth = 260;
            var p = UiStyle.MakeLabel(pad, rowFontSize * 0.9f, UiStyle.TextDim, FontStyle.Normal, TextAnchor.MiddleRight);
            p.style.minWidth = 220;
            right.Add(k); right.Add(p);
            row.Add(right);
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
                case KeyCode.UpArrow: return "Up";
                case KeyCode.DownArrow: return "Down";
                case KeyCode.LeftArrow: return "Left";
                case KeyCode.RightArrow: return "Right";
                case KeyCode.LeftShift: return "L Shift";
                case KeyCode.LeftControl: return "L Ctrl";
                default: return k.ToString();
            }
        }

        void Nav(VisualElement e) { if (group != null && UiRoot.Current != null && UiRoot.Current.Navigation != null) UiRoot.Current.Navigation.Add(group, e); }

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
            var save = GameServices.Save;
            var fresh = new GameSettingsData();
            if (save != null && save.Data != null) save.Data.settings = fresh;
            Commit(fresh);
            var cb = onClose;
            Hide();
            Show(cb);
            if (statusLabel != null) statusLabel.text = "Defaults restored";
        }

        /// <summary>Pushes the settings into the live systems that read them (safe with any of them missing).</summary>
        public void ApplyToSystems(GameSettingsData s)
        {
            if (s == null) return;
            int levels = QualitySettings.names != null ? QualitySettings.names.Length : 0;
            if (levels > 0)
            {
                int level = SettingsMath.QualityLevelFor(s.graphicsTier, levels);
                if (QualitySettings.GetQualityLevel() != level) QualitySettings.SetQualityLevel(level, true);
            }
            QualitySettings.vSyncCount = s.vsync ? 1 : 0;
            Application.targetFrameRate = s.vsync ? -1 : (s.targetFrameRate > 0 ? s.targetFrameRate : -1);

            if (GameServices.Input is LegacyInputSource input)
            {
                input.steerSensitivity = s.steerSensitivity;
                input.invertRiderWeight = s.invertRiderWeight;
            }
            var cam = RiderCamera.Current;
            if (cam != null && cam.Mode != s.cameraMode) cam.SetMode(s.cameraMode);
            var wheelie = GameServices.Get<WheelieSystem>();
            if (wheelie != null && wheelie.AssistEnabled != s.wheelieAssist) wheelie.SetAssist(s.wheelieAssist);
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
}
