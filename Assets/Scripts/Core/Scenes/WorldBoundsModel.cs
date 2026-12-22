namespace NoHesi.Core.Scenes
{
    /// <summary>
    /// Decides when the player has left the world: fallen below the floor (through a gap, off a bridge) or been
    /// off the drivable surface for longer than the grace period (design.md §2.4: off-road for more than 3 s
    /// counts as a crash). Stepped by the gameplay PlayerTracker with the road sample of the bike. "Off the drivable
    /// surface" is judged against the whole paved cross-section (both carriageways, the median between them and the
    /// cross-street stubs of intersections), not against the player's own carriageway.
    /// </summary>
    public sealed class WorldBoundsModel
    {
        public enum Verdict { None, Fell, OffRoad }

        /// <summary>Altitude below which the bike has fallen off the world (m).</summary>
        public float FloorY = -50f;
        /// <summary>Seconds off the carriageway before the verdict is OffRoad.</summary>
        public float OffRoadGraceS = 3f;
        /// <summary>Lateral allowance beyond the outer lane edge on either side (shoulder and barrier, m).</summary>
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
        /// One frame against a cross-section that is symmetric about the point the offset is measured from (a road
        /// network that only reports its carriageway). <paramref name="sampleValid"/> is false when the road could not be
        /// sampled at all (far away); <paramref name="lateralOffsetM"/> is the signed distance from that centre,
        /// <paramref name="halfWidthM"/> the drivable half width, <paramref name="heightAboveRoadM"/> the bike altitude
        /// minus the road surface altitude.
        /// </summary>
        public Verdict Step(float dt, float altitudeY, bool sampleValid, float lateralOffsetM, float halfWidthM, float heightAboveRoadM)
            => Step(dt, altitudeY, sampleValid, lateralOffsetM, halfWidthM, halfWidthM, heightAboveRoadM);

        /// <summary>
        /// One frame against the whole drivable cross-section: <paramref name="offsetFromCentrelineM"/> is the signed
        /// distance from the road's centreline (+ = right, the player's side), <paramref name="leftExtentM"/> and
        /// <paramref name="rightExtentM"/> how far the drivable surface reaches on either side of it (see
        /// <see cref="Drivable"/>). The margin is added to both.
        /// </summary>
        public Verdict Step(float dt, float altitudeY, bool sampleValid, float offsetFromCentrelineM, float leftExtentM, float rightExtentM, float heightAboveRoadM)
        {
            if (latched) return Verdict.None;
            if (altitudeY < FloorY)
            {
                latched = true;
                return Verdict.Fell;
            }
            float margin = MathUtil.Max(0f, OffRoadMarginM);
            bool off = !sampleValid
                       || offsetFromCentrelineM > MathUtil.Max(0f, rightExtentM) + margin
                       || offsetFromCentrelineM < -(MathUtil.Max(0f, leftExtentM) + margin)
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

        /// <summary>
        /// How far the drivable surface reaches either side of the road centreline at one point of a segment. The road
        /// is built mirrored about its centreline: median, closed-lane insets and the carriageway out to
        /// <paramref name="outerEdgeM"/> on the player's side, the same again for the oncoming direction. On city
        /// streets and boulevards nothing separates the two (design §9.2: the player crosses the centre line there),
        /// and on a highway the surface beyond the median barrier is still road, so both sides always count. Where a
        /// street has an intersection, the paved cross-street stub (shoulder + stub length) extends the side it is on.
        /// </summary>
        public static DrivableExtent Drivable(float outerEdgeM, RoadSegmentPlan plan, float segmentLengthM, float offsetInSegmentM,
            float shoulderM, float crossStreetWidthM, float crossStreetLengthM)
        {
            float outer = MathUtil.Max(0f, outerEdgeM);
            var e = new DrivableExtent { LeftM = outer, RightM = outer };
            if (RoadIntersections.Count(plan, segmentLengthM) <= 0) return e;
            float halfMouth = MathUtil.Max(1f, crossStreetWidthM) * 0.5f;
            if (RoadIntersections.DistanceToNearest(plan, segmentLengthM, offsetInSegmentM) > halfMouth) return e;
            float stub = outer + MathUtil.Max(0f, shoulderM) + MathUtil.Max(0f, crossStreetLengthM);
            if (RoadArchetype.HasCrossStreet(plan.Kind, LaneSide.Left)) e.LeftM = stub;
            if (RoadArchetype.HasCrossStreet(plan.Kind, LaneSide.Right)) e.RightM = stub;
            return e;
        }
    }

    /// <summary>Reach of the drivable surface left and right of the road centreline (m, both positive).</summary>
    public struct DrivableExtent
    {
        public float LeftM;
        public float RightM;
    }
}
