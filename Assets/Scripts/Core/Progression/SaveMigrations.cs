namespace NoHesi.Core
{
    /// <summary>
    /// Version migration for loaded saves. Each step upgrades exactly one version; <see cref="Upgrade"/>
    /// runs them in order until <see cref="SaveData.CurrentVersion"/> is reached and finally repairs the
    /// document with <see cref="Economy.EnsureValid"/>. A file from a newer build is left alone apart
    /// from the repair pass (its version is kept so the newer build can still read it back).
    /// </summary>
    public static class SaveMigrations
    {
        /// <summary>Lowest version the game can still read.</summary>
        public const int OldestSupportedVersion = 0;

        /// <summary>Upgrades <paramref name="data"/> in place. Returns the number of migration steps applied.</summary>
        public static int Upgrade(SaveData data)
        {
            if (data == null) return 0;
            int steps = 0;
            if (data.version < OldestSupportedVersion) data.version = OldestSupportedVersion;
            while (data.version < SaveData.CurrentVersion)
            {
                switch (data.version)
                {
                    case 0: UpgradeV0ToV1(data); break;
                    default: data.version = SaveData.CurrentVersion; break;
                }
                steps++;
            }
            Economy.EnsureValid(data);
            return steps;
        }

        /// <summary>
        /// v0 (no version member; pre-release format) → v1: stats were per-run counters without the
        /// lifetime earned total, equipped gear could be missing entirely and the starter bike was not
        /// guaranteed. The repair pass seeds everything that is missing; here we only fix the semantics
        /// that changed: totalEarned is back-filled from the wallet when absent.
        /// </summary>
        static void UpgradeV0ToV1(SaveData d)
        {
            if (d.stats == null) d.stats = new PlayerStats();
            if (d.stats.totalEarned <= 0 && d.money > 0) d.stats.totalEarned = d.money;
            if (d.ownedBikeIds == null) d.ownedBikeIds = new System.Collections.Generic.List<string>();
            if (d.equippedGearIds == null) d.equippedGearIds = new System.Collections.Generic.List<string>();
            d.version = 1;
        }
    }
}
