using NoHesi.Core;
using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class PopupFlightTests
    {
        const float W = 1920f, H = 1080f, LabelW = 260f, LabelH = 40f, HomeX = 36f, HomeY = 130f;

        static void At(float sx, float sy, float remaining, out float x, out float y)
            => PopupFlight.Position(sx, sy, HomeX, HomeY, W, H, LabelW, LabelH, remaining, out x, out y);

        [Test]
        public void FromAnywhereOnScreen_ItNeverCoversTheMiddle_AndEndsInItsPlace()
        {
            for (float sx = -200f; sx <= W + 200f; sx += 45f)
                for (float sy = -100f; sy <= H + 100f; sy += 45f)
                {
                    At(sx, sy, 1f, out float px, out float py);
                    for (int i = 100; i >= 0; i--)
                    {
                        At(sx, sy, i / 100f, out float x, out float y);
                        Assert.IsFalse(PopupFlight.Covers(x, y, W, H, LabelW, LabelH), $"from {sx},{sy} at {i} %: {x},{y}");
                        Assert.That(x, Is.InRange(0f, W - LabelW + 0.01f)); Assert.That(y, Is.InRange(0f, H - LabelH + 0.01f));
                        Assert.Less(MathUtil.Abs(x - px) + MathUtil.Abs(y - py), 60f, "no jumps");
                        px = x; py = y;
                    }
                    Assert.AreEqual(HomeX, px, 1e-3f); Assert.AreEqual(HomeY, py, 1e-3f);
                }
        }

        [Test]
        public void StartsWhereTheEventIs_MovedOnlyOutOfTheMiddle()
        {
            At(1500f, 700f, 1f, out float x, out float y);
            Assert.AreEqual(1500f, x, 1e-3f); Assert.AreEqual(700f, y, 1e-3f, "a car passed on the right, beside the road ahead");
            At(200f, 700f, 1f, out x, out y);
            Assert.AreEqual(200f, x, 1e-3f); Assert.AreEqual(700f, y, 1e-3f);
            At(1200f, 500f, 1f, out x, out y);
            Assert.AreEqual(0.7f * W, x, 1e-2f, "right of the middle: to its right side"); Assert.AreEqual(500f, y, 1e-3f);
            At(400f, 500f, 1f, out x, out y);
            Assert.AreEqual(0.3f * W - LabelW, x, 1e-2f, "left of it: to its left side");
            At(960f - LabelW * 0.5f, 740f, 1f, out x, out y);
            Assert.AreEqual(0.7f * H, y, 1e-2f, "at the bike: just under it");
        }

        [Test]
        public void FromTheLeftSide_ItFliesStraight()
        {
            At(150f, 900f, 0.5f, out float x, out float y);
            Assert.AreEqual((150f + HomeX) * 0.5f, x, 1e-2f);
            Assert.AreEqual((900f + HomeY) * 0.5f, y, 1e-2f);
        }
    }
}
