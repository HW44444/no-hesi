using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NoHesi.Environment;
using NoHesi.Police;
using NoHesi.Progression;
using NoHesi.Traffic;
using NoHesi.UI;
using UnityEngine;

namespace NoHesi.Scenes
{
    /// <summary>
    /// Builds the whole gameplay scene in code, in dependency order: save, input, weather, road (+ city, rain),
    /// the selected bike (+ wheelie, crash, audio), traffic, run director (+ police, difficulty), camera and UI,
    /// then starts the run. Every subsystem has an Inspector toggle so the scene can be debugged with parts off.
    /// </summary>
    public sealed class GameplayBootstrap : BootstrapBase
    {
        [Header("Run")]
        [Tooltip("Run seed for road, traffic, weather and police (0 = random each run; the resolved value is stored in the summary).")] public int seed = 0;
        [Tooltip("Physics step (s). 0.01 = 100 Hz as the architecture requires.")] public float fixedTimestep = 0.01f;
        [Tooltip("Call RunDirector.StartRun once everything exists (Start).")] public bool startRunAutomatically = true;
        [Tooltip("Rolling speed at spawn (km/h). Design: 60.")] public float startSpeedKmh = 60f;
        [Tooltip("Spawn lane: -1 = rightmost (design), -2 = centre, otherwise the lane index from the left.")] public int startLane = -1;
        [Tooltip("Distance along the road of the spawn (m).")] public float startDistanceM = 0f;
        [Tooltip("Build the bike's primitive visuals.")] public bool bikeVisuals = true;
        [Tooltip("Resources name of the InputBindings asset.")] public string inputBindingsResource = "InputBindings";
        [Tooltip("Apply the saved graphics tier, v-sync and frame cap (the boot scene does this too; a scene opened directly never went through it).")] public bool applyDisplaySettings = true;

        [Header("Conditions")]
        [Tooltip("Weights of Day / Sunset / Night / Sunrise when rolling the time of day.")] public float[] timeOfDayWeights = { 1f, 1.5f, 1.2f, 0.8f };
        [Tooltip("Weights of Clear / Overcast / Rain when rolling the weather.")] public float[] weatherWeights = { 2f, 1f, 1f };
        [Tooltip("Rain strength range when the roll lands on rain.")] public float rainStrengthMin = 0.4f, rainStrengthMax = 1f;
        [Tooltip("Ignore the roll and use forcedTimeOfDay.")] public bool forceTimeOfDay = false;
        public TimeOfDayPreset forcedTimeOfDay = TimeOfDayPreset.Sunset;
        [Tooltip("Ignore the roll and use forcedWeather.")] public bool forceWeather = false;
        public WeatherKind forcedWeather = WeatherKind.Clear;
        [Tooltip("Let the weather change during the run.")] public bool autoWeather = true;

        [Header("Subsystems")]
        [Tooltip("Procedural city dressing beside the road.")] public bool enableCity = true;
        [Tooltip("Rain particles and wheel spray.")] public bool enableRainEffects = true;
        [Tooltip("Wheelie system on the bike.")] public bool enableWheelie = true;
        [Tooltip("Crash system and rider ragdoll on the bike.")] public bool enableCrash = true;
        [Tooltip("Scrape sparks and fairing deformation.")] public bool enableDamageVisual = true;
        [Tooltip("Procedural audio rig (engine, bike, world, police, crash).")] public bool enableAudio = true;
        [Tooltip("Traffic manager with near-miss and lane-split detectors.")] public bool enableTraffic = true;
        [Tooltip("Police threat and pursuit cars.")] public bool enablePolice = true;
        [Tooltip("Difficulty applier (publishes the ramp's outputs).")] public bool enableDifficultyApplier = true;
        [Tooltip("Rider camera (chase/helmet, helmet overlay, motion blur driver, minimap camera).")] public bool enableCamera = true;
        [Tooltip("Bind the motion blur driver to a URP volume (no-op without URP).")] public bool enableMotionBlurVolume = true;
        [Tooltip("UI Toolkit root, HUD, pause menu and run summary.")] public bool enableUi = true;
        [Tooltip("Player tracker: streaming and world-bounds crash.")] public bool enablePlayerTracker = true;

