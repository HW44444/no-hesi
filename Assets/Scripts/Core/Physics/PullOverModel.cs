namespace NoHesi.Core
{
    /// <summary>
    /// The rider once the run is over without a crash (caught by the police): throttle shut, a firm but unhurried stop, and
    /// just enough steering to stay in the lane until the bike stands. The player's controls work the summary menu by then,
    /// so somebody has to ride. Produces an ordinary <see cref="RiderInput"/>: the bike is still ridden by the physics.
    /// <para>
    /// Path: the road's own curvature, corrected towards the held line as a critically damped second-order system over the
    /// distance covered in PathTimeS. Steer: the share of the full-steer lean curve that gives the lean this curvature needs.
    /// Brakes: the torque for DecelMs2, eased off with the lean so the tyres keep their grip for the corner (a bike braked
    /// hard at 40° goes down).
    /// </para>
    /// </summary>
    public sealed class PullOverModel
    {
        public struct Settings
        {
            /// <summary>Deceleration asked of the brakes on an upright bike (m/s²).</summary>
            public float DecelMs2;
            /// <summary>Share of that braking done by the front wheel (0..1).</summary>
            public float FrontShare;
            /// <summary>Lean (deg) at which the brakes are released completely; they ease off in proportion below it.</summary>
            public float BrakeReleaseLeanDeg;
            /// <summary>The bike is brought back to its line over the distance ridden in this time (s).</summary>
            public float PathTimeS;
            /// <summary>Shortest such distance (m), so walking pace does not turn it into a wobble.</summary>
            public float MinPathM;
            /// <summary>Largest lean asked for (deg).</summary>
            public float MaxLeanDeg;

            public static Settings Default => new Settings
            {
                DecelMs2 = 4f,
                FrontShare = 0.7f,
                BrakeReleaseLeanDeg = 50f,
                PathTimeS = 1.2f,
                MinPathM = 10f,
                MaxLeanDeg = 42f,
            };
        }

        public struct Input
        {
            public float SpeedMs;
            public float LeanDeg;
            /// <summary>False = no road under the bike: it is held upright and braked in a straight line.</summary>
            public bool OnRoad;
            /// <summary>Curvature of the road at the bike (1/m, + = right).</summary>
            public float RoadCurvature;
            /// <summary>Heading of the bike relative to the road (rad, + = pointing right of it).</summary>
            public float HeadingErrorRad;
            /// <summary>Distance from the line to hold (m, + = right of it).</summary>
            public float LineErrorM;
            /// <summary>Lean (deg) the lean model commands for full steer at this speed (LeanModel.TargetLeanDeg(1, v, 1)).</summary>
            public float FullSteerLeanDeg;
        }

        public Settings Config { get; set; }

        public PullOverModel() : this(Settings.Default) { }
        public PullOverModel(Settings settings) { Config = settings; }

        /// <summary>Path curvature (1/m, + = right) that keeps the bike on its line.</summary>
        public float PathCurvature(in Input i)
        {
            if (!i.OnRoad) return 0f;
            float length = MathUtil.Max(MathUtil.Max(1f, Config.MinPathM), MathUtil.Max(0f, i.SpeedMs) * Config.PathTimeS);
            float w = 1f / length;
            return i.RoadCurvature - 2f * w * MathUtil.Sin(i.HeadingErrorRad) - w * w * i.LineErrorM;
        }

        /// <summary>Steer input −1..1 whose lean target turns the bike along PathCurvature.</summary>
        public float Steer(in Input i)
        {
            float v = MathUtil.Max(0f, i.SpeedMs);
            float limit = MathUtil.Tan(MathUtil.Clamp(Config.MaxLeanDeg, 1f, 80f) * MathUtil.Deg2Rad);
            float tan = MathUtil.Clamp(v * v * PathCurvature(in i) / MathUtil.Gravity, -limit, limit);
            float full = MathUtil.Tan(MathUtil.Clamp(i.FullSteerLeanDeg, 1f, 80f) * MathUtil.Deg2Rad);
            return MathUtil.Clamp(tan / full, -1f, 1f);
        }

        /// <summary>The whole input for this step.</summary>
        public RiderInput Ride(in Input i, BikeSpec spec)
        {
            var o = RiderInput.None;
            o.Steer = Steer(in i);
            float ease = 1f - MathUtil.Clamp01(MathUtil.Abs(i.LeanDeg) / MathUtil.Max(1f, Config.BrakeReleaseLeanDeg));
            float torque = spec.TotalMassKg * MathUtil.Max(0f, Config.DecelMs2) * MathUtil.Max(0.05f, spec.wheelRadiusM) * ease;
            float share = MathUtil.Clamp01(Config.FrontShare);
            o.FrontBrake = MathUtil.Clamp01(torque * share / MathUtil.Max(1f, spec.frontBrakeTorqueNm));
            o.RearBrake = MathUtil.Clamp01(torque * (1f - share) / MathUtil.Max(1f, spec.rearBrakeTorqueNm));
            return o;
        }
    }
}
