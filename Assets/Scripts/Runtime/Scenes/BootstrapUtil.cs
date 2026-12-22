using System;
using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NoHesi.Progression;
using NoHesi.UI;
using UnityEngine;

namespace NoHesi.Scenes
{
    /// <summary>Small helpers shared by the scene bootstraps: configured component creation, input, start poses, showcase bikes.</summary>
    public static class BootstrapUtil
    {
        /// <summary>
        /// Resources name of the PanelSettings asset the editor generates (No Hesi > Generate Build Support Assets, and
        /// before every player build). The UI's own panel is created in code, so nothing else would reference UI
        /// Toolkit's runtime shaders and a player build would strip them; this asset carries the references.
        /// </summary>
        public const string PanelSettingsResource = "NoHesiPanelSettings";
        /// <summary>Resources folder of the generated template materials that keep the shader variants of the code-created materials in a player build.</summary>
        public const string ShaderVariantsResourceFolder = "ShaderVariants";

        static UnityEngine.UIElements.PanelSettings uiShaderAnchor;

        /// <summary>
        /// Loads the generated PanelSettings asset (once; kept referenced so its shaders stay loaded). With the asset in
        /// memory the shaders it references are loaded too, so the panel the UiRoot creates in code finds them by name
        /// in a player build exactly as it does in the Editor. Returns false when the asset has not been generated,
        /// which only matters in a player build (the build preprocessor generates it).
        /// </summary>
        public static bool PreloadUiShaders()
        {
            if (uiShaderAnchor == null) uiShaderAnchor = Resources.Load<UnityEngine.UIElements.PanelSettings>(PanelSettingsResource);
            return uiShaderAnchor != null;
        }

        /// <summary>The scene's UI root, created after the UI shaders are known to be loaded. Every bootstrap goes through here.</summary>
        public static UiRoot EnsureUi()
        {
            PreloadUiShaders();
            return UiRoot.EnsureExists();
        }

        /// <summary>Creates a GameObject, adds the component while the object is inactive so Inspector-style fields can be set before Awake, then activates it.</summary>
        public static T AddConfigured<T>(string name, Transform parent, Action<T> configure) where T : Component
        {
            var go = new GameObject(name);
            go.SetActive(false);
            if (parent != null) go.transform.SetParent(parent, false);
            var c = go.AddComponent<T>();
            configure?.Invoke(c);
            go.SetActive(true);
            return c;
        }

        /// <summary>Bindings asset from Resources (written by the editor AssetGenerator) or the code defaults.</summary>
        public static InputBindings LoadBindings(string resourceName)
        {
            InputBindings b = null;
            if (!string.IsNullOrEmpty(resourceName)) b = Resources.Load<InputBindings>(resourceName);
            return b != null ? b : InputBindings.CreateDefault();
        }

        /// <summary>Creates the legacy input source with bindings and the saved sensitivity/inversion.</summary>
        public static LegacyInputSource CreateInput(Transform parent, string bindingsResource, GameSettingsData settings)
        {
            var bindings = LoadBindings(bindingsResource);
            return AddConfigured<LegacyInputSource>("Input", parent, i =>
            {
                i.bindings = bindings;
                if (settings != null)
                {
                    i.steerSensitivity = settings.steerSensitivity;
                    i.invertRiderWeight = settings.invertRiderWeight;
                }
            });
        }

        /// <summary>Finds or creates the persistent SaveSystem and makes sure it has loaded.</summary>
        public static SaveSystem EnsureSave()
        {
            var save = SaveSystem.EnsureExists();
            if (save != null && !save.IsLoaded) save.Load();
            RearmPersistentListeners(save);
            return save;
        }

