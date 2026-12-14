using System;

namespace NoHesi.Core.Traffic
{
    /// <summary>
    /// Density, speed variation, spawn/despawn windows and difficulty scalings from design.md §9.7 and §11.
    /// Every value is a plain field so the Runtime manager mirrors it in the Inspector.
    /// </summary>
    [Serializable]
    public sealed class SpawnPolicySettings
    {
        /// <summary>Vehicles per km per lane at difficulty 0 and 1 (linear).</summary>
        public float DensityAtMin = 6f, DensityAtMax = 16f;
        /// <summary>Cruise speed σ as a fraction of the archetype mean at difficulty 0 and 1 (linear).</summary>
        public float SpeedVariationAtMin = 0.06f, SpeedVariationAtMax = 0.18f;
        /// <summary>Driver mistakes per vehicle per minute at difficulty 0 and 1 (ease-in).</summary>
        public float MistakeRateAtMin = 0.05f, MistakeRateAtMax = 0.5f;
        /// <summary>Headway scale (aggressiveness) at difficulty 0 and 1 (linear).</summary>
        public float HeadwayScaleAtMin = 1f, HeadwayScaleAtMax = 0.6f;
        /// <summary>Spawn window ahead of the player: vehicles appear between these distances.</summary>
        public float SpawnAheadMinM = 90f, SpawnAheadMaxM = 420f;
        /// <summary>Spawn window behind the player (faster vehicles approaching from behind).</summary>
        public float SpawnBehindMinM = 50f, SpawnBehindMaxM = 140f;
        /// <summary>Share of spawns placed behind the player.</summary>
        public float SpawnBehindShare = 0.2f;
        /// <summary>Vehicles further behind / ahead than this are returned to the pool.</summary>
        public float DespawnBehindM = 250f, DespawnAheadM = 600f;
        /// <summary>Minimum time headway between a new vehicle and its lane neighbours (design: 1.0 s).</summary>
        public float MinSpawnHeadwayS = 1.0f;
        /// <summary>Absolute minimum bumper-to-bumper gap for a spawn.</summary>
        public float MinSpawnGapM = 10f;
        /// <summary>No spawns within this distance of the player (either direction).</summary>
        public float PlayerExclusionM = 45f;
        /// <summary>Fraction of the target population spawned in the oncoming carriageway.</summary>
        public float OncomingShare = 0.15f;
        /// <summary>Oncoming vehicles appear this far ahead of the player and are released this far behind.</summary>
        public float OncomingSpawnAheadM = 450f, OncomingDespawnBehindM = 80f;
        /// <summary>Gaussian speed draw is clamped to ± this many σ.</summary>
        public float SpeedClampSigma = 2f;
    }

    /// <summary>Pure functions over <see cref="SpawnPolicySettings"/>.</summary>
    public sealed class SpawnPolicy
    {
        readonly SpawnPolicySettings s;

        public SpawnPolicy(SpawnPolicySettings settings) { s = settings ?? new SpawnPolicySettings(); }

        public SpawnPolicySettings Settings => s;

        public float DensityPerKmPerLane(float difficulty01) => MathUtil.Lerp(s.DensityAtMin, s.DensityAtMax, MathUtil.Clamp01(difficulty01));

        public float SpeedVariation(float difficulty01) => MathUtil.Lerp(s.SpeedVariationAtMin, s.SpeedVariationAtMax, MathUtil.Clamp01(difficulty01));

        /// <summary>Ease-in (quadratic) ramp of the mistake rate, per vehicle per minute.</summary>
        public float MistakeRatePerMinute(float difficulty01)
        {
            float d = MathUtil.Clamp01(difficulty01);
            return MathUtil.Lerp(s.MistakeRateAtMin, s.MistakeRateAtMax, d * d);
        }

        public float HeadwayScale(float difficulty01) => MathUtil.Lerp(s.HeadwayScaleAtMin, s.HeadwayScaleAtMax, MathUtil.Clamp01(difficulty01));

        /// <summary>Length of the populated window (spawn-behind to spawn-ahead) in metres.</summary>
        public float WindowLengthM => s.SpawnAheadMaxM + s.SpawnBehindMaxM;

        /// <summary>Vehicles wanted in the player's direction for the window at this difficulty and lane count.</summary>
        public int TargetCount(float difficulty01, int laneCount)
        {
            float perKm = DensityPerKmPerLane(difficulty01) * MathUtil.Clamp(laneCount, 1, 4);
            return (int)MathUtil.Round(perKm * WindowLengthM * 0.001f);
        }

        /// <summary>Oncoming vehicles wanted (share of the same-direction target).</summary>
        public int OncomingTargetCount(float difficulty01, int laneCount) => (int)MathUtil.Round(TargetCount(difficulty01, laneCount) * s.OncomingShare);

        /// <summary>Per-vehicle cruise speed: archetype mean × (1 + σ·N(0,1)) clamped to the archetype range.</summary>
        public float SampleCruiseSpeed(VehicleArchetype a, float difficulty01, ref TrafficRng rng)
        {
            float sigma = SpeedVariation(difficulty01);
            float g = MathUtil.Clamp(rng.Gaussian(), -s.SpeedClampSigma, s.SpeedClampSigma);
            float v = a.CruiseSpeedMeanMs * (1f + sigma * g);
            return MathUtil.Clamp(v, a.CruiseSpeedMinMs * 0.9f, a.CruiseSpeedMaxMs * 1.1f);
        }

        /// <summary>Bumper-to-bumper gap a spawn needs to both neighbours at a given speed.</summary>
        public float RequiredSpawnGap(float speedMs) => MathUtil.Max(s.MinSpawnGapM, s.MinSpawnHeadwayS * speedMs);

        /// <summary>Picks a spawn distance relative to the player: ahead most of the time, behind sometimes.</summary>
        public float SampleSpawnOffset(ref TrafficRng rng, bool allowBehind)
        {
            if (allowBehind && rng.NextFloat() < s.SpawnBehindShare) return -rng.Range(s.SpawnBehindMinM, s.SpawnBehindMaxM);
            return rng.Range(s.SpawnAheadMinM, s.SpawnAheadMaxM);
        }

        /// <summary>True when a same-direction vehicle at this offset from the player should be released.</summary>
        public bool ShouldDespawn(float offsetFromPlayerM) => offsetFromPlayerM < -s.DespawnBehindM || offsetFromPlayerM > s.DespawnAheadM;

        /// <summary>True when an oncoming vehicle at this offset (its distanceAlong − player's) should be released.</summary>
        public bool ShouldDespawnOncoming(float offsetFromPlayerM) => offsetFromPlayerM < -s.OncomingDespawnBehindM || offsetFromPlayerM > s.OncomingSpawnAheadM + 150f;

        public bool InsidePlayerExclusion(float offsetFromPlayerM) => MathUtil.Abs(offsetFromPlayerM) < s.PlayerExclusionM;
    }
}
