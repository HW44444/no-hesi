using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Traffic;
using NUnit.Framework;

namespace NoHesi.Tests.Traffic
{
    public class TrafficBrainTests
    {
        const float Dt = 0.01f;
        static readonly TrafficBrainSettings Defaults = new TrafficBrainSettings();

        static TrafficBrain Sedan(int seed, float cruise, int lane, int lanes) => new TrafficBrain(Defaults, VehicleCatalog.Get(VehicleArchetypeId.Sedan), seed, cruise, lane, lanes);

        // ------------------------------------------------------------------ IDM

        [Test]
        public void IdmFreeRoadApproachesDesiredSpeedMonotonically()
        {
            float v = 10f, prev = v;
            for (int i = 0; i < 6000; i++)
            {
                float a = IdmModel.Acceleration(v, 35f, float.PositiveInfinity, 0f, 2.6f, 2.5f, 2f, 2f);
                v += a * Dt;
                Assert.GreaterOrEqual(v, prev - 1e-6f);
                Assert.LessOrEqual(v, 35f + 1e-3f);
                prev = v;
            }
            Assert.AreEqual(35f, v, 0.35f);
            Assert.Less(IdmModel.Acceleration(40f, 35f, float.PositiveInfinity, 0f, 2.6f, 2.5f, 2f, 2f), 0f, "faster than desired → decelerate");
            Assert.AreEqual(2.6f, IdmModel.Acceleration(0f, 35f, float.PositiveInfinity, 0f, 2.6f, 2.5f, 2f, 2f), 1e-5f, "full acceleration from rest");
        }

        [Test]
        public void IdmEquilibriumGapMatchesClosedForm()
        {
            // Leader at 25 m/s, desired 60 m/s so the free term barely matters: gap → (s0 + vT)/sqrt(1 - (25/60)^4)
            float v = 25f, gap = 80f;
            for (int i = 0; i < 20000; i++)
            {
                float a = IdmModel.Acceleration(v, 60f, gap, v - 25f, 2.6f, 2.5f, 2f, 2f);
                v += a * Dt;
                gap += (25f - v) * Dt;
            }
            float expected = IdmModel.EquilibriumGap(25f, 60f, 2f, 2f);
            Assert.AreEqual(expected, gap, expected * 0.03f);
            Assert.AreEqual(2f + 25f * 2f, expected, 4f, "close to s0 + vT when v0 ≫ v");
            Assert.AreEqual(25f, v, 0.1f);
        }

        // ------------------------------------------------------------------ following

        [Test]
        public void FollowKeepsSafeGapBehindSlowerLeaderFor60Seconds()
        {
            var sim = new TrafficSimHarness { LanesBefore = 1, LanesAfter = 1 };
            var leader = sim.Add(VehicleArchetypeId.Sedan, 100f, 0, 20f, 1);
            leader.HoldSpeed = true;
            var follower = sim.Add(VehicleArchetypeId.Sedan, 30f, 0, 36f, 2, cruise: 36f);
            float minGap = float.PositiveInfinity;
            bool followed = false;
            for (int i = 0; i < 6000; i++)
            {
                sim.Step(Dt);
                float gap = (leader.Distance - leader.Archetype.HalfLength) - (follower.Distance + follower.Archetype.HalfLength);
                if (gap < minGap) minGap = gap;
                if (follower.Out.State == TrafficState.Follow) followed = true;
                Assert.AreEqual(0, follower.Brain.Lane, "nothing to overtake into on a one-lane road");
            }
            Assert.Greater(minGap, Defaults.JamDistanceM, "never closer than s0");
            Assert.IsTrue(followed);
            Assert.AreEqual(20f, follower.Speed, 0.3f, "matched the leader");
            float finalGap = (leader.Distance - leader.Archetype.HalfLength) - (follower.Distance + follower.Archetype.HalfLength);
            float expected = IdmModel.EquilibriumGap(20f, 36f, Defaults.JamDistanceM, follower.Archetype.FollowHeadwayS);
            Assert.AreEqual(expected, finalGap, expected * 0.1f);
            Assert.AreEqual(TrafficState.Follow, follower.Out.State);
        }

