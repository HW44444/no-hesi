using System;
using System.Collections.Generic;

namespace NoHesi.Core.Traffic
{
    /// <summary>
    /// One road user as the registry sees it for a step. Lanes are registry lanes: they keep their number along the
    /// road, whatever happens to the brains' local indices at a lane drop (see <see cref="LaneFrame"/>). Lateral
    /// positions are metres to the right of the left edge of registry lane 0.
    /// </summary>
    public struct LaneEntry
    {
        /// <summary>Vehicle id; negative for the player (−1) and crash debris (−2).</summary>
        public int Id;
        public int Lane;
        public int TargetLane;
        /// <summary>True while the vehicle is physically between Lane and TargetLane.</summary>
        public bool MovingLaterally;
        /// <summary>True while signalling an intended change into TargetLane.</summary>
        public bool Signalling;
        /// <summary>True while a merger signals: it occupies TargetLane for gap checks, and the vehicle behind there opens a gap for it (zip courtesy).</summary>
        public bool ClaimsTargetLane;
        /// <summary>True for a motorcycle riding the lane line: it squeezes past with the small side clearance.</summary>
        public bool Squeezes;
        /// <summary>A motorcycle that may start a lane split (whether the lines beside it are free is worked out for it).</summary>
        public bool CanSplitLanes;
        /// <summary>Position along the lane direction (metres, increasing in the direction of travel).</summary>
        public float Distance;
        public float Speed;
        public float Accel;
        public float Length;
        /// <summary>Half the body width. 0 = unknown: the body is taken as centred in Lane (heading for TargetLane while moving).</summary>
        public float HalfWidth;
        /// <summary>Where the body is now, and where its current manoeuvre takes it. It sweeps everything in between.</summary>
        public float Lateral, HeadingLateral;
        /// <summary>Deceleration this road user brakes with when it catches up (spawn checks); 0 = unknown.</summary>
        public float BrakeMs2;
        /// <summary>A police car with its siren on: drivers ahead of it make way.</summary>
        public bool Siren;

        public float Front => Distance + Length * 0.5f;
        public float Rear => Distance - Length * 0.5f;
        internal float SweptLeft => MathUtil.Min(Lateral, HeadingLateral) - HalfWidth;
        internal float SweptRight => MathUtil.Max(Lateral, HeadingLateral) + HalfWidth;
    }

    /// <summary>
    /// Maps a brain's lane index to a registry lane. The brain counts from the left edge of the carriageway, which
    /// moves one lane outwards at every Left drop, so vehicles on the two sides of the drop use different numbers for the
    /// same lane. Counting from the median instead (index + lanes closed on the left) gives one number per physical lane.
    /// The closed-lane count can grow over a long run, so it is taken relative to a base near the player.
    /// </summary>
    public readonly struct LaneFrame
    {
        /// <summary>Room for lanes further left than the player's leftmost one inside the traffic window.</summary>
        public const int Margin = 4;
        public readonly int Base;
        public readonly float LaneWidth;

        public LaneFrame(int insetAtPlayer, float laneWidth) { Base = insetAtPlayer - Margin; LaneWidth = laneWidth > 0.5f ? laneWidth : 3.6f; }

        public int Lane(int localLane, int inset) => localLane + inset - Base;
        /// <summary>Registry lateral of a (fractional) local lane index; an integer is a lane centre.</summary>
        public float Lateral(float localIndex, int inset) => (localIndex + inset - Base + 0.5f) * LaneWidth;

        /// <summary>Lanes closed between the median and lane 0, from the road's cross-section (exact on both sides of every taper).</summary>
        public static int InsetLanes(float centerOffset, float medianHalfWidth, float laneWidth, int laneCount)
            => (int)MathUtil.Round((centerOffset - medianHalfWidth) / MathUtil.Max(0.1f, laneWidth) - laneCount * 0.5f);
    }

