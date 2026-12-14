namespace NoHesi.Core
{
    /// <summary>
    /// Minimal engine-independent 3-vector used by the physics Core models (centre of mass,
    /// rider offsets). x = right, y = up, z = forward, in the bike's local frame, metres.
    /// </summary>
    public struct PhysicsVec3
    {
        public float X, Y, Z;

        public PhysicsVec3(float x, float y, float z) { X = x; Y = y; Z = z; }

        public static PhysicsVec3 Zero => default;

        public static PhysicsVec3 operator +(PhysicsVec3 a, PhysicsVec3 b) => new PhysicsVec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static PhysicsVec3 operator -(PhysicsVec3 a, PhysicsVec3 b) => new PhysicsVec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static PhysicsVec3 operator *(PhysicsVec3 a, float s) => new PhysicsVec3(a.X * s, a.Y * s, a.Z * s);

        public float Magnitude => MathUtil.Sqrt(X * X + Y * Y + Z * Z);

        public override string ToString() => $"({X:0.000}, {Y:0.000}, {Z:0.000})";
    }
}
