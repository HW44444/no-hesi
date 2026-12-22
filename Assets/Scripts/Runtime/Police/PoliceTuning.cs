using System;
using NoHesi.Core.Police;
using UnityEngine;

namespace NoHesi.Police
{
    /// <summary>Inspector mirror of <see cref="RunRulesSettings"/> (design §10.2, §2.4), starting from its defaults:
    /// 10 s grace, then 80 km/h rising toward 200 km/h with τ = 240 s (≈128 km/h two minutes in).</summary>
    [Serializable]
    public sealed class RunRulesTuning
    {
        static readonly RunRulesSettings D = new RunRulesSettings();

        [Tooltip("No minimum speed is enforced for this long after the run starts (s). Design §10.3: 10 s.")] public float gracePeriodS = D.GracePeriodS;
        [Tooltip("Minimum speed the moment the grace period ends (m/s). Design §10.2: 22.2 m/s = 80 km/h.")] public float baseMinSpeedMs = D.BaseMinSpeedMs;
        [Tooltip("What the minimum speed climbs toward (m/s). Design §10.2: 55.6 m/s = 200 km/h. A slow bike climbs toward RunDirector.minSpeedTopSpeedShare of its own top speed instead.")] public float capMinSpeedMs = D.CapMinSpeedMs;
        [Tooltip("Time constant of the climb toward the cap (s), counted after the grace period. Design §10.2: 240 s.")] public float timeConstantS = D.TimeConstantS;
        [Tooltip("Distance constant of the climb toward the cap (m); 0 disables the distance term (design §10.2 has none).")] public float distanceConstantM = D.DistanceConstantM;
        [Tooltip("Slow timer (only used while no threat meter decides): speed deficit at which it accrues fastest (m/s).")] public float deficitScaleMs = D.DeficitScaleMs;
        [Tooltip("Slow timer: extra accrual at full deficit, rate = 1 + boost × clamp01(deficit / scale).")] public float deficitBoostMax = D.DeficitBoostMax;
        [Tooltip("Slow timer: drain rate while at or above the minimum (1 = drains as fast as it filled).")] public float recoveryRate = D.RecoveryRate;
        [Tooltip("Slow timer: limit right after the grace period (s).")] public float slowLimitEarlyS = D.SlowLimitEarlyS;
        [Tooltip("Slow timer: limit deep into the run (s).")] public float slowLimitLateS = D.SlowLimitLateS;
        [Tooltip("Slow timer: seconds after the grace period over which the limit tightens from early to late.")] public float slowLimitTightenOverS = D.SlowLimitTightenOverS;
        [Tooltip("Speeds below this count as stationary (m/s).")] public float stationarySpeedMs = D.StationarySpeedMs;
        [Tooltip("Being stationary for this long after the grace period ends the run (s).")] public float stationaryLimitS = D.StationaryLimitS;
        [Tooltip("Delay between the crash and the run end, for the crash camera (s). Design: 2.5.")] public float crashResolutionDelayS = D.CrashResolutionDelayS;

        public RunRulesSettings ToSettings() => new RunRulesSettings
        {
            GracePeriodS = gracePeriodS, BaseMinSpeedMs = baseMinSpeedMs, CapMinSpeedMs = capMinSpeedMs,
            TimeConstantS = timeConstantS, DistanceConstantM = distanceConstantM,
            DeficitScaleMs = deficitScaleMs, DeficitBoostMax = deficitBoostMax, RecoveryRate = recoveryRate,
            SlowLimitEarlyS = slowLimitEarlyS, SlowLimitLateS = slowLimitLateS, SlowLimitTightenOverS = slowLimitTightenOverS,
            StationarySpeedMs = stationarySpeedMs, StationaryLimitS = stationaryLimitS, CrashResolutionDelayS = crashResolutionDelayS,
        };
    }

    /// <summary>Inspector mirror of <see cref="ThreatSettings"/> (design §10.3), starting from its defaults.</summary>
    [Serializable]
    public sealed class ThreatTuning
    {
        static readonly ThreatSettings D = new ThreatSettings();

