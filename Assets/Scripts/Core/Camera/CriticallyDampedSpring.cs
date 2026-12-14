namespace NoHesi.Core
{
    /// <summary>
    /// Exact-integration critically damped spring (ζ = 1). For a constant target the error
    /// e = x − target obeys e'' + 2ωe' + ω²e = 0, whose solution is e(t) = (e₀ + (v₀ + ωe₀)t)·exp(−ωt).
    /// Stepping with that closed form is unconditionally stable for any dt and any stiffness,
    /// never overshoots from rest, and costs one Exp per step.
    /// </summary>
    public static class CriticallyDampedSpring
    {
        /// <summary>Advances a scalar state. 'omega' is the natural frequency in rad/s (stiffness = ω²).</summary>
        public static void Step(ref float x, ref float v, float target, float omega, float dt)
        {
            if (dt <= 0f) return;
            if (omega <= 0f) { v = 0f; return; }
            float e = x - target;
            float k = MathUtil.Exp(-omega * dt);
            float temp = (v + omega * e) * dt;
            float newE = (e + temp) * k;
            v = (v - omega * temp) * k;
            x = target + newE;
        }

        /// <summary>Advances a vector state, each axis with the same ω.</summary>
        public static void Step(ref CamVec3 x, ref CamVec3 v, CamVec3 target, float omega, float dt)
        {
            Step(ref x.X, ref v.X, target.X, omega, dt);
            Step(ref x.Y, ref v.Y, target.Y, omega, dt);
            Step(ref x.Z, ref v.Z, target.Z, omega, dt);
        }

        /// <summary>Steady-state lag of a critically damped follower behind a target moving at constant 'speed'.</summary>
        public static float SteadyStateLag(float speed, float omega) => omega <= 0f ? float.PositiveInfinity : 2f * speed / omega;
    }
}
