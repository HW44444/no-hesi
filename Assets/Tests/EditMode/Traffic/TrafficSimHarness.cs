using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Traffic;

namespace NoHesi.Tests.Traffic
{
    /// <summary>
    /// Engine-free multi-vehicle simulation: integrates brains along a straight road with a lane-sorted
    /// registry, exactly like the runtime manager does. Lets the Core tests check merging, following and
    /// spacing numerically over thousands of steps.
    /// </summary>
    public sealed class TrafficSimHarness
    {
        public sealed class Vehicle
        {
            public int Id;
            public VehicleArchetype Archetype;
            public TrafficBrain Brain;
            public float Distance;
            public float Speed;
            public float CruiseSpeed;
            public BrainOutput Out;
            public bool HoldSpeed;   // scripted leader: ignores the brain's acceleration
            public float ScriptedAccel;
        }

        public readonly List<Vehicle> Vehicles = new List<Vehicle>();
        public readonly LaneRegistry Registry = new LaneRegistry(64);
        public TrafficBrainSettings Settings = new TrafficBrainSettings();
        public float LaneWidth = 3.6f;
        public float Difficulty;
        public float Time;
        /// <summary>Lane count before the drop and after it; the integer switch happens at DropMidpoint.</summary>
        public int LanesBefore = 3, LanesAfter = 3;
        public float DropTaperStart = float.PositiveInfinity;
        public float DropMidpoint = float.PositiveInfinity;
        public bool DropOnLeft;
        int nextId;

        public int LaneCountAt(float d) => d < DropMidpoint ? LanesBefore : LanesAfter;

        public Vehicle Add(VehicleArchetypeId id, float distance, int lane, float speed, int seed, float cruise = -1f)
        {
            var a = VehicleCatalog.Get(id);
            var v = new Vehicle
            {
                Id = nextId++, Archetype = a, Distance = distance, Speed = speed, CruiseSpeed = cruise > 0f ? cruise : speed,
            };
            v.Brain = new TrafficBrain(Settings, a, seed, v.CruiseSpeed, lane, LaneCountAt(distance));
            Vehicles.Add(v);
            return v;
        }

        public void Step(float dt)
        {
            // Registry from the previous outputs.
            Registry.Clear(LanesBefore > LanesAfter ? LanesBefore : LanesAfter);
            for (int i = 0; i < Vehicles.Count; i++)
            {
                var v = Vehicles[i];
                Registry.Add(new LaneEntry
                {
                    Id = v.Id, Lane = v.Brain.Lane, TargetLane = v.Brain.TargetLane, MovingLaterally = v.Brain.IsMovingLaterally,
                    Signalling = v.Brain.IsSignalling, ClaimsTargetLane = v.Out.ClaimsTargetLane, DriftDirection = v.Out.DriftDirection, Distance = v.Distance, Speed = v.Speed, Length = v.Archetype.LengthM
                });
            }
            Registry.Build();
            for (int i = 0; i < Vehicles.Count; i++)
            {
                var v = Vehicles[i];
                int laneCount = LaneCountAt(v.Distance);
                var own = Registry.QueryOwnLane(i);
                var inp = new BrainInputs
                {
                    Speed = v.Speed,
                    GapAhead = own.GapAhead,
                    LeaderSpeed = own.AheadSpeed,
                    Left = v.Brain.Lane > 0 ? Registry.Query(i, v.Brain.Lane - 1) : LaneGaps.Missing,
                    Right = v.Brain.Lane < laneCount - 1 ? Registry.Query(i, v.Brain.Lane + 1) : LaneGaps.Missing,
                    LaneCount = laneCount,
                    LaneWidthM = LaneWidth,
                    LaneDropDistanceM = v.Distance < DropMidpoint ? DropTaperStart - v.Distance : float.PositiveInfinity,
                    LaneDropsOnLeft = DropOnLeft,
                    NeighbourSignallingIn = Registry.SignallingInto(i, v.Brain.Lane, 10f, 60f),
                    Difficulty01 = Difficulty
                };
                v.Out = v.Brain.Step(in inp, dt);
            }
            for (int i = 0; i < Vehicles.Count; i++)
            {
                var v = Vehicles[i];
                float a = v.HoldSpeed ? v.ScriptedAccel : v.Out.Acceleration;
                v.Speed = MathUtil.Max(0f, v.Speed + a * dt);
                v.Distance += v.Speed * dt;
                // The road's integer lane count switches at the taper midpoint: shift indices as the runtime does.
                int lanesNow = LaneCountAt(v.Distance);
                if (lanesNow != v.Brain.LaneCount) v.Brain.ShiftLanes(DropOnLeft && lanesNow < v.Brain.LaneCount ? -1 : 0, lanesNow);
            }
            Time += dt;
        }

        /// <summary>Physical lateral position in lane widths of the pre-drop frame (0 = centre of lane 0), including blend and drift.</summary>
        public float LateralLanes(Vehicle v)
        {
            float l = MathUtil.Lerp(v.Brain.Lane, v.Brain.TargetLane, v.Out.LateralBlend) + v.Out.LateralDriftM / LaneWidth;
            if (DropOnLeft && v.Distance >= DropMidpoint) l += LanesBefore - LanesAfter;   // indices shifted down after a left drop
            return l;
        }

        /// <summary>
        /// Smallest bumper-to-bumper gap between any two vehicles that share a lane: lateral separation under 0.75
        /// lane widths. A lane-splitting motorcycle rides the lane line beside lane-centred vehicles by design, so a
        /// pair with one is only in conflict when the bodies actually overlap sideways (half widths).
        /// </summary>
        public float MinSameLaneGap(out int idA, out int idB)
        {
            float min = float.PositiveInfinity; idA = idB = -1;
            for (int i = 0; i < Vehicles.Count; i++)
                for (int j = i + 1; j < Vehicles.Count; j++)
                {
                    var a = Vehicles[i]; var b = Vehicles[j];
                    bool splitPair = a.Out.LaneSplitting || b.Out.LaneSplitting;
                    float limitLanes = splitPair ? (a.Archetype.HalfWidth + b.Archetype.HalfWidth) / LaneWidth : 0.75f;
                    if (MathUtil.Abs(LateralLanes(a) - LateralLanes(b)) >= limitLanes) continue;
                    float gap = MathUtil.Abs(a.Distance - b.Distance) - (a.Archetype.LengthM + b.Archetype.LengthM) * 0.5f;
                    if (gap < min) { min = gap; idA = a.Id; idB = b.Id; }
                }
            return min;
        }
    }
}
