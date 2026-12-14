namespace NoHesi.Core.Scenes
{
    /// <summary>
    /// Decides when the player has left the world: fallen below the floor (through a gap, off a bridge) or been
    /// off the drivable surface for longer than the grace period (design.md §2.4: off-road for more than 3 s
    /// counts as a crash). Stepped by the gameplay PlayerTracker with the road sample of the bike.
    /// </summary>
    public sealed class WorldBoundsModel
    {
        public enum Verdict { None, Fell, OffRoad }

        /// <summary>Altitude below which the bike has fallen off the world (m).</summary>
        public float FloorY = -50f;
        /// <summary>Seconds off the carriageway before the verdict is OffRoad.</summary>
        public float OffRoadGraceS = 3f;
        /// <summary>Lateral allowance beyond the carriageway half width (shoulders, m).</summary>
        public float OffRoadMarginM = 4f;
        /// <summary>Height above the road surface beyond which the bike is airborne/off the surface (m).</summary>
        public float MaxHeightAboveRoadM = 6f;

        float offRoadTimer;
        bool latched;

        /// <summary>Seconds accumulated off the road (drains instantly when back on it).</summary>
        public float OffRoadTimerS => offRoadTimer;
        /// <summary>True once a verdict was returned; Reset clears it.</summary>
        public bool Latched => latched;

        public void Reset()
        {
            offRoadTimer = 0f;
            latched = false;
        }

        /// <summary>
        /// One frame. <paramref name="sampleValid"/> is false when the road could not be sampled at all (far away);
        /// <paramref name="lateralOffsetM"/> is the signed distance from the carriageway centre, <paramref name="halfWidthM"/>
        /// the carriageway half width, <paramref name="heightAboveRoadM"/> the bike altitude minus the road surface altitude.
        /// </summary>
        public Verdict Step(float dt, float altitudeY, bool sampleValid, float lateralOffsetM, float halfWidthM, float heightAboveRoadM)
        {
            if (latched) return Verdict.None;
            if (altitudeY < FloorY)
            {
                latched = true;
                return Verdict.Fell;
            }
            bool off = !sampleValid
                       || MathUtil.Abs(lateralOffsetM) > MathUtil.Max(0f, halfWidthM) + MathUtil.Max(0f, OffRoadMarginM)
                       || heightAboveRoadM > MathUtil.Max(0.5f, MaxHeightAboveRoadM)
                       || heightAboveRoadM < -MathUtil.Max(0.5f, MaxHeightAboveRoadM);
            if (!off)
            {
                offRoadTimer = 0f;
                return Verdict.None;
            }
            offRoadTimer += MathUtil.Max(0f, dt);
            if (offRoadTimer >= MathUtil.Max(0f, OffRoadGraceS))
            {
                latched = true;
                return Verdict.OffRoad;
            }
            return Verdict.None;
        }
    }
}
