using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Progression
{
    /// <summary>
    /// ScriptableObject mirror of a Core <see cref="BikeSpec"/> so designers can tune bikes as assets
    /// (Assets &gt; Create &gt; No Hesi &gt; Bike Spec). <see cref="ToSpec"/> hands out a clone, so physics
    /// never writes into the asset; <see cref="FromSpec"/> copies a Core spec in (used by the editor
    /// generator to materialise <see cref="BikeCatalog"/>).
    /// </summary>
    [CreateAssetMenu(menuName = "No Hesi/Bike Spec", fileName = "BikeSpec")]
    public sealed class BikeSpecAsset : ScriptableObject
    {
        [Tooltip("The complete bike definition (SI units). Edit here or regenerate from the Core catalog.")]
        public BikeSpec spec = new BikeSpec();

        public string Id => spec != null ? spec.id : "";

        /// <summary>A copy of the spec (never the asset's own instance).</summary>
        public BikeSpec ToSpec() => (spec ?? new BikeSpec()).Clone();

        /// <summary>Copies a Core spec into this asset and names the asset after it.</summary>
        public void FromSpec(BikeSpec source)
        {
            spec = source != null ? source.Clone() : new BikeSpec();
            name = spec.id;
        }

        /// <summary>In-memory asset built from a Core spec (runtime fallback when no asset files exist).</summary>
        public static BikeSpecAsset Create(BikeSpec source)
        {
            var asset = CreateInstance<BikeSpecAsset>();
            asset.FromSpec(source);
            return asset;
        }
    }
}
