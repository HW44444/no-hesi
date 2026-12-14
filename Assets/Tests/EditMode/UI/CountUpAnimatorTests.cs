using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class CountUpAnimatorTests
    {
        [Test]
        public void ConvergesExactlyAndMonotonically()
        {
            var a = new CountUpAnimator();
            a.Snap(1000);
            a.SetTarget(4995);
            long prev = a.Displayed;
            int steps = 0;
            while (a.IsAnimating && steps < 10000) { a.Step(1f / 60f); Assert.GreaterOrEqual(a.Displayed, prev); Assert.LessOrEqual(a.Displayed, 4995); prev = a.Displayed; steps++; }
            Assert.AreEqual(4995, a.Displayed);
            Assert.Less(steps, 400);            // well under 7 s at 60 Hz
            Assert.Greater(steps, 10);          // but visibly animated
        }

        [Test]
        public void CountsDownToo()
        {
            var a = new CountUpAnimator();
            a.Snap(500); a.SetTarget(120);
            int steps = 0;
            while (a.IsAnimating && steps < 10000) { a.Step(0.02f); Assert.GreaterOrEqual(a.Displayed, 120); steps++; }
            Assert.AreEqual(120, a.Displayed);
        }

        [Test]
        public void SmallDeltas_UseMinRate()
        {
            var a = new CountUpAnimator { MinUnitsPerSecond = 60f, FractionPerSecond = 4f };
            a.Snap(0); a.SetTarget(3);
            Assert.IsFalse(a.Step(0.01f));         // 0.6 units carried, not yet a whole unit
            Assert.IsTrue(a.Step(0.01f));          // 1.2 → moves 1
            Assert.AreEqual(1, a.Displayed);
        }

        [Test]
        public void StepReturnsFalseWhenIdle_AndDtGuard()
        {
            var a = new CountUpAnimator();
            a.Snap(10);
            Assert.IsFalse(a.Step(0.1f));
            a.SetTarget(20);
            Assert.IsFalse(a.Step(0f));
            Assert.IsFalse(a.Step(-1f));
            Assert.IsTrue(a.IsAnimating);
        }

        [Test]
        public void HugeJumpSnaps()
        {
            var a = new CountUpAnimator { SnapAbove = 1000 };
            a.Snap(0); a.SetTarget(5000);
            Assert.AreEqual(5000, a.Displayed);
            Assert.IsFalse(a.IsAnimating);
        }

        [Test]
        public void RetargetingMidAnimation_IsStable()
        {
            var a = new CountUpAnimator();
            a.Snap(0);
            var rng = new System.Random(7);
            long target = 0;
            for (int i = 0; i < 5000; i++)
            {
                if (i % 50 == 0) { target += rng.Next(0, 800); a.SetTarget(target); }
                a.Step(1f / 60f);
                Assert.LessOrEqual(a.Displayed, target);
                Assert.GreaterOrEqual(a.Displayed, 0);
            }
            for (int i = 0; i < 600; i++) a.Step(1f / 60f);
            Assert.AreEqual(target, a.Displayed);
        }
    }
}