        [Header("Streaming")]
        [Tooltip("Road guaranteed ahead of the player (m).")] public float streamAheadM = 800f;
        [Tooltip("Road released behind the player (m).")] public float streamBehindM = 300f;
        [Tooltip("Altitude below which the run ends as a fall (m).")] public float floorY = -50f;

        [Header("Traffic")]
        [Tooltip("Vehicles built up front.")] public int prewarmVehicles = 60;
        [Tooltip("Hard cap of the vehicle pool.")] public int maxVehicles = 120;

        SeededRoller roller;

        public int ResolvedSeed { get; private set; }
        public TimeOfDayPreset ResolvedTimeOfDay { get; private set; }
        public WeatherKind ResolvedWeather { get; private set; }
        public float ResolvedRainStrength { get; private set; }
        public SaveSystem Save { get; private set; }
        public LegacyInputSource InputSource { get; private set; }
        public WeatherSystem Weather { get; private set; }
        public RoadNetwork Road { get; private set; }
        public CityGenerator City { get; private set; }
        public RainEffects Rain { get; private set; }
        public MotorcycleController Bike { get; private set; }
        public WheelieSystem Wheelie { get; private set; }
        public CrashSystem Crash { get; private set; }
        public AudioRig.Components Audio { get; private set; }
        public TrafficManager Traffic { get; private set; }
        public RunDirector Director { get; private set; }
        public PoliceSystem Police { get; private set; }
        public RiderCamera RiderCam { get; private set; }
        public MotionBlurVolumeBinder MotionBlurBinder { get; private set; }
        public AudioListener Listener { get; private set; }
        public HudController Hud { get; private set; }
        public PlayerTracker Tracker { get; private set; }
        public bool RunStarted { get; private set; }

