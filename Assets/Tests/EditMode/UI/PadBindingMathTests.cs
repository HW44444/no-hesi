using NoHesi.Core;
using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class PadBindingMathTests
    {
        [TestCase("ShiftUp", "button:5", "CameraToggle", "button:5", true)]
        [TestCase("ShiftUp", "button:5", "CameraToggle", "button:3", false)]
        [TestCase("ShiftUp", "button:6", "CameraToggle", "axis:JoyAxis6", false)]
        [TestCase("ShiftUp", "axis:JoyAxis6", "CameraToggle", "button:6", false)]
        [TestCase("WheelieAssist", "axis:JoyAxis7", "UnitsToggle", "axis:-JoyAxis7", false)]   // d-pad up and down
        [TestCase("ShiftUp", "axis:JoyAxis7", "WheelieAssist", "axis:JoyAxis7", true)]
        [TestCase("ShiftUp", "axis:-JoyAxis1", "Steer", "axis:JoyAxis1", true)]                // steering uses both directions
        [TestCase("Throttle", "axis:JoyAxis3", "FrontBrake", "axis:-JoyAxis3", false)]         // both triggers on one axis
        [TestCase("ShiftUp", "", "CameraToggle", "", false)]
        [TestCase("ShiftUp", null, "CameraToggle", "button:1", false)]
        public void Clash(string a, string textA, string b, string textB, bool expected)
        {
            Assert.AreEqual(expected, PadBindingMath.Clash(a, textA, b, textB));
            Assert.AreEqual(expected, PadBindingMath.Clash(b, textB, a, textA), "symmetric");
        }

        [Test]
        public void NamedDefaults_AreTheGenericAxesACaptureReports()
        {
            // The capture sees the right trigger as JoyAxis10; the default throttle is bound to it as "JoyThrottle".
            Assert.IsTrue(PadBindingMath.Clash("RearBrake", "axis:JoyAxis10", "Throttle", BindingText.FormatAxis(InputAxes.Throttle, false)));
            Assert.IsTrue(PadBindingMath.Clash("RearBrake", "axis:JoyAxis9", "FrontBrake", BindingText.FormatAxis(InputAxes.FrontBrake, false)));
            Assert.IsFalse(PadBindingMath.Clash("RearBrake", "axis:JoyAxis9", "Throttle", BindingText.FormatAxis(InputAxes.Throttle, false)));
            Assert.IsTrue(PadBindingMath.Clash("ShiftUp", "axis:JoyAxis2", "Weight", BindingText.FormatAxis(InputAxes.RiderWeight, false)));
            // RiderWeight is JoyAxis2 inverted: as a one-direction binding its positive side is the axis' negative one.
            Assert.IsTrue(PadBindingMath.Clash("ShiftUp", "axis:-JoyAxis2", "ShiftDown", BindingText.FormatAxis(InputAxes.RiderWeight, false)));
            Assert.IsFalse(PadBindingMath.Clash("ShiftUp", "axis:JoyAxis2", "ShiftDown", BindingText.FormatAxis(InputAxes.RiderWeight, false)));
        }
    }
}
