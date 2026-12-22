using System;
using UnityEngine;

namespace NoHesi.Environment
{
    /// <summary>Cross-section and structure dimensions used by the road mesh builder. Metres.</summary>
    [Serializable]
    public sealed class RoadProfileSettings
    {
        [Header("Carriageway")]
        [Tooltip("Spacing of mesh cross-sections along the road. Smaller = smoother curves, more triangles.")] public float ringSpacingM = 3f;
        [Tooltip("Paved shoulder beyond the outer lane edge.")] public float shoulderWidth = 2.5f;
        [Tooltip("Flat verge (ground) rendered beyond the barrier on ground-level segments.")] public float vergeWidth = 14f;

        [Header("Markings")]
        [Tooltip("Width of painted lines.")] public float markingWidth = 0.14f;
        [Tooltip("Height of the marking strips above the surface (avoids z-fighting).")] public float markingLift = 0.02f;
        [Tooltip("Length of a dash on the lane boundary lines.")] public float dashLengthM = 3f;
        [Tooltip("Gap between dashes.")] public float dashGapM = 9f;
        [Tooltip("Spacing of the amber chevrons in lane tapers.")] public float chevronSpacingM = 8f;
        [Tooltip("Width of a chevron stripe.")] public float chevronWidth = 0.3f;

        [Header("Barriers")]
        [Tooltip("Height of the concrete barriers at both road edges.")] public float barrierHeight = 1.0f;
        [Tooltip("Thickness of the barriers.")] public float barrierThickness = 0.35f;
        [Tooltip("Build a concrete barrier down the middle of the median on highway segments (design §9.2: highways are median-separated).")] public bool medianBarrier = true;
        [Tooltip("Height of the median barrier.")] public float medianBarrierHeight = 0.8f;
        [Tooltip("Thickness of the median barrier (clamped to the median width). Where lanes have been closed next to the median, each carriageway gets its own barrier of this thickness that follows the taper and fences the closed lane off.")] public float medianBarrierThickness = 0.5f;

        [Header("Streets (design §5.3: city street, coastal boulevard)")]
        [Tooltip("Width of the cross street at an intersection, measured along the main road.")] public float crossStreetWidthM = 11f;
        [Tooltip("Length of the cross-street stub from the edge of the main road into the city; it ends in a wall so the world stays closed.")] public float crossStreetLengthM = 45f;
        [Tooltip("Length (along the main road) of the zebra crossings painted before and after each intersection.")] public float crosswalkLengthM = 3f;
        [Tooltip("Width of one zebra stripe; the gaps between stripes are as wide.")] public float crosswalkStripeM = 0.5f;
        [Tooltip("Distance between the zebra crossing and the edge of the cross street.")] public float crosswalkSetbackM = 1.2f;
        [Tooltip("Thickness of the stop line painted across the mouth of a cross street.")] public float stopLineWidthM = 0.4f;

        [Header("Tunnels")]
        [Tooltip("Clear height of the tunnel above the road.")] public float tunnelHeight = 6f;
        [Tooltip("Thickness of the tunnel shell seen from outside.")] public float tunnelWallThickness = 0.8f;
        [Tooltip("Spacing of the sodium light strips along the tunnel.")] public float tunnelLightSpacingM = 12f;
        [Tooltip("Length of each tunnel light strip.")] public float tunnelLightLengthM = 4f;

        [Header("Bridges and overpasses")]
        [Tooltip("Thickness of the elevated deck slab.")] public float deckThickness = 1.5f;
        [Tooltip("Distance between support pillars.")] public float pillarSpacingM = 30f;
        [Tooltip("Longitudinal half depth of a pillar.")] public float pillarHalfDepth = 1.2f;
        [Tooltip("Pillars are only built where the underside of the deck is at least this high above their foot.")] public float minPillarHeight = 1.5f;
        [Tooltip("World height that bridge pillars, the embankments beside the road and the abutments at both ends of a bridge reach down to. Keep it below CityGenerator.oceanLevelY.")] public float seaBedY = -4f;
    }
}
