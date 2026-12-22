using System;

namespace NoHesi.Core
{
    /// <summary>
    /// Input Manager axis names of the default gamepad bindings (ProjectSettings/InputManager.asset). Every one of
    /// them is a joystick-only axis: an axis name that the Input Manager also maps to keys ("Horizontal",
    /// "Vertical") would let those keys drive the action past the key bindings and past the keyboard ramps.
    /// InputManagerAssetTests checks the names against the asset.
    /// </summary>
    public static class InputAxes
    {
        /// <summary>Left stick X (generic joystick axis 1).</summary>
        public const string Steer = "JoyAxis1";
        /// <summary>Right trigger (10th joystick axis on XInput pads).</summary>
        public const string Throttle = "JoyThrottle";
        /// <summary>Left trigger (9th joystick axis on XInput pads).</summary>
        public const string FrontBrake = "JoyBrake";
        /// <summary>Left stick Y, inverted in the Input Manager so that stick up = weight forward = +1.</summary>
        public const string RiderWeight = "RiderWeight";
        /// <summary>D-pad up (7th joystick axis, positive direction).</summary>
        public const string WheelieAssist = "JoyAxis7";
        /// <summary>D-pad down (7th joystick axis, negative direction).</summary>
        public const string UnitsToggle = "-JoyAxis7";
    }

    /// <summary>
    /// Feel of the input layer (design §3.2): keyboard ramp times and gamepad dead zones. Plain data; the Runtime
    /// InputBindings asset holds the values as Inspector fields and hands them over each frame.
    /// </summary>
    [Serializable]
    public struct InputFeel
    {
        /// <summary>Seconds for keyboard steer to go from centre to full deflection (design: 3.0 units/s).</summary>
        public float SteerRiseS;
        /// <summary>Seconds for keyboard steer to return from full deflection to centre (design: 6.0 units/s).</summary>
        public float SteerFallS;
        /// <summary>Seconds for keyboard throttle to open fully (design: 0.25).</summary>
        public float ThrottleRiseS;
        /// <summary>Seconds for keyboard throttle to close from full (design: 0.1).</summary>
        public float ThrottleFallS;
        /// <summary>Seconds for a brake key or button to reach full pressure.</summary>
        public float BrakeRiseS;
        /// <summary>Seconds for a brake key or button to release from full pressure.</summary>
        public float BrakeFallS;
        /// <summary>Seconds for a rider-weight key to reach the full shift request, and to return to neutral.</summary>
        public float WeightRiseS;
        /// <summary>Stick dead zone per axis (design: 0.12); the remaining travel is rescaled to 0..1.</summary>
        public float StickDeadzone;
        /// <summary>Trigger dead zone (design: 0.05).</summary>
        public float TriggerDeadzone;
        /// <summary>Exponent of the stick steer response: sign(s)·|s|^power (design: 1.6).</summary>
        public float SteerCurvePower;

        /// <summary>The design document's values (§3.2).</summary>
        public static InputFeel Default => new InputFeel
        {
            SteerRiseS = 1f / 3f, SteerFallS = 1f / 6f,
            ThrottleRiseS = 0.25f, ThrottleFallS = 0.1f,
            BrakeRiseS = 0.15f, BrakeFallS = 0.1f,
            WeightRiseS = 0.08f,
            StickDeadzone = 0.12f, TriggerDeadzone = 0.05f, SteerCurvePower = 1.6f,
        };
    }

    /// <summary>One frame of unshaped device state: which keys are held and where the gamepad axes are.</summary>
    public struct RawControls
    {
        /// <summary>Steer keys: −1 (left held), +1 (right held) or 0 (none or both).</summary>
        public float KeySteer;
        public bool KeyThrottle;
        public bool KeyFrontBrake;
        /// <summary>Rear brake key or gamepad button (a digital press either way).</summary>
        public bool KeyRearBrake;
        /// <summary>Rider weight keys: +1 (forward held), −1 (back held) or 0.</summary>
        public float KeyWeight;
        /// <summary>Raw stick value −1..1.</summary>
        public float PadSteer;
        /// <summary>Raw trigger value; anything below the dead zone (also the −1 rest of some drivers) reads as released.</summary>
        public float PadThrottle;
        public float PadFrontBrake;
        /// <summary>Raw value of an analogue axis bound to the rear brake (0 when it is bound to a button).</summary>
        public float PadRearBrake;
        /// <summary>Raw stick value −1..1, + = forward.</summary>
        public float PadWeight;
    }

