using NoHesi.Core;
using NoHesi.Core.Police;
using NUnit.Framework;

namespace NoHesi.Tests.Police
{
    public class PursuitBrainTests
    {
        const float Dt = 0.01f;

        static PursuitBrain Brain() => new PursuitBrain(new PursuitSettings());

        [Test]
        public void ClosesOnASlowRider_HoldsOffWithoutRamming_AndCatchesAfterTheHoldTime()
        {
            var b = Brain();
            var s = b.Settings;
            float playerDist = 1000f, playerSpeed = 5f;
            b.Reset(playerDist - 150f, 15f, 1);
            float t = 0f, caughtAt = -1f, minGap = float.MaxValue;
            float closeSince = -1f;
            while (t < 60f)
            {
                playerDist += playerSpeed * Dt;
                var i = PursuitInputs.Free(playerDist, playerSpeed, 1, 3, belowMin: true);
                bool now = b.Step(in i, Dt);
                t += Dt;
                if (b.GapToPlayerM < minGap) minGap = b.GapToPlayerM;
                if (closeSince < 0f && b.GapToPlayerM <= s.CatchDistanceM) closeSince = t;
                if (now) { caughtAt = t; break; }
            }
            Assert.Greater(caughtAt, 0f, "a slow rider is caught");
            Assert.GreaterOrEqual(minGap, -1f, "the car never passes through the rider");
            Assert.AreEqual(s.CatchHoldS, caughtAt - closeSince, 0.15f, "caught once the car has sat inside the catch distance for the hold time");
            Assert.LessOrEqual(b.SpeedMs, playerSpeed + s.SpeedAdvantageMs + 1e-3f);
            Assert.IsTrue(b.Caught);
            // Only reported once.
            var again = PursuitInputs.Free(playerDist, playerSpeed, 1, 3, true);
            Assert.IsFalse(b.Step(in again, Dt));
        }

        [Test]
        public void ARiderAboveTheMinimum_IsNeverCaught_EvenWhenTheCarIsRightBehind()
        {
            var b = Brain();
            float playerDist = 500f, playerSpeed = 30f;
            b.Reset(playerDist - 4f, playerSpeed, 0);
            for (int i = 0; i < 3000; i++)
            {
                playerDist += playerSpeed * Dt;
                var inp = PursuitInputs.Free(playerDist, playerSpeed, 0, 2, belowMin: false);
                Assert.IsFalse(b.Step(in inp, Dt));
                Assert.AreEqual(0f, b.CatchTimerS, 1e-6f);
            }
            Assert.IsFalse(b.Caught);
            Assert.LessOrEqual(b.GapToPlayerM, 10f, "it stays glued to the rider");
            Assert.GreaterOrEqual(b.GapToPlayerM, -1f);
        }

        [Test]
        public void AFastRider_OutrunsThePatrolCar()
        {
            var b = Brain();
            float playerDist = 0f, playerSpeed = 70f;   // 252 km/h, above the patrol max of 55
            b.Reset(-150f, 40f, 1);
            float gap0 = 150f;
            for (int i = 0; i < 6000; i++)
            {
                playerDist += playerSpeed * Dt;
                var inp = PursuitInputs.Free(playerDist, playerSpeed, 1, 3, false);
                b.Step(in inp, Dt);
            }
            Assert.AreEqual(b.Settings.MaxPatrolSpeedMs, b.SpeedMs, 1e-3f, "pinned at the patrol top speed");
            Assert.Greater(b.GapToPlayerM, gap0, "the gap grows");
            Assert.IsTrue(b.Lost, "and eventually the car has lost the rider");
        }

        [Test]
        public void TargetSpeed_IsPlayerPlusAdvantage_CappedByThePatrolMax()
        {
            var b = Brain();
            var s = b.Settings;
            Assert.AreEqual(25f + s.SpeedAdvantageMs, b.DesiredSpeed(PursuitInputs.Free(100f, 25f, 0, 1, true), 50f), 1e-5f);
            Assert.AreEqual(s.MaxPatrolSpeedMs, b.DesiredSpeed(PursuitInputs.Free(100f, 80f, 0, 1, true), 50f), 1e-5f);
            // Inside the hold-off gap the car matches the rider.
            Assert.AreEqual(25f, b.DesiredSpeed(PursuitInputs.Free(100f, 25f, 0, 1, true), s.HoldOffGapM * 0.5f), 1e-5f);
            // Ahead of the rider it drops back.
            Assert.AreEqual(25f - s.DropBackMs, b.DesiredSpeed(PursuitInputs.Free(100f, 25f, 0, 1, true), -2f), 1e-5f);
            Assert.AreEqual(0f, b.DesiredSpeed(PursuitInputs.Free(100f, 1f, 0, 1, true), -2f), 1e-5f, "never negative");
        }