    /// <summary>
    /// Lane-sorted index of the road users in one carriageway, rebuilt every step without allocation: entries live in a
    /// growable array, each lane keeps a pooled list of the entries whose body is in it, sorted by distance. It answers
    /// two different questions: who occupies a lane (gap acceptance, spawning) and who is in my way (car following),
    /// which depends on the bodies and not on the lane numbers: a bike on the lane line is in nobody's way.
    /// </summary>
    public sealed class LaneRegistry
    {
        public const int MaxLanes = 12;
        /// <summary>A body that reaches less than this into a lane does not occupy it (m).</summary>
        const float OccupancyToleranceM = 0.1f;
        /// <summary>Free length a lane-splitting motorcycle wants on the line in front of and behind it, at equal speeds (m).</summary>
        const float LineRoomM = 3f;
        /// <summary>Comfortable braking assumed for a road user that does not report its own (m/s²).</summary>
        const float DefaultBrakeMs2 = 2.5f;

        LaneEntry[] entries;
        int count;
        readonly List<int>[] lanes = new List<int>[MaxLanes];
        int laneCount = 1;
        float laneWidth = 3.6f;
        float maxHalfLength;
        bool anySiren;

        /// <summary>A leader ahead of the bumper is followed unless its side clears ours by this (m).</summary>
        public float FollowClearanceM = 0.45f;
        /// <summary>Clearance that is enough once the two are alongside, and for a lane-splitting motorcycle (m).</summary>
        public float SideClearanceM = 0.2f;

        /// <summary>A siren is heard by the drivers up to this far ahead of it (m, bumper to bumper).</summary>
        public float SirenRangeM = 70f;

        public LaneRegistry(int capacity = 160)
        {
            entries = new LaneEntry[capacity < 8 ? 8 : capacity];
            for (int i = 0; i < MaxLanes; i++) lanes[i] = new List<int>(capacity);
        }

        public int Count => count;
        public int LaneCount => laneCount;
        public float LaneWidth => laneWidth;
        public ref LaneEntry Entry(int index) => ref entries[index];
        public int LaneVehicleCount(int lane) => lane >= 0 && lane < laneCount ? lanes[lane].Count : 0;
        /// <summary>Entry index of the i-th vehicle (sorted by distance) in a lane.</summary>
        public int LaneEntryAt(int lane, int i) => lanes[lane][i];

        public void Clear(int newLaneCount, float newLaneWidth = 3.6f)
        {
            count = 0;
            maxHalfLength = 0f;
            anySiren = false;
            laneCount = MathUtil.Clamp(newLaneCount, 1, MaxLanes);
            laneWidth = newLaneWidth > 0.5f ? newLaneWidth : 3.6f;
            for (int i = 0; i < MaxLanes; i++) lanes[i].Clear();
        }

        /// <summary>Adds an entry; returns its index for later queries. Grows (allocates) only beyond the initial capacity.</summary>
        public int Add(in LaneEntry e)
        {
            if (count == entries.Length)
            {
                var bigger = new LaneEntry[entries.Length * 2];
                Array.Copy(entries, bigger, count);
                entries = bigger;
            }
            entries[count] = e;
            ref var stored = ref entries[count];
            if (stored.HalfWidth <= 0f)
            {
                stored.HalfWidth = 0.9f;
                stored.Lateral = LaneCentre(stored.Lane);
                stored.HeadingLateral = stored.MovingLaterally ? LaneCentre(stored.TargetLane) : stored.Lateral;
            }
            maxHalfLength = MathUtil.Max(maxHalfLength, stored.Length * 0.5f);
            if (stored.Siren) anySiren = true;
            return count++;
        }

        float LaneCentre(int lane) => (lane + 0.5f) * laneWidth;
        int LaneOf(float lateral) => (int)MathUtil.Floor(lateral / laneWidth);

