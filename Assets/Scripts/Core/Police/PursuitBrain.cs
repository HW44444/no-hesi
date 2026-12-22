using System;

namespace NoHesi.Core.Police
{
    /// <summary>
    /// Tunables of a pursuit car's chase behaviour. All SI. The field defaults are the shipped values: the Runtime's
    /// PursuitTuning starts from them. Gaps to the rider are bumper gaps: from the car's nose to the bike's tail.
    /// </summary>
    [Serializable]
    public sealed class PursuitSettings
    {
        // ---- bodies
        /// <summary>Length of the patrol car (m). The Runtime fills in the length of the body it builds.</summary>
        public float CarLengthM = 4.9f;
        /// <summary>Length of the rider's bike (m).</summary>
        public float RiderLengthM = 2.1f;

        // ---- speed
        /// <summary>Close to the rider the car aims for the rider's speed plus this (m/s).</summary>
        public float SpeedAdvantageMs = 5f;
        /// <summary>From afar it closes at the rider's speed plus this (m/s).</summary>
        public float FarAdvantageMs = 25f;
        /// <summary>Bumper gaps between which the advantage grows from the near to the far value (m).</summary>
        public float AdvantageNearM = 20f, AdvantageFarM = 100f;
        /// <summary>A car with a clear road never chases slower than this, so it also arrives at a stopped or fallen rider (m/s).</summary>
        public float MinPursuitSpeedMs = 35f;
        /// <summary>Top speed of a patrol car (m/s).</summary>
        public float MaxPatrolSpeedMs = 65f;
        /// <summary>Acceleration (m/s²).</summary>
        public float AccelMs2 = 6f;
        /// <summary>Hardest braking (m/s²).</summary>
        public float BrakeMs2 = 9.5f;
        /// <summary>Braking the car expects of the rider at any moment (m/s²): it only comes as close as it could still stop behind that.</summary>
        public float RiderBrakeMs2 = 10f;
        /// <summary>The car never closes below this bumper gap (m).</summary>
        public float HoldOffGapM = 3f;
        /// <summary>Once ahead of the rider the car drops back by this much speed (m/s).</summary>
        public float DropBackMs = 4f;

        // ---- lanes
        /// <summary>Lane-change rate (lanes per second).</summary>
        public float LaneChangeLanesPerS = 0.9f;
        /// <summary>Lane-change rate while getting out of the rider's way (lanes per second).</summary>
        public float EvadeLanesPerS = 1.3f;
        /// <summary>Lateral acceleration (lanes/s²).</summary>
        public float LateralAccelLanesPerS2 = 2.5f;
        /// <summary>Below this speed the lateral rates shrink in proportion: a standing car cannot move sideways (m/s).</summary>
        public float FullLateralSpeedMs = 8f;
        /// <summary>Lateral distance (lanes) from which the car passes beside the rider without touching.</summary>
        public float RiderClearanceLanes = 0.5f;
        /// <summary>The car steers around the rider when contact is due within this time despite braking (s).</summary>
        public float EvadeHorizonS = 1.2f;
        /// <summary>Changing to a neighbouring lane must gain this much speed (m/s).</summary>
        public float PassGainMs = 1.5f;
        /// <summary>Lanes are compared by the average speed they allow over this time (s).</summary>
        public float PassHorizonS = 6f;
        /// <summary>Speed the car gives up per lane to be in the rider's lane rather than another (m/s).</summary>
        public float RiderLaneBiasMs = 2f;
        /// <summary>A neighbouring lane is free when nobody in it is within this distance bumper to bumper (m), plus LaneChangeMarginS of closing speed.</summary>
        public float LaneChangeMarginM = 2f;
        public float LaneChangeMarginS = 0.7f;

        // ---- civilians
        /// <summary>Bumper gap kept behind civilian traffic (m).</summary>
        public float TrafficFollowGapM = 5f;
        /// <summary>Headway kept behind civilian traffic (s).</summary>
        public float TrafficHeadwayS = 0.5f;
        /// <summary>A vehicle is in a lane when its lateral position is within this many lanes of the centre.</summary>
        public float ObstacleReachLanes = 0.6f;

