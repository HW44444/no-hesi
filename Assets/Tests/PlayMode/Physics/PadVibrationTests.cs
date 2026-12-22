using System.Collections;
using NoHesi.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode
{
    /// <summary>The rumble's way to the pad, with a stand-in for the platform's vibration API.</summary>
    public class PadVibrationTests
    {
        sealed class FakeMotors : IPadMotors
        {
            public readonly bool[] Connected = new bool[PadActivity.MaxPads];
            public readonly uint[] Counter = new uint[PadActivity.MaxPads];
            public readonly ushort[] Low = new ushort[PadActivity.MaxPads], High = new ushort[PadActivity.MaxPads];
            public bool Available => true;
            public bool TryGetState(int pad, out uint stateCounter) { stateCounter = Counter[pad]; return Connected[pad]; }
            public void SetMotors(int pad, ushort low, ushort high) { Low[pad] = low; High[pad] = high; }
        }

        MotorcycleController bike;
        PadVibration vibration;
        FakeMotors motors;

        [SetUp]
        public void SetUp()
        {
            bike = BikeTestRig.CreateBike(new BikeSpec(), new Vector3(0f, 5f, 0f));
            vibration = bike.GetComponent<PadVibration>();
            Assert.IsNotNull(vibration, "the builder adds it beside the RumbleDriver");
            motors = new FakeMotors();
            vibration.Motors = motors;
            vibration.stopWhenUnfocused = false;        // a test runner's window rarely is
            bike.GetComponent<RumbleDriver>().intensity = 1f;
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            if (bike != null) BikeTestRig.Destroy(bike.gameObject);
            bike = null;
        }

        static IEnumerator Pulse()
        {
            RunEvents.RaiseNearMiss(new NearMissInfo { GapM = 0.2f, ClosingSpeedMs = 20f });
            yield return null; yield return null;
        }

        [UnityTest]
        public IEnumerator OnlyThePadInUseShakes_AndItStopsInThePauseAndWhenDisabled()
        {
            motors.Connected[0] = motors.Connected[1] = true;
            yield return null;
            yield return Pulse();
            Assert.AreEqual(0, motors.Low[0] + motors.High[0] + motors.Low[1] + motors.High[1], "nobody has touched a pad: the player is on the keyboard");

            motors.Counter[1]++;
            yield return null;
            yield return Pulse();
            Assert.AreEqual(1, vibration.ActivePad);
            Assert.Greater(motors.Low[1] + motors.High[1], 0, "the near miss is felt");
            Assert.AreEqual(0, motors.Low[0] + motors.High[0], "the other pad lies still");

            Time.timeScale = 0f;
            yield return null;
            Assert.AreEqual(0, motors.Low[1] + motors.High[1], "paused");
            Time.timeScale = 1f;
            yield return Pulse();
            Assert.Greater(motors.Low[1] + motors.High[1], 0);
            vibration.enabled = false;
            Assert.AreEqual(0, motors.Low[1] + motors.High[1], "never left running");
        }
    }
}
