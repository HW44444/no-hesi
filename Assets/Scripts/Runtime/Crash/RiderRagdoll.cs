using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Procedural humanoid ragdoll for the rider: 11 Rigidbodies (pelvis, torso, head, upper/lower arms, upper/lower
    /// legs) with capsule/sphere colliders on layer Rider, CharacterJoints with limits, a leather-like physic material
    /// and gear colours from the save. While riding the bones are kinematic, parented under the bike's RiderAnchor and
    /// posed every frame from the RiderPoseModel (torso over the tank or tucked with the rider weight input, hang-off
    /// into the lean, head level and looking ahead) with the hands on the bars and the feet on the pegs through the
    /// analytic TwoBoneIk. While mounted the head and torso act as contact sensors: every physics step their volumes are
    /// swept from where they were to where they are (so nothing thin is skipped at 300 km/h) and touching a solid
    /// object (design §8.2, e.g. the helmet clips a truck's mirror) raises MountedContact for the CrashSystem.
    /// Release() detaches the hierarchy, makes everything dynamic and launches it; joints whose mounted pose lies
    /// outside their anatomical twist limits or swing cone (the tucked spine, the neck holding the head level in a
    /// lean, the splayed hips) start with limits that contain the pose and are closed down to the anatomical range
    /// at a bounded rate, so the release never snaps the body into shape. Body parts collide with each other and with
    /// the bike once released, except for pairs that overlap in the release pose, which stay ignored until they have
    /// come apart. The severity-driven looseness sets each part's angular damping (a stiff body resists being flung
    /// about, a limp one does not).
    /// Camera and audio find the bodies by layer; the head bone is named "Head".
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(80)]
    public sealed class RiderRagdoll : MonoBehaviour
    {
        public enum Part { Pelvis, Torso, Head, UpperArmL, LowerArmL, UpperArmR, LowerArmR, UpperLegL, LowerLegL, UpperLegR, LowerLegR }
        public const int PartCount = 11;

        [Header("Body")]
        [Tooltip("Rider mass (kg) when no bike spec is available; otherwise spec.riderMassKg is used.")] public float fallbackMassKg = 75f;
        [Tooltip("Overall size multiplier of the body (1 = 1.78 m rider).")] public float bodyScale = 1f;
        [Tooltip("Mass fraction of the head (Dempster segment data; the fractions are normalised so the parts sum to the rider mass).")] public float headMassFraction = 0.081f;
        [Tooltip("Mass fraction of the pelvis.")] public float pelvisMassFraction = 0.14f;
        [Tooltip("Mass fraction of the torso.")] public float torsoMassFraction = 0.357f;
        [Tooltip("Mass fraction of one upper arm.")] public float upperArmMassFraction = 0.028f;
        [Tooltip("Mass fraction of one forearm including the hand.")] public float lowerArmMassFraction = 0.022f;
        [Tooltip("Mass fraction of one thigh.")] public float upperLegMassFraction = 0.10f;
        [Tooltip("Mass fraction of one shank including the foot.")] public float lowerLegMassFraction = 0.061f;

        [Header("Dimensions (m, before bodyScale)")]
        [Tooltip("Pelvis capsule radius.")] public float pelvisRadius = 0.12f;
        [Tooltip("Pelvis capsule total width (hip to hip).")] public float pelvisWidth = 0.30f;
        [Tooltip("Height of the torso bone origin above the pelvis origin.")] public float torsoOriginHeight = 0.10f;
        [Tooltip("Torso length from its origin to the neck.")] public float torsoLength = 0.48f;
        [Tooltip("Torso capsule radius.")] public float torsoRadius = 0.15f;
        [Tooltip("Head collider radius.")] public float headRadius = 0.11f;
        [Tooltip("Helmet visual radius.")] public float helmetRadius = 0.13f;
        [Tooltip("Shoulder half width from the torso centreline.")] public float shoulderHalfWidth = 0.21f;
        [Tooltip("Shoulder height below the neck.")] public float shoulderDrop = 0.05f;
        [Tooltip("Upper arm length.")] public float upperArmLength = 0.30f;
        [Tooltip("Upper arm capsule radius.")] public float upperArmRadius = 0.05f;
        [Tooltip("Forearm length to the wrist.")] public float lowerArmLength = 0.27f;
        [Tooltip("Forearm capsule radius.")] public float lowerArmRadius = 0.045f;
        [Tooltip("Hip half width from the pelvis centreline.")] public float hipHalfWidth = 0.10f;
        [Tooltip("Thigh length.")] public float upperLegLength = 0.43f;
        [Tooltip("Thigh capsule radius.")] public float upperLegRadius = 0.08f;
        [Tooltip("Shank length to the ankle.")] public float lowerLegLength = 0.42f;
        [Tooltip("Shank capsule radius.")] public float lowerLegRadius = 0.06f;

        [Header("Physics")]
        [Tooltip("Static and dynamic friction of every body part (leather on asphalt).")] public float friction = 0.6f;
        [Tooltip("Bounciness of the body parts.")] public float bounciness = 0.05f;
        [Tooltip("Rigidbody.maxAngularVelocity of each body (rad/s).")] public float maxAngularVelocity = 20f;
        [Tooltip("Solver iterations per body (joints like a few more than the default).")] public int solverIterations = 12;
        [Tooltip("Use speculative continuous collision once released so limbs do not tunnel through the road at speed.")] public bool continuousCollision = true;
        [Tooltip("Largest speed (m/s) at which a released body part is pushed out of something it overlaps (Rigidbody.maxDepenetrationVelocity). Low, so whatever overlap is left in the release pose separates gently instead of firing the limb off at the engine default of 10 m/s.")] public float releaseDepenetrationMs = 3f;
        [Tooltip("Angular damping (1/s) of every body part at looseness 0: a braced, 'conscious' rider whose limbs resist being flung about (design §8.3: severity drives the ragdoll's joint damping).")] public float stiffAngularDrag = 3f;
        [Tooltip("Angular damping (1/s) of every body part at looseness 1: a limp body after a severe crash. Also the value while mounted.")] public float limpAngularDrag = 0.05f;

        [Header("Joints")]
        [Tooltip("Spring of every joint limit (0 = hard limits, the default). Above 0 the limits become soft: a joint can be pushed past its limit against this spring.")] public float limitSpring = 0f;
        [Tooltip("Damper of the soft joint limits. Unity only uses it when limitSpring is above 0, and only beyond a limit, so it does nothing to a joint moving inside its range; how limp the body is comes from stiffAngularDrag / limpAngularDrag.")] public float limitDamper = 0.6f;
        [Tooltip("Projection distance (m) that pulls drifting joints back together.")] public float projectionDistance = 0.05f;
        [Tooltip("Projection angle (deg).")] public float projectionAngle = 20f;
        [Tooltip("The twist limits above are written for the bone's own rotation about its local X axis relative to its parent (e.g. elbow flexion positive). Unity's CharacterJoint measures the twist the other way round (the connected parent body relative to this one, which is why the Ragdoll Wizard's knees are −80..0 about the right axis), so the limits are negated and swapped when they are handed to the joint. Untick only if a limb visibly bends the wrong way in the editor.")] public bool engineTwistIsInverted = true;
        [Tooltip("At release a joint whose mounted pose is outside its twist limits or its swing cone (the tucked spine, the neck holding the head level in a lean, the splayed hips) starts with limits widened to contain the pose; they then close to the anatomical values at this rate (deg/s) instead of snapping the body in one frame.")] public float limitSettleRateDegS = 120f;
        [Tooltip("Margin (deg) added around the released pose when the twist limits and the swing cone are widened.")] public float limitSettleMarginDeg = 3f;
        [Tooltip("Neck twist limit ± (deg).")] public float neckTwistDeg = 30f;
        [Tooltip("Neck swing limits (deg): swing 1 is the sideways tilt (ear to shoulder), swing 2 the turn about the neck's own axis.")] public float neckSwing1Deg = 45f, neckSwing2Deg = 30f;
        [Tooltip("Spine twist limits: low (lean back) and high (bend forward), deg.")] public float spineTwistLowDeg = -20f, spineTwistHighDeg = 35f;
        [Tooltip("Spine swing limits (deg).")] public float spineSwing1Deg = 25f, spineSwing2Deg = 15f;
        [Tooltip("Shoulder twist limits: low (arm back) and high (arm forward), deg.")] public float shoulderTwistLowDeg = -60f, shoulderTwistHighDeg = 120f;
        [Tooltip("Shoulder swing limits (deg): swing 1 is the arm lifting sideways, swing 2 the upper arm turning about its own axis (which reaching for the bars with the elbows out needs 45 to 55 degrees of).")] public float shoulderSwing1Deg = 80f, shoulderSwing2Deg = 70f;
        [Tooltip("Elbow twist limits: low (hyperextension) and high (flexion), deg.")] public float elbowTwistLowDeg = -5f, elbowTwistHighDeg = 135f;
        [Tooltip("Elbow swing limits (deg, small: it is a hinge).")] public float elbowSwingDeg = 5f;
        [Tooltip("Hip twist limits: low (leg back) and high (leg forward), deg.")] public float hipTwistLowDeg = -20f, hipTwistHighDeg = 100f;
        [Tooltip("Hip swing limits (deg): swing 1 is the leg moving sideways (abduction), swing 2 the thigh turning about its own axis. The riding pose, knees out round the tank, needs about 33 and 9, sitting right back about 29 and 18.")] public float hipSwing1Deg = 40f, hipSwing2Deg = 35f;
        [Tooltip("Knee twist limits: low (flexion, foot back) and high (hyperextension), deg.")] public float kneeTwistLowDeg = -135f, kneeTwistHighDeg = 5f;
        [Tooltip("Knee swing limits (deg, small: it is a hinge).")] public float kneeSwingDeg = 5f;

        [Header("Mounted pose")]
        public RiderPoseTuning pose = new RiderPoseTuning();
        [Tooltip("Exponential smoothing rate (1/s) of the rider weight and lean fed into the pose; higher = snappier.")] public float poseSmoothing = 12f;
        [Tooltip("Hand target relative to (0, seatHeight, wheelbase × barFraction) on the bike (x is mirrored for the left hand).")] public Vector3 handTargetOffset = new Vector3(0.30f, 0.17f, 0f);
        [Tooltip("Fraction of the wheelbase ahead of the bike origin where the bars are.")] public float barFraction = 0.33f;
        [Tooltip("Foot target in bike local space (x is mirrored for the left foot).")] public Vector3 footTargetLocal = new Vector3(0.31f, 0.40f, -0.20f);
        [Tooltip("Elbow pole: metres outward from the shoulder.")] public float elbowPoleOutward = 0.6f;
        [Tooltip("Elbow pole: metres backward from the shoulder.")] public float elbowPoleBack = 0.3f;
        [Tooltip("Elbow pole: metres downward from the shoulder.")] public float elbowPoleDown = 0.4f;
        [Tooltip("Knee pole: metres forward of the hip.")] public float kneePoleForward = 0.6f;
        [Tooltip("Knee pole: metres above the hip.")] public float kneePoleUp = 0.2f;
        [Tooltip("Knee pole: metres outward from the hip.")] public float kneePoleOutward = 0.15f;
        [Tooltip("Longest the arms may be stretched to reach the bars, as a fraction of the full arm length. When the pose would leave the bars further away than this (rider weight right back), the torso is pitched forward until they are in reach, so the hands never hang in the air short of the bars and the elbows are not locked straight when the rider is released.")] [Range(0.8f, 1f)] public float maxArmReachFraction = 0.97f;
        [Tooltip("Keep the mounted rider's hands, feet, elbows and knees above the road: at deep lean the inside foot is lifted off the peg and the knee turned up instead of being posed through the asphalt (where the released ragdoll would start underneath the surface).")] public bool keepLimbsAboveGround = true;
        [Tooltip("Gap (m) kept between a limb's surface and the road when keepLimbsAboveGround lifts it.")] public float groundClearanceM = 0.02f;
        [Tooltip("Mount on the player's bike automatically in Start when no CrashSystem binds this ragdoll.")] public bool autoMount = true;

        [Header("Mounted contact sensors (design §8.2)")]
        [Tooltip("Sweep the head and torso volumes through the world every physics step while mounted and raise MountedContact when they touch a solid object, so clipping something with the rider's body is a crash even when the bike's frame misses it.")] public bool mountedContactSensors = true;
        [Tooltip("Layers that count as solid objects for the mounted sensors (the road is left to the lean/fall rules).")] public LayerMask mountedContactLayers = (1 << Layers.Traffic) | (1 << Layers.Police) | (1 << Layers.Environment);
        [Tooltip("Seconds after mounting during which sensor contacts are ignored (spawning next to something).")] public float mountedContactGraceS = 0.25f;
        [Tooltip("A sensor that moved further than this in one physics step (m) was teleported (ResetTo / respawn): the sweep is skipped for that step instead of raking everything in between.")] public float sensorTeleportDistanceM = 3f;

        [Header("Release")]
        [Tooltip("Let the released body parts collide with the bike. Every part starts out ignoring the bike (the mounted pose overlaps it) and begins to collide once it has left the bike's volume and bikeCollisionDelayS has passed, so the sliding bike can hit the rider but never punches them out of the seat. Off: the rider passes through the bike for the whole crash.")] public bool collideWithBike = true;
        [Tooltip("Seconds after the release before any body part may start colliding with the bike.")] public float bikeCollisionDelayS = 0.3f;
        [Tooltip("Let body parts that are not joined to each other collide (arms against the torso and legs, one leg against the other). Pairs that overlap in the release pose are ignored until they have come apart. Off: the limbs pass through the body.")] public bool selfCollision = true;
        [Tooltip("Seconds between checks of whether an ignored pair (two body parts, or a body part and the bike) has come apart and can collide again.")] public float overlapRecheckS = 0.1f;
        [Tooltip("Looseness 0..1 of the body at the next release: 0 = stiffAngularDrag, 1 = limpAngularDrag (the CrashSystem sets it from the severity).")] [Range(0f, 1f)] public float jointLooseness = 0.5f;

        [Header("Gear")]
        [Tooltip("Read the equipped gear colours from GameServices.Save (falls back to the catalog defaults, then to these colours).")] public bool readGearFromSave = true;
        [Tooltip("Helmet colour when nothing can be resolved.")] public Color fallbackHelmet = new Color(0.1f, 0.1f, 0.1f);
        [Tooltip("Jacket colour when nothing can be resolved.")] public Color fallbackJacket = new Color(0.09f, 0.09f, 0.09f);
        [Tooltip("Pants colour when nothing can be resolved.")] public Color fallbackPants = new Color(0.25f, 0.37f, 0.55f);
        [Tooltip("Gloves colour when nothing can be resolved.")] public Color fallbackGloves = new Color(0.08f, 0.08f, 0.08f);
        [Tooltip("Boots colour when nothing can be resolved.")] public Color fallbackBoots = new Color(0.07f, 0.07f, 0.07f);
        [Tooltip("Visor colour.")] public Color visorColor = new Color(0.15f, 0.2f, 0.25f);

        // ---- built hierarchy ----
        readonly Transform[] bones = new Transform[PartCount];
        readonly Rigidbody[] bodies = new Rigidbody[PartCount];
        readonly Collider[] colliders = new Collider[PartCount];
        readonly CharacterJoint[] joints = new CharacterJoint[PartCount];     // null for the pelvis
        readonly int[] jointParent = new int[PartCount];
        readonly Quaternion[] restLocalRotation = new Quaternion[PartCount];  // child relative to its joint parent in the rest pose
        readonly float[] twistLow = new float[PartCount], twistHigh = new float[PartCount];          // anatomical limits
        readonly float[] currentTwistLow = new float[PartCount], currentTwistHigh = new float[PartCount];
        readonly float[] swing1 = new float[PartCount], swing2 = new float[PartCount];              // anatomical cone half-angles
        readonly float[] swingOpen = new float[PartCount];                                          // current cone = anatomical × this (1 once settled)
        readonly Renderer[] helmetRenderers = new Renderer[1];
        readonly Renderer[] jacketRenderers = new Renderer[5];
        readonly Renderer[] pantsRenderers = new Renderer[5];
        readonly Renderer[] gloveRenderers = new Renderer[2];
        readonly Renderer[] bootRenderers = new Renderer[2];
        Collider[] bikeColliders = Array.Empty<Collider>();          // the bike's solid colliders (no WheelColliders)
        bool built;

        // ---- binding ----
        MotorcycleController controller;
        Transform anchor;
        Transform bikeRoot;
        Vector3 handLocalR, footLocalR;

        // ---- state ----
        bool released;
        bool mounted;
        float weightSmoothed, leanSmoothed;
        bool poseWarm;
        RiderPoseModel poseModel;
        int impactCount;
        float mountedAtFixedTime;
        int mountedContactCount;
        bool limitsSettling;
        // Pairs whose collision is switched off because they overlapped at the release: body part pairs and part ↔ bike.
        const int MaxPairs = PartCount * (PartCount - 1) / 2;
        readonly int[] ignoredPairA = new int[MaxPairs], ignoredPairB = new int[MaxPairs];
        int ignoredPairCount;
        readonly bool[] ignoresBike = new bool[PartCount];
        int ignoresBikeCount;
        float releasedAtFixedTime, nextOverlapCheckTime;
        Vector3 roadRear, roadFront;
        bool roadRearValid, roadFrontValid;
        readonly RaycastHit[] sensorHits = new RaycastHit[8];
        readonly Collider[] sensorOverlaps = new Collider[8];
        Vector3 prevHeadCentre, prevTorsoCentre;
        bool hasPrevSensorPose;

        /// <summary>Impulse per kilogram (m/s) of any released body part hitting something; for the crash audio.</summary>
        public event Action<float> Impact;
        /// <summary>The mounted rider's head or torso sensor touched a solid object: the collider touched, the body part and
        /// the surface normal where the sweep hit it (zero when the two already overlapped and no normal is known).</summary>
        public event Action<Collider, Part, Vector3> MountedContact;

        public bool IsReleased => released;
        public bool IsMounted => mounted && !released;
        public bool IsBuilt => built;
        public Transform Head => bones[(int)Part.Head];
        public Rigidbody Pelvis => bodies[(int)Part.Pelvis];
        public MotorcycleController Controller => controller;
        public int ImpactCount => impactCount;
        /// <summary>Sensor contacts reported since the last Mount.</summary>
        public int MountedContactCount => mountedContactCount;
        /// <summary>True while released joints are still closing their widened twist limits and swing cones down to the anatomical ones.</summary>
        public bool LimitsSettling => limitsSettling;
        /// <summary>Twist limits (deg) currently set on a part's joint (equal to the anatomical ones once settled).</summary>
        public float CurrentTwistLowDeg(Part p) => currentTwistLow[(int)p];
        public float CurrentTwistHighDeg(Part p) => currentTwistHigh[(int)p];
        /// <summary>Factor (≥ 1) the part's swing cone is currently opened by; 1 = the anatomical swing limits.</summary>
        public float CurrentSwingOpenFactor(Part p) => joints[(int)p] != null ? swingOpen[(int)p] : 1f;
        /// <summary>Angular damping (1/s) the body parts have right now: limpAngularDrag while mounted, between stiffAngularDrag
        /// and limpAngularDrag by the looseness once released.</summary>
        public float CurrentAngularDamping { get; private set; }
        /// <summary>Body-part pairs and part ↔ bike pairs whose collision is still switched off because they overlapped at the release.</summary>
        public int IgnoredOverlapCount => ignoredPairCount + ignoresBikeCount;
        /// <summary>True while this released part still ignores the bike (it has not left the bike's volume yet, or collideWithBike is off).</summary>
        public bool IgnoresBike(Part p) => ignoresBike[(int)p];
        public float TotalMassKg { get; private set; }

        public Transform GetBone(Part p) => bones[(int)p];
        public Rigidbody GetBody(Part p) => bodies[(int)p];
        public Collider GetCollider(Part p) => colliders[(int)p];

        /// <summary>Mass-weighted centre of the body parts (world).</summary>
        public Vector3 CenterOfMass
        {
            get
            {
                if (!built) return transform.position;
                Vector3 sum = Vector3.zero;
                float m = 0f;
                for (int i = 0; i < PartCount; i++) { sum += bodies[i].worldCenterOfMass * bodies[i].mass; m += bodies[i].mass; }
                return m > 0f ? sum / m : transform.position;
            }
        }

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            poseModel = new RiderPoseModel(pose.ToSettings());
            if (!built) Build();
            GameServices.Register<RiderRagdoll>(this);
        }

        void OnDestroy()
        {
            if (ReferenceEquals(GameServices.Get<RiderRagdoll>(), this)) GameServices.Unregister<RiderRagdoll>();
        }

        void Start()
        {
            if (controller == null) ResolveController();
            ApplyGearColours();
            if (autoMount && !mounted && !released && anchor != null) Mount();
        }

        void ResolveController()
        {
            var c = GetComponentInParent<MotorcycleController>();
            if (c == null) c = GameServices.Player as MotorcycleController;
            if (c != null) Bind(c);
        }

        /// <summary>Binds the ragdoll to a bike (anchor, bar/peg targets, colliders to ignore). Does not mount.</summary>
        public void Bind(MotorcycleController target)
        {
            controller = target;
            anchor = target != null ? target.RiderAnchor : null;
            bikeRoot = target != null ? target.transform : null;
            if (target != null)
            {
                var spec = target.Spec ?? new BikeSpec();
                handLocalR = new Vector3(0f, spec.seatHeightM, spec.wheelbaseM * barFraction) + handTargetOffset;
                footLocalR = footTargetLocal;
                // Every solid collider of the bike a body part could touch: never the ragdoll's own parts, which hang under
                // the anchor, and not the WheelColliders, which are suspension rays rather than volumes (they can neither be
                // tested for overlap nor relied on to honour Physics.IgnoreCollision).
                var all = target.GetComponentsInChildren<Collider>(true);
                int n = 0;
                for (int i = 0; i < all.Length; i++) if (IsBikeCollider(all[i])) n++;
                bikeColliders = new Collider[n];
                n = 0;
                for (int i = 0; i < all.Length; i++) if (IsBikeCollider(all[i])) bikeColliders[n++] = all[i];
                if (built) SetMasses(spec.riderMassKg);
            }
        }

        bool IsBikeCollider(Collider c)
            => c != null && !(c is WheelCollider) && c.gameObject.layer != Layers.Rider && !c.transform.IsChildOf(transform);

        static bool Live(Collider c) => c != null && c.enabled && c.gameObject.activeInHierarchy;

        void LateUpdate()
        {
            if (released) return;
            if (controller == null || anchor == null)
            {
                // Added before the bike existed: keep looking for the player and mount once it appears.
                if (!autoMount) return;
                ResolveController();
                if (anchor == null) return;
                Mount();
            }
            if (!mounted) return;
            UpdatePose(Time.deltaTime);
        }

        // ------------------------------------------------------------------ build

        void Build()
        {
            built = true;
            // Build in world space at the identity so AimBone can be used for the rest pose, then restore the root.
            var root = transform;
            var parent = root.parent;
            Vector3 savedPos = root.position; Quaternion savedRot = root.rotation; Vector3 savedScale = root.localScale;
            root.SetParent(null, false);
            root.position = Vector3.zero; root.rotation = Quaternion.identity; root.localScale = Vector3.one;

            float s = Mathf.Max(0.3f, bodyScale);
            float torsoLen = torsoLength * s, torsoR = torsoRadius * s;
            float uaLen = upperArmLength * s, uaR = upperArmRadius * s, laLen = lowerArmLength * s, laR = lowerArmRadius * s;
            float ulLen = upperLegLength * s, ulR = upperLegRadius * s, llLen = lowerLegLength * s, llR = lowerLegRadius * s;
            float headR = headRadius * s, helmetR = helmetRadius * s;
            float hipY = 0f;
            Vector3 fwd = Vector3.forward;

            // ---- bones (world positions of the joints in the rest pose) ----
            var pelvis = MakeBone(Part.Pelvis, "Pelvis", root, Vector3.zero, Vector3.up, fwd);
            Vector3 torsoOrigin = new Vector3(0f, torsoOriginHeight * s, 0f);
            var torso = MakeBone(Part.Torso, "Torso", pelvis, torsoOrigin, Vector3.up, fwd);
            Vector3 neck = torsoOrigin + new Vector3(0f, torsoLen, 0f);
            MakeBone(Part.Head, "Head", torso, neck, Vector3.up, fwd);

            for (int side = 0; side < 2; side++)
            {
                float sx = side == 0 ? -1f : 1f;
                Part ua = side == 0 ? Part.UpperArmL : Part.UpperArmR, la = side == 0 ? Part.LowerArmL : Part.LowerArmR;
                Part ul = side == 0 ? Part.UpperLegL : Part.UpperLegR, ll = side == 0 ? Part.LowerLegL : Part.LowerLegR;
                string suffix = side == 0 ? "L" : "R";
                Vector3 shoulder = neck + new Vector3(sx * shoulderHalfWidth * s, -shoulderDrop * s, 0f);
                var upperArm = MakeBone(ua, "UpperArm" + suffix, torso, shoulder, Vector3.down, fwd);
                MakeBone(la, "LowerArm" + suffix, upperArm, shoulder + Vector3.down * uaLen, Vector3.down, fwd);
                Vector3 hip = new Vector3(sx * hipHalfWidth * s, hipY, 0f);
                var upperLeg = MakeBone(ul, "UpperLeg" + suffix, pelvis, hip, Vector3.down, fwd);
                MakeBone(ll, "LowerLeg" + suffix, upperLeg, hip + Vector3.down * ulLen, Vector3.down, fwd);
            }

            // ---- colliders and visuals ----
            var visorMat = PrimitiveFactory.Lit(visorColor, 0.95f, 0.3f);
            AddCapsule(Part.Pelvis, 0, new Vector3(0f, 0.02f * s, 0f), pelvisRadius * s, pelvisWidth * s);
            pantsRenderers[0] = Visual(PrimitiveFactory.Capsule("PelvisVisual", bones[(int)Part.Pelvis], new Vector3(0f, 0.02f * s, 0f), Quaternion.Euler(0f, 0f, 90f), pelvisRadius * s, pelvisWidth * s, null, false, Layers.Rider));
            AddCapsule(Part.Torso, 1, new Vector3(0f, torsoLen * 0.5f, 0f), torsoR, torsoLen + torsoR);
            jacketRenderers[0] = Visual(PrimitiveFactory.Capsule("TorsoVisual", bones[(int)Part.Torso], new Vector3(0f, torsoLen * 0.5f, 0f), Quaternion.identity, torsoR, torsoLen + torsoR, null, false, Layers.Rider));
            var headCol = bones[(int)Part.Head].gameObject.AddComponent<SphereCollider>();
            headCol.center = new Vector3(0f, headR * 0.95f, 0f);
            headCol.radius = headR;
            colliders[(int)Part.Head] = headCol;
            helmetRenderers[0] = Visual(PrimitiveFactory.Sphere("Helmet", bones[(int)Part.Head], new Vector3(0f, headR * 0.95f, 0f), helmetR, null, false, Layers.Rider));
            PrimitiveFactory.Box("Visor", bones[(int)Part.Head], new Vector3(0f, headR * 0.95f, helmetR * 0.9f), new Vector3(helmetR * 1.3f, helmetR * 0.5f, helmetR * 0.25f), visorMat, false, Layers.Rider);

            LimbVisuals(Part.UpperArmL, uaLen, uaR, jacketRenderers, 1);
            LimbVisuals(Part.UpperArmR, uaLen, uaR, jacketRenderers, 2);
            LimbVisuals(Part.LowerArmL, laLen, laR, jacketRenderers, 3);
            LimbVisuals(Part.LowerArmR, laLen, laR, jacketRenderers, 4);
            gloveRenderers[0] = Visual(PrimitiveFactory.Sphere("HandL", bones[(int)Part.LowerArmL], new Vector3(0f, laLen, 0f), laR * 1.1f, null, false, Layers.Rider));
            gloveRenderers[1] = Visual(PrimitiveFactory.Sphere("HandR", bones[(int)Part.LowerArmR], new Vector3(0f, laLen, 0f), laR * 1.1f, null, false, Layers.Rider));
            LimbVisuals(Part.UpperLegL, ulLen, ulR, pantsRenderers, 1);
            LimbVisuals(Part.UpperLegR, ulLen, ulR, pantsRenderers, 2);
            LimbVisuals(Part.LowerLegL, llLen, llR, pantsRenderers, 3);
            LimbVisuals(Part.LowerLegR, llLen, llR, pantsRenderers, 4);
            Vector3 bootSize = new Vector3(llR * 1.6f, llR * 1.4f, llR * 4f);
            Vector3 bootPos = new Vector3(0f, llLen - llR * 0.2f, llR * 1.2f);
            bootRenderers[0] = Visual(PrimitiveFactory.Box("BootL", bones[(int)Part.LowerLegL], bootPos, bootSize, null, false, Layers.Rider));
            bootRenderers[1] = Visual(PrimitiveFactory.Box("BootR", bones[(int)Part.LowerLegR], bootPos, bootSize, null, false, Layers.Rider));

            // The primitives arrive with a collider of their own, and PrimitiveFactory removes it with Object.Destroy,
            // which only takes effect at the end of the frame. Until then it would be a live collider on a kinematic
            // body sitting inside the bike's frame box: the first physics step would shove the bike out of it and
            // report a collision hard enough to end the run at spawn. Switch every collider that is not a body part's
            // own off right now.
            var builtColliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < builtColliders.Length; i++)
                if (Array.IndexOf(colliders, builtColliders[i]) < 0) builtColliders[i].enabled = false;

            // ---- rigidbodies ----
            float riderMass = controller != null && controller.Spec != null ? controller.Spec.riderMassKg : fallbackMassKg;
            for (int i = 0; i < PartCount; i++)
            {
                var rb = bones[i].gameObject.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = true;
                // No interpolation while mounted: the bones are children of the bike and posed in LateUpdate, so they are
                // already as smooth as the bike, and an interpolated kinematic body has its transform written back from a
                // stale physics pose every frame (the contact sensors in FixedUpdate would lag a frame behind the bike).
                rb.interpolation = RigidbodyInterpolation.None;
                rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
                rb.maxAngularVelocity = maxAngularVelocity;
                rb.solverIterations = solverIterations;
                bodies[i] = rb;
                var part = bones[i].gameObject.AddComponent<RagdollPart>();
                part.Owner = this;
                part.Body = rb;
                colliders[i].enabled = false;
                var mat = colliders[i].material;
                if (mat != null)
                {
                    mat.name = "RiderLeather";
                    mat.dynamicFriction = friction;
                    mat.staticFriction = friction;
                    mat.bounciness = bounciness;
                }
            }
            SetMasses(riderMass);
            SetAngularDamping(limpAngularDrag);

            // ---- joints (child -> parent), in the rest pose so the limits are relative to a straight body ----
            Joint(Part.Torso, Part.Pelvis, spineTwistLowDeg, spineTwistHighDeg, spineSwing1Deg, spineSwing2Deg);
            Joint(Part.Head, Part.Torso, -neckTwistDeg, neckTwistDeg, neckSwing1Deg, neckSwing2Deg);
            Joint(Part.UpperArmL, Part.Torso, shoulderTwistLowDeg, shoulderTwistHighDeg, shoulderSwing1Deg, shoulderSwing2Deg);
            Joint(Part.UpperArmR, Part.Torso, shoulderTwistLowDeg, shoulderTwistHighDeg, shoulderSwing1Deg, shoulderSwing2Deg);
            Joint(Part.LowerArmL, Part.UpperArmL, elbowTwistLowDeg, elbowTwistHighDeg, elbowSwingDeg, elbowSwingDeg);
            Joint(Part.LowerArmR, Part.UpperArmR, elbowTwistLowDeg, elbowTwistHighDeg, elbowSwingDeg, elbowSwingDeg);
            Joint(Part.UpperLegL, Part.Pelvis, hipTwistLowDeg, hipTwistHighDeg, hipSwing1Deg, hipSwing2Deg);
            Joint(Part.UpperLegR, Part.Pelvis, hipTwistLowDeg, hipTwistHighDeg, hipSwing1Deg, hipSwing2Deg);
            Joint(Part.LowerLegL, Part.UpperLegL, kneeTwistLowDeg, kneeTwistHighDeg, kneeSwingDeg, kneeSwingDeg);
            Joint(Part.LowerLegR, Part.UpperLegR, kneeTwistLowDeg, kneeTwistHighDeg, kneeSwingDeg, kneeSwingDeg);

            root.SetParent(parent, false);
            root.position = savedPos; root.rotation = savedRot; root.localScale = savedScale;
        }

        Transform MakeBone(Part part, string name, Transform parent, Vector3 worldPos, Vector3 dir, Vector3 hint)
        {
            var go = new GameObject(name);
            go.layer = Layers.Rider;
            go.transform.SetParent(parent, false);
            AimBone(go.transform, worldPos, worldPos + dir, hint);
            bones[(int)part] = go.transform;
            return go.transform;
        }

        void AddCapsule(Part part, int direction, Vector3 center, float radius, float height)
        {
            var c = bones[(int)part].gameObject.AddComponent<CapsuleCollider>();
            c.direction = direction;
            c.center = center;
            c.radius = radius;
            c.height = height;
            colliders[(int)part] = c;
        }

        void LimbVisuals(Part part, float len, float radius, Renderer[] slot, int index)
        {
            AddCapsule(part, 1, new Vector3(0f, len * 0.5f, 0f), radius, len);
            slot[index] = Visual(PrimitiveFactory.Capsule(bones[(int)part].name + "Visual", bones[(int)part], new Vector3(0f, len * 0.5f, 0f), Quaternion.identity, radius, len + radius, null, false, Layers.Rider));
        }

        static Renderer Visual(GameObject go) => go.GetComponent<Renderer>();

        void Joint(Part child, Part parent, float twistLow, float twistHigh, float swing1Deg, float swing2Deg)
        {
            var j = bones[(int)child].gameObject.AddComponent<CharacterJoint>();
            j.connectedBody = bodies[(int)parent];
            j.anchor = Vector3.zero;
            j.axis = Vector3.right;
            j.swingAxis = Vector3.forward;
            swing1[(int)child] = Mathf.Clamp(Mathf.Abs(swing1Deg), 0f, MaxSwingLimitDeg);
            swing2[(int)child] = Mathf.Clamp(Mathf.Abs(swing2Deg), 0f, MaxSwingLimitDeg);
            swingOpen[(int)child] = 1f;
            j.enableProjection = true;
            j.projectionDistance = projectionDistance;
            j.projectionAngle = projectionAngle;
            j.enablePreprocessing = false;
            j.enableCollision = false;
            joints[(int)child] = j;
            jointParent[(int)child] = (int)parent;
            restLocalRotation[(int)child] = Quaternion.Inverse(bones[(int)parent].rotation) * bones[(int)child].rotation;
            this.twistLow[(int)child] = currentTwistLow[(int)child] = Mathf.Min(twistLow, twistHigh);
            this.twistHigh[(int)child] = currentTwistHigh[(int)child] = Mathf.Max(twistLow, twistHigh);
            ApplyTwistLimits((int)child);
            ApplySwingLimits((int)child);
            j.twistLimitSpring = j.swingLimitSpring = new SoftJointLimitSpring { spring = limitSpring, damper = limitDamper };
        }

        const float MaxSwingLimitDeg = 177f;      // the engine's own ceiling for a swing half-angle

        /// <summary>Twist (deg, −180..180) of a jointed part relative to the rest pose: the bone's own rotation about its
        /// local X axis relative to its joint parent, the convention every twist limit in the Inspector is written in.</summary>
        public float JointTwistDeg(Part p)
        {
            int i = (int)p;
            if (joints[i] == null) return 0f;
            Quaternion q = JointRotation(i);
            JointLimitMath.SwingTwistX(q.x, q.y, q.z, q.w, out float twist, out _, out _);
            return twist;
        }

        /// <summary>The part's rotation away from its rest pose relative to its joint parent, in the bone's own axes.</summary>
        Quaternion JointRotation(int i)
        {
            Quaternion local = Quaternion.Inverse(bones[jointParent[i]].rotation) * bones[i].rotation;
            return Quaternion.Inverse(restLocalRotation[i]) * local;
        }

        /// <summary>Swing (deg, magnitudes) of a jointed part away from the rest pose in the terms the joint's cone limits it
        /// by: swing 1 about the bone's forward axis (the joint's swing axis), swing 2 about the bone's own length. Measured
        /// the way the engine measures it (the parent relative to this body when engineTwistIsInverted).</summary>
        public void JointSwingDeg(Part p, out float swing1Deg, out float swing2Deg)
        {
            int i = (int)p;
            swing1Deg = swing2Deg = 0f;
            if (joints[i] == null) return;
            Quaternion q = JointRotation(i);
            if (engineTwistIsInverted) q = Quaternion.Inverse(q);
            JointLimitMath.SwingTwistX(q.x, q.y, q.z, q.w, out _, out float aboutLength, out float aboutForward);
            swing1Deg = Mathf.Abs(aboutForward);
            swing2Deg = Mathf.Abs(aboutLength);
        }

        /// <summary>The anatomical swing half-angles (deg) of a jointed part.</summary>
        public float SwingLimit1Deg(Part p) => swing1[(int)p];
        public float SwingLimit2Deg(Part p) => swing2[(int)p];

        void ApplySwingLimits(int i)
        {
            var j = joints[i];
            j.swing1Limit = Limit(Mathf.Min(MaxSwingLimitDeg, swing1[i] * swingOpen[i]));
            j.swing2Limit = Limit(Mathf.Min(MaxSwingLimitDeg, swing2[i] * swingOpen[i]));
        }

        /// <summary>Hands the current limits (bone-rotation convention) to the joint in the engine's convention.</summary>
        void ApplyTwistLimits(int i)
        {
            var j = joints[i];
            float lo = engineTwistIsInverted ? -currentTwistHigh[i] : currentTwistLow[i];
            float hi = engineTwistIsInverted ? -currentTwistLow[i] : currentTwistHigh[i];
            // Keep low <= high at every moment, whichever limit moves past the other's old value.
            if (lo > j.highTwistLimit.limit) { j.highTwistLimit = Limit(hi); j.lowTwistLimit = Limit(lo); }
            else { j.lowTwistLimit = Limit(lo); j.highTwistLimit = Limit(hi); }
        }

        /// <summary>Opens each joint's twist limits (only on the side the pose is actually past) and its swing cone just far
        /// enough to contain the pose it is released in.</summary>
        void WidenLimitsToPose()
        {
            limitsSettling = false;
            float margin = Mathf.Max(0f, limitSettleMarginDeg);
            for (int i = 0; i < PartCount; i++)
            {
                if (joints[i] == null) continue;
                float twist = JointTwistDeg((Part)i);
                currentTwistLow[i] = Mathf.Max(-177f, Mathf.Min(twistLow[i], twist - margin));
                currentTwistHigh[i] = Mathf.Min(177f, Mathf.Max(twistHigh[i], twist + margin));
                if (currentTwistLow[i] < twistLow[i] || currentTwistHigh[i] > twistHigh[i]) limitsSettling = true;
                ApplyTwistLimits(i);

                // The cone is an ellipse in (swing 1, swing 2): it is opened as a whole, by the factor that puts the pose inside it.
                JointSwingDeg((Part)i, out float s1, out float s2);
                float widest = Mathf.Max(1f, Mathf.Max(swing1[i], swing2[i]));
                swingOpen[i] = Mathf.Min(JointLimitMath.ConeOpenFactor(s1, s2, swing1[i], swing2[i], margin), Mathf.Max(1f, MaxSwingLimitDeg / widest));
                if (swingOpen[i] > 1f) limitsSettling = true;
                ApplySwingLimits(i);
            }
        }

        void RestoreLimits()
        {
            limitsSettling = false;
            for (int i = 0; i < PartCount; i++)
            {
                if (joints[i] == null) continue;
                if (currentTwistLow[i] != twistLow[i] || currentTwistHigh[i] != twistHigh[i])
                {
                    currentTwistLow[i] = twistLow[i];
                    currentTwistHigh[i] = twistHigh[i];
                    ApplyTwistLimits(i);
                }
                if (swingOpen[i] != 1f)
                {
                    swingOpen[i] = 1f;
                    ApplySwingLimits(i);
                }
            }
        }

        void FixedUpdate()
        {
            if (!released) { if (mounted && built) SweepMountedSensors(); return; }
            if (limitsSettling) SettleLimits(Time.fixedDeltaTime);
            if (ignoredPairCount + ignoresBikeCount > 0 && Time.fixedTime >= nextOverlapCheckTime)
            {
                nextOverlapCheckTime = Time.fixedTime + Mathf.Max(Time.fixedDeltaTime, overlapRecheckS);
                RestoreSeparatedPairs();
            }
        }

        /// <summary>Closes the widened twist limits and swing cones towards the anatomical ones at limitSettleRateDegS.</summary>
        void SettleLimits(float dt)
        {
            float step = Mathf.Max(1f, limitSettleRateDegS) * dt;
            bool any = false;
            for (int i = 0; i < PartCount; i++)
            {
                if (joints[i] == null) continue;
                float lo = Mathf.MoveTowards(currentTwistLow[i], twistLow[i], step);
                float hi = Mathf.MoveTowards(currentTwistHigh[i], twistHigh[i], step);
                if (lo != currentTwistLow[i] || hi != currentTwistHigh[i])
                {
                    currentTwistLow[i] = lo;
                    currentTwistHigh[i] = hi;
                    ApplyTwistLimits(i);
                    any = true;
                }
                if (swingOpen[i] > 1f)
                {
                    // The wider of the two half-angles closes at the settle rate; the other follows in proportion.
                    float widest = Mathf.Max(1f, Mathf.Max(swing1[i], swing2[i]));
                    swingOpen[i] = Mathf.MoveTowards(swingOpen[i], 1f, step / widest);
                    ApplySwingLimits(i);
                    any = true;
                }
            }
            limitsSettling = any;
        }

        static SoftJointLimit Limit(float deg) => new SoftJointLimit { limit = deg, bounciness = 0f, contactDistance = 0f };

        /// <summary>Angular damping of every body part. This is what the severity-driven looseness acts through: unlike a
        /// joint limit's damper (which the engine ignores without a limit spring, and which only works beyond a limit) it
        /// acts all the time, so a low-severity body visibly resists being flung about and a high-severity one is limp.</summary>
        void SetAngularDamping(float perSecond)
        {
            float d = Mathf.Max(0f, perSecond);
            CurrentAngularDamping = d;
#pragma warning disable CS0618   // Rigidbody.angularDrag is 'angularDamping' in Unity 6; both exist, only the name is deprecated
            for (int i = 0; i < PartCount; i++) bodies[i].angularDrag = d;
#pragma warning restore CS0618
        }

        void SetMasses(float riderMass)
        {
            float total = headMassFraction + pelvisMassFraction + torsoMassFraction + 2f * (upperArmMassFraction + lowerArmMassFraction + upperLegMassFraction + lowerLegMassFraction);
            if (total <= 0f) total = 1f;
            float k = Mathf.Max(1f, riderMass) / total;
            bodies[(int)Part.Head].mass = headMassFraction * k;
            bodies[(int)Part.Pelvis].mass = pelvisMassFraction * k;
            bodies[(int)Part.Torso].mass = torsoMassFraction * k;
            bodies[(int)Part.UpperArmL].mass = bodies[(int)Part.UpperArmR].mass = upperArmMassFraction * k;
            bodies[(int)Part.LowerArmL].mass = bodies[(int)Part.LowerArmR].mass = lowerArmMassFraction * k;
            bodies[(int)Part.UpperLegL].mass = bodies[(int)Part.UpperLegR].mass = upperLegMassFraction * k;
            bodies[(int)Part.LowerLegL].mass = bodies[(int)Part.LowerLegR].mass = lowerLegMassFraction * k;
            TotalMassKg = Mathf.Max(1f, riderMass);
        }

        /// <summary>Points the bone's local +Y from 'from' to 'to' and its local +Z along 'hint' (projected).</summary>
        static void AimBone(Transform bone, Vector3 from, Vector3 to, Vector3 hint)
        {
            Vector3 dir = to - from;
            if (dir.sqrMagnitude < 1e-10f) dir = Vector3.down;
            dir.Normalize();
            Vector3 fwd = hint - dir * Vector3.Dot(hint, dir);
            if (fwd.sqrMagnitude < 1e-8f) fwd = Vector3.Cross(dir, Vector3.right);
            if (fwd.sqrMagnitude < 1e-8f) fwd = Vector3.Cross(dir, Vector3.forward);
            bone.rotation = Quaternion.LookRotation(fwd.normalized, dir);
            bone.position = from;
        }

        // ------------------------------------------------------------------ gear colours

        /// <summary>Re-reads the equipped gear from the save service and recolours the body parts.</summary>
        public void ApplyGearColours()
        {
            SaveData data = readGearFromSave && GameServices.Save != null ? GameServices.Save.Data : null;
            Assign(helmetRenderers, PrimitiveFactory.Lit(SlotColor(data, GearSlot.Helmet, fallbackHelmet), 0.8f, 0.2f));
            Assign(jacketRenderers, PrimitiveFactory.Lit(SlotColor(data, GearSlot.Jacket, fallbackJacket), 0.55f));
            Assign(pantsRenderers, PrimitiveFactory.Lit(SlotColor(data, GearSlot.Pants, fallbackPants), 0.45f));
            Assign(gloveRenderers, PrimitiveFactory.Lit(SlotColor(data, GearSlot.Gloves, fallbackGloves), 0.5f));
            Assign(bootRenderers, PrimitiveFactory.Lit(SlotColor(data, GearSlot.Boots, fallbackBoots), 0.6f));
        }

        static Color SlotColor(SaveData data, GearSlot slot, Color fallback)
        {
            GearItem item = data != null ? GearCatalog.Get(data.GetEquipped(slot)) : null;
            if (item == null) item = GearCatalog.Get(GearCatalog.DefaultFor(slot));
            if (item != null && ColorUtility.TryParseHtmlString(item.colorHex, out var c)) return c;
            return fallback;
        }

        static void Assign(Renderer[] renderers, Material mat)
        {
            for (int i = 0; i < renderers.Length; i++) if (renderers[i] != null) renderers[i].sharedMaterial = mat;
        }

        // ------------------------------------------------------------------ mount / pose

        /// <summary>Attaches the ragdoll to the bound bike (kinematic, posed by code). Safe to call repeatedly; re-mounts after a release.</summary>
        public void Mount()
        {
            if (!built) Build();
            if (anchor == null) ResolveController();
            if (anchor == null) return;
            released = false;
            mounted = true;
            poseWarm = false;
            transform.SetParent(anchor, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            transform.localScale = Vector3.one;
            RestoreLimits();
            for (int i = 0; i < PartCount; i++)
            {
                var rb = bodies[i];
                rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.None;
                colliders[i].enabled = false;             // the mounted body never pushes anything; the sensors sweep instead
                ignoresBike[i] = false;                   // disabling a collider clears its IgnoreCollision state
            }
            ignoredPairCount = 0;
            ignoresBikeCount = 0;
            SetAngularDamping(limpAngularDrag);
            impactCount = 0;
            mountedContactCount = 0;
            mountedAtFixedTime = Time.fixedTime;
            hasPrevSensorPose = false;
            if (controller != null) UpdatePose(0f);
        }

        void UpdatePose(float dt)
        {
            var t = controller.Telemetry;
            float lambda = Mathf.Max(0.1f, poseSmoothing);
            if (!poseWarm || dt <= 0f) { weightSmoothed = t.RiderWeight; leanSmoothed = t.LeanDeg; poseWarm = true; }
            else
            {
                weightSmoothed = MathUtil.Damp(weightSmoothed, t.RiderWeight, lambda, dt);
                leanSmoothed = MathUtil.Damp(leanSmoothed, t.LeanDeg, lambda, dt);
            }
            poseModel.Config = pose.ToSettings();
            var p = poseModel.Compute(weightSmoothed, leanSmoothed, Mathf.Abs(t.SpeedMs));
            float s = Mathf.Max(0.3f, bodyScale);
            float torsoLen = torsoLength * s;
            float armLen = (upperArmLength + lowerArmLength) * s;

            // Bars in reach: with the pelvis slid back and the torso upright (rider weight back, the wheelie pose) the
            // bars can be further from the shoulders than the arms are long. Pitch the torso forward until they are not.
            Vector3 torsoPivotLocal = new Vector3(p.PelvisOffset.X, p.PelvisOffset.Y + torsoOriginHeight * s, p.PelvisOffset.Z);
            Transform bike = bikeRoot != null ? bikeRoot : anchor;
            Vector3 handLocal = anchor.InverseTransformPoint(bike.TransformPoint(handLocalR));
            // The hang-off roll comes before the pitch (Euler(pitch, 0, −roll)): it tilts the shoulder line, so the outside
            // shoulder sits higher on the torso's pitch circle and further from its bar than the inside one. Each arm is
            // solved with its own radius and sideways offset; the outside arm first, the other one after, then the first again.
            float maxReach = armLen * Mathf.Clamp(maxArmReachFraction, 0.5f, 1f);
            float rollRad = p.TorsoRollDeg * Mathf.Deg2Rad, sinRoll = Mathf.Sin(rollRad), cosRoll = Mathf.Cos(rollRad);
            float shoulderUp = torsoLen - shoulderDrop * s, shoulderOut = shoulderHalfWidth * s;
            float reachPitch = p.TorsoPitchDeg;
            for (int pass = 0; pass < 3; pass++)
            {
                float sx = (pass == 1) == (p.TorsoRollDeg >= 0f) ? 1f : -1f;       // rolled right: the left arm is the outside one
                float radius = -sx * shoulderOut * sinRoll + shoulderUp * cosRoll;
                float lateral = sx * Mathf.Abs(handLocal.x) - (sx * shoulderOut * cosRoll + shoulderUp * sinRoll);
                reachPitch = RiderPoseModel.TorsoPitchForReach(reachPitch, radius, handLocal.y - torsoPivotLocal.y, handLocal.z - torsoPivotLocal.z, lateral, maxReach);
            }
            if (reachPitch != p.TorsoPitchDeg) p = poseModel.WithTorsoPitch(p, reachPitch);

            Transform pelvis = bones[(int)Part.Pelvis], torso = bones[(int)Part.Torso], head = bones[(int)Part.Head];
            Quaternion bikeRot = anchor.rotation;
            pelvis.position = anchor.TransformPoint(new Vector3(p.PelvisOffset.X, p.PelvisOffset.Y, p.PelvisOffset.Z));
            pelvis.rotation = bikeRot;

            Quaternion torsoRot = bikeRot * Quaternion.Euler(p.TorsoPitchDeg, 0f, -p.TorsoRollDeg);
            torso.position = pelvis.TransformPoint(new Vector3(0f, torsoOriginHeight * s, 0f));
            torso.rotation = torsoRot;

            head.position = torso.TransformPoint(new Vector3(0f, torsoLen, 0f));
            head.rotation = torsoRot * Quaternion.Euler(p.HeadPitchDeg, p.HeadYawDeg, -p.HeadRollDeg);

            bool clampToGround = keepLimbsAboveGround && FindRoadContacts();
            float clearance = Mathf.Max(0f, groundClearanceM);
            float handR = lowerArmRadius * s * HandRadiusFactor, elbowR = Mathf.Max(upperArmRadius, lowerArmRadius) * s;
            float footR = lowerLegRadius * s, kneeR = Mathf.Max(upperLegRadius, lowerLegRadius) * s;
            for (int side = 0; side < 2; side++)
            {
                float sx = side == 0 ? -1f : 1f;
                // Arm: shoulder on the torso, hand on the bar, elbow out/back/down.
                Vector3 shoulder = torso.TransformPoint(new Vector3(sx * shoulderHalfWidth * s, torsoLen - shoulderDrop * s, 0f));
                Vector3 hand = bike.TransformPoint(new Vector3(sx * handLocalR.x, handLocalR.y, handLocalR.z));
                float elbowMinY = float.NegativeInfinity;
                if (clampToGround)
                {
                    hand.y = Mathf.Max(hand.y, RoadHeightUnder(hand) + handR + clearance);
                    elbowMinY = RoadHeightUnder(shoulder) + elbowR + clearance;
                }
                Vector3 elbowPole = shoulder + torso.right * (sx * elbowPoleOutward) - torso.forward * elbowPoleBack - torso.up * elbowPoleDown;
                PoseLimb(side == 0 ? Part.UpperArmL : Part.UpperArmR, side == 0 ? Part.LowerArmL : Part.LowerArmR,
                    shoulder, hand, elbowPole, upperArmLength * s, lowerArmLength * s, true, bike.forward, elbowMinY);
                // Leg: hip on the pelvis, foot on the peg, knee forward/up/out. At deep lean the inside peg is at (or under) the
                // road: the foot comes off it and the knee turns up rather than going through the surface.
                Vector3 hip = pelvis.TransformPoint(new Vector3(sx * hipHalfWidth * s, 0f, 0f));
                Vector3 foot = bike.TransformPoint(new Vector3(sx * footLocalR.x, footLocalR.y, footLocalR.z));
                float kneeMinY = float.NegativeInfinity;
                if (clampToGround)
                {
                    foot.y = Mathf.Max(foot.y, RoadHeightUnder(foot) + footR + clearance);
                    kneeMinY = RoadHeightUnder(hip) + kneeR + clearance;
                }
                Vector3 kneePole = hip + bike.forward * kneePoleForward + bike.up * kneePoleUp + bike.right * (sx * kneePoleOutward);
                PoseLimb(side == 0 ? Part.UpperLegL : Part.UpperLegR, side == 0 ? Part.LowerLegL : Part.LowerLegR,
                    hip, foot, kneePole, upperLegLength * s, lowerLegLength * s, false, bike.forward, kneeMinY);
            }
        }

        const float HandRadiusFactor = 1.1f;      // the glove sphere is a little fatter than the forearm

        /// <summary>Where the tyres touch the road right now (the WheelColliders' own ground hits). False with both wheels in
        /// the air: there is then no road to keep the limbs above.</summary>
        bool FindRoadContacts()
        {
            roadRearValid = WheelContact(controller.RearWheel, out roadRear);
            roadFrontValid = WheelContact(controller.FrontWheel, out roadFront);
            return roadRearValid || roadFrontValid;
        }

        static bool WheelContact(WheelCollider wheel, out Vector3 point)
        {
            if (wheel != null && wheel.GetGroundHit(out WheelHit hit)) { point = hit.point; return true; }
            point = default;
            return false;
        }

        /// <summary>World height of the road under 'worldPoint', from the contact patches FindRoadContacts found: with both
        /// wheels down the road is the line between them (slopes included); with one wheel in the air (wheelie, stoppie) it
        /// is taken as level at the other one.</summary>
        float RoadHeightUnder(Vector3 worldPoint)
        {
            if (!roadFrontValid) return roadRear.y;
            if (!roadRearValid) return roadFront.y;
            Vector3 span = roadFront - roadRear;
            span.y = 0f;
            float length2 = span.sqrMagnitude;
            if (length2 < 1e-4f) return Mathf.Min(roadRear.y, roadFront.y);
            Vector3 offset = worldPoint - roadRear;
            float along = Mathf.Clamp01((offset.x * span.x + offset.z * span.z) / length2);
            return Mathf.Lerp(roadRear.y, roadFront.y, along);
        }

        /// <summary>Two-bone limb: the middle joint from the IK (kept above 'minJointHeight'), each bone aimed with a hinge-consistent twist
        /// (local +Z of the upper bone points towards the bend for arms and away from it for legs, matching the rest pose
        /// in which both point forward, so the joint limits stay meaningful at release).</summary>
        void PoseLimb(Part upper, Part lower, Vector3 root, Vector3 target, Vector3 pole, float lenA, float lenB, bool bendIsPositive, Vector3 restHint, float minJointHeight)
        {
            // minJointHeight (world y; −∞ = no floor) keeps the elbow or knee above the road.
            var mid = TwoBoneIk.SolveAbove(ToCore(root), ToCore(target), ToCore(pole), lenA, lenB, new PhysicsVec3(0f, 1f, 0f), minJointHeight);
            Vector3 joint = new Vector3(mid.X, mid.Y, mid.Z);
            Vector3 dirA = joint - root;
            Vector3 dirB = target - joint;
            if (dirA.sqrMagnitude < 1e-10f) dirA = Vector3.down;
            if (dirB.sqrMagnitude < 1e-10f) dirB = dirA;
            dirA.Normalize(); dirB.Normalize();
            Vector3 perp = dirB - dirA * Vector3.Dot(dirB, dirA);
            Vector3 hintA = perp.sqrMagnitude > 1e-6f ? (bendIsPositive ? perp : -perp) : restHint;
            Vector3 n = Vector3.Cross(dirA, hintA);
            if (n.sqrMagnitude < 1e-8f) n = Vector3.Cross(dirA, Vector3.right);
            Vector3 hintB = Vector3.Cross(n, dirB);
            AimBone(bones[(int)upper], root, joint, hintA);
            AimBone(bones[(int)lower], joint, target, hintB);
        }

        static PhysicsVec3 ToCore(Vector3 v) => new PhysicsVec3(v.x, v.y, v.z);

        // ------------------------------------------------------------------ release

        /// <summary>Detaches the rider from the bike, makes every part dynamic and launches it (world velocities).</summary>
        public void Release(Vector3 launchVelocity, Vector3 angularVelocity)
        {
            if (released) return;
            if (!built) Build();
            released = true;
            mounted = false;
            transform.SetParent(null, true);

            // Severity-driven looseness (design §8.3): a stiff body damps its own rotation, a limp one hardly at all.
            SetAngularDamping(Mathf.Lerp(stiffAngularDrag, limpAngularDrag, Mathf.Clamp01(jointLooseness)));

            // The mounted pose (tucked spine, neck holding the head level, hips splayed round the tank) can lie outside the
            // anatomical limits the joints were created with; start from limits that contain it and close them over the
            // next moments.
            WidenLimitsToPose();

            for (int i = 0; i < PartCount; i++) colliders[i].enabled = true;
            IgnoreOverlapsOfTheReleasePose();

            Vector3 pivot = bodies[(int)Part.Pelvis].worldCenterOfMass;
            float depenetration = Mathf.Max(0.1f, releaseDepenetrationMs);
            for (int i = 0; i < PartCount; i++)
            {
                var rb = bodies[i];
                rb.isKinematic = false;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = continuousCollision ? CollisionDetectionMode.ContinuousSpeculative : CollisionDetectionMode.Discrete;
                rb.maxDepenetrationVelocity = depenetration;
                rb.WakeUp();
                Vector3 v = launchVelocity + Vector3.Cross(angularVelocity, rb.worldCenterOfMass - pivot);
                rb.AddForce(v, ForceMode.VelocityChange);
                rb.angularVelocity = angularVelocity;
            }
        }

        // ------------------------------------------------------------------ collisions of the released body

        bool Jointed(int a, int b) => (joints[a] != null && jointParent[a] == b) || (joints[b] != null && jointParent[b] == a);

        static bool Overlapping(Collider a, Collider b)
            => Physics.ComputePenetration(a, a.transform.position, a.transform.rotation, b, b.transform.position, b.transform.rotation, out _, out _);

        bool OverlapsBike(int part)
        {
            for (int b = 0; b < bikeColliders.Length; b++)
            {
                if (Live(bikeColliders[b]) && Overlapping(colliders[part], bikeColliders[b])) return true;
            }
            return false;
        }

        void SetIgnoreBike(int part, bool ignore)
        {
            for (int b = 0; b < bikeColliders.Length; b++)
                if (Live(bikeColliders[b])) Physics.IgnoreCollision(colliders[part], bikeColliders[b], ignore);
            if (ignoresBike[part] != ignore) ignoresBikeCount += ignore ? 1 : -1;
            ignoresBike[part] = ignore;
        }

        /// <summary>Called with the colliders just enabled (which clears every earlier IgnoreCollision). Joined parts never
        /// collide (the joints see to that). Any other two parts collide unless they overlap right now, in which case the
        /// pair is ignored until RestoreSeparatedPairs finds it apart. Every part starts out ignoring the bike's solid
        /// colliders, whose seat and tank the mounted pose sits in.</summary>
        void IgnoreOverlapsOfTheReleasePose()
        {
            ignoredPairCount = 0;
            ignoresBikeCount = 0;
            for (int i = 0; i < PartCount; i++)
            {
                ignoresBike[i] = false;
                SetIgnoreBike(i, true);
                for (int k = i + 1; k < PartCount; k++)
                {
                    if (Jointed(i, k)) continue;
                    if (selfCollision && !Overlapping(colliders[i], colliders[k])) continue;
                    Physics.IgnoreCollision(colliders[i], colliders[k], true);
                    ignoredPairA[ignoredPairCount] = i;
                    ignoredPairB[ignoredPairCount] = k;
                    ignoredPairCount++;
                }
            }
            releasedAtFixedTime = Time.fixedTime;
            nextOverlapCheckTime = releasedAtFixedTime + Mathf.Max(Time.fixedDeltaTime, overlapRecheckS);
            // With the option off the pairs stay ignored for the whole crash: nothing to re-check.
            if (!selfCollision) ignoredPairCount = 0;
            if (!collideWithBike) ignoresBikeCount = 0;
        }

        /// <summary>Lets ignored pairs collide again once they no longer overlap: two body parts at any time, a body part and
        /// the bike after bikeCollisionDelayS. A pair is never switched back on while it still overlaps, so nothing is
        /// ever pushed out of anything. Allocation-free.</summary>
        void RestoreSeparatedPairs()
        {
            for (int n = ignoredPairCount - 1; n >= 0; n--)
            {
                int a = ignoredPairA[n], b = ignoredPairB[n];
                if (Overlapping(colliders[a], colliders[b])) continue;
                Physics.IgnoreCollision(colliders[a], colliders[b], false);
                ignoredPairCount--;
                ignoredPairA[n] = ignoredPairA[ignoredPairCount];
                ignoredPairB[n] = ignoredPairB[ignoredPairCount];
            }
            if (ignoresBikeCount <= 0 || Time.fixedTime - releasedAtFixedTime < bikeCollisionDelayS) return;
            for (int i = 0; i < PartCount; i++)
                if (ignoresBike[i] && !OverlapsBike(i)) SetIgnoreBike(i, false);
        }

        // ------------------------------------------------------------------ mounted contact sensors

        /// <summary>Sweeps the head sphere and the torso capsule from their pose at the previous physics step to the current
        /// one against the solid layers. A swept query cannot tunnel through a mirror or a sign post however fast the bike
        /// goes, and it also reports objects that moved into the rider. Allocation-free.</summary>
        void SweepMountedSensors()
        {
            if (!mountedContactSensors || mountedContactLayers.value == 0) { hasPrevSensorPose = false; return; }
            var headCol = (SphereCollider)colliders[(int)Part.Head];
            var torsoCol = (CapsuleCollider)colliders[(int)Part.Torso];
            Transform head = bones[(int)Part.Head], torso = bones[(int)Part.Torso];
            Vector3 headCentre = head.TransformPoint(headCol.center);
            Vector3 torsoCentre = torso.TransformPoint(torsoCol.center);
            float teleport = Mathf.Max(0.1f, sensorTeleportDistanceM);
            bool teleported = hasPrevSensorPose && (headCentre - prevHeadCentre).sqrMagnitude > teleport * teleport;
            if (!hasPrevSensorPose || teleported || Time.fixedTime - mountedAtFixedTime < mountedContactGraceS)
            {
                prevHeadCentre = headCentre; prevTorsoCentre = torsoCentre; hasPrevSensorPose = true;
                return;
            }
            int mask = mountedContactLayers.value;

            if (SweepSphere(prevHeadCentre, headCentre, headCol.radius, mask, out Collider hit, out Vector3 normal))
                ReportMountedContact(Part.Head, hit, normal);

            float half = Mathf.Max(0f, torsoCol.height * 0.5f - torsoCol.radius);
            Vector3 axis = torso.up * half;
            if (SweepCapsule(prevTorsoCentre, torsoCentre, axis, torsoCol.radius, mask, out hit, out normal))
                ReportMountedContact(Part.Torso, hit, normal);

            prevHeadCentre = headCentre;
            prevTorsoCentre = torsoCentre;
        }

        bool SweepSphere(Vector3 from, Vector3 to, float radius, int mask, out Collider hit, out Vector3 normal)
        {
            Vector3 delta = to - from;
            float dist = delta.magnitude;
            if (dist < 1e-3f)
            {
                normal = Vector3.zero;
                hit = Physics.OverlapSphereNonAlloc(to, radius, sensorOverlaps, mask, QueryTriggerInteraction.Ignore) > 0 ? sensorOverlaps[0] : null;
                return hit != null;
            }
            int n = Physics.SphereCastNonAlloc(from, radius, delta / dist, sensorHits, dist, mask, QueryTriggerInteraction.Ignore);
            return Nearest(n, out hit, out normal);
        }

        bool SweepCapsule(Vector3 from, Vector3 to, Vector3 halfAxis, float radius, int mask, out Collider hit, out Vector3 normal)
        {
            Vector3 delta = to - from;
            float dist = delta.magnitude;
            if (dist < 1e-3f)
            {
                normal = Vector3.zero;
                hit = Physics.OverlapCapsuleNonAlloc(to - halfAxis, to + halfAxis, radius, sensorOverlaps, mask, QueryTriggerInteraction.Ignore) > 0 ? sensorOverlaps[0] : null;
                return hit != null;
            }
            int n = Physics.CapsuleCastNonAlloc(from - halfAxis, from + halfAxis, radius, delta / dist, sensorHits, dist, mask, QueryTriggerInteraction.Ignore);
            return Nearest(n, out hit, out normal);
        }

        /// <summary>The first thing the sweep touched and the surface normal there. A hit at distance 0 means the volume
        /// already overlapped the collider at the start of the sweep; the engine then reports the reversed sweep direction
        /// instead of a surface normal, so none is passed on.</summary>
        bool Nearest(int count, out Collider hit, out Vector3 normal)
        {
            hit = null;
            normal = Vector3.zero;
            float bestDist = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (sensorHits[i].collider == null || sensorHits[i].distance >= bestDist) continue;
                hit = sensorHits[i].collider;
                bestDist = sensorHits[i].distance;
                normal = bestDist > 0f ? sensorHits[i].normal : Vector3.zero;
            }
            return hit != null;
        }

        void ReportMountedContact(Part part, Collider other, Vector3 normal)
        {
            if (released || !mounted || other == null) return;
            if (bikeRoot != null && other.transform.IsChildOf(bikeRoot)) return;      // never the bike itself, whatever the mask says
            mountedContactCount++;
            MountedContact?.Invoke(other, part, normal);
        }

        /// <summary>A released body part hit something (called by RagdollPart; tests can inject one without physics).</summary>
        public void ReportImpact(float impulsePerKg)
        {
            impactCount++;
            Impact?.Invoke(impulsePerKg);
        }
    }

    /// <summary>Collision relay on each ragdoll body part (raises RiderRagdoll.Impact once released).</summary>
    public sealed class RagdollPart : MonoBehaviour
    {
        public RiderRagdoll Owner;
        public Rigidbody Body;

        void OnCollisionEnter(Collision collision)
        {
            if (Owner == null || !Owner.IsReleased) return;
            float mass = Body != null ? Mathf.Max(0.5f, Body.mass) : 1f;
            Owner.ReportImpact(collision.impulse.magnitude / mass);
        }
    }
}
