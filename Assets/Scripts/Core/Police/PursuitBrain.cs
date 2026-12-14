using System;

namespace NoHesi.Core.Police
{
    /// <summary>Tunables of a pursuit car's chase behaviour. All SI.</summary>
    [Serializable]
    public sealed class PursuitSettings
    {
        /// <summary>Pursuers aim for the player's speed plus this (m/s).</summary>
        public float SpeedAdvantageMs = 5f;
        /// <summary>Top speed of a patrol car (m/s).</summary>
        public float MaxPatrolSpeedMs = 55f;
        /// <summary>Acceleration (m/s²).</summary>
        public float AccelMs2 = 6f;
        /// <summary>Braking (m/s²).</summary>
        public float BrakeMs2 = 9f;
        /// <summary>Lateral lane-change rate (lanes per second).</summary>
        public float LaneChangeLanesPerS = 0.6f;
        /// <summary>Catch distance behind the player (m).</summary>
        public float CatchDistanceM = 6f;
        /// <summary>Seconds inside the catch distance, in the player's lane, while the player is below the minimum.</summary>
        public float CatchHoldS = 2f;
        /// <summary>Lateral distance (lanes) within which the car counts as being in the player's lane.</summary>
        public float CatchLaneToleranceLanes = 0.75f;
        /// <summary>Catch timer drain rate when the condition breaks (1 = as fast as it filled).</summary>
        public float CatchDrainRate = 2f;
        /// <summary>The car never closes below this gap (m); it matches the player's speed instead of ramming.</summary>
        public float HoldOffGapM = 3f;
        /// <summary>Once ahead of the player the car drops back by this much speed (m/s).</summary>
        public float DropBackMs = 3f;
        /// <summary>Bumper gap kept behind civilian traffic (m).</summary>
        public float TrafficFollowGapM = 8f;
        /// <summary>Headway kept behind civilian traffic (s).</summary>
        public float TrafficHeadwayS = 0.8f;
        /// <summary>Spawn window behind the player (m).</summary>
        public float SpawnBehindMinM = 120f, SpawnBehindMaxM = 200f;
        /// <summary>Spawn speed above the player's minimum speed (m/s).</summary>
        public float SpawnSpeedAboveMinMs = 3f;
        /// <summary>Pursuers further behind than this have lost the rider and despawn (m).</summary>
        public float LostBehindM = 450f;
        /// <summary>Threat below which every pursuer withdraws.</summary>
        public float DespawnThreat = 0.2f;
        /// <summary>A withdrawing car drops back by this much speed below the player (m/s).</summary>
        public float WithdrawDropBackMs = 9f;
        /// <summary>A withdrawing car is done (despawns) once this far behind the player (m).</summary>
        public float WithdrawDespawnM = 160f;
        /// <summary>A withdrawing car is done after this long regardless (s).</summary>
        public float WithdrawTimeoutS = 20f;

        public PursuitSettings Clone() => (PursuitSettings)MemberwiseClone();
    }

    /// <summary>What a pursuit brain sees of the world for one step.</summary>
    public struct PursuitInputs
    {
        public float PlayerDistanceAlong;
        public float PlayerSpeedMs;
        public int PlayerLane;
        public int LaneCount;
        /// <summary>True while the player is below the enforced minimum (catches only count then).</summary>
        public bool PlayerBelowMinimum;
        /// <summary>Bumper gap to the nearest civilian ahead in the pursuer's lane (m), +∞ when free.</summary>
        public float GapAheadM;
        public float LeaderSpeedMs;

        public static PursuitInputs Free(float playerDistance, float playerSpeed, int playerLane, int laneCount, bool belowMin) => new PursuitInputs
        {
            PlayerDistanceAlong = playerDistance, PlayerSpeedMs = playerSpeed, PlayerLane = playerLane, LaneCount = laneCount,
            PlayerBelowMinimum = belowMin, GapAheadM = float.PositiveInfinity, LeaderSpeedMs = 0f,
        };
    }

    /// <summary>
    /// Chase logic of one pursuit car along the road: target lane = the player's lane, target speed =
    /// min(player + advantage, patrol max), never ramming, slowing for civilians, and the catch rule
    /// (within the catch distance behind the player, in the lane, while the player is below the minimum,
    /// for the hold time). Pure state machine on road coordinates; the PoliceVehicle places the body.
    /// </summary>
    public sealed class PursuitBrain
    {
        readonly PursuitSettings s;

        public PursuitBrain() : this(new PursuitSettings()) { }
        public PursuitBrain(PursuitSettings settings) { s = settings ?? new PursuitSettings(); }

        public PursuitSettings Settings => s;
        public float DistanceAlong { get; private set; }
        public float SpeedMs { get; private set; }
        /// <summary>Continuous lane position (0 = leftmost lane).</summary>
        public float LaneFloat { get; private set; }
        public int TargetLane { get; private set; }
        public float TargetSpeedMs { get; private set; }
        public float CatchTimerS { get; private set; }
        /// <summary>Gap from the car's position to the player's (m, positive = behind the player).</summary>
        public float GapToPlayerM { get; private set; }
        public bool Caught { get; private set; }
        /// <summary>True when the car has fallen too far behind to matter.</summary>
        public bool Lost { get; private set; }
        public bool IsActive { get; private set; }
        /// <summary>True while the car is breaking off the chase (siren off, dropping back); it reports Lost when done.</summary>
        public bool Withdrawing { get; private set; }
        public float WithdrawTimerS { get; private set; }
        /// <summary>Active and still chasing.</summary>
        public bool IsEngaged => IsActive && !Withdrawing;

