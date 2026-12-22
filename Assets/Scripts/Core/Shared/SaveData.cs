using System;
using System.Collections.Generic;

namespace NoHesi.Core
{
    /// <summary>Per-bike upgrade levels (0 = stock), one row per bike in SaveData.upgrades. Plain int fields, one per UpgradeCategory, so JsonUtility and the SaveSerializer can both carry it.</summary>
    [Serializable]
    public sealed class BikeUpgradeState
    {
        public string bikeId = "";
        public int engine;
        public int ecu;
        public int suspension;
        public int brakes;
        public int tires;
        public int handling;

        public int GetLevel(UpgradeCategory c)
        {
            switch (c)
            {
                case UpgradeCategory.Engine: return engine;
                case UpgradeCategory.Ecu: return ecu;
                case UpgradeCategory.Suspension: return suspension;
                case UpgradeCategory.Brakes: return brakes;
                case UpgradeCategory.Tires: return tires;
                case UpgradeCategory.Handling: return handling;
                default: return 0;
            }
        }

        public void SetLevel(UpgradeCategory c, int level)
        {
            switch (c)
            {
                case UpgradeCategory.Engine: engine = level; break;
                case UpgradeCategory.Ecu: ecu = level; break;
                case UpgradeCategory.Suspension: suspension = level; break;
                case UpgradeCategory.Brakes: brakes = level; break;
                case UpgradeCategory.Tires: tires = level; break;
                case UpgradeCategory.Handling: handling = level; break;
            }
        }
    }

    public enum UpgradeCategory { Engine, Ecu, Suspension, Brakes, Tires, Handling }

    public enum GearSlot { Helmet, Jacket, Pants, Gloves, Boots, FullOutfit }

    [Serializable]
    public sealed class PlayerStats
    {
        public int runs;
        public float totalDistanceM;
        public float bestDistanceM;
        public float bestWheelieM;
        public float bestWheelieS;
        public float topSpeedMs;
        public int totalNearMisses;
        public int totalLaneSplits;
        public int totalLoopOuts;
        public int totalCrashes;
        public long totalEarned;
        /// <summary>Appended (design §12.6 "bestMoney"): the largest payout of a single run. Updated by Economy.ApplyRunToSave.</summary>
        public long bestMoney;
        /// <summary>Appended (design §12.6 "bestNearMissCombo"): the longest near-miss / lane-split chain of any run (RunSummary.bestCombo).</summary>
        public int bestNearMissCombo;
    }

    /// <summary>The most recent finished run (design §12.6 "lastRun"); cause is "" until a run has ended.</summary>
    [Serializable]
    public sealed class LastRunData
    {
        public int seed;
        public float distanceM;
        public long money;
        /// <summary>"crash", "caught" or "quit" ("" = no run recorded yet).</summary>
        public string cause = "";

        public bool HasRun => !string.IsNullOrEmpty(cause);

        /// <summary>Save-file spelling of a run end reason.</summary>
        public static string CauseOf(RunEndReason reason)
        {
            switch (reason)
            {
                case RunEndReason.Crashed: return "crash";
                case RunEndReason.Caught: return "caught";
                case RunEndReason.Quit: return "quit";
                default: return "";
            }
        }
    }

    /// <summary>
    /// Everything persisted between sessions. Plain public fields only (JsonUtility-compatible).
    /// Version is bumped when the schema changes; SaveMigrations upgrades old files.
    /// </summary>
    [Serializable]
    public sealed class SaveData
    {
        public const int CurrentVersion = 2;

        public int version = CurrentVersion;
        public long money = 0;
        public string selectedBikeId = "";
        public List<string> ownedBikeIds = new List<string>();
        public List<BikeUpgradeState> upgrades = new List<BikeUpgradeState>();
        public List<string> ownedGearIds = new List<string>();
        public List<string> equippedGearIds = new List<string>();   // one per GearSlot in enum order; "" = none
        public GameSettingsData settings = new GameSettingsData();
        public PlayerStats stats = new PlayerStats();
        /// <summary>Added in v2: seed, distance, payout and cause of the last finished run.</summary>
        public LastRunData lastRun = new LastRunData();

        public BikeUpgradeState GetUpgrades(string bikeId)
        {
            foreach (var u in upgrades) if (u.bikeId == bikeId) return u;
            var n = new BikeUpgradeState { bikeId = bikeId };
            upgrades.Add(n);
            return n;
        }

        public bool OwnsBike(string bikeId) => ownedBikeIds.Contains(bikeId);
        public bool OwnsGear(string gearId) => ownedGearIds.Contains(gearId);

        public string GetEquipped(GearSlot slot)
        {
            int i = (int)slot;
            return i < equippedGearIds.Count ? equippedGearIds[i] : "";
        }

        public void SetEquipped(GearSlot slot, string gearId)
        {
            int i = (int)slot;
            while (equippedGearIds.Count <= i) equippedGearIds.Add("");
            equippedGearIds[i] = gearId ?? "";
        }
    }
}
