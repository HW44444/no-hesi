using System;

namespace NoHesi.Core
{
    /// <summary>
    /// Rain as experienced by the rider. The weather sets BaseRain (the storm's own strength);
    /// the model scales it with the player's speed into an apparent intensity, integrates road
    /// wetness with separate wetting/drying time constants, and derives grip, visor droplets and
    /// visibility. Tunnels force local rain to zero so wetness dries inside them. Design §5.6 extras:
    /// the spray of a truck ahead briefly costs visibility (<see cref="SprayOcclusion"/>,
    /// <see cref="SprayOcclusionFor"/>) and standing water collects in the lane ruts once wetness
    /// passes <see cref="StandingWaterThreshold"/> (<see cref="StandingWater01"/>).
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
        /// <summary>Visibility lost right behind a truck's spray (design §5.6: 30 %).</summary>
        public float SprayVisibilityLoss = 0.3f;
        /// <summary>Length of a truck's spray cone behind it, metres.</summary>
        public float SprayConeLengthM = 30f;
        /// <summary>How much the spray cone widens per metre behind the truck (half width grows by this × distance).</summary>
        public float SprayConeSpreadPerM = 0.08f;
        /// <summary>Truck speed at which its spray is at full strength, m/s.</summary>
        public float SprayRefSpeedMs = 25f;
        /// <summary>Wetness above which standing water collects in the lane ruts (design §5.6: W > 0.8).</summary>
        public float StandingWaterThreshold = 0.8f;

        // ---- Inputs ----
        public float BaseRain;      // 0..1 weather strength
        public float SpeedMs;       // player speed (magnitude)
        public bool IsNight;
        public bool InTunnel;
        /// <summary>0..1 share of the view filled by the spray of a truck ahead (the weather system takes the max of <see cref="SprayOcclusionFor"/> over the traffic).</summary>
        public float SprayOcclusion;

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
        /// <summary>0..1 standing water in the lane ruts: 0 up to <see cref="StandingWaterThreshold"/>, 1 at full wetness.</summary>
        public float StandingWater01 { get; private set; }

        public void Reset()
        {
            Wetness = 0f;
            EffectiveIntensity = 0f;
            GripMultiplier = 1f;
            VisorDroplets = 0f;
            Visibility = 1f;
            LocalRain = 0f;
            SpeedFactor01 = 0f;
            StandingWater01 = 0f;
        }

        /// <summary>
        /// Occlusion 0..1 of the view by the spray of one truck ahead: full right behind it on a wet road at speed,
        /// fading to nothing at the end of the cone or outside it (the cone's half width is the truck's half width
        /// plus SprayConeSpreadPerM × distance). Zero for a truck that is not ahead, dry roads or a stopped truck.
        /// </summary>
        public float SprayOcclusionFor(float behindM, float lateralM, float truckHalfWidthM, float truckSpeedMs, float wetness)
        {
            if (behindM <= 0f || behindM >= SprayConeLengthM || SprayConeLengthM <= 0f) return 0f;
            float halfWidth = MathUtil.Max(0f, truckHalfWidthM) + MathUtil.Max(0f, SprayConeSpreadPerM) * behindM;
            float lateral = MathUtil.Abs(lateralM);
            if (lateral >= halfWidth) return 0f;
            float across = 1f - lateral / MathUtil.Max(0.01f, halfWidth);            // 1 on the truck's axis, 0 at the cone edge
            float along = 1f - behindM / SprayConeLengthM;                            // 1 at the bumper, 0 at the cone end
            float strength = MathUtil.Clamp01(truckSpeedMs / MathUtil.Max(0.1f, SprayRefSpeedMs)) * MathUtil.Clamp01(wetness);
            return MathUtil.Clamp01(strength * along * MathUtil.Min(1f, across * 2f));   // the inner half of the cone is fully opaque
        }

        /// <summary>Standing water 0..1 for a wetness (0 up to the threshold, linear to 1 at full wetness).</summary>
        public float StandingWaterFor(float wetness)
        {
            float t = MathUtil.Clamp(StandingWaterThreshold, 0f, 0.999f);
            return MathUtil.Clamp01((MathUtil.Clamp01(wetness) - t) / (1f - t));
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
            float vis = 1f - VisibilityRainLoss * EffectiveIntensity - (IsNight ? VisibilityNightLoss : 0f)
                        - SprayVisibilityLoss * MathUtil.Clamp01(SprayOcclusion);
            Visibility = MathUtil.Clamp(vis, MathUtil.Clamp01(MinVisibility), 1f);
            StandingWater01 = StandingWaterFor(Wetness);
        }
    }
}