        /// <summary>
        /// Resolves the saved display settings (default settings without a save) and pushes quality level, v-sync and
        /// frame cap into the engine. Every scene bootstrap calls this after <see cref="EnsureSave"/>, so the player's
        /// choice holds in every scene and also when a scene is started directly in the Editor without the boot scene.
        /// </summary>
        public static DisplaySettingsPlan ApplySavedDisplay(SaveSystem save)
        {
            var settings = save != null && save.Data != null ? save.Data.settings : new GameSettingsData();
            var plan = DisplaySettings.Resolve(settings, QualitySettings.names != null ? QualitySettings.names.Length : 0);
            BootBootstrap.ApplyDisplay(plan);
            return plan;
        }

        /// <summary>
        /// Makes sure the scene has an AudioListener once its cameras exist: the one already there (the RiderCamera
        /// adds its own), else one on the main camera, else one on the fallback object (the bike when the camera
        /// subsystem is switched off), so audio is never silent and Unity does not warn about a missing listener.
        /// </summary>
        public static AudioListener EnsureAudioListener(Transform fallback)
        {
            var listener = AudioRig.EnsureListener();
            if (listener == null && fallback != null) listener = fallback.gameObject.AddComponent<AudioListener>();
            return listener;
        }

        /// <summary>
        /// BootstrapBase.OnDestroy clears every RunEvents subscription when a scene unloads, which also drops the
        /// persistent SaveSystem's RunEnded handler (it subscribes in OnEnable). Toggling the component re-runs
        /// OnDisable/OnEnable so the run payout is credited and written in every gameplay scene that follows.
        /// </summary>
        public static void RearmPersistentListeners(SaveSystem save)
        {
            if (save == null || !save.enabled || !save.gameObject.activeInHierarchy) return;
            save.enabled = false;
            save.enabled = true;
        }

        /// <summary>Pose on the road at a distance along it; lane -1 = rightmost, -2 = centre lane.</summary>
        public static bool TryStartPose(IRoadNetwork road, float distanceAlong, int lane, float liftM, out Vector3 position, out Quaternion rotation)
        {
            position = new Vector3(0f, liftM, distanceAlong);
            rotation = Quaternion.identity;
            if (road == null) return false;
            var s = road.SampleAt(distanceAlong);
            if (!s.Valid) return false;
            int lanes = Mathf.Max(1, s.LaneCount);
            int idx = lane >= 0 ? Mathf.Min(lane, lanes - 1) : (lane == -1 ? lanes - 1 : (lanes - 1) / 2);
            Vector3 up = s.Up.sqrMagnitude > 0.5f ? s.Up : Vector3.up;
            Vector3 fwd = s.Forward.sqrMagnitude > 0.5f ? s.Forward : Vector3.forward;
            position = s.LaneCenter(idx) + up * liftM;
            rotation = Quaternion.LookRotation(fwd, up);
            return true;
        }

        /// <summary>Turns a built bike into a static showcase: no control, no physics, just the visuals.</summary>
        public static void MakeStatic(MotorcycleController bike)
        {
            if (bike == null) return;
            bike.enabled = false;
            var body = bike.Body;
            if (body != null)
            {
                body.collisionDetectionMode = CollisionDetectionMode.Discrete;
                body.isKinematic = true;
            }
        }

        /// <summary>Resolved run seed: the Inspector value, or a time-derived one when it is 0.</summary>
        public static int ResolveSeed(int inspectorSeed)
        {
            if (inspectorSeed != 0) return inspectorSeed;
            unchecked
            {
                int s = System.Environment.TickCount ^ (int)(DateTime.UtcNow.Ticks & 0x7fffffff);
                return s == 0 ? 1 : s;
            }
        }

        /// <summary>Camera object with the components a showcase scene needs (no RiderCamera).</summary>
        public static Camera CreateShowcaseCamera(string name, Transform parent, Color background, float fovDeg)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = RenderSettings.skybox != null ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            cam.backgroundColor = background;
            cam.fieldOfView = fovDeg;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 2500f;
            cam.allowHDR = true;
            cam.cullingMask = ~(1 << Layers.Minimap);
            go.tag = "MainCamera";
            go.AddComponent<AudioListener>();
            return cam;
        }
    }
}
