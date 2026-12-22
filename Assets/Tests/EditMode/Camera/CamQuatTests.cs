using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Camera
{
    public class CamQuatTests
    {
        static void AreClose(CamVec3 expected, CamVec3 actual) => Assert.AreEqual(0f, CamVec3.Distance(expected, actual), 1e-5f, $"expected {expected}, got {actual}");

        [Test]
        public void AxisRotations_FollowUnitysSigns()
        {
            AreClose(CamVec3.Right, CamQuat.AboutY(90f) * CamVec3.Forward);          // + yaw turns right
            AreClose(-CamVec3.Up, CamQuat.AboutX(90f) * CamVec3.Forward);            // + pitch looks down
            AreClose(CamVec3.Up, CamQuat.AboutZ(90f) * CamVec3.Right);               // + roll lifts the right side: rolls left
            AreClose(CamVec3.Forward.RotatedAboutUp(33f), CamQuat.AboutY(33f) * CamVec3.Forward);
            AreClose(new CamVec3(1f, 2f, 3f), CamQuat.Identity * new CamVec3(1f, 2f, 3f));
        }

        [Test]
        public void Product_AppliesTheRightHandFirst()
        {
            var a = CamQuat.AboutY(40f); var b = CamQuat.AboutX(-25f); var c = CamQuat.AboutZ(70f);
            var v = new CamVec3(0.3f, -1.2f, 2f);
            AreClose(a * (b * (c * v)), a * b * c * v);
        }
    }
}
