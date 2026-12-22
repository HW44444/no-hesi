using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Police;
using NoHesi.Core.Traffic;
using NoHesi.Tests.Traffic;
using NUnit.Framework;

namespace NoHesi.Tests.Scenes
{
    /// <summary>
    /// The Core scenarios of design.md §16.1 that are not already present under their table name (4–14), each under
    /// exactly that name so the table maps one to one onto test results and <c>test.sh --filter Name~...</c> finds them.
    /// Scenarios 1–3 live in Wheelie/BalancePointModelTests, 15 in Progression/SaveSerializerTests and 16 is the
    /// PlayMode test Bike_RidesUprightAndWheeliesInScene. Every test uses the Core defaults the game ships with; the
    /// area fixtures (LeanModelTests, TireModelTests, RainModelTests, TrafficBrainTests, ProximityRulesTests,
    /// RunRulesTests, ThreatModelTests, EconomyTests, UpgradeCatalogTests) cover the same models in more depth.
    /// </summary>
    public class RequiredScenarioTests
    {
        const float Dt = 0.01f;   // the game's physics step (100 Hz)

        static BikeSpec ReferenceBike() => BikeCatalog.Get(BikeCatalog.Raiton1000R);

        // ------------------------------------------------------------------ 4

        [Test]
        public void Lean_TargetFollowsSpeedCurve()
        {
            var spec = ReferenceBike();
            var model = new LeanModel(spec);
            float max = spec.maxLeanDeg;
            float v90 = Units.KmhToMs(90f);

            Assert.AreEqual(0.25f * max, model.TargetLeanDeg(1f, 0f, 1f), 0.01f, "0.25·φ_max at 0 km/h");
            Assert.AreEqual(max, model.TargetLeanDeg(1f, v90, 1f), 0.01f, "φ_max at 90 km/h");
            Assert.AreEqual(-max, model.TargetLeanDeg(-1f, v90, 1f), 0.01f, "symmetric");

            // k(v): 0.25 at rest, 0.6 at 40 km/h, 1.0 from 90 km/h upwards.
            Assert.AreEqual(0.25f, model.FullSteerLeanFraction(0f), 1e-4f);
            Assert.AreEqual(0.6f, model.FullSteerLeanFraction(Units.KmhToMs(40f)), 1e-3f);
            for (float kmh = 90f; kmh <= 360f; kmh += 10f)
                Assert.AreEqual(1f, model.FullSteerLeanFraction(Units.KmhToMs(kmh)), 1e-6f, "k(v) stays 1.0 at " + kmh + " km/h");

            float prev = -1f;
            for (float kmh = 0f; kmh <= 90f; kmh += 1f)
            {
                float t = model.TargetLeanDeg(1f, Units.KmhToMs(kmh), 1f);
                Assert.GreaterOrEqual(t, prev - 1e-4f, "monotonic between 0 and 90 km/h (at " + kmh + ")");
                prev = t;
            }

            // Never beyond φ_max at any speed or input; above 90 km/h only the separate high-speed steering authority
            // roll-off (spec.highSpeedStabilityMs) can lower the full-steer target, it never raises it.
            for (float kmh = 0f; kmh <= 400f; kmh += 5f)
            {
                for (float s = -1f; s <= 1.0001f; s += 0.125f)
                    Assert.LessOrEqual(MathUtil.Abs(model.TargetLeanDeg(s, Units.KmhToMs(kmh), 1f)), max + 1e-3f, "never exceeds φ_max (" + kmh + " km/h, steer " + s + ")");
            }
        }

        // ------------------------------------------------------------------ 5

        /// <summary>Seconds until the lean first reaches <paramref name="thresholdDeg"/> under a constant steer input.</summary>
        static float TimeToLean(BikeSpec spec, float steer, float speedMs, float thresholdDeg, float dt)
        {
            var sim = new LeanResponseSimulator(spec, new LeanModel(spec));
            var cfg = sim.Config; cfg.Dt = dt; sim.Config = cfg;
            sim.Reset(speedMs);
            while (sim.Time < 5f)
            {
                sim.Step(steer);
                if (sim.LeanDeg >= thresholdDeg) return sim.Time;
            }
            return float.PositiveInfinity;
        }

