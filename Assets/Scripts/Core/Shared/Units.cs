namespace NoHesi.Core
{
    public enum SpeedUnit { Kmh, Mph }

    /// <summary>Unit conversions. All simulation values are SI (metres, seconds, kg, N, rad).</summary>
    public static class Units
    {
        public const float MsToKmhFactor = 3.6f;
        public const float MsToMphFactor = 2.2369363f;
        public const float HpToWatts = 745.7f;
        public const float RpmToRadS = MathUtil.TwoPi / 60f;

        public static float MsToKmh(float ms) => ms * MsToKmhFactor;
        public static float KmhToMs(float kmh) => kmh / MsToKmhFactor;
        public static float MsToMph(float ms) => ms * MsToMphFactor;
        public static float MphToMs(float mph) => mph / MsToMphFactor;
        public static float MetersToMiles(float m) => m / 1609.344f;
        public static float MetersToKm(float m) => m / 1000f;
        public static float RpmToRadPerSec(float rpm) => rpm * RpmToRadS;
        public static float RadPerSecToRpm(float w) => w / RpmToRadS;

        /// <summary>Converts a speed in m/s into the chosen display unit.</summary>
        public static float DisplaySpeed(float ms, SpeedUnit unit) => unit == SpeedUnit.Mph ? MsToMph(ms) : MsToKmh(ms);
        public static float DisplayDistance(float meters, SpeedUnit unit) => unit == SpeedUnit.Mph ? MetersToMiles(meters) : MetersToKm(meters);
        public static string SpeedLabel(SpeedUnit unit) => unit == SpeedUnit.Mph ? "MPH" : "KM/H";
        public static string DistanceLabel(SpeedUnit unit) => unit == SpeedUnit.Mph ? "mi" : "km";

        /// <summary>Power (W) = torque (Nm) * angular velocity (rad/s).</summary>
        public static float PowerWatts(float torqueNm, float rpm) => torqueNm * RpmToRadPerSec(rpm);
    }
}