        // ---- catch
        /// <summary>Bumper gap within which the catch timer runs (m).</summary>
        public float CatchDistanceM = 8f;
        /// <summary>Seconds inside the catch distance, in the rider's lane, while the rider is below the minimum.</summary>
        public float CatchHoldS = 2f;
        /// <summary>Lateral distance (lanes) within which the car counts as being in the rider's lane.</summary>
        public float CatchLaneToleranceLanes = 0.75f;
        /// <summary>Catch timer drain rate when the condition breaks (1 = as fast as it filled).</summary>
        public float CatchDrainRate = 2f;

        // ---- dispatch
        /// <summary>Spawn window behind the player (m, centre to centre).</summary>
        public float SpawnBehindMinM = 120f, SpawnBehindMaxM = 200f;
        /// <summary>A car spawns at least this much above the player's minimum speed (m/s).</summary>
        public float SpawnSpeedAboveMinMs = 3f;
        /// <summary>Pursuers further behind than this have lost the rider and despawn (m).</summary>
        public float LostBehindM = 280f;
        /// <summary>Threat below which every pursuer withdraws; until then the cars on the road keep chasing.</summary>
        public float DespawnThreat = 0.2f;
        /// <summary>A withdrawing car drops back by this much speed below the player (m/s).</summary>
        public float WithdrawDropBackMs = 9f;
        /// <summary>A withdrawing car is done (despawns) once this far behind the player (m).</summary>
        public float WithdrawDespawnM = 160f;
        /// <summary>A withdrawing car is done after this long regardless (s).</summary>
        public float WithdrawTimeoutS = 20f;

        public PursuitSettings Clone() => (PursuitSettings)MemberwiseClone();

        /// <summary>
        /// Cars that should be chasing: the tier decides how many are sent, and those already on the road stay until the
        /// threat falls below <see cref="DespawnThreat"/>, so hovering around the minimum does not make them come and go.
        /// </summary>
        public int DesiredPursuers(float threat, int forTier, int engaged) => threat < DespawnThreat ? 0 : Math.Max(forTier, engaged);
    }

    /// <summary>One lane as a pursuit car sees it.</summary>
    public struct PursuitLane
    {
        /// <summary>Somebody is beside the car in this lane, or so close that moving over would hit them.</summary>
        public bool Blocked;
        /// <summary>Bumper gap to the nearest vehicle ahead in the lane (m); negative when overlapping, +∞ when free.</summary>
        public float GapAheadM;
        public float LeaderSpeedMs;

        public static PursuitLane Open => new PursuitLane { GapAheadM = float.PositiveInfinity };

        /// <summary>Takes a vehicle in this lane into account; offset is centre to centre, positive ahead.</summary>
        public void Consider(PursuitSettings s, float selfSpeedMs, float offsetM, float otherSpeedMs, float halfLengthsM)
        {
            if (offsetM >= 0f)
            {
                float gap = offsetM - halfLengthsM;
                if (gap < GapAheadM) { GapAheadM = gap; LeaderSpeedMs = otherSpeedMs; }
            }
            float closing = offsetM >= 0f ? selfSpeedMs - otherSpeedMs : otherSpeedMs - selfSpeedMs;
            if (MathUtil.Abs(offsetM) < halfLengthsM + s.LaneChangeMarginM + MathUtil.Max(0f, closing) * s.LaneChangeMarginS) Blocked = true;
        }
    }

    /// <summary>What a pursuit brain sees of the world for one step. Lanes are numbered as at the car's own position.</summary>
    public struct PursuitInputs
    {
        public float PlayerDistanceAlong;
        /// <summary>Rider's speed along the road (m/s); negative when riding against the traffic.</summary>
        public float PlayerSpeedMs;
        /// <summary>Rider's lateral position as a fractional lane index (1.5 = on the line between lanes 1 and 2).</summary>
        public float PlayerLane;
        /// <summary>First and last lane that exist here and also a little further ahead.</summary>
        public int FirstLane, LastLane;
        /// <summary>True while the player is below the enforced minimum (catches only count then).</summary>
        public bool PlayerBelowMinimum;
        /// <summary>Extra distance to keep from the rider (m), for the scene of a crash.</summary>
        public float StandoffM;
        /// <summary>Traffic in the car's lane (<see cref="PursuitBrain.Lane"/>) and the lanes beside it.</summary>
        public PursuitLane Here, Left, Right;

        /// <summary>A road without other traffic.</summary>
        public static PursuitInputs Free(float playerDistance, float playerSpeed, float playerLane, int laneCount, bool belowMin) => new PursuitInputs
        {
            PlayerDistanceAlong = playerDistance, PlayerSpeedMs = playerSpeed, PlayerLane = playerLane,
            FirstLane = 0, LastLane = Math.Max(1, laneCount) - 1, PlayerBelowMinimum = belowMin,
            Here = PursuitLane.Open, Left = PursuitLane.Open, Right = PursuitLane.Open,
        };

