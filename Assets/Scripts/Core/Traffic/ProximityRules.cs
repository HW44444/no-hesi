using System;

namespace NoHesi.Core.Traffic
{
    /// <summary>Thresholds and reward constants for near misses and lane splits (brief §4, design §9.5/§9.6/§12.1).</summary>
    [Serializable]
    public sealed class ProximitySettings
    {
        /// <summary>Width of the player's bike used for the box tests.</summary>
        public float BikeWidthM = 0.7f;
        /// <summary>A pass counts as a near miss when the smallest lateral gap was below this.</summary>
        public float NearMissMaxGapM = 0.9f;
        /// <summary>…and the closing (relative longitudinal) speed exceeded this.</summary>
        public float NearMissMinClosingMs = 8f;
        /// <summary>Gap tiers: tier 1 below NearMissMaxGapM, tier 2 below this, tier 3 below the next.</summary>
        public float NearMissTightGapM = 0.5f, NearMissInsaneGapM = 0.25f;
        /// <summary>Closing speed above which the tier is bumped by one.</summary>
        public float NearMissFastClosingMs = 20f;
        /// <summary>Seconds after a credited near miss before the same vehicle can pay again.</summary>
        public float NearMissCooldownS = 3f;
        /// <summary>An encounter that receives no update for this long is dropped (vehicle despawned).</summary>
        public float EncounterStaleS = 1f;
        /// <summary>Design §9.6 money: 25 · (1 + (relKmh − 40) / 100) · proximity, proximity 1 at the outer gap → max at the inner gap.</summary>
        public float NearMissBaseReward = 25f;
        public float NearMissSpeedStartKmh = 40f;
        public float NearMissSpeedPerKmh = 0.01f;
        public float NearMissProximityOuterM = 0.6f, NearMissProximityInnerM = 0.15f, NearMissProximityMax = 2f;
        /// <summary>Lane split: both lateral gaps (bike side to vehicle side) below this…</summary>
        public float LaneSplitMaxGapM = 1.4f;
        /// <summary>…for at least this much travel.</summary>
        public float LaneSplitMinTravelM = 4f;
        /// <summary>The bike must be at least this much faster than the slower of the two vehicles (design: 30 km/h).</summary>
        public float LaneSplitMinSpeedAdvantageMs = 8.33f;
        /// <summary>Seconds before the same pair can pay again.</summary>
        public float LaneSplitCooldownS = 5f;
        /// <summary>The two vehicles must overlap lengthwise by at least this much to form a gap to split (design §9.5).</summary>
        public float LaneSplitMinOverlapM = 1f;
        /// <summary>Design §9.5 money: 10 + 15 · (1 − clearance / 1.4), clearance = vehicle gap − bike width.</summary>
        public float LaneSplitBaseReward = 10f, LaneSplitTightBonus = 15f, LaneSplitMaxClearanceM = 1.4f, LaneSplitBikeWidthM = 0.8f;
    }

    /// <summary>Pure predicates and reward formulas shared by the trackers and the tests.</summary>
    public static class ProximityRules
    {
        public static bool IsNearMiss(float minLateralGapM, float maxClosingSpeedMs, bool contact, ProximitySettings s)
            => !contact && minLateralGapM < s.NearMissMaxGapM && maxClosingSpeedMs > s.NearMissMinClosingMs;

        /// <summary>1 = close, 2 = tight, 3 = insane; +1 when closing fast (capped at 4). 0 when not a near miss.</summary>
        public static int NearMissTier(float gapM, float closingMs, ProximitySettings s)
        {
            if (gapM >= s.NearMissMaxGapM || closingMs <= s.NearMissMinClosingMs) return 0;
            int tier = gapM < s.NearMissInsaneGapM ? 3 : (gapM < s.NearMissTightGapM ? 2 : 1);
            if (closingMs > s.NearMissFastClosingMs) tier++;
            return tier > 4 ? 4 : tier;
        }

        public static float NearMissProximityFactor(float gapM, ProximitySettings s)
            => MathUtil.Lerp(1f, s.NearMissProximityMax, MathUtil.InverseLerp(s.NearMissProximityOuterM, s.NearMissProximityInnerM, gapM));

