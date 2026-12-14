using System;

namespace NoHesi.Core
{
    /// <summary>
    /// Rain as experienced by the rider. The weather sets BaseRain (the storm's own strength);
    /// the model scales it with the player's speed into an apparent intensity, integrates road
    /// wetness with separate wetting/drying time constants, and derives grip, visor droplets and
    /// visibility. Tunnels force local rain to zero so wetness dries inside them.
    /// </summary>
    [Serializable]
    public sealed class RainModel : ISimModel
    {
        // ---- Tunables ----
        /// <summary>Multiplier on base rain versus speed (m/s). Design §5.6: 1.0 / 1.6 / 2.4 / 3.0 at 0 / 100 / 200 / 300 km/h.</summary>
        public Curve SpeedFactor = new Curve((0f, 1f), (100f / 3.6f, 1.6f), (200f / 3.6f, 2.4f), (300f / 3.6f, 3f));
        /// <summary>Grip multiplier versus wetness (1 = dry grip).</summary>
        public Curve WetGrip = new Curve((0f, 1f), (0.5f, 0.8f), (1f, 0.62f));
        /// <summary>Time constant of the road getting wet, seconds.</summary>
        public float WettingTauS = 15f;
        /// <summary>Time constant of the road drying, seconds.</summary>
        public float DryingTauS = 90f;
        /// <summary>Speed at which the visor droplet speed factor saturates, m/s.</summary>
        public float VisorSpeedRefMs = 80f;
        public float VisibilityRainLoss = 0.55f;
        public float VisibilityNightLoss = 0.25f;
        public float MinVisibility = 0.2f;

        // ---- Inputs ----
        public float BaseRain;      // 0..1 weather strength
        public float SpeedMs;       // player speed (magnitude)
        public bool IsNight;
        public bool InTunnel;

        // ---- Outputs ----
        public float EffectiveIntensity { get; private set; }
        public float Wetness { get; private set; }
        public float GripMultiplier { get; private set; } = 1f;
        public float VisorDroplets { get; private set; }
        public float Visibility { get; private set; } = 1f;
        /// <summary>Rain actually falling at the player's position (0 inside tunnels).</summary>
        public float LocalRain { get; private set; }
        /// <summary>0..1 speed factor used for droplet streaking.</summary>
        public float SpeedFactor01 { get; private set; }

        public void Reset()
        {
            Wetness = 0f;
            EffectiveIntensity = 0f;
            GripMultiplier = 1f;
            VisorDroplets = 0f;
            Visibility = 1f;
            LocalRain = 0f;
            SpeedFactor01 = 0f;
        }

        /// <summary>Instantly sets wetness (e.g. a run that starts in the rain).</summary>
        public void SetWetness(float wetness) { Wetness = MathUtil.Clamp01(wetness); Evaluate(); }

        /// <summary>Apparent intensity for a base rain and speed, without touching state.</summary>
        public float ApparentIntensity(float baseRain, float speedMs)
        {
            float f = SpeedFactor != null && SpeedFactor.KeyCount > 0 ? SpeedFactor.Evaluate(MathUtil.Abs(speedMs)) : 1f;
            return MathUtil.Clamp01(MathUtil.Clamp01(baseRain) * MathUtil.Max(0f, f));
        }

        public void Step(float dt)
        {
            if (dt <= 0f) { Evaluate(); return; }
            LocalRain = InTunnel ? 0f : MathUtil.Clamp01(BaseRain);
            float target = LocalRain;
            float tau = target > Wetness ? MathUtil.Max(0.01f, WettingTauS) : MathUtil.Max(0.01f, DryingTauS);
            Wetness = MathUtil.Clamp01(MathUtil.Damp(Wetness, target, 1f / tau, dt));
            Evaluate();
        }

        void Evaluate()
        {
            LocalRain = InTunnel ? 0f : MathUtil.Clamp01(BaseRain);
            EffectiveIntensity = ApparentIntensity(LocalRain, SpeedMs);
            GripMultiplier = WetGrip != null && WetGrip.KeyCount > 0 ? MathUtil.Clamp(WetGrip.Evaluate(Wetness), 0.05f, 1f) : 1f;
            SpeedFactor01 = MathUtil.Clamp01(MathUtil.Abs(SpeedMs) / MathUtil.Max(1f, VisorSpeedRefMs));
            VisorDroplets = MathUtil.Clamp01(EffectiveIntensity * (0.4f + 0.6f * SpeedFactor01));
            float vis = 1f - VisibilityRainLoss * EffectiveIntensity - (IsNight ? VisibilityNightLoss : 0f);
            Visibility = MathUtil.Clamp(vis, MathUtil.Clamp01(MinVisibility), 1f);
        }
    }
}
