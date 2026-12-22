using System;

namespace NoHesi.Core.Traffic
{
    public enum TrafficSignal { None, Left, Right, Hazard }

    /// <summary>Driver states of design §9.3. Brake = hard braking for a stopped obstacle ahead (crash debris, a stalled car) or a startle tap.</summary>
    public enum TrafficState { Cruise, Follow, ChangingLane, Merging, Mistake, Brake }

    public enum MistakeKind { None, BrakeCheck, Drift, SuddenSlow, LateSignal, Unsignalled }

    /// <summary>Neighbour gaps in one adjacent lane (bumper to bumper, +∞ when empty).</summary>
    public struct LaneGaps
    {
        public bool Exists;
        public float GapAhead;
        public float AheadSpeed;
        public float GapBehind;
        public float BehindSpeed;
        /// <summary>Deceleration the one behind brakes with (spawn checks); 0 = unknown.</summary>
        public float BehindBrakeMs2;
        /// <summary>A vehicle (not the player or debris) overlaps us lengthwise in this lane.</summary>
        public bool VehicleAlongside;
        /// <summary>True when the nearest one behind is a traffic vehicle, not the player or debris.</summary>
        public bool BehindIsVehicle;
        /// <summary>The line between our lane and this one is taken beside us (another bike, or a body too wide to pass there).</summary>
        public bool LineBlocked;
        /// <summary>A police car with its siren on is coming up behind us in this lane.</summary>
        public bool SirenBehind;

        public static LaneGaps Missing => new LaneGaps { Exists = false, GapAhead = float.PositiveInfinity, GapBehind = float.PositiveInfinity };
        public static LaneGaps Empty => new LaneGaps { Exists = true, GapAhead = float.PositiveInfinity, GapBehind = float.PositiveInfinity };
        public static LaneGaps Of(float gapAhead, float aheadSpeed, float gapBehind, float behindSpeed)
            => new LaneGaps { Exists = true, GapAhead = gapAhead, AheadSpeed = aheadSpeed, GapBehind = gapBehind, BehindSpeed = behindSpeed };
    }

    /// <summary>A road user to keep a distance to. Exists = false: nobody.</summary>
    public struct LeaderInfo
    {
        public bool Exists;
        public float Gap;
        public float Speed;
        public float Accel;
    }

    /// <summary>Everything the brain sees in one step. Filled by <see cref="LaneRegistry.Sense"/> and, for the road, by the TrafficManager.</summary>
    public struct BrainInputs
    {
        public float Speed;
        /// <summary>Bumper-to-bumper gap to the nearest road user ahead whose body is in our way where we are now; +∞ when none.</summary>
        public float GapAhead;
        public float LeaderSpeed;
        public float LeaderAccel;
        /// <summary>The leader we will meet where the present lateral manoeuvre takes us (target lane, or back in our lane), if it is another one.</summary>
        public LeaderInfo PathLeader;
        /// <summary>A merger ahead that signals into our lane but has not moved yet: open a gap for it, comfortably.</summary>
        public LeaderInfo Claim;
        /// <summary>Who occupies our own lane, in our way or not (matters to a motorcycle on the lane line). Exists = false: not known.</summary>
        public LaneGaps Own;
        public LaneGaps Left, Right;
        public int LaneCount;
        public float LaneWidthM;
        /// <summary>Distance to the start of the next lane-drop taper; +∞ when none is known.</summary>
        public float LaneDropDistanceM;
        public bool LaneDropsOnLeft;
        /// <summary>A neighbour is signalling into this lane just ahead (courtesy: ease off).</summary>
        public bool NeighbourSignallingIn;
        public float Difficulty01;

        public static BrainInputs FreeRoad(float speed, int laneCount, float laneWidth = 3.6f) => new BrainInputs
        {
            Speed = speed, GapAhead = float.PositiveInfinity, Left = LaneGaps.Missing, Right = LaneGaps.Missing,
            LaneCount = laneCount, LaneWidthM = laneWidth, LaneDropDistanceM = float.PositiveInfinity
        };
    }

    /// <summary>What the runtime applies after a step.</summary>
    public struct BrainOutput
    {
        public float Acceleration;
        public int Lane;
        public int TargetLane;
        /// <summary>Eased 0..1 progress from Lane to TargetLane.</summary>
        public float LateralBlend;
        /// <summary>Extra lateral offset in metres (mistake drift, lane splitting, easing back onto a lane centre), + = right.</summary>
        public float LateralDriftM;
        public TrafficSignal Signal;
        public bool BrakeLights;
        public TrafficState State;
        public MistakeKind Mistake;
        /// <summary>True while a lane change moves the vehicle between its two lanes.</summary>
        public bool IsMovingLaterally;
        /// <summary>True while signalling before a lane change / merge.</summary>
        public bool IsSignalling;
        /// <summary>True while a merger signals: the vehicle behind in the target lane treats it as its leader (zip courtesy).</summary>
        public bool ClaimsTargetLane;
        /// <summary>True while a startle brake tap is active (design §9.3: the driver the player just buzzed taps the brake and honks).</summary>
        public bool Startled;
        /// <summary>True while a motorcycle rides the lane line between two lanes (design §9.1: lane-splits occasionally).</summary>
        public bool LaneSplitting;
    }

