using NoHesi.Core.Scenes;
using NUnit.Framework;

namespace NoHesi.Tests.Scenes
{
    public class ScenarioBoardTests
    {
        static ScenarioResult Result(ScenarioKind kind, bool passed, string headline = null)
            => new ScenarioResult { Kind = kind, Passed = passed, Headline = headline ?? (kind + (passed ? " PASS" : " FAIL")) };

        [Test]
        public void NewBoard_IsEmpty()
        {
            var b = new ScenarioBoard();
            Assert.AreEqual(ScenarioCatalog.Count, b.Count);
            Assert.AreEqual(0, b.LogCount);
            Assert.AreEqual(0, b.TotalRuns());
            Assert.AreEqual(0, b.PassingNow());
            Assert.AreEqual(0, b.Completed());
            Assert.IsFalse(b.QueueActive);
            Assert.AreEqual("", b.LogLine(0));
            for (int i = 0; i < ScenarioCatalog.Count; i++) Assert.IsFalse(b.Get((ScenarioKind)i).HasResult);
        }

        [Test]
        public void Record_CountsRunsAndPasses_PerKind()
        {
            var b = new ScenarioBoard();
            b.Record(Result(ScenarioKind.Braking100To0, false));
            b.Record(Result(ScenarioKind.Braking100To0, true));
            b.Record(Result(ScenarioKind.MaxLean, true));
            var brake = b.Get(ScenarioKind.Braking100To0);
            Assert.AreEqual(2, brake.Runs);
            Assert.AreEqual(1, brake.Passes);
            Assert.IsTrue(brake.HasResult);
            Assert.IsTrue(brake.Last.Passed, "the latest result wins");
            Assert.AreEqual(3, b.TotalRuns());
            Assert.AreEqual(2, b.TotalPasses());
            Assert.AreEqual(2, b.PassingNow());
            Assert.AreEqual(2, b.Completed());
            Assert.AreEqual(0, b.Get(ScenarioKind.LowSide).Runs);
        }

        [Test]
        public void PassingNow_FollowsTheLatestResultOnly()
        {
            var b = new ScenarioBoard();
            b.Record(Result(ScenarioKind.LoopOut, true));
            Assert.AreEqual(1, b.PassingNow());
            b.Record(Result(ScenarioKind.LoopOut, false));
            Assert.AreEqual(0, b.PassingNow());
            Assert.AreEqual(1, b.TotalPasses());
            Assert.AreEqual("FAIL", ScenarioBoard.Marker(b.Get(ScenarioKind.LoopOut)));
            Assert.AreEqual("", ScenarioBoard.Marker(b.Get(ScenarioKind.WetTraction)));
        }

        [Test]
        public void Log_KeepsTheNewestLinesInOrder()
        {
            var b = new ScenarioBoard(3);
            b.Append("a"); b.Append("b");
            Assert.AreEqual(2, b.LogCount);
            Assert.AreEqual("a", b.LogLine(0));
            Assert.AreEqual("b", b.LogLine(1));
            b.Append("c"); b.Append("d"); b.Append("e");
            Assert.AreEqual(3, b.LogCount);
            Assert.AreEqual("c", b.LogLine(0));
            Assert.AreEqual("d", b.LogLine(1));
            Assert.AreEqual("e", b.LogLine(2));
            Assert.AreEqual("", b.LogLine(3));
            Assert.AreEqual("", b.LogLine(-1));
        }

        [Test]
        public void Log_StaysBoundedOverThousandsOfLines()
        {
            var b = new ScenarioBoard(8);
            for (int i = 0; i < 5000; i++) b.Append(i.ToString());
            Assert.AreEqual(8, b.LogCount);
            for (int i = 0; i < 8; i++) Assert.AreEqual((4992 + i).ToString(), b.LogLine(i));
        }