        [Test]
        public void LeaderBrakingNeverPushesHeadwayBelowHalfASecond()
        {
            var sim = new TrafficSimHarness { LanesBefore = 1, LanesAfter = 1 };
            var leader = sim.Add(VehicleArchetypeId.Sedan, 150f, 0, 30f, 1);
            leader.HoldSpeed = true;
            var follower = sim.Add(VehicleArchetypeId.Sedan, 80f, 0, 30f, 2, cruise: 33f);
            for (int i = 0; i < 3000; i++) sim.Step(Dt);   // settle
            leader.ScriptedAccel = -2.5f;
            float minHeadway = float.PositiveInfinity;
            for (int i = 0; i < 2000; i++)
            {
                sim.Step(Dt);
                if (leader.Speed <= 5f) leader.ScriptedAccel = 0f;
                float gap = (leader.Distance - leader.Archetype.HalfLength) - (follower.Distance + follower.Archetype.HalfLength);
                Assert.Greater(gap, 0f, "no collision");
                if (follower.Speed > 1f) minHeadway = MathUtil.Min(minHeadway, gap / follower.Speed);
            }
            Assert.Greater(minHeadway, 0.5f);
            Assert.IsTrue(follower.Out.BrakeLights || follower.Out.Acceleration > -0.6f);
        }

        [Test]
        public void BrakeLightsReflectDeceleration()
        {
            var b = Sedan(1, 30f, 0, 2);
            var inp = BrainInputs.FreeRoad(30f, 2);
            inp.GapAhead = 6f; inp.LeaderSpeed = 10f;
            var o = b.Step(in inp, Dt);
            Assert.Less(o.Acceleration, -2f);
            Assert.IsTrue(o.BrakeLights);
            inp.GapAhead = float.PositiveInfinity;
            inp.Speed = 20f;
            o = b.Step(in inp, Dt);
            Assert.Greater(o.Acceleration, 0f);
            Assert.IsFalse(o.BrakeLights);
        }

        // ------------------------------------------------------------------ lane changes

        [Test]
        public void LaneChangeSignalsAtLeast1Point2SecondsBeforeMovingAndFinishesInTheTargetLane()
        {
            var b = Sedan(5, 30f, 1, 3);
            var inp = BrainInputs.FreeRoad(30f, 3);
            inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty;
            Assert.IsTrue(b.RequestLaneChange(0));
            float signalStart = -1f, moveStart = -1f, done = -1f, t = 0f, prevBlend = 0f;
            for (int i = 0; i < 1000; i++, t += Dt)
            {
                var o = b.Step(in inp, Dt);
                if (signalStart < 0f && o.Signal == TrafficSignal.Left) signalStart = t;
                if (moveStart < 0f && o.LateralBlend > 0f) moveStart = t;
                if (o.LateralBlend > 0f) Assert.AreEqual(TrafficSignal.Left, o.Signal, "signal stays on while moving");
                if (done < 0f && b.Lane == 0 && o.LateralBlend == 0f && !b.IsChangingLane) { done = t; break; }
                Assert.GreaterOrEqual(o.LateralBlend, prevBlend - 1e-6f, "blend is monotonic");
                prevBlend = o.LateralBlend;
            }
            Assert.AreEqual(0f, signalStart, 0.011f, "signal starts immediately");
            Assert.GreaterOrEqual(moveStart - signalStart, 1.2f - 0.011f);
            Assert.LessOrEqual(moveStart - signalStart, 1.2f + 0.03f);
            Assert.Greater(done, 0f, "finished");
            Assert.AreEqual(1.2f + b.Archetype.LaneChangeDurationS, done, 0.05f);
            Assert.AreEqual(TrafficSignal.None, b.Last.Signal);
            Assert.AreEqual(0, b.Last.Lane);
            Assert.AreEqual(0, b.Last.TargetLane);
        }

        [Test]
        public void LaneChangeEaseCurveIsSmoothAndEndsAtOne()
        {
            var b = Sedan(5, 30f, 1, 3);
            var inp = BrainInputs.FreeRoad(30f, 3);
            inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty;
            b.RequestLaneChange(2);
            var blends = new List<float>();
            for (int i = 0; i < 400; i++)
            {
                var o = b.Step(in inp, Dt);
                if (o.IsMovingLaterally) blends.Add(o.LateralBlend);
                if (!b.IsChangingLane && blends.Count > 0) break;
            }
            Assert.Greater(blends.Count, 200);
            Assert.Less(blends[0], 0.01f, "starts from zero");
            Assert.Greater(blends[blends.Count - 1], 0.98f, "ends at one");
            // The eased curve is slow at both ends and fastest in the middle.
            float early = blends[20] - blends[10], mid = blends[blends.Count / 2 + 5] - blends[blends.Count / 2 - 5], late = blends[blends.Count - 10] - blends[blends.Count - 20];
            Assert.Greater(mid, early * 2f);
            Assert.Greater(mid, late * 2f);
        }

