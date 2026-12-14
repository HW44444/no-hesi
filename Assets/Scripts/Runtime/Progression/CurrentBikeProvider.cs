using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Progression
{
    /// <summary>
    /// Answers "which bike should the gameplay scene build?" for the bootstraps: the save's selected
    /// bike, taken from the active <see cref="CatalogAsset"/> (or the Core <see cref="BikeCatalog"/> when
    /// no assets exist), with the bike's purchased upgrades and the equipped gear's drag bonus applied.
    /// Always returns a usable spec: with no save service the new-game defaults (starter bike) are used.
    /// </summary>
    public static class CurrentBikeProvider
    {
        /// <summary>The save the provider reads: the registered ISaveService, else the SaveSystem singleton, else a fresh new-game document.</summary>
        public static SaveData CurrentSave()
        {
            var svc = GameServices.Save;
            if (svc != null && svc.Data != null) return svc.Data;
            if (SaveSystem.Instance != null && SaveSystem.Instance.Data != null) return SaveSystem.Instance.Data;
            return Economy.NewGame();
        }

        /// <summary>Id of the selected bike in the current save (starter bike when unset).</summary>
        public static string SelectedBikeId()
        {
            var save = CurrentSave();
            return string.IsNullOrEmpty(save.selectedBikeId) ? BikeCatalog.StarterBikeId : save.selectedBikeId;
        }

        /// <summary>Stock (un-upgraded) spec for an id from the asset catalog, else the Core catalog, else the starter bike.</summary>
        public static BikeSpec GetStockSpec(string bikeId)
        {
            BikeSpec spec = null;
            var catalog = CatalogAsset.Active;
            if (catalog != null) spec = catalog.Find(bikeId);
            if (spec == null) spec = BikeCatalog.Get(bikeId);
            if (spec == null)
            {
                Debug.LogWarning("[CurrentBikeProvider] Unknown bike '" + bikeId + "', using the starter bike.");
                spec = BikeCatalog.Get(BikeCatalog.StarterBikeId);
            }
            return spec;
        }

        /// <summary>Spec for a bike with the given save's upgrades and gear applied.</summary>
        public static BikeSpec GetSpec(string bikeId, SaveData save) => Economy.ResolveSpec(GetStockSpec(bikeId), save ?? Economy.NewGame());

        /// <summary>The selected bike, upgraded and wearing the equipped gear. Never null.</summary>
        public static BikeSpec GetSelectedSpec()
        {
            var save = CurrentSave();
            return GetSpec(SelectedBikeId(), save);
        }

        /// <summary>Protection 0..1 of the currently equipped gear (Crash area: scales severity down).</summary>
        public static float GetProtection() => Economy.GetProtection(CurrentSave());

        /// <summary>Visor aperture of the equipped helmet for the first-person overlay (1 = standard).</summary>
        public static float GetVisorAperture() => Economy.GetVisorAperture(CurrentSave());

        /// <summary>Equipped gear item of a wearable slot (never null: falls back to the slot's default item).</summary>
        public static GearItem GetEquipped(GearSlot slot)
        {
            var save = CurrentSave();
            return GearCatalog.Get(save.GetEquipped(slot)) ?? GearCatalog.Get(GearCatalog.DefaultFor(slot));
        }
    }
}
