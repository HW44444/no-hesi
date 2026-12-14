using System;
using NoHesi.Core.Police;
using UnityEngine;

namespace NoHesi.Police
{
    /// <summary>Inspector mirror of <see cref="RunRulesSettings"/> (design §10.2, §2.4). Every field has a tooltip.
    /// The defaults ship the design curve: 10 s grace, then 80 km/h rising toward 200 km/h with τ = 240 s (≈128 km/h two minutes in).</summary>
    [Serializable]
    public sealed class RunRulesTuning
    {
        [Tooltip("No minimum speed is enforced for this long after the run starts (s). Design §10.3: 10 s.")] public float gracePeriodS = 10f;
        [Tooltip("Minimum speed the moment the grace period ends (m/s). Design §10.2: 22.2 m/s = 80 km/h.")] public float baseMinSpeedMs = 80f / 3.6f;
        [Tooltip("Hard ceiling of the minimum speed (m/s). Design §10.2: 55.6 m/s = 200 km/h.")] public float capMinSpeedMs = 200f / 3.6f;
        [Tooltip("Time constant of the climb toward the cap (s), counted after the grace period. Design §10.2: 240 s.")] public float timeConstantS = 240f;
        [Tooltip("Distance constant of the climb toward the cap (m); 0 disables the distance term (design §10.2 has none).")] public float distanceConstantM = 0f;
        [Tooltip("Speed deficit at which the slow timer accrues fastest (m/s).")] public float deficitScaleMs = 10f;
        [Tooltip("Extra accrual at full deficit: rate = 1 + boost × clamp01(deficit / scale).")] public float deficitBoostMax = 0.5f;
        [Tooltip("Drain rate of the slow timer while at or above the minimum (1 = drains as fast as it filled).")] public float recoveryRate = 0.5f;
        [Tooltip("Slow-timer limit right after the grace period (s).")] public float slowLimitEarlyS = 12f;
        [Tooltip("Slow-timer limit deep into the run (s).")] public float slowLimitLateS = 6f;
        [Tooltip("Seconds after the grace period over which the limit tightens from early to late.")] public float slowLimitTightenOverS = 480f;
        [Tooltip("Speeds below this count as stationary (m/s).")] public float stationarySpeedMs = 1f;
        [Tooltip("Being stationary for this long after the grace period ends the run (s).")] public float stationaryLimitS = 8f;
        [Tooltip("Delay between the crash and the run end, for the crash camera (s). Design: 2.5.")] public float crashResolutionDelayS = 2.5f;

        public RunRulesSettings ToSettings() => new RunRulesSettings
        {
            GracePeriodS = gracePeriodS, BaseMinSpeedMs = baseMinSpeedMs, CapMinSpeedMs = capMinSpeedMs,
            TimeConstantS = timeConstantS, DistanceConstantM = distanceConstantM,
            DeficitScaleMs = deficitScaleMs, DeficitBoostMax = deficitBoostMax, RecoveryRate = recoveryRate,
            SlowLimitEarlyS = slowLimitEarlyS, SlowLimitLateS = slowLimitLateS, SlowLimitTightenOverS = slowLimitTightenOverS,
            StationarySpeedMs = stationarySpeedMs, StationaryLimitS = stationaryLimitS, CrashResolutionDelayS = crashResolutionDelayS,
        };
    }