        [Test]
        public void Lean_ResponseTimeWithinTargets()
        {
            var spec = ReferenceBike();
            var model = new LeanModel(spec);
            float v = Units.KmhToMs(100f);

            // The response time is that of a step to a 45° lean target: the smallest steer input whose target is 45°,
            // timed until the lean is within half a degree of it, at the game's 100 Hz step.
            float steer = 0f;
            for (float s = 0f; s <= 1f; s += 0.001f) { if (model.TargetLeanDeg(s, v, 1f) >= 45f) { steer = s; break; } }
            Assert.Greater(steer, 0f, "45° is reachable at 100 km/h");
            float t45 = TimeToLean(spec, steer, v, 44.5f, Dt);
            Assert.GreaterOrEqual(t45, 0.45f, "too snappy: " + t45 + " s");
            Assert.LessOrEqual(t45, 0.60f, "too slow: " + t45 + " s");

            // Handling Tier 3 (race geometry) raises the roll-rate cap, so the comparison is made where that cap is the
            // limit: a full-steer flick through 45°, at 1 ms so a 10 % difference is resolvable.
            var tier3 = UpgradeCatalog.ApplyOne(spec, UpgradeCategory.Handling, 3);
            float stockFlick = TimeToLean(spec, 1f, v, 45f, 0.001f);
            float tier3Flick = TimeToLean(tier3, 1f, v, 45f, 0.001f);
            Assert.LessOrEqual(tier3Flick, stockFlick * 0.9f + 1e-4f, "Handling Tier 3 at least 10 % faster: stock " + stockFlick + " s, tier 3 " + tier3Flick + " s");
        }

        // ------------------------------------------------------------------ 6

        [Test]
        public void Countersteer_InitialSteerOpposesInput()
        {
            var spec = ReferenceBike();

            // 100 km/h: the bars first turn away from the input, then settle a little into the turn.
            var sim = new LeanResponseSimulator(spec, new LeanModel(spec));
            sim.Reset(Units.KmhToMs(100f));
            sim.Step(1f);
            float first = sim.LastOutput.SteerAngleDeg;
            Assert.Less(first, 0f, "the initial steer angle opposes a +1 step at 100 km/h");
            while (sim.Time < 4f) sim.Step(1f);
            float steady = sim.LastOutput.SteerAngleDeg;
            Assert.Greater(steady, 0f, "the pulse decays and the steady steer angle is into the turn");
            Assert.Less(steady, 5f, "and small: at speed the bike turns by leaning");
            Assert.Greater(sim.LeanDeg, 40f, "leaned into the turn");

            // Below 30 km/h there is no countersteer flick: the steer angle follows the input from the first step.
            foreach (float kmh in new[] { 5f, 15f, 25f, 29f })
            {
                var slow = new LeanResponseSimulator(spec, new LeanModel(spec));
                slow.Reset(Units.KmhToMs(kmh));
                while (slow.Time < 1.5f)
                {
                    slow.Step(1f);
                    Assert.Greater(slow.LastOutput.SteerAngleDeg, 0f, "steer angle positive from the start at " + kmh + " km/h (t = " + slow.Time + " s)");
                }
            }
        }

        // ------------------------------------------------------------------ 7

