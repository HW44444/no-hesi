namespace NoHesi.Core
{
    /// <summary>
    /// Ground clearance of the frame at lean. The bike pivots about the tyre contact line (the WheelCollider contact has no
    /// tyre width), so a frame box of half-width w whose lower edge sits b above the road at rest touches down when
    /// (b − compression)·cos(lean) = w·sin(lean). MotorcycleBuilder uses this to place the frame collider so that it
    /// clears the road up to the spec's maximum lean plus a margin: before that the tyres, not a collider edge, decide
    /// what the bike does (design §6.2: hard parts touch down only beyond the lean limit).
    /// </summary>
    public static class ChassisGeometry
    {
        /// <summary>
        /// How much further the suspension compresses in a steady corner at a lean angle than at rest (m): the load along
        /// the bike's own axis grows to weight / cos(lean), so each end sinks by its static sag × (1/cos(lean) − 1), limited
        /// by the travel that is left. The larger of the two ends is returned (the lower edge of the frame follows it).
        /// </summary>
        public static float CorneringCompressionM(BikeSpec spec, float leanDeg)
        {
            float lean = MathUtil.Min(MathUtil.Abs(leanDeg), 80f) * MathUtil.Deg2Rad;
            float extra = 1f / MathUtil.Cos(lean) - 1f;
            float weight = spec.TotalMassKg * MathUtil.Gravity;
            float front = weight * MathUtil.Clamp01(spec.cgRearFraction);
            float rear = weight - front;
            return MathUtil.Max(EndCompression(front, spec.frontSpringN, spec.frontTravelM, extra),
                                EndCompression(rear, spec.rearSpringN, spec.rearTravelM, extra));
        }

        /// <summary>Static sag of one end (m) as MotorcycleBuilder sets it: load / spring, at most 80 % of the travel.</summary>
        public static float StaticSagM(float staticLoadN, float springNPerM, float travelM)
        {
            travelM = MathUtil.Max(0.02f, travelM);
            return MathUtil.Clamp(staticLoadN / MathUtil.Max(1000f, springNPerM), 0f, travelM * 0.8f);
        }

        static float EndCompression(float staticLoadN, float springNPerM, float travelM, float extraLoadFraction)
        {
            travelM = MathUtil.Max(0.02f, travelM);
            float sag = StaticSagM(staticLoadN, springNPerM, travelM);
            return MathUtil.Min(sag * extraLoadFraction, travelM - sag);
        }

        /// <summary>Height (m) of the lower outer edge of a frame box above the road at a lean angle; negative = it digs in.</summary>
        public static float FrameEdgeClearanceM(float frameBottomM, float frameWidthM, float leanDeg, float compressionM)
        {
            float lean = MathUtil.Abs(leanDeg) * MathUtil.Deg2Rad;
            return (frameBottomM - compressionM) * MathUtil.Cos(lean) - 0.5f * frameWidthM * MathUtil.Sin(lean);
        }

        /// <summary>Lowest the bottom of a frame box of this width may sit (m above the road at rest) for its edge to clear
        /// the road up to clearLeanDeg, cornering compression included.</summary>
        public static float MinFrameBottomM(BikeSpec spec, float frameWidthM, float clearLeanDeg)
        {
            float lean = MathUtil.Clamp(clearLeanDeg, 0f, 80f);
            return 0.5f * MathUtil.Max(0f, frameWidthM) * MathUtil.Tan(lean * MathUtil.Deg2Rad) + CorneringCompressionM(spec, lean);
        }
    }
}
