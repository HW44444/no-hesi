using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NoHesi.Environment;
using NoHesi.Progression;
using NoHesi.UI;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER
using PhysMat = UnityEngine.PhysicsMaterial;                    // Unity 6 renamed the type; the old name is a compile error there
using PhysMatCombine = UnityEngine.PhysicsMaterialCombine;
#else
using PhysMat = UnityEngine.PhysicMaterial;                     // the compile check's Unity 2021.3 reference assemblies
using PhysMatCombine = UnityEngine.PhysicMaterialCombine;
#endif

namespace NoHesi.Scenes
{
    /// <summary>
    /// The dedicated physics test scene (design.md §16): a long flat straight followed by a constant-radius half
    /// loop, built by the RoadNetwork from an injected <see cref="PhysicsTestTrack"/> plan, a flat skid pad beside
    /// the straight for the steering scenarios, a safety ground under all of it, the reference (or selected) bike
    /// with its wheelie and crash systems on reference assists, the HUD, the rider camera and a
    /// <see cref="ScenarioRunner"/> that scripts and measures the twelve repeatable scenarios. No traffic, police or
    /// run director: the scene exists to tune the bike, not to play.
    /// </summary>
    public sealed class PhysicsTestBootstrap : BootstrapBase
    {
        [Header("Track")]
        [Tooltip("Flat straight from the start pose to the loop (m). Design: 3 km.")] public float straightLengthM = 3000f;
        [Tooltip("The straight is planned in pieces of this length (m, whole metres; 0 = one piece). Each piece is its own road segment, so only the pieces near the start are built at once and the rest streams in and culls separately.")] public float straightPieceM = 500f;
        [Tooltip("Radius of the constant-radius loop (m); raised if needed so the lean at the road's design speed stays under its limit (216 km/h at 42 degrees: 408 m).")] public float loopRadiusM = 410f;
        [Tooltip("Total turn of the loop (deg, + right). Clamped to a half turn (180): beyond it the tail would head back across the main straight.")] [Range(-180f, 180f)] public float loopTurnDeg = 180f;
        [Tooltip("Straight after the loop (m).")] public float tailStraightM = 600f;
        [Tooltip("Lanes in the direction of travel (1..4).")] [Range(1, 4)] public int lanes = 3;
        [Tooltip("Road behind the start pose (m).")] public float startBehindM = 150f;
        [Tooltip("Every straight piece that starts within this distance of the start pose is built during scene start (m); the rest follows one piece per frame.")] public float initialBuildAheadM = 600f;
        [Tooltip("Physics step (s). 0.01 = 100 Hz as the architecture requires.")] public float fixedTimestep = 0.01f;

        [Header("Skid pad and ground")]
        [Tooltip("Build the flat open area beside the straight. The steering scenarios (cornering, countersteer, max lean, low-side) run on it: on the barriered road a held lean reaches the side barrier in under two seconds.")] public bool buildSkidPad = true;
        [Tooltip("Edge length of the square skid pad (m).")] public float skidPadSizeM = 600f;
        [Tooltip("Gap between the edge of the road's verge and the skid pad (m).")] public float skidPadGapM = 30f;
        [Tooltip("Colour of the skid pad (asphalt).")] public Color skidPadColor = new Color(0.16f, 0.16f, 0.17f);
        [Tooltip("Build a flat ground under the whole test area so a bike that leaves the pad or the verge keeps rolling instead of falling out of the world.")] public bool buildGround = true;
        [Tooltip("Edge length of the square ground (m).")] public float groundSizeM = 16000f;
        [Tooltip("How far the ground lies below the road surface (m); below the verge so the two never z-fight.")] public float groundDropM = 0.15f;
        [Tooltip("Colour of the ground.")] public Color groundColor = new Color(0.11f, 0.12f, 0.11f);

