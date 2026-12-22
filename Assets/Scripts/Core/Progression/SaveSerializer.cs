using System;
using System.Collections.Generic;

namespace NoHesi.Core
{
    /// <summary>
    /// Hand-written JSON mapping for <see cref="SaveData"/> (design.md §12.6). No reflection: every field
    /// is written and read explicitly, so the format is stable and the reader is tolerant: unknown
    /// members are ignored, missing members keep their defaults, and the design document's shorter
    /// spellings ("selectedBike", "ownedBikes", an "upgrades" object keyed by bike id, an
    /// "equippedGear" object keyed by slot) are accepted as aliases. Corrupt text deserialises to null.
    /// </summary>
    public static class SaveSerializer
    {
        public const string FormatName = "nohesi-save";

        static readonly string[] slotKeys = { "helmet", "jacket", "pants", "gloves", "boots", "fullOutfit" };

        // ------------------------------------------------------------------ write

        public static string Serialize(SaveData data, bool pretty = true) => JsonWriter.Write(ToJson(data), pretty);

        public static JsonNode ToJson(SaveData d)
        {
            if (d == null) d = new SaveData();
            var root = JsonNode.NewObject();
            root.Set("format", FormatName);
            root.Set("version", d.version);
            root.Set("money", d.money);
            root.Set("selectedBikeId", d.selectedBikeId ?? "");

            var bikes = JsonNode.NewArray();
            if (d.ownedBikeIds != null) foreach (var id in d.ownedBikeIds) bikes.Add(id ?? "");
            root.Set("ownedBikeIds", bikes);

            var ups = JsonNode.NewArray();
            if (d.upgrades != null)
            {
                foreach (var u in d.upgrades)
                {
                    if (u == null) continue;
                    var o = JsonNode.NewObject();
                    o.Set("bikeId", u.bikeId ?? "");
                    o.Set("engine", u.engine);
                    o.Set("ecu", u.ecu);
                    o.Set("suspension", u.suspension);
                    o.Set("brakes", u.brakes);
                    o.Set("tires", u.tires);
                    o.Set("handling", u.handling);
                    ups.Add(o);
                }
            }
            root.Set("upgrades", ups);

            var gear = JsonNode.NewArray();
            if (d.ownedGearIds != null) foreach (var id in d.ownedGearIds) gear.Add(id ?? "");
            root.Set("ownedGearIds", gear);

            var equipped = JsonNode.NewArray();
            if (d.equippedGearIds != null) foreach (var id in d.equippedGearIds) equipped.Add(id ?? "");
            root.Set("equippedGearIds", equipped);

            root.Set("settings", SettingsToJson(d.settings ?? new GameSettingsData()));
            root.Set("stats", StatsToJson(d.stats ?? new PlayerStats()));
            root.Set("lastRun", LastRunToJson(d.lastRun ?? new LastRunData()));
            return root;
        }

        public static JsonNode SettingsToJson(GameSettingsData s)
        {
            var o = JsonNode.NewObject();
            o.Set("speedUnit", s.speedUnit.ToString());
            o.Set("cameraMode", s.cameraMode.ToString());
            o.Set("graphicsTier", s.graphicsTier.ToString());
            o.Set("masterVolume", s.masterVolume);
            o.Set("engineVolume", s.engineVolume);
            o.Set("musicVolume", s.musicVolume);
            o.Set("steerSensitivity", s.steerSensitivity);
            o.Set("wheelieAssist", s.wheelieAssist);
            o.Set("invertRiderWeight", s.invertRiderWeight);
            o.Set("motionBlur", s.motionBlur);
            o.Set("showMinimap", s.showMinimap);
            o.Set("vsync", s.vsync);
            o.Set("targetFrameRate", s.targetFrameRate);
            o.Set("chill", s.chill);
            o.Set("autoGearbox", s.autoGearbox);
            o.Set("abs", s.abs);
            o.Set("stabilityAssist", s.stabilityAssist);
            o.Set("tractionControl", s.tractionControl);
            o.Set("environmentVolume", s.environmentVolume);
            o.Set("effectsVolume", s.effectsVolume);
            o.Set("uiVolume", s.uiVolume);
            o.Set("rainQuality", s.rainQuality.ToString());
            o.Set("resolutionWidth", s.resolutionWidth);
            o.Set("resolutionHeight", s.resolutionHeight);
            o.Set("fullscreen", s.fullscreen);
            o.Set("bindings", BindingsToJson(s.bindings));
            o.Set("gamepadBindings", BindingsToJson(s.gamepadBindings));
            o.Set("startTimeOfDay", s.startTimeOfDay);
            o.Set("startWeather", s.startWeather);
            o.Set("expertSteering", s.expertSteering);
            o.Set("rumbleIntensity", s.rumbleIntensity);
            o.Set("minimalHud", s.minimalHud);
            return o;
        }

