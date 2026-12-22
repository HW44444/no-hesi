namespace NoHesi.Core.Traffic
{
    /// <summary>
    /// Car-following acceleration: the Intelligent Driver Model (Treiber, Hennecke, Helbing 2000) in its improved form
    /// (IIDM) with the constant-acceleration heuristic of the ACC model (Kesting, Treiber, Helbing 2010).
    ///
    ///   s*     = s0 + v·T + v·Δv / (2·√(a·b)),   z = s* / s
    ///   a_free = a·(1 − (v/v0)^δ)                 for v ≤ v0
    ///          = −b·(1 − (v0/v)^(a·δ/b))          for v &gt; v0
    ///   a_iidm = a·(1 − z²) when z ≥ 1 (plus a_free above v0), a_free·(1 − z^(2a/a_free)) when z &lt; 1
    ///
    /// v = own speed, v0 = desired speed, s = bumper-to-bumper gap, Δv = v − v_leader (positive when closing), s0 = jam
    /// distance, T = time headway, a = maximum acceleration, b = comfortable deceleration.
    ///
    /// Two properties the original IDM lacks matter here. A driver whose desired speed drops below the current speed
    /// (courtesy, sudden slow-down, matching a merge gap) lifts off with at most the comfortable deceleration instead of
    /// standing on the brakes, and the equilibrium gap is exactly s0 + v·T. The constant-acceleration heuristic then
    /// removes the panic braking for a vehicle that merges into the gap: a short gap at matched speeds is not critical,
    /// so it is reopened with at most b, while a genuinely critical approach still brakes as hard as it needs.
    /// </summary>
    public static class IdmModel
    {
        public const float DefaultDelta = 4f;
        /// <summary>Nobody brakes to reopen a gap that is already opening this fast (m/s); below it the reaction fades in.</summary>
        const float OpeningSpeedMs = 5f;
        const float MinGapM = 0.05f;

        public static float Acceleration(float speed, float desiredSpeed, float gap, float closingSpeed,
            float maxAccel, float comfortBrake, float jamDistance, float headwayS, float delta = DefaultDelta, float leaderAccel = 0f)
        {
            float v = MathUtil.Max(0f, speed);
            float v0 = MathUtil.Max(0.5f, desiredSpeed);
            float a = MathUtil.Max(0.05f, maxAccel);
            float b = MathUtil.Max(0.05f, comfortBrake);
            float free = v <= v0 ? a * (1f - MathUtil.Pow(v / v0, delta)) : -b * (1f - MathUtil.Pow(v0 / v, a * delta / b));
            if (float.IsInfinity(gap) || float.IsNaN(gap)) return free;

            float s = MathUtil.Max(MinGapM, gap);
            float sStar = jamDistance + MathUtil.Max(0f, v * headwayS + v * closingSpeed / (2f * MathUtil.Sqrt(a * b)));   // a leader pulling away never shrinks the desired gap below s0
            float z = sStar / s;
            float iidm;
            if (v <= v0)
            {
                if (z >= 1f) iidm = a * (1f - z * z);
                else iidm = free > 1e-4f ? free * (1f - MathUtil.Pow(z, 2f * a / free)) : 0f;
            }
            else iidm = z >= 1f ? free + a * (1f - z * z) : free;

            float cah = ConstantAccelerationHeuristic(v, v - closingSpeed, s, leaderAccel, a);
            if (iidm >= 0f || iidm >= cah) return iidm;
            // tanh saturates: at most b harder than the heuristic asks for, and nothing extra behind a leader that pulls away.
            float reopen = b * MathUtil.Clamp01(1f + closingSpeed / OpeningSpeedMs);
            float acc = cah + reopen * Tanh((iidm - cah) / b);
            return MathUtil.Min(acc, v > v0 ? free : 0f);
        }

        /// <summary>The highest acceleration that avoids a collision if the leader keeps its present acceleration (capped at ours) and nobody else intervenes.</summary>
        static float ConstantAccelerationHeuristic(float v, float leaderSpeed, float s, float leaderAccel, float maxAccel)
        {
            float al = MathUtil.Min(leaderAccel, maxAccel);
            float vl = MathUtil.Max(0f, leaderSpeed);
            float dv = v - leaderSpeed;   // a bike coming head-on closes with both speeds
            float denominator = vl * vl - 2f * s * al;
            if (vl * dv <= -2f * s * al && denominator > 1e-3f) return v * v * al / denominator;   // the leader stops first
            return al - (dv > 0f ? dv * dv / (2f * s) : 0f);
        }

        static float Tanh(float x)
        {
            if (x < -10f) return -1f;
            if (x > 10f) return 1f;
            float e = MathUtil.Exp(2f * x);
            return (e - 1f) / (e + 1f);
        }

        /// <summary>Equilibrium bumper-to-bumper gap behind a leader at a constant speed below the desired speed (+∞ otherwise: nothing holds the follower up).</summary>
        public static float EquilibriumGap(float speed, float desiredSpeed, float jamDistance, float headwayS)
            => speed < desiredSpeed ? jamDistance + speed * headwayS : float.PositiveInfinity;
    }
}