        [Test]
        public void Record_AppendsTheHeadline()
        {
            var b = new ScenarioBoard(4);
            b.Record(Result(ScenarioKind.Collision120, true, "Collision at 120 km/h: impact at 120 km/h after 4.5 s - PASS"));
            Assert.AreEqual(1, b.LogCount);
            StringAssert.Contains("impact at 120 km/h", b.LogLine(0));
            b.Record(new ScenarioResult { Kind = ScenarioKind.LowSide, Passed = false, Headline = null });
            Assert.AreEqual("", b.LogLine(1), "a null headline becomes an empty line, never a null");
        }

        [Test]
        public void QueueAll_DequeuesEveryScenarioInCatalogueOrder()
        {
            var b = new ScenarioBoard();
            b.QueueAll();
            Assert.IsTrue(b.QueueActive);
            Assert.AreEqual(ScenarioCatalog.Count, b.QueuedCount);
            for (int i = 0; i < ScenarioCatalog.Count; i++)
            {
                Assert.IsTrue(b.TryDequeue(out var kind));
                Assert.AreEqual((ScenarioKind)i, kind);
                Assert.AreEqual(ScenarioCatalog.Count - i - 1, b.QueuedCount);
            }
            Assert.IsFalse(b.TryDequeue(out _));
            Assert.IsFalse(b.QueueActive);
        }

        [Test]
        public void QueueOne_ReplacesThePreviousQueue()
        {
            var b = new ScenarioBoard();
            b.QueueAll();
            b.TryDequeue(out _);
            b.QueueOne(ScenarioKind.WheelieInitiation);
            Assert.AreEqual(1, b.QueuedCount);
            Assert.IsTrue(b.TryDequeue(out var kind));
            Assert.AreEqual(ScenarioKind.WheelieInitiation, kind);
            Assert.IsFalse(b.TryDequeue(out _));
        }

        [Test]
        public void CancelQueue_StopsFurtherDequeues()
        {
            var b = new ScenarioBoard();
            b.QueueAll();
            b.TryDequeue(out _);
            b.CancelQueue();
            Assert.IsFalse(b.QueueActive);
            Assert.AreEqual(0, b.QueuedCount);
            Assert.IsFalse(b.TryDequeue(out _));
        }

        [Test]
        public void Clear_ResetsEverything()
        {
            var b = new ScenarioBoard();
            b.QueueAll();
            b.Record(Result(ScenarioKind.MaxLean, true));
            b.Clear();
            Assert.AreEqual(0, b.LogCount);
            Assert.AreEqual(0, b.TotalRuns());
            Assert.IsFalse(b.Get(ScenarioKind.MaxLean).HasResult);
            Assert.IsFalse(b.QueueActive);
        }

        [Test]
        public void SummaryLine_ReadsPassingAndRunCounts()
        {
            var b = new ScenarioBoard();
            Assert.AreEqual("0/" + ScenarioCatalog.Count + " passing, 0 runs", b.SummaryLine());
            b.Record(Result(ScenarioKind.Acceleration0To100, true));
            Assert.AreEqual("1/" + ScenarioCatalog.Count + " passing, 1 run", b.SummaryLine());
            b.Record(Result(ScenarioKind.Braking100To0, false));
            Assert.AreEqual("1/" + ScenarioCatalog.Count + " passing, 2 runs", b.SummaryLine());
        }

        [Test]
        public void OutOfRangeKinds_AreClampedNotThrown()
        {
            var b = new ScenarioBoard();
            b.Record(new ScenarioResult { Kind = (ScenarioKind)99, Passed = true, Headline = "x" });
            Assert.AreEqual(1, b.Get((ScenarioKind)(ScenarioCatalog.Count - 1)).Runs);
            b.Record(new ScenarioResult { Kind = (ScenarioKind)(-5), Passed = true, Headline = "y" });
            Assert.AreEqual(1, b.Get(ScenarioKind.Acceleration0To100).Runs);
            Assert.AreEqual(2, b.TotalRuns());
        }

        [Test]
        public void LogCapacity_IsAtLeastOne()
        {
            var b = new ScenarioBoard(0);
            Assert.AreEqual(1, b.LogCapacity);
            b.Append("only");
            b.Append("newer");
            Assert.AreEqual(1, b.LogCount);
            Assert.AreEqual("newer", b.LogLine(0));
        }
    }
}
