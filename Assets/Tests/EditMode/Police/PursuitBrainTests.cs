using System;
using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Police;
using NUnit.Framework;

namespace NoHesi.Tests.Police
{
    public class PursuitBrainTests
    {
        const float Dt = 0.01f;

        static PursuitBrain Brain() => new PursuitBrain(new PursuitSettings());

        sealed class Civilian { public float Distance, Speed, Lane, Half = 2.3f; }

        /// <summary>One patrol car, a scripted rider and some civilians on a straight road; checks after every step that nobody drives through anybody.</summary>
        sealed class Chase
        {
            public readonly PursuitBrain Car = Brain();
            public readonly List<Civilian> Traffic = new List<Civilian>();
            public float RiderDistance = 1000f, RiderSpeed, RiderLane = 1f, Standoff, Time;
            public int Lanes = 3;
            public bool BelowMinimum;
            public float MinInLaneGap = float.MaxValue;
            public bool CaughtNow;

            float Lengths => (Car.Settings.CarLengthM + Car.Settings.RiderLengthM) * 0.5f;

            /// <summary>Places the car with this much air between its nose and the bike's tail.</summary>
            public Chase Behind(float bumperGap, float speed, int lane) { Car.Reset(RiderDistance - bumperGap - Lengths, speed, lane); return this; }

            public void Step()
            {
                RiderDistance += RiderSpeed * Dt;
                foreach (var c in Traffic) c.Distance += c.Speed * Dt;
                var i = PursuitInputs.Free(RiderDistance, RiderSpeed, RiderLane, Lanes, BelowMinimum);
                i.StandoffM = Standoff;
                foreach (var c in Traffic) i.AddVehicle(Car.Settings, Car.Lane, Car.SpeedMs, c.Distance - Car.DistanceAlong, c.Speed, c.Half + Car.Settings.CarLengthM * 0.5f, c.Lane, c.Lane);
                CaughtNow = Car.Step(in i, Dt);
                Time += Dt;
                // Bodies: car 1.9 m, bike 0.8 m, civilian 1.9 m wide in 3.6 m lanes.
                if (MathUtil.Abs(Car.LaneFloat - RiderLane) < 1.35f / 3.6f)
                {
                    if (Car.GapToPlayerM > 0f) MinInLaneGap = MathUtil.Min(MinInLaneGap, Car.BumperGapM);
                    Assert.GreaterOrEqual(MathUtil.Abs(Car.GapToPlayerM), Lengths, $"the car touches the bike at t = {Time:0.00} s (lane {Car.LaneFloat:0.00})");
                }
                foreach (var c in Traffic)
                    if (MathUtil.Abs(Car.LaneFloat - c.Lane) < 1.9f / 3.6f)
                        Assert.Greater(MathUtil.Abs(c.Distance - Car.DistanceAlong), c.Half + Car.Settings.CarLengthM * 0.5f, $"the car touches a civilian at t = {Time:0.00} s");
            }

            public void Run(float seconds, Action perStep = null) { for (float end = Time + seconds - Dt * 0.5f; Time < end;) { perStep?.Invoke(); Step(); } }
        }

        // ------------------------------------------------------------------ closing in and catching

        [TestCase(5f)]
        [TestCase(15f)]
        [TestCase(25f)]
        [TestCase(40f)]
        public void ClosesOnARider_HoldsOffWithoutTouching_AndCatchesAfterTheHoldTime(float riderSpeed)
        {
            var c = new Chase { RiderSpeed = riderSpeed, BelowMinimum = true }.Behind(150f, 30f, 1);
            var s = c.Car.Settings;
            float closeSince = -1f, caughtAt = -1f;
            while (c.Time < 60f && caughtAt < 0f)
            {
                c.Step();
                if (closeSince < 0f && c.Car.BumperGapM <= s.CatchDistanceM) closeSince = c.Time;
                if (c.CaughtNow) caughtAt = c.Time;
            }
            Assert.Greater(caughtAt, 0f, "a slow rider is caught");
            Assert.AreEqual(s.CatchHoldS, caughtAt - closeSince, 0.05f, "once the car has sat inside the catch distance for the hold time");
            Assert.IsTrue(c.Car.Caught);
            c.Step();
            Assert.IsFalse(c.CaughtNow, "reported once");
            c.Run(20f);
            Assert.GreaterOrEqual(c.MinInLaneGap, s.HoldOffGapM - 0.3f, "never inside the hold-off gap");
            Assert.LessOrEqual(c.Car.BumperGapM, s.CatchDistanceM, "and it stays on the bumper");
            Assert.AreEqual(riderSpeed, c.Car.SpeedMs, 0.1f);
        }