        /// <summary>Distributes entries into the lanes their bodies reach and sorts each lane by distance.</summary>
        public void Build()
        {
            for (int l = 0; l < MaxLanes; l++) lanes[l].Clear();
            for (int i = 0; i < count; i++)
            {
                ref var e = ref entries[i];
                int first = LaneOf(e.SweptLeft + OccupancyToleranceM), last = LaneOf(e.SweptRight - OccupancyToleranceM);
                for (int l = MathUtil.Clamp(first, 0, laneCount); l <= last && l < laneCount; l++) lanes[l].Add(i);
                bool claimListed = e.TargetLane >= first && e.TargetLane <= last;
                if (e.ClaimsTargetLane && !claimListed && e.TargetLane >= 0 && e.TargetLane < laneCount) lanes[e.TargetLane].Add(i);
            }
            for (int l = 0; l < laneCount; l++) InsertionSort(lanes[l]);
        }

        void InsertionSort(List<int> list)
        {
            for (int i = 1; i < list.Count; i++)
            {
                int key = list[i];
                float d = entries[key].Distance;
                int j = i - 1;
                while (j >= 0 && entries[list[j]].Distance > d)
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = key;
            }
        }

        // ------------------------------------------------------------------ occupancy

        /// <summary>
        /// Nearest road users ahead of and behind the entry that occupy a lane, wherever they are in it. Gaps are bumper to
        /// bumper (negative alongside) and +∞ when the lane is empty in that direction.
        /// </summary>
        public LaneGaps Query(int entryIndex, int lane)
        {
            ref var self = ref entries[entryIndex];
            return Occupancy(lane, self.Distance, self.Length, entryIndex);
        }

        /// <summary>Gaps in the entry's own lane.</summary>
        public LaneGaps QueryOwnLane(int entryIndex) => Query(entryIndex, entries[entryIndex].Lane);

        /// <summary>Gaps a vehicle of this length would have if it stood at a distance in a lane (spawn check).</summary>
        public LaneGaps GapsAt(int lane, float distance, float length) => Occupancy(lane, distance, length, -1);

        LaneGaps Occupancy(int lane, float distance, float length, int self)
        {
            if (lane < 0 || lane >= laneCount) return LaneGaps.Missing;
            var g = LaneGaps.Empty;
            var list = lanes[lane];
            float front = distance + length * 0.5f, rear = distance - length * 0.5f;
            int pos = UpperBound(list, distance);
            // Sorted by centre, not by bumper: a long vehicle further away can still have the nearer bumper.
            for (int i = pos; i < list.Count; i++)
            {
                int idx = list[i];
                if (idx == self) continue;
                ref var o = ref entries[idx];
                if (o.Distance - maxHalfLength - front >= g.GapAhead) break;
                float gap = o.Rear - front;
                if (gap < g.GapAhead) { g.GapAhead = gap; g.AheadSpeed = o.Speed; }
                if (gap <= 0f && o.Id >= 0) g.VehicleAlongside = true;
            }
            for (int i = pos - 1; i >= 0; i--)
            {
                int idx = list[i];
                if (idx == self) continue;
                ref var o = ref entries[idx];
                if (rear - o.Distance - maxHalfLength >= g.GapBehind) break;
                float gap = rear - o.Front;
                if (gap < g.GapBehind) { g.GapBehind = gap; g.BehindSpeed = o.Speed; g.BehindBrakeMs2 = o.BrakeMs2; g.BehindIsVehicle = o.Id >= 0; }
                if (gap <= 0f && o.Id >= 0) g.VehicleAlongside = true;
            }
            return g;
        }

        // ------------------------------------------------------------------ car following

