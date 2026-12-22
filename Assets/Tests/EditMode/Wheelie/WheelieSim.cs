using NoHesi.Core;

namespace NoHesi.Tests.Wheelie
{
    /// <summary>
    /// One-degree-of-freedom wheelie for the EditMode tests: the real BalancePointModel moment balance about the rear contact
    /// patch, driven by the real EngineModel (locked clutch, automatic gearbox) and the spec's rear brake, with the real
    /// LoopOutDetector, WheelieAssistModel, WheelieTracker and WheelieScorer wired the way the WheelieSystem wires them
    /// (rider weight smoothed, assist output applied to the next step, wheelie tracked from ground speed and distance).
    /// The ground is a stop at zero pitch. It is the model the area's tuning numbers come from; the Rigidbody has the last word.
    /// </summary>
    public sealed class WheelieSim
    {
        public const float Dt = 0.01f;

        public readonly BikeSpec Spec;
        public readonly BalancePointModel Balance;
        public readonly EngineModel Engine;
        public readonly LoopOutDetector Detector;
        public readonly WheelieAssistModel Assist = new WheelieAssistModel();
        public readonly WheelieTracker Tracker = new WheelieTracker();
        public readonly WheelieScorer Scorer = new WheelieScorer();

        public float PitchDeg, PitchRateDegS, SpeedMs, TimeS, RiderWeight, DistanceM;
        public float RiderShiftTimeS = 0.35f;
        public bool AssistOn;
        /// <summary>Tyre grip relative to a warm tyre on a dry road (0.85 = as spawned, about 0.65 = soaked).</summary>
        public float GripScale = 1f;
        public bool LoopedOut;
        public float LoopOutTimeS, LoopOutPitchDeg;
        public float MaxPitchDeg;
        public int Started, Ended;
        public WheelieResult Result;
        public float LastAssistBrake;

        float assistBrake, assistScale = 1f;
        bool assistUsed;

        public WheelieSim(BikeSpec spec = null, float speedMs = 8f)
        {
            Spec = spec ?? new BikeSpec();
            Balance = new BalancePointModel(Spec);
            Engine = new EngineModel(Spec);
            Engine.ResetToSpeed(speedMs);
            Detector = new LoopOutDetector(Balance);
            SpeedMs = speedMs;
        }

        public bool FrontGrounded => PitchDeg <= 1e-4f;
        public float BalanceDeg => Balance.BalanceAngleDeg(RiderWeight);

        public void Step(float throttle, float rearBrake = 0f, float riderWeightInput = 0f)
        {
            RiderWeight = MathUtil.MoveTowards(RiderWeight, MathUtil.Clamp(riderWeightInput, -1f, 1f), 2f / Balance.RiderShiftTimeS(RiderShiftTimeS) * Dt);
            float riderThrottle = MathUtil.Clamp01(throttle);
            float appliedThrottle = LoopedOut ? 0f : riderThrottle * assistScale;
            float appliedBrake = LoopedOut ? 0f : MathUtil.Max(MathUtil.Clamp01(rearBrake), assistBrake);

            float r = MathUtil.Max(0.05f, Spec.wheelRadiusM);
            Engine.Step(appliedThrottle, 0f, false, false, SpeedMs / r, true, Dt);
            float drive = LoopedOut ? 0f : Engine.DriveTorqueNm / r;
            float brake = appliedBrake * Spec.rearBrakeTorqueNm / r;
            float grip = Balance.MaxTractionForceN * GripScale;
            float tyreForce = MathUtil.Clamp(drive - brake, -grip, grip);       // + forward on the bike

            float moment = Balance.GravityMomentNm(PitchDeg, RiderWeight)
                         + tyreForce * Balance.HeightAbovePivotM(PitchDeg, RiderWeight)
                         + Balance.AeroMomentNm(PitchDeg, SpeedMs, RiderWeight)
                         + Balance.DampingMomentNm(PitchRateDegS);
            float accel = moment / Balance.PitchInertiaAboutPivot(RiderWeight) * MathUtil.Rad2Deg;
            if (FrontGrounded && accel <= 0f && PitchRateDegS <= 0f) { PitchDeg = 0f; PitchRateDegS = 0f; }
            else
            {
                PitchRateDegS += accel * Dt;
                PitchDeg += PitchRateDegS * Dt;
                if (PitchDeg <= 0f) { PitchDeg = 0f; PitchRateDegS = 0f; }
            }
            if (PitchDeg > MaxPitchDeg) MaxPitchDeg = PitchDeg;

            SpeedMs += (tyreForce - Balance.DragForceN(SpeedMs, RiderWeight) - Spec.rollingResistance * Balance.WeightN) / Balance.MassKg * Dt;
            if (SpeedMs < 0f) SpeedMs = 0f;
            DistanceM += SpeedMs * Dt;
            TimeS += Dt;

            float balance = BalanceDeg;
            bool loopNow = false;
            if (!LoopedOut && Detector.Step(PitchDeg, PitchRateDegS, RiderWeight, Dt))
            {
                LoopedOut = true; loopNow = true; LoopOutTimeS = TimeS; LoopOutPitchDeg = PitchDeg;
            }
            var ev = Tracker.Step(new WheelieTracker.Input
            {
                FrontGrounded = FrontGrounded, PitchDeg = PitchDeg, PitchRateDegS = PitchRateDegS, SpeedMs = SpeedMs, DistanceM = DistanceM,
                BalanceAngleDeg = balance, LoopOut = loopNow, Crashed = LoopedOut && !loopNow,
            }, Dt);
            if (ev == WheelieTracker.Event.Started) { Started++; assistUsed = AssistOn; }
            if (Tracker.IsActive && AssistOn) assistUsed = true;
            if (ev == WheelieTracker.Event.Ended)
            {
                Ended++;
                Result = Tracker.LastResult;
                Result.Reward = Scorer.Reward(Result, assistUsed);
                assistUsed = false;
            }

            // The assist shapes the NEXT step's input from this step's telemetry and the rider's own throttle.
            assistBrake = 0f; assistScale = 1f;
            if (AssistOn && !LoopedOut && !FrontGrounded)
            {
                var o = Assist.Shape(PitchDeg, PitchRateDegS, balance, riderThrottle, true);
                assistBrake = o.RearBrake; assistScale = o.ThrottleScale;
            }
            LastAssistBrake = assistBrake;
        }

        /// <summary>Rolls at a light throttle for 0.3 s, as the PlayMode scenarios do before they start.</summary>
        public WheelieSim Settle()
        {
            for (int i = 0; i < 30; i++) Step(0.25f);
            return this;
        }

        /// <summary>Holds a constant input for 'seconds' or until the bike loops out.</summary>
        public WheelieSim Run(float seconds, float throttle, float rearBrake = 0f, float riderWeight = 0f)
        {
            int steps = (int)System.Math.Round(seconds / Dt);
            for (int i = 0; i < steps && !LoopedOut; i++) Step(throttle, rearBrake, riderWeight);
            return this;
        }
    }
}
