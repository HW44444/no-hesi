namespace NoHesi.Core
{
    /// <summary>
    /// Design §7.4: the front brake does nothing in a wheelie except stop the front wheel (and a long wheelie lets it spin
    /// down on its own), and landing on a front wheel that is not turning shakes the bars for a moment while the tyre is
    /// dragged back up to road speed. Purely a feel effect: the rule only says whether the wheel counts as stopped and for
    /// how long the bars shake; the controller's landing jitter does the shaking.
    /// </summary>
    public static class TankSlapperRule
    {
        public struct Settings
        {
            /// <summary>The front wheel counts as stopped when its rim speed is below this fraction of the ground speed.</summary>
            public float StoppedSpeedFraction;
            /// <summary>No tank-slapper below this ground speed (m/s): there is nothing for the tyre to catch up with.</summary>
            public float MinGroundSpeedMs;
            /// <summary>Seconds the bars shake (design: 0.3).</summary>
            public float JitterS;

            public static Settings Default => new Settings
            {
                StoppedSpeedFraction = 0.3f,
                MinGroundSpeedMs = 5f,
                JitterS = 0.3f,
            };
        }

        /// <summary>True when a front wheel turning at 'rimSpeedMs' (m/s at the tread, from its last airborne step) is slow
        /// enough against the ground speed to count as stopped.</summary>
        public static bool IsFrontWheelStopped(float rimSpeedMs, float groundSpeedMs, in Settings s)
        {
            float ground = MathUtil.Abs(groundSpeedMs);
            if (ground < MathUtil.Max(0f, s.MinGroundSpeedMs)) return false;
            return MathUtil.Abs(rimSpeedMs) < MathUtil.Clamp01(s.StoppedSpeedFraction) * ground;
        }

        /// <summary>Seconds of steer oscillation a touchdown with this front-wheel speed triggers (0 = none).</summary>
        public static float JitterS(float rimSpeedMs, float groundSpeedMs, in Settings s)
            => IsFrontWheelStopped(rimSpeedMs, groundSpeedMs, in s) ? MathUtil.Max(0f, s.JitterS) : 0f;
    }
}