        [Test]
        public void ACarFromAfar_IsInSightWithinSeconds()
        {
            // Dispatched 160 m back at 45 % threat behind a rider 20 km/h too slow, the meter needs another 8.8 s to fill.
            float vmin = Units.KmhToMs(120f), speed = Units.KmhToMs(100f);
            var c = new Chase { RiderSpeed = speed, BelowMinimum = true };
            c.Car.Reset(c.RiderDistance - 160f, c.Car.SpawnSpeed(vmin, speed, 160f), 1);
            c.Run(4f);
            Assert.Less(c.Car.BumperGapM, 80f, "strobes visible after 4 s");
            c.Run(4.8f);
            Assert.Less(c.Car.BumperGapM, 20f, "right behind when the meter is full");
        }

        [Test]
        public void ACarReachesTheSceneOfACrash_AndStopsShortOfTheRider()
        {
            var c = new Chase { RiderSpeed = 0f, Standoff = 8f };
            c.Car.Reset(c.RiderDistance - 160f, 45f, 1);
            c.Run(9f);
            Assert.AreEqual(0f, c.Car.SpeedMs, 0.6f);
            Assert.AreEqual(11f, c.Car.BumperGapM, 1.5f, "hold-off gap plus the standoff");
            float at = c.Car.LaneFloat;
            c.RiderLane = 0f;
            c.Run(20f);
            Assert.AreEqual(at, c.Car.LaneFloat, 0.35f, "a standing car does not slide sideways");
            Assert.IsFalse(c.Car.Caught);
        }

        [Test]
        public void ARiderAboveTheMinimum_IsNeverCaught_EvenWhenTheCarIsRightBehind()
        {
            var c = new Chase { RiderSpeed = 30f, BelowMinimum = false }.Behind(4f, 30f, 1);
            c.Run(30f, () => Assert.AreEqual(0f, c.Car.CatchTimerS, 1e-6f));
            Assert.IsFalse(c.Car.Caught);
            Assert.LessOrEqual(c.Car.BumperGapM, 10f, "it stays glued to the rider");
        }

        [Test]
        public void AFastRider_OutrunsThePatrolCar()
        {
            var c = new Chase { RiderSpeed = 80f }.Behind(100f, 60f, 1);
            c.Run(10f);
            Assert.AreEqual(c.Car.Settings.MaxPatrolSpeedMs, c.Car.SpeedMs, 1e-3f, "pinned at the patrol top speed");
            c.Run(10f);
            Assert.Greater(c.Car.GapToPlayerM, c.Car.Settings.LostBehindM);
            Assert.IsTrue(c.Car.Lost, "the car has lost the rider");
        }

        [Test]
        public void SpeedRules()
        {
            var b = Brain();
            var s = b.Settings;
            Assert.AreEqual(s.SpeedAdvantageMs, b.AdvantageAt(0f), 1e-5f);
            Assert.AreEqual(s.FarAdvantageMs, b.AdvantageAt(500f), 1e-5f);
            Assert.AreEqual(40f + s.FarAdvantageMs, b.ChaseSpeed(40f, 500f), 1e-4f);
            Assert.AreEqual(s.MaxPatrolSpeedMs, b.ChaseSpeed(80f, 500f), 1e-5f);
            Assert.AreEqual(s.MinPursuitSpeedMs, b.ChaseSpeed(0f, 500f), 1e-5f, "on its way to a stopped rider it does not crawl");
            Assert.AreEqual(0f, b.ApproachSpeed(0f, s.HoldOffGapM), 1e-4f, "stops at the hold-off gap");
            float prev = -1f;
            for (float gap = 0f; gap < 200f; gap += 1f) { float v = b.ApproachSpeed(20f, gap); Assert.GreaterOrEqual(v, prev); prev = v; }
            // The approach speed leaves room for both to brake as hard as they can.
            for (float gap = 5f; gap < 100f; gap += 5f)
            {
                float v = b.ApproachSpeed(30f, gap);
                Assert.GreaterOrEqual(gap + 30f * 30f / (2f * s.RiderBrakeMs2) - v * v / (2f * s.BrakeMs2), s.HoldOffGapM - 1e-3f);
            }
        }