        [Test]
        public void TyreGrip_WetnessAndLeanReduceGrip()
        {
            var spec = ReferenceBike();
            var tyre = new TireModel(spec);
            for (int i = 0; i < 1000; i++) tyre.Step(10f, 0.1f);   // warm
            float load = tyre.RearReferenceLoadN;

            // Fully wet = the tyre's wet floor (BikeSpec.tireGripWet, less the wet cooling loss), a fixed fraction of the dry peak.
            float dry = tyre.FrictionCoefficient(load, load, 0f, 0f, 1f);
            float wet = tyre.FrictionCoefficient(load, load, 0f, 1f, 1f);
            Assert.AreEqual(spec.tireGripDry, dry, 1e-4f, "μ_peak when warm, dry, upright and at the reference load");
            Assert.AreEqual(spec.tireGripWet * (1f - tyre.Config.WetCoolingLoss), wet, 1e-4f, "μ(W=1) is the wet floor");
            Assert.That(wet / dry, Is.InRange(0.55f, 0.75f), "wet floor as a fraction of μ_peak");

            float prev = float.MaxValue;
            for (float w = 0f; w <= 1.0001f; w += 0.05f)
            {
                float mu = tyre.FrictionCoefficient(load, load, 0f, w, 1f);
                Assert.LessOrEqual(mu, prev + 1e-6f, "μ non-increasing in wetness (W = " + w + ")");
                prev = mu;
            }
            prev = float.MaxValue;
            for (float lean = 45f; lean <= 80f; lean += 1f)
            {
                float mu = tyre.FrictionCoefficient(load, load, lean, 0f, 1f);
                Assert.LessOrEqual(mu, prev + 1e-6f, "μ non-increasing in lean beyond 45° (" + lean + "°)");
                prev = mu;
            }
            Assert.AreEqual(dry, tyre.FrictionCoefficient(load, load, 44f, 0f, 1f), 1e-5f, "no lean penalty up to 45°");
            Assert.Less(tyre.FrictionCoefficient(load, load, spec.maxLeanDeg, 0f, 1f), dry, "less grip at full lean");

            // Friction circle: both friction curves peak at exactly μ (so neither direction can deliver more than μ·F_z)
            // and the combined-slip measure reports any demand beyond the circle as > 1.
            foreach (float wetness in new[] { 0f, 0.5f, 1f })
            foreach (float lean in new[] { 0f, 50f, spec.maxLeanDeg })
            {
                float fx = tyre.Config.ForwardExtremumSlip, fy = tyre.Config.SidewaysExtremumSlip;
                var g = tyre.Evaluate(load, load, lean, wetness, 1f, 1f, fx, fy);
                Assert.AreEqual(g.Mu, g.Forward.ExtremumValue, 1e-6f);
                Assert.AreEqual(g.Mu, g.Sideways.ExtremumValue, 1e-6f);
                Assert.Less(g.Forward.AsymptoteValue, g.Mu, "sliding grips less than the peak");
                Assert.Less(g.Sideways.AsymptoteValue, g.Mu);
                Assert.Greater(g.CombinedSlip, 1f, "peak demand in both directions at once is outside the circle");
                Assert.AreEqual(1f, tyre.Evaluate(load, load, lean, wetness, 1f, 1f, fx, 0f).CombinedSlip, 1e-5f, "one direction alone at its peak is on the circle");
                Assert.Less(tyre.Evaluate(load, load, lean, wetness, 1f, 1f, 0.6f * fx, 0.6f * fy).CombinedSlip, 1f, "moderate combined demand stays inside");
            }
        }

        // ------------------------------------------------------------------ 8

        [Test]
        public void Rain_SpeedScalesApparentIntensityAndWetnessIntegrates()
        {
            // R_app table (§5.6): ×1.0 / 1.6 / 2.4 / 3.0 at 0 / 100 / 200 / 300 km/h; the effective intensity is R_app / 3.
            var m = new RainModel();
            float[] kmh = { 0f, 100f, 200f, 300f };
            float[] factor = { 1f, 1.6f, 2.4f, 3f };
            for (int i = 0; i < kmh.Length; i++)
            {
                Assert.AreEqual(factor[i], m.SpeedFactor.Evaluate(Units.KmhToMs(kmh[i])), 1e-3f, "factor at " + kmh[i] + " km/h");
                Assert.AreEqual(0.3f * factor[i], m.ApparentIntensity(0.3f, Units.KmhToMs(kmh[i])), 1e-3f, "R_app at " + kmh[i] + " km/h");
            }
            Assert.AreEqual(0.8f * 2.4f, m.ApparentIntensity(0.8f, Units.KmhToMs(200f)), 1e-3f, "R_app runs up to 3");
            Assert.AreEqual(0.64f, m.NormalisedIntensity(0.8f, Units.KmhToMs(200f)), 1e-3f);

            // Wetness integrates the base rain: ≥ 0.95 after 90 s at R = 1 ...
            var wetting = new RainModel { BaseRain = 1f, SpeedMs = 20f };
            wetting.Reset();
            for (int i = 0; i < 9000; i++) wetting.Step(Dt);
            Assert.GreaterOrEqual(wetting.Wetness, 0.95f);
            Assert.LessOrEqual(wetting.Wetness, 1f);

            // ... and a soaked road dries to ≤ 0.1 within 300 s inside a tunnel, whatever the weather outside.
            var drying = new RainModel { BaseRain = 1f };
            drying.Reset();
            drying.SetWetness(1f);
            drying.InTunnel = true;
            for (int i = 0; i < 30000; i++) drying.Step(Dt);
            Assert.LessOrEqual(drying.Wetness, 0.1f);
        }

