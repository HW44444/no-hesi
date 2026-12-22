using System;

namespace NoHesi.Core
{
    /// <summary>
    /// Piecewise-linear curve with sorted keys. Used for torque curves, grip curves,
    /// difficulty ramps and rain/grip relationships. Engine-independent replacement
    /// for AnimationCurve; the Runtime layer can convert to/from AnimationCurve.
    /// <para>
    /// Two keys with the same x make a step: below that x the curve runs into the first key's value, at and above
    /// it the second key's value holds. Keys given to the constructor are sorted by x with a stable sort, so the
    /// order in which the two keys of a step were written is the order they keep.
    /// </para>
    /// </summary>
    [Serializable]
    public sealed class Curve
    {
        public float[] keysX;
        public float[] keysY;

        public Curve() { keysX = Array.Empty<float>(); keysY = Array.Empty<float>(); }

        public Curve(params (float x, float y)[] keys)
        {
            int n = keys?.Length ?? 0;
            keysX = new float[n];
            keysY = new float[n];
            // Insertion sort: stable (a step keeps its two keys in the order written) and the key counts are tiny.
            for (int i = 0; i < n; i++)
            {
                float x = keys[i].x, y = keys[i].y;
                int j = i - 1;
                while (j >= 0 && keysX[j] > x) { keysX[j + 1] = keysX[j]; keysY[j + 1] = keysY[j]; j--; }
                keysX[j + 1] = x; keysY[j + 1] = y;
            }
        }

        public static Curve Linear(float x0, float y0, float x1, float y1) => new Curve((x0, y0), (x1, y1));
        public static Curve Constant(float y) => new Curve((0f, y), (1f, y));

        /// <summary>Number of usable keys: the shorter of the two arrays, so a hand-edited asset with unequal arrays cannot index out of range.</summary>
        public int KeyCount
        {
            get
            {
                if (keysX == null || keysY == null) return 0;
                return keysX.Length < keysY.Length ? keysX.Length : keysY.Length;
            }
        }

        public float MinX => KeyCount > 0 ? keysX[0] : 0f;
        public float MaxX => KeyCount > 0 ? keysX[KeyCount - 1] : 0f;

        /// <summary>Evaluates the curve, clamping outside the key range. Allocation-free.</summary>
        public float Evaluate(float x)
        {
            int n = KeyCount;
            if (n == 0) return 0f;
            if (n == 1 || x < keysX[0]) return keysY[0];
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

        /// <summary>Copy with every key's x and y multiplied. A negative xScale mirrors the curve; the keys are re-sorted.</summary>
        public Curve Scaled(float xScale, float yScale)
        {
            int n = KeyCount;
            var keys = new (float x, float y)[n];
            for (int i = 0; i < n; i++) keys[i] = (keysX[i] * xScale, keysY[i] * yScale);
            return new Curve(keys);
        }

        public Curve Clone()
        {
            int n = KeyCount;
            var c = new Curve { keysX = new float[n], keysY = new float[n] };
            if (n > 0) { Array.Copy(keysX, c.keysX, n); Array.Copy(keysY, c.keysY, n); }
            return c;
        }
    }
}