        [Test]
        public void CatchTimer_DrainsWhenTheConditionBreaks()
        {
            var c = new Chase { RiderSpeed = 5f, BelowMinimum = true }.Behind(3.2f, 5f, 1);
            c.Run(1f);
            Assert.AreEqual(1f, c.Car.CatchTimerS, 0.02f);
            c.BelowMinimum = false;
            c.Run(0.2f);
            Assert.AreEqual(1f - 0.2f * c.Car.Settings.CatchDrainRate, c.Car.CatchTimerS, 0.03f);
            c.Run(2f);
            Assert.AreEqual(0f, c.Car.CatchTimerS, 1e-6f);
            Assert.IsFalse(c.Car.Caught);
        }

        [Test]
        public void CatchRequiresTheSameLane()
        {
            var c = new Chase { RiderSpeed = 20f, RiderLane = 3f, Lanes = 4, BelowMinimum = true }.Behind(4f, 20f, 0);
            while (c.Car.LaneFloat < 3f - c.Car.Settings.CatchLaneToleranceLanes - 0.01f)
            {
                c.Step();
                Assert.AreEqual(0f, c.Car.CatchTimerS, 1e-6f, "not in the rider's lane yet");
                Assert.Less(c.Time, 10f);
            }
            c.Run(3f);
            Assert.IsTrue(c.Car.Caught);
        }

        // ------------------------------------------------------------------ never through the rider

        [TestCase(8.5f, 45f, 10f)]    // 12 m centre to centre, still closing
        [TestCase(5f, 40.5f, 10f)]    // on the bumper
        [TestCase(20f, 50f, 0f)]      // closing fast, the rider stops altogether
        [TestCase(12f, 43f, 0f)]
        public void ARiderWhoBrakesHard_IsPassedInTheNextLane_NotHit(float bumperGap, float carSpeed, float endSpeed)
        {
            foreach (int riderLane in new[] { 0, 1, 2 })
            {
                var c = new Chase { RiderSpeed = 40f, RiderLane = riderLane }.Behind(bumperGap, carSpeed, riderLane);
                c.Run(0.5f);
                c.Run(20f, () => c.RiderSpeed = MathUtil.Max(endSpeed, c.RiderSpeed - 10f * Dt));
                if (endSpeed > c.Car.Settings.DropBackMs)
                {
                    Assert.IsFalse(c.Car.Evading);
                    Assert.Greater(c.Car.BumperGapM, 0f, "it has dropped back behind the rider");
                    Assert.AreEqual(riderLane, c.Car.LaneFloat, 0.05f, "and is back in their lane");
                }
                // In every case the checks in Step found no contact.
            }
        }

        [Test]
        public void OnASingleLane_ACarThatClosedInItself_StopsBehindAHardBrakingRider()
        {
            foreach (float cruise in new[] { 15f, 30f, 50f })
                foreach (float after in new[] { 2f, 4f, 6f, 10f, 20f })   // at any moment of the approach
                {
                    var c = new Chase { RiderSpeed = cruise, RiderLane = 0f, Lanes = 1 }.Behind(100f, cruise + 10f, 0);
                    c.Run(after);
                    c.Run(12f, () => c.RiderSpeed = MathUtil.Max(0f, c.RiderSpeed - 10f * Dt));
                    Assert.GreaterOrEqual(c.MinInLaneGap, c.Car.Settings.HoldOffGapM - 1.5f, $"cruise {cruise}, braking after {after} s");
                }
        }