        /// <summary>Binding table as the design's object shape: { "Throttle": "w", ... } in list order.</summary>
        public static JsonNode BindingsToJson(List<BindingOverride> list)
        {
            var o = JsonNode.NewObject();
            if (list == null) return o;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                if (b == null || string.IsNullOrEmpty(b.action) || string.IsNullOrEmpty(b.value)) continue;
                o.Set(b.action, b.value);
            }
            return o;
        }

        public static JsonNode LastRunToJson(LastRunData r)
        {
            var o = JsonNode.NewObject();
            o.Set("seed", r.seed);
            o.Set("distanceM", r.distanceM);
            o.Set("money", r.money);
            o.Set("cause", r.cause ?? "");
            return o;
        }

        public static JsonNode StatsToJson(PlayerStats p)
        {
            var o = JsonNode.NewObject();
            o.Set("runs", p.runs);
            o.Set("totalDistanceM", p.totalDistanceM);
            o.Set("bestDistanceM", p.bestDistanceM);
            o.Set("bestWheelieM", p.bestWheelieM);
            o.Set("bestWheelieS", p.bestWheelieS);
            o.Set("topSpeedMs", p.topSpeedMs);
            o.Set("totalNearMisses", p.totalNearMisses);
            o.Set("totalLaneSplits", p.totalLaneSplits);
            o.Set("totalLoopOuts", p.totalLoopOuts);
            o.Set("totalCrashes", p.totalCrashes);
            o.Set("totalEarned", p.totalEarned);
            o.Set("bestMoney", p.bestMoney);
            o.Set("bestNearMissCombo", p.bestNearMissCombo);
            return o;
        }

        // ------------------------------------------------------------------ read

        /// <summary>Parses and maps the text. Returns null (never throws) when the text is not a JSON object. Runs migrations.</summary>
        public static SaveData Deserialize(string text) => Deserialize(text, out _);

