using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Configurable control bindings for the legacy Input Manager. Create via
    /// Assets > Create > No Hesi > Input Bindings, or use the defaults from InputBindings.CreateDefault().
    /// Axis names refer to ProjectSettings/InputManager.asset; a leading '-' inverts an axis. The Settings
    /// screen rebinds through the action table (<see cref="KeyActions"/>, <see cref="PadAxisActions"/>,
    /// <see cref="PadButtonActions"/>) and stores the result in the save (<see cref="WriteOverrides"/> /
    /// <see cref="ApplyOverrides"/>, design §3 and §12.6).
    /// </summary>
    [CreateAssetMenu(menuName = "No Hesi/Input Bindings", fileName = "InputBindings")]
    public sealed class InputBindings : ScriptableObject
    {
        [Header("Keyboard")]
        public KeyCode steerLeft = KeyCode.A;
        public KeyCode steerRight = KeyCode.D;
        public KeyCode steerLeftAlt = KeyCode.LeftArrow;
        public KeyCode steerRightAlt = KeyCode.RightArrow;
        public KeyCode throttle = KeyCode.W;
        public KeyCode throttleAlt = KeyCode.UpArrow;
        public KeyCode frontBrake = KeyCode.S;
        public KeyCode frontBrakeAlt = KeyCode.DownArrow;
        public KeyCode rearBrake = KeyCode.Space;
        public KeyCode rearBrakeAlt = KeyCode.LeftShift;
        public KeyCode riderForward = KeyCode.I;
        public KeyCode riderBack = KeyCode.K;
        public KeyCode shiftUp = KeyCode.E;
        public KeyCode shiftDown = KeyCode.Q;
        public KeyCode clutch = KeyCode.LeftControl;
        public KeyCode cameraToggle = KeyCode.C;
        public KeyCode wheelieAssistToggle = KeyCode.T;
        public KeyCode lookBack = KeyCode.X;
        public KeyCode pause = KeyCode.Escape;
        public KeyCode restart = KeyCode.R;
        [Tooltip("Units toggle (MPH / KM/H) during a run (design §3.1).")] public KeyCode unitsToggle = KeyCode.U;

        [Header("Gamepad axes (InputManager names)")]
        public string joySteerAxis = "Horizontal";
        public string joyThrottleAxis = "JoyThrottle";
        public string joyBrakeAxis = "JoyBrake";
        public string joyRiderWeightAxis = "RiderWeight";
        public KeyCode joyRearBrake = KeyCode.JoystickButton4;   // LB
        public KeyCode joyShiftUp = KeyCode.JoystickButton5;     // RB
        public KeyCode joyShiftDown = KeyCode.JoystickButton2;   // X
        public KeyCode joyCameraToggle = KeyCode.JoystickButton3; // Y
        public KeyCode joyPause = KeyCode.JoystickButton7;       // Start
        public KeyCode joyRestart = KeyCode.JoystickButton6;     // Back
        [Tooltip("Gamepad button for the wheelie assist toggle (None: the d-pad axis below is used).")] public KeyCode joyWheelieAssistToggle = KeyCode.None;
        [Tooltip("Gamepad button for look back (right stick click on Xbox pads).")] public KeyCode joyLookBack = KeyCode.JoystickButton9;
        [Tooltip("Gamepad button for the units toggle (None: the d-pad axis below is used).")] public KeyCode joyUnitsToggle = KeyCode.None;

        [Header("Gamepad axes used as buttons (signed InputManager names; '-' = the negative direction; empty = none)")]
        [Tooltip("Axis that acts as the rear brake when pushed past the threshold.")] public string joyRearBrakeAxis = "";
        [Tooltip("Axis that acts as shift up.")] public string joyShiftUpAxis = "";
        [Tooltip("Axis that acts as shift down.")] public string joyShiftDownAxis = "";
        [Tooltip("Axis that acts as the camera toggle.")] public string joyCameraToggleAxis = "";
        [Tooltip("Axis that acts as the wheelie assist toggle (design: d-pad up; the d-pad is axis 7 on most pads).")] public string joyWheelieAssistAxis = "JoyAxis7";
        [Tooltip("Axis that acts as look back.")] public string joyLookBackAxis = "";
        [Tooltip("Axis that acts as pause.")] public string joyPauseAxis = "";
        [Tooltip("Axis that acts as restart.")] public string joyRestartAxis = "";
        [Tooltip("Axis that acts as the units toggle (design: d-pad down).")] public string joyUnitsToggleAxis = "-JoyAxis7";
        [Tooltip("Axis deflection that counts as a press for the axes above.")] [Range(0.2f, 0.95f)] public float axisButtonThreshold = 0.5f;

        [Header("Feel")]
        [Tooltip("Seconds for keyboard steer to reach full deflection.")] public float keyboardSteerRiseS = 0.18f;
        [Tooltip("Seconds for keyboard steer to return to centre.")] public float keyboardSteerFallS = 0.10f;
        [Tooltip("Seconds for keyboard throttle to reach full.")] public float keyboardThrottleRiseS = 0.25f;
        [Tooltip("Seconds for keyboard brake to reach full.")] public float keyboardBrakeRiseS = 0.15f;
        [Tooltip("Seconds for rider weight key to reach full shift.")] public float keyboardWeightRiseS = 0.30f;
        public float gamepadDeadzone = 0.12f;
        [Range(0.5f, 3f)] public float steerCurvePower = 1.6f;

        public static InputBindings CreateDefault()
        {
            var b = CreateInstance<InputBindings>();
            b.name = "InputBindings (default)";
            return b;
        }

        // ------------------------------------------------------------------ action table (rebinding)

        /// <summary>Keyboard actions in display order; the names are the keys of the save's "bindings" object.</summary>
        public static readonly string[] KeyActions =
        {
            "Throttle", "FrontBrake", "RearBrake", "SteerLeft", "SteerRight", "WeightForward", "WeightBack",
            "ShiftUp", "ShiftDown", "Clutch", "CameraToggle", "WheelieAssist", "LookBack", "UnitsToggle", "Pause", "Restart",
        };

        /// <summary>Analogue gamepad actions (axis only); keys of the save's "gamepadBindings" object.</summary>
        public static readonly string[] PadAxisActions = { "Steer", "Throttle", "FrontBrake", "Weight" };

        /// <summary>Gamepad actions that take a button or an axis direction; keys of the save's "gamepadBindings" object.</summary>
        public static readonly string[] PadButtonActions =
        {
            "RearBrake", "ShiftUp", "ShiftDown", "CameraToggle", "WheelieAssist", "LookBack", "UnitsToggle", "Pause", "Restart",
        };

        /// <summary>True when the action is one of <see cref="PadAxisActions"/>.</summary>
        public static bool IsPadAxisAction(string action) => Array.IndexOf(PadAxisActions, action) >= 0;

        /// <summary>Human-readable action name for the Settings rows.</summary>
        public static string ActionLabel(string action)
        {
            switch (action)
            {
                case "FrontBrake": return "Front brake";
                case "RearBrake": return "Rear brake";
                case "SteerLeft": return "Steer left";
                case "SteerRight": return "Steer right";
                case "WeightForward": return "Weight forward";
                case "WeightBack": return "Weight back";
                case "Weight": return "Rider weight";
                case "ShiftUp": return "Shift up";
                case "ShiftDown": return "Shift down";
                case "CameraToggle": return "Camera";
                case "WheelieAssist": return "Wheelie assist";
                case "LookBack": return "Look back";
                case "UnitsToggle": return "Units (MPH / KM/H)";
                default: return action ?? "";
            }
        }

        public KeyCode GetKey(string action)
        {
            switch (action)
            {
                case "Throttle": return throttle;
                case "FrontBrake": return frontBrake;
                case "RearBrake": return rearBrake;
                case "SteerLeft": return steerLeft;
                case "SteerRight": return steerRight;
                case "WeightForward": return riderForward;
                case "WeightBack": return riderBack;
                case "ShiftUp": return shiftUp;
                case "ShiftDown": return shiftDown;
                case "Clutch": return clutch;
                case "CameraToggle": return cameraToggle;
                case "WheelieAssist": return wheelieAssistToggle;
                case "LookBack": return lookBack;
                case "UnitsToggle": return unitsToggle;
                case "Pause": return pause;
                case "Restart": return restart;
                default: return KeyCode.None;
            }
        }

        /// <summary>
        /// Binds an action's key. The fixed alternate keys (arrows, left shift) give way: an alternate that uses the
        /// same key is cleared, so a key the player binds never drives a second action through an alternate.
        /// </summary>
        public bool SetKey(string action, KeyCode key)
        {
            if (!SetPrimaryKey(action, key)) return false;
            if (key != KeyCode.None)
            {
                if (steerLeftAlt == key) steerLeftAlt = KeyCode.None;
                if (steerRightAlt == key) steerRightAlt = KeyCode.None;
                if (throttleAlt == key) throttleAlt = KeyCode.None;
                if (frontBrakeAlt == key) frontBrakeAlt = KeyCode.None;
                if (rearBrakeAlt == key) rearBrakeAlt = KeyCode.None;
            }
            return true;
        }

        bool SetPrimaryKey(string action, KeyCode key)
        {
            switch (action)
            {
                case "Throttle": throttle = key; return true;
                case "FrontBrake": frontBrake = key; return true;
                case "RearBrake": rearBrake = key; return true;
                case "SteerLeft": steerLeft = key; return true;
                case "SteerRight": steerRight = key; return true;
                case "WeightForward": riderForward = key; return true;
                case "WeightBack": riderBack = key; return true;
                case "ShiftUp": shiftUp = key; return true;
                case "ShiftDown": shiftDown = key; return true;
                case "Clutch": clutch = key; return true;
                case "CameraToggle": cameraToggle = key; return true;
                case "WheelieAssist": wheelieAssistToggle = key; return true;
                case "LookBack": lookBack = key; return true;
                case "UnitsToggle": unitsToggle = key; return true;
                case "Pause": pause = key; return true;
                case "Restart": restart = key; return true;
                default: return false;
            }
        }

        /// <summary>Gamepad button of a button action (KeyCode.None when it is bound to an axis or unbound).</summary>
        public KeyCode GetPadButton(string action)
        {
            switch (action)
            {
                case "RearBrake": return joyRearBrake;
                case "ShiftUp": return joyShiftUp;
                case "ShiftDown": return joyShiftDown;
                case "CameraToggle": return joyCameraToggle;
                case "WheelieAssist": return joyWheelieAssistToggle;
                case "LookBack": return joyLookBack;
                case "UnitsToggle": return joyUnitsToggle;
                case "Pause": return joyPause;
                case "Restart": return joyRestart;
                default: return KeyCode.None;
            }
        }

        /// <summary>Signed axis name of a gamepad action ("" when a button action is bound to a button).</summary>
        public string GetPadAxis(string action)
        {
            switch (action)
            {
                case "Steer": return joySteerAxis;
                case "Throttle": return joyThrottleAxis;
                case "FrontBrake": return joyBrakeAxis;
                case "Weight": return joyRiderWeightAxis;
                case "RearBrake": return joyRearBrakeAxis;
                case "ShiftUp": return joyShiftUpAxis;
                case "ShiftDown": return joyShiftDownAxis;
                case "CameraToggle": return joyCameraToggleAxis;
                case "WheelieAssist": return joyWheelieAssistAxis;
                case "LookBack": return joyLookBackAxis;
                case "UnitsToggle": return joyUnitsToggleAxis;
                case "Pause": return joyPauseAxis;
                case "Restart": return joyRestartAxis;
                default: return "";
            }
        }

        /// <summary>Binds a gamepad button action to a button (and clears its axis). False for analogue actions.</summary>
        public bool SetPadButton(string action, KeyCode button)
        {
            switch (action)
            {
                case "RearBrake": joyRearBrake = button; joyRearBrakeAxis = ""; return true;
                case "ShiftUp": joyShiftUp = button; joyShiftUpAxis = ""; return true;
                case "ShiftDown": joyShiftDown = button; joyShiftDownAxis = ""; return true;
                case "CameraToggle": joyCameraToggle = button; joyCameraToggleAxis = ""; return true;
                case "WheelieAssist": joyWheelieAssistToggle = button; joyWheelieAssistAxis = ""; return true;
                case "LookBack": joyLookBack = button; joyLookBackAxis = ""; return true;
                case "UnitsToggle": joyUnitsToggle = button; joyUnitsToggleAxis = ""; return true;
                case "Pause": joyPause = button; joyPauseAxis = ""; return true;
                case "Restart": joyRestart = button; joyRestartAxis = ""; return true;
                default: return false;
            }
        }

        /// <summary>Binds a gamepad action to a signed axis (a button action's button is cleared).</summary>
        public bool SetPadAxis(string action, string signedAxis)
        {
            signedAxis = signedAxis ?? "";
            switch (action)
            {
                case "Steer": joySteerAxis = signedAxis; return true;
                case "Throttle": joyThrottleAxis = signedAxis; return true;
                case "FrontBrake": joyBrakeAxis = signedAxis; return true;
                case "Weight": joyRiderWeightAxis = signedAxis; return true;
                case "RearBrake": joyRearBrakeAxis = signedAxis; joyRearBrake = KeyCode.None; return true;
                case "ShiftUp": joyShiftUpAxis = signedAxis; joyShiftUp = KeyCode.None; return true;
                case "ShiftDown": joyShiftDownAxis = signedAxis; joyShiftDown = KeyCode.None; return true;
                case "CameraToggle": joyCameraToggleAxis = signedAxis; joyCameraToggle = KeyCode.None; return true;
                case "WheelieAssist": joyWheelieAssistAxis = signedAxis; joyWheelieAssistToggle = KeyCode.None; return true;
                case "LookBack": joyLookBackAxis = signedAxis; joyLookBack = KeyCode.None; return true;
                case "UnitsToggle": joyUnitsToggleAxis = signedAxis; joyUnitsToggle = KeyCode.None; return true;
                case "Pause": joyPauseAxis = signedAxis; joyPause = KeyCode.None; return true;
                case "Restart": joyRestartAxis = signedAxis; joyRestart = KeyCode.None; return true;
                default: return false;
            }
        }

        // ------------------------------------------------------------------ save text

        /// <summary>Save text of a key ("W", "Space", "UpArrow").</summary>
        public static string KeyToText(KeyCode key) => key == KeyCode.None ? "" : key.ToString();

        /// <summary>Parses a stored key name (case-insensitive, design-document short names accepted). Joystick and mouse codes are rejected.</summary>
        public static bool TryParseKey(string text, out KeyCode key)
        {
            key = KeyCode.None;
            string name = BindingText.NormalizeKeyName(text);
            if (name.Length == 0) return false;
            if (!Enum.TryParse(name, true, out KeyCode parsed) || !Enum.IsDefined(typeof(KeyCode), parsed)) return false;
            if (parsed == KeyCode.None || parsed >= KeyCode.Mouse0) return false;
            key = parsed;
            return true;
        }

        /// <summary>Gamepad button index of a JoystickButtonN code, or -1.</summary>
        public static int PadButtonIndex(KeyCode button)
        {
            int i = (int)button - (int)KeyCode.JoystickButton0;
            return i >= 0 && i < 20 ? i : -1;
        }

        /// <summary>Save text of a gamepad action's current binding: "button:N", "axis:[-]Name" or "".</summary>
        public string PadToText(string action)
        {
            int idx = PadButtonIndex(GetPadButton(action));
            if (idx >= 0) return BindingText.FormatButton(idx);
            string axis = GetPadAxis(action);
            return string.IsNullOrEmpty(axis) ? "" : BindingText.FormatAxis(axis, BindingText.IsInverted(axis));
        }

        /// <summary>Applies one stored gamepad binding. False (binding unchanged) when the text does not fit the action.</summary>
        public bool ApplyPadText(string action, string text)
        {
            if (BindingText.TryParseButton(text, out int button))
            {
                if (button > 19) return false;
                return SetPadButton(action, KeyCode.JoystickButton0 + button);
            }
            if (BindingText.TryParseAxis(text, out string signedAxis)) return SetPadAxis(action, signedAxis);
            return false;
        }

        /// <summary>Applies the saved rebinds on top of this object's values; unknown actions and unreadable values are skipped.</summary>
        public void ApplyOverrides(GameSettingsData settings)
        {
            if (settings == null) return;
            var keys = settings.bindings;
            if (keys != null)
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    var o = keys[i];
                    if (o == null) continue;
                    if (TryParseKey(o.value, out var key)) SetKey(o.action, key);
                }
            }
            var pad = settings.gamepadBindings;
            if (pad != null)
            {
                for (int i = 0; i < pad.Count; i++)
                {
                    var o = pad[i];
                    if (o != null) ApplyPadText(o.action, o.value);
                }
            }
        }

        /// <summary>Stores one keyboard rebind in the settings (and on this object).</summary>
        public void RebindKey(GameSettingsData settings, string action, KeyCode key)
        {
            if (!SetKey(action, key) || settings == null) return;
            if (settings.bindings == null) settings.bindings = new System.Collections.Generic.List<BindingOverride>();
            GameSettingsData.SetBinding(settings.bindings, action, KeyToText(key));
        }

        /// <summary>Stores one gamepad rebind (button or signed axis) in the settings (and on this object).</summary>
        public void RebindPad(GameSettingsData settings, string action, KeyCode button, string signedAxis)
        {
            bool ok = button != KeyCode.None ? SetPadButton(action, button) : SetPadAxis(action, signedAxis);
            if (!ok || settings == null) return;
            if (settings.gamepadBindings == null) settings.gamepadBindings = new System.Collections.Generic.List<BindingOverride>();
            GameSettingsData.SetBinding(settings.gamepadBindings, action, PadToText(action));
        }
    }
}