        [Test]
        public void ARiderWhoCrashesRightInFront_IsSteeredAround()
        {
            var c = new Chase { RiderSpeed = 35f }.Behind(10f, 36f, 1);
            c.Run(0.3f);
            c.Run(6f, () => c.RiderSpeed = MathUtil.Max(0f, c.RiderSpeed - 40f * Dt));   // slides into something solid
        }

        [Test]
        public void ACarAheadOfTheRider_LetsThemPast_InAnotherLane()
        {
            var c = new Chase { RiderSpeed = 25f };
            c.Car.Reset(c.RiderDistance + 15f, 25f, 1);
            bool waited = true;
            c.Run(15f, () =>
            {
                // While it is still in front of the rider's wheel it must not brake.
                if (c.Car.GapToPlayerM < 0f && MathUtil.Abs(c.Car.LaneFloat - 1f) < 0.45f && c.Car.SpeedMs < 24.5f) waited = false;
            });
            Assert.IsTrue(waited, "no braking in the rider's face");
            Assert.Greater(c.Car.BumperGapM, 0f);
            Assert.AreEqual(1f, c.Car.LaneFloat, 0.05f, "back behind the rider in their lane");
        }

        [Test]
        public void ACarBesideTheRider_StaysOutOfTheirLane_AndGivesWayWhenTheyMoveOver()
        {
            var c = new Chase { RiderSpeed = 25f, RiderLane = 0f };
            c.Car.Reset(c.RiderDistance, 25f, 1);
            c.Run(0.5f);
            Assert.AreEqual(1f, c.Car.LaneFloat, 0.02f, "beside the rider it keeps its lane");
            c.Run(1.5f, () => c.RiderLane = MathUtil.Min(1f, c.RiderLane + 0.7f * Dt));   // moves over onto it
            Assert.Greater(c.Car.LaneFloat, c.RiderLane + 0.4f, "moved aside, away from the rider");
        }

        [Test]
        public void Withdrawing_FromAheadOfTheRider_AlsoGoesAround()
        {
            var c = new Chase { RiderSpeed = 30f };
            c.Car.Reset(c.RiderDistance + 6f, 30f, 1);
            c.Car.Withdraw();
            c.Run(12f);
            Assert.Greater(c.Car.BumperGapM, 20f);
        }

        // ------------------------------------------------------------------ lanes and traffic

        [Test]
        public void LaneFollowing_MovesIntoTheRidersLane_AtTheConfiguredRate()
        {
            var c = new Chase { RiderSpeed = 20f, RiderLane = 2f }.Behind(40f, 20f, 0);
            float fastest = 0f, last = 0f;
            c.Run(6f, () => { fastest = MathUtil.Max(fastest, (c.Car.LaneFloat - last) / Dt); last = c.Car.LaneFloat; });
            Assert.AreEqual(c.Car.Settings.LaneChangeLanesPerS, fastest, 0.01f);
            Assert.AreEqual(2f, c.Car.LaneFloat, 1e-4f);
            c.Run(5f, () => { c.RiderLane = 2f; Assert.LessOrEqual(c.Car.LaneFloat, 2.01f); });
        }

        [Test]
        public void ALaneThatEndsAhead_IsLeftBeforehand_WithoutAJump()
        {
            var b = Brain();
            float rider = 500f;
            b.Reset(440f, 25f, 2);
            float last = b.LaneFloat;
            for (int k = 0; k < 400; k++)
            {
                rider += 25f * Dt;
                var i = PursuitInputs.Free(rider, 25f, 2f, 3, false);
                i.LastLane = 1;
                b.Step(in i, Dt);
                Assert.LessOrEqual(MathUtil.Abs(b.LaneFloat - last), b.Settings.EvadeLanesPerS * Dt + 1e-4f, "no sideways jump");
                last = b.LaneFloat;
            }
            Assert.AreEqual(1f, b.LaneFloat, 0.01f, "in the last lane that goes on, although the rider is still in the other");
        }

