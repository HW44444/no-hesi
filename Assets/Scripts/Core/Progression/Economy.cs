using System;
using System.Collections.Generic;

namespace NoHesi.Core
{
    /// <summary>Outcome of a shop action on a <see cref="SaveData"/>.</summary>
    public enum PurchaseResult
    {
        Success,
        InvalidId,
        AlreadyOwned,
        NotOwned,
        InsufficientFunds,
        MaxLevel,
        WrongSlot,
    }

    /// <summary>Money formulas of design.md §12.1, §7.9, §9.5 and §9.6. Defaults are the design values.</summary>
    [Serializable]
    public sealed class EconomySettings
    {
        // Distance
        public float DistanceMoneyPerKm = 100f;
        public float SpeedBonusMax = 0.5f;
        public float SpeedBonusStartKmh = 120f;
        public float SpeedBonusRangeKmh = 120f;

        // Milestones (cumulative; parallel arrays)
        public float[] MilestoneKm = { 5f, 10f, 20f, 40f };
        public long[] MilestoneMoney = { 200, 500, 1000, 2500 };

        // Wheelies
        public float WheelieMoneyPerMeter = 2f;
        public float WheelieAngleFactorMax = 2f;
        public float WheelieAngleStartDeg = 15f;
        public float WheelieSpeedFactorMax = 1.5f;
        public float WheelieSpeedStartKmh = 60f;
        public float WheelieSpeedRangeKmh = 140f;
        public float WheelieDurationBlockS = 5f;
        public long WheelieDurationBonusPerBlock = 50;
        public long WheelieDurationBonusMax = 400;
        /// <summary>Landing quality at or below which the landing counts as a slam and the wheelie pays half.</summary>
        public float WheelieSlamLandingQuality = 0.25f;
        public float WheelieSlamPayoutScale = 0.5f;
        /// <summary>Balance point assumed when the result does not carry one.</summary>
        public float WheelieDefaultBalancePointDeg = 47f;
        /// <summary>Average angle assumed as a fraction of the max angle when the result carries no average.</summary>
        public float WheelieAverageFromMaxFraction = 0.75f;

        // Near misses
        public float NearMissBase = 25f;
        public float NearMissSpeedStartKmh = 40f;
        public float NearMissSpeedPerKmh = 1f / 100f;
        public float NearMissOuterGapM = 0.6f;
        public float NearMissInnerGapM = 0.15f;
        public float NearMissProximityMax = 2f;
        public long NearMissWheelieBonus = 40;

        // Lane splits
        public float LaneSplitBase = 10f;
        public float LaneSplitTightBonus = 15f;
        public float LaneSplitMaxClearanceM = 1.4f;
        /// <summary>Bike width subtracted from the reported vehicle gap to get the clearance.</summary>
        public float LaneSplitBikeWidthM = 0.8f;

        // Combo chain shared by near misses and lane splits
        /// <summary>Longest pause (s) between two tricks of a chain.</summary>
        public float ComboWindowS = 2f;
        /// <summary>Multiplier added per trick of a chain, and its cap.</summary>
        public float ComboStepGain = 0.1f;
        public float ComboMaxMultiplier = 2f;
    }

    /// <summary>Every factor that went into a wheelie's money (<see cref="Economy.PriceWheelie"/>), for toasts and tests.</summary>
    public struct WheelieBreakdown
    {
        public bool LoopedOut;
        /// <summary>Ended by a crash that was not a loop-out: nothing is paid.</summary>
        public bool Crashed;
        public float AngleFactor;
        public float SpeedFactor;
        public long DurationBonus;
        public float LandingScale;
        /// <summary>The caller's payout scale (the wheelie assist's 60 %, design §7.8).</summary>
        public float AssistScale;
        /// <summary>distance · rate · angle · speed, before scaling.</summary>
        public double DistanceMoney;
        public long Total;
    }

    /// <summary>
    /// Money, rewards, run summaries and shop transactions. Pure logic: every method either returns a
    /// number or mutates the <see cref="SaveData"/> it is handed and reports a <see cref="PurchaseResult"/>.
    /// Runtime owners (RunDirector, SaveSystem, ShopService) hold the state and call in.
    /// </summary>
    public sealed class Economy
    {
        static Economy active = new Economy(new EconomySettings());

