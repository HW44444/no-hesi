using System;

namespace NoHesi.Core.Traffic
{
    public enum VehicleArchetypeId { Motorcycle = 0, SmartCar, CompactCar, Sedan, SportsCar, SUV, Pickup, BoxTruck, SemiTruck }

    /// <summary>Broad class used by the visual builder, spray scaling and difficulty weighting.</summary>
    public enum VehicleClass { Bike, Car, Truck }

    /// <summary>Which lanes an archetype drifts back towards when nothing else is going on.</summary>
    public enum LanePreference { None, Left, Right }

    /// <summary>Engine-independent colour (0..1 components) so Core can own the palettes.</summary>
    [Serializable]
    public struct VehicleColor
    {
        public float R, G, B;
        public VehicleColor(float r, float g, float b) { R = r; G = g; B = b; }
    }

    /// <summary>
    /// One traffic vehicle class. Pure data from design.md §9.1 converted to SI: metres, kg, m/s, m/s².
    /// Cruise speed is drawn per vehicle around the mean (SpawnPolicy.SampleCruiseSpeed: σ is a fraction of the mean that
    /// grows with difficulty) and clamped near [min, max].
    /// </summary>
    [Serializable]
    public sealed class VehicleArchetype
    {
        public VehicleArchetypeId Id;
        public string Name;
        public VehicleClass Class;
        public float LengthM, WidthM, HeightM;
        public float MassKg;
        public float CruiseSpeedMeanMs;
        public float CruiseSpeedMinMs, CruiseSpeedMaxMs;
        public float MaxAccelMs2;
        public float ComfortBrakeMs2;
        public float EmergencyBrakeMs2;
        /// <summary>Probability (0..1) that an overtaking opportunity is taken at each evaluation.</summary>
        public float LaneChangeWillingness;
        /// <summary>Seconds of lateral blend for a lane change.</summary>
        public float LaneChangeDurationS;
        public LanePreference PreferredLane;
        /// <summary>Voluntary lane changes are refused on roads narrower than this (merges still happen).</summary>
        public int MinLanesForVoluntaryChange;
        /// <summary>IDM time headway T in seconds.</summary>
        public float FollowHeadwayS;
        /// <summary>Multiplier on the global mistake rate.</summary>
        public float MistakeProbabilityScale;
        /// <summary>Distance before a lane drop at which this archetype starts merging.</summary>
        public float MergeLookaheadM;
        public float WheelRadiusM;
        /// <summary>Relative strength of tyre spray in rain.</summary>
        public float SprayScale;
        public float SpawnWeight;
        public VehicleColor[] Palette;
        /// <summary>Rides the lane line between two lanes now and then when held up (design §9.1: motorcycles lane-split occasionally).</summary>
        public bool LaneSplits;

        public float HalfLength => LengthM * 0.5f;
        public float HalfWidth => WidthM * 0.5f;
    }

    /// <summary>The nine archetypes of design.md §9.1 and the spawn-weight rules of §11.</summary>
    public static class VehicleCatalog
    {
        public const int Count = 9;

        static readonly VehicleColor[] Neutral = { new VehicleColor(0.85f, 0.85f, 0.87f), new VehicleColor(0.2f, 0.2f, 0.22f), new VehicleColor(0.55f, 0.56f, 0.6f), new VehicleColor(0.1f, 0.12f, 0.35f) };
        static readonly VehicleColor[] Pastel = { new VehicleColor(0.95f, 0.6f, 0.75f), new VehicleColor(0.55f, 0.85f, 0.9f), new VehicleColor(0.95f, 0.85f, 0.45f), new VehicleColor(0.7f, 0.9f, 0.6f), new VehicleColor(0.9f, 0.9f, 0.92f) };
        static readonly VehicleColor[] Sporty = { new VehicleColor(0.9f, 0.1f, 0.12f), new VehicleColor(0.95f, 0.75f, 0.1f), new VehicleColor(0.1f, 0.1f, 0.12f), new VehicleColor(0.1f, 0.55f, 0.9f), new VehicleColor(0.85f, 0.2f, 0.7f) };
        static readonly VehicleColor[] Utility = { new VehicleColor(0.9f, 0.9f, 0.9f), new VehicleColor(0.75f, 0.2f, 0.15f), new VehicleColor(0.2f, 0.35f, 0.6f), new VehicleColor(0.3f, 0.3f, 0.3f) };
        static readonly VehicleColor[] Bike = { new VehicleColor(0.1f, 0.1f, 0.1f), new VehicleColor(0.8f, 0.1f, 0.1f), new VehicleColor(0.1f, 0.4f, 0.9f), new VehicleColor(0.9f, 0.6f, 0.1f) };