        [Test]
        public void ShiftLanes_RenumbersWithoutChangingTheManoeuvre()
        {
            var b = Brain();
            b.Reset(0f, 25f, 2);
            for (int k = 0; k < 50; k++) { var i = PursuitInputs.Free(60f + k * 0.25f, 25f, 1f, 3, false); b.Step(in i, Dt); }
            float lane = b.LaneFloat;
            Assert.That(lane, Is.InRange(1.6f, 1.95f), "half way through a lane change");
            b.ShiftLanes(-1);   // the leftmost lane ended: lane 2 is now lane 1
            Assert.AreEqual(lane - 1f, b.LaneFloat, 1e-5f);
            Assert.AreEqual(0, b.TargetLane);
            for (int k = 0; k < 300; k++) { var i = PursuitInputs.Free(b.DistanceAlong + 50f, 25f, 0f, 2, false); b.Step(in i, Dt); }
            Assert.AreEqual(0f, b.LaneFloat, 1e-3f, "and finishes in the same physical lane");
        }

        [Test]
        public void ASlowCivilian_IsPassedInAFreeLane()
        {
            var c = new Chase { RiderSpeed = 30f }.Behind(120f, 45f, 1);
            c.Traffic.Add(new Civilian { Distance = c.RiderDistance - 60f, Speed = 22f, Lane = 1f });
            c.Run(12f);
            Assert.Greater(c.Car.DistanceAlong, c.Traffic[0].Distance + 10f, "overtaken");
            Assert.Less(c.Car.BumperGapM, 15f, "and on the rider again");
            Assert.AreEqual(1f, c.Car.LaneFloat, 0.05f);
        }

        [Test]
        public void OnASingleLane_TheCarStaysBehindTheCivilian()
        {
            var c = new Chase { RiderSpeed = 30f, RiderLane = 0f, Lanes = 1 }.Behind(240f, 50f, 0);
            c.Traffic.Add(new Civilian { Distance = c.RiderDistance - 120f, Speed = 15f, Lane = 0f });
            c.Run(20f);
            Assert.AreEqual(15f, c.Car.SpeedMs, 0.2f, "matches the leader's speed");
            float gap = c.Traffic[0].Distance - c.Car.DistanceAlong - c.Traffic[0].Half - c.Car.Settings.CarLengthM * 0.5f;
            Assert.AreEqual(c.Car.Settings.TrafficFollowGapM, gap, 1f);
        }

        [Test]
        public void ALaneWithSomebodyBesideTheCar_IsNotEntered()
        {
            var c = new Chase { RiderSpeed = 25f, RiderLane = 0f, Lanes = 2 }.Behind(20f, 25f, 1);
            c.Traffic.Add(new Civilian { Distance = c.Car.DistanceAlong, Speed = 25f, Lane = 0f });
            c.Run(5f, () => c.Traffic[0].Distance = c.Car.DistanceAlong);
            Assert.AreEqual(1f, c.Car.LaneFloat, 0.02f, "waits beside the civilian");
            c.Traffic.Clear();
            c.Run(5f);
            Assert.AreEqual(0f, c.Car.LaneFloat, 0.02f, "moves over once the lane is free");
        }

        [TestCase(166f, 60f)]    // 6 vehicles per km and lane (design §11, start of a run): the car keeps up
        [TestCase(62f, 300f)]    // 16 (late in a run): it falls behind a rider who splits lanes
        public void Traffic_IsThreaded_WithoutTouchingAnybody(float spacing, float expectedGap)
        {
            float sum = 0f;
            const int runs = 20;
            for (int seed = 1; seed <= runs; seed++)
            {
                var rng = new Random(seed);
                var c = new Chase { RiderSpeed = 33f }.Behind(140f, 45f, 1);
                for (int lane = 0; lane < 3; lane++)
                {
                    float speed = 27f - lane * 3f;   // one speed per lane: the civilians do not run into each other
                    for (float d = c.RiderDistance - 100f + 30f * lane; d < c.RiderDistance + 900f; d += spacing * (0.6f + 0.8f * (float)rng.NextDouble()))
                        c.Traffic.Add(new Civilian { Distance = d, Speed = speed, Lane = lane });
                }
                c.Run(40f);
                sum += c.Car.GapToPlayerM;
            }
            Assert.Less(sum / runs, expectedGap, "mean gap after 40 s");
        }

