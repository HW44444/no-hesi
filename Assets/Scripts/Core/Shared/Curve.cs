using System;
using System.Collections.Generic;

namespace NoHesi.Core
{
    /// <summary>
    /// Piecewise-linear curve with sorted keys. Used for torque curves, grip curves,
    /// difficulty ramps and rain/grip relationships. Engine-independent replacement
    /// for AnimationCurve; the Runtime layer can convert to/from AnimationCurve.
    /// </summary>
    [Serializable]
    public sealed class Curve
    {
        public float[] keysX;
        public float[] keysY;

        public Curve() { keysX = Array.Empty<float>(); keysY = Array.Empty<float>(); }

        public Curve(params (float x, float y)[] keys)
        {
            var list = new List<(float x, float y)>(keys);
            list.Sort((a, b) => a.x.CompareTo(b.x));
            keysX = new float[list.Count];
            keysY = new float[list.Count];
            for (int i = 0; i < list.Count; i++) { keysX[i] = list[i].x; keysY[i] = list[i].y; }
        }

        public static Curve Linear(float x0, float y0, float x1, float y1) => new Curve((x0, y0), (x1, y1));
        public static Curve Constant(float y) => new Curve((0f, y), (1f, y));

        public int KeyCount => keysX?.Length ?? 0;
        public float MinX => KeyCount > 0 ? keysX[0] : 0f;
        public float MaxX => KeyCount > 0 ? keysX[KeyCount - 1] : 0f;

        /// <summary>Evaluates the curve, clamping outside the key range.</summary>
        public float Evaluate(float x)
        {
            int n = KeyCount;
            if (n == 0) return 0f;
            if (n == 1 || x <= keysX[0]) return keysY[0];
            if (x >= keysX[n - 1]) return keysY[n - 1];
            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (keysX[mid] <= x) lo = mid; else hi = mid;
            }
            float span = keysX[hi] - keysX[lo];
            float t = span <= MathUtil.Epsilon ? 0f : (x - keysX[lo]) / span;
            return keysY[lo] + (keysY[hi] - keysY[lo]) * t;
        }

        public Curve Scaled(float xScale, float yScale)
        {
            var c = new Curve { keysX = (float[])keysX.Clone(), keysY = (float[])keysY.Clone() };
            for (int i = 0; i < c.keysX.Length; i++) { c.keysX[i] *= xScale; c.keysY[i] *= yScale; }
            return c;
        }

        public Curve Clone() => new Curve { keysX = (float[])keysX.Clone(), keysY = (float[])keysY.Clone() };
    }
}