        /// <summary>
        /// Fills everything a brain senses of its neighbours: the leader in its way right now, the leader it will meet
        /// where its manoeuvre takes it, a merger claiming a place ahead of it, and the occupancy of its own and the two
        /// adjacent lanes. localLane / laneCount are the brain's own (they decide which neighbour lanes exist here).
        /// </summary>
        public void Sense(int entryIndex, int localLane, int laneCountHere, float courtesyBehindM, float courtesyAheadM, ref BrainInputs inp)
        {
            ref var self = ref entries[entryIndex];
            var now = LeaderInPath(entryIndex, self.Lateral, self.Lateral, false);
            inp.GapAhead = now.Exists ? now.Gap : float.PositiveInfinity;
            inp.LeaderSpeed = now.Speed;
            inp.LeaderAccel = now.Accel;
            inp.PathLeader = MathUtil.Abs(self.HeadingLateral - self.Lateral) > 0.01f
                ? LeaderInPath(entryIndex, MathUtil.Min(self.Lateral, self.HeadingLateral), MathUtil.Max(self.Lateral, self.HeadingLateral), true)
                : default;
            inp.Claim = ClaimAhead(entryIndex);
            inp.Own = Query(entryIndex, self.Lane);
            inp.Left = localLane > 0 ? Query(entryIndex, self.Lane - 1) : LaneGaps.Missing;
            inp.Right = localLane < laneCountHere - 1 ? Query(entryIndex, self.Lane + 1) : LaneGaps.Missing;
            if (self.CanSplitLanes)
            {
                inp.Left.LineBlocked = LineBlocked(entryIndex, self.Lane * laneWidth);
                inp.Right.LineBlocked = LineBlocked(entryIndex, (self.Lane + 1) * laneWidth);
            }
            if (anySiren)
            {
                inp.Own.SirenBehind = SirenBehind(entryIndex, self.Lane);
                inp.Left.SirenBehind = localLane > 0 && SirenBehind(entryIndex, self.Lane - 1);
                inp.Right.SirenBehind = localLane < laneCountHere - 1 && SirenBehind(entryIndex, self.Lane + 1);
            }
            inp.NeighbourSignallingIn = SignallingInto(entryIndex, self.Lane, courtesyBehindM, courtesyAheadM);
        }

        /// <summary>Nearest entry ahead whose body (including the sideways sweep of its manoeuvre) lies in the corridor our body covers between two lateral positions.</summary>
        LeaderInfo LeaderInPath(int entryIndex, float from, float to, bool skipThoseInTheWayNow)
        {
            ref var self = ref entries[entryIndex];
            var best = new LeaderInfo { Gap = float.PositiveInfinity };
            float left = from - self.HalfWidth, right = to + self.HalfWidth;
            int first = MathUtil.Clamp(LaneOf(left - FollowClearanceM), 0, laneCount), last = LaneOf(right + FollowClearanceM);
            for (int l = first; l <= last && l < laneCount; l++)
            {
                var list = lanes[l];
                for (int i = UpperBound(list, self.Distance); i < list.Count; i++)
                {
                    int idx = list[i];
                    if (idx == entryIndex) continue;
                    ref var o = ref entries[idx];
                    if (o.Distance - maxHalfLength - self.Front >= best.Gap) break;
                    float gap = o.Rear - self.Front;
                    if (gap >= best.Gap) continue;
                    float clearance = gap <= 0f || self.Squeezes ? SideClearanceM : FollowClearanceM;
                    if (!Conflicts(in o, left, right, clearance)) continue;
                    if (skipThoseInTheWayNow && Conflicts(in o, self.Lateral - self.HalfWidth, self.Lateral + self.HalfWidth, clearance)) continue;
                    best.Exists = true; best.Gap = gap; best.Speed = o.Speed; best.Accel = o.Accel;
                }
            }
            return best;
        }

        static bool Conflicts(in LaneEntry o, float left, float right, float clearance) => o.SweptLeft - right < clearance && left - o.SweptRight < clearance;