        /// <summary>
        /// The economy in force, used by everything that prices an event without being handed one (the traffic detectors,
        /// the combo chains, the accounting fallbacks). The SaveSystem installs the one built from its Inspector settings.
        /// Never null; assigning null restores the design defaults.
        /// </summary>
        public static Economy Default
        {
            get => active;
            set => active = value ?? new Economy(new EconomySettings());
        }

        readonly EconomySettings s;
        readonly List<GearItem> slotScratch = new List<GearItem>(8);

        public Economy(EconomySettings settings) { s = settings ?? new EconomySettings(); }

        public EconomySettings Settings => s;

        // ------------------------------------------------------------------ distance & milestones

        /// <summary>speedBonus = 1 + max · clamp((avg − start) / range, 0, 1).</summary>
        public float SpeedBonus(float averageSpeedMs)
        {
            float kmh = Units.MsToKmh(averageSpeedMs);
            return 1f + s.SpeedBonusMax * MathUtil.Clamp01((kmh - s.SpeedBonusStartKmh) / MathUtil.Max(1f, s.SpeedBonusRangeKmh));
        }

        /// <summary>distanceMoney = 100 · km · speedBonus, rounded to whole units.</summary>
        public long DistanceMoney(float distanceM, float averageSpeedMs)
        {
            double raw = s.DistanceMoneyPerKm * (double)Units.MetersToKm(MathUtil.Max(0f, distanceM)) * SpeedBonus(averageSpeedMs);
            return RoundMoney(raw);
        }

        /// <summary>Cumulative milestone money earned by <paramref name="distanceM"/>.</summary>
        public long MilestoneMoney(float distanceM)
        {
            float km = Units.MetersToKm(distanceM);
            long sum = 0;
            int n = Math.Min(s.MilestoneKm.Length, s.MilestoneMoney.Length);
            for (int i = 0; i < n; i++) if (km >= s.MilestoneKm[i]) sum += s.MilestoneMoney[i];
            return sum;
        }

        /// <summary>Next milestone not yet reached; false when all are done.</summary>
        public bool NextMilestone(float distanceM, out float atKm, out long reward)
        {
            float km = Units.MetersToKm(distanceM);
            int n = Math.Min(s.MilestoneKm.Length, s.MilestoneMoney.Length);
            for (int i = 0; i < n; i++)
            {
                if (km < s.MilestoneKm[i]) { atKm = s.MilestoneKm[i]; reward = s.MilestoneMoney[i]; return true; }
            }
            atKm = 0f; reward = 0; return false;
        }

        // ------------------------------------------------------------------ wheelies

        public float WheelieAngleFactor(float averageAngleDeg, float balancePointDeg)
        {
            float span = MathUtil.Max(1f, balancePointDeg - s.WheelieAngleStartDeg);
            return MathUtil.Lerp(1f, s.WheelieAngleFactorMax, (averageAngleDeg - s.WheelieAngleStartDeg) / span);
        }

        public float WheelieSpeedFactor(float averageSpeedMs)
        {
            float kmh = Units.MsToKmh(averageSpeedMs);
            return MathUtil.Lerp(1f, s.WheelieSpeedFactorMax, (kmh - s.WheelieSpeedStartKmh) / MathUtil.Max(1f, s.WheelieSpeedRangeKmh));
        }

        public long WheelieDurationBonus(float durationS)
        {
            if (s.WheelieDurationBlockS <= 0f) return 0;
            long blocks = (long)MathUtil.Floor(MathUtil.Max(0f, durationS) / s.WheelieDurationBlockS);
            return Math.Min(s.WheelieDurationBonusMax, blocks * s.WheelieDurationBonusPerBlock);
        }

        /// <summary>A landed wheelie whose touchdown was a slam. Loop-outs and crashes were never landed and are not slams.</summary>
        public bool IsSlam(in WheelieResult w) => !w.LoopedOut && !w.Crashed && w.LandingQuality <= s.WheelieSlamLandingQuality;