        [Test]
        public void LaneChangeAbortsWhenTheGapClosesWhileSignalling()
        {
            var b = Sedan(5, 30f, 1, 3);
            var inp = BrainInputs.FreeRoad(30f, 3);
            inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty;
            Assert.IsTrue(b.RequestLaneChange(0));
            for (int i = 0; i < 50; i++) b.Step(in inp, Dt);
            Assert.IsTrue(b.IsSignalling);
            Assert.AreEqual(TrafficSignal.Left, b.Last.Signal);
            // A fast car appears 5 m behind in the target lane.
            inp.Left = LaneGaps.Of(float.PositiveInfinity, 0f, 5f, 40f);
            var o = b.Step(in inp, Dt);
            Assert.IsFalse(b.IsChangingLane, "aborted");
            Assert.AreEqual(TrafficSignal.None, o.Signal);
            Assert.AreEqual(0f, o.LateralBlend);
            Assert.AreEqual(1, b.Lane);
            Assert.AreEqual(1, b.TargetLane);
            for (int i = 0; i < 300; i++) o = b.Step(in inp, Dt);
            Assert.AreEqual(0f, o.LateralBlend, "never moved");
        }

        [Test]
        public void LaneChangeAbortsEarlyInTheMoveButCommitsPastHalfway()
        {
            var b = Sedan(5, 30f, 1, 3);
            var inp = BrainInputs.FreeRoad(30f, 3);
            inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty;
            b.RequestLaneChange(0);
            for (int i = 0; i < 140; i++) b.Step(in inp, Dt);   // 1.2 s signal + 0.2 s moving
            Assert.IsTrue(b.IsMovingLaterally);
            Assert.Greater(b.RawBlend, 0f);
            inp.Left = LaneGaps.Of(0.5f, 30f, float.PositiveInfinity, 0f);   // someone right in front in the target lane
            float peak = b.RawBlend;
            for (int i = 0; i < 100; i++) { b.Step(in inp, Dt); peak = MathUtil.Max(peak, b.RawBlend); }
            Assert.IsFalse(b.IsChangingLane, "returned to the original lane");
            Assert.AreEqual(1, b.Lane);
            Assert.Less(peak, 0.2f);

            // Past the abort point the change commits even if the gap closes.
            b = Sedan(6, 30f, 1, 3);
            inp.Left = LaneGaps.Empty;
            b.RequestLaneChange(0);
            for (int i = 0; i < 120 + 150; i++) b.Step(in inp, Dt);
            Assert.Greater(b.RawBlend, Defaults.AbortBlendMax);
            inp.Left = LaneGaps.Of(0.5f, 30f, float.PositiveInfinity, 0f);
            for (int i = 0; i < 200; i++) b.Step(in inp, Dt);
            Assert.AreEqual(0, b.Lane);
        }

        [Test]
        public void ForcedLaneChangeIgnoresGaps()
        {
            var b = Sedan(5, 30f, 0, 2);
            var inp = BrainInputs.FreeRoad(30f, 2);
            inp.Right = LaneGaps.Of(3f, 30f, 3f, 30f);
            Assert.IsTrue(b.RequestLaneChange(1, force: true));
            for (int i = 0; i < 400; i++) b.Step(in inp, Dt);
            Assert.AreEqual(1, b.Lane);
            Assert.IsFalse(b.RequestLaneChange(1), "already there");
            Assert.IsFalse(b.RequestLaneChange(5), "no such lane");
        }

        [Test]
        public void AggressivenessIncreasesLaneChangesWithDifficulty()
        {
            Assert.Less(MeanTimeToFirstChange(1f), MeanTimeToFirstChange(0f) * 0.8f);
            Assert.Greater(ChangeShare(1f, 4f), ChangeShare(0f, 4f) + 0.15f);
        }

        /// <summary>Held up by a slow leader with a free left lane: seconds until the brain starts a change, averaged over seeds.</summary>
        static float MeanTimeToFirstChange(float difficulty)
        {
            float total = 0f; int n = 300;
            for (int seed = 0; seed < n; seed++)
            {
                var b = Sedan(seed, 33f, 1, 3);
                var inp = BrainInputs.FreeRoad(28f, 3);
                inp.GapAhead = 25f; inp.LeaderSpeed = 22f; inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty; inp.Difficulty01 = difficulty;
                float t = 0f;
                while (t < 60f && !b.IsChangingLane) { b.Step(in inp, Dt); t += Dt; }
                total += t;
            }
            return total / n;
        }

        static float ChangeShare(float difficulty, float window)
        {
            int changed = 0, n = 300;
            for (int seed = 0; seed < n; seed++)
            {
                var b = Sedan(seed, 33f, 1, 3);
                var inp = BrainInputs.FreeRoad(28f, 3);
                inp.GapAhead = 25f; inp.LeaderSpeed = 22f; inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty; inp.Difficulty01 = difficulty;
                float t = 0f;
                while (t < window && !b.IsChangingLane) { b.Step(in inp, Dt); t += Dt; }
                if (b.IsChangingLane) changed++;
            }
            return changed / (float)n;
        }