        /// <summary>
        /// Adds a vehicle to the lanes it occupies: lateral is where it is, heading where its manoeuvre takes it (fractional
        /// lane indices). lane is the lane of the car that looks.
        /// </summary>
        public void AddVehicle(PursuitSettings s, int lane, float selfSpeedMs, float offsetM, float otherSpeedMs, float halfLengthsM, float lateral, float heading)
        {
            float lo = MathUtil.Min(lateral, heading) - s.ObstacleReachLanes, hi = MathUtil.Max(lateral, heading) + s.ObstacleReachLanes;
            if (lane > lo && lane < hi) Here.Consider(s, selfSpeedMs, offsetM, otherSpeedMs, halfLengthsM);
            if (lane - 1 > lo && lane - 1 < hi) Left.Consider(s, selfSpeedMs, offsetM, otherSpeedMs, halfLengthsM);
            if (lane + 1 > lo && lane + 1 < hi) Right.Consider(s, selfSpeedMs, offsetM, otherSpeedMs, halfLengthsM);
        }
    }

    /// <summary>
    /// Chase logic of one pursuit car along the road. It closes in fast from afar, comes only as close to the rider as it
    /// could still brake for, passes slow civilians through free lanes, and never drives through the rider: when braking
    /// is not enough it steers around, and while it is beside or ahead of the rider it stays out of their lane until it
    /// has dropped back. The rider is caught when a car sits within the catch distance behind them, in their lane, while
    /// they are below the minimum, for the hold time. Pure state machine on road coordinates; the PoliceVehicle places the body.
    /// </summary>
    public sealed class PursuitBrain
    {
        /// <summary>Contact counts as due when the predicted gap falls below this (m).</summary>
        const float ContactMarginM = 0.5f;
        /// <summary>Time constant of the estimate of the rider's braking (s), and the most it can report (m/s²).</summary>
        const float RiderDecelTauS = 0.12f, RiderDecelMax = 30f;
        /// <summary>Share of the braking power planned for closing in on civilians.</summary>
        const float FollowBrakeShare = 0.7f;
        /// <summary>A car this far from the centre of its lane (lanes) also minds the traffic in the lane it reaches into.</summary>
        const float StraddleLanes = 0.15f;

        readonly PursuitSettings s;
        float laneRate;
        float lastRiderSpeed, riderDecel;
        bool hasRiderSpeed;

        public PursuitBrain() : this(new PursuitSettings()) { }
        public PursuitBrain(PursuitSettings settings) { s = settings ?? new PursuitSettings(); }

        public PursuitSettings Settings => s;
        public float DistanceAlong { get; private set; }
        public float SpeedMs { get; private set; }
        /// <summary>Continuous lane position (0 = centre of the leftmost lane).</summary>
        public float LaneFloat { get; private set; }
        /// <summary>The lane the car is in: the nearest one.</summary>
        public int Lane => (int)MathUtil.Floor(LaneFloat + 0.5f);
        public int TargetLane { get; private set; }
        public float TargetSpeedMs { get; private set; }
        public float CatchTimerS { get; private set; }
        /// <summary>Distance from the car's centre to the rider (m, positive = behind the rider).</summary>
        public float GapToPlayerM { get; private set; }
        /// <summary>Gap from the car's nose to the bike's tail (m); negative beside or ahead of the rider.</summary>
        public float BumperGapM => GapToPlayerM - HalfLengths;
        public bool Caught { get; private set; }
        /// <summary>True when the car has fallen too far behind to matter.</summary>
        public bool Lost { get; private set; }
        public bool IsActive { get; private set; }
        /// <summary>True while the car is breaking off the chase (siren off, dropping back); it reports Lost when done.</summary>
        public bool Withdrawing { get; private set; }
        public float WithdrawTimerS { get; private set; }
        /// <summary>True while the car keeps out of the rider's lane because it is beside or ahead of them, or cannot stop behind them.</summary>
        public bool Evading { get; private set; }
        /// <summary>Active and still chasing.</summary>
        public bool IsEngaged => IsActive && !Withdrawing;

        float HalfLengths => (s.CarLengthM + s.RiderLengthM) * 0.5f;

