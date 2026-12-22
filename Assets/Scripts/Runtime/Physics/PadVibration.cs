using System;
using System.Runtime.InteropServices;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>A gamepad API that can vibrate.</summary>
    public interface IPadMotors
    {
        /// <summary>False when the platform has no such API (nothing else is called then).</summary>
        bool Available { get; }
        /// <summary>True when the pad answers; the counter changes with every change of its controls.</summary>
        bool TryGetState(int pad, out uint stateCounter);
        void SetMotors(int pad, ushort low, ushort high);
    }

    /// <summary>
    /// Sends the RumbleDriver's motor values to the pad in the player's hands (design §3.2). The legacy Input Manager has
    /// no vibration API, so the Windows build talks to XInput itself (<see cref="XInputPadMotors"/>); elsewhere the
    /// component does nothing. The motors stop while the game is paused or not in focus, when the component is disabled and
    /// when the player changes pads. Added beside the RumbleDriver by the MotorcycleBuilder.
    /// </summary>
    [DefaultExecutionOrder(95)]
    [DisallowMultipleComponent]
    public sealed class PadVibration : MonoBehaviour
    {
        [Tooltip("Seconds between looks for newly plugged-in pads (unscaled). Asking for a pad that is not there is slow, so it is not done every frame.")] [Min(0.1f)] public float rescanS = 2f;
        [Tooltip("Stop the motors while the game window is not in focus.")] public bool stopWhenUnfocused = true;

        readonly PadActivity activity = new PadActivity();
        IPadMotors motors;
        RumbleDriver driver;
        float rescanTimer;
        int drivenPad = -1;
        ushort low, high;

        /// <summary>The API in use. Replaceable for tests or another platform's library; null = none.</summary>
        public IPadMotors Motors { get => motors; set { Stop(); motors = value; rescanTimer = 0f; } }
        /// <summary>Index of the pad in use (-1 = none).</summary>
        public int ActivePad => activity.ActivePad;

        void Awake()
        {
            driver = GetComponent<RumbleDriver>();
            if (motors == null) motors = new XInputPadMotors();      // not in the field initialiser: it asks the engine for the platform
        }
        void OnDisable() { Stop(); }
        void OnApplicationQuit() { Stop(); }

        void Update()
        {
            if (motors == null || !motors.Available) return;
            Poll();
            if (driver == null) driver = GameServices.Get<RumbleDriver>();
            bool silent = driver == null || !driver.isActiveAndEnabled || Time.timeScale <= 0f || (stopWhenUnfocused && !Application.isFocused);
            Drive(activity.ActivePad, silent ? (ushort)0 : PadActivity.MotorWord(driver.LowMotor), silent ? (ushort)0 : PadActivity.MotorWord(driver.HighMotor));
        }

        void Poll()
        {
            rescanTimer -= Time.unscaledDeltaTime;
            bool all = rescanTimer <= 0f;
            if (all) rescanTimer = Mathf.Max(0.1f, rescanS);
            for (int i = 0; i < PadActivity.MaxPads; i++)
            {
                if (!all && !activity.IsConnected(i)) continue;
                bool there = motors.TryGetState(i, out uint counter);
                activity.Report(i, there, counter);
            }
        }

        void Drive(int pad, ushort newLow, ushort newHigh)
        {
            if (pad != drivenPad) { Stop(); drivenPad = pad; }
            if (pad < 0 || (newLow == low && newHigh == high)) return;
            low = newLow; high = newHigh;
            motors.SetMotors(pad, low, high);
        }

        void Stop()
        {
            if (drivenPad >= 0 && (low != 0 || high != 0) && motors != null && motors.Available) motors.SetMotors(drivenPad, 0, 0);
            drivenPad = -1;
            low = high = 0;
        }
    }

    /// <summary>XInput (Xbox-type pads on Windows 8 and later). Not available on other platforms, or when the library is missing.</summary>
    public sealed class XInputPadMotors : IPadMotors
    {
        const string Library = "xinput1_4";
        const uint Success = 0;

        [StructLayout(LayoutKind.Sequential)]
        struct PadState { public uint PacketNumber; public ushort Buttons; public byte LeftTrigger, RightTrigger; public short LeftX, LeftY, RightX, RightY; }

        [StructLayout(LayoutKind.Sequential)]
        struct Vibration { public ushort LowMotor, HighMotor; }

        [DllImport(Library)] static extern uint XInputGetState(uint userIndex, out PadState state);
        [DllImport(Library)] static extern uint XInputSetState(uint userIndex, ref Vibration vibration);

        bool available = Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor;

        public bool Available => available;

        public bool TryGetState(int pad, out uint stateCounter)
        {
            stateCounter = 0;
            if (!available) return false;
            try
            {
                if (XInputGetState((uint)pad, out var state) != Success) return false;
                stateCounter = state.PacketNumber;
                return true;
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { available = false; return false; }
        }

        public void SetMotors(int pad, ushort low, ushort high)
        {
            if (!available) return;
            var v = new Vibration { LowMotor = low, HighMotor = high };
            try { XInputSetState((uint)pad, ref v); }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { available = false; }
        }
    }
}
