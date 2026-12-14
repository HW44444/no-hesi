using System;
using System.Collections.Generic;

namespace NoHesi.Core
{
    /// <summary>Per-bike upgrade levels (0 = stock). Serialised as parallel lists for JsonUtility compatibility.</summary>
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
    }

    /// <summary>
    /// Everything persisted between sessions. Plain public fields only (JsonUtility-compatible).
    /// Version is bumped when the schema changes; SaveMigrations upgrades old files.
    /// </summary>
    [Serializable]
    public sealed class SaveData
    {
        public const int CurrentVersion = 1;

        public int version = CurrentVersion;
        public long money = 0;
        public string selectedBikeId = "";
        public List<string> ownedBikeIds = new List<string>();
        public List<BikeUpgradeState> upgrades = new List<BikeUpgradeState>();
        public List<string> ownedGearIds = new List<string>();
        public List<string> equippedGearIds = new List<string>();   // one per GearSlot in enum order; "" = none
        public GameSettingsData settings = new GameSettingsData();
        public PlayerStats stats = new PlayerStats();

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
