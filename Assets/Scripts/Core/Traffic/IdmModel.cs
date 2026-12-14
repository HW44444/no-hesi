namespace NoHesi.Core.Traffic
{
    /// <summary>
    /// Intelligent Driver Model (Treiber, Hennecke, Helbing 2000) car-following acceleration.
    ///
    ///   a = a_max · ( 1 − (v / v0)^δ − (s* / s)² )
    ///   s* = s0 + v·T + v·Δv / (2·√(a_max·b))
    ///
    /// v  = own speed, v0 = desired speed, s = bumper-to-bumper gap to the leader, Δv = v − v_leader
    /// (positive when closing), s0 = jam distance, T = time headway, b = comfortable deceleration,
    /// δ = acceleration exponent (4). The free-road term lets the vehicle approach v0 smoothly; the
    /// interaction term grows quadratically as the gap closes below the dynamic desired gap s*, so a
    /// follower settles behind a slower leader at s ≈ (s0 + v·T) / √(1 − (v/v0)^δ) and brakes harder
    /// the faster it is closing. With no leader pass s = +∞ (the interaction term vanishes).
    /// </summary>
    public static class IdmModel
    {
        public const float DefaultDelta = 4f;

        public static float Acceleration(float speed, float desiredSpeed, float gap, float closingSpeed,
            float maxAccel, float comfortBrake, float jamDistance, float headwayS, float delta = DefaultDelta)
        {
            float v = MathUtil.Max(0f, speed);
            float v0 = MathUtil.Max(0.5f, desiredSpeed);
            float a = MathUtil.Max(0.05f, maxAccel);
            float b = MathUtil.Max(0.05f, comfortBrake);
            float free = 1f - MathUtil.Pow(v / v0, delta);
            if (float.IsInfinity(gap) || float.IsNaN(gap)) return a * free;
            float sStar = jamDistance + v * headwayS + v * closingSpeed / (2f * MathUtil.Sqrt(a * b));
            if (sStar < jamDistance) sStar = jamDistance;   // a leader pulling away never shrinks the desired gap below s0
            float s = MathUtil.Max(0.05f, gap);
            float ratio = sStar / s;
            return a * (free - ratio * ratio);
        }

        /// <summary>Equilibrium bumper-to-bumper gap behind a leader at the same constant speed.</summary>
        public static float EquilibriumGap(float speed, float desiredSpeed, float jamDistance, float headwayS, float delta = DefaultDelta)
        {
            float v0 = MathUtil.Max(0.5f, desiredSpeed);
            float free = 1f - MathUtil.Pow(speed / v0, delta);
            if (free <= 1e-4f) return float.PositiveInfinity;
            return (jamDistance + speed * headwayS) / MathUtil.Sqrt(free);
        }
    }
}