    /// <summary>Tunables of the brain. Plain fields; the Runtime mirrors them in the Inspector.</summary>
    [Serializable]
    public sealed class TrafficBrainSettings
    {
        /// <summary>IDM jam distance s0 (bumper to bumper at standstill).</summary>
        public float JamDistanceM = 2.0f;
        public float IdmDelta = 4f;
        /// <summary>Seconds of signalling before the lateral move starts.</summary>
        public float SignalTimeS = 1.2f;
        /// <summary>A lane change can still be aborted while the raw progress is below this.</summary>
        public float AbortBlendMax = 0.5f;
        /// <summary>Target-lane acceptance: gap ahead ≥ this headway at own speed (+ s0).</summary>
        public float GapAheadHeadwayS = 1.2f;
        /// <summary>Target-lane acceptance: gap behind ≥ this headway at the rear vehicle's speed (+ s0).</summary>
        public float GapBehindHeadwayS = 1.5f;
        /// <summary>Overtaking is evaluated this often while following.</summary>
        public float OvertakeEvalIntervalS = 1.5f;
        /// <summary>The leader must be at least this much slower than our desired speed to trigger an overtake.</summary>
        public float OvertakeSpeedDeficitMs = 2.0f;
        /// <summary>Only consider overtaking when the leader is within this many headways.</summary>
        public float OvertakeHeadwayFactor = 2.5f;
        /// <summary>A candidate lane whose leader is further away than this counts as faster regardless of its speed.</summary>
        public float FarLeaderGapM = 80f;
        /// <summary>Chance per evaluation (× willingness) of drifting back to the preferred lane when unobstructed.</summary>
        public float ReturnToPreferredChance = 0.3f;
        /// <summary>Headway (aggressiveness) scale at difficulty 1; 1.0 at difficulty 0 (design §11).</summary>
        public float HeadwayScaleAtMax = 0.6f;
        /// <summary>Lane-change willingness is multiplied by (1 + this × difficulty).</summary>
        public float WillingnessGainAtMax = 1.0f;
        /// <summary>Merge gap acceptance shrinks to this factor right at the taper.</summary>
        public float MergeMinGapFactor = 0.35f;
        /// <summary>Desired speed falls to this fraction while a merger waits for a gap at the taper.</summary>
        public float MergeSlowdownFactor = 0.5f;
        /// <summary>Within this distance of the taper the merge is forced (the lane is physically ending) unless another vehicle is right beside: then the merger brakes and drops in behind it.</summary>
        public float MergeForceDistanceM = 15f;
        /// <summary>A merger nobody lets in plans to be able to stop this far past the start of the taper (m).</summary>
        public float MergeStopMarginM = 5f;
        /// <summary>How late it brakes for that stop: 0 = as soon as comfortable braking is needed, 1 = only at emergency braking. Late enough for the zip to work first.</summary>
        public float MergeStopUrgency = 0.4f;
        /// <summary>A vehicle whose lane has ended waits outside its new lane while another one is beside it, once it is further out than this (m).</summary>
        public float LaneEndYieldOffsetM = 0.4f;
        /// <summary>A lane drop whose taper start is further behind than this has been passed and is ignored.</summary>
        public float LaneDropPassedM = 35f;
        /// <summary>Hazard lights below this speed, for a waiting merger and for a car held up by a stopped obstacle.</summary>
        public float HazardSpeedMs = 3f;
        /// <summary>Desired speed factor when a neighbour signals into the lane ahead (design: ease off 10 %).</summary>
        public float CourtesyFactor = 0.9f;
        /// <summary>Driver mistakes per vehicle per minute at difficulty 0 and 1 (ease-in, design §11).</summary>
        public float MistakeRateAtMin = 0.05f, MistakeRateAtMax = 0.5f;
        /// <summary>Minimum seconds between two mistakes of the same vehicle.</summary>
        public float MistakeCooldownS = 4f;
        public float BrakeCheckS = 1.0f;
        public float BrakeCheckDecelMs2 = 3.0f;
        /// <summary>Drift mistake (design §9.3: 0.4 m into the neighbouring lane for 2 s): ramp in, hold, ramp out (seconds) and how far the body reaches over the line.</summary>
        public float DriftRampS = 1.8f, DriftHoldS = 2.0f;
        public float DriftIntrusionM = 0.4f;
        /// <summary>A drift only goes toward a neighbouring lane whose nearest vehicles are at least this far away (bumper to bumper).</summary>
        public float DriftClearGapM = 8f;
        public float SuddenSlowS = 3.0f;
        public float SuddenSlowFactor = 0.7f;
        public float LateSignalTimeS = 0.3f;
        /// <summary>Gap acceptance factor used by the reckless (late/unsignalled) lane changes.</summary>
        public float RecklessGapFactor = 0.5f;
        /// <summary>Brake lights come on below this acceleration (m/s²).</summary>
        public float BrakeLightThresholdMs2 = -0.6f;
        /// <summary>Startle (design §9.3): chance that a driver the player passes within StartleGapM at over StartleRelativeSpeedMs taps the brake.</summary>
        public float StartleChance = 0.3f;
        /// <summary>Duration of the startle brake tap (s).</summary>
        public float StartleBrakeS = 0.2f;
        /// <summary>Deceleration of the startle brake tap (m/s²).</summary>
        public float StartleDecelMs2 = 3f;
        /// <summary>One startle roll per pass: a vehicle cannot be startled again for this long (s).</summary>
        public float StartleCooldownS = 3f;
        /// <summary>A leader slower than this counts as a stopped obstacle (crash debris, stalled car) for the Brake state (m/s).</summary>
        public float ObstacleSpeedMs = 2f;
        /// <summary>Lane splitting (motorcycles): chance per overtake evaluation of moving onto the lane line when held up.</summary>
        public float LaneSplitChance = 0.5f;
        /// <summary>Longest time a motorcycle stays on the lane line before drifting back (s).</summary>
        public float LaneSplitHoldS = 8f;
        /// <summary>Ramp in / out time of the lane-split offset (s).</summary>
        public float LaneSplitRampS = 1.2f;
        /// <summary>Lane-split offset as a fraction of the lane width (0.5 = exactly on the line).</summary>
        public float LaneSplitLaneFraction = 0.5f;
        /// <summary>A splitting motorcycle filters past the vehicles beside it at most this much faster than the slowest of them (m/s).</summary>
        public float LaneSplitSpeedAdvantageMs = 5f;
        /// <summary>Vehicles in the two lanes beside the line set the filtering speed when they are closer than this (m).</summary>
        public float LaneSplitLookaheadM = 40f;
        /// <summary>Steepest path a vehicle can take sideways: metres across per metre travelled. A standing vehicle cannot move sideways at all.</summary>
        public float MaxLateralSlope = 0.3f;
        /// <summary>Below this speed no voluntary lane change starts unless there is room ahead to steer out.</summary>
        public float MinLaneChangeSpeedMs = 3f;
        /// <summary>Room needed to steer out from behind a stopped obstacle (m, bumper to bumper).</summary>
        public float PullOutRoomM = 12f;
        /// <summary>A driver with a siren behind in the own lane needs between this and twice this long to react (s), then changes
        /// lane as soon as there is a safe gap; nobody pulls out in front of a siren. 0 or less = civilians ignore sirens.</summary>
        public float SirenReactionS = 0.7f;
    }

