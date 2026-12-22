using System.Globalization;

namespace NoHesi.Core.Scenes
{
    /// <summary>
    /// Bookkeeping of the PhysicsTest scene's ScenarioRunner: the last result of every scenario, how often each
    /// one ran and passed, a fixed-capacity log of headline lines for the on-screen console, and the "run all"
    /// queue that steps through the catalogue in menu order. Engine-independent so the ordering, the counters and
    /// the summary line are unit-tested; the runner only feeds results in and reads lines out.
    /// Allocation-free except for the strings a completed scenario already carries and the summary line.
    /// </summary>
    public sealed class ScenarioBoard
    {
        /// <summary>One slot per scenario kind.</summary>
        public struct Entry
        {
            public int Runs;
            public int Passes;
            public bool HasResult;
            public ScenarioResult Last;
        }

        readonly Entry[] entries;
        readonly string[] log;
        int logStart, logCount;
        readonly int[] queue;
        int queueCount, queueCursor;

        public ScenarioBoard(int logCapacity = 12)
        {
            int n = ScenarioCatalog.Count;
            entries = new Entry[n];
            log = new string[logCapacity < 1 ? 1 : logCapacity];
            queue = new int[n];
        }

        public int Count => entries.Length;
        public int LogCapacity => log.Length;
        public int LogCount => logCount;
        /// <summary>Number of scenarios still waiting in the queue. The one in progress is not counted: TryDequeue took it out.</summary>
        public int QueuedCount => queueCount - queueCursor;
        public bool QueueActive => queueCursor < queueCount;

        public Entry Get(ScenarioKind kind) => entries[Index(kind)];

        /// <summary>Oldest-first log line (0 = oldest, LogCount-1 = newest).</summary>
        public string LogLine(int i)
        {
            if (i < 0 || i >= logCount) return "";
            return log[(logStart + i) % log.Length];
        }

        /// <summary>Appends a line; the oldest line is dropped once the capacity is reached.</summary>
        public void Append(string line)
        {
            if (line == null) line = "";
            if (logCount < log.Length)
            {
                log[(logStart + logCount) % log.Length] = line;
                logCount++;
            }
            else
            {
                log[logStart] = line;
                logStart = (logStart + 1) % log.Length;
            }
        }

        /// <summary>Records a finished scenario and appends its headline to the log.</summary>
        public void Record(in ScenarioResult result)
        {
            int i = Index(result.Kind);
            entries[i].Runs++;
            if (result.Passed) entries[i].Passes++;
            entries[i].HasResult = true;
            entries[i].Last = result;
            Append(result.Headline ?? "");
        }

        /// <summary>Forgets every result and clears the log; the queue is also cancelled.</summary>
        public void Clear()
        {
            for (int i = 0; i < entries.Length; i++) entries[i] = default;
            logStart = 0; logCount = 0;
            queueCount = 0; queueCursor = 0;
        }

        public int TotalRuns()
        {
            int n = 0;
            for (int i = 0; i < entries.Length; i++) n += entries[i].Runs;
            return n;
        }

        public int TotalPasses()
        {
            int n = 0;
            for (int i = 0; i < entries.Length; i++) n += entries[i].Passes;
            return n;
        }

        /// <summary>Scenarios whose latest run passed.</summary>
        public int PassingNow()
        {
            int n = 0;
            for (int i = 0; i < entries.Length; i++) if (entries[i].HasResult && entries[i].Last.Passed) n++;
            return n;
        }

        /// <summary>Scenarios that have a latest result (pass or fail).</summary>
        public int Completed()
        {
            int n = 0;
            for (int i = 0; i < entries.Length; i++) if (entries[i].HasResult) n++;
            return n;
        }

        /// <summary>Queues every scenario in catalogue order (the previous queue is replaced).</summary>
        public void QueueAll()
        {
            queueCount = 0; queueCursor = 0;
            for (int i = 0; i < entries.Length; i++) queue[queueCount++] = i;
        }

        /// <summary>Queues a single scenario (replaces the previous queue).</summary>
        public void QueueOne(ScenarioKind kind)
        {
            queueCount = 0; queueCursor = 0;
            queue[queueCount++] = Index(kind);
        }

        public void CancelQueue() { queueCount = 0; queueCursor = 0; }

        /// <summary>Pops the next queued scenario; false when the queue is empty.</summary>
        public bool TryDequeue(out ScenarioKind kind)
        {
            if (queueCursor >= queueCount) { kind = ScenarioKind.Acceleration0To100; return false; }
            kind = (ScenarioKind)queue[queueCursor++];
            return true;
        }

        /// <summary>Short status for the screen: "7/12 passing, 15 runs".</summary>
        public string SummaryLine()
        {
            var c = CultureInfo.InvariantCulture;
            return PassingNow().ToString(c) + "/" + entries.Length.ToString(c) + " passing, " + TotalRuns().ToString(c) + " run" + (TotalRuns() == 1 ? "" : "s");
        }

        /// <summary>Marker for the list rows: "" (never run), "PASS" or "FAIL" for the latest result.</summary>
        public static string Marker(in Entry e) => !e.HasResult ? "" : (e.Last.Passed ? "PASS" : "FAIL");

        static int Index(ScenarioKind kind)
        {
            int i = (int)kind;
            if (i < 0) return 0;
            int n = ScenarioCatalog.Count;
            return i >= n ? n - 1 : i;
        }
    }
}