        /// <summary>
        /// The one wheelie price of the game (design §7.9): distance · 2 · angleFactor · speedFactor + durationBonus. A
        /// loop-out forfeits it, and so does a wheelie ended by any other crash (it was never landed); a slam landing halves
        /// it; 'payoutScale' is the caller's own factor (the wheelie assist pays 60 %, §7.8). Missing averages fall back to the
        /// max angle and a neutral speed factor.
        /// </summary>
        public WheelieBreakdown PriceWheelie(in WheelieResult w, float payoutScale = 1f)
        {
            var b = new WheelieBreakdown { LoopedOut = w.LoopedOut, Crashed = w.Crashed, LandingScale = 1f, AssistScale = 1f };
            if (w.LoopedOut || w.Crashed) return b;
            float avgAngle = w.AverageAngleDeg > 0f ? w.AverageAngleDeg : w.MaxAngleDeg * s.WheelieAverageFromMaxFraction;
            float balance = w.BalancePointDeg > 0f ? w.BalancePointDeg : s.WheelieDefaultBalancePointDeg;
            b.AngleFactor = WheelieAngleFactor(avgAngle, balance);
            b.SpeedFactor = w.AverageSpeedMs > 0f ? WheelieSpeedFactor(w.AverageSpeedMs) : 1f;
            b.DurationBonus = WheelieDurationBonus(w.DurationS);
            b.DistanceMoney = MathUtil.Max(0f, w.DistanceM) * (double)s.WheelieMoneyPerMeter * b.AngleFactor * b.SpeedFactor;
            if (IsSlam(w)) b.LandingScale = MathUtil.Clamp01(s.WheelieSlamPayoutScale);
            b.AssistScale = MathUtil.Clamp01(payoutScale);
            b.Total = RoundMoney((b.DistanceMoney + b.DurationBonus) * b.LandingScale * b.AssistScale);
            return b;
        }

        /// <summary>Money of a wheelie at the full payout (see <see cref="PriceWheelie"/>).</summary>
        public long Reward(in WheelieResult w) => PriceWheelie(in w).Total;

        // ------------------------------------------------------------------ near misses & lane splits

        /// <summary>1.0 at the outer gap rising to the max at the inner gap.</summary>
        public float NearMissProximityFactor(float gapM)
        {
            float t = MathUtil.InverseLerp(s.NearMissOuterGapM, s.NearMissInnerGapM, gapM);
            return MathUtil.Lerp(1f, s.NearMissProximityMax, t);
        }

        /// <summary>25 · (1 + (relSpeed − 40) / 100) · proximity · combo (+ $40 if during a wheelie).</summary>
        public long Reward(in NearMissInfo n, float comboMultiplier = 1f, bool duringWheelie = false)
        {
            float relKmh = Units.MsToKmh(MathUtil.Abs(n.ClosingSpeedMs));
            float speedTerm = 1f + MathUtil.Max(0f, relKmh - s.NearMissSpeedStartKmh) * s.NearMissSpeedPerKmh;
            double raw = s.NearMissBase * (double)speedTerm * NearMissProximityFactor(n.GapM) * MathUtil.Max(1f, comboMultiplier);
            if (duringWheelie) raw += s.NearMissWheelieBonus;
            return RoundMoney(raw);
        }

        /// <summary>Clearance between the vehicles and the bike (gap − bike width), clamped to the scoring range.</summary>
        public float LaneSplitClearance(float vehicleGapM)
            => MathUtil.Clamp(vehicleGapM - s.LaneSplitBikeWidthM, 0f, s.LaneSplitMaxClearanceM);

        /// <summary>10 + 15 · (1 − clearance / 1.4), times the combo multiplier.</summary>
        public long Reward(in LaneSplitInfo l, float comboMultiplier = 1f)
        {
            float clearance = LaneSplitClearance(l.GapM);
            double raw = (s.LaneSplitBase + s.LaneSplitTightBonus * (1f - clearance / MathUtil.Max(0.01f, s.LaneSplitMaxClearanceM))) * MathUtil.Max(1f, comboMultiplier);
            return RoundMoney(raw);
        }

        // ------------------------------------------------------------------ run accumulation

