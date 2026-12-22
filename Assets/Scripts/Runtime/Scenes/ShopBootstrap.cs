using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Environment;
using NoHesi.Progression;
using NoHesi.UI;
using UnityEngine;

namespace NoHesi.Scenes
{
    /// <summary>
    /// Garage/shop: a shared ShopService registered in GameServices, the UI Toolkit shop, and the selected bike with
    /// its rider on a lit floor under an orbiting camera. The bike is rebuilt whenever the service reports a change of
    /// selection, and the rider is recoloured when gear is bought or equipped (design §13.2: live preview on the rider).
    /// </summary>
    public sealed class ShopBootstrap : BootstrapBase
    {
        [Header("Garage")]
        [Tooltip("Time of day of the garage lighting.")] public TimeOfDayPreset timeOfDay = TimeOfDayPreset.Night;
        [Tooltip("Floor size (m).")] public float floorSizeM = 40f;
        [Tooltip("Floor colour.")] public Color floorColor = new Color(0.14f, 0.14f, 0.16f);
        [Tooltip("Turntable rotation of the bike (deg/s).")] public float turntableDegPerS = 12f;
        [Tooltip("Seat the rider on the bike wearing the equipped gear, so buying or equipping gear shows at once.")] public bool showRider = true;
        [Tooltip("Accent light colour over the bike.")] public Color accentColor = new Color(1f, 0.3f, 0.8f);
        [Tooltip("Accent light intensity.")] public float accentIntensity = 3f;

        [Header("Camera")]
        [Tooltip("Orbit radius around the bike (m).")] public float orbitRadiusM = 5.5f;
        [Tooltip("Orbit height above the bike (m).")] public float orbitHeightM = 1.6f;
        [Tooltip("Orbit rate (deg/s); 0 keeps the camera still while the turntable turns.")] public float orbitDegPerS = 0f;
        [Tooltip("Camera field of view (deg).")] public float fieldOfViewDeg = 45f;

        [Header("Input")]
        [Tooltip("Resources name of the InputBindings asset.")] public string inputBindingsResource = "InputBindings";

        [Header("Settings")]
        [Tooltip("Apply the saved graphics tier, v-sync and frame cap (the boot scene does this too; a scene opened directly never went through it).")] public bool applyDisplaySettings = true;

        public SaveSystem Save { get; private set; }
        public ShopService Service { get; private set; }
        public BikeShowcase Showcase { get; private set; }
        public ShopController Shop { get; private set; }

        protected override void Build()
        {
            Time.timeScale = 1f;
            Save = BootstrapUtil.EnsureSave();
            if (applyDisplaySettings) BootstrapUtil.ApplySavedDisplay(Save);
            var settings = Save != null && Save.Data != null ? Save.Data.settings : null;
            BootstrapUtil.CreateInput(null, inputBindingsResource, settings);

            Service = new ShopService(Save);
            GameServices.Register<ShopService>(Service);

            BootstrapUtil.AddConfigured<WeatherSystem>("Weather", null, w =>
            {
                w.preset = timeOfDay;
                w.continuousTime = false;
                w.autoWeather = false;
                w.initialWeather = WeatherKind.Clear;
            });

            var floor = PrimitiveFactory.Box("GarageFloor", transform, new Vector3(0f, -0.5f, 0f), new Vector3(floorSizeM, 1f, floorSizeM), PrimitiveFactory.Lit(floorColor, 0.6f, 0.1f), true, Layers.Road);
            floor.isStatic = true;
            var accent = Child("AccentLight", transform);
            accent.transform.position = new Vector3(0f, 4f, 0f);
            var light = accent.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = accentColor;
            light.intensity = accentIntensity;
            light.range = 14f;

            Showcase = BootstrapUtil.AddConfigured<BikeShowcase>("Showcase", null, s =>
            {
                s.position = Vector3.zero;
                s.yawDeg = 30f;
                s.turntableDegPerS = turntableDegPerS;
                s.showRider = showRider;
            });
            Showcase.Rebuild();

            var cam = BootstrapUtil.CreateShowcaseCamera("ShopCamera", null, new Color(0.04f, 0.04f, 0.06f), fieldOfViewDeg);
            var orbit = cam.gameObject.AddComponent<OrbitCamera>();
            orbit.radiusM = orbitRadiusM;
            orbit.heightM = orbitHeightM;
            orbit.degreesPerSecond = orbitDegPerS;
            orbit.SetTarget(Showcase.transform);
            cam.gameObject.AddComponent<AudioSettingsApplier>();

            BootstrapUtil.EnsureUi();
            Shop = BootstrapUtil.AddConfigured<ShopController>("UI", null, s => s.startVisible = true);
        }

        protected override void OnDestroy()
        {
            if (Service != null && ReferenceEquals(GameServices.Get<ShopService>(), Service)) GameServices.Unregister<ShopService>();
            base.OnDestroy();
        }
    }
}
