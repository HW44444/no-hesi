using System.Collections.Generic;

namespace NoHesi.Core.Traffic
{
    /// <summary>One vehicle as the registry sees it for a step.</summary>
    public struct LaneEntry
    {
        public int Id;
        public int Lane;
        public int TargetLane;
        /// <summary>True while the vehicle is physically between Lane and TargetLane (occupies both).</summary>
        public bool MovingLaterally;
        /// <summary>True while signalling an intended change into TargetLane.</summary>
        public bool Signalling;
        /// <summary>True while a merger signals: it is listed in TargetLane too so the vehicle behind keeps a headway (zip courtesy).</summary>
        public bool ClaimsTargetLane;
        /// <summary>−1 / +1 while drifting toward the left / right neighbour lane (listed there as well); 0 otherwise.</summary>
        public int DriftDirection;
        /// <summary>Position along the lane direction (metres, increasing in the direction of travel).</summary>
        public float Distance;
        public float Speed;
        public float Length;

        public float Front => Distance + Length * 0.5f;
        public float Rear => Distance - Length * 0.5f;
    }

    /// <summary>
    /// Lane-sorted index of the vehicles in one carriageway, rebuilt every step without allocation:
    /// entries live in a growable array, each lane keeps a pooled list of entry indices kept sorted
    /// by distance with an insertion sort (the lists are nearly sorted from one step to the next).
    /// Answers "who is ahead / behind me in lane L" and "is this spawn gap free".
    /// </summary>
    public sealed class LaneRegistry
    {
        public const int MaxLanes = 4;

        LaneEntry[] entries;
        int count;
        readonly List<int>[] lanes = new List<int>[MaxLanes];
        int laneCount = 1;

        public LaneRegistry(int capacity = 160)
        {
            entries = new LaneEntry[capacity < 8 ? 8 : capacity];
            for (int i = 0; i < MaxLanes; i++) lanes[i] = new List<int>(capacity);
        }

        public int Count => count;
        public int LaneCount => laneCount;
        public ref LaneEntry Entry(int index) => ref entries[index];
        public int LaneVehicleCount(int lane) => lane >= 0 && lane < laneCount ? lanes[lane].Count : 0;

        public void Clear(int newLaneCount)
        {
            count = 0;
            laneCount = MathUtil.Clamp(newLaneCount, 1, MaxLanes);
            for (int i = 0; i < MaxLanes; i++) lanes[i].Clear();
        }

        /// <summary>Adds an entry; returns its index for later queries. Grows (allocates) only beyond the initial capacity.</summary>
        public int Add(in LaneEntry e)
        {
            if (count == entries.Length)
            {
                var bigger = new LaneEntry[entries.Length * 2];
                System.Array.Copy(entries, bigger, count);
                entries = bigger;
            }
            entries[count] = e;
            return count++;
        }

        /// <summary>Distributes entries into their lanes and sorts each lane by distance.</summary>
        public void Build()
        {
            for (int l = 0; l < MaxLanes; l++) lanes[l].Clear();
            for (int i = 0; i < count; i++)
            {
                ref var e = ref entries[i];
                int a = MathUtil.Clamp(e.Lane, 0, laneCount - 1);
                lanes[a].Add(i);
                if (e.MovingLaterally || e.ClaimsTargetLane)
                {
                    int b = MathUtil.Clamp(e.TargetLane, 0, laneCount - 1);
                    if (b != a) lanes[b].Add(i);
                }
                if (e.DriftDirection != 0)
                {
                    int c = a + (e.DriftDirection < 0 ? -1 : 1);
                    if (c >= 0 && c < laneCount) lanes[c].Add(i);
                }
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

        /// <summary>
        /// Nearest vehicles ahead of and behind the entry in a lane (excluding the entry itself). Gaps are
        /// bumper to bumper and +∞ when the lane is empty in that direction.
        /// </summary>
        public LaneGaps Query(int entryIndex, int lane)
        {
            if (lane < 0 || lane >= laneCount) return LaneGaps.Missing;
            ref var self = ref entries[entryIndex];
            var list = lanes[lane];
            float ahead = float.PositiveInfinity, aheadSpeed = 0f, behind = float.PositiveInfinity, behindSpeed = 0f;
            int pos = UpperBound(list, self.Distance);
            // Ahead: first entry strictly beyond our distance that is not us.
            for (int i = pos; i < list.Count; i++)
            {
                int idx = list[i];
                if (idx == entryIndex) continue;
                ref var o = ref entries[idx];
                ahead = o.Rear - self.Front;
                aheadSpeed = o.Speed;
                break;
            }
            // Behind: last entry at or before our distance that is not us (an exact tie is an overlap: negative gap).
            for (int i = pos - 1; i >= 0; i--)
            {
                int idx = list[i];
                if (idx == entryIndex) continue;
                ref var o = ref entries[idx];
                behind = self.Rear - o.Front;
                behindSpeed = o.Speed;
                break;
            }
            return LaneGaps.Of(ahead, aheadSpeed, behind, behindSpeed);
        }

        /// <summary>Gaps in the entry's own lane (ahead = leader).</summary>
        public LaneGaps QueryOwnLane(int entryIndex) => Query(entryIndex, MathUtil.Clamp(entries[entryIndex].Lane, 0, laneCount - 1));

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

        /// <summary>
        /// Checks whether a vehicle of the given length could be placed at a distance in a lane with at
        /// least requiredGap bumper to bumper to both neighbours. Outputs the neighbour gaps found.
        /// </summary>
        public bool IsGapFree(int lane, float distance, float length, float requiredGap, out float gapAhead, out float gapBehind)
        {
            gapAhead = float.PositiveInfinity; gapBehind = float.PositiveInfinity;
            if (lane < 0 || lane >= laneCount) return false;
            var list = lanes[lane];
            float front = distance + length * 0.5f, rear = distance - length * 0.5f;
            int pos = UpperBound(list, distance);
            if (pos < list.Count) gapAhead = entries[list[pos]].Rear - front;
            if (pos > 0) gapBehind = rear - entries[list[pos - 1]].Front;
            return gapAhead >= requiredGap && gapBehind >= requiredGap;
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

        /// <summary>Entry index of the i-th vehicle (sorted by distance) in a lane.</summary>
        public int LaneEntryAt(int lane, int i) => lanes[lane][i];
    }
}