        /// <summary>Credits a finished wheelie to the stats and returns the money it paid.</summary>
        public long RecordWheelie(RunStats stats, in WheelieResult w)
        {
            long reward = Reward(w);
            stats.WheelieCount++;
            if (w.LoopedOut) stats.LoopOuts++;
            stats.TotalWheelieM += MathUtil.Max(0f, w.DistanceM);
            if (w.DistanceM > stats.LongestWheelieM) stats.LongestWheelieM = w.DistanceM;
            if (w.DurationS > stats.LongestWheelieS) stats.LongestWheelieS = w.DurationS;
            if (w.MaxAngleDeg > stats.MaxWheelieAngleDeg) stats.MaxWheelieAngleDeg = w.MaxAngleDeg;
            stats.WheelieMoney += reward;
            return reward;
        }

        /// <summary>Credits a near miss at run time <paramref name="nowS"/> (advances the shared combo) and returns the money.</summary>
        public long RecordNearMiss(RunStats stats, in NearMissInfo n, float nowS, bool duringWheelie = false)
        {
            float combo = stats.Combo.Register(nowS);
            long reward = Reward(n, combo, duringWheelie);
            stats.NearMisses++;
            stats.NearMissMoney += reward;
            return reward;
        }

        /// <summary>Credits a lane split at run time <paramref name="nowS"/> (advances the shared combo) and returns the money.</summary>
        public long RecordLaneSplit(RunStats stats, in LaneSplitInfo l, float nowS)
        {
            float combo = stats.Combo.Register(nowS);
            long reward = Reward(l, combo);
            stats.LaneSplits++;
            stats.LaneSplitMoney += reward;
            return reward;
        }

        /// <summary>Money the run has earned so far (distance + milestones + tricks), for the HUD.</summary>
        public long LiveMoney(RunStats stats)
            => DistanceMoney(stats.DistanceM, stats.AverageSpeedMs) + MilestoneMoney(stats.DistanceM) + stats.WheelieMoney + stats.NearMissMoney + stats.LaneSplitMoney;

        /// <summary>Fills <paramref name="target"/> from the stats, including the money breakdown. Returns the target.</summary>
        public RunSummary BuildSummary(RunStats stats, RunSummary target)
        {
            if (target == null) target = new RunSummary();
            target.endReason = stats.EndReason;
            target.crashCause = stats.CrashCause;
            target.crashSpeedMs = stats.CrashSpeedMs;
            target.crashObjectTag = stats.CrashObjectTag ?? "";
            target.distanceM = stats.DistanceM;
            target.durationS = stats.DurationS;
            target.topSpeedMs = stats.TopSpeedMs;
            target.averageSpeedMs = stats.AverageSpeedMs;
            target.nearMisses = stats.NearMisses;
            target.laneSplits = stats.LaneSplits;
            target.wheelieCount = stats.WheelieCount;
            target.loopOuts = stats.LoopOuts;
            target.longestWheelieM = stats.LongestWheelieM;
            target.longestWheelieS = stats.LongestWheelieS;
            target.totalWheelieM = stats.TotalWheelieM;
            target.maxWheelieAngleDeg = stats.MaxWheelieAngleDeg;
            target.maxLeanDeg = stats.MaxLeanDeg;
            target.policeThreatAtEnd = stats.PoliceThreatAtEnd;
            target.minimumSpeedMs = stats.MinimumSpeedMs;
            target.belowMinimumS = stats.BelowMinimumS;
            target.bikeId = stats.BikeId ?? "";
            target.seed = stats.RunSeed;
            target.bestCombo = stats.Combo.BestStreak;
            target.moneyDistance = DistanceMoney(stats.DistanceM, stats.AverageSpeedMs);
            target.moneyWheelies = stats.WheelieMoney;
            target.moneyNearMisses = stats.NearMissMoney;
            target.moneyLaneSplits = stats.LaneSplitMoney;
            target.moneyLongRunBonus = MilestoneMoney(stats.DistanceM);
            target.moneyTotal = target.moneyDistance + target.moneyWheelies + target.moneyNearMisses + target.moneyLaneSplits + target.moneyLongRunBonus;
            target.IsNewBestDistance = false;
            return target;
        }

        public RunSummary BuildSummary(RunStats stats) => BuildSummary(stats, new RunSummary());

