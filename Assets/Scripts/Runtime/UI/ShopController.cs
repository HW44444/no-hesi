using System;
using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.UI;
using NoHesi.Progression;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Shop (design §13.2): three tabs driven by <see cref="ShopService"/>. Motorcycles: cards with rating
    /// bars, a numeric comparison against the selected bike (power, torque, mass, 0–100, top speed, braking,
    /// lean response; green = better, red = worse), price and Buy / Select; buying a bike needs a second press
    /// on the same button within <see cref="confirmTimeoutS"/> (purchase confirmation). Upgrades: six tracks for
    /// the inspected bike with level pips, the next tier's physical effect text, price and Buy. Rider gear: a card grid per slot with Buy / Equip. The
    /// wallet header, status line and Back button are always visible. Rebuilds the open tab whenever the
    /// service reports a change, keeping the highlight where it was. Everything is keyboard / gamepad navigable
    /// through <see cref="UiNavigation"/>: the tab buttons and Back belong to the focus group, and the shoulder
    /// buttons (LB / RB, or Q / E) switch tabs from anywhere on the screen.
    /// </summary>
    [DefaultExecutionOrder(410)]
    public sealed class ShopController : MonoBehaviour
    {
        public enum Tab { Motorcycles, Upgrades, Gear }
        const int TabCount = 3;

        [Header("Scenes")]
        [Tooltip("Scene loaded by Back when this is the Shop scene (not loadable → the overlay simply closes).")] public string menuSceneName = UiScenes.MainMenu;
        [Tooltip("Build and show the shop when this component starts, and again whenever it is re-enabled (Shop scene). Off = overlay opened with Show(). Read in Start, so it can be set right after AddComponent.")] public bool startVisible = true;

        [Header("Layout")]
        [Tooltip("Cards per row in the bike and gear grids (each grid is limited to this many card widths).")] public int gridColumns = 3;
        [Tooltip("Card width (px).")] public float cardWidth = 400f;
        [Tooltip("Font size of card text.")] public float fontSize = 24f;
        [Tooltip("Title font size.")] public float titleFontSize = 52f;
        [Tooltip("Tab to open first.")] public Tab initialTab = Tab.Motorcycles;

        [Header("Purchase confirmation")]
        [Tooltip("Buying a bike needs a second press on the same Buy button (design §13.2).")] public bool confirmBikePurchases = true;
        [Tooltip("Seconds the confirmation stays armed before the button returns to Buy (unscaled).")] public float confirmTimeoutS = 3f;

        [Header("Tab shortcuts")]
        [Tooltip("Keyboard key that opens the previous tab.")] public KeyCode previousTabKey = KeyCode.Q;
        [Tooltip("Keyboard key that opens the next tab.")] public KeyCode nextTabKey = KeyCode.E;
        [Tooltip("Gamepad button that opens the previous tab (left bumper on Xbox pads).")] public KeyCode previousTabButton = KeyCode.JoystickButton4;
        [Tooltip("Gamepad button that opens the next tab (right bumper on Xbox pads).")] public KeyCode nextTabButton = KeyCode.JoystickButton5;
        [Tooltip("Hint shown beside the tabs for the shortcuts above.")] public string tabShortcutHint = "Q / LB  ◄  ►  E / RB";

        ShopService service;
        VisualElement overlay, content;
        ScrollView scroll;
        Label walletLabel, statusLabel, tabTitle;
        Button[] tabButtons;
        Button backButton;
        UiNavigation.FocusGroup group;
        int headerItems;
        Tab tab;
        Action onClose;
        bool visible;
        bool started;
        readonly List<ShopService.GearRow> gearRows = new List<ShopService.GearRow>(16);
        readonly List<string> ownedBikes = new List<string>(8);
        readonly ConfirmLatch confirm = new ConfirmLatch();
        readonly Dictionary<string, Button> buyButtons = new Dictionary<string, Button>(8);
        readonly Dictionary<string, BikeStats> statsCache = new Dictionary<string, BikeStats>(16);
        readonly string[] deltaTexts = new string[BikeCompareFormat.MaxTerms];
        readonly int[] deltaBetter = new int[BikeCompareFormat.MaxTerms];

        public bool IsVisible => visible;
        public Tab CurrentTab => tab;
        public ShopService Service => service;

        // The first show waits for Start: OnEnable runs inside AddComponent, before the caller can set startVisible
        // or pass a close callback, and building the whole screen there only to rebuild it a line later is wasted.
        void OnEnable()
        {
            if (started && startVisible && !visible) Show();
        }

        void Start()
        {
            started = true;
            if (startVisible && !visible) Show();
        }

        void OnDisable() { if (visible) Hide(); }

        void Update()
        {
            if (!visible) return;
            // A purchase confirmation that was not followed up returns to "Buy".
            if (confirm.Expire(Time.unscaledTime)) ResetBuyButtons();

            // Tab shortcuts, only while this screen owns the input.
            var nav = Navigation();
            if (nav == null || group == null || nav.Suspended || nav.Active != group || !nav.IsArmed(group)) return;
            if (Input.GetKeyDown(previousTabKey) || Input.GetKeyDown(previousTabButton)) StepTab(-1);
            else if (Input.GetKeyDown(nextTabKey) || Input.GetKeyDown(nextTabButton)) StepTab(1);
        }

        static UiNavigation Navigation() { var ui = UiRoot.Current; return ui != null ? ui.Navigation : null; }

        void EnsureService()
        {
            if (service != null) return;
            service = GameServices.Get<ShopService>() ?? new ShopService();
            service.Changed += OnServiceChanged;
            service.ActionCompleted += OnActionCompleted;
        }

        void OnDestroy()
        {
            if (service != null) { service.Changed -= OnServiceChanged; service.ActionCompleted -= OnActionCompleted; }
        }

        // ------------------------------------------------------------------ show / hide

        public void Show(Action onCloseCallback = null)
        {
            var ui = UiRoot.EnsureExists();
            if (ui == null || !ui.IsReady) return;
            if (visible) Hide();
            EnsureService();
            service.Refresh();
            onClose = onCloseCallback;
            tab = initialTab;

            overlay = UiStyle.MakeOverlay(new Color(0.01f, 0.01f, 0.03f, 0.9f));
            overlay.style.justifyContent = Justify.FlexStart;
            overlay.style.alignItems = Align.Stretch;
            overlay.style.paddingLeft = 60; overlay.style.paddingRight = 60; overlay.style.paddingTop = 30; overlay.style.paddingBottom = 30;

            var header = UiStyle.Row();
            header.style.justifyContent = Justify.SpaceBetween;
            header.Add(UiStyle.MakeLabel("SHOP", titleFontSize, UiStyle.Magenta, FontStyle.Bold));
            walletLabel = UiStyle.MakeLabel(HudFormat.FormatMoney(service.Money), titleFontSize * 0.8f, UiStyle.Green, FontStyle.Bold);
            backButton = UiStyle.MakeButton("Back", Back, fontSize + 2f, 160f);
            var headerRight = UiStyle.Row();
            headerRight.Add(walletLabel); headerRight.Add(UiStyle.Spacer(24f, 1f)); headerRight.Add(backButton);
            header.Add(headerRight);
            overlay.Add(header);

            var tabs = UiStyle.Row();
            tabButtons = new Button[TabCount];
            tabButtons[0] = UiStyle.MakeButton("Motorcycles", () => SetTab(Tab.Motorcycles), fontSize + 2f, 220f);
            tabButtons[1] = UiStyle.MakeButton("Upgrades", () => SetTab(Tab.Upgrades), fontSize + 2f, 220f);
            tabButtons[2] = UiStyle.MakeButton("Rider gear", () => SetTab(Tab.Gear), fontSize + 2f, 220f);
            for (int i = 0; i < tabButtons.Length; i++) tabs.Add(tabButtons[i]);
            if (!string.IsNullOrEmpty(tabShortcutHint))
            {
                var hint = UiStyle.MakeLabel(tabShortcutHint, fontSize * 0.75f, UiStyle.TextDim);
                hint.style.marginLeft = 16;
                tabs.Add(hint);
            }
            tabs.Add(UiStyle.Flex());
            statusLabel = UiStyle.MakeLabel("", fontSize, UiStyle.TextDim);
            tabs.Add(statusLabel);
            overlay.Add(tabs);

            tabTitle = UiStyle.MakeLabel("", fontSize * 1.2f, UiStyle.Cyan, FontStyle.Bold);
            tabTitle.style.marginTop = 10;
            overlay.Add(tabTitle);

            scroll = UiStyle.MakeScrollView();
            scroll.style.marginTop = 8;
            content = scroll.contentContainer;
            overlay.Add(scroll);

            ui.MenuLayer.Add(overlay);
            visible = true;
            BuildTab(true);
        }

        public void Hide()
        {
            if (!visible) return;
            visible = false;
            PopGroup();
            if (overlay != null) overlay.RemoveFromHierarchy();
            overlay = null; content = null; scroll = null;
        }

        void Back()
        {
            var cb = onClose;
            onClose = null;
            Hide();
            if (cb != null) { cb(); return; }
            if (!string.IsNullOrEmpty(menuSceneName) && UiScenes.CanLoad(menuSceneName)) UiScenes.SaveAndLoad(menuSceneName);
        }

        /// <summary>Opens a tab. A highlight on the tab row or Back stays there; one inside the old tab's content moves to the new content's first item.</summary>
        public void SetTab(Tab t)
        {
            if (tab == t && visible) return;
            tab = t;
            if (visible) BuildTab(true);
        }

        /// <summary>Next (+1) or previous (−1) tab, wrapping.</summary>
        public void StepTab(int direction)
        {
            SetTab((Tab)((((int)tab + direction) % TabCount + TabCount) % TabCount));
        }

        void OnServiceChanged()
        {
            if (!visible) return;
            walletLabel.text = HudFormat.FormatMoney(service.Money);
            BuildTab();
        }

        void OnActionCompleted(PurchaseResult r, string message)
        {
            if (statusLabel == null) return;
            statusLabel.text = message;
            statusLabel.style.color = r == PurchaseResult.Success ? UiStyle.Green : UiStyle.Danger;
        }

        // ------------------------------------------------------------------ tabs

        void PopGroup()
        {
            var nav = Navigation();
            if (nav != null && group != null) nav.Pop(group);
            group = null;
        }

        /// <summary>
        /// (Re)builds the open tab. The focus group is kept across rebuilds (a purchase, another bike, another tab)
        /// and holds the tab buttons and Back first, then the tab's own controls. The highlight returns to the index
        /// it had; <paramref name="contentChanged"/> (first build, tab switch) sends one that was inside the old
        /// content to the first control of the new content instead.
        /// </summary>
        void BuildTab(bool contentChanged = false)
        {
            if (content == null) return;
            var nav = Navigation();
            int keep = group != null ? group.Index : -1;
            content.Clear();
            if (contentChanged && scroll != null) scroll.scrollOffset = Vector2.zero;   // another tab starts at its top; a rebuild after a purchase stays put
            confirm.Clear();
            buyButtons.Clear();
            if (nav != null)
            {
                if (group == null) group = nav.Push("shop-" + tab, Back);
                else { nav.ClearItems(group); group.Name = "shop-" + tab; }
            }
            for (int i = 0; i < tabButtons.Length; i++)
            {
                UiStyle.SetMarked(tabButtons[i], (int)tab == i);
                Nav(tabButtons[i]);
            }
            Nav(backButton);
            headerItems = group != null ? group.Items.Count : 0;
            switch (tab)
            {
                case Tab.Motorcycles: BuildBikes(); break;
                case Tab.Upgrades: BuildUpgrades(); break;
                default: BuildGear(); break;
            }
            if (nav == null || group == null) return;
            bool toContent = keep < 0 || (contentChanged && keep >= headerItems);
            nav.SetIndex(group, toContent && group.Items.Count > headerItems ? headerItems : Mathf.Max(0, keep));
        }

        /// <summary>Number of leading focus-group items that belong to the header (the tab buttons and Back).</summary>
        public int HeaderItemCount => headerItems;

        const float CardGap = 16f;

        VisualElement Grid(float cardW)
        {
            var g = new VisualElement { pickingMode = PickingMode.Ignore };
            g.style.flexDirection = FlexDirection.Row;
            g.style.flexWrap = Wrap.Wrap;
            g.style.maxWidth = Mathf.Max(1, gridColumns) * (cardW + CardGap);
            return g;
        }

        VisualElement Card(float cardW)
        {
            var c = UiStyle.MakePanel(16f, UiStyle.PanelBg, 10f);
            c.style.width = cardW;
            c.style.flexShrink = 0;
            c.style.marginRight = CardGap; c.style.marginBottom = CardGap;
            return c;
        }

        void Nav(VisualElement e) { var nav = Navigation(); if (group != null && nav != null && e != null) nav.Add(group, e); }

        /// <summary>Measured stats of a bike with the save's upgrades applied (cached per bike and upgrade levels).</summary>
        BikeStats StatsOf(string bikeId, BikeSpec spec)
        {
            string key = BikeStatsCalculator.CacheKey(bikeId, service.Data.GetUpgrades(bikeId));
            if (!statsCache.TryGetValue(key, out var stats))
            {
                stats = BikeStatsCalculator.Compute(spec ?? CurrentBikeProvider.GetStockSpec(bikeId));
                statsCache[key] = stats;
            }
            return stats;
        }

        /// <summary>"vs Kestrel 650: +126 hp · +49 Nm · …" with each term coloured by whether it is better or worse.</summary>
        void AddComparison(VisualElement card, in BikeStats candidate, in BikeStats selected, string selectedName, SpeedUnit units)
        {
            int n = BikeCompareFormat.Terms(BikeStatsCalculator.Delta(candidate, selected), units, deltaTexts, deltaBetter);
            var wrap = new VisualElement { pickingMode = PickingMode.Ignore };
            wrap.style.flexDirection = FlexDirection.Row;
            wrap.style.flexWrap = Wrap.Wrap;
            wrap.style.marginTop = 6;
            var head = UiStyle.MakeLabel(n == 0 ? "Same numbers as " + selectedName : "vs " + selectedName + ":", fontSize * 0.7f, UiStyle.TextDim, FontStyle.Bold);
            head.style.marginRight = 8;
            wrap.Add(head);
            for (int i = 0; i < n; i++)
            {
                var term = UiStyle.MakeLabel(deltaTexts[i], fontSize * 0.7f, deltaBetter[i] > 0 ? UiStyle.Green : UiStyle.Danger, FontStyle.Bold);
                term.style.marginRight = 10;
                wrap.Add(term);
            }
            card.Add(wrap);
        }

        /// <summary>First press arms ("Confirm $…?"), a second press on the same button within the timeout buys.</summary>
        void PressBuyBike(string id, long price)
        {
            if (!confirmBikePurchases) { service.BuyBike(id); return; }
            confirm.TimeoutS = Mathf.Max(0.5f, confirmTimeoutS);
            if (confirm.Press(id, Time.unscaledTime)) { service.BuyBike(id); return; }
            ResetBuyButtons();
            if (buyButtons.TryGetValue(id, out var b) && b != null)
            {
                b.text = "Confirm " + HudFormat.FormatMoney(price) + "?";
                b.style.color = UiStyle.Danger;
            }
            if (statusLabel != null)
            {
                statusLabel.text = "Press again to buy " + (BikeCatalog.Get(id)?.displayName ?? id);
                statusLabel.style.color = UiStyle.Amber;
            }
        }

        void ResetBuyButtons()
        {
            string armed = confirm.Pending(Time.unscaledTime);
            foreach (var kv in buyButtons)
            {
                if (kv.Value == null || kv.Key == armed) continue;
                kv.Value.text = "Buy";
                kv.Value.style.color = kv.Value.enabledSelf ? UiStyle.Text : UiStyle.TextDim;
            }
            if (armed == null && statusLabel != null && statusLabel.text.StartsWith("Press again", StringComparison.Ordinal)) statusLabel.text = "";
        }

        void BuildBikes()
        {
            tabTitle.text = "MOTORCYCLES";
            var grid = Grid(cardWidth);
            var bikes = service.Bikes;
            // The bike every card is compared against: the selected one.
            BikeStats selectedStats = default;
            string selectedName = "";
            bool hasSelected = false;
            for (int i = 0; i < bikes.Count; i++)
            {
                if (!bikes[i].Selected) continue;
                selectedStats = StatsOf(bikes[i].Id, bikes[i].Spec);
                selectedName = bikes[i].Name;
                hasSelected = true;
                break;
            }
            for (int i = 0; i < bikes.Count; i++)
            {
                var row = bikes[i];
                var card = Card(cardWidth);
                var nameRow = UiStyle.Row();
                nameRow.style.justifyContent = Justify.SpaceBetween;
                nameRow.Add(UiStyle.MakeLabel(row.Name, fontSize * 1.3f, row.Selected ? UiStyle.Cyan : UiStyle.Text, FontStyle.Bold));
                if (row.Selected) nameRow.Add(UiStyle.MakeLabel("SELECTED", fontSize * 0.7f, UiStyle.Cyan, FontStyle.Bold));
                else if (row.Owned) nameRow.Add(UiStyle.MakeLabel("OWNED", fontSize * 0.7f, UiStyle.Green, FontStyle.Bold));
                card.Add(nameRow);
                card.Add(UiStyle.MakeLabel(row.Class, fontSize * 0.8f, UiStyle.TextDim));
                var desc = UiStyle.MakeLabel(row.Description, fontSize * 0.75f, UiStyle.TextDim);
                desc.style.whiteSpace = WhiteSpace.Normal; desc.style.marginTop = 4; desc.style.marginBottom = 6;
                card.Add(desc);
                var spec = row.Spec ?? new BikeSpec();
                Rating(card, "Accel", spec.ratingAcceleration);
                Rating(card, "Speed", spec.ratingTopSpeed);
                Rating(card, "Brakes", spec.ratingBraking);
                Rating(card, "Handling", spec.ratingHandling);
                Rating(card, "Wheelie", spec.ratingWheelie);
                var units = service.Data.settings.speedUnit;
                card.Add(UiStyle.MakeLabel(Mathf.RoundToInt(spec.peakPowerHp) + " hp  ·  " + Mathf.RoundToInt(spec.massKg) + " kg  ·  " + HudFormat.FormatSpeedWithUnit(Units.KmhToMs(spec.topSpeedKmh), units) + (row.UpgradeLevelsTotal > 0 ? "  ·  " + row.UpgradeLevelsTotal + " upgrades" : ""), fontSize * 0.75f, UiStyle.TextDim));
                if (hasSelected && !row.Selected) AddComparison(card, StatsOf(row.Id, row.Spec), selectedStats, selectedName, units);

                var footer = UiStyle.Row();
                footer.style.justifyContent = Justify.SpaceBetween;
                footer.style.marginTop = 8;
                string id = row.Id;
                if (!row.Owned)
                {
                    footer.Add(UiStyle.MakeLabel(HudFormat.FormatMoney(row.Price), fontSize, row.Affordable ? UiStyle.Green : UiStyle.Danger, FontStyle.Bold));
                    long price = row.Price;
                    var buy = UiStyle.MakeButton("Buy", () => PressBuyBike(id, price), fontSize, 140f);
                    UiStyle.SetButtonEnabled(buy, row.Affordable);
                    buyButtons[id] = buy;
                    footer.Add(buy); Nav(buy);
                }
                else
                {
                    footer.Add(UiStyle.MakeLabel(row.Selected ? "Ready to ride" : "In the garage", fontSize * 0.85f, UiStyle.TextDim));
                    var select = UiStyle.MakeButton(row.Selected ? "Selected" : "Select", () => service.SelectBike(id), fontSize, 140f);
                    UiStyle.SetButtonEnabled(select, !row.Selected);
                    footer.Add(select); Nav(select);
                }
                card.Add(footer);
                grid.Add(card);
            }
            content.Add(grid);
        }

        void Rating(VisualElement card, string label, float rating)
        {
            var row = UiStyle.Row(1f);
            var l = UiStyle.MakeLabel(label, fontSize * 0.75f, UiStyle.TextDim);
            l.style.minWidth = 90;
            var bar = UiStyle.MakeBar(cardWidth - 150f, 8f, UiStyle.Cyan, UiStyle.BarTrack);
            UiStyle.SetBar(bar, HudFormat.Rating01(rating));
            row.Add(l); row.Add(bar);
            card.Add(row);
        }

        void BuildUpgrades()
        {
            string bikeId = service.InspectedBikeId;
            var bikeSpec = BikeCatalog.Get(bikeId);
            tabTitle.text = "UPGRADES · " + (bikeSpec != null ? bikeSpec.displayName : bikeId);

            // Bike chooser among owned bikes.
            ownedBikes.Clear();
            for (int i = 0; i < service.Bikes.Count; i++) if (service.Bikes[i].Owned) ownedBikes.Add(service.Bikes[i].Id);
            if (ownedBikes.Count > 1)
            {
                var chooser = UiStyle.Row();
                var prev = UiStyle.MakeButton("◄ Previous bike", () => StepBike(-1), fontSize * 0.9f, 220f);
                var next = UiStyle.MakeButton("Next bike ►", () => StepBike(1), fontSize * 0.9f, 220f);
                chooser.Add(prev); chooser.Add(next);
                content.Add(chooser);
                Nav(prev); Nav(next);
            }

            var current = service.CurrentInspectedSpec();
            var ups = service.Upgrades;
            for (int i = 0; i < ups.Count; i++)
            {
                var u = ups[i];
                var row = UiStyle.MakePanel(14f, UiStyle.PanelBg, 8f);
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.marginBottom = 10;

                var left = UiStyle.Column();
                left.style.width = 260;
                left.Add(UiStyle.MakeLabel(u.Name, fontSize * 1.1f, UiStyle.Text, FontStyle.Bold));
                var pips = UiStyle.Row();
                for (int p = 1; p <= UpgradeCatalog.MaxLevel; p++)
                {
                    var pip = new VisualElement { pickingMode = PickingMode.Ignore };
                    pip.style.width = 22; pip.style.height = 10; pip.style.marginRight = 4; pip.style.marginTop = 6;
                    pip.style.backgroundColor = p <= u.Level ? UiStyle.Cyan : UiStyle.BarTrack;
                    UiStyle.SetRadius(pip, 3f);
                    pips.Add(pip);
                }
                pips.Add(UiStyle.MakeLabel(u.Maxed ? "  MAX" : "  Tier " + u.Level + " / " + UpgradeCatalog.MaxLevel, fontSize * 0.7f, UiStyle.TextDim));
                left.Add(pips);
                row.Add(left);

                var mid = UiStyle.Column();
                mid.style.flexGrow = 1;
                if (!u.Maxed)
                {
                    mid.Add(UiStyle.MakeLabel("Next: " + u.NextTierName, fontSize * 0.9f, UiStyle.Magenta, FontStyle.Bold));
                    var effect = UiStyle.MakeLabel(u.NextTierDescription, fontSize * 0.75f, UiStyle.TextDim);
                    effect.style.whiteSpace = WhiteSpace.Normal;
                    mid.Add(effect);
                    var preview = service.PreviewNextUpgrade(u.Category);
                    if (preview != null && current != null) mid.Add(UiStyle.MakeLabel(Delta(current, preview), fontSize * 0.7f, UiStyle.Cyan));
                }
                else mid.Add(UiStyle.MakeLabel("Fully upgraded", fontSize * 0.9f, UiStyle.Green, FontStyle.Bold));
                row.Add(mid);

                var right = UiStyle.Row();
                right.style.justifyContent = Justify.FlexEnd;
                right.style.minWidth = 300;
                var cat = u.Category;
                if (!u.Maxed)
                {
                    right.Add(UiStyle.MakeLabel(HudFormat.FormatMoney(u.NextPrice), fontSize, u.Affordable ? UiStyle.Green : UiStyle.Danger, FontStyle.Bold));
                    var buy = UiStyle.MakeButton("Buy", () => service.BuyUpgrade(cat), fontSize, 140f);
                    UiStyle.SetButtonEnabled(buy, u.Affordable);
                    right.Add(buy); Nav(buy);
                }
                row.Add(right);
                content.Add(row);
            }
        }

        static string Delta(BikeSpec a, BikeSpec b)
        {
            string s = "";
            s += Part("torque", b.peakTorqueNm / Mathf.Max(1f, a.peakTorqueNm));
            s += Part("grip", b.tireGripDry / Mathf.Max(0.01f, a.tireGripDry));
            s += Part("brakes", b.frontBrakeTorqueNm / Mathf.Max(1f, a.frontBrakeTorqueNm));
            s += Part("lean rate", b.leanRateDegPerS / Mathf.Max(1f, a.leanRateDegPerS));
            s += Part("springs", b.frontSpringN / Mathf.Max(1f, a.frontSpringN));
            if (b.redlineRpm > a.redlineRpm + 1f) s += "  redline +" + Mathf.RoundToInt(b.redlineRpm - a.redlineRpm) + " rpm";
            if (b.shiftTimeS < a.shiftTimeS - 1e-4f) s += "  shift " + (b.shiftTimeS * 1000f).ToString("0") + " ms";
            return s.Length == 0 ? "" : "Effect:" + s;
        }

        static string Part(string label, float ratio)
        {
            int pct = Mathf.RoundToInt((ratio - 1f) * 100f);
            return pct == 0 ? "" : "  " + label + " " + (pct > 0 ? "+" : "") + pct + "%";
        }

        void StepBike(int dir)
        {
            if (ownedBikes.Count == 0) return;
            int idx = ownedBikes.IndexOf(service.InspectedBikeId);
            idx = ((idx + dir) % ownedBikes.Count + ownedBikes.Count) % ownedBikes.Count;
            service.InspectedBikeId = ownedBikes[idx];
            BuildTab();
        }

        void BuildGear()
        {
            tabTitle.text = "RIDER GEAR";
            for (int s = 0; s <= (int)GearSlot.FullOutfit; s++)
            {
                var slot = (GearSlot)s;
                service.GetGearRows(slot, gearRows);
                if (gearRows.Count == 0) continue;
                var head = UiStyle.MakeLabel(SlotName(slot), fontSize, UiStyle.Magenta, FontStyle.Bold);
                head.style.marginTop = 10; head.style.marginBottom = 6;
                content.Add(head);
                float gearCardWidth = cardWidth * 0.8f;
                var grid = Grid(gearCardWidth);
                for (int i = 0; i < gearRows.Count; i++)
                {
                    var g = gearRows[i];
                    var item = g.Item;
                    var card = Card(gearCardWidth);
                    var top = UiStyle.Row();
                    var swatch = new VisualElement { pickingMode = PickingMode.Ignore };
                    swatch.style.width = 28; swatch.style.height = 28; swatch.style.marginRight = 10;
                    swatch.style.backgroundColor = ParseColor(item.colorHex, Color.gray);
                    UiStyle.SetRadius(swatch, 6f);
                    UiStyle.SetBorder(swatch, 2f, ParseColor(item.accentHex, UiStyle.TextDim));
                    top.Add(swatch);
                    top.Add(UiStyle.MakeLabel(item.name, fontSize, g.Equipped ? UiStyle.Cyan : UiStyle.Text, FontStyle.Bold));
                    card.Add(top);
                    var desc = UiStyle.MakeLabel(item.description, fontSize * 0.7f, UiStyle.TextDim);
                    desc.style.whiteSpace = WhiteSpace.Normal; desc.style.marginTop = 4;
                    card.Add(desc);
                    if (!item.IsOutfit) card.Add(UiStyle.MakeLabel("Protection " + HudFormat.Percent(item.protectionRating) + "%" + (item.slot == GearSlot.Helmet ? "  ·  Visor " + HudFormat.Percent(item.visorAperture) + "%" : ""), fontSize * 0.7f, UiStyle.TextDim));
                    var footer = UiStyle.Row();
                    footer.style.justifyContent = Justify.SpaceBetween;
                    footer.style.marginTop = 8;
                    string id = item.id;
                    if (!g.Owned)
                    {
                        footer.Add(UiStyle.MakeLabel(HudFormat.FormatMoney(item.price), fontSize, g.Affordable ? UiStyle.Green : UiStyle.Danger, FontStyle.Bold));
                        var buy = UiStyle.MakeButton("Buy", () => service.BuyGear(id), fontSize * 0.9f, 120f);
                        UiStyle.SetButtonEnabled(buy, g.Affordable);
                        footer.Add(buy); Nav(buy);
                    }
                    else
                    {
                        footer.Add(UiStyle.MakeLabel(g.Equipped ? "EQUIPPED" : "Owned", fontSize * 0.8f, g.Equipped ? UiStyle.Cyan : UiStyle.TextDim, FontStyle.Bold));
                        var equip = UiStyle.MakeButton(g.Equipped ? "Equipped" : "Equip", () => service.EquipGear(id), fontSize * 0.9f, 120f);
                        UiStyle.SetButtonEnabled(equip, !g.Equipped);
                        footer.Add(equip); Nav(equip);
                    }
                    card.Add(footer);
                    grid.Add(card);
                }
                content.Add(grid);
            }
        }

        static string SlotName(GearSlot slot)
        {
            switch (slot)
            {
                case GearSlot.Helmet: return "HELMETS";
                case GearSlot.Jacket: return "JACKETS";
                case GearSlot.Pants: return "PANTS";
                case GearSlot.Gloves: return "GLOVES";
                case GearSlot.Boots: return "BOOTS";
                default: return "FULL OUTFITS";
            }
        }

        static Color ParseColor(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex)) return fallback;
            string h = hex.StartsWith("#") ? hex : "#" + hex;
            return ColorUtility.TryParseHtmlString(h, out var c) ? c : fallback;
        }
    }
}
