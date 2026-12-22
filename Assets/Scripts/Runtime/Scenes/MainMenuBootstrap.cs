using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Environment;
using NoHesi.Progression;
using NoHesi.UI;
using UnityEngine;

namespace NoHesi.Scenes
{
    /// <summary>
    /// Main menu: the save, the legacy input, a sunset weather, a small procedural city block with the selected bike
    /// parked on the road as a backdrop, an orbiting camera, and the UI Toolkit main menu.
    /// </summary>
    public sealed class MainMenuBootstrap : BootstrapBase
    {
        [Header("Backdrop")]
        [Tooltip("Build the road block and city dressing behind the menu.")] public bool buildCity = true;
        [Tooltip("Seed of the backdrop road and city.")] public int backdropSeed = 2024;
        [Tooltip("Road generated ahead of the start for the backdrop (m).")] public float backdropRoadM = 320f;
        [Tooltip("Distance along the road where the bike is parked (m).")] public float bikeDistanceM = 40f;
        [Tooltip("Lane the bike is parked in (-1 = rightmost, -2 = centre).")] public int bikeLane = -2;
        [Tooltip("Show the selected bike.")] public bool showBike = true;
        [Tooltip("Seat the rider (in the equipped gear) on the parked bike.")] public bool showRider = false;
        [Tooltip("Time of day of the backdrop.")] public TimeOfDayPreset timeOfDay = TimeOfDayPreset.Sunset;
        [Tooltip("Let the clock run slowly behind the menu.")] public bool continuousTime = true;
        [Tooltip("Real minutes per game day while in the menu (large = slow).")] public float minutesPerDay = 240f;

        [Header("Camera")]
        [Tooltip("Orbit radius around the bike (m).")] public float orbitRadiusM = 7.5f;
        [Tooltip("Orbit height above the bike (m).")] public float orbitHeightM = 2.2f;
        [Tooltip("Orbit rate (deg/s).")] public float orbitDegPerS = 6f;
        [Tooltip("Camera field of view (deg).")] public float fieldOfViewDeg = 50f;

        [Header("Input")]
        [Tooltip("Resources name of the InputBindings asset (falls back to the code defaults).")] public string inputBindingsResource = "InputBindings";

        [Header("Settings")]
        [Tooltip("Apply the saved graphics tier, v-sync and frame cap (the boot scene does this too; a scene opened directly never went through it).")] public bool applyDisplaySettings = true;

        public SaveSystem Save { get; private set; }
        public RoadNetwork Road { get; private set; }
        public WeatherSystem Weather { get; private set; }
        public BikeShowcase Showcase { get; private set; }
        public OrbitCamera OrbitCam { get; private set; }
        public MainMenuController Menu { get; private set; }

        protected override void Build()
        {
            Time.timeScale = 1f;
            Save = BootstrapUtil.EnsureSave();
            if (applyDisplaySettings) BootstrapUtil.ApplySavedDisplay(Save);
            var settings = Save != null && Save.Data != null ? Save.Data.settings : null;
            BootstrapUtil.CreateInput(null, inputBindingsResource, settings);

            Weather = BootstrapUtil.AddConfigured<WeatherSystem>("Weather", null, w =>
            {
                w.preset = timeOfDay;
                w.continuousTime = continuousTime;
                w.minutesPerDay = minutesPerDay;
                w.autoWeather = false;
                w.initialWeather = WeatherKind.Clear;
            });

            Vector3 bikePos = Vector3.zero;
            Quaternion bikeRot = Quaternion.identity;
            if (buildCity)
            {
                Road = BootstrapUtil.AddConfigured<RoadNetwork>("Road", null, r =>
                {
                    r.seed = backdropSeed;
                    r.autoTrackPlayer = false;
                    r.initialAheadM = backdropRoadM;
                    r.keepAheadM = backdropRoadM;
                    r.urgentAheadM = backdropRoadM;
                    r.startBehindM = 100f;
                });
                BootstrapUtil.AddConfigured<CityGenerator>("City", null, c => c.seed = backdropSeed + 1);
                BootstrapUtil.TryStartPose(Road, bikeDistanceM, bikeLane, 0f, out bikePos, out bikeRot);
            }
            else
            {
                var floor = PrimitiveFactory.Box("Floor", null, new Vector3(0f, -0.5f, 0f), new Vector3(60f, 1f, 60f), PrimitiveFactory.Lit(new Color(0.16f, 0.16f, 0.17f)), true, Layers.Road);
                floor.transform.SetParent(transform, true);
            }

            // The camera orbits the showcase object itself, placed at the parking spot: the bike under it is destroyed
            // and rebuilt whenever the selection changes, so its transform is not a stable target.
            Transform target = null;
            if (showBike)
            {
                Showcase = BootstrapUtil.AddConfigured<BikeShowcase>("Showcase", null, s =>
                {
                    s.transform.position = bikePos;
                    s.position = bikePos;
                    s.yawDeg = bikeRot.eulerAngles.y;
                    s.showRider = showRider;
                });
                Showcase.Rebuild();
                target = Showcase.transform;
            }

            var cam = BootstrapUtil.CreateShowcaseCamera("MenuCamera", null, new Color(0.05f, 0.05f, 0.09f), fieldOfViewDeg);
            OrbitCam = cam.gameObject.AddComponent<OrbitCamera>();
            OrbitCam.radiusM = orbitRadiusM;
            OrbitCam.heightM = orbitHeightM;
            OrbitCam.degreesPerSecond = orbitDegPerS;
            OrbitCam.SetTarget(target != null ? target : CreateAnchor(bikePos));
            cam.gameObject.AddComponent<AudioSettingsApplier>();

            BootstrapUtil.EnsureUi();
            Menu = Child("UI").AddComponent<MainMenuController>();
        }

        Transform CreateAnchor(Vector3 pos)
        {
            var a = Child("OrbitAnchor", transform);
            a.transform.position = pos;
            return a.transform;
        }
    }
}
