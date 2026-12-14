using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// First-person helmet overlay: two world-space quads parented to the camera, 0.12 m ahead, sized
    /// from the camera FOV so they always fill the view. The lower quad carries a procedurally generated
    /// visor vignette (dark soft edges, aperture narrowing 8 % above 200 km/h); the upper quad a droplet
    /// mask (random circles generated once with a seeded RNG) whose alpha is the visor droplet amount and
    /// whose UVs scroll so the drops appear to run, stretched into streaks at speed. Unlit transparent
    /// materials (URP Unlit, else Sprites/Default, else Unlit/Transparent with vertex-colour alpha).
    /// Only visible in first person (RiderCamera drives SetVisible and the per-frame values).
    /// </summary>
    [DefaultExecutionOrder(310)]
    public sealed class HelmetOverlay : MonoBehaviour
    {
        [Header("Placement")]
        [Tooltip("Distance of the quads ahead of the camera (m). Must exceed the near clip plane (0.05).")] public float distanceM = 0.12f;
        [Tooltip("Quad oversize relative to the view so the dark edge never uncovers the corners when the aperture narrows.")] public float coverScale = 1.3f;

        [Header("Visor vignette")]
        [Tooltip("Texture resolution of the generated masks (pixels, square).")] public int textureSize = 256;
        [Tooltip("Elliptical radius (fraction of the quad half-size) where the dark edge starts.")] public float vignetteInner = 0.58f;
        [Tooltip("Elliptical radius (fraction of the quad half-size) where the edge is fully dark.")] public float vignetteOuter = 0.8f;
        [Tooltip("Vertical squash of the aperture ellipse (visor openings are wider than tall).")] public float apertureAspect = 0.86f;
        [Tooltip("Colour and opacity of the visor edge.")] public Color visorTint = new Color(0.02f, 0.02f, 0.03f, 0.92f);
        [Tooltip("Speed above which the aperture starts narrowing (m/s). 55.6 = 200 km/h.")] public float tunnelVisionStartMs = 55.6f;
        [Tooltip("Speed at which the narrowing is complete (m/s).")] public float tunnelVisionFullMs = 83.3f;
        [Tooltip("Aperture narrowing at full tunnel vision (fraction). Design: 0.08.")] [Range(0f, 0.2f)] public float tunnelVisionNarrowing = 0.08f;

        [Header("Droplets")]
        [Tooltip("Random circles baked into the droplet mask.")] public int dropletCount = 160;
        [Tooltip("Seed of the droplet layout.")] public int dropletSeed = 4;
        [Tooltip("Smallest droplet radius (pixels).")] public float dropletMinRadiusPx = 2f;
        [Tooltip("Largest droplet radius (pixels).")] public float dropletMaxRadiusPx = 7f;
        [Tooltip("Droplet colour; alpha is multiplied by the droplet amount.")] public Color dropletTint = new Color(0.8f, 0.88f, 1f, 0.7f);
        [Tooltip("UV scroll rate at full droplet amount (texture repeats per second); drops run down the visor.")] public float dropletRunSpeed = 0.06f;
        [Tooltip("Speed at which the drops reach full streak length (m/s).")] public float streakFullSpeedMs = 45f;
        [Tooltip("Vertical stretch of the drops at full streak (1 = round, 3 = long streaks).")] public float maxStreak = 3f;
        [Tooltip("Droplet amount below which the layer is hidden entirely.")] public float dropletHideBelow = 0.01f;

        // Values set by RiderCamera every frame.
        public float DropletAmount { get; set; }
        public float SpeedMs { get; set; }
        public float FovDeg { get; set; } = 75f;
        public float Aspect { get; set; } = 16f / 9f;
        public bool Visible { get; private set; }

        public Texture2D VignetteTexture { get; private set; }
        public Texture2D DropletTexture { get; private set; }
        public Material VignetteMaterial { get; private set; }
        public Material DropletMaterial { get; private set; }

        Transform cachedTransform;
        GameObject vignetteQuad, dropletQuad;
        MeshRenderer vignetteRenderer, dropletRenderer;
        Mesh dropletMesh;
        readonly Color[] vertexColors = new Color[4];
        bool dropletUsesVertexColor;
        float lastDropletAlpha = -1f;
        Vector2 uvOffset;
        bool built;

        void Awake()
        {
            cachedTransform = transform;
            Build();
        }

        /// <summary>Generates the textures, materials and quads (idempotent).</summary>
        public void Build()
        {
            if (built) return;
            built = true;
            textureSize = Mathf.Clamp(textureSize, 32, 1024);
            VignetteTexture = GenerateVignette(textureSize, vignetteInner, vignetteOuter, apertureAspect);
            DropletTexture = GenerateDroplets(textureSize, dropletCount, dropletSeed, dropletMinRadiusPx, dropletMaxRadiusPx);

            VignetteMaterial = CameraMaterials.UnlitTransparent(Color.white, VignetteTexture, "HelmetVisor");
            DropletMaterial = CameraMaterials.UnlitTransparent(Color.white, DropletTexture, "HelmetDroplets");
            VignetteMaterial.renderQueue += 2;      // draw the vignette over the droplets
            CameraMaterials.SetTint(VignetteMaterial, Color.white);
            dropletUsesVertexColor = !CameraMaterials.HasTint(DropletMaterial);

            vignetteQuad = CreateQuad("VisorQuad", VignetteMaterial, out vignetteRenderer, false, out _);
            dropletQuad = CreateQuad("DropletQuad", DropletMaterial, out dropletRenderer, true, out dropletMesh);
            // Vignette colour comes from the texture (white × tint); droplet colour through tint or vertex colours.
            ApplyDropletAlpha(0f);
            SetVisible(Visible);
        }

        GameObject CreateQuad(string name, Material mat, out MeshRenderer renderer, bool instanceMesh, out Mesh mesh)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.layer = Layers.Default;
            CameraMaterials.MakeVisualOnly(go);
            go.transform.SetParent(cachedTransform, false);
            go.transform.localPosition = new Vector3(0f, 0f, distanceM);
            go.transform.localRotation = Quaternion.identity;
            renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            mesh = null;
            if (instanceMesh)
            {
                var mf = go.GetComponent<MeshFilter>();
                mesh = Instantiate(mf.sharedMesh);
                mesh.name = name + "Mesh";
                mf.sharedMesh = mesh;
            }
            return go;
        }

        public void SetVisible(bool visible)
        {
            Visible = visible;
            if (vignetteQuad != null) vignetteQuad.SetActive(visible);
            if (dropletQuad != null) dropletQuad.SetActive(visible && DropletAmount > dropletHideBelow);
        }

        void LateUpdate()
        {
            if (!Visible || vignetteQuad == null) return;
            float dt = Time.deltaTime;

            // Size the quads to fill the view at 'distanceM', oversized by coverScale, narrowed by the tunnel vision.
            float narrowing = 1f - tunnelVisionNarrowing * CameraRigMath.TunnelVision(SpeedMs, tunnelVisionStartMs, tunnelVisionFullMs);
            float h = 2f * distanceM * Mathf.Tan(Mathf.Clamp(FovDeg, 10f, 170f) * 0.5f * Mathf.Deg2Rad) * coverScale;
            float w = h * Mathf.Max(0.1f, Aspect);
            vignetteQuad.transform.localScale = new Vector3(w * narrowing, h * narrowing, 1f);
            dropletQuad.transform.localScale = new Vector3(w, h, 1f);

            // Droplets: alpha from the weather, UVs scrolling so they run, stretched into streaks at speed.
            bool showDrops = DropletAmount > dropletHideBelow;
            if (dropletQuad.activeSelf != showDrops) dropletQuad.SetActive(showDrops);
            if (showDrops)
            {
                ApplyDropletAlpha(Mathf.Clamp01(DropletAmount) * dropletTint.a);
                float streak = 1f + (maxStreak - 1f) * Mathf.Clamp01(streakFullSpeedMs <= 0f ? 1f : SpeedMs / streakFullSpeedMs);
                uvOffset.y -= dropletRunSpeed * (0.3f + 0.7f * DropletAmount) * dt;
                if (uvOffset.y < -1f) uvOffset.y += 1f;
                DropletMaterial.mainTextureOffset = uvOffset;
                DropletMaterial.mainTextureScale = new Vector2(1f, 1f / streak);
            }
        }

        void ApplyDropletAlpha(float a)
        {
            if (Mathf.Abs(a - lastDropletAlpha) < 0.004f) return;
            lastDropletAlpha = a;
            var c = new Color(dropletTint.r, dropletTint.g, dropletTint.b, a);
            if (!dropletUsesVertexColor) CameraMaterials.SetTint(DropletMaterial, c);
            else if (dropletMesh != null)
            {
                for (int i = 0; i < 4; i++) vertexColors[i] = c;
                dropletMesh.colors = vertexColors;
            }
        }

        void OnDestroy()
        {
            if (VignetteTexture != null) Destroy(VignetteTexture);
            if (DropletTexture != null) Destroy(DropletTexture);
            if (VignetteMaterial != null) Destroy(VignetteMaterial);
            if (DropletMaterial != null) Destroy(DropletMaterial);
            if (dropletMesh != null) Destroy(dropletMesh);
        }

        // ------------------------------------------------------------------ texture generation

        /// <summary>Soft elliptical vignette: transparent centre, opaque dark edge from 'inner' to 'outer' (fractions of the half-size).</summary>
        public static Texture2D GenerateVignette(int size, float inner, float outer, float aspect)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "VisorVignette", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[size * size];
            float ay = Mathf.Max(0.1f, aspect);
            outer = Mathf.Max(outer, inner + 0.01f);
            for (int y = 0; y < size; y++)
            {
                float dy = ((y + 0.5f) / size - 0.5f) * 2f / ay;
                for (int x = 0; x < size; x++)
                {
                    float dx = ((x + 0.5f) / size - 0.5f) * 2f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = MathUtil.SmoothStep(MathUtil.InverseLerp(inner, outer, r));
                    px[y * size + x] = new Color(0.02f, 0.02f, 0.03f, a * 0.92f);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }

        /// <summary>Droplet mask: random circles with a bright rim and a faint body, transparent elsewhere, tiling (wrap Repeat).</summary>
        public static Texture2D GenerateDroplets(int size, int count, int seed, float minRadiusPx, float maxRadiusPx)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "VisorDroplets", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            var px = new Color[size * size];
            for (int i = 0; i < px.Length; i++) px[i] = new Color(1f, 1f, 1f, 0f);
            var rng = new System.Random(seed);
            minRadiusPx = Mathf.Max(1f, minRadiusPx);
            maxRadiusPx = Mathf.Max(minRadiusPx, maxRadiusPx);
            for (int d = 0; d < count; d++)
            {
                float cx = (float)rng.NextDouble() * size;
                float cy = (float)rng.NextDouble() * size;
                float r = Mathf.Lerp(minRadiusPx, maxRadiusPx, (float)Math.Pow(rng.NextDouble(), 1.6));   // many small, few large
                float tail = r * (0.5f + (float)rng.NextDouble() * 1.5f);                                // short run-off tail below
                int x0 = Mathf.FloorToInt(cx - r - 1f), x1 = Mathf.CeilToInt(cx + r + 1f);
                int y0 = Mathf.FloorToInt(cy - r - tail - 1f), y1 = Mathf.CeilToInt(cy + r + 1f);
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                        float a;
                        if (dy < 0f && dy > -tail)
                        {
                            float tr = r * (1f + dy / tail) * 0.55f;     // tail narrows downwards
                            a = tr <= 0f ? 0f : Mathf.Clamp01(1f - Mathf.Abs(dx) / tr) * 0.35f;
                        }
                        else
                        {
                            float dist = Mathf.Sqrt(dx * dx + dy * dy) / r;
                            if (dist > 1f) continue;
                            float rim = MathUtil.SmoothStep(MathUtil.InverseLerp(0.55f, 0.95f, dist));   // bright refracting rim
                            a = Mathf.Max(0.25f * (1f - dist * dist), rim * 0.9f) * MathUtil.SmoothStep(MathUtil.InverseLerp(1f, 0.92f, dist));
                        }
                        if (a <= 0f) continue;
                        int ix = ((x % size) + size) % size, iy = ((y % size) + size) % size;
                        int idx = iy * size + ix;
                        px[idx].a = Mathf.Max(px[idx].a, a);
                    }
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