        static readonly VehicleArchetype[] all =
        {
            Make(VehicleArchetypeId.Motorcycle, "Motorcycle", VehicleClass.Bike, 2.1f, 0.8f, 1.2f, 220f, 100f, 160f, 4.0f, 3.0f, 8.0f, 0.75f, 1.8f, LanePreference.None, 2, 1.6f, 1.3f, 180f, 0.31f, 0.3f, 0.7f, Bike, laneSplits: true),
            Make(VehicleArchetypeId.SmartCar, "Smart car", VehicleClass.Car, 2.7f, 1.7f, 1.6f, 950f, 80f, 115f, 2.0f, 2.5f, 7.0f, 0.2f, 2.5f, LanePreference.None, 2, 2.0f, 1.4f, 200f, 0.28f, 0.6f, 0.8f, Pastel),
            Make(VehicleArchetypeId.CompactCar, "Compact", VehicleClass.Car, 4.1f, 1.8f, 1.5f, 1250f, 90f, 130f, 2.5f, 2.5f, 7.5f, 0.4f, 2.5f, LanePreference.None, 2, 2.0f, 1.0f, 220f, 0.31f, 0.8f, 2.2f, Neutral),
            Make(VehicleArchetypeId.Sedan, "Sedan", VehicleClass.Car, 4.8f, 1.85f, 1.45f, 1550f, 95f, 135f, 2.6f, 2.5f, 7.5f, 0.4f, 2.5f, LanePreference.None, 2, 2.0f, 1.0f, 220f, 0.32f, 0.9f, 2.6f, Neutral),
            Make(VehicleArchetypeId.SportsCar, "Sports car", VehicleClass.Car, 4.5f, 1.9f, 1.3f, 1450f, 110f, 170f, 4.5f, 3.0f, 8.5f, 0.8f, 2.0f, LanePreference.Left, 2, 1.4f, 1.2f, 180f, 0.33f, 0.8f, 0.6f, Sporty),
            Make(VehicleArchetypeId.SUV, "SUV", VehicleClass.Car, 4.9f, 2.0f, 1.8f, 2200f, 90f, 125f, 2.2f, 2.3f, 6.5f, 0.4f, 2.8f, LanePreference.None, 2, 2.0f, 0.9f, 230f, 0.36f, 1.1f, 1.8f, Neutral),
            Make(VehicleArchetypeId.Pickup, "Pickup", VehicleClass.Car, 5.6f, 2.0f, 1.9f, 2400f, 85f, 120f, 2.0f, 2.2f, 6.0f, 0.3f, 3.0f, LanePreference.Right, 2, 2.2f, 0.9f, 250f, 0.38f, 1.2f, 1.0f, Utility),
            Make(VehicleArchetypeId.BoxTruck, "Box truck", VehicleClass.Truck, 7.5f, 2.4f, 3.3f, 5500f, 80f, 100f, 1.2f, 1.8f, 5.0f, 0.15f, 3.5f, LanePreference.Right, 3, 2.6f, 0.6f, 300f, 0.45f, 1.8f, 0.7f, Utility),
            Make(VehicleArchetypeId.SemiTruck, "Semi", VehicleClass.Truck, 18.0f, 2.55f, 4.0f, 18000f, 80f, 95f, 0.8f, 1.5f, 4.0f, 0.05f, 3.5f, LanePreference.Right, 3, 2.6f, 0.4f, 350f, 0.5f, 2.5f, 0.4f, Utility),
        };

