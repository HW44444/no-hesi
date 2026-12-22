namespace NoHesi.Core
{
    /// <summary>
    /// Arithmetic of the particle rain volume that travels with the player. Drops are emitted from a box above the
    /// road, fall under gravity and stand still horizontally in the world while the bike rides through them, so the
    /// box has to lead the bike by the distance it covers while a drop falls to eye height; and the emission rate has
    /// to fill the particle budget exactly at full intensity, or the drop count saturates and stops following the rain.
    /// </summary>
    public static class RainVolumeModel
    {
        /// <summary>Seconds a drop needs to fall heightM with an initial fall speed and a constant downward acceleration.</summary>
        public static float FallTimeS(float heightM, float fallSpeedMs, float accelerationMs2)
        {
            float h = MathUtil.Max(0f, heightM);
            float u = MathUtil.Max(0.1f, fallSpeedMs);
            if (accelerationMs2 < 1e-4f) return h / u;
            return (-u + MathUtil.Sqrt(u * u + 2f * accelerationMs2 * h)) / accelerationMs2;
        }

        /// <summary>
        /// Where a drop is relative to the rider when it reaches eye height, along the direction of travel (+ = ahead):
        /// spawn offset inside the box + lead distance − distance ridden (with the relative wind factor) during the fall.
        /// </summary>
        public static float CrossingOffsetM(float spawnOffsetM, float speedMs, float leadS, float fallTimeToEyeS, float velocityBackFactor)
            => spawnOffsetM + speedMs * (leadS - velocityBackFactor * fallTimeToEyeS);

        /// <summary>
        /// Share of the particle budget in the air for an intensity: 0 without rain, 1 only at full intensity, strictly
        /// increasing in between. An exponent below 1 keeps a drizzle visible with a small budget.
        /// </summary>
        public static float Density01(float intensity01, float exponent)
        {
            float i = MathUtil.Clamp01(intensity01);
            return i <= 0f ? 0f : MathUtil.Pow(i, MathUtil.Clamp(exponent, 0.1f, 4f));
        }

        /// <summary>Drops to emit per second so that the steady live count (rate × lifetime) is Density01 × budget.</summary>
        public static float DropsPerSecond(float intensity01, float exponent, int budget, float lifetimeS)
            => Density01(intensity01, exponent) * MathUtil.Max(0f, budget) / MathUtil.Max(0.05f, lifetimeS);
    }
}