        public void Reset(float distanceAlong, float speedMs, int lane)
        {
            DistanceAlong = distanceAlong;
            SpeedMs = MathUtil.Max(0f, speedMs);
            LaneFloat = lane; TargetLane = lane; laneRate = 0f;
            TargetSpeedMs = SpeedMs;
            CatchTimerS = 0f; GapToPlayerM = 0f;
            Caught = false; Lost = false; IsActive = true; Evading = false;
            Withdrawing = false; WithdrawTimerS = 0f;
            hasRiderSpeed = false; riderDecel = 0f;
        }

        public void Deactivate() { IsActive = false; Withdrawing = false; }

        /// <summary>Breaks off the chase: the car drops back and reports Lost once far enough behind.</summary>
        public void Withdraw() { if (IsActive && !Withdrawing) { Withdrawing = true; WithdrawTimerS = 0f; CatchTimerS = 0f; } }

        /// <summary>Resumes the chase of a withdrawing car.</summary>
        public void Reengage() { if (IsActive) { Withdrawing = false; WithdrawTimerS = 0f; } }

        /// <summary>Renumbers the lanes without moving the car: where a lane opens or closes on the left, every index shifts.</summary>
        public void ShiftLanes(int delta) { LaneFloat += delta; TargetLane += delta; }

        // ------------------------------------------------------------------ speed rules

        /// <summary>How much faster than the rider the car wants to go at a bumper gap (m/s).</summary>
        public float AdvantageAt(float bumperGapM) => MathUtil.Lerp(s.SpeedAdvantageMs, s.FarAdvantageMs, MathUtil.InverseLerp(s.AdvantageNearM, s.AdvantageFarM, bumperGapM));

        /// <summary>Chase speed on a clear road at a bumper gap (m/s).</summary>
        public float ChaseSpeed(float riderSpeedMs, float bumperGapM)
            => MathUtil.Clamp(MathUtil.Max(riderSpeedMs + AdvantageAt(bumperGapM), s.MinPursuitSpeedMs), 0f, s.MaxPatrolSpeedMs);

        /// <summary>
        /// Fastest speed at which the car can still stop behind the rider, hold-off gap included, should the rider brake as
        /// hard as they can right now. It settles at the hold-off gap plus the difference of the two braking distances.
        /// </summary>
        public float ApproachSpeed(float riderSpeedMs, float bumperGapM, float standoffM = 0f)
        {
            float room = bumperGapM - s.HoldOffGapM - standoffM;
            float riderStop = riderSpeedMs * MathUtil.Abs(riderSpeedMs) / (2f * MathUtil.Max(0.1f, s.RiderBrakeMs2));
            return MathUtil.Sqrt(MathUtil.Max(0f, 2f * s.BrakeMs2 * (room + riderStop)));
        }

        /// <summary>Fastest speed behind a civilian: closes in with moderate braking, then keeps the follow gap.</summary>
        public float FollowSpeed(in PursuitLane lane)
        {
            if (float.IsInfinity(lane.GapAheadM) || float.IsNaN(lane.GapAheadM)) return float.PositiveInfinity;
            float room = lane.GapAheadM - s.TrafficFollowGapM;
            float closing = room / MathUtil.Max(0.1f, s.TrafficHeadwayS);
            if (room > 0f) closing = MathUtil.Min(closing, MathUtil.Sqrt(2f * FollowBrakeShare * s.BrakeMs2 * room));
            return MathUtil.Max(0f, lane.LeaderSpeedMs + closing);
        }

        /// <summary>Speed the car wants at the given bumper gap, without looking at the traffic.</summary>
        float SpeedForRider(in PursuitInputs i, float bumperGap)
        {
            float rider = i.PlayerSpeedMs;
            if (bumperGap < 0f)
            {
                // Beside or ahead: in the rider's way keep their pace until out of it, then let them past.
                float back = Withdrawing ? s.WithdrawDropBackMs : s.DropBackMs;
                return MathUtil.Clamp(ClearOfRider(LaneFloat, i.PlayerLane) ? rider - back : rider, 0f, s.MaxPatrolSpeedMs);
            }
            float want = Withdrawing ? MathUtil.Max(0f, rider - s.WithdrawDropBackMs) : ChaseSpeed(rider, bumperGap);
            return MathUtil.Min(want, ApproachSpeed(rider, bumperGap, i.StandoffM));
        }

