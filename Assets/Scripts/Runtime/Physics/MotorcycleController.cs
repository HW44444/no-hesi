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
        [Tooltip("ECU traction control switch (only acts on a spec whose tractionControlSlip is above zero, i.e. ECU tier 3). The controller feeds the rear wheel's forward slip to the engine model every step.")] public bool tractionControl = true;
        [Tooltip("Accept the WheelieSystem's assist input shaping (rear brake added, throttle scaled) through ApplyAssistInput. The wheelie assist is input shaping only (design §7.8); there is no assist torque in the controller.")] public bool acceptAssistInput = true;

        [Header("Force multipliers")]
        [Tooltip("Scales the roll torque from the lean model (1 = Core default).")] public float rollTorqueMultiplier = 1f;
        [Tooltip("Scales the yaw-assist (tyre camber thrust) torque.")] public float yawAssistMultiplier = 1f;
        [Tooltip("Air density for the drag force (kg/m³).")] public float airDensity = 1.2f;
        [Tooltip("Height of the aerodynamic centre above the CoM (m); a positive value lifts the front slightly at speed.")] public float aeroCentreHeightOffsetM = 0.1f;
        [Tooltip("Apply rolling resistance (spec.rollingResistance x weight) while a wheel is on the ground.")] public bool rollingResistance = true;
        [Tooltip("Speed (m/s) below which rolling resistance fades out so the bike settles.")] public float rollingResistanceFadeMs = 0.5f;

        [Header("Driveline")]
        [Tooltip("While the clutch is locked, give the rear wheel the engine's inertia (spec.engineInertia x overall ratio²) on top of its own, so wheelspin and lock-up build at the rate a real driveline allows instead of within one physics step. A matching torque turns that inertia at the bike's own acceleration, so straight-line performance is unchanged. Untick if a gear change visibly disturbs the rear wheel in your Unity version (WheelCollider.mass is changed at run time).")] public bool reflectEngineInertia = true;
        [Tooltip("Seconds of smoothing on the bike's acceleration used for that matching torque.")] public float drivelineAccelSmoothingS = 0.05f;
        [Tooltip("Largest acceleration (m/s²) that matching torque follows; a collision spike is not riding.")] public float drivelineAccelLimit = 15f;

        [Header("Road and surface sampling")]
        [Tooltip("Physics steps between samples of the road under the bike (surface type, wetness, bridge flag). 1 = every step; 2 at 100 Hz is every 0.6 m at 108 km/h. One sample serves the tyres and the crosswind.")] [Range(1, 10)] public int roadSampleInterval = 2;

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

        [Header("Wheel contact guard (Unity 6)")]
        [Tooltip("Unity 6 can stop a WheelCollider from touching the road after its Rigidbody is edited (mass, kinematic, collision mode, ...); switching the wheels off and on brings them back. That is always done after a reset or a mass change; with this on, the wheels are also checked against the road while riding and revived if they ever miss it.")] public bool guardWheelContact = true;
        [Tooltip("Physics steps in a row a wheel must miss a road that is within its reach before it is revived.")] [Range(2, 50)] public int wheelGuardSteps = 5;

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
        [Tooltip("How the bike stops by itself after a run that ended without a crash (SetRideOver).")] public PullOverTuning pullOver = new PullOverTuning();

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
        readonly PullOverModel pullOverModel = new PullOverModel();

        // ---- state ----
        IRiderInputSource inputSource;
        RiderInput lastInput;
        MotorcycleTelemetry telemetry;
        Vector3 riderOffset;
        Vector3 builtCentreOfMass, centreOfMassLocal;
        bool wheelsNeedRefresh;
        int missedRoadSteps, wheelGuardPause, wheelRevivals, startReportSteps;
        bool riderOffsetExternal;
        float pitchTorqueBuffer;
        bool crashed;
        bool rideOver, lineHeld;
        float heldLineM;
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
        // road / weather sample, refreshed every roadSampleInterval steps
        int stepsToRoadSample;
        float surfaceWetness, localWeatherGrip = 1f;
        bool onBridge;
        Vector3 roadRight;
        bool hasRoadRight;
        bool onRoad;
        Vector3 roadForward;
        float roadCurvature, roadLateralM, roadHalfWidthM;
        // driveline
        float bareRearWheelMass = -1f, appliedReflectedInertia;
        float drivelineAccel;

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
        /// <summary>True once the run is over and the bike brings itself to a stop; the player's controls are ignored.</summary>
        public bool IsRideOver => rideOver;
        public float CurrentGripMultiplier => gripMultiplier;
        /// <summary>Combined centre of mass of bike and rider right now (local metres). Rigidbody.centerOfMass stays where the
        /// builder put it; the difference acts as a torque (WeightTransferModel.ShiftTorque).</summary>
        public Vector3 CentreOfMassLocal => centreOfMassLocal;
        /// <summary>How often the contact guard had to revive the wheels since the last reset (0 = never needed).</summary>
        public int WheelRevivals => wheelRevivals;
        /// <summary>Weather grip multiplier at the bike's own position (a tunnel deck is drier than the open road).</summary>
        public float LocalWeatherGripMultiplier => localWeatherGrip;
        /// <summary>Engine inertia currently added to the rear wheel (kg·m²; 0 while the clutch slips or the option is off).</summary>
        public float ReflectedEngineInertia => appliedReflectedInertia;
        /// <summary>The input consumed by the last physics step (raw, before the crash zeroing; the pull-over's own once the ride is over).</summary>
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
            wheelsNeedRefresh = true;                   // see RefreshWheels
        }

        /// <summary>Called by MotorcycleBuilder.Populate to hand over the created hierarchy.</summary>
        public void BindHierarchy(Rigidbody rb, WheelCollider front, WheelCollider rear, Transform rider, Transform head, Transform chase, WheelVisual frontVis, WheelVisual rearVis)
        {
            body = rb; frontWheel = front; rearWheel = rear;
            riderAnchor = rider; headAnchor = head; chaseAnchor = chase;
            frontVisual = frontVis; rearVisual = rearVis;
            builtCentreOfMass = centreOfMassLocal = rb.centerOfMass;
            wheelsNeedRefresh = true;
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
            engineModel = new EngineModel(spec, engine.ToSettings()) { Automatic = automaticGearbox, TractionControlEnabled = tractionControl };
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
            SetReflectedInertia(0f);                    // the spin-up works on the bare wheel
            drivelineAccel = 0f;
            wheelsNeedRefresh = true;                   // the body was just edited: see RefreshWheels
            missedRoadSteps = wheelGuardPause = wheelRevivals = 0;
            startReportSteps = StartReportSteps;
            centreOfMassLocal = builtCentreOfMass;
            stepsToRoadSample = 0;                      // sample the road under the new position on the next step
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
            SetRideOver(false);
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
                landingSpeedToShedMs += Vector3.Dot(Velocity, HeadingOf(cachedTransform)) * loss;
                landingShedTimeLeftS = Mathf.Max(Time.fixedDeltaTime, landingSpeedLossS);
            }
        }

        /// <summary>Takes this step's share of a landing's speed loss out of the bike (a real deceleration, so the telemetry
        /// and the weight transfer see it as one).</summary>
        void ShedLandingSpeed(Vector3 heading, float dt)
        {
            if (landingShedTimeLeftS <= 0f) { landingSpeedToShedMs = 0f; return; }
            float share = landingSpeedToShedMs * Mathf.Clamp01(dt / landingShedTimeLeftS);
            body.AddForceAtPosition(-heading * (share * body.mass / Mathf.Max(1e-4f, dt)), CentreOfMassWorld(), ForceMode.Force);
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

        /// <summary>Sets the tyres' warm-up state (0 = as spawned: 85 % grip, 1 = fully warm). ResetTo leaves them cold (design
        /// §6.6); a caller that wants the warm-tyre performance numbers, or a rolling start on warm tyres, calls this after it.</summary>
        public void SetTyreWarmup(float warmup01) { if (tireModel != null) tireModel.SetWarmup01(warmup01); }

        /// <summary>Horizontal direction the bike is travelling in: along the ground track of the wheel plane, so it does not
        /// tip up with the bike in a wheelie or roll with it in a corner. Speed and the odometer are measured along it.</summary>
        public static Vector3 HeadingOf(Transform t)
        {
            Vector3 heading = Vector3.Cross(t.right, Vector3.up);
            float m = heading.magnitude;
            if (m > 1e-3f) return heading / m;
            heading = Vector3.ProjectOnPlane(t.forward, Vector3.up);        // lying on its side: the axle points up
            m = heading.magnitude;
            return m > 1e-3f ? heading / m : t.forward;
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

        /// <summary>
        /// The run is over without a crash (true): the rider shuts the throttle, brakes to a stop and stays in the lane, because
        /// the player's keys and stick work the summary screen from now on. Every step still reads (and drops) the input source.
        /// Cleared by false and by ResetTo.
        /// </summary>
        public void SetRideOver(bool value)
        {
            rideOver = value;
            lineHeld = false;
        }

        /// <summary>This step's input of the PullOverModel, from the last telemetry and the last road sample.</summary>
        RiderInput PullOverInput()
        {
            pullOverModel.Config = pullOver.ToSettings();
            float speed = Mathf.Max(0f, telemetry.SpeedMs);
            if (onRoad)
            {
                if (!lineHeld) { heldLineM = roadLateralM; lineHeld = true; }
                float reach = Mathf.Max(0f, roadHalfWidthM - Mathf.Max(0f, pullOver.edgeMarginM));
                heldLineM = Mathf.Clamp(heldLineM, -reach, reach);
            }
            Vector3 heading = HeadingOf(cachedTransform);
            var ride = new PullOverModel.Input
            {
                SpeedMs = speed,
                LeanDeg = telemetry.LeanDeg,
                OnRoad = onRoad,
                RoadCurvature = roadCurvature,
                HeadingErrorRad = onRoad ? Mathf.Atan2(Vector3.Dot(heading, roadRight), Vector3.Dot(heading, roadForward)) : 0f,
                LineErrorM = roadLateralM - heldLineM,
                FullSteerLeanDeg = leanModel.TargetLeanDeg(1f, speed, 1f),
            };
            var o = pullOverModel.Ride(in ride, spec);
            // The model steers in lean commands: undo the expert mode's inverted bars, and balance by hand where that mode leaves it to the rider.
            o.Steer = o.Steer * leanModel.SteerMappingSign(speed)
                    + (1f - Mathf.Clamp01(lean.lowSpeedAssist)) * LeanModel.BalanceSteer(telemetry.LeanDeg, telemetry.LeanRateDegS, speed);
            return o.Clamped();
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
            engineModel.TractionControlEnabled = tractionControl;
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
            if (wheelsNeedRefresh) RefreshWheels();

            // ---- 1. Input ----
            if (inputSource == null) inputSource = GameServices.Input;
            RiderInput input = inputSource != null ? inputSource.Read().Clamped() : RiderInput.None;
            if (rideOver && !crashed) input = PullOverInput();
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
            // One road sample every few steps serves the tyres (surface type, local wetness) and the crosswind (bridge).
            if (--stepsToRoadSample <= 0)
            {
                SampleRoadAndWeather(cachedTransform.position);
                stepsToRoadSample = Mathf.Max(1, roadSampleInterval);
            }
            float wetness = surfaceWetness;
            float surfaceGrip = lastSurfaceTypeGrip;

            // ---- 3. Kinematics ----
            // Speed and accelerations are measured along the horizontal heading (the ground track of the wheel plane), not
            // along the body's forward axis, which tips up in a wheelie; the angular rates are the exact time derivatives
            // of the telemetry's lean, pitch and heading angles, so a yawing bike in a wheelie shows no phantom lean rate
            // and a leaned bike in a corner no phantom pitch rate.
            Vector3 forward = cachedTransform.forward;
            Vector3 right = cachedTransform.right;
            Vector3 up = cachedTransform.up;
            Vector3 heading = HeadingOf(cachedTransform);
            Vector3 lateral = Vector3.Cross(Vector3.up, heading);
            Vector3 velocity = body.GetPointVelocity(body.worldCenterOfMass);
            float speed = Vector3.Dot(velocity, heading);
            if (!hasPrevVelocity) { prevVelocity = velocity; hasPrevVelocity = true; }
            Vector3 accel = settling ? Vector3.zero : (velocity - prevVelocity) / dt;
            prevVelocity = velocity;
            float longAccel = Vector3.Dot(accel, heading);
            float latAccel = Vector3.Dot(accel, lateral);

            float leanDeg = Mathf.Atan2(-Vector3.Dot(Vector3.up, right), Vector3.Dot(Vector3.up, up)) * Mathf.Rad2Deg;
            float sinPitch = Mathf.Clamp(Vector3.Dot(forward, Vector3.up), -1f, 1f);
            float pitchDeg = Mathf.Asin(sinPitch) * Mathf.Rad2Deg;
            Vector3 w = body.angularVelocity;
            float cosPitchSq = 1f - sinPitch * sinPitch;
            // d(lean)/dt = w · (up·sinPitch − forward) / cos²(pitch); the plain −w·forward when the bike is level.
            float leanRate = (cosPitchSq > 1e-3f ? Vector3.Dot(w, Vector3.up * sinPitch - forward) / cosPitchSq : -Vector3.Dot(w, forward)) * Mathf.Rad2Deg;
            // d(pitch)/dt = w · (forward × up) / cos(pitch): the rate about the horizontal axis across the bike.
            Vector3 pitchAxis = Vector3.Cross(forward, Vector3.up);
            float cosPitch = pitchAxis.magnitude;
            float pitchRate = (cosPitch > 1e-3f ? Vector3.Dot(w, pitchAxis) / cosPitch : -Vector3.Dot(w, right)) * Mathf.Rad2Deg;
            // d(heading)/dt about the world vertical; the second term removes a pitch rotation about a leaned axle.
            float axleHorizontal = Mathf.Sqrt(Mathf.Max(0f, 1f - right.y * right.y));
            float yawRate = (Vector3.Dot(w, Vector3.up) - (axleHorizontal > 1e-3f ? right.y * Vector3.Dot(w, lateral) / axleHorizontal : 0f)) * Mathf.Rad2Deg;

            // ---- 4. Wheel contact ----
            frontGrounded = frontWheel.GetGroundHit(out frontHit);
            rearGrounded = rearWheel.GetGroundHit(out rearHit);
            bool anyGrounded = frontGrounded || rearGrounded;
            GuardWheelContact(up, speed);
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
                SpeedMs = speed,
                RiderWeight = control.RiderWeight,
                RiderOffset = new PhysicsVec3(riderOffset.x, riderOffset.y, riderOffset.z),
                LeanDeg = leanDeg,
                UseLateralShift = true,                             // the hang-off has one knob: lean.hangOffFraction
                LateralShiftM = leanOut.LateralComShiftM,
            });
            // The Rigidbody's own centerOfMass is left alone: editing a Rigidbody while riding can make Unity 6 drop the
            // wheels through the road. The torque below turns the bike exactly as a moved centre of mass would.
            centreOfMassLocal = new Vector3(weightOut.CenterOfMass.X, weightOut.CenterOfMass.Y, weightOut.CenterOfMass.Z);
            if (!crashed)
            {
                Vector3 shift = cachedTransform.TransformDirection(centreOfMassLocal - builtCentreOfMass);
                Vector3 g = Physics.gravity;
                var shiftTorque = WeightTransferModel.ShiftTorque(new PhysicsVec3(shift.x, shift.y, shift.z),
                    new PhysicsVec3(accel.x, accel.y, accel.z), new PhysicsVec3(g.x, g.y, g.z), body.mass);
                body.AddTorque(shiftTorque.X, shiftTorque.Y, shiftTorque.Z, ForceMode.Force);
            }

            // ---- 6. Tyres ----
            tireModel.Step(speed, dt);
            float frontLoad = frontGrounded ? frontHit.force : 0f;
            float rearLoad = rearGrounded ? rearHit.force : 0f;
            var gripF = tireModel.Evaluate(frontGrounded ? frontLoad : weightOut.StaticFrontN, tireModel.FrontReferenceLoadN, leanDeg, wetness, surfaceGrip, spec.frontTireStiffness, frontSlipF, frontSlipS);
            var gripR = tireModel.Evaluate(rearGrounded ? rearLoad : weightOut.StaticRearN, tireModel.RearReferenceLoadN, leanDeg, wetness, surfaceGrip, spec.rearTireStiffness, rearSlipF, rearSlipS);
            ApplyFriction(frontWheel, gripF);
            ApplyFriction(rearWheel, gripR);

            // ---- 7. Engine ----
            engineModel.RearSlip = gripR.ReferredForwardSlip;         // ECU traction control acts on the rear's forward slip, as a share of the tyre's peak
            engineModel.Step(control.Throttle, control.Clutch, control.ShiftUp, control.ShiftDown, rearRadS, rearGrounded, dt);
            float driveTorque = crashed ? 0f : engineModel.DriveTorqueNm;
            // With the clutch locked the engine turns with the wheel: the wheel gets the reflected engine inertia, so slip
            // builds at a driveline's pace, and the torque that turns that inertia at the bike's own acceleration, so no tyre
            // force is spent on it while the tyre grips and the straight-line numbers stay those of the spec.
            SetReflectedInertia(reflectEngineInertia && !crashed && !settling ? engineModel.ReflectedInertiaKgM2 : 0f);
            float accelBlend = drivelineAccelSmoothingS > 1e-4f ? 1f - Mathf.Exp(-dt / drivelineAccelSmoothingS) : 1f;
            float accelLimit = Mathf.Abs(drivelineAccelLimit);
            drivelineAccel += (Mathf.Clamp(longAccel, -accelLimit, accelLimit) - drivelineAccel) * accelBlend;
            float inertiaTorque = appliedReflectedInertia * drivelineAccel / Mathf.Max(0.05f, spec.wheelRadiusM);
            if (!settling) rearWheel.motorTorque = driveTorque + inertiaTorque;      // the spin-up owns motorTorque for its few steps

            // ---- 8. Brakes with ABS ----
            float frontAbs = absFront.Step(gripF.ReferredForwardSlip, speed, frontGrounded, spec.absStrength, dt);
            float rearAbs = absRear.Step(gripR.ReferredForwardSlip, speed, rearGrounded, spec.absStrength * abs.rearStrengthFraction, dt);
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
                GripMultiplier = localWeatherGrip,
                GripLeanLimitDeg = lean.limitLeanToGrip ? tireModel.HoldableLeanDeg(wetness, surfaceGrip, lean.gripLeanUtilisation) : 0f,
                RollInertiaKgM2 = body.inertiaTensor.z,          // roll axis; the tensor is explicit and axis-aligned (MotorcycleBuilder.ApplyInertia)
                Grounded = anyGrounded,
                FrontSlip = gripF.CombinedSlip,
                RearSlip = gripR.CombinedSlip,
                Dt = dt,
            });
            if (!crashed)
            {
                // Core: + = right. Unity: +Z torque rolls left, +Y torque yaws right. The roll torque acts about the bike's own
                // longitudinal axis; the yaw assist about the world vertical, the axis its yaw-rate error is measured about.
                body.AddRelativeTorque(0f, 0f, -leanOut.RollTorqueNm * rollTorqueMultiplier, ForceMode.Force);
                body.AddTorque(0f, leanOut.YawTorqueNm * yawAssistMultiplier, 0f, ForceMode.Force);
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
                body.AddForceAtPosition(lastDragForce, CentreOfMassWorld() + up * aeroCentreHeightOffsetM, ForceMode.Force);
            }
            else lastDragForce = Vector3.zero;
            lastLiftForce = Vector3.zero;
            if (aerodynamicLift && vMag > 0.1f && Mathf.Abs(spec.liftCoefficient) > 1e-6f)
            {
                // Design §6.8: a lift (+) or downforce (−, winglets) term at the front; it changes the front load, so it
                // steadies the front and makes wheelies harder at speed only through the real moment balance.
                float along = Vector3.Dot(airVelocity, forward);
                lastLiftForce = up * (0.5f * airDensity * spec.liftCoefficient * along * Mathf.Abs(along));
                Vector3 liftPoint = CentreOfMassWorld() + forward * (liftPointWheelbaseFraction * Mathf.Max(0.5f, spec.wheelbaseM) * (1f - Mathf.Clamp01(spec.cgRearFraction)));
                body.AddForceAtPosition(lastLiftForce, liftPoint, ForceMode.Force);
            }
            if (rollingResistance && anyGrounded)
            {
                float fade = Mathf.Clamp01(Mathf.Abs(speed) / Mathf.Max(0.05f, rollingResistanceFadeMs));
                float groundedFraction = (frontGrounded ? 0.5f : 0f) + (rearGrounded ? 0.5f : 0f);
                float rr = spec.rollingResistance * spec.TotalMassKg * MathUtil.Gravity * fade * groundedFraction;
                body.AddForceAtPosition(-heading * (Mathf.Sign(speed) * rr), CentreOfMassWorld(), ForceMode.Force);
            }

            if (!crashed && landingShedTimeLeftS > 0f) ShedLandingSpeed(heading, dt);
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
            telemetry.FrontWheelSpeedMs = Mathf.Abs(frontWheel.rpm) * Units.RpmToRadS * spec.wheelRadiusM;
            telemetry.SurfaceGrip = gripR.Mu;
            telemetry.Wetness = wetness;
            telemetry.WheelieActive = wheelieActive;
            telemetry.BalanceMarginDeg = wheelieMarginDeg;
            telemetry.BalancePointDeg = wheelieBalancePointDeg;
            telemetry.RiderWeight = control.RiderWeight;
            telemetry.SuspensionFront01 = Compression01(frontWheel, up);
            telemetry.SuspensionRear01 = Compression01(rearWheel, up);
            telemetry.EngineTorqueNm = engineModel.EngineTorqueNm;
            telemetry.DriveForceN = driveTorque / Mathf.Max(0.05f, spec.wheelRadiusM);       // the engine's drive, without the driveline feed-forward
            telemetry.LongitudinalAccel = longAccel;
            telemetry.LateralAccel = latAccel;
            telemetry.IsCrashed = crashed;
            telemetry.IsShifting = engineModel.IsShifting;
            telemetry.RevLimiterCut = engineModel.RevLimiterCut;
            telemetry.DistanceM = odometer;
            telemetry.AltitudeM = cachedTransform.position.y;

            TelemetryUpdated?.Invoke(telemetry);
        }

        /// <summary>World position of the combined centre of mass, rider shift included.</summary>
        Vector3 CentreOfMassWorld() => body.worldCenterOfMass + cachedTransform.TransformDirection(centreOfMassLocal - builtCentreOfMass);

        const int StartReportSteps = 100;       // one second of riding
        const float ProbeAboveM = 0.6f, ProbeMarginM = 0.03f;

        /// <summary>
        /// Switches both wheels off and on, which makes the engine set them up again. In Unity 6 editing the Rigidbody
        /// under a WheelCollider (mass, isKinematic, collision mode, child bodies) can leave the wheel without any contact with
        /// the road, so this runs before the first physics step after such an edit. The wheels come back at rest.
        /// </summary>
        void RefreshWheels()
        {
            wheelsNeedRefresh = false;
            frontWheel.enabled = false;
            rearWheel.enabled = false;
            frontWheel.enabled = true;
            rearWheel.enabled = true;
            MotorcycleBuilder.ConfigureSubsteps(rearWheel, build);
        }

        /// <summary>Revives the wheels when one of them has been missing a road within its reach for several steps, and
        /// writes one line about the start of the ride to the Console.</summary>
        void GuardWheelContact(Vector3 up, float speed)
        {
            if (startReportSteps > 0 && --startReportSteps == 0 && !crashed)
                Debug.Log($"[No Hesi] Bike check: front wheel on road {frontGrounded}, rear wheel on road {rearGrounded}, height {cachedTransform.position.y:0.00} m, speed {Units.MsToKmh(speed):0} km/h, wheels revived {wheelRevivals} times, Unity {Application.unityVersion}");
            if (!guardWheelContact || crashed) { missedRoadSteps = 0; return; }
            if (wheelGuardPause > 0) { wheelGuardPause--; return; }
            bool missed = (!frontGrounded && RoadWithinReach(frontWheel, up)) || (!rearGrounded && RoadWithinReach(rearWheel, up));
            missedRoadSteps = missed ? missedRoadSteps + 1 : 0;
            if (missedRoadSteps < Mathf.Max(2, wheelGuardSteps)) return;
            missedRoadSteps = 0;
            wheelGuardPause = 2 * Mathf.Max(2, wheelGuardSteps);
            wheelRevivals++;
            if (wheelRevivals <= 3)
                Debug.LogWarning($"[No Hesi] A wheel stopped touching the road (front {frontGrounded}, rear {rearGrounded}, height {cachedTransform.position.y:0.00} m); restarting the wheels.");
            wheelsNeedRefresh = true;
            if (spinUpWheelsOnReset && Mathf.Abs(speed) > 0.5f) spinUpStepsLeft = Mathf.Max(1, spinUpMaxSteps);
        }

        /// <summary>True when the road surface is clearly within the wheel's suspension reach (or above the wheel, once it has sunk).</summary>
        static bool RoadWithinReach(WheelCollider wheel, Vector3 up)
        {
            float reach = ProbeAboveM + wheel.radius + wheel.suspensionDistance - ProbeMarginM;
            return Physics.Raycast(wheel.transform.position + up * ProbeAboveM, -up, reach, Layers.Mask(Layers.Road), QueryTriggerInteraction.Ignore);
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

        /// <summary>Adds the engine's reflected inertia to the rear wheel (WheelCollider.mass only sets the wheel's moment of
        /// inertia, I = ½·m·r²). The mass is only touched when the inertia changes: a gear change or the clutch locking.</summary>
        void SetReflectedInertia(float inertiaKgM2)
        {
            if (rearWheel == null) return;
            if (bareRearWheelMass < 0f) bareRearWheelMass = rearWheel.mass;
            inertiaKgM2 = Mathf.Max(0f, inertiaKgM2);
            if (Mathf.Abs(inertiaKgM2 - appliedReflectedInertia) <= 0.01f * Mathf.Max(0.05f, appliedReflectedInertia) && (inertiaKgM2 > 0f) == (appliedReflectedInertia > 0f)) return;
            float r = Mathf.Max(0.05f, rearWheel.radius);
            rearWheel.mass = bareRearWheelMass + 2f * inertiaKgM2 / (r * r);
            appliedReflectedInertia = inertiaKgM2;
        }

        /// <summary>Reads the weather and takes ONE road sample: surface type and local wetness for the tyres, the bridge flag
        /// and the road's right vector for the crosswind. A road network that fills RoadSample.Surface (the real one does)
        /// is the local truth; otherwise the weather service is asked for the surface.</summary>
        void SampleRoadAndWeather(Vector3 position)
        {
            var weather = GameServices.Weather;
            var road = GameServices.Road;
            float weatherWetness = 0f;
            gripMultiplier = 1f;
            if (weather != null)
            {
                gripMultiplier = weather.GripMultiplier > 0f ? weather.GripMultiplier : 1f;
                weatherWetness = Mathf.Clamp01(weather.Wetness);
            }
            onBridge = false;
            hasRoadRight = false;
            onRoad = false;
            bool hasSurface = false;
            SurfaceState surface = default;
            if (road != null)
            {
                var sample = road.Sample(position);
                if (sample.Valid)
                {
                    onBridge = sample.OnBridge;
                    if (sample.Right.sqrMagnitude > 0.5f) { roadRight = sample.Right; hasRoadRight = true; }
                    if (hasRoadRight && sample.Forward.sqrMagnitude > 0.5f)
                    {
                        onRoad = true;
                        roadForward = sample.Forward;
                        roadCurvature = sample.Curvature;
                        roadLateralM = sample.LateralOffset;
                        roadHalfWidthM = 0.5f * Mathf.Max(1, sample.LaneCount) * sample.LaneWidth;
                    }
                    if (sample.Surface.GripMultiplier > 0f) { surface = sample.Surface; hasSurface = true; }
                }
            }
            if (!hasSurface && weather != null) { surface = weather.SurfaceAt(position); hasSurface = true; }
            if (hasSurface)
            {
                // The sample is the local truth: a tunnel deck is drier than the weather says, and the weather multiplier
                // inside its grip is the local one. Rain reaches the tyre once, through the wetness (TireModel.WetBlend),
                // so that multiplier is divided out and only the surface-type factor (paint, metal, ...) is handed on.
                surfaceWetness = Mathf.Clamp01(surface.Wetness);
                localWeatherGrip = TireModel.LocalWeatherGrip(gripMultiplier, weatherWetness, surfaceWetness);
                lastSurfaceTypeGrip = TireModel.SurfaceTypeGrip(surface.GripMultiplier, localWeatherGrip);
            }
            else
            {
                surfaceWetness = weatherWetness;
                localWeatherGrip = gripMultiplier;
                lastSurfaceTypeGrip = 1f;
            }
        }

        /// <summary>Crosswind for this step (world m/s): on bridges a slow noise drives strength and side; fades in and out.
        /// The bridge flag and the road's right vector come from the step's road sample.</summary>
        Vector3 UpdateCrosswind(float dt)
        {
            bool blowing = crosswind && crosswindMaxMs > 0f && onBridge;
            Vector3 lateral = hasRoadRight ? roadRight : cachedTransform.right;
            float fadeRate = dt / Mathf.Max(0.05f, crosswindFadeS);
            windBlend = Mathf.MoveTowards(windBlend, blowing ? 1f : 0f, fadeRate);
            if (windBlend <= 0f) { windMs = 0f; return Vector3.zero; }
            windNoiseTime += dt * Mathf.Max(0f, crosswindNoiseHz);
            // Two incommensurate sines: slow gusts that change side now and then, never a step.
            float noise = 0.6f * Mathf.Sin(windNoiseTime * 2f * Mathf.PI) + 0.4f * Mathf.Sin(windNoiseTime * 2f * Mathf.PI * 0.37f + 1.3f);
            windMs = crosswindMaxMs * Mathf.Clamp(noise, -1f, 1f);
            windDirection = lateral;
            return windDirection * (windMs * windBlend);
        }

        /// <summary>Writes a tyre-model result into a wheel's two friction curves.</summary>
        internal static void ApplyFriction(WheelCollider wheel, in WheelGrip grip)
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
            Vector3 com = body.worldCenterOfMass + body.transform.TransformDirection(centreOfMassLocal - builtCentreOfMass);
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
