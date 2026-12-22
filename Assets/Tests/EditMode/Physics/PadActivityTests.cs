using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Physics
{
    public class PadActivityTests
    {
        [Test]
        public void ThePadTouchedLast_IsTheActiveOne()
        {
            var a = new PadActivity();
            Assert.AreEqual(-1, a.ActivePad);
            a.Report(0, true, 10); a.Report(1, true, 500);
            Assert.AreEqual(-1, a.ActivePad, "plugged in is not in use");
            a.Report(0, true, 10); a.Report(1, true, 501);
            Assert.AreEqual(1, a.ActivePad);
            a.Report(0, true, 11); a.Report(1, true, 501);
            Assert.AreEqual(0, a.ActivePad, "the player picked up the other one");
            a.Report(1, false, 0);
            Assert.AreEqual(0, a.ActivePad);
            a.Report(0, false, 0);
            Assert.AreEqual(-1, a.ActivePad, "unplugged");
            Assert.IsFalse(a.IsConnected(0));
            a.Report(0, true, 99);
            Assert.AreEqual(-1, a.ActivePad, "plugged in again: a new baseline");
            a.Report(0, true, 100);
            Assert.AreEqual(0, a.ActivePad);
            a.Report(-1, true, 1); a.Report(7, true, 1);
            Assert.AreEqual(0, a.ActivePad);
            Assert.IsFalse(a.IsConnected(7));
        }

        [TestCase(0f, 0)]
        [TestCase(-1f, 0)]
        [TestCase(1f, 65535)]
        [TestCase(3f, 65535)]
        [TestCase(0.5f, 32768)]
        [TestCase(float.NaN, 0)]
        public void MotorWord(float value, int expected) => Assert.AreEqual(expected, PadActivity.MotorWord(value));
    }
}