        // ------------------------------------------------------------------ lane rules

        bool ClearOfRider(float lane, float riderLane) => MathUtil.Abs(lane - riderLane) >= s.RiderClearanceLanes - 1e-3f;

        /// <summary>True when the car would touch the rider within the horizon although both keep braking as they do.</summary>
        bool ContactDue(in PursuitInputs i, float bumperGap)
        {
            float closing = SpeedMs - i.PlayerSpeedMs;
            float relative = s.BrakeMs2 - riderDecel;
            float t = s.EvadeHorizonS;
            if (relative > 0.01f) t = MathUtil.Clamp(closing / relative, 0f, t);
            return bumperGap - closing * t + 0.5f * relative * t * t < ContactMarginM;
        }

        void ChooseLane(in PursuitInputs i, float bumperGap)
        {
            int here = Lane;
            int first = i.FirstLane, last = Math.Max(i.FirstLane, i.LastLane);
            if (bumperGap < 0f || ContactDue(in i, bumperGap)) Evading = true;
            else if (bumperGap >= s.HoldOffGapM * 0.5f) Evading = false;

            if (Evading) { TargetLane = EvadeLane(in i, here, first, last); return; }
            if (Withdrawing) { TargetLane = MathUtil.Clamp(here, first, last); return; }

            // The fastest of the own lane and its two neighbours, with a bias toward the rider's lane.
            float cap = SpeedForRider(in i, bumperGap);
            int best = here;
            float bestScore = Score(in i.Here, here, in i, cap, bumperGap, first, last);
            if (here - 1 >= first && !i.Left.Blocked)
            {
                float score = Score(in i.Left, here - 1, in i, cap, bumperGap, first, last);
                if (score > bestScore) { bestScore = score; best = here - 1; }
            }
            if (here + 1 <= last && !i.Right.Blocked)
            {
                float score = Score(in i.Right, here + 1, in i, cap, bumperGap, first, last);
                if (score > bestScore) best = here + 1;
            }
            TargetLane = best;
        }

        float Score(in PursuitLane lane, int index, in PursuitInputs i, float cap, float bumperGap, int first, int last)
        {
            // Traffic ahead of the rider is not in the way: the car stays behind the rider.
            // Otherwise what counts is how far the lane lets the car get in the next seconds, not how fast it is right now.
            float speed = lane.GapAheadM > bumperGap ? cap
                : MathUtil.Min(cap, lane.LeaderSpeedMs + (lane.GapAheadM - s.TrafficFollowGapM) / MathUtil.Max(0.5f, s.PassHorizonS));
            float score = speed - s.RiderLaneBiasMs * MathUtil.Abs(index - i.PlayerLane);
            if (index == TargetLane) score += s.PassGainMs;
            if (index < first || index > last) score -= 1000f;   // a lane that ends here
            return score;
        }

        /// <summary>The lane to be in while out of the rider's way: the nearest free one clear of the rider, on the side the car is already on.</summary>
        int EvadeLane(in PursuitInputs i, int here, int first, int last)
        {
            int stay = MathUtil.Clamp(here, first, last);
            if (stay == here && ClearOfRider(here, i.PlayerLane)) return here;
            float offset = LaneFloat - i.PlayerLane;
            int side = offset < -0.02f ? -1 : offset > 0.02f ? 1 : (last - here >= here - first ? 1 : -1);
            // Not across the rider while beside them.
            bool beside = MathUtil.Abs(GapToPlayerM) < HalfLengths + ContactMarginM;
            for (int k = 0; k < (beside ? 1 : 2); k++, side = -side)
            {
                int lane = side > 0 ? -(int)MathUtil.Floor(-(i.PlayerLane + s.RiderClearanceLanes - 1e-3f)) : (int)MathUtil.Floor(i.PlayerLane - s.RiderClearanceLanes + 1e-3f);
                if (lane < first || lane > last) continue;
                if (lane == here) return here;
                if (lane > here ? !i.Right.Blocked : !i.Left.Blocked) return here + (lane > here ? 1 : -1);
            }
            return stay;
        }

