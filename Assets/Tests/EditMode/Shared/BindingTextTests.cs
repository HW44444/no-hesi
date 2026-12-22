using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Shared
{
    /// <summary>Save text of rebound controls (design §12.6 "bindings" / "gamepadBindings").</summary>
    public class BindingTextTests
    {
        [TestCase("button:4", 4)]
        [TestCase("Button:0", 0)]
        [TestCase("  button:19 ", 19)]
        public void Button_Parses(string text, int expected)
        {
            Assert.IsTrue(BindingText.TryParseButton(text, out int b));
            Assert.AreEqual(expected, b);
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("button:")]
        [TestCase("button:-1")]
        [TestCase("button:x")]
        [TestCase("axis:3")]
        [TestCase("w")]
        [TestCase("button:12345678")]
        public void Button_RejectsEverythingElse(string text) => Assert.IsFalse(BindingText.TryParseButton(text, out _));

        [TestCase("axis:JoyThrottle", "JoyThrottle")]
        [TestCase("axis:-JoyAxis5", "-JoyAxis5")]
        [TestCase("AXIS:+RiderWeight", "RiderWeight")]
        [TestCase("axis:10", "JoyAxis10")]
        [TestCase("axis:-7", "-JoyAxis7")]
        [TestCase(" axis: 1 ", "JoyAxis1")]
        public void Axis_Parses_NumbersMapToTheGenericAxes(string text, string expected)
        {
            Assert.IsTrue(BindingText.TryParseAxis(text, out string axis));
            Assert.AreEqual(expected, axis);
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("axis:")]
        [TestCase("axis:-")]
        [TestCase("axis:0")]
        [TestCase("axis:11")]
        [TestCase("button:4")]
        [TestCase("space")]
        public void Axis_RejectsEverythingElse(string text) => Assert.IsFalse(BindingText.TryParseAxis(text, out _));

        [Test]
        public void Format_RoundTripsThroughParse()
        {
            Assert.AreEqual("button:4", BindingText.FormatButton(4));
            Assert.AreEqual("button:0", BindingText.FormatButton(-3));
            Assert.AreEqual("axis:JoyThrottle", BindingText.FormatAxis("JoyThrottle", false));
            Assert.AreEqual("axis:-JoyAxis7", BindingText.FormatAxis("JoyAxis7", true));
            Assert.AreEqual("axis:-JoyAxis7", BindingText.FormatAxis("-JoyAxis7", true), "an already signed name is not signed twice");
            Assert.AreEqual("", BindingText.FormatAxis("", true));
            for (int n = 1; n <= BindingText.GenericAxisCount; n++)
            {
                foreach (bool inv in new[] { false, true })
                {
                    string signed = BindingText.SignedAxis(BindingText.GenericAxisStem + n, inv);
                    Assert.IsTrue(BindingText.TryParseAxis(BindingText.FormatAxis(signed, inv), out string back));
                    Assert.AreEqual(signed, back);
                    Assert.AreEqual(inv, BindingText.IsInverted(back));
                    Assert.AreEqual(BindingText.GenericAxisStem + n, BindingText.StripSign(back));
                }
            }
            Assert.IsFalse(BindingText.IsInverted(""));
            Assert.AreEqual("", BindingText.StripSign(null));
        }

        [TestCase("w", "w")]
        [TestCase(" Space ", "Space")]
        [TestCase("up", "UpArrow")]
        [TestCase("DOWN", "DownArrow")]
        [TestCase("left", "LeftArrow")]
        [TestCase("right", "RightArrow")]
        [TestCase("esc", "Escape")]
        [TestCase("enter", "Return")]
        [TestCase("ctrl", "LeftControl")]
        [TestCase("shift", "LeftShift")]
        [TestCase("7", "Alpha7")]
        [TestCase("LeftShift", "LeftShift")]
        [TestCase("", "")]
        [TestCase(null, "")]
        public void KeyNames_ExpandTheDesignDocumentSpellings(string text, string expected) => Assert.AreEqual(expected, BindingText.NormalizeKeyName(text));

        // ---- ResolveKeyConflicts: saved rebinds laid over the defaults (codes are arbitrary ints; 0 = unbound) ----

        [Test]
        public void Conflicts_AnUnlistedActionWhoseDefaultWasTaken_SwapsToTheTakersDefault()
        {
            // Defaults: A=10, B=20, C=30. The save moves A onto B's key.
            var defaults = new[] { 10, 20, 30 };
            var bound = new[] { 20, 20, 30 };
            var overridden = new[] { true, false, false };
            Assert.IsTrue(BindingText.ResolveKeyConflicts(bound, defaults, overridden, 0));
            CollectionAssert.AreEqual(new[] { 20, 10, 30 }, bound, "B takes A's old key, exactly what the capture screen does");
        }

        [Test]
        public void Conflicts_WhenTheTakersDefaultIsInUse_TheUnlistedActionIsUnbound()
        {
            // The save moves A onto B's key and C onto A's old key: nothing is free for B.
            var defaults = new[] { 10, 20, 30 };
            var bound = new[] { 20, 20, 10 };
            var overridden = new[] { true, false, true };
            Assert.IsTrue(BindingText.ResolveKeyConflicts(bound, defaults, overridden, 0));
            CollectionAssert.AreEqual(new[] { 20, 0, 10 }, bound);
        }

        [Test]
        public void Conflicts_ExplicitChoicesAreNeverTouched_AndNoConflictMeansNoChange()
        {
            var defaults = new[] { 10, 20, 30 };
            var same = new[] { 40, 40, 30 };   // the save binds A and B to one key on purpose
            Assert.IsFalse(BindingText.ResolveKeyConflicts(same, defaults, new[] { true, true, false }, 0));
            CollectionAssert.AreEqual(new[] { 40, 40, 30 }, same);

            var clean = new[] { 50, 20, 30 };
            Assert.IsFalse(BindingText.ResolveKeyConflicts(clean, defaults, new[] { true, false, false }, 0));
            CollectionAssert.AreEqual(new[] { 50, 20, 30 }, clean);

            var unbound = new[] { 0, 0, 30 };  // two unbound actions do not conflict with each other
            Assert.IsFalse(BindingText.ResolveKeyConflicts(unbound, new[] { 0, 0, 30 }, new[] { true, false, false }, 0));
        }

        [Test]
        public void Conflicts_ASaveWrittenAgainstOlderDefaults_EndsWithOneKeyPerAction()
        {
            // Older build: LookBack = X, WheelieAssist = T. The player had moved LookBack to V. Today's defaults put
            // WheelieAssist on V and LookBack on Tab, so the save's V collides with an action it never mentions.
            const int v = 118, tab = 9;
            var defaults = new[] { tab, v };          // [LookBack, WheelieAssist]
            var bound = new[] { v, v };
            Assert.IsTrue(BindingText.ResolveKeyConflicts(bound, defaults, new[] { true, false }, 0));
            CollectionAssert.AreEqual(new[] { v, tab }, bound);
        }

        [Test]
        public void Conflicts_BadArguments_AreIgnored()
        {
            Assert.IsFalse(BindingText.ResolveKeyConflicts(null, new[] { 1 }, new[] { true }, 0));
            Assert.IsFalse(BindingText.ResolveKeyConflicts(new[] { 1, 1 }, new[] { 1 }, new[] { true, false }, 0));
            Assert.IsFalse(BindingText.ResolveKeyConflicts(new[] { 1, 1 }, new[] { 1, 2 }, new[] { true }, 0));
        }
    }
}
