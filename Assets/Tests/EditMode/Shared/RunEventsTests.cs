using System;
using System.Collections.Generic;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Shared
{
    /// <summary>
    /// The process-wide event hub: subscription lifetime (nothing but ClearAll drops a listener), delivery order,
    /// and delivery to every handler even when one throws.
    /// </summary>
    public class RunEventsTests
    {
        Action<Exception> sinkBefore;

        [SetUp]
        public void SetUp()
        {
            sinkBefore = RunEvents.HandlerFailed;
            RunEvents.HandlerFailed = null;
            RunEvents.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            RunEvents.ClearAll();
            RunEvents.HandlerFailed = sinkBefore;
        }

        [Test]
        public void EveryEvent_DeliversItsPayload_ToItsOwnSubscribersOnly()
        {
            var log = new List<string>();
            RunEvents.RunStarted += () => log.Add("started");
            RunEvents.RunEnded += s => log.Add("ended " + s.distanceM);
            RunEvents.Crashed += c => log.Add("crashed " + c.Cause);
            RunEvents.NearMiss += n => log.Add("near " + n.GapM);
            RunEvents.LaneSplit += l => log.Add("split " + l.LengthM);
            RunEvents.WheelieStarted += () => log.Add("wheelie");
            RunEvents.WheelieEnded += w => log.Add("wheelie end " + w.DistanceM);
            RunEvents.PoliceThreatChanged += t => log.Add("threat " + t);
            RunEvents.MoneyChanged += m => log.Add("money " + m);
            RunEvents.Notification += t => log.Add("note " + t);
            Assert.AreEqual(10, RunEvents.SubscriberCount);

            RunEvents.RaiseRunStarted();
            RunEvents.RaiseRunEnded(new RunSummary { distanceM = 12f });
            RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.LoopOut });
            RunEvents.RaiseNearMiss(new NearMissInfo { GapM = 2f });
            RunEvents.RaiseLaneSplit(new LaneSplitInfo { LengthM = 3f });
            RunEvents.RaiseWheelieStarted();
            RunEvents.RaiseWheelieEnded(new WheelieResult { DistanceM = 4f });
            RunEvents.RaisePoliceThreatChanged(5f);
            RunEvents.RaiseMoneyChanged(6L);
            RunEvents.RaiseNotification("seven");

            CollectionAssert.AreEqual(new[]
            {
                "started", "ended 12", "crashed LoopOut", "near 2", "split 3", "wheelie", "wheelie end 4", "threat 5", "money 6", "note seven",
            }, log);
        }

        [Test]
        public void Raise_WithNoSubscribers_DoesNothing()
        {
            Assert.AreEqual(0, RunEvents.SubscriberCount);
            Assert.DoesNotThrow(() =>
            {
                RunEvents.RaiseRunStarted();
                RunEvents.RaiseRunEnded(null);
                RunEvents.RaiseCrashed(default);
                RunEvents.RaiseNotification(null);
            });
        }

        [Test]
        public void Handlers_RunInSubscriptionOrder_AndUnsubscribeRemovesExactlyOne()
        {
            var order = new List<int>();
            Action a = () => order.Add(1), b = () => order.Add(2);
            RunEvents.RunStarted += a;
            RunEvents.RunStarted += b;
            RunEvents.RunStarted += a;
            RunEvents.RaiseRunStarted();
            CollectionAssert.AreEqual(new[] { 1, 2, 1 }, order);

            order.Clear();
            RunEvents.RunStarted -= a;   // the most recent subscription of a goes, as with a C# event
            RunEvents.RaiseRunStarted();
            CollectionAssert.AreEqual(new[] { 1, 2 }, order);

            RunEvents.RunStarted -= a;
            RunEvents.RunStarted -= a;   // not subscribed any more: a no-op
            RunEvents.RunStarted -= null;
            RunEvents.RunStarted += null;
            order.Clear();
            RunEvents.RaiseRunStarted();
            CollectionAssert.AreEqual(new[] { 2 }, order);
            Assert.AreEqual(1, RunEvents.SubscriberCount);
        }

        sealed class Listener
        {
            public int Calls;
            public void OnMoney(long m) => Calls++;
        }

        [Test]
        public void Unsubscribe_ByMethodGroup_MatchesTheEarlierSubscription()
        {
            // MonoBehaviours write `RunEvents.X += OnX` in OnEnable and `-= OnX` in OnDisable: two different delegate
            // instances for the same target and method.
            var l = new Listener();
            RunEvents.MoneyChanged += l.OnMoney;
            RunEvents.RaiseMoneyChanged(1);
            RunEvents.MoneyChanged -= l.OnMoney;
            RunEvents.RaiseMoneyChanged(2);
            Assert.AreEqual(1, l.Calls);
            Assert.AreEqual(0, RunEvents.SubscriberCount);

            var other = new Listener();
            RunEvents.MoneyChanged += l.OnMoney;
            RunEvents.MoneyChanged -= other.OnMoney;   // same method, another object: not removed
            Assert.AreEqual(1, RunEvents.SubscriberCount);
        }

        [Test]
        public void MulticastDelegates_AreSubscribedAndRemovedHandlerByHandler()
        {
            int a = 0, b = 0;
            Action<long> first = _ => a++, second = _ => b++;
            Action<long> both = first + second;
            RunEvents.MoneyChanged += both;
            Assert.AreEqual(2, RunEvents.SubscriberCount);
            RunEvents.MoneyChanged -= first;
            RunEvents.RaiseMoneyChanged(1);
            Assert.AreEqual(0, a);
            Assert.AreEqual(1, b);
            RunEvents.MoneyChanged += first;
            RunEvents.MoneyChanged -= both;
            Assert.AreEqual(0, RunEvents.SubscriberCount);
        }

        [Test]
        public void AHandlerMayUnsubscribeOrSubscribe_WhileTheEventIsBeingRaised()
        {
            var order = new List<string>();
            Action late = () => order.Add("late");
            Action once = null;
            once = () =>
            {
                order.Add("once");
                RunEvents.RunStarted -= once;
                RunEvents.RunStarted += late;
            };
            RunEvents.RunStarted += once;
            RunEvents.RunStarted += () => order.Add("steady");

            RunEvents.RaiseRunStarted();
            CollectionAssert.AreEqual(new[] { "once", "steady" }, order, "the raise in progress works on the list it started with");
            order.Clear();
            RunEvents.RaiseRunStarted();
            CollectionAssert.AreEqual(new[] { "steady", "late" }, order);
        }

        [Test]
        public void AThrowingHandler_DoesNotStopTheOthers_AndWithoutASinkTheFirstExceptionSurfacesAfterwards()
        {
            // RunEnded is the payout: the SaveSystem credits the money, the summary screen opens. A listener that
            // throws (or belongs to a destroyed object) must not take those with it.
            int credited = 0, shown = 0;
            RunEvents.RunEnded += _ => credited++;
            RunEvents.RunEnded += _ => throw new InvalidOperationException("broken listener");
            RunEvents.RunEnded += _ => throw new ArgumentException("second broken listener");
            RunEvents.RunEnded += _ => shown++;

            var thrown = Assert.Throws<InvalidOperationException>(() => RunEvents.RaiseRunEnded(new RunSummary()));
            Assert.AreEqual("broken listener", thrown.Message);
            Assert.AreEqual(1, credited);
            Assert.AreEqual(1, shown, "the handler after the broken ones still ran");

            int started = 0;
            RunEvents.RunStarted += () => throw new InvalidOperationException("x");
            RunEvents.RunStarted += () => started++;
            Assert.Throws<InvalidOperationException>(RunEvents.RaiseRunStarted);
            Assert.AreEqual(1, started, "the parameterless events deliver the same way");
        }

        [Test]
        public void WithASink_HandlerExceptionsAreReported_AndTheRaiseDoesNotThrow()
        {
            var reported = new List<Exception>();
            RunEvents.HandlerFailed = reported.Add;
            int after = 0;
            RunEvents.Crashed += _ => throw new InvalidOperationException("one");
            RunEvents.Crashed += _ => throw new InvalidOperationException("two");
            RunEvents.Crashed += _ => after++;

            Assert.DoesNotThrow(() => RunEvents.RaiseCrashed(default));
            Assert.AreEqual(1, after);
            Assert.AreEqual(2, reported.Count);
            Assert.AreEqual("one", reported[0].Message);
            Assert.AreEqual("two", reported[1].Message);

            // A sink that fails itself still lets every handler run; its failure is what the caller sees.
            RunEvents.HandlerFailed = _ => throw new NotSupportedException("sink");
            Assert.Throws<NotSupportedException>(() => RunEvents.RaiseCrashed(default));
            Assert.AreEqual(2, after);
        }

        [Test]
        public void ClearAll_DropsEverySubscription_AndLeavesTheSinkAlone()
        {
            int calls = 0;
            Action<Exception> sink = _ => { };
            RunEvents.HandlerFailed = sink;
            RunEvents.RunStarted += () => calls++;
            RunEvents.RunEnded += _ => calls++;
            RunEvents.Crashed += _ => calls++;
            RunEvents.NearMiss += _ => calls++;
            RunEvents.LaneSplit += _ => calls++;
            RunEvents.WheelieStarted += () => calls++;
            RunEvents.WheelieEnded += _ => calls++;
            RunEvents.PoliceThreatChanged += _ => calls++;
            RunEvents.MoneyChanged += _ => calls++;
            RunEvents.Notification += _ => calls++;
            Assert.AreEqual(10, RunEvents.SubscriberCount);

            RunEvents.ClearAll();
            Assert.AreEqual(0, RunEvents.SubscriberCount);
            RunEvents.RaiseRunStarted(); RunEvents.RaiseRunEnded(null); RunEvents.RaiseCrashed(default); RunEvents.RaiseNearMiss(default);
            RunEvents.RaiseLaneSplit(default); RunEvents.RaiseWheelieStarted(); RunEvents.RaiseWheelieEnded(default);
            RunEvents.RaisePoliceThreatChanged(0f); RunEvents.RaiseMoneyChanged(0); RunEvents.RaiseNotification("");
            Assert.AreEqual(0, calls);
            Assert.AreSame(sink, RunEvents.HandlerFailed);
        }

        [Test]
        public void Raising_DoesNotAllocate()
        {
            long sum = 0;
            RunEvents.MoneyChanged += m => sum += m;
            RunEvents.PoliceThreatChanged += t => sum += (long)t;
            for (int i = 0; i < 100; i++) { RunEvents.RaiseMoneyChanged(1); RunEvents.RaisePoliceThreatChanged(1f); }   // warm up the JIT
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) { RunEvents.RaiseMoneyChanged(1); RunEvents.RaisePoliceThreatChanged(1f); }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(2200, sum);
            Assert.LessOrEqual(allocated, 512, "these two are raised every frame while riding");
        }
    }
}
