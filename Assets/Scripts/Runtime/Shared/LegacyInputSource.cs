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

        RiderInput current;
        float steer, throttle, frontBrake, rearBrake, riderWeight;
        bool shiftUpLatch, shiftDownLatch, cameraLatch, assistLatch, pauseLatch, restartLatch;

        public RiderInput Current => current;

        void Awake()
        {
            if (bindings == null) bindings = InputBindings.CreateDefault();
            GameServices.Register<IRiderInputSource>(this);
        }

        void OnDestroy()
        {
            if (ReferenceEquals(GameServices.Get<IRiderInputSource>(), this)) GameServices.Unregister<IRiderInputSource>();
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
            bool keyRear = Input.GetKey(b.rearBrake) || Input.GetKey(b.rearBrakeAlt) || Input.GetKey(b.joyRearBrake);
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
            if (Input.GetKeyDown(b.shiftUp) || Input.GetKeyDown(b.joyShiftUp)) shiftUpLatch = true;
            if (Input.GetKeyDown(b.shiftDown) || Input.GetKeyDown(b.joyShiftDown)) shiftDownLatch = true;
            if (Input.GetKeyDown(b.cameraToggle) || Input.GetKeyDown(b.joyCameraToggle)) cameraLatch = true;
            if (Input.GetKeyDown(b.wheelieAssistToggle)) assistLatch = true;
            if (Input.GetKeyDown(b.pause) || Input.GetKeyDown(b.joyPause)) pauseLatch = true;
            if (Input.GetKeyDown(b.restart) || Input.GetKeyDown(b.joyRestart)) restartLatch = true;

            current = new RiderInput
            {
                Steer = Mathf.Clamp(steer * steerSensitivity, -1f, 1f),
                Throttle = throttle,
                FrontBrake = frontBrake,
                RearBrake = rearBrake,
                RiderWeight = invertRiderWeight ? -riderWeight : riderWeight,
                Clutch = Input.GetKey(b.clutch) ? 1f : 0f,
                LookBack = Input.GetKey(b.lookBack),
                ShiftUp = shiftUpLatch, ShiftDown = shiftDownLatch, CameraToggle = cameraLatch,
                WheelieAssistToggle = assistLatch, Pause = pauseLatch, Restart = restartLatch
            }.Clamped();
        }

        public RiderInput Read()
        {
            var r = current;
            r.ShiftUp = shiftUpLatch; r.ShiftDown = shiftDownLatch; r.CameraToggle = cameraLatch;
            r.WheelieAssistToggle = assistLatch; r.Pause = pauseLatch; r.Restart = restartLatch;
            shiftUpLatch = shiftDownLatch = cameraLatch = assistLatch = pauseLatch = restartLatch = false;
            current.ShiftUp = current.ShiftDown = current.CameraToggle = current.WheelieAssistToggle = current.Pause = current.Restart = false;
            return r;
        }

        static float SafeAxis(string axis)
        {
            if (string.IsNullOrEmpty(axis)) return 0f;
            try { return Input.GetAxisRaw(axis); } catch { return 0f; }
        }

        static float Deadzone(float v, float dz) => Mathf.Abs(v) < dz ? 0f : Mathf.Sign(v) * (Mathf.Abs(v) - dz) / (1f - dz);
        static float Shape(float v, float dz, float power) { v = Deadzone(v, dz); return Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), power); }
    }

    /// <summary>Scripted input for tests and demos: set Next and the controller reads it.</summary>
    public sealed class ScriptedInputSource : IRiderInputSource
    {
        public RiderInput Next;
        public RiderInput Current => Next;
        public RiderInput Read() { var r = Next; Next.ShiftUp = Next.ShiftDown = Next.CameraToggle = Next.WheelieAssistToggle = Next.Pause = Next.Restart = false; return r; }
    }
}
