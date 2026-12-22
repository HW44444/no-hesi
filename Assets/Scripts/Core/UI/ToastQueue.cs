namespace NoHesi.Core.UI
{
    public enum ToastKind { Info, NearMiss, LaneSplit, Wheelie, Police, Milestone, Warning }

    /// <summary>Which kind (colour) a plain <see cref="RunEvents.Notification"/> text gets on the HUD.</summary>
    public static class ToastKinds
    {
        /// <summary>
        /// Police: "CAUGHT", "SPEED UP" and anything naming the police. Milestone: the "10 KM  +$500" form (a reward in
        /// the text). Warning: the crash and landing calls, which end in '!', and leaving the road. Everything else is Info.
        /// </summary>
        public static ToastKind ForNotification(string text)
        {
            if (string.IsNullOrEmpty(text)) return ToastKind.Info;
            if (text == "CAUGHT" || text == "SPEED UP" || Has(text, "POLICE")) return ToastKind.Police;
            if (Has(text, "+$") || Has(text, "MILESTONE")) return ToastKind.Milestone;
            if (text[text.Length - 1] == '!' || Has(text, "OFF THE ROAD")) return ToastKind.Warning;
            return ToastKind.Info;
        }

        static bool Has(string text, string part) => text.IndexOf(part, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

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
        public float FirstTime;    // when it was first pushed; a merge restarts StartTime but not the fly-in
        public float FlyAge;       // seconds since then
        /// <summary>Where on the panel (px) the event was; only with HasOrigin.</summary>
        public bool HasOrigin;
        public float OriginX, OriginY;
    }

    /// <summary>
    /// Fixed-capacity queue of HUD toasts / reward popups with hold and fade timing. No allocations after
    /// construction; the oldest entry is dropped when the queue is full. Identical texts pushed within
    /// <see cref="MergeWindowS"/> are merged (counter incremented, hold restarted without a new fade-in) so a
    /// burst of near misses reads as "NEAR MISS ×4" instead of four overlapping labels.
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

        public void Push(string text, float now, ToastKind kind = ToastKind.Info, long amount = 0) => Push(text, now, kind, amount, false, 0f, 0f);

        /// <summary>Push with the panel position (px) of the event, from which the popup flies in. A merged one stays where it is.</summary>
        public void Push(string text, float now, ToastKind kind, long amount, float originX, float originY) => Push(text, now, kind, amount, true, originX, originY);

        void Push(string text, float now, ToastKind kind, long amount, bool hasOrigin, float originX, float originY)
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
                    // Hold again from here, but without a second fade-in: a merged popup that is already up stays up
                    // (restarting at age 0 would blink it out on every near miss of a burst).
                    n.Age = MathUtil.Min(n.Age, MathUtil.Max(0f, FadeInS));
                    n.StartTime = now - n.Age;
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
            slots[idx] = new Toast { Active = true, Text = text, Kind = kind, Amount = amount, StartTime = now, FirstTime = now, Alpha = 0f, Age = 0f, Repeats = 1, HasOrigin = hasOrigin, OriginX = originX, OriginY = originY };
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
                t.FlyAge = MathUtil.Max(0f, now - t.FirstTime);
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
