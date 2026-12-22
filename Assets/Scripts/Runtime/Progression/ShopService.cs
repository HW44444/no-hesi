using System;
using System.Collections.Generic;
using NoHesi.Core;

namespace NoHesi.Progression
{
    /// <summary>
    /// View-model and action layer for the shop UI. Plain class created by the Shop bootstrap: it wraps
    /// <see cref="Economy"/>, the catalogs and the <see cref="ISaveService"/>, keeps pre-sized row lists
    /// that <see cref="Refresh"/> rebuilds in place (no per-frame allocation when the UI polls), and
    /// every action goes through the Economy, saves on success and raises <see cref="Changed"/>.
    /// </summary>
    public sealed class ShopService
    {
        public struct BikeRow
        {
            public string Id;
            public string Name;
            public string Class;
            public string Description;
            public long Price;
            public bool Owned;
            public bool Selected;
            public bool Affordable;
            /// <summary>Stock spec with the save's upgrades applied (for stat bars).</summary>
            public BikeSpec Spec;
            public int UpgradeLevelsTotal;
        }

        public struct UpgradeRow
        {
            public UpgradeCategory Category;
            public string Name;
            public int Level;
            public bool Maxed;
            /// <summary>Name/description of the tier that would be bought next ("" when maxed).</summary>
            public string NextTierName;
            public string NextTierDescription;
            public long NextPrice;
            public bool Affordable;
        }

        public struct GearRow
        {
            public GearItem Item;
            public bool Owned;
            public bool Equipped;
            public bool Affordable;
        }

        readonly ISaveService save;
        readonly Economy economy;
        readonly List<GearItem> gearScratch = new List<GearItem>(16);
        string inspectedBikeId;

        public readonly List<BikeRow> Bikes = new List<BikeRow>(8);
        public readonly List<UpgradeRow> Upgrades = new List<UpgradeRow>(UpgradeCatalog.CategoryCount);
        public readonly List<GearRow> Gear = new List<GearRow>(32);

        /// <summary>Raised after any successful action (and after Refresh when the money changed).</summary>
        public event Action Changed;
        /// <summary>Raised after every action with its outcome, successful or not (UI feedback).</summary>
        public event Action<PurchaseResult, string> ActionCompleted;

        /// <summary>Creates the service. Null arguments resolve to GameServices.Save (or a SaveSystem created on demand) and Economy.Default.</summary>
        public ShopService(ISaveService saveService = null, Economy economy = null)
        {
            save = saveService ?? GameServices.Save ?? SaveSystem.EnsureExists();
            this.economy = economy ?? Economy.Default;
            inspectedBikeId = Data.selectedBikeId;
            Refresh();
        }

        public ISaveService Save => save;
        public Economy Economy => economy;
        public SaveData Data => save.Data;
        public long Money => Data.money;

        /// <summary>The bike whose upgrade rows are shown (defaults to the selected bike).</summary>
        public string InspectedBikeId
        {
            get => string.IsNullOrEmpty(inspectedBikeId) ? Data.selectedBikeId : inspectedBikeId;
            set { inspectedBikeId = BikeCatalog.CanonicalId(value); Refresh(); }
        }

        // ------------------------------------------------------------------ rows

        /// <summary>Rebuilds every row list from the save. Call after external changes (a run ended).</summary>
        public void Refresh()
        {
            var d = Data;
            Economy.EnsureValid(d);
            if (!BikeCatalog.Contains(InspectedBikeId) || !d.OwnsBike(InspectedBikeId)) inspectedBikeId = d.selectedBikeId;

            Bikes.Clear();
            var ids = BikeCatalog.Ids;
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                var stock = CurrentBikeProvider.GetStockSpec(id);
                var state = d.OwnsBike(id) ? d.GetUpgrades(id) : null;
                var row = new BikeRow
                {
                    Id = id,
                    Name = stock.displayName,
                    Class = stock.manufacturerStyle,
                    Description = stock.description,
                    Price = PriceOf(stock),
                    Owned = d.OwnsBike(id),
                    Selected = d.selectedBikeId == id,
                    Affordable = economy.CanAfford(d, PriceOf(stock)),
                    Spec = UpgradeCatalog.Apply(stock, state),
                    UpgradeLevelsTotal = state == null ? 0 : state.engine + state.ecu + state.suspension + state.brakes + state.tires + state.handling,
                };
                Bikes.Add(row);
            }

