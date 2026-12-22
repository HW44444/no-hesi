using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Progression
{
    /// <summary>
    /// Inspector mirror of the Core <see cref="EconomySettings"/> (design §9.5, §9.6, §12.1), on the <see cref="SaveSystem"/>.
    /// Wheelie money is not here: the wheelie system prices its own events with its "scoring" group.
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
            NearMissBase = nearMissBase, NearMissSpeedStartKmh = nearMissSpeedStartKmh, NearMissSpeedPerKmh = nearMissSpeedPerKmh,
            NearMissOuterGapM = nearMissOuterGapM, NearMissInnerGapM = nearMissInnerGapM, NearMissProximityMax = nearMissProximityMax, NearMissWheelieBonus = nearMissWheelieBonus,
            LaneSplitBase = laneSplitBase, LaneSplitTightBonus = laneSplitTightBonus, LaneSplitMaxClearanceM = laneSplitMaxClearanceM, LaneSplitBikeWidthM = laneSplitBikeWidthM,
            ComboWindowS = comboWindowS, ComboStepGain = comboStepGain, ComboMaxMultiplier = comboMaxMultiplier,
        };
    }
}