        /// <summary>Design §9.6 formula (used when the Progression economy is absent and by the tests).</summary>
        public static long NearMissReward(float gapM, float closingMs, ProximitySettings s) => (long)Math.Round(NearMissScore(gapM, closingMs, s));

        /// <summary>The reward before rounding: ranks the instants of one pass.</summary>
        public static float NearMissScore(float gapM, float closingMs, ProximitySettings s)
        {
            float relKmh = Units.MsToKmh(MathUtil.Abs(closingMs));
            float speedTerm = 1f + MathUtil.Max(0f, relKmh - s.NearMissSpeedStartKmh) * s.NearMissSpeedPerKmh;
            return s.NearMissBaseReward * speedTerm * NearMissProximityFactor(gapM, s);
        }

        public static bool IsLaneSplit(float gapLeftM, float gapRightM, float travelledM, float bikeSpeedMs, float slowerVehicleSpeedMs, ProximitySettings s)
            => gapLeftM < s.LaneSplitMaxGapM && gapRightM < s.LaneSplitMaxGapM && travelledM >= s.LaneSplitMinTravelM
               && bikeSpeedMs - slowerVehicleSpeedMs >= s.LaneSplitMinSpeedAdvantageMs;

        /// <summary>Length over which two vehicles are beside each other: their front and rear positions along the road (negative = staggered).</summary>
        public static float LongitudinalOverlap(float frontA, float rearA, float frontB, float rearB) => MathUtil.Min(frontA, frontB) - MathUtil.Max(rearA, rearB);

        /// <summary>
        /// Lateral gap between the bike and a vehicle's side when the bike leans: the smaller of the gap at the tyres and
        /// the one at the handlebar / rider height. Both laterals are measured from the vehicle's centreline.
        /// </summary>
        public static float SideGap(float lateralAtTyresM, float lateralAtBarsM, float vehicleHalfWidthM, float bikeHalfWidthM)
            => MathUtil.Min(MathUtil.Abs(lateralAtTyresM), MathUtil.Abs(lateralAtBarsM)) - vehicleHalfWidthM - bikeHalfWidthM;

        /// <summary>Clearance for scoring: gap between the two vehicles minus the bike width, clamped.</summary>
        public static float LaneSplitClearance(float vehicleGapM, ProximitySettings s)
            => MathUtil.Clamp(vehicleGapM - s.LaneSplitBikeWidthM, 0f, s.LaneSplitMaxClearanceM);

        /// <summary>Design §9.5 formula.</summary>
        public static long LaneSplitReward(float vehicleGapM, ProximitySettings s)
        {
            float c = LaneSplitClearance(vehicleGapM, s);
            return (long)Math.Round(s.LaneSplitBaseReward + s.LaneSplitTightBonus * (1f - c / MathUtil.Max(0.01f, s.LaneSplitMaxClearanceM)));
        }
    }

    /// <summary>
    /// Tracks encounters between the bike and vehicles (one slot per vehicle id, fixed capacity, no
    /// allocation). An encounter opens while the bike is alongside a vehicle, records its best instant (the
    /// lateral gap and closing speed that occurred together and pay most) and any contact, and is credited once when it ends.
    /// </summary>
    public sealed class NearMissTracker
    {
        struct Slot
        {
            public int Id;
            public bool Active;
            public float Gap, Closing, Score, LastUpdate;
            public bool Contact;
        }

        readonly ProximitySettings s;
        readonly Slot[] slots;
        readonly int[] cooldownIds;
        readonly float[] cooldownUntil;
        int cooldownCursor;

        public NearMissTracker(ProximitySettings settings, int capacity = 32)
        {
            s = settings ?? new ProximitySettings();
            slots = new Slot[capacity < 4 ? 4 : capacity];
            cooldownIds = new int[slots.Length];
            cooldownUntil = new float[slots.Length];
            for (int i = 0; i < cooldownIds.Length; i++) cooldownIds[i] = -1;
        }

        public ProximitySettings Settings => s;
        public int ActiveEncounters { get { int n = 0; for (int i = 0; i < slots.Length; i++) if (slots[i].Active) n++; return n; } }

