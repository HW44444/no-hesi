namespace NoHesi.Core
{
    /// <summary>
    /// Player intent for one physics step. Produced by an input source, consumed by the
    /// motorcycle controller, wheelie system and camera. Axes are already filtered and clamped.
    /// </summary>
    public struct RiderInput
    {
        /// <summary>Handlebar input, -1 (left) .. +1 (right). At speed this is interpreted as countersteer pressure.</summary>
        public float Steer;
        /// <summary>Throttle 0..1.</summary>
        public float Throttle;
        /// <summary>Front brake 0..1.</summary>
        public float FrontBrake;
        /// <summary>Rear brake 0..1.</summary>
        public float RearBrake;
        /// <summary>Rider weight shift, -1 (fully back / tucked over the rear) .. +1 (fully forward over the tank).</summary>
        public float RiderWeight;
        /// <summary>Clutch 0..1 (optional; 1 = fully disengaged).</summary>
        public float Clutch;

        public bool ShiftUp;
        public bool ShiftDown;
        public bool CameraToggle;
        public bool WheelieAssistToggle;
        public bool LookBack;
        public bool Pause;
        public bool Restart;
        /// <summary>One-shot: flip the speed unit (MPH / KM/H) during a run (design §3.1). Appended.</summary>
        public bool UnitsToggle;

        public static RiderInput None => default;

        public RiderInput Clamped()
        {
            var r = this;
            r.Steer = MathUtil.Clamp(Steer, -1f, 1f);
            r.Throttle = MathUtil.Clamp01(Throttle);
            r.FrontBrake = MathUtil.Clamp01(FrontBrake);
            r.RearBrake = MathUtil.Clamp01(RearBrake);
            r.RiderWeight = MathUtil.Clamp(RiderWeight, -1f, 1f);
            r.Clutch = MathUtil.Clamp01(Clutch);
            return r;
        }
    }
}
