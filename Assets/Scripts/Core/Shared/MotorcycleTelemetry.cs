namespace NoHesi.Core
{
    /// <summary>
    /// Read-only snapshot of the motorcycle's state, published every physics step by the
    /// motorcycle controller and consumed by the wheelie system, HUD, audio, camera and police logic.
    /// </summary>
    public struct MotorcycleTelemetry
    {
        public float SpeedMs;             // forward ground speed (signed)
        public float Rpm;
        public int Gear;                  // 0 = neutral
        public float ThrottleApplied;     // after traction/ABS/shift cuts
        public float FrontBrakeApplied;
        public float RearBrakeApplied;
        public float LeanDeg;             // roll, + = right
        public float LeanRateDegS;
        public float PitchDeg;            // + = nose up (wheelie angle)
        public float PitchRateDegS;
        public float SteerDeg;            // handlebar angle, + = right
        public float YawRateDegS;
        public bool FrontGrounded;
        public bool RearGrounded;
        public float FrontLoadN;
        public float RearLoadN;
        public float FrontSlip;           // combined slip ratio magnitude 0..1+
        public float RearSlip;
        public float SurfaceGrip;         // current friction coefficient available
        public float Wetness;             // 0..1
        public bool WheelieActive;
        public float BalanceMarginDeg;    // balance point angle minus current pitch; negative = past balance point
        public float BalancePointDeg;     // current estimated balance angle including rider position
        public float RiderWeight;         // -1..1 as applied
        public float SuspensionFront01;   // 0 = full extension, 1 = bottomed
        public float SuspensionRear01;
        public float EngineTorqueNm;
        public float DriveForceN;
        public float LongitudinalAccel;   // m/s^2
        public float LateralAccel;        // m/s^2
        public bool IsCrashed;
        public bool IsShifting;
        public float RevLimiterCut;       // 0..1 of throttle removed by limiter
        public float DistanceM;           // odometer for the run
        public float AltitudeM;
        public float FrontWheelSpeedMs;   // rim speed of the front wheel, always positive (equals the road speed while it rolls; decays in a wheelie)
    }
}
