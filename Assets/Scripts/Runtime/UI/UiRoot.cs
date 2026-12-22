using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Owns the single runtime UI Toolkit document of a scene. Makes its own <see cref="PanelSettings"/>, a copy of the
    /// generated Resources/NoHesiPanelSettings asset when that exists and a new one otherwise
    /// (scale with screen size, 1920×1080 reference, match 0.5), loads the default runtime theme from Resources
    /// (Assets/Resources/UnityDefaultRuntimeTheme.tss; every element additionally carries explicit inline styles
    /// from <see cref="UiStyle"/>, including the parts of sliders, toggles and scroll views, so the UI is
    /// usable even when the theme asset is missing),
    /// and exposes the root plus named full-screen layers (HUD below menus below toasts). Also attaches the
    /// <see cref="UiNavigation"/> keyboard/gamepad focus helper and, when the uGUI package is present, a
    /// legacy EventSystem + StandaloneInputModule (resolved by reflection so the Runtime assembly never depends
    /// on it; UI Toolkit's own runtime event system takes over when it is absent). Either event system only
    /// delivers the pointer: its keyboard / gamepad navigation events are swallowed by UiNavigation while a menu
    /// is open.
    /// Works with no inspector wiring: <see cref="EnsureExists"/> finds or creates one.
    /// </summary>
    [DefaultExecutionOrder(-350)]
    public sealed class UiRoot : MonoBehaviour
    {
        /// <summary>Resources name of the PanelSettings asset the editor generates (No Hesi > Generate Build Support Assets, and before every player build).</summary>
        public const string PanelSettingsResource = "NoHesiPanelSettings";

        public static UiRoot Current { get; private set; }

        [Header("Panel")]
        [Tooltip("Reference resolution for ScaleWithScreenSize (design: 1920×1080).")] public Vector2Int referenceResolution = new Vector2Int(1920, 1080);
        [Tooltip("Width/height match for ScaleWithScreenSize (0 = match width, 1 = match height).")] [Range(0f, 1f)] public float match = 0.5f;
        [Tooltip("Sort order of the panel among other UI documents.")] public float sortingOrder = 0f;
        [Tooltip("Resources path of a PanelSettings asset the panel is copied from (the generated NoHesiPanelSettings, which brings its theme and shader references). Not found or empty = the panel is created from scratch, and Unity logs a 'No Theme Style Sheet' warning that the next line makes untrue.")] public string panelSettingsResourcePath = PanelSettingsResource;
        [Tooltip("Resources path of the ThemeStyleSheet (the project ships Assets/Resources/UnityDefaultRuntimeTheme.tss). Not found → null theme and a warning; the inline styles keep every control usable.")] public string themeResourcePath = "UnityDefaultRuntimeTheme";
        [Tooltip("Keep the document alive across scene loads (off: each scene bootstrap creates its own).")] public bool persistAcrossScenes = false;

        [Header("Font")]
        [Tooltip("Built-in font tried first (Unity 2022+ ships LegacyRuntime.ttf).")] public string builtinFontPrimary = "LegacyRuntime.ttf";
        [Tooltip("Built-in font tried second (older editors ship Arial.ttf).")] public string builtinFontFallback = "Arial.ttf";
        [Tooltip("Optional Resources path of a custom font (used before the built-ins when it loads).")] public string fontResourcePath = "";

        [Header("Input")]
        [Tooltip("Attach the UiNavigation helper (keyboard/gamepad focus movement for menus).")] public bool createNavigation = true;
        [Tooltip("Create a uGUI EventSystem + StandaloneInputModule by reflection when that package exists and the scene has none.")] public bool createLegacyEventSystem = true;

        UIDocument document;
        PanelSettings panel;
        VisualElement hudLayer, menuLayer, toastLayer;
        Font font;
        UiNavigation navigation;

        public UIDocument Document => document;
        public PanelSettings Panel => panel;
        public VisualElement Root => document != null ? document.rootVisualElement : null;
        /// <summary>Full-screen layer for in-game HUD elements (lowest).</summary>
        public VisualElement HudLayer => hudLayer;
        /// <summary>Full-screen layer for menus and dialogs (above the HUD).</summary>
        public VisualElement MenuLayer => menuLayer;
        /// <summary>Full-screen layer for toasts and popups (top).</summary>
        public VisualElement ToastLayer => toastLayer;
        public Font Font => font;
        public UiNavigation Navigation => navigation;
        public bool IsReady => document != null && document.rootVisualElement != null;

        /// <summary>Returns the live root, creating one when the scene has none.</summary>
        public static UiRoot EnsureExists()
        {
            if (Current != null) return Current;
            var existing = FindFirstObjectByType<UiRoot>();
            if (existing != null) { existing.EnsureBuilt(); return existing; }
            var go = new GameObject("UiRoot");
            return go.AddComponent<UiRoot>();
        }

        void Awake()
        {
            if (Current != null && Current != this) { Destroy(gameObject); return; }
            Current = this;
            if (persistAcrossScenes && transform.parent == null) DontDestroyOnLoad(gameObject);
            EnsureBuilt();
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
            if (panel != null) Destroy(panel);
        }

        void EnsureBuilt()
        {
            if (document != null) return;
            font = LoadFont();
            UiStyle.DefaultFont = font;

            // PanelSettings warns about a missing theme while it is being created, before a theme can be assigned; a copy of
            // the generated asset has one from the start.
            var template = string.IsNullOrEmpty(panelSettingsResourcePath) ? null : Resources.Load<PanelSettings>(panelSettingsResourcePath);
            panel = template != null ? Instantiate(template) : ScriptableObject.CreateInstance<PanelSettings>();
            panel.name = "RuntimePanelSettings";
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = referenceResolution;
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = match;
            panel.sortingOrder = sortingOrder;
            var theme = LoadTheme();
            if (theme != null) panel.themeStyleSheet = theme;

            document = gameObject.GetComponent<UIDocument>();
            if (document == null) document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = panel;

            var root = document.rootVisualElement;
            if (root != null)
            {
                root.name = "no-hesi-root";
                root.pickingMode = PickingMode.Ignore;
                root.style.position = Position.Absolute;
                root.style.left = 0; root.style.top = 0; root.style.right = 0; root.style.bottom = 0;
                UiStyle.ApplyFont(root);
                root.style.color = UiStyle.Text;
                hudLayer = CreateLayer("hud-layer", root);
                menuLayer = CreateLayer("menu-layer", root);
                toastLayer = CreateLayer("toast-layer", root);
                NoHesi.Audio.UiAudio.Attach(root);
            }

            if (createNavigation)
            {
                navigation = gameObject.GetComponent<UiNavigation>();
                if (navigation == null) navigation = gameObject.AddComponent<UiNavigation>();
            }
            if (createLegacyEventSystem) TryCreateLegacyEventSystem();
        }

        /// <summary>Creates an absolute full-screen, non-picking container under the parent (or the root).</summary>
        public VisualElement CreateLayer(string layerName, VisualElement parent = null)
        {
            var layer = new VisualElement { name = layerName, pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.top = 0; layer.style.right = 0; layer.style.bottom = 0;
            (parent ?? Root)?.Add(layer);
            return layer;
        }

        Font LoadFont()
        {
            Font f = null;
            if (!string.IsNullOrEmpty(fontResourcePath))
            {
                try { f = Resources.Load<Font>(fontResourcePath); } catch (Exception) { f = null; }
            }
            if (f == null) f = TryBuiltin(builtinFontPrimary);
            if (f == null) f = TryBuiltin(builtinFontFallback);
            return f;
        }

        static Font TryBuiltin(string resourceName)
        {
            if (string.IsNullOrEmpty(resourceName)) return null;
            try { return Resources.GetBuiltinResource<Font>(resourceName); }
            catch (Exception) { return null; }
        }

        ThemeStyleSheet LoadTheme()
        {
            if (string.IsNullOrEmpty(themeResourcePath)) return null;
            ThemeStyleSheet theme = null;
            try { theme = Resources.Load<ThemeStyleSheet>(themeResourcePath); }
            catch (Exception) { theme = null; }
            if (theme == null) Debug.LogWarning("[UI] Theme style sheet '" + themeResourcePath + "' was not found in Resources; built-in controls fall back to the inline styles of UiStyle.");
            return theme;
        }

        void TryCreateLegacyEventSystem()
        {
            // The uGUI package (UnityEngine.UI) is optional for this project; resolve its types by name so the
            // Runtime assembly compiles without it. UI Toolkit's DefaultEventSystem handles input otherwise.
            var eventSystemType = Type.GetType("UnityEngine.EventSystems.EventSystem, UnityEngine.UI");
            var inputModuleType = Type.GetType("UnityEngine.EventSystems.StandaloneInputModule, UnityEngine.UI");
            if (eventSystemType == null || inputModuleType == null) return;
            if (FindFirstObjectByType(eventSystemType) != null) return;
            var go = new GameObject("EventSystem");
            go.transform.SetParent(transform, false);
            go.AddComponent(eventSystemType);
            go.AddComponent(inputModuleType);
        }
    }

    /// <summary>
    /// Inline styling helpers and the palette: near-black translucent panels, white text, cyan/magenta
    /// accents, red for danger. Every element is styled explicitly, and the internal parts of the built-in
    /// controls (slider tracker and dragger, toggle checkmark, scroll view viewport and scroller) get their
    /// sizes, colours and overflow here as well, so they work with or without the default theme's USS.
    /// </summary>
    public static class UiStyle
    {
        public static readonly Color PanelBg = new Color(0.03f, 0.03f, 0.05f, 0.78f);
        public static readonly Color PanelBgSolid = new Color(0.05f, 0.05f, 0.08f, 0.96f);
        public static readonly Color Overlay = new Color(0f, 0f, 0.02f, 0.62f);
        public static readonly Color Text = Color.white;
        public static readonly Color TextDim = new Color(0.72f, 0.76f, 0.82f, 1f);
        public static readonly Color Cyan = new Color(0.15f, 0.92f, 1f, 1f);
        public static readonly Color Magenta = new Color(1f, 0.22f, 0.78f, 1f);
        public static readonly Color Amber = new Color(1f, 0.72f, 0.12f, 1f);
        public static readonly Color Green = new Color(0.35f, 1f, 0.45f, 1f);
        public static readonly Color Danger = new Color(1f, 0.16f, 0.16f, 1f);
        public static readonly Color PoliceBlue = new Color(0.25f, 0.45f, 1f, 1f);
        public static readonly Color ButtonBg = new Color(0.1f, 0.11f, 0.16f, 0.92f);
        public static readonly Color ButtonBgHover = new Color(0.16f, 0.2f, 0.3f, 0.96f);
        public static readonly Color ButtonBgDisabled = new Color(0.08f, 0.08f, 0.1f, 0.6f);
        public static readonly Color BarTrack = new Color(1f, 1f, 1f, 0.12f);
        public static readonly Color Transparent = new Color(0f, 0f, 0f, 0f);

        /// <summary>Font applied to new elements (set by UiRoot; may be null when no built-in font loads).</summary>
        public static Font DefaultFont;

        public static void ApplyFont(VisualElement e)
        {
            if (DefaultFont == null) return;
            e.style.unityFont = DefaultFont;
            e.style.unityFontDefinition = FontDefinition.FromFont(DefaultFont);
        }

        public static Label MakeLabel(string text, float fontSize, Color color, FontStyle fontStyle = FontStyle.Normal, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.style.fontSize = fontSize;
            l.style.color = color;
            l.style.unityFontStyleAndWeight = fontStyle;
            l.style.unityTextAlign = align;
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            ApplyFont(l);
            return l;
        }

        /// <summary>Panel with translucent background, padding and rounded corners.</summary>
        public static VisualElement MakePanel(float padding, Color background, float radius = 8f)
        {
            var p = new VisualElement { pickingMode = PickingMode.Ignore };
            p.style.backgroundColor = background;
            SetPadding(p, padding);
            SetRadius(p, radius);
            return p;
        }

        public static VisualElement Row(float gap = 0f)
        {
            var r = new VisualElement { pickingMode = PickingMode.Ignore };
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            if (gap > 0f) { r.style.paddingTop = gap * 0.5f; r.style.paddingBottom = gap * 0.5f; }
            return r;
        }

        public static VisualElement Column()
        {
            var c = new VisualElement { pickingMode = PickingMode.Ignore };
            c.style.flexDirection = FlexDirection.Column;
            return c;
        }

        /// <summary>Fixed-size spacer.</summary>
        public static VisualElement Spacer(float width, float height)
        {
            var s = new VisualElement { pickingMode = PickingMode.Ignore };
            s.style.width = width; s.style.height = height;
            s.style.flexShrink = 0;
            return s;
        }

        /// <summary>Flexible spacer that eats the remaining space in a row/column.</summary>
        public static VisualElement Flex()
        {
            var s = new VisualElement { pickingMode = PickingMode.Ignore };
            s.style.flexGrow = 1;
            return s;
        }

        /// <summary>
        /// Button with explicit colours, hover and focus ring. The click action is also stored in userData:
        /// <see cref="UiNavigation"/> invokes it for keyboard / gamepad Submit (the panel's own
        /// NavigationSubmitEvent is swallowed while a focus group is active, so a press acts exactly once).
        /// </summary>
        public static Button MakeButton(string text, Action onClick, float fontSize = 26f, float minWidth = 220f)
        {
            var b = new Button(onClick) { text = text, userData = onClick, focusable = true };
            b.style.fontSize = fontSize;
            b.style.color = Text;
            b.style.backgroundColor = ButtonBg;
            b.style.minWidth = minWidth;
            b.style.height = fontSize * 2.1f;
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            b.style.marginTop = 4; b.style.marginBottom = 4; b.style.marginLeft = 4; b.style.marginRight = 4;
            b.style.paddingLeft = 18; b.style.paddingRight = 18;
            SetRadius(b, 6f);
            SetBorder(b, 2f, Transparent);
            ApplyFont(b);
            b.RegisterCallback<MouseEnterEvent>(_ => { if (b.enabledSelf) b.style.backgroundColor = ButtonBgHover; });
            b.RegisterCallback<MouseLeaveEvent>(_ => { if (b.enabledSelf) b.style.backgroundColor = ButtonBg; });
            RegisterFocusRing(b);
            return b;
        }

        /// <summary>Visual enable/disable (greyed, non-interactive).</summary>
        public static void SetButtonEnabled(Button b, bool enabled)
        {
            b.SetEnabled(enabled);
            b.style.backgroundColor = enabled ? ButtonBg : ButtonBgDisabled;
            b.style.color = enabled ? Text : TextDim;
        }

        // The 2 px border of a control is one ring with three sources: keyboard / gamepad highlight and panel focus
        // (cyan), and a persistent marker such as the active tab (magenta). Each source is kept as a class on the
        // element so that one of them ending (focus moving on) never wipes another (the marker).
        const string HighlightClass = "nohesi-nav-highlight";
        const string FocusedClass = "nohesi-focused";
        const string MarkedClass = "nohesi-marked";

        /// <summary>Keyboard / gamepad highlight of <see cref="UiNavigation"/> (cyan ring).</summary>
        public static void SetHighlight(VisualElement e, bool on)
        {
            if (e == null) return;
            e.EnableInClassList(HighlightClass, on);
            RefreshRing(e);
        }

        /// <summary>Persistent marker ring (magenta): the active tab, the bike a detail panel shows. Survives focus changes.</summary>
        public static void SetMarked(VisualElement e, bool on)
        {
            if (e == null) return;
            e.EnableInClassList(MarkedClass, on);
            RefreshRing(e);
        }

        public static bool IsMarked(VisualElement e) => e != null && e.ClassListContains(MarkedClass);
        public static bool IsHighlighted(VisualElement e) => e != null && e.ClassListContains(HighlightClass);

        static void RegisterFocusRing(VisualElement e)
        {
            e.RegisterCallback<FocusInEvent>(_ => { e.EnableInClassList(FocusedClass, true); RefreshRing(e); });
            e.RegisterCallback<FocusOutEvent>(_ => { e.EnableInClassList(FocusedClass, false); RefreshRing(e); });
        }

        static void RefreshRing(VisualElement e)
        {
            Color c = e.ClassListContains(HighlightClass) || e.ClassListContains(FocusedClass) ? Cyan
                : (e.ClassListContains(MarkedClass) ? Magenta : Transparent);
            SetBorderColor(e, c);
        }

        public static Toggle MakeToggle(string label, bool value, Action<bool> onChange, float fontSize = 24f)
        {
            var t = new Toggle(label) { value = value, focusable = true };
            StyleField(t, fontSize);
            StyleToggleParts(t, fontSize);
            t.RegisterValueChangedCallback(evt => { RefreshToggle(t); onChange?.Invoke(evt.newValue); });
            return t;
        }

        /// <summary>Checkbox box: explicit size, border and a filled centre when on (the default theme only adds its tick image on top).</summary>
        static void StyleToggleParts(Toggle t, float fontSize)
        {
            var box = ToggleBox(t);
            if (box == null) return;
            float size = Mathf.Round(fontSize * 1.15f);
            box.style.width = size; box.style.height = size;
            box.style.minWidth = size; box.style.minHeight = size;
            box.style.flexShrink = 0;
            SetMargin(box, 0f);
            SetBorder(box, 2f, TextDim);
            SetRadius(box, 4f);
            var input = box.parent;
            if (input != null && input != t)
            {
                input.style.flexDirection = FlexDirection.Row;
                input.style.alignItems = Align.Center;
                input.style.justifyContent = Justify.FlexEnd;
                input.style.minHeight = size;
            }
            t.style.flexDirection = FlexDirection.Row;
            t.style.alignItems = Align.Center;
            RefreshToggle(t);
        }

        static VisualElement ToggleBox(Toggle t) => t.Q(className: Toggle.checkmarkUssClassName) ?? t.Q("unity-checkmark");

        /// <summary>Repaints a toggle's box from its value (call after SetValueWithoutNotify).</summary>
        public static void RefreshToggle(Toggle t)
        {
            if (t == null) return;
            var box = ToggleBox(t);
            if (box == null) return;
            box.style.backgroundColor = t.value ? Cyan : Transparent;
            SetBorderColor(box, t.value ? Cyan : TextDim);
        }

        public static Slider MakeSlider(string label, float min, float max, float value, Action<float> onChange, float fontSize = 24f)
        {
            var s = new Slider(label, min, max) { value = value, focusable = true };
            StyleField(s, fontSize);
            s.style.minWidth = 420;
            StyleSliderParts(s, Mathf.Round(fontSize * 1.2f), 6f, Mathf.Round(fontSize * 0.8f), Cyan);
            s.RegisterValueChangedCallback(evt => onChange?.Invoke(evt.newValue));
            return s;
        }

        /// <summary>
        /// Gives a horizontal slider's internal parts explicit geometry: the input and drag container stretch,
        /// the tracker is a centred bar and the dragger a round knob with a real size (the slider positions the
        /// dragger from its resolved width, which is zero without styles).
        /// </summary>
        static void StyleSliderParts(Slider s, float height, float trackHeight, float knob, Color knobColor)
        {
            s.style.flexDirection = FlexDirection.Row;
            s.style.alignItems = Align.Center;
            var input = s.Q(className: BaseSlider<float>.inputUssClassName);
            if (input != null)
            {
                input.style.flexGrow = 1; input.style.flexShrink = 1;
                input.style.minWidth = 160;
                input.style.height = height;
                input.style.flexDirection = FlexDirection.Row;
                SetMargin(input, 0f);
            }
            var container = s.Q(className: BaseSlider<float>.dragContainerUssClassName);
            if (container != null)
            {
                container.style.flexGrow = 1; container.style.flexShrink = 1;
                container.style.height = height;
                SetMargin(container, 0f);
            }
            var tracker = s.Q(className: BaseSlider<float>.trackerUssClassName);
            if (tracker != null)
            {
                tracker.style.position = Position.Absolute;
                tracker.style.left = 0; tracker.style.right = 0;
                tracker.style.top = (height - trackHeight) * 0.5f;
                tracker.style.height = trackHeight;
                tracker.style.backgroundColor = BarTrack;
                SetMargin(tracker, 0f);
                SetBorder(tracker, 0f, Transparent);
                SetRadius(tracker, trackHeight * 0.5f);
            }
            var border = s.Q(className: BaseSlider<float>.draggerBorderUssClassName);
            if (border != null) border.style.display = DisplayStyle.None;
            var dragger = s.Q(className: BaseSlider<float>.draggerUssClassName);
            if (dragger != null)
            {
                dragger.style.position = Position.Absolute;
                dragger.style.top = (height - knob) * 0.5f;
                dragger.style.width = knob; dragger.style.height = knob;
                dragger.style.backgroundColor = knobColor;
                SetMargin(dragger, 0f);
                SetBorder(dragger, 0f, Transparent);
                SetRadius(dragger, knob * 0.5f);
            }
        }

        /// <summary>
        /// Vertical scroll view whose viewport clips and whose content can be taller than the view, with a slim
        /// styled scroll bar. Everything the default theme's USS would provide is set inline.
        /// </summary>
        public static ScrollView MakeScrollView(float barWidth = 12f)
        {
            var sv = new ScrollView(ScrollViewMode.Vertical);
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.style.flexGrow = 1; sv.style.flexShrink = 1;
            sv.style.flexDirection = FlexDirection.Column;

            var viewport = sv.contentViewport;
            viewport.style.overflow = Overflow.Hidden;
            viewport.style.flexGrow = 1; viewport.style.flexShrink = 1;
            viewport.style.flexBasis = 0;
            viewport.style.flexDirection = FlexDirection.Column;
            // Newer editors wrap the viewport and the vertical scroller in a row container between them and the ScrollView.
            var wrap = viewport.parent;
            if (wrap != null && wrap != sv)
            {
                wrap.style.flexDirection = FlexDirection.Row;
                wrap.style.flexGrow = 1; wrap.style.flexShrink = 1;
                wrap.style.flexBasis = 0;
            }
            else sv.style.flexDirection = FlexDirection.Row;

            var content = sv.contentContainer;
            content.style.flexDirection = FlexDirection.Column;
            content.style.flexShrink = 0;
            content.style.paddingRight = barWidth * 0.5f;

            if (sv.horizontalScroller != null) sv.horizontalScroller.style.display = DisplayStyle.None;
            var bar = sv.verticalScroller;
            if (bar != null)
            {
                bar.style.width = barWidth; bar.style.minWidth = barWidth;
                bar.style.flexDirection = FlexDirection.Column;
                bar.style.flexShrink = 0;
                SetBorder(bar, 0f, Transparent);
                if (bar.lowButton != null) bar.lowButton.style.display = DisplayStyle.None;
                if (bar.highButton != null) bar.highButton.style.display = DisplayStyle.None;
                var slider = bar.slider;
                if (slider != null)
                {
                    slider.style.flexGrow = 1; slider.style.width = barWidth;
                    slider.style.flexDirection = FlexDirection.Column;
                    SetMargin(slider, 0f);
                    var input = slider.Q(className: BaseSlider<float>.inputUssClassName);
                    if (input != null) { input.style.flexGrow = 1; input.style.width = barWidth; input.style.flexDirection = FlexDirection.Column; SetMargin(input, 0f); }
                    var container = slider.Q(className: BaseSlider<float>.dragContainerUssClassName);
                    if (container != null) { container.style.flexGrow = 1; container.style.width = barWidth; SetMargin(container, 0f); }
                    var tracker = slider.Q(className: BaseSlider<float>.trackerUssClassName);
                    if (tracker != null)
                    {
                        tracker.style.position = Position.Absolute;
                        tracker.style.left = 0; tracker.style.right = 0; tracker.style.top = 0; tracker.style.bottom = 0;
                        tracker.style.backgroundColor = BarTrack;
                        SetMargin(tracker, 0f);
                        SetBorder(tracker, 0f, Transparent);
                        SetRadius(tracker, barWidth * 0.5f);
                    }
                    var border = slider.Q(className: BaseSlider<float>.draggerBorderUssClassName);
                    if (border != null) border.style.display = DisplayStyle.None;
                    var dragger = slider.Q(className: BaseSlider<float>.draggerUssClassName);
                    if (dragger != null)
                    {
                        dragger.style.position = Position.Absolute;
                        dragger.style.left = 0;
                        dragger.style.width = barWidth;
                        dragger.style.minHeight = barWidth * 2.5f;
                        dragger.style.backgroundColor = TextDim;
                        SetMargin(dragger, 0f);
                        SetBorder(dragger, 0f, Transparent);
                        SetRadius(dragger, barWidth * 0.5f);
                    }
                }
            }
            return sv;
        }

        static void StyleField(VisualElement f, float fontSize)
        {
            f.style.fontSize = fontSize;
            f.style.color = Text;
            f.style.marginTop = 6; f.style.marginBottom = 6;
            f.style.minHeight = fontSize * 1.6f;
            SetBorder(f, 2f, Transparent);
            SetRadius(f, 4f);
            ApplyFont(f);
            RegisterFocusRing(f);
        }

        /// <summary>Horizontal bar: track with a fill child whose width is a percentage.</summary>
        public static VisualElement MakeBar(float width, float height, Color fill, Color track)
        {
            var t = new VisualElement { pickingMode = PickingMode.Ignore };
            t.style.width = width; t.style.height = height;
            t.style.backgroundColor = track;
            t.style.flexShrink = 0;
            SetRadius(t, height * 0.5f);
            var f = new VisualElement { name = "fill", pickingMode = PickingMode.Ignore };
            f.style.height = Length.Percent(100f);
            f.style.width = Length.Percent(0f);
            f.style.backgroundColor = fill;
            SetRadius(f, height * 0.5f);
            t.Add(f);
            return t;
        }

        public static void SetBar(VisualElement bar, float fraction01)
        {
            if (bar == null || bar.childCount == 0) return;
            bar[0].style.width = Length.Percent(Mathf.Clamp01(fraction01) * 100f);
        }

        public static void SetBarColor(VisualElement bar, Color c)
        {
            if (bar == null || bar.childCount == 0) return;
            bar[0].style.backgroundColor = c;
        }

        /// <summary>Full-screen translucent dimmer that blocks clicks underneath.</summary>
        public static VisualElement MakeOverlay(Color color)
        {
            var o = new VisualElement { pickingMode = PickingMode.Position };
            o.style.position = Position.Absolute;
            o.style.left = 0; o.style.top = 0; o.style.right = 0; o.style.bottom = 0;
            o.style.backgroundColor = color;
            o.style.alignItems = Align.Center;
            o.style.justifyContent = Justify.Center;
            return o;
        }

        public static void Absolute(VisualElement e, float left = float.NaN, float top = float.NaN, float right = float.NaN, float bottom = float.NaN)
        {
            e.style.position = Position.Absolute;
            if (!float.IsNaN(left)) e.style.left = left;
            if (!float.IsNaN(top)) e.style.top = top;
            if (!float.IsNaN(right)) e.style.right = right;
            if (!float.IsNaN(bottom)) e.style.bottom = bottom;
        }

        public static void SetPadding(VisualElement e, float p) { e.style.paddingLeft = p; e.style.paddingRight = p; e.style.paddingTop = p; e.style.paddingBottom = p; }
        public static void SetMargin(VisualElement e, float m) { e.style.marginLeft = m; e.style.marginRight = m; e.style.marginTop = m; e.style.marginBottom = m; }
        public static void SetRadius(VisualElement e, float r) { e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r; e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r; }
        public static void SetBorder(VisualElement e, float width, Color color) { e.style.borderLeftWidth = width; e.style.borderRightWidth = width; e.style.borderTopWidth = width; e.style.borderBottomWidth = width; SetBorderColor(e, color); }
        public static void SetBorderColor(VisualElement e, Color color) { e.style.borderLeftColor = color; e.style.borderRightColor = color; e.style.borderTopColor = color; e.style.borderBottomColor = color; }
        public static void SetVisible(VisualElement e, bool visible) { if (e != null) e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None; }
        public static Color WithAlpha(Color c, float a) { c.a = a; return c; }
    }
}