        /// <summary>Credits a finished run: wallet, lifetime stats and personal bests. Sets summary.IsNewBestDistance.</summary>
        public void ApplyRunToSave(SaveData save, RunSummary summary)
        {
            if (save == null || summary == null) return;
            var st = save.stats ?? (save.stats = new PlayerStats());
            long money = Math.Max(0, summary.moneyTotal);
            float distance = NonNegative(summary.distanceM), wheelieM = NonNegative(summary.longestWheelieM), wheelieS = NonNegative(summary.longestWheelieS), top = NonNegative(summary.topSpeedMs);
            save.money = ClampMoney(save.money + money);
            st.runs++;
            st.totalDistanceM += distance;
            summary.IsNewBestDistance = distance > st.bestDistanceM;
            if (summary.IsNewBestDistance) st.bestDistanceM = distance;
            if (wheelieM > st.bestWheelieM) st.bestWheelieM = wheelieM;
            if (wheelieS > st.bestWheelieS) st.bestWheelieS = wheelieS;
            if (top > st.topSpeedMs) st.topSpeedMs = top;
            st.totalNearMisses += Math.Max(0, summary.nearMisses);
            st.totalLaneSplits += Math.Max(0, summary.laneSplits);
            st.totalLoopOuts += Math.Max(0, summary.loopOuts);
            if (summary.endReason == RunEndReason.Crashed) st.totalCrashes++;
            st.totalEarned = ClampMoney(st.totalEarned + money);
            if (money > st.bestMoney) st.bestMoney = money;
            if (summary.bestCombo > st.bestNearMissCombo) st.bestNearMissCombo = summary.bestCombo;
            var last = save.lastRun ?? (save.lastRun = new LastRunData());
            last.seed = summary.seed;
            last.distanceM = distance;
            last.money = money;
            last.cause = LastRunData.CauseOf(summary.endReason);
        }

        // ------------------------------------------------------------------ save seeding

        /// <summary>A fresh save: $0, the starter bike owned and selected, the default outfit owned and equipped.</summary>
        public static SaveData NewGame()
        {
            var d = new SaveData();
            EnsureValid(d);
            return d;
        }

        /// <summary>Repairs a loaded save so the game can always run: starter bike, default gear, equipped slots, upgrade rows.</summary>
        public static void EnsureValid(SaveData d)
        {
            if (d == null) return;
            if (d.ownedBikeIds == null) d.ownedBikeIds = new List<string>();
            if (d.upgrades == null) d.upgrades = new List<BikeUpgradeState>();
            if (d.ownedGearIds == null) d.ownedGearIds = new List<string>();
            if (d.equippedGearIds == null) d.equippedGearIds = new List<string>();
            if (d.settings == null) d.settings = new GameSettingsData();
            if (d.stats == null) d.stats = new PlayerStats();
            if (d.lastRun == null) d.lastRun = new LastRunData();
            if (d.settings.bindings == null) d.settings.bindings = new List<BindingOverride>();
            if (d.settings.gamepadBindings == null) d.settings.gamepadBindings = new List<BindingOverride>();
            d.money = ClampMoney(d.money);
            RepairStats(d.stats);
            d.lastRun.distanceM = NonNegative(d.lastRun.distanceM);
            d.lastRun.money = ClampMoney(d.lastRun.money);

            // Ids: the catalog's spelling, known ones only, each once.
            KeepValidIds(d.ownedBikeIds, true);
            if (!d.ownedBikeIds.Contains(BikeCatalog.StarterBikeId)) d.ownedBikeIds.Insert(0, BikeCatalog.StarterBikeId);
            d.selectedBikeId = BikeCatalog.CanonicalId(d.selectedBikeId);
            if (d.selectedBikeId == null || !d.OwnsBike(d.selectedBikeId)) d.selectedBikeId = BikeCatalog.StarterBikeId;

            for (int i = 0; i < d.upgrades.Count; i++)
            {
                var u = d.upgrades[i];
                string id = u == null ? null : BikeCatalog.CanonicalId(u.bikeId);
                if (id == null) { d.upgrades.RemoveAt(i--); continue; }
                u.bikeId = id;
                BikeUpgradeState first = null;
                for (int k = 0; k < i && first == null; k++) if (d.upgrades[k].bikeId == id) first = d.upgrades[k];
                for (int c = 0; c < UpgradeCatalog.CategoryCount; c++)
                {
                    var cat = (UpgradeCategory)c;
                    int level = MathUtil.Clamp(u.GetLevel(cat), 0, UpgradeCatalog.MaxLevel);
                    if (first == null) u.SetLevel(cat, level);
                    else if (level > first.GetLevel(cat)) first.SetLevel(cat, level);     // a second row for a bike: the higher level of each track counts
                }
                if (first != null) d.upgrades.RemoveAt(i--);
            }

            KeepValidIds(d.ownedGearIds, false);
            for (int slot = 0; slot < GearCatalog.WearableSlotCount; slot++)
            {
                string def = GearCatalog.DefaultFor((GearSlot)slot);
                if (!d.ownedGearIds.Contains(def)) d.ownedGearIds.Add(def);
                string eq = d.GetEquipped((GearSlot)slot);
                var item = GearCatalog.Get(eq);
                if (item == null || item.slot != (GearSlot)slot || !d.OwnsGear(eq)) d.SetEquipped((GearSlot)slot, def);
            }
            while (d.equippedGearIds.Count > GearCatalog.WearableSlotCount) d.equippedGearIds.RemoveAt(d.equippedGearIds.Count - 1);
            if (d.version < SaveData.CurrentVersion) d.version = SaveData.CurrentVersion;
        }

