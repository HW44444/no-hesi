using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Reads keyboard and gamepad through the legacy Input Manager and shapes it into a RiderInput (design §3.2).
    /// The shaping itself is Core's <see cref="InputShaper"/>: keys ramp with separate rise and fall times so a
    /// digital key behaves like an analogue control, gamepad axes pass through a dead zone and a response curve
    /// with no smoothing, and neither source inherits the other's state.
    /// <para>
    /// Update() samples the devices every rendered frame, on unscaled time, so the ramps and the buttons keep
    /// working while the game is paused. One-shot buttons are latched there: a press is never lost between
    /// physics steps and never delivered twice. <see cref="Read"/> returns the latched buttons and clears them;
    /// <see cref="Current"/> only looks (see <see cref="IRiderInputSource"/> for who may call which).
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(-300)]
    public sealed class LegacyInputSource : MonoBehaviour, IRiderInputSource
    {
        [Tooltip("Bindings asset. None = the code defaults (InputBindings.CreateDefault). The component works on a private copy, so the asset is never modified.")] public InputBindings bindings;
        [Tooltip("Steering sensitivity multiplier from the settings (GameSettingsData.steerSensitivity).")] public float steerSensitivity = 1f;
        [Tooltip("Swap the rider-weight direction (GameSettingsData.invertRiderWeight).")] public bool invertRiderWeight = false;
        [Tooltip("Off = every control reads released and pending one-shot presses are dropped.")] public bool inputEnabled = true;
        [Tooltip("Apply the rebinds stored in the save (GameSettingsData.bindings / gamepadBindings) on top of the bindings asset in Awake. The asset itself is never modified: this component works on a private copy.")] public bool applySavedBindings = true;
        [Tooltip("Longest frame time (s) the keyboard ramps are advanced by. A hitch or a scene load would otherwise turn a key that was merely held into an instant full input.")] [Range(0.02f, 0.5f)] public float maxFrameStepS = 0.1f;

        readonly InputShaper shaper = new InputShaper();
        RiderInput current;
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

        void OnDisable()
        {
            // A disabled source must not keep reporting the last frame's throttle, nor replay an old press later.
            ReleaseAll();
        }

        void OnDestroy()
        {
            if (ReferenceEquals(GameServices.Get<IRiderInputSource>(), this)) GameServices.Unregister<IRiderInputSource>();
            if (workingCopy != null) Destroy(workingCopy);
        }

        void ReleaseAll()
        {
            shaper.Reset();
            shiftUpLatch = shiftDownLatch = cameraLatch = assistLatch = pauseLatch = restartLatch = unitsLatch = false;
            axesPrimed = false;
            current = RiderInput.None;
        }

        void Update()
        {
            if (!inputEnabled) { ReleaseAll(); return; }
            var b = bindings;
            if (b == null) { ReloadBindings(null); b = bindings; }
            float dt = Mathf.Min(Time.unscaledDeltaTime, maxFrameStepS);
            float th = b.axisButtonThreshold;

            // ---- Analogue controls: raw device state in, shaped axes out (Core InputShaper) ----
            var raw = new RawControls
            {
                KeySteer = (Held(b.steerRight) || Held(b.steerRightAlt) ? 1f : 0f) - (Held(b.steerLeft) || Held(b.steerLeftAlt) ? 1f : 0f),
                KeyThrottle = Held(b.throttle) || Held(b.throttleAlt),
                KeyFrontBrake = Held(b.frontBrake) || Held(b.frontBrakeAlt),
                KeyRearBrake = Held(b.rearBrake) || Held(b.rearBrakeAlt) || Held(b.joyRearBrake),
                KeyWeight = (Held(b.riderForward) ? 1f : 0f) - (Held(b.riderBack) ? 1f : 0f),
                PadSteer = SafeAxis(b.joySteerAxis),
                PadThrottle = SafeAxis(b.joyThrottleAxis),
                PadFrontBrake = SafeAxis(b.joyBrakeAxis),
                PadRearBrake = SafeAxis(b.joyRearBrakeAxis),
                PadWeight = SafeAxis(b.joyRiderWeightAxis),
            };
            var feel = b.Feel;
            shaper.Step(in raw, in feel, dt);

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
            if (padShiftUp || Pressed(b.shiftUp) || Pressed(b.joyShiftUp)) shiftUpLatch = true;
            if (padShiftDown || Pressed(b.shiftDown) || Pressed(b.joyShiftDown)) shiftDownLatch = true;
            if (padCamera || Pressed(b.cameraToggle) || Pressed(b.joyCameraToggle)) cameraLatch = true;
            if (padAssist || Pressed(b.wheelieAssistToggle) || Pressed(b.joyWheelieAssistToggle)) assistLatch = true;
            if (padPause || Pressed(b.pause) || Pressed(b.joyPause)) pauseLatch = true;
            if (padRestart || Pressed(b.restart) || Pressed(b.joyRestart)) restartLatch = true;
            if (padUnits || Pressed(b.unitsToggle) || Pressed(b.joyUnitsToggle)) unitsLatch = true;

            current = new RiderInput
            {
                Steer = shaper.Steer * steerSensitivity,
                Throttle = shaper.Throttle,
                FrontBrake = shaper.FrontBrake,
                RearBrake = shaper.RearBrake,
                RiderWeight = invertRiderWeight ? -shaper.RiderWeight : shaper.RiderWeight,
                Clutch = Held(b.clutch) ? 1f : 0f,
                LookBack = Held(b.lookBack) || Held(b.joyLookBack) || AxisHeld(b.joyLookBackAxis, th),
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

        // An unbound control is KeyCode.None; the Input Manager is not asked about it.
        static bool Held(KeyCode key) => key != KeyCode.None && Input.GetKey(key);
        static bool Pressed(KeyCode key) => key != KeyCode.None && Input.GetKeyDown(key);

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
    }

    /// <summary>
    /// Scripted input for tests and demos: set Next and the controller reads it. The axes and the hold buttons stay
    /// as set; the one-shot buttons are delivered by one Read and then cleared, like the real source's latches.
    /// </summary>
    public sealed class ScriptedInputSource : IRiderInputSource
    {
        public RiderInput Next;
        public RiderInput Current => Next;
        public RiderInput Read() { var r = Next; Next.ShiftUp = Next.ShiftDown = Next.CameraToggle = Next.WheelieAssistToggle = Next.Pause = Next.Restart = Next.UnitsToggle = false; return r; }
    }
}