        [Header("Bike")]
        [Tooltip("Catalogue id of the bike to test; empty = the bike selected in the save.")] public string bikeId = "";
        [Tooltip("Ignore the save's upgrades and use the stock spec.")] public bool stockSpec = true;
        [Tooltip("Run on reference assists whatever the save says, so results are repeatable between players: wheelie assist off, automatic gearbox on, stability assist off, traction control on, ABS as the spec has it. Off = the saved assists apply as in a run.")] public bool referenceAssists = true;
        [Tooltip("Build the bike's primitive visuals.")] public bool bikeVisuals = true;
        [Tooltip("Wheelie system on the bike (needed by the wheelie scenarios).")] public bool enableWheelie = true;
        [Tooltip("Crash system and rider ragdoll on the bike (needed by the crash scenarios).")] public bool enableCrash = true;
        [Tooltip("Resources name of the InputBindings asset.")] public string inputBindingsResource = "InputBindings";

        [Header("Presentation")]
        [Tooltip("Apply the saved graphics tier, v-sync and frame cap (the boot scene does this too; this scene is normally opened directly).")] public bool applyDisplaySettings = true;
        [Tooltip("Time of day of the test scene.")] public TimeOfDayPreset timeOfDay = TimeOfDayPreset.Day;
        [Tooltip("Rider camera (chase/helmet).")] public bool enableCamera = true;
        [Tooltip("Bind the motion blur driver to a URP volume. Off (or without URP) the camera's speed lines take over.")] public bool enableMotionBlurVolume = true;
        [Tooltip("UI Toolkit root and HUD.")] public bool enableHud = true;
        [Tooltip("Procedural audio rig (engine, bike, crash).")] public bool enableAudio = true;
        [Tooltip("Scenario runner panel and scripts.")] public bool enableScenarioRunner = true;

        RiderAssistApplier assistApplier;
        bool assistApplierWasApplying;

        public SaveSystem Save { get; private set; }
        public LegacyInputSource InputSource { get; private set; }
        public WeatherSystem Weather { get; private set; }
        public RoadNetwork Road { get; private set; }
        /// <summary>The registered road service: <see cref="Road"/> with the skid pad's surface (null without a pad).</summary>
        public SkidPadRoad PadRoad { get; private set; }
        public PhysicsTestTrackSettings Track { get; private set; }
        /// <summary>Where the skid pad lies (valid when <see cref="SkidPad"/> is not null).</summary>
        public SkidPadLayout PadLayout { get; private set; }
        public GameObject SkidPad { get; private set; }
        public GameObject Ground { get; private set; }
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
                StraightPieceM = straightPieceM,
                StartBehindM = Mathf.Max(0f, startBehindM),
                LoopRadiusM = loopRadiusM,
                LoopTurnDeg = loopTurnDeg,
                TailStraightM = tailStraightM,
                Lanes = Mathf.Clamp(lanes, 1, 4),
                SkidPadSizeM = skidPadSizeM,
                SkidPadGapM = skidPadGapM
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
            BuildGroundAndPad();

            var spec = ResolveSpec();
            Bike = MotorcycleBuilder.Build(spec, null, bikeVisuals);
            BootstrapUtil.TryStartPose(Road, 0f, -2, 0.02f, out var pos, out var rot);
            Bike.ResetTo(pos, rot, 0f);
            if (enableWheelie)
            {
                Wheelie = Bike.gameObject.AddComponent<WheelieSystem>();
                if (referenceAssists)
                {
                    // The system reads the saved assist in Start: stop it, and keep runtime toggles out of the save.
                    Wheelie.syncAssistWithSettings = false;
                    Wheelie.assistEnabled = false;
                }
            }
            if (enableCrash) Crash = Bike.gameObject.AddComponent<CrashSystem>();
            if (referenceAssists) HoldSavedAssists();
            if (enableAudio) AudioRig.Create(Bike.transform);

            if (enableCamera)
            {
                var camGo = new GameObject("RiderCamera");
                camGo.SetActive(false);
                camGo.AddComponent<Camera>();
                RiderCam = camGo.AddComponent<RiderCamera>();
                camGo.SetActive(true);
                if (enableMotionBlurVolume) camGo.AddComponent<MotionBlurVolumeBinder>();
                else MotionBlurVolumeBinder.UseSpeedLines(camGo);
            }
            // The audio rig was created before any camera existed: settle the listener now (rider camera, else the bike).
            Listener = BootstrapUtil.EnsureAudioListener(Bike.transform);

