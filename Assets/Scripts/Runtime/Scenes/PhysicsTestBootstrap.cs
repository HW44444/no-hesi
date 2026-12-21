using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NoHesi.Environment;
using NoHesi.Progression;
using NoHesi.UI;
using UnityEngine;

namespace NoHesi.Scenes
{
    /// <summary>
    /// The dedicated physics test scene (design.md §16): a long flat straight followed by a constant-radius loop,
    /// built by the RoadNetwork from an injected <see cref="PhysicsTestTrack"/> plan, the reference (or selected)
    /// bike with its wheelie and crash systems, the HUD, the rider camera and a <see cref="ScenarioRunner"/> that
    /// scripts and measures the twelve repeatable scenarios. No traffic, police or run director: the scene exists
    /// to tune the bike, not to play.
    /// </summary>
    public sealed class PhysicsTestBootstrap : BootstrapBase
    {
        [Header("Track")]
        [Tooltip("Flat straight from the start pose to the loop (m). Design: 3 km.")] public float straightLengthM = 3000f;
        [Tooltip("Radius of the constant-radius loop (m); clamped so the lean needed at the design speed stays under the cap.")] public float loopRadiusM = 320f;
        [Tooltip("Total turn of the loop (deg, + right).")] public float loopTurnDeg = 270f;
        [Tooltip("Straight after the loop (m).")] public float tailStraightM = 600f;
        [Tooltip("Lanes in the direction of travel (1..4).")] [Range(1, 4)] public int lanes = 3;
        [Tooltip("Road behind the start pose (m).")] public float startBehindM = 150f;
        [Tooltip("Track meshes built immediately ahead of the start pose (m); the rest streams in as the bike moves.")] public float initialBuildAheadM = 600f;
        [Tooltip("Physics step (s). 0.01 = 100 Hz as the architecture requires.")] public float fixedTimestep = 0.01f;

        [Header("Bike")]
        [Tooltip("Catalogue id of the bike to test; empty = the bike selected in the save.")] public string bikeId = "";
        [Tooltip("Ignore the save's upgrades and use the stock spec.")] public bool stockSpec = true;
        [Tooltip("Build the bike's primitive visuals.")] public bool bikeVisuals = true;
        [Tooltip("Wheelie system on the bike (needed by the wheelie scenarios).")] public bool enableWheelie = true;
        [Tooltip("Crash system and rider ragdoll on the bike (needed by the crash scenarios).")] public bool enableCrash = true;
        [Tooltip("Resources name of the InputBindings asset.")] public string inputBindingsResource = "InputBindings";

        [Header("Presentation")]
        [Tooltip("Apply the saved graphics tier, v-sync and frame cap (the boot scene does this too; this scene is normally opened directly).")] public bool applyDisplaySettings = true;
        [Tooltip("Time of day of the test scene.")] public TimeOfDayPreset timeOfDay = TimeOfDayPreset.Day;
        [Tooltip("Rider camera (chase/helmet, minimap).")] public bool enableCamera = true;
        [Tooltip("Bind the motion blur driver to a URP volume (no-op without URP).")] public bool enableMotionBlurVolume = true;
        [Tooltip("UI Toolkit root and HUD.")] public bool enableHud = true;
        [Tooltip("Procedural audio rig (engine, bike, crash).")] public bool enableAudio = true;
        [Tooltip("Scenario runner panel and scripts.")] public bool enableScenarioRunner = true;

        public SaveSystem Save { get; private set; }
        public LegacyInputSource InputSource { get; private set; }
        public WeatherSystem Weather { get; private set; }
        public RoadNetwork Road { get; private set; }
        public PhysicsTestTrackSettings Track { get; private set; }
        public MotorcycleController Bike { get; private set; }
        public WheelieSystem Wheelie { get; private set; }
        public CrashSystem Crash { get; private set; }
        public RiderCamera RiderCam { get; private set; }
        public AudioListener Listener { get; private set; }
        public HudController Hud { get; private set; }
        public ScenarioRunner Runner { get; private set; }

