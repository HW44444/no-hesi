using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Sits beside the MotorcycleController (added by the bootstrap; finds the controller itself). It listens to the
    /// bike's collisions through a BikeCollisionRelay (impulse per kg, closing speed into solid objects, impact
    /// angle, what was hit) and to the mounted rider's head/torso sensors (RiderRagdoll.MountedContact, design §8.2),
    /// feeds telemetry into the Core CrashDetector every physics step (over-lean low-side, fall, front washout, extreme
    /// lean, rear grip snap high-side, wheelie landing quality of design §7.6, loop-out fallback), applies the Hard/Slam
    /// landing effects through MotorcycleController.ApplyLanding and, on a release decision:
    ///   controller.SetCrashed(true) → severity from CrashSeverity (gear protection included) → ragdoll launched with
    ///   CrashSeverity.RagdollImpulseAgainst in the crash's level frame (horizontal heading, world up), relative to
    ///   whatever was struck → bike tumbles with BikeTumbleKick, slides on a higher-friction frame, loses the
    ///   rider's mass and locks its brakes after a delay → RunEvents.Crashed raised exactly once + a notification.
    /// A Crashed event raised by someone else (the WheelieSystem's loop-out) is processed the same way but not re-raised,
    /// and keeps the cause and severity that event carried (the raiser applies the gear protection: GearProtection01).
    /// A ResetTo on the controller (crashed → not crashed, or the odometer jumping back while riding) or
    /// RunEvents.RunStarted re-arms everything and re-mounts the rider.
    /// </summary>
    [DefaultExecutionOrder(60)]
    [DisallowMultipleComponent]
    public sealed class CrashSystem : MonoBehaviour
    {
        const string TextCollision = "Crashed!";
        const string TextLowSide = "Low-sided!";
        const string TextHighSide = "High-sided!";
        const string TextLoopOut = "Looped out!";
        const string TextFall = "Dropped the bike!";
        const string TextExtremeLean = "Lost the front!";
        const string TextSlam = "Slammed the landing!";
        const string TagEnvironment = "Environment";
        const string TagObject = "Object";
        const string TagNone = "";

        [Header("Detection")]
        public ReleaseTuning detection = new ReleaseTuning();
        [Tooltip("Treat a controller that somebody else flagged as crashed (SetCrashed without a Crashed event) as a crash and release the rider. The cause comes from the WheelieSystem's loop-out state or the detector's own decision for that step, else Fall.")] public bool adoptSilentCrashes = true;
        [Tooltip("With the front wheel in the air and the nose above this pitch (deg) a crash counts as 'during a wheelie' even when no WheelieSystem says so.")] public float wheeliePitchDeg = 15f;
        [Tooltip("Release the rider when the mounted ragdoll's head/torso sensors touch a solid object (design §8.2: e.g. the helmet clips a truck's mirror while the bike itself misses).")] public bool riderContactCrashes = true;

        [Header("Wheelie landings (design §7.6)")]
        public LandingTuning landing = new LandingTuning();
        [Tooltip("Raise a short RunEvents.Notification on a Slam landing.")] public bool notifySlamLandings = true;

        [Header("Severity")]
        public SeverityTuning severity = new SeverityTuning();
        [Tooltip("Reduce severity with the equipped gear's protection (Economy.GetProtection of the save).")] public bool protectionFromGear = true;

        [Header("Ragdoll")]
        public RagdollLaunchTuning launch = new RagdollLaunchTuning();
        [Tooltip("Create a RiderRagdoll in code when none is bound (the bootstrap may also create one and call SetRagdoll).")] public bool createRagdollIfMissing = true;
        [Tooltip("Looseness handed to the ragdoll at severity 1 (0 = stiff: the body parts get the ragdoll's stiffAngularDrag, 1 = limp: limpAngularDrag). Design §8.3: higher severity = looser.")] [Range(0f, 1f)] public float loosenessAtMaxSeverity = 0.9f;
        [Tooltip("Looseness at severity 0.")] [Range(0f, 1f)] public float loosenessAtMinSeverity = 0.2f;
        [Tooltip("The rider leaves with the velocity of the seat, not of the bike's centre of mass (a bike rotating under the rider carries them with it). This caps how far the two may differ (m/s), so one wild physics step cannot fire the rider off.")] public float seatVelocityLimitMs = 6f;

        [Header("Bike")]
        public BikeTumbleTuning tumble = new BikeTumbleTuning();

        [Header("Events")]
        [Tooltip("Raise RunEvents.Crashed for crashes this system detects (never for ones it merely processes).")] public bool raiseCrashedEvent = true;
        [Tooltip("Raise a short RunEvents.Notification with the cause.")] public bool notify = true;

        struct PendingCollision
        {
            public bool Valid;
            public float ImpulseNs;
            public float ImpulsePerKg;
            public float ClosingSpeedMs;
            public float AngleDeg;
            public bool Solid;
            public string Tag;
            /// <summary>World velocity of what was hit (zero for something static).</summary>
            public Vector3 ObstacleVelocity;
            /// <summary>The rider's body touched the object; the bike itself was not hit.</summary>
            public bool RiderOnly;
        }

        struct PendingRiderContact
        {
            public bool Valid;
            public float SpeedMs;
            public float AngleDeg;
            public string Tag;
            public Vector3 ObstacleVelocity;
        }

        // ---- wiring ----
        MotorcycleController controller;
        BikeCollisionRelay relay;
        RiderRagdoll ragdoll;
        BoxCollider frameCollider;
        readonly CrashDetector detector = new CrashDetector();

        // ---- state ----
        bool hasCrashed;
        bool raising;
        CrashInfo lastCrash;
        PendingCollision pending;
        PendingRiderContact riderContact;
        RiderRagdoll subscribedRagdoll;
        LandingQuality lastLandingQuality;
        Vector3 lastVelocity;
        float lastDistanceM;
        float brakeTimer;
        float protection;
        float originalStaticFriction, originalDynamicFriction;      // the builder's frame friction, captured in Resolve
        bool frictionCaptured;
        bool brakesLocked;

        // ---- public surface ----
        public MotorcycleController Controller => controller;
        public RiderRagdoll Ragdoll => ragdoll;
        public CrashDetector Detector => detector;
        public bool HasCrashed => hasCrashed;
        public CrashInfo LastCrash => lastCrash;
        /// <summary>Gear protection 0..1 used for the severity (refreshed at Start and at every crash).</summary>
        public float Protection01 => protection;
        /// <summary>True once the post-crash brake lock has engaged.</summary>
        public bool BrakesLocked => brakesLocked;
        /// <summary>Quality of the most recent judged wheelie landing (None until one happened; cleared by a reset).</summary>
        public LandingQuality LastLandingQuality => lastLandingQuality;
        /// <summary>Raised when a wheelie landing has been judged (twice for a landing the suspension upgrades after 0.1 s).</summary>
        public event Action<LandingQuality> LandingJudged;
        /// <summary>Protection 0..1 of the gear equipped in the save (0 without a save service). Systems that announce a crash
        /// of their own put it into the severity they raise: CrashSeverity.ApplyProtection(severity, GearProtection01()).</summary>
        public static float GearProtection01()
        {
            var save = GameServices.Save;
            return save != null ? Economy.GetProtection(save.Data) : 0f;
        }
        /// <summary>Mid-point of the bike's centre of mass and the rider's pelvis (the bike alone before a ragdoll exists).</summary>
        public Vector3 CrashCameraFocus
        {
            get
            {
                Vector3 bike = controller != null && controller.Body != null ? controller.Body.worldCenterOfMass : (controller != null ? controller.transform.position : transform.position);
                if (ragdoll == null || ragdoll.Pelvis == null) return bike;
                return (bike + ragdoll.Pelvis.worldCenterOfMass) * 0.5f;
            }
        }

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            controller = GetComponent<MotorcycleController>();
            if (controller == null) controller = GetComponentInParent<MotorcycleController>();
            GameServices.Register<CrashSystem>(this);
        }

        void Start()
        {
            Resolve();
            RefreshProtection();
        }

        void OnEnable()
        {
            RunEvents.Crashed += OnCrashed;
            RunEvents.RunStarted += OnRunStarted;
        }

        void OnDisable()
        {
            RunEvents.Crashed -= OnCrashed;
            RunEvents.RunStarted -= OnRunStarted;
        }

        void OnDestroy()
        {
            if (relay != null) { relay.Entered -= OnBikeCollision; }
            SubscribeRagdoll(null);
            if (ReferenceEquals(GameServices.Get<CrashSystem>(), this)) GameServices.Unregister<CrashSystem>();
        }

        /// <summary>Binds a controller explicitly (otherwise the one on this GameObject or GameServices.Player is used).</summary>
        public void Bind(MotorcycleController target)
        {
            if (relay != null) relay.Entered -= OnBikeCollision;
            relay = null;
            controller = target;
            frameCollider = null;
            frictionCaptured = false;
            Resolve();
            if (ragdoll != null) { ragdoll.Bind(controller); ragdoll.Mount(); }
        }

        /// <summary>Hands over a ragdoll built elsewhere (bound and mounted here).</summary>
        public void SetRagdoll(RiderRagdoll r)
        {
            ragdoll = r;
            SubscribeRagdoll(ragdoll);
            if (ragdoll != null && controller != null) { ragdoll.Bind(controller); ragdoll.Mount(); }
        }

        void SubscribeRagdoll(RiderRagdoll r)
        {
            if (ReferenceEquals(subscribedRagdoll, r)) return;
            if (subscribedRagdoll != null) subscribedRagdoll.MountedContact -= OnRiderContact;
            subscribedRagdoll = r;
            if (subscribedRagdoll != null) subscribedRagdoll.MountedContact += OnRiderContact;
        }

        bool Resolve()
        {
            if (controller == null)
            {
                controller = GameServices.Player as MotorcycleController;
                if (controller == null) return false;
            }
            if (controller.Body == null) return false;
            if (relay == null)
            {
                relay = controller.GetComponent<BikeCollisionRelay>();
                if (relay == null) relay = controller.gameObject.AddComponent<BikeCollisionRelay>();
                relay.Entered += OnBikeCollision;
            }
            if (frameCollider == null) frameCollider = controller.GetComponent<BoxCollider>();
            if (!frictionCaptured && frameCollider != null)
            {
                var m = frameCollider.material;
                if (m != null) { originalStaticFriction = m.staticFriction; originalDynamicFriction = m.dynamicFriction; }
                else originalStaticFriction = originalDynamicFriction = controller.BuildSettings != null ? controller.BuildSettings.frameFriction : tumble.crashFriction;
                frictionCaptured = true;
            }
            if (ragdoll == null)
            {
                ragdoll = controller.GetComponentInChildren<RiderRagdoll>(true);
                if (ragdoll == null) ragdoll = GameServices.Get<RiderRagdoll>();     // built by the bootstrap elsewhere
                if (ragdoll == null && createRagdollIfMissing)
                {
                    var go = new GameObject("RiderRagdoll");
                    go.layer = Layers.Rider;
                    go.transform.SetParent(controller.RiderAnchor != null ? controller.RiderAnchor : controller.transform, false);
                    ragdoll = go.AddComponent<RiderRagdoll>();
                    ragdoll.autoMount = false;
                }
                if (ragdoll != null) { ragdoll.Bind(controller); ragdoll.Mount(); }
            }
            SubscribeRagdoll(ragdoll);
            return true;
        }

        void RefreshProtection()
        {
            protection = protectionFromGear ? GearProtection01() : 0f;
        }

        // ------------------------------------------------------------------ events

        void OnRunStarted() => ResetState();

        void OnCrashed(CrashInfo info)
        {
            if (raising || hasCrashed) return;        // our own raise, or already handled
            if (!Resolve()) return;
            var t = controller.Telemetry;
            var p = new PendingCollision
            {
                Valid = info.ImpulseNs > 0f,
                ImpulseNs = info.ImpulseNs,
                ImpulsePerKg = info.ImpulseNs / Mathf.Max(1f, controller.Body.mass),
                AngleDeg = info.ImpactAngleDeg,
                Tag = info.ObjectTag ?? TagNone,
            };
            float speed = Mathf.Abs(info.SpeedMs) > 0.01f ? info.SpeedMs : t.SpeedMs;
            // The event already told everyone how bad it was: the ragdoll, the tumble and LastCrash use the same number.
            Crash(info.Cause, in p, in t, speed, info.WasWheelie || info.Cause == CrashCause.LoopOut, false, info.Severity);
        }

        /// <summary>The mounted rider's head or torso sensor touched something solid (raised by the RiderRagdoll with the
        /// surface normal of the sweep's hit; zero when none is known).</summary>
        void OnRiderContact(Collider other, RiderRagdoll.Part part, Vector3 normal)
        {
            if (!riderContactCrashes || hasCrashed || other == null || controller == null || controller.Body == null) return;
            Vector3 partPos = ragdoll != null && ragdoll.GetBone(part) != null ? ragdoll.GetBone(part).position : controller.Body.worldCenterOfMass;
            Vector3 otherVelocity = ObstacleVelocity(other, partPos);
            Vector3 rel = controller.Velocity - otherVelocity;
            float speed = rel.magnitude;
            if (riderContact.Valid && speed <= riderContact.SpeedMs) return;
            riderContact.Valid = true;
            riderContact.SpeedMs = speed;
            // 0 = straight into the surface, 90 = brushing along it (a barrier or tunnel wall touched with the shoulder).
            // Without a normal (the sensor already overlapped the object) the contact counts as head-on.
            riderContact.AngleDeg = ImpactAngleDeg(rel, normal);
            riderContact.Tag = TagFor(other.gameObject.layer);
            riderContact.ObstacleVelocity = otherVelocity;
        }

        void OnBikeCollision(Collision c)
        {
            if (hasCrashed || controller == null || controller.Body == null) return;
            if (c.contactCount == 0) return;
            float mass = Mathf.Max(1f, controller.Body.mass);
            float impulse = c.impulse.magnitude;
            float perKg = impulse / mass;
            var contact = c.GetContact(0);
            Vector3 n = contact.normal;
            Vector3 rel = c.relativeVelocity;
            float closing = Mathf.Abs(Vector3.Dot(rel, n));
            float angle = ImpactAngleDeg(rel, n);
            int layer = c.collider.gameObject.layer;
            bool solid = layer == Layers.Traffic || layer == Layers.Police || layer == Layers.Environment;
            float score = perKg + (solid ? closing : 0f);
            float pendingScore = pending.ImpulsePerKg + (pending.Solid ? pending.ClosingSpeedMs : 0f);
            if (!pending.Valid || score > pendingScore)
            {
                pending.Valid = true;
                pending.ImpulseNs = impulse;
                pending.ImpulsePerKg = perKg;
                pending.ClosingSpeedMs = closing;
                pending.AngleDeg = angle;
                pending.Solid = solid;
                pending.Tag = TagFor(layer);
                pending.ObstacleVelocity = ObstacleVelocity(c.collider, contact.point);
                pending.RiderOnly = false;
            }
        }

        /// <summary>Angle (deg) between a relative velocity and the surface it meets: 0 = straight into it, 90 = along it.
        /// 0 when the speed is too small to have a direction or no normal is known.</summary>
        static float ImpactAngleDeg(Vector3 relativeVelocity, Vector3 normal)
        {
            float speed = relativeVelocity.magnitude, n = normal.magnitude;
            if (speed <= 0.5f || n < 1e-4f) return 0f;
            return Mathf.Acos(Mathf.Clamp01(Mathf.Abs(Vector3.Dot(relativeVelocity, normal)) / (speed * n))) * Mathf.Rad2Deg;
        }

        /// <summary>World velocity of whatever was touched, at 'point': zero for something static. Traffic and police cars
        /// are kinematic bodies moved with MovePosition; should the engine report no velocity for one, its own component is
        /// asked. Only called on a contact, never per step.</summary>
        static Vector3 ObstacleVelocity(Collider other, Vector3 point)
        {
            Rigidbody rb = other != null ? other.attachedRigidbody : null;
            if (rb == null) return Vector3.zero;
            Vector3 v = rb.GetPointVelocity(point);
            if (rb.isKinematic && v.sqrMagnitude < 0.01f)
            {
                if (rb.TryGetComponent(out Traffic.TrafficVehicle traffic)) return traffic.Velocity;
                if (rb.TryGetComponent(out Police.PoliceVehicle police)) return police.Velocity;
            }
            return v;
        }

        static string TagFor(int layer)
        {
            switch (layer)
            {
                case Layers.Traffic: return Tags.Traffic;
                case Layers.Police: return Tags.Police;
                case Layers.Environment: return TagEnvironment;
                case Layers.Road: return Tags.Road;
                case Layers.Bike: return Tags.Player;
                case Layers.Rider: return Tags.Rider;
                default: return TagObject;
            }
        }

        // ------------------------------------------------------------------ physics step

        void FixedUpdate()
        {
            if (!Resolve()) return;
            float dt = Time.fixedDeltaTime;
            var t = controller.Telemetry;

            if (hasCrashed)
            {
                if (!controller.IsCrashed) { ResetState(); lastDistanceM = t.DistanceM; return; }   // ResetTo cleared the flag: respawn
                PostCrashStep(dt);
                pending = default;
                return;
            }

            // A ResetTo while riding (ResetTo zeroes the odometer): the landing judge still holds the airborne time of a
            // wheelie at the old place, the slip timers and the pending contact belong there too. None of it may be
            // judged against the pose the bike was teleported into.
            if (t.DistanceM + ResetDistanceDropM < lastDistanceM) ResetState();
            lastDistanceM = t.DistanceM;

            var cfg = detection.ToSettings();
            cfg.Landing = landing.ToSettings();
            detector.Config = cfg;
            var rc = riderContact;
            riderContact = default;
            var input = new CrashDetector.Input
            {
                SpeedMs = t.SpeedMs,
                LeanDeg = t.LeanDeg,
                PitchDeg = t.PitchDeg,
                FrontGrounded = t.FrontGrounded,
                RearGrounded = t.RearGrounded,
                FrontSlip = t.FrontSlip,
                RearSlip = t.RearSlip,
                PitchRateDegS = t.PitchRateDegS,
                SteerDeg = t.SteerDeg,
                SuspensionFront01 = t.SuspensionFront01,
                ImpulsePerKg = pending.Valid ? pending.ImpulsePerKg : 0f,
                ClosingSpeedMs = pending.Valid ? pending.ClosingSpeedMs : 0f,
                HitSolidObject = pending.Valid && pending.Solid,
                RiderContact = rc.Valid,
                RiderContactSpeedMs = rc.Valid ? rc.SpeedMs : 0f,
            };
            var kind = detector.Step(in input, controller.Spec != null ? controller.Spec.maxLeanDeg : 58f, dt);
            var p = pending;
            pending = default;
            bool wheelie = t.WheelieActive || (!t.FrontGrounded && t.PitchDeg > wheeliePitchDeg);

            if (adoptSilentCrashes && controller.IsCrashed)
            {
                // Somebody called SetCrashed(true) without an event (e.g. a wheelie system with its event disabled). The
                // cause is what that system or the detector says it was, never a bare pitch test.
                var wheelieSystem = GameServices.Get<WheelieSystem>();
                CrashCause cause = CrashCause.Fall;
                if (wheelieSystem != null && wheelieSystem.LoopOutRaised) { cause = CrashCause.LoopOut; wheelie = true; }
                else if (kind != ReleaseKind.None) cause = CrashSeverity.ToCrashCause(kind);
                Crash(cause, in p, in t, t.SpeedMs, wheelie, true);
                return;
            }

            if (kind != ReleaseKind.None)
            {
                if (kind == ReleaseKind.Collision && rc.Valid && !IsBikeCollision(in p, in cfg.Thresholds))
                {
                    // The rider's body, not the frame, hit the object: no impulse on the bike, the contact describes the crash.
                    p = new PendingCollision { Valid = true, ClosingSpeedMs = rc.SpeedMs, AngleDeg = rc.AngleDeg, Solid = true, Tag = rc.Tag, ObstacleVelocity = rc.ObstacleVelocity, RiderOnly = true };
                }
                // The speed the bike had before the wall took it (along its heading, like the telemetry's own speed).
                float speed = t.SpeedMs;
                if (kind == ReleaseKind.Collision)
                {
                    float before = Vector3.Dot(lastVelocity, MotorcycleController.HeadingOf(controller.transform));
                    if (Mathf.Abs(before) > Mathf.Abs(speed)) speed = before;
                }
                Crash(CrashSeverity.ToCrashCause(kind), in p, in t, speed, wheelie || detector.LastInputs.LandingWashout, true);
                return;
            }

            // A judged landing that is not a crash: the bars shake and the bike loses speed (design §7.6).
            var verdict = detector.LastLanding;
            if (verdict.Quality != LandingQuality.None)
            {
                lastLandingQuality = verdict.Quality;
                if (verdict.Quality > LandingQuality.Clean) controller.ApplyLanding(verdict.JitterS, verdict.SpeedLossFraction);
                if (verdict.Quality == LandingQuality.Slam && notifySlamLandings) RunEvents.RaiseNotification(TextSlam);
                LandingJudged?.Invoke(verdict.Quality);
            }
            lastVelocity = controller.Velocity;
        }

        /// <summary>The odometer dropping by more than this (m) between two steps is a ResetTo, not riding.</summary>
        const float ResetDistanceDropM = 0.5f;

        static bool IsBikeCollision(in PendingCollision p, in ReleaseThresholds t)
            => p.Valid && (p.ImpulsePerKg > t.CollisionImpulsePerKg || (p.Solid && p.ClosingSpeedMs > t.CollisionClosingSpeedMs));

        void PostCrashStep(float dt)
        {
            brakeTimer += dt;
            var front = controller.FrontWheel;
            var rear = controller.RearWheel;
            if (rear != null) rear.motorTorque = 0f;
            if (brakeTimer >= tumble.brakeDelayS)
            {
                brakesLocked = true;
                if (front != null) front.brakeTorque = tumble.crashBrakeTorqueNm;
                if (rear != null) rear.brakeTorque = tumble.crashBrakeTorqueNm;
            }
        }

        // ------------------------------------------------------------------ the crash

        /// <summary>'externalSeverity' above 0 is the severity an outside Crashed event already announced; it is kept
        /// (clamped) instead of being recomputed, so the ragdoll, the tumble and LastCrash agree with that event.</summary>
        void Crash(CrashCause cause, in PendingCollision p, in MotorcycleTelemetry t, float speedMs, bool wasWheelie, bool raiseEvent, float externalSeverity = 0f)
        {
            hasCrashed = true;
            brakeTimer = 0f;
            brakesLocked = false;
            RefreshProtection();

            float sev = externalSeverity > 0f
                ? Mathf.Clamp01(externalSeverity)
                : CrashSeverity.Severity01(cause, speedMs, p.ImpulsePerKg, p.AngleDeg, t.LeanDeg, wasWheelie, protection, severity.ToSettings());
            lastCrash = new CrashInfo
            {
                Cause = cause,
                SpeedMs = speedMs,
                ImpulseNs = p.ImpulseNs,
                ImpactAngleDeg = p.AngleDeg,
                LeanDeg = t.LeanDeg,
                PitchDeg = t.PitchDeg,
                WasWheelie = wasWheelie,
                Severity = sev,
                ObjectTag = p.Tag ?? TagNone,
            };

            // Read before SetCrashed and the tumble kick change anything: what the rider is carried along with.
            Vector3 riderVelocity = RiderVelocityBeforeCrash(cause);
            controller.SetCrashed(true);

            // The launch is built in the crash's level frame (horizontal heading, world up, horizontal right), never from
            // the bike's own pitched and rolled axes: in a loop-out the bike's −forward points into the road, in a low-side
            // its right does. Momentum is lost relative to what was struck (p.ObstacleVelocity; zero for anything static).
            // RagdollImpulse returns a true Unity world-space angular velocity (left-handed: +forward rolls left), so it goes
            // to the ragdoll unchanged; the bike kick below is in Core's scalar signs and is converted here.
            Transform bt = controller.transform;
            CrashSeverity.LevelFrame(ToCore(bt.forward), ToCore(bt.right), ToCore(Vector3.up), out PhysicsVec3 forward, out PhysicsVec3 right);
            var l = CrashSeverity.RagdollImpulseAgainst(sev, ToCore(riderVelocity), ToCore(p.ObstacleVelocity), forward, ToCore(Vector3.up), right, t.LeanDeg, cause, launch.ToSettings());
            if (ragdoll != null)
            {
                ragdoll.jointLooseness = Mathf.Lerp(loosenessAtMinSeverity, loosenessAtMaxSeverity, sev);
                ragdoll.Release(ToUnity(l.Velocity), ToUnity(l.AngularVelocity));
            }

            // Make the bike tumble: an angular velocity change about the level frame's axes (Core: + nose up / + roll right /
            // + yaw right; Unity, left-handed: nose up is − about right, a roll to the right is − about forward). A collision
            // kicks the bike only as far as the bike itself was hit head-on: not at all when the rider's body clipped
            // something and the frame was never touched (the riderless bike carries on and falls over by itself).
            float frontal = p.RiderOnly ? 0f : Mathf.Abs(Mathf.Cos(p.AngleDeg * Mathf.Deg2Rad));
            var kick = CrashSeverity.BikeTumbleKick(cause, sev, t.LeanDeg, frontal, tumble.ToSettings());
            var body = controller.Body;
            body.AddTorque(ToUnity(right) * -kick.PitchRadS + Vector3.up * kick.YawRadS + ToUnity(forward) * -kick.RollRadS, ForceMode.VelocityChange);
            SetFrameFriction(tumble.crashFriction, tumble.crashFriction);
            // Through the controller so the explicit inertia tensor is rescaled with the mass.
            if (tumble.dropRiderMass && controller.Spec != null) controller.SetBodyMass(Mathf.Max(1f, controller.Spec.massKg));

            if (raiseEvent && raiseCrashedEvent)
            {
                raising = true;
                RunEvents.RaiseCrashed(lastCrash);
                raising = false;
            }
            if (notify) RunEvents.RaiseNotification(CauseText(cause));
        }

        static string CauseText(CrashCause cause)
        {
            switch (cause)
            {
                case CrashCause.LowSide: return TextLowSide;
                case CrashCause.HighSide: return TextHighSide;
                case CrashCause.LoopOut: return TextLoopOut;
                case CrashCause.Fall: return TextFall;
                case CrashCause.ExtremeLean: return TextExtremeLean;
                default: return TextCollision;
            }
        }

        void SetFrameFriction(float staticFriction, float dynamicFriction)
        {
            if (frameCollider == null) return;
            var m = frameCollider.material;
            if (m == null) return;
            m.staticFriction = staticFriction;
            m.dynamicFriction = dynamicFriction;
        }

        /// <summary>The velocity the rider leaves with. In a collision it is the bike's velocity from before the impact (the
        /// contact has already taken part of it); otherwise it is the velocity of the seat under the rider, which differs
        /// from the centre of mass's when the bike is rotating (pitching over in a loop-out, snapping upright in a
        /// high-side), limited to seatVelocityLimitMs of difference.</summary>
        Vector3 RiderVelocityBeforeCrash(CrashCause cause)
        {
            if (cause == CrashCause.Collision && lastVelocity.sqrMagnitude > 0.01f) return lastVelocity;
            Vector3 centre = controller.Velocity;
            Vector3 seat = ragdoll != null && ragdoll.Pelvis != null ? ragdoll.Pelvis.transform.position
                : controller.RiderAnchor != null ? controller.RiderAnchor.position : controller.Body.worldCenterOfMass;
            Vector3 carried = controller.Body.GetPointVelocity(seat) - centre;
            return centre + Vector3.ClampMagnitude(carried, Mathf.Max(0f, seatVelocityLimitMs));
        }

        static PhysicsVec3 ToCore(Vector3 v) => new PhysicsVec3(v.x, v.y, v.z);
        static Vector3 ToUnity(PhysicsVec3 v) => new Vector3(v.X, v.Y, v.Z);

        /// <summary>Re-arms the detector, restores the bike's friction, mass and brakes and re-mounts the rider.</summary>
        public void ResetState()
        {
            hasCrashed = false;
            brakeTimer = 0f;
            brakesLocked = false;
            pending = default;
            riderContact = default;
            lastLandingQuality = LandingQuality.None;
            lastVelocity = Vector3.zero;
            lastDistanceM = 0f;
            detector.Reset();
            if (controller != null && controller.Body != null)
            {
                SetFrameFriction(originalStaticFriction, originalDynamicFriction);
                if (controller.Spec != null) controller.SetBodyMass(controller.Spec.TotalMassKg);
                if (controller.FrontWheel != null) controller.FrontWheel.brakeTorque = 0f;
                if (controller.RearWheel != null) controller.RearWheel.brakeTorque = 0f;
            }
            if (ragdoll != null) ragdoll.Mount();
        }
    }
}