        // ------------------------------------------------------------------ 9

        static float Gap(TrafficSimHarness.Vehicle leader, TrafficSimHarness.Vehicle follower)
            => (leader.Distance - leader.Archetype.HalfLength) - (follower.Distance + follower.Archetype.HalfLength);

        [Test]
        public void Traffic_FollowKeepsHeadway()
        {
            var settings = new TrafficBrainSettings();

            // Constant-speed leader: the follower settles at its time headway (plus the standstill distance s0).
            var sim = new TrafficSimHarness { LanesBefore = 1, LanesAfter = 1 };
            var leader = sim.Add(VehicleArchetypeId.Sedan, 120f, 0, 20f, 1);
            leader.HoldSpeed = true;
            var follower = sim.Add(VehicleArchetypeId.Sedan, 30f, 0, 30f, 2, cruise: 45f);
            for (int i = 0; i < 9000; i++) sim.Step(Dt);
            float headway = follower.Archetype.FollowHeadwayS;
            float settled = Gap(leader, follower);
            Assert.AreEqual(20f, follower.Speed, 0.2f, "matched the leader's speed");
            Assert.AreEqual(headway * 20f, settled - settings.JamDistanceM, 0.05f * headway * 20f, "gap beyond s0 within 5 % of t_follow · v");

            // Leader brakes at 2.5 m/s²: the time gap never drops under half a second and nobody touches.
            sim = new TrafficSimHarness { LanesBefore = 1, LanesAfter = 1 };
            leader = sim.Add(VehicleArchetypeId.Sedan, 150f, 0, 30f, 1);
            leader.HoldSpeed = true;
            follower = sim.Add(VehicleArchetypeId.Sedan, 80f, 0, 30f, 2, cruise: 33f);
            for (int i = 0; i < 3000; i++) sim.Step(Dt);
            leader.ScriptedAccel = -2.5f;
            float minHeadway = float.PositiveInfinity;
            for (int i = 0; i < 2000; i++)
            {
                sim.Step(Dt);
                if (leader.Speed <= 5f) leader.ScriptedAccel = 0f;
                float gap = Gap(leader, follower);
                Assert.Greater(gap, 0f, "no collision");
                if (follower.Speed > 1f) minHeadway = MathUtil.Min(minHeadway, gap / follower.Speed);
            }
            Assert.Greater(minHeadway, 0.5f, "headway under a 2.5 m/s² leader stop");
        }

        // ------------------------------------------------------------------ 10

        [Test]
        public void Traffic_LaneChangeSignalsBeforeMoving()
        {
            var archetype = VehicleCatalog.Get(VehicleArchetypeId.Sedan);
            var brain = new TrafficBrain(new TrafficBrainSettings(), archetype, 5, 30f, 1, 3);
            var input = BrainInputs.FreeRoad(30f, 3);
            input.Left = LaneGaps.Empty; input.Right = LaneGaps.Empty;
            Assert.IsTrue(brain.RequestLaneChange(0));
            float signalStart = -1f, moveStart = -1f, t = 0f;
            for (int i = 0; i < 1000 && moveStart < 0f; i++, t += Dt)
            {
                var o = brain.Step(in input, Dt);
                if (signalStart < 0f && o.Signal == TrafficSignal.Left) signalStart = t;
                if (o.LateralBlend > 0f) moveStart = t;
            }
            Assert.GreaterOrEqual(signalStart, 0f, "it signals");
            Assert.Greater(moveStart, 0f, "it moves");
            Assert.GreaterOrEqual(moveStart - signalStart, 1.0f, "signal at least 1.0 s before the lateral offset leaves zero");

            // The target gap closes during the signal phase: the change is abandoned without any lateral movement.
            brain = new TrafficBrain(new TrafficBrainSettings(), archetype, 5, 30f, 1, 3);
            input = BrainInputs.FreeRoad(30f, 3);
            input.Left = LaneGaps.Empty; input.Right = LaneGaps.Empty;
            Assert.IsTrue(brain.RequestLaneChange(0));
            for (int i = 0; i < 50; i++) Assert.AreEqual(0f, brain.Step(in input, Dt).LateralBlend, "still signalling");
            Assert.IsTrue(brain.IsSignalling);
            input.Left = LaneGaps.Of(float.PositiveInfinity, 0f, 5f, 40f);   // a faster car 5 m behind in the target lane
            var aborted = brain.Step(in input, Dt);
            Assert.IsFalse(brain.IsChangingLane, "aborted");
            Assert.AreEqual(TrafficSignal.None, aborted.Signal);
            for (int i = 0; i < 300; i++) Assert.AreEqual(0f, brain.Step(in input, Dt).LateralBlend, "never moved");
            Assert.AreEqual(1, brain.Lane);
        }

