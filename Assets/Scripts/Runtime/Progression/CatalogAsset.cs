using System.Collections.Generic;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Progression
{
    /// <summary>
    /// A list of <see cref="BikeSpecAsset"/>s that overrides the Core <see cref="BikeCatalog"/> when present
    /// (Assets &gt; Create &gt; No Hesi &gt; Catalog). The active catalog is whichever the bootstrap assigns to
    /// <see cref="Active"/>, otherwise the one found at <c>Resources/NoHesiCatalog</c>, otherwise none, in
    /// which case <see cref="CurrentBikeProvider"/> falls back to the Core defaults. Lookups are by id,
    /// case-insensitive, and never return the asset's own spec instance. The asset can change every number of the six
    /// roster bikes, their prices included, but not extend the roster: saves, shop and upgrades only know the ids of the
    /// Core catalog, so a bike with any other id is ignored.
    /// </summary>
    [CreateAssetMenu(menuName = "No Hesi/Catalog", fileName = "NoHesiCatalog")]
    public sealed class CatalogAsset : ScriptableObject
    {
        /// <summary>Resources path the runtime probes for a catalog when none was assigned.</summary>
        public const string ResourceName = "NoHesiCatalog";

        [Tooltip("Bike assets in shop order. Ids must be those of the Core catalog, each once; a bike missing here falls back to the Core catalog, one with an unknown id is ignored.")]
        public List<BikeSpecAsset> bikes = new List<BikeSpecAsset>();

        static CatalogAsset active;
        static bool probedResources;

        /// <summary>The catalog in use. Assigning null restores the Resources/Core fallback.</summary>
        public static CatalogAsset Active
        {
            get
            {
                if (active == null && !probedResources)
                {
                    probedResources = true;
                    active = Resources.Load<CatalogAsset>(ResourceName);
                }
                return active;
            }
            set { active = value; probedResources = value != null; }
        }

        public int Count => bikes != null ? bikes.Count : 0;

        /// <summary>Clone of the bike with the id, or null when the catalog does not hold it.</summary>
        public BikeSpec Find(string id)
        {
            var asset = FindAsset(id);
            return asset != null ? asset.ToSpec() : null;
        }

        public BikeSpecAsset FindAsset(string id)
        {
            if (bikes == null || string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < bikes.Count; i++)
            {
                var b = bikes[i];
                if (b != null && b.spec != null && string.Equals(b.spec.id, id, System.StringComparison.OrdinalIgnoreCase)) return b;
            }
            return null;
        }

        public bool Contains(string id) => FindAsset(id) != null;

        /// <summary>Ids in catalog order, appended to <paramref name="results"/> (cleared first).</summary>
        public void GetIds(List<string> results)
        {
            results.Clear();
            if (bikes == null) return;
            for (int i = 0; i < bikes.Count; i++) if (bikes[i] != null && bikes[i].spec != null) results.Add(bikes[i].spec.id);
        }

        /// <summary>Replaces the list with in-memory assets built from the Core catalog (used by the editor generator and as a runtime fallback).</summary>
        public void PopulateFromCore()
        {
            if (bikes == null) bikes = new List<BikeSpecAsset>();
            bikes.Clear();
            var all = BikeCatalog.All;
            for (int i = 0; i < all.Count; i++) bikes.Add(BikeSpecAsset.Create(all[i]));
        }

        /// <summary>A fully populated in-memory catalog mirroring the Core roster.</summary>
        public static CatalogAsset CreateFromCore()
        {
            var c = CreateInstance<CatalogAsset>();
            c.name = ResourceName;
            c.PopulateFromCore();
            return c;
        }
    }
}