        [Tooltip("Meter rise per second per unit of deficit (design 1/8: full in 8 s at 40 km/h under).")] public float riseRatePerS = D.RiseRatePerS;
        [Tooltip("Meter fall per second while at or above the minimum (design 1/4: empty in 4 s).")] public float fallRatePerS = D.FallRatePerS;
        [Tooltip("Deficit that counts as one unit (m/s). Design: 40 km/h.")] public float deficitScaleMs = D.DeficitScaleMs;
        [Tooltip("Clamp of the deficit term in units (design 1.5).")] public float deficitClampMax = D.DeficitClampMax;
        [Tooltip("A pursuer this close (m) contributes the full proximity threat.")] public float proximityNearM = D.ProximityNearM;
        [Tooltip("A pursuer this far (m) or further contributes nothing.")] public float proximityFarM = D.ProximityFarM;
        [Tooltip("Weight of the proximity term (0 = pursuers never feed the meter). Optional extension of design §10.3; 0 keeps the meter the pure deficit rise/fall formula.")] [Range(0f, 1f)] public float proximityWeight = D.ProximityWeight;
        [Tooltip("Proximity counts in full while the deficit meter is at or above this and fades as it decays (pursuers let a fast rider go).")] [Range(0f, 1f)] public float proximityGateThreat = D.ProximityGateThreat;
        [Tooltip("Baseline pressure that creeps in with run time, at most this much. Optional extension of design §10.3; 0 keeps a compliant rider's meter at exactly 0.")] [Range(0f, 0.5f)] public float timePressureMax = D.TimePressureMax;
        [Tooltip("Time constant of the baseline pressure (s).")] public float timePressureTauS = D.TimePressureTauS;
        [Tooltip("Threat at which distant sirens start (tier 1).")] [Range(0f, 1f)] public float tier1Threshold = D.Tier1Threshold;
        [Tooltip("Threat at which a patrol car appears behind (tier 2).")] [Range(0f, 1f)] public float tier2Threshold = D.Tier2Threshold;
        [Tooltip("Threat at which several cars pursue (tier 3).")] [Range(0f, 1f)] public float tier3Threshold = D.Tier3Threshold;
        [Tooltip("Tiers drop only once the threat is this far below their threshold.")] [Range(0f, 0.3f)] public float tierHysteresis = D.TierHysteresis;
        [Tooltip("Pursuers fielded at tier 2.")] public int pursuersAtTier2 = D.PursuersAtTier2;
        [Tooltip("Pursuers fielded at tier 3 (capped by the vehicle pool).")] public int pursuersAtTier3 = D.PursuersAtTier3;

        public ThreatSettings ToSettings() => new ThreatSettings
        {
            RiseRatePerS = riseRatePerS, FallRatePerS = fallRatePerS, DeficitScaleMs = deficitScaleMs, DeficitClampMax = deficitClampMax,
            ProximityNearM = proximityNearM, ProximityFarM = proximityFarM, ProximityWeight = proximityWeight, ProximityGateThreat = proximityGateThreat,
            TimePressureMax = timePressureMax, TimePressureTauS = timePressureTauS,
            Tier1Threshold = tier1Threshold, Tier2Threshold = tier2Threshold, Tier3Threshold = tier3Threshold, TierHysteresis = tierHysteresis,
            PursuersAtTier2 = pursuersAtTier2, PursuersAtTier3 = pursuersAtTier3,
        };
    }

    /// <summary>
    /// Inspector mirror of <see cref="DifficultySettings"/> (design §11), starting from its defaults. It shapes the
    /// difficulty value alone; what that value does to density, driver mistakes, lane drops or rain is set on the
    /// TrafficManager, the RoadNetwork and the WeatherSystem.
    /// </summary>
    [Serializable]
    public sealed class DifficultyTuning
    {
        static readonly DifficultySettings D = new DifficultySettings();

