using System;
using System.Collections.Generic;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Environment
{
    /// <summary>
    /// Dresses every built road segment with pooled city blocks (buildings with LODGroups, neon,
    /// land slabs), palms, street lights, distant skyline billboards and one scrolling ocean plane.
    /// Listens to RoadNetwork.SegmentBuilt/SegmentReleased so dressing streams with the road.
    /// Street archetypes (design §5.3) are dressed differently: a city street has compact blocks right behind the
    /// kerb on both sides, a coastal boulevard has the ocean on the left, neon storefronts on the right and palms
    /// down its median; both keep their cross streets free of buildings and get traffic lights at every
    /// intersection (always green for the main road).
    /// Everything is deterministic per road seed and segment index.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public sealed class CityGenerator : MonoBehaviour
    {
        [Header("Layout")]
        [Tooltip("Seed mixed with the segment index for deterministic dressing.")] public int seed = 99;
        [Tooltip("Probability that a district (three segments) has the ocean on the left instead of buildings.")] [Range(0f, 1f)] public float coastChance = 0.45f;
        [Tooltip("Distance between building plots along the road.")] public float blockSpacingM = 42f;
        [Tooltip("Gap between the barrier and the first building row.")] public float setbackM = 8f;
        [Tooltip("Probability that a plot is left empty.")] [Range(0f, 1f)] public float gapChance = 0.18f;
        [Tooltip("Lateral distance to the second row of buildings.")] public float secondRowOffsetM = 46f;
        [Tooltip("Probability that a plot gets a second-row building.")] [Range(0f, 1f)] public float secondRowChance = 0.65f;

        [Header("Buildings")]
        [Tooltip("Shortest building, metres.")] public float buildingHeightMin = 10f;
        [Tooltip("Tallest building, metres.")] public float buildingHeightMax = 120f;
        [Tooltip("Building footprint width range along the road.")] public Vector2 buildingWidthRange = new Vector2(18f, 36f);
        [Tooltip("Building footprint depth range away from the road.")] public Vector2 buildingDepthRange = new Vector2(16f, 32f);
        [Tooltip("Probability of a glass tower instead of a pastel block.")] [Range(0f, 1f)] public float glassTowerChance = 0.15f;
        [Tooltip("Screen height fraction below which the detailed building switches to its box LOD.")] [Range(0.01f, 0.5f)] public float lod0ScreenHeight = 0.09f;
        [Tooltip("Screen height fraction below which the building is culled.")] [Range(0.001f, 0.1f)] public float lod1ScreenHeight = 0.012f;
        [Tooltip("Pastel wall colours.")] public Color[] palette =
        {
            new Color(0.98f, 0.92f, 0.86f), new Color(0.95f, 0.78f, 0.82f), new Color(0.78f, 0.9f, 0.92f), new Color(0.9f, 0.9f, 0.72f),
            new Color(0.97f, 0.97f, 0.95f), new Color(0.85f, 0.8f, 0.95f), new Color(0.95f, 0.85f, 0.7f), new Color(0.8f, 0.93f, 0.8f)
        };
        [Tooltip("Glass tower colour.")] public Color glassColor = new Color(0.12f, 0.2f, 0.3f);
        [Tooltip("Neon colours used for strips and signs.")] public Color[] neonColors = { new Color(1f, 0.1f, 0.7f), new Color(0.1f, 0.9f, 1f), new Color(1f, 0.55f, 0.1f) };
        [Tooltip("Neon emissive intensity.")] public float neonIntensity = 4f;
        [Tooltip("Neon factor (0 day .. 1 night) above which neon switches on.")] [Range(0f, 1f)] public float neonOnThreshold = 0.3f;

        [Header("Streets (design §5.3)")]
        [Tooltip("Gap between the barrier and the first building row on city streets and boulevards (compact blocks, storefronts).")] public float streetSetbackM = 4f;
        [Tooltip("Height range of the boulevard storefronts.")] public Vector2 storefrontHeightRange = new Vector2(5f, 9f);
        [Tooltip("Height of the neon sign band on a storefront facade.")] public float storefrontSignHeightM = 3.8f;
        [Tooltip("Clear distance kept between a building and the edge of a cross street.")] public float crossStreetClearanceM = 2f;
        [Tooltip("Narrowest building squeezed in next to a cross street; narrower plots stay empty.")] public float minStreetBuildingWidthM = 9f;
        [Tooltip("Spacing of the palms down the median of a boulevard.")] public float boulevardPalmSpacingM = 16f;
        [Tooltip("Height of the traffic-light mast at intersections.")] public float signalHeightM = 6.5f;
        [Tooltip("Colour of the lit lens: the main road always has green (design §5.3).")] public Color signalGreen = new Color(0.1f, 1f, 0.35f);
        [Tooltip("Emissive intensity of the lit lens.")] public float signalIntensity = 5f;

        [Header("Palms")]
        [Tooltip("Spacing of palms along the verge.")] public float palmSpacingM = 24f;
        [Tooltip("Palm trunk height range.")] public Vector2 palmHeightRange = new Vector2(6f, 11f);
        [Tooltip("Trunk colour.")] public Color trunkColor = new Color(0.45f, 0.35f, 0.25f);
        [Tooltip("Frond colour.")] public Color frondColor = new Color(0.15f, 0.42f, 0.2f);

        [Header("Street lights")]
        [Tooltip("Spacing of street lights along each side.")] public float streetlightSpacingM = 40f;
        [Tooltip("Lamp post height.")] public float lampHeight = 9f;
        [Tooltip("Length of the arm over the road.")] public float lampArmLength = 3.5f;
        [Tooltip("Point light range.")] public float lampRange = 38f;
        [Tooltip("Point light intensity.")] public float lampIntensity = 2.2f;
        [Tooltip("Light colour (sodium).")] public Color lampColor = new Color(1f, 0.78f, 0.45f);
        [Tooltip("Real Light components are enabled only within this distance of the player.")] public float lampLitDistance = 120f;
        [Tooltip("Maximum simultaneously enabled lamp lights.")] public int maxActiveLamps = 16;
        [Tooltip("Seconds between lamp light updates.")] public float lampUpdateInterval = 0.2f;

        [Header("Ocean")]
        [Tooltip("Render the ocean plane.")] public bool ocean = true;
        [Tooltip("Sea level (road ground is at 0).")] public float oceanLevelY = -2.5f;
        [Tooltip("Side length of the ocean plane that follows the player.")] public float oceanSize = 4000f;
        [Tooltip("Texture tiles across the plane.")] public float oceanTiling = 24f;
        [Tooltip("Scroll speed of the gradient, tiles per second.")] public float oceanScrollSpeed = 0.02f;
        [Tooltip("Deep water colour.")] public Color oceanDeep = new Color(0.02f, 0.08f, 0.16f);
        [Tooltip("Shallow / highlight colour.")] public Color oceanShallow = new Color(0.05f, 0.35f, 0.45f);
        [Tooltip("Ocean emissive intensity (glow at night).")] public float oceanEmission = 0.35f;

        [Header("Skyline")]
        [Tooltip("Distant skyline boxes per segment side.")] public int billboardsPerSide = 2;
        [Tooltip("Nearest skyline distance from the road.")] public float skylineDistanceMin = 380f;
        [Tooltip("Farthest skyline distance from the road.")] public float skylineDistanceMax = 750f;
        [Tooltip("Skyline box height range.")] public Vector2 skylineHeightRange = new Vector2(60f, 220f);
        [Tooltip("Skyline box width range.")] public Vector2 skylineWidthRange = new Vector2(60f, 170f);
        [Tooltip("Skyline box colour.")] public Color skylineColor = new Color(0.07f, 0.08f, 0.12f);

        [Header("Land")]
        [Tooltip("Width of the land slab under each city side.")] public float slabWidth = 130f;
        [Tooltip("Land colour.")] public Color landColor = new Color(0.1f, 0.11f, 0.1f);

        // ---- pooled dressing ----
        abstract class Dressing
        {
            public GameObject Root;
            public void Hide() { Root.SetActive(false); }
        }

        sealed class Building : Dressing
        {
            public Transform Body, Roof, LodBox, Sign;
            public Transform[] Strips = new Transform[3];
            public MeshRenderer[] NeonRenderers = new MeshRenderer[4];
            public MeshRenderer BodyRenderer, RoofRenderer, LodRenderer;
            public LODGroup Lod;
            public BoxCollider Collider;
            public LOD[] Lods = new LOD[2];
        }

        sealed class Palm : Dressing { public Transform Trunk; public Transform[] Fronds = new Transform[4]; }

        sealed class Lamp : Dressing
        {
            public Transform Pole, Arm, Bulb;
            public MeshRenderer BulbRenderer;
            public Light Light;
            public Vector3 BulbWorld;
        }

        sealed class Signal : Dressing { public Transform Pole, Arm, Housing, Red, Amber, Green; }

        sealed class Slab : Dressing { public BoxCollider Collider; }
        sealed class Billboard : Dressing { public Transform Box, Strip; public MeshRenderer StripRenderer; }

        sealed class Pool<T> where T : Dressing
        {
            readonly Stack<T> free = new Stack<T>(64);
            readonly Func<T> make;
            public Pool(Func<T> make) { this.make = make; }
            public T Take() { var t = free.Count > 0 ? free.Pop() : make(); t.Root.SetActive(true); return t; }
            public void Return(T t) { t.Hide(); free.Push(t); }
        }

        sealed class SegmentDressing
        {
            public int Index = -1;
            public readonly List<Building> Buildings = new List<Building>(32);
            public readonly List<Palm> Palms = new List<Palm>(48);
            public readonly List<Lamp> Lamps = new List<Lamp>(32);
            public readonly List<Slab> Slabs = new List<Slab>(32);
            public readonly List<Billboard> Billboards = new List<Billboard>(8);
            public readonly List<Signal> Signals = new List<Signal>(8);
        }

        RoadNetwork road;
        Transform dressingRoot;
        Pool<Building> buildingPool;
        Pool<Palm> palmPool;
        Pool<Lamp> lampPool;
        Pool<Slab> slabPool;
        Pool<Billboard> billboardPool;
        Pool<Signal> signalPool;
        readonly List<SegmentDressing> live = new List<SegmentDressing>(16);
        readonly Stack<SegmentDressing> freeDressings = new Stack<SegmentDressing>(16);
        readonly List<int> liveIndices = new List<int>(32);
        Material[] wallMaterials;
        Material glassMaterial, trunkMaterial, frondMaterial, poleMaterial, bulbOffMaterial, bulbOnMaterial, landMaterial, skylineMaterial, oceanMaterial, darkMaterial;
        Material[] neonMaterials;
        Material signalGreenMaterial;
        GameObject oceanGo;
        Texture2D oceanTexture;
        bool neonOn;
        float lampTimer;
        bool subscribed;
        RoadSplineSample tmp;

        public int LiveSegmentCount => live.Count;
        public bool NeonOn => neonOn;
        public int ActiveLampLights { get; private set; }
        /// <summary>Traffic lights currently placed at intersections of live street segments.</summary>
        public int LiveSignalCount
        {
            get { int n = 0; for (int i = 0; i < live.Count; i++) n += live[i].Signals.Count; return n; }
        }

        void Awake()
        {
            dressingRoot = new GameObject("CityDressing").transform;
            dressingRoot.SetParent(transform, false);
            CreateMaterials();
            buildingPool = new Pool<Building>(MakeBuilding);
            palmPool = new Pool<Palm>(MakePalm);
            lampPool = new Pool<Lamp>(MakeLamp);
            slabPool = new Pool<Slab>(MakeSlab);
            billboardPool = new Pool<Billboard>(MakeBillboard);
            signalPool = new Pool<Signal>(MakeSignal);
            if (ocean) CreateOcean();
        }

        void OnEnable() { TryBind(); }

        void OnDisable()
        {
            if (road != null && subscribed)
            {
                road.SegmentBuilt -= OnSegmentBuilt;
                road.SegmentReleased -= OnSegmentReleased;
                subscribed = false;
            }
        }

        void OnDestroy()
        {
            if (oceanTexture != null) Destroy(oceanTexture);
        }

        void TryBind()
        {
            if (subscribed) return;
            road = GameServices.Road as RoadNetwork;
            if (road == null) road = FindFirstObjectByType<RoadNetwork>();
            if (road == null) return;
            road.SegmentBuilt += OnSegmentBuilt;
            road.SegmentReleased += OnSegmentReleased;
            subscribed = true;
            road.GetLiveSegments(liveIndices);
            for (int i = 0; i < liveIndices.Count; i++) OnSegmentBuilt(liveIndices[i]);
        }

        void CreateMaterials()
        {
            wallMaterials = new Material[Mathf.Max(1, palette.Length)];
            for (int i = 0; i < wallMaterials.Length; i++) wallMaterials[i] = PrimitiveFactory.Lit(palette.Length > 0 ? palette[i] : Color.white, 0.3f);
            glassMaterial = PrimitiveFactory.Lit(glassColor, 0.9f, 0.6f);
            trunkMaterial = PrimitiveFactory.Lit(trunkColor, 0.1f);
            frondMaterial = PrimitiveFactory.Lit(frondColor, 0.2f);
            poleMaterial = PrimitiveFactory.Lit(new Color(0.35f, 0.36f, 0.38f), 0.5f, 0.6f);
            bulbOffMaterial = PrimitiveFactory.Lit(new Color(0.6f, 0.58f, 0.5f), 0.4f);
            bulbOnMaterial = PrimitiveFactory.Emissive(lampColor, 3f);
            landMaterial = PrimitiveFactory.Lit(landColor, 0.05f);
            skylineMaterial = PrimitiveFactory.Lit(skylineColor, 0.1f);
            darkMaterial = PrimitiveFactory.Lit(new Color(0.15f, 0.15f, 0.17f), 0.2f);
            neonMaterials = new Material[Mathf.Max(1, neonColors.Length)];
            for (int i = 0; i < neonMaterials.Length; i++) neonMaterials[i] = PrimitiveFactory.Emissive(neonColors.Length > 0 ? neonColors[i] : Color.magenta, neonIntensity);
            signalGreenMaterial = PrimitiveFactory.Emissive(signalGreen, signalIntensity);
        }

        // ---------------------------------------------------------------- factories

        Building MakeBuilding()
        {
            var b = new Building { Root = new GameObject("Building") };
            b.Root.transform.SetParent(dressingRoot, false);
            b.Root.layer = Layers.Environment;
            var body = PrimitiveFactory.Box("Body", b.Root.transform, Vector3.zero, Vector3.one, wallMaterials[0], false, Layers.Environment);
            b.Body = body.transform; b.BodyRenderer = body.GetComponent<MeshRenderer>();
            b.Collider = b.Root.AddComponent<BoxCollider>();
            var roof = PrimitiveFactory.Box("Roof", b.Root.transform, Vector3.zero, Vector3.one, darkMaterial, false, Layers.Environment);
            b.Roof = roof.transform; b.RoofRenderer = roof.GetComponent<MeshRenderer>();
            for (int i = 0; i < 3; i++)
            {
                var strip = PrimitiveFactory.Box("Neon" + i, b.Root.transform, Vector3.zero, Vector3.one, neonMaterials[0], false, Layers.Environment);
                b.Strips[i] = strip.transform; b.NeonRenderers[i] = strip.GetComponent<MeshRenderer>();
            }
            var sign = PrimitiveFactory.Box("Sign", b.Root.transform, Vector3.zero, Vector3.one, neonMaterials[0], false, Layers.Environment);
            b.Sign = sign.transform; b.NeonRenderers[3] = sign.GetComponent<MeshRenderer>();
            var lod = PrimitiveFactory.Box("LOD1", b.Root.transform, Vector3.zero, Vector3.one, wallMaterials[0], false, Layers.Environment);
            b.LodBox = lod.transform; b.LodRenderer = lod.GetComponent<MeshRenderer>();
            b.Lod = b.Root.AddComponent<LODGroup>();
            var lod0 = new Renderer[] { b.BodyRenderer, b.RoofRenderer, b.NeonRenderers[0], b.NeonRenderers[1], b.NeonRenderers[2], b.NeonRenderers[3] };
            b.Lods[0] = new LOD(lod0ScreenHeight, lod0);
            b.Lods[1] = new LOD(lod1ScreenHeight, new Renderer[] { b.LodRenderer });
            b.Lod.SetLODs(b.Lods);
            b.Lod.fadeMode = LODFadeMode.None;
            return b;
        }

        Palm MakePalm()
        {
            var p = new Palm { Root = new GameObject("Palm") };
            p.Root.transform.SetParent(dressingRoot, false);
            p.Trunk = PrimitiveFactory.Cylinder("Trunk", p.Root.transform, Vector3.zero, Quaternion.identity, 0.25f, 1f, trunkMaterial, false, Layers.Environment).transform;
            for (int i = 0; i < 4; i++) p.Fronds[i] = PrimitiveFactory.Sphere("Frond" + i, p.Root.transform, Vector3.zero, 1f, frondMaterial, false, Layers.Environment).transform;
            return p;
        }

        Lamp MakeLamp()
        {
            var l = new Lamp { Root = new GameObject("StreetLight") };
            l.Root.transform.SetParent(dressingRoot, false);
            l.Pole = PrimitiveFactory.Cylinder("Pole", l.Root.transform, Vector3.zero, Quaternion.identity, 0.12f, 1f, poleMaterial, false, Layers.Environment).transform;
            l.Arm = PrimitiveFactory.Cylinder("Arm", l.Root.transform, Vector3.zero, Quaternion.identity, 0.08f, 1f, poleMaterial, false, Layers.Environment).transform;
            var bulb = PrimitiveFactory.Box("Bulb", l.Root.transform, Vector3.zero, new Vector3(0.9f, 0.25f, 0.4f), bulbOffMaterial, false, Layers.Environment);
            l.Bulb = bulb.transform; l.BulbRenderer = bulb.GetComponent<MeshRenderer>();
            var lightGo = new GameObject("Light");
            lightGo.transform.SetParent(l.Root.transform, false);
            l.Light = lightGo.AddComponent<Light>();
            l.Light.type = LightType.Point;
            l.Light.color = lampColor;
            l.Light.range = lampRange;
            l.Light.intensity = lampIntensity;
            l.Light.shadows = LightShadows.None;
            l.Light.enabled = false;
            return l;
        }

        Slab MakeSlab()
        {
            var s = new Slab { Root = PrimitiveFactory.Box("Land", dressingRoot, Vector3.zero, Vector3.one, landMaterial, true, Layers.Environment) };
            s.Collider = s.Root.GetComponent<BoxCollider>();
            return s;
        }

        Signal MakeSignal()
        {
            var g = new Signal { Root = new GameObject("TrafficLight") };
            g.Root.transform.SetParent(dressingRoot, false);
            g.Pole = PrimitiveFactory.Cylinder("Pole", g.Root.transform, Vector3.zero, Quaternion.identity, 0.1f, 1f, poleMaterial, false, Layers.Environment).transform;
            g.Arm = PrimitiveFactory.Cylinder("Arm", g.Root.transform, Vector3.zero, Quaternion.identity, 0.07f, 1f, poleMaterial, false, Layers.Environment).transform;
            g.Housing = PrimitiveFactory.Box("Housing", g.Root.transform, Vector3.zero, new Vector3(0.5f, 1.4f, 0.3f), darkMaterial, false, Layers.Environment).transform;
            g.Red = PrimitiveFactory.Box("Red", g.Root.transform, Vector3.zero, new Vector3(0.3f, 0.3f, 0.06f), bulbOffMaterial, false, Layers.Environment).transform;
            g.Amber = PrimitiveFactory.Box("Amber", g.Root.transform, Vector3.zero, new Vector3(0.3f, 0.3f, 0.06f), bulbOffMaterial, false, Layers.Environment).transform;
            g.Green = PrimitiveFactory.Box("Green", g.Root.transform, Vector3.zero, new Vector3(0.3f, 0.3f, 0.06f), signalGreenMaterial, false, Layers.Environment).transform;
            return g;
        }

        Billboard MakeBillboard()
        {
            var b = new Billboard { Root = new GameObject("Skyline") };
            b.Root.transform.SetParent(dressingRoot, false);
            b.Box = PrimitiveFactory.Box("Box", b.Root.transform, Vector3.zero, Vector3.one, skylineMaterial, false, Layers.Environment).transform;
            var strip = PrimitiveFactory.Box("Strip", b.Root.transform, Vector3.zero, Vector3.one, neonMaterials[0], false, Layers.Environment);
            b.Strip = strip.transform; b.StripRenderer = strip.GetComponent<MeshRenderer>();
            return b;
        }

        void CreateOcean()
        {
            oceanTexture = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, name = "OceanGradient" };
            for (int x = 0; x < 256; x++)
            {
                float t = x / 255f;
                float wave = 0.5f + 0.5f * Mathf.Sin(t * Mathf.PI * 2f);
                float glint = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(t * Mathf.PI * 6f)), 12f) * 0.5f;
                oceanTexture.SetPixel(x, 0, Color.Lerp(oceanDeep, oceanShallow, wave) + Color.white * glint);
            }
            oceanTexture.Apply(false, false);
            oceanMaterial = new Material(PrimitiveFactory.LitShader) { name = "Ocean" };
            if (oceanMaterial.HasProperty("_BaseMap")) oceanMaterial.SetTexture("_BaseMap", oceanTexture);
            if (oceanMaterial.HasProperty("_MainTex")) oceanMaterial.SetTexture("_MainTex", oceanTexture);
            if (oceanMaterial.HasProperty("_BaseColor")) oceanMaterial.SetColor("_BaseColor", Color.white);
            if (oceanMaterial.HasProperty("_Color")) oceanMaterial.SetColor("_Color", Color.white);
            if (oceanMaterial.HasProperty("_Smoothness")) oceanMaterial.SetFloat("_Smoothness", 0.9f);
            if (oceanMaterial.HasProperty("_Glossiness")) oceanMaterial.SetFloat("_Glossiness", 0.9f);
            oceanMaterial.EnableKeyword("_EMISSION");
            if (oceanMaterial.HasProperty("_EmissionMap")) oceanMaterial.SetTexture("_EmissionMap", oceanTexture);
            if (oceanMaterial.HasProperty("_EmissionColor")) oceanMaterial.SetColor("_EmissionColor", Color.white * oceanEmission);
            oceanMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            oceanMaterial.mainTextureScale = new Vector2(oceanTiling, 1f);

            float h = oceanSize * 0.5f;
            var verts = new List<Vector3> { new Vector3(-h, 0f, -h), new Vector3(-h, 0f, h), new Vector3(h, 0f, h), new Vector3(h, 0f, -h) };
            var uvs = new List<Vector2> { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
            var tris = new List<int> { 0, 1, 2, 0, 2, 3 };
            var mesh = PrimitiveFactory.BuildMesh(verts, tris, uvs, "Ocean");
            oceanGo = PrimitiveFactory.MeshObject("Ocean", transform, mesh, oceanMaterial, false, Layers.Environment);
            oceanGo.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            oceanGo.transform.position = new Vector3(0f, oceanLevelY, 0f);
        }

        // ---------------------------------------------------------------- streaming

        SegmentDressing FindLive(int index)
        {
            for (int i = 0; i < live.Count; i++) if (live[i].Index == index) return live[i];
            return null;
        }

        void OnSegmentBuilt(int index)
        {
            if (road == null || road.Spline == null || index >= road.Spline.SegmentCount) return;
            if (FindLive(index) != null) return;
            var d = freeDressings.Count > 0 ? freeDressings.Pop() : new SegmentDressing();
            d.Index = index;
            Dress(d);
            live.Add(d);
        }

        void OnSegmentReleased(int index)
        {
            var d = FindLive(index);
            if (d == null) return;
            live.Remove(d);
            for (int i = 0; i < d.Buildings.Count; i++) buildingPool.Return(d.Buildings[i]);
            for (int i = 0; i < d.Palms.Count; i++) palmPool.Return(d.Palms[i]);
            for (int i = 0; i < d.Lamps.Count; i++) { d.Lamps[i].Light.enabled = false; lampPool.Return(d.Lamps[i]); }
            for (int i = 0; i < d.Slabs.Count; i++) slabPool.Return(d.Slabs[i]);
            for (int i = 0; i < d.Billboards.Count; i++) billboardPool.Return(d.Billboards[i]);
            for (int i = 0; i < d.Signals.Count; i++) signalPool.Return(d.Signals[i]);
            d.Buildings.Clear(); d.Palms.Clear(); d.Lamps.Clear(); d.Slabs.Clear(); d.Billboards.Clear(); d.Signals.Clear();
            d.Index = -1;
            freeDressings.Push(d);
        }

        /// <summary>Drops all dressing (used when the road is rebuilt with a new plan).</summary>
        public void ClearAll()
        {
            for (int i = live.Count - 1; i >= 0; i--) OnSegmentReleased(live[i].Index);
        }

        static float Range(System.Random r, float a, float b) => a + (b - a) * (float)r.NextDouble();
        static float Range(System.Random r, Vector2 v) => Range(r, v.x, v.y);

        void Dress(SegmentDressing d)
        {
            var spline = road.Spline;
            int index = d.Index;
            var plan = spline.PlanOf(index);
            if (plan.IsTunnel) return;   // the shell hides everything
            var rng = new System.Random(unchecked(seed * 486187739 + index * 7919));
            var districtRng = new System.Random(unchecked(seed * 31 + (index / 3) * 104729));
            bool coastalLeft = districtRng.NextDouble() < coastChance;
            bool bridge = plan.Kind == RoadSegmentKind.Bridge;
            float start = spline.SegmentStart(index), end = spline.SegmentEnd(index);
            float edge = road.profile.shoulderWidth + road.profile.barrierThickness;
            // Street archetypes (design §5.3): the boulevard runs along the shore, a city street has blocks on both sides.
            bool street = plan.IsStreet;
            bool boulevard = plan.Kind == RoadSegmentKind.Boulevard;
            if (street) coastalLeft = RoadArchetype.IsCoastal(plan.Kind);
            float crossHalf = road.profile.crossStreetWidthM * 0.5f;

            // Land slabs and buildings per plot.
            for (float dist = start + blockSpacingM * 0.5f; dist < end; dist += blockSpacingM)
            {
                if (!spline.SampleAt(dist, ref tmp)) continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    bool cityHere = !bridge && !(side < 0 && coastalLeft);
                    float outer = (side < 0 ? -tmp.OuterEdge : tmp.OuterEdge) + side * edge;
                    if (!cityHere) continue;
                    PlaceSlab(d, ref tmp, outer + side * (road.profile.vergeWidth + slabWidth * 0.5f - 1f), Mathf.Min(blockSpacingM + 2f, end - dist + blockSpacingM * 0.5f));
                    if (street)
                    {
                        // Compact blocks / storefronts right behind the barrier, kept out of the cross streets.
                        float maxWidth = float.PositiveInfinity;
                        if (RoadArchetype.HasCrossStreet(plan.Kind, side < 0 ? LaneSide.Left : LaneSide.Right))
                            maxWidth = 2f * (RoadIntersections.DistanceToNearest(plan, end - start, dist - start) - crossHalf - crossStreetClearanceM);
                        if (maxWidth >= minStreetBuildingWidthM)
                        {
                            float depth = Range(rng, buildingDepthRange);
                            PlaceBuilding(d, rng, ref tmp, outer + side * (streetSetbackM + depth * 0.5f), depth, side, Mathf.Min(maxWidth, blockSpacingM - 2f), boulevard);
                        }
                    }
                    else if (rng.NextDouble() >= gapChance)
                    {
                        float depth = Range(rng, buildingDepthRange);
                        PlaceBuilding(d, rng, ref tmp, outer + side * (road.profile.vergeWidth + setbackM + depth * 0.5f), depth, side);
                    }
                    if (rng.NextDouble() < secondRowChance)
                    {
                        float depth = Range(rng, buildingDepthRange);
                        PlaceBuilding(d, rng, ref tmp, outer + side * (road.profile.vergeWidth + setbackM + secondRowOffsetM + depth * 0.5f), depth, side);
                    }
                }
            }

            // Palms: down the median and along the shore of a boulevard, none on the compact city street, otherwise
            // along the verge on city sides.
            if (boulevard)
            {
                for (float dist = start + 4f; dist < end; dist += Mathf.Max(4f, boulevardPalmSpacingM))
                {
                    if (!spline.SampleAt(dist, ref tmp)) continue;
                    PlacePalm(d, rng, ref tmp, 0f);
                    if (rng.NextDouble() < 0.5) PlacePalm(d, rng, ref tmp, -tmp.OuterEdge - (edge + 3f + (float)rng.NextDouble() * 3f));
                }
            }
            else if (!bridge && !street)
            {
                for (float dist = start + 6f; dist < end; dist += palmSpacingM)
                {
                    if (!spline.SampleAt(dist, ref tmp)) continue;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        if (side < 0 && coastalLeft && rng.NextDouble() < 0.5) continue;
                        float lateral = (side < 0 ? -tmp.OuterEdge : tmp.OuterEdge) + side * (edge + 3f + (float)rng.NextDouble() * 3f);
                        PlacePalm(d, rng, ref tmp, lateral);
                    }
                }
            }

            // Street lights every streetlightSpacingM, both sides, phase locked to the global distance.
            float period = Mathf.Max(10f, streetlightSpacingM);
            for (float dist = Mathf.Ceil(start / period) * period; dist < end; dist += period)
            {
                if (!spline.SampleAt(dist, ref tmp)) continue;
                int side = ((int)Mathf.Round(dist / period) & 1) == 0 ? 1 : -1;   // alternate sides
                // No lamp post in the mouth of a cross street.
                if (street && RoadArchetype.HasCrossStreet(plan.Kind, side < 0 ? LaneSide.Left : LaneSide.Right)
                    && RoadIntersections.DistanceToNearest(plan, end - start, dist - start) < crossHalf + 1.5f) continue;
                PlaceLamp(d, ref tmp, side, edge);
            }

            // Traffic lights at every intersection: one mast per direction on the far side of the junction, green for
            // the main road (design §5.3: always green for the player's direction).
            int crossings = RoadIntersections.Count(plan, end - start);
            for (int k = 0; k < crossings; k++)
            {
                float centre = start + RoadIntersections.Offset(plan, end - start, k);
                if (spline.SampleAt(Mathf.Min(end, centre + crossHalf + 1.5f), ref tmp)) PlaceSignal(d, ref tmp, 1, edge);
                if (spline.SampleAt(Mathf.Max(start, centre - crossHalf - 1.5f), ref tmp)) PlaceSignal(d, ref tmp, -1, edge);
            }

            // Distant skyline across the water (and beyond the city on bridges).
            for (int side = -1; side <= 1; side += 2)
            {
                bool water = bridge || (side < 0 && coastalLeft);
                if (!water) continue;
                for (int i = 0; i < billboardsPerSide; i++)
                {
                    float dist = Range(rng, start, end);
                    if (!spline.SampleAt(dist, ref tmp)) continue;
                    PlaceBillboard(d, rng, ref tmp, side * Range(rng, skylineDistanceMin, skylineDistanceMax));
                }
            }
        }

        static Vector3 World(ref RoadSplineSample s, float lateral, float y)
        {
            return new Vector3(s.X + s.RightX * lateral, y, s.Z + s.RightZ * lateral);
        }

        static Quaternion Heading(ref RoadSplineSample s) => Quaternion.Euler(0f, s.HeadingRad * Mathf.Rad2Deg, 0f);

        void PlaceSlab(SegmentDressing d, ref RoadSplineSample s, float lateral, float length)
        {
            var slab = slabPool.Take();
            slab.Root.transform.SetPositionAndRotation(World(ref s, lateral, s.GroundElevation - 0.5f), Heading(ref s));
            slab.Root.transform.localScale = new Vector3(slabWidth, 1f, length);
            d.Slabs.Add(slab);
        }

        /// <summary>
        /// Places one pooled building. maxWidth limits the footprint along the road (plots next to a cross street);
        /// storefront makes it a low boulevard shop with a neon sign band on the facade instead of a roof sign.
        /// </summary>
        void PlaceBuilding(SegmentDressing d, System.Random rng, ref RoadSplineSample s, float lateral, float depth, int side, float maxWidth = float.PositiveInfinity, bool storefront = false)
        {
            var b = buildingPool.Take();
            float width = Mathf.Min(Range(rng, buildingWidthRange), maxWidth);
            float u = (float)rng.NextDouble();
            float height = buildingHeightMin + (buildingHeightMax - buildingHeightMin) * u * u;
            bool glass = rng.NextDouble() < glassTowerChance && !storefront;
            if (glass) height = Mathf.Min(buildingHeightMax * 1.1f, height * 1.5f + 20f);
            if (storefront) height = Mathf.Lerp(storefrontHeightRange.x, storefrontHeightRange.y, u);
            var wall = glass ? glassMaterial : wallMaterials[rng.Next(wallMaterials.Length)];
            var neon = neonMaterials[rng.Next(neonMaterials.Length)];

            b.Root.transform.SetPositionAndRotation(World(ref s, lateral, s.GroundElevation), Heading(ref s));
            b.Body.localPosition = new Vector3(0f, height * 0.5f, 0f);
            b.Body.localScale = new Vector3(depth, height, width);
            b.BodyRenderer.sharedMaterial = wall;
            b.LodBox.localPosition = b.Body.localPosition;
            b.LodBox.localScale = b.Body.localScale;
            b.LodRenderer.sharedMaterial = wall;
            b.Collider.center = b.Body.localPosition;
            b.Collider.size = b.Body.localScale;
            float roofH = glass ? 0.6f : Range(rng, 1f, 3f);
            b.Roof.localPosition = new Vector3(0f, height + roofH * 0.5f, 0f);
            b.Roof.localScale = new Vector3(depth * (glass ? 0.5f : 0.85f), roofH, width * (glass ? 0.5f : 0.85f));

            // Neon strips: vertical edge strips facing the road, plus a roof sign.
            float face = -side * depth * 0.5f;   // the building face nearest the road (lateral sign is away from the road)
            int strips = 1 + rng.Next(3);
            for (int i = 0; i < 3; i++)
            {
                var t = b.Strips[i];
                var r = b.NeonRenderers[i];
                if (i < strips)
                {
                    float z = (i - 1) * width * 0.38f;
                    t.localPosition = new Vector3(face - side * 0.15f, height * 0.5f, z);
                    t.localScale = new Vector3(0.3f, height * Range(rng, 0.5f, 0.95f), 0.3f);
                    r.sharedMaterial = neon;
                    r.enabled = neonOn;
                }
                else
                {
                    t.localScale = Vector3.one * 0.01f;   // marks the strip unused for SetNeon
                    r.enabled = false;
                }
            }
            if (storefront)
            {
                // Shop sign: a neon band along the facade above the windows.
                b.Sign.localPosition = new Vector3(face - side * 0.3f, Mathf.Min(storefrontSignHeightM, height - 0.6f), 0f);
                b.Sign.localScale = new Vector3(0.4f, 1.1f, width * 0.85f);
            }
            else
            {
                b.Sign.localPosition = new Vector3(face - side * 0.3f, height + roofH + 1.5f, 0f);
                b.Sign.localScale = new Vector3(0.4f, 2.5f, Mathf.Min(width * 0.6f, 14f));
            }
            b.NeonRenderers[3].sharedMaterial = neonMaterials[rng.Next(neonMaterials.Length)];
            b.NeonRenderers[3].enabled = neonOn;
            b.Lod.RecalculateBounds();
            d.Buildings.Add(b);
        }

        void PlacePalm(SegmentDressing d, System.Random rng, ref RoadSplineSample s, float lateral)
        {
            var p = palmPool.Take();
            float h = Range(rng, palmHeightRange);
            p.Root.transform.SetPositionAndRotation(World(ref s, lateral, s.GroundElevation), Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
            p.Trunk.localPosition = new Vector3(0f, h * 0.5f, 0f);
            p.Trunk.localScale = new Vector3(0.5f, h * 0.5f, 0.5f);
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI * 0.5f + 0.4f;
                p.Fronds[i].localPosition = new Vector3(Mathf.Cos(a) * 1.6f, h - 0.4f, Mathf.Sin(a) * 1.6f);
                p.Fronds[i].localScale = new Vector3(3.2f, 1.1f, 1.6f);
                p.Fronds[i].localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);
            }
            d.Palms.Add(p);
        }

        void PlaceLamp(SegmentDressing d, ref RoadSplineSample s, int side, float edge)
        {
            var l = lampPool.Take();
            float lateral = (side < 0 ? -s.OuterEdge : s.OuterEdge) + side * (edge + 0.5f);
            var pos = World(ref s, lateral, s.Elevation);
            l.Root.transform.SetPositionAndRotation(pos, Heading(ref s));
            l.Pole.localPosition = new Vector3(0f, lampHeight * 0.5f, 0f);
            l.Pole.localScale = new Vector3(0.24f, lampHeight * 0.5f, 0.24f);
            // Arm reaches back over the carriageway (towards -side).
            l.Arm.localPosition = new Vector3(-side * lampArmLength * 0.5f, lampHeight - 0.1f, 0f);
            l.Arm.localRotation = Quaternion.Euler(0f, 0f, 90f);
            l.Arm.localScale = new Vector3(0.16f, lampArmLength * 0.5f, 0.16f);
            l.Bulb.localPosition = new Vector3(-side * lampArmLength, lampHeight - 0.35f, 0f);
            l.BulbRenderer.sharedMaterial = neonOn ? bulbOnMaterial : bulbOffMaterial;
            l.Light.transform.localPosition = new Vector3(-side * lampArmLength, lampHeight - 0.8f, 0f);
            l.Light.enabled = false;
            l.BulbWorld = l.Light.transform.position;
            d.Lamps.Add(l);
        }

        /// <summary>
        /// A traffic-light mast behind the barrier on one side (+1 right: faces the player's direction of travel,
        /// −1 left: faces the oncoming carriageway) with its arm over that carriageway and the green lens lit.
        /// </summary>
        void PlaceSignal(SegmentDressing d, ref RoadSplineSample s, int side, float edge)
        {
            var g = signalPool.Take();
            float lateral = (side < 0 ? -s.OuterEdge : s.OuterEdge) + side * (edge + 0.5f);
            g.Root.transform.SetPositionAndRotation(World(ref s, lateral, s.Elevation), Heading(ref s));
            float h = Mathf.Max(3f, signalHeightM);
            float reach = edge + 0.5f + (s.OuterEdge - s.InnerEdge) * 0.5f;   // out to the middle of the carriageway
            g.Pole.localPosition = new Vector3(0f, h * 0.5f, 0f);
            g.Pole.localScale = new Vector3(0.2f, h * 0.5f, 0.2f);
            g.Arm.localPosition = new Vector3(-side * reach * 0.5f, h - 0.1f, 0f);
            g.Arm.localRotation = Quaternion.Euler(0f, 0f, 90f);
            g.Arm.localScale = new Vector3(0.14f, reach * 0.5f, 0.14f);
            var head = new Vector3(-side * reach, h - 0.85f, 0f);
            g.Housing.localPosition = head;
            // Lenses on the face toward the approaching traffic: −forward for the player's side, +forward for the oncoming side.
            float face = side > 0 ? -0.17f : 0.17f;
            g.Red.localPosition = head + new Vector3(0f, 0.42f, face);
            g.Amber.localPosition = head + new Vector3(0f, 0f, face);
            g.Green.localPosition = head + new Vector3(0f, -0.42f, face);
            d.Signals.Add(g);
        }

        void PlaceBillboard(SegmentDressing d, System.Random rng, ref RoadSplineSample s, float lateral)
        {
            var b = billboardPool.Take();
            float h = Range(rng, skylineHeightRange), w = Range(rng, skylineWidthRange), depth = Range(rng, 40f, 90f);
            b.Root.transform.SetPositionAndRotation(World(ref s, lateral, oceanLevelY), Heading(ref s));
            b.Box.localPosition = new Vector3(0f, h * 0.5f, 0f);
            b.Box.localScale = new Vector3(depth, h, w);
            b.Strip.localPosition = new Vector3(lateral < 0f ? depth * 0.5f + 0.3f : -depth * 0.5f - 0.3f, h * Range(rng, 0.6f, 0.95f), 0f);
            b.Strip.localScale = new Vector3(0.5f, 2f, w * 0.8f);
            b.StripRenderer.sharedMaterial = neonMaterials[rng.Next(neonMaterials.Length)];
            b.StripRenderer.enabled = neonOn;
            d.Billboards.Add(b);
        }

        // ---------------------------------------------------------------- per frame

        void Update()
        {
            if (!subscribed) TryBind();
            var weather = GameServices.Weather;
            float neonFactor = 0f;
            if (weather is WeatherSystem ws) neonFactor = ws.NeonFactor;
            else if (weather != null) neonFactor = weather.IsNight ? 1f : 0f;
            bool wantNeon = neonFactor >= neonOnThreshold;
            if (wantNeon != neonOn) SetNeon(wantNeon);

            var player = GameServices.Player;
            Vector3 playerPos = player != null && player.Transform != null ? player.Transform.position : Vector3.zero;
            if (oceanGo != null)
            {
                float tile = oceanSize / Mathf.Max(1f, oceanTiling);
                float sx = Mathf.Round(playerPos.x / tile) * tile, sz = Mathf.Round(playerPos.z / tile) * tile;
                oceanGo.transform.position = new Vector3(sx, oceanLevelY, sz);
                var off = oceanMaterial.mainTextureOffset;
                off.x = Mathf.Repeat(off.x + oceanScrollSpeed * Time.deltaTime, 1f);
                oceanMaterial.mainTextureOffset = off;
            }

            lampTimer -= Time.deltaTime;
            if (lampTimer <= 0f)
            {
                lampTimer = Mathf.Max(0.05f, lampUpdateInterval);
                UpdateLampLights(playerPos, wantNeon);
            }
        }

        void SetNeon(bool on)
        {
            neonOn = on;
            for (int i = 0; i < live.Count; i++)
            {
                var d = live[i];
                for (int j = 0; j < d.Buildings.Count; j++)
                {
                    var b = d.Buildings[j];
                    for (int k = 0; k < 3; k++) if (b.Strips[k].localScale.y > 1f) b.NeonRenderers[k].enabled = on;
                    b.NeonRenderers[3].enabled = on;
                }
                for (int j = 0; j < d.Lamps.Count; j++) d.Lamps[j].BulbRenderer.sharedMaterial = on ? bulbOnMaterial : bulbOffMaterial;
                for (int j = 0; j < d.Billboards.Count; j++) d.Billboards[j].StripRenderer.enabled = on;
            }
        }

        void UpdateLampLights(Vector3 playerPos, bool night)
        {
            int active = 0;
            float limitSq = lampLitDistance * lampLitDistance;
            for (int i = 0; i < live.Count; i++)
            {
                var lamps = live[i].Lamps;
                for (int j = 0; j < lamps.Count; j++)
                {
                    var l = lamps[j];
                    bool on = night && active < maxActiveLamps && (l.BulbWorld - playerPos).sqrMagnitude < limitSq;
                    if (on) active++;
                    if (l.Light.enabled != on) l.Light.enabled = on;
                }
            }
            ActiveLampLights = active;
        }
    }
}
