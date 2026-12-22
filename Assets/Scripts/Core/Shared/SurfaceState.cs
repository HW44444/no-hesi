namespace NoHesi.Core
{
    public enum SurfaceType { Asphalt, Concrete, PaintedLine, Metal, Gravel, Grass, Curb }

    /// <summary>Road surface condition at a point, as seen by the tyre model.</summary>
    public struct SurfaceState
    {
        public SurfaceType Type;
        public float Wetness;        // 0 dry .. 1 standing water
        public float GripMultiplier; // combined multiplier applied to tyre peak grip
        public float Roughness;      // 0 smooth .. 1 very bumpy. Descriptive only: the surface classifier fills it, no physics or audio model reads it yet

        public static SurfaceState DryAsphalt => new SurfaceState { Type = SurfaceType.Asphalt, Wetness = 0f, GripMultiplier = 1f, Roughness = 0.1f };

        public static float BaseGrip(SurfaceType t)
        {
            switch (t)
            {
                case SurfaceType.Asphalt: return 1.0f;
                case SurfaceType.Concrete: return 0.95f;
                case SurfaceType.PaintedLine: return 0.85f;
                case SurfaceType.Metal: return 0.7f;   // design §6.6: metal grate 0.7
                case SurfaceType.Gravel: return 0.55f;
                case SurfaceType.Grass: return 0.5f;
                case SurfaceType.Curb: return 0.8f;
                default: return 1f;
            }
        }
    }
}