        [Tooltip("Weight of the run-time term (design 0.6).")] public float timeWeight = D.TimeWeight;
        [Tooltip("Time constant of the run-time term (s, design 300).")] public float timeTauS = D.TimeTauS;
        [Tooltip("Weight of the distance term (design 0.4).")] public float distanceWeight = D.DistanceWeight;
        [Tooltip("Distance constant of the distance term (m, design 15 km).")] public float distanceTauM = D.DistanceTauM;
        [Tooltip("Ceiling of the difficulty.")] [Range(0f, 1f)] public float cap = D.Cap;
        [Tooltip("Fastest the live difficulty may rise per second (0.003 = 3 % per 10 s).")] public float maxRisePerS = D.MaxRisePerS;
        [Tooltip("Multiplier on the police minimum speed at difficulty 1 (1 at difficulty 0; the cap still applies). Used only when applyDifficultyToMinSpeed is on.")] public float minSpeedMultiplierAtMax = D.MinSpeedMultiplierAtMax;

        public DifficultySettings ToSettings(float scale) => new DifficultySettings
        {
            TimeWeight = timeWeight, TimeTauS = timeTauS, DistanceWeight = distanceWeight, DistanceTauM = distanceTauM,
            Cap = cap, Scale = scale, MaxRisePerS = maxRisePerS, MinSpeedMultiplierAtMax = minSpeedMultiplierAtMax,
        };
    }

    /// <summary>Inspector mirror of <see cref="PursuitSettings"/>, starting from its defaults.</summary>
    [Serializable]
    public sealed class PursuitTuning
    {
        static readonly PursuitSettings D = new PursuitSettings();

        [Header("Speed")]
        [Tooltip("Close to the rider a car aims for the rider's speed plus this (m/s).")] public float speedAdvantageMs = D.SpeedAdvantageMs;
        [Tooltip("From afar a car aims for the rider's speed plus this (m/s).")] public float farAdvantageMs = D.FarAdvantageMs;
        [Tooltip("Up to this bumper gap the near advantage applies (m).")] public float advantageNearM = D.AdvantageNearM;
        [Tooltip("From this bumper gap on the far advantage applies in full (m).")] public float advantageFarM = D.AdvantageFarM;
        [Tooltip("With a clear road a car never chases slower than this, so it also arrives at a stopped or fallen rider (m/s).")] public float minPursuitSpeedMs = D.MinPursuitSpeedMs;
        [Tooltip("Top speed of a patrol car (m/s). 65 m/s = 234 km/h: a rider above that outruns them.")] public float maxPatrolSpeedMs = D.MaxPatrolSpeedMs;
        [Tooltip("Acceleration (m/s²).")] public float accelMs2 = D.AccelMs2;
        [Tooltip("Hardest braking (m/s²).")] public float brakeMs2 = D.BrakeMs2;
        [Tooltip("Braking the cars expect of the rider at any moment (m/s²): they only come as close as they could still stop behind it. Higher = more distance at speed.")] public float riderBrakeMs2 = D.RiderBrakeMs2;
        [Tooltip("A car never closes below this gap between its nose and the bike's tail (m).")] public float holdOffGapM = D.HoldOffGapM;
        [Tooltip("Length of the bike used for the gaps (m).")] public float riderLengthM = D.RiderLengthM;
        [Tooltip("Once ahead of the rider a car drops back by this much speed (m/s).")] public float dropBackMs = D.DropBackMs;

