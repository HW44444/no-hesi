namespace NoHesi.Core
{
    /// <summary>
    /// Engine-independent world-space 3-vector for the camera models (x right, y up, z forward,
    /// left-handed like Unity so the Runtime layer copies components 1:1). Cross uses the standard
    /// component formula, so Cross(Up, Forward) == Right exactly as UnityEngine.Vector3.Cross does.
    /// </summary>
    public struct CamVec3
    {
        public float X, Y, Z;

        public CamVec3(float x, float y, float z) { X = x; Y = y; Z = z; }

        public static CamVec3 Zero => default;
        public static CamVec3 Up => new CamVec3(0f, 1f, 0f);
        public static CamVec3 Forward => new CamVec3(0f, 0f, 1f);
        public static CamVec3 Right => new CamVec3(1f, 0f, 0f);

        public static CamVec3 operator +(CamVec3 a, CamVec3 b) => new CamVec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static CamVec3 operator -(CamVec3 a, CamVec3 b) => new CamVec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static CamVec3 operator -(CamVec3 a) => new CamVec3(-a.X, -a.Y, -a.Z);
        public static CamVec3 operator *(CamVec3 a, float s) => new CamVec3(a.X * s, a.Y * s, a.Z * s);
        public static CamVec3 operator *(float s, CamVec3 a) => new CamVec3(a.X * s, a.Y * s, a.Z * s);

        public static float Dot(CamVec3 a, CamVec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static CamVec3 Cross(CamVec3 a, CamVec3 b) =>
            new CamVec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        public float SqrMagnitude => X * X + Y * Y + Z * Z;
        public float Magnitude => MathUtil.Sqrt(SqrMagnitude);

        /// <summary>Unit vector, or 'fallback' when the vector is (near) zero.</summary>
        public CamVec3 NormalizedOr(CamVec3 fallback)
        {
            float m = Magnitude;
            return m > 1e-5f ? this * (1f / m) : fallback;
        }

        public CamVec3 Normalized => NormalizedOr(Forward);

        /// <summary>Horizontal (XZ) projection normalised, or 'fallback' when the vector points straight up/down.</summary>
        public CamVec3 HorizontalOr(CamVec3 fallback)
        {
            var h = new CamVec3(X, 0f, Z);
            return h.NormalizedOr(fallback);
        }

        public static CamVec3 Lerp(CamVec3 a, CamVec3 b, float t) { t = MathUtil.Clamp01(t); return a + (b - a) * t; }

        public static float Distance(CamVec3 a, CamVec3 b) => (a - b).Magnitude;

        /// <summary>Rotates a vector about the world up axis by 'deg' (positive = clockwise seen from above, i.e. Unity's yaw sign).</summary>
        public CamVec3 RotatedAboutUp(float deg)
        {
            float r = deg * MathUtil.Deg2Rad;
            float c = MathUtil.Cos(r), s = MathUtil.Sin(r);
            return new CamVec3(X * c + Z * s, Y, -X * s + Z * c);
        }

        public bool IsFinite() =>
            !float.IsNaN(X) && !float.IsNaN(Y) && !float.IsNaN(Z) &&
            !float.IsInfinity(X) && !float.IsInfinity(Y) && !float.IsInfinity(Z);

        public override string ToString() => $"({X:0.000}, {Y:0.000}, {Z:0.000})";
    }
}