        protected override void Build()
        {
            Time.timeScale = 1f;
            if (fixedTimestep > 0f) Time.fixedDeltaTime = fixedTimestep;

            Save = BootstrapUtil.EnsureSave();
            if (applyDisplaySettings) BootstrapUtil.ApplySavedDisplay(Save);
            var settings = Save != null && Save.Data != null ? Save.Data.settings : null;
            InputSource = BootstrapUtil.CreateInput(null, inputBindingsResource, settings);

            Weather = BootstrapUtil.AddConfigured<WeatherSystem>("Weather", null, w =>
            {
                w.preset = timeOfDay;
                w.continuousTime = false;
                w.autoWeather = false;
                w.initialWeather = WeatherKind.Clear;
            });

            Track = new PhysicsTestTrackSettings
            {
                StraightLengthM = Mathf.Max(100f, straightLengthM),
                StartBehindM = Mathf.Max(0f, startBehindM),
                LoopRadiusM = loopRadiusM,
                LoopTurnDeg = loopTurnDeg,
                TailStraightM = tailStraightM,
                Lanes = Mathf.Clamp(lanes, 1, 4)
            };
            float total = PhysicsTestTrack.TotalLengthM(Track);
            Road = BootstrapUtil.AddConfigured<RoadNetwork>("Road", null, r =>
            {
                r.seed = 1;
                r.startBehindM = Track.StartBehindM;
                r.autoTrackPlayer = true;
                // RoadNetwork.Awake plans and builds initialAheadM of its seeded procedural road straight away. The test
                // track replaces that plan, so Awake is asked for nothing (a request behind the start of the centreline
                // appends no segment and builds no mesh); the one real build happens in SetPlan below.
                r.initialAheadM = float.NegativeInfinity;
                r.keepAheadM = 1500f;
                r.urgentAheadM = 450f;
                r.keepBehindM = total + 5000f;   // never release the test track: scenarios teleport back to the start
                Track.CurveEaseFraction = r.curveEaseFraction;
                Track.DesignSpeedMs = r.layout.DesignSpeedMs;
                Track.MaxLeanDeg = r.layout.MaxLeanDeg;
            });
            Road.initialAheadM = Mathf.Max(0f, initialBuildAheadM);
            Road.SetPlan(PhysicsTestTrack.Build(Track));

            var spec = ResolveSpec();
            Bike = MotorcycleBuilder.Build(spec, null, bikeVisuals);
            BootstrapUtil.TryStartPose(Road, 0f, -2, 0.02f, out var pos, out var rot);
            Bike.ResetTo(pos, rot, 0f);
            if (enableWheelie) Wheelie = Bike.gameObject.AddComponent<WheelieSystem>();
            if (enableCrash) Crash = Bike.gameObject.AddComponent<CrashSystem>();
            if (enableAudio) AudioRig.Create(Bike.transform);

            if (enableCamera)
            {
                var camGo = new GameObject("RiderCamera");
                camGo.SetActive(false);
                camGo.AddComponent<Camera>();
                RiderCam = camGo.AddComponent<RiderCamera>();
                camGo.SetActive(true);
                if (enableMotionBlurVolume) camGo.AddComponent<MotionBlurVolumeBinder>();
            }
            // The audio rig was created before any camera existed: settle the listener now (rider camera, else the bike).
            Listener = BootstrapUtil.EnsureAudioListener(Bike.transform);

            if (enableHud)
            {
                UiRoot.EnsureExists();
                Hud = Child("UI").AddComponent<HudController>();
            }

            if (enableScenarioRunner)
            {
                Runner = BootstrapUtil.AddConfigured<ScenarioRunner>("ScenarioRunner", null, r => r.buildUi = enableHud);
                Runner.Bind(Bike);
            }
        }

        BikeSpec ResolveSpec()
        {
            if (!string.IsNullOrEmpty(bikeId))
            {
                return stockSpec ? CurrentBikeProvider.GetStockSpec(bikeId) : CurrentBikeProvider.GetSpec(bikeId, CurrentBikeProvider.CurrentSave());
            }
            return stockSpec ? CurrentBikeProvider.GetStockSpec(CurrentBikeProvider.SelectedBikeId()) : CurrentBikeProvider.GetSelectedSpec();
        }
    }
}
