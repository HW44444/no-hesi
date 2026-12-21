using System;
using NoHesi.Core;
using NoHesi.Progression;
using NoHesi.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi
{
    /// <summary>
    /// First-person helmet overlay as UI Toolkit elements (design §4.1 / §5.6): a visor frame element that draws
    /// the dark helmet edge around the visor opening, and a droplet element that draws the individual rain
    /// droplets of the Core <see cref="VisorDropletModel"/> (they land at the apparent-rain rate, accumulate to
    /// about 20 % of the view at full rain, run down at low speed and are blown off in proportion to speed).
    /// Both sit at the bottom of <see cref="UiRoot.HudLayer"/>, so the HUD composes on top of the visor.
    /// The opening's shape comes from the equipped helmet's visor aperture (design §12.5: the open-face helmet
    /// is wide and collects more rain, the race lid is a narrow slot and collects less) and narrows 8 % above
    /// 200 km/h. Only visible in first person: RiderCamera drives <see cref="SetVisible"/> and the per-frame values.
    /// </summary>
    [DefaultExecutionOrder(310)]
    public sealed class HelmetOverlay : MonoBehaviour
    {
        [Header("Visor opening (fractions of the half view; a standard helmet has aperture 1)")]
        [Tooltip("Half-width of the opening for a standard helmet.")] [Range(0.5f, 1.2f)] public float apertureHalfWidth = 0.97f;
        [Tooltip("Half-height of the opening for a standard helmet.")] [Range(0.3f, 1.2f)] public float apertureHalfHeight = 0.78f;
        [Tooltip("How strongly the helmet's aperture changes the opening's width (exponent; height scales linearly).")] [Range(0f, 1f)] public float apertureWidthExponent = 0.25f;
        [Tooltip("Width of the soft dark edge (fraction of the opening).")] [Range(0.02f, 0.6f)] public float edgeSoftness = 0.2f;
        [Tooltip("Corner shape of a narrow race visor (superellipse exponent; higher = squarer slot).")] public float narrowShapeExponent = 4.5f;
        [Tooltip("Corner shape of a wide open-face helmet (2 = ellipse).")] public float wideShapeExponent = 2.4f;
        [Tooltip("Aperture treated as the narrowest helmet (race lid) for the shape blend.")] public float narrowAperture = 0.8f;
        [Tooltip("Aperture treated as the widest helmet (open-face) for the shape blend.")] public float wideAperture = 1.35f;
        [Tooltip("Colour and opacity of the helmet edge.")] public Color visorTint = new Color(0.02f, 0.02f, 0.03f, 0.94f);
        [Tooltip("Segments of the opening's outline.")] [Range(16, 128)] public int outlineSegments = 72;
        [Tooltip("Read the aperture from the equipped helmet (Progression's CurrentBikeProvider). Off: use apertureOverride.")] public bool apertureFromGear = true;
        [Tooltip("Aperture used when apertureFromGear is off (1 = standard helmet).")] [Range(0.5f, 1.6f)] public float apertureOverride = 1f;

        [Header("Tunnel vision")]
        [Tooltip("Speed above which the opening starts narrowing (m/s). 55.6 = 200 km/h.")] public float tunnelVisionStartMs = 55.6f;
        [Tooltip("Speed at which the narrowing is complete (m/s).")] public float tunnelVisionFullMs = 83.3f;
        [Tooltip("Narrowing at full tunnel vision (fraction). Design: 0.08.")] [Range(0f, 0.2f)] public float tunnelVisionNarrowing = 0.08f;

        [Header("Droplets (individual, lengths in fractions of the view height)")]
        [Tooltip("Most droplets on the visor at once (pool size, fixed at start).")] public int dropletCapacity = VisorDropletSettings.Default.Capacity;
        [Tooltip("Fraction of the view covered at full rain with a standard helmet. Design: about 0.2.")] [Range(0f, 0.6f)] public float peakCoverage = VisorDropletSettings.Default.PeakCoverage;
        [Tooltip("Droplets landing per second at full rain.")] public float spawnPerSecondAtFull = VisorDropletSettings.Default.SpawnPerSecondAtFull;
        [Tooltip("Smallest droplet radius.")] public float dropletMinRadius = VisorDropletSettings.Default.MinRadius;
        [Tooltip("Largest droplet radius.")] public float dropletMaxRadius = VisorDropletSettings.Default.MaxRadius;
        [Tooltip("Size distribution exponent (above 1 = many small droplets, few large).")] public float dropletRadiusBias = VisorDropletSettings.Default.RadiusBias;
        [Tooltip("Rate at which a droplet dries with no wind (1/s).")] public float baseRemovalPerS = VisorDropletSettings.Default.BaseRemovalPerS;
        [Tooltip("Extra removal rate per m/s of speed (1/s per m/s): the blow-off.")] public float blowOffPerMs = VisorDropletSettings.Default.BlowOffPerMs;
        [Tooltip("Speed at which the largest droplet runs down at rest (view heights per second).")] public float gravityRunPerS = VisorDropletSettings.Default.GravityRunPerS;
        [Tooltip("Outward push by the wind (view heights per second per m/s).")] public float windRunPerMs = VisorDropletSettings.Default.WindRunPerMs;
        [Tooltip("Speed at which the wind fully overcomes gravity (m/s).")] public float windTakesOverMs = VisorDropletSettings.Default.WindTakesOverMs;
        [Tooltip("Seconds a new droplet takes to appear.")] public float dropletFadeInS = VisorDropletSettings.Default.FadeInS;
        [Tooltip("Remaining life below which a droplet fades out (0..1).")] [Range(0f, 1f)] public float dropletFadeOutBelow = VisorDropletSettings.Default.FadeOutBelow;
        [Tooltip("Seed of the droplet layout.")] public int dropletSeed = 4;
        [Tooltip("Droplet colour; alpha is the opacity of a fresh droplet.")] public Color dropletTint = new Color(0.82f, 0.9f, 1f, 0.75f);
        [Tooltip("Resolution of the generated droplet sprite (pixels, square).")] public int dropletSpriteSize = 64;
        [Tooltip("Speed at which moving droplets reach full streak length (m/s).")] public float streakFullSpeedMs = 45f;
        [Tooltip("Length of a droplet along its motion at full streak (1 = round, 3 = long streaks).")] public float maxStreak = 3f;
        [Tooltip("Keep simulating the droplets while the overlay is hidden (third person), so the visor is already wet when the view switches.")] public bool simulateWhileHidden = true;

        [Header("UI")]
        [Tooltip("Create a UiRoot when the scene has none at the moment the overlay is first shown.")] public bool createUiRootIfMissing = true;

        // Values set by RiderCamera every frame.
        public float DropletAmount { get; set; }
        public float SpeedMs { get; set; }
        public bool Visible { get; private set; }

        /// <summary>Visor aperture in use (1 = standard helmet).</summary>
        public float Aperture { get; private set; } = 1f;
        public Texture2D DropletTexture { get; private set; }
        public VisorFrameElement VisorElement => visor;
        public VisorDropletsElement DropletElement => droplets;
        public VisorDropletModel Droplets => model;
        /// <summary>True while the elements are in a panel.</summary>
        public bool IsAttached => container != null && container.panel != null;

        VisualElement container;
        VisorFrameElement visor;
        VisorDropletsElement droplets;
        VisorDropletModel model;
        UiRoot createdUiRoot;
        bool built;

        void Awake() { Build(); }

        /// <summary>Creates the droplet model, the sprite and the elements (idempotent). The elements join the panel when a UiRoot exists.</summary>
        public void Build()
        {
            if (built) return;
            built = true;
            var cfg = ToSettings();
            cfg.Capacity = Mathf.Clamp(dropletCapacity, 1, 4000);
            model = new VisorDropletModel(cfg, dropletSeed);
            DropletTexture = GenerateDropletSprite(Mathf.Clamp(dropletSpriteSize, 16, 256));

            container = new VisualElement { name = "helmet-overlay", pickingMode = PickingMode.Ignore };
            Fill(container);
            droplets = new VisorDropletsElement { name = "visor-droplets", Model = model, Sprite = DropletTexture };
            Fill(droplets);
            visor = new VisorFrameElement { name = "visor-frame" };
            Fill(visor);
            container.Add(droplets);        // the helmet edge is drawn over the droplets
            container.Add(visor);
            RefreshAperture();
            SetVisible(Visible);
        }

        static void Fill(VisualElement e)
        {
            e.pickingMode = PickingMode.Ignore;
            e.style.position = Position.Absolute;
            e.style.left = 0; e.style.top = 0; e.style.right = 0; e.style.bottom = 0;
        }

        VisorDropletSettings ToSettings() => new VisorDropletSettings
        {
            Capacity = dropletCapacity,
            PeakCoverage = peakCoverage,
            SpawnPerSecondAtFull = spawnPerSecondAtFull,
            MinRadius = Mathf.Min(dropletMinRadius, dropletMaxRadius), MaxRadius = Mathf.Max(dropletMinRadius, dropletMaxRadius), RadiusBias = dropletRadiusBias,
            BaseRemovalPerS = baseRemovalPerS, BlowOffPerMs = blowOffPerMs,
            GravityRunPerS = gravityRunPerS, WindRunPerMs = windRunPerMs, WindTakesOverMs = windTakesOverMs,
            FadeInS = dropletFadeInS, FadeOutBelow = dropletFadeOutBelow,
        };

        /// <summary>Re-reads the equipped helmet's aperture (called when the overlay is shown; gear cannot change mid-run).</summary>
        public void RefreshAperture()
        {
            float a = apertureOverride;
            if (apertureFromGear)
            {
                try { a = CurrentBikeProvider.GetVisorAperture(); }
                catch (Exception) { a = apertureOverride; }
            }
            Aperture = Mathf.Clamp(a, 0.4f, 2f);
        }

        public void SetVisible(bool visible)
        {
            bool showing = visible && !Visible;
            Visible = visible;
            if (!built) return;
            if (showing) RefreshAperture();
            if (visible) EnsureAttached();
            container.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void EnsureAttached()
        {
            if (container.panel != null) return;
            var ui = UiRoot.Current;
            if (ui == null && createUiRootIfMissing)
            {
                ui = UiRoot.EnsureExists();
                createdUiRoot = ui;
            }
            if (ui == null || !ui.IsReady || ui.HudLayer == null) return;
            ui.HudLayer.Insert(0, container);      // below every HUD element
        }

        void LateUpdate()
        {
            if (!built) return;
            if (Visible) EnsureAttached();
            bool attached = container.panel != null;

            // Droplets: simulated in view space; the element's own size gives the aspect once it is laid out.
            float w = attached ? visor.resolvedStyle.width : 0f, h = attached ? visor.resolvedStyle.height : 0f;
            if (!(w > 1f) || !(h > 1f)) { w = Mathf.Max(1, Screen.width); h = Mathf.Max(1, Screen.height); }
            if (Visible || simulateWhileHidden)
            {
                model.Settings = ToSettings();
                model.Step(Time.deltaTime, Mathf.Clamp01(DropletAmount), SpeedMs, Aperture, w / h);
            }
            if (!Visible || !attached) return;

            // Visor opening from the helmet aperture, narrowed by the tunnel vision.
            float narrowing = 1f - tunnelVisionNarrowing * CameraRigMath.TunnelVision(SpeedMs, tunnelVisionStartMs, tunnelVisionFullMs);
            float halfW = apertureHalfWidth * Mathf.Pow(Aperture, apertureWidthExponent) * narrowing;
            float halfH = apertureHalfHeight * Aperture * narrowing;
            float shape = Mathf.Lerp(narrowShapeExponent, wideShapeExponent, Mathf.InverseLerp(narrowAperture, wideAperture, Aperture));
            if (visor.Set(halfW, halfH, Mathf.Max(2f, shape), edgeSoftness, visorTint, outlineSegments)) visor.MarkDirtyRepaint();

            droplets.Tint = dropletTint;
            droplets.Streak = 1f + (Mathf.Max(1f, maxStreak) - 1f) * Mathf.Clamp01(streakFullSpeedMs <= 0f ? 1f : Mathf.Abs(SpeedMs) / streakFullSpeedMs);
            if (model.Count > 0 || droplets.DrawnCount > 0) droplets.MarkDirtyRepaint();
        }

        void OnDestroy()
        {
            if (container != null) container.RemoveFromHierarchy();
            if (DropletTexture != null) Destroy(DropletTexture);
            // A UiRoot this overlay had to create is removed again when nothing else moved in (stand-alone camera, tests).
            if (createdUiRoot != null && createdUiRoot.HudLayer != null && createdUiRoot.HudLayer.childCount == 0
                && createdUiRoot.MenuLayer.childCount == 0 && createdUiRoot.ToastLayer.childCount == 0)
                Destroy(createdUiRoot.gameObject);
        }

        // ------------------------------------------------------------------ texture generation

        /// <summary>One droplet: a bright refracting rim around a faint body, transparent outside. White, alpha only.</summary>
        public static Texture2D GenerateDropletSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "VisorDropletSprite", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float dy = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float dx = ((x + 0.5f) / size - 0.5f) * 2f;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = 0f;
                    if (dist < 1f)
                    {
                        float rim = MathUtil.SmoothStep(MathUtil.InverseLerp(0.5f, 0.9f, dist));
                        // A small highlight towards the top-left, as a lit droplet has.
                        float hx = dx + 0.3f, hy = dy - 0.3f;
                        float highlight = Mathf.Clamp01(1f - Mathf.Sqrt(hx * hx + hy * hy) / 0.28f);
                        a = Mathf.Max(Mathf.Max(0.22f * (1f - dist * dist), rim * 0.9f), highlight * 0.8f) * MathUtil.SmoothStep(MathUtil.InverseLerp(1f, 0.9f, dist));
                    }
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }

        /// <summary>Tiling droplet mask (random circles with a bright rim and a short run-off tail) for the HUD's third-person rain layer.</summary>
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

    /// <summary>
    /// The helmet edge around the visor opening: a superellipse opening (exponent 2 = ellipse, higher = a squarer
    /// slot) that is clear inside, fades to the helmet colour across the soft edge and is solid beyond it.
    /// Drawn as one mesh through generateVisualContent; nothing allocates per repaint.
    /// </summary>
    public sealed class VisorFrameElement : VisualElement
    {
        float halfW = 0.97f, halfH = 0.78f, exponent = 3f, softness = 0.2f;
        Color32 tint = new Color32(5, 5, 8, 240);
        int segments = 72;

        public float HalfWidth => halfW;
        public float HalfHeight => halfH;
        public float ShapeExponent => exponent;

        public VisorFrameElement()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += OnGenerate;
        }

        /// <summary>Sets the opening; returns true when something changed (the caller then repaints).</summary>
        public bool Set(float halfWidth, float halfHeight, float shapeExponent, float edgeSoftness, Color color, int outlineSegments)
        {
            Color32 c = color;
            outlineSegments = Mathf.Clamp(outlineSegments, 16, 128);
            bool changed = Mathf.Abs(halfWidth - halfW) > 1e-4f || Mathf.Abs(halfHeight - halfH) > 1e-4f || Mathf.Abs(shapeExponent - exponent) > 1e-3f
                           || Mathf.Abs(edgeSoftness - softness) > 1e-4f || outlineSegments != segments
                           || c.r != tint.r || c.g != tint.g || c.b != tint.b || c.a != tint.a;
            halfW = halfWidth; halfH = halfHeight; exponent = shapeExponent; softness = edgeSoftness; tint = c; segments = outlineSegments;
            return changed;
        }

        /// <summary>Point of the opening's outline for a parameter angle, in half-view units (x right, y down).</summary>
        public static Vector2 OutlinePoint(float angleRad, float halfWidth, float halfHeight, float shapeExponent)
        {
            float c = Mathf.Cos(angleRad), s = Mathf.Sin(angleRad);
            float p = 2f / Mathf.Max(2f, shapeExponent);
            return new Vector2(halfWidth * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), p), halfHeight * Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), p));
        }

        void OnGenerate(MeshGenerationContext mgc)
        {
            var r = contentRect;
            if (r.width < 2f || r.height < 2f) return;
            float hw = r.width * 0.5f, hh = r.height * 0.5f;
            var centre = new Vector2(r.x + hw, r.y + hh);
            float far = Mathf.Sqrt(hw * hw + hh * hh) * 2f;      // beyond every screen corner
            int n = segments;
            var mwd = mgc.Allocate(n * 3, n * 12);
            Color32 clear = new Color32(tint.r, tint.g, tint.b, 0);
            for (int i = 0; i < n; i++)
            {
                var o = OutlinePoint(i * MathUtil.TwoPi / n, halfW, halfH, exponent);
                var inner = new Vector2(o.x * hw, o.y * hh);
                var edge = inner * (1f + Mathf.Max(0.01f, softness));
                float len = inner.magnitude;
                var outer = len > 1e-3f ? inner / len * Mathf.Max(far, edge.magnitude + 1f) : new Vector2(far, 0f);
                mwd.SetNextVertex(new Vertex { position = new Vector3(centre.x + inner.x, centre.y + inner.y, Vertex.nearZ), tint = clear });
                mwd.SetNextVertex(new Vertex { position = new Vector3(centre.x + edge.x, centre.y + edge.y, Vertex.nearZ), tint = tint });
                mwd.SetNextVertex(new Vertex { position = new Vector3(centre.x + outer.x, centre.y + outer.y, Vertex.nearZ), tint = tint });
            }
            for (int i = 0; i < n; i++)
            {
                int a = i * 3, b = ((i + 1) % n) * 3;
                // Soft edge (inner → edge) and solid helmet (edge → outer). The outline runs clockwise on screen (y down),
                // so each quad goes inner_i → outer_i → outer_i+1 → inner_i+1 to keep UI Toolkit's clockwise winding.
                Quad(mwd, a, a + 1, b + 1, b);
                Quad(mwd, a + 1, a + 2, b + 2, b + 1);
            }
        }

        static void Quad(MeshWriteData mwd, int a, int b, int c, int d)
        {
            mwd.SetNextIndex((ushort)a); mwd.SetNextIndex((ushort)b); mwd.SetNextIndex((ushort)c);
            mwd.SetNextIndex((ushort)c); mwd.SetNextIndex((ushort)d); mwd.SetNextIndex((ushort)a);
        }
    }

    /// <summary>
    /// Draws every live droplet of a <see cref="VisorDropletModel"/> as one textured quad, stretched along the
    /// droplet's motion at speed. One mesh per repaint; nothing allocates.
    /// </summary>
    public sealed class VisorDropletsElement : VisualElement
    {
        public VisorDropletModel Model;
        public Texture2D Sprite;
        public Color Tint = Color.white;
        /// <summary>Length of a moving droplet along its motion relative to its width (1 = round).</summary>
        public float Streak = 1f;
        /// <summary>Droplets drawn by the last repaint.</summary>
        public int DrawnCount { get; private set; }

        public VisorDropletsElement()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += OnGenerate;
        }

        void OnGenerate(MeshGenerationContext mgc)
        {
            DrawnCount = 0;
            var m = Model;
            if (m == null || Sprite == null) return;
            int n = Mathf.Min(m.Count, 16000);
            var r = contentRect;
            if (n <= 0 || r.width < 2f || r.height < 2f) return;
            var mwd = mgc.Allocate(n * 4, n * 6, Sprite);
            var uv = mwd.uvRegion;
            Vector2 uv00 = new Vector2(uv.xMin, uv.yMin), uv10 = new Vector2(uv.xMax, uv.yMin), uv11 = new Vector2(uv.xMax, uv.yMax), uv01 = new Vector2(uv.xMin, uv.yMax);
            float streak = Mathf.Max(1f, Streak);
            for (int i = 0; i < n; i++)
            {
                float cx = r.x + m.X(i) * r.width, cy = r.y + m.Y(i) * r.height;
                float half = m.Radius(i) * r.height;
                var along = new Vector2(m.DirX(i), m.DirY(i)) * (half * streak);
                var across = new Vector2(m.DirY(i), -m.DirX(i)) * half;
                Color c = Tint;
                c.a *= m.Opacity(i);
                Color32 tint = c;
                // top-left, top-right, bottom-right, bottom-left for a droplet moving down the screen (clockwise, y down)
                mwd.SetNextVertex(new Vertex { position = new Vector3(cx - along.x - across.x, cy - along.y - across.y, Vertex.nearZ), tint = tint, uv = uv01 });
                mwd.SetNextVertex(new Vertex { position = new Vector3(cx - along.x + across.x, cy - along.y + across.y, Vertex.nearZ), tint = tint, uv = uv11 });
                mwd.SetNextVertex(new Vertex { position = new Vector3(cx + along.x + across.x, cy + along.y + across.y, Vertex.nearZ), tint = tint, uv = uv10 });
                mwd.SetNextVertex(new Vertex { position = new Vector3(cx + along.x - across.x, cy + along.y - across.y, Vertex.nearZ), tint = tint, uv = uv00 });
            }
            for (int i = 0; i < n; i++)
            {
                int s = i * 4;
                mwd.SetNextIndex((ushort)s); mwd.SetNextIndex((ushort)(s + 1)); mwd.SetNextIndex((ushort)(s + 2));
                mwd.SetNextIndex((ushort)(s + 2)); mwd.SetNextIndex((ushort)(s + 3)); mwd.SetNextIndex((ushort)s);
            }
            DrawnCount = n;
        }
    }
}
