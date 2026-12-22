using System.Globalization;
using System.Threading;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Progression
{
    /// <summary>Design scenario 15: SaveData_RoundTripAndMigration.</summary>
    public class SaveSerializerTests
    {
        [Test]
        public void SaveData_RoundTripAndMigration_EveryFieldSurvives()
        {
            var original = SaveSerializerTestUtil.FullyPopulatedSave();
            string json = SaveSerializer.Serialize(original);
            var loaded = SaveSerializer.Deserialize(json);
            Assert.IsNotNull(loaded);
            Assert.AreEqual(SaveSerializerTestUtil.Fingerprint(original), SaveSerializerTestUtil.Fingerprint(loaded));
            Assert.AreEqual(1234567890123L, loaded.money);
            Assert.AreEqual(0.123f, loaded.settings.masterVolume, 0f);
            Assert.AreEqual(143200.5f, loaded.stats.totalDistanceM, 0f);
            Assert.AreEqual(83.72f, loaded.stats.topSpeedMs, 0f);
            Assert.AreEqual(SpeedUnit.Mph, loaded.settings.speedUnit);
            Assert.AreEqual(CameraMode.FirstPerson, loaded.settings.cameraMode);
            Assert.AreEqual(GraphicsTier.High, loaded.settings.graphicsTier);
            Assert.AreEqual(2, loaded.upgrades.Count);
            Assert.AreEqual(3, loaded.upgrades[0].suspension);
            Assert.AreEqual("helmet.neon", loaded.GetEquipped(GearSlot.Helmet));
            // Writing again yields byte-identical text (stable field order).
            Assert.AreEqual(json, SaveSerializer.Serialize(loaded));
        }

        [Test]
        public void RoundTrip_CompactAndPretty_AreEquivalent()
        {
            var original = SaveSerializerTestUtil.FullyPopulatedSave();
            var compact = SaveSerializer.Deserialize(SaveSerializer.Serialize(original, false));
            var pretty = SaveSerializer.Deserialize(SaveSerializer.Serialize(original, true));
            Assert.AreEqual(SaveSerializerTestUtil.Fingerprint(compact), SaveSerializerTestUtil.Fingerprint(pretty));
            Assert.Less(SaveSerializer.Serialize(original, false).Length, SaveSerializer.Serialize(original, true).Length);
        }

        [Test]
        public void RoundTrip_ThousandsOfRandomSaves_AreStable()
        {
            var rng = new System.Random(99);
            for (int i = 0; i < 1500; i++)
            {
                var d = RandomSave(rng);
                string a = SaveSerializer.Serialize(d, false);
                var back = SaveSerializer.Deserialize(a);
                Assert.IsNotNull(back, "iteration " + i);
                Assert.AreEqual(d.money, back.money);
                Assert.AreEqual(d.stats.totalDistanceM, back.stats.totalDistanceM, 0f);
                Assert.AreEqual(d.settings.steerSensitivity, back.settings.steerSensitivity, 0f);
                Assert.AreEqual(a, SaveSerializer.Serialize(back, false), "iteration " + i);
            }
        }

        static SaveData RandomSave(System.Random rng)
        {
            var d = Economy.NewGame();
            d.money = (long)(rng.NextDouble() * 1e9);
            var ids = BikeCatalog.Ids;
            for (int i = 1; i < ids.Count; i++) if (rng.Next(2) == 0) d.ownedBikeIds.Add(ids[i]);
            d.selectedBikeId = d.ownedBikeIds[rng.Next(d.ownedBikeIds.Count)];
            foreach (var b in d.ownedBikeIds)
            {
                var u = d.GetUpgrades(b);
                for (int c = 0; c < UpgradeCatalog.CategoryCount; c++) u.SetLevel((UpgradeCategory)c, rng.Next(4));
            }
            foreach (var g in GearCatalog.All) if (!d.OwnsGear(g.id) && rng.Next(3) == 0) d.ownedGearIds.Add(g.id);
            d.settings.steerSensitivity = (float)(0.1 + rng.NextDouble() * 4.9);
            d.settings.masterVolume = (float)rng.NextDouble();
            d.settings.speedUnit = rng.Next(2) == 0 ? SpeedUnit.Kmh : SpeedUnit.Mph;
            d.stats.totalDistanceM = (float)(rng.NextDouble() * 1e7);
            d.stats.runs = rng.Next(10000);
            d.stats.topSpeedMs = (float)(rng.NextDouble() * 100);
            return d;
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("not json at all")]
        [TestCase("{\"version\": 1, \"money\": ")]
        [TestCase("[1, 2, 3]")]
        [TestCase("42")]
        [TestCase("\"a string\"")]
        [TestCase("{\"money\": 1e999}")]
        [TestCase("\0\0\0\0")]
        public void Deserialize_CorruptText_ReturnsNullWithoutThrowing(string text)
        {
            SaveData result = null;
            Assert.DoesNotThrow(() => result = SaveSerializer.Deserialize(text));
            Assert.IsNull(result);
        }

        [Test]
        public void Deserialize_TruncatedSave_IsNull_ButParserGivesATypedException()
        {
            string json = SaveSerializer.Serialize(SaveSerializerTestUtil.FullyPopulatedSave());
            for (int cut = 1; cut < json.Length; cut += 37)
            {
                string truncated = json.Substring(0, cut);
                Assert.IsNull(SaveSerializer.Deserialize(truncated), "cut at " + cut);
                Assert.Throws<JsonParseException>(() => JsonParser.Parse(truncated));
            }
        }

        [Test]
        public void Deserialize_UnknownFieldsAreIgnored_MissingFieldsKeepDefaults()
        {
            string json = "{\"version\": 1, \"money\": 500, \"futureField\": {\"deep\": [1,2]}, \"settings\": {\"masterVolume\": 0.25, \"someNewToggle\": true}, \"stats\": {\"runs\": 3}}";
            var d = SaveSerializer.Deserialize(json);
            Assert.IsNotNull(d);
            Assert.AreEqual(500, d.money);
            Assert.AreEqual(0.25f, d.settings.masterVolume, 0f);
            Assert.AreEqual(0.9f, d.settings.engineVolume, 0f, "default kept");
            Assert.AreEqual(CameraMode.ThirdPerson, d.settings.cameraMode);
            Assert.AreEqual(3, d.stats.runs);
            Assert.AreEqual(0f, d.stats.totalDistanceM);
            // EnsureValid ran: the starter bike and default outfit are present.
            Assert.AreEqual(BikeCatalog.StarterBikeId, d.selectedBikeId);
            Assert.IsTrue(d.OwnsBike(BikeCatalog.StarterBikeId));
            Assert.AreEqual("helmet.black", d.GetEquipped(GearSlot.Helmet));
        }

        [Test]
        public void Deserialize_WrongTypes_FallBackToDefaults()
        {
            string json = "{\"version\": \"1\", \"money\": \"12\", \"selectedBikeId\": 7, \"ownedBikeIds\": \"kestrel650\", \"upgrades\": 5, \"settings\": [], \"stats\": {\"runs\": \"many\", \"totalDistanceM\": true}}";
            var d = SaveSerializer.Deserialize(json);
            Assert.IsNotNull(d);
            Assert.AreEqual(SaveData.CurrentVersion, d.version, "a v1 file is migrated to the current version");
            Assert.AreEqual(12, d.money, "numeric strings are accepted");
            Assert.AreEqual(BikeCatalog.StarterBikeId, d.selectedBikeId);
            Assert.AreEqual(0, d.stats.runs);
            Assert.AreEqual(1f, d.stats.totalDistanceM, "booleans read as 0/1");
            Assert.IsNotNull(d.settings);
        }

        [Test]
        public void Deserialize_V0File_NoVersion_UpgradesToCurrent()
        {
            string v0 = "{\"money\": 2500, \"selectedBikeId\": \"kestrel650\", \"ownedBikeIds\": [\"kestrel650\"], \"ownedGearIds\": [\"helmet.neon\"], \"stats\": {\"runs\": 4}}";
            var d = SaveSerializer.Deserialize(v0);
            Assert.IsNotNull(d);
            Assert.AreEqual(SaveData.CurrentVersion, d.version);
            Assert.AreEqual(2500, d.money);
            Assert.AreEqual(2500, d.stats.totalEarned, "v0→v1 back-fills lifetime earnings from the wallet");
            Assert.AreEqual("kestrel650", d.selectedBikeId, "owned selection is kept");
            CollectionAssert.Contains(d.ownedBikeIds, BikeCatalog.StarterBikeId);
            CollectionAssert.Contains(d.ownedBikeIds, "kestrel650");
            Assert.AreEqual(GearCatalog.WearableSlotCount, d.equippedGearIds.Count);
            Assert.AreEqual("helmet.black", d.GetEquipped(GearSlot.Helmet), "neon helmet owned but not equipped → default");
            Assert.IsTrue(d.OwnsGear("helmet.neon"));
            Assert.IsTrue(d.OwnsGear("pants.jeans"));
        }

        [Test]
        public void Migrations_StepCountsAndIdempotence()
        {
            var v0 = new SaveData { version = 0 };
            Assert.AreEqual(SaveData.CurrentVersion, SaveMigrations.Upgrade(v0), "one step per version");
            Assert.AreEqual(SaveData.CurrentVersion, v0.version);
            Assert.AreEqual(0, SaveMigrations.Upgrade(v0), "already current");
            var negative = new SaveData { version = -5 };
            Assert.AreEqual(SaveData.CurrentVersion, SaveMigrations.Upgrade(negative));
            var v1 = new SaveData { version = 1 };
            v1.settings.bindings = null; v1.settings.gamepadBindings = null; v1.lastRun = null;
            Assert.AreEqual(1, SaveMigrations.Upgrade(v1), "v1 → v2 is a single step");
            Assert.AreEqual(2, v1.version);
            Assert.IsNotNull(v1.settings.bindings);
            Assert.IsNotNull(v1.settings.gamepadBindings);
            Assert.IsNotNull(v1.lastRun);
            Assert.IsFalse(v1.lastRun.HasRun);
            var future = new SaveData { version = SaveData.CurrentVersion + 3 };
            Assert.AreEqual(0, SaveMigrations.Upgrade(future));
            Assert.AreEqual(SaveData.CurrentVersion, future.version, "what this build writes is this build's format, so the newer build migrates it again");
            Assert.IsTrue(future.OwnsBike(BikeCatalog.StarterBikeId), "but is still repaired");
            Assert.AreEqual(0, SaveMigrations.Upgrade(null));
        }

        [Test]
        public void Deserialize_ReportsTheVersionOfTheText()
        {
            Assert.IsNotNull(SaveSerializer.Deserialize("{\"version\": 7, \"money\": 5, \"nitro\": true}", out int version));
            Assert.AreEqual(7, version);
            Assert.IsNotNull(SaveSerializer.Deserialize("{\"money\": 5}", out version));
            Assert.AreEqual(0, version, "no version member");
            Assert.IsNull(SaveSerializer.Deserialize("{", out version));
            Assert.AreEqual(0, version);
        }

        [Test]
        public void Deserialize_DamagedNumbers_AreRepaired()
        {
            string json = "{\"version\": 2, \"money\": 1e30, \"settings\": {\"steerSensitivity\": \"NaN\", \"masterVolume\": \"NaN\", \"engineVolume\": \"Infinity\", \"uiVolume\": -3},"
                + " \"stats\": {\"runs\": -5, \"bestDistanceM\": 1e39, \"topSpeedMs\": -80, \"bestWheelieS\": \"NaN\", \"totalEarned\": -1, \"bestMoney\": 1e25}, \"lastRun\": {\"distanceM\": \"NaN\", \"money\": -7}}";
            var d = SaveSerializer.Deserialize(json);
            var fresh = new GameSettingsData();
            Assert.AreEqual(fresh.steerSensitivity, d.settings.steerSensitivity, 0f, "NaN reads as the default");
            Assert.AreEqual(fresh.masterVolume, d.settings.masterVolume, 0f);
            Assert.AreEqual(fresh.engineVolume, d.settings.engineVolume, 0f);
            Assert.AreEqual(0f, d.settings.uiVolume, 0f);
            Assert.AreEqual(Economy.MaxMoney, d.money, "an absurd wallet is capped, not emptied");
            Assert.AreEqual(0, d.stats.runs);
            Assert.AreEqual(0f, d.stats.bestDistanceM, 0f, "a best that can be beaten");
            Assert.AreEqual(0f, d.stats.topSpeedMs, 0f);
            Assert.AreEqual(0f, d.stats.bestWheelieS, 0f);
            Assert.AreEqual(0, d.stats.totalEarned);
            Assert.AreEqual(Economy.MaxMoney, d.stats.bestMoney);
            Assert.AreEqual(0f, d.lastRun.distanceM, 0f);
            Assert.AreEqual(0, d.lastRun.money);
            Economy.Default.ApplyRunToSave(d, new RunSummary { moneyTotal = 1000, distanceM = 500f });
            Assert.AreEqual(Economy.MaxMoney, d.money, "crediting a full wallet does not overflow");
            Assert.AreEqual(500f, d.stats.bestDistanceM, 0f);
        }

        [Test]
        public void Deserialize_IdsInAnotherSpelling_AndDuplicates_AreMerged()
        {
            string json = "{\"version\": 2, \"selectedBikeId\": \"KESTREL650\", \"ownedBikeIds\": [\"KESTREL650\", \"kestrel650\", \"kestrel650\"],"
                + " \"upgrades\": [{\"bikeId\": \"KESTREL650\", \"engine\": 2, \"ecu\": 9}, {\"bikeId\": \"kestrel650\", \"engine\": 1, \"brakes\": 3}, {\"bikeId\": \"vespo400\", \"tires\": 1}],"
                + " \"ownedGearIds\": [\"helmet.neon\", \"helmet.neon\"]}";
            var d = SaveSerializer.Deserialize(json);
            CollectionAssert.AreEqual(new[] { "vespo400", "kestrel650" }, d.ownedBikeIds);
            Assert.AreEqual("kestrel650", d.selectedBikeId);
            Assert.AreEqual(2, d.upgrades.Count);
            var u = d.GetUpgrades("kestrel650");
            Assert.AreEqual(2, u.engine, "the higher level of each track counts"); Assert.AreEqual(3, u.ecu, "clamped"); Assert.AreEqual(3, u.brakes);
            Assert.AreEqual(1, d.GetUpgrades("vespo400").tires);
            Assert.AreEqual(1, d.ownedGearIds.FindAll(id => id == "helmet.neon").Count);
            Assert.AreEqual(BikeCatalog.Get("kestrel650").peakTorqueNm * 1.12f, Economy.ResolveSelectedSpec(d).peakTorqueNm, 1e-3f, "and the upgrades reach the bike");
        }

        [Test]
        public void Deserialize_AcceptsTheDesignDocumentShape()
        {
            string design = @"{
  ""version"": 1,
  ""money"": 12450,
  ""ownedBikes"": [""vespo400"", ""kestrel650""],
  ""selectedBike"": ""kestrel650"",
  ""upgrades"": {
    ""kestrel650"": { ""engine"": 1, ""ecu"": 0, ""suspension"": 2, ""brakes"": 1, ""tyres"": 1, ""handling"": 0 }
  },
  ""ownedGear"": [""helmet.black"", ""jacket.black"", ""pants.jeans"", ""gloves.black"", ""boots.black"", ""helmet.neon""],
  ""equippedGear"": { ""helmet"": ""helmet.neon"", ""jacket"": ""jacket.black"", ""pants"": ""pants.jeans"", ""gloves"": ""gloves.black"", ""boots"": ""boots.black"" },
  ""stats"": {
    ""totalDistanceKm"": 143.2, ""totalRuns"": 31, ""bestDistanceKm"": 25.6, ""bestMoney"": 9120,
    ""longestWheelieM"": 412.0, ""longestWheelieS"": 14.1, ""bestNearMissCombo"": 9, ""topSpeedKmh"": 301.4
  },
  ""settings"": {
    ""units"": ""kmh"", ""cameraMode"": ""first"", ""wheelieAssist"": false, ""autoGearbox"": true, ""abs"": true,
    ""stabilityAssist"": false, ""chill"": false, ""qualityPreset"": ""medium"", ""masterVolume"": 0.8,
    ""bindings"": { ""Throttle"": ""w"", ""FrontBrake"": ""space"" },
    ""gamepadBindings"": { ""Throttle"": ""axis:10"" }
  },
  ""lastRun"": { ""seed"": 918273645, ""distanceKm"": 12.4, ""money"": 3995, ""cause"": ""crash"" }
}";
            var d = SaveSerializer.Deserialize(design);
            Assert.IsNotNull(d);
            Assert.AreEqual(12450, d.money);
            Assert.AreEqual("kestrel650", d.selectedBikeId);
            CollectionAssert.AreEquivalent(new[] { "vespo400", "kestrel650" }, d.ownedBikeIds);
            var up = d.GetUpgrades("kestrel650");
            Assert.AreEqual(1, up.engine); Assert.AreEqual(2, up.suspension); Assert.AreEqual(1, up.brakes); Assert.AreEqual(1, up.tires); Assert.AreEqual(0, up.handling);
            Assert.AreEqual("helmet.neon", d.GetEquipped(GearSlot.Helmet));
            Assert.AreEqual("pants.jeans", d.GetEquipped(GearSlot.Pants));
            Assert.AreEqual(143200f, d.stats.totalDistanceM, 0.5f);
            Assert.AreEqual(25600f, d.stats.bestDistanceM, 0.5f);
            Assert.AreEqual(31, d.stats.runs);
            Assert.AreEqual(412f, d.stats.bestWheelieM, 1e-3f);
            Assert.AreEqual(14.1f, d.stats.bestWheelieS, 1e-3f);
            Assert.AreEqual(Units.KmhToMs(301.4f), d.stats.topSpeedMs, 1e-3f);
            Assert.AreEqual(SpeedUnit.Kmh, d.settings.speedUnit);
            Assert.AreEqual(CameraMode.FirstPerson, d.settings.cameraMode);
            Assert.AreEqual(GraphicsTier.Medium, d.settings.graphicsTier);
            Assert.AreEqual(0.8f, d.settings.masterVolume, 0f);
            Assert.IsFalse(d.settings.wheelieAssist);
            // §12.6 members added in v2: assists, chill, bindings, lastRun.
            Assert.AreEqual(SaveData.CurrentVersion, d.version);
            Assert.IsTrue(d.settings.autoGearbox);
            Assert.IsTrue(d.settings.abs);
            Assert.IsFalse(d.settings.stabilityAssist);
            Assert.IsFalse(d.settings.chill);
            Assert.AreEqual("w", GameSettingsData.GetBinding(d.settings.bindings, "Throttle"));
            Assert.AreEqual("space", GameSettingsData.GetBinding(d.settings.bindings, "FrontBrake"));
            Assert.AreEqual("axis:10", GameSettingsData.GetBinding(d.settings.gamepadBindings, "Throttle"));
            Assert.IsNull(GameSettingsData.GetBinding(d.settings.gamepadBindings, "RearBrake"), "absent actions keep their defaults");
            Assert.AreEqual(918273645, d.lastRun.seed);
            Assert.AreEqual(12400f, d.lastRun.distanceM, 0.5f);
            Assert.AreEqual(3995, d.lastRun.money);
            Assert.AreEqual("crash", d.lastRun.cause);
            Assert.IsTrue(d.lastRun.HasRun);
        }

        [Test]
        public void Settings_V2Fields_RoundTrip_AndReadOppositeOfDefaults()
        {
            string json = "{\"version\":2,\"settings\":{\"autoGearbox\":false,\"abs\":false,\"stabilityAssist\":true,\"chill\":true,\"tractionControl\":false,"
                + "\"qualityPreset\":\"ultra\",\"rainQuality\":\"Low\",\"environmentVolume\":0.3,\"effectsVolume\":0.4,\"uiVolume\":0.5,"
                + "\"resolutionWidth\":2560,\"resolutionHeight\":1440,\"fullscreen\":false,\"expertSteering\":true,\"rumbleIntensity\":7,\"minimalHud\":true,"
                + "\"bindings\":[{\"action\":\"Pause\",\"value\":\"P\"}],\"gamepadBindings\":{\"Steer\":\"axis:-JoyAxis3\",\"Bogus\":7}},"
                + "\"lastRun\":{\"seed\":-12,\"distanceM\":800.5,\"money\":-40,\"cause\":\"Caught\"}}";
            var d = SaveSerializer.Deserialize(json);
            Assert.IsNotNull(d);
            var s = d.settings;
            Assert.IsFalse(s.autoGearbox); Assert.IsFalse(s.abs); Assert.IsTrue(s.stabilityAssist); Assert.IsTrue(s.chill); Assert.IsFalse(s.tractionControl);
            Assert.AreEqual(GraphicsTier.Ultra, s.graphicsTier);
            Assert.AreEqual(RainQuality.Low, s.rainQuality);
            Assert.AreEqual(GraphicsTier.Low, s.EffectiveRainTier);
            Assert.AreEqual(0.3f, s.environmentVolume, 1e-6f); Assert.AreEqual(0.4f, s.effectsVolume, 1e-6f); Assert.AreEqual(0.5f, s.uiVolume, 1e-6f);
            Assert.AreEqual(2560, s.resolutionWidth); Assert.AreEqual(1440, s.resolutionHeight); Assert.IsFalse(s.fullscreen);
            Assert.IsTrue(s.expertSteering); Assert.IsTrue(s.minimalHud);
            Assert.AreEqual(1f, s.rumbleIntensity, 1e-6f, "clamped");
            var older = SaveSerializer.Deserialize("{\"version\":2,\"settings\":{\"abs\":false}}").settings;
            Assert.IsFalse(older.expertSteering); Assert.IsFalse(older.minimalHud);
            Assert.AreEqual(0.7f, older.rumbleIntensity, 1e-6f, "a save from before the setting existed keeps the default");
            Assert.AreEqual("P", GameSettingsData.GetBinding(s.bindings, "Pause"), "the array-of-rows shape is accepted too");
            Assert.AreEqual("axis:-JoyAxis3", GameSettingsData.GetBinding(s.gamepadBindings, "Steer"));
            Assert.AreEqual(1, s.gamepadBindings.Count, "non-string values are dropped");
            Assert.AreEqual(-12, d.lastRun.seed);
            Assert.AreEqual(800.5f, d.lastRun.distanceM, 1e-3f);
            Assert.AreEqual(0, d.lastRun.money, "negative payouts clamp to 0");
            Assert.AreEqual("caught", d.lastRun.cause);

            string again = SaveSerializer.Serialize(d);
            var back = SaveSerializer.Deserialize(again);
            Assert.AreEqual(SaveSerializerTestUtil.Fingerprint(d), SaveSerializerTestUtil.Fingerprint(back));
            Assert.AreEqual(again, SaveSerializer.Serialize(back));

            var half = SaveSerializer.Deserialize("{\"version\":2,\"settings\":{\"resolutionWidth\":1920,\"rainQuality\":\"soggy\"},\"lastRun\":{\"cause\":\"exploded\"}}");
            Assert.AreEqual(0, half.settings.resolutionWidth, "a resolution needs both dimensions; otherwise native");
            Assert.AreEqual(RainQuality.MatchPreset, half.settings.rainQuality, "unknown alias keeps the default");
            Assert.AreEqual(half.settings.graphicsTier, half.settings.EffectiveRainTier);
            Assert.IsFalse(half.lastRun.HasRun, "unknown causes are dropped");
        }

        [Test]
        public void BindingOverrides_SetGetReplaceRemove()
        {
            var list = new System.Collections.Generic.List<BindingOverride>();
            Assert.IsNull(GameSettingsData.GetBinding(list, "Throttle"));
            GameSettingsData.SetBinding(list, "Throttle", "W");
            GameSettingsData.SetBinding(list, "Pause", "P");
            GameSettingsData.SetBinding(list, "Throttle", "UpArrow");
            Assert.AreEqual(2, list.Count, "a second set replaces");
            Assert.AreEqual("UpArrow", GameSettingsData.GetBinding(list, "Throttle"));
            GameSettingsData.SetBinding(list, "Throttle", "");
            Assert.AreEqual(1, list.Count, "an empty value removes the override");
            Assert.IsNull(GameSettingsData.GetBinding(list, "Throttle"));
            GameSettingsData.SetBinding(list, "", "X");
            GameSettingsData.SetBinding(null, "A", "X");
            Assert.AreEqual(1, list.Count);
        }

        [Test]
        public void Enums_AcceptNumbersAndAliases()
        {
            var d = SaveSerializer.Deserialize("{\"version\":1,\"settings\":{\"speedUnit\":1,\"cameraMode\":\"ThirdPerson\",\"graphicsTier\":\"HIGH\"}}");
            Assert.AreEqual(SpeedUnit.Mph, d.settings.speedUnit);
            Assert.AreEqual(CameraMode.ThirdPerson, d.settings.cameraMode);
            Assert.AreEqual(GraphicsTier.High, d.settings.graphicsTier);
            var e = SaveSerializer.Deserialize("{\"version\":1,\"settings\":{\"speedUnit\":\"furlongs\",\"cameraMode\":\"drone\",\"graphicsTier\":9}}");
            Assert.AreEqual(SpeedUnit.Kmh, e.settings.speedUnit, "unknown alias keeps the default");
            Assert.AreEqual(CameraMode.ThirdPerson, e.settings.cameraMode);
            Assert.AreEqual(GraphicsTier.Ultra, e.settings.graphicsTier, "numbers clamp to the highest preset");
            var u = SaveSerializer.Deserialize("{\"version\":1,\"settings\":{\"qualityPreset\":\"Ultra\"}}");
            Assert.AreEqual(GraphicsTier.Ultra, u.settings.graphicsTier, "the design's qualityPreset alias reads the Ultra preset");
        }

        [Test]
        public void Serialize_IsCultureInvariant_UnderGermanCulture()
        {
            var original = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Thread.CurrentThread.CurrentUICulture = new CultureInfo("de-DE");
                var d = SaveSerializerTestUtil.FullyPopulatedSave();
                string json = SaveSerializer.Serialize(d, false);
                StringAssert.Contains("\"masterVolume\":0.123", json);
                StringAssert.Contains("\"totalDistanceM\":143200.5", json);
                Assert.IsFalse(json.Contains("0,123"), "decimal comma must never appear");
                var back = SaveSerializer.Deserialize(json);
                Assert.AreEqual(SaveSerializerTestUtil.Fingerprint(d), SaveSerializerTestUtil.Fingerprint(back));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = original;
                Thread.CurrentThread.CurrentUICulture = original;
            }
        }

        [Test]
        public void Serialize_NullInput_WritesAValidEmptySave()
        {
            string json = SaveSerializer.Serialize(null);
            var d = SaveSerializer.Deserialize(json);
            Assert.IsNotNull(d);
            Assert.AreEqual(0, d.money);
            Assert.AreEqual(BikeCatalog.StarterBikeId, d.selectedBikeId);
            StringAssert.Contains("\"format\": \"nohesi-save\"", json);
        }

        [Test]
        public void Serialize_HandlesNullListsAndNullEntries()
        {
            var d = new SaveData { ownedBikeIds = null, upgrades = null, ownedGearIds = null, equippedGearIds = null, settings = null, stats = null, selectedBikeId = null };
            string json = SaveSerializer.Serialize(d);
            var back = SaveSerializer.Deserialize(json);
            Assert.IsNotNull(back);
            var e = new SaveData();
            e.upgrades.Add(null); e.ownedBikeIds.Add(null); e.equippedGearIds.Add(null);
            Assert.IsNotNull(SaveSerializer.Deserialize(SaveSerializer.Serialize(e)));
        }
    }
}
