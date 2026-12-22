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
        /// <summary>
        /// The first fill (run start, teleport) populates the road ahead from SpawnAheadMinM. After that nothing ever
        /// appears closer than SpawnAheadMaxM: replacements enter between it and SpawnEdgeMarginM before the despawn limit.
        /// </summary>
        public float SpawnAheadMinM = 90f, SpawnAheadMaxM = 420f, SpawnEdgeMarginM = 20f;
        /// <summary>Spawn window behind the player (faster vehicles catching up).</summary>
        public float SpawnBehindMinM = 140f, SpawnBehindMaxM = 230f;
        /// <summary>Share of the spawn attempts placed behind the player while both sides are below their targets.</summary>
        public float SpawnBehindShare = 0.2f;
        /// <summary>Vehicles further behind / ahead than this are returned to the pool.</summary>
        public float DespawnBehindM = 250f, DespawnAheadM = 600f;
        /// <summary>Minimum time headway between a new vehicle and its lane neighbours (design: 1.0 s).</summary>
        public float MinSpawnHeadwayS = 1.0f;
        /// <summary>Absolute minimum bumper-to-bumper gap for a spawn.</summary>
        public float MinSpawnGapM = 10f;
        /// <summary>A new vehicle that has no room to brake to its leader's speed starts at most this much faster than the leader.</summary>
        public float SpawnSpeedMarginMs = 2f;
        /// <summary>…but not below this fraction of its cruise speed: then the place is no good.</summary>
        public float MinSpawnSpeedFraction = 0.6f;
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
        /// <summary>Braking assumed for a road user behind a spawn that does not state its own (m/s²).</summary>
        const float DefaultBrakeMs2 = 2f;

        readonly SpawnPolicySettings s;

        public SpawnPolicy(SpawnPolicySettings settings) { s = settings ?? new SpawnPolicySettings(); }

        public SpawnPolicySettings Settings => s;

        public float DensityPerKmPerLane(float difficulty01) => MathUtil.Lerp(s.DensityAtMin, s.DensityAtMax, MathUtil.Clamp01(difficulty01));

        public float SpeedVariation(float difficulty01) => MathUtil.Lerp(s.SpeedVariationAtMin, s.SpeedVariationAtMax, MathUtil.Clamp01(difficulty01));

        /// <summary>Furthest distance ahead at which a vehicle may appear.</summary>
        public float SpawnEdgeM => MathUtil.Max(s.SpawnAheadMaxM, s.DespawnAheadM - s.SpawnEdgeMarginM);

        /// <summary>
        /// Length of road ahead that the vehicles ahead of the player amount to at the target density. The road is full up
        /// to SpawnAheadMaxM and thins out linearly over the band in which replacements enter, which counts for half.
        /// </summary>
        public float AheadWindowM => 0.5f * (s.SpawnAheadMaxM + SpawnEdgeM);

        /// <summary>Vehicles wanted ahead of the player on a road with this many lanes on average (over the ahead window).</summary>
        public int TargetAhead(float difficulty01, float meanLanes) => Count(difficulty01, meanLanes, AheadWindowM);

        /// <summary>
        /// Whether a vehicle ahead counts toward <see cref="TargetAhead"/>. One in the entry band that is faster than the
        /// player leaves again without ever coming into view, so it must not take the place of one that will.
        /// </summary>
        public bool CountsAhead(float offsetFromPlayerM, float speedMs, float playerSpeedMs)
            => offsetFromPlayerM >= 0f && (offsetFromPlayerM <= s.SpawnAheadMaxM || speedMs < playerSpeedMs);

        /// <summary>Vehicles wanted behind the player. Overtaken vehicles usually fill it; spawns only make up for them when the player is slow.</summary>
        public int TargetBehind(float difficulty01, float meanLanes) => Count(difficulty01, meanLanes, s.SpawnBehindMaxM);

        /// <summary>Oncoming vehicles wanted (share of the vehicles wanted around the player).</summary>
        public int OncomingTargetCount(float difficulty01, float meanLanes)
            => (int)MathUtil.Round((TargetAhead(difficulty01, meanLanes) + TargetBehind(difficulty01, meanLanes)) * s.OncomingShare);

        int Count(float difficulty01, float meanLanes, float windowM)
            => (int)MathUtil.Round(DensityPerKmPerLane(difficulty01) * MathUtil.Clamp(meanLanes, 1f, 4f) * windowM * 0.001f);

        /// <summary>Per-vehicle cruise speed: archetype mean × (1 + σ·N(0,1)) clamped to the archetype range.</summary>
        public float SampleCruiseSpeed(VehicleArchetype a, float difficulty01, ref TrafficRng rng)
        {
            float sigma = SpeedVariation(difficulty01);
            float g = MathUtil.Clamp(rng.Gaussian(), -s.SpeedClampSigma, s.SpeedClampSigma);
            float v = a.CruiseSpeedMeanMs * (1f + sigma * g);
            return MathUtil.Clamp(v, a.CruiseSpeedMinMs * 0.9f, a.CruiseSpeedMaxMs * 1.1f);
        }

        /// <summary>
        /// Bumper-to-bumper gap a vehicle needs to a vehicle in front of it that has just appeared: a time headway plus the
        /// distance it takes to lose the speed difference at its comfortable deceleration.
        /// </summary>
        public float RequiredSpawnGap(float rearSpeedMs, float frontSpeedMs, float rearBrakeMs2)
        {
            float closing = MathUtil.Max(0f, rearSpeedMs - frontSpeedMs);
            float braking = closing * closing / (2f * (rearBrakeMs2 > 0.1f ? rearBrakeMs2 : DefaultBrakeMs2));
            return MathUtil.Max(s.MinSpawnGapM, s.MinSpawnHeadwayS * rearSpeedMs + braking);
        }

        /// <summary>
        /// Whether a vehicle fits between its neighbours, and how fast it starts: at its cruise speed when there is room to
        /// brake for the leader, else at about the leader's speed. Nobody behind may need more than comfortable braking for it.
        /// </summary>
        public bool TryFitSpeed(in LaneGaps gaps, VehicleArchetype a, float cruiseMs, out float speedMs)
        {
            speedMs = cruiseMs;
            if (!gaps.Exists) return false;
            if (gaps.GapAhead < RequiredSpawnGap(speedMs, gaps.AheadSpeed, a.ComfortBrakeMs2))
            {
                speedMs = MathUtil.Min(cruiseMs, gaps.AheadSpeed + s.SpawnSpeedMarginMs);
                if (speedMs < cruiseMs * s.MinSpawnSpeedFraction || gaps.GapAhead < RequiredSpawnGap(speedMs, gaps.AheadSpeed, a.ComfortBrakeMs2)) return false;
            }
            return float.IsInfinity(gaps.GapBehind) || gaps.GapBehind >= RequiredSpawnGap(gaps.BehindSpeed, speedMs, gaps.BehindBrakeMs2);
        }

        /// <summary>
        /// Spawn distance relative to the player. Only the first fill may use the road in view; every later vehicle enters
        /// at the far edge, or behind the player outside mirror range.
        /// </summary>
        public float SampleSpawnOffset(ref TrafficRng rng, bool behind, bool firstFill)
        {
            if (behind) return -rng.Range(firstFill ? MathUtil.Min(s.PlayerExclusionM, s.SpawnBehindMinM) : s.SpawnBehindMinM, s.SpawnBehindMaxM);
            return rng.Range(firstFill ? s.SpawnAheadMinM : s.SpawnAheadMaxM, SpawnEdgeM);
        }

        /// <summary>True when a same-direction vehicle at this offset from the player should be released.</summary>
        public bool ShouldDespawn(float offsetFromPlayerM) => offsetFromPlayerM < -s.DespawnBehindM || offsetFromPlayerM > s.DespawnAheadM;

        /// <summary>True when an oncoming vehicle at this offset (its distanceAlong − player's) should be released.</summary>
        public bool ShouldDespawnOncoming(float offsetFromPlayerM) => offsetFromPlayerM < -s.OncomingDespawnBehindM || offsetFromPlayerM > s.OncomingSpawnAheadM + 150f;

        public bool InsidePlayerExclusion(float offsetFromPlayerM) => MathUtil.Abs(offsetFromPlayerM) < s.PlayerExclusionM;
    }
}
