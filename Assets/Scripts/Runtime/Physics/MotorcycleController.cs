using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// The player's motorcycle. A hybrid of Unity physics (Rigidbody + two WheelColliders handle
    /// contact, suspension and tyre slip) and the Core models (EngineModel, LeanModel, TireModel,
    /// WeightTransferModel, AbsModel) which decide every custom force applied in FixedUpdate.
    ///
    /// Builds its own hierarchy through MotorcycleBuilder when added to an empty GameObject, so a
    /// bootstrap can simply AddComponent it (or call MotorcycleBuilder.Build for a configured spec).
    ///
    /// Sign conventions (telemetry and Core): lean + right, pitch + nose up, steer + right, yaw rate + right.
    /// Unity's own axes differ: a positive rotation about the local Z axis rolls the bike LEFT and a
    /// positive rotation about X pitches the nose DOWN, so the conversions happen here and nowhere else.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class MotorcycleController : MonoBehaviour, IPlayerMotorcycle
    {
        [Header("Specification")]
        [Tooltip("Physical description of the bike. Replace with a catalog/upgraded spec via Configure/SetSpec.")] [SerializeField] BikeSpec spec = new BikeSpec();
        [Tooltip("Procedural hierarchy options (inertia, colliders, visuals, anchors).")] [SerializeField] MotorcycleBuilder.BuildSettings build = new MotorcycleBuilder.BuildSettings();
        [Tooltip("Create the primitive visuals when the hierarchy is built.")] [SerializeField] bool buildVisuals = true;

        [Header("Gearbox")]
        [Tooltip("Automatic gearbox (design default). Off = manual: ShiftUp/ShiftDown inputs only.")] public bool automaticGearbox = true;

        [Header("Assists")]
        [Tooltip("Stability assist: +25% self-righting and lean limited to 50 degrees.")] public bool stabilityAssist = false;
        [Tooltip("Wheelie assist: adds pitch damping around the balance point while the front wheel is up (default off; the WheelieSystem may also toggle it).")] public bool wheelieAssist = false;
        [Tooltip("Wheelie assist damping torque per deg/s of pitch rate (Nm).")] public float wheelieAssistDamping = 40f;
        [Tooltip("Wheelie assist only acts within this many degrees of the balance point.")] public float wheelieAssistWindowDeg = 12f;

        [Header("Force multipliers")]
        [Tooltip("Scales the roll torque from the lean model (1 = Core default).")] public float rollTorqueMultiplier = 1f;
        [Tooltip("Scales the yaw-assist (tyre camber thrust) torque.")] public float yawAssistMultiplier = 1f;
        [Tooltip("Air density for the drag force (kg/m³).")] public float airDensity = 1.2f;
        [Tooltip("Height of the aerodynamic centre above the CoM (m); a positive value lifts the front slightly at speed.")] public float aeroCentreHeightOffsetM = 0.1f;
        [Tooltip("Apply rolling resistance (spec.rollingResistance x weight) while a wheel is on the ground.")] public bool rollingResistance = true;
        [Tooltip("Speed (m/s) below which rolling resistance fades out so the bike settles.")] public float rollingResistanceFadeMs = 0.5f;

        [Header("Rider weight (fallback when no WheelieSystem drives ApplyRiderOffset)")]
        [Tooltip("Seconds for the rider to move across the full fore/aft range.")] public float riderShiftTimeS = 0.35f;

        [Header("Model tuning")]
        public EngineTuning engine = new EngineTuning();
        public LeanTuning lean = new LeanTuning();
        public TireTuning tire = new TireTuning();
        public AbsTuning abs = new AbsTuning();
        public WeightTransferTuning weightTransfer = new WeightTransferTuning();

        [Header("Debug")]
        [Tooltip("Draw the centre of mass, the lean target and the applied forces as gizmos.")] public bool drawGizmos = true;
        [Tooltip("Gizmo length per newton of force.")] public float gizmoForceScale = 0.0015f;

        // ---- hierarchy ----
        Rigidbody body;
        WheelCollider frontWheel, rearWheel;
        Transform riderAnchor, headAnchor, chaseAnchor;
        WheelVisual frontVisual, rearVisual;
        Transform cachedTransform;

        // ---- models ----
        EngineModel engineModel;
        LeanModel leanModel;
        TireModel tireModel;
        WeightTransferModel weightModel;
        AbsModel absFront, absRear;

        // ---- state ----
        IRiderInputSource inputSource;
        RiderInput lastInput;
        MotorcycleTelemetry telemetry;
        Vector3 riderOffset;
        bool riderOffsetExternal;
        float pitchTorqueBuffer;
        bool crashed;
        float gripMultiplier = 1f;
        Vector3 prevVelocity;
        bool hasPrevVelocity;
        float odometer;
        WheelHit frontHit, rearHit;
        bool frontGrounded, rearGrounded;
        LeanModel.Output leanOut;
        WeightTransferModel.Output weightOut;
        Vector3 lastDragForce;
        float wheelieBalancePointDeg, wheelieMarginDeg;
        bool wheelieActive;
        bool initialised;

        public event Action<MotorcycleTelemetry> TelemetryUpdated;

        // ---- IPlayerMotorcycle / public API ----
        public Transform Transform => cachedTransform != null ? cachedTransform : transform;
        public BikeSpec Spec => spec;
        public MotorcycleTelemetry Telemetry => telemetry;
        public Rigidbody Body => body;
        public Transform RiderAnchor => riderAnchor;
        public Transform HeadAnchor => headAnchor;
        public Transform ChaseAnchor => chaseAnchor;
        public WheelCollider FrontWheel => frontWheel;
        public WheelCollider RearWheel => rearWheel;
        public Vector3 Velocity => body != null ? body.GetPointVelocity(body.worldCenterOfMass) : Vector3.zero;
        public bool IsCrashed => crashed;
        public float CurrentGripMultiplier => gripMultiplier;
        /// <summary>The input consumed by the last physics step (raw, before the crash zeroing).</summary>
        public RiderInput LastInput => lastInput;
        public EngineModel Engine => engineModel;
        public LeanModel Lean => leanModel;
        public TireModel Tires => tireModel;
        public WeightTransferModel WeightTransfer => weightModel;
        public LeanModel.Output LastLeanOutput => leanOut;
        public WeightTransferModel.Output LastWeightOutput => weightOut;
        /// <summary>Current rider-driven CoM offset (local metres).</summary>
        public Vector3 RiderOffset => riderOffset;
        public MotorcycleBuilder.BuildSettings BuildSettings => build;

        // ------------------------------------------------------------------ lifecycle

        /// <summary>Set the spec and build options before the first Awake (object inactive) or to re-spec a built bike.</summary>
        public void Configure(BikeSpec newSpec, MotorcycleBuilder.BuildSettings buildSettings, bool withVisuals)
        {
            if (buildSettings != null) build = buildSettings;
            buildVisuals = withVisuals;
            SetSpec(newSpec);
        }

        /// <summary>Replaces the BikeSpec (e.g. after an upgrade). Mass, power, grip and handling update at once;
        /// the built geometry (wheelbase, wheel radius, suspension) keeps the values it was built with.</summary>
        public void SetSpec(BikeSpec newSpec)
        {
            spec = newSpec ?? new BikeSpec();
            if (initialised) CreateModels();
            if (body != null) body.mass = spec.TotalMassKg;
        }

        /// <summary>Called by MotorcycleBuilder.Populate to hand over the created hierarchy.</summary>
        public void BindHierarchy(Rigidbody rb, WheelCollider front, WheelCollider rear, Transform rider, Transform head, Transform chase, WheelVisual frontVis, WheelVisual rearVis)
        {
            body = rb; frontWheel = front; rearWheel = rear;
            riderAnchor = rider; headAnchor = head; chaseAnchor = chase;
            frontVisual = frontVis; rearVisual = rearVis;
        }

        void Awake()
        {
            cachedTransform = transform;
            if (body == null) MotorcycleBuilder.Populate(this, spec, build, buildVisuals);
            CreateModels();
            initialised = true;
            GameServices.Register<IPlayerMotorcycle>(this);
        }

        void CreateModels()
        {
            engineModel = new EngineModel(spec, engine.ToSettings()) { Automatic = automaticGearbox };
            leanModel = new LeanModel(spec, lean.ToSettings(stabilityAssist));
            tireModel = new TireModel(spec, tire.ToSettings());
            weightModel = new WeightTransferModel(spec, weightTransfer.ToSettings());
            absFront = new AbsModel(abs.ToSettings());
            absRear = new AbsModel(abs.ToSettings());
        }

        void OnEnable()
        {
            if (inputSource == null) inputSource = GameServices.Input;
        }

        void OnDestroy()
        {
            if (ReferenceEquals(GameServices.Get<IPlayerMotorcycle>(), this)) GameServices.Unregister<IPlayerMotorcycle>();
        }

        // ------------------------------------------------------------------ public controls

        public void SetInputSource(IRiderInputSource source) { inputSource = source; }

        public void ResetTo(Vector3 position, Quaternion rotation, float speedMs)
        {
            if (body == null) return;
            Vector3 velocity = rotation * Vector3.forward * speedMs;
            bool wasKinematic = body.isKinematic;
            var detection = body.collisionDetectionMode;
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;   // kinematic bodies cannot be continuous-dynamic
            body.isKinematic = true;                    // zeroes linear and angular velocity
            cachedTransform.SetPositionAndRotation(position, rotation);
            body.position = position;
            body.rotation = rotation;
            body.isKinematic = wasKinematic;
            body.collisionDetectionMode = detection;
            body.angularVelocity = Vector3.zero;
            body.AddForce(velocity, ForceMode.VelocityChange);

            frontWheel.motorTorque = 0f; frontWheel.brakeTorque = 0f; frontWheel.steerAngle = 0f;
            rearWheel.motorTorque = 0f; rearWheel.brakeTorque = 0f;

            engineModel.ResetToSpeed(speedMs);
            leanModel.Reset();
            tireModel.Reset();
            absFront.Reset();
            absRear.Reset();
            riderOffset = Vector3.zero;
            riderOffsetExternal = false;
            pitchTorqueBuffer = 0f;
            crashed = false;
            prevVelocity = velocity;
            hasPrevVelocity = true;
            odometer = 0f;
            lastDragForce = Vector3.zero;
            frontGrounded = rearGrounded = false;
            telemetry = default;
            telemetry.SpeedMs = speedMs;
            telemetry.Gear = engineModel.Gear;
            telemetry.Rpm = engineModel.Rpm;
        }

        /// <summary>Moves the combined centre of mass by a local offset (x right, y up, z forward, metres).
        /// Once called, the controller stops mapping the rider-weight input itself until the next ResetTo.</summary>
        public void ApplyRiderOffset(Vector3 localOffset)
        {
            riderOffset = localOffset;
            riderOffsetExternal = true;
        }

        /// <summary>Queues an external pitch torque (Nm, + nose up) for the next physics step.</summary>
        public void AddPitchTorque(float nm) { pitchTorqueBuffer += nm; }

        public void SetCrashed(bool value)
        {
            crashed = value;
            if (crashed && rearWheel != null)
            {
                rearWheel.motorTorque = 0f;
                rearWheel.brakeTorque = 0f;
                frontWheel.brakeTorque = 0f;
                frontWheel.steerAngle = 0f;
            }
        }

        public void SetWheelieInfo(float balancePointDeg, float marginDeg, bool active)
        {
            wheelieBalancePointDeg = balancePointDeg;
            wheelieMarginDeg = marginDeg;
            wheelieActive = active;
        }

        // ------------------------------------------------------------------ physics step

        void SyncTuning()
        {
            engineModel.Config = engine.ToSettings();
            engineModel.Automatic = automaticGearbox;
            leanModel.Config = lean.ToSettings(stabilityAssist);
            tireModel.Config = tire.ToSettings();
            weightModel.Config = weightTransfer.ToSettings();
            var absCfg = abs.ToSettings();
            absFront.Config = absCfg;
            absRear.Config = absCfg;
        }

        void FixedUpdate()
        {
            if (body == null || frontWheel == null || rearWheel == null) return;
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;
            SyncTuning();

            // ---- 1. Input ----
            if (inputSource == null) inputSource = GameServices.Input;
            RiderInput input = inputSource != null ? inputSource.Read().Clamped() : RiderInput.None;
            lastInput = input;
            RiderInput control = crashed ? RiderInput.None : input;

            // ---- 2. Weather / surface ----
            var weather = GameServices.Weather;
            float wetness = 0f;
            float surfaceGrip = 1f;
            gripMultiplier = 1f;
            if (weather != null)
            {
                gripMultiplier = weather.GripMultiplier > 0f ? weather.GripMultiplier : 1f;
                wetness = Mathf.Clamp01(weather.Wetness);
                var surface = weather.SurfaceAt(cachedTransform.position);
                surfaceGrip = surface.GripMultiplier > 0f ? surface.GripMultiplier : gripMultiplier;
                wetness = Mathf.Max(wetness, Mathf.Clamp01(surface.Wetness));
            }

            // ---- 3. Kinematics ----
            Vector3 forward = cachedTransform.forward;
            Vector3 right = cachedTransform.right;
            Vector3 up = cachedTransform.up;
            Vector3 velocity = body.GetPointVelocity(body.worldCenterOfMass);
            float speed = Vector3.Dot(velocity, forward);
            if (!hasPrevVelocity) { prevVelocity = velocity; hasPrevVelocity = true; }
            Vector3 accel = (velocity - prevVelocity) / dt;
            prevVelocity = velocity;
            float longAccel = Vector3.Dot(accel, forward);
            float latAccel = Vector3.Dot(accel, right);

            float leanDeg = Mathf.Atan2(-Vector3.Dot(Vector3.up, right), Vector3.Dot(Vector3.up, up)) * Mathf.Rad2Deg;
            float pitchDeg = Mathf.Asin(Mathf.Clamp(Vector3.Dot(forward, Vector3.up), -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 w = body.angularVelocity;
            float leanRate = -Vector3.Dot(w, forward) * Mathf.Rad2Deg;
            float pitchRate = -Vector3.Dot(w, right) * Mathf.Rad2Deg;
            float yawRate = Vector3.Dot(w, up) * Mathf.Rad2Deg;

            // ---- 4. Wheel contact ----
            frontGrounded = frontWheel.GetGroundHit(out frontHit);
            rearGrounded = rearWheel.GetGroundHit(out rearHit);
            bool anyGrounded = frontGrounded || rearGrounded;
            float rearRadS = rearWheel.rpm * Units.RpmToRadS;
            float frontSlipF = frontGrounded ? frontHit.forwardSlip : 0f;
            float frontSlipS = frontGrounded ? frontHit.sidewaysSlip : 0f;
            float rearSlipF = rearGrounded ? rearHit.forwardSlip : 0f;
            float rearSlipS = rearGrounded ? rearHit.sidewaysSlip : 0f;

            // ---- 5. Rider position and centre of mass ----
            if (!riderOffsetExternal) UpdateRiderOffsetFromInput(control.RiderWeight, dt);
            weightOut = weightModel.Compute(new WeightTransferModel.Input
            {
                LongitudinalAccel = longAccel,
                LateralAccel = latAccel,
                SpeedMs = speed,
                FrontBrake = control.FrontBrake,
                RearBrake = control.RearBrake,
                RiderWeight = control.RiderWeight,
                RiderOffset = new PhysicsVec3(riderOffset.x, riderOffset.y, riderOffset.z),
                LeanDeg = leanDeg,
                LateralShiftM = leanOut.LateralComShiftM,
            });
            body.centerOfMass = new Vector3(weightOut.CenterOfMass.X, weightOut.CenterOfMass.Y, weightOut.CenterOfMass.Z);

            // ---- 6. Tyres ----
            tireModel.Step(speed, dt);
            float frontLoad = frontGrounded ? frontHit.force : 0f;
            float rearLoad = rearGrounded ? rearHit.force : 0f;
            var gripF = tireModel.Evaluate(frontGrounded ? frontLoad : weightOut.StaticFrontN, tireModel.FrontReferenceLoadN, leanDeg, wetness, surfaceGrip, spec.frontTireStiffness, frontSlipF, frontSlipS);
            var gripR = tireModel.Evaluate(rearGrounded ? rearLoad : weightOut.StaticRearN, tireModel.RearReferenceLoadN, leanDeg, wetness, surfaceGrip, spec.rearTireStiffness, rearSlipF, rearSlipS);
            ApplyFriction(frontWheel, gripF);
            ApplyFriction(rearWheel, gripR);

            // ---- 7. Engine ----
            engineModel.Step(control.Throttle, control.Clutch, control.ShiftUp, control.ShiftDown, rearRadS, rearGrounded, dt);
            float driveTorque = crashed ? 0f : engineModel.DriveTorqueNm;
            rearWheel.motorTorque = driveTorque;

            // ---- 8. Brakes with ABS ----
            float frontAbs = absFront.Step(frontSlipF, speed, frontGrounded, spec.absStrength, dt);
            float rearAbs = absRear.Step(rearSlipF, speed, rearGrounded, spec.absStrength * abs.rearStrengthFraction, dt);
            float frontBrake = crashed ? 0f : control.FrontBrake * spec.frontBrakeTorqueNm * frontAbs;
            float rearBrake = crashed ? 0f : control.RearBrake * spec.rearBrakeTorqueNm * rearAbs;
            frontWheel.brakeTorque = frontBrake;
            rearWheel.brakeTorque = rearBrake;

            // ---- 9. Lean / steer / yaw assist ----
            leanOut = leanModel.Step(new LeanModel.Input
            {
                Steer = control.Steer,
                SpeedMs = speed,
                LeanDeg = leanDeg,
                LeanRateDegS = leanRate,
                YawRateDegS = yawRate,
                GripMultiplier = gripMultiplier,
                Grounded = anyGrounded,
                Dt = dt,
            });
            if (!crashed)
            {
                // Core: + = right. Unity: +Z torque rolls left, +Y torque yaws right.
                body.AddRelativeTorque(0f, leanOut.YawTorqueNm * yawAssistMultiplier, -leanOut.RollTorqueNm * rollTorqueMultiplier, ForceMode.Force);
                frontWheel.steerAngle = leanOut.SteerAngleDeg;
            }
            else frontWheel.steerAngle = 0f;

            // ---- 10. Aerodynamic drag and rolling resistance ----
            float vMag = velocity.magnitude;
            if (vMag > 0.1f)
            {
                lastDragForce = -0.5f * airDensity * weightOut.CdA * vMag * velocity;
                body.AddForceAtPosition(lastDragForce, body.worldCenterOfMass + up * aeroCentreHeightOffsetM, ForceMode.Force);
            }
            else lastDragForce = Vector3.zero;
            if (rollingResistance && anyGrounded)
            {
                float fade = Mathf.Clamp01(Mathf.Abs(speed) / Mathf.Max(0.05f, rollingResistanceFadeMs));
                float groundedFraction = (frontGrounded ? 0.5f : 0f) + (rearGrounded ? 0.5f : 0f);
                float rr = spec.rollingResistance * spec.TotalMassKg * MathUtil.Gravity * fade * groundedFraction;
                body.AddForce(-forward * (Mathf.Sign(speed) * rr), ForceMode.Force);
            }

            // ---- 11. External pitch torque and optional wheelie assist (no artificial pitch damping otherwise) ----
            float pitchNm = pitchTorqueBuffer;
            pitchTorqueBuffer = 0f;
            if (wheelieAssist && !frontGrounded && rearGrounded && Mathf.Abs(pitchDeg - wheelieBalancePointDeg) <= wheelieAssistWindowDeg)
                pitchNm -= wheelieAssistDamping * pitchRate;
            if (!crashed && Mathf.Abs(pitchNm) > 1e-4f)
                body.AddRelativeTorque(-pitchNm, 0f, 0f, ForceMode.Force);   // Core: + nose up; Unity: +X pitches nose down

            // ---- 12. Telemetry ----
            odometer += Mathf.Abs(speed) * dt;
            telemetry.SpeedMs = speed;
            telemetry.Rpm = engineModel.Rpm;
            telemetry.Gear = engineModel.Gear;
            telemetry.ThrottleApplied = crashed ? 0f : engineModel.ThrottleApplied;
            telemetry.FrontBrakeApplied = control.FrontBrake * frontAbs;
            telemetry.RearBrakeApplied = control.RearBrake * rearAbs;
            telemetry.LeanDeg = leanDeg;
            telemetry.LeanRateDegS = leanRate;
            telemetry.PitchDeg = pitchDeg;
            telemetry.PitchRateDegS = pitchRate;
            telemetry.SteerDeg = frontWheel.steerAngle;
            telemetry.YawRateDegS = yawRate;
            telemetry.FrontGrounded = frontGrounded;
            telemetry.RearGrounded = rearGrounded;
            telemetry.FrontLoadN = frontLoad;
            telemetry.RearLoadN = rearLoad;
            telemetry.FrontSlip = gripF.CombinedSlip;
            telemetry.RearSlip = gripR.CombinedSlip;
            telemetry.SurfaceGrip = gripR.Mu;
            telemetry.Wetness = wetness;
            telemetry.WheelieActive = wheelieActive;
            telemetry.BalanceMarginDeg = wheelieMarginDeg;
            telemetry.BalancePointDeg = wheelieBalancePointDeg;
            telemetry.RiderWeight = control.RiderWeight;
            telemetry.SuspensionFront01 = Compression01(frontWheel, up);
            telemetry.SuspensionRear01 = Compression01(rearWheel, up);
            telemetry.EngineTorqueNm = engineModel.EngineTorqueNm;
            telemetry.DriveForceN = driveTorque / Mathf.Max(0.05f, spec.wheelRadiusM);
            telemetry.LongitudinalAccel = longAccel;
            telemetry.LateralAccel = latAccel;
            telemetry.IsCrashed = crashed;
            telemetry.IsShifting = engineModel.IsShifting;
            telemetry.RevLimiterCut = engineModel.RevLimiterCut;
            telemetry.DistanceM = odometer;
            telemetry.AltitudeM = cachedTransform.position.y;

            TelemetryUpdated?.Invoke(telemetry);
        }

        void UpdateRiderOffsetFromInput(float riderWeight, float dt)
        {
            float z = spec.riderWeightShiftM * riderWeight;
            float y = -spec.riderWeightShiftHeightM * Mathf.Clamp01(-riderWeight);
            float rate = (spec.riderWeightShiftM + spec.riderWeightShiftHeightM) / Mathf.Max(0.05f, riderShiftTimeS) * dt;
            riderOffset = new Vector3(0f,
                Mathf.MoveTowards(riderOffset.y, y, rate),
                Mathf.MoveTowards(riderOffset.z, z, rate));
        }

        static void ApplyFriction(WheelCollider wheel, in WheelGrip grip)
        {
            var f = wheel.forwardFriction;
            f.extremumSlip = grip.Forward.ExtremumSlip;
            f.extremumValue = grip.Forward.ExtremumValue;
            f.asymptoteSlip = grip.Forward.AsymptoteSlip;
            f.asymptoteValue = grip.Forward.AsymptoteValue;
            f.stiffness = grip.Forward.Stiffness;
            wheel.forwardFriction = f;
            var s = wheel.sidewaysFriction;
            s.extremumSlip = grip.Sideways.ExtremumSlip;
            s.extremumValue = grip.Sideways.ExtremumValue;
            s.asymptoteSlip = grip.Sideways.AsymptoteSlip;
            s.asymptoteValue = grip.Sideways.AsymptoteValue;
            s.stiffness = grip.Sideways.Stiffness;
            wheel.sidewaysFriction = s;
        }

        static float Compression01(WheelCollider wheel, Vector3 up)
        {
            wheel.GetWorldPose(out Vector3 pos, out _);
            float extension = Vector3.Dot(wheel.transform.position - pos, up);
            float travel = Mathf.Max(0.001f, wheel.suspensionDistance);
            return Mathf.Clamp01(1f - extension / travel);
        }

        // ------------------------------------------------------------------ debug

        void OnDrawGizmos()
        {
            if (!drawGizmos || body == null) return;
            Vector3 com = body.worldCenterOfMass;
            Gizmos.color = Color.yellow;
            Gizmos.DrawSphere(com, 0.06f);
            // Lean target: a line tilted by the target lean in the bike's right/up plane.
            float target = leanOut.TargetLeanDeg * Mathf.Deg2Rad;
            Vector3 t = cachedTransform != null ? cachedTransform.TransformDirection(new Vector3(Mathf.Sin(target), Mathf.Cos(target), 0f)) : Vector3.up;
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(com, com + t * 0.8f);
            Gizmos.color = Color.white;
            Gizmos.DrawLine(com, com + (cachedTransform != null ? cachedTransform.up : Vector3.up) * 0.8f);
            Gizmos.color = Color.magenta;
            Gizmos.DrawLine(com, com + lastDragForce * gizmoForceScale);
            if (frontGrounded) { Gizmos.color = Color.green; Gizmos.DrawLine(frontHit.point, frontHit.point + frontHit.normal * frontHit.force * gizmoForceScale); }
            if (rearGrounded) { Gizmos.color = Color.green; Gizmos.DrawLine(rearHit.point, rearHit.point + rearHit.normal * rearHit.force * gizmoForceScale); }
            Gizmos.color = Color.red;
            Gizmos.DrawLine(com, com + cachedTransform.forward * (telemetry.DriveForceN * gizmoForceScale));
        }
    }
}
