namespace NoHesi.Core
{
    /// <summary>Tunables of the visor droplets. Lengths are fractions of the view height, positions 0..1 of the view (y down).</summary>
    public struct VisorDropletSettings
    {
        /// <summary>Most droplets alive at once (the pool size).</summary>
        public int Capacity;
        /// <summary>Fraction of the view the droplets cover at full rain with a standard visor (design §5.6: about 20 %).</summary>
        public float PeakCoverage;
        /// <summary>Droplets landing per second at full rain with a standard visor.</summary>
        public float SpawnPerSecondAtFull;
        /// <summary>Smallest and largest droplet radius (fractions of the view height).</summary>
        public float MinRadius, MaxRadius;
        /// <summary>Exponent of the size distribution (above 1 = many small droplets, few large).</summary>
        public float RadiusBias;
        /// <summary>A droplet dries / drains at this rate with no wind (1/s).</summary>
        public float BaseRemovalPerS;
        /// <summary>Extra removal rate per m/s of speed (1/s per m/s): droplets are blown off in proportion to speed.</summary>
        public float BlowOffPerMs;
        /// <summary>Speed at which the largest droplet runs down the visor at rest (view heights per second).</summary>
        public float GravityRunPerS;
        /// <summary>Speed at which the wind pushes droplets outward from the view centre (view heights per second per m/s).</summary>
        public float WindRunPerMs;
        /// <summary>Speed (m/s) at which the wind fully overcomes gravity (droplets stop running down and streak outward).</summary>
        public float WindTakesOverMs;
        /// <summary>Seconds a new droplet takes to appear.</summary>
        public float FadeInS;
        /// <summary>Remaining life (0..1) below which a droplet fades out.</summary>
        public float FadeOutBelow;

        public static VisorDropletSettings Default => new VisorDropletSettings
        {
            Capacity = 420,
            PeakCoverage = 0.20f,
            SpawnPerSecondAtFull = 60f,
            MinRadius = 0.010f, MaxRadius = 0.034f, RadiusBias = 1.6f,
            BaseRemovalPerS = 0.06f, BlowOffPerMs = 0.011f,
            GravityRunPerS = 0.05f, WindRunPerMs = 0.0035f, WindTakesOverMs = 35f,
            FadeInS = 0.12f, FadeOutBelow = 0.25f,
        };
    }

    /// <summary>
    /// Individual rain droplets on the helmet visor (design §5.6): droplets land at a rate set by the apparent rain
    /// (and the helmet's aperture), accumulate until they cover the target fraction of the view, run down under
    /// gravity at low speed, are pushed outward and blown off at a rate proportional to speed, and dry when the
    /// rain stops. A fixed pool with swap-removal: nothing allocates after construction, and a seed makes the
    /// layout deterministic. The Runtime overlay draws one quad per live droplet.
    /// </summary>
    public sealed class VisorDropletModel
    {
        VisorDropletSettings s;
        readonly float[] x, y, radius, life, age, dirX, dirY;
        int count;
        float spawnBudget;
        float coverage;
        float aspect = 16f / 9f;
        uint rng;
        readonly uint seed;

        public VisorDropletModel() : this(VisorDropletSettings.Default, 1) { }

        public VisorDropletModel(VisorDropletSettings settings, int seed)
        {
            s = settings;
            int cap = settings.Capacity < 1 ? 1 : settings.Capacity;
            x = new float[cap]; y = new float[cap]; radius = new float[cap]; life = new float[cap]; age = new float[cap];
            dirX = new float[cap]; dirY = new float[cap];
            this.seed = (uint)seed * 2654435761u + 1u;
            rng = this.seed;
        }

        /// <summary>Settings can be retuned live; the capacity is fixed at construction.</summary>
        public VisorDropletSettings Settings { get => s; set { int cap = x.Length; s = value; s.Capacity = cap; } }
        public int Capacity => x.Length;
        /// <summary>Live droplets; indices 0..Count-1 are valid for the accessors below.</summary>
        public int Count => count;
        /// <summary>Fraction of the view the live droplets cover (sum of their discs over the view area).</summary>
        public float Coverage => coverage;

        public float X(int i) => x[i];
        public float Y(int i) => y[i];
        /// <summary>Radius as a fraction of the view height.</summary>
        public float Radius(int i) => radius[i];
        /// <summary>Remaining life 1 → 0.</summary>
        public float Life(int i) => life[i];
        /// <summary>Unit direction the droplet is moving in (view space, y down); (0, 1) when it is at rest.</summary>
        public float DirX(int i) => dirX[i];
        public float DirY(int i) => dirY[i];

