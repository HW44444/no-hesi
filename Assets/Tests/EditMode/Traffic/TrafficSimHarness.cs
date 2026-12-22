using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Traffic;

namespace NoHesi.Tests.Traffic
{
    /// <summary>
    /// Engine-free multi-vehicle simulation: integrates brains along a straight road with a lane-sorted
    /// registry, exactly like the runtime manager does (same LaneFrame, same LaneRegistry.Sense). Lets the Core
    /// tests check merging, following and spacing numerically over thousands of steps.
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

        /// <summary>A body that is not driven by a brain: the player's bike or crash debris.</summary>
        public sealed class Obstacle
        {
            public int Id = -1;
            public float Distance, Speed, LengthM = 2.1f, WidthM = 0.8f;
            /// <summary>Lateral position in lane widths of the frame of <see cref="LateralLanes"/>.</summary>
            public float LateralLanes;
            public bool Siren;
        }

        public readonly List<Vehicle> Vehicles = new List<Vehicle>();
        public readonly List<Obstacle> Obstacles = new List<Obstacle>();
        public readonly LaneRegistry Registry = new LaneRegistry(64);
        public TrafficBrainSettings Settings = new TrafficBrainSettings();
        public float LaneWidth = 3.6f;
        public float Difficulty;
        public float Time;
        /// <summary>Lane count before the lane drop (or gain) and after it; the integer switch happens at DropMidpoint.</summary>
        public int LanesBefore = 3, LanesAfter = 3;
        public float DropTaperStart = float.PositiveInfinity;
        public float DropMidpoint = float.PositiveInfinity;
        public bool DropOnLeft;
        int nextId;

        /// <summary>Closed lanes left of lane 0 at a distance (a Left drop closes one, a Left gain reopens one).</summary>
        public int InsetAt(float d)
        {
            if (!DropOnLeft) return 0;
            return d < DropMidpoint ? System.Math.Max(0, LanesAfter - LanesBefore) : System.Math.Max(0, LanesBefore - LanesAfter);
        }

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
            var frame = new LaneFrame(0, LaneWidth);
            Registry.Clear(LaneRegistry.MaxLanes, LaneWidth);
            for (int i = 0; i < Vehicles.Count; i++)
            {
                var v = Vehicles[i];
                int inset = InsetAt(v.Distance);
                Registry.Add(new LaneEntry
                {
                    Id = v.Id, Lane = frame.Lane(v.Brain.Lane, inset), TargetLane = frame.Lane(v.Brain.TargetLane, inset), MovingLaterally = v.Brain.IsMovingLaterally,
                    Signalling = v.Brain.IsSignalling, ClaimsTargetLane = v.Out.ClaimsTargetLane, Squeezes = v.Out.LaneSplitting, CanSplitLanes = v.Archetype.LaneSplits,
                    Distance = v.Distance, Speed = v.Speed, Accel = v.HoldSpeed ? v.ScriptedAccel : v.Out.Acceleration, Length = v.Archetype.LengthM,
                    HalfWidth = v.Archetype.HalfWidth, Lateral = frame.Lateral(v.Brain.LateralLanes, inset), HeadingLateral = frame.Lateral(v.Brain.HeadingLanes, inset),
                    BrakeMs2 = v.Archetype.ComfortBrakeMs2
                });
            }
            for (int i = 0; i < Obstacles.Count; i++)
            {
                var o = Obstacles[i];
                int lane = frame.Lane((int)MathUtil.Round(o.LateralLanes), 0);
                float lateral = frame.Lateral(o.LateralLanes, 0);
                Registry.Add(new LaneEntry { Id = o.Id, Lane = lane, TargetLane = lane, Distance = o.Distance, Speed = o.Speed, Length = o.LengthM, HalfWidth = o.WidthM * 0.5f, Lateral = lateral, HeadingLateral = lateral, Siren = o.Siren });
            }
            Registry.Build();
            for (int i = 0; i < Vehicles.Count; i++)
            {
                var v = Vehicles[i];
                int laneCount = LaneCountAt(v.Distance);
                bool dropAhead = LanesAfter < LanesBefore && v.Distance < DropMidpoint;
                var inp = new BrainInputs
                {
                    Speed = v.Speed,
                    LaneCount = laneCount,
                    LaneWidthM = LaneWidth,
                    LaneDropDistanceM = dropAhead ? DropTaperStart - v.Distance : float.PositiveInfinity,
                    LaneDropsOnLeft = DropOnLeft,
                    Difficulty01 = Difficulty
                };
                Registry.Sense(i, v.Brain.Lane, laneCount, 10f, 60f, ref inp);
                v.Out = v.Brain.Step(in inp, dt);
            }
            for (int i = 0; i < Vehicles.Count; i++)
            {
                var v = Vehicles[i];
                float a = v.HoldSpeed ? v.ScriptedAccel : v.Out.Acceleration;
                v.Speed = MathUtil.Max(0f, v.Speed + a * dt);
                int insetBefore = InsetAt(v.Distance);
                v.Distance += v.Speed * dt;
                // The road's integer lane count switches at the taper midpoint: shift indices as the runtime does.
                int lanesNow = LaneCountAt(v.Distance);
                if (lanesNow != v.Brain.LaneCount) v.Brain.ShiftLanes(insetBefore - InsetAt(v.Distance), lanesNow);
            }
            for (int i = 0; i < Obstacles.Count; i++) Obstacles[i].Distance += Obstacles[i].Speed * dt;
            Time += dt;
        }

        /// <summary>Physical lateral position in lane widths, counted from the leftmost lane that exists anywhere (0 = its centre), including blend and drift.</summary>
        public float LateralLanes(Vehicle v) => v.Brain.LateralLanes + InsetAt(v.Distance);

        /// <summary>Bumper-to-bumper gap between two vehicles (negative when they overlap lengthwise).</summary>
        public static float Gap(Vehicle a, Vehicle b) => MathUtil.Abs(a.Distance - b.Distance) - (a.Archetype.LengthM + b.Archetype.LengthM) * 0.5f;

        /// <summary>True when any two bodies overlap (lengthwise and sideways); outputs the pair.</summary>
        public bool AnyCollision(out int idA, out int idB)
        {
            for (int i = 0; i < Vehicles.Count; i++)
                for (int j = i + 1; j < Vehicles.Count; j++)
                {
                    var a = Vehicles[i]; var b = Vehicles[j];
                    idA = a.Id; idB = b.Id;
                    if (Gap(a, b) < 0f && MathUtil.Abs(LateralLanes(a) - LateralLanes(b)) * LaneWidth < a.Archetype.HalfWidth + b.Archetype.HalfWidth) return true;
                }
            for (int i = 0; i < Vehicles.Count; i++)
                for (int j = 0; j < Obstacles.Count; j++)
                {
                    var a = Vehicles[i]; var o = Obstacles[j];
                    idA = a.Id; idB = o.Id;
                    if (MathUtil.Abs(a.Distance - o.Distance) < (a.Archetype.LengthM + o.LengthM) * 0.5f
                        && MathUtil.Abs(LateralLanes(a) - o.LateralLanes) * LaneWidth < a.Archetype.HalfWidth + o.WidthM * 0.5f) return true;
                }
            idA = idB = -1;
            return false;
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
                    float gap = Gap(a, b);
                    if (gap < min) { min = gap; idA = a.Id; idB = b.Id; }
                }
            return min;
        }
    }
}
