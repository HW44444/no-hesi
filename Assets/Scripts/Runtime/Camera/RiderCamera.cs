using System;
using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Environment;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// The main gameplay camera. Third person (chase) and first person (helmet) modes driven by the
    /// Core camera models, a 0.35 s blend on switch, a crash cinematic that orbits the bike/rider
    /// midpoint, speed FOV, lean roll, suspension bumps, look-back, a chase-cam sphere-cast against
    /// the environment, and the motion-blur / visor-droplet values the post-processing and HUD read.
    ///
    /// Self-contained: add it to an empty GameObject and it configures the Camera (near 0.05, far 2500,
    /// HDR), tags it MainCamera, adds the AudioListener, the HelmetOverlay, the MotionBlurDriver and
    /// (optionally) the MinimapCamera. The player is resolved from GameServices lazily, so the camera
    /// tolerates being created before or after the bike. In first person the eye rides the mounted rider's
    /// head bone (design §4.1) when a RiderRagdoll is registered, else the bike's HeadAnchor.
    /// Registers itself as the Audio area's <see cref="ICameraViewSource"/> (live view mode and rider tuck).
    ///
    /// Sign conventions: Core angles use telemetry signs (lean/roll + right, pitch + up); Unity's local
    /// Z/X rotations are the opposite, so the conversion happens in ApplyPose and nowhere else.
    /// </summary>
    [DefaultExecutionOrder(300)]
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public sealed class RiderCamera : MonoBehaviour, ICameraViewSource
    {
        [Header("Mode")]
        [Tooltip("Mode used when no saved setting is available (or loading from settings is off).")] public CameraMode startMode = CameraMode.ThirdPerson;
        [Tooltip("Read the initial mode from the saved GameSettingsData when a save service is registered.")] public bool loadModeFromSettings = true;
        [Tooltip("Write the mode back to the saved settings (and save) whenever it changes.")] public bool persistModeToSettings = true;
        [Tooltip("Blend duration when switching modes (s). Design: 0.35.")] public float modeBlendS = 0.35f;
        [Tooltip("Largest frame delta fed to the models (s); protects the springs from hitches.")] public float maxFrameDtS = 0.1f;

        [Header("Camera setup")]
        [Tooltip("Near clip plane (m). 0.05 so the rider's arms and the tank stay visible from the helmet.")] public float nearClip = 0.05f;
        [Tooltip("Far clip plane (m).")] public float farClip = 2500f;
        [Tooltip("Allow HDR rendering on this camera.")] public bool allowHdr = true;
        [Tooltip("Tag the GameObject MainCamera so Camera.main finds it.")] public bool tagAsMainCamera = true;
        [Tooltip("Add an AudioListener when the scene has none.")] public bool addAudioListener = true;
        [Tooltip("Clear to the WeatherSystem background colour when no skybox is set.")] public bool useWeatherBackground = true;
        [Tooltip("Create the helmet overlay (UI Toolkit visor frame + individual droplets) as a child.")] public bool createHelmetOverlay = true;
        [Tooltip("Add the MotionBlurDriver (static blur value + speed-line fallback) to this camera.")] public bool createMotionBlurDriver = true;
        [Tooltip("Create the top-down MinimapCamera (a second camera rendering a 256×256 RenderTexture every frame) when none exists. Off by default: the HUD draws its minimap from the road centreline, so nothing displays that texture; turn it on only for a view that shows MinimapCamera.Instance.Texture.")] public bool createMinimapCamera = false;

        [Header("First-person eye")]
        [Tooltip("Ride the mounted rider's head bone (RiderRagdoll.Head) instead of the bike-fixed HeadAnchor. Design §4.1.")] public bool anchorToRiderHead = true;
        [Tooltip("Eye point relative to the centre of the rider's head, in the bike frame (m): x right, y up, z forward. The model adds its own forward offset on top.")] public Vector3 riderHeadEyeOffset = new Vector3(0f, 0.02f, 0f);
        [Tooltip("While the camera sits inside the rider's head, draw the head, helmet and visor as shadows only so they cannot block the view (they are restored in third person).")] public bool hideRiderHeadInFirstPerson = true;

        [Header("Rider tuck (published to the audio wind mix)")]
        [Tooltip("Speed from which the mounted rider tucks on their own (m/s); matches the rider pose model.")] public float autoTuckStartMs = 40f;
        [Tooltip("Speed at which the automatic tuck is complete (m/s).")] public float autoTuckFullMs = 55f;
        [Tooltip("Tuck reported with the rider weight fully back (low and back, but not behind the screen).")] [Range(0f, 1f)] public float tuckWhenWeightBack = 0.5f;
        [Tooltip("Smoothing rate of the published tuck (1/s).")] public float tuckDampLambda = 6f;

        [Header("Chase collision")]
        [Tooltip("Sphere-cast from the bike to the camera and pull it in front of obstacles.")] public bool collisionEnabled = true;
        [Tooltip("Radius of the collision sphere (m).")] public float collisionRadius = 0.25f;
        [Tooltip("Layers that push the camera in. Road is excluded on purpose (crests), Bike and Rider too.")] public LayerMask collisionMask = Layers.Mask(Layers.Default, Layers.Environment, Layers.Traffic, Layers.Police);
        [Tooltip("Smoothing rate of the pull-in distance (1/s); pulling in is instant, releasing uses this.")] public float collisionReleaseLambda = 6f;

        [Header("Tuning")]
        public ChaseCameraTuning chase = new ChaseCameraTuning();
        public FirstPersonTuning firstPerson = new FirstPersonTuning();
        public CrashCameraTuning crash = new CrashCameraTuning();
        public MotionBlurTuning motionBlur = new MotionBlurTuning();

        // ---- static surface for the UI overlay / post processing ----
        public static RiderCamera Current { get; private set; }
        public static event Action<CameraMode> ModeChanged;
        public static event Action<float> MotionBlurChanged;
        public static event Action<float> VisorDropletsChanged;
        public static event Action<bool> CrashViewChanged;

        // ---- state ----
        Camera cam;
        Transform cachedTransform;
        HelmetOverlay overlay;
        IPlayerMotorcycle player;
        MotorcycleController controller;
        IRiderInputSource polledInput;
        ChaseCameraModel chaseModel;
        FirstPersonCameraModel fpModel;
        CrashCameraModel crashModel;
        CameraMode mode;
        bool pendingToggle, prevPolledToggle, lookBackHeld;
        MotorcycleTelemetry telemetry;
        bool hasTelemetry;
        // blend
        bool blending;
        float blendElapsed;
        Vector3 blendFromPos;
        Quaternion blendFromRot;
        float blendFromFov;
        // crash focus
        readonly System.Collections.Generic.List<Rigidbody> riderBodies = new System.Collections.Generic.List<Rigidbody>(16);
        Rigidbody riderPelvis, riderHead;
        bool crashView;
        Quaternion crashHeadRot;
        // collision
        readonly RaycastHit[] hits = new RaycastHit[8];
        float collisionPullIn;
        // velocity
        Vector3 prevPos, camVelocity;
        bool hasPrevPos;
        // first-person eye / tuck
        RiderRagdoll ragdoll;
        Transform riderHeadBone;
        SphereCollider riderHeadSphere;
        Renderer[] riderHeadRenderers;
        UnityEngine.Rendering.ShadowCastingMode[] riderHeadShadowModes;
        bool riderHeadHidden;
        float tuck;

        // ---- public surface ----
        public CameraMode Mode => mode;
        public bool IsCrashView => crashView;
        public bool IsBlending => blending;
        public float MotionBlurIntensity { get; private set; }
        public float VisorDropletAmount { get; private set; }
        public float LookBack01 => fpModel != null ? fpModel.LookBack01 : 0f;
        public Camera Camera => cam;
        public HelmetOverlay Overlay => overlay;
        public IPlayerMotorcycle Player => player;
        public ChaseCameraModel ChaseModel => chaseModel;
        public FirstPersonCameraModel FirstPersonModel => fpModel;
        public CrashCameraModel CrashModel => crashModel;
        public Vector3 CrashFocus { get; private set; }
        public Vector3 Velocity => camVelocity;
        public float CurrentSpeedMs => hasTelemetry ? Mathf.Abs(telemetry.SpeedMs) : (player != null ? player.Velocity.magnitude : 0f);
        /// <summary>0..1 how far the rider is tucked out of the wind (weight forward or the high-speed tuck), smoothed.</summary>
        public float Tuck01 => tuck;
        /// <summary>True while the first-person eye rides the mounted rider's head bone (false: the bike's HeadAnchor).</summary>
        public bool EyeOnRiderHead { get; private set; }

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            cachedTransform = transform;
            cam = GetComponent<Camera>();
            cam.nearClipPlane = nearClip;
            cam.farClipPlane = farClip;
            cam.allowHDR = allowHdr;
            cam.cullingMask &= ~(1 << Layers.Minimap);
            if (tagAsMainCamera) gameObject.tag = "MainCamera";
            if (addAudioListener && GetComponent<AudioListener>() == null && FindFirstObjectByType<AudioListener>() == null) gameObject.AddComponent<AudioListener>();

            chaseModel = new ChaseCameraModel(chase.ToSettings());
            fpModel = new FirstPersonCameraModel(firstPerson.ToSettings());
            crashModel = new CrashCameraModel(crash.ToSettings());
            mode = startMode;
            cam.fieldOfView = chase.fovMinDeg;

            if (createHelmetOverlay)
            {
                var go = new GameObject("HelmetOverlay");
                go.transform.SetParent(cachedTransform, false);
                overlay = go.AddComponent<HelmetOverlay>();
                overlay.SetVisible(false);
            }
            if (createMotionBlurDriver && GetComponent<MotionBlurDriver>() == null) gameObject.AddComponent<MotionBlurDriver>();
            if (createMinimapCamera && MinimapCamera.Instance == null && FindFirstObjectByType<MinimapCamera>() == null)
            {
                var go = new GameObject("MinimapCamera");
                go.AddComponent<MinimapCamera>();
            }
            Current = this;
        }

        void OnEnable()
        {
            GameServices.Register<ICameraViewSource>(this);
            RunEvents.Crashed += OnCrashed;
            RunEvents.RunStarted += OnRunStarted;
            if (loadModeFromSettings)
            {
                var save = GameServices.Save;
                if (save != null && save.Data != null && save.Data.settings != null) mode = save.Data.settings.cameraMode;
            }
            ResolvePlayer();
            if (overlay != null) overlay.SetVisible(mode == CameraMode.FirstPerson && !crashView);
        }

        void OnDisable()
        {
            RunEvents.Crashed -= OnCrashed;
            RunEvents.RunStarted -= OnRunStarted;
            DetachController();
            SetRiderHeadHidden(false);
            if (ReferenceEquals(GameServices.Get<ICameraViewSource>(), this)) GameServices.Unregister<ICameraViewSource>();
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
        }

        // ------------------------------------------------------------------ wiring

        /// <summary>Injects the bike explicitly (bootstraps may call this; otherwise GameServices.Player is used).</summary>
        public void SetPlayer(IPlayerMotorcycle p)
        {
            if (ReferenceEquals(p, player)) return;
            DetachController();
            player = p;
            controller = p as MotorcycleController;
            if (controller != null) controller.TelemetryUpdated += OnTelemetry;
            hasTelemetry = false;
            chaseModel.Reset();
            fpModel.Reset();
        }

        void ResolvePlayer()
        {
            var p = GameServices.Player;
            if (p != null && !ReferenceEquals(p, player)) SetPlayer(p);
            else if (p == null && player is UnityEngine.Object o && o == null) { DetachController(); player = null; }
            if (polledInput == null) polledInput = GameServices.Input;
        }

        void DetachController()
        {
            if (controller != null) controller.TelemetryUpdated -= OnTelemetry;
            controller = null;
        }

        void OnTelemetry(MotorcycleTelemetry t)
        {
            telemetry = t;
            hasTelemetry = true;
            if (controller == null) return;
            var inp = controller.LastInput;
            if (inp.CameraToggle) pendingToggle = true;
            lookBackHeld = inp.LookBack;
        }

        void OnCrashed(CrashInfo info)
        {
            if (!crashView) BeginCrashView();
        }

        void OnRunStarted()
        {
            if (crashView) EndCrashView();
            chaseModel.Reset();
            fpModel.Reset();
            blending = false;
        }

        // ------------------------------------------------------------------ mode

        public void ToggleMode() => SetMode(mode == CameraMode.ThirdPerson ? CameraMode.FirstPerson : CameraMode.ThirdPerson);

        /// <summary>Switches the mode with the blend (or instantly), persists it to the settings and raises ModeChanged.</summary>
        public void SetMode(CameraMode newMode, bool instant = false)
        {
            if (newMode == mode) return;
            if (!instant && modeBlendS > 0f && hasPrevPos)
            {
                blending = true;
                blendElapsed = 0f;
                blendFromPos = cachedTransform.position;
                blendFromRot = cachedTransform.rotation;
                blendFromFov = cam.fieldOfView;
            }
            else blending = false;
            mode = newMode;
            fpModel.Reset();
            if (mode == CameraMode.ThirdPerson) chaseModel.SnapTo(ToCam(cachedTransform.position));
            if (persistModeToSettings)
            {
                var save = GameServices.Save;
                if (save != null && save.Data != null && save.Data.settings != null && save.Data.settings.cameraMode != mode)
                {
                    save.Data.settings.cameraMode = mode;
                    save.Save();
                }
            }
            if (overlay != null) overlay.SetVisible(mode == CameraMode.FirstPerson && !crashView);
            ModeChanged?.Invoke(mode);
        }

        // ------------------------------------------------------------------ crash view

        void BeginCrashView()
        {
            crashView = true;
            CollectRiderBodies();
            CrashFocus = ComputeCrashFocus();
            crashModel.Begin(ToCam(cachedTransform.position), ToCam(camVelocity), ToCam(CrashFocus), cam.fieldOfView);
            crashHeadRot = cachedTransform.rotation;
            if (overlay != null) overlay.SetVisible(false);
            CrashViewChanged?.Invoke(true);
        }

        void EndCrashView()
        {
            crashView = false;
            crashModel.End();
            riderBodies.Clear();
            riderPelvis = riderHead = null;
            chaseModel.SnapTo(ToCam(cachedTransform.position));
            fpModel.Reset();
            if (overlay != null) overlay.SetVisible(mode == CameraMode.FirstPerson);
            CrashViewChanged?.Invoke(false);
        }

        /// <summary>One-off scan at crash time: every Rigidbody on the Rider layer, the heaviest is the pelvis, one named *Head* is the head.</summary>
        void CollectRiderBodies()
        {
            riderBodies.Clear();
            riderPelvis = riderHead = null;
            var all = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
            float heaviest = -1f;
            for (int i = 0; i < all.Length; i++)
            {
                var rb = all[i];
                if (rb == null || rb.gameObject.layer != Layers.Rider) continue;
                riderBodies.Add(rb);
                if (rb.mass > heaviest) { heaviest = rb.mass; riderPelvis = rb; }
                if (riderHead == null && rb.name.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0) riderHead = rb;
            }
        }

        Vector3 BikeFocusPoint()
        {
            if (player == null) return cachedTransform.position + cachedTransform.forward * 3f;
            var body = player.Body;
            return body != null ? body.worldCenterOfMass : player.Transform.position;
        }

        Vector3 ComputeCrashFocus()
        {
            var bike = BikeFocusPoint();
            if (riderPelvis != null) return (bike + riderPelvis.worldCenterOfMass) * 0.5f;
            return bike;
        }

        // ------------------------------------------------------------------ frame

        void LateUpdate()
        {
            ResolvePlayer();
            float dt = Mathf.Clamp(Time.deltaTime, 0f, Mathf.Max(0.001f, maxFrameDtS));

            // Camera toggle: through the controller's consumed input when it exists, otherwise a rising edge on the polled source.
            if (controller == null && polledInput != null)
            {
                var cur = polledInput.Current;
                if (cur.CameraToggle && !prevPolledToggle) pendingToggle = true;
                prevPolledToggle = cur.CameraToggle;
                lookBackHeld = cur.LookBack;
            }
            if (pendingToggle) { pendingToggle = false; ToggleMode(); }

            // Crash view follows the bike's crashed flag (the Crash area raises RunEvents.Crashed as well).
            if (player != null)
            {
                if (player.IsCrashed && !crashView) BeginCrashView();
                else if (!player.IsCrashed && crashView) EndCrashView();
            }

            Vector3 pos; Quaternion rot; float fov;
            if (player == null || crashView || mode != CameraMode.FirstPerson) EyeOnRiderHead = false;
            if (player == null)
            {
                pos = cachedTransform.position; rot = cachedTransform.rotation; fov = cam.fieldOfView;
            }
            else if (crashView)
            {
                CrashFocus = ComputeCrashFocus();
                if (mode == CameraMode.FirstPerson && riderHead != null) CrashHeadPose(dt, out pos, out rot, out fov);
                else CrashOrbitPose(dt, out pos, out rot, out fov);
            }
            else if (mode == CameraMode.FirstPerson) FirstPersonPose(dt, out pos, out rot, out fov);
            else ChasePose(dt, out pos, out rot, out fov);

            if (blending)
            {
                blendElapsed += dt;
                float w = CameraRigMath.BlendWeight(blendElapsed, modeBlendS);
                pos = Vector3.LerpUnclamped(blendFromPos, pos, w);
                rot = Quaternion.Slerp(blendFromRot, rot, w);
                fov = Mathf.Lerp(blendFromFov, fov, w);
                if (w >= 1f) blending = false;
            }

            cachedTransform.SetPositionAndRotation(pos, rot);
            cam.fieldOfView = fov;
            // The camera is inside the rider's head in the helmet view (mounted eye, or riding the head after a crash).
            bool onHead = mode == CameraMode.FirstPerson && player != null && (crashView ? riderHead != null : EyeOnRiderHead);
            SetRiderHeadHidden(hideRiderHeadInFirstPerson && onHead);

            if (hasPrevPos && dt > 0f) camVelocity = (pos - prevPos) / dt;
            prevPos = pos;
            hasPrevPos = true;

            UpdateEffects(dt);
            UpdateBackground();
        }

        // ------------------------------------------------------------------ poses

        void ChasePose(float dt, out Vector3 pos, out Quaternion rot, out float fov)
        {
            var bikeT = player.Transform;
            var input = new ChaseCameraInput
            {
                BikePosition = ToCam(bikeT.position),
                BikeForward = ToCam(bikeT.forward),
                Velocity = ToCam(player.Velocity),
                SpeedMs = hasTelemetry ? telemetry.SpeedMs : Vector3.Dot(player.Velocity, bikeT.forward),
                LeanDeg = hasTelemetry ? telemetry.LeanDeg : 0f,
                PitchDeg = hasTelemetry ? telemetry.PitchDeg : 0f,
                LongAccelMs2 = hasTelemetry ? telemetry.LongitudinalAccel : 0f,
                Dt = dt,
            };
            var pose = chaseModel.Step(input);
            pos = ToUnity(pose.Position);
            var look = ToUnity(pose.LookTarget);

            if (collisionEnabled) pos = ResolveCollision(bikeT.position + Vector3.up * chase.lookHeightM, pos, dt);

            var dir = look - pos;
            if (dir.sqrMagnitude < 1e-6f) dir = bikeT.forward;
            rot = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.AngleAxis(-pose.RollDeg, Vector3.forward);
            fov = pose.FovDeg;
        }

        void FirstPersonPose(float dt, out Vector3 pos, out Quaternion rot, out float fov)
        {
            var bikeT = player.Transform;
            var bikeRot = bikeT.rotation;
            var input = new FirstPersonInput
            {
                SpeedMs = hasTelemetry ? telemetry.SpeedMs : Vector3.Dot(player.Velocity, bikeT.forward),
                LeanDeg = hasTelemetry ? telemetry.LeanDeg : 0f,
                LongAccelMs2 = hasTelemetry ? telemetry.LongitudinalAccel : 0f,
                SuspensionFront01 = hasTelemetry ? telemetry.SuspensionFront01 : 0f,
                SuspensionRear01 = hasTelemetry ? telemetry.SuspensionRear01 : 0f,
                LookBack = lookBackHeld,
                Dt = dt,
            };
            var pose = fpModel.Step(input);
            var head = HeadAnchorPosition(bikeT);
            pos = head + bikeRot * ToUnity(pose.LocalOffset);
            rot = bikeRot * Quaternion.Euler(-pose.PitchOffsetDeg, pose.YawOffsetDeg, -pose.RollRelativeToBikeDeg);
            fov = pose.FovDeg;
        }

        /// <summary>
        /// The eye point: the mounted rider's head bone (it moves with the rider's tuck, weight shift and hang-off,
        /// posed earlier in this LateUpdate by the ragdoll), else the bike-fixed HeadAnchor, else seat + 0.75 m.
        /// </summary>
        Vector3 HeadAnchorPosition(Transform bikeT)
        {
            EyeOnRiderHead = false;
            if (anchorToRiderHead)
            {
                ResolveRagdoll();
                if (ragdoll != null && riderHeadBone != null && ragdoll.IsMounted && (controller == null || ReferenceEquals(ragdoll.Controller, controller)))
                {
                    EyeOnRiderHead = true;
                    // The head bone sits at the neck; the head's sphere collider gives the centre of the head.
                    Vector3 centre = riderHeadSphere != null ? riderHeadBone.TransformPoint(riderHeadSphere.center) : riderHeadBone.position;
                    return centre + bikeT.rotation * riderHeadEyeOffset;
                }
            }
            if (controller != null && controller.HeadAnchor != null) return controller.HeadAnchor.position;
            float seat = player.Spec != null ? player.Spec.seatHeightM : 0.83f;
            return bikeT.TransformPoint(new Vector3(0f, seat + 0.75f, 0.1f));
        }

        /// <summary>Follows the registered RiderRagdoll (one lookup per frame; the head's renderers are collected once per ragdoll).</summary>
        void ResolveRagdoll()
        {
            var r = GameServices.Get<RiderRagdoll>();
            if (ReferenceEquals(r, ragdoll) && (r == null || riderHeadBone != null)) return;
            SetRiderHeadHidden(false);
            ragdoll = r;
            riderHeadBone = null; riderHeadSphere = null; riderHeadRenderers = null; riderHeadShadowModes = null;
            if (r == null || !r.IsBuilt || r.Head == null) return;
            riderHeadBone = r.Head;
            riderHeadSphere = r.GetCollider(RiderRagdoll.Part.Head) as SphereCollider;
            riderHeadRenderers = riderHeadBone.GetComponentsInChildren<Renderer>(true);
            riderHeadShadowModes = new UnityEngine.Rendering.ShadowCastingMode[riderHeadRenderers.Length];
        }

        /// <summary>Head, helmet and visor renderers as shadows only (hidden from every camera, still casting) or back to how they were.</summary>
        void SetRiderHeadHidden(bool hidden)
        {
            if (hidden == riderHeadHidden || riderHeadRenderers == null) { if (riderHeadRenderers == null) riderHeadHidden = false; return; }
            riderHeadHidden = hidden;
            for (int i = 0; i < riderHeadRenderers.Length; i++)
            {
                var r = riderHeadRenderers[i];
                if (r == null) continue;
                if (hidden) { riderHeadShadowModes[i] = r.shadowCastingMode; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly; }
                else r.shadowCastingMode = riderHeadShadowModes[i];
            }
        }

        void CrashOrbitPose(float dt, out Vector3 pos, out Quaternion rot, out float fov)
        {
            var pose = crashModel.Step(ToCam(CrashFocus), dt);
            pos = ToUnity(pose.Position);
            var dir = ToUnity(pose.LookTarget) - pos;
            if (dir.sqrMagnitude < 1e-6f) dir = cachedTransform.forward;
            rot = Quaternion.LookRotation(dir, Vector3.up);
            fov = pose.FovDeg;
        }

        /// <summary>First person after a crash: ride the rider's head body (smoothed rotation) so the helmet cam tumbles with it.</summary>
        void CrashHeadPose(float dt, out Vector3 pos, out Quaternion rot, out float fov)
        {
            var headRot = riderHead.rotation;
            crashHeadRot = Quaternion.Slerp(crashHeadRot, headRot, 1f - Mathf.Exp(-crash.headFollowLambda * dt));
            pos = riderHead.worldCenterOfMass + crashHeadRot * crash.headEyeOffset;
            rot = crashHeadRot;
            fov = fpModel.Fov(riderHead.GetPointVelocity(riderHead.worldCenterOfMass).magnitude);
        }

        Vector3 ResolveCollision(Vector3 pivot, Vector3 desired, float dt)
        {
            var delta = desired - pivot;
            float dist = delta.magnitude;
            if (dist < 1e-4f) return desired;
            var dir = delta / dist;
            int n = Physics.SphereCastNonAlloc(pivot, collisionRadius, dir, hits, dist, collisionMask, QueryTriggerInteraction.Ignore);
            float nearest = dist;
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                if (h.distance <= 0f) continue;            // started inside: ignore
                if (player != null && h.rigidbody != null && h.rigidbody == player.Body) continue;
                if (h.distance < nearest) nearest = h.distance;
            }
            float pullTarget = dist - nearest;
            // Pull in instantly, release smoothly.
            collisionPullIn = pullTarget > collisionPullIn ? pullTarget : Mathf.Lerp(collisionPullIn, pullTarget, 1f - Mathf.Exp(-collisionReleaseLambda * dt));
            float clamped = Mathf.Max(0.3f, dist - collisionPullIn);
            return pivot + dir * clamped;
        }

        // ------------------------------------------------------------------ effects

        void UpdateEffects(float dt)
        {
            float speed = CurrentSpeedMs;
            float tuckTarget = player != null && !crashView && hasTelemetry ? CameraRigMath.RiderTuck01(telemetry.RiderWeight, speed, autoTuckStartMs, autoTuckFullMs, tuckWhenWeightBack) : 0f;
            tuck = MathUtil.Damp(tuck, tuckTarget, tuckDampLambda, dt);
            bool enabled = motionBlur.ignoreSettings || BlurAllowedBySettings();
            float scale = mode == CameraMode.FirstPerson ? 1f : motionBlur.thirdPersonScale;
            float blur = CameraRigMath.MotionBlurIntensity(speed, motionBlur.startMs, motionBlur.fullMs, motionBlur.maxIntensity, scale, enabled, crashView);
            if (!Mathf.Approximately(blur, MotionBlurIntensity))
            {
                MotionBlurIntensity = blur;
                MotionBlurChanged?.Invoke(blur);
            }
            MotionBlurDriver.Report(blur, enabled);

            var weather = GameServices.Weather;
            float drops = weather != null ? Mathf.Clamp01(weather.VisorDroplets) : 0f;
            if (!Mathf.Approximately(drops, VisorDropletAmount))
            {
                VisorDropletAmount = drops;
                VisorDropletsChanged?.Invoke(drops);
            }

            if (overlay != null)
            {
                overlay.DropletAmount = drops;
                overlay.SpeedMs = speed;
            }
        }

        static bool BlurAllowedBySettings()
        {
            var save = GameServices.Save;
            if (save == null || save.Data == null || save.Data.settings == null) return true;
            var s = save.Data.settings;
            return s.motionBlur && s.graphicsTier != GraphicsTier.Low;
        }

        void UpdateBackground()
        {
            if (!useWeatherBackground) return;
            if (RenderSettings.skybox != null)
            {
                if (cam.clearFlags != CameraClearFlags.Skybox) cam.clearFlags = CameraClearFlags.Skybox;
                return;
            }
            if (cam.clearFlags != CameraClearFlags.SolidColor) cam.clearFlags = CameraClearFlags.SolidColor;
            if (GameServices.Weather is WeatherSystem ws) cam.backgroundColor = ws.BackgroundColor;
        }

        // ------------------------------------------------------------------ conversions

        static CamVec3 ToCam(Vector3 v) => new CamVec3(v.x, v.y, v.z);
        static Vector3 ToUnity(CamVec3 v) => new Vector3(v.X, v.Y, v.Z);
    }
}