        [Test]
        public void CivilianAhead_LimitsTheSpeed_AndTheGapIsKept()
        {
            var b = Brain();
            var s = b.Settings;
            float leaderDist = 100f, leaderSpeed = 12f;
            float playerDist = 1000f, playerSpeed = 30f;
            b.Reset(60f, 35f, 0);
            float minGap = float.MaxValue;
            for (int i = 0; i < 6000; i++)
            {
                leaderDist += leaderSpeed * Dt; playerDist += playerSpeed * Dt;
                var inp = PursuitInputs.Free(playerDist, playerSpeed, 0, 1, false);
                inp.GapAheadM = leaderDist - b.DistanceAlong; inp.LeaderSpeedMs = leaderSpeed;
                b.Step(in inp, Dt);
                if (i > 1500 && inp.GapAheadM < minGap) minGap = inp.GapAheadM;
            }
            Assert.GreaterOrEqual(minGap, s.TrafficFollowGapM - 1.5f, "settles behind the civilian without rear-ending it");
            Assert.AreEqual(leaderSpeed, b.SpeedMs, 0.5f, "matches the leader's speed");
        }

        [Test]
        public void LaneFollowing_MovesTowardThePlayersLane_AtTheConfiguredRate_AndClamps()
        {
            var b = Brain();
            var s = b.Settings;
            b.Reset(0f, 20f, 0);
            float playerDist = 200f;
            for (int i = 0; i < 100; i++)   // 1 s
            {
                playerDist += 20f * Dt;
                var inp = PursuitInputs.Free(playerDist, 20f, 2, 3, false);
                b.Step(in inp, Dt);
            }
            Assert.AreEqual(s.LaneChangeLanesPerS, b.LaneFloat, 0.02f);
            Assert.AreEqual(2, b.TargetLane);
            for (int i = 0; i < 1000; i++)
            {
                playerDist += 20f * Dt;
                var inp = PursuitInputs.Free(playerDist, 20f, 2, 3, false);
                b.Step(in inp, Dt);
            }
            Assert.AreEqual(2f, b.LaneFloat, 1e-4f);
            // The road narrows to 2 lanes: the car clamps to lane 1.
            var narrow = PursuitInputs.Free(playerDist, 20f, 2, 2, false);
            b.Step(in narrow, Dt);
            Assert.AreEqual(1, b.TargetLane);
            Assert.LessOrEqual(b.LaneFloat, 1f);
        }

        [Test]
        public void CatchTimer_DrainsWhenTheConditionBreaks()
        {
            var b = Brain();
            var s = b.Settings;
            float playerDist = 100f;
            b.Reset(playerDist - 4f, 5f, 0);
            for (int i = 0; i < 100; i++) { var inp = PursuitInputs.Free(playerDist, 5f, 0, 1, true); b.Step(in inp, Dt); playerDist += 5f * Dt; }
            Assert.AreEqual(1f, b.CatchTimerS, 0.05f);
            // Rider accelerates above the minimum: timer drains at the drain rate.
            for (int i = 0; i < 20; i++) { var inp = PursuitInputs.Free(playerDist, 5f, 0, 1, false); b.Step(in inp, Dt); playerDist += 5f * Dt; }
            Assert.AreEqual(1f - 0.2f * s.CatchDrainRate, b.CatchTimerS, 0.05f);
            for (int i = 0; i < 200; i++) { var inp = PursuitInputs.Free(playerDist, 5f, 0, 1, false); b.Step(in inp, Dt); playerDist += 5f * Dt; }
            Assert.AreEqual(0f, b.CatchTimerS, 1e-6f);
            Assert.IsFalse(b.Caught);
        }

        [Test]
        public void CatchRequiresTheSameLane()
        {
            var b = Brain();
            float playerDist = 100f;
            b.Reset(playerDist - 4f, 5f, 0);
            // Player in lane 3 while the car is in lane 0: the car changes lane at 0.6 lanes/s, so for the first ~2 s it is not in lane.
            for (int i = 0; i < 150; i++) { var inp = PursuitInputs.Free(playerDist, 5f, 3, 4, true); b.Step(in inp, Dt); playerDist += 5f * Dt; }
            Assert.Less(b.CatchTimerS, 0.2f, "not in the rider's lane yet");
        }

        [Test]
        public void SpawnHelpers_StayInsideTheWindows()
        {
            var b = Brain();
            var s = b.Settings;
            Assert.AreEqual(s.SpawnBehindMinM, b.SpawnOffsetBehind(0f), 1e-5f);
            Assert.AreEqual(s.SpawnBehindMaxM, b.SpawnOffsetBehind(1f), 1e-5f);
            Assert.AreEqual(s.SpawnBehindMaxM, b.SpawnOffsetBehind(7f), 1e-5f);
            for (float r = 0f; r <= 1f; r += 0.05f)
            {
                float o = b.SpawnOffsetBehind(r);
                Assert.GreaterOrEqual(o, 120f); Assert.LessOrEqual(o, 200f);
            }
            Assert.AreEqual(12f + s.SpawnSpeedAboveMinMs, b.SpawnSpeed(12f), 1e-5f);
            Assert.AreEqual(s.MaxPatrolSpeedMs, b.SpawnSpeed(1000f), 1e-5f);
        }

