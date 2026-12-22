namespace NoHesi.Core.Scenes
{
    /// <summary>
    /// Slow orbit around a showcase target (main menu and shop backdrops). Produces the camera offset from the
    /// target in Unity's frame (x right, y up, z forward) and the look-at height. Frame-rate independent:
    /// the angle advances by DegreesPerSecond·dt and the height bobs sinusoidally with a fixed period.
    /// </summary>
    public sealed class OrbitCameraModel
    {
        /// <summary>Distance from the target in the horizontal plane (m).</summary>
        public float RadiusM = 7.5f;
        /// <summary>Mean camera height above the target origin (m).</summary>
        public float HeightM = 2.0f;
        /// <summary>Orbit rate (deg/s). Positive = clockwise seen from above in Unity's frame (the camera moves from +Z towards +X).</summary>
        public float DegreesPerSecond = 7f;
        /// <summary>Amplitude of the vertical bob (m).</summary>
        public float HeightBobM = 0.35f;
        /// <summary>Period of the vertical bob (s).</summary>
        public float BobPeriodS = 16f;
        /// <summary>Height of the look-at point above the target origin (m).</summary>
        public float LookHeightM = 0.75f;
        /// <summary>Angle at Reset (deg).</summary>
        public float StartAngleDeg = 35f;

        float angleDeg;
        float timeS;

        /// <summary>Current orbit angle in [0, 360).</summary>
        public float AngleDeg => angleDeg;
        public float TimeS => timeS;

        public OrbitCameraModel() { Reset(); }

        public void Reset()
        {
            angleDeg = Wrap(StartAngleDeg);
            timeS = 0f;
        }

        public void Step(float dt)
        {
            if (dt <= 0f || float.IsNaN(dt)) return;
            timeS += dt;
            angleDeg = Wrap(angleDeg + DegreesPerSecond * dt);
        }

        /// <summary>Camera position relative to the target origin.</summary>
        public void Offset(out float x, out float y, out float z)
        {
            float rad = angleDeg * MathUtil.Deg2Rad;
            float r = MathUtil.Max(0.1f, RadiusM);
            x = MathUtil.Sin(rad) * r;
            z = MathUtil.Cos(rad) * r;
            y = Height();
        }

        /// <summary>Current camera height above the target origin.</summary>
        public float Height()
        {
            float period = MathUtil.Max(0.01f, BobPeriodS);
            return HeightM + HeightBobM * MathUtil.Sin(MathUtil.TwoPi * timeS / period);
        }

        static float Wrap(float deg)
        {
            deg %= 360f;
            if (deg < 0f) deg += 360f;
            return deg;
        }
    }
}