        /// <summary>
        /// True when we cannot ride on the lane line at this lateral position: a body reaches it, or another motorcycle in
        /// one of the two lanes beside it might take it at the same moment. The room needed grows with the closing speed,
        /// so nobody pulls out in front of a faster rider or right behind a slower one.
        /// </summary>
        bool LineBlocked(int entryIndex, float line)
        {
            ref var self = ref entries[entryIndex];
            float reach = self.HalfWidth + SideClearanceM;
            int lineLane = (int)MathUtil.Round(line / laneWidth);   // the line lies between lanes lineLane - 1 and lineLane
            int first = Math.Min(LaneOf(line - reach), lineLane - 1), last = Math.Max(LaneOf(line + reach), lineLane);
            for (int l = MathUtil.Clamp(first, 0, laneCount); l <= last && l < laneCount; l++)
            {
                var list = lanes[l];
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] == entryIndex) continue;
                    ref var o = ref entries[list[i]];
                    bool rival = o.CanSplitLanes && (o.Lane == lineLane - 1 || o.Lane == lineLane);
                    if (!rival && !Conflicts(in o, line - self.HalfWidth, line + self.HalfWidth, SideClearanceM)) continue;
                    if (o.Rear - self.Front < LineRoomM + ClosingRoom(self.Speed - o.Speed, self.BrakeMs2)
                        && self.Rear - o.Front < LineRoomM + ClosingRoom(o.Speed - self.Speed, o.BrakeMs2)) return true;
                }
            }
            return false;
        }

        /// <summary>Distance the faster one needs to shed the speed difference with comfortable braking (0 when it is not closing).</summary>
        static float ClosingRoom(float closingMs, float brakeMs2)
            => closingMs <= 0f ? 0f : closingMs * closingMs / (2f * (brakeMs2 > 0f ? brakeMs2 : DefaultBrakeMs2));

        /// <summary>Nearest merger ahead (centre to centre) that signals into our lane but has not started to move.</summary>
        LeaderInfo ClaimAhead(int entryIndex)
        {
            ref var self = ref entries[entryIndex];
            var best = new LeaderInfo { Gap = float.PositiveInfinity };
            if (self.Lane < 0 || self.Lane >= laneCount) return best;
            var list = lanes[self.Lane];
            for (int i = UpperBound(list, self.Distance); i < list.Count; i++)
            {
                ref var o = ref entries[list[i]];
                if (!o.ClaimsTargetLane || o.MovingLaterally || o.TargetLane != self.Lane || o.Lane == self.Lane) continue;
                return new LeaderInfo { Exists = true, Gap = o.Rear - self.Front, Speed = o.Speed, Accel = o.Accel };
            }
            return best;
        }

        /// <summary>A police car with its siren on comes up from behind in a lane, or is about to: within SirenRangeM and not slower than us (one that falls back needs no room).</summary>
        bool SirenBehind(int entryIndex, int lane)
        {
            if (lane < 0 || lane >= laneCount) return false;
            ref var self = ref entries[entryIndex];
            var list = lanes[lane];
            for (int i = UpperBound(list, self.Distance) - 1; i >= 0; i--)
            {
                ref var o = ref entries[list[i]];
                if (self.Rear - o.Distance - maxHalfLength > SirenRangeM) break;
                if (o.Siren && self.Rear - o.Front <= SirenRangeM && o.Speed >= self.Speed - 1f) return true;
            }
            return false;
        }

        /// <summary>
        /// True when some other vehicle in an adjacent lane is signalling into <paramref name="lane"/> and is
        /// positioned between lookBehind metres behind and lookAhead metres ahead of the entry.
        /// </summary>
        public bool SignallingInto(int entryIndex, int lane, float lookBehind, float lookAhead)
        {
            ref var self = ref entries[entryIndex];
            for (int i = 0; i < count; i++)
            {
                if (i == entryIndex) continue;
                ref var o = ref entries[i];
                if (!o.Signalling || o.TargetLane != lane || o.Lane == lane) continue;
                float rel = o.Distance - self.Distance;
                if (rel >= -lookBehind && rel <= lookAhead) return true;
            }
            return false;
        }

        /// <summary>Index of the first list element whose distance is greater than d.</summary>
        int UpperBound(List<int> list, float d)
        {
            int lo = 0, hi = list.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (entries[list[mid]].Distance <= d) lo = mid + 1; else hi = mid;
            }
            return lo;
        }
    }
}