        // ------------------------------------------------------------------ 11

        [Test]
        public void Traffic_MergeCompletesBeforeTaperEnd()
        {
            // A 3 → 2 lane drop on the right: the closing lane tapers from 420 m to 480 m (lane count switches at 450 m).
            const float taperStart = 420f, taperMid = 450f, taperEnd = 480f;
            var sim = new TrafficSimHarness { LanesBefore = 3, LanesAfter = 2, DropTaperStart = taperStart, DropMidpoint = taperMid, DropOnLeft = false, Difficulty = 0.3f };
            // Ten vehicles in the closing lane, staggered against the neighbours in the surviving lane (zip merge).
            var closing = new List<TrafficSimHarness.Vehicle>();
            for (int i = 0; i < 10; i++) closing.Add(sim.Add(VehicleArchetypeId.Sedan, 10f + i * 40f, 2, 25f, 100 + i, cruise: 25f));
            for (int i = 0; i < 10; i++) sim.Add(VehicleArchetypeId.CompactCar, 30f + i * 40f, 1, 25f, 200 + i, cruise: 25f);

            float minHeadway = float.PositiveInfinity;
            var merged = new HashSet<int>();
            for (int step = 0; step < 6000; step++)
            {
                sim.Step(Dt);
                foreach (var v in closing)
                {
                    if (v.Brain.Lane <= 1 && !v.Brain.IsChangingLane) merged.Add(v.Id);
                    if (v.Distance >= taperEnd) Assert.IsTrue(merged.Contains(v.Id), "vehicle " + v.Id + " reached the taper end without having merged (t = " + sim.Time + " s)");
                }
                // Time headway of every pair that shares a lane: bumper gap over the follower's speed.
                for (int i = 0; i < sim.Vehicles.Count; i++)
                    for (int j = 0; j < sim.Vehicles.Count; j++)
                    {
                        if (i == j) continue;
                        var lead = sim.Vehicles[i]; var rear = sim.Vehicles[j];
                        if (lead.Distance <= rear.Distance) continue;
                        if (MathUtil.Abs(sim.LateralLanes(lead) - sim.LateralLanes(rear)) >= 0.75f) continue;
                        float gap = Gap(lead, rear);
                        Assert.Greater(gap, 0f, "overlap between " + lead.Id + " and " + rear.Id + " at t = " + sim.Time + " s");
                        if (rear.Speed > 1f) minHeadway = MathUtil.Min(minHeadway, gap / rear.Speed);
                    }
            }
            foreach (var v in closing) Assert.Greater(v.Distance, taperEnd, "vehicle " + v.Id + " passed the drop");
            Assert.AreEqual(closing.Count, merged.Count, "all ten reached the surviving lanes");
            foreach (var v in sim.Vehicles) Assert.That(v.Brain.Lane, Is.InRange(0, 1));
            Assert.GreaterOrEqual(minHeadway, 0.8f, "no two vehicles closer than 0.8 s headway");
        }

        // ------------------------------------------------------------------ 12

