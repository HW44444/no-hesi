using System.Collections.Generic;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Environment
{
    /// <summary>
    /// Rain and spray particles. A local-space rain volume follows the player and inherits the
    /// negative bike velocity so the stretched drops streak backwards; two spray cones sit at the
    /// wheels with emission scaled by speed × wetness. The static VehicleSpray helper hands pooled
    /// spray emitters to traffic. Visor droplets are a value on IWeatherState rendered by Camera/UI.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class RainEffects : MonoBehaviour
    {
        [Header("Rain volume")]
        [Tooltip("Share of the particle budget in the air = rain intensity ^ this. 1 = proportional; below 1 a drizzle keeps more drops. The full budget is only used by a downpour at top speed.")] [Range(0.2f, 2f)] public float rainDensityExponent = 0.6f;
        [Tooltip("Side length of the box the rain is emitted from, metres.")] public float rainAreaSize = 40f;
        [Tooltip("Height of the emission box above the player.")] public float rainHeight = 16f;
        [Tooltip("Height above the bike's origin at which the falling drops meet the rider's eyes. The volume leads the bike by the distance covered while a drop falls to it.")] public float eyeHeightM = 1.2f;
        [Tooltip("Extra lead in seconds of travel on top of that, so more drops cross the view ahead of the rider than behind.")] public float leadSeconds = 0.08f;
        [Tooltip("Initial fall speed of a drop, m/s.")] public float dropSpeed = 11f;
        [Tooltip("Extra gravity on drops (0 = none).")] public float dropGravity = 0.6f;
        [Tooltip("Seconds a drop lives beyond the time it needs to fall to the road (covers dips; longer wastes budget under the road).")] public float dropLifetimeMarginS = 0.05f;
        [Tooltip("Smallest drop width, metres.")] public float dropSizeMin = 0.025f;
        [Tooltip("Largest drop width, metres.")] public float dropSizeMax = 0.05f;
        [Tooltip("Streak length as a multiple of drop speed (stretched billboard velocity scale).")] public float streakVelocityScale = 0.045f;
        [Tooltip("Drop colour and alpha.")] public Color dropColor = new Color(0.8f, 0.86f, 0.95f, 0.45f);
        [Tooltip("Fraction of the bike velocity the drops inherit backwards (1 = physically correct relative motion).")] [Range(0f, 1.5f)] public float velocityBackFactor = 1f;

        [Header("Tyre spray")]
        [Tooltip("Particles per second per wheel at reference speed and full wetness.")] public float maxSprayRate = 350f;
        [Tooltip("Speed below which the tyres throw no spray, m/s.")] public float sprayMinSpeedMs = 4f;
        [Tooltip("Speed at which spray reaches its maximum rate, m/s.")] public float sprayRefSpeedMs = 45f;
        [Tooltip("Spray particle lifetime, seconds.")] public float sprayLifetime = 0.7f;
        [Tooltip("Spray particle start size, metres.")] public float spraySize = 0.35f;
        [Tooltip("Spray colour and alpha (at the centre of a soft particle).")] public Color sprayColor = new Color(0.85f, 0.88f, 0.92f, 0.45f);
        [Tooltip("Cone angle of the spray, degrees.")] public float sprayConeAngle = 22f;

        [Header("Quality")]
        [Tooltip("Max rain particles on the Low tier.")] public int rainBudgetLow = 300;
        [Tooltip("Max rain particles on the Medium tier.")] public int rainBudgetMedium = 1200;
        [Tooltip("Max rain particles on the High tier.")] public int rainBudgetHigh = 2200;
        [Tooltip("Max rain particles on the Ultra tier (design §15: 300–3000).")] public int rainBudgetUltra = 3000;

        [Header("Vehicle spray pool")]
        [Tooltip("Pooled spray emitters available to traffic through RainEffects.VehicleSpray.")] public int vehicleSprayPoolSize = 24;
        [Tooltip("Seconds without a refresh after which a vehicle spray emitter is released.")] public float vehicleSprayTimeoutS = 0.5f;
        [Tooltip("Vehicles farther than this from the player get no spray emitter, so the pool goes to the ones that can be seen (m).")] public float vehicleSprayMaxDistanceM = 160f;

        [Header("Standing water (design §5.6)")]
        [Tooltip("Place flat water patches in the lane ruts once the weather's standing water rises (wetness above the WeatherSystem threshold, 0.8).")] public bool standingWater = true;
        [Tooltip("Patches kept around the player (pooled, moved along as the road streams).")] public int waterPatchCount = 28;
        [Tooltip("Length of a patch along the road at full standing water (m).")] public float waterPatchLengthM = 7f;
        [Tooltip("Width of a patch across the rut (m).")] public float waterPatchWidthM = 0.55f;
        [Tooltip("Offset of the wheel ruts from the lane centre (m).")] public float waterRutOffsetM = 0.8f;
        [Tooltip("Patches are spread from this far behind the player (m)…")] public float waterBehindM = 20f;
        [Tooltip("…to this far ahead (m).")] public float waterAheadM = 160f;
        [Tooltip("Height of a patch above the road surface (m, avoids z-fighting).")] public float waterLiftM = 0.012f;
        [Tooltip("Colour of the standing water (dark, glossy).")] public Color waterColor = new Color(0.07f, 0.09f, 0.12f, 1f);
        [Tooltip("Smoothness of the water material (reflective).")] [Range(0f, 1f)] public float waterSmoothness = 0.96f;

        ParticleSystem rainPs;
        int appliedRainBudget;
        float fallToEyeS, dropLifeS;   // from the drop settings: fall time to eye height, and the lifetime of a drop
        ParticleSystemRenderer rainRenderer;
        ParticleSystem sprayFront, sprayRear;
        WheelCollider frontWheel, rearWheel;
        Transform boundPlayer;
        static Material rainMaterial, sprayMaterial;
        static Texture2D softParticle;

        public ParticleSystem RainSystem => rainPs;
        public ParticleSystem FrontSpray => sprayFront;
        public ParticleSystem RearSpray => sprayRear;
        /// <summary>Current drops per second.</summary>
        public float RainRate { get; private set; }
        /// <summary>Lifetime of a drop in seconds (fall time to the road + margin): RainRate × this is the steady drop count.</summary>
        public float DropLifetimeS => dropLifeS;
        /// <summary>Seconds a drop falls until it is at the rider's eye height.</summary>
        public float FallToEyeS => fallToEyeS;
        /// <summary>Particle budget of the current rain tier.</summary>
        public int ActiveRainBudget => appliedRainBudget;
        /// <summary>Current spray rate per wheel.</summary>
        public float SprayRate { get; private set; }
        /// <summary>Water patches currently shown.</summary>
        public int ActiveWaterPatches { get; private set; }

        // ---- standing water pool ----
        readonly List<Transform> waterPatches = new List<Transform>(32);
        Transform waterRoot;
        Mesh waterMesh;
        Material waterMaterial;

        // ---- static vehicle spray pool ----
        sealed class SprayEmitter
        {
            public ParticleSystem Ps;
            public Transform AttachedTo;
            public float LastRefresh;
        }
        static readonly List<SprayEmitter> vehicleSprays = new List<SprayEmitter>(32);
        static Transform sprayPoolRoot;
        static float sprayTimeout = 0.5f;
        static int sprayPoolLimit = 24;
        static float sprayMaxRate = 350f, sprayMinSpeed = 4f, sprayRefSpeed = 45f, sprayLife = 0.7f, spraySz = 0.35f, sprayCone = 22f;
        static float sprayMaxDistance = 160f;
        static int lastPruneFrame = -1;
        static Color spraySharedColor = new Color(0.85f, 0.88f, 0.92f, 0.45f);

        /// <summary>Plain material of the thin rain streaks.</summary>
        static Material RainMaterial
        {
            get
            {
                if (rainMaterial == null) rainMaterial = MakeParticleMaterial("NoHesi Rain");
                return rainMaterial;
            }
        }

        /// <summary>Material of the spray: a soft round puff, so the billboards never show their edges.</summary>
        static Material SprayMaterial
        {
            get
            {
                if (sprayMaterial != null) return sprayMaterial;
                sprayMaterial = MakeParticleMaterial("NoHesi Spray");
                if (softParticle == null) softParticle = MakeSoftParticle(64);
                if (sprayMaterial.HasProperty("_BaseMap")) sprayMaterial.SetTexture("_BaseMap", softParticle);
                if (sprayMaterial.HasProperty("_MainTex")) sprayMaterial.SetTexture("_MainTex", softParticle);
                return sprayMaterial;
            }
        }

        static Material MakeParticleMaterial(string name)
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var m = new Material(shader) { name = name };
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            m.renderQueue = 3000;
            return m;
        }

        /// <summary>White texture whose alpha falls off smoothly from the centre to nothing at the inscribed circle.</summary>
        static Texture2D MakeSoftParticle(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "SoftParticle", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - half) / (half - 1f), dy = (y + 0.5f - half) / (half - 1f);
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    a = a * a * (3f - 2f * a);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        void Awake()
        {
            sprayTimeout = vehicleSprayTimeoutS;
            sprayPoolLimit = vehicleSprayPoolSize;
            sprayMaxRate = maxSprayRate; sprayMinSpeed = sprayMinSpeedMs; sprayRefSpeed = sprayRefSpeedMs; sprayLife = sprayLifetime; spraySz = spraySize; sprayCone = sprayConeAngle;
            spraySharedColor = sprayColor;
            sprayMaxDistance = vehicleSprayMaxDistanceM;
            float g = Mathf.Abs(Physics.gravity.y) * Mathf.Max(0f, dropGravity);
            fallToEyeS = RainVolumeModel.FallTimeS(rainHeight - eyeHeightM, dropSpeed, g);
            dropLifeS = RainVolumeModel.FallTimeS(rainHeight, dropSpeed, g) + Mathf.Max(0f, dropLifetimeMarginS);
            CreateRain();
            sprayFront = CreateSpray("SprayFront", transform);
            sprayRear = CreateSpray("SprayRear", transform);
            CreateWaterPatches();
        }

        void CreateWaterPatches()
        {
            waterRoot = new GameObject("StandingWater").transform;
            waterRoot.SetParent(transform, false);
            // Unit quad in the XZ plane (length along +Z), scaled per patch.
            var verts = new List<Vector3> { new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) };
            var tris = new List<int> { 0, 1, 2, 0, 2, 3 };
            var uvs = new List<Vector2> { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
            waterMesh = PrimitiveFactory.BuildMesh(verts, tris, uvs, "WaterPatch");
            waterMaterial = PrimitiveFactory.Lit(waterColor, waterSmoothness, 0f);
            int n = Mathf.Max(0, waterPatchCount);
            for (int i = 0; i < n; i++)
            {
                var go = PrimitiveFactory.MeshObject("WaterPatch", waterRoot, waterMesh, waterMaterial, false, Layers.Environment);
                var r = go.GetComponent<MeshRenderer>();
                if (r != null) { r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; }
                go.SetActive(false);
                waterPatches.Add(go.transform);
            }
        }

        void OnDestroy()
        {
            // The pool goes with the component. Nothing is created or re-parented here: during a scene unload that would
            // touch objects that are being destroyed. VehicleSpray builds a new pool when it is needed again.
            for (int i = 0; i < vehicleSprays.Count; i++) if (vehicleSprays[i].Ps != null) Destroy(vehicleSprays[i].Ps.gameObject);
            vehicleSprays.Clear();
            if (sprayPoolRoot != null) Destroy(sprayPoolRoot.gameObject);
            sprayPoolRoot = null;
            if (waterMesh != null) Destroy(waterMesh);
        }

        int RainBudget()
        {
            var tier = GraphicsTier.Medium;
            // The rain-quality setting pins a tier of its own; "match preset" follows the quality preset (design §13.2 / §15).
            if (GameServices.TryGet<ISaveService>(out var save) && save.Data != null && save.Data.settings != null) tier = save.Data.settings.EffectiveRainTier;
            switch (tier)
            {
                case GraphicsTier.Low: return rainBudgetLow;
                case GraphicsTier.High: return rainBudgetHigh;
                case GraphicsTier.Ultra: return rainBudgetUltra;
                default: return rainBudgetMedium;
            }
        }

        void CreateRain()
        {
            var go = new GameObject("Rain");
            go.transform.SetParent(transform, false);
            rainPs = go.AddComponent<ParticleSystem>();
            rainPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = rainPs.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = dropLifeS;
            main.startSpeed = dropSpeed;
            main.startSize = new ParticleSystem.MinMaxCurve(dropSizeMin, dropSizeMax);
            main.startColor = dropColor;
            main.gravityModifier = dropGravity;
            appliedRainBudget = RainBudget();
            main.maxParticles = appliedRainBudget;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;   // the rain is already there when the rider looks back or up
            var shape = rainPs.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(rainAreaSize, rainAreaSize, 1f);
            shape.position = new Vector3(0f, rainHeight, 0f);
            shape.rotation = new Vector3(90f, 0f, 0f);   // box emits along its local +Z: point it down
            var vel = rainPs.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = 0f; vel.y = 0f; vel.z = 0f;
            var em = rainPs.emission;
            em.enabled = true;
            em.rateOverTime = 0f;
            rainRenderer = go.GetComponent<ParticleSystemRenderer>();
            rainRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            rainRenderer.velocityScale = streakVelocityScale;
            rainRenderer.lengthScale = 1.5f;
            rainRenderer.cameraVelocityScale = 0f;
            rainRenderer.sharedMaterial = RainMaterial;
            rainRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rainRenderer.receiveShadows = false;
            rainPs.Play(true);
        }

        static ParticleSystem CreateSpray(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = sprayLife;
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 6f);
            main.startSize = new ParticleSystem.MinMaxCurve(spraySz * 0.6f, spraySz * 1.4f);
            main.startColor = spraySharedColor;
            main.gravityModifier = 0.15f;
            main.maxParticles = 400;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = sprayCone;
            shape.radius = 0.08f;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, EnvironmentCurves.Linear((0f, 0.4f), (0.3f, 1f), (1f, 2.2f)));
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.6f, 0.4f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var em = ps.emission;
            em.enabled = true;
            em.rateOverTime = 0f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.sharedMaterial = SprayMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play(true);
            return ps;
        }

        /// <summary>Spray emission rate for a ground speed and wetness.</summary>
        public static float SprayRateFor(float speedMs, float wetness)
        {
            float t = Mathf.InverseLerp(sprayMinSpeed, Mathf.Max(sprayMinSpeed + 1f, sprayRefSpeed), Mathf.Abs(speedMs));
            return sprayMaxRate * t * Mathf.Clamp01(wetness);
        }

        void BindPlayer(IPlayerMotorcycle player)
        {
            if (player == null || player.Transform == null) { boundPlayer = null; frontWheel = null; rearWheel = null; return; }
            if (boundPlayer == player.Transform) return;
            boundPlayer = player.Transform;
            frontWheel = null; rearWheel = null;
            var wheels = boundPlayer.GetComponentsInChildren<WheelCollider>();
            float best = float.NegativeInfinity, worst = float.PositiveInfinity;
            for (int i = 0; i < wheels.Length; i++)
            {
                float z = boundPlayer.InverseTransformPoint(wheels[i].transform.position).z;
                if (z > best) { best = z; frontWheel = wheels[i]; }
                if (z < worst) { worst = z; rearWheel = wheels[i]; }
            }
            if (frontWheel == rearWheel) rearWheel = null;
        }

        void LateUpdate()
        {
            var weather = GameServices.Weather;
            var player = GameServices.Player;
            BindPlayer(player);
            float wetness = weather != null ? weather.Wetness : 0f;
            var vel = Vector3.zero;
            var pos = transform.position;
            var forward = Vector3.forward;
            var up = Vector3.up;
            if (boundPlayer != null)
            {
                vel = player.Velocity;
                pos = boundPlayer.position;
                forward = boundPlayer.forward;
                up = boundPlayer.up;
            }
            var road = GameServices.Road;
            var playerSample = default(RoadSample);
            if (road != null && boundPlayer != null && (wetness > 0f || OpenAirIntensity(weather) > 0f)) playerSample = road.Sample(pos);

            // The rain volume leads the player by the distance ridden while a drop falls to eye height, so the drops cross
            // the view around and ahead of the rider at any speed; they inherit the backwards velocity.
            float leadS = velocityBackFactor * fallToEyeS + leadSeconds;
            rainPs.transform.position = pos + vel * leadS;
            rainPs.transform.rotation = Quaternion.identity;
            var v = rainPs.velocityOverLifetime;
            var back = -vel * velocityBackFactor;
            v.x = back.x; v.y = back.y; v.z = back.z;
            int budget = RainBudget();
            if (budget != appliedRainBudget)
            {
                // The preset / rain-quality setting changed (Settings menu): resize the particle cap live.
                appliedRainBudget = budget;
                var rainMain = rainPs.main;
                rainMain.maxParticles = budget;
            }
            RainRate = RainVolumeModel.DropsPerSecond(IntensityAtVolume(weather, road, ref playerSample, vel, leadS), rainDensityExponent, budget, dropLifeS);
            var em = rainPs.emission;
            em.rateOverTime = RainRate;

            // Tyre spray at both wheels.
            float speed = vel.magnitude;
            SprayRate = SprayRateFor(speed, wetness);
            var sprayRot = Quaternion.LookRotation(-forward + up * 0.45f, up);
            PlaceSpray(sprayFront, WheelContact(frontWheel, pos, forward, up, 0.7f), sprayRot, SprayRate, speed);
            PlaceSpray(sprayRear, WheelContact(rearWheel, pos, forward, up, -0.7f), sprayRot, SprayRate, speed);

            PruneVehicleSprays(Time.time);
            PlaceWaterPatches(weather, road, ref playerSample);
        }

        static float OpenAirIntensity(IWeatherState weather)
        {
            if (weather == null) return 0f;
            return weather is WeatherSystem ws ? ws.OpenAirRainIntensity : weather.RainIntensity;
        }

        /// <summary>
        /// Rain intensity where the drops are being emitted. The volume is about a second of travel ahead, so what counts
        /// is the roof over that stretch of road, not over the rider: no drops are dropped through the ceiling of a tunnel
        /// the rider is about to enter, and the rain outside the exit is already falling when the rider gets there.
        /// </summary>
        static float IntensityAtVolume(IWeatherState weather, IRoadNetwork road, ref RoadSample playerSample, Vector3 velocity, float leadS)
        {
            if (weather == null) return 0f;
            if (road == null || !playerSample.Valid) return weather.RainIntensity;
            float open = OpenAirIntensity(weather);
            if (open <= 0f) return 0f;
            var ahead = road.SampleAt(playerSample.DistanceAlong + Vector3.Dot(velocity, playerSample.Forward) * leadS);
            return (ahead.Valid ? ahead.InTunnel : playerSample.InTunnel) ? 0f : open;
        }

        /// <summary>Standing water 0..1 from the weather: the WeatherSystem's model value, else wetness above 0.8.</summary>
        static float StandingWaterOf(IWeatherState weather)
        {
            if (weather == null) return 0f;
            if (weather is WeatherSystem ws) return ws.StandingWater01;
            return Mathf.Clamp01((weather.Wetness - 0.8f) / 0.2f);
        }

        /// <summary>
        /// Spreads the pooled patches over the lane ruts between waterBehindM and waterAheadM of the player. Each slot owns a
        /// fixed distance bin (bin = slot pitch), so patches stay put as the player advances and are recycled behind. Lane
        /// and rut side are hashed from the bin index. Patches shrink to nothing as the standing water drains.
        /// </summary>
        void PlaceWaterPatches(IWeatherState weather, IRoadNetwork road, ref RoadSample playerSample)
        {
            int n = waterPatches.Count;
            if (n == 0) return;
            float standing = standingWater ? StandingWaterOf(weather) : 0f;
            ActiveWaterPatches = 0;
            if (standing <= 0.001f || road == null || !playerSample.Valid)
            {
                for (int i = 0; i < n; i++) if (waterPatches[i].gameObject.activeSelf) waterPatches[i].gameObject.SetActive(false);
                return;
            }
            float span = Mathf.Max(10f, waterBehindM + waterAheadM);
            float pitch = span / n;
            float from = playerSample.DistanceAlong - waterBehindM;
            int firstBin = Mathf.FloorToInt(from / pitch);
            for (int i = 0; i < n; i++)
            {
                int bin = firstBin + i;
                var patch = waterPatches[(bin % n + n) % n];           // the slot that owns this bin
                uint h = Hash((uint)bin);
                float d = (bin + 0.25f + 0.5f * ((h >> 8) & 0xFF) / 255f) * pitch;
                var s = road.SampleAt(d);
                if (!s.Valid || s.InTunnel || s.LaneCount < 1)
                {
                    if (patch.gameObject.activeSelf) patch.gameObject.SetActive(false);
                    continue;
                }
                int lane = (int)(h % (uint)s.LaneCount);
                float side = ((h >> 16) & 1u) == 0u ? -1f : 1f;
                Vector3 pos = s.LaneCenter(lane) + s.Right * (side * waterRutOffsetM) + s.Up * waterLiftM;
                patch.SetPositionAndRotation(pos, Quaternion.LookRotation(s.Forward, s.Up));
                float grow = 0.5f + 0.5f * standing;
                patch.localScale = new Vector3(waterPatchWidthM * grow, 1f, waterPatchLengthM * (0.6f + 0.4f * ((h >> 24) / 255f)) * standing);
                if (!patch.gameObject.activeSelf) patch.gameObject.SetActive(true);
                ActiveWaterPatches++;
            }
        }

        static uint Hash(uint x)
        {
            x ^= x >> 16; x *= 0x7FEB352Du; x ^= x >> 15; x *= 0x846CA68Bu; x ^= x >> 16;
            return x;
        }

        static Vector3 WheelContact(WheelCollider wheel, Vector3 bodyPos, Vector3 forward, Vector3 up, float fallbackOffset)
        {
            if (wheel != null)
            {
                wheel.GetWorldPose(out var p, out _);
                return p - Vector3.up * wheel.radius * 0.9f;
            }
            return bodyPos + forward * fallbackOffset - up * 0.3f;
        }

        static void PlaceSpray(ParticleSystem ps, Vector3 position, Quaternion rotation, float rate, float speed)
        {
            ps.transform.SetPositionAndRotation(position, rotation);
            var em = ps.emission;
            em.rateOverTime = rate;
            var main = ps.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.25f, speed * 0.5f + 2f);
        }

        // ---------------------------------------------------------------- vehicle spray

        /// <summary>
        /// Assigns a pooled spray emitter to a wheel (or keeps the one it has), places it at the wheel and sets its rate
        /// from speed × current wetness. Call every frame while the vehicle moves; emitters not refreshed for
        /// vehicleSprayTimeoutS are released. The emitter stays in the pool's hierarchy: the wheel mesh spins, so the cone
        /// takes its direction from the wheel's parent (the vehicle body) and trails the vehicle. Safe without a
        /// RainEffects instance (the pool is created on demand).
        /// </summary>
        public static void VehicleSpray(Transform wheel, float speedMs)
        {
            if (wheel == null) return;
            float now = Time.time;
            if (lastPruneFrame != Time.frameCount) PruneVehicleSprays(now);
            float wetness = GameServices.Weather != null ? GameServices.Weather.Wetness : 0f;
            float rate = SprayRateFor(speedMs, wetness);
            Vector3 position = wheel.position;
            var player = GameServices.Player;
            if (player != null && player.Transform != null && (position - player.Transform.position).sqrMagnitude > sprayMaxDistance * sprayMaxDistance) rate = 0f;
            SprayEmitter emitter = null;
            SprayEmitter free = null;
            for (int i = 0; i < vehicleSprays.Count; i++)
            {
                var e = vehicleSprays[i];
                if (e.Ps == null) continue;
                if (e.AttachedTo == wheel) { emitter = e; break; }
                if (e.AttachedTo == null && free == null) free = e;
            }
            if (emitter == null)
            {
                if (rate <= 0.01f) return;   // nothing to show: do not grab an emitter
                if (free == null)
                {
                    if (vehicleSprays.Count >= sprayPoolLimit) return;
                    if (sprayPoolRoot == null) sprayPoolRoot = new GameObject("VehicleSprayPool").transform;
                    free = new SprayEmitter { Ps = CreateSpray("VehicleSpray", sprayPoolRoot) };
                    vehicleSprays.Add(free);
                }
                emitter = free;
                emitter.AttachedTo = wheel;
            }
            else if (rate <= 0.01f)
            {
                Detach(emitter);   // dry, stopped or out of sight: free the emitter for another vehicle
                return;
            }
            emitter.LastRefresh = now;
            var body = wheel.parent != null ? wheel.parent : wheel;
            Vector3 forward = body.forward, up = body.up;
            emitter.Ps.transform.SetPositionAndRotation(position, Quaternion.LookRotation(up * 0.45f - forward, up));
            var em = emitter.Ps.emission;
            em.rateOverTime = rate;
            var main = emitter.Ps.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(speedMs * 0.2f, speedMs * 0.45f + 2f);
        }

        static void PruneVehicleSprays(float now)
        {
            lastPruneFrame = Time.frameCount;
            for (int i = vehicleSprays.Count - 1; i >= 0; i--)
            {
                var e = vehicleSprays[i];
                if (e.Ps == null) { vehicleSprays.RemoveAt(i); continue; }
                if (ReferenceEquals(e.AttachedTo, null)) continue;
                if (e.AttachedTo == null) { Detach(e); continue; }   // the vehicle was destroyed
                if (!e.AttachedTo.gameObject.activeInHierarchy || now - e.LastRefresh > sprayTimeout) Detach(e);
            }
        }

        static void Detach(SprayEmitter e)
        {
            e.AttachedTo = null;
            var em = e.Ps.emission;
            em.rateOverTime = 0f;
        }

        /// <summary>The emitter currently assigned to a wheel, or null (tests, debugging).</summary>
        public static ParticleSystem VehicleSprayOf(Transform wheel)
        {
            for (int i = 0; i < vehicleSprays.Count; i++) if (vehicleSprays[i].Ps != null && vehicleSprays[i].AttachedTo == wheel && wheel != null) return vehicleSprays[i].Ps;
            return null;
        }

        /// <summary>Number of vehicle spray emitters currently attached to wheels.</summary>
        public static int ActiveVehicleSprays
        {
            get
            {
                int n = 0;
                for (int i = 0; i < vehicleSprays.Count; i++) if (vehicleSprays[i].Ps != null && vehicleSprays[i].AttachedTo != null) n++;
                return n;
            }
        }
    }
}
