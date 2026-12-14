using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Owns the single runtime UI Toolkit document of a scene. Creates a <see cref="PanelSettings"/> in code
    /// (scale with screen size, 1920×1080 reference, match 0.5), loads a theme style sheet only if one is
    /// found in Resources (otherwise every element carries explicit inline styles from <see cref="UiStyle"/>),
    /// and exposes the root plus named full-screen layers (HUD below menus below toasts). Also attaches the
    /// <see cref="UiNavigation"/> keyboard/gamepad focus helper and, when the uGUI package is present, a
    /// legacy EventSystem + StandaloneInputModule (resolved by reflection so the Runtime assembly never depends
    /// on it; UI Toolkit's own runtime event system takes over when it is absent).
    /// Works with no inspector wiring: <see cref="EnsureExists"/> finds or creates one.
    /// </summary>
    [DefaultExecutionOrder(-350)]
    public sealed class UiRoot : MonoBehaviour
    {
        public static UiRoot Current { get; private set; }

        [Header("Panel")]
        [Tooltip("Reference resolution for ScaleWithScreenSize (design: 1920×1080).")] public Vector2Int referenceResolution = new Vector2Int(1920, 1080);
        [Tooltip("Width/height match for ScaleWithScreenSize (0 = match width, 1 = match height).")] [Range(0f, 1f)] public float match = 0.5f;
        [Tooltip("Sort order of the panel among other UI documents.")] public float sortingOrder = 0f;
        [Tooltip("Resources path of an optional ThemeStyleSheet. Not found → null theme, inline styles only.")] public string themeResourcePath = "UnityDefaultRuntimeTheme";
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

            panel = ScriptableObject.CreateInstance<PanelSettings>();
            panel.name = "RuntimePanelSettings";
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = referenceResolution;
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = match;
            panel.sortingOrder = sortingOrder;
            panel.themeStyleSheet = LoadTheme();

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
            try { return Resources.Load<ThemeStyleSheet>(themeResourcePath); }
            catch (Exception) { return null; }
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
    /// accents, red for danger. Every element is styled explicitly so nothing depends on a theme asset.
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
        /// Button with explicit colours, hover and focus ring. The click action is also stored in userData so
        /// <see cref="UiNavigation"/> can trigger it from a gamepad without going through the panel's focus.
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
            b.RegisterCallback<FocusInEvent>(_ => SetBorderColor(b, Cyan));
            b.RegisterCallback<FocusOutEvent>(_ => SetBorderColor(b, Transparent));
            return b;
        }

        /// <summary>Visual enable/disable (greyed, non-interactive).</summary>
        public static void SetButtonEnabled(Button b, bool enabled)
        {
            b.SetEnabled(enabled);
            b.style.backgroundColor = enabled ? ButtonBg : ButtonBgDisabled;
            b.style.color = enabled ? Text : TextDim;
        }

        public static void SetHighlight(VisualElement e, bool on) => SetBorderColor(e, on ? Cyan : Transparent);

        public static Toggle MakeToggle(string label, bool value, Action<bool> onChange, float fontSize = 24f)
        {
            var t = new Toggle(label) { value = value, focusable = true };
            StyleField(t, fontSize);
            t.RegisterValueChangedCallback(evt => onChange?.Invoke(evt.newValue));
            return t;
        }

        public static Slider MakeSlider(string label, float min, float max, float value, Action<float> onChange, float fontSize = 24f)
        {
            var s = new Slider(label, min, max) { value = value, focusable = true };
            StyleField(s, fontSize);
            s.style.minWidth = 420;
            s.RegisterValueChangedCallback(evt => onChange?.Invoke(evt.newValue));
            return s;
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
            f.RegisterCallback<FocusInEvent>(_ => SetBorderColor(f, Cyan));
            f.RegisterCallback<FocusOutEvent>(_ => SetBorderColor(f, Transparent));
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
