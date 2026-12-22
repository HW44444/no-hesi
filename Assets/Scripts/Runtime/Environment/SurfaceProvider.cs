using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Environment
{
    /// <summary>
    /// Combines the road's surface type at a world position with the weather's wetness and grip
    /// into the SurfaceState the tyre model consumes. Works with any IRoadNetwork/IWeatherState and
    /// tolerates either being null (dry asphalt / weather-only wetness).
    /// </summary>
    public static class SurfaceProvider
    {
        /// <summary>Lateral distance beyond the outer lane edge that still counts as carriageway (shoulder is concrete).</summary>
        public const float CarriagewayMargin = 0.3f;

        public static SurfaceState Evaluate(Vector3 position, IRoadNetwork road, IWeatherState weather)
        {
            float wetness = weather != null ? Mathf.Clamp01(weather.Wetness) : 0f;
            float grip = weather != null ? weather.GripMultiplier : 1f;
            if (road == null) return SurfaceClassifier.Build(SurfaceType.Asphalt, wetness, grip);
            var s = road.Sample(position);
            if (!s.Valid) return SurfaceClassifier.Build(SurfaceType.Asphalt, wetness, grip);
            if (road is RoadNetwork network) return FromSample(ref s, wetness, grip, network.profile.dashLengthM, network.profile.dashGapM);
            return FromSample(ref s, wetness, grip);
        }

        /// <summary>Surface for an already taken road sample; the dash and gap lengths of the lines between lanes are the road mesh's.</summary>
        public static SurfaceState FromSample(ref RoadSample s, float wetness, float weatherGrip, float dashLengthM = SurfaceClassifier.DashLengthM, float dashGapM = SurfaceClassifier.DashGapM)
        {
            var kind = s.OnBridge ? RoadSegmentKind.Bridge : (s.InTunnel ? RoadSegmentKind.Tunnel : RoadSegmentKind.Straight);
            float laneWidth = s.LaneWidth > 0f ? s.LaneWidth : 3.6f;
            int lanes = Mathf.Max(1, s.LaneCount);
            bool off = Mathf.Abs(s.LateralOffset) > lanes * laneWidth * 0.5f + CarriagewayMargin;
            var type = SurfaceClassifier.Classify(kind, s.LateralOffset, lanes, laneWidth, off, s.DistanceAlong, dashLengthM, dashGapM);
            // Tunnels shelter the road: whatever the weather, their deck stays drier.
            float localWetness = s.InTunnel ? wetness * 0.35f : wetness;
            float localGrip = s.InTunnel ? Mathf.Lerp(1f, weatherGrip, 0.35f) : weatherGrip;
            return SurfaceClassifier.Build(type, localWetness, localGrip);
        }
    }
}
