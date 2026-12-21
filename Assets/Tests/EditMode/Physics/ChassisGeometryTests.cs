using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Physics
{
    public class ChassisGeometryTests
    {
        // MotorcycleBuilder.BuildSettings defaults: frame box width, lowest bottom, clearance margin.
        const float FrameWidthM = 0.42f, FrameBottomM = 0.33f, ClearanceMarginDeg = 3f;

        [Test]
        public void FrameEdge_TouchesDownWhereTheGeometrySays()
        {
            // Half-width 0.21 m, bottom 0.33 m: the lower edge reaches the road at atan(0.33 / 0.21) = 57.5 degrees.
            float touch = MathUtil.Atan2(FrameBottomM, 0.5f * FrameWidthM) * MathUtil.Rad2Deg;
            Assert.AreEqual(57.53f, touch, 0.05f);
            Assert.AreEqual(0f, ChassisGeometry.FrameEdgeClearanceM(FrameBottomM, FrameWidthM, touch, 0f), 1e-4f);
            Assert.Greater(ChassisGeometry.FrameEdgeClearanceM(FrameBottomM, FrameWidthM, 45f, 0f), 0.05f);
            Assert.Less(ChassisGeometry.FrameEdgeClearanceM(FrameBottomM, FrameWidthM, 60f, 0f), 0f);
            Assert.AreEqual(ChassisGeometry.FrameEdgeClearanceM(FrameBottomM, FrameWidthM, 40f, 0f), ChassisGeometry.FrameEdgeClearanceM(FrameBottomM, FrameWidthM, -40f, 0f), 1e-6f, "either side");
            Assert.AreEqual(FrameBottomM, ChassisGeometry.FrameEdgeClearanceM(FrameBottomM, FrameWidthM, 0f, 0f), 1e-6f);
        }

        [Test]
        public void CorneringCompression_GrowsWithLean_AndStaysInsideTheTravel()
        {
            var spec = new BikeSpec();
            Assert.AreEqual(0f, ChassisGeometry.CorneringCompressionM(spec, 0f), 1e-6f);
            float frontSag = ChassisGeometry.StaticSagM(spec.TotalMassKg * MathUtil.Gravity * spec.cgRearFraction, spec.frontSpringN, spec.frontTravelM);
            Assert.AreEqual(spec.TotalMassKg * MathUtil.Gravity * spec.cgRearFraction / spec.frontSpringN, frontSag, 1e-5f);
            Assert.AreEqual(frontSag * (1f / MathUtil.Cos(60f * MathUtil.Deg2Rad) - 1f), ChassisGeometry.CorneringCompressionM(spec, 60f), 1e-4f, "the softer front end sets it: sag x (1/cos - 1)");
            float prev = 0f;
            for (float lean = 0f; lean <= 85f; lean += 5f)
            {
                float c = ChassisGeometry.CorneringCompressionM(spec, lean);
                Assert.GreaterOrEqual(c, prev - 1e-6f);
                Assert.LessOrEqual(c, MathUtil.Max(spec.frontTravelM, spec.rearTravelM));
                prev = c;
            }
            Assert.AreEqual(0.02f * 0.8f, ChassisGeometry.StaticSagM(1e6f, 1000f, 0.001f), 1e-6f, "sag is capped at 80 % of a (minimum 2 cm) travel");
        }

        [Test]
        public void FrameBox_ClearsTheRoadPastTheLeanLimit_OnEveryCatalogBike()
        {
            foreach (var id in BikeCatalog.Ids)
            {
                var spec = BikeCatalog.Get(id);
                float clearLean = spec.maxLeanDeg + ClearanceMarginDeg;
                float bottom = MathUtil.Max(FrameBottomM, ChassisGeometry.MinFrameBottomM(spec, FrameWidthM, clearLean));   // what MotorcycleBuilder.FrameBottomM does
                float atLimit = ChassisGeometry.FrameEdgeClearanceM(bottom, FrameWidthM, spec.maxLeanDeg, ChassisGeometry.CorneringCompressionM(spec, spec.maxLeanDeg));
                float atMargin = ChassisGeometry.FrameEdgeClearanceM(bottom, FrameWidthM, clearLean, ChassisGeometry.CorneringCompressionM(spec, clearLean));
                Assert.Greater(atLimit, 0.005f, id + ": the frame edge is clear of the road at the spec's maximum lean");
                Assert.GreaterOrEqual(atMargin, -1e-4f, id + ": and still just clear 3 degrees past it");
                Assert.Less(bottom, 0.6f, id + ": without lifting the box off the bike");
            }
        }

        [Test]
        public void FixedBox_DugInBeforeTheLeanLimit_OnTheSportBikes()
        {
            // Why the bottom is derived from the spec: the same 0.33 m for every bike reaches the road inside the lean
            // range of the three bikes that lean furthest.
            foreach (var id in new[] { BikeCatalog.Strada900, BikeCatalog.Raiton1000R, BikeCatalog.CorsaV4S })
            {
                var spec = BikeCatalog.Get(id);
                float fixedBox = ChassisGeometry.FrameEdgeClearanceM(FrameBottomM, FrameWidthM, spec.maxLeanDeg, ChassisGeometry.CorneringCompressionM(spec, spec.maxLeanDeg));
                Assert.Less(fixedBox, 0f, id);
                Assert.Greater(ChassisGeometry.MinFrameBottomM(spec, FrameWidthM, spec.maxLeanDeg + ClearanceMarginDeg), FrameBottomM, id);
            }
            var vespo = BikeCatalog.Get(BikeCatalog.Vespo400);
            Assert.Greater(ChassisGeometry.FrameEdgeClearanceM(FrameBottomM, FrameWidthM, vespo.maxLeanDeg, ChassisGeometry.CorneringCompressionM(vespo, vespo.maxLeanDeg)), 0f, "the 52-degree starter bike was fine");
        }
    }
}