        [Test]
        public void HigherDifficultyShortensTheFollowingGap()
        {
            float g0 = SettledGap(0f), g1 = SettledGap(1f);
            Assert.Less(g1, g0 * 0.75f);
        }

        static float SettledGap(float difficulty)
        {
            var sim = new TrafficSimHarness { Difficulty = difficulty, LanesBefore = 1, LanesAfter = 1 };
            var leader = sim.Add(VehicleArchetypeId.Sedan, 100f, 0, 25f, 1);
            leader.HoldSpeed = true;
            var follower = sim.Add(VehicleArchetypeId.Sedan, 40f, 0, 25f, 2, cruise: 40f);
            for (int i = 0; i < 8000; i++) sim.Step(Dt);
            return (leader.Distance - leader.Archetype.HalfLength) - (follower.Distance + follower.Archetype.HalfLength);
        }

        [Test]
        public void SemiNeverChangesLaneVoluntarilyOnTwoLanes()
        {
            var b = new TrafficBrain(Defaults, VehicleCatalog.Get(VehicleArchetypeId.SemiTruck), 3, 25f, 1, 2);
            var inp = BrainInputs.FreeRoad(20f, 2);
            inp.GapAhead = 20f; inp.LeaderSpeed = 15f; inp.Left = LaneGaps.Empty; inp.Difficulty01 = 1f;
            for (int i = 0; i < 6000; i++) { b.Step(in inp, Dt); Assert.IsFalse(b.IsChangingLane); }
        }

        [Test]
        public void SportsCarDriftsBackToTheLeftLaneWhenFree()
        {
            int returned = 0;
            for (int seed = 0; seed < 50; seed++)
            {
                var b = new TrafficBrain(Defaults, VehicleCatalog.Get(VehicleArchetypeId.SportsCar), seed, 40f, 2, 3);
                var inp = BrainInputs.FreeRoad(40f, 3);
                inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Missing;
                for (int i = 0; i < 3000 && b.Lane == 2; i++)
                {
                    b.Step(in inp, Dt);
                    inp.Left = b.Lane > 0 ? LaneGaps.Empty : LaneGaps.Missing;
                    inp.Right = b.Lane < 2 ? LaneGaps.Empty : LaneGaps.Missing;
                }
                if (b.Lane < 2) returned++;
            }
            Assert.Greater(returned, 40);
        }

        // ------------------------------------------------------------------ merging

        [Test]
        public void MergesBeforeA3To2LaneDropWithOtherTraffic()
        {
            var sim = new TrafficSimHarness { LanesBefore = 3, LanesAfter = 2, DropTaperStart = 420f, DropMidpoint = 450f, DropOnLeft = false, Difficulty = 0.3f };
            var droppers = new List<TrafficSimHarness.Vehicle>();
            for (int i = 0; i < 8; i++) droppers.Add(sim.Add(VehicleArchetypeId.Sedan, 20f + i * 40f, 2, 25f, 100 + i, cruise: 25f));
            for (int i = 0; i < 5; i++) sim.Add(VehicleArchetypeId.CompactCar, 10f + i * 55f, 1, 28f, 200 + i, cruise: 28f);
            for (int i = 0; i < 3; i++) sim.Add(VehicleArchetypeId.SportsCar, 40f + i * 80f, 0, 34f, 300 + i, cruise: 34f);

            float minGapEver = float.PositiveInfinity;
            var signalled = new HashSet<int>();
            for (int step = 0; step < 4000; step++)
            {
                sim.Step(Dt);
                foreach (var v in droppers)
                {
                    if (v.Out.State == TrafficState.Merging && v.Out.Signal == TrafficSignal.Left) signalled.Add(v.Id);
                    if (v.Distance >= 420f)
                    {
                        Assert.LessOrEqual(v.Brain.Lane, 1, $"vehicle {v.Id} still in the closing lane at the taper start (t={sim.Time:F1})");
                        Assert.LessOrEqual(v.Brain.TargetLane, 1, $"vehicle {v.Id} heading into the closing lane at the taper");
                        Assert.AreNotEqual(TrafficState.Merging, v.Out.State, $"vehicle {v.Id} still merging at the taper");
                    }
                }
                float g = sim.MinSameLaneGap(out int a, out int b);
                if (g < minGapEver) minGapEver = g;
                Assert.Greater(g, 0.5f, $"overlap between {a} and {b} at t={sim.Time:F1}");
            }
            foreach (var v in droppers) Assert.Greater(v.Distance, 450f, "everyone passed the drop");
            Assert.AreEqual(droppers.Count, signalled.Count, "every merger signalled left");
            Assert.Greater(minGapEver, 1.0f);
            // After the drop everybody sits in lanes 0..1 with sane headways.
            foreach (var v in sim.Vehicles) Assert.That(v.Brain.Lane, Is.InRange(0, 1));
            Assert.Greater(sim.MinSameLaneGap(out _, out _), 2f);
        }