    /// <summary>Inspector mirror of <see cref="ThreatSettings"/> (design §10.3).</summary>
    [Serializable]
    public sealed class ThreatTuning
    {
        [Tooltip("Meter rise per second per unit of deficit (design 1/8: full in 8 s at 40 km/h under).")] public float riseRatePerS = 0.125f;
        [Tooltip("Meter fall per second while at or above the minimum (design 1/4: empty in 4 s).")] public float fallRatePerS = 0.25f;
        [Tooltip("Deficit that counts as one unit (m/s). Design: 40 km/h.")] public float deficitScaleMs = 40f / 3.6f;
        [Tooltip("Clamp of the deficit term in units (design 1.5).")] public float deficitClampMax = 1.5f;
        [Tooltip("A pursuer this close (m) contributes the full proximity threat.")] public float proximityNearM = 10f;
        [Tooltip("A pursuer this far (m) or further contributes nothing.")] public float proximityFarM = 150f;
        [Tooltip("Weight of the proximity term (0 = pursuers never feed the meter). Optional extension of design §10.3; 0 keeps the meter the pure deficit rise/fall formula.")] [Range(0f, 1f)] public float proximityWeight = 0f;
        [Tooltip("Proximity counts in full while the deficit meter is at or above this and fades as it decays (pursuers let a fast rider go).")] [Range(0f, 1f)] public float proximityGateThreat = 0.45f;
        [Tooltip("Baseline pressure that creeps in with run time, at most this much. Optional extension of design §10.3; 0 keeps a compliant rider's meter at exactly 0.")] [Range(0f, 0.5f)] public float timePressureMax = 0f;
        [Tooltip("Time constant of the baseline pressure (s).")] public float timePressureTauS = 600f;
        [Tooltip("Threat at which distant sirens start (tier 1).")] [Range(0f, 1f)] public float tier1Threshold = 0.15f;
        [Tooltip("Threat at which a patrol car appears behind (tier 2).")] [Range(0f, 1f)] public float tier2Threshold = 0.45f;
        [Tooltip("Threat at which several cars pursue (tier 3).")] [Range(0f, 1f)] public float tier3Threshold = 0.75f;
        [Tooltip("Tiers drop only once the threat is this far below their threshold.")] [Range(0f, 0.3f)] public float tierHysteresis = 0.05f;
        [Tooltip("Pursuers fielded at tier 2.")] public int pursuersAtTier2 = 1;
        [Tooltip("Pursuers fielded at tier 3 (capped by the vehicle pool).")] public int pursuersAtTier3 = 3;

        public ThreatSettings ToSettings() => new ThreatSettings
        {
            RiseRatePerS = riseRatePerS, FallRatePerS = fallRatePerS, DeficitScaleMs = deficitScaleMs, DeficitClampMax = deficitClampMax,
            ProximityNearM = proximityNearM, ProximityFarM = proximityFarM, ProximityWeight = proximityWeight, ProximityGateThreat = proximityGateThreat,
            TimePressureMax = timePressureMax, TimePressureTauS = timePressureTauS,
            Tier1Threshold = tier1Threshold, Tier2Threshold = tier2Threshold, Tier3Threshold = tier3Threshold, TierHysteresis = tierHysteresis,
            PursuersAtTier2 = pursuersAtTier2, PursuersAtTier3 = pursuersAtTier3,
        };
    }

    /// <summary>Inspector mirror of <see cref="DifficultySettings"/> (design §11).</summary>
    [Serializable]
    public sealed class DifficultyTuning
    {
        [Tooltip("Weight of the run-time term (design 0.6).")] public float timeWeight = 0.6f;
        [Tooltip("Time constant of the run-time term (s, design 300).")] public float timeTauS = 300f;
        [Tooltip("Weight of the distance term (design 0.4).")] public float distanceWeight = 0.4f;
        [Tooltip("Distance constant of the distance term (m, design 15 km).")] public float distanceTauM = 15000f;
        [Tooltip("Ceiling of the difficulty.")] [Range(0f, 1f)] public float cap = 1f;
        [Tooltip("Fastest the live difficulty may rise per second (0.003 = 3 % per 10 s).")] public float maxRisePerS = 0.003f;
        [Tooltip("Vehicles per km per lane at difficulty 0 / 1 (design 6 / 16).")] public float densityAtMin = 6f, densityAtMax = 16f;
        [Tooltip("Lane reductions per km at difficulty 0 / 1 (design 0.15 / 0.6).")] public float laneDropsPerKmAtMin = 0.15f, laneDropsPerKmAtMax = 0.6f;
        [Tooltip("Probability a segment has ≤ 2 lanes at difficulty 0 / 1 (design 0.2 / 0.55).")] public float lowLaneProbabilityAtMin = 0.2f, lowLaneProbabilityAtMax = 0.55f;
        [Tooltip("Driver mistakes per vehicle per minute at difficulty 0 / 1 (design 0.05 / 0.5, ease-in).")] public float mistakeRateAtMin = 0.05f, mistakeRateAtMax = 0.5f;
        [Tooltip("Cruise speed σ as a fraction of the mean at difficulty 0 / 1 (design 0.06 / 0.18).")] public float speedVariationAtMin = 0.06f, speedVariationAtMax = 0.18f;
        [Tooltip("Sports car / motorcycle spawn weight at difficulty 1 (design ×3).")] public float sportsWeightAtMax = 3f;
        [Tooltip("Truck spawn weight at difficulty 1 (design ×2).")] public float truckWeightAtMax = 2f;
        [Tooltip("AI headway scale at difficulty 1 (design 0.6 = tailgating).")] public float headwayScaleAtMax = 0.6f;
        [Tooltip("Rain probability per weather transition at difficulty 0 / 1 (design 0.15 / 0.4).")] public float rainProbabilityAtMin = 0.15f, rainProbabilityAtMax = 0.4f;
        [Tooltip("Multiplier on the police minimum speed at difficulty 1 (1 at difficulty 0; the cap still applies).")] public float minSpeedMultiplierAtMax = 1.1f;

