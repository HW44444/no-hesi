namespace NoHesi.Core
{
    /// <summary>
    /// Joint-space maths for the ragdoll's release: how far a pose is from a joint's rest pose in the terms a
    /// twist + swing-cone joint limits it by, and how far the cone must be opened to contain a pose.
    /// The twist axis is X. A unit quaternion q (x, y, z, w) is split as q = swing · twist, where twist is the rotation
    /// about X and swing is the rotation, about an axis in the YZ plane, that tilts the X axis. The swing is reported as
    /// its rotation vector's Y and Z components (deg), which is what a cone limit with half-angles about Y and Z bounds
    /// (an ellipse in that plane).
    /// </summary>
    public static class JointLimitMath
    {
        /// <summary>Twist about X (deg, −180..180) and the swing's Y and Z components (deg; the swing angle is their norm, 0..180).</summary>
        public static void SwingTwistX(float qx, float qy, float qz, float qw, out float twistDeg, out float swingYDeg, out float swingZDeg)
        {
            float norm = MathUtil.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
            if (norm < 1e-9f) { twistDeg = swingYDeg = swingZDeg = 0f; return; }
            float inv = 1f / norm;
            qx *= inv; qy *= inv; qz *= inv; qw *= inv;

            // twist = (qx, 0, 0, qw) normalised; a pure 180° swing has no twist part.
            float twistLen = MathUtil.Sqrt(qx * qx + qw * qw);
            float tx = 0f, tw = 1f;
            if (twistLen > 1e-6f) { tx = qx / twistLen; tw = qw / twistLen; }
            twistDeg = MathUtil.WrapAngle(2f * MathUtil.Atan2(tx, tw) * MathUtil.Rad2Deg);

            // swing = q · twist⁻¹ = (0, sy, sz, sw) with sw = twistLen ≥ 0.
            float sy = qy * tw - qz * tx;
            float sz = qy * tx + qz * tw;
            float sinHalf = MathUtil.Sqrt(sy * sy + sz * sz);
            if (sinHalf < 1e-7f) { swingYDeg = swingZDeg = 0f; return; }
            float angleDeg = 2f * MathUtil.Atan2(sinHalf, twistLen) * MathUtil.Rad2Deg;
            swingYDeg = angleDeg * sy / sinHalf;
            swingZDeg = angleDeg * sz / sinHalf;
        }

        /// <summary>
        /// How far outside an elliptical swing cone a pose is: (a/limitA)² + (b/limitB)² ≤ 1 is inside. Returns the factor
        /// (≥ 1) by which both half-angles must be multiplied for the cone to contain the swing (swingADeg, swingBDeg)
        /// with 'marginDeg' to spare, or 1 when the anatomical cone already contains it.
        /// </summary>
        public static float ConeOpenFactor(float swingADeg, float swingBDeg, float limitADeg, float limitBDeg, float marginDeg)
        {
            float a = MathUtil.Abs(swingADeg), b = MathUtil.Abs(swingBDeg);
            float la = MathUtil.Max(0.1f, MathUtil.Abs(limitADeg)), lb = MathUtil.Max(0.1f, MathUtil.Abs(limitBDeg));
            float inside = MathUtil.Sqrt((a / la) * (a / la) + (b / lb) * (b / lb));
            if (inside <= 1f) return 1f;
            float angle = MathUtil.Sqrt(a * a + b * b);
            float withMargin = angle > 1e-4f ? (angle + MathUtil.Max(0f, marginDeg)) / angle : 1f;
            return inside * withMargin;
        }
    }
}
