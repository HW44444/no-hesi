using NoHesi.Core;
using NoHesi.Core.Scenes;
using NUnit.Framework;

namespace NoHesi.Tests.Scenes
{
    /// <summary>Free-ride start conditions (design §2.2): the stored choice, the Garage's cycling order, what a run resolves to, and persistence in the save.</summary>
    public class RunConditionsTests
    {
        [Test]
        public void Defaults_AreCareer_BothConditionsRolled()
        {
            var s = new GameSettingsData();
            Assert.AreEqual(RunConditions.Random, s.startTimeOfDay);
            Assert.AreEqual(RunConditions.Random, s.startWeather);
            Assert.IsFalse(RunConditions.IsFreeRide(s));
            Assert.IsFalse(RunConditions.IsFreeRide(null));
            s.startWeather = 2;
            Assert.IsTrue(RunConditions.IsFreeRide(s), "one chosen condition is enough");
        }

        [Test]
        public void Next_CyclesRandomThenEveryOptionThenRandomAgain()
        {
            int c = RunConditions.Random;
            var seen = new System.Collections.Generic.List<int>();
            for (int i = 0; i < RunConditions.TimeOfDayCount + 1; i++) { c = RunConditions.Next(c, RunConditions.TimeOfDayCount); seen.Add(c); }
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, RunConditions.Random }, seen);
            Assert.AreEqual(0, RunConditions.Next(-7, RunConditions.WeatherCount), "garbage is treated as random");
            Assert.AreEqual(0, RunConditions.Next(99, RunConditions.WeatherCount));
            Assert.AreEqual(RunConditions.Random, RunConditions.Next(2, RunConditions.WeatherCount));
        }

        [Test]
        public void Resolve_UsesTheChoice_OrTheRollWhenNothingIsChosen()
        {
            Assert.AreEqual(2, RunConditions.Resolve(2, 4, 0), "the player's choice wins over the roll");
            Assert.AreEqual(3, RunConditions.Resolve(RunConditions.Random, 4, 3), "career: the roll");
            Assert.AreEqual(1, RunConditions.Resolve(9, 3, 1), "an out-of-range choice falls back to the roll");
            Assert.AreEqual(2, RunConditions.Resolve(RunConditions.Random, 3, 17), "the roll is clamped into range");
            Assert.AreEqual(0, RunConditions.Resolve(RunConditions.Random, 3, -4));
            Assert.AreEqual(0, RunConditions.Resolve(1, 0, 1), "no options at all");
            Assert.AreEqual(RunConditions.Random, RunConditions.Sanitise(4, 4));
            Assert.AreEqual(3, RunConditions.Sanitise(3, 4));
        }

        [Test]
        public void Labels_NameEveryOption_AndRandom()
        {
            CollectionAssert.AreEqual(new[] { "Day", "Sunset", "Night", "Sunrise" },
                new[] { RunConditions.TimeOfDayLabel(0), RunConditions.TimeOfDayLabel(1), RunConditions.TimeOfDayLabel(2), RunConditions.TimeOfDayLabel(3) });
            CollectionAssert.AreEqual(new[] { "Clear", "Overcast", "Rain" },
                new[] { RunConditions.WeatherLabel(0), RunConditions.WeatherLabel(1), RunConditions.WeatherLabel(2) });
            Assert.AreEqual("Random", RunConditions.TimeOfDayLabel(RunConditions.Random));
            Assert.AreEqual("Random", RunConditions.WeatherLabel(3));
            Assert.AreEqual("Random", RunConditions.TimeOfDayLabel(4));
        }

        [Test]
        public void Choice_SurvivesASaveRoundTrip_AndOldSavesReadAsCareer()
        {
            var data = new SaveData();
            data.settings.startTimeOfDay = 2;   // Night
            data.settings.startWeather = 2;     // Rain
            string json = SaveSerializer.Serialize(data);
            StringAssert.Contains("startTimeOfDay", json);
            var back = SaveSerializer.Deserialize(json);
            Assert.AreEqual(2, back.settings.startTimeOfDay);
            Assert.AreEqual(2, back.settings.startWeather);

            // A save written before the fields existed, and one carrying values no build knows.
            var old = SaveSerializer.Deserialize("{\"version\":2,\"settings\":{\"chill\":true}}");
            Assert.AreEqual(RunConditions.Random, old.settings.startTimeOfDay);
            Assert.AreEqual(RunConditions.Random, old.settings.startWeather);
            var odd = SaveSerializer.Deserialize("{\"version\":2,\"settings\":{\"startTimeOfDay\":42,\"startWeather\":-9}}");
            Assert.AreEqual(RunConditions.Random, odd.settings.startTimeOfDay, "an option this build does not know reads as rolled");
            Assert.AreEqual(RunConditions.Random, odd.settings.startWeather);
            // Every valid value survives, including the last option of each.
            for (int t = RunConditions.Random; t < RunConditions.TimeOfDayCount; t++)
            {
                for (int w = RunConditions.Random; w < RunConditions.WeatherCount; w++)
                {
                    var d = new SaveData();
                    d.settings.startTimeOfDay = t; d.settings.startWeather = w;
                    var r = SaveSerializer.Deserialize(SaveSerializer.Serialize(d));
                    Assert.AreEqual(t, r.settings.startTimeOfDay);
                    Assert.AreEqual(w, r.settings.startWeather);
                }
            }
        }
    }
}
