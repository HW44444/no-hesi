using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class ToastQueueTests
    {
        [Test]
        public void PushStepExpire()
        {
            var q = new ToastQueue(4) { HoldS = 1f, FadeS = 0.5f, FadeInS = 0.1f };
            q.Push("RIDE", 0f);
            Assert.AreEqual(1, q.Count);
            q.Step(0.05f);
            Assert.AreEqual(0.5f, q.Get(0).Alpha, 1e-4f);
            q.Step(0.5f);
            Assert.AreEqual(1f, q.Get(0).Alpha, 1e-6f);
            q.Step(1.35f);
            Assert.AreEqual(0.5f, q.Get(0).Alpha, 1e-4f);
            q.Step(1.6f);
            Assert.AreEqual(0, q.Count);
            Assert.AreEqual(1.6f, q.LifetimeS, 1e-6f);
        }

        [Test]
        public void AlphaCurve_IsContinuousAndBounded()
        {
            var q = new ToastQueue(2) { HoldS = 0.9f, FadeS = 0.6f, FadeInS = 0.08f };
            float prev = 0f;
            for (float t = 0f; t <= 2f; t += 0.001f)
            {
                float a = q.AlphaAt(t);
                Assert.GreaterOrEqual(a, 0f); Assert.LessOrEqual(a, 1f);
                Assert.Less(System.Math.Abs(a - prev), 0.02f);
                prev = a;
            }
            Assert.AreEqual(0f, q.AlphaAt(-1f));
            Assert.AreEqual(0f, q.AlphaAt(5f));
        }

        [Test]
        public void OldestDroppedWhenFull()
        {
            var q = new ToastQueue(3);
            q.Push("a", 0f); q.Push("b", 0.01f); q.Push("c", 0.02f); q.Push("d", 0.03f);
            Assert.AreEqual(3, q.Count);
            Assert.AreEqual("b", q.Get(0).Text);
            Assert.AreEqual("d", q.Get(2).Text);
            Assert.IsFalse(q.Get(3).Active);
        }

        [Test]
        public void IdenticalTextsMerge()
        {
            var q = new ToastQueue(4) { MergeWindowS = 0.6f };
            q.Push("NEAR MISS", 0f, ToastKind.NearMiss, 30);
            q.Push("NEAR MISS", 0.2f, ToastKind.NearMiss, 45);
            Assert.AreEqual(1, q.Count);
            Assert.AreEqual(2, q.Get(0).Repeats);
            Assert.AreEqual(75, q.Get(0).Amount);
            Assert.AreEqual(0.2f, q.Get(0).StartTime);
            q.Push("NEAR MISS", 1.5f, ToastKind.NearMiss, 10);   // outside the window → new toast
            Assert.AreEqual(2, q.Count);
            q.Push("NEAR MISS", 1.6f, ToastKind.Info);           // different kind → not merged
            Assert.AreEqual(3, q.Count);
        }

        [Test]
        public void MergedToast_StaysVisible_AndHoldsAgain()
        {
            var q = new ToastQueue(4) { HoldS = 1f, FadeS = 0.5f, FadeInS = 0.1f, MergeWindowS = 0.6f };
            q.Push("NEAR MISS", 0f, ToastKind.NearMiss, 30);
            q.Step(0.5f);
            Assert.AreEqual(1f, q.Get(0).Alpha, 1e-6f);
            q.Push("NEAR MISS", 0.5f, ToastKind.NearMiss, 30);
            q.Step(0.5f);
            Assert.AreEqual(1f, q.Get(0).Alpha, 1e-6f, "a popup that is up does not blink out when another one merges into it");
            q.Step(1.5f);
            Assert.AreEqual(1f, q.Get(0).Alpha, 1e-5f, "a full hold from the merge");
            q.Step(2.01f);
            Assert.AreEqual(0, q.Count);

            // The fly-in belongs to the first push: a merge does not send a popup that is in its place back to the start.
            q.Push("B", 5f, ToastKind.NearMiss, 10, 800f, 600f);
            q.Step(5.4f); q.Push("B", 5.4f, ToastKind.NearMiss, 10, 100f, 200f); q.Step(5.41f);
            Assert.AreEqual(0.41f, q.Get(0).FlyAge, 1e-3f);
            Assert.Less(q.Get(0).Age, 0.2f);
            Assert.IsTrue(q.Get(0).HasOrigin); Assert.AreEqual(800f, q.Get(0).OriginX); Assert.AreEqual(600f, q.Get(0).OriginY);
            q.Clear();

            // Merged while still fading in: carries on from where it was, no jump.
            q.Push("A", 10f); q.Step(10.05f);
            q.Push("A", 10.05f); q.Step(10.05f);
            Assert.AreEqual(1, q.Count);
            Assert.AreEqual(0.5f, q.Get(0).Alpha, 1e-3f);
        }

        [TestCase("CAUGHT", ToastKind.Police)]
        [TestCase("SPEED UP", ToastKind.Police)]
        [TestCase("POLICE CLOSING", ToastKind.Police)]
        [TestCase("10 KM  +$500", ToastKind.Milestone)]
        [TestCase("Looped out!", ToastKind.Warning)]
        [TestCase("Slammed the landing!", ToastKind.Warning)]
        [TestCase("OFF THE ROAD", ToastKind.Warning)]
        [TestCase("RIDE", ToastKind.Info)]
        [TestCase("KM/H", ToastKind.Info)]
        [TestCase("", ToastKind.Info)]
        [TestCase(null, ToastKind.Info)]
        public void NotificationKinds(string text, ToastKind expected) => Assert.AreEqual(expected, ToastKinds.ForNotification(text));

        [Test]
        public void EmptyText_Ignored_And_Clear()
        {
            var q = new ToastQueue(2);
            q.Push("", 0f); q.Push(null, 0f);
            Assert.AreEqual(0, q.Count);
            q.Push("x", 0f);
            q.Clear();
            Assert.AreEqual(0, q.Count);
            Assert.IsFalse(q.Get(0).Active);
        }

        [Test]
        public void ThousandsOfPushes_StayBounded()
        {
            var q = new ToastQueue(6) { MergeWindowS = 0f };
            for (int i = 0; i < 5000; i++)
            {
                float now = i * 0.01f;
                q.Push(i % 2 == 0 ? "A" : "B", now);
                q.Step(now);
                Assert.LessOrEqual(q.Count, 6);
                for (int k = 0; k < q.Count; k++) { Assert.IsTrue(q.Get(k).Active); Assert.LessOrEqual(q.Get(k).Age, q.LifetimeS); }
            }
            q.Step(1000f);
            Assert.AreEqual(0, q.Count);
        }
    
        [Test]
        public void FirstVisible_ShowsTheNewest()
        {
            var q = new ToastQueue(6);
            Assert.AreEqual(0, q.FirstVisible(3));
            q.Push("A", 0f); q.Push("B", 0f);
            Assert.AreEqual(0, q.FirstVisible(3), "fewer than fit: all of them");
            q.Push("C", 0f); q.Push("D", 0f); q.Push("E", 0f);
            Assert.AreEqual(2, q.FirstVisible(3), "five alive, three rows: the newest three");
            Assert.AreEqual("C", q.Get(q.FirstVisible(3)).Text);
            Assert.AreEqual("E", q.Get(q.FirstVisible(3) + 2).Text);
            Assert.AreEqual(4, q.FirstVisible(0), "at least one row");
            Assert.AreEqual(0, q.FirstVisible(10));
        }

        [Test]
        public void FlyOffset_EasesFromOneToZero()
        {
            Assert.AreEqual(1f, ToastQueue.FlyOffset01(0f, 0.25f));
            Assert.AreEqual(1f, ToastQueue.FlyOffset01(-1f, 0.25f));
            Assert.AreEqual(0f, ToastQueue.FlyOffset01(0.25f, 0.25f));
            Assert.AreEqual(0f, ToastQueue.FlyOffset01(3f, 0.25f));
            Assert.AreEqual(0f, ToastQueue.FlyOffset01(0.1f, 0f), "no fly time: already in place");
            Assert.AreEqual(0.125f, ToastQueue.FlyOffset01(0.125f, 0.25f), 1e-5f);
            float prev = 1f;
            for (float t = 0f; t <= 0.3f; t += 0.005f)
            {
                float v = ToastQueue.FlyOffset01(t, 0.25f);
                Assert.That(v, Is.InRange(0f, 1f));
                Assert.LessOrEqual(v, prev + 1e-6f, "monotone toward its place");
                prev = v;
            }
        }
}
}