            Upgrades.Clear();
            string bike = InspectedBikeId;
            var up = d.GetUpgrades(bike);
            long bikePrice = PriceOf(CurrentBikeProvider.GetStockSpec(bike));
            for (int c = 0; c < UpgradeCatalog.CategoryCount; c++)
            {
                var cat = (UpgradeCategory)c;
                int level = up.GetLevel(cat);
                bool maxed = level >= UpgradeCatalog.MaxLevel;
                long price = economy.NextUpgradePrice(d, bike, cat, bikePrice);
                Upgrades.Add(new UpgradeRow
                {
                    Category = cat,
                    Name = UpgradeCatalog.Name(cat),
                    Level = level,
                    Maxed = maxed,
                    NextTierName = maxed ? "" : UpgradeCatalog.TierName(cat, level + 1),
                    NextTierDescription = maxed ? "" : UpgradeCatalog.TierDescription(cat, level + 1),
                    NextPrice = price,
                    Affordable = !maxed && economy.CanAfford(d, price),
                });
            }

            Gear.Clear();
            var all = GearCatalog.All;
            for (int i = 0; i < all.Count; i++) Gear.Add(MakeGearRow(all[i], d));
        }

        GearRow MakeGearRow(GearItem item, SaveData d) => new GearRow
        {
            Item = item,
            Owned = d.OwnsGear(item.id),
            Equipped = item.IsOutfit ? economy.IsOutfitEquipped(d, item.id) : d.GetEquipped(item.slot) == item.id,
            Affordable = economy.CanAfford(d, item.price),
        };

        /// <summary>Gear rows of one slot, appended to <paramref name="results"/> (cleared first).</summary>
        public void GetGearRows(GearSlot slot, List<GearRow> results)
        {
            results.Clear();
            GearCatalog.GetBySlot(slot, gearScratch);
            var d = Data;
            for (int i = 0; i < gearScratch.Count; i++) results.Add(MakeGearRow(gearScratch[i], d));
        }

        public bool TryGetBikeRow(string id, out BikeRow row)
        {
            for (int i = 0; i < Bikes.Count; i++) if (Bikes[i].Id == id) { row = Bikes[i]; return true; }
            row = default; return false;
        }

        public UpgradeRow GetUpgradeRow(UpgradeCategory category) => Upgrades[(int)category];

        /// <summary>Spec of the inspected bike after buying the next tier of a category (stat deltas for the UI). Null when maxed.</summary>
        public BikeSpec PreviewNextUpgrade(UpgradeCategory category)
        {
            var d = Data;
            string bike = InspectedBikeId;
            var up = d.GetUpgrades(bike);
            int level = up.GetLevel(category);
            if (level >= UpgradeCatalog.MaxLevel) return null;
            var preview = new BikeUpgradeState { bikeId = bike, engine = up.engine, ecu = up.ecu, suspension = up.suspension, brakes = up.brakes, tires = up.tires, handling = up.handling };
            preview.SetLevel(category, level + 1);
            return UpgradeCatalog.Apply(CurrentBikeProvider.GetStockSpec(bike), preview);
        }

        /// <summary>Spec of the inspected bike as it is now.</summary>
        public BikeSpec CurrentInspectedSpec() => UpgradeCatalog.Apply(CurrentBikeProvider.GetStockSpec(InspectedBikeId), Data.GetUpgrades(InspectedBikeId));

        // ------------------------------------------------------------------ actions

