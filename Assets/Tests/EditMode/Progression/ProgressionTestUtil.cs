using System.Globalization;
using System.Reflection;
using System.Text;
using NoHesi.Core;

namespace NoHesi.Tests.Progression
{
    /// <summary>Helpers shared by the Progression tests: value fingerprints (to prove immutability / equality) and a lean-response probe.</summary>
    public static class SaveSerializerTestUtil
    {
        /// <summary>Deterministic dump of every public field of an object graph (arrays, lists, Curve, nested classes).</summary>
        public static string Fingerprint(object o)
        {
            var sb = new StringBuilder();
            Dump(sb, o, 0);
            return sb.ToString();
        }

        static void Dump(StringBuilder sb, object o, int depth)
        {
            if (o == null) { sb.Append("null;"); return; }
            if (depth > 8) { sb.Append("..."); return; }
            var t = o.GetType();
            if (t.IsPrimitive || t.IsEnum || o is string || o is decimal)
            {
                sb.Append(System.Convert.ToString(o, CultureInfo.InvariantCulture)).Append(';');
                return;
            }
            if (o is System.Collections.IEnumerable list)
            {
                sb.Append('[');
                foreach (var item in list) Dump(sb, item, depth + 1);
                sb.Append(']');
                return;
            }
            sb.Append('{');
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                sb.Append(f.Name).Append('=');
                Dump(sb, f.GetValue(o), depth + 1);
            }
            sb.Append('}');
        }

        /// <summary>Seconds for a full steer step to reach <paramref name="targetDeg"/> of lean at a speed, using the Physics area's lean simulator.</summary>
        public static float TimeToLean(BikeSpec spec, float targetDeg, float speedMs)
        {
            var sim = new LeanResponseSimulator(spec, new LeanModel(spec));
            var cfg = sim.Config; cfg.Dt = 0.001f; sim.Config = cfg;   // 1 ms so a 10 % difference is resolvable
            sim.Reset(speedMs);
            while (sim.Time < 5f)
            {
                sim.Step(1f);
                if (sim.LeanDeg >= targetDeg) return sim.Time;
            }
            return 5f;
        }

        /// <summary>A save with every field set to a non-default value.</summary>
        public static SaveData FullyPopulatedSave()
        {
            var d = new SaveData
            {
                version = SaveData.CurrentVersion,
                money = 1234567890123L,
                selectedBikeId = "strada900",
            };
            d.ownedBikeIds.Add("vespo400"); d.ownedBikeIds.Add("kestrel650"); d.ownedBikeIds.Add("strada900");
            d.upgrades.Add(new BikeUpgradeState { bikeId = "kestrel650", engine = 1, ecu = 2, suspension = 3, brakes = 1, tires = 2, handling = 3 });
            d.upgrades.Add(new BikeUpgradeState { bikeId = "strada900", engine = 3, ecu = 0, suspension = 1, brakes = 2, tires = 0, handling = 1 });
            d.ownedGearIds.AddRange(new[] { "helmet.black", "jacket.black", "pants.jeans", "gloves.black", "boots.black", "helmet.neon", "jacket.pink", "outfit.stealth", "pants.leather" });
            d.SetEquipped(GearSlot.Helmet, "helmet.neon");
            d.SetEquipped(GearSlot.Jacket, "jacket.pink");
            d.SetEquipped(GearSlot.Pants, "pants.leather");
            d.SetEquipped(GearSlot.Gloves, "gloves.black");
            d.SetEquipped(GearSlot.Boots, "boots.black");
            d.settings = new GameSettingsData
            {
                speedUnit = SpeedUnit.Mph,
                cameraMode = CameraMode.FirstPerson,
                graphicsTier = GraphicsTier.High,
                masterVolume = 0.123f,
                engineVolume = 0.456f,
                musicVolume = 0.789f,
                steerSensitivity = 1.37f,
                wheelieAssist = true,
                invertRiderWeight = true,
                motionBlur = false,
                showMinimap = false,
                vsync = false,
                targetFrameRate = 144,
                chill = true,
                autoGearbox = false,
                abs = false,
                stabilityAssist = true,
                tractionControl = false,
                environmentVolume = 0.321f,
                effectsVolume = 0.654f,
                uiVolume = 0.987f,
                rainQuality = RainQuality.High,
                resolutionWidth = 2560,
                resolutionHeight = 1440,
                fullscreen = false,
            };
            GameSettingsData.SetBinding(d.settings.bindings, "Throttle", "UpArrow");
            GameSettingsData.SetBinding(d.settings.bindings, "UnitsToggle", "M");
            GameSettingsData.SetBinding(d.settings.gamepadBindings, "Throttle", "axis:JoyAxis10");
            GameSettingsData.SetBinding(d.settings.gamepadBindings, "RearBrake", "button:4");
            d.lastRun = new LastRunData { seed = 918273645, distanceM = 12400.5f, money = 3995, cause = "crash" };
            d.stats = new PlayerStats
            {
                runs = 31,
                totalDistanceM = 143200.5f,
                bestDistanceM = 25600.25f,
                bestWheelieM = 412.125f,
                bestWheelieS = 14.1f,
                topSpeedMs = 83.72f,
                totalNearMisses = 410,
                totalLaneSplits = 777,
                totalLoopOuts = 12,
                totalCrashes = 29,
                totalEarned = 987654321L,
                bestMoney = 9120L,
                bestNearMissCombo = 9,
            };
            return d;
        }
    }
}