        [Test]
        public void NearMiss_CreditedOnlyWithoutContact()
        {
            var s = new ProximitySettings();
            float rel = Units.KmhToMs(60f);
            var tracker = new NearMissTracker(s, 8);
            int credits = 0;
            float now = 0f;

            // A pass of vehicle 1 at 0.5 m and 60 km/h relative: one credit, when the encounter ends, never again.
            for (int i = 0; i < 30; i++, now += Dt) if (tracker.Update(1, true, 0.5f, rel, false, now, out _)) credits++;
            Assert.AreEqual(0, credits, "nothing is credited while the vehicles are still alongside");
            Assert.IsTrue(tracker.Update(1, false, 3f, rel, false, now, out var info), "credited when the pass completes");
            credits++;
            for (int i = 0; i < 30; i++, now += Dt) if (tracker.Update(1, false, 3f, rel, false, now, out _)) credits++;
            Assert.AreEqual(1, credits, "exactly once");

            // Money follows §9.6: 25 · (1 + (rel − 40)/100) · proximity factor.
            float proximity = ProximityRules.NearMissProximityFactor(0.5f, s);
            Assert.AreEqual(25f * (1f + (60f - 40f) / 100f) * proximity, info.Reward, 1f);
            Assert.AreEqual(ProximityRules.NearMissReward(0.5f, rel, s), info.Reward);
            Assert.AreEqual(25, ProximityRules.NearMissReward(0.6f, Units.KmhToMs(40f), s), "base reward at 0.6 m and 40 km/h");
            Assert.AreEqual(100, ProximityRules.NearMissReward(0.15f, Units.KmhToMs(140f), s), "25 × 2 (speed) × 2 (proximity)");

            // The same pass with a collision in it pays nothing.
            for (int i = 0; i < 30; i++, now += Dt) tracker.Update(2, true, 0.5f, rel, false, now, out _);
            Assert.IsFalse(tracker.Update(2, false, 3f, rel, true, now, out _), "a collision in the last step of the encounter");
            for (int i = 0; i < 30; i++, now += Dt) tracker.Update(3, true, 0.5f, rel, i == 10, now, out _);
            Assert.IsFalse(tracker.Update(3, false, 3f, rel, false, now, out _), "contact reported during the encounter");
            Assert.IsFalse(ProximityRules.IsNearMiss(0.5f, rel, true, s));
            Assert.IsTrue(ProximityRules.IsNearMiss(0.5f, rel, false, s));
        }

        // ------------------------------------------------------------------ 13

        [Test]
        public void Police_MinimumSpeedAndThreatCurves()
        {
            var rules = new RunRules(RunRulesSettings.Design);
            Assert.AreEqual(80f, Units.MsToKmh(rules.MinimumSpeedMs(0f, 0f)), 1e-3f, "v_min(0) = v_base");
            Assert.AreEqual(128f, Units.MsToKmh(rules.MinimumSpeedMs(120f, 0f)), 1f, "within 1 km/h of 128 at 120 s");
            float prev = -1f;
            for (float t = 0f; t < 3000f; t += 0.5f)
            {
                float v = rules.MinimumSpeedMs(t, 0f);
                Assert.GreaterOrEqual(v, prev, "v_min(t) is monotonic (t = " + t + " s)");
                prev = v;
            }

            // Threat: 0 → 1 in 8 s ± 0.1 at 40 km/h under the minimum, with the shipped settings ...
            float vMin = Units.KmhToMs(120f);
            var shipped = new ThreatModel();
            float time = 0f;
            while (shipped.Threat < 1f && time < 20f) { shipped.Step(Dt, vMin - Units.KmhToMs(40f), vMin, true, time); time += Dt; }
            Assert.AreEqual(8f, time, 0.1f, "seconds to full threat at 40 km/h below v_min");

            // ... and for the deficit meter itself, 1 → 0 in 4 s once the rider is back above the minimum. (The shipped
            // settings add a slow run-time baseline of at most TimePressureMax on top, which by design never decays.)
            var meter = new ThreatModel(new ThreatSettings { TimePressureMax = 0f });
            time = 0f;
            while (meter.Threat < 1f && time < 20f) { meter.Step(Dt, vMin - Units.KmhToMs(40f), vMin, true, time); time += Dt; }
            Assert.AreEqual(8f, time, 0.1f);
            float start = time;
            while (meter.Threat > 0f && time < start + 10f) { meter.Step(Dt, vMin + 1f, vMin, true, time); time += Dt; }
            Assert.AreEqual(4f, time - start, 0.1f, "seconds to decay back to zero");
            Assert.AreEqual(0f, meter.Threat, 1e-6f);
            Assert.LessOrEqual(shipped.TimePressure(100000f), new ThreatSettings().TimePressureMax + 1e-6f, "the baseline stays a small bounded offset");
        }

        // ------------------------------------------------------------------ 14