        [Test]
        public void LeftSideDropShiftsIndicesAndMergesRight()
        {
            var sim = new TrafficSimHarness { LanesBefore = 3, LanesAfter = 2, DropTaperStart = 420f, DropMidpoint = 450f, DropOnLeft = true };
            var mergers = new List<TrafficSimHarness.Vehicle>();
            for (int i = 0; i < 4; i++) mergers.Add(sim.Add(VehicleArchetypeId.Sedan, 50f + i * 40f, 0, 28f, 10 + i));
            var mid = sim.Add(VehicleArchetypeId.SUV, 120f, 1, 26f, 20);
            var right = sim.Add(VehicleArchetypeId.SemiTruck, 100f, 2, 23f, 30);
            bool sawRightSignal = false;
            for (int step = 0; step < 3500; step++)
            {
                sim.Step(Dt);
                foreach (var m in mergers)
                {
                    if (m.Out.Signal == TrafficSignal.Right) sawRightSignal = true;
                    if (m.Distance >= 420f && m.Distance < 450f) Assert.GreaterOrEqual(m.Brain.Lane, 1, "out of the closing left lane before the taper");
                }
                Assert.Greater(sim.MinSameLaneGap(out _, out _), 0.5f);
            }
            Assert.IsTrue(sawRightSignal);
            foreach (var m in mergers) Assert.That(m.Brain.Lane, Is.InRange(0, 1));
            Assert.That(mid.Brain.Lane, Is.InRange(0, 1));
            Assert.AreEqual(1, right.Brain.Lane, "the right lane kept its position but its index shifted");
        }

        [Test]
        public void MergerSlowsDownWhenNobodyLetsItIn()
        {
            // Surviving lane packed bumper to bumper at 25 m/s: the merger must slow (down to 50 %) and still get in by force at the taper.
            var sim = new TrafficSimHarness { LanesBefore = 2, LanesAfter = 1, DropTaperStart = 300f, DropMidpoint = 330f, DropOnLeft = false };
            var merger = sim.Add(VehicleArchetypeId.Sedan, 100f, 1, 25f, 1, cruise: 25f);
            for (int i = 0; i < 40; i++) { var v = sim.Add(VehicleArchetypeId.CompactCar, -200f + i * 12f, 0, 25f, 50 + i, cruise: 25f); v.HoldSpeed = true; }
            float minSpeed = float.PositiveInfinity;
            for (int step = 0; step < 3000 && merger.Distance < 330f; step++)
            {
                sim.Step(Dt);
                minSpeed = MathUtil.Min(minSpeed, merger.Speed);
            }
            Assert.Less(minSpeed, 25f * 0.7f, "slowed down looking for a gap");
            Assert.AreEqual(0, merger.Brain.Lane, "forced in at the taper");
        }

        [Test]
        public void ShiftLanesClampsAndCompletesPendingChanges()
        {
            var b = Sedan(1, 30f, 2, 3);
            b.ShiftLanes(0, 2);
            Assert.AreEqual(1, b.Lane);
            Assert.AreEqual(2, b.LaneCount);
            b = Sedan(1, 30f, 1, 3);
            b.ShiftLanes(-1, 2);
            Assert.AreEqual(0, b.Lane);
            b = Sedan(1, 30f, 0, 2);
            b.ShiftLanes(1, 3);
            Assert.AreEqual(1, b.Lane);
            var inp = BrainInputs.FreeRoad(30f, 3); inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty;
            b.RequestLaneChange(2);
            for (int i = 0; i < 150; i++) b.Step(in inp, Dt);
            Assert.IsTrue(b.IsMovingLaterally);
            b.ShiftLanes(0, 2);
            Assert.IsFalse(b.IsChangingLane, "target collapsed onto the current lane → change completes");
            Assert.AreEqual(1, b.Lane);
        }

        // ------------------------------------------------------------------ mistakes