        [Test]
        public void AddVehicle_PutsAVehicleInEveryLaneItReaches()
        {
            var s = new PursuitSettings();
            var i = PursuitInputs.Free(0f, 0f, 0f, 4, false);
            i.AddVehicle(s, 1, 30f, 40f, 20f, 5f, 2f, 1f);   // on its way from lane 2 to lane 1
            Assert.AreEqual(35f, i.Here.GapAheadM, 1e-4f); Assert.AreEqual(20f, i.Here.LeaderSpeedMs);
            Assert.AreEqual(35f, i.Right.GapAheadM, 1e-4f);
            Assert.IsTrue(float.IsPositiveInfinity(i.Left.GapAheadM));
            Assert.IsFalse(i.Right.Blocked, "40 m ahead there is still room to move over");
            i.AddVehicle(s, 1, 30f, -8f, 40f, 5f, 0f, 0f);
            Assert.IsTrue(i.Left.Blocked, "somebody coming up fast from behind");
            Assert.IsTrue(float.IsPositiveInfinity(i.Left.GapAheadM), "but not ahead");
        }

        // ------------------------------------------------------------------ dispatch and withdrawal

        [Test]
        public void SpawnHelpers_StayInsideTheWindows()
        {
            var b = Brain();
            var s = b.Settings;
            Assert.AreEqual(s.SpawnBehindMinM, b.SpawnOffsetBehind(0f), 1e-5f);
            Assert.AreEqual(s.SpawnBehindMaxM, b.SpawnOffsetBehind(1f), 1e-5f);
            Assert.AreEqual(s.SpawnBehindMaxM, b.SpawnOffsetBehind(7f), 1e-5f);
            Assert.AreEqual(50f + s.SpawnSpeedAboveMinMs, b.SpawnSpeed(50f, 5f, 160f), 1e-5f);
            Assert.AreEqual(30f + s.FarAdvantageMs, b.SpawnSpeed(35f, 30f, 160f), 1e-4f, "arrives already chasing");
            Assert.AreEqual(s.MaxPatrolSpeedMs, b.SpawnSpeed(1000f, 0f, 160f), 1e-5f);
        }

        [Test]
        public void CarsOnTheRoad_StayUntilTheDespawnThreat()
        {
            var s = new PursuitSettings();
            Assert.AreEqual(1, s.DesiredPursuers(0.5f, 1, 0), "the tier sends a car");
            Assert.AreEqual(3, s.DesiredPursuers(0.9f, 3, 1));
            Assert.AreEqual(1, s.DesiredPursuers(0.3f, 0, 1), "below the tier that sent it, it keeps chasing");
            Assert.AreEqual(3, s.DesiredPursuers(0.5f, 1, 3));
            Assert.AreEqual(0, s.DesiredPursuers(0.3f, 0, 0), "but no new car is sent");
            Assert.AreEqual(0, s.DesiredPursuers(s.DespawnThreat - 0.01f, 0, 3), "below the despawn threat all withdraw");
        }

        [Test]
        public void Withdraw_DropsBack_NeverCatches_AndReportsLostWhenFarEnough()
        {
            var c = new Chase { RiderSpeed = 15f, BelowMinimum = true }.Behind(4f, 15f, 1);
            var s = c.Car.Settings;
            c.Car.Withdraw();
            Assert.IsTrue(c.Car.Withdrawing); Assert.IsFalse(c.Car.IsEngaged); Assert.IsTrue(c.Car.IsActive);
            while (!c.Car.Lost && c.Time < 60f)
            {
                c.Step();
                Assert.IsFalse(c.CaughtNow, "a withdrawing car never catches");
                Assert.AreEqual(0f, c.Car.CatchTimerS, 1e-6f);
            }
            Assert.GreaterOrEqual(c.Car.GapToPlayerM, s.WithdrawDespawnM - 1f);
            Assert.AreEqual(15f - s.WithdrawDropBackMs, c.Car.SpeedMs, 1e-3f, "holds the drop-back speed");
            Assert.Less(c.Time, s.WithdrawTimeoutS + 0.1f);
            c.Car.Reengage();
            Assert.IsTrue(c.Car.IsEngaged);
            c.Step();
            Assert.Greater(c.Car.TargetSpeedMs, 15f, "chasing again");
        }