        /// <summary>Largest wallet (and lifetime earnings) a save can hold: far beyond any play time, and far enough below
        /// long.MaxValue that crediting a run can never overflow into a negative wallet.</summary>
        public const long MaxMoney = 1_000_000_000_000_000;

        static long ClampMoney(long v) => v < 0 ? 0 : (v > MaxMoney ? MaxMoney : v);
        static float NonNegative(float v) => v > 0f && !float.IsInfinity(v) ? v : 0f;   // NaN fails the comparison

        /// <summary>Damaged numbers (NaN, infinite, negative) read as "nothing recorded yet", so a personal best can always be beaten.</summary>
        static void RepairStats(PlayerStats p)
        {
            p.runs = Math.Max(0, p.runs);
            p.totalDistanceM = NonNegative(p.totalDistanceM);
            p.bestDistanceM = NonNegative(p.bestDistanceM);
            p.bestWheelieM = NonNegative(p.bestWheelieM);
            p.bestWheelieS = NonNegative(p.bestWheelieS);
            p.topSpeedMs = NonNegative(p.topSpeedMs);
            p.totalNearMisses = Math.Max(0, p.totalNearMisses);
            p.totalLaneSplits = Math.Max(0, p.totalLaneSplits);
            p.totalLoopOuts = Math.Max(0, p.totalLoopOuts);
            p.totalCrashes = Math.Max(0, p.totalCrashes);
            p.totalEarned = ClampMoney(p.totalEarned);
            p.bestMoney = ClampMoney(p.bestMoney);
            p.bestNearMissCombo = Math.Max(0, p.bestNearMissCombo);
        }

