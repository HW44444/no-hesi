using System;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>
    /// Optional access to the oncoming carriageway. <see cref="IRoadNetwork"/> only exposes the player's
    /// direction of travel; the Environment road network additionally offers
    /// <c>SampleOpposite(float)</c> and <c>OppositeLaneCount(float)</c>. Traffic binds those two members by
    /// name once per road instance (no per-frame reflection, no compile-time dependency on the Environment
    /// area) and disables oncoming traffic when they are absent.
    /// </summary>
    public static class OppositeCarriageway
    {
        static IRoadNetwork bound;
        static Func<float, RoadSample> sampleOpposite;
        static Func<float, int> oppositeLaneCount;

        /// <summary>True when the bound road can describe its oncoming carriageway.</summary>
        public static bool Available(IRoadNetwork road)
        {
            Bind(road);
            return sampleOpposite != null && oppositeLaneCount != null;
        }

        /// <summary>Sample of the oncoming carriageway at a distance along the road, in its own direction of travel.</summary>
        public static RoadSample Sample(IRoadNetwork road, float distanceAlong)
        {
            Bind(road);
            return sampleOpposite != null ? sampleOpposite(distanceAlong) : default;
        }

        /// <summary>Lane count of the oncoming carriageway at a distance (0 when unknown).</summary>
        public static int LaneCount(IRoadNetwork road, float distanceAlong)
        {
            Bind(road);
            return oppositeLaneCount != null ? oppositeLaneCount(distanceAlong) : 0;
        }

        static void Bind(IRoadNetwork road)
        {
            if (ReferenceEquals(road, bound)) return;
            bound = road;
            sampleOpposite = null;
            oppositeLaneCount = null;
            if (road == null) return;
            try
            {
                var type = road.GetType();
                var sample = type.GetMethod("SampleOpposite", new[] { typeof(float) });
                if (sample != null && sample.ReturnType == typeof(RoadSample))
                    sampleOpposite = (Func<float, RoadSample>)Delegate.CreateDelegate(typeof(Func<float, RoadSample>), road, sample);
                var count = type.GetMethod("OppositeLaneCount", new[] { typeof(float) });
                if (count != null && count.ReturnType == typeof(int))
                    oppositeLaneCount = (Func<float, int>)Delegate.CreateDelegate(typeof(Func<float, int>), road, count);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Traffic: oncoming carriageway unavailable (" + e.Message + ")");
                sampleOpposite = null;
                oppositeLaneCount = null;
            }
        }
    }
}
