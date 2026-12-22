namespace NoHesi.Core
{
    /// <summary>
    /// Engine-independent rotation for the camera models. Same component layout, product and handedness as
    /// UnityEngine.Quaternion, so the Runtime layer copies the components 1:1. Angles are in Unity's signs:
    /// + about X pitches the view DOWN, + about Y turns it right, + about Z rolls it LEFT.
    /// </summary>
    public struct CamQuat
    {
        public float X, Y, Z, W;

        public CamQuat(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }

        public static CamQuat Identity => new CamQuat(0f, 0f, 0f, 1f);

        public static CamQuat AboutX(float deg) { float h = deg * 0.5f * MathUtil.Deg2Rad; return new CamQuat(MathUtil.Sin(h), 0f, 0f, MathUtil.Cos(h)); }
        public static CamQuat AboutY(float deg) { float h = deg * 0.5f * MathUtil.Deg2Rad; return new CamQuat(0f, MathUtil.Sin(h), 0f, MathUtil.Cos(h)); }
        public static CamQuat AboutZ(float deg) { float h = deg * 0.5f * MathUtil.Deg2Rad; return new CamQuat(0f, 0f, MathUtil.Sin(h), MathUtil.Cos(h)); }

        /// <summary>a * b applies b first, then a (as in Unity).</summary>
        public static CamQuat operator *(CamQuat a, CamQuat b) => new CamQuat(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y + a.Y * b.W + a.Z * b.X - a.X * b.Z,
            a.W * b.Z + a.Z * b.W + a.X * b.Y - a.Y * b.X,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        /// <summary>Rotates a vector.</summary>
        public static CamVec3 operator *(CamQuat q, CamVec3 v)
        {
            var u = new CamVec3(q.X, q.Y, q.Z);
            var t = CamVec3.Cross(u, v) * 2f;
            return v + t * q.W + CamVec3.Cross(u, t);
        }
    }
}
