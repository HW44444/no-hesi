namespace NoHesi.Core
{
    /// <summary>Vector helpers the crash/rider maths needs beyond what PhysicsVec3 offers.</summary>
    public static class CrashVec
    {
        public static float Dot(PhysicsVec3 a, PhysicsVec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static PhysicsVec3 Cross(PhysicsVec3 a, PhysicsVec3 b)
            => new PhysicsVec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        public static PhysicsVec3 Normalized(PhysicsVec3 v)
        {
            float m = v.Magnitude;
            return m > MathUtil.Epsilon ? v * (1f / m) : PhysicsVec3.Zero;
        }

        /// <summary>Any unit vector perpendicular to 'dir' (which must be non-zero).</summary>
        public static PhysicsVec3 AnyPerpendicular(PhysicsVec3 dir)
        {
            PhysicsVec3 axis = MathUtil.Abs(dir.Y) < 0.9f ? new PhysicsVec3(0f, 1f, 0f) : new PhysicsVec3(1f, 0f, 0f);
            return Normalized(Cross(dir, axis));
        }
    }

    /// <summary>
    /// Analytic two-bone IK (shoulder→elbow→hand, hip→knee→foot). Given the chain root, the target, the lengths of
    /// the two bones and a pole position that says which side the middle joint bends towards, returns the middle
    /// joint position. Unreachable targets put the chain in a straight line towards the target; a target closer
    /// than |lenA − lenB| folds the chain as far as it can.
    /// </summary>
    public static class TwoBoneIk
    {
        public static PhysicsVec3 Solve(PhysicsVec3 root, PhysicsVec3 target, PhysicsVec3 pole, float lenA, float lenB)
        {
            lenA = MathUtil.Max(0.001f, lenA);
            lenB = MathUtil.Max(0.001f, lenB);
            PhysicsVec3 d = target - root;
            float dist = d.Magnitude;
            PhysicsVec3 dir = dist > MathUtil.Epsilon ? d * (1f / dist) : new PhysicsVec3(0f, -1f, 0f);
            float minReach = MathUtil.Abs(lenA - lenB) + 1e-4f;
            float maxReach = lenA + lenB - 1e-4f;
            float reach = MathUtil.Clamp(dist, minReach, maxReach);

            // Law of cosines for the angle at the root between the chain direction and the first bone.
            float cosA = (lenA * lenA + reach * reach - lenB * lenB) / (2f * lenA * reach);
            cosA = MathUtil.Clamp(cosA, -1f, 1f);
            float sinA = MathUtil.Sqrt(MathUtil.Max(0f, 1f - cosA * cosA));

            // Bend plane from the pole: the component of (pole - root) perpendicular to the chain direction.
            PhysicsVec3 p = pole - root;
            p = p - dir * CrashVec.Dot(p, dir);
            PhysicsVec3 bend = p.Magnitude > 1e-4f ? CrashVec.Normalized(p) : CrashVec.AnyPerpendicular(dir);

            return root + dir * (lenA * cosA) + bend * (lenA * sinA);
        }
    }

    /// <summary>
    /// Mounted rider pose from the riding state: where the pelvis sits relative to the seat anchor and how the
    /// torso and head are angled. Rider weight forward (+1) puts the torso over the tank; weight back (−1) tucks
    /// the rider low and back; the torso hangs into the lean while the head counter-rolls to keep the horizon
    /// level and looks ahead. Angles are relative to the bike (deg): pitch + forward, roll + right, yaw + right.
    /// </summary>
    public sealed class RiderPoseModel
    {
        public struct Settings
        {
            /// <summary>Torso pitch forward from vertical with a neutral rider (deg).</summary>
            public float BaseTorsoPitchDeg;
            /// <summary>Extra forward pitch at rider weight +1 (deg).</summary>
            public float ForwardPitchDeg;
            /// <summary>Pitch removed (leaning back) at rider weight −1 (deg).</summary>
            public float BackPitchDeg;
            /// <summary>Pelvis slides this far forward at +1 and back at −1 (m).</summary>
            public float PelvisShiftM;
            /// <summary>Pelvis drops this far at −1 (the tuck), m.</summary>
            public float TuckDropM;
            /// <summary>Fraction of the lean the torso adds as hang-off roll (relative to the bike).</summary>
            public float HangOffFraction;
            /// <summary>Fraction of the lean the head rolls back towards level (world head roll = lean × (1 − this)).</summary>
            public float HeadCounterRoll;
            /// <summary>Fraction of the torso pitch the head cancels so it looks down the road.</summary>
            public float HeadLookAhead;
            /// <summary>Head yaw into the corner per degree of lean.</summary>
            public float HeadYawPerLeanDeg;
            /// <summary>Speed (m/s) from which the rider tucks on their own, and the speed at which the auto tuck is complete.</summary>
            public float AutoTuckStartMs, AutoTuckFullMs;
            /// <summary>Extra forward pitch at a full auto tuck (deg).</summary>
            public float AutoTuckPitchDeg;
            /// <summary>Hard cap on the torso pitch (deg).</summary>
            public float MaxTorsoPitchDeg;

            public static Settings Default => new Settings
            {
                BaseTorsoPitchDeg = 32f,
                ForwardPitchDeg = 22f,
                BackPitchDeg = 14f,
                PelvisShiftM = 0.10f,
                TuckDropM = 0.07f,
                HangOffFraction = 0.3f,
                HeadCounterRoll = 0.6f,
                HeadLookAhead = 0.85f,
                HeadYawPerLeanDeg = 0.15f,
                AutoTuckStartMs = 40f,
                AutoTuckFullMs = 55f,
                AutoTuckPitchDeg = 18f,
                MaxTorsoPitchDeg = 75f,
            };
        }

        public struct Output
        {
            /// <summary>Pelvis offset from the seat anchor (bike local: x right, y up, z forward, m).</summary>
            public PhysicsVec3 PelvisOffset;
            public float TorsoPitchDeg;
            public float TorsoRollDeg;
            /// <summary>Head angles relative to the torso.</summary>
            public float HeadPitchDeg;
            public float HeadRollDeg;
            public float HeadYawDeg;
        }

        public Settings Config;

        public RiderPoseModel() : this(Settings.Default) { }
        public RiderPoseModel(Settings settings) { Config = settings; }

        public Output Compute(float riderWeight, float leanDeg, float speedMs)
        {
            var s = Config;
            float w = MathUtil.Clamp(riderWeight, -1f, 1f);
            float fwd = MathUtil.Max(0f, w);
            float back = MathUtil.Max(0f, -w);

            float autoTuck = w >= 0f ? MathUtil.InverseLerp(s.AutoTuckStartMs, s.AutoTuckFullMs, MathUtil.Abs(speedMs)) : 0f;
            float torsoPitch = s.BaseTorsoPitchDeg + fwd * s.ForwardPitchDeg - back * s.BackPitchDeg + autoTuck * s.AutoTuckPitchDeg;
            torsoPitch = MathUtil.Clamp(torsoPitch, -s.MaxTorsoPitchDeg, s.MaxTorsoPitchDeg);

            float torsoRoll = leanDeg * s.HangOffFraction;
            // World head roll should be lean × (1 − counterRoll); relative to the torso that is minus the bike lean, minus the hang-off.
            float headRollWorld = leanDeg * (1f - s.HeadCounterRoll);
            float headRoll = headRollWorld - leanDeg - torsoRoll;

            return new Output
            {
                PelvisOffset = new PhysicsVec3(0f, -s.TuckDropM * back, s.PelvisShiftM * w),
                TorsoPitchDeg = torsoPitch,
                TorsoRollDeg = torsoRoll,
                HeadPitchDeg = -torsoPitch * s.HeadLookAhead,
                HeadRollDeg = headRoll,
                HeadYawDeg = leanDeg * s.HeadYawPerLeanDeg,
            };
        }
    }
}
