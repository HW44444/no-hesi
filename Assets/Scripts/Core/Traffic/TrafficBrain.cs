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

        public static LaneGaps Missing => new LaneGaps { Exists = false, GapAhead = float.PositiveInfinity, GapBehind = float.PositiveInfinity };
        public static LaneGaps Empty => new LaneGaps { Exists = true, GapAhead = float.PositiveInfinity, GapBehind = float.PositiveInfinity };
        public static LaneGaps Of(float gapAhead, float aheadSpeed, float gapBehind, float behindSpeed)
            => new LaneGaps { Exists = true, GapAhead = gapAhead, AheadSpeed = aheadSpeed, GapBehind = gapBehind, BehindSpeed = behindSpeed };
    }

    /// <summary>Everything the brain sees in one step. Filled by the TrafficManager from the lane registry and the road.</summary>
    public struct BrainInputs
    {
        public float Speed;
        /// <summary>Bumper-to-bumper gap to the vehicle ahead in the current lane; +∞ when none.</summary>
        public float GapAhead;
        public float LeaderSpeed;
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
        /// <summary>Extra lateral offset in metres (mistake drift), + = right.</summary>
        public float LateralDriftM;
        public TrafficSignal Signal;
        public bool BrakeLights;
        public TrafficState State;
        public MistakeKind Mistake;
        /// <summary>True while the vehicle physically occupies both lanes (register it in both).</summary>
        public bool IsMovingLaterally;
        /// <summary>True while signalling before a lane change / merge.</summary>
        public bool IsSignalling;
        /// <summary>True while a merger signals: the vehicle behind in the target lane treats it as its leader (zip courtesy).</summary>
        public bool ClaimsTargetLane;
        /// <summary>−1 / +1 while a Drift mistake moves the vehicle toward the left / right neighbour lane (it occupies that lane too); 0 otherwise.</summary>
        public int DriftDirection;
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
        /// <summary>Within this distance of the taper the merge is forced (the lane is physically ending).</summary>
        public float MergeForceDistanceM = 15f;
        /// <summary>A lane drop whose taper start is further behind than this has been passed and is ignored.</summary>
        public float LaneDropPassedM = 35f;
        /// <summary>While waiting to merge, match the target lane's leader when it is within this distance.</summary>
        public float MergeMatchLeaderWithinM = 80f;
        /// <summary>Hazard lights when a waiting merger has slowed below this speed.</summary>
        public float HazardSpeedMs = 3f;
        /// <summary>Desired speed factor when a neighbour signals into the lane ahead (design: ease off 10 %).</summary>
        public float CourtesyFactor = 0.9f;
        /// <summary>Driver mistakes per vehicle per minute at difficulty 0 and 1 (ease-in, design §11).</summary>
        public float MistakeRateAtMin = 0.05f, MistakeRateAtMax = 0.5f;
        /// <summary>Minimum seconds between two mistakes of the same vehicle.</summary>
        public float MistakeCooldownS = 4f;
        public float BrakeCheckS = 1.0f;
        public float BrakeCheckDecelMs2 = 3.0f;
        /// <summary>Drift mistake: ramp in, hold, ramp out (seconds) at DriftLaneFraction of a lane width.</summary>
        public float DriftRampS = 0.5f, DriftHoldS = 1.0f;
        public float DriftLaneFraction = 0.5f;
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
        float splitTimer, splitEnvelope, splitSign;
        int laneSplitCount;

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
            signalShown = true;
            mistake = MistakeKind.None; mistakeTimer = 0f; mistakeDuration = 0f; mistakeCooldown = 0f; driftSign = 1f;
            mistakeCount = 0; mistakeStartedThisStep = false;
            startleTimer = 0f; startleCooldown = 0f; startleCount = 0;
            splitting = false; splitEnding = false; splitTimer = 0f; splitEnvelope = 0f; splitSign = 1f; laneSplitCount = 0;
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
            BeginChange(newTargetLane, TrafficState.ChangingLane, s.SignalTimeS, true);
            forced = force;
            return true;
        }

        /// <summary>
        /// The road's integer lane count changed under the vehicle: shift indices (delta = −1 after a
        /// left-side drop, +1 after a left-side gain, 0 for right-side changes) and clamp to the new count.
        /// </summary>
        public void ShiftLanes(int delta, int newLaneCount)
        {
            laneCount = MathUtil.Clamp(newLaneCount, 1, 4);
            lane = MathUtil.Clamp(lane + delta, 0, laneCount - 1);
            targetLane = MathUtil.Clamp(targetLane + delta, 0, laneCount - 1);
            if (IsChangingLane && (targetLane == lane || phase == Phase.None)) CompleteChange();
            last.Lane = lane; last.TargetLane = targetLane;
        }

        // ------------------------------------------------------------------ step

        public BrainOutput Step(in BrainInputs inp, float dt)
        {
            if (dt <= 0f) return last;
            mistakeStartedThisStep = false;
            if (inp.LaneCount >= 1 && inp.LaneCount != laneCount)
            {
                laneCount = MathUtil.Clamp(inp.LaneCount, 1, 4);
                lane = MathUtil.Clamp(lane, 0, laneCount - 1);
                targetLane = MathUtil.Clamp(targetLane, 0, laneCount - 1);
                if (IsChangingLane && targetLane == lane) CompleteChange();
            }

            float d = MathUtil.Clamp01(inp.Difficulty01);
            float headwayScale = MathUtil.Lerp(1f, s.HeadwayScaleAtMax, d);
            float headway = archetype.FollowHeadwayS * headwayScale;
            float v = MathUtil.Max(0f, inp.Speed);
            float laneWidth = inp.LaneWidthM > 0.5f ? inp.LaneWidthM : 3.6f;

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
            TickLaneSplit(dt, in inp, v, headway);

            // ---- desired speed
            float desired = cruiseSpeed;
            if (mistake == MistakeKind.SuddenSlow) desired *= s.SuddenSlowFactor;
            if (inp.NeighbourSignallingIn) desired *= s.CourtesyFactor;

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
                            bool force = inp.LaneDropDistanceM <= s.MergeForceDistanceM;
                            // Match the surviving lane's flow so the relative speed stays small, and slow down progressively when nobody lets us in.
                            if (!float.IsInfinity(target.GapAhead) && target.GapAhead < s.MergeMatchLeaderWithinM) desired = MathUtil.Min(desired, MathUtil.Max(1f, target.AheadSpeed));
                            if (!acceptable) desired = MathUtil.Min(desired, cruiseSpeed * MathUtil.Lerp(1f, s.MergeSlowdownFactor, urgency));
                            if (signalTimer >= signalRequired && (acceptable || force)) { phase = Phase.Moving; blend = 0f; }
                        }
                    }
                    else
                    {
                        if (!acceptable && !forced) CancelChange();
                        else if (signalTimer >= signalRequired) { phase = Phase.Moving; blend = 0f; }
                    }
                }
                else if (phase == Phase.Moving)
                {
                    blend += dt / MathUtil.Max(0.2f, archetype.LaneChangeDurationS);
                    bool dangerous = target.Exists && (target.GapAhead < s.JamDistanceM * 0.5f || target.GapBehind < s.JamDistanceM * 0.5f);
                    bool mayAbort = blend < s.AbortBlendMax && !(state == TrafficState.Merging && inp.LaneDropDistanceM <= s.MergeForceDistanceM) && !forced;
                    if (dangerous && mayAbort) phase = Phase.Aborting;
                    else if (blend >= 1f) CompleteChange();
                }
                else if (phase == Phase.Aborting)
                {
                    blend -= dt / MathUtil.Max(0.2f, archetype.LaneChangeDurationS);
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
                else if (mistake == MistakeKind.None)
                {
                    evalTimer += dt;
                    if (evalTimer >= s.OvertakeEvalIntervalS)
                    {
                        evalTimer = 0f;
                        EvaluateVoluntaryChange(in inp, v, desired, headway, headwayScale, d);
                    }
                }
            }

            // ---- acceleration (IDM against the current-lane leader, and the target-lane leader while moving)
            float closing = float.IsInfinity(inp.GapAhead) ? 0f : v - inp.LeaderSpeed;
            float accel = IdmModel.Acceleration(v, desired, inp.GapAhead, closing, archetype.MaxAccelMs2, archetype.ComfortBrakeMs2, s.JamDistanceM, headway, s.IdmDelta);
            if (IsMovingLaterally)
            {
                ref readonly LaneGaps t = ref (targetLane < lane ? ref inp.Left : ref inp.Right);
                if (t.Exists && !float.IsInfinity(t.GapAhead))
                {
                    float a2 = IdmModel.Acceleration(v, desired, t.GapAhead, v - t.AheadSpeed, archetype.MaxAccelMs2, archetype.ComfortBrakeMs2, s.JamDistanceM, headway, s.IdmDelta);
                    if (a2 < accel) accel = a2;
                }
            }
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

            float drift = 0f;
            if (mistake == MistakeKind.Drift) drift = driftSign * s.DriftLaneFraction * laneWidth * DriftEnvelope(mistakeTimer);
            if (splitting) drift += splitSign * s.LaneSplitLaneFraction * laneWidth * splitEnvelope;

            last = new BrainOutput
            {
                Acceleration = accel,
                Lane = lane,
                TargetLane = targetLane,
                LateralBlend = MathUtil.SmoothStep(blend),
                LateralDriftM = drift,
                Signal = signal,
                BrakeLights = accel < s.BrakeLightThresholdMs2,
                State = mistake != MistakeKind.None ? TrafficState.Mistake : (IsChangingLane ? state : (braking ? TrafficState.Brake : FollowOrCruise(in inp, v, headway))),
                Mistake = mistake,
                IsMovingLaterally = IsMovingLaterally,
                IsSignalling = phase == Phase.Signalling,
                ClaimsTargetLane = state == TrafficState.Merging && phase == Phase.Signalling,
                DriftDirection = mistake == MistakeKind.Drift ? (driftSign < 0f ? -1 : 1) : 0,
                Startled = startleTimer > 0f,
                LaneSplitting = splitting
            };
            if (!IsChangingLane && mistake == MistakeKind.None) state = last.State;
            return last;
        }

        TrafficState FollowOrCruise(in BrainInputs inp, float v, float headway)
        {
            if (float.IsInfinity(inp.GapAhead)) return TrafficState.Cruise;
            float enter = s.JamDistanceM + headway * v;
            if (state == TrafficState.Follow || state == TrafficState.Brake) return inp.GapAhead > enter * 1.5f ? TrafficState.Cruise : TrafficState.Follow;
            return inp.GapAhead < enter ? TrafficState.Follow : TrafficState.Cruise;
        }

        // ------------------------------------------------------------------ lane splitting (motorcycles)

        bool HeldUp(in BrainInputs inp, float v, float desired, float headway)
            => !float.IsInfinity(inp.GapAhead) && inp.LeaderSpeed < desired - s.OvertakeSpeedDeficitMs
               && inp.GapAhead < s.JamDistanceM + s.OvertakeHeadwayFactor * headway * MathUtil.Max(v, 5f);

        /// <summary>
        /// A lane-splitting archetype that is held up behind a slower leader occasionally moves onto the lane line
        /// (half a lane toward a neighbour lane that is not ending) and rides there for a while; it still follows
        /// its leader with IDM and stays registered in its own lane, so cars alongside are untouched (an 0.8 m bike
        /// on the line fits between two lane-centred cars). Any lane change or mistake ends the split.
        /// </summary>
        void TickLaneSplit(float dt, in BrainInputs inp, float v, float headway)
        {
            if (!splitting) return;
            float ramp = MathUtil.Max(0.05f, s.LaneSplitRampS);
            splitTimer += dt;
            bool stillHeldUp = HeldUp(in inp, v, cruiseSpeed, headway);
            if (!splitEnding && (IsChangingLane || mistake != MistakeKind.None || splitTimer >= s.LaneSplitHoldS || !stillHeldUp || laneCount < 2)) splitEnding = true;
            if (!splitEnding) splitEnvelope = MathUtil.Min(1f, splitEnvelope + dt / ramp);
            else
            {
                splitEnvelope -= dt / ramp;
                if (splitEnvelope <= 0f) { splitEnvelope = 0f; splitting = false; splitEnding = false; }
            }
        }

        bool TryBeginLaneSplit(in BrainInputs inp, int endingLane)
        {
            if (!archetype.LaneSplits || splitting || IsChangingLane || mistake != MistakeKind.None || laneCount < 2) return false;
            if (!rng.Chance(MathUtil.Clamp01(s.LaneSplitChance))) return false;
            // Prefer the overtaking (left) line; never split toward a lane that is ending.
            bool leftOk = lane > 0 && lane - 1 != endingLane && inp.Left.Exists;
            bool rightOk = lane < laneCount - 1 && lane + 1 != endingLane && inp.Right.Exists;
            if (!leftOk && !rightOk) return false;
            splitSign = leftOk ? -1f : 1f;
            splitting = true; splitEnding = false; splitTimer = 0f; splitEnvelope = 0f;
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

            bool heldUp = HeldUp(in inp, v, desired, headway);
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
                if (to != endingLane && g.Exists && GapAcceptable(in g, v, headwayScale, 1f) && (float.IsInfinity(g.GapAhead) || g.AheadSpeed >= desired - s.OvertakeSpeedDeficitMs))
                    BeginChange(to, TrafficState.ChangingLane, s.SignalTimeS, true);
            }
        }

        bool TryLane(int to, in LaneGaps g, float v, float headwayScale, float leaderSpeed, int endingLane)
        {
            if (to < 0 || to >= laneCount || to == endingLane || !g.Exists) return false;
            // The new lane is worth it when it is empty, its leader is faster than ours, or its leader is far away.
            bool faster = float.IsInfinity(g.GapAhead) || g.AheadSpeed > leaderSpeed + 1f || g.GapAhead > s.FarLeaderGapM;
            if (!faster) return false;
            if (!GapAcceptable(in g, v, headwayScale, 1f)) return false;
            BeginChange(to, TrafficState.ChangingLane, s.SignalTimeS, true);
            return true;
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
            phase = Phase.None;
            state = TrafficState.Cruise;
            evalTimer = 0f;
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
            if (kind == MistakeKind.BrakeCheck && !hasLeader && v < 3f) kind = MistakeKind.SuddenSlow;
            if (kind == MistakeKind.Drift)
            {
                // Drift toward a neighbouring lane that exists and is clear beside us; otherwise make a different mistake.
                bool leftClear = lane > 0 && inp.Left.Exists && inp.Left.GapAhead > s.DriftClearGapM && inp.Left.GapBehind > s.DriftClearGapM;
                bool rightClear = lane < laneCount - 1 && inp.Right.Exists && inp.Right.GapAhead > s.DriftClearGapM && inp.Right.GapBehind > s.DriftClearGapM;
                if (IsChangingLane || (!leftClear && !rightClear)) kind = hasLeader ? MistakeKind.BrakeCheck : MistakeKind.SuddenSlow;
                else if (leftClear && rightClear) driftSign = rng.NextFloat() < 0.5f ? -1f : 1f;
                else driftSign = leftClear ? -1f : 1f;
            }
            if (kind == MistakeKind.LateSignal || kind == MistakeKind.Unsignalled)
            {
                int to = -1;
                if (!IsChangingLane && laneCount >= 2 && laneCount >= archetype.MinLanesForVoluntaryChange)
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

        float DriftEnvelope(float t)
        {
            float ramp = MathUtil.Max(0.05f, s.DriftRampS);
            if (t < ramp) return MathUtil.SmoothStep(t / ramp);
            if (t < ramp + s.DriftHoldS) return 1f;
            return MathUtil.SmoothStep(1f - (t - ramp - s.DriftHoldS) / ramp);
        }
    }
}
