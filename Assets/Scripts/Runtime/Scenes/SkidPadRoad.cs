using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using UnityEngine;

namespace NoHesi.Scenes
{
    /// <summary>
    /// The physics test scene's road service: the real <see cref="IRoadNetwork"/> with one correction. The bike
    /// asks the registered road for the surface under it, and a road network classifies everything outside its
    /// lanes as concrete shoulder (grip 0.95), which is what it would report 300 m away on the skid pad as well.
    /// The steering scenarios are meant to measure the bike on the same dry (or wet) asphalt as the straight-line
    /// ones, so a sample taken on the pad gets an asphalt surface with the current weather; every other query is
    /// passed through untouched.
    /// </summary>
    public sealed class SkidPadRoad : IRoadNetwork
    {
        readonly IRoadNetwork inner;
        SkidPadLayout pad;

        public SkidPadRoad(IRoadNetwork inner, SkidPadLayout pad)
        {
            this.inner = inner;
            this.pad = pad;
        }

        /// <summary>The road this decorates.</summary>
        public IRoadNetwork Inner => inner;
        public SkidPadLayout Pad => pad;

        public RoadSample Sample(Vector3 worldPosition)
        {
            var s = inner.Sample(worldPosition);
            if (!pad.Contains(worldPosition.x, worldPosition.z)) return s;
            float wetness = 0f, grip = 1f;
            var weather = GameServices.Weather;
            if (weather != null)
            {
                wetness = Mathf.Clamp01(weather.Wetness);
                grip = weather.GripMultiplier > 0f ? weather.GripMultiplier : 1f;
            }
            s.Surface = SurfaceClassifier.Build(SurfaceType.Asphalt, wetness, grip);
            s.OnBridge = false;
            s.InTunnel = false;
            return s;
        }

        public RoadSample SampleAt(float distanceAlong) => inner.SampleAt(distanceAlong);
        public float GeneratedLength => inner.GeneratedLength;
        public void EnsureGenerated(float distanceAlong) => inner.EnsureGenerated(distanceAlong);
        public void ReleaseBefore(float distanceAlong) => inner.ReleaseBefore(distanceAlong);
        public void GetUpcomingEvents(float distanceAlong, float lookaheadM, List<RoadEvent> results) => inner.GetUpcomingEvents(distanceAlong, lookaheadM, results);
        public bool HasOppositeCarriageway => inner.HasOppositeCarriageway;
        public RoadSample SampleOpposite(float distanceAlong) => inner.SampleOpposite(distanceAlong);
        public float MedianWidthM => inner.MedianWidthM;
        public int ClosedLanesAt(float distanceAlong) => inner.ClosedLanesAt(distanceAlong);
        public float LaneTaperLengthM => inner.LaneTaperLengthM;
        public RoadSegmentKind SegmentKindAt(float distanceAlong) => inner.SegmentKindAt(distanceAlong);
        public void GetCenterline(float distanceAlong, float behindM, float aheadM, float stepM, List<Vector3> results) => inner.GetCenterline(distanceAlong, behindM, aheadM, stepM, results);
    }
}
