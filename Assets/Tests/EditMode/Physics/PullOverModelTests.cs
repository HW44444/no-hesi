using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Physics
{
    /// <summary>The stop after a run that ended without a crash: ridden through the real lean model on the road's own curves.</summary>
    public class PullOverModelTests
    {
        struct Result { public float DistanceM, TimeS, MaxLineErrorM, MaxLeanDeg; public bool Stopped; }

        /// <summary>Rides the lean controller's plant along a road whose curvature depends on the distance, from 'speedMs' to a stop.</summary>
        static Result Ride(BikeSpec spec, float speedMs, System.Func<float, float> curvatureAt, float lineError = 0f, float startLeanDeg = 0f, float headingError = 0f)
        {
            var model = new PullOverModel();
            var lean = new LeanModel(spec);
            var sim = new LeanResponseSimulator(spec, lean);
            sim.Reset(speedMs, startLeanDeg);
            var r = new Result();
            float y = lineError, psi = headingError, dt = sim.Config.Dt, radius = spec.wheelRadiusM;
            while (sim.Time < 40f && sim.SpeedMs > 0.3f)
            {
                float v = sim.SpeedMs, road = curvatureAt(r.DistanceM);
                var input = model.Ride(new PullOverModel.Input
                {
                    SpeedMs = v, LeanDeg = sim.LeanDeg, OnRoad = true, RoadCurvature = road, HeadingErrorRad = psi, LineErrorM = y,
                    FullSteerLeanDeg = lean.TargetLeanDeg(1f, v, 1f),
                }, spec);
                Assert.AreEqual(0f, input.Throttle, 0f);
                sim.Step(input.Steer);
                float force = (input.FrontBrake * spec.frontBrakeTorqueNm + input.RearBrake * spec.rearBrakeTorqueNm) / radius;
                sim.SpeedMs = MathUtil.Max(0f, v - force / spec.TotalMassKg * dt);
                psi += v * (sim.Curvature - road) * dt;
                y += v * MathUtil.Sin(psi) * dt;
                r.DistanceM += v * dt;
                r.MaxLineErrorM = MathUtil.Max(r.MaxLineErrorM, MathUtil.Abs(y));
                r.MaxLeanDeg = MathUtil.Max(r.MaxLeanDeg, MathUtil.Abs(sim.LeanDeg));
                r.TimeS = sim.Time;
            }
            r.Stopped = sim.SpeedMs <= 0.3f;
            return r;
        }

        [Test]
        public void OnAStraight_ItStopsFirmly_WithoutWandering()
        {
            foreach (var spec in BikeCatalog.All)
            {
                var r = Ride(spec, Units.KmhToMs(100f), _ => 0f);
                Assert.IsTrue(r.Stopped, spec.id);
                Assert.That(r.DistanceM, Is.InRange(90f, 105f), spec.id + ": 4 m/s² from 100 km/h");
                Assert.Less(r.MaxLineErrorM, 0.01f, spec.id);
                Assert.Less(r.MaxLeanDeg, 0.1f, spec.id);
            }
        }

        [Test]
        public void InTheTightestStreetTurn_ItFollowsTheRoadToAStop()
        {
            var roads = new RoadLayoutGenerator(1);
            float tight = roads.CurvatureCap(RoadSegmentKind.CityStreet);
            foreach (var spec in BikeCatalog.All)
                foreach (float side in new[] { -1f, 1f })
                {
                    // Already in the turn, and a turn that begins 30 m after the run ended.
                    float speed = Units.KmhToMs(MathUtil.Min(150f, 0.8f * spec.topSpeedKmh));
                    float settled = MathUtil.Atan(speed * speed * tight * side / MathUtil.Gravity) * MathUtil.Rad2Deg;
                    var inTurn = Ride(spec, speed, _ => side * tight, 0f, settled);
                    var ahead = Ride(spec, speed, d => d > 30f ? side * tight : 0f);
                    foreach (var r in new[] { inTurn, ahead })
                    {
                        Assert.IsTrue(r.Stopped, spec.id);
                        Assert.Less(r.MaxLineErrorM, 1.6f, spec.id + ": stays in its lane (half a 3.5 m lane)");
                        Assert.Less(r.MaxLeanDeg, 45f, spec.id);
                    }
                }
        }

        [Test]
        public void ABikeLetGoMidManoeuvre_ComesBackToItsLine()
        {
            foreach (var spec in BikeCatalog.All)
            {
                var r = Ride(spec, 30f, _ => 0f, 0f, 25f, 0.05f);      // leaned 25° and pointing 3° off the road
                Assert.IsTrue(r.Stopped, spec.id);
                Assert.Less(r.MaxLineErrorM, 3.5f, spec.id);
            }
        }

        [Test]
        public void Brakes_EaseOffWithTheLean_AndSteerNeedsARoad()
        {
            var spec = new BikeSpec();
            var m = new PullOverModel();
            PullOverModel.Input At(float lean) => new PullOverModel.Input { SpeedMs = 30f, LeanDeg = lean, FullSteerLeanDeg = 58f, RoadCurvature = 0.002f, HeadingErrorRad = 0.1f, LineErrorM = 1f };
            var upright = m.Ride(At(0f), spec);
            var leaned = m.Ride(At(-25f), spec);
            Assert.AreEqual(0.5f * upright.FrontBrake, leaned.FrontBrake, 1e-5f);
            Assert.AreEqual(0.5f * upright.RearBrake, leaned.RearBrake, 1e-5f);
            Assert.AreEqual(0f, m.Ride(At(60f), spec).FrontBrake, 0f);
            float force = (upright.FrontBrake * spec.frontBrakeTorqueNm + upright.RearBrake * spec.rearBrakeTorqueNm) / spec.wheelRadiusM;
            Assert.AreEqual(m.Config.DecelMs2, force / spec.TotalMassKg, 1e-3f);
            Assert.AreEqual(0f, upright.Steer, 0f, "no road: straight on");
            var on = At(0f); on.OnRoad = true; on.HeadingErrorRad = 0f; on.LineErrorM = 0f;
            Assert.Greater(m.Steer(in on), 0f, "a right-hand road is followed to the right");
            on.RoadCurvature = 0f; on.LineErrorM = 2f;
            Assert.Less(m.Steer(in on), 0f, "right of the line: steer left");
            on.LineErrorM = 0f; on.HeadingErrorRad = 0.1f;
            Assert.Less(m.Steer(in on), 0f, "pointing right of the road: steer left");
        }
    }
}