    /// <summary>
    /// Pure driver state machine for one traffic vehicle: Cruise / Follow (IDM) / ChangingLane / Merging /
    /// Mistake. Deterministic given its seed and inputs. Call <see cref="Step"/> once per physics step.
    /// Lane indices are 0 = leftmost; the brain owns the current lane and tells the runtime through
    /// <see cref="Last"/>. Lane-count changes of the road are applied with <see cref="ShiftLanes"/>.
    /// </summary>
    public sealed class TrafficBrain
    {
        enum Phase { None, Signalling, Moving, Aborting }

        readonly TrafficBrainSettings s;
        VehicleArchetype archetype;
        TrafficRng rng;

        int lane, targetLane, laneCount = 1;
        float cruiseSpeed;
        TrafficState state;
        Phase phase;
        float signalTimer, signalRequired;
        float blend;             // raw 0..1 progress of the lateral move
        float evalTimer;
        float sirenTimer, sirenReaction = 1f;
        int yieldCount;
        bool signalShown;        // false for unsignalled changes
        bool forced;             // RequestLaneChange(force): ignore gap checks and never abort

        MistakeKind mistake;
        float mistakeTimer, mistakeDuration, mistakeCooldown;
        float driftSign;
        int mistakeCount;
        bool mistakeStartedThisStep;

        float startleTimer, startleCooldown;
        int startleCount;
        bool splitting;          // lane split in progress (ramping in, holding or ramping out)
        bool splitEnding;
        bool splitOutwards;      // heading for (or holding) the lane line; false while moving back into the lane
        float splitTimer, splitEnvelope, splitSign;
        int laneSplitCount;

        float manoeuvreOffset;            // metres, + = right: drift mistake or lane split, limited by how fast we drive
        float residual;                   // lanes, + = right: what is left to steer back when the lane we were in ceased to exist
        float residualFrom, residualProgress;
        float laneWidth = 3.6f;

        BrainOutput last;

        public TrafficBrain(TrafficBrainSettings settings, VehicleArchetype archetype, int seed, float cruiseSpeedMs, int lane, int laneCount)
        {
            s = settings ?? new TrafficBrainSettings();
            Reset(archetype, seed, cruiseSpeedMs, lane, laneCount);
        }

        public void Reset(VehicleArchetype archetype, int seed, float cruiseSpeedMs, int lane, int laneCount)
        {
            this.archetype = archetype ?? VehicleCatalog.Get(VehicleArchetypeId.Sedan);
            rng = new TrafficRng(seed);
            cruiseSpeed = MathUtil.Max(1f, cruiseSpeedMs);
            this.laneCount = MathUtil.Clamp(laneCount, 1, 4);
            this.lane = MathUtil.Clamp(lane, 0, this.laneCount - 1);
            targetLane = this.lane;
            state = TrafficState.Cruise;
            phase = Phase.None;
            signalTimer = 0f; signalRequired = s.SignalTimeS; blend = 0f;
            evalTimer = rng.Range(0f, s.OvertakeEvalIntervalS);   // stagger evaluations across vehicles
            sirenTimer = 0f; sirenReaction = 1f + (seed & 0xff) / 255f; yieldCount = 0;      // not from rng: the rest of the traffic stays the same with and without police
            signalShown = true;
            mistake = MistakeKind.None; mistakeTimer = 0f; mistakeDuration = 0f; mistakeCooldown = 0f; driftSign = 1f;
            mistakeCount = 0; mistakeStartedThisStep = false;
            startleTimer = 0f; startleCooldown = 0f; startleCount = 0;
            splitting = false; splitEnding = false; splitOutwards = false; splitTimer = 0f; splitEnvelope = 0f; splitSign = 1f; laneSplitCount = 0;
            manoeuvreOffset = 0f; residual = 0f; residualFrom = 0f; residualProgress = 0f;
            last = default;
            last.Lane = this.lane; last.TargetLane = targetLane;
        }

        public TrafficBrainSettings Settings => s;
        public VehicleArchetype Archetype => archetype;
        public int Lane => lane;
        public int TargetLane => targetLane;
        public int LaneCount => laneCount;
        public float CruiseSpeedMs { get => cruiseSpeed; set => cruiseSpeed = MathUtil.Max(1f, value); }
        public TrafficState State => state;
        public MistakeKind ActiveMistake => mistake;
        public int MistakeCount => mistakeCount;
        public bool MistakeStartedThisStep => mistakeStartedThisStep;
        /// <summary>Raw (un-eased) lateral progress 0..1.</summary>
        public float RawBlend => blend;
        public bool IsChangingLane => state == TrafficState.ChangingLane || state == TrafficState.Merging;
        public bool IsSignalling => phase == Phase.Signalling;
        public bool IsMovingLaterally => phase == Phase.Moving || phase == Phase.Aborting;
        public float SignalTimeRequired => signalRequired;
        public BrainOutput Last => last;
        /// <summary>True while the startle brake tap is active.</summary>
        public bool IsStartled => startleTimer > 0f;
        public int StartleCount => startleCount;
        /// <summary>True while a lane split is in progress (including the ramps).</summary>
        public bool IsLaneSplitting => splitting;
        public int LaneSplitCount => laneSplitCount;
        /// <summary>Lane changes started to let a siren pass.</summary>
        public int YieldCount => yieldCount;
        /// <summary>Where the vehicle is, as a fractional lane index (a whole number is a lane centre).</summary>
        public float LateralLanes => MathUtil.Lerp(lane, targetLane, MathUtil.SmoothStep(blend)) + residual + manoeuvreOffset / laneWidth;
        /// <summary>Where the current manoeuvre takes it: the target lane, the lane line of a split, else the centre of its lane.</summary>
        public float HeadingLanes
        {
            get
            {
                if (phase == Phase.Moving) return targetLane;
                if (splitting && splitOutwards) return lane + splitSign * s.LaneSplitLaneFraction;
                return lane;
            }
        }

        /// <summary>
        /// The player just buzzed this vehicle (design §9.3: within 0.5 m at over 40 km/h relative). Rolls the startle
        /// chance once per pass (a cooldown swallows the repeated calls of one encounter); when it hits, the driver taps
        /// the brake for StartleBrakeS at StartleDecelMs2 and the output's Startled flag asks the runtime for a horn.
        /// Returns true when the driver startled.
        /// </summary>
        public bool Startle()
        {
            if (startleCooldown > 0f) return false;
            startleCooldown = MathUtil.Max(0.01f, s.StartleCooldownS);
            if (!rng.Chance(MathUtil.Clamp01(s.StartleChance))) return false;
            startleTimer = MathUtil.Max(0f, s.StartleBrakeS);
            startleCount++;
            return startleTimer > 0f;
        }