        [Test]
        public void MistakesOccurAtTheConfiguredRateAndNeverOverlap()
        {
            // Compact (scale 1.0) at difficulty 1: 0.5 per minute, minus the time spent in mistakes and cooldowns.
            int vehicles = 150; float minutes = 10f;
            int total = 0;
            for (int seed = 0; seed < vehicles; seed++)
            {
                var b = new TrafficBrain(Defaults, VehicleCatalog.Get(VehicleArchetypeId.CompactCar), 1000 + seed, 30f, 1, 3);
                var inp = BrainInputs.FreeRoad(30f, 3);
                inp.GapAhead = 40f; inp.LeaderSpeed = 30f; inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty; inp.Difficulty01 = 1f;
                var prev = MistakeKind.None;
                int steps = (int)(minutes * 60f / Dt);
                for (int i = 0; i < steps; i++)
                {
                    var o = b.Step(in inp, Dt);
                    if (b.MistakeStartedThisStep) Assert.AreEqual(MistakeKind.None, prev, "a mistake started while another was active");
                    if (o.Mistake != MistakeKind.None) Assert.AreEqual(TrafficState.Mistake, o.State);
                    prev = o.Mistake;
                }
                total += b.MistakeCount;
            }
            float expected = vehicles * minutes * 0.5f;
            Assert.AreEqual(expected, total, expected * 0.15f, "within 15 % of the design rate at difficulty 1");

            int low = 0;
            for (int seed = 0; seed < vehicles; seed++)
            {
                var b = new TrafficBrain(Defaults, VehicleCatalog.Get(VehicleArchetypeId.CompactCar), 5000 + seed, 30f, 1, 3);
                var inp = BrainInputs.FreeRoad(30f, 3); inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty; inp.Difficulty01 = 0f;
                int steps = (int)(minutes * 60f / Dt);
                for (int i = 0; i < steps; i++) b.Step(in inp, Dt);
                low += b.MistakeCount;
            }
            float expectedLow = vehicles * minutes * 0.05f;
            Assert.AreEqual(expectedLow, low, expectedLow * 0.4f + 5f, "0.05 per minute at difficulty 0");
            Assert.Less(low, total / 5);
        }

        [Test]
        public void EveryMistakeKindAppearsAndRecovers()
        {
            var seen = new HashSet<MistakeKind>();
            float maxDrift = 0f; bool brakeChecked = false; bool slowed = false;
            for (int seed = 0; seed < 60; seed++)
            {
                var b = new TrafficBrain(Defaults, VehicleCatalog.Get(VehicleArchetypeId.SportsCar), 77 + seed, 30f, 1, 3);
                var inp = BrainInputs.FreeRoad(30f, 3);
                inp.GapAhead = 30f; inp.LeaderSpeed = 30f; inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty; inp.Difficulty01 = 1f;
                for (int i = 0; i < 30000; i++)
                {
                    var o = b.Step(in inp, Dt);
                    if (o.Mistake != MistakeKind.None) seen.Add(o.Mistake);
                    maxDrift = MathUtil.Max(maxDrift, MathUtil.Abs(o.LateralDriftM));
                    if (o.Mistake == MistakeKind.BrakeCheck) { brakeChecked = true; Assert.LessOrEqual(o.Acceleration, -Defaults.BrakeCheckDecelMs2 + 1e-4f); }
                    if (o.Mistake == MistakeKind.SuddenSlow && i > 100) slowed = true;
                    if (o.Mistake == MistakeKind.Unsignalled) Assert.AreEqual(TrafficSignal.None, o.Signal, "unsignalled change shows no signal");
                    // Keep the inputs consistent with the brain's lane so neighbours exist.
                    inp.Left = b.Lane > 0 ? LaneGaps.Empty : LaneGaps.Missing;
                    inp.Right = b.Lane < 2 ? LaneGaps.Empty : LaneGaps.Missing;
                }
                Assert.AreEqual(MistakeKind.None, b.ActiveMistake, "no mistake lasts for ever");
                Assert.AreEqual(0f, b.Last.LateralDriftM, 1e-5f);
            }
            foreach (MistakeKind k in System.Enum.GetValues(typeof(MistakeKind)))
                if (k != MistakeKind.None) Assert.IsTrue(seen.Contains(k), k + " never occurred");
            Assert.AreEqual(0.5f * 3.6f, maxDrift, 0.02f, "drift peaks at half a lane");
            Assert.IsTrue(brakeChecked); Assert.IsTrue(slowed);
        }

        [Test]
        public void DriftMistakeRampsOutAndBackWithinItsDuration()
        {
            var settings = new TrafficBrainSettings { MistakeRateAtMin = 100000f, MistakeRateAtMax = 100000f };
            // Force a drift: keep rolling seeds until the first mistake is a drift.
            for (int seed = 0; seed < 200; seed++)
            {
                var b = new TrafficBrain(settings, VehicleCatalog.Get(VehicleArchetypeId.Sedan), seed, 30f, 1, 3);
                var inp = BrainInputs.FreeRoad(30f, 3); inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty;
                var o = b.Step(in inp, Dt);
                if (o.Mistake != MistakeKind.Drift) continue;
                float peak = 0f; int steps = 0;
                while (b.ActiveMistake == MistakeKind.Drift && steps < 1000)
                {
                    o = b.Step(in inp, Dt);
                    peak = MathUtil.Max(peak, MathUtil.Abs(o.LateralDriftM));
                    steps++;
                }
                Assert.AreEqual((settings.DriftRampS * 2f + settings.DriftHoldS) / Dt, steps, 2f);
                Assert.AreEqual(settings.DriftLaneFraction * 3.6f, peak, 0.01f);
                Assert.AreEqual(0f, MathUtil.Abs(b.Last.LateralDriftM), 1e-4f);
                return;
            }
            Assert.Fail("no drift mistake in 200 seeds");
        }