    /// <summary>
    /// A gamepad axis (one direction of it) used as a button: a press when it crosses the press threshold, a release
    /// only once it has come back by the hysteresis, so a trigger hovering at the threshold is one gear change and
    /// not several. The first sample of an axis (after <see cref="Reset"/>, or when the action is rebound to another
    /// axis) only records where it is: a trigger that rests past the threshold, or a d-pad still held from the
    /// capture that bound it, is not a press. Allocation-free value type; keep it in a field.
    /// </summary>
    public struct AxisButton
    {
        string axis;

        /// <summary>True while the axis is past the threshold (also from the first sample on).</summary>
        public bool Held { get; private set; }

        /// <summary>Forgets the axis; the next sample is a first sample again.</summary>
        public void Reset() { axis = null; Held = false; }

        /// <summary>
        /// Feeds this frame's signed value of the bound axis; call it every frame. Returns true on the frame of a
        /// press. A null or empty name is an unbound action: never held, never pressed.
        /// </summary>
        public bool Step(string axisName, float value, float pressThreshold, float hysteresis)
        {
            if (string.IsNullOrEmpty(axisName)) { Reset(); return false; }
            bool known = axisName == axis;
            bool was = known && Held;
            axis = axisName;
            // The release level never drops below 0, so an axis at rest always releases.
            Held = value > (was ? MathUtil.Max(0f, pressThreshold - MathUtil.Max(0f, hysteresis)) : pressThreshold);
            return known && Held && !was;
        }
    }

    /// <summary>
    /// Turns raw keys and gamepad axes into the rider's analogue controls (design §3.2).
    /// <para>
    /// Keys are digital, so each keyboard control has its own ramped state that only the keys drive: a tap of a
    /// steer key is a small countersteer impulse and a tap of the throttle a measured blip. Gamepad axes are
    /// already analogue and pass through a dead zone (and the steer curve) with no smoothing at all: letting go of
    /// a trigger or the weight stick takes effect in the same frame. Each output is whichever source asks for
    /// more, so a pad never inherits the keyboard's ramp and a slightly drifting stick cannot lock the keys out.
    /// </para>
    /// Allocation-free; one instance per input source.
    /// </summary>
    public sealed class InputShaper
    {
        float keySteer, keyThrottle, keyFrontBrake, keyRearBrake, keyWeight;

        /// <summary>Steer −1..1 (before the sensitivity setting).</summary>
        public float Steer { get; private set; }
        public float Throttle { get; private set; }
        public float FrontBrake { get; private set; }
        public float RearBrake { get; private set; }
        /// <summary>Rider weight −1 (back) .. +1 (forward), before the invert setting.</summary>
        public float RiderWeight { get; private set; }

        /// <summary>Releases everything (input disabled, bindings reloaded).</summary>
        public void Reset()
        {
            keySteer = keyThrottle = keyFrontBrake = keyRearBrake = keyWeight = 0f;
            Steer = Throttle = FrontBrake = RearBrake = RiderWeight = 0f;
        }

