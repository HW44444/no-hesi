using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Keyboard / gamepad focus movement for menus built from <see cref="UiStyle.MakeButton"/> elements.
    /// A controller pushes a focus group (its buttons in reading order plus a cancel action); this helper
    /// polls the legacy Input Manager each frame (unscaled time, so it works while paused): up/down/left/right
    /// keys, d-pad and left stick move the highlight, Submit (Enter / Space / gamepad A) invokes the button's
    /// stored action, Cancel (Escape / Backspace / gamepad B) invokes the group's cancel. The highlighted
    /// element also receives panel focus so Tab and mouse focus stay consistent. Only the topmost group is
    /// active, so a settings dialog over the pause menu captures the input until it closes.
    /// </summary>
    public sealed class UiNavigation : MonoBehaviour
    {
        /// <summary>One navigable screen: ordered focusables and what Cancel does.</summary>
        public sealed class FocusGroup
        {
            public readonly List<VisualElement> Items = new List<VisualElement>(32);
            public Action OnCancel;
            public int Index;
            public string Name = "";
        }

        [Header("Axes (InputManager names; missing axes are ignored)")]
        [Tooltip("Horizontal axis used for left/right movement (sticks and d-pad on most pads).")] public string horizontalAxis = "Horizontal";
        [Tooltip("Vertical axis used for up/down movement.")] public string verticalAxis = "Vertical";
        [Tooltip("Axis magnitude that counts as a press.")] [Range(0.2f, 0.95f)] public float axisThreshold = 0.6f;

        [Header("Buttons")]
        [Tooltip("Gamepad button that confirms (A on Xbox pads).")] public KeyCode joySubmit = KeyCode.JoystickButton0;
        [Tooltip("Gamepad button that cancels/backs out (B on Xbox pads).")] public KeyCode joyCancel = KeyCode.JoystickButton1;
        [Tooltip("Second gamepad cancel button (Start, so the pause button also closes the pause menu).")] public KeyCode joyCancelAlt = KeyCode.JoystickButton7;
        [Tooltip("Keyboard keys that confirm.")] public KeyCode keySubmit = KeyCode.Return, keySubmitAlt = KeyCode.Space, keySubmitAlt2 = KeyCode.KeypadEnter;
        [Tooltip("Keyboard keys that cancel.")] public KeyCode keyCancel = KeyCode.Escape, keyCancelAlt = KeyCode.Backspace;

        [Header("Repeat")]
        [Tooltip("Delay before a held direction starts repeating (s, unscaled).")] public float repeatDelayS = 0.4f;
        [Tooltip("Interval between repeats while held (s, unscaled).")] public float repeatIntervalS = 0.12f;
        [Tooltip("Columns per row for grids; groups can override per push (0 = treat as a vertical list).")] public int defaultColumns = 0;
        [Tooltip("Suppress UI Toolkit's own axis-driven focus navigation so the highlight never moves twice per press.")] public bool suppressBuiltInNavigation = true;
        [Tooltip("Fraction of a slider's range moved per left/right press while it is highlighted.")] [Range(0.01f, 0.5f)] public float sliderStepFraction = 0.05f;

        readonly List<FocusGroup> stack = new List<FocusGroup>(8);
        readonly Dictionary<FocusGroup, int> columnsByGroup = new Dictionary<FocusGroup, int>();
        float heldTimer;
        int heldDir;       // -1 up, +1 down, -2 left, +2 right, 0 none
        bool suppressed;

        /// <summary>
        /// While true no navigation input is read (the Settings screen sets it during "press a key" capture so the
        /// captured key does not also move the highlight, submit or cancel).
        /// </summary>
        public bool Suspended { get; set; }

        public FocusGroup Active => stack.Count > 0 ? stack[stack.Count - 1] : null;
        public int Depth => stack.Count;

        void OnEnable()
        {
            if (suppressBuiltInNavigation) TrySuppressBuiltIn();
        }

        void TrySuppressBuiltIn()
        {
            if (suppressed) return;
            var root = UiRoot.Current != null ? UiRoot.Current.Root : null;
            if (root == null) return;
            root.RegisterCallback<NavigationMoveEvent>(evt => { if (stack.Count > 0) IgnoreNavigation(root, evt); }, TrickleDown.TrickleDown);
            suppressed = true;
        }

        /// <summary>
        /// Stops the panel's own focus navigation for one event. Unity 2023.2+ / 6 replaced
        /// EventBase.PreventDefault (obsolete there) with FocusController.IgnoreEvent; older editors only
        /// have PreventDefault. Unity defines the version symbol itself.
        /// </summary>
        static void IgnoreNavigation(VisualElement root, EventBase evt)
        {
#if UNITY_2023_2_OR_NEWER
            root.focusController?.IgnoreEvent(evt);
#else
            evt.PreventDefault();
#endif
            evt.StopPropagation();
        }

        /// <summary>Pushes a new group; the first item is highlighted. Returns it so the caller can pop it later.</summary>
        public FocusGroup Push(string groupName, Action onCancel, int columns = 0)
        {
            var g = new FocusGroup { OnCancel = onCancel, Name = groupName ?? "" };
            stack.Add(g);
            columnsByGroup[g] = columns > 0 ? columns : defaultColumns;
            if (!suppressed) TrySuppressBuiltIn();
            return g;
        }

        public void Pop(FocusGroup g)
        {
            if (g == null) return;
            Unhighlight(g);
            stack.Remove(g);
            columnsByGroup.Remove(g);
            var a = Active;
            if (a != null) Highlight(a);
        }

        /// <summary>Adds an element to a group (order = navigation order). Focusable elements only.</summary>
        public void Add(FocusGroup g, VisualElement e)
        {
            if (g == null || e == null) return;
            g.Items.Add(e);
            if (g.Items.Count == 1 && g == Active) Highlight(g);
        }

        /// <summary>Removes every item (e.g. before a list is rebuilt).</summary>
        public void ClearItems(FocusGroup g)
        {
            if (g == null) return;
            Unhighlight(g);
            g.Items.Clear();
            g.Index = 0;
        }

        public void SetIndex(FocusGroup g, int index)
        {
            if (g == null || g.Items.Count == 0) return;
            Unhighlight(g);
            g.Index = Mathf.Clamp(index, 0, g.Items.Count - 1);
            if (g == Active) Highlight(g);
        }

        public VisualElement Highlighted(FocusGroup g) => g != null && g.Items.Count > 0 && g.Index >= 0 && g.Index < g.Items.Count ? g.Items[g.Index] : null;

        void Update()
        {
            var g = Active;
            if (g == null || Suspended) { heldDir = 0; return; }
            float dt = Time.unscaledDeltaTime;

            int dir = ReadDirection();
            if (dir != 0)
            {
                if (dir != heldDir) { heldDir = dir; heldTimer = repeatDelayS; Move(g, dir); }
                else
                {
                    heldTimer -= dt;
                    if (heldTimer <= 0f) { heldTimer = repeatIntervalS; Move(g, dir); }
                }
            }
            else heldDir = 0;

            if (Input.GetKeyDown(keySubmit) || Input.GetKeyDown(keySubmitAlt) || Input.GetKeyDown(keySubmitAlt2) || Input.GetKeyDown(joySubmit)) Submit(g);
            else if (Input.GetKeyDown(keyCancel) || Input.GetKeyDown(keyCancelAlt) || Input.GetKeyDown(joyCancel) || Input.GetKeyDown(joyCancelAlt)) g.OnCancel?.Invoke();
        }

        int ReadDirection()
        {
            bool up = Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W);
            bool down = Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S);
            bool left = Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A);
            bool right = Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D);
            float v = SafeAxis(verticalAxis), h = SafeAxis(horizontalAxis);
            if (v > axisThreshold) up = true; else if (v < -axisThreshold) down = true;
            if (h > axisThreshold) right = true; else if (h < -axisThreshold) left = true;
            if (up) return -1;
            if (down) return 1;
            if (left) return -2;
            if (right) return 2;
            return 0;
        }

        static float SafeAxis(string axis)
        {
            if (string.IsNullOrEmpty(axis)) return 0f;
            try { return Input.GetAxisRaw(axis); } catch (Exception) { return 0f; }
        }

        void Move(FocusGroup g, int dir)
        {
            int n = g.Items.Count;
            if (n == 0) return;
            int columns = columnsByGroup.TryGetValue(g, out var c) ? c : 0;
            // Left/right on a highlighted slider nudges its value instead of moving the highlight.
            if (columns <= 1 && (dir == -2 || dir == 2) && Highlighted(g) is Slider slider)
            {
                float range = slider.highValue - slider.lowValue;
                slider.value = Mathf.Clamp(slider.value + Mathf.Sign(dir) * range * sliderStepFraction, slider.lowValue, slider.highValue);
                return;
            }
            int step;
            if (columns > 1)
            {
                step = dir == -1 ? -columns : dir == 1 ? columns : dir == -2 ? -1 : 1;
            }
            else step = dir < 0 ? -1 : 1;
            int start = g.Index;
            int next = start;
            // Skip disabled or hidden items (bounded loop so a fully disabled group cannot spin).
            for (int tries = 0; tries < n; tries++)
            {
                next = ((next + step) % n + n) % n;
                var e = g.Items[next];
                if (e != null && e.enabledSelf && e.resolvedStyle.display != DisplayStyle.None) break;
            }
            SetIndex(g, next);
        }

        void Submit(FocusGroup g)
        {
            var e = Highlighted(g);
            if (e == null || !e.enabledSelf) return;
            if (e.userData is Action a) { a.Invoke(); return; }
            if (e is Toggle t) { t.value = !t.value; return; }
            using (var evt = NavigationSubmitEvent.GetPooled()) { evt.target = e; e.SendEvent(evt); }
        }

        void Highlight(FocusGroup g)
        {
            var e = Highlighted(g);
            if (e == null) return;
            UiStyle.SetHighlight(e, true);
            if (e.panel == null) return;
            e.Focus();
            // Keep the highlight on screen when the screen scrolls (Settings, Shop).
            for (var p = e.hierarchy.parent; p != null; p = p.hierarchy.parent)
            {
                if (p is ScrollView scroll)
                {
                    // Only once both have been laid out: before the first layout pass their rectangles are NaN.
                    var view = scroll.contentViewport != null ? scroll.contentViewport.layout : default;
                    var item = e.layout;
                    bool laidOut = view.height > 0f && item.height > 0f && !float.IsNaN(view.height) && !float.IsNaN(item.y);
                    if (laidOut && scroll.contentContainer != null && scroll.contentContainer.Contains(e)) scroll.ScrollTo(e);
                    break;
                }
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