        // ------------------------------------------------------------------ startle, Brake state, lane splitting (design §9.3 / §9.1)

        [Test]
        public void StartleIsA30PercentChanceOfA0Point2SecondBrakeTap()
        {
            int startled = 0, seeds = 400;
            for (int seed = 0; seed < seeds; seed++)
            {
                var b = Sedan(seed, 30f, 1, 3);
                var inp = BrainInputs.FreeRoad(30f, 3);
                b.Step(in inp, Dt);
                Assert.IsFalse(b.Last.Startled);
                if (!b.Startle()) { Assert.IsFalse(b.Startle(), "one roll per pass: the cooldown swallows the repeats"); continue; }
                startled++;
                float tapTime = 0f;
                bool everBrake = false;
                for (int i = 0; i < 100; i++)
                {
                    var o = b.Step(in inp, Dt);
                    if (o.Startled)
                    {
                        tapTime += Dt;
                        Assert.LessOrEqual(o.Acceleration, -Defaults.StartleDecelMs2 + 1e-4f, "−3 m/s² during the tap");
                        Assert.IsTrue(o.BrakeLights);
                        Assert.AreEqual(TrafficState.Brake, o.State);
                        everBrake = true;
                    }
                }
                Assert.IsTrue(everBrake);
                Assert.AreEqual(Defaults.StartleBrakeS, tapTime, 0.015f, "a 0.2 s tap");
                Assert.Greater(b.Last.Acceleration, -Defaults.StartleDecelMs2 + 0.5f, "back to free-road driving after the tap");
                Assert.AreNotEqual(TrafficState.Brake, b.Last.State);
                Assert.IsFalse(b.Startle(), "still on cooldown");
            }
            Assert.AreEqual(seeds * Defaults.StartleChance, startled, seeds * 0.07f, "about 30 % of the drivers startle");
        }

        [Test]
        public void StartleCooldownExpiresAndAllowsTheNextPass()
        {
            var b = Sedan(7, 30f, 1, 3);
            var inp = BrainInputs.FreeRoad(30f, 3);
            b.Startle();
            int steps = (int)((Defaults.StartleCooldownS + 0.1f) / Dt);
            for (int i = 0; i < steps; i++) b.Step(in inp, Dt);
            int rolls = 0;
            for (int pass = 0; pass < 50; pass++)
            {
                if (b.Startle()) rolls++;
                for (int i = 0; i < steps; i++) b.Step(in inp, Dt);
            }
            Assert.Greater(rolls, 5, "later passes roll again");
            Assert.Less(rolls, 30);
        }

        [Test]
        public void BrakeStateForAStoppedObstacleAhead()
        {
            // A stopped leader (crash debris, a stalled car) ahead: the driver brakes hard and reports Brake, then
            // Follow/Cruise once the obstacle is passed. A slow but moving leader is ordinary following.
            var b = Sedan(3, 30f, 1, 3);
            var inp = BrainInputs.FreeRoad(30f, 3);
            inp.GapAhead = 25f; inp.LeaderSpeed = 0f;
            var o = b.Step(in inp, Dt);
            Assert.AreEqual(TrafficState.Brake, o.State);
            Assert.Less(o.Acceleration, -2f);
            Assert.IsTrue(o.BrakeLights);
            inp.GapAhead = 25f; inp.LeaderSpeed = 12f;
            o = b.Step(in inp, Dt);
            Assert.AreNotEqual(TrafficState.Brake, o.State, "a moving leader is followed, not an obstacle");
            inp.GapAhead = float.PositiveInfinity;
            for (int i = 0; i < 200; i++) o = b.Step(in inp, Dt);
            Assert.AreEqual(TrafficState.Cruise, o.State);
            // Nearly stopped ourselves behind the obstacle: no longer "braking", just waiting.
            inp.GapAhead = 3f; inp.LeaderSpeed = 0f; inp.Speed = 0.5f;
            o = b.Step(in inp, Dt);
            Assert.AreNotEqual(TrafficState.Brake, o.State);
        }