        /// <summary>Opacity 0..1 of a droplet: quick fade-in when it lands, fade-out over the last part of its life.</summary>
        public float Opacity(int i)
        {
            float fadeIn = s.FadeInS > 0f ? MathUtil.Clamp01(age[i] / s.FadeInS) : 1f;
            float fadeOut = s.FadeOutBelow > 0f ? MathUtil.Clamp01(life[i] / s.FadeOutBelow) : 1f;
            return fadeIn * fadeOut;
        }

        public void Reset()
        {
            count = 0; spawnBudget = 0f; coverage = 0f; rng = seed;
        }

        /// <summary>Target coverage for a rain amount (0..1) and a helmet aperture (1 = standard; wider collects more rain).</summary>
        public float TargetCoverage(float amount01, float aperture) => MathUtil.Clamp01(s.PeakCoverage * MathUtil.Clamp01(amount01) * MathUtil.Max(0f, aperture));

        /// <summary>
        /// Advances the droplets. 'amount01' is the weather's visor droplet value (apparent rain, 0..1), 'aperture'
        /// the helmet's visor aperture (1 = standard) and 'viewAspect' the width / height of the view.
        /// </summary>
        public void Step(float dt, float amount01, float speedMs, float aperture, float viewAspect)
        {
            if (dt <= 0f) return;
            aspect = viewAspect > 0.1f ? viewAspect : 16f / 9f;
            float speed = MathUtil.Abs(speedMs);
            amount01 = MathUtil.Clamp01(amount01);
            aperture = MathUtil.Max(0f, aperture);

            // ---- existing droplets: blow-off, run, removal ----
            float removal = (s.BaseRemovalPerS + s.BlowOffPerMs * speed) * dt;
            float wind01 = s.WindTakesOverMs > 0f ? MathUtil.Clamp01(speed / s.WindTakesOverMs) : 1f;
            float gravity = s.GravityRunPerS * (1f - wind01);
            float wind = s.WindRunPerMs * speed;
            float maxR = MathUtil.Max(1e-4f, s.MaxRadius);
            float area = 0f;
            for (int i = count - 1; i >= 0; i--)
            {
                age[i] += dt;
                life[i] -= removal;
                // Large droplets run; small ones cling. Wind pushes outward from the view centre.
                float size01 = radius[i] / maxR;
                float ox = (x[i] - 0.5f) * aspect, oy = y[i] - 0.5f;
                float od = MathUtil.Sqrt(ox * ox + oy * oy);
                float vx = 0f, vy = gravity * size01 * size01;
                if (od > 1e-4f) { vx += ox / od * wind * size01; vy += oy / od * wind * size01; }
                else vy -= wind * size01;                                  // dead centre: pushed up the visor
                x[i] += vx / aspect * dt;
                y[i] += vy * dt;
                float vm = MathUtil.Sqrt(vx * vx + vy * vy);
                if (vm > 1e-5f) { dirX[i] = vx / vm; dirY[i] = vy / vm; }

                float rx = radius[i] / aspect;
                if (life[i] <= 0f || x[i] < -rx || x[i] > 1f + rx || y[i] < -radius[i] || y[i] > 1f + radius[i])
                {
                    RemoveAt(i);
                    continue;
                }
                area += DropletArea(radius[i]);
            }

            // ---- new droplets: up to the rain's rate, until the target coverage is reached ----
            float target = TargetCoverage(amount01, aperture);
            spawnBudget += s.SpawnPerSecondAtFull * amount01 * aperture * dt;
            while (spawnBudget >= 1f && count < x.Length && area < target)
            {
                spawnBudget -= 1f;
                float r = MathUtil.Lerp(s.MinRadius, s.MaxRadius, MathUtil.Pow(Next01(), MathUtil.Max(0.1f, s.RadiusBias)));
                int n = count++;
                x[n] = Next01(); y[n] = Next01();
                radius[n] = r; life[n] = 1f; age[n] = 0f;
                dirX[n] = 0f; dirY[n] = 1f;
                area += DropletArea(r);
            }
            // Rain that could not land (visor already as wet as it gets) is not saved up for a later burst.
            if (spawnBudget > 1f) spawnBudget = 1f;
            coverage = area;
        }

        float DropletArea(float r) => MathUtil.Pi * r * r / aspect;

        void RemoveAt(int i)
        {
            int last = --count;
            if (i == last) return;
            x[i] = x[last]; y[i] = y[last]; radius[i] = radius[last]; life[i] = life[last]; age[i] = age[last];
            dirX[i] = dirX[last]; dirY[i] = dirY[last];
        }

        float Next01()
        {
            // xorshift32: deterministic for a seed, no allocation.
            rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
            return (rng & 0xFFFFFF) / 16777216f;
        }
    }
}