        static VehicleArchetype Make(VehicleArchetypeId id, string name, VehicleClass cls, float l, float w, float h, float mass, float minKmh, float maxKmh,
            float accel, float brakeComf, float brakeEmerg, float willingness, float changeDuration, LanePreference pref, int minLanes, float headway,
            float mistakeScale, float mergeLookahead, float wheelRadius, float spray, float weight, VehicleColor[] palette, bool laneSplits = false)
        {
            float minMs = Units.KmhToMs(minKmh), maxMs = Units.KmhToMs(maxKmh);
            return new VehicleArchetype
            {
                Id = id, Name = name, Class = cls, LengthM = l, WidthM = w, HeightM = h, MassKg = mass,
                CruiseSpeedMinMs = minMs, CruiseSpeedMaxMs = maxMs,
                CruiseSpeedMeanMs = 0.5f * (minMs + maxMs),
                MaxAccelMs2 = accel, ComfortBrakeMs2 = brakeComf, EmergencyBrakeMs2 = brakeEmerg,
                LaneChangeWillingness = willingness, LaneChangeDurationS = changeDuration, PreferredLane = pref,
                MinLanesForVoluntaryChange = minLanes, FollowHeadwayS = headway, MistakeProbabilityScale = mistakeScale,
                MergeLookaheadM = mergeLookahead, WheelRadiusM = wheelRadius, SprayScale = spray, SpawnWeight = weight, Palette = palette,
                LaneSplits = laneSplits
            };
        }

        public static VehicleArchetype Get(VehicleArchetypeId id) => all[(int)id];
        public static VehicleArchetype Get(int index) => all[MathUtil.Clamp(index, 0, Count - 1)];

        /// <summary>Looks an archetype up by enum name (case-insensitive); null if unknown.</summary>
        public static VehicleArchetype Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < all.Length; i++)
                if (string.Equals(all[i].Id.ToString(), name, StringComparison.OrdinalIgnoreCase) || string.Equals(all[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return all[i];
            return null;
        }

        /// <summary>
        /// Effective spawn weight at a difficulty and road width: sports cars and motorcycles ×1→×3,
        /// trucks ×1→×2 (design §11); semis never spawn on single-lane roads or on city streets and boulevards (design §9.1);
        /// trucks are rarer on narrow roads.
        /// </summary>
        public static float SpawnWeight(VehicleArchetypeId id, float difficulty01, int laneCount, bool isStreet = false)
        {
            var a = all[(int)id];
            float d = MathUtil.Clamp01(difficulty01);
            float w = a.SpawnWeight;
            if (id == VehicleArchetypeId.SportsCar || id == VehicleArchetypeId.Motorcycle) w *= MathUtil.Lerp(1f, 3f, d);
            if (a.Class == VehicleClass.Truck) w *= MathUtil.Lerp(1f, 2f, d);
            if (id == VehicleArchetypeId.SemiTruck && (laneCount < 2 || isStreet)) return 0f;
            if (a.Class == VehicleClass.Truck && laneCount < 2) w *= 0.3f;
            return w;
        }

        public static float TotalSpawnWeight(float difficulty01, int laneCount, bool isStreet = false)
        {
            float sum = 0f;
            for (int i = 0; i < all.Length; i++) sum += SpawnWeight((VehicleArchetypeId)i, difficulty01, laneCount, isStreet);
            return sum;
        }

        /// <summary>Weighted random archetype choice.</summary>
        public static VehicleArchetype Pick(ref TrafficRng rng, float difficulty01, int laneCount, bool isStreet = false)
        {
            float total = TotalSpawnWeight(difficulty01, laneCount, isStreet);
            float r = rng.NextFloat() * total;
            for (int i = 0; i < all.Length; i++)
            {
                float w = SpawnWeight((VehicleArchetypeId)i, difficulty01, laneCount, isStreet);
                if (w <= 0f) continue;
                r -= w;
                if (r <= 0f) return all[i];
            }
            return all[(int)VehicleArchetypeId.Sedan];
        }

        /// <summary>
        /// Lane an archetype prefers to be spawned into on a road with laneCount lanes (0 = leftmost):
        /// trucks right, sports cars left, everybody else spread with a middle bias.
        /// </summary>
        public static int PickSpawnLane(VehicleArchetype a, int laneCount, ref TrafficRng rng)
        {
            if (laneCount <= 1) return 0;
            float r = rng.NextFloat();
            switch (a.PreferredLane)
            {
                case LanePreference.Right:
                    return r < 0.8f ? laneCount - 1 : laneCount - 2;
                case LanePreference.Left:
                    return r < 0.7f ? 0 : 1;
                default:
                    return rng.RangeInt(0, laneCount);
            }
        }

        /// <summary>Lane index the archetype would like to settle in when the road is free (-1 = no preference).</summary>
        public static int PreferredLaneIndex(VehicleArchetype a, int laneCount)
        {
            switch (a.PreferredLane)
            {
                case LanePreference.Right: return laneCount - 1;
                case LanePreference.Left: return 0;
                default: return -1;
            }
        }
    }
}
