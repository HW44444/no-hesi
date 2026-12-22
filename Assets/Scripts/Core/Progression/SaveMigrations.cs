namespace NoHesi.Core
{
    /// <summary>
    /// Version migration for loaded saves. Each step upgrades exactly one version; <see cref="Upgrade"/>
    /// runs them in order until <see cref="SaveData.CurrentVersion"/> is reached and finally repairs the
    /// document with <see cref="Economy.EnsureValid"/>. A file from a newer build has already lost
    /// everything this build does not know by the time it gets here, so it is marked with this build's version: the
    /// newer build then migrates it properly instead of trusting it as complete (<see cref="SaveFileStore"/> keeps
    /// the original file aside).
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
                    case 1: UpgradeV1ToV2(data); break;
                    default: data.version = SaveData.CurrentVersion; break;
                }
                steps++;
            }
            data.version = SaveData.CurrentVersion;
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

        /// <summary>
        /// v1 → v2: the settings gained the assists (automatic gearbox, ABS, stability), the environment /
        /// effects / UI volumes, rain quality, resolution and the binding tables, and the save gained
        /// lastRun. A v1 file simply lacks those members, so the reader has already left them at their
        /// defaults; this step only guarantees the new containers exist.
        /// </summary>
        static void UpgradeV1ToV2(SaveData d)
        {
            if (d.settings == null) d.settings = new GameSettingsData();
            if (d.settings.bindings == null) d.settings.bindings = new System.Collections.Generic.List<BindingOverride>();
            if (d.settings.gamepadBindings == null) d.settings.gamepadBindings = new System.Collections.Generic.List<BindingOverride>();
            if (d.lastRun == null) d.lastRun = new LastRunData();
            d.version = 2;
        }
    }
}
