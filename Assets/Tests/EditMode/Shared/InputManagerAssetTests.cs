using System.Collections.Generic;
using System.IO;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Shared
{
    /// <summary>
    /// ProjectSettings/InputManager.asset against the code that reads it. The gamepad defaults must be joystick-only
    /// axes: when the steer axis was "Horizontal" (which the Input Manager also maps to A/D and the arrow keys) the
    /// keyboard steered through the gamepad path, past the key bindings and the keyboard ramp.
    /// </summary>
    public class InputManagerAssetTests
    {
        sealed class Axis
        {
            public string Name = "";
            public int Type = -1, AxisIndex = -1, Invert = -1;
            public string Positive = "", Negative = "", AltPositive = "", AltNegative = "";
            public bool HasKeys => Positive.Length + Negative.Length + AltPositive.Length + AltNegative.Length > 0;
        }

        const int TypeKeyOrButton = 0, TypeJoystick = 2;

        static string FindAsset()
        {
            foreach (string start in new[] { Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
            {
                var dir = string.IsNullOrEmpty(start) ? null : new DirectoryInfo(start);
                for (int depth = 0; dir != null && depth < 12; depth++, dir = dir.Parent)
                {
                    string candidate = Path.Combine(dir.FullName, "ProjectSettings", "InputManager.asset");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return null;
        }

        static List<Axis> Load()
        {
            string path = FindAsset();
            Assert.IsNotNull(path, "ProjectSettings/InputManager.asset was not found above the test directory");
            var axes = new List<Axis>();
            Axis cur = null;
            foreach (string rawLine in File.ReadAllLines(path))
            {
                string line = rawLine.Trim();
                if (line.StartsWith("- serializedVersion:")) { cur = new Axis(); axes.Add(cur); continue; }
                if (cur == null) continue;
                int colon = line.IndexOf(':');
                if (colon < 0) continue;
                string key = line.Substring(0, colon).Trim(), value = line.Substring(colon + 1).Trim();
                switch (key)
                {
                    case "m_Name": cur.Name = value; break;
                    case "type": cur.Type = int.Parse(value); break;
                    case "axis": cur.AxisIndex = int.Parse(value); break;
                    case "invert": cur.Invert = int.Parse(value); break;
                    case "positiveButton": cur.Positive = value; break;
                    case "negativeButton": cur.Negative = value; break;
                    case "altPositiveButton": cur.AltPositive = value; break;
                    case "altNegativeButton": cur.AltNegative = value; break;
                }
            }
            Assert.Greater(axes.Count, 10, "the asset parsed");
            return axes;
        }

        static List<Axis> Named(List<Axis> axes, string name) => axes.FindAll(a => a.Name == name);

        static Axis SingleJoystickAxis(List<Axis> axes, string signedName)
        {
            string name = BindingText.StripSign(signedName);
            var hits = Named(axes, name);
            Assert.AreEqual(1, hits.Count, "\"" + name + "\" must be defined exactly once: Unity merges same-named axes, so a second entry (a keyboard one in particular) would drive the action as well");
            Assert.AreEqual(TypeJoystick, hits[0].Type, "\"" + name + "\" must be a joystick axis");
            Assert.IsFalse(hits[0].HasKeys, "\"" + name + "\" must not carry keys or buttons");
            return hits[0];
        }

        [Test]
        public void DefaultGamepadAxes_AreJoystickOnly_AndOnTheDesignedSticksAndTriggers()
        {
            var axes = Load();
            Assert.AreEqual(0, SingleJoystickAxis(axes, InputAxes.Steer).AxisIndex, "steer: left stick X");
            Assert.AreEqual(9, SingleJoystickAxis(axes, InputAxes.Throttle).AxisIndex, "throttle: right trigger (10th axis)");
            Assert.AreEqual(8, SingleJoystickAxis(axes, InputAxes.FrontBrake).AxisIndex, "front brake: left trigger (9th axis)");
            var weight = SingleJoystickAxis(axes, InputAxes.RiderWeight);
            Assert.AreEqual(1, weight.AxisIndex, "rider weight: left stick Y (design §3.1), not the right stick");
            Assert.AreEqual(1, weight.Invert, "stick up is forward (+1)");
            Assert.AreEqual(6, SingleJoystickAxis(axes, InputAxes.WheelieAssist).AxisIndex, "d-pad vertical (7th axis)");
            Assert.AreEqual(6, SingleJoystickAxis(axes, InputAxes.UnitsToggle).AxisIndex);
            Assert.IsFalse(BindingText.IsInverted(InputAxes.WheelieAssist), "d-pad up");
            Assert.IsTrue(BindingText.IsInverted(InputAxes.UnitsToggle), "d-pad down");
        }

        [Test]
        public void GenericAxes_OneToTen_ExistForTheCaptureScreen()
        {
            var axes = Load();
            for (int n = 1; n <= BindingText.GenericAxisCount; n++)
            {
                var a = SingleJoystickAxis(axes, BindingText.GenericAxisStem + n);
                Assert.AreEqual(n - 1, a.AxisIndex, "JoyAxis" + n + " is the n-th joystick axis");
                Assert.AreEqual(0, a.Invert, "generic axes are raw; bindings carry their own sign");
            }
            Assert.AreEqual(0, Named(axes, BindingText.GenericAxisStem + (BindingText.GenericAxisCount + 1)).Count);
        }

        [Test]
        public void RiderControls_HaveNoKeyboardAxes_KeysGoThroughTheBindings()
        {
            // Throttle, brakes, steering and weight keys are read with Input.GetKey from InputBindings so that they can
            // be rebound; an Input Manager key axis with a rider-control name would be a second, fixed set of keys.
            var axes = Load();
            foreach (string name in new[] { "Throttle", "FrontBrake", "RearBrake", "Steer", "Weight" })
                Assert.AreEqual(0, Named(axes, name).Count, "unused Input Manager axis \"" + name + "\"");
            foreach (var a in axes)
            {
                if (a.Type != TypeKeyOrButton) continue;
                CollectionAssert.Contains(new[] { "Horizontal", "Vertical", "Submit", "Cancel" }, a.Name, "key axes are for menu navigation only");
            }
        }

        [Test]
        public void MenuNavigationAxes_ArePresent()
        {
            var axes = Load();
            foreach (string name in new[] { "Horizontal", "Vertical" })
            {
                var hits = Named(axes, name);
                Assert.AreEqual(2, hits.Count, name + ": one keyboard and one joystick entry (UiNavigation reads both through the one name)");
                Assert.IsTrue(hits.Exists(a => a.Type == TypeKeyOrButton && a.HasKeys));
                Assert.IsTrue(hits.Exists(a => a.Type == TypeJoystick));
            }
            Assert.AreEqual(1, Named(axes, "Submit").Count);
            Assert.AreEqual(1, Named(axes, "Cancel").Count);
        }
    }
}