        /// <summary>Starts a voluntary lane change (gap checks still apply during signalling unless force).</summary>
        public bool RequestLaneChange(int newTargetLane, bool force = false)
        {
            if (newTargetLane < 0 || newTargetLane >= laneCount || newTargetLane == lane) return false;
            if (IsChangingLane && !force) return false;
            float before = LateralLanes;
            BeginChange(newTargetLane, TrafficState.ChangingLane, s.SignalTimeS, true);
            forced = force;
            KeepPosition(before);   // interrupting a change that was under way: carry on from here
            return true;
        }

        /// <summary>
        /// The road's integer lane count changed under the vehicle: shift indices (delta = −1 after a
        /// left-side drop, +1 after a left-side gain, 0 for right-side changes) and clamp to the new count. The
        /// vehicle stays where it is: when its lane no longer exists it eases over to the nearest one that does.
        /// </summary>
        public void ShiftLanes(int delta, int newLaneCount)
        {
            float before = LateralLanes + delta;
            laneCount = MathUtil.Clamp(newLaneCount, 1, 4);
            lane = MathUtil.Clamp(lane + delta, 0, laneCount - 1);
            targetLane = MathUtil.Clamp(targetLane + delta, 0, laneCount - 1);
            if (IsChangingLane && (targetLane == lane || phase == Phase.None)) CompleteChange();
            KeepPosition(before);
            last.Lane = lane; last.TargetLane = targetLane;
            last.LateralBlend = MathUtil.SmoothStep(blend);
            last.LateralDriftM = manoeuvreOffset + residual * laneWidth;
        }

        /// <summary>After the lane bookkeeping changed: hold the lateral position the vehicle had, and ease from there.</summary>
        void KeepPosition(float lateralLanes)
        {
            float gap = lateralLanes - LateralLanes;
            if (MathUtil.Abs(gap) < 1e-4f) return;
            residual += gap;
            residualFrom = residual;
            residualProgress = 0f;
        }

        // ------------------------------------------------------------------ step

