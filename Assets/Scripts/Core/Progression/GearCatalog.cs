using System.Collections.Generic;

namespace NoHesi.Core
{
    /// <summary>One purchasable rider gear item (design.md §12.5). Immutable after construction.</summary>
    public sealed class GearItem
    {
        public readonly string id;
        public readonly string name;
        public readonly GearSlot slot;
        public readonly long price;
        /// <summary>Primary colour as "#RRGGBB" (the Crash/visual areas build the rider's materials from it).</summary>
        public readonly string colorHex;
        /// <summary>Secondary / accent colour as "#RRGGBB".</summary>
        public readonly string accentHex;
        /// <summary>0..1 how well this piece protects its body region (0 = bare, 1 = full race armour). Reduces crash severity.</summary>
        public readonly float protectionRating;
        /// <summary>Fractional change of the bike's CdA while worn (negative is slipperier, e.g. −0.02 = 2 % less drag).</summary>
        public readonly float dragBonus;
        /// <summary>Helmet only: relative visor aperture (1 = standard). Wider lets more rain reach the visor overlay.</summary>
        public readonly float visorAperture;
        public readonly string description;
        /// <summary>FullOutfit only: the ids of the individual pieces it unlocks and equips.</summary>
        public readonly IReadOnlyList<string> pieceIds;

        public bool IsOutfit => slot == GearSlot.FullOutfit;

        public GearItem(string id, string name, GearSlot slot, long price, string colorHex, string accentHex, float protectionRating, float dragBonus, string description, float visorAperture = 1f, string[] pieceIds = null)
        {
            this.id = id; this.name = name; this.slot = slot; this.price = price;
            this.colorHex = colorHex; this.accentHex = accentHex;
            this.protectionRating = MathUtil.Clamp01(protectionRating);
            this.dragBonus = dragBonus;
            this.visorAperture = visorAperture;
            this.description = description;
            this.pieceIds = pieceIds ?? System.Array.Empty<string>();
        }
    }

    /// <summary>
    /// The rider gear roster. Ids are "slot.name" and the five default pieces are free so a new save
    /// can equip a complete outfit. Full outfits are bundles: buying one unlocks every piece it lists
    /// (so the pieces can then be mixed individually) and equips them all.
    /// </summary>
    public static class GearCatalog
    {
        public const string DefaultHelmet = "helmet.black";
        public const string DefaultJacket = "jacket.black";
        public const string DefaultPants = "pants.jeans";
        public const string DefaultGloves = "gloves.black";
        public const string DefaultBoots = "boots.black";

        /// <summary>Number of slots a rider wears (the FullOutfit enum value is a bundle, not a worn slot).</summary>
        public const int WearableSlotCount = 5;

        /// <summary>How much each worn slot contributes to the overall protection rating (sums to 1).</summary>
        public static readonly float[] ProtectionWeights = { 0.40f, 0.25f, 0.15f, 0.10f, 0.10f };

        static readonly GearItem[] items = Build();
        static readonly Dictionary<string, GearItem> byId = Index(items);

        /// <summary>Every item in catalog order (helmets, jackets, pants, gloves, boots, outfits).</summary>
        public static IReadOnlyList<GearItem> All => items;

        public static GearItem Get(string id) => id != null && byId.TryGetValue(id, out var g) ? g : null;
        public static bool Contains(string id) => id != null && byId.ContainsKey(id);

        /// <summary>Items of one slot, appended to <paramref name="results"/> (cleared first).</summary>
        public static void GetBySlot(GearSlot slot, List<GearItem> results)
        {
            results.Clear();
            for (int i = 0; i < items.Length; i++) if (items[i].slot == slot) results.Add(items[i]);
        }

        public static int CountBySlot(GearSlot slot)
        {
            int n = 0;
            for (int i = 0; i < items.Length; i++) if (items[i].slot == slot) n++;
            return n;
        }

        /// <summary>The free default item of a wearable slot ("" for FullOutfit).</summary>
        public static string DefaultFor(GearSlot slot)
        {
            switch (slot)
            {
                case GearSlot.Helmet: return DefaultHelmet;
                case GearSlot.Jacket: return DefaultJacket;
                case GearSlot.Pants: return DefaultPants;
                case GearSlot.Gloves: return DefaultGloves;
                case GearSlot.Boots: return DefaultBoots;
                default: return "";
            }
        }

        public static bool IsWearable(GearSlot slot) => (int)slot >= 0 && (int)slot < WearableSlotCount;

        static Dictionary<string, GearItem> Index(GearItem[] list)
        {
            var d = new Dictionary<string, GearItem>(list.Length);
            for (int i = 0; i < list.Length; i++) d[list[i].id] = list[i];
            return d;
        }