        [Test]
        public void MotorcycleLaneSplitsOccasionallyWhenHeldUp_CarsNever()
        {
            // Held up behind a slower leader with no overtaking gap: the motorcycle sometimes rides the lane line.
            var moto = new TrafficBrain(Defaults, VehicleCatalog.Get(VehicleArchetypeId.Motorcycle), 21, 35f, 1, 3);
            var inp = BrainInputs.FreeRoad(20f, 3);
            inp.GapAhead = 12f; inp.LeaderSpeed = 20f;
            inp.Left = LaneGaps.Of(3f, 20f, 3f, 20f);   // no room to change lanes on either side
            inp.Right = LaneGaps.Of(3f, 20f, 3f, 20f);
            float maxOffset = 0f; bool everSplit = false; int splitSteps = 0;
            for (int i = 0; i < 12000; i++)
            {
                var o = moto.Step(in inp, Dt);
                Assert.AreEqual(1, o.Lane, "the split is an offset, not a lane change");
                Assert.AreEqual(0, o.DriftDirection, "a splitting bike stays registered in its own lane");
                if (o.LaneSplitting) { everSplit = true; splitSteps++; }
                maxOffset = System.Math.Max(maxOffset, System.Math.Abs(o.LateralDriftM));
                Assert.LessOrEqual(System.Math.Abs(o.LateralDriftM), inp.LaneWidthM * Defaults.LaneSplitLaneFraction + 1e-4f);
            }
            Assert.IsTrue(everSplit, "the motorcycle lane-splits at least once in two minutes");
            Assert.Greater(moto.LaneSplitCount, 1, "occasionally, i.e. more than once");
            Assert.AreEqual(inp.LaneWidthM * Defaults.LaneSplitLaneFraction, maxOffset, 0.05f, "it reaches the lane line");
            Assert.Less(splitSteps, 12000, "and comes back");
            // A split ends when the road clears: the offset ramps back to zero.
            inp.GapAhead = float.PositiveInfinity;
            for (int i = 0; i < 500; i++) moto.Step(in inp, Dt);
            Assert.AreEqual(0f, moto.Last.LateralDriftM, 1e-4f);
            Assert.IsFalse(moto.Last.LaneSplitting);

            var sedan = Sedan(21, 35f, 1, 3);
            inp.GapAhead = 12f;
            for (int i = 0; i < 12000; i++)
            {
                var o = sedan.Step(in inp, Dt);
                Assert.IsFalse(o.LaneSplitting);
                if (o.Mistake != MistakeKind.Drift) Assert.AreEqual(0f, o.LateralDriftM, 1e-6f, "cars never ride the line");
            }
        }

        [Test]
        public void SameSeedIsDeterministic()
        {
            var a = Sedan(99, 30f, 1, 3);
            var b = Sedan(99, 30f, 1, 3);
            var inp = BrainInputs.FreeRoad(30f, 3);
            inp.GapAhead = 20f; inp.LeaderSpeed = 20f; inp.Left = LaneGaps.Empty; inp.Right = LaneGaps.Empty; inp.Difficulty01 = 1f;
            for (int i = 0; i < 20000; i++)
            {
                var oa = a.Step(in inp, Dt); var ob = b.Step(in inp, Dt);
                Assert.AreEqual(oa.Acceleration, ob.Acceleration);
                Assert.AreEqual(oa.LateralBlend, ob.LateralBlend);
                Assert.AreEqual(oa.Signal, ob.Signal);
                Assert.AreEqual(oa.Mistake, ob.Mistake);
            }
        }

        [Test]
        public void StableOverTenMinutesOfMixedTraffic()
        {
            var sim = new TrafficSimHarness { LanesBefore = 3, LanesAfter = 3, Difficulty = 0.8f };
            var rng = new TrafficRng(2024);
            for (int i = 0; i < 24; i++)
            {
                var id = (VehicleArchetypeId)rng.RangeInt(0, VehicleCatalog.Count);
                var a = VehicleCatalog.Get(id);
                sim.Add(id, i * 45f, rng.RangeInt(0, 3), a.CruiseSpeedMeanMs, 500 + i, cruise: a.CruiseSpeedMeanMs * rng.Range(0.9f, 1.1f));
            }
            for (int step = 0; step < 60000; step++)
            {
                sim.Step(Dt);
                if (step % 100 == 0)
                {
                    foreach (var v in sim.Vehicles)
                    {
                        Assert.IsFalse(float.IsNaN(v.Speed) || float.IsNaN(v.Out.Acceleration) || float.IsNaN(v.Out.LateralBlend));
                        Assert.That(v.Brain.Lane, Is.InRange(0, 2));
                        Assert.That(v.Out.LateralBlend, Is.InRange(0f, 1f));
                        Assert.LessOrEqual(v.Speed, v.Archetype.CruiseSpeedMaxMs * 1.2f + 1f);
                    }
                    Assert.Greater(sim.MinSameLaneGap(out int a, out int b), 0f, $"collision between {a} and {b} at t={sim.Time:F0}");
                }
            }
        }
    }
}