        public BrainOutput Step(in BrainInputs inp, float dt)
        {
            if (dt <= 0f) return last;
            mistakeStartedThisStep = false;
            if (inp.LaneWidthM > 0.5f) laneWidth = inp.LaneWidthM;
            if (inp.LaneCount >= 1 && inp.LaneCount != laneCount) ShiftLanes(0, inp.LaneCount);

            float d = MathUtil.Clamp01(inp.Difficulty01);
            float headwayScale = MathUtil.Lerp(1f, s.HeadwayScaleAtMax, d);
            float headway = archetype.FollowHeadwayS * headwayScale;
            float v = MathUtil.Max(0f, inp.Speed);
            // A vehicle steers, it does not slide: the sideways speed is bounded by the speed along the road (1.5 = peak slope of the ease curve).
            float maxLateralMs = v * s.MaxLateralSlope;
            float blendRate = MathUtil.Min(1f / MathUtil.Max(0.2f, archetype.LaneChangeDurationS), maxLateralMs / (1.5f * laneWidth));

            // ---- lane drop awareness
            float lookahead = MathUtil.Max(archetype.MergeLookaheadM, s.MergeForceDistanceM + 1f);
            bool dropKnown = !float.IsInfinity(inp.LaneDropDistanceM) && inp.LaneDropDistanceM < lookahead && inp.LaneDropDistanceM > -s.LaneDropPassedM && laneCount > 1;
            int endingLane = inp.LaneDropsOnLeft ? 0 : laneCount - 1;
            bool myLaneEnds = dropKnown && lane == endingLane && !(IsMovingLaterally && targetLane != endingLane);
            float urgency = dropKnown ? MathUtil.Clamp01(1f - inp.LaneDropDistanceM / lookahead) : 0f;

            // ---- mistakes, startle, lane split
            TickMistake(dt, in inp, v, dropKnown ? endingLane : -1, d);
            if (startleCooldown > 0f) startleCooldown -= dt;
            if (startleTimer > 0f) startleTimer -= dt;
            sirenTimer = inp.Own.SirenBehind && s.SirenReactionS > 0f ? sirenTimer + dt : 0f;
            TickLaneSplit(dt, in inp, v, headway);

            // ---- desired speed
            float desired = cruiseSpeed;
            if (mistake == MistakeKind.SuddenSlow) desired *= s.SuddenSlowFactor;
            if (inp.NeighbourSignallingIn) desired *= s.CourtesyFactor;
            if (splitting && !splitEnding) desired = MathUtil.Min(desired, FilteringSpeed(in inp));
            bool blockedAtLaneEnd = false;
            float laneEndBrake = 0f;
            LeaderInfo mergeBehind = default;

            // ---- state machine
            if (state == TrafficState.Merging && !dropKnown && phase == Phase.Signalling)
            {
                // The drop is no longer ahead of us (passed the taper or lane shift): stop merging.
                CancelChange();
            }

            if (IsChangingLane)
            {
                float gapFactor = state == TrafficState.Merging ? MathUtil.Lerp(1f, s.MergeMinGapFactor, urgency) : (forced ? 0f : (signalShown && signalRequired >= s.SignalTimeS ? 1f : s.RecklessGapFactor));
                ref readonly LaneGaps target = ref (targetLane < lane ? ref inp.Left : ref inp.Right);
                bool acceptable = target.Exists && GapAcceptable(in target, v, headwayScale, gapFactor);
                if (phase == Phase.Signalling)
                {
                    signalTimer += dt;
                    if (state == TrafficState.Merging)
                    {
                        if (!target.Exists) CancelChange();
                        else
                        {
                            bool lastChance = inp.LaneDropDistanceM <= s.MergeForceDistanceM;
                            blockedAtLaneEnd = lastChance && target.VehicleAlongside && target.GapAhead <= 0f;   // one that is behind lets us in
                            bool cutsOffTraffic = target.BehindIsVehicle && target.GapBehind < s.JamDistanceM * 0.5f + BrakingRoom(target.BehindSpeed - v, target.BehindBrakeMs2);
                            bool shutOut = target.VehicleAlongside || cutsOffTraffic;
                            bool force = lastChance && !shutOut;
                            // Zip: drop in behind the vehicle that is ahead of us there, while the one behind sees our claim and
                            // drops in behind us. Whoever is further back yields, so the two never wait for each other.
                            // When nobody lets us in, slow down progressively over the last half of the way.
                            mergeBehind = new LeaderInfo { Exists = !float.IsInfinity(target.GapAhead), Gap = target.GapAhead, Speed = target.AheadSpeed };
                            if (!acceptable) desired = MathUtil.Min(desired, cruiseSpeed * MathUtil.Lerp(1f, s.MergeSlowdownFactor, 2f * urgency - 1f));
                            if (signalTimer >= signalRequired && (acceptable || force)) { phase = Phase.Moving; blend = 0f; }
                            else if (shutOut)
                            {
                                // Never run off the end beside the vehicle that did not let us in: keep a stop before it possible.
                                float needed = v * v / (2f * MathUtil.Max(0.5f, inp.LaneDropDistanceM + s.MergeStopMarginM));
                                if (needed >= MathUtil.Lerp(archetype.ComfortBrakeMs2, archetype.EmergencyBrakeMs2, s.MergeStopUrgency)) laneEndBrake = needed;
                            }
                        }
                    }
                    else
                    {
                        if ((!acceptable || !RoomToSteerOut(in inp, v)) && !forced) CancelChange();
                        else if (signalTimer >= signalRequired) { phase = Phase.Moving; blend = 0f; }
                    }
                }
                else if (phase == Phase.Moving)
                {
                    blend += dt * blendRate;
                    bool dangerous = target.Exists && (target.GapAhead < s.JamDistanceM * 0.5f || target.GapBehind < s.JamDistanceM * 0.5f);
                    bool mayAbort = blend < s.AbortBlendMax && !(state == TrafficState.Merging && inp.LaneDropDistanceM <= s.MergeForceDistanceM) && !forced;
                    if (dangerous && mayAbort) phase = Phase.Aborting;
                    else if (blend >= 1f) CompleteChange();
                }
                else if (phase == Phase.Aborting)
                {
                    blend -= dt * blendRate;
                    if (blend <= 0f) { blend = 0f; CancelChange(); }
                }
            }

            if (!IsChangingLane && mistake != MistakeKind.Drift)
            {
                if (myLaneEnds)
                {
                    int to = inp.LaneDropsOnLeft ? lane + 1 : lane - 1;
                    if (to >= 0 && to < laneCount) BeginChange(to, TrafficState.Merging, s.SignalTimeS, true);
                }
                else if (sirenTimer >= s.SirenReactionS * sirenReaction && sirenTimer > 0f && !splitting && MakeWay(in inp, v, headwayScale, dropKnown ? endingLane : -1))
                {
                    yieldCount++;
                }
                else if (mistake == MistakeKind.None && !splitting)
                {
                    evalTimer += dt;
                    if (evalTimer >= s.OvertakeEvalIntervalS)
                    {
                        evalTimer = 0f;
                        EvaluateVoluntaryChange(in inp, v, desired, headway, headwayScale, d);
                    }
                }
            }

            // ---- acceleration: the most careful of the leader in our way, the one we steer towards and a merger we let in
            float accel = Follow(v, desired, headway, inp.GapAhead, inp.LeaderSpeed, inp.LeaderAccel);
            if (inp.PathLeader.Exists) accel = MathUtil.Min(accel, Follow(v, desired, headway, inp.PathLeader.Gap, inp.PathLeader.Speed, inp.PathLeader.Accel));
            if (inp.Claim.Exists) accel = MathUtil.Min(accel, FollowGently(v, desired, headway, in inp.Claim));
            if (mergeBehind.Exists) accel = MathUtil.Min(accel, FollowGently(v, desired, headway, in mergeBehind));
            // Our lane is gone and someone is beside us in the one we ease over to: drop back, then move in.
            bool waitOutside = residual != 0f && !IsChangingLane && MathUtil.Abs(residual) * laneWidth > s.LaneEndYieldOffsetM && inp.Own.VehicleAlongside;
            if (blockedAtLaneEnd || waitOutside) accel = MathUtil.Min(accel, -archetype.ComfortBrakeMs2);
            if (laneEndBrake > 0f) accel = MathUtil.Min(accel, -laneEndBrake);
            if (mistake == MistakeKind.BrakeCheck) accel = MathUtil.Min(accel, -s.BrakeCheckDecelMs2);
            if (startleTimer > 0f) accel = MathUtil.Min(accel, -s.StartleDecelMs2);
            accel = MathUtil.Clamp(accel, -archetype.EmergencyBrakeMs2, archetype.MaxAccelMs2);
            if (v <= 0f && accel < 0f) accel = 0f;
            // Brake state: a startle tap, or braking for a stopped obstacle ahead (crash debris, a stalled car).
            bool obstacleAhead = !float.IsInfinity(inp.GapAhead) && inp.LeaderSpeed < s.ObstacleSpeedMs && v > s.ObstacleSpeedMs;
            bool braking = startleTimer > 0f || (obstacleAhead && accel < s.BrakeLightThresholdMs2);

            // ---- outputs
            TrafficSignal signal = TrafficSignal.None;
            if (IsChangingLane && signalShown && (phase == Phase.Signalling || phase == Phase.Moving)) signal = targetLane < lane ? TrafficSignal.Left : TrafficSignal.Right;
            if (state == TrafficState.Merging && phase == Phase.Signalling && v < s.HazardSpeedMs) signal = TrafficSignal.Hazard;
            // Design §9.3 Brake: hazard lights for a car brought to a stop by an obstacle (or by the queue behind one).
            bool queued = inp.GapAhead < s.JamDistanceM + headway * s.HazardSpeedMs && inp.LeaderSpeed < s.ObstacleSpeedMs;
            if (!IsChangingLane && v < s.HazardSpeedMs && queued) signal = TrafficSignal.Hazard;

            float offset = 0f;
            if (mistake == MistakeKind.Drift) offset = driftSign * DriftAmplitudeM * DriftEnvelope(mistakeTimer);
            // A lane change out of a split starts from the line: the split offset fades with the blend.
            if (splitting) offset += splitSign * s.LaneSplitLaneFraction * laneWidth * MathUtil.SmoothStep(splitEnvelope) * (1f - MathUtil.SmoothStep(blend));
            manoeuvreOffset = MathUtil.MoveTowards(manoeuvreOffset, offset, maxLateralMs * dt);
            if (residual != 0f && !waitOutside)
            {
                residualProgress += dt * blendRate;   // the same eased move as a lane change
                residual = residualProgress >= 1f ? 0f : residualFrom * (1f - MathUtil.SmoothStep(residualProgress));
            }

            last = new BrainOutput
            {
                Acceleration = accel,
                Lane = lane,
                TargetLane = targetLane,
                LateralBlend = MathUtil.SmoothStep(blend),
                LateralDriftM = manoeuvreOffset + residual * laneWidth,
                Signal = signal,
                BrakeLights = accel < s.BrakeLightThresholdMs2,
                State = mistake != MistakeKind.None ? TrafficState.Mistake : (IsChangingLane ? state : (braking ? TrafficState.Brake : FollowOrCruise(in inp, v, headway))),
                Mistake = mistake,
                IsMovingLaterally = IsMovingLaterally,
                IsSignalling = phase == Phase.Signalling,
                ClaimsTargetLane = state == TrafficState.Merging && phase == Phase.Signalling,
                Startled = startleTimer > 0f,
                LaneSplitting = splitting
            };
            if (!IsChangingLane && mistake == MistakeKind.None) state = last.State;
            return last;
        }

