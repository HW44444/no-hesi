namespace NoHesi.Core.UI
{
    /// <summary>
    /// Geometry of the tachometer arc and the wheelie balance gauge. Angles are in degrees measured
    /// clockwise from 12 o'clock; panel coordinates are y-down (UI Toolkit). Pure maths, unit-tested.
    /// </summary>
    public static class GaugeMath
    {
        /// <summary>Highest rpm the dial shows for a redline: the redline plus headroom, rounded up to the next 1000.</summary>
        public static float DialMaxRpm(float redlineRpm, float headroomFraction = 0.08f)
        {
            if (redlineRpm <= 0f) return 1000f;
            float raw = redlineRpm * (1f + MathUtil.Max(0f, headroomFraction));
            return MathUtil.Max(1000f, 1000f * (float)System.Math.Ceiling(raw / 1000f - 1e-4f));
        }

        /// <summary>Fraction 0..1 of the dial for an rpm.</summary>
        public static float RpmFraction(float rpm, float dialMaxRpm)
        {
            if (dialMaxRpm <= 0f || float.IsNaN(rpm)) return 0f;
            return MathUtil.Clamp01(rpm / dialMaxRpm);
        }

        /// <summary>Angle of the needle for a fraction along a dial that starts at startDeg and sweeps sweepDeg clockwise.</summary>
        public static float AngleDeg(float fraction, float startDeg, float sweepDeg) => startDeg + MathUtil.Clamp01(fraction) * sweepDeg;

        /// <summary>Point on a circle in y-down panel coordinates (0° = up, clockwise positive).</summary>
        public static void PointOnArc(float cx, float cy, float radius, float angleDeg, out float x, out float y)
        {
            float a = angleDeg * MathUtil.Deg2Rad;
            x = cx + radius * MathUtil.Sin(a);
            y = cy - radius * MathUtil.Cos(a);
        }

        /// <summary>Number of straight segments needed to draw an arc smoothly (at least 1).</summary>
        public static int ArcSegments(float sweepDeg, float maxDegPerSegment = 6f)
        {
            sweepDeg = MathUtil.Abs(sweepDeg);
            if (maxDegPerSegment <= 0f) maxDegPerSegment = 6f;
            int n = (int)System.Math.Ceiling(sweepDeg / maxDegPerSegment - 1e-4f);
            return n < 1 ? 1 : n;
        }

        /// <summary>Limiter flash: on/off square wave while the limiter is cutting, else off.</summary>
        public static bool LimiterFlash(float revLimiterCut, float timeS, float hz = 8f)
        {
            if (revLimiterCut <= 0.01f) return false;
            float phase = timeS * hz;
            return (phase - MathUtil.Floor(phase)) < 0.5f;
        }

        /// <summary>Blend 0..1 from a normal rpm colour to the redline colour, starting at warnFraction of the redline.</summary>
        public static float RedlineBlend(float rpm, float redlineRpm, float warnFraction = 0.9f)
        {
            if (redlineRpm <= 0f) return 0f;
            float start = redlineRpm * MathUtil.Clamp01(warnFraction);
            return MathUtil.InverseLerp(start, redlineRpm, rpm);
        }
    }

    public enum BalanceZone { Safe, Caution, Danger }

    /// <summary>
    /// Wheelie balance indicator maths (design §7.7). Pure description of the bike's pitch relative to
    /// the balance point; it never feeds anything back into the physics.
    /// </summary>
    public static class WheelieGaugeMath
    {
        public const float DefaultCautionAt = 0.85f;
        public const float DefaultDangerAt = 1.0f;
        public const float DefaultGaugeTop = 1.3f;

        /// <summary>θ / θ_b, clamped at 0. Returns 0 when the balance point is unknown (≤ 0).</summary>
        public static float NormalizedPitch(float pitchDeg, float balancePointDeg)
        {
            if (balancePointDeg <= 0.01f || float.IsNaN(pitchDeg)) return 0f;
            return MathUtil.Max(0f, pitchDeg / balancePointDeg);
        }

        /// <summary>Pitch recovered from the telemetry pair (balance point, margin): θ = θ_b − margin.</summary>
        public static float PitchFromMargin(float balancePointDeg, float marginDeg) => balancePointDeg - marginDeg;

        /// <summary>Marker position 0 (bottom, both wheels down) .. 1 (top of the gauge, gaugeTop × θ_b).</summary>
        public static float Marker01(float normalizedPitch, float gaugeTop = DefaultGaugeTop)
        {
            if (gaugeTop <= 0f) return 0f;
            return MathUtil.Clamp01(normalizedPitch / gaugeTop);
        }

        /// <summary>Position of the fixed balance-point tick on the gauge (0..1).</summary>
        public static float BalanceTick01(float gaugeTop = DefaultGaugeTop) => gaugeTop <= 0f ? 1f : MathUtil.Clamp01(1f / gaugeTop);

        public static BalanceZone Zone(float normalizedPitch, float cautionAt = DefaultCautionAt, float dangerAt = DefaultDangerAt)
        {
            if (normalizedPitch >= dangerAt) return BalanceZone.Danger;
            if (normalizedPitch >= cautionAt) return BalanceZone.Caution;
            return BalanceZone.Safe;
        }

        /// <summary>
        /// Colour blend 0..2: 0 = the safe colour (white, design §7.7), 1 = amber (at cautionAt), 2 = red (at
        /// dangerAt). The safe colour starts shifting toward amber at cautionAt − rampWidth so the change is
        /// readable before the threshold.
        /// </summary>
        public static float ColorBlend(float normalizedPitch, float cautionAt = DefaultCautionAt, float dangerAt = DefaultDangerAt, float rampWidth = 0.25f)
        {
            if (normalizedPitch >= dangerAt) return 2f;
            if (normalizedPitch >= cautionAt) return 1f + MathUtil.InverseLerp(cautionAt, dangerAt, normalizedPitch);
            float start = cautionAt - MathUtil.Max(0.01f, rampWidth);
            return MathUtil.InverseLerp(start, cautionAt, normalizedPitch);
        }

        /// <summary>Fades the gauge in over fadeInS when active and out over fadeOutS when not. Returns the new alpha.</summary>
        public static float StepVisibility(float alpha, bool active, float dt, float fadeInS = 0.1f, float fadeOutS = 0.6f)
        {
            float target = active ? 1f : 0f;
            float rate = active ? 1f / MathUtil.Max(0.001f, fadeInS) : 1f / MathUtil.Max(0.001f, fadeOutS);
            return MathUtil.MoveTowards(alpha, target, rate * MathUtil.Max(0f, dt));
        }
    }
}
