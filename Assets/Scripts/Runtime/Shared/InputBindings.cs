using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Configurable control bindings for the legacy Input Manager. Create via
    /// Assets > Create > No Hesi > Input Bindings, or use the defaults from InputBindings.CreateDefault().
    /// Axis names refer to ProjectSettings/InputManager.asset.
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
    }
}