        float Follow(float v, float desired, float headway, float gap, float leaderSpeed, float leaderAccel)
            => IdmModel.Acceleration(v, desired, gap, float.IsInfinity(gap) ? 0f : v - leaderSpeed, archetype.MaxAccelMs2, archetype.ComfortBrakeMs2, s.JamDistanceM, headway, s.IdmDelta, leaderAccel);

        /// <summary>Opens a gap behind someone who is not in our way yet: never harder than comfortable.</summary>
        float FollowGently(float v, float desired, float headway, in LeaderInfo l)
            => MathUtil.Max(-archetype.ComfortBrakeMs2, Follow(v, desired, headway, l.Gap, l.Speed, l.Accel));

        /// <summary>A vehicle standing (or about to) right behind a stopped obstacle cannot steer around it any more.</summary>
        bool RoomToSteerOut(in BrainInputs inp, float v)
            => inp.GapAhead >= s.PullOutRoomM || (inp.LeaderSpeed >= s.ObstacleSpeedMs && v >= s.MinLaneChangeSpeedMs);

        TrafficState FollowOrCruise(in BrainInputs inp, float v, float headway)
        {
            if (float.IsInfinity(inp.GapAhead)) return TrafficState.Cruise;
            float enter = s.JamDistanceM + headway * v;
            if (state == TrafficState.Follow || state == TrafficState.Brake) return inp.GapAhead > enter * 1.5f ? TrafficState.Cruise : TrafficState.Follow;
            return inp.GapAhead < enter ? TrafficState.Follow : TrafficState.Cruise;
        }

        // ------------------------------------------------------------------ lane splitting (motorcycles)

        bool HeldUp(float gapAhead, float leaderSpeed, float v, float desired, float headway)
            => !float.IsInfinity(gapAhead) && leaderSpeed < desired - s.OvertakeSpeedDeficitMs
               && gapAhead < s.JamDistanceM + s.OvertakeHeadwayFactor * headway * MathUtil.Max(v, 5f);

        /// <summary>
        /// A lane-splitting archetype that is held up behind a slower leader occasionally moves onto the lane line (half a
        /// lane toward a neighbour lane that is not ending) and filters between the two rows: on the line the vehicles
        /// beside it are no longer in its way, so it passes them at up to LaneSplitSpeedAdvantageMs until its lane is free
        /// ahead or the hold time is over, and moves back in as soon as there is a gap beside it.
        /// </summary>
        void TickLaneSplit(float dt, in BrainInputs inp, float v, float headway)
        {
            if (!splitting) return;
            float ramp = MathUtil.Max(0.05f, s.LaneSplitRampS);
            splitTimer += dt;
            bool stillHeldUp = inp.Own.Exists ? HeldUp(inp.Own.GapAhead, inp.Own.AheadSpeed, v, cruiseSpeed, headway) : HeldUp(inp.GapAhead, inp.LeaderSpeed, v, cruiseSpeed, headway);
            // Room to move back in: enough to shed the speed difference to the one ahead, and for the one behind to do the same.
            bool clearBeside = !inp.Own.Exists || (inp.Own.GapAhead > s.JamDistanceM + BrakingRoom(v - inp.Own.AheadSpeed, archetype.ComfortBrakeMs2)
                                                   && inp.Own.GapBehind > s.JamDistanceM + BrakingRoom(inp.Own.BehindSpeed - v, inp.Own.BehindBrakeMs2));
            if (!splitEnding && (IsChangingLane || mistake != MistakeKind.None || splitTimer >= s.LaneSplitHoldS || !stillHeldUp || laneCount < 2)) splitEnding = clearBeside;
            // Not enough room to move in after all: back out to the line, unless somebody has taken it; then wait in between.
            ref readonly LaneGaps acrossLine = ref (splitSign < 0f ? ref inp.Left : ref inp.Right);
            bool lineTaken = splitEnding && !splitOutwards && acrossLine.LineBlocked;
            splitOutwards = !splitEnding || (!clearBeside && !lineTaken);
            if (splitOutwards) splitEnvelope = MathUtil.Min(1f, splitEnvelope + dt / ramp);
            else if (clearBeside)
            {
                splitEnvelope -= dt / ramp;
                if (splitEnvelope <= 0f) { splitEnvelope = 0f; splitting = false; splitEnding = false; }
            }
        }

        /// <summary>Distance needed to shed a closing speed with comfortable braking (0 when the gap is not closing).</summary>
        float BrakingRoom(float closingMs, float brakeMs2)
            => closingMs <= 0f ? 0f : closingMs * closingMs / (2f * (brakeMs2 > 0f ? brakeMs2 : archetype.ComfortBrakeMs2));

        /// <summary>Speed between two rows of vehicles: the slowest one close ahead in either lane plus the filtering advantage.</summary>
        float FilteringSpeed(in BrainInputs inp)
        {
            ref readonly LaneGaps beside = ref (splitSign < 0f ? ref inp.Left : ref inp.Right);
            float slowest = float.PositiveInfinity;
            if (inp.Own.Exists && inp.Own.GapAhead < s.LaneSplitLookaheadM) slowest = inp.Own.AheadSpeed;
            if (beside.Exists && beside.GapAhead < s.LaneSplitLookaheadM) slowest = MathUtil.Min(slowest, beside.AheadSpeed);
            return slowest + s.LaneSplitSpeedAdvantageMs;
        }