        static void KeepValidIds(List<string> ids, bool bikes)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                string id = bikes ? BikeCatalog.CanonicalId(ids[i]) : GearCatalog.Get(ids[i])?.id;
                if (id == null || ids.IndexOf(id, 0, i) >= 0) { ids.RemoveAt(i--); continue; }
                ids[i] = id;
            }
        }

        // ------------------------------------------------------------------ shop

        public bool CanAfford(SaveData d, long price) => d != null && price >= 0 && d.money >= price;

        /// <summary>Buys a bike at its catalog price and selects it.</summary>
        public PurchaseResult BuyBike(SaveData d, string bikeId) => BuyBike(d, bikeId, BikeCatalog.PriceOf(bikeId));

        /// <summary>Buys a bike at the given price and selects it. The shop passes the price it shows, which an asset catalog may override.</summary>
        public PurchaseResult BuyBike(SaveData d, string bikeId, long price)
        {
            bikeId = BikeCatalog.CanonicalId(bikeId);
            if (d == null || bikeId == null) return PurchaseResult.InvalidId;
            if (d.OwnsBike(bikeId)) return PurchaseResult.AlreadyOwned;
            if (!CanAfford(d, price)) return PurchaseResult.InsufficientFunds;
            d.money -= price;
            d.ownedBikeIds.Add(bikeId);
            d.selectedBikeId = bikeId;
            d.GetUpgrades(bikeId);
            return PurchaseResult.Success;
        }

        public PurchaseResult SelectBike(SaveData d, string bikeId)
        {
            bikeId = BikeCatalog.CanonicalId(bikeId);
            if (d == null || bikeId == null) return PurchaseResult.InvalidId;
            if (!d.OwnsBike(bikeId)) return PurchaseResult.NotOwned;
            d.selectedBikeId = bikeId;
            return PurchaseResult.Success;
        }

        /// <summary>Price of the next tier of a category for a bike in this save (0 when maxed or invalid).</summary>
        public long NextUpgradePrice(SaveData d, string bikeId, UpgradeCategory category) => NextUpgradePrice(d, bikeId, category, BikeCatalog.PriceOf(bikeId));

        /// <summary>Price of the next tier for a bike worth <paramref name="bikePrice"/> (0 when maxed or invalid).</summary>
        public long NextUpgradePrice(SaveData d, string bikeId, UpgradeCategory category, long bikePrice)
        {
            bikeId = BikeCatalog.CanonicalId(bikeId);
            if (d == null || bikeId == null) return 0;
            return UpgradeCatalog.Price(bikePrice, category, d.GetUpgrades(bikeId).GetLevel(category) + 1);
        }

        public PurchaseResult BuyUpgrade(SaveData d, string bikeId, UpgradeCategory category) => BuyUpgrade(d, bikeId, category, BikeCatalog.PriceOf(bikeId));

        /// <summary>Buys the next tier of a category, priced as a fraction of <paramref name="bikePrice"/>.</summary>
        public PurchaseResult BuyUpgrade(SaveData d, string bikeId, UpgradeCategory category, long bikePrice)
        {
            bikeId = BikeCatalog.CanonicalId(bikeId);
            if (d == null || bikeId == null) return PurchaseResult.InvalidId;
            if (!d.OwnsBike(bikeId)) return PurchaseResult.NotOwned;
            var up = d.GetUpgrades(bikeId);
            int level = up.GetLevel(category);
            if (level >= UpgradeCatalog.MaxLevel) return PurchaseResult.MaxLevel;
            long price = NextUpgradePrice(d, bikeId, category, bikePrice);
            if (!CanAfford(d, price)) return PurchaseResult.InsufficientFunds;
            d.money -= price;
            up.SetLevel(category, level + 1);
            return PurchaseResult.Success;
        }

        /// <summary>Buys a gear item; outfits unlock their pieces and equip them. Bought pieces are equipped immediately.</summary>
        public PurchaseResult BuyGear(SaveData d, string gearId)
        {
            var item = GearCatalog.Get(gearId);
            if (d == null || item == null) return PurchaseResult.InvalidId;
            if (d.OwnsGear(gearId)) return PurchaseResult.AlreadyOwned;
            if (!CanAfford(d, item.price)) return PurchaseResult.InsufficientFunds;
            d.money -= item.price;
            d.ownedGearIds.Add(gearId);
            if (item.IsOutfit)
            {
                for (int i = 0; i < item.pieceIds.Count; i++)
                {
                    string piece = item.pieceIds[i];
                    var pieceItem = GearCatalog.Get(piece);
                    if (pieceItem == null) continue;
                    if (!d.OwnsGear(piece)) d.ownedGearIds.Add(piece);
                    d.SetEquipped(pieceItem.slot, piece);
                }
            }
            else d.SetEquipped(item.slot, gearId);
            return PurchaseResult.Success;
        }

        /// <summary>Equips an owned item in its slot; an owned outfit equips all of its pieces.</summary>
        public PurchaseResult EquipGear(SaveData d, string gearId)
        {
            var item = GearCatalog.Get(gearId);
            if (d == null || item == null) return PurchaseResult.InvalidId;
            if (!d.OwnsGear(gearId)) return PurchaseResult.NotOwned;
            if (item.IsOutfit)
            {
                for (int i = 0; i < item.pieceIds.Count; i++)
                {
                    var pieceItem = GearCatalog.Get(item.pieceIds[i]);
                    if (pieceItem == null) continue;
                    if (!d.OwnsGear(pieceItem.id)) d.ownedGearIds.Add(pieceItem.id);
                    d.SetEquipped(pieceItem.slot, pieceItem.id);
                }
                return PurchaseResult.Success;
            }
            if (!GearCatalog.IsWearable(item.slot)) return PurchaseResult.WrongSlot;
            d.SetEquipped(item.slot, gearId);
            return PurchaseResult.Success;
        }

        /// <summary>True when every piece of the outfit is currently equipped.</summary>
        public bool IsOutfitEquipped(SaveData d, string outfitId)
        {
            var item = GearCatalog.Get(outfitId);
            if (d == null || item == null || !item.IsOutfit) return false;
            for (int i = 0; i < item.pieceIds.Count; i++)
            {
                var piece = GearCatalog.Get(item.pieceIds[i]);
                if (piece == null || d.GetEquipped(piece.slot) != piece.id) return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ gear effects

        /// <summary>Weighted protection 0..1 of the equipped gear (helmet 40 %, jacket 25 %, pants 15 %, gloves/boots 10 % each). Crash severity scales down with it.</summary>
        public static float GetProtection(SaveData d)
        {
            if (d == null) return 0f;
            float sum = 0f;
            for (int slot = 0; slot < GearCatalog.WearableSlotCount; slot++)
            {
                var item = GearCatalog.Get(d.GetEquipped((GearSlot)slot));
                if (item != null) sum += GearCatalog.ProtectionWeights[slot] * item.protectionRating;
            }
            return MathUtil.Clamp01(sum);
        }

        /// <summary>Multiplier for the bike's CdA from the equipped gear (1 + Σ dragBonus, clamped to ±15 %).</summary>
        public static float GetDragMultiplier(SaveData d)
        {
            if (d == null) return 1f;
            float sum = 0f;
            for (int slot = 0; slot < GearCatalog.WearableSlotCount; slot++)
            {
                var item = GearCatalog.Get(d.GetEquipped((GearSlot)slot));
                if (item != null) sum += item.dragBonus;
            }
            return 1f + MathUtil.Clamp(sum, -0.15f, 0.15f);
        }

        /// <summary>Visor aperture of the equipped helmet (1 when none).</summary>
        public static float GetVisorAperture(SaveData d)
        {
            var helmet = d == null ? null : GearCatalog.Get(d.GetEquipped(GearSlot.Helmet));
            return helmet == null ? 1f : helmet.visorAperture;
        }

        /// <summary>The selected bike with its upgrades and gear drag applied (catalog defaults; null when the save has no valid bike).</summary>
        public static BikeSpec ResolveSelectedSpec(SaveData d)
        {
            if (d == null) return null;
            return ResolveSpec(BikeCatalog.Get(d.selectedBikeId), d);
        }

        /// <summary>Applies the save's upgrades for <paramref name="stock"/>.id and the equipped gear's drag bonus to a copy of the stock spec.</summary>
        public static BikeSpec ResolveSpec(BikeSpec stock, SaveData d)
        {
            if (stock == null) return null;
            BikeUpgradeState state = null;
            if (d != null)
            {
                string id = BikeCatalog.CanonicalId(stock.id) ?? stock.id;
                foreach (var u in d.upgrades) if (u != null && u.bikeId == id) { state = u; break; }
            }
            var spec = UpgradeCatalog.Apply(stock, state);
            float drag = GetDragMultiplier(d);
            spec.dragCdA *= drag;
            spec.dragCdAUpright *= drag;
            spec.topSpeedKmh /= MathUtil.Pow(drag, 1f / 3f);      // drag-limited: the listed top speed (and the minimum-speed cap taken from it) follows
            return spec;
        }

        /// <summary>Items of a slot (scratch list reused; copy if you keep it).</summary>
        public IReadOnlyList<GearItem> ItemsOfSlot(GearSlot slot)
        {
            GearCatalog.GetBySlot(slot, slotScratch);
            return slotScratch;
        }

        static long RoundMoney(double raw) => raw <= 0 ? 0 : (long)Math.Round(raw, MidpointRounding.AwayFromZero);
    }
}
