using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>
    /// Traffic's questions about the road's cross-section, answered by any <see cref="IRoadNetwork"/>: either carriageway by
    /// direction, and the rules traffic derives from the road archetype.
    /// </summary>
    public static class Carriageway
    {
        /// <summary>True when the road has an oncoming carriageway.</summary>
        public static bool HasOppositeLanes(IRoadNetwork road) => road != null && road.HasOppositeCarriageway;

        /// <summary>Sample of one of the two carriageways at a distance along the road, in its own direction of travel.</summary>
        public static RoadSample Sample(IRoadNetwork road, float distanceAlong, bool oncoming) => oncoming ? road.SampleOpposite(distanceAlong) : road.SampleAt(distanceAlong);

        /// <summary>
        /// True where the road archetype carries oncoming traffic (design §9.2: city streets and boulevards; highways are
        /// median-separated).
        /// </summary>
        public static bool HasOncomingTraffic(IRoadNetwork road, float distanceAlong) => HasOppositeLanes(road) && RoadArchetype.HasOncomingTraffic(road.SegmentKindAt(distanceAlong));

        /// <summary>True on city streets and boulevards.</summary>
        public static bool IsStreet(IRoadNetwork road, float distanceAlong) => RoadArchetype.IsStreet(road.SegmentKindAt(distanceAlong));

        /// <summary>Lanes closed between the median and lane 0 at a distance.</summary>
        public static int InsetLanes(IRoadNetwork road, float distanceAlong) => road.ClosedLanesAt(distanceAlong);

        /// <summary>Width of the median, which separates the two carriageways' lane frames (m); +∞ without an oncoming carriageway.</summary>
        public static float MedianWidth(IRoadNetwork road) => road.MedianWidthM;

        /// <summary>Length of the road's lane-drop tapers, or the fallback for a road that does not say.</summary>
        public static float TaperLength(IRoadNetwork road, float fallback) => road.LaneTaperLengthM > 0f ? road.LaneTaperLengthM : fallback;
    }
}
