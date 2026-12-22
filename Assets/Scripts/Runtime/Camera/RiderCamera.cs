using System;
using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Environment;
using NoHesi.Progression;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// The main gameplay camera. Third person (chase) and first person (helmet) modes driven by the
    /// Core camera models, a 0.35 s blend on switch, a crash cinematic that orbits the thrown rider
    /// (shaken by the severity of the impact), speed FOV, lean roll, suspension bumps, look-back, a chase-cam sphere-cast against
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
    /// Z/X rotations are the opposite. The chase and shake rolls are negated here; the helmet view's rotation
    /// comes out of the Core model already converted (CamQuat).
    /// </summary>
    [DefaultExecutionOrder(300)]
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public sealed class RiderCamera : MonoBehaviour, ICameraViewSource
    {
        [Header("Mode")]
        [Tooltip("Mode used when no saved setting is available (or loading from settings is off).")] public CameraMode startMode = CameraMode.ThirdPerson;
        [Tooltip("Read the initial mode from the saved GameSettingsData when a save service is registered.")] public bool loadModeFromSettings = true;
        [Tooltip("Write the mode back to the saved settings whenever it changes. The save file itself is written when the run is paused or over: a file write while riding is a frame hitch.")] public bool persistModeToSettings = true;
        [Tooltip("Blend duration when switching modes (s). Design: 0.35.")] public float modeBlendS = 0.35f;
        [Tooltip("Largest frame delta fed to the models (s); protects the springs from hitches.")] public float maxFrameDtS = 0.1f;
        [Tooltip("The bike moving at least this far in one frame (m) is a reset or respawn: the camera cuts to it instead of flying across the level.")] public float teleportMinM = 5f;
        [Tooltip("...and at least this many times further than its speed explains.")] public float teleportSpeedFactor = 3f;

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
        [Tooltip("While the camera sits inside the rider's head, draw the head, helmet and visor as shadows only so they cannot block the view.")] public bool hideRiderHeadInFirstPerson = true;
        [Tooltip("The head is hidden only while the camera is within this distance of its centre (m), so it stays visible during the blend to and from the chase view.")] public float hideRiderHeadWithinM = 0.3f;

        [Header("Rider tuck (published to the audio wind mix)")]
        [Tooltip("Speed from which the mounted rider tucks on their own (m/s); matches the rider pose model.")] public float autoTuckStartMs = 40f;
        [Tooltip("Speed at which the automatic tuck is complete (m/s).")] public float autoTuckFullMs = 55f;
        [Tooltip("Tuck reported with the rider weight fully back (low and back, but not behind the screen).")] [Range(0f, 1f)] public float tuckWhenWeightBack = 0.5f;
        [Tooltip("Smoothing rate of the published tuck (1/s).")] public float tuckDampLambda = 6f;

        [Header("Collision (chase and crash view)")]
        [Tooltip("Sphere-cast from the bike (the crash focus after a crash) to the camera and pull it in front of obstacles; also stops the crash free flight at walls and vehicles.")] public bool collisionEnabled = true;
        [Tooltip("Radius of the collision sphere (m).")] public float collisionRadius = 0.25f;
        [Tooltip("Layers that push the camera in. Road is excluded on purpose (crests), Bike and Rider too.")] public LayerMask collisionMask = Layers.Mask(Layers.Default, Layers.Environment, Layers.Traffic, Layers.Police);
        [Tooltip("Smoothing rate of the pull-in distance (1/s); pulling in is instant, releasing uses this.")] public float collisionReleaseLambda = 6f;
        [Tooltip("Closest an obstacle may push the camera to its pivot (m).")] public float collisionMinDistance = 0.3f;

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
        ImpactShakeModel shakeModel;
        CameraMode mode;
        bool pendingToggle, prevPolledToggle, lookBackHeld;
        MotorcycleTelemetry telemetry;
        bool hasTelemetry;
        // blend
        bool blending;
        float blendElapsed;
        Vector3 blendFromOffset;        // relative to the bike, so the blend travels with it
        Quaternion blendFromRot;
        float blendFromFov;
        // crash view
        Rigidbody riderPelvis, riderHead;
        bool crashView;
        bool crashOnHead;               // first person: still riding the rider's head
        float crashOnHeadS;
        float crashSeverity = -1f;      // announced by RunEvents.Crashed for the crash view about to start; below 0 = none
        Vector3 crashPos;               // the crash shot without the shake
        Quaternion crashRot;
        float crashFov;
        Vector3 rideVelocity;           // the bike's velocity one frame ago while riding; kept through a crash
        // collision
        readonly RaycastHit[] hits = new RaycastHit[16];
        CameraPullIn chasePullIn, crashPullIn;
        // frame history
        Vector3 prevBikePos;
        bool hasPrevBikePos;
        bool hasPose;                   // the camera has been placed at least once
        bool settingsSaveDirty;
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
        /// <summary>First person after a crash: true while the view still rides the rider's head, before it detaches.</summary>
        public bool IsCrashHeadCam => crashView && crashOnHead;
        public ImpactShakeModel ImpactShake => shakeModel;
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
            cam.cullingMask &= ~(1 << Layers.Minimap);
            if (tagAsMainCamera) gameObject.tag = "MainCamera";
            if (addAudioListener && GetComponent<AudioListener>() == null && FindFirstObjectByType<AudioListener>() == null) gameObject.AddComponent<AudioListener>();

            chaseModel = new ChaseCameraModel();
            fpModel = new FirstPersonCameraModel();
            crashModel = new CrashCameraModel();
            shakeModel = new ImpactShakeModel();
            ApplyTuning();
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

        /// <summary>Hands the Inspector values to the camera and the models (at start, and live when they are edited in play mode).</summary>
        public void ApplyTuning()
        {
            cam.nearClipPlane = nearClip;
            cam.farClipPlane = farClip;
            cam.allowHDR = allowHdr;
            chaseModel.Settings = chase.ToSettings();
            fpModel.Settings = firstPerson.ToSettings();
            crashModel.Settings = crash.ToSettings();
            shakeModel.Settings = crash.ToShakeSettings();
        }

        void OnValidate()
        {
            if (shakeModel != null) ApplyTuning();
        }

        void OnEnable()
        {
            GameServices.Register<ICameraViewSource>(this);
            RunEvents.Crashed += OnCrashed;
            RunEvents.RunStarted += OnRunStarted;
            RunEvents.RunEnded += OnRunEnded;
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
            RunEvents.RunEnded -= OnRunEnded;
            FlushSettingsSave(true);
            if (crashView) EndCrashView();
            // Forget the bike as well: OnEnable then goes through SetPlayer again and re-subscribes to its telemetry.
            DetachController();
            player = null;
            hasTelemetry = false;
            pendingToggle = lookBackHeld = false;
            CutToPlayer();
            hasPose = false;
            SetRiderHeadHidden(false);
            if (overlay != null) overlay.SetVisible(false);
            if (Current == this) { SetMotionBlur(0f); MotionBlurDriver.Report(0f, MotionBlurDriver.BlurEnabled); }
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
            CutToPlayer();
        }

        /// <summary>The next frame places the camera at its ideal pose: new bike, respawn, run start, end of the crash view.</summary>
        void CutToPlayer()
        {
            chaseModel.Reset();
            fpModel.Reset();
            chasePullIn.Reset();
            blending = false;
            hasPrevBikePos = false;
            rideVelocity = Vector3.zero;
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

        /// <summary>Every physics step: the one-shot inputs the controller consumed. The values themselves are read once per frame.</summary>
        void OnTelemetry(MotorcycleTelemetry t)
        {
            if (controller == null) return;
            var inp = controller.LastInput;
            if (inp.CameraToggle) pendingToggle = true;
            lookBackHeld = inp.LookBack;
        }

        void OnCrashed(CrashInfo info)
        {
            // The view starts in LateUpdate from the bike's crashed flag, once the physics step has moved the released rider.
            if (!crashView) crashSeverity = info.Severity;
            else if (shakeModel.Severity01 <= 0f) shakeModel.Begin(info.Severity);
        }

        void OnRunStarted()
        {
            if (crashView) EndCrashView();
            crashSeverity = -1f;
            CutToPlayer();
        }

        /// <summary>The SaveSystem writes the file when it credits the run, and that write carries the changed mode.</summary>
        void OnRunEnded(RunSummary summary)
        {
            var saveSystem = SaveSystem.Instance;
            if (saveSystem != null && saveSystem.autoSaveOnRunEnd && ReferenceEquals(GameServices.Save, saveSystem)) settingsSaveDirty = false;
        }

        /// <summary>Writes a changed view mode once no run is being ridden (paused, ended, or no run clock); 'force' writes regardless.</summary>
        void FlushSettingsSave(bool force)
        {
            if (!settingsSaveDirty) return;
            var run = GameServices.Run;
            if (!force && run != null && run.IsRunning && Time.timeScale > 0f) return;
            settingsSaveDirty = false;
            var save = GameServices.Save;
            if (save != null) save.Save();
        }

        // ------------------------------------------------------------------ mode

        public void ToggleMode() => SetMode(mode == CameraMode.ThirdPerson ? CameraMode.FirstPerson : CameraMode.ThirdPerson);

        /// <summary>
        /// Switches the mode with the blend (or instantly; always instantly while paused, where a blend could not run),
        /// persists it to the settings and raises ModeChanged. The crash cinematic keeps its shot and only leaves the helmet.
        /// </summary>
        public void SetMode(CameraMode newMode, bool instant = false)
        {
            if (newMode == mode) return;
            blending = !instant && modeBlendS > 0f && hasPose && player != null && !crashView && Time.timeScale > 0f;
            if (blending)
            {
                blendElapsed = 0f;
                blendFromOffset = cachedTransform.position - player.Transform.position;
                blendFromRot = cachedTransform.rotation;
                blendFromFov = cam.fieldOfView;
            }
            mode = newMode;
            // Both models start at their ideal pose; the blend alone carries the view over.
            fpModel.Reset();
            chaseModel.Reset();
            chasePullIn.Reset();
            if (persistModeToSettings)
            {
                var save = GameServices.Save;
                if (save != null && save.Data != null && save.Data.settings != null && save.Data.settings.cameraMode != mode)
                {
                    save.Data.settings.cameraMode = mode;
                    settingsSaveDirty = true;
                }
            }
            if (overlay != null) overlay.SetVisible(mode == CameraMode.FirstPerson && !crashView);
            ModeChanged?.Invoke(mode);
        }

        // ------------------------------------------------------------------ crash view

        void BeginCrashView()
        {
            // Without an announced severity (somebody only set the crashed flag) the crash system may still know it.
            float severity = crashSeverity;
            if (severity < 0f)
            {
                var system = GameServices.Get<CrashSystem>();
                severity = system != null && system.HasCrashed ? system.LastCrash.Severity : 0f;
            }
            crashSeverity = -1f;

            crashPos = cachedTransform.position;
            crashRot = cachedTransform.rotation;
            crashFov = cam.fieldOfView;
            ResolveRiderBodies();
            CrashFocus = ComputeCrashFocus();
            // The helmet view rides the head for a moment first; a view that is still blending into the helmet detaches at once.
            crashOnHead = mode == CameraMode.FirstPerson && riderHead != null && !blending && hasPose && crash.headCamS > 0f;
            crashOnHeadS = 0f;
            blending = false;
            crashView = true;
            shakeModel.Begin(severity);
            if (!crashOnHead) BeginCrashOrbit(rideVelocity, true);
            if (overlay != null) overlay.SetVisible(false);
            CrashViewChanged?.Invoke(true);
        }

        /// <summary>The camera detaches with 'velocity' (its velocity while riding is the bike's) and heads for the orbit.</summary>
        void BeginCrashOrbit(Vector3 velocity, bool freeFlight)
        {
            crashOnHead = false;
            crashPullIn.Reset();
            crashModel.Begin(ToCam(crashPos), ToCam(velocity), ToCam(CrashFocus), ToCam(CrashFocusVelocity()), ToCam(rideVelocity), crashFov, freeFlight);
        }

        void EndCrashView()
        {
            crashView = crashOnHead = false;
            crashModel.End();
            shakeModel.End();
            riderPelvis = riderHead = null;
            CutToPlayer();
            if (overlay != null) overlay.SetVisible(mode == CameraMode.FirstPerson);
            CrashViewChanged?.Invoke(false);
        }

        /// <summary>
        /// The rider's pelvis and head bodies: from the registered RiderRagdoll; without one, a one-off scan of the Rider
        /// layer (heaviest body = the trunk, one named *Head* = the head).
        /// </summary>
        void ResolveRiderBodies()
        {
            riderPelvis = riderHead = null;
            var r = GameServices.Get<RiderRagdoll>();
            if (r != null && r.IsBuilt && (controller == null || ReferenceEquals(r.Controller, controller)))
            {
                riderPelvis = r.Pelvis;
                riderHead = r.GetBody(RiderRagdoll.Part.Head);
                return;
            }
            var all = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
            float heaviest = -1f;
            for (int i = 0; i < all.Length; i++)
            {
                var rb = all[i];
                if (rb == null || rb.gameObject.layer != Layers.Rider) continue;
                if (rb.mass > heaviest) { heaviest = rb.mass; riderPelvis = rb; }
                if (riderHead == null && rb.name.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0) riderHead = rb;
            }
        }

        /// <summary>
        /// Centre of mass where the body is drawn this frame. Rigidbody.worldCenterOfMass and Rigidbody.rotation are the
        /// last physics pose, which moves in 100 Hz steps against the interpolated picture.
        /// </summary>
        static Vector3 RenderedCentre(Rigidbody body) => body.transform.TransformPoint(body.centerOfMass);

        Vector3 ComputeCrashFocus()
        {
            var body = player.Body;
            Vector3 bike = body != null ? RenderedCentre(body) : player.Transform.position;
            if (riderPelvis == null) return bike;
            return ToUnity(CameraRigMath.CrashFocus(ToCam(RenderedCentre(riderPelvis)), ToCam(bike), crash.focusBikePullM));
        }

        Vector3 CrashFocusVelocity() => riderPelvis != null ? riderPelvis.GetPointVelocity(riderPelvis.worldCenterOfMass) : player.Velocity;

        // ------------------------------------------------------------------ frame

        void LateUpdate()
        {
            ResolvePlayer();
            FlushSettingsSave(false);
            if (controller != null) { telemetry = controller.Telemetry; hasTelemetry = true; }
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

                // A respawn or scenario reset: cut to the new place.
                var bikePos = player.Transform.position;
                float speed = Mathf.Max(player.Velocity.magnitude, rideVelocity.magnitude);
                if (!crashView && hasPrevBikePos && CameraRigMath.IsTeleport(Vector3.Distance(bikePos, prevBikePos), speed, Time.deltaTime, teleportMinM, teleportSpeedFactor)) CutToPlayer();
                prevBikePos = bikePos;
                hasPrevBikePos = true;
                if (!crashView) rideVelocity = player.Velocity;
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
                if (crashOnHead && (riderHead == null || mode != CameraMode.FirstPerson || crashOnHeadS >= crash.headCamS)) BeginCrashOrbit(CrashFocusVelocity(), false);
                if (crashOnHead) CrashHeadPose(dt);
                else CrashOrbitPose(dt);
                shakeModel.Step(dt);
                pos = crashPos + crashRot * ToUnity(shakeModel.Offset);
                rot = crashRot * Quaternion.AngleAxis(-shakeModel.RollDeg, Vector3.forward);
                fov = crashFov;
            }
            else if (mode == CameraMode.FirstPerson) FirstPersonPose(dt, out pos, out rot, out fov);
            else ChasePose(dt, out pos, out rot, out fov);

            if (blending && player != null)
            {
                blendElapsed += dt;
                float w = CameraRigMath.BlendWeight(blendElapsed, modeBlendS);
                pos = Vector3.LerpUnclamped(player.Transform.position + blendFromOffset, pos, w);
                rot = Quaternion.Slerp(blendFromRot, rot, w);
                fov = Mathf.Lerp(blendFromFov, fov, w);
                if (w >= 1f) blending = false;
            }

            cachedTransform.SetPositionAndRotation(pos, rot);
            cam.fieldOfView = fov;
            HideRiderHeadAround(pos);
            hasPose = player != null;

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
                CgHeightM = CgHeightM(),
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
            // The direction is that of the free camera, so being pulled in front of an obstacle does not swing the view.
            var dir = ToUnity(pose.LookTarget) - pos;
            if (dir.sqrMagnitude < 1e-6f) dir = bikeT.forward;
            if (collisionEnabled) pos = PullInFront(bikeT.position + Vector3.up * (CgHeightM() + chase.lookHeightM), pos, ref chasePullIn, dt);
            rot = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.AngleAxis(-pose.RollDeg, Vector3.forward);
            fov = pose.FovDeg;
        }

        float CgHeightM() => player.Spec != null ? player.Spec.cgHeightM : 0.62f;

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
            rot = bikeRot * ToUnity(pose.Rotation);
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

        /// <summary>Hides the rider's head while the camera is inside it.</summary>
        void HideRiderHeadAround(Vector3 cameraPos)
        {
            bool inside = false;
            if (hideRiderHeadInFirstPerson && riderHeadBone != null)
            {
                // By distance, not by mode: the head must show while the view blends in from behind the bike, and stay
                // hidden for the first moments of the blend (or of the crash orbit) out of it.
                Vector3 centre = riderHeadSphere != null ? riderHeadBone.TransformPoint(riderHeadSphere.center) : riderHeadBone.position;
                inside = (cameraPos - centre).sqrMagnitude < hideRiderHeadWithinM * hideRiderHeadWithinM;
            }
            SetRiderHeadHidden(inside);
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

        void CrashOrbitPose(float dt)
        {
            Vector3 from = ToUnity(crashModel.Position);
            var pose = crashModel.Step(ToCam(CrashFocus), dt);
            Vector3 at = ToUnity(pose.Position), look = ToUnity(pose.LookTarget);
            if (collisionEnabled)
            {
                if (crashModel.InFreeFlight)
                {
                    // Nothing is orbited yet: the flight itself must not go through the truck or the wall that was hit.
                    Vector3 step = at - from;
                    float dist = step.magnitude;
                    if (dist > 1e-4f)
                    {
                        float clear = ClearDistance(from, step / dist, dist);
                        if (clear < dist)
                        {
                            at = from + step * (clear / dist);
                            crashModel.Block(ToCam(at));
                        }
                    }
                }
                else at = PullInFront(look, at, ref crashPullIn, dt);
            }
            crashPos = at;
            crashFov = pose.FovDeg;
            // Turning towards the crash and levelling out are smoothed: the view goes on from the riding pose without a cut,
            // and passing close to the rider does not whip it round.
            var dir = look - at;
            if (dir.sqrMagnitude > 1e-4f) crashRot = Quaternion.Slerp(crashRot, Quaternion.LookRotation(dir, Vector3.up), 1f - Mathf.Exp(-crash.lookDampLambda * dt));
        }

        /// <summary>First person right after a crash: ride the rider's head body (smoothed rotation) so the helmet cam tumbles with it.</summary>
        void CrashHeadPose(float dt)
        {
            crashOnHeadS += dt;
            float k = 1f - Mathf.Exp(-crash.headFollowLambda * dt);
            crashRot = Quaternion.Slerp(crashRot, riderHead.transform.rotation, k);
            crashPos = RenderedCentre(riderHead) + crashRot * crash.headEyeOffset;
            crashFov = Mathf.Lerp(crashFov, fpModel.Fov(riderHead.GetPointVelocity(riderHead.worldCenterOfMass).magnitude), k);
        }

        /// <summary>The camera position on the line from 'pivot' to 'desired' that is in front of every obstacle.</summary>
        Vector3 PullInFront(Vector3 pivot, Vector3 desired, ref CameraPullIn pullIn, float dt)
        {
            var delta = desired - pivot;
            float dist = delta.magnitude;
            if (dist < 1e-4f) return desired;
            var dir = delta / dist;
            return pivot + dir * pullIn.Step(dist, ClearDistance(pivot, dir, dist), collisionReleaseLambda, collisionMinDistance, dt);
        }

        /// <summary>How far the collision sphere can travel from 'origin' along 'dir' (unit) before it touches something, at most 'dist'.</summary>
        float ClearDistance(Vector3 origin, Vector3 dir, float dist)
        {
            int n = Physics.SphereCastNonAlloc(origin, collisionRadius, dir, hits, dist, collisionMask, QueryTriggerInteraction.Ignore);
            float nearest = dist;
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                if (h.collider == null || (player != null && h.rigidbody != null && h.rigidbody == player.Body)) continue;
                float d = h.distance;
                if (d <= 0f)
                {
                    // The sphere already touches this one at the start (a rider lying against the truck), which a cast reports
                    // without saying where it is. It only blocks if it lies across the line itself.
                    if (!h.collider.Raycast(new Ray(origin, dir), out var line, dist)) continue;
                    d = Mathf.Max(0f, line.distance - collisionRadius);
                }
                if (d < nearest) nearest = d;
            }
            return nearest;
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
            SetMotionBlur(blur);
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

        void SetMotionBlur(float blur)
        {
            if (Mathf.Approximately(blur, MotionBlurIntensity)) return;
            MotionBlurIntensity = blur;
            MotionBlurChanged?.Invoke(blur);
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
        static Quaternion ToUnity(CamQuat q) => new Quaternion(q.X, q.Y, q.Z, q.W);
    }
}
