using System;
using System.Collections.Generic;
using NoHesi.Core.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Keyboard / gamepad navigation for menus built from <see cref="UiStyle"/> controls. A controller pushes a
    /// focus group (its controls plus a cancel action); this component polls the legacy Input Manager each frame
    /// (unscaled time, so it works while paused): arrow keys / WASD, the d-pad and the left stick move the
    /// highlight, Submit (Enter / Space / gamepad A) activates the highlighted control, Cancel (Escape /
    /// Backspace / gamepad B / Start) runs the group's cancel action. Only the topmost group is active, so a
    /// dialog over the pause menu owns the input until it closes.
    /// <para>
    /// Movement is spatial: the highlight goes to the nearest usable control in the pressed direction, judged
    /// from the laid-out rectangles (<see cref="FocusNavMath"/>), so tab rows, card grids and two-column forms
    /// behave the way they look; before the first layout pass and for controls with nothing in that direction it
    /// falls back to reading order.
    /// </para>
    /// <para>
    /// This component is the only thing that acts on navigation input. UI Toolkit's event system (its own or the
    /// uGUI one) also turns the Input Manager's Submit / Cancel / Horizontal / Vertical into navigation events for
    /// the panel-focused element, and Button and Toggle act on NavigationSubmitEvent; those events are swallowed
    /// at the root while a group is active, otherwise every Enter / gamepad A press would be delivered twice.
    /// </para>
    /// <para>
    /// A newly pushed group ignores input until its lock-out has passed and every navigation control has been
    /// released (<see cref="NavInputGate"/>): the keys still held from the ride (Space brake, A / D steering) and
    /// the press that opened the screen never act on it. The same holds for a group that becomes active again
    /// because the dialog above it closed: the press that closed the dialog does nothing underneath.
    /// </para>
    /// </summary>
    public sealed class UiNavigation : MonoBehaviour
    {
        /// <summary>One navigable screen: its focusables in reading order and what Cancel does.</summary>
        public sealed class FocusGroup
        {
            public readonly List<VisualElement> Items = new List<VisualElement>(32);
            public Action OnCancel;
            public int Index;
            public string Name = "";
            /// <summary>Columns of the reading-order fallback (≤ 1 = a list). Spatial movement ignores it.</summary>
            public int Columns;
            internal readonly NavInputGate Gate = new NavInputGate();
        }

        [Header("Axes (InputManager names; a leading '-' inverts, missing axes are ignored)")]
        [Tooltip("Horizontal axis used for left/right movement (left stick and keys in the project's Input Manager).")] public string horizontalAxis = "Horizontal";
        [Tooltip("Vertical axis used for up/down movement (positive = up).")] public string verticalAxis = "Vertical";
        [Tooltip("D-pad horizontal axis (positive = right). The d-pad is joystick axis 6 on XInput pads: the Input Manager's 'JoyAxis6'.")] public string dpadHorizontalAxis = "JoyAxis6";
        [Tooltip("D-pad vertical axis (positive = up). Joystick axis 7 on XInput pads: 'JoyAxis7', the axis the wheelie-assist / units toggles are bound to.")] public string dpadVerticalAxis = "JoyAxis7";
        [Tooltip("Axis magnitude that counts as a press.")] [Range(0.2f, 0.95f)] public float axisThreshold = 0.6f;
        [Tooltip("An axis is only read once it has been seen below this magnitude (at rest). Keeps a trigger or throttle lever that rests at ±1 on the d-pad's axis number from holding a direction forever.")] [Range(0.05f, 0.5f)] public float axisRestBelow = 0.2f;

        [Header("Buttons")]
        [Tooltip("Gamepad button that confirms (A on Xbox pads).")] public KeyCode joySubmit = KeyCode.JoystickButton0;
        [Tooltip("Gamepad button that cancels/backs out (B on Xbox pads).")] public KeyCode joyCancel = KeyCode.JoystickButton1;
        [Tooltip("Second gamepad cancel button (Start, so the pause button also closes the pause menu).")] public KeyCode joyCancelAlt = KeyCode.JoystickButton7;
        [Tooltip("Keyboard keys that confirm.")] public KeyCode keySubmit = KeyCode.Return, keySubmitAlt = KeyCode.Space, keySubmitAlt2 = KeyCode.KeypadEnter;
        [Tooltip("Keyboard keys that cancel.")] public KeyCode keyCancel = KeyCode.Escape, keyCancelAlt = KeyCode.Backspace;

        [Header("Repeat")]
        [Tooltip("Delay before a held direction starts repeating (s, unscaled).")] public float repeatDelayS = 0.4f;
        [Tooltip("Interval between repeats while held (s, unscaled).")] public float repeatIntervalS = 0.12f;
        [Tooltip("Columns of the reading-order fallback for groups that do not give their own (0 = a vertical list). Only used before the first layout pass; movement is spatial after it.")] public int defaultColumns = 0;
        [Tooltip("Fraction of a slider's range moved per left/right press while it is highlighted.")] [Range(0.01f, 0.5f)] public float sliderStepFraction = 0.05f;

        [Header("Behaviour")]
        [Tooltip("Swallow UI Toolkit's own move / submit / cancel navigation events while a focus group is active. This component polls the Input Manager itself; with this off every Enter / gamepad A press acts twice (once here, once through the focused Button's NavigationSubmitEvent).")] public bool suppressBuiltInNavigation = true;
        [Tooltip("Seconds a newly opened screen ignores navigation input (unscaled). It also waits until every navigation / submit / cancel control is released, so keys held from the ride or the press that opened the screen do not act on it. Screens can ask for longer (run summary).")] public float inputLockoutS = 0.15f;

        readonly List<FocusGroup> stack = new List<FocusGroup>(8);
        readonly NavRepeat repeat = new NavRepeat();
        NavRect[] rects = new NavRect[64];
        bool[] usable = new bool[64];
        VisualElement hookedRoot;
        bool pendingFocus, pendingReveal;
        bool suspended;
        bool sendingOwnSubmit;
        readonly bool[] axisSeenAtRest = new bool[4];

        /// <summary>
        /// While true no navigation input is read (the Settings screen sets it during "press a key" capture so the
        /// captured key does not also move the highlight, submit or cancel). When it goes back to false the active
        /// group waits for every navigation control to be released, so a stick still deflected from the capture is
        /// not a new press.
        /// </summary>
        public bool Suspended
        {
            get => suspended;
            set
            {
                if (suspended && !value) Active?.Gate.Close(0f);
                suspended = value;
            }
        }

        public FocusGroup Active => stack.Count > 0 ? stack[stack.Count - 1] : null;
        public int Depth => stack.Count;

        /// <summary>True once the group accepts input (its lock-out has passed and the controls were released).</summary>
        public bool IsArmed(FocusGroup g) => g != null && g.Gate.Armed;

        void OnEnable() { HookRoot(); }
        void OnDisable() { UnhookRoot(); }

        // ------------------------------------------------------------------ built-in navigation

        void HookRoot()
        {
            if (hookedRoot != null) return;
            var root = UiRoot.Current != null ? UiRoot.Current.Root : null;
            if (root == null) return;
            hookedRoot = root;
            root.RegisterCallback<NavigationMoveEvent>(OnBuiltInMove, TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationSubmitEvent>(OnBuiltInSubmit, TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationCancelEvent>(OnBuiltInCancel, TrickleDown.TrickleDown);
            root.RegisterCallback<FocusInEvent>(OnPanelFocusIn, TrickleDown.TrickleDown);
        }

        void UnhookRoot()
        {
            if (hookedRoot == null) return;
            hookedRoot.UnregisterCallback<NavigationMoveEvent>(OnBuiltInMove, TrickleDown.TrickleDown);
            hookedRoot.UnregisterCallback<NavigationSubmitEvent>(OnBuiltInSubmit, TrickleDown.TrickleDown);
            hookedRoot.UnregisterCallback<NavigationCancelEvent>(OnBuiltInCancel, TrickleDown.TrickleDown);
            hookedRoot.UnregisterCallback<FocusInEvent>(OnPanelFocusIn, TrickleDown.TrickleDown);
            hookedRoot = null;
        }

        bool Swallows => suppressBuiltInNavigation && stack.Count > 0;

        void OnBuiltInMove(NavigationMoveEvent evt) { if (Swallows) IgnoreNavigation(evt); }
        void OnBuiltInCancel(NavigationCancelEvent evt) { if (Swallows) IgnoreNavigation(evt); }

        // Also swallowed while Suspended: during a rebinding capture the panel-focused binding button would
        // otherwise restart the capture on the very Enter / gamepad A press that is being captured.
        void OnBuiltInSubmit(NavigationSubmitEvent evt) { if (Swallows && !sendingOwnSubmit) IgnoreNavigation(evt); }

        /// <summary>
        /// Stops one of the panel's navigation events before it reaches its target. Unity 2023.2+ / 6 replaced
        /// EventBase.PreventDefault (obsolete there) with FocusController.IgnoreEvent for the focus change that
        /// follows a move event; older editors only have PreventDefault. Unity defines the version symbol itself.
        /// </summary>
        void IgnoreNavigation(EventBase evt)
        {
#if UNITY_2023_2_OR_NEWER
            if (hookedRoot != null) hookedRoot.focusController?.IgnoreEvent(evt);
#else
            evt.PreventDefault();
#endif
            evt.StopPropagation();
        }

        /// <summary>
        /// Panel focus moved without this component (a mouse click on a control, Tab): the highlight follows it
        /// inside the active group, and focus that escaped to a covered screen is brought back.
        /// </summary>
        void OnPanelFocusIn(FocusInEvent evt)
        {
            var g = Active;
            if (g == null || !(evt.target is VisualElement target)) return;
            for (var p = target; p != null; p = p.hierarchy.parent)
            {
                int idx = g.Items.IndexOf(p);
                if (idx < 0) continue;
                if (idx != g.Index)
                {
                    UiStyle.SetHighlight(Highlighted(g), false);
                    g.Index = idx;
                    UiStyle.SetHighlight(p, true);
                }
                return;
            }
            for (int s = 0; s < stack.Count - 1; s++)
            {
                if (stack[s].Items.Contains(target)) { pendingFocus = true; return; }
            }
        }

        // ------------------------------------------------------------------ groups

        /// <summary>
        /// Pushes a new group on top; the previous one loses its highlight until this one is popped. The first
        /// usable item added is highlighted. <paramref name="columns"/> only shapes the reading-order fallback;
        /// <paramref name="lockoutS"/> &lt; 0 uses <see cref="inputLockoutS"/>. Returns the group for
        /// <see cref="Add"/> / <see cref="Pop"/>.
        /// </summary>
        public FocusGroup Push(string groupName, Action onCancel, int columns = 0, float lockoutS = -1f)
        {
            var previous = Active;
            if (previous != null) Unhighlight(previous);
            var g = new FocusGroup { OnCancel = onCancel, Name = groupName ?? "", Columns = columns > 0 ? columns : defaultColumns };
            g.Gate.Close(lockoutS >= 0f ? lockoutS : inputLockoutS);
            stack.Add(g);
            HookRoot();
            return g;
        }

        public void Pop(FocusGroup g)
        {
            if (g == null) return;
            bool wasActive = g == Active;
            Unhighlight(g);
            stack.Remove(g);
            var a = Active;
            if (a == null || !wasActive) return;
            // The press that closed the dialog is still down this frame (and a stick may still be deflected): the screen
            // underneath takes nothing until every navigation control has been released, like a newly opened one.
            a.Gate.Close(0f);
            a.Index = FirstUsable(a, a.Index);
            Highlight(a);
        }

        /// <summary>Changes the reading-order fallback's column count (0 = a list).</summary>
        public void SetColumns(FocusGroup g, int columns) { if (g != null) g.Columns = columns > 0 ? columns : defaultColumns; }

        /// <summary>
        /// Adds an element to a group (order = reading order). Focusable elements only. The highlight starts on the
        /// first item and moves on to the first usable one while the items before it are disabled or hidden.
        /// </summary>
        public void Add(FocusGroup g, VisualElement e)
        {
            if (g == null || e == null) return;
            g.Items.Add(e);
            if (g != Active) return;
            int n = g.Items.Count;
            if (n == 1) { g.Index = 0; Highlight(g); return; }
            if (!IsUsable(Highlighted(g)) && IsUsable(e))
            {
                Unhighlight(g);
                g.Index = n - 1;
                Highlight(g);
            }
        }

        /// <summary>Removes every item (before a list is rebuilt). The group keeps its place and its input lock-out state.</summary>
        public void ClearItems(FocusGroup g)
        {
            if (g == null) return;
            Unhighlight(g);
            g.Items.Clear();
            g.Index = 0;
        }

        /// <summary>
        /// Moves the highlight to an index (clamped), or to the next usable item after it when that one is
        /// disabled or hidden. Call it after a rebuild with the index remembered before <see cref="ClearItems"/>
        /// to keep the highlight where the player left it.
        /// </summary>
        public void SetIndex(FocusGroup g, int index)
        {
            if (g == null || g.Items.Count == 0) return;
            Unhighlight(g);
            g.Index = FirstUsable(g, index);
            if (g == Active) Highlight(g);
        }

        public VisualElement Highlighted(FocusGroup g) => g != null && g.Index >= 0 && g.Index < g.Items.Count ? g.Items[g.Index] : null;

        static bool IsUsable(VisualElement e) => e != null && e.enabledSelf && (e.panel == null || e.resolvedStyle.display != DisplayStyle.None);

        int FirstUsable(FocusGroup g, int preferred)
        {
            int n = g.Items.Count;
            if (n == 0) return 0;
            FillUsable(g);
            return Mathf.Max(0, FocusNavMath.FirstEnabled(usable, n, preferred));
        }

        void FillUsable(FocusGroup g)
        {
            int n = g.Items.Count;
            if (usable.Length < n) { usable = new bool[Mathf.NextPowerOfTwo(n)]; rects = new NavRect[usable.Length]; }
            for (int i = 0; i < n; i++) usable[i] = IsUsable(g.Items[i]);
        }

        // ------------------------------------------------------------------ input

        void Update()
        {
            var g = Active;
            if (g == null || Suspended) { repeat.Reset(); return; }
            if (pendingFocus) { pendingFocus = false; Highlight(g); }
            else if (pendingReveal) Reveal(Highlighted(g));

            float dt = Time.unscaledDeltaTime;
            repeat.DelayS = repeatDelayS; repeat.IntervalS = repeatIntervalS;
            NavDirection dir = ReadDirection();
            if (!g.Gate.Step(dt, dir != NavDirection.None || SubmitHeld() || CancelHeld()))
            {
                repeat.Prime(dir);
                return;
            }

            NavDirection move = repeat.Step(dir, dt);
            if (move != NavDirection.None) Move(g, move);

            if (Input.GetKeyDown(keySubmit) || Input.GetKeyDown(keySubmitAlt) || Input.GetKeyDown(keySubmitAlt2) || Input.GetKeyDown(joySubmit)) Submit(g);
            else if (Input.GetKeyDown(keyCancel) || Input.GetKeyDown(keyCancelAlt) || Input.GetKeyDown(joyCancel) || Input.GetKeyDown(joyCancelAlt)) g.OnCancel?.Invoke();
        }

        bool SubmitHeld() => Input.GetKey(keySubmit) || Input.GetKey(keySubmitAlt) || Input.GetKey(keySubmitAlt2) || Input.GetKey(joySubmit);
        bool CancelHeld() => Input.GetKey(keyCancel) || Input.GetKey(keyCancelAlt) || Input.GetKey(joyCancel) || Input.GetKey(joyCancelAlt);

        NavDirection ReadDirection()
        {
            bool up = Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W);
            bool down = Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S);
            bool left = Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A);
            bool right = Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D);
            float v = Axis(verticalAxis, 0), h = Axis(horizontalAxis, 1);
            float dv = Axis(dpadVerticalAxis, 2), dh = Axis(dpadHorizontalAxis, 3);
            if (v > axisThreshold || dv > axisThreshold) up = true; else if (v < -axisThreshold || dv < -axisThreshold) down = true;
            if (h > axisThreshold || dh > axisThreshold) right = true; else if (h < -axisThreshold || dh < -axisThreshold) left = true;
            if (up) return NavDirection.Up;
            if (down) return NavDirection.Down;
            if (left) return NavDirection.Left;
            if (right) return NavDirection.Right;
            return NavDirection.None;
        }

        /// <summary>
        /// An axis value, or 0 until the axis has been seen at rest once. On pads and wheels whose axis 6 / 7 is not
        /// a d-pad (a trigger or throttle lever resting at ±1) the axis would otherwise read as a direction held
        /// forever and no menu would ever accept input. LegacyInputSource.SafeAxis remembers axes the Input Manager
        /// does not define, so a missing one costs nothing per frame.
        /// </summary>
        float Axis(string axisName, int slot)
        {
            float value = LegacyInputSource.SafeAxis(axisName);
            if (!axisSeenAtRest[slot])
            {
                if (Mathf.Abs(value) > axisRestBelow) return 0f;
                axisSeenAtRest[slot] = true;
            }
            return value;
        }

        // ------------------------------------------------------------------ actions (also callable by tests / other input backends)

        /// <summary>Moves the active group's highlight one step. Returns false when there is no active group or nowhere to go.</summary>
        public bool MoveActive(NavDirection dir)
        {
            var g = Active;
            if (g == null || dir == NavDirection.None) return false;
            int before = g.Index;
            var item = Highlighted(g);
            Move(g, dir);
            return g.Index != before || item is Slider;
        }

        /// <summary>Activates the active group's highlighted control (what Enter / gamepad A does).</summary>
        public void SubmitActive() { var g = Active; if (g != null) Submit(g); }

        /// <summary>Runs the active group's cancel action (what Escape / gamepad B does).</summary>
        public void CancelActive() { var g = Active; if (g != null) g.OnCancel?.Invoke(); }

        void Move(FocusGroup g, NavDirection dir)
        {
            int n = g.Items.Count;
            if (n == 0) return;
            // Left/right on a highlighted slider nudges its value instead of moving the highlight.
            if ((dir == NavDirection.Left || dir == NavDirection.Right) && Highlighted(g) is Slider slider && slider.enabledSelf)
            {
                float range = slider.highValue - slider.lowValue;
                float sign = dir == NavDirection.Right ? 1f : -1f;
                slider.value = Mathf.Clamp(slider.value + sign * range * sliderStepFraction, slider.lowValue, slider.highValue);
                NoHesi.Audio.UiAudio.Focus();
                return;
            }
            FillUsable(g);
            for (int i = 0; i < n; i++) rects[i] = RectOf(g.Items[i]);
            int current = Mathf.Clamp(g.Index, 0, n - 1);
            int next = FocusNavMath.Next(rects, usable, n, current, dir, g.Columns);
            if (next < 0 || next == g.Index) return;
            Unhighlight(g);
            g.Index = next;
            Highlight(g);
            NoHesi.Audio.UiAudio.Focus();
        }

        /// <summary>
        /// Panel rectangle of a control for spatial movement. Inside a ScrollView the rectangle is cut to the
        /// viewport, and a control scrolled out of view becomes a sliver just outside the edge it left through:
        /// content that continues below the view must not look as if it lay under the buttons beneath the list.
        /// </summary>
        static NavRect RectOf(VisualElement e)
        {
            if (e == null || e.panel == null) return default;
            Rect r = e.worldBound;
            if (float.IsNaN(r.width) || float.IsNaN(r.height) || r.width <= 0f || r.height <= 0f) return default;
            for (var p = e.hierarchy.parent; p != null; p = p.hierarchy.parent)
            {
                if (!(p is ScrollView scroll) || scroll.contentViewport == null) continue;
                Rect view = scroll.contentViewport.worldBound;
                if (float.IsNaN(view.height) || view.height <= 0f) break;
                float y0 = Mathf.Clamp(r.yMin, view.yMin, view.yMax), y1 = Mathf.Clamp(r.yMax, view.yMin, view.yMax);
                if (y1 - y0 < 1f)
                {
                    if (r.center.y < view.center.y) { y0 = view.yMin - 1f; y1 = view.yMin; }
                    else { y0 = view.yMax; y1 = view.yMax + 1f; }
                }
                return new NavRect(r.xMin, y0, r.width, y1 - y0);
            }
            return new NavRect(r.xMin, r.yMin, r.width, r.height);
        }

        void Submit(FocusGroup g)
        {
            var e = Highlighted(g);
            if (!IsUsable(e)) return;
            NoHesi.Audio.UiAudio.Click();
            if (e.userData is Action a) { a.Invoke(); return; }
            if (e is Toggle t) { t.value = !t.value; return; }
            // Any other control gets the panel's own submit event (let through the swallowing callback).
            sendingOwnSubmit = true;
            try
            {
                using (var evt = NavigationSubmitEvent.GetPooled()) { evt.target = e; e.SendEvent(evt); }
            }
            finally { sendingOwnSubmit = false; }
        }

        void Highlight(FocusGroup g)
        {
            var e = Highlighted(g);
            pendingReveal = false;
            if (e == null) return;
            UiStyle.SetHighlight(e, true);
            // Not in the panel yet (screens add their controls before attaching the overlay): focus it next frame.
            if (e.panel == null) { pendingFocus = true; return; }
            if (e.focusController == null || e.focusController.focusedElement != e) e.Focus();
            Reveal(e);
        }

        /// <summary>
        /// Keeps the highlight on screen when the screen scrolls (Settings, Shop, Garage). Scrolls to the largest
        /// container of the control that still fits the view (its card or row), not just to the control: the text of
        /// a shop card sits above its button and has nothing focusable to scroll it back into view. Before the first
        /// layout pass the rectangles are NaN, so it is tried again on the next frames until they are known.
        /// </summary>
        void Reveal(VisualElement e)
        {
            pendingReveal = false;
            if (e == null || e.panel == null) return;
            for (var p = e.hierarchy.parent; p != null; p = p.hierarchy.parent)
            {
                if (!(p is ScrollView scroll)) continue;
                var content = scroll.contentContainer;
                if (content == null || scroll.contentViewport == null || !content.Contains(e)) return;
                float view = scroll.contentViewport.layout.height;
                if (!(view > 0f) || !(e.layout.height > 0f)) { pendingReveal = true; return; }   // also catches NaN
                var target = e;
                for (var q = e.hierarchy.parent; q != null && q != content && q.layout.height <= view; q = q.hierarchy.parent) target = q;
                scroll.ScrollTo(target);
                return;
            }
        }

        void Unhighlight(FocusGroup g)
        {
            var e = Highlighted(g);
            if (e == null) return;
            UiStyle.SetHighlight(e, false);
            if (e.panel != null && e.panel.focusController != null && e.panel.focusController.focusedElement == e) e.Blur();
        }
    }
}