        public void Reset()
        {
            for (int i = 0; i < slots.Length; i++) slots[i] = default;
            for (int i = 0; i < cooldownIds.Length; i++) { cooldownIds[i] = -1; cooldownUntil[i] = 0f; }
        }

        /// <summary>
        /// Feeds one vehicle's relation to the bike for this step. <paramref name="alongside"/> is true while the
        /// bike overlaps the vehicle longitudinally. Returns true (and fills <paramref name="info"/>) exactly
        /// when an encounter ends and qualifies. Reward is the design formula; the runtime may overwrite it.
        /// </summary>
        public bool Update(int vehicleId, bool alongside, float lateralGapM, float closingSpeedMs, bool contact, float nowS, out NearMissInfo info)
        {
            info = default;
            int slot = Find(vehicleId);
            if (alongside)
            {
                if (slot < 0)
                {
                    slot = FindFree(nowS);
                    if (slot < 0) return false;
                    slots[slot] = new Slot { Id = vehicleId, Active = true, Gap = float.PositiveInfinity };
                }
                ref var e = ref slots[slot];
                // Gap and speed count together: closing fast a lane away and touching mirrors at matched speed are not a near miss.
                float c = MathUtil.Abs(closingSpeedMs);
                float score = ProximityRules.IsNearMiss(lateralGapM, c, false, s) ? ProximityRules.NearMissScore(lateralGapM, c, s) : 0f;
                if (score > e.Score || (score == e.Score && lateralGapM < e.Gap)) { e.Score = score; e.Gap = lateralGapM; e.Closing = c; }
                if (contact) e.Contact = true;
                e.LastUpdate = nowS;
                return false;
            }
            if (slot < 0) return false;
            if (contact) slots[slot].Contact = true;
            return Close(slot, nowS, out info);
        }

        /// <summary>Drops encounters that stopped receiving updates (vehicle despawned); never credits them.</summary>
        public void Tick(float nowS)
        {
            for (int i = 0; i < slots.Length; i++)
                if (slots[i].Active && nowS - slots[i].LastUpdate > s.EncounterStaleS) slots[i].Active = false;
        }

        bool Close(int slot, float nowS, out NearMissInfo info)
        {
            ref var e = ref slots[slot];
            e.Active = false;
            info = default;
            if (!ProximityRules.IsNearMiss(e.Gap, e.Closing, e.Contact, s)) return false;
            if (OnCooldown(e.Id, nowS)) return false;
            info = new NearMissInfo { GapM = e.Gap, ClosingSpeedMs = e.Closing, Reward = ProximityRules.NearMissReward(e.Gap, e.Closing, s) };
            StartCooldown(e.Id, nowS);
            return true;
        }

        int Find(int id)
        {
            for (int i = 0; i < slots.Length; i++) if (slots[i].Active && slots[i].Id == id) return i;
            return -1;
        }

        int FindFree(float nowS)
        {
            int oldest = -1; float oldestT = float.PositiveInfinity;
            for (int i = 0; i < slots.Length; i++)
            {
                if (!slots[i].Active) return i;
                if (slots[i].LastUpdate < oldestT) { oldestT = slots[i].LastUpdate; oldest = i; }
            }
            // All busy: recycle the stalest one only if it has gone stale.
            return oldest >= 0 && nowS - oldestT > s.EncounterStaleS ? oldest : -1;
        }

        bool OnCooldown(int id, float nowS)
        {
            for (int i = 0; i < cooldownIds.Length; i++) if (cooldownIds[i] == id && nowS < cooldownUntil[i]) return true;
            return false;
        }

        void StartCooldown(int id, float nowS)
        {
            for (int i = 0; i < cooldownIds.Length; i++) if (cooldownIds[i] == id) { cooldownUntil[i] = nowS + s.NearMissCooldownS; return; }
            cooldownIds[cooldownCursor] = id;
            cooldownUntil[cooldownCursor] = nowS + s.NearMissCooldownS;
            cooldownCursor = (cooldownCursor + 1) % cooldownIds.Length;
        }
    }