        public DifficultySettings ToSettings(float scale) => new DifficultySettings
        {
            TimeWeight = timeWeight, TimeTauS = timeTauS, DistanceWeight = distanceWeight, DistanceTauM = distanceTauM,
            Cap = cap, Scale = scale, MaxRisePerS = maxRisePerS,
            DensityAtMin = densityAtMin, DensityAtMax = densityAtMax,
            LaneDropsPerKmAtMin = laneDropsPerKmAtMin, LaneDropsPerKmAtMax = laneDropsPerKmAtMax,
            LowLaneProbabilityAtMin = lowLaneProbabilityAtMin, LowLaneProbabilityAtMax = lowLaneProbabilityAtMax,
            MistakeRateAtMin = mistakeRateAtMin, MistakeRateAtMax = mistakeRateAtMax,
            SpeedVariationAtMin = speedVariationAtMin, SpeedVariationAtMax = speedVariationAtMax,
            SportsWeightAtMax = sportsWeightAtMax, TruckWeightAtMax = truckWeightAtMax, HeadwayScaleAtMax = headwayScaleAtMax,
            RainProbabilityAtMin = rainProbabilityAtMin, RainProbabilityAtMax = rainProbabilityAtMax,
            MinSpeedMultiplierAtMax = minSpeedMultiplierAtMax,
        };
    }

    /// <summary>Inspector mirror of <see cref="PursuitSettings"/>.</summary>
    [Serializable]
    public sealed class PursuitTuning
    {
        [Tooltip("Pursuers aim for the player's speed plus this (m/s).")] public float speedAdvantageMs = 5f;
        [Tooltip("Top speed of a patrol car (m/s). 55 m/s = 198 km/h.")] public float maxPatrolSpeedMs = 55f;
        [Tooltip("Acceleration (m/s²).")] public float accelMs2 = 6f;
        [Tooltip("Braking (m/s²).")] public float brakeMs2 = 9f;
        [Tooltip("Lane-change rate (lanes per second).")] public float laneChangeLanesPerS = 0.6f;
        [Tooltip("Catch distance behind the player (m).")] public float catchDistanceM = 6f;
        [Tooltip("Seconds inside the catch distance, in the player's lane, while the player is below the minimum.")] public float catchHoldS = 2f;
        [Tooltip("Lateral tolerance (lanes) for being in the player's lane.")] public float catchLaneToleranceLanes = 0.75f;
        [Tooltip("Catch timer drain rate when the condition breaks.")] public float catchDrainRate = 2f;
        [Tooltip("The car never closes below this gap (m); it matches speed instead of ramming.")] public float holdOffGapM = 3f;
        [Tooltip("Once ahead of the player the car drops back by this much speed (m/s).")] public float dropBackMs = 3f;
        [Tooltip("Bumper gap kept behind civilian traffic (m).")] public float trafficFollowGapM = 8f;
        [Tooltip("Headway kept behind civilian traffic (s).")] public float trafficHeadwayS = 0.8f;
        [Tooltip("Spawn window behind the player (m).")] public float spawnBehindMinM = 120f, spawnBehindMaxM = 200f;
        [Tooltip("Spawn speed above the player's minimum speed (m/s).")] public float spawnSpeedAboveMinMs = 3f;
        [Tooltip("Pursuers further behind than this have lost the rider and withdraw (m).")] public float lostBehindM = 450f;
        [Tooltip("Threat below which every pursuer withdraws.")] [Range(0f, 1f)] public float despawnThreat = 0.2f;
        [Tooltip("A withdrawing car drops back by this much speed below the player (m/s).")] public float withdrawDropBackMs = 9f;
        [Tooltip("A withdrawing car despawns once this far behind the player (m).")] public float withdrawDespawnM = 160f;
        [Tooltip("A withdrawing car despawns after this long regardless (s).")] public float withdrawTimeoutS = 20f;