        bool TryBeginLaneSplit(in BrainInputs inp, int endingLane)
        {
            if (!archetype.LaneSplits || splitting || IsChangingLane || mistake != MistakeKind.None || laneCount < 2) return false;
            if (!rng.Chance(MathUtil.Clamp01(s.LaneSplitChance))) return false;
            // Prefer the overtaking (left) line; never split toward a lane that is ending.
            bool leftOk = lane > 0 && lane - 1 != endingLane && inp.Left.Exists && !inp.Left.LineBlocked;
            bool rightOk = lane < laneCount - 1 && lane + 1 != endingLane && inp.Right.Exists && !inp.Right.LineBlocked;
            if (!leftOk && !rightOk) return false;
            splitSign = leftOk ? -1f : 1f;
            splitting = true; splitEnding = false; splitOutwards = true; splitTimer = 0f; splitEnvelope = 0f;
            laneSplitCount++;
            return true;
        }

        bool GapAcceptable(in LaneGaps g, float v, float headwayScale, float factor)
        {
            if (!g.Exists) return false;
            float needAhead = (s.JamDistanceM + s.GapAheadHeadwayS * headwayScale * v) * factor;
            float needBehind = (s.JamDistanceM + s.GapBehindHeadwayS * headwayScale * g.BehindSpeed) * factor;
            // A rear vehicle that is already slower than us needs less room; one that is faster needs more.
            if (!float.IsInfinity(g.GapBehind)) needBehind += MathUtil.Max(0f, g.BehindSpeed - v) * 1.0f * factor;
            if (!float.IsInfinity(g.GapAhead)) needAhead += MathUtil.Max(0f, v - g.AheadSpeed) * 1.0f * factor;
            float minGap = s.JamDistanceM * 0.5f;
            return g.GapAhead >= MathUtil.Max(minGap, needAhead) && g.GapBehind >= MathUtil.Max(minGap, needBehind);
        }

        void EvaluateVoluntaryChange(in BrainInputs inp, float v, float desired, float headway, float headwayScale, float d)
        {
            if (laneCount < archetype.MinLanesForVoluntaryChange || laneCount < 2) return;
            // Never start a voluntary change into a lane that is about to end.
            bool dropKnown = !float.IsInfinity(inp.LaneDropDistanceM) && inp.LaneDropDistanceM < archetype.MergeLookaheadM * 2f;
            int endingLane = dropKnown ? (inp.LaneDropsOnLeft ? 0 : laneCount - 1) : -1;
            float willingness = MathUtil.Clamp01(archetype.LaneChangeWillingness * (1f + s.WillingnessGainAtMax * d));

            bool heldUp = HeldUp(inp.GapAhead, inp.LeaderSpeed, v, desired, headway);
            if (!RoomToSteerOut(in inp, v)) return;
            if (heldUp)
            {
                if (!rng.Chance(willingness)) { TryBeginLaneSplit(in inp, endingLane); return; }
                // Prefer the left (overtaking) lane, then the right; the new lane must actually be faster.
                if (TryLane(lane - 1, in inp.Left, v, headwayScale, inp.LeaderSpeed, endingLane)) return;
                if (TryLane(lane + 1, in inp.Right, v, headwayScale, inp.LeaderSpeed, endingLane)) return;
                TryBeginLaneSplit(in inp, endingLane);   // motorcycles: no gap to overtake, so ride the line instead
                return;
            }

            int preferred = VehicleCatalog.PreferredLaneIndex(archetype, laneCount);
            if (preferred >= 0 && preferred != lane && rng.Chance(s.ReturnToPreferredChance * willingness))
            {
                int to = preferred < lane ? lane - 1 : lane + 1;
                ref readonly LaneGaps g = ref (to < lane ? ref inp.Left : ref inp.Right);
                if (to != endingLane && g.Exists && !HeedsSiren(in g) && GapAcceptable(in g, v, headwayScale, 1f) && (float.IsInfinity(g.GapAhead) || g.AheadSpeed >= desired - s.OvertakeSpeedDeficitMs))
                    BeginChange(to, TrafficState.ChangingLane, s.SignalTimeS, true);
            }
        }

        bool TryLane(int to, in LaneGaps g, float v, float headwayScale, float leaderSpeed, int endingLane)
        {
            if (to < 0 || to >= laneCount || to == endingLane || !g.Exists || HeedsSiren(in g)) return false;
            // The new lane is worth it when it is empty, its leader is faster than ours, or its leader is far away.
            bool faster = float.IsInfinity(g.GapAhead) || g.AheadSpeed > leaderSpeed + 1f || g.GapAhead > s.FarLeaderGapM;
            if (!faster) return false;
            if (!GapAcceptable(in g, v, headwayScale, 1f)) return false;
            BeginChange(to, TrafficState.ChangingLane, s.SignalTimeS, true);
            return true;
        }

        /// <summary>Nobody pulls out in front of a siren.</summary>
        bool HeedsSiren(in LaneGaps g) => g.SirenBehind && s.SirenReactionS > 0f;

        /// <summary>
        /// Clears the lane for a police car coming up behind: to the right when there is a safe gap, else to the left. The
        /// new lane need not be faster, but it must not end and must not have a siren coming either. With no gap the driver
        /// stays in lane and keeps the pace (slowing down would only hold the police up) and tries again.
        /// </summary>
        bool MakeWay(in BrainInputs inp, float v, float headwayScale, int endingLane)
        {
            if (laneCount < 2 || v < s.MinLaneChangeSpeedMs || !RoomToSteerOut(in inp, v)) return false;
            for (int side = 1; side >= -1; side -= 2)
            {
                int to = lane + side;
                if (to < 0 || to >= laneCount || to == endingLane) continue;
                ref readonly LaneGaps g = ref (side < 0 ? ref inp.Left : ref inp.Right);
                if (g.SirenBehind || !GapAcceptable(in g, v, headwayScale, 1f)) continue;
                BeginChange(to, TrafficState.ChangingLane, s.SignalTimeS, true);
                return true;
            }
            return false;
        }

