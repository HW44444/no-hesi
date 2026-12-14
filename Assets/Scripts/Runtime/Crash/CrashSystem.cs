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
    ///   CrashSeverity.RagdollImpulse → bike tumbles with BikeTumbleKick, slides on a higher-friction frame, loses the
    ///   rider's mass and locks its brakes after a delay → RunEvents.Crashed raised exactly once + a notification.
    /// A Crashed event raised by someone else (the WheelieSystem's loop-out) is processed the same way but not re-raised,
    /// and keeps the cause and severity that event carried.
    /// A ResetTo on the controller (crashed → not crashed) or RunEvents.RunStarted re-arms everything and re-mounts the rider.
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
        [Tooltip("Joint looseness handed to the ragdoll at severity 1 (0 = stiff, 1 = limp).")] [Range(0f, 1f)] public float loosenessAtMaxSeverity = 0.9f;
        [Tooltip("Joint looseness at severity 0.")] [Range(0f, 1f)] public float loosenessAtMinSeverity = 0.2f;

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
        }

        struct PendingRiderContact
        {
            public bool Valid;
            public float SpeedMs;
            public float AngleDeg;
            public string Tag;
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
        float brakeTimer;
        float protection;
        float originalStaticFriction = 0.15f, originalDynamicFriction = 0.15f;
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
            protection = 0f;
            if (!protectionFromGear) return;
            var save = GameServices.Save;
            if (save != null) protection = Economy.GetProtection(save.Data);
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

        /// <summary>The mounted rider's head or torso sensor touched something solid (raised by the RiderRagdoll).</summary>
        void OnRiderContact(Collider other, RiderRagdoll.Part part)
        {
            if (!riderContactCrashes || hasCrashed || other == null || controller == null || controller.Body == null) return;
            Vector3 partPos = ragdoll != null && ragdoll.GetBody(part) != null ? ragdoll.GetBody(part).worldCenterOfMass : controller.Body.worldCenterOfMass;
            Vector3 otherVelocity = other.attachedRigidbody != null ? other.attachedRigidbody.GetPointVelocity(partPos) : Vector3.zero;
            Vector3 rel = controller.Velocity - otherVelocity;
            float speed = rel.magnitude;
            // Impact angle from where the object is: 0 = riding straight into it, 90 = brushing past it.
            Vector3 toObject = other.bounds.ClosestPoint(partPos) - partPos;
            float angle = 0f;
            if (speed > 0.5f && toObject.sqrMagnitude > 1e-6f)
                angle = Mathf.Min(90f, Vector3.Angle(rel, toObject));
            if (riderContact.Valid && speed <= riderContact.SpeedMs) return;
            riderContact.Valid = true;
            riderContact.SpeedMs = speed;
            riderContact.AngleDeg = angle;
            riderContact.Tag = TagFor(other.gameObject.layer);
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
            float relMag = rel.magnitude;
            float angle = relMag > 0.5f ? Mathf.Acos(Mathf.Clamp01(Mathf.Abs(Vector3.Dot(rel, n)) / relMag)) * Mathf.Rad2Deg : 0f;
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
            }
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
                if (!controller.IsCrashed) { ResetState(); return; }   // ResetTo cleared the flag: respawn
                PostCrashStep(dt);
                pending = default;
                return;
            }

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
                    p = new PendingCollision { Valid = true, ClosingSpeedMs = rc.SpeedMs, AngleDeg = rc.AngleDeg, Solid = true, Tag = rc.Tag };
                }
                float speed = kind == ReleaseKind.Collision ? Vector3.Dot(lastVelocity, controller.transform.forward) : t.SpeedMs;
                if (kind == ReleaseKind.Collision && Mathf.Abs(speed) < Mathf.Abs(t.SpeedMs)) speed = t.SpeedMs;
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
                : CrashSeverity.Severity01(speedMs, p.ImpulsePerKg, p.AngleDeg, t.LeanDeg, wasWheelie, protection, severity.ToSettings());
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

            controller.SetCrashed(true);

            // Launch the rider from the velocity the bike had before the impact (the collision has already killed part of it).
            // RagdollImpulse returns a true Unity world-space angular velocity (left-handed: +forward rolls left), so it goes
            // to the ragdoll unchanged; the bike kick below is in Core's scalar signs and is converted here.
            Vector3 preVelocity = cause == CrashCause.Collision && lastVelocity.sqrMagnitude > 0.01f ? lastVelocity : controller.Velocity;
            Transform bt = controller.transform;
            var l = CrashSeverity.RagdollImpulse(sev, ToCore(preVelocity), ToCore(bt.forward), ToCore(bt.up), ToCore(bt.right), t.LeanDeg, cause, launch.ToSettings());
            if (ragdoll != null)
            {
                ragdoll.jointLooseness = Mathf.Lerp(loosenessAtMinSeverity, loosenessAtMaxSeverity, sev);
                ragdoll.Release(new Vector3(l.Velocity.X, l.Velocity.Y, l.Velocity.Z), new Vector3(l.AngularVelocity.X, l.AngularVelocity.Y, l.AngularVelocity.Z));
            }

            // Make the bike tumble: angular velocity change in the bike's frame (Core: + nose up / + right; Unity: -X / -Z).
            var kick = CrashSeverity.BikeTumbleKick(cause, sev, t.LeanDeg, tumble.ToSettings());
            var body = controller.Body;
            body.AddRelativeTorque(new Vector3(-kick.PitchRadS, kick.YawRadS, -kick.RollRadS), ForceMode.VelocityChange);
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

        static PhysicsVec3 ToCore(Vector3 v) => new PhysicsVec3(v.x, v.y, v.z);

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
