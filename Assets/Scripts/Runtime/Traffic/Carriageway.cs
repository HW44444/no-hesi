using NoHesi.Core;
using NoHesi.Core.Traffic;
using NoHesi.Environment;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>
    /// What traffic needs to know about the road beyond <see cref="IRoadNetwork"/>: the oncoming carriageway, how many
    /// lanes are closed next to the median, the archetype and the taper length. The Environment area's
    /// <see cref="RoadNetwork"/> answers all of it. A stand-in road (skid pad, tests) has one carriageway whose lanes
    /// only come and go on the right, no streets and no oncoming traffic.
    /// </summary>
    public static class Carriageway
    {
        /// <summary>True when the road has an oncoming carriageway.</summary>
        public static bool HasOppositeLanes(IRoadNetwork road) => road is RoadNetwork;

        /// <summary>Sample of one of the two carriageways at a distance along the road, in its own direction of travel.</summary>
        public static RoadSample Sample(IRoadNetwork road, float distanceAlong, bool oncoming)
        {
            if (!oncoming) return road.SampleAt(distanceAlong);
            return road is RoadNetwork network ? network.SampleOpposite(distanceAlong) : default;
        }

        /// <summary>
        /// True where the road archetype carries oncoming traffic (design §9.2: city streets and boulevards; highways are
        /// median-separated).
        /// </summary>
        public static bool HasOncomingTraffic(IRoadNetwork road, float distanceAlong) => road is RoadNetwork network && network.HasOncomingTrafficAt(distanceAlong);

        /// <summary>True on city streets and boulevards.</summary>
        public static bool IsStreet(IRoadNetwork road, float distanceAlong) => road is RoadNetwork network && RoadArchetype.IsStreet(network.SegmentKindAt(distanceAlong));

        /// <summary>Lanes closed between the median and lane 0 at a distance: the same number for both carriageways, which mirror each other.</summary>
        public static int InsetLanes(IRoadNetwork road, float distanceAlong)
        {
            if (!(road is RoadNetwork network) || network.Spline == null) return 0;
            RoadSplineSample s = default;
            if (!network.Spline.SampleAt(distanceAlong, ref s)) return 0;
            return LaneFrame.InsetLanes(s.CenterOffset, network.Spline.MedianHalfWidth, network.Spline.LaneWidth, s.LaneCount);
        }

        /// <summary>Width of the median, which separates the two carriageways' lane frames (m); +∞ without an oncoming carriageway.</summary>
        public static float MedianWidth(IRoadNetwork road) => road is RoadNetwork network && network.Spline != null ? 2f * network.Spline.MedianHalfWidth : float.PositiveInfinity;

        /// <summary>Length of the road's lane-drop tapers, or the fallback for a road that does not say.</summary>
        public static float TaperLength(IRoadNetwork road, float fallback) => road is RoadNetwork network ? network.taperLengthM : fallback;
    }
}
