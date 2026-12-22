using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Progression
{
    /// <summary>
    /// Inspector mirror of the Core <see cref="EconomySettings"/> (design §9.5, §9.6, §12.1), on the <see cref="SaveSystem"/>.
    /// It prices every event of the game: the wheelie system, the traffic detectors and the run summary all ask this economy.
    /// </summary>
    [Serializable]
    public sealed class EconomyTuning
    {
        static readonly EconomySettings D = new EconomySettings();

        [Header("Distance")]
        [Tooltip("Money per kilometre before the speed bonus.")] public float distanceMoneyPerKm = D.DistanceMoneyPerKm;
        [Tooltip("Extra share of the distance money at speedBonusStartKmh + speedBonusRangeKmh average speed (0.5 = +50 %).")] public float speedBonusMax = D.SpeedBonusMax;
        [Tooltip("Average speed (km/h) from which the speed bonus grows.")] public float speedBonusStartKmh = D.SpeedBonusStartKmh;
        [Tooltip("Speed range (km/h) over which the speed bonus reaches its maximum.")] public float speedBonusRangeKmh = D.SpeedBonusRangeKmh;

        [Header("Milestones")]
        [Tooltip("Run distances (km, ascending) that pay a bonus once per run.")] public float[] milestoneKm = (float[])D.MilestoneKm.Clone();
        [Tooltip("Bonus of each milestone, in the order of milestoneKm.")] public long[] milestoneMoney = (long[])D.MilestoneMoney.Clone();

        [Header("Wheelies")]
        [Tooltip("Money per metre of wheelie before the factors.")] public float wheelieMoneyPerMeter = D.WheelieMoneyPerMeter;
        [Tooltip("Angle factor at the balance point (1 at wheelieAngleStartDeg).")] public float wheelieAngleFactorMax = D.WheelieAngleFactorMax;
        [Tooltip("Average angle (deg) from which the angle factor starts rising.")] public float wheelieAngleStartDeg = D.WheelieAngleStartDeg;
        [Tooltip("Speed factor at wheelieSpeedStartKmh + wheelieSpeedRangeKmh.")] public float wheelieSpeedFactorMax = D.WheelieSpeedFactorMax;
        [Tooltip("Average speed (km/h) from which the speed factor starts rising.")] public float wheelieSpeedStartKmh = D.WheelieSpeedStartKmh;
        [Tooltip("Speed range (km/h) over which the speed factor rises to its maximum.")] public float wheelieSpeedRangeKmh = D.WheelieSpeedRangeKmh;
        [Tooltip("Seconds per block of the duration bonus.")] public float wheelieDurationBlockS = D.WheelieDurationBlockS;
        [Tooltip("Money per full block.")] public long wheelieDurationBonusPerBlock = D.WheelieDurationBonusPerBlock;
        [Tooltip("Cap on the duration bonus.")] public long wheelieDurationBonusMax = D.WheelieDurationBonusMax;
        [Tooltip("Landing quality at or below which the landing is a slam. The wheelie system's tracker puts a slam at 0.25, so leave this alone and tune its landingSlamRateDegS instead.")] [Range(0f, 1f)] public float wheelieSlamLandingQuality = D.WheelieSlamLandingQuality;
        [Tooltip("Payout multiplier for a slam landing.")] [Range(0f, 1f)] public float wheelieSlamPayoutScale = D.WheelieSlamPayoutScale;
        [Tooltip("Balance point (deg) assumed when a wheelie result carries none.")] public float wheelieDefaultBalancePointDeg = D.WheelieDefaultBalancePointDeg;
        [Tooltip("Average angle assumed as a fraction of the maximum when a wheelie result carries no average.")] [Range(0f, 1f)] public float wheelieAverageFromMaxFraction = D.WheelieAverageFromMaxFraction;

        [Header("Near misses")]
        [Tooltip("Money for a near miss at the outer gap and nearMissSpeedStartKmh relative speed.")] public float nearMissBase = D.NearMissBase;
        [Tooltip("Relative speed (km/h) from which a near miss pays more.")] public float nearMissSpeedStartKmh = D.NearMissSpeedStartKmh;
        [Tooltip("Extra share per km/h of relative speed above that (0.01 = +1 % per km/h).")] public float nearMissSpeedPerKmh = D.NearMissSpeedPerKmh;
        [Tooltip("Gap (m) at which the proximity factor is 1.")] public float nearMissOuterGapM = D.NearMissOuterGapM;
        [Tooltip("Gap (m) at which the proximity factor reaches its maximum.")] public float nearMissInnerGapM = D.NearMissInnerGapM;
        [Tooltip("Proximity factor at the inner gap.")] public float nearMissProximityMax = D.NearMissProximityMax;
        [Tooltip("Flat bonus for a near miss during a wheelie.")] public long nearMissWheelieBonus = D.NearMissWheelieBonus;

        [Header("Lane splits")]
        [Tooltip("Money for a lane split at the widest gap that counts.")] public float laneSplitBase = D.LaneSplitBase;
        [Tooltip("Extra money at zero clearance.")] public float laneSplitTightBonus = D.LaneSplitTightBonus;
        [Tooltip("Clearance (m) at which the tight bonus has faded to nothing.")] public float laneSplitMaxClearanceM = D.LaneSplitMaxClearanceM;
        [Tooltip("Bike width (m) subtracted from the gap between the two vehicles to get the clearance.")] public float laneSplitBikeWidthM = D.LaneSplitBikeWidthM;

        [Header("Combo")]
        [Tooltip("Longest pause (s) between two near misses or lane splits of one chain.")] public float comboWindowS = D.ComboWindowS;
        [Tooltip("Multiplier added per trick of a chain.")] public float comboStepGain = D.ComboStepGain;
        [Tooltip("Largest combo multiplier.")] public float comboMaxMultiplier = D.ComboMaxMultiplier;

        public EconomySettings ToSettings() => new EconomySettings
        {
            DistanceMoneyPerKm = distanceMoneyPerKm, SpeedBonusMax = speedBonusMax, SpeedBonusStartKmh = speedBonusStartKmh, SpeedBonusRangeKmh = speedBonusRangeKmh,
            MilestoneKm = milestoneKm ?? Array.Empty<float>(), MilestoneMoney = milestoneMoney ?? Array.Empty<long>(),
            WheelieMoneyPerMeter = wheelieMoneyPerMeter, WheelieAngleFactorMax = wheelieAngleFactorMax, WheelieAngleStartDeg = wheelieAngleStartDeg,
            WheelieSpeedFactorMax = wheelieSpeedFactorMax, WheelieSpeedStartKmh = wheelieSpeedStartKmh, WheelieSpeedRangeKmh = wheelieSpeedRangeKmh,
            WheelieDurationBlockS = wheelieDurationBlockS, WheelieDurationBonusPerBlock = wheelieDurationBonusPerBlock, WheelieDurationBonusMax = wheelieDurationBonusMax,
            WheelieSlamLandingQuality = wheelieSlamLandingQuality, WheelieSlamPayoutScale = wheelieSlamPayoutScale,
            WheelieDefaultBalancePointDeg = wheelieDefaultBalancePointDeg, WheelieAverageFromMaxFraction = wheelieAverageFromMaxFraction,
            NearMissBase = nearMissBase, NearMissSpeedStartKmh = nearMissSpeedStartKmh, NearMissSpeedPerKmh = nearMissSpeedPerKmh,
            NearMissOuterGapM = nearMissOuterGapM, NearMissInnerGapM = nearMissInnerGapM, NearMissProximityMax = nearMissProximityMax, NearMissWheelieBonus = nearMissWheelieBonus,
            LaneSplitBase = laneSplitBase, LaneSplitTightBonus = laneSplitTightBonus, LaneSplitMaxClearanceM = laneSplitMaxClearanceM, LaneSplitBikeWidthM = laneSplitBikeWidthM,
            ComboWindowS = comboWindowS, ComboStepGain = comboStepGain, ComboMaxMultiplier = comboMaxMultiplier,
        };
    }
}