        public void Reset(float distanceAlong, float speedMs, int lane)
        {
            DistanceAlong = distanceAlong;
            SpeedMs = MathUtil.Max(0f, speedMs);
            LaneFloat = lane; TargetLane = lane;
            TargetSpeedMs = SpeedMs;
            CatchTimerS = 0f; GapToPlayerM = 0f;
            Caught = false; Lost = false; IsActive = true;
            Withdrawing = false; WithdrawTimerS = 0f;
        }

        public void Deactivate() { IsActive = false; Withdrawing = false; }

        /// <summary>Breaks off the chase: the car drops back and reports Lost once far enough behind.</summary>
        public void Withdraw() { if (IsActive && !Withdrawing) { Withdrawing = true; WithdrawTimerS = 0f; CatchTimerS = 0f; } }

        /// <summary>Resumes the chase of a withdrawing car.</summary>
        public void Reengage() { if (IsActive) { Withdrawing = false; WithdrawTimerS = 0f; } }

        /// <summary>Speed the car wants given the player and the traffic ahead.</summary>
        public float DesiredSpeed(in PursuitInputs i, float gap)
        {
            float target = MathUtil.Min(i.PlayerSpeedMs + s.SpeedAdvantageMs, s.MaxPatrolSpeedMs);
            if (Withdrawing) target = MathUtil.Max(0f, i.PlayerSpeedMs - s.WithdrawDropBackMs);
            else if (gap < 0f) target = MathUtil.Max(0f, i.PlayerSpeedMs - s.DropBackMs);
            else if (gap < s.HoldOffGapM) target = MathUtil.Min(target, i.PlayerSpeedMs);
            if (!float.IsInfinity(i.GapAheadM) && !float.IsNaN(i.GapAheadM))
            {
                float room = i.GapAheadM - s.TrafficFollowGapM;
                float safe = i.LeaderSpeedMs + room / MathUtil.Max(0.1f, s.TrafficHeadwayS);
                target = MathUtil.Min(target, MathUtil.Max(0f, safe));
            }
            return MathUtil.Max(0f, target);
        }

        /// <summary>One physics step. Returns true on the step the catch condition is met.</summary>
        public bool Step(in PursuitInputs i, float dt)
        {
            if (!IsActive || dt <= 0f) return false;
            float gap = i.PlayerDistanceAlong - DistanceAlong;
            GapToPlayerM = gap;

            TargetSpeedMs = DesiredSpeed(i, gap);
            float rate = TargetSpeedMs > SpeedMs ? s.AccelMs2 : s.BrakeMs2;
            SpeedMs = MathUtil.MoveTowards(SpeedMs, TargetSpeedMs, MathUtil.Max(0f, rate) * dt);
            DistanceAlong += SpeedMs * dt;

            int lanes = Math.Max(1, i.LaneCount);
            TargetLane = MathUtil.Clamp(i.PlayerLane, 0, lanes - 1);
            LaneFloat = MathUtil.MoveTowards(LaneFloat, TargetLane, MathUtil.Max(0f, s.LaneChangeLanesPerS) * dt);
            if (LaneFloat > lanes - 1) LaneFloat = lanes - 1;
            if (LaneFloat < 0f) LaneFloat = 0f;

            gap = i.PlayerDistanceAlong - DistanceAlong;
            GapToPlayerM = gap;
            bool inLane = MathUtil.Abs(LaneFloat - i.PlayerLane) <= s.CatchLaneToleranceLanes;
            bool close = gap >= -1f && gap <= s.CatchDistanceM;
            if (close && inLane && i.PlayerBelowMinimum && !Withdrawing) CatchTimerS += dt;
            else CatchTimerS = MathUtil.Max(0f, CatchTimerS - dt * MathUtil.Max(0f, s.CatchDrainRate));

            bool caughtNow = !Caught && CatchTimerS >= s.CatchHoldS;
            if (caughtNow) Caught = true;
            if (Withdrawing)
            {
                WithdrawTimerS += dt;
                Lost = gap > s.WithdrawDespawnM || WithdrawTimerS >= s.WithdrawTimeoutS || gap > s.LostBehindM;
            }
            else Lost = gap > s.LostBehindM;
            return caughtNow;
        }

        /// <summary>Spawn distance behind the player for a 0..1 random draw.</summary>
        public float SpawnOffsetBehind(float random01) => MathUtil.Lerp(s.SpawnBehindMinM, s.SpawnBehindMaxM, MathUtil.Clamp01(random01));

        /// <summary>Spawn speed: slightly above the player's minimum, never above the patrol max.</summary>
        public float SpawnSpeed(float minSpeedMs) => MathUtil.Clamp(minSpeedMs + s.SpawnSpeedAboveMinMs, 0f, s.MaxPatrolSpeedMs);
    }
}
