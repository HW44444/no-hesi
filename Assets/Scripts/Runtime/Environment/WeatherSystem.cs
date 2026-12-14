using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Environment
{
    /// <summary>
    /// Time of day, sky, fog, sun/moon lights and weather. Steps the Core DayCycleModel and
    /// WeatherModel in Update, the RainModel in FixedUpdate (its grip multiplier feeds physics), and
    /// publishes IWeatherState. Creates its own directional lights and a procedural skybox when the
    /// shader exists; otherwise BackgroundColor is exposed for the camera.
    /// </summary>
    [DefaultExecutionOrder(-240)]
    public sealed class WeatherSystem : MonoBehaviour, IWeatherState
    {
        [Header("Time of day")]
        [Tooltip("Starting time of day.")] public TimeOfDayPreset preset = TimeOfDayPreset.Sunset;
        [Tooltip("Advance the clock continuously during the run.")] public bool continuousTime = true;
        [Tooltip("Real minutes for a full 24 h cycle (design: 72 → 1 real minute = 20 game minutes).")] public float minutesPerDay = 72f;
        [Tooltip("Sun elevation at noon, degrees.")] public float maxSunElevationDeg = 75f;

        [Header("Weather")]
        [Tooltip("Weather at the start of the run.")] public WeatherKind initialWeather = WeatherKind.Clear;
        [Tooltip("Rain strength used when the initial weather is Rain (0..1).")] [Range(0.05f, 1f)] public float initialRainStrength = 0.8f;
        [Tooltip("Let the weather change on its own every few minutes.")] public bool autoWeather = true;
        [Tooltip("Seed of the automatic weather sequence.")] public int weatherSeed = 7;
        [Tooltip("Shortest weather transition, seconds.")] public float transitionMinS = 20f;
        [Tooltip("Longest weather transition, seconds.")] public float transitionMaxS = 60f;
        [Tooltip("Shortest time between automatic weather changes, seconds.")] public float changeIntervalMinS = 90f;
        [Tooltip("Longest time between automatic weather changes, seconds.")] public float changeIntervalMaxS = 240f;
        [Tooltip("Rain probability per change at difficulty 0.")] [Range(0f, 1f)] public float rainProbabilityMin = 0.15f;
        [Tooltip("Rain probability per change at difficulty 1.")] [Range(0f, 1f)] public float rainProbabilityMax = 0.4f;

        [Header("Rain model")]
        [Tooltip("Multiplier on the storm's rain versus player speed in m/s (apparent intensity).")] public AnimationCurve rainSpeedFactor = EnvironmentCurves.Linear((0f, 1f), (100f / 3.6f, 1.6f), (200f / 3.6f, 2.4f), (300f / 3.6f, 3f));
        [Tooltip("Grip multiplier versus road wetness.")] public AnimationCurve wetGrip = EnvironmentCurves.Linear((0f, 1f), (0.5f, 0.8f), (1f, 0.62f));
        [Tooltip("Time constant for the road getting wet, seconds.")] public float wettingTauS = 15f;
        [Tooltip("Time constant for the road drying, seconds.")] public float dryingTauS = 90f;
        [Tooltip("Speed at which visor droplet streaking saturates, m/s.")] public float visorSpeedRefMs = 80f;
        [Tooltip("Visibility lost at full apparent rain intensity.")] [Range(0f, 1f)] public float visibilityRainLoss = 0.55f;
        [Tooltip("Visibility lost at night.")] [Range(0f, 1f)] public float visibilityNightLoss = 0.25f;

        [Header("Truck spray (design §5.6)")]
        [Tooltip("Following a truck on a wet road costs visibility: the strongest spray cone of the same-direction trucks ahead feeds the rain model.")] public bool truckSprayOcclusion = true;
        [Tooltip("Visibility lost right behind a truck's spray (design: 30 %).")] [Range(0f, 1f)] public float sprayVisibilityLoss = 0.3f;
        [Tooltip("Length of a truck's spray cone behind it (m).")] public float sprayConeLengthM = 30f;
        [Tooltip("Half-width growth of the cone per metre behind the truck.")] public float sprayConeSpreadPerM = 0.08f;
        [Tooltip("Truck speed at which its spray is at full strength (m/s).")] public float sprayRefSpeedMs = 25f;
        [Tooltip("Wetness above which standing water collects in the lane ruts (design: W > 0.8). RainEffects places the patches.")] [Range(0.5f, 0.99f)] public float standingWaterThreshold = 0.8f;

        [Header("Lighting")]
        [Tooltip("Key light colour over the day (0 midnight, 0.5 noon).")] public Gradient sunColor;
        [Tooltip("Key light intensity factor versus sun elevation in degrees.")] public AnimationCurve sunIntensityByElevation = EnvironmentCurves.Linear((-5f, 0f), (5f, 0.45f), (15f, 0.85f), (75f, 1f));
        [Tooltip("Key light intensity at full strength.")] public float sunIntensityMax = 1.6f;
        [Tooltip("Moon light colour.")] public Color moonColor = new Color(0.45f, 0.55f, 0.85f);
        [Tooltip("Moon light intensity at full strength.")] public float moonIntensityMax = 0.25f;
        [Tooltip("Ambient colour over the day.")] public Gradient ambientColor;
        [Tooltip("Ambient intensity multiplier.")] public float ambientIntensity = 1f;
        [Tooltip("Key light multiplier under full overcast.")] [Range(0f, 1f)] public float sunOvercastMultiplier = 0.4f;
        [Tooltip("Ambient multiplier under full overcast.")] [Range(0f, 1f)] public float ambientOvercastMultiplier = 0.6f;
        [Tooltip("Shadows from the key light.")] public bool castShadows = true;

        [Header("Fog and sky")]
        [Tooltip("Fog colour over the day.")] public Gradient fogColor;
        [Tooltip("Fog end distance in clear weather, metres.")] public float fogEndClear = 1300f;
        [Tooltip("Fog end distance in a downpour, metres.")] public float fogEndRain = 320f;
        [Tooltip("Fog start as a fraction of the fog end.")] [Range(0f, 0.9f)] public float fogStartFraction = 0.12f;
        [Tooltip("Fog end multiplier at night.")] [Range(0.2f, 1f)] public float fogEndNightMultiplier = 0.8f;
        [Tooltip("Fog end multiplier under full overcast.")] [Range(0.2f, 1f)] public float fogEndOvercastMultiplier = 0.7f;
        [Tooltip("Sky tint over the day (procedural skybox).")] public Gradient skyTint;
        [Tooltip("Ground colour of the procedural skybox.")] public Color skyGroundColor = new Color(0.1f, 0.1f, 0.13f);
        [Tooltip("Skybox exposure in daylight.")] public float skyExposureDay = 1.25f;
        [Tooltip("Skybox exposure at night.")] public float skyExposureNight = 0.3f;
        [Tooltip("Use Shader 'Skybox/Procedural' when available.")] public bool useProceduralSkybox = true;

        [Header("Lightning")]
        [Tooltip("Lightning flashes during heavy rain.")] public bool lightning = true;
        [Tooltip("Base rain strength above which lightning occurs.")] [Range(0f, 1f)] public float lightningRainThreshold = 0.8f;
        [Tooltip("Shortest gap between flashes, seconds.")] public float lightningMinIntervalS = 8f;
        [Tooltip("Longest gap between flashes, seconds.")] public float lightningMaxIntervalS = 30f;
        [Tooltip("Flash duration, seconds.")] public float flashDurationS = 0.12f;
        [Tooltip("Ambient boost at the peak of a flash.")] public float flashIntensity = 2.5f;
        [Tooltip("Nearest lightning strike distance, metres (thunder delay = distance / 343).")] public float lightningMinDistanceM = 400f;
        [Tooltip("Farthest lightning strike distance, metres.")] public float lightningMaxDistanceM = 3000f;

        [SerializeField, HideInInspector] bool defaultsBuilt;

        readonly DayCycleModel day = new DayCycleModel();
        WeatherModel weather;
        readonly RainModel rain = new RainModel();
        Light sun, moon;
        Material skybox;
        System.Random lightningRng;
        float lightningTimer, flashTimer;
        float lastSpeed;
        bool playerInTunnel;

        // ---- IWeatherState ----
        public WeatherKind Kind => (WeatherKind)(int)weather.Kind;
        public float RainIntensity => rain.EffectiveIntensity;
        public float Wetness => rain.Wetness;
        public float VisorDroplets => rain.VisorDroplets;
        public float Visibility => rain.Visibility;
        public float TimeOfDay01 => day.Time01;
        public bool IsNight => day.IsNight();
        public float GripMultiplier => rain.GripMultiplier;
        public SurfaceState SurfaceAt(Vector3 worldPosition) => SurfaceProvider.Evaluate(worldPosition, GameServices.Road, this);

        // ---- Extra surface for the other areas ----
        /// <summary>The storm's own strength before speed scaling (drives spray and wetness).</summary>
        public float BaseRain => rain.BaseRain;
        /// <summary>Cloud cover 0..1.</summary>
        public float Overcast01 => weather.Overcast01;
        /// <summary>0 in daylight, 1 at night: neon, street lamps, window lights.</summary>
        public float NeonFactor => day.NeonFactor();
        public DayState DayState => day.State();
        public float SunElevationDeg => day.SunElevationDeg();
        /// <summary>Horizon colour for cameras that clear to a solid colour (no skybox).</summary>
        public Color BackgroundColor { get; private set; } = new Color(0.7f, 0.8f, 0.9f);
        /// <summary>0..1 brightness of the current lightning flash.</summary>
        public float LightningFlash01 => flashDurationS > 0f ? Mathf.Clamp01(flashTimer / flashDurationS) : 0f;
        /// <summary>Raised on each lightning strike with its distance in metres (audio delays the thunder by distance / 343).</summary>
        public event Action<float> LightningStruck;
        /// <summary>0..1 streak factor for droplets (0 round drops, 1 horizontal streaks).</summary>
        public float DropletStreak => rain.SpeedFactor01;
        /// <summary>0..1 share of the view filled by a truck's spray (the visibility term already includes it).</summary>
        public float SprayOcclusion => rain.SprayOcclusion;
        /// <summary>0..1 standing water in the lane ruts (0 until wetness passes standingWaterThreshold).</summary>
        public float StandingWater01 => rain.StandingWater01;
        public Light SunLight => sun;
        public Light MoonLight => moon;
        public DayCycleModel Day => day;
        public RainModel Rain => rain;
        public WeatherModel Weather => weather;
        public bool PlayerInTunnel => playerInTunnel;

        void Reset() { BuildDefaults(); }

        void OnValidate()
        {
            if (!defaultsBuilt) BuildDefaults();
            ApplyModelSettings();
        }

        void Awake()
        {
            if (!defaultsBuilt || sunColor == null || sunColor.colorKeys.Length < 2) BuildDefaults();
            weather = new WeatherModel(weatherSeed);
            lightningRng = new System.Random(weatherSeed * 31 + 7);
            ApplyModelSettings();
            day.SetPreset((TimeOfDayPresetCore)(int)preset);
            weather.SetKind((WeatherKindCore)(int)initialWeather, initialRainStrength, true);
            rain.Reset();
            rain.BaseRain = weather.BaseRain;
            if (initialWeather == WeatherKind.Rain) rain.SetWetness(initialRainStrength);
            CreateLights();
            CreateSkybox();
            lightningTimer = NextLightningInterval();
            GameServices.Register<IWeatherState>(this);
            ApplyEnvironment();
        }

        void OnDestroy()
        {
            if (ReferenceEquals(GameServices.Get<IWeatherState>(), this)) GameServices.Unregister<IWeatherState>();
            if (skybox != null && RenderSettings.skybox == skybox) RenderSettings.skybox = null;
            if (sun != null && RenderSettings.sun == sun) RenderSettings.sun = null;
        }

        /// <summary>Pushes the Inspector values into the Core models.</summary>
        public void ApplyModelSettings()
        {
            day.MinutesPerDay = continuousTime ? minutesPerDay : 0f;
            day.MaxElevationDeg = maxSunElevationDeg;
            rain.SpeedFactor = EnvironmentCurves.ToCore(rainSpeedFactor, 24);
            rain.WetGrip = EnvironmentCurves.ToCore(wetGrip, 24);
            rain.WettingTauS = wettingTauS;
            rain.DryingTauS = dryingTauS;
            rain.VisorSpeedRefMs = visorSpeedRefMs;
            rain.VisibilityRainLoss = visibilityRainLoss;
            rain.VisibilityNightLoss = visibilityNightLoss;
            rain.SprayVisibilityLoss = sprayVisibilityLoss;
            rain.SprayConeLengthM = sprayConeLengthM;
            rain.SprayConeSpreadPerM = sprayConeSpreadPerM;
            rain.SprayRefSpeedMs = sprayRefSpeedMs;
            rain.StandingWaterThreshold = standingWaterThreshold;
            if (weather != null)
            {
                weather.AutoChange = autoWeather;
                weather.TransitionMinS = transitionMinS;
                weather.TransitionMaxS = transitionMaxS;
                weather.ChangeIntervalMinS = changeIntervalMinS;
                weather.ChangeIntervalMaxS = changeIntervalMaxS;
                weather.RainProbabilityAtMinDifficulty = rainProbabilityMin;
                weather.RainProbabilityAtMaxDifficulty = rainProbabilityMax;
            }
        }

        void BuildDefaults()
        {
            defaultsBuilt = true;
            sunColor = MakeGradient(
                (0f, new Color(0.3f, 0.35f, 0.6f)), (0.2f, new Color(0.55f, 0.35f, 0.5f)), (0.26f, new Color(1f, 0.5f, 0.25f)),
                (0.33f, new Color(1f, 0.82f, 0.62f)), (0.5f, new Color(1f, 0.97f, 0.92f)), (0.67f, new Color(1f, 0.82f, 0.6f)),
                (0.74f, new Color(1f, 0.42f, 0.38f)), (0.8f, new Color(0.55f, 0.3f, 0.55f)), (1f, new Color(0.3f, 0.35f, 0.6f)));
            ambientColor = MakeGradient(
                (0f, new Color(0.05f, 0.06f, 0.13f)), (0.22f, new Color(0.18f, 0.14f, 0.26f)), (0.27f, new Color(0.45f, 0.3f, 0.38f)),
                (0.5f, new Color(0.58f, 0.63f, 0.72f)), (0.73f, new Color(0.5f, 0.28f, 0.42f)), (0.8f, new Color(0.12f, 0.09f, 0.22f)), (1f, new Color(0.05f, 0.06f, 0.13f)));
            fogColor = MakeGradient(
                (0f, new Color(0.04f, 0.05f, 0.1f)), (0.22f, new Color(0.25f, 0.18f, 0.3f)), (0.27f, new Color(0.85f, 0.55f, 0.5f)),
                (0.5f, new Color(0.72f, 0.82f, 0.92f)), (0.73f, new Color(0.9f, 0.45f, 0.55f)), (0.8f, new Color(0.1f, 0.07f, 0.18f)), (1f, new Color(0.04f, 0.05f, 0.1f)));
            skyTint = MakeGradient(
                (0f, new Color(0.05f, 0.06f, 0.15f)), (0.22f, new Color(0.3f, 0.15f, 0.35f)), (0.27f, new Color(0.9f, 0.45f, 0.6f)),
                (0.5f, new Color(0.5f, 0.7f, 1f)), (0.73f, new Color(0.95f, 0.4f, 0.6f)), (0.8f, new Color(0.12f, 0.08f, 0.25f)), (1f, new Color(0.05f, 0.06f, 0.15f)));
        }

        static Gradient MakeGradient(params (float t, Color c)[] keys)
        {
            var g = new Gradient();
            var ck = new GradientColorKey[keys.Length];
            for (int i = 0; i < keys.Length; i++) ck[i] = new GradientColorKey(keys[i].c, keys[i].t);
            g.SetKeys(ck, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return g;
        }

        void CreateLights()
        {
            var sunGo = new GameObject("Sun");
            sunGo.transform.SetParent(transform, false);
            sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = castShadows ? LightShadows.Soft : LightShadows.None;
            sun.shadowStrength = 0.85f;
            var moonGo = new GameObject("Moon");
            moonGo.transform.SetParent(transform, false);
            moon = moonGo.AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.shadows = LightShadows.None;
            moon.color = moonColor;
            RenderSettings.sun = sun;
        }

        void CreateSkybox()
        {
            if (!useProceduralSkybox) return;
            var shader = Shader.Find("Skybox/Procedural");
            if (shader == null) return;
            skybox = new Material(shader) { name = "NoHesi Sky" };
            if (skybox.HasProperty("_SunSize")) skybox.SetFloat("_SunSize", 0.04f);
            if (skybox.HasProperty("_SunSizeConvergence")) skybox.SetFloat("_SunSizeConvergence", 5f);
            RenderSettings.skybox = skybox;
        }

        // ---------------------------------------------------------------- public controls

        public void SetPreset(TimeOfDayPreset p) { preset = p; day.SetPreset((TimeOfDayPresetCore)(int)p); ApplyEnvironment(); }
        public void SetTimeOfDay(float time01) { day.SetTime(time01); ApplyEnvironment(); }

        /// <summary>Starts a weather transition (or applies it instantly).</summary>
        public void SetWeather(WeatherKind kind, float rainStrength = 0.8f, bool immediate = false)
        {
            weather.SetKind((WeatherKindCore)(int)kind, rainStrength, immediate);
            if (immediate)
            {
                rain.BaseRain = weather.BaseRain;
                if (kind == WeatherKind.Rain) rain.SetWetness(weather.BaseRain); else rain.SetWetness(0f);
            }
        }

        // ---------------------------------------------------------------- stepping

        void FixedUpdate()
        {
            float speed = 0f;
            bool tunnel = false;
            float occlusion = 0f;
            if (GameServices.TryGet<IPlayerMotorcycle>(out var player) && player.Transform != null)
            {
                speed = player.Velocity.magnitude;
                if (GameServices.TryGet<IRoadNetwork>(out var road))
                {
                    var s = road.Sample(player.Transform.position);
                    if (s.Valid) tunnel = s.InTunnel;
                }
                if (truckSprayOcclusion && !tunnel) occlusion = TruckSprayOcclusion(player.Transform.position);
            }
            lastSpeed = speed;
            playerInTunnel = tunnel;
            rain.BaseRain = weather.BaseRain;
            rain.SpeedMs = speed;
            rain.IsNight = day.IsNight();
            rain.InTunnel = tunnel;
            rain.SprayOcclusion = occlusion;
            rain.Step(Time.fixedDeltaTime);
        }

        /// <summary>Strongest spray cone among the same-direction trucks ahead of the player (Traffic area's manager, read-only; 0 without one).</summary>
        float TruckSprayOcclusion(Vector3 playerPos)
        {
            if (rain.Wetness <= 0.001f) return 0f;
            var traffic = GameServices.Get<NoHesi.Traffic.TrafficManager>();
            if (traffic == null) return 0f;
            float best = 0f;
            var vehicles = traffic.Active;
            for (int i = 0; i < vehicles.Count; i++)
            {
                var v = vehicles[i];
                if (!v.IsActive || v.IsOncoming || v.Archetype.Class != NoHesi.Core.Traffic.VehicleClass.Truck) continue;
                Vector3 delta = playerPos - v.Body.position;
                if (delta.sqrMagnitude > (rain.SprayConeLengthM + 20f) * (rain.SprayConeLengthM + 20f)) continue;
                v.LocalOffsetOf(playerPos, out float lateral, out float longitudinal);
                float behind = -longitudinal - v.Archetype.HalfLength;   // metres behind the rear bumper
                float o = rain.SprayOcclusionFor(behind, lateral, v.Archetype.HalfWidth, v.SpeedMs, rain.Wetness);
                if (o > best) best = o;
            }
            return best;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            day.Step(dt);
            float difficulty = GameServices.TryGet<IRunClock>(out var run) ? run.Difficulty01 : 0f;
            weather.Step(dt, difficulty);
            StepLightning(dt);
            ApplyEnvironment();
        }

        float NextLightningInterval() => lightningMinIntervalS + (float)lightningRng.NextDouble() * Mathf.Max(0f, lightningMaxIntervalS - lightningMinIntervalS);

        void StepLightning(float dt)
        {
            if (flashTimer > 0f) flashTimer -= dt;
            if (!lightning || weather.BaseRain < lightningRainThreshold) { lightningTimer = Mathf.Max(lightningTimer, 1f); return; }
            lightningTimer -= dt;
            if (lightningTimer > 0f) return;
            lightningTimer = NextLightningInterval();
            flashTimer = flashDurationS;
            float distance = lightningMinDistanceM + (float)lightningRng.NextDouble() * Mathf.Max(0f, lightningMaxDistanceM - lightningMinDistanceM);
            LightningStruck?.Invoke(distance);
        }

        /// <summary>Writes lights, ambient, fog and sky from the models. Safe to call any time.</summary>
        public void ApplyEnvironment()
        {
            float t = day.Time01;
            float elev = day.SunElevationDeg();
            float az = day.SunAzimuthDeg();
            float overcast = weather.Overcast01;
            float sunFactor = Mathf.Clamp01(sunIntensityByElevation.Evaluate(elev)) * Mathf.Lerp(1f, sunOvercastMultiplier, overcast);
            float moonFactor = day.MoonStrength() * Mathf.Lerp(1f, sunOvercastMultiplier, overcast);
            var grey = new Color(0.5f, 0.52f, 0.55f);

            if (sun != null)
            {
                sun.transform.rotation = Quaternion.Euler(elev, az, 0f);
                sun.color = Color.Lerp(sunColor.Evaluate(t), grey, overcast * 0.6f);
                sun.intensity = sunIntensityMax * sunFactor;
                sun.enabled = sun.intensity > 0.001f;
                sun.shadows = castShadows && sun.enabled ? LightShadows.Soft : LightShadows.None;
            }
            if (moon != null)
            {
                moon.transform.rotation = Quaternion.Euler(-elev, az + 180f, 0f);
                moon.color = moonColor;
                moon.intensity = moonIntensityMax * moonFactor;
                moon.enabled = moon.intensity > 0.001f;
            }

            var ambient = Color.Lerp(ambientColor.Evaluate(t), grey * 0.5f, overcast * 0.5f) * ambientIntensity * Mathf.Lerp(1f, ambientOvercastMultiplier, overcast);
            float flash = LightningFlash01;
            if (flash > 0f) ambient += new Color(0.8f, 0.85f, 1f) * (flash * flashIntensity);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = ambient;

            var fog = Color.Lerp(fogColor.Evaluate(t), grey * Mathf.Lerp(0.3f, 1f, day.SunStrength()), overcast * 0.7f);
            float vis01 = Mathf.InverseLerp(rain.MinVisibility, 1f, rain.Visibility);
            float fogEnd = Mathf.Lerp(fogEndRain, fogEndClear, vis01);
            fogEnd *= Mathf.Lerp(1f, fogEndNightMultiplier, day.NeonFactor());
            fogEnd *= Mathf.Lerp(1f, fogEndOvercastMultiplier, overcast);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = fog;
            RenderSettings.fogStartDistance = fogEnd * fogStartFraction;
            RenderSettings.fogEndDistance = fogEnd;
            BackgroundColor = fog;

            if (skybox != null)
            {
                var tint = Color.Lerp(skyTint.Evaluate(t), grey, overcast * 0.8f);
                if (skybox.HasProperty("_SkyTint")) skybox.SetColor("_SkyTint", tint);
                if (skybox.HasProperty("_GroundColor")) skybox.SetColor("_GroundColor", Color.Lerp(skyGroundColor, fog, 0.5f));
                if (skybox.HasProperty("_Exposure")) skybox.SetFloat("_Exposure", Mathf.Lerp(skyExposureNight, skyExposureDay, day.SunStrength()) * Mathf.Lerp(1f, 0.6f, overcast));
                if (skybox.HasProperty("_AtmosphereThickness")) skybox.SetFloat("_AtmosphereThickness", Mathf.Lerp(1f, 1.9f, day.HorizonGlow()));
            }
        }

        /// <summary>Last player speed fed to the rain model (m/s).</summary>
        public float PlayerSpeedMs => lastSpeed;
    }
}
