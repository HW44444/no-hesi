namespace NoHesi.Core.Traffic
{
    /// <summary>How a kinematic traffic vehicle holds its body, since no suspension or tyre does it.</summary>
    public static class VehicleAttitude
    {
        /// <summary>
        /// Roll in degrees for a lateral acceleration (m/s², + = toward the right). Positive = the body tips to the left, as a
        /// positive rotation about the forward axis does in Unity. A car's body leans out of the turn on its springs; a
        /// motorcycle leans into it by the angle that balances it, atan(a / g).
        /// </summary>
        public static float RollDeg(VehicleClass vehicleClass, float lateralAccelMs2, float bodyRollDegPerMs2, float maxBodyRollDeg, float maxLeanDeg)
        {
            if (vehicleClass == VehicleClass.Bike)
                return -MathUtil.Clamp(MathUtil.Atan(lateralAccelMs2 / MathUtil.Gravity) * MathUtil.Rad2Deg, -maxLeanDeg, maxLeanDeg);
            return MathUtil.Clamp(lateralAccelMs2 * bodyRollDegPerMs2, -maxBodyRollDeg, maxBodyRollDeg);
        }
    }
}