        [Test]
        public void Withdraw_DropsBack_NeverCatches_AndReportsLostWhenFarEnough()
        {
            var b = Brain();
            var s = b.Settings;
            float playerDist = 100f, playerSpeed = 15f;
            b.Reset(playerDist - 4f, playerSpeed, 0);
            b.Withdraw();
            Assert.IsTrue(b.Withdrawing); Assert.IsFalse(b.IsEngaged); Assert.IsTrue(b.IsActive);
            float t = 0f;
            while (!b.Lost && t < 60f)
            {
                playerDist += playerSpeed * Dt;
                var inp = PursuitInputs.Free(playerDist, playerSpeed, 0, 1, belowMin: true);
                Assert.IsFalse(b.Step(in inp, Dt), "a withdrawing car never catches");
                Assert.AreEqual(0f, b.CatchTimerS, 1e-6f);
                t += Dt;
            }
            Assert.IsTrue(b.Lost);
            Assert.GreaterOrEqual(b.GapToPlayerM, s.WithdrawDespawnM - 1f);
            Assert.AreEqual(playerSpeed - s.WithdrawDropBackMs, b.SpeedMs, 1e-3f, "holds the drop-back speed");
            Assert.Less(t, s.WithdrawTimeoutS + 0.1f);
            // Re-engaging resumes the chase.
            b.Reengage();
            Assert.IsTrue(b.IsEngaged);
            var again = PursuitInputs.Free(playerDist, playerSpeed, 0, 1, true);
            b.Step(in again, Dt);
            Assert.Greater(b.TargetSpeedMs, playerSpeed, "chasing again");
        }

        [Test]
        public void Withdraw_TimesOut_WhenTheRiderIsStopped()
        {
            var b = Brain();
            b.Reset(96f, 0f, 0);
            b.Withdraw();
            float t = 0f;
            while (!b.Lost && t < 60f) { var inp = PursuitInputs.Free(100f, 0f, 0, 1, true); b.Step(in inp, Dt); t += Dt; }
            Assert.IsTrue(b.Lost);
            Assert.AreEqual(b.Settings.WithdrawTimeoutS, t, 0.05f);
        }

        [Test]
        public void InactiveBrain_DoesNothing()
        {
            var b = Brain();
            Assert.IsFalse(b.IsActive);
            var inp = PursuitInputs.Free(100f, 0f, 0, 1, true);
            Assert.IsFalse(b.Step(in inp, Dt));
            Assert.AreEqual(0f, b.DistanceAlong);
            b.Reset(10f, 5f, 0);
            b.Deactivate();
            Assert.IsFalse(b.Step(in inp, Dt));
            Assert.AreEqual(10f, b.DistanceAlong);
        }

        [Test]
        public void LongChase_IsStable_AndNeverTeleports()
        {
            var b = Brain();
            var rng = new System.Random(3);
            float playerDist = 0f, playerSpeed = 20f;
            b.Reset(-160f, 15f, 1);
            float prevDist = b.DistanceAlong, prevSpeed = b.SpeedMs;
            for (int i = 0; i < 60000; i++)
            {
                playerSpeed = MathUtil.Clamp(playerSpeed + ((float)rng.NextDouble() - 0.5f) * 0.5f, 0f, 60f);
                playerDist += playerSpeed * Dt;
                var inp = PursuitInputs.Free(playerDist, playerSpeed, rng.Next(0, 3), 3, playerSpeed < 15f);
                b.Step(in inp, Dt);
                Assert.LessOrEqual(MathUtil.Abs(b.SpeedMs - prevSpeed), MathUtil.Max(b.Settings.AccelMs2, b.Settings.BrakeMs2) * Dt + 1e-4f, "acceleration limited");
                Assert.AreEqual(prevSpeed * Dt, b.DistanceAlong - prevDist, MathUtil.Max(b.Settings.AccelMs2, b.Settings.BrakeMs2) * Dt * Dt + 1e-3f, "moves by its speed");
                Assert.GreaterOrEqual(b.SpeedMs, 0f); Assert.LessOrEqual(b.SpeedMs, b.Settings.MaxPatrolSpeedMs + 1e-4f);
                Assert.GreaterOrEqual(b.LaneFloat, 0f); Assert.LessOrEqual(b.LaneFloat, 2f);
                prevDist = b.DistanceAlong; prevSpeed = b.SpeedMs;
            }
        }
    }
}