        /// <summary>The price a bike is shown and sold at: the asset catalog's when one is in use, else the Core catalog's.</summary>
        static long PriceOf(BikeSpec stock) => Math.Max(0L, stock.price);

        /// <summary>Buys and selects a bike; the upgrade rows follow it.</summary>
        public PurchaseResult BuyBike(string bikeId)
        {
            if (!BikeCatalog.Contains(bikeId)) return Complete(PurchaseResult.InvalidId, "", bikeId);
            var r = economy.BuyBike(Data, bikeId, PriceOf(CurrentBikeProvider.GetStockSpec(bikeId)));
            if (r == PurchaseResult.Success) inspectedBikeId = Data.selectedBikeId;
            return Complete(r, "Bought " + NameOf(bikeId), bikeId);
        }

        public PurchaseResult SelectBike(string bikeId)
        {
            var r = economy.SelectBike(Data, bikeId);
            if (r == PurchaseResult.Success) inspectedBikeId = Data.selectedBikeId;
            return Complete(r, "Selected " + NameOf(bikeId), bikeId);
        }

        /// <summary>Buys the next tier of a category for the inspected bike.</summary>
        public PurchaseResult BuyUpgrade(UpgradeCategory category) => BuyUpgrade(InspectedBikeId, category);

        public PurchaseResult BuyUpgrade(string bikeId, UpgradeCategory category)
        {
            if (!BikeCatalog.Contains(bikeId)) return Complete(PurchaseResult.InvalidId, "", bikeId);
            bikeId = BikeCatalog.CanonicalId(bikeId);
            var r = economy.BuyUpgrade(Data, bikeId, category, PriceOf(CurrentBikeProvider.GetStockSpec(bikeId)));
            string what = UpgradeCatalog.Name(category);
            if (r == PurchaseResult.Success) what = UpgradeCatalog.TierName(category, Data.GetUpgrades(bikeId).GetLevel(category));
            return Complete(r, "Fitted " + what, what);
        }

        public PurchaseResult BuyGear(string gearId)
        {
            var item = GearCatalog.Get(gearId);
            return Complete(economy.BuyGear(Data, gearId), "Bought " + (item != null ? item.name : gearId), item != null ? item.name : gearId);
        }

        public PurchaseResult EquipGear(string gearId)
        {
            var item = GearCatalog.Get(gearId);
            return Complete(economy.EquipGear(Data, gearId), "Equipped " + (item != null ? item.name : gearId), item != null ? item.name : gearId);
        }

        PurchaseResult Complete(PurchaseResult r, string successMessage, string subject)
        {
            string message = r == PurchaseResult.Success ? successMessage : Describe(r, subject);
            if (r == PurchaseResult.Success)
            {
                save.Save();
                if (save is SaveSystem file && file.LastError.Length > 0) message += " (could not be saved to disk)";
                Refresh();
                Changed?.Invoke();
            }
            ActionCompleted?.Invoke(r, message);
            return r;
        }

        static string NameOf(string bikeId)
        {
            return BikeCatalog.Contains(bikeId) ? CurrentBikeProvider.GetStockSpec(bikeId).displayName : bikeId;
        }

        /// <summary>Player-facing text for a result.</summary>
        public static string Describe(PurchaseResult r, string subject = "")
        {
            switch (r)
            {
                case PurchaseResult.Success: return "Done";
                case PurchaseResult.InvalidId: return "Unknown item" + (string.IsNullOrEmpty(subject) ? "" : ": " + subject);
                case PurchaseResult.AlreadyOwned: return "Already owned";
                case PurchaseResult.NotOwned: return "Not owned yet";
                case PurchaseResult.InsufficientFunds: return "Not enough money";
                case PurchaseResult.MaxLevel: return "Already at the top tier";
                case PurchaseResult.WrongSlot: return "Cannot be equipped";
                default: return r.ToString();
            }
        }
    }
}
