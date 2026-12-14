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

        public static int Mask(params int[] layers)
        {
            int m = 0;
            foreach (var l in layers) m |= 1 << l;
            return m;
        }

        public static readonly int GroundMask = Mask(Default, Road, Environment);
        public static readonly int VehicleMask = Mask(Traffic, Police);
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
