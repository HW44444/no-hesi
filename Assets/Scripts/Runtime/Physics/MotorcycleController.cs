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
        [Tooltip("Accept the WheelieSystem's assist input shaping (rear brake added, throttle scaled) through ApplyAssistInput. The wheelie assist is input shaping only (design §7.8); there is no assist torque in the controller.")] public bool acceptAssistInput = true;

        [Header("Force multipliers")]
        [Tooltip("Scales the roll torque from the lean model (1 = Core default).")] public float rollTorqueMultiplier = 1f;
        [Tooltip("Scales the yaw-assist (tyre camber thrust) torque.")] public float yawAssistMultiplier = 1f;
        [Tooltip("Air density for the drag force (kg/m³).")] public float airDensity = 1.2f;
        [Tooltip("Height of the aerodynamic centre above the CoM (m); a positive value lifts the front slightly at speed.")] public float aeroCentreHeightOffsetM = 0.1f;
        [Tooltip("Apply rolling resistance (spec.rollingResistance x weight) while a wheel is on the ground.")] public bool rollingResistance = true;
        [Tooltip("Speed (m/s) below which rolling resistance fades out so the bike settles.")] public float rollingResistanceFadeMs = 0.5f;

        [Header("Aerodynamic lift / downforce (spec.liftCoefficient, design §6.8)")]
        [Tooltip("Apply 0.5·ρ·liftCoefficient·v² along the bike's up axis at the front axle: positive = lift (unloads the front), negative = winglet downforce (steadies the front, wheelies harder above 200 km/h).")] public bool aerodynamicLift = true;
        [Tooltip("Fraction of the wheelbase ahead of the CoM where the lift/downforce acts (1 = at the front axle).")] [Range(0f, 1.2f)] public float liftPointWheelbaseFraction = 1f;

        [Header("Crosswind on bridges (design §5.7)")]
        [Tooltip("Blow a slow, noise-driven crosswind while the road sample says OnBridge (elevated segments). Off when no road network is registered.")] public bool crosswind = true;
        [Tooltip("Largest crosswind speed (m/s); the design says 0–4 m/s, subtle.")] public float crosswindMaxMs = 4f;
        [Tooltip("Frequency (Hz) of the noise that drives the wind's strength and direction.")] public float crosswindNoiseHz = 0.12f;
        [Tooltip("Seconds for the wind to fade in when a bridge starts and out when it ends.")] public float crosswindFadeS = 1.5f;
        [Tooltip("Side-area drag coefficient × area (m²) of bike and rider seen from the side; sets how hard a crosswind pushes.")] public float sideCdA = 0.9f;

        [Header("Reset at speed")]
        [Tooltip("After ResetTo at speed, feed both WheelColliders a motor torque for a few steps until they roll at the road speed (WheelCollider.rpm has no setter), so a run does not start with a wheel-lock skid.")] public bool spinUpWheelsOnReset = true;
        [Tooltip("Most steps the spin-up may take; slip and acceleration telemetry are reported as settled during them.")] public int spinUpMaxSteps = 6;
        [Tooltip("Largest torque (Nm) used to spin a wheel up.")] public float spinUpMaxTorqueNm = 6000f;
        [Tooltip("The spin-up ends early once both wheels are within this fraction of the road speed.")] [Range(0.005f, 0.2f)] public float spinUpToleranceFraction = 0.03f;

        [Header("Landing effects (applied by the crash system from design §7.6)")]
        [Tooltip("Peak steer jitter (deg) of a Hard/Slam landing; decays over the duration the crash system requests.")] public float landingJitterAmplitudeDeg = 4f;
        [Tooltip("Frequency (Hz) of the landing steer jitter.")] public float landingJitterHz = 9f;
        [Tooltip("Seconds over which a landing's speed loss is taken out of the bike (a short, hard deceleration as the fork bottoms rather than an instant velocity step).")] public float landingSpeedLossS = 0.25f;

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
        Vector3 lastDragForce, lastLiftForce;
        float wheelieBalancePointDeg, wheelieMarginDeg;
        bool wheelieActive;
        bool initialised;
        float assistRearBrake, assistThrottleScale = 1f;
        bool assistInputPending;
        int spinUpStepsLeft;
        float landingJitterTimer, landingJitterDuration, landingJitterPhase;
        float landingSpeedToShedMs, landingShedTimeLeftS;
        float windBlend, windNoiseTime, windMs;
        Vector3 windDirection;
        float lastSurfaceTypeGrip = 1f;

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
        /// <summary>Crosswind blowing on the bike right now (m/s, signed along the road's right vector; 0 off bridges).</summary>
        public float CurrentCrosswindMs => windMs * windBlend;
        /// <summary>Aerodynamic lift (+) / downforce (−) applied at the front last step (N).</summary>
        public float LastLiftForceN => Vector3.Dot(lastLiftForce, cachedTransform != null ? cachedTransform.up : Vector3.up);
        /// <summary>Surface-type grip factor (weather stripped) handed to the tyre model last step.</summary>
        public float LastSurfaceTypeGrip => lastSurfaceTypeGrip;
        /// <summary>Steps of the post-reset wheel spin-up still to run (0 = settled).</summary>
        public int SpinUpStepsLeft => spinUpStepsLeft;
        /// <summary>Seconds of landing steer jitter left.</summary>
        public float LandingJitterLeftS => landingJitterTimer;
        /// <summary>Forward speed (m/s) a landing still has to take out of the bike.</summary>
        public float LandingSpeedToShedMs => landingSpeedToShedMs;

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
            if (body != null) SetBodyMass(spec.TotalMassKg);
        }

        /// <summary>Sets the rigidbody mass and rescales the explicit inertia tensor with it (the crash system uses this to
        /// drop and restore the rider's mass; a re-spec uses it for the new total mass).</summary>
        public void SetBodyMass(float massKg)
        {
            if (body == null) return;
            MotorcycleBuilder.ApplyInertia(body, build, massKg);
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
            // Assigned, not AddForce'd: the velocity must be readable in the very next FixedUpdate (telemetry, crash severity)
            // rather than land one simulation later with a -v/dt acceleration spike in between.
#pragma warning disable CS0618   // Rigidbody.velocity is 'linearVelocity' in Unity 6; both exist, only the name is deprecated
            body.velocity = velocity;
#pragma warning restore CS0618

            frontWheel.motorTorque = 0f; frontWheel.brakeTorque = 0f; frontWheel.steerAngle = 0f;
            rearWheel.motorTorque = 0f; rearWheel.brakeTorque = 0f;
            spinUpStepsLeft = spinUpWheelsOnReset && Mathf.Abs(speedMs) > 0.5f ? Mathf.Max(1, spinUpMaxSteps) : 0;

            engineModel.ResetToSpeed(speedMs);
            leanModel.Reset();
            tireModel.Reset();
            absFront.Reset();
            absRear.Reset();
            riderOffset = Vector3.zero;
            riderOffsetExternal = false;
            pitchTorqueBuffer = 0f;
            assistRearBrake = 0f; assistThrottleScale = 1f; assistInputPending = false;
            landingJitterTimer = landingJitterDuration = landingJitterPhase = 0f;
            landingSpeedToShedMs = landingShedTimeLeftS = 0f;
            crashed = false;
            prevVelocity = velocity;
            hasPrevVelocity = true;
            odometer = 0f;
            lastDragForce = Vector3.zero;
            lastLiftForce = Vector3.zero;
            frontGrounded = rearGrounded = false;
            leanOut = default;
            weightOut = default;
            wheelieBalancePointDeg = wheelieMarginDeg = 0f;
            wheelieActive = false;
            windBlend = 0f;
            telemetry = default;
            telemetry.SpeedMs = speedMs;
            telemetry.Gear = engineModel.Gear;
            telemetry.Rpm = engineModel.Rpm;
        }

        /// <summary>The wheelie assist's input shaping for the next physics step (design §7.8): 'rearBrake01' is added to the
        /// rider's rear brake (max of the two) and the throttle is multiplied by 'throttleScale01'. One-shot: cleared after the step.</summary>
        public void ApplyAssistInput(float rearBrake01, float throttleScale01)
        {
            assistRearBrake = Mathf.Clamp01(rearBrake01);
            assistThrottleScale = Mathf.Clamp01(throttleScale01);
            assistInputPending = true;
        }

        /// <summary>A Hard or Slam wheelie landing (design §7.6): the bars shake for 'jitterS' seconds and the bike loses
        /// 'speedLossFraction' of its forward speed over landingSpeedLossS (the suspension bottoming absorbs it).</summary>
        public void ApplyLanding(float jitterS, float speedLossFraction)
        {
            if (body == null || crashed) return;
            if (jitterS > 0f)
            {
                landingJitterDuration = jitterS;
                landingJitterTimer = jitterS;
                landingJitterPhase = 0f;
            }
            float loss = Mathf.Clamp01(speedLossFraction);
            if (loss > 0f)
            {
                landingSpeedToShedMs += Vector3.Dot(Velocity, cachedTransform.forward) * loss;
                landingShedTimeLeftS = Mathf.Max(Time.fixedDeltaTime, landingSpeedLossS);
            }
        }

        /// <summary>Takes this step's share of a landing's speed loss out of the bike (a real deceleration, so the telemetry
        /// and the weight transfer see it as one).</summary>
        void ShedLandingSpeed(Vector3 forward, float dt)
        {
            if (landingShedTimeLeftS <= 0f) { landingSpeedToShedMs = 0f; return; }
            float share = landingSpeedToShedMs * Mathf.Clamp01(dt / landingShedTimeLeftS);
            body.AddForce(-forward * share, ForceMode.VelocityChange);
            landingSpeedToShedMs -= share;
            landingShedTimeLeftS -= dt;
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
            // Wheelie assist (design §7.8): rear brake added, throttle cut, before anything consumes the input, so the
            // brake light, the engine note and the rear wheel show what is really stabilising the wheelie.
            if (assistInputPending)
            {
                if (acceptAssistInput && !crashed)
                {
                    control.RearBrake = Mathf.Max(control.RearBrake, assistRearBrake);
                    control.Throttle *= assistThrottleScale;
                }
                assistInputPending = false;
                assistRearBrake = 0f; assistThrottleScale = 1f;
            }
            if (crashed) spinUpStepsLeft = 0;
            bool settling = spinUpStepsLeft > 0;

            // ---- 2. Weather / surface ----
            // The weather's wet-grip multiplier is the tyre's business (TireModel.WetBlend from 'wetness'); the surface
            // sample already contains it, so only the surface-type part is handed on (rain counted once).
            var weather = GameServices.Weather;
            float wetness = 0f;
            float surfaceGrip = 1f;
            gripMultiplier = 1f;
            if (weather != null)
            {
                gripMultiplier = weather.GripMultiplier > 0f ? weather.GripMultiplier : 1f;
                wetness = Mathf.Clamp01(weather.Wetness);
                var surface = weather.SurfaceAt(cachedTransform.position);
                surfaceGrip = TireModel.SurfaceTypeGrip(surface.GripMultiplier, gripMultiplier);
                wetness = Mathf.Max(wetness, Mathf.Clamp01(surface.Wetness));
            }
            lastSurfaceTypeGrip = surfaceGrip;

            // ---- 3. Kinematics ----
            Vector3 forward = cachedTransform.forward;
            Vector3 right = cachedTransform.right;
            Vector3 up = cachedTransform.up;
            Vector3 velocity = body.GetPointVelocity(body.worldCenterOfMass);
            float speed = Vector3.Dot(velocity, forward);
            if (!hasPrevVelocity) { prevVelocity = velocity; hasPrevVelocity = true; }
            Vector3 accel = settling ? Vector3.zero : (velocity - prevVelocity) / dt;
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
            // During the post-reset spin-up the wheels are still being brought up to the road speed; their slip is an
            // artefact of the reset, not of the riding, so the models and the telemetry see them as rolling.
            float frontSlipF = frontGrounded && !settling ? frontHit.forwardSlip : 0f;
            float frontSlipS = frontGrounded && !settling ? frontHit.sidewaysSlip : 0f;
            float rearSlipF = rearGrounded && !settling ? rearHit.forwardSlip : 0f;
            float rearSlipS = rearGrounded && !settling ? rearHit.sidewaysSlip : 0f;
            if (settling)
            {
                float wheelRadius = Mathf.Max(0.05f, spec.wheelRadiusM);
                rearRadS = speed / wheelRadius;             // the engine model sees the matched wheel speed, so the clutch stays locked
                bool frontThere = SpinUp(frontWheel, speed, wheelRadius, dt);
                bool rearThere = SpinUp(rearWheel, speed, wheelRadius, dt);
                spinUpStepsLeft = frontThere && rearThere ? 0 : spinUpStepsLeft - 1;   // done as soon as both wheels roll at the road speed
            }
            else if (frontWheel.motorTorque != 0f) frontWheel.motorTorque = 0f;         // the front is only ever driven by the spin-up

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
            if (!settling) rearWheel.motorTorque = driveTorque;      // the spin-up owns motorTorque for its few steps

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
                FrontSlip = gripF.CombinedSlip,
                RearSlip = gripR.CombinedSlip,
                Dt = dt,
            });
            if (!crashed)
            {
                // Core: + = right. Unity: +Z torque rolls left, +Y torque yaws right.
                body.AddRelativeTorque(0f, leanOut.YawTorqueNm * yawAssistMultiplier, -leanOut.RollTorqueNm * rollTorqueMultiplier, ForceMode.Force);
                frontWheel.steerAngle = leanOut.SteerAngleDeg + LandingJitterDeg(dt);
            }
            else { frontWheel.steerAngle = 0f; landingJitterTimer = 0f; }

            // ---- 10. Aerodynamics (drag with crosswind, lift/downforce) and rolling resistance ----
            Vector3 wind = UpdateCrosswind(dt);
            Vector3 airVelocity = velocity - wind;                 // air seen by the bike
            float vMag = airVelocity.magnitude;
            if (vMag > 0.1f)
            {
                // Frontal area along the bike's axes, side area across them: a crosswind pushes sideways harder than it drags.
                float along = Vector3.Dot(airVelocity, forward);
                float across = Vector3.Dot(airVelocity, right);
                float vertical = Vector3.Dot(airVelocity, up);
                lastDragForce = -0.5f * airDensity * vMag * (weightOut.CdA * (forward * along + up * vertical) + Mathf.Max(0f, sideCdA) * right * across);
                body.AddForceAtPosition(lastDragForce, body.worldCenterOfMass + up * aeroCentreHeightOffsetM, ForceMode.Force);
            }
            else lastDragForce = Vector3.zero;
            lastLiftForce = Vector3.zero;
            if (aerodynamicLift && vMag > 0.1f && Mathf.Abs(spec.liftCoefficient) > 1e-6f)
            {
                // Design §6.8: a lift (+) or downforce (−, winglets) term at the front; it changes the front load, so it
                // steadies the front and makes wheelies harder at speed only through the real moment balance.
                float along = Vector3.Dot(airVelocity, forward);
                lastLiftForce = up * (0.5f * airDensity * spec.liftCoefficient * along * Mathf.Abs(along));
                Vector3 liftPoint = body.worldCenterOfMass + forward * (liftPointWheelbaseFraction * Mathf.Max(0.5f, spec.wheelbaseM) * (1f - Mathf.Clamp01(spec.cgRearFraction)));
                body.AddForceAtPosition(lastLiftForce, liftPoint, ForceMode.Force);
            }
            if (rollingResistance && anyGrounded)
            {
                float fade = Mathf.Clamp01(Mathf.Abs(speed) / Mathf.Max(0.05f, rollingResistanceFadeMs));
                float groundedFraction = (frontGrounded ? 0.5f : 0f) + (rearGrounded ? 0.5f : 0f);
                float rr = spec.rollingResistance * spec.TotalMassKg * MathUtil.Gravity * fade * groundedFraction;
                body.AddForce(-forward * (Mathf.Sign(speed) * rr), ForceMode.Force);
            }

            if (!crashed && landingShedTimeLeftS > 0f) ShedLandingSpeed(forward, dt);
            else if (crashed) landingSpeedToShedMs = landingShedTimeLeftS = 0f;

            // ---- 11. External pitch torque (the single hook for outside systems; no artificial pitch damping here) ----
            float pitchNm = pitchTorqueBuffer;
            pitchTorqueBuffer = 0f;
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

        /// <summary>Feeds a wheel the torque that brings its rim speed to the road speed within one step (I = ½·m·r²), capped.
        /// Returns true once the wheel is already within tolerance of the road speed (no torque is applied then).</summary>
        bool SpinUp(WheelCollider wheel, float speedMs, float radius, float dt)
        {
            float targetRadS = speedMs / radius;
            float currentRadS = wheel.rpm * Units.RpmToRadS;
            float error = targetRadS - currentRadS;
            wheel.brakeTorque = 0f;
            if (Mathf.Abs(error) <= Mathf.Max(0.5f, Mathf.Abs(targetRadS) * Mathf.Clamp01(spinUpToleranceFraction)))
            {
                wheel.motorTorque = 0f;
                return true;
            }
            float inertia = 0.5f * Mathf.Max(1f, wheel.mass) * radius * radius;
            float torque = inertia * error / Mathf.Max(1e-4f, dt);
            wheel.motorTorque = Mathf.Clamp(torque, -Mathf.Abs(spinUpMaxTorqueNm), Mathf.Abs(spinUpMaxTorqueNm));
            return false;
        }

        /// <summary>Decaying steer oscillation after a hard landing (deg this step).</summary>
        float LandingJitterDeg(float dt)
        {
            if (landingJitterTimer <= 0f) return 0f;
            float envelope = landingJitterDuration > 1e-4f ? Mathf.Clamp01(landingJitterTimer / landingJitterDuration) : 0f;
            landingJitterPhase += 2f * Mathf.PI * Mathf.Max(0f, landingJitterHz) * dt;
            landingJitterTimer -= dt;
            return landingJitterAmplitudeDeg * envelope * Mathf.Sin(landingJitterPhase);
        }

        /// <summary>Crosswind for this step (world m/s): on bridges a slow noise drives strength and side; fades in and out.</summary>
        Vector3 UpdateCrosswind(float dt)
        {
            bool onBridge = false;
            Vector3 lateral = cachedTransform.right;
            if (crosswind && crosswindMaxMs > 0f)
            {
                var road = GameServices.Road;
                if (road != null)
                {
                    var sample = road.Sample(cachedTransform.position);
                    if (sample.Valid)
                    {
                        onBridge = sample.OnBridge;
                        if (sample.Right.sqrMagnitude > 0.5f) lateral = sample.Right;
                    }
                }
            }
            float fadeRate = dt / Mathf.Max(0.05f, crosswindFadeS);
            windBlend = Mathf.MoveTowards(windBlend, onBridge ? 1f : 0f, fadeRate);
            if (windBlend <= 0f) { windMs = 0f; return Vector3.zero; }
            windNoiseTime += dt * Mathf.Max(0f, crosswindNoiseHz);
            // Two incommensurate sines: slow gusts that change side now and then, never a step.
            float noise = 0.6f * Mathf.Sin(windNoiseTime * 2f * Mathf.PI) + 0.4f * Mathf.Sin(windNoiseTime * 2f * Mathf.PI * 0.37f + 1.3f);
            windMs = crosswindMaxMs * Mathf.Clamp(noise, -1f, 1f);
            windDirection = lateral;
            return windDirection * (windMs * windBlend);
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
            Gizmos.color = Color.blue;
            Gizmos.DrawLine(com, com + lastLiftForce * gizmoForceScale);
            if (frontGrounded) { Gizmos.color = Color.green; Gizmos.DrawLine(frontHit.point, frontHit.point + frontHit.normal * frontHit.force * gizmoForceScale); }
            if (rearGrounded) { Gizmos.color = Color.green; Gizmos.DrawLine(rearHit.point, rearHit.point + rearHit.normal * rearHit.force * gizmoForceScale); }
            Gizmos.color = Color.red;
            Gizmos.DrawLine(com, com + cachedTransform.forward * (telemetry.DriveForceN * gizmoForceScale));
        }
    }
}