        [Header("Lanes")]
        [Tooltip("Lane-change rate (lanes per second).")] public float laneChangeLanesPerS = D.LaneChangeLanesPerS;
        [Tooltip("Lane-change rate while steering out of the rider's way (lanes per second).")] public float evadeLanesPerS = D.EvadeLanesPerS;
        [Tooltip("Lateral acceleration of a lane change (lanes/s²).")] public float lateralAccelLanesPerS2 = D.LateralAccelLanesPerS2;
        [Tooltip("Below this speed the lane-change rate shrinks in proportion (m/s).")] public float fullLateralSpeedMs = D.FullLateralSpeedMs;
        [Tooltip("Lateral distance from which a car passes beside the rider without touching (lanes).")] public float riderClearanceLanes = D.RiderClearanceLanes;
        [Tooltip("A car steers around the rider when contact is due within this time despite braking (s).")] public float evadeHorizonS = D.EvadeHorizonS;
        [Tooltip("Changing to a neighbouring lane must gain this much speed (m/s).")] public float passGainMs = D.PassGainMs;
        [Tooltip("Lanes are compared by the average speed they allow over this time (s). Longer = more foresight, shorter = more weaving.")] public float passHorizonS = D.PassHorizonS;
        [Tooltip("Speed a car gives up per lane to be in the rider's lane rather than another (m/s). Keep it above passGainMs, or cars stop returning to that lane.")] public float riderLaneBiasMs = D.RiderLaneBiasMs;
        [Tooltip("A neighbouring lane is free when nobody in it is within this distance, bumper to bumper (m).")] public float laneChangeMarginM = D.LaneChangeMarginM;
        [Tooltip("…plus this many seconds of closing speed.")] public float laneChangeMarginS = D.LaneChangeMarginS;

        [Header("Civilian traffic")]
        [Tooltip("Bumper gap kept behind civilian traffic (m).")] public float trafficFollowGapM = D.TrafficFollowGapM;
        [Tooltip("Headway kept behind civilian traffic (s).")] public float trafficHeadwayS = D.TrafficHeadwayS;
        [Tooltip("A vehicle counts as being in a lane when it is within this many lanes of the lane's centre.")] public float obstacleReachLanes = D.ObstacleReachLanes;

        [Header("Catch")]
        [Tooltip("Gap between the car's nose and the bike's tail within which the catch timer runs (m).")] public float catchDistanceM = D.CatchDistanceM;
        [Tooltip("Seconds inside the catch distance, in the player's lane, while the player is below the minimum.")] public float catchHoldS = D.CatchHoldS;
        [Tooltip("Lateral tolerance (lanes) for being in the player's lane.")] public float catchLaneToleranceLanes = D.CatchLaneToleranceLanes;
        [Tooltip("Catch timer drain rate when the condition breaks.")] public float catchDrainRate = D.CatchDrainRate;

        [Header("Dispatch")]
        [Tooltip("Nearest spawn distance behind the player (m).")] public float spawnBehindMinM = D.SpawnBehindMinM;
        [Tooltip("Furthest spawn distance behind the player (m).")] public float spawnBehindMaxM = D.SpawnBehindMaxM;
        [Tooltip("A car spawns at least this much above the player's minimum speed (m/s).")] public float spawnSpeedAboveMinMs = D.SpawnSpeedAboveMinMs;
        [Tooltip("Pursuers further behind than this have lost the rider and despawn (m). Keep it inside the road kept behind the player (300 m).")] public float lostBehindM = D.LostBehindM;
        [Tooltip("Threat below which every pursuer withdraws. Above it, cars already on the road keep chasing even after the threat fell below the tier that sent them.")] [Range(0f, 1f)] public float despawnThreat = D.DespawnThreat;
        [Tooltip("A withdrawing car drops back by this much speed below the player (m/s).")] public float withdrawDropBackMs = D.WithdrawDropBackMs;
        [Tooltip("A withdrawing car despawns once this far behind the player (m).")] public float withdrawDespawnM = D.WithdrawDespawnM;
        [Tooltip("A withdrawing car despawns after this long regardless (s).")] public float withdrawTimeoutS = D.WithdrawTimeoutS;