        public PursuitSettings ToSettings() => new PursuitSettings
        {
            SpeedAdvantageMs = speedAdvantageMs, MaxPatrolSpeedMs = maxPatrolSpeedMs, AccelMs2 = accelMs2, BrakeMs2 = brakeMs2,
            LaneChangeLanesPerS = laneChangeLanesPerS, CatchDistanceM = catchDistanceM, CatchHoldS = catchHoldS,
            CatchLaneToleranceLanes = catchLaneToleranceLanes, CatchDrainRate = catchDrainRate, HoldOffGapM = holdOffGapM, DropBackMs = dropBackMs,
            TrafficFollowGapM = trafficFollowGapM, TrafficHeadwayS = trafficHeadwayS,
            SpawnBehindMinM = spawnBehindMinM, SpawnBehindMaxM = spawnBehindMaxM, SpawnSpeedAboveMinMs = spawnSpeedAboveMinMs,
            LostBehindM = lostBehindM, DespawnThreat = despawnThreat,
            WithdrawDropBackMs = withdrawDropBackMs, WithdrawDespawnM = withdrawDespawnM, WithdrawTimeoutS = withdrawTimeoutS,
        };
    }

    /// <summary>Look of the procedural patrol car.</summary>
    [Serializable]
    public sealed class PoliceVisualTuning
    {
        [Tooltip("Body length, width and height (m).")] public Vector3 bodySize = new Vector3(1.9f, 1.45f, 4.9f);
        [Tooltip("Black body panels.")] public Color bodyColor = new Color(0.04f, 0.04f, 0.045f);
        [Tooltip("White door and roof panels.")] public Color panelColor = new Color(0.92f, 0.92f, 0.9f);
        [Tooltip("Window tint.")] public Color glassColor = new Color(0.12f, 0.14f, 0.18f);
        [Tooltip("Red strobe colour.")] public Color redColor = new Color(1f, 0.08f, 0.05f);
        [Tooltip("Blue strobe colour.")] public Color blueColor = new Color(0.1f, 0.3f, 1f);
        [Tooltip("Headlight emissive colour.")] public Color headlightColor = new Color(1f, 0.95f, 0.85f);
        [Tooltip("Strobe pattern frequency (full red/blue cycles per second).")] public float strobeHz = 2.5f;
        [Tooltip("Light components and emissive strobes run only within this distance of the player (m).")] public float lightRangeM = 100f;
        [Tooltip("Point light intensity of the strobes.")] public float lightIntensity = 6f;
        [Tooltip("Point light range of the strobes (m).")] public float lightRangeOfPointLightM = 18f;
        [Tooltip("Emissive intensity of a lit strobe lens.")] public float lensEmissive = 6f;
        [Tooltip("Wheel radius (m).")] public float wheelRadiusM = 0.34f;
        [Tooltip("Build a LODGroup with a coarse box fallback.")] public bool useLod = true;
    }
}