        void BeginChange(int to, TrafficState kind, float signalTime, bool showSignal)
        {
            targetLane = to;
            state = kind;
            phase = Phase.Signalling;
            signalTimer = 0f;
            signalRequired = MathUtil.Max(0f, signalTime);
            signalShown = showSignal;
            blend = 0f;
            forced = false;
        }

        void CompleteChange()
        {
            lane = targetLane;
            blend = 0f;
            splitting = false; splitEnding = false; splitEnvelope = 0f;
            phase = Phase.None;
            state = TrafficState.Cruise;
            evalTimer = 0f;
            sirenTimer = 0f;          // this step's inputs still describe the lane we have just left
            forced = false;
            signalShown = true;
        }

        void CancelChange()
        {
            targetLane = lane;
            blend = 0f;
            phase = Phase.None;
            state = TrafficState.Cruise;
            evalTimer = s.OvertakeEvalIntervalS * 0.5f;
            forced = false;
            signalShown = true;
        }

        // ------------------------------------------------------------------ mistakes

        float MistakeRatePerMinute(float d) => MathUtil.Lerp(s.MistakeRateAtMin, s.MistakeRateAtMax, d * d) * archetype.MistakeProbabilityScale;

        void TickMistake(float dt, in BrainInputs inp, float v, int endingLane, float d)
        {
            if (mistake != MistakeKind.None)
            {
                mistakeTimer += dt;
                if (mistakeTimer >= mistakeDuration)
                {
                    mistake = MistakeKind.None;
                    mistakeCooldown = s.MistakeCooldownS;
                }
                return;
            }
            if (mistakeCooldown > 0f) { mistakeCooldown -= dt; return; }
            float p = MistakeRatePerMinute(d) / 60f * dt;
            if (!rng.Chance(p)) return;
            StartMistake(in inp, v, endingLane);
        }

        void StartMistake(in BrainInputs inp, float v, int endingLane)
        {
            float roll = rng.NextFloat();
            MistakeKind kind;
            if (roll < 0.25f) kind = MistakeKind.BrakeCheck;
            else if (roll < 0.5f) kind = MistakeKind.Drift;
            else if (roll < 0.7f) kind = MistakeKind.SuddenSlow;
            else if (roll < 0.85f) kind = MistakeKind.LateSignal;
            else kind = MistakeKind.Unsignalled;

            bool hasLeader = !float.IsInfinity(inp.GapAhead) && inp.GapAhead < 80f;
            bool canSwerve = !IsChangingLane && !splitting && v >= s.MinLaneChangeSpeedMs && RoomToSteerOut(in inp, v);
            if (kind == MistakeKind.BrakeCheck && !hasLeader && v < 3f) kind = MistakeKind.SuddenSlow;
            if (kind == MistakeKind.Drift)
            {
                // Drift toward a neighbouring lane that exists and is clear beside us; otherwise make a different mistake.
                bool leftClear = lane > 0 && ClearToDrift(in inp.Left, v);
                bool rightClear = lane < laneCount - 1 && ClearToDrift(in inp.Right, v);
                if (!canSwerve || (!leftClear && !rightClear)) kind = hasLeader ? MistakeKind.BrakeCheck : MistakeKind.SuddenSlow;
                else if (leftClear && rightClear) driftSign = rng.NextFloat() < 0.5f ? -1f : 1f;
                else driftSign = leftClear ? -1f : 1f;
            }
            if (kind == MistakeKind.LateSignal || kind == MistakeKind.Unsignalled)
            {
                int to = -1;
                if (canSwerve && laneCount >= 2 && laneCount >= archetype.MinLanesForVoluntaryChange)
                {
                    bool leftOk = lane > 0 && lane - 1 != endingLane && inp.Left.Exists && inp.Left.GapAhead > s.JamDistanceM && inp.Left.GapBehind > s.JamDistanceM;
                    bool rightOk = lane < laneCount - 1 && lane + 1 != endingLane && inp.Right.Exists && inp.Right.GapAhead > s.JamDistanceM && inp.Right.GapBehind > s.JamDistanceM;
                    if (leftOk && rightOk) to = rng.NextFloat() < 0.5f ? lane - 1 : lane + 1;
                    else if (leftOk) to = lane - 1;
                    else if (rightOk) to = lane + 1;
                }
                if (to < 0) kind = hasLeader ? MistakeKind.BrakeCheck : MistakeKind.SuddenSlow;
                else BeginChange(to, TrafficState.ChangingLane, kind == MistakeKind.LateSignal ? s.LateSignalTimeS : 0f, kind == MistakeKind.LateSignal);
            }

            mistake = kind;
            mistakeTimer = 0f;
            mistakeCount++;
            mistakeStartedThisStep = true;
            switch (kind)
            {
                case MistakeKind.BrakeCheck: mistakeDuration = s.BrakeCheckS; break;
                case MistakeKind.Drift: mistakeDuration = s.DriftRampS * 2f + s.DriftHoldS; break;
                case MistakeKind.SuddenSlow: mistakeDuration = s.SuddenSlowS; break;
                case MistakeKind.LateSignal: mistakeDuration = s.LateSignalTimeS + archetype.LaneChangeDurationS; break;
                default: mistakeDuration = archetype.LaneChangeDurationS; break;
            }
        }

        /// <summary>Lateral offset at which the body reaches DriftIntrusionM over the lane line.</summary>
        float DriftAmplitudeM => MathUtil.Max(0f, laneWidth * 0.5f - archetype.HalfWidth + s.DriftIntrusionM);

        /// <summary>A driver only drifts toward a lane with nobody near, counting the room either one needs to shed a closing speed.</summary>
        bool ClearToDrift(in LaneGaps g, float v)
            => g.Exists && g.GapAhead > s.DriftClearGapM + BrakingRoom(v - g.AheadSpeed, archetype.ComfortBrakeMs2)
                        && g.GapBehind > s.DriftClearGapM + BrakingRoom(g.BehindSpeed - v, g.BehindBrakeMs2);

        float DriftEnvelope(float t)
        {
            float ramp = MathUtil.Max(0.05f, s.DriftRampS);
            if (t < ramp) return MathUtil.SmoothStep(t / ramp);
            if (t < ramp + s.DriftHoldS) return 1f;
            return MathUtil.SmoothStep(1f - (t - ramp - s.DriftHoldS) / ramp);
        }
    }
}