        /// <summary>The Core settings for a patrol car of this length.</summary>
        public PursuitSettings ToSettings(float carLengthM) => new PursuitSettings
        {
            CarLengthM = carLengthM, RiderLengthM = riderLengthM,
            SpeedAdvantageMs = speedAdvantageMs, FarAdvantageMs = farAdvantageMs, AdvantageNearM = advantageNearM, AdvantageFarM = advantageFarM,
            MinPursuitSpeedMs = minPursuitSpeedMs, MaxPatrolSpeedMs = maxPatrolSpeedMs, AccelMs2 = accelMs2, BrakeMs2 = brakeMs2, RiderBrakeMs2 = riderBrakeMs2,
            HoldOffGapM = holdOffGapM, DropBackMs = dropBackMs,
            LaneChangeLanesPerS = laneChangeLanesPerS, EvadeLanesPerS = evadeLanesPerS, LateralAccelLanesPerS2 = lateralAccelLanesPerS2, FullLateralSpeedMs = fullLateralSpeedMs,
            RiderClearanceLanes = riderClearanceLanes, EvadeHorizonS = evadeHorizonS, PassGainMs = passGainMs, PassHorizonS = passHorizonS, RiderLaneBiasMs = riderLaneBiasMs,
            LaneChangeMarginM = laneChangeMarginM, LaneChangeMarginS = laneChangeMarginS,
            TrafficFollowGapM = trafficFollowGapM, TrafficHeadwayS = trafficHeadwayS, ObstacleReachLanes = obstacleReachLanes,
            CatchDistanceM = catchDistanceM, CatchHoldS = catchHoldS, CatchLaneToleranceLanes = catchLaneToleranceLanes, CatchDrainRate = catchDrainRate,
            SpawnBehindMinM = spawnBehindMinM, SpawnBehindMaxM = spawnBehindMaxM, SpawnSpeedAboveMinMs = spawnSpeedAboveMinMs,
            LostBehindM = lostBehindM, DespawnThreat = despawnThreat,
            WithdrawDropBackMs = withdrawDropBackMs, WithdrawDespawnM = withdrawDespawnM, WithdrawTimeoutS = withdrawTimeoutS,
        };
    }

    /// <summary>Look of the procedural patrol car.</summary>
    [Serializable]
    public sealed class PoliceVisualTuning
    {
        [Tooltip("Body width (x), height (y) and length (z) in metres.")] public Vector3 bodySize = new Vector3(1.9f, 1.45f, 4.9f);
        [Tooltip("Black body panels.")] public Color bodyColor = new Color(0.04f, 0.04f, 0.045f);
        [Tooltip("White door and roof panels.")] public Color panelColor = new Color(0.92f, 0.92f, 0.9f);
        [Tooltip("Window tint.")] public Color glassColor = new Color(0.12f, 0.14f, 0.18f);
        [Tooltip("Red strobe colour.")] public Color redColor = new Color(1f, 0.08f, 0.05f);
        [Tooltip("Blue strobe colour.")] public Color blueColor = new Color(0.1f, 0.3f, 1f);
        [Tooltip("Headlight emissive colour.")] public Color headlightColor = new Color(1f, 0.95f, 0.85f);
        [Tooltip("Strobe pattern frequency (full red/blue cycles per second).")] public float strobeHz = 2.5f;
        [Tooltip("The strobes' Light components run only within this distance of the player (m). The light bar itself flashes at any distance.")] public float lightRangeM = 100f;
        [Tooltip("Point light intensity of the strobes.")] public float lightIntensity = 6f;
        [Tooltip("Point light range of the strobes (m).")] public float lightRangeOfPointLightM = 18f;
        [Tooltip("Emissive intensity of a lit strobe lens.")] public float lensEmissive = 6f;
        [Tooltip("Wheel radius (m).")] public float wheelRadiusM = 0.34f;
        [Tooltip("Smoothing rate of the car's heading during lane changes (1/s).")] public float yawSmoothing = 10f;
        [Tooltip("Build a LODGroup with a coarse two-box body fallback.")] public bool useLod = true;
        [Tooltip("Share of the screen height below which the coarse body is shown.")] [Range(0.01f, 0.5f)] public float lodScreenHeight = 0.08f;
        [Tooltip("Share of the screen height below which the car is not drawn.")] [Range(0.001f, 0.05f)] public float cullScreenHeight = 0.005f;
    }
}