        [Test]
        public void Withdraw_TimesOut_WhenTheRiderIsStopped()
        {
            var c = new Chase { RiderSpeed = 0f }.Behind(4f, 0f, 1);
            c.Car.Withdraw();
            while (!c.Car.Lost && c.Time < 60f) c.Step();
            Assert.AreEqual(c.Car.Settings.WithdrawTimeoutS, c.Time, 0.05f);
        }

        [Test]
        public void InactiveBrain_DoesNothing()
        {
            var b = Brain();
            Assert.IsFalse(b.IsActive);
            var inp = PursuitInputs.Free(100f, 0f, 0f, 1, true);
            Assert.IsFalse(b.Step(in inp, Dt));
            Assert.AreEqual(0f, b.DistanceAlong);
            b.Reset(10f, 5f, 0);
            b.Deactivate();
            Assert.IsFalse(b.Step(in inp, Dt));
            Assert.AreEqual(10f, b.DistanceAlong);
        }

        [Test]
        public void LongChase_BehindAnErraticRider_IsStable_AndNeverTouches()
        {
            for (int seed = 1; seed <= 5; seed++)
            {
                var rng = new Random(seed);
                var c = new Chase { RiderSpeed = 20f }.Behind(150f, 15f, 1);
                float wantSpeed = 20f, wantLane = 1f, prevDist = c.Car.DistanceAlong, prevSpeed = c.Car.SpeedMs, prevLane = 1f;
                var s = c.Car.Settings;
                float change = MathUtil.Max(s.AccelMs2, s.BrakeMs2) * Dt;
                for (int k = 0; k < 60000; k++)
                {
                    if (rng.Next(300) == 0) wantSpeed = (float)rng.NextDouble() * 60f;
                    if (rng.Next(400) == 0) wantLane = rng.Next(0, 5) * 0.5f;   // lane centres and lane lines
                    c.RiderSpeed = MathUtil.MoveTowards(c.RiderSpeed, wantSpeed, (wantSpeed < c.RiderSpeed ? 9f : 7f) * Dt);
                    // The rider does not ride into a car beside them either.
                    float next = MathUtil.MoveTowards(c.RiderLane, wantLane, 0.6f * Dt);
                    bool beside = MathUtil.Abs(c.Car.GapToPlayerM) < 12f && MathUtil.Abs(c.Car.LaneFloat - next) < 0.55f && MathUtil.Abs(c.Car.LaneFloat - next) < MathUtil.Abs(c.Car.LaneFloat - c.RiderLane);
                    if (!beside) c.RiderLane = next;
                    c.BelowMinimum = c.RiderSpeed < 15f;
                    c.Step();
                    Assert.LessOrEqual(MathUtil.Abs(c.Car.SpeedMs - prevSpeed), change + 1e-4f, "acceleration limited");
                    Assert.AreEqual(prevSpeed * Dt, c.Car.DistanceAlong - prevDist, change * Dt + 0.005f, "moves by its speed");
                    Assert.LessOrEqual(MathUtil.Abs(c.Car.LaneFloat - prevLane), s.EvadeLanesPerS * Dt + 1e-4f, "no sideways jump");
                    Assert.That(c.Car.SpeedMs, Is.InRange(0f, s.MaxPatrolSpeedMs + 1e-4f));
                    Assert.That(c.Car.LaneFloat, Is.InRange(-0.05f, 2.05f));
                    prevDist = c.Car.DistanceAlong; prevSpeed = c.Car.SpeedMs; prevLane = c.Car.LaneFloat;
                }
            }
        }
    }
}
