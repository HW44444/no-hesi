namespace NoHesi.Core.UI
{
    public enum ToastKind { Info, NearMiss, LaneSplit, Wheelie, Police, Milestone, Warning }

    /// <summary>One on-screen toast. Text is a reference to the string given at push time (no copy).</summary>
    public struct Toast
    {
        public bool Active;
        public string Text;
        public ToastKind Kind;
        public long Amount;        // reward for popups, 0 for plain messages
        public float StartTime;
        public float Alpha;        // 0..1 after Step
        public float Age;          // seconds since push
        public int Repeats;        // identical pushes merged into this one
    }

    /// <summary>
    /// Fixed-capacity queue of HUD toasts / reward popups with hold and fade timing. No allocations after
    /// construction; the oldest entry is dropped when the queue is full. Identical texts pushed within
    /// <see cref="MergeWindowS"/> are merged (counter incremented, timer restarted) so a burst of near
    /// misses reads as "NEAR MISS ×4" instead of four overlapping labels.
    /// </summary>
    public sealed class ToastQueue
    {
        readonly Toast[] slots;
        int head;   // index of the oldest active entry
        int count;

        /// <summary>Seconds the toast stays fully visible before fading.</summary>
        public float HoldS = 1.0f;
        /// <summary>Seconds of the fade to transparent (design: 1.5 s total life for reward popups).</summary>
        public float FadeS = 0.5f;
        /// <summary>Fade-in duration (short so rewards feel immediate).</summary>
        public float FadeInS = 0.08f;
        /// <summary>Identical texts within this many seconds are merged.</summary>
        public float MergeWindowS = 0.6f;

        public ToastQueue(int capacity = 6)
        {
            if (capacity < 1) capacity = 1;
            slots = new Toast[capacity];
        }

        public int Capacity => slots.Length;
        public int Count => count;
        public float LifetimeS => FadeInS + HoldS + FadeS;

        /// <summary>The i-th active toast, oldest first.</summary>
        public Toast Get(int i)
        {
            if (i < 0 || i >= count) return default;
            return slots[(head + i) % slots.Length];
        }

        public void Push(string text, float now, ToastKind kind = ToastKind.Info, long amount = 0)
        {
            if (string.IsNullOrEmpty(text)) return;
            // Merge with the newest entry when it is the same text and recent.
            if (count > 0)
            {
                int newest = (head + count - 1) % slots.Length;
                ref var n = ref slots[newest];
                if (n.Active && n.Kind == kind && string.Equals(n.Text, text) && now - n.StartTime <= MergeWindowS)
                {
                    n.Repeats++;
                    n.Amount += amount;
                    n.StartTime = now;
                    n.Age = 0f;
                    return;
                }
            }
            if (count == slots.Length)
            {
                slots[head].Active = false;
                head = (head + 1) % slots.Length;
                count--;
            }
            int idx = (head + count) % slots.Length;
            slots[idx] = new Toast { Active = true, Text = text, Kind = kind, Amount = amount, StartTime = now, Alpha = 0f, Age = 0f, Repeats = 1 };
            count++;
        }

        /// <summary>Updates ages and alphas; expired toasts are removed from the front.</summary>
        public void Step(float now)
        {
            float life = LifetimeS;
            for (int i = 0; i < count; i++)
            {
                ref var t = ref slots[(head + i) % slots.Length];
                t.Age = MathUtil.Max(0f, now - t.StartTime);
                t.Alpha = AlphaAt(t.Age);
            }
            while (count > 0 && slots[head].Age >= life)
            {
                slots[head].Active = false;
                head = (head + 1) % slots.Length;
                count--;
            }
        }

        /// <summary>Alpha curve: fade in, hold, fade out.</summary>
        public float AlphaAt(float age)
        {
            if (age < 0f) return 0f;
            if (age < FadeInS) return FadeInS <= 0f ? 1f : age / FadeInS;
            float t = age - FadeInS;
            if (t < HoldS) return 1f;
            t -= HoldS;
            if (FadeS <= 0f) return t <= 0f ? 1f : 0f;
            return MathUtil.Clamp01(1f - t / FadeS);
        }

        public void Clear()
        {
            for (int i = 0; i < slots.Length; i++) slots[i].Active = false;
            head = 0; count = 0;
        }

        /// <summary>
        /// Index of the first toast to draw when only the newest <paramref name="maxVisible"/> fit on screen
        /// (the older ones keep ageing in the queue and are simply not drawn).
        /// </summary>
        public int FirstVisible(int maxVisible)
        {
            if (maxVisible < 1) maxVisible = 1;
            return count > maxVisible ? count - maxVisible : 0;
        }

        /// <summary>
        /// Remaining travel 1 → 0 of a popup that flies in over <paramref name="flyS"/> seconds (cubic ease-out:
        /// fast at first, settling into place). Multiply by the start offset to get the current offset.
        /// </summary>
        public static float FlyOffset01(float age, float flyS)
        {
            if (flyS <= 0f || age >= flyS) return 0f;
            if (age <= 0f || float.IsNaN(age)) return 1f;
            float t = 1f - age / flyS;
            return t * t * t;
        }
    }
}