    /// <summary>
    /// Tracks the bike riding between two vehicles in adjacent lanes. The runtime feeds the nearest
    /// vehicle on each side every step; the tracker accumulates travel while both gaps are tight and
    /// credits the pair once when the split ends (or when the pair changes), with a per-pair cooldown.
    /// </summary>
    public sealed class LaneSplitTracker
    {
        readonly ProximitySettings s;
        int idA = -1, idB = -1;
        float travelled, minGapSum, maxSlowerSpeed, bikeSpeedSum;
        int samples;
        bool active;
        readonly int[] pairA, pairB;
        readonly float[] pairUntil;
        int cursor;

        public LaneSplitTracker(ProximitySettings settings, int pairCapacity = 16)
        {
            s = settings ?? new ProximitySettings();
            pairA = new int[pairCapacity < 2 ? 2 : pairCapacity];
            pairB = new int[pairA.Length];
            pairUntil = new float[pairA.Length];
            for (int i = 0; i < pairA.Length; i++) { pairA[i] = -1; pairB[i] = -1; }
        }

        public ProximitySettings Settings => s;
        public bool Active => active;
        public float TravelledM => travelled;

        public void Reset()
        {
            active = false; idA = idB = -1; travelled = 0f; minGapSum = float.PositiveInfinity; maxSlowerSpeed = 0f; bikeSpeedSum = 0f; samples = 0;
            for (int i = 0; i < pairA.Length; i++) { pairA[i] = -1; pairB[i] = -1; pairUntil[i] = 0f; }
        }

        /// <summary>
        /// One step. <paramref name="between"/> says whether vehicles exist on both sides with both lateral gaps
        /// below the threshold. Returns true when a split just ended and qualifies.
        /// </summary>
        public bool Update(bool between, int leftId, int rightId, float gapLeftM, float gapRightM, float bikeSpeedMs, float slowerVehicleSpeedMs, float travelDeltaM, float nowS, out LaneSplitInfo info)
        {
            info = default;
            bool tight = between && gapLeftM < s.LaneSplitMaxGapM && gapRightM < s.LaneSplitMaxGapM;
            bool credited = false;
            if (active && (!tight || leftId != idA || rightId != idB))
            {
                credited = Close(nowS, out info);
            }
            if (tight)
            {
                if (!active)
                {
                    active = true; idA = leftId; idB = rightId; travelled = 0f; minGapSum = float.PositiveInfinity; maxSlowerSpeed = 0f; bikeSpeedSum = 0f; samples = 0;
                }
                travelled += MathUtil.Max(0f, travelDeltaM);
                float gapSum = gapLeftM + gapRightM + s.BikeWidthM;   // vehicle side to vehicle side
                if (gapSum < minGapSum) minGapSum = gapSum;
                if (slowerVehicleSpeedMs > maxSlowerSpeed) maxSlowerSpeed = slowerVehicleSpeedMs;
                bikeSpeedSum += bikeSpeedMs;
                samples++;
            }
            return credited;
        }

        bool Close(float nowS, out LaneSplitInfo info)
        {
            info = default;
            active = false;
            float avgBike = samples > 0 ? bikeSpeedSum / samples : 0f;
            if (!ProximityRules.IsLaneSplit(0f, 0f, travelled, avgBike, maxSlowerSpeed, s)) return false;
            if (OnCooldown(idA, idB, nowS)) return false;
            info = new LaneSplitInfo { GapM = minGapSum, PlayerSpeedMs = avgBike, LengthM = travelled, Reward = ProximityRules.LaneSplitReward(minGapSum, s) };
            StartCooldown(idA, idB, nowS);
            return true;
        }

        bool OnCooldown(int a, int b, float nowS)
        {
            for (int i = 0; i < pairA.Length; i++)
                if (((pairA[i] == a && pairB[i] == b) || (pairA[i] == b && pairB[i] == a)) && nowS < pairUntil[i]) return true;
            return false;
        }

        void StartCooldown(int a, int b, float nowS)
        {
            pairA[cursor] = a; pairB[cursor] = b; pairUntil[cursor] = nowS + s.LaneSplitCooldownS;
            cursor = (cursor + 1) % pairA.Length;
        }
    }
}