        [Test]
        public void Economy_RunPayoutMatchesWorkedExample()
        {
            var economy = Economy.Default;

            // §12.1: 12.4 km in 5 m 10 s at 144 km/h, wheelies $676 + $210 + $95, near misses $610, lane splits $340.
            var stats = new RunStats { BikeId = BikeCatalog.Raiton1000R, EndReason = RunEndReason.Crashed, CrashCause = CrashCause.Collision };
            for (int i = 0; i < 3100; i++) stats.Advance(0.1f, 40f, 20f);
            stats.WheelieMoney = 676 + 210 + 95; stats.WheelieCount = 3;
            stats.NearMissMoney = 610; stats.NearMisses = 14;
            stats.LaneSplitMoney = 340; stats.LaneSplits = 22;
            var summary = economy.BuildSummary(stats);
            Assert.AreEqual(1364, summary.moneyDistance, 1, "100 · 12.4 · (1 + 0.5 · 0.2)");
            Assert.AreEqual(981, summary.moneyWheelies);
            Assert.AreEqual(610, summary.moneyNearMisses);
            Assert.AreEqual(340, summary.moneyLaneSplits);
            Assert.AreEqual(700, summary.moneyLongRunBonus, "5 km + 10 km milestones");
            Assert.AreEqual(3995, summary.moneyTotal, 1, "the worked example pays $3,995");

            // §12.4 multipliers on the reference bike.
            var stock = ReferenceBike();
            float[] engine = { 1.06f, 1.12f, 1.18f }, spring = { 1.10f, 1.20f, 1.30f }, damper = { 1.15f, 1.30f, 1.45f }, brake = { 1.10f, 1.20f, 1.30f };
            for (int tier = 1; tier <= 3; tier++)
            {
                var e = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Engine, tier);
                Assert.AreEqual(stock.peakTorqueNm * engine[tier - 1], e.peakTorqueNm, 1e-3f, "engine tier " + tier);
                Assert.AreEqual(tier == 3 ? stock.redlineRpm + 300f : stock.redlineRpm, e.redlineRpm, 1e-3f, "+300 rpm only at tier 3");
                var su = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Suspension, tier);
                Assert.AreEqual(stock.rearSpringN * spring[tier - 1], su.rearSpringN, 1e-2f, "spring tier " + tier);
                Assert.AreEqual(stock.rearDamperNs * damper[tier - 1], su.rearDamperNs, 1e-2f, "damper tier " + tier);
                var b = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Brakes, tier);
                Assert.AreEqual(stock.frontBrakeTorqueNm * brake[tier - 1], b.frontBrakeTorqueNm, 1e-2f, "brake tier " + tier);
            }
            // Tyres are specified from the table's reference values: μ_peak 1.25 → 1.29 / 1.33 / 1.38, wet floor 0.62 → 0.66 / 0.69 / 0.72.
            var tyreReference = stock.Clone();
            tyreReference.tireGripDry = 1.25f; tyreReference.tireGripWet = 0.62f;
            float[] dry = { 1.29f, 1.33f, 1.38f }, wet = { 0.66f, 0.69f, 0.72f };
            for (int tier = 1; tier <= 3; tier++)
            {
                var t = UpgradeCatalog.ApplyOne(tyreReference, UpgradeCategory.Tires, tier);
                Assert.AreEqual(dry[tier - 1], t.tireGripDry, 0.005f, "dry grip tier " + tier);
                Assert.AreEqual(wet[tier - 1], t.tireGripWet, 0.005f, "wet floor tier " + tier);
            }
            var handling3 = UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Handling, 3);
            Assert.AreEqual(stock.selfRightingGain * 1.1f, handling3.selfRightingGain, 1e-5f, "race geometry: self-righting +10 %");

            // A purchase without the funds is rejected and changes nothing.
            var save = Economy.NewGame();
            save.money = 9499;
            Assert.AreEqual(PurchaseResult.InsufficientFunds, economy.BuyBike(save, "kestrel650"));
            Assert.AreEqual(9499, save.money);
            Assert.IsFalse(save.OwnsBike("kestrel650"));
            save.money = 0;
            Assert.AreEqual(PurchaseResult.InsufficientFunds, economy.BuyUpgrade(save, save.selectedBikeId, UpgradeCategory.Engine));
            Assert.AreEqual(0, save.money);
        }
    }
}