        static GearItem[] Build()
        {
            return new[]
            {
                // ---- Helmets (protection weight 0.40) ----
                new GearItem("helmet.black", "Matte Black", GearSlot.Helmet, 0, "#1A1A1A", "#2E2E2E", 0.70f, 0.000f, "Standard full-face road helmet.", 1.0f),
                new GearItem("helmet.neon", "Neon Visor", GearSlot.Helmet, 800, "#15161A", "#2EE6FF", 0.72f, 0.000f, "Full-face with a cyan mirrored visor.", 1.0f),
                new GearItem("helmet.retro", "Retro Open-Face", GearSlot.Helmet, 1200, "#C9C1A8", "#7A2E2E", 0.45f, 0.015f, "Wide aperture, plenty of wind and rain in your face.", 1.35f),
                new GearItem("helmet.carbon", "Race Carbon", GearSlot.Helmet, 2500, "#242628", "#E0E0E0", 0.95f, -0.015f, "Narrow aperture race lid; less rain on the visor.", 0.8f),
                new GearItem("helmet.chrome", "Chrome", GearSlot.Helmet, 3000, "#D8DCE0", "#8FA3B8", 0.80f, -0.005f, "Mirror-finish shell that catches every neon sign.", 1.0f),

                // ---- Jackets (0.25) ----
                new GearItem("jacket.black", "Black Leather", GearSlot.Jacket, 0, "#161616", "#2A2A2A", 0.60f, 0.000f, "Classic leather road jacket.", 1f),
                new GearItem("jacket.denim", "Denim", GearSlot.Jacket, 600, "#3A5A8C", "#7A8DA8", 0.30f, 0.010f, "Looks great, protects very little.", 1f),
                new GearItem("jacket.pink", "Vice Pink", GearSlot.Jacket, 900, "#FF3CA6", "#FFFFFF", 0.60f, 0.000f, "Hot pink leather with white piping.", 1f),
                new GearItem("jacket.cyan", "Cyan Stripe", GearSlot.Jacket, 900, "#141A1F", "#2EE6FF", 0.62f, 0.000f, "Black leather, cyan racing stripe.", 1f),
                new GearItem("jacket.racehump", "Race Hump White", GearSlot.Jacket, 2000, "#F2F2F2", "#1A1A1A", 0.90f, -0.020f, "Full race leather with an aero hump.", 1f),

                // ---- Pants (0.15) ----
                new GearItem("pants.jeans", "Jeans", GearSlot.Pants, 0, "#3F5E8C", "#2B3F5E", 0.25f, 0.000f, "Just jeans.", 1f),
                new GearItem("pants.cargo", "Cargo", GearSlot.Pants, 500, "#5B5F4A", "#3E4133", 0.30f, 0.010f, "Baggy cargo pants with knee pads.", 1f),
                new GearItem("pants.leather", "Black Leather", GearSlot.Pants, 700, "#141414", "#262626", 0.65f, -0.005f, "Leather with knee sliders.", 1f),
                new GearItem("pants.race", "White Race", GearSlot.Pants, 1500, "#F0F0F0", "#1A1A1A", 0.90f, -0.010f, "Race leather lowers, white.", 1f),

                // ---- Gloves (0.10) ----
                new GearItem("gloves.black", "Black", GearSlot.Gloves, 0, "#141414", "#222222", 0.55f, 0.000f, "Short road gloves.", 1f),
                new GearItem("gloves.white", "White", GearSlot.Gloves, 300, "#F0F0F0", "#C8C8C8", 0.70f, 0.000f, "Gauntlet gloves, white.", 1f),
                new GearItem("gloves.neon", "Neon", GearSlot.Gloves, 400, "#2EE6FF", "#FF3CA6", 0.75f, 0.000f, "Cyan and magenta gauntlets with knuckle armour.", 1f),

                // ---- Boots (0.10) ----
                new GearItem("boots.black", "Black", GearSlot.Boots, 0, "#121212", "#1E1E1E", 0.55f, 0.000f, "Short road boots.", 1f),
                new GearItem("boots.hitops", "Hi-Tops", GearSlot.Boots, 400, "#E8E8E8", "#FF3CA6", 0.20f, 0.000f, "Sneakers. Looks over safety.", 1f),
                new GearItem("boots.race", "White Race", GearSlot.Boots, 600, "#F0F0F0", "#1A1A1A", 0.90f, -0.005f, "Tall race boots with ankle bracing.", 1f),

                // ---- Full outfits (bundles) ----
                new GearItem("outfit.vicenights", "Vice Nights", GearSlot.FullOutfit, 5000, "#FF3CA6", "#2EE6FF", 0.68f, 0.000f, "Magenta and cyan head to toe: Neon Visor, Vice Pink, Black Leather, Neon, Hi-Tops.", 1f,
                    new[] { "helmet.neon", "jacket.pink", "pants.leather", "gloves.neon", "boots.hitops" }),
                new GearItem("outfit.purerace", "Pure Race", GearSlot.FullOutfit, 8000, "#F2F2F2", "#242628", 0.92f, -0.055f, "White and carbon race kit: Race Carbon, Race Hump White, White Race, White, White Race.", 1f,
                    new[] { "helmet.carbon", "jacket.racehump", "pants.race", "gloves.white", "boots.race" }),
                new GearItem("outfit.stealth", "Stealth", GearSlot.FullOutfit, 4000, "#111111", "#1C1C1C", 0.62f, -0.005f, "All matte black: Matte Black, Black Leather, Black Leather, Black, Black.", 1f,
                    new[] { "helmet.black", "jacket.black", "pants.leather", "gloves.black", "boots.black" }),
            };
        }
    }
}