        void MoveSideways(float dt)
        {
            float grip = s.FullLateralSpeedMs > 0f ? MathUtil.Clamp01(SpeedMs / s.FullLateralSpeedMs) : 1f;
            float max = (Evading ? s.EvadeLanesPerS : s.LaneChangeLanesPerS) * grip;
            float accel = MathUtil.Max(0.01f, s.LateralAccelLanesPerS2);
            float left = TargetLane - LaneFloat;
            float want = MathUtil.Min(max, MathUtil.Sqrt(1.6f * accel * MathUtil.Abs(left)));
            laneRate = MathUtil.MoveTowards(laneRate, left < 0f ? -want : want, accel * dt);
            float most = s.EvadeLanesPerS * grip;
            laneRate = MathUtil.Clamp(laneRate, -most, most);
            LaneFloat += laneRate * dt;
            if (MathUtil.Abs(TargetLane - LaneFloat) < 0.002f && MathUtil.Abs(laneRate) < 0.15f) { LaneFloat = TargetLane; laneRate = 0f; }
        }

        // ------------------------------------------------------------------ step

        /// <summary>One physics step. Returns true on the step the catch condition is met.</summary>
        public bool Step(in PursuitInputs i, float dt)
        {
            if (!IsActive || dt <= 0f) return false;
            if (hasRiderSpeed)
            {
                float decel = MathUtil.Clamp((lastRiderSpeed - i.PlayerSpeedMs) / dt, 0f, RiderDecelMax);
                riderDecel += (decel - riderDecel) * (1f - MathUtil.Exp(-dt / RiderDecelTauS));
            }
            lastRiderSpeed = i.PlayerSpeedMs; hasRiderSpeed = true;
            GapToPlayerM = i.PlayerDistanceAlong - DistanceAlong;
            float bumperGap = BumperGapM;

            ChooseLane(in i, bumperGap);
            float target = SpeedForRider(in i, bumperGap);
            int here = Lane;
            target = MathUtil.Min(target, FollowSpeed(in i.Here));
            if (TargetLane < here || LaneFloat < here - StraddleLanes) target = MathUtil.Min(target, FollowSpeed(in i.Left));
            if (TargetLane > here || LaneFloat > here + StraddleLanes) target = MathUtil.Min(target, FollowSpeed(in i.Right));
            // The lane ends and the one beside it is taken: fall behind whoever is there.
            if (TargetLane == here && (here < i.FirstLane || here > i.LastLane)) target = MathUtil.Min(target, MathUtil.Max(0f, SpeedMs - s.DropBackMs));

            TargetSpeedMs = target;
            float rate = TargetSpeedMs > SpeedMs ? s.AccelMs2 : s.BrakeMs2;
            SpeedMs = MathUtil.MoveTowards(SpeedMs, TargetSpeedMs, MathUtil.Max(0f, rate) * dt);
            DistanceAlong += SpeedMs * dt;
            MoveSideways(dt);

            GapToPlayerM = i.PlayerDistanceAlong - DistanceAlong;
            bumperGap = BumperGapM;
            bool inLane = MathUtil.Abs(LaneFloat - i.PlayerLane) <= s.CatchLaneToleranceLanes;
            bool close = bumperGap >= 0f && bumperGap <= s.CatchDistanceM;
            if (close && inLane && i.PlayerBelowMinimum && !Withdrawing) CatchTimerS += dt;
            else CatchTimerS = MathUtil.Max(0f, CatchTimerS - dt * MathUtil.Max(0f, s.CatchDrainRate));

            bool caughtNow = !Caught && CatchTimerS >= s.CatchHoldS;
            if (caughtNow) Caught = true;
            Lost = GapToPlayerM > s.LostBehindM;
            if (Withdrawing)
            {
                WithdrawTimerS += dt;
                Lost |= GapToPlayerM > s.WithdrawDespawnM || WithdrawTimerS >= s.WithdrawTimeoutS;
            }
            return caughtNow;
        }

        // ------------------------------------------------------------------ dispatch

        /// <summary>Spawn distance behind the player for a 0..1 random draw.</summary>
        public float SpawnOffsetBehind(float random01) => MathUtil.Lerp(s.SpawnBehindMinM, s.SpawnBehindMaxM, MathUtil.Clamp01(random01));

        /// <summary>Spawn speed: the car arrives already chasing, at least a little above the player's minimum and never above the patrol max.</summary>
        public float SpawnSpeed(float minSpeedMs, float riderSpeedMs, float offsetBehindM)
            => MathUtil.Clamp(MathUtil.Max(minSpeedMs + s.SpawnSpeedAboveMinMs, ChaseSpeed(riderSpeedMs, offsetBehindM - HalfLengths)), 0f, s.MaxPatrolSpeedMs);
    }
}
