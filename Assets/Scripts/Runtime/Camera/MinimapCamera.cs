using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Second camera: orthographic, renders only the Minimap layer into a 256² RenderTexture created in
    /// code, looks straight down at the player from above and rotates with the bike heading so forward is
    /// always up on the map. The map extent grows with speed and is biased ahead of the player. Opt-in
    /// (RiderCamera.createMinimapCamera): the shipped HUD draws its own minimap from the road centreline and nothing
    /// displays <see cref="Texture"/>. Creates the <see cref="MinimapMarkers"/> helper (player, traffic, police
    /// markers and the road strip on the Minimap layer). Honours GameSettingsData.showMinimap.
    /// </summary>
    [DefaultExecutionOrder(320)]
    [RequireComponent(typeof(Camera))]
    public sealed class MinimapCamera : MonoBehaviour
    {
        [Header("Render target")]
        [Tooltip("Render texture resolution (square, pixels).")] public int textureSize = 256;
        [Tooltip("Clear colour behind the map.")] public Color background = new Color(0.05f, 0.06f, 0.08f, 1f);
        [Tooltip("Camera depth (lower renders before the main camera).")] public float cameraDepth = -5f;

        [Header("View")]
        [Tooltip("Camera height above the player (m); markers and the road strip sit below this.")] public float heightM = 150f;
        [Tooltip("Half-extent of the map at rest (m).")] public float sizeMinM = 110f;
        [Tooltip("Half-extent of the map at the reference speed (m); design: ~1 km visible ahead.")] public float sizeMaxM = 420f;
        [Tooltip("Speed at which the map reaches its largest extent (m/s).")] public float sizeSpeedMaxMs = 80f;
        [Tooltip("Fraction of the half-extent the map centre is pushed ahead of the player (more road ahead than behind).")] [Range(0f, 0.9f)] public float lookAheadFraction = 0.55f;
        [Tooltip("Rotate the map with the bike heading (forward = up). Off = north up.")] public bool rotateWithHeading = true;
        [Tooltip("Smoothing rate of the heading rotation (1/s).")] public float headingDampLambda = 6f;
        [Tooltip("Smoothing rate of the extent change (1/s).")] public float sizeDampLambda = 2f;
        [Tooltip("Disable the camera when GameSettingsData.showMinimap is off.")] public bool respectSettings = true;
        [Tooltip("Create the MinimapMarkers helper as a child.")] public bool createMarkers = true;

        public static MinimapCamera Instance { get; private set; }

        public RenderTexture Texture { get; private set; }
        public Camera Camera { get; private set; }
        public MinimapMarkers Markers { get; private set; }
        public float HeadingDeg { get; private set; }
        public float OrthoSize { get; private set; }
        public Vector3 PlayerPosition { get; private set; }
        public bool HasPlayer { get; private set; }

        Transform cachedTransform;
        bool initialised;

        void Awake()
        {
            cachedTransform = transform;
            Camera = GetComponent<Camera>();
            textureSize = Mathf.Clamp(textureSize, 32, 2048);
            Texture = new RenderTexture(textureSize, textureSize, 16, RenderTextureFormat.ARGB32) { name = "MinimapRT", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            Texture.Create();

            Camera.orthographic = true;
            Camera.cullingMask = 1 << Layers.Minimap;
            Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.backgroundColor = background;
            Camera.targetTexture = Texture;
            Camera.depth = cameraDepth;
            Camera.nearClipPlane = 1f;
            Camera.farClipPlane = heightM * 3f + 100f;
            Camera.allowHDR = false;
            Camera.allowMSAA = false;
            Camera.useOcclusionCulling = false;
            OrthoSize = sizeMinM;
            Camera.orthographicSize = OrthoSize;
            var listener = GetComponent<AudioListener>();
            if (listener != null) Destroy(listener);

            if (createMarkers)
            {
                var go = new GameObject("MinimapMarkers");
                go.transform.SetParent(cachedTransform.parent, false);
                Markers = go.AddComponent<MinimapMarkers>();
            }
            if (Instance == null) Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (Camera != null) Camera.targetTexture = null;
            if (Texture != null) { Texture.Release(); Destroy(Texture); }
        }

        void LateUpdate()
        {
            bool show = true;
            if (respectSettings)
            {
                var save = GameServices.Save;
                if (save != null && save.Data != null && save.Data.settings != null) show = save.Data.settings.showMinimap;
            }
            if (Camera.enabled != show) Camera.enabled = show;

            var player = GameServices.Player;
            HasPlayer = player != null;
            if (!HasPlayer) return;
            float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.1f);

            var t = player.Transform;
            PlayerPosition = t.position;
            var fwd = t.forward;
            float targetHeading = rotateWithHeading ? CameraRigMath.HeadingDeg(fwd.x, fwd.z) : 0f;
            if (!initialised) HeadingDeg = targetHeading;
            else HeadingDeg = CameraRigMath.DampHeading(HeadingDeg, targetHeading, headingDampLambda, dt);

            float speed = player.Velocity.magnitude;
            float targetSize = CameraRigMath.MinimapOrthoSize(speed, sizeMinM, sizeMaxM, sizeSpeedMaxMs);
            OrthoSize = initialised ? MathUtil.Damp(OrthoSize, targetSize, sizeDampLambda, dt) : targetSize;
            initialised = true;                 // from here on a zero dt (paused) holds the map
            Camera.orthographicSize = OrthoSize;

            var headingDir = Quaternion.Euler(0f, HeadingDeg, 0f) * Vector3.forward;
            var centre = PlayerPosition + headingDir * (OrthoSize * lookAheadFraction);
            cachedTransform.SetPositionAndRotation(new Vector3(centre.x, PlayerPosition.y + heightM, centre.z), Quaternion.Euler(90f, HeadingDeg, 0f));
        }
    }
}
