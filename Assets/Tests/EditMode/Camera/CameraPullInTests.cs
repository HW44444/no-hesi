using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Camera
{
    public class CameraPullInTests
    {
        const float Dt = 1f / 60f;

        [Test]
        public void PullsInAtOnce_ReleasesSmoothly()
        {
            var p = new CameraPullIn();
            Assert.AreEqual(3f, p.Step(3f, 3f, 6f, 0.3f, Dt), 1e-6f, "nothing in the way");
            Assert.AreEqual(1.2f, p.Step(3f, 1.2f, 6f, 0.3f, Dt), 1e-6f, "never a frame inside the obstacle");
            float prev = 1.2f;
            for (int i = 0; i < 60; i++)
            {
                float d = p.Step(3f, 3f, 6f, 0.3f, Dt);
                Assert.GreaterOrEqual(d, prev);
                if (i == 0) Assert.Less(d, 1.5f, "no jump back out");
                prev = d;
            }
            Assert.AreEqual(3f, prev, 0.01f, "back out within a second");
        }

        [Test]
        public void KeepsTheMinimumDistance_ButNeverBeyondTheWantedOne()
        {
            var p = new CameraPullIn();
            Assert.AreEqual(0.3f, p.Step(3f, 0f, 6f, 0.3f, Dt), 1e-6f);
            p.Reset();
            Assert.AreEqual(0.1f, p.Step(0.1f, 0.1f, 6f, 0.3f, Dt), 1e-6f, "a camera that wants to be closer is not pushed out");
        }

        [Test]
        public void ZeroDt_HoldsThePull()
        {
            var p = new CameraPullIn();
            p.Step(3f, 1f, 6f, 0.3f, Dt);
            Assert.AreEqual(1f, p.Step(3f, 3f, 6f, 0.3f, 0f), 1e-6f);
            p.Reset();
            Assert.AreEqual(0f, p.PullM);
        }
    }
}
