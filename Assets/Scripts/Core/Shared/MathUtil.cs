using System;

namespace NoHesi.Core
{
    /// <summary>
    /// Engine-independent float math used by every Core model. Mirrors the subset of
    /// UnityEngine.Mathf that the simulation needs so Core never references UnityEngine.
    /// </summary>
    public static class MathUtil
    {
        public const float Pi = 3.14159265358979f;
        public const float TwoPi = Pi * 2f;
        public const float Deg2Rad = Pi / 180f;
        public const float Rad2Deg = 180f / Pi;
        public const float Epsilon = 1e-6f;
        public const float Gravity = 9.81f;

        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        public static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
        public static float InverseLerp(float a, float b, float v) => Math.Abs(b - a) < Epsilon ? 0f : Clamp01((v - a) / (b - a));
        public static float Remap(float v, float inMin, float inMax, float outMin, float outMax) => Lerp(outMin, outMax, InverseLerp(inMin, inMax, v));
        public static float Abs(float v) => v < 0f ? -v : v;
        public static float Sign(float v) => v < 0f ? -1f : 1f;
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static float Sqrt(float v) => (float)Math.Sqrt(v);
        public static float Pow(float v, float p) => (float)Math.Pow(v, p);
        public static float Exp(float v) => (float)Math.Exp(v);
        public static float Sin(float v) => (float)Math.Sin(v);
        public static float Cos(float v) => (float)Math.Cos(v);
        public static float Tan(float v) => (float)Math.Tan(v);
        public static float Atan(float v) => (float)Math.Atan(v);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        public static float Asin(float v) => (float)Math.Asin(Clamp(v, -1f, 1f));
        public static float Acos(float v) => (float)Math.Acos(Clamp(v, -1f, 1f));
        public static float Floor(float v) => (float)Math.Floor(v);
        public static float Round(float v) => (float)Math.Round(v);
        public static bool Approximately(float a, float b, float tol = 1e-4f) => Abs(a - b) <= tol;

        /// <summary>Smooth hermite interpolation of t in [0,1].</summary>
        public static float SmoothStep(float t) { t = Clamp01(t); return t * t * (3f - 2f * t); }

        public static float MoveTowards(float current, float target, float maxDelta)
        {
            if (Abs(target - current) <= maxDelta) return target;
            return current + Sign(target - current) * maxDelta;
        }

        /// <summary>
        /// Exponential decay towards target that is frame-rate independent. A step of no duration (dt &lt;= 0, a paused
        /// frame) or a rate of zero or less leaves the value where it is, also for an infinite rate (0 · ∞ is NaN).
        /// </summary>
        public static float Damp(float current, float target, float lambda, float dt)
        {
            if (!(dt > 0f) || !(lambda > 0f)) return current;
            return Lerp(current, target, 1f - Exp(-lambda * dt));
        }

        /// <summary>
        /// Critically damped spring; equivalent to UnityEngine.Mathf.SmoothDamp. A step of no duration (dt &lt;= 0, which is
        /// what Time.deltaTime is while the game is paused) changes neither the value nor the velocity.
        /// </summary>
        public static float SmoothDamp(float current, float target, ref float velocity, float smoothTime, float dt, float maxSpeed = float.PositiveInfinity)
        {
            if (!(dt > 0f)) return current;
            smoothTime = Max(0.0001f, smoothTime);
            float omega = 2f / smoothTime;
            float x = omega * dt;
            float exp = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
            float change = current - target;
            float originalTo = target;
            float maxChange = maxSpeed * smoothTime;
            change = Clamp(change, -maxChange, maxChange);
            target = current - change;
            float temp = (velocity + omega * change) * dt;
            velocity = (velocity - omega * temp) * exp;
            float output = target + (change + temp) * exp;
            if (originalTo - current > 0f == output > originalTo)
            {
                output = originalTo;
                velocity = (output - originalTo) / dt;
            }
            return output;
        }

        /// <summary>Wraps an angle in degrees to [-180, 180).</summary>
        public static float WrapAngle(float deg)
        {
            deg %= 360f;
            if (deg >= 180f) deg -= 360f;
            if (deg < -180f) deg += 360f;
            return deg;
        }

        public static float DeltaAngle(float from, float to) => WrapAngle(to - from);
    }
}
