using NoHesi.Core.Scenes;
using NoHesi.Environment;
using UnityEngine;

namespace NoHesi.Scenes
{
    /// <summary>Slowly orbits a showcase target (menu and shop backdrops). All maths in <see cref="OrbitCameraModel"/>.</summary>
    [RequireComponent(typeof(Camera))]
    [DefaultExecutionOrder(300)]
    public sealed class OrbitCamera : MonoBehaviour
    {
        [Header("Target")]
        [Tooltip("Object to orbit; set by the bootstrap (SetTarget).")] public Transform target;
        [Tooltip("Offset from the target origin to the orbit centre (m).")] public Vector3 targetOffset = Vector3.zero;

        [Header("Orbit")]
        [Tooltip("Distance from the target in the horizontal plane (m).")] public float radiusM = 7.5f;
        [Tooltip("Mean camera height above the orbit centre (m).")] public float heightM = 2.0f;
        [Tooltip("Orbit rate (deg/s).")] public float degreesPerSecond = 7f;
        [Tooltip("Vertical bob amplitude (m).")] public float heightBobM = 0.35f;
        [Tooltip("Vertical bob period (s).")] public float bobPeriodS = 16f;
        [Tooltip("Height of the look-at point above the orbit centre (m).")] public float lookHeightM = 0.75f;
        [Tooltip("Orbit angle at start (deg).")] public float startAngleDeg = 35f;
        [Tooltip("Clear to the weather system's background colour when no skybox is set.")] public bool useWeatherBackground = true;

        readonly OrbitCameraModel model = new OrbitCameraModel();
        Transform cachedTransform;
        Camera cam;
        WeatherSystem weather;

        public OrbitCameraModel Model => model;

        void Awake()
        {
            cachedTransform = transform;
            cam = GetComponent<Camera>();
            ApplyTuning();
            model.Reset();
        }

        public void SetTarget(Transform t) { target = t; }

        void ApplyTuning()
        {
            model.RadiusM = radiusM;
            model.HeightM = heightM;
            model.DegreesPerSecond = degreesPerSecond;
            model.HeightBobM = heightBobM;
            model.BobPeriodS = bobPeriodS;
            model.LookHeightM = lookHeightM;
            model.StartAngleDeg = startAngleDeg;
        }

        void LateUpdate()
        {
            ApplyTuning();
            if (target == null) return;
            model.Step(Time.deltaTime);
            model.Offset(out float x, out float y, out float z);
            Vector3 centre = target.position + targetOffset;
            cachedTransform.position = centre + new Vector3(x, y, z);
            cachedTransform.LookAt(centre + Vector3.up * model.LookHeightM, Vector3.up);
            if (useWeatherBackground && cam != null && RenderSettings.skybox == null)
            {
                if (weather == null) weather = GameServices.Weather as WeatherSystem;
                if (weather != null)
                {
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = weather.BackgroundColor;
                }
            }
        }
    }
}