        /// <summary>As <see cref="Deserialize(string)"/>, also reporting the format version the text was written with (0 when it has none).</summary>
        public static SaveData Deserialize(string text, out int fileVersion)
        {
            fileVersion = 0;
            if (string.IsNullOrEmpty(text)) return null;
            if (!JsonParser.TryParse(text, out var root) || root == null || !root.IsObject) return null;
            try
            {
                var data = FromJson(root);
                fileVersion = data.version;
                SaveMigrations.Upgrade(data);
                return data;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Maps a parsed tree; a version member that is absent reads as 0 so <see cref="SaveMigrations"/> can upgrade it. No validation of ids here.</summary>
        public static SaveData FromJson(JsonNode root)
        {
            var d = new SaveData();
            if (root == null || !root.IsObject) return d;
            d.version = root.GetInt("version", 0);
            d.money = root.GetLong("money", 0);
            d.selectedBikeId = root.GetAny("selectedBikeId", "selectedBike")?.AsString("") ?? "";

            ReadStringList(root.GetAny("ownedBikeIds", "ownedBikes"), d.ownedBikeIds);
            ReadUpgrades(root.Get("upgrades"), d.upgrades);
            ReadStringList(root.GetAny("ownedGearIds", "ownedGear"), d.ownedGearIds);

            var eq = root.GetAny("equippedGearIds", "equippedGear");
            if (eq != null && eq.IsArray) ReadStringList(eq, d.equippedGearIds);
            else if (eq != null && eq.IsObject)
            {
                for (int slot = 0; slot < slotKeys.Length - 1; slot++)
                    d.SetEquipped((GearSlot)slot, eq.GetString(slotKeys[slot], ""));
            }

            d.settings = SettingsFromJson(root.Get("settings"), new GameSettingsData());
            d.stats = StatsFromJson(root.Get("stats"), new PlayerStats());
            d.lastRun = LastRunFromJson(root.Get("lastRun"), new LastRunData());
            return d;
        }

        static void ReadStringList(JsonNode arr, List<string> target)
        {
            target.Clear();
            if (arr == null || !arr.IsArray) return;
            for (int i = 0; i < arr.Items.Count; i++)
            {
                var item = arr.Items[i];
                if (item.Kind == JsonKind.String && !string.IsNullOrEmpty(item.String)) target.Add(item.String);
            }
        }

        static void ReadUpgrades(JsonNode node, List<BikeUpgradeState> target)
        {
            target.Clear();
            if (node == null) return;
            if (node.IsArray)
            {
                for (int i = 0; i < node.Items.Count; i++)
                {
                    var o = node.Items[i];
                    if (o == null || !o.IsObject) continue;
                    var u = UpgradeFromJson(o, o.GetString("bikeId", ""));
                    if (!string.IsNullOrEmpty(u.bikeId)) target.Add(u);
                }
            }
            else if (node.IsObject)
            {
                // Design-doc shape: { "kestrel650": { "engine": 1, ... } }
                for (int i = 0; i < node.Keys.Count; i++)
                {
                    var o = node.Values[i];
                    if (o == null || !o.IsObject) continue;
                    target.Add(UpgradeFromJson(o, node.Keys[i]));
                }
            }
        }

        static BikeUpgradeState UpgradeFromJson(JsonNode o, string bikeId)
        {
            return new BikeUpgradeState
            {
                bikeId = bikeId ?? "",
                engine = o.GetInt("engine"),
                ecu = o.GetInt("ecu"),
                suspension = o.GetInt("suspension"),
                brakes = o.GetInt("brakes"),
                tires = o.GetAny("tires", "tyres")?.AsInt() ?? 0,
                handling = o.GetInt("handling"),
            };
        }

        public static GameSettingsData SettingsFromJson(JsonNode o, GameSettingsData s)
        {
            if (s == null) s = new GameSettingsData();
            if (o == null || !o.IsObject) return s;
            s.speedUnit = ParseSpeedUnit(o.GetAny("speedUnit", "units"), s.speedUnit);
            s.cameraMode = ParseCameraMode(o.Get("cameraMode"), s.cameraMode);
            s.graphicsTier = ParseGraphicsTier(o.GetAny("graphicsTier", "qualityPreset"), s.graphicsTier);
            s.masterVolume = MathUtil.Clamp01(o.GetFloat("masterVolume", s.masterVolume));
            s.engineVolume = MathUtil.Clamp01(o.GetFloat("engineVolume", s.engineVolume));
            s.musicVolume = MathUtil.Clamp01(o.GetFloat("musicVolume", s.musicVolume));
            s.steerSensitivity = MathUtil.Clamp(o.GetFloat("steerSensitivity", s.steerSensitivity), 0.1f, 5f);
            s.wheelieAssist = o.GetBool("wheelieAssist", s.wheelieAssist);
            s.invertRiderWeight = o.GetBool("invertRiderWeight", s.invertRiderWeight);
            s.motionBlur = o.GetBool("motionBlur", s.motionBlur);
            s.showMinimap = o.GetBool("showMinimap", s.showMinimap);
            s.vsync = o.GetBool("vsync", s.vsync);
            s.targetFrameRate = o.GetInt("targetFrameRate", s.targetFrameRate);
            s.chill = o.GetBool("chill", s.chill);
            s.autoGearbox = o.GetAny("autoGearbox", "automaticGearbox")?.AsBool(s.autoGearbox) ?? s.autoGearbox;
            s.abs = o.GetBool("abs", s.abs);
            s.stabilityAssist = o.GetBool("stabilityAssist", s.stabilityAssist);
            s.tractionControl = o.GetBool("tractionControl", s.tractionControl);
            s.environmentVolume = MathUtil.Clamp01(o.GetFloat("environmentVolume", s.environmentVolume));
            s.effectsVolume = MathUtil.Clamp01(o.GetFloat("effectsVolume", s.effectsVolume));
            s.uiVolume = MathUtil.Clamp01(o.GetFloat("uiVolume", s.uiVolume));
            s.rainQuality = ParseRainQuality(o.Get("rainQuality"), s.rainQuality);
            s.resolutionWidth = MathUtil.Clamp(o.GetInt("resolutionWidth", s.resolutionWidth), 0, 16384);
            s.resolutionHeight = MathUtil.Clamp(o.GetInt("resolutionHeight", s.resolutionHeight), 0, 16384);
            if (s.resolutionWidth == 0 || s.resolutionHeight == 0) { s.resolutionWidth = 0; s.resolutionHeight = 0; }
            s.fullscreen = o.GetBool("fullscreen", s.fullscreen);
            ReadBindings(o.Get("bindings"), s.bindings ?? (s.bindings = new List<BindingOverride>()));
            ReadBindings(o.Get("gamepadBindings"), s.gamepadBindings ?? (s.gamepadBindings = new List<BindingOverride>()));
            // Free-ride start conditions (design §2.2): -1 = rolled; anything outside the known options reads as rolled.
            s.startTimeOfDay = Scenes.RunConditions.Sanitise(o.GetInt("startTimeOfDay", s.startTimeOfDay), Scenes.RunConditions.TimeOfDayCount);
            s.startWeather = Scenes.RunConditions.Sanitise(o.GetInt("startWeather", s.startWeather), Scenes.RunConditions.WeatherCount);
            s.expertSteering = o.GetBool("expertSteering", s.expertSteering);
            s.rumbleIntensity = MathUtil.Clamp01(o.GetFloat("rumbleIntensity", s.rumbleIntensity));
            s.minimalHud = o.GetBool("minimalHud", s.minimalHud);
            return s;
        }

        /// <summary>Reads a binding table: the design's object shape, or an array of { action, value } rows.</summary>
        static void ReadBindings(JsonNode node, List<BindingOverride> target)
        {
            target.Clear();
            if (node == null) return;
            if (node.IsObject)
            {
                for (int i = 0; i < node.Keys.Count; i++)
                {
                    var v = node.Values[i];
                    if (v == null || v.Kind != JsonKind.String) continue;
                    GameSettingsData.SetBinding(target, node.Keys[i], v.String);
                }
            }
            else if (node.IsArray)
            {
                for (int i = 0; i < node.Items.Count; i++)
                {
                    var row = node.Items[i];
                    if (row == null || !row.IsObject) continue;
                    GameSettingsData.SetBinding(target, row.GetString("action", ""), row.GetString("value", ""));
                }
            }
        }

        public static LastRunData LastRunFromJson(JsonNode o, LastRunData r)
        {
            if (r == null) r = new LastRunData();
            if (o == null || !o.IsObject) return r;
            r.seed = o.GetInt("seed", r.seed);
            r.distanceM = MathUtil.Max(0f, ReadMetres(o, "distanceM", "distanceKm", r.distanceM));
            r.money = Math.Max(0L, o.GetLong("money", r.money));
            string cause = o.GetString("cause", r.cause ?? "").Trim().ToLowerInvariant();
            if (cause == "crashed") cause = "crash";
            r.cause = cause == "crash" || cause == "caught" || cause == "quit" ? cause : "";
            return r;
        }

        public static PlayerStats StatsFromJson(JsonNode o, PlayerStats p)
        {
            if (p == null) p = new PlayerStats();
            if (o == null || !o.IsObject) return p;
            p.runs = o.GetAny("runs", "totalRuns")?.AsInt(p.runs) ?? p.runs;
            p.totalDistanceM = ReadMetres(o, "totalDistanceM", "totalDistanceKm", p.totalDistanceM);
            p.bestDistanceM = ReadMetres(o, "bestDistanceM", "bestDistanceKm", p.bestDistanceM);
            p.bestWheelieM = o.GetAny("bestWheelieM", "longestWheelieM")?.AsFloat(p.bestWheelieM) ?? p.bestWheelieM;
            p.bestWheelieS = o.GetAny("bestWheelieS", "longestWheelieS")?.AsFloat(p.bestWheelieS) ?? p.bestWheelieS;
            var top = o.Get("topSpeedMs");
            if (top != null) p.topSpeedMs = top.AsFloat(p.topSpeedMs);
            else { var kmh = o.Get("topSpeedKmh"); if (kmh != null) p.topSpeedMs = Units.KmhToMs(kmh.AsFloat(0f)); }
            p.totalNearMisses = o.GetInt("totalNearMisses", p.totalNearMisses);
            p.totalLaneSplits = o.GetInt("totalLaneSplits", p.totalLaneSplits);
            p.totalLoopOuts = o.GetInt("totalLoopOuts", p.totalLoopOuts);
            p.totalCrashes = o.GetInt("totalCrashes", p.totalCrashes);
            p.totalEarned = o.GetLong("totalEarned", p.totalEarned);
            p.bestMoney = o.GetLong("bestMoney", p.bestMoney);
            p.bestNearMissCombo = o.GetInt("bestNearMissCombo", p.bestNearMissCombo);
            return p;
        }

        static float ReadMetres(JsonNode o, string metresKey, string kmKey, float def)
        {
            var m = o.Get(metresKey);
            if (m != null) return m.AsFloat(def);
            var km = o.Get(kmKey);
            return km != null ? km.AsFloat(0f) * 1000f : def;
        }

        static SpeedUnit ParseSpeedUnit(JsonNode n, SpeedUnit def)
        {
            if (n == null) return def;
            if (n.Kind == JsonKind.Number) return n.AsInt() == (int)SpeedUnit.Mph ? SpeedUnit.Mph : SpeedUnit.Kmh;
            string s = n.AsString("").Trim().ToLowerInvariant();
            if (s == "mph" || s == "mi" || s == "imperial") return SpeedUnit.Mph;
            if (s == "kmh" || s == "km/h" || s == "km" || s == "metric") return SpeedUnit.Kmh;
            return def;
        }

        static CameraMode ParseCameraMode(JsonNode n, CameraMode def)
        {
            if (n == null) return def;
            if (n.Kind == JsonKind.Number) return n.AsInt() == (int)CameraMode.FirstPerson ? CameraMode.FirstPerson : CameraMode.ThirdPerson;
            string s = n.AsString("").Trim().ToLowerInvariant();
            if (s == "firstperson" || s == "first" || s == "helmet" || s == "fp") return CameraMode.FirstPerson;
            if (s == "thirdperson" || s == "third" || s == "chase" || s == "tp") return CameraMode.ThirdPerson;
            return def;
        }

        static GraphicsTier ParseGraphicsTier(JsonNode n, GraphicsTier def)
        {
            if (n == null) return def;
            if (n.Kind == JsonKind.Number) return (GraphicsTier)MathUtil.Clamp(n.AsInt(), 0, (int)GraphicsTier.Ultra);
            string s = n.AsString("").Trim().ToLowerInvariant();
            if (s == "low") return GraphicsTier.Low;
            if (s == "medium" || s == "med") return GraphicsTier.Medium;
            if (s == "high") return GraphicsTier.High;
            if (s == "ultra") return GraphicsTier.Ultra;
            return def;
        }

        static RainQuality ParseRainQuality(JsonNode n, RainQuality def)
        {
            if (n == null) return def;
            if (n.Kind == JsonKind.Number) return (RainQuality)MathUtil.Clamp(n.AsInt(), 0, (int)RainQuality.Ultra);
            string s = n.AsString("").Trim().ToLowerInvariant();
            if (s == "matchpreset" || s == "match" || s == "auto" || s == "preset") return RainQuality.MatchPreset;
            if (s == "low") return RainQuality.Low;
            if (s == "medium" || s == "med") return RainQuality.Medium;
            if (s == "high") return RainQuality.High;
            if (s == "ultra") return RainQuality.Ultra;
            return def;
        }
    }
}
