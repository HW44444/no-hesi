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
    /// than |lenA − lenB| folds the chain as far as it can. SolveAbove additionally keeps the middle joint clear of a plane.
    /// </summary>
    public static class TwoBoneIk
    {
        public static PhysicsVec3 Solve(PhysicsVec3 root, PhysicsVec3 target, PhysicsVec3 pole, float lenA, float lenB)
        {
            Circle(root, target, pole, lenA, lenB, out PhysicsVec3 centre, out _, out PhysicsVec3 bend, out float radius);
            return centre + bend * radius;
        }

        /// <summary>
        /// As Solve, but the middle joint is kept at least 'minHeight' along 'up' (a unit vector; height = Dot(point, up)),
        /// e.g. a knee or an elbow above the road. The joint can sit anywhere on a circle around the root→target line; when
        /// the pole's choice is too low it is turned about that line towards 'up', on the side the pole asked for, just
        /// far enough to clear. Bone lengths are untouched. When even the top of the circle is too low the top is returned.
        /// </summary>
        public static PhysicsVec3 SolveAbove(PhysicsVec3 root, PhysicsVec3 target, PhysicsVec3 pole, float lenA, float lenB, PhysicsVec3 up, float minHeight)
        {
            Circle(root, target, pole, lenA, lenB, out PhysicsVec3 centre, out PhysicsVec3 dir, out PhysicsVec3 bend, out float radius);
            PhysicsVec3 mid = centre + bend * radius;
            if (radius <= 1e-5f || CrashVec.Dot(mid, up) >= minHeight) return mid;

            // The direction on the circle that gains height fastest, and how much of 'up' it carries.
            PhysicsVec3 rise = up - dir * CrashVec.Dot(up, dir);
            float riseGain = rise.Magnitude;
            if (riseGain < 1e-4f) return mid;                       // the chain is vertical: the whole circle is at one height
            rise = rise * (1f / riseGain);
            float centreHeight = CrashVec.Dot(centre, up);
            float cosNeeded = (minHeight - centreHeight) / (radius * riseGain);
            if (cosNeeded >= 1f) return centre + rise * radius;     // cannot clear: as high as it goes
            // 'side' is perpendicular to both the chain and 'up', so moving along it does not change the height.
            PhysicsVec3 side = CrashVec.Cross(dir, rise);
            float sideSign = CrashVec.Dot(bend, side) >= 0f ? 1f : -1f;
            float sinNeeded = MathUtil.Sqrt(MathUtil.Max(0f, 1f - cosNeeded * cosNeeded));
            return centre + (rise * cosNeeded + side * (sideSign * sinNeeded)) * radius;
        }

        /// <summary>The circle the middle joint can lie on (centre on the root→target line, radius) and the unit direction
        /// from the centre that the pole selects.</summary>
        static void Circle(PhysicsVec3 root, PhysicsVec3 target, PhysicsVec3 pole, float lenA, float lenB,
            out PhysicsVec3 centre, out PhysicsVec3 dir, out PhysicsVec3 bend, out float radius)
        {
            lenA = MathUtil.Max(0.001f, lenA);
            lenB = MathUtil.Max(0.001f, lenB);
            PhysicsVec3 d = target - root;
            float dist = d.Magnitude;
            dir = dist > MathUtil.Epsilon ? d * (1f / dist) : new PhysicsVec3(0f, -1f, 0f);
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
            bend = p.Magnitude > 1e-4f ? CrashVec.Normalized(p) : CrashVec.AnyPerpendicular(dir);

            centre = root + dir * (lenA * cosA);
            radius = lenA * sinA;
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

        /// <summary>The same pose with another torso pitch (the head keeps looking down the road from it).</summary>
        public Output WithTorsoPitch(Output o, float torsoPitchDeg)
        {
            o.TorsoPitchDeg = MathUtil.Clamp(torsoPitchDeg, -Config.MaxTorsoPitchDeg, Config.MaxTorsoPitchDeg);
            o.HeadPitchDeg = -o.TorsoPitchDeg * Config.HeadLookAhead;
            return o;
        }

        /// <summary>
        /// The torso pitch closest to 'torsoPitchDeg' at which the hands still reach the bars. The shoulders swing on a
        /// circle of radius 'shoulderRadiusM' about the torso's pivot (pitch 0 = straight up, + = forward); the hand is
        /// 'handUpM' above and 'handForwardM' ahead of that pivot and 'lateralM' to the side of the shoulder; the arm
        /// spans at most 'maxReachM'. A rider sitting back and upright (the wheelie pose) would otherwise leave the
        /// bars out of the arms' reach and the gloves hanging in the air short of them: the torso is brought forward
        /// until the arms are just short of straight, which is how a wheelie is actually ridden. When the bars cannot be
        /// reached at any pitch the result points the shoulders straight at them.
        /// </summary>
        public static float TorsoPitchForReach(float torsoPitchDeg, float shoulderRadiusM, float handUpM, float handForwardM, float lateralM, float maxReachM)
        {
            float distance = MathUtil.Sqrt(handUpM * handUpM + handForwardM * handForwardM);
            float radius = MathUtil.Abs(shoulderRadiusM);
            if (distance < 1e-4f || radius < 1e-4f) return torsoPitchDeg;
            float towardsHandDeg = MathUtil.Atan2(handForwardM, handUpM) * MathUtil.Rad2Deg;
            float planar2 = maxReachM * maxReachM - lateralM * lateralM;        // reach left in the pitch plane
            if (maxReachM <= 0f || planar2 <= 0f) return towardsHandDeg;
            // |shoulder − hand|² = r² + d² − 2·r·d·cos(pitch − towardsHand) must not exceed planar².
            float cosLimit = (radius * radius + distance * distance - planar2) / (2f * radius * distance);
            if (cosLimit <= -1f) return torsoPitchDeg;                           // reachable at any pitch
            if (cosLimit >= 1f) return towardsHandDeg;                           // out of reach at every pitch
            float halfWindowDeg = MathUtil.Acos(cosLimit) * MathUtil.Rad2Deg;
            return MathUtil.Clamp(torsoPitchDeg, towardsHandDeg - halfWindowDeg, towardsHandDeg + halfWindowDeg);
        }
    }
}
