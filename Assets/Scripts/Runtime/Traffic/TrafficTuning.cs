using System;
using NoHesi.Core.Traffic;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>Inspector mirror of <see cref="TrafficBrainSettings"/> (every field tooltipped). Converted once at start-up.</summary>
    [Serializable]
    public sealed class BrainTuning
    {
        static readonly TrafficBrainSettings D = new TrafficBrainSettings();

        [Tooltip("IDM jam distance s0: bumper-to-bumper gap kept at standstill (m).")] public float jamDistanceM = D.JamDistanceM;
        [Tooltip("IDM acceleration exponent δ (4 = standard).")] public float idmDelta = D.IdmDelta;
        [Tooltip("Seconds a vehicle signals before it starts moving laterally.")] public float signalTimeS = D.SignalTimeS;
        [Tooltip("A lane change can still be aborted while its raw progress is below this (0..1).")] public float abortBlendMax = D.AbortBlendMax;
        [Tooltip("Target-lane acceptance: gap ahead must be at least this headway at own speed plus s0 (s).")] public float gapAheadHeadwayS = D.GapAheadHeadwayS;
        [Tooltip("Target-lane acceptance: gap behind must be at least this headway at the rear vehicle's speed plus s0 (s).")] public float gapBehindHeadwayS = D.GapBehindHeadwayS;
        [Tooltip("How often a following vehicle evaluates overtaking (s).")] public float overtakeEvalIntervalS = D.OvertakeEvalIntervalS;
        [Tooltip("The leader must be at least this much slower than the desired speed to trigger an overtake (m/s).")] public float overtakeSpeedDeficitMs = D.OvertakeSpeedDeficitMs;
        [Tooltip("Overtaking is only considered when the leader is within this many headways.")] public float overtakeHeadwayFactor = D.OvertakeHeadwayFactor;
        [Tooltip("A candidate lane whose leader is further away than this counts as faster regardless of its speed (m).")] public float farLeaderGapM = D.FarLeaderGapM;
        [Tooltip("Chance per evaluation (× willingness) of returning to the archetype's preferred lane when unobstructed.")] public float returnToPreferredChance = D.ReturnToPreferredChance;
        [Tooltip("Headway scale at difficulty 1 (1.0 at difficulty 0). Lower = tailgating (design §11: 0.6).")] public float headwayScaleAtMax = D.HeadwayScaleAtMax;
        [Tooltip("Lane-change willingness is multiplied by (1 + this × difficulty).")] public float willingnessGainAtMax = D.WillingnessGainAtMax;
        [Tooltip("Merge gap acceptance shrinks to this factor right at the taper.")] public float mergeMinGapFactor = D.MergeMinGapFactor;
        [Tooltip("Desired speed falls to this fraction while a merger waits for a gap at the taper.")] public float mergeSlowdownFactor = D.MergeSlowdownFactor;
        [Tooltip("Within this distance of the taper start the merge is forced (m), unless another vehicle is right beside: then the merger brakes and drops in behind it.")] public float mergeForceDistanceM = D.MergeForceDistanceM;
        [Tooltip("A merger nobody lets in brakes so that it can stop this far past the start of the taper (m), and never runs off the end of its lane.")] public float mergeStopMarginM = D.MergeStopMarginM;
        [Tooltip("How late that merger brakes: 0 = as soon as comfortable braking is needed, 1 = only at emergency braking. Late enough lets the zip merge work first.")] [Range(0f, 1f)] public float mergeStopUrgency = D.MergeStopUrgency;
        [Tooltip("A vehicle whose lane has ended drops back before easing over while another one is beside it, when it is further out than this (m).")] public float laneEndYieldOffsetM = D.LaneEndYieldOffsetM;
        [Tooltip("A lane drop whose taper start is further behind than this has been passed and is ignored (m).")] public float laneDropPassedM = D.LaneDropPassedM;
        [Tooltip("Hazard lights below this speed (m/s): a waiting merger, or a car held up by a stopped obstacle.")] public float hazardSpeedMs = D.HazardSpeedMs;
        [Tooltip("Desired-speed factor when a neighbour signals into the lane just ahead (design: ease off 10 %).")] public float courtesyFactor = D.CourtesyFactor;
        [Tooltip("Driver mistakes per vehicle per minute at difficulty 0.")] public float mistakeRateAtMin = D.MistakeRateAtMin;
        [Tooltip("Driver mistakes per vehicle per minute at difficulty 1 (ease-in ramp).")] public float mistakeRateAtMax = D.MistakeRateAtMax;
        [Tooltip("Minimum seconds between two mistakes of the same vehicle.")] public float mistakeCooldownS = D.MistakeCooldownS;
        [Tooltip("Brake-check duration (s).")] public float brakeCheckS = D.BrakeCheckS;
        [Tooltip("Brake-check deceleration (m/s²).")] public float brakeCheckDecelMs2 = D.BrakeCheckDecelMs2;
        [Tooltip("Drift mistake ramp in/out time (s).")] public float driftRampS = D.DriftRampS;
        [Tooltip("Drift mistake hold time at full offset (s).")] public float driftHoldS = D.DriftHoldS;
        [Tooltip("How far the drifting vehicle's body reaches into the neighbouring lane (m). Design §9.3: 0.4.")] public float driftIntrusionM = D.DriftIntrusionM;
        [Tooltip("A drift only goes toward a neighbouring lane whose nearest vehicles are at least this far away (m).")] public float driftClearGapM = D.DriftClearGapM;
        [Tooltip("Sudden slow-down duration (s).")] public float suddenSlowS = D.SuddenSlowS;
        [Tooltip("Sudden slow-down speed factor.")] public float suddenSlowFactor = D.SuddenSlowFactor;
        [Tooltip("Signal time of a late-signal mistake (s).")] public float lateSignalTimeS = D.LateSignalTimeS;
        [Tooltip("Gap acceptance factor of reckless (late / unsignalled) lane changes.")] public float recklessGapFactor = D.RecklessGapFactor;
        [Tooltip("Brake lights come on below this acceleration (m/s²).")] public float brakeLightThresholdMs2 = D.BrakeLightThresholdMs2;
        [Tooltip("Startle (design §9.3): chance that a driver the player buzzes (NearMissDetector startle gap / relative speed) taps the brake.")] [Range(0f, 1f)] public float startleChance = D.StartleChance;
        [Tooltip("Duration of the startle brake tap (s). Design: 0.2.")] public float startleBrakeS = D.StartleBrakeS;
        [Tooltip("Deceleration of the startle brake tap (m/s²). Design: 3.")] public float startleDecelMs2 = D.StartleDecelMs2;
        [Tooltip("One startle roll per pass: a vehicle cannot be startled again for this long (s).")] public float startleCooldownS = D.StartleCooldownS;
        [Tooltip("A leader slower than this is a stopped obstacle (crash debris, stalled car): braking for it is the Brake state (m/s).")] public float obstacleSpeedMs = D.ObstacleSpeedMs;
        [Tooltip("Lane splitting (motorcycles): chance per overtake evaluation of riding the lane line when held up.")] [Range(0f, 1f)] public float laneSplitChance = D.LaneSplitChance;
        [Tooltip("Longest time a motorcycle rides the lane line before drifting back (s).")] public float laneSplitHoldS = D.LaneSplitHoldS;
        [Tooltip("Ramp in / out time of the lane-split offset (s).")] public float laneSplitRampS = D.LaneSplitRampS;
        [Tooltip("Lane-split offset as a fraction of the lane width (0.5 = on the line).")] public float laneSplitLaneFraction = D.LaneSplitLaneFraction;
        [Tooltip("A splitting motorcycle filters past the vehicles beside it at most this much faster than the slowest of them (m/s).")] public float laneSplitSpeedAdvantageMs = D.LaneSplitSpeedAdvantageMs;
        [Tooltip("Vehicles beside the lane line set the filtering speed when they are closer ahead than this (m).")] public float laneSplitLookaheadM = D.LaneSplitLookaheadM;
        [Tooltip("Steepest path sideways: metres across per metre driven. A slow vehicle changes lane slowly, a standing one not at all.")] [Range(0.05f, 0.6f)] public float maxLateralSlope = D.MaxLateralSlope;
        [Tooltip("Below this speed no voluntary lane change starts unless there is room ahead to steer out (m/s).")] public float minLaneChangeSpeedMs = D.MinLaneChangeSpeedMs;
        [Tooltip("Room needed to steer out from behind a stopped obstacle (m, bumper to bumper).")] public float pullOutRoomM = D.PullOutRoomM;
        [Tooltip("Reaction time of a driver with a police siren behind in the same lane (s; each driver takes between this and twice this), who then moves to a lane with a safe gap. 0 = civilians ignore sirens.")] [Min(0f)] public float sirenReactionS = D.SirenReactionS;

        public TrafficBrainSettings ToSettings() => new TrafficBrainSettings
        {
            JamDistanceM = jamDistanceM, IdmDelta = idmDelta, SignalTimeS = signalTimeS, AbortBlendMax = abortBlendMax,
            GapAheadHeadwayS = gapAheadHeadwayS, GapBehindHeadwayS = gapBehindHeadwayS, OvertakeEvalIntervalS = overtakeEvalIntervalS,
            OvertakeSpeedDeficitMs = overtakeSpeedDeficitMs, OvertakeHeadwayFactor = overtakeHeadwayFactor, FarLeaderGapM = farLeaderGapM,
            ReturnToPreferredChance = returnToPreferredChance, HeadwayScaleAtMax = headwayScaleAtMax, WillingnessGainAtMax = willingnessGainAtMax,
            MergeMinGapFactor = mergeMinGapFactor, MergeSlowdownFactor = mergeSlowdownFactor, MergeForceDistanceM = mergeForceDistanceM, MergeStopMarginM = mergeStopMarginM, MergeStopUrgency = mergeStopUrgency, LaneEndYieldOffsetM = laneEndYieldOffsetM,
            LaneDropPassedM = laneDropPassedM, HazardSpeedMs = hazardSpeedMs,
            CourtesyFactor = courtesyFactor, MistakeRateAtMin = mistakeRateAtMin, MistakeRateAtMax = mistakeRateAtMax, MistakeCooldownS = mistakeCooldownS,
            BrakeCheckS = brakeCheckS, BrakeCheckDecelMs2 = brakeCheckDecelMs2, DriftRampS = driftRampS, DriftHoldS = driftHoldS,
            DriftIntrusionM = driftIntrusionM, DriftClearGapM = driftClearGapM, SuddenSlowS = suddenSlowS, SuddenSlowFactor = suddenSlowFactor,
            LateSignalTimeS = lateSignalTimeS, RecklessGapFactor = recklessGapFactor, BrakeLightThresholdMs2 = brakeLightThresholdMs2,
            StartleChance = startleChance, StartleBrakeS = startleBrakeS, StartleDecelMs2 = startleDecelMs2, StartleCooldownS = startleCooldownS,
            ObstacleSpeedMs = obstacleSpeedMs, LaneSplitChance = laneSplitChance, LaneSplitHoldS = laneSplitHoldS, LaneSplitRampS = laneSplitRampS,
            LaneSplitLaneFraction = laneSplitLaneFraction, LaneSplitSpeedAdvantageMs = laneSplitSpeedAdvantageMs, LaneSplitLookaheadM = laneSplitLookaheadM,
            MaxLateralSlope = maxLateralSlope, MinLaneChangeSpeedMs = minLaneChangeSpeedMs, PullOutRoomM = pullOutRoomM, SirenReactionS = sirenReactionS
        };
    }

    /// <summary>Inspector mirror of <see cref="SpawnPolicySettings"/>.</summary>
    [Serializable]
    public sealed class SpawnTuning
    {
        static readonly SpawnPolicySettings D = new SpawnPolicySettings();

        [Tooltip("Vehicles per km per lane at difficulty 0 (design §11: 6).")] public float densityAtMin = D.DensityAtMin;
        [Tooltip("Vehicles per km per lane at difficulty 1 (design §11: 16).")] public float densityAtMax = D.DensityAtMax;
        [Tooltip("Cruise speed σ as a fraction of the archetype mean at difficulty 0.")] public float speedVariationAtMin = D.SpeedVariationAtMin;
        [Tooltip("Cruise speed σ as a fraction of the archetype mean at difficulty 1.")] public float speedVariationAtMax = D.SpeedVariationAtMax;
        [Tooltip("First fill only (run start, teleport): nearest distance ahead of the player at which vehicles spawn (m).")] public float spawnAheadMinM = D.SpawnAheadMinM;
        [Tooltip("After the first fill no vehicle appears closer ahead than this (m). The density target holds for the road up to here.")] public float spawnAheadMaxM = D.SpawnAheadMaxM;
        [Tooltip("Replacements enter between that distance and this far before the despawn limit ahead (m).")] public float spawnEdgeMarginM = D.SpawnEdgeMarginM;
        [Tooltip("Nearest distance behind the player at which vehicles spawn (m).")] public float spawnBehindMinM = D.SpawnBehindMinM;
        [Tooltip("Furthest distance behind the player at which vehicles spawn (m).")] public float spawnBehindMaxM = D.SpawnBehindMaxM;
        [Tooltip("Share of the spawn attempts placed behind the player while both sides are below their targets (vehicles faster than the player, catching up).")] public float spawnBehindShare = D.SpawnBehindShare;
        [Tooltip("Vehicles further behind the player than this are pooled (design §9.7: 250 m).")] public float despawnBehindM = D.DespawnBehindM;
        [Tooltip("Vehicles further ahead of the player than this are pooled (m).")] public float despawnAheadM = D.DespawnAheadM;
        [Tooltip("Minimum time headway between a new vehicle and its lane neighbours (s).")] public float minSpawnHeadwayS = D.MinSpawnHeadwayS;
        [Tooltip("Absolute minimum bumper-to-bumper gap for a spawn (m).")] public float minSpawnGapM = D.MinSpawnGapM;
        [Tooltip("A new vehicle without room to brake for its leader starts at most this much faster than the leader (m/s).")] public float spawnSpeedMarginMs = D.SpawnSpeedMarginMs;
        [Tooltip("…but not below this fraction of its cruise speed: then it spawns somewhere else.")] [Range(0f, 1f)] public float minSpawnSpeedFraction = D.MinSpawnSpeedFraction;
        [Tooltip("No spawns within this distance of the player (m).")] public float playerExclusionM = D.PlayerExclusionM;
        [Tooltip("Fraction of the target population spawned in the oncoming carriageway.")] public float oncomingShare = D.OncomingShare;
        [Tooltip("Oncoming vehicles appear this far ahead of the player (m).")] public float oncomingSpawnAheadM = D.OncomingSpawnAheadM;
        [Tooltip("Oncoming vehicles are pooled this far behind the player (m).")] public float oncomingDespawnBehindM = D.OncomingDespawnBehindM;
        [Tooltip("The Gaussian speed draw is clamped to ± this many σ.")] public float speedClampSigma = D.SpeedClampSigma;

        public SpawnPolicySettings ToSettings() => new SpawnPolicySettings
        {
            DensityAtMin = densityAtMin, DensityAtMax = densityAtMax, SpeedVariationAtMin = speedVariationAtMin, SpeedVariationAtMax = speedVariationAtMax,
            SpawnAheadMinM = spawnAheadMinM, SpawnAheadMaxM = spawnAheadMaxM, SpawnEdgeMarginM = spawnEdgeMarginM, SpawnBehindMinM = spawnBehindMinM, SpawnBehindMaxM = spawnBehindMaxM,
            SpawnBehindShare = spawnBehindShare, DespawnBehindM = despawnBehindM, DespawnAheadM = despawnAheadM, MinSpawnHeadwayS = minSpawnHeadwayS,
            MinSpawnGapM = minSpawnGapM, SpawnSpeedMarginMs = spawnSpeedMarginMs, MinSpawnSpeedFraction = minSpawnSpeedFraction, PlayerExclusionM = playerExclusionM, OncomingShare = oncomingShare, OncomingSpawnAheadM = oncomingSpawnAheadM,
            OncomingDespawnBehindM = oncomingDespawnBehindM, SpeedClampSigma = speedClampSigma
        };
    }

    /// <summary>Inspector mirror of <see cref="ProximitySettings"/>.</summary>
    [Serializable]
    public sealed class ProximityTuning
    {
        static readonly ProximitySettings D = new ProximitySettings();

        [Tooltip("Width of the player's bike used by the box tests (m).")] public float bikeWidthM = D.BikeWidthM;
        [Tooltip("A pass counts as a near miss when the smallest lateral gap was below this (m).")] public float nearMissMaxGapM = D.NearMissMaxGapM;
        [Tooltip("…and the closing speed exceeded this (m/s).")] public float nearMissMinClosingMs = D.NearMissMinClosingMs;
        [Tooltip("Gap below which a near miss is tier 2 (m).")] public float nearMissTightGapM = D.NearMissTightGapM;
        [Tooltip("Gap below which a near miss is tier 3 (m).")] public float nearMissInsaneGapM = D.NearMissInsaneGapM;
        [Tooltip("Closing speed above which the tier is bumped by one (m/s).")] public float nearMissFastClosingMs = D.NearMissFastClosingMs;
        [Tooltip("Seconds before the same vehicle can pay a near miss again.")] public float nearMissCooldownS = D.NearMissCooldownS;
        [Tooltip("An encounter without updates for this long is dropped (s).")] public float encounterStaleS = D.EncounterStaleS;
        [Tooltip("Both lateral gaps must be below this for a lane split (m).")] public float laneSplitMaxGapM = D.LaneSplitMaxGapM;
        [Tooltip("Minimum travel between the two vehicles for a lane split (m).")] public float laneSplitMinTravelM = D.LaneSplitMinTravelM;
        [Tooltip("The two vehicles must overlap lengthwise by at least this much to form a gap to split (m). Design §9.5: 1.")] public float laneSplitMinOverlapM = D.LaneSplitMinOverlapM;
        [Tooltip("The bike must be at least this much faster than the slower vehicle (m/s; design: 30 km/h).")] public float laneSplitMinSpeedAdvantageMs = D.LaneSplitMinSpeedAdvantageMs;
        [Tooltip("Seconds before the same pair of vehicles can pay a lane split again.")] public float laneSplitCooldownS = D.LaneSplitCooldownS;

        public ProximitySettings ToSettings() => new ProximitySettings
        {
            BikeWidthM = bikeWidthM, NearMissMaxGapM = nearMissMaxGapM, NearMissMinClosingMs = nearMissMinClosingMs, NearMissTightGapM = nearMissTightGapM,
            NearMissInsaneGapM = nearMissInsaneGapM, NearMissFastClosingMs = nearMissFastClosingMs, NearMissCooldownS = nearMissCooldownS,
            EncounterStaleS = encounterStaleS, LaneSplitMaxGapM = laneSplitMaxGapM, LaneSplitMinTravelM = laneSplitMinTravelM,
            LaneSplitMinSpeedAdvantageMs = laneSplitMinSpeedAdvantageMs, LaneSplitCooldownS = laneSplitCooldownS,
            LaneSplitMinOverlapM = laneSplitMinOverlapM
        };
    }
}
