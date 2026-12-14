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
    }
}