            if (enableHud)
            {
                BootstrapUtil.EnsureUi();
                Hud = Child("UI").AddComponent<HudController>();
            }

            if (enableScenarioRunner)
            {
                Runner = BootstrapUtil.AddConfigured<ScenarioRunner>("ScenarioRunner", null, r => r.buildUi = enableHud);
                Runner.Bind(Bike);
                if (SkidPad != null) Runner.SetOpenArea(new Vector3(PadLayout.StartX, 0f, PadLayout.StartZ), 0f);
            }
        }

        /// <summary>
        /// The safety ground and the skid pad. The track's plan is flat (straight and curve kinds only) with its
        /// surface at y = 0, the start pose at the origin and the straight along +Z, which is the frame
        /// <see cref="PhysicsTestTrack.SkidPad"/> works in. With a pad the registered road becomes a
        /// <see cref="SkidPadRoad"/>, so the bike finds asphalt under it there.
        /// </summary>
        void BuildGroundAndPad()
        {
            var profile = Road.profile;
            float roadHalfWidth = Road.medianHalfWidth + Track.Lanes * Road.laneWidth + profile.shoulderWidth + profile.barrierThickness + profile.vergeWidth;
            var asphalt = new PhysMat("TestAreaAsphalt")
            {
                dynamicFriction = Road.asphaltDynamicFriction,
                staticFriction = Road.asphaltStaticFriction,
                bounciness = 0f,
                frictionCombine = PhysMatCombine.Average,
                bounceCombine = PhysMatCombine.Minimum
            };
            if (buildGround)
            {
                float size = Mathf.Max(1000f, groundSizeM);
                float drop = Mathf.Max(0.06f, groundDropM);
                // Centred on the middle of the straight; one metre thick with its top face 'drop' below the road.
                Ground = PrimitiveFactory.Box("TestGround", transform, new Vector3(0f, -drop - 0.5f, Track.StraightLengthM * 0.5f), new Vector3(size, 1f, size), PrimitiveFactory.Lit(groundColor, 0.1f), true, Layers.Road);
                Flatten(Ground, asphalt);
            }
            if (buildSkidPad)
            {
                PadLayout = PhysicsTestTrack.SkidPad(Track, roadHalfWidth);
                SkidPad = PrimitiveFactory.Box("SkidPad", transform, new Vector3(PadLayout.CenterX, -0.5f, PadLayout.CenterZ), new Vector3(PadLayout.SizeXM, 1f, PadLayout.SizeZM), PrimitiveFactory.Lit(skidPadColor, 0.25f), true, Layers.Road);
                Flatten(SkidPad, asphalt);
                PadRoad = new SkidPadRoad(Road, PadLayout);
                GameServices.Register<IRoadNetwork>(PadRoad);
            }
        }

        static void Flatten(GameObject slab, PhysMat material)
        {
            slab.isStatic = true;
            var collider = slab.GetComponent<Collider>();
            if (collider != null) collider.sharedMaterial = material;
            var renderer = slab.GetComponent<Renderer>();
            if (renderer != null) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>
        /// The persistent SaveSystem carries a RiderAssistApplier that writes the saved gearbox, ABS, stability and
        /// traction-control switches into whatever bike is registered, in every scene. It is asked to stand down for
        /// the lifetime of this scene (restored in OnDestroy), which leaves the controller's shipped defaults in force.
        /// </summary>
        void HoldSavedAssists()
        {
            if (Save == null) return;
            assistApplier = Save.GetComponent<RiderAssistApplier>();
            if (assistApplier == null) return;
            assistApplierWasApplying = assistApplier.applyAssists;
            assistApplier.applyAssists = false;
        }

        protected override void OnDestroy()
        {
            if (assistApplier != null) assistApplier.applyAssists = assistApplierWasApplying;
            assistApplier = null;
            if (PadRoad != null && ReferenceEquals(GameServices.Get<IRoadNetwork>(), PadRoad))
            {
                // Hand the service back to the road it decorates if that still exists (it unregisters itself when destroyed).
                if (Road != null) GameServices.Register<IRoadNetwork>(Road);
                else GameServices.Unregister<IRoadNetwork>();
            }
            base.OnDestroy();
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
