using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Environment
{
    /// <summary>Conversions between Inspector AnimationCurves and the engine-independent Core Curve.</summary>
    public static class EnvironmentCurves
    {
        /// <summary>Builds a Core curve by sampling the AnimationCurve between its first and last key (piecewise linear).</summary>
        public static Curve ToCore(AnimationCurve curve, int samples = 16)
        {
            if (curve == null || curve.length == 0) return Curve.Constant(0f);
            if (curve.length == 1) return Curve.Constant(curve[0].value);
            int n = Mathf.Max(2, samples);
            float x0 = curve[0].time, x1 = curve[curve.length - 1].time;
            var c = new Curve { keysX = new float[n], keysY = new float[n] };
            for (int i = 0; i < n; i++)
            {
                float x = Mathf.Lerp(x0, x1, i / (float)(n - 1));
                c.keysX[i] = x;
                c.keysY[i] = curve.Evaluate(x);
            }
            return c;
        }

        /// <summary>Linear AnimationCurve through the given points (tangents flattened to linear segments).</summary>
        public static AnimationCurve Linear(params (float x, float y)[] points)
        {
            var keys = new Keyframe[points.Length];
            for (int i = 0; i < points.Length; i++) keys[i] = new Keyframe(points[i].x, points[i].y);
            var c = new AnimationCurve(keys);
            for (int i = 0; i < keys.Length; i++)
            {
                float inT = i > 0 ? (keys[i].value - keys[i - 1].value) / Mathf.Max(1e-5f, keys[i].time - keys[i - 1].time) : 0f;
                float outT = i < keys.Length - 1 ? (keys[i + 1].value - keys[i].value) / Mathf.Max(1e-5f, keys[i + 1].time - keys[i].time) : 0f;
                var k = keys[i];
                k.inTangent = inT;
                k.outTangent = outT;
                c.MoveKey(i, k);
            }
            return c;
        }

        /// <summary>AnimationCurve mirroring a Core curve.</summary>
        public static AnimationCurve FromCore(Curve curve)
        {
            if (curve == null || curve.KeyCount == 0) return Linear((0f, 0f), (1f, 0f));
            var pts = new (float x, float y)[curve.KeyCount];
            for (int i = 0; i < curve.KeyCount; i++) pts[i] = (curve.keysX[i], curve.keysY[i]);
            return Linear(pts);
        }
    }
}