        protected override void Build()
        {
            Time.timeScale = 1f;
            if (fixedTimestep > 0f) Time.fixedDeltaTime = fixedTimestep;

            // 1. Save and input
            Save = BootstrapUtil.EnsureSave();
            if (applyDisplaySettings) BootstrapUtil.ApplySavedDisplay(Save);
            var settings = Save != null && Save.Data != null ? Save.Data.settings : null;
            InputSource = BootstrapUtil.CreateInput(null, inputBindingsResource, settings);

            // 2. Conditions
            ResolvedSeed = BootstrapUtil.ResolveSeed(seed);
            roller = new SeededRoller(ResolvedSeed);
            ResolvedTimeOfDay = forceTimeOfDay ? forcedTimeOfDay : (TimeOfDayPreset)Mathf.Clamp(roller.Pick(timeOfDayWeights), 0, 3);
            ResolvedWeather = forceWeather ? forcedWeather : (WeatherKind)Mathf.Clamp(roller.Pick(weatherWeights), 0, 2);
            ResolvedRainStrength = Mathf.Clamp(roller.Range(Mathf.Min(rainStrengthMin, rainStrengthMax), Mathf.Max(rainStrengthMin, rainStrengthMax)), 0.05f, 1f);
            Weather = BootstrapUtil.AddConfigured<WeatherSystem>("Weather", null, w =>
            {
                w.preset = ResolvedTimeOfDay;
                w.initialWeather = ResolvedWeather;
                w.initialRainStrength = ResolvedRainStrength;
                w.autoWeather = autoWeather;
                w.weatherSeed = roller.DeriveSeed(3);
            });

            // 3. World
            Road = BootstrapUtil.AddConfigured<RoadNetwork>("Road", null, r =>
            {
                r.seed = roller.DeriveSeed(1);
                r.autoTrackPlayer = !enablePlayerTracker;
            });
            if (enableCity) City = BootstrapUtil.AddConfigured<CityGenerator>("City", null, c => c.seed = roller.DeriveSeed(2));
            if (enableRainEffects) Rain = BootstrapUtil.AddConfigured<RainEffects>("RainEffects", null, null);

            // 4. Bike and the systems that live on it
            var spec = CurrentBikeProvider.GetSelectedSpec();
            Bike = MotorcycleBuilder.Build(spec, null, bikeVisuals);
            BootstrapUtil.TryStartPose(Road, startDistanceM, startLane, 0.02f, out var pos, out var rot);
            Bike.ResetTo(pos, rot, Units.KmhToMs(Mathf.Max(0f, startSpeedKmh)));
            if (enableWheelie) Wheelie = Bike.gameObject.AddComponent<WheelieSystem>();
            if (enableCrash)
            {
                Crash = Bike.gameObject.AddComponent<CrashSystem>();
                if (enableDamageVisual) Bike.gameObject.AddComponent<BikeDamageVisual>();
            }
            if (enableAudio) Audio = AudioRig.Create(Bike.transform);

            // 5. Traffic
            if (enableTraffic)
            {
                Traffic = BootstrapUtil.AddConfigured<TrafficManager>("Traffic", null, t =>
                {
                    t.seed = roller.DeriveSeed(4);
                    t.prewarmVehicles = Mathf.Max(0, prewarmVehicles);
                    t.maxVehicles = Mathf.Max(1, maxVehicles);
                    // Traffic decides where a closing lane ends from the taper length; it must be the road's own value.
                    t.laneDropTaperM = Road.taperLengthM;
                });
                var detectors = Child("Detectors");
                detectors.AddComponent<NearMissDetector>();
                detectors.AddComponent<LaneSplitDetector>();
            }

            // 6. Run rules, police, difficulty
            Director = BootstrapUtil.AddConfigured<RunDirector>("RunDirector", null, d =>
            {
                d.autoStart = false;
                d.seed = ResolvedSeed;
                d.gameplaySceneName = "";
            });
            if (enablePolice) Police = BootstrapUtil.AddConfigured<PoliceSystem>("Police", null, p => p.seed = roller.DeriveSeed(5));
            if (enableDifficultyApplier) Director.gameObject.AddComponent<DifficultyApplier>();

            // 7. Camera (builds its own helmet overlay, motion blur driver and minimap camera)
            if (enableCamera)
            {
                var camGo = new GameObject("RiderCamera");
                camGo.SetActive(false);
                camGo.AddComponent<Camera>();
                RiderCam = camGo.AddComponent<RiderCamera>();
                camGo.SetActive(true);
                if (enableMotionBlurVolume) MotionBlurBinder = camGo.AddComponent<MotionBlurVolumeBinder>();
            }
            // The audio rig was created before any camera existed, so the listener is settled here: the rider camera's
            // own, or one on the bike when the camera subsystem is off.
            Listener = BootstrapUtil.EnsureAudioListener(Bike.transform);

            // 8. UI
            if (enableUi)
            {
                UiRoot.EnsureExists();
                var ui = Child("UI");
                Hud = ui.AddComponent<HudController>();
                ui.AddComponent<PauseMenuController>();
                ui.AddComponent<RunSummaryController>();
            }

            // 9. Streaming and world bounds
            if (enablePlayerTracker)
            {
                Tracker = BootstrapUtil.AddConfigured<PlayerTracker>("PlayerTracker", null, t =>
                {
                    t.aheadM = streamAheadM;
                    t.behindM = streamBehindM;
                    t.floorY = floorY;
                });
            }
        }

        void Start()
        {
            if (startRunAutomatically) StartRun();
        }

        /// <summary>Starts the run (idempotent); called from Start so every subsystem has gone through Awake/OnEnable.</summary>
        public void StartRun()
        {
            if (RunStarted || Director == null) return;
            RunStarted = true;
            Director.StartRun();
        }
    }
}