        /// <summary>Advances the keyboard ramps by dt seconds and recomputes the outputs. dt of zero or less only re-reads the gamepad.</summary>
        public void Step(in RawControls raw, in InputFeel feel, float dt)
        {
            if (!(dt > 0f)) dt = 0f;

            keySteer = RampSigned(keySteer, Tri(raw.KeySteer), feel.SteerRiseS, feel.SteerFallS, dt);
            keyThrottle = Ramp01(keyThrottle, raw.KeyThrottle, feel.ThrottleRiseS, feel.ThrottleFallS, dt);
            keyFrontBrake = Ramp01(keyFrontBrake, raw.KeyFrontBrake, feel.BrakeRiseS, feel.BrakeFallS, dt);
            keyRearBrake = Ramp01(keyRearBrake, raw.KeyRearBrake, feel.BrakeRiseS, feel.BrakeFallS, dt);
            keyWeight = RampSigned(keyWeight, Tri(raw.KeyWeight), feel.WeightRiseS, feel.WeightRiseS, dt);

            Steer = Larger(Shape(raw.PadSteer, feel.StickDeadzone, feel.SteerCurvePower), keySteer);
            Throttle = MathUtil.Max(Trigger(raw.PadThrottle, feel.TriggerDeadzone), keyThrottle);
            FrontBrake = MathUtil.Max(Trigger(raw.PadFrontBrake, feel.TriggerDeadzone), keyFrontBrake);
            RearBrake = MathUtil.Max(Trigger(raw.PadRearBrake, feel.TriggerDeadzone), keyRearBrake);
            RiderWeight = Larger(Deadzone(raw.PadWeight, feel.StickDeadzone), keyWeight);
        }

        /// <summary>
        /// Dead zone with rescaling: 0 inside ±dz, then linear so that full deflection is still ±1. A NaN reads as 0
        /// and a dead zone of 1 or more (nothing left to rescale) as "always released".
        /// </summary>
        public static float Deadzone(float v, float dz)
        {
            if (float.IsNaN(v)) return 0f;
            if (!(dz > 0f)) dz = 0f;
            float a = MathUtil.Abs(v);
            if (a <= dz || dz >= 1f) return 0f;
            float scaled = (a - dz) / (1f - dz);
            if (scaled > 1f) scaled = 1f;
            return v < 0f ? -scaled : scaled;
        }

        /// <summary>Stick response: dead zone, then sign(s)·|s|^power (design §3.2; a power of 0 or less means linear).</summary>
        public static float Shape(float v, float dz, float power)
        {
            float d = Deadzone(v, dz);
            if (d == 0f || !(power > 0f) || MathUtil.Abs(power - 1f) < 1e-4f) return d;
            float shaped = MathUtil.Pow(MathUtil.Abs(d), power);
            return d < 0f ? -shaped : shaped;
        }

        /// <summary>Trigger 0..1 after its dead zone; negative values (the −1 rest of some drivers) are "released".</summary>
        public static float Trigger(float v, float dz) => v > 0f ? Deadzone(v, dz) : 0f;

        static float Tri(float v) => v > 0.5f ? 1f : (v < -0.5f ? -1f : 0f);

        static float Larger(float pad, float key) => MathUtil.Abs(pad) > MathUtil.Abs(key) ? pad : key;

        static float Rate(float seconds) => 1f / MathUtil.Max(0.001f, seconds);

        static float Ramp01(float current, bool held, float riseS, float fallS, float dt)
            => held ? MathUtil.MoveTowards(current, 1f, Rate(riseS) * dt) : MathUtil.MoveTowards(current, 0f, Rate(fallS) * dt);

        /// <summary>
        /// A signed key control: moving away from centre uses the rise time, coming back the fall time. A reversal
        /// (left held, then right) first returns to centre at the fall rate and spends the rest of the step rising.
        /// </summary>
        static float RampSigned(float current, float target, float riseS, float fallS, float dt)
        {
            if (current != 0f && (target == 0f || (target > 0f) != (current > 0f)))
            {
                float fallRate = Rate(fallS);
                float toCentre = MathUtil.Abs(current);
                float step = fallRate * dt;
                if (step < toCentre) return current > 0f ? current - step : current + step;
                dt -= toCentre / fallRate;
                current = 0f;
            }
            return MathUtil.MoveTowards(current, target, Rate(riseS) * dt);
        }
    }
}
