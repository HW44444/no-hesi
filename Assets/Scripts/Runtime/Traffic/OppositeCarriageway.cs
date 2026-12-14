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
        static Func<float, bool> hasOncoming;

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

        /// <summary>
        /// True when the road archetype at a distance carries oncoming traffic (design §9.2: city streets and
        /// boulevards; highways are median-separated). Roads that do not say (no HasOncomingTrafficAt) are taken as
        /// streets so a stand-in road in tests keeps its oncoming lane.
        /// </summary>
        public static bool HasOncomingTraffic(IRoadNetwork road, float distanceAlong)
        {
            Bind(road);
            return hasOncoming == null || hasOncoming(distanceAlong);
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
            hasOncoming = null;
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
                var oncoming = type.GetMethod("HasOncomingTrafficAt", new[] { typeof(float) });
                if (oncoming != null && oncoming.ReturnType == typeof(bool))
                    hasOncoming = (Func<float, bool>)Delegate.CreateDelegate(typeof(Func<float, bool>), road, oncoming);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Traffic: oncoming carriageway unavailable (" + e.Message + ")");
                sampleOpposite = null;
                oppositeLaneCount = null;
                hasOncoming = null;
            }
        }
    }
}
