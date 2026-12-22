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
        [Header("Keyboard (design §3.1)")]
        [Tooltip("Steer left key.")] public KeyCode steerLeft = KeyCode.A;
        [Tooltip("Steer right key.")] public KeyCode steerRight = KeyCode.D;
        [Tooltip("Second steer-left key (not rebindable in Settings; cleared when the player binds this key to an action).")] public KeyCode steerLeftAlt = KeyCode.LeftArrow;
        [Tooltip("Second steer-right key (same rules as the left one).")] public KeyCode steerRightAlt = KeyCode.RightArrow;
        [Tooltip("Throttle key.")] public KeyCode throttle = KeyCode.W;
        [Tooltip("Second throttle key. None by default: the Up arrow is the rider-weight key.")] public KeyCode throttleAlt = KeyCode.None;
        [Tooltip("Front brake key (design: Space).")] public KeyCode frontBrake = KeyCode.Space;
        [Tooltip("Second front brake key. None by default: the Down arrow is the rider-weight key.")] public KeyCode frontBrakeAlt = KeyCode.None;
        [Tooltip("Rear brake key (design: S). The wheelie-control brake.")] public KeyCode rearBrake = KeyCode.S;
        [Tooltip("Second rear brake key: Left Shift sits under the little finger, so the rear brake can be feathered while W holds the throttle.")] public KeyCode rearBrakeAlt = KeyCode.LeftShift;
        [Tooltip("Rider weight forward key (design: Up arrow).")] public KeyCode riderForward = KeyCode.UpArrow;
        [Tooltip("Rider weight back key (design: Down arrow).")] public KeyCode riderBack = KeyCode.DownArrow;
        [Tooltip("Shift up key (manual gearbox).")] public KeyCode shiftUp = KeyCode.E;
        [Tooltip("Shift down key (manual gearbox).")] public KeyCode shiftDown = KeyCode.Q;
        [Tooltip("Clutch key (held = disengaged).")] public KeyCode clutch = KeyCode.LeftControl;
        [Tooltip("Camera toggle key (first / third person).")] public KeyCode cameraToggle = KeyCode.C;
        [Tooltip("Wheelie assist toggle key (design: V).")] public KeyCode wheelieAssistToggle = KeyCode.V;
        [Tooltip("Look back key, held (design: Tab).")] public KeyCode lookBack = KeyCode.Tab;
        [Tooltip("Pause key.")] public KeyCode pause = KeyCode.Escape;
        [Tooltip("Restart key.")] public KeyCode restart = KeyCode.R;
        [Tooltip("Units toggle (MPH / KM/H) during a run (design §3.1).")] public KeyCode unitsToggle = KeyCode.U;

        [Header("Gamepad axes (InputManager names; joystick-only axes, never one the Input Manager also maps to keys)")]
        [Tooltip("Steer axis (left stick X). Must not be \"Horizontal\": that name is also the Input Manager's A/D and arrow-key axis, which would bypass the key bindings and the keyboard ramp.")] public string joySteerAxis = InputAxes.Steer;
        [Tooltip("Throttle axis (right trigger).")] public string joyThrottleAxis = InputAxes.Throttle;
        [Tooltip("Front brake axis (left trigger).")] public string joyBrakeAxis = InputAxes.FrontBrake;
        [Tooltip("Rider weight axis (left stick Y; + = forward).")] public string joyRiderWeightAxis = InputAxes.RiderWeight;
        [Tooltip("Rear brake button (LB).")] public KeyCode joyRearBrake = KeyCode.JoystickButton4;
        [Tooltip("Shift up button (RB).")] public KeyCode joyShiftUp = KeyCode.JoystickButton5;
        [Tooltip("Shift down button (X).")] public KeyCode joyShiftDown = KeyCode.JoystickButton2;
        [Tooltip("Camera toggle button (Y).")] public KeyCode joyCameraToggle = KeyCode.JoystickButton3;
        [Tooltip("Pause button (Start).")] public KeyCode joyPause = KeyCode.JoystickButton7;
        [Tooltip("Restart button (Back).")] public KeyCode joyRestart = KeyCode.JoystickButton6;
        [Tooltip("Gamepad button for the wheelie assist toggle (None: the d-pad axis below is used).")] public KeyCode joyWheelieAssistToggle = KeyCode.None;
        [Tooltip("Gamepad button for look back (right stick click on Xbox pads).")] public KeyCode joyLookBack = KeyCode.JoystickButton9;
        [Tooltip("Gamepad button for the units toggle (None: the d-pad axis below is used).")] public KeyCode joyUnitsToggle = KeyCode.None;

        [Header("Gamepad axes used as buttons (signed InputManager names; '-' = the negative direction; empty = none)")]
        [Tooltip("Axis bound to the rear brake. It is read as an analogue brake (trigger dead zone), so a trigger gives a proportional rear brake.")] public string joyRearBrakeAxis = "";
        [Tooltip("Axis that acts as shift up.")] public string joyShiftUpAxis = "";
        [Tooltip("Axis that acts as shift down.")] public string joyShiftDownAxis = "";
        [Tooltip("Axis that acts as the camera toggle.")] public string joyCameraToggleAxis = "";
        [Tooltip("Axis that acts as the wheelie assist toggle (design: d-pad up; the d-pad is axis 7 on most pads).")] public string joyWheelieAssistAxis = InputAxes.WheelieAssist;
        [Tooltip("Axis that acts as look back.")] public string joyLookBackAxis = "";
        [Tooltip("Axis that acts as pause.")] public string joyPauseAxis = "";
        [Tooltip("Axis that acts as restart.")] public string joyRestartAxis = "";
        [Tooltip("Axis that acts as the units toggle (design: d-pad down).")] public string joyUnitsToggleAxis = InputAxes.UnitsToggle;
        [Tooltip("Axis deflection that counts as a press for the one-shot and hold axes above.")] [Range(0.2f, 0.95f)] public float axisButtonThreshold = 0.5f;
        [Tooltip("How far below the press threshold such an axis must come back before it counts as released, so a trigger hovering at the threshold is one press.")] [Range(0f, 0.5f)] public float axisButtonHysteresis = 0.15f;

        [Header("Feel (design §3.2)")]
        [Tooltip("Seconds for keyboard steer to reach full deflection (design: 3.0 units/s, so a tap is a small countersteer impulse, not full lock).")] [Min(0.01f)] public float keyboardSteerRiseS = 1f / 3f;
        [Tooltip("Seconds for keyboard steer to return to centre (design: 6.0 units/s).")] [Min(0.01f)] public float keyboardSteerFallS = 1f / 6f;
        [Tooltip("Seconds for keyboard throttle to reach full (design: 0.25).")] [Min(0.01f)] public float keyboardThrottleRiseS = 0.25f;
        [Tooltip("Seconds for keyboard throttle to close from full (design: 0.1, so a short tap is a measured blip).")] [Min(0.01f)] public float keyboardThrottleFallS = 0.1f;
        [Tooltip("Seconds for a brake key or button to reach full pressure.")] [Min(0.01f)] public float keyboardBrakeRiseS = 0.15f;
        [Tooltip("Seconds for a brake key or button to release from full pressure.")] [Min(0.01f)] public float keyboardBrakeFallS = 0.1f;
        [Tooltip("Seconds for a rider-weight key to reach the full shift request (and to return). Kept short: how fast the rider's body really moves is the wheelie system's rider shift time, and a slow ramp here would add to it.")] [Min(0.01f)] public float keyboardWeightRiseS = 0.08f;
        [Tooltip("Stick dead zone, applied per axis so steering does not leak into rider weight on the same stick (design: 0.12).")] [Range(0f, 0.9f)] public float gamepadDeadzone = 0.12f;
        [Tooltip("Trigger dead zone (design: 0.05).")] [Range(0f, 0.9f)] public float triggerDeadzone = 0.05f;
        [Tooltip("Stick steer response exponent: sign(s) * |s|^power (design: 1.6). 1 = linear.")] [Range(0.5f, 3f)] public float steerCurvePower = 1.6f;

        /// <summary>The feel values as the Core input shaper takes them.</summary>
        public InputFeel Feel => new InputFeel
        {
            SteerRiseS = keyboardSteerRiseS, SteerFallS = keyboardSteerFallS,
            ThrottleRiseS = keyboardThrottleRiseS, ThrottleFallS = keyboardThrottleFallS,
            BrakeRiseS = keyboardBrakeRiseS, BrakeFallS = keyboardBrakeFallS,
            WeightRiseS = keyboardWeightRiseS,
            StickDeadzone = gamepadDeadzone, TriggerDeadzone = triggerDeadzone, SteerCurvePower = steerCurvePower,
        };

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

        /// <summary>
        /// Applies the saved rebinds on top of this object's values; unknown actions and unreadable values are skipped.
        /// A save only lists the actions the player changed, so a saved key can collide with the default of an action
        /// that is not listed (a hand-edited file, or a save written against older defaults). Such an action moves to
        /// the saved action's own default key when that is free (the swap the capture screen would have made) and is
        /// left unbound otherwise: one key never drives two actions unless the save says so explicitly.
        /// </summary>
        public void ApplyOverrides(GameSettingsData settings)
        {
            if (settings == null) return;
            var keys = settings.bindings;
            if (keys != null && keys.Count > 0)
            {
                int n = KeyActions.Length;
                var bound = new int[n];
                var defaults = new int[n];
                var overridden = new bool[n];
                for (int a = 0; a < n; a++) defaults[a] = (int)GetKey(KeyActions[a]);
                for (int i = 0; i < keys.Count; i++)
                {
                    var o = keys[i];
                    if (o == null || !TryParseKey(o.value, out var key)) continue;
                    int a = Array.IndexOf(KeyActions, o.action);
                    if (a < 0) continue;
                    SetKey(o.action, key);
                    overridden[a] = true;
                }
                for (int a = 0; a < n; a++) bound[a] = (int)GetKey(KeyActions[a]);
                if (BindingText.ResolveKeyConflicts(bound, defaults, overridden, (int)KeyCode.None))
                {
                    for (int a = 0; a < n; a++)
                        if (!overridden[a] && bound[a] != (int)GetKey(KeyActions[a])) SetKey(KeyActions[a], (KeyCode)bound[a]);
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
