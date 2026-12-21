using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Reads keyboard and gamepad through the legacy Input Manager and shapes it into a RiderInput.
    /// Keyboard axes are smoothed with separate rise/fall times so digital keys feel like analog
    /// controls; gamepad axes pass through a deadzone and a response curve.
    /// Update() samples buttons (so no presses are missed between physics steps); Read() is called
    /// from FixedUpdate by the motorcycle controller and consumes the one-shot buttons.
    /// </summary>
    [DefaultExecutionOrder(-300)]
    public sealed class LegacyInputSource : MonoBehaviour, IRiderInputSource
    {
        public InputBindings bindings;
        [Tooltip("Multiplier from settings.")] public float steerSensitivity = 1f;
        public bool invertRiderWeight = false;
        public bool inputEnabled = true;
        [Tooltip("Apply the rebinds stored in the save (GameSettingsData.bindings / gamepadBindings) on top of the bindings asset in Awake. The asset itself is never modified: this component works on a private copy.")] public bool applySavedBindings = true;

        RiderInput current;
        float steer, throttle, frontBrake, rearBrake, riderWeight;
        bool shiftUpLatch, shiftDownLatch, cameraLatch, assistLatch, pauseLatch, restartLatch, unitsLatch;
        // Previous pressed state of the gamepad axes that act as buttons (edge detection).
        bool axShiftUp, axShiftDown, axCamera, axAssist, axPause, axRestart, axUnits;
        bool axesPrimed;
        InputBindings sourceBindings, workingCopy;
        bool sourceResolved;

        public RiderInput Current => current;

        void Awake()
        {
            ReloadBindings(null);
            GameServices.Register<IRiderInputSource>(this);
        }

        /// <summary>
        /// Rebuilds the private working copy of the bindings from the assigned asset (or the code defaults) and
        /// applies the saved rebinds: <paramref name="settings"/> when given, else the registered save's. Called
        /// in Awake and by the Settings screen after "Reset defaults".
        /// </summary>
        public void ReloadBindings(GameSettingsData settings)
        {
            // Whatever was assigned from outside (bootstrap, Inspector, a test) is the source; this component's own
            // working copy never is, so "reset" really returns to the asset / code defaults.
            if (!sourceResolved || !ReferenceEquals(bindings, workingCopy)) { sourceBindings = bindings; sourceResolved = true; }
            if (workingCopy != null) Destroy(workingCopy);
            workingCopy = sourceBindings != null ? Instantiate(sourceBindings) : InputBindings.CreateDefault();
            workingCopy.name = "InputBindings (working copy)";
            bindings = workingCopy;
            axesPrimed = false;
            if (!applySavedBindings) return;
            if (settings == null)
            {
                var save = GameServices.Save;
                settings = save != null && save.Data != null ? save.Data.settings : null;
            }
            bindings.ApplyOverrides(settings);
        }

        void OnDestroy()
        {
            if (ReferenceEquals(GameServices.Get<IRiderInputSource>(), this)) GameServices.Unregister<IRiderInputSource>();
            if (workingCopy != null) Destroy(workingCopy);
        }

        void Update()
        {
            if (!inputEnabled) { current = RiderInput.None; return; }
            var b = bindings;
            float dt = Time.unscaledDeltaTime;

            // ---- Steering ----
            float keySteer = 0f;
            if (Input.GetKey(b.steerLeft) || Input.GetKey(b.steerLeftAlt)) keySteer -= 1f;
            if (Input.GetKey(b.steerRight) || Input.GetKey(b.steerRightAlt)) keySteer += 1f;
            float joySteer = Shape(SafeAxis(b.joySteerAxis), b.gamepadDeadzone, b.steerCurvePower);
            if (Mathf.Abs(joySteer) > 0.001f) steer = joySteer;
            else
            {
                float rate = Mathf.Abs(keySteer) > 0.5f ? 1f / Mathf.Max(0.01f, b.keyboardSteerRiseS) : 1f / Mathf.Max(0.01f, b.keyboardSteerFallS);
                steer = Mathf.MoveTowards(steer, keySteer, rate * dt);
            }

            // ---- Throttle / brakes ----
            float joyThrottle = Mathf.Clamp01(Deadzone(SafeAxis(b.joyThrottleAxis), b.gamepadDeadzone));
            float joyBrake = Mathf.Clamp01(Deadzone(SafeAxis(b.joyBrakeAxis), b.gamepadDeadzone));
            bool keyThrottle = Input.GetKey(b.throttle) || Input.GetKey(b.throttleAlt);
            bool keyFront = Input.GetKey(b.frontBrake) || Input.GetKey(b.frontBrakeAlt);
            float th = b.axisButtonThreshold;
            bool keyRear = Input.GetKey(b.rearBrake) || Input.GetKey(b.rearBrakeAlt) || Input.GetKey(b.joyRearBrake) || AxisHeld(b.joyRearBrakeAxis, th);
            throttle = joyThrottle > 0.001f ? joyThrottle : Mathf.MoveTowards(throttle, keyThrottle ? 1f : 0f, dt / Mathf.Max(0.01f, keyThrottle ? b.keyboardThrottleRiseS : b.keyboardThrottleRiseS * 0.5f));
            frontBrake = joyBrake > 0.001f ? joyBrake : Mathf.MoveTowards(frontBrake, keyFront ? 1f : 0f, dt / Mathf.Max(0.01f, b.keyboardBrakeRiseS));
            rearBrake = Mathf.MoveTowards(rearBrake, keyRear ? 1f : 0f, dt / Mathf.Max(0.01f, b.keyboardBrakeRiseS));

            // ---- Rider weight ----
            float keyWeight = 0f;
            if (Input.GetKey(b.riderForward)) keyWeight += 1f;
            if (Input.GetKey(b.riderBack)) keyWeight -= 1f;
            float joyWeight = Deadzone(SafeAxis(b.joyRiderWeightAxis), b.gamepadDeadzone);
            if (Mathf.Abs(joyWeight) > 0.001f) riderWeight = joyWeight;
            else riderWeight = Mathf.MoveTowards(riderWeight, keyWeight, dt / Mathf.Max(0.01f, b.keyboardWeightRiseS));

            // ---- Buttons (latched until Read) ----
            // Axis-as-button edges are evaluated every frame (never short-circuited) so their held state stays current.
            bool padShiftUp = AxisDown(b.joyShiftUpAxis, th, ref axShiftUp), padShiftDown = AxisDown(b.joyShiftDownAxis, th, ref axShiftDown);
            bool padCamera = AxisDown(b.joyCameraToggleAxis, th, ref axCamera), padAssist = AxisDown(b.joyWheelieAssistAxis, th, ref axAssist);
            bool padPause = AxisDown(b.joyPauseAxis, th, ref axPause), padRestart = AxisDown(b.joyRestartAxis, th, ref axRestart);
            bool padUnits = AxisDown(b.joyUnitsToggleAxis, th, ref axUnits);
            if (!axesPrimed)
            {
                // First frame with these bindings: an axis that already rests past the threshold (a trigger on some
                // pads) is its resting state, not a press.
                axesPrimed = true;
                padShiftUp = padShiftDown = padCamera = padAssist = padPause = padRestart = padUnits = false;
            }
            if (padShiftUp || Input.GetKeyDown(b.shiftUp) || Input.GetKeyDown(b.joyShiftUp)) shiftUpLatch = true;
            if (padShiftDown || Input.GetKeyDown(b.shiftDown) || Input.GetKeyDown(b.joyShiftDown)) shiftDownLatch = true;
            if (padCamera || Input.GetKeyDown(b.cameraToggle) || Input.GetKeyDown(b.joyCameraToggle)) cameraLatch = true;
            if (padAssist || Input.GetKeyDown(b.wheelieAssistToggle) || Input.GetKeyDown(b.joyWheelieAssistToggle)) assistLatch = true;
            if (padPause || Input.GetKeyDown(b.pause) || Input.GetKeyDown(b.joyPause)) pauseLatch = true;
            if (padRestart || Input.GetKeyDown(b.restart) || Input.GetKeyDown(b.joyRestart)) restartLatch = true;
            if (padUnits || Input.GetKeyDown(b.unitsToggle) || Input.GetKeyDown(b.joyUnitsToggle)) unitsLatch = true;

            current = new RiderInput
            {
                Steer = Mathf.Clamp(steer * steerSensitivity, -1f, 1f),
                Throttle = throttle,
                FrontBrake = frontBrake,
                RearBrake = rearBrake,
                RiderWeight = invertRiderWeight ? -riderWeight : riderWeight,
                Clutch = Input.GetKey(b.clutch) ? 1f : 0f,
                LookBack = Input.GetKey(b.lookBack) || Input.GetKey(b.joyLookBack) || AxisHeld(b.joyLookBackAxis, th),
                ShiftUp = shiftUpLatch, ShiftDown = shiftDownLatch, CameraToggle = cameraLatch,
                WheelieAssistToggle = assistLatch, Pause = pauseLatch, Restart = restartLatch, UnitsToggle = unitsLatch
            }.Clamped();
        }

        public RiderInput Read()
        {
            var r = current;
            r.ShiftUp = shiftUpLatch; r.ShiftDown = shiftDownLatch; r.CameraToggle = cameraLatch;
            r.WheelieAssistToggle = assistLatch; r.Pause = pauseLatch; r.Restart = restartLatch; r.UnitsToggle = unitsLatch;
            shiftUpLatch = shiftDownLatch = cameraLatch = assistLatch = pauseLatch = restartLatch = unitsLatch = false;
            current.ShiftUp = current.ShiftDown = current.CameraToggle = current.WheelieAssistToggle = current.Pause = current.Restart = current.UnitsToggle = false;
            return r;
        }

        // Signed name -> plain InputManager name, and names the Input Manager does not define (GetAxisRaw throws
        // for those): both cached so polling axes every frame neither allocates nor throws repeatedly.
        static readonly System.Collections.Generic.Dictionary<string, string> plainAxisNames = new System.Collections.Generic.Dictionary<string, string>(32);
        static readonly System.Collections.Generic.HashSet<string> missingAxes = new System.Collections.Generic.HashSet<string>();

        /// <summary>Raw value of an InputManager axis; a leading '-' on the name inverts it. Unknown axes read 0.</summary>
        public static float SafeAxis(string axis)
        {
            if (string.IsNullOrEmpty(axis)) return 0f;
            bool inverted = axis[0] == '-';
            string plain = axis;
            if (inverted || axis[0] == '+')
            {
                if (!plainAxisNames.TryGetValue(axis, out plain))
                {
                    plain = axis.Substring(1);
                    plainAxisNames[axis] = plain;
                }
                if (plain.Length == 0) return 0f;
            }
            if (missingAxes.Contains(plain)) return 0f;
            float v;
            try { v = Input.GetAxisRaw(plain); }
            catch (System.ArgumentException) { missingAxes.Add(plain); return 0f; }
            return inverted ? -v : v;
        }

        /// <summary>True while a signed axis is pushed past the threshold (axes bound as hold buttons).</summary>
        static bool AxisHeld(string axis, float threshold) => !string.IsNullOrEmpty(axis) && SafeAxis(axis) > threshold;

        /// <summary>True on the frame a signed axis crosses the threshold (axes bound as one-shot buttons).</summary>
        static bool AxisDown(string axis, float threshold, ref bool wasHeld)
        {
            bool held = AxisHeld(axis, threshold);
            bool down = held && !wasHeld;
            wasHeld = held;
            return down;
        }

        static float Deadzone(float v, float dz) => Mathf.Abs(v) < dz ? 0f : Mathf.Sign(v) * (Mathf.Abs(v) - dz) / (1f - dz);
        static float Shape(float v, float dz, float power) { v = Deadzone(v, dz); return Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), power); }
    }

    /// <summary>Scripted input for tests and demos: set Next and the controller reads it.</summary>
    public sealed class ScriptedInputSource : IRiderInputSource
    {
        public RiderInput Next;
        public RiderInput Current => Next;
        public RiderInput Read() { var r = Next; Next.ShiftUp = Next.ShiftDown = Next.CameraToggle = Next.WheelieAssistToggle = Next.Pause = Next.Restart = Next.UnitsToggle = false; return r; }
    }
}
