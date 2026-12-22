using UnityEngine;

namespace NoHesi
{
    /// <summary>Layer and tag names/indices as configured in ProjectSettings/TagManager.asset.</summary>
    public static class Layers
    {
        public const int Default = 0;
        public const int Bike = 3;
        public const int Rider = 6;
        public const int Road = 7;
        public const int Traffic = 8;
        public const int Police = 9;
        public const int Environment = 10;
        public const int Minimap = 11;

        /// <summary>Layer mask of the given layers. Allocates the params array: build masks once and keep them, never per frame.</summary>
        public static int Mask(params int[] layers)
        {
            int m = 0;
            for (int i = 0; i < layers.Length; i++) m |= 1 << layers[i];
            return m;
        }

        // Ready-made query masks (raycasts, overlap tests). The layer collision matrix in
        // ProjectSettings/DynamicsManager.asset leaves every pair colliding, so these only filter queries.
        /// <summary>Everything a wheel or a ground probe can stand on.</summary>
        public static readonly int GroundMask = Mask(Default, Road, Environment);
        /// <summary>Other road users.</summary>
        public static readonly int VehicleMask = Mask(Traffic, Police);
        /// <summary>Everything the bike and the rider can hit (all but the bike, the rider and the minimap layer).</summary>
        public static readonly int CollidableMask = Mask(Default, Road, Traffic, Police, Environment);
    }

    public static class Tags
    {
        public const string Player = "Player";
        public const string Traffic = "Traffic";
        public const string Police = "Police";
        public const string Road = "Road";
        public const string Rider = "Rider";
    }
}
