using System;
using System.Collections;
using System.Collections.Generic;
using NoHesi.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.SharedArea
{
    /// <summary>
    /// The Shared runtime contracts every other area builds on: the binding table and its save text, the one-shot
    /// latch, the service registry, the event lifetime across a scene teardown and the primitive factory.
    /// Executed inside Unity's PlayMode runner; compile-checked here. Everything is created in code and removed in
    /// tear-down.
    /// </summary>
    public class SharedPlayTests
    {
        readonly List<UnityEngine.Object> spawned = new List<UnityEngine.Object>();

        [SetUp]
        public void SetUp()
        {
            GameServices.Clear();
            RunEvents.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = spawned.Count - 1; i >= 0; i--)
                if (spawned[i] != null) UnityEngine.Object.DestroyImmediate(spawned[i]);
            spawned.Clear();
            GameServices.Clear();
            RunEvents.ClearAll();
        }

        T Track<T>(T o) where T : UnityEngine.Object { spawned.Add(o); return o; }

        InputBindings NewBindings() => Track(InputBindings.CreateDefault());

        // ------------------------------------------------------------------ bindings: defaults

        [Test]
        public void DefaultKeys_AreTheDesignTable()
        {
            var b = NewBindings();
            Assert.AreEqual(KeyCode.W, b.GetKey("Throttle"));
            Assert.AreEqual(KeyCode.Space, b.GetKey("FrontBrake"), "design §3.1: front brake Space");
            Assert.AreEqual(KeyCode.S, b.GetKey("RearBrake"), "design §3.1: rear brake S");
            Assert.AreEqual(KeyCode.A, b.GetKey("SteerLeft"));
            Assert.AreEqual(KeyCode.D, b.GetKey("SteerRight"));
            Assert.AreEqual(KeyCode.UpArrow, b.GetKey("WeightForward"));
            Assert.AreEqual(KeyCode.DownArrow, b.GetKey("WeightBack"));
            Assert.AreEqual(KeyCode.C, b.GetKey("CameraToggle"));
            Assert.AreEqual(KeyCode.V, b.GetKey("WheelieAssist"));
            Assert.AreEqual(KeyCode.E, b.GetKey("ShiftUp"));
            Assert.AreEqual(KeyCode.Q, b.GetKey("ShiftDown"));
            Assert.AreEqual(KeyCode.Tab, b.GetKey("LookBack"));
            Assert.AreEqual(KeyCode.Escape, b.GetKey("Pause"));
            Assert.AreEqual(KeyCode.U, b.GetKey("UnitsToggle"));
            Assert.AreEqual(KeyCode.None, b.GetKey("NoSuchAction"));
        }

        [Test]
        public void DefaultKeys_OneKeyDrivesOneAction_AlternatesIncluded()
        {
            var b = NewBindings();
            var seen = new Dictionary<KeyCode, string>();
            void Claim(KeyCode key, string owner)
            {
                if (key == KeyCode.None) return;
                Assert.IsFalse(seen.TryGetValue(key, out string other), key + " is bound to both " + other + " and " + owner);
                seen[key] = owner;
            }
            foreach (string action in InputBindings.KeyActions) Claim(b.GetKey(action), action);
            Claim(b.steerLeftAlt, "SteerLeft (alt)");
            Claim(b.steerRightAlt, "SteerRight (alt)");
            Claim(b.throttleAlt, "Throttle (alt)");
            Claim(b.frontBrakeAlt, "FrontBrake (alt)");
            Claim(b.rearBrakeAlt, "RearBrake (alt)");
            Assert.AreEqual(InputBindings.KeyActions.Length, new HashSet<string>(InputBindings.KeyActions).Count, "action names are unique");
            foreach (string action in InputBindings.KeyActions) Assert.AreNotEqual(KeyCode.None, b.GetKey(action), action + " has a default key");
        }

        [Test]
        public void DefaultPadAxes_AreJoystickOnlyNames()
        {
            // "Horizontal" / "Vertical" are also the Input Manager's keyboard axes (A/D, arrows, W/S): a gamepad action
            // bound to one of them is driven by those keys as well, past the key bindings and the keyboard ramp.
            var b = NewBindings();
            foreach (string action in InputBindings.PadAxisActions)
            {
                string axis = BindingText.StripSign(b.GetPadAxis(action));
                Assert.IsNotEmpty(axis, action + " has a default axis");
                Assert.AreNotEqual("Horizontal", axis, action);
                Assert.AreNotEqual("Vertical", axis, action);
            }
            Assert.AreEqual(InputAxes.Steer, b.joySteerAxis);
            Assert.AreEqual(InputAxes.Throttle, b.joyThrottleAxis);
            Assert.AreEqual(InputAxes.FrontBrake, b.joyBrakeAxis);
            Assert.AreEqual(InputAxes.RiderWeight, b.joyRiderWeightAxis);
            // The Input Manager defines every default axis (an undefined name throws in GetAxisRaw).
            foreach (string action in InputBindings.PadAxisActions)
                Assert.DoesNotThrow(() => Input.GetAxisRaw(BindingText.StripSign(b.GetPadAxis(action))), action);
            Assert.DoesNotThrow(() => Input.GetAxisRaw(BindingText.StripSign(b.joyWheelieAssistAxis)));
            for (int n = 1; n <= BindingText.GenericAxisCount; n++)
            {
                string name = BindingText.GenericAxisStem + n;
                Assert.DoesNotThrow(() => Input.GetAxisRaw(name), name);
            }
        }

        [Test]
        public void DefaultPadButtons_AreTheDesignTable()
        {
            var b = NewBindings();
            Assert.AreEqual("button:4", b.PadToText("RearBrake"), "LB");
            Assert.AreEqual("button:5", b.PadToText("ShiftUp"), "RB");
            Assert.AreEqual("button:2", b.PadToText("ShiftDown"), "X");
            Assert.AreEqual("button:3", b.PadToText("CameraToggle"), "Y");
            Assert.AreEqual("button:7", b.PadToText("Pause"), "Start");
            Assert.AreEqual("button:9", b.PadToText("LookBack"), "right stick click");
            Assert.AreEqual("axis:JoyAxis7", b.PadToText("WheelieAssist"), "d-pad up");
            Assert.AreEqual("axis:-JoyAxis7", b.PadToText("UnitsToggle"), "d-pad down");
            Assert.AreEqual("axis:" + InputAxes.Steer, b.PadToText("Steer"));
        }

        [Test]
        public void DefaultFeel_IsTheDesignShaping()
        {
            var f = NewBindings().Feel;
            var d = InputFeel.Default;
            Assert.AreEqual(d.SteerRiseS, f.SteerRiseS, 1e-6f); Assert.AreEqual(d.SteerFallS, f.SteerFallS, 1e-6f);
            Assert.AreEqual(d.ThrottleRiseS, f.ThrottleRiseS, 1e-6f); Assert.AreEqual(d.ThrottleFallS, f.ThrottleFallS, 1e-6f);
            Assert.AreEqual(d.BrakeRiseS, f.BrakeRiseS, 1e-6f); Assert.AreEqual(d.BrakeFallS, f.BrakeFallS, 1e-6f);
            Assert.AreEqual(d.WeightRiseS, f.WeightRiseS, 1e-6f);
            Assert.AreEqual(d.StickDeadzone, f.StickDeadzone, 1e-6f); Assert.AreEqual(d.TriggerDeadzone, f.TriggerDeadzone, 1e-6f);
            Assert.AreEqual(d.SteerCurvePower, f.SteerCurvePower, 1e-6f);
        }

        // ------------------------------------------------------------------ bindings: rebinding and save text

        [Test]
        public void SetKey_RoundTripsEveryAction_AndClearsAnAlternateThatUsesTheKey()
        {
            var b = NewBindings();
            foreach (string action in InputBindings.KeyActions)
            {
                Assert.IsTrue(b.SetKey(action, KeyCode.F9), action);
                Assert.AreEqual(KeyCode.F9, b.GetKey(action), action);
            }
            Assert.IsFalse(b.SetKey("NoSuchAction", KeyCode.F9));

            var c = NewBindings();
            Assert.AreEqual(KeyCode.LeftArrow, c.steerLeftAlt);
            c.SetKey("ShiftDown", KeyCode.LeftArrow);
            Assert.AreEqual(KeyCode.None, c.steerLeftAlt, "the fixed alternate gives way to the player's binding");
            Assert.AreEqual(KeyCode.RightArrow, c.steerRightAlt, "other alternates are untouched");
            c.SetKey("Clutch", KeyCode.LeftShift);
            Assert.AreEqual(KeyCode.None, c.rearBrakeAlt);
            c.SetKey("Restart", KeyCode.None);
            Assert.AreEqual(KeyCode.RightArrow, c.steerRightAlt, "unbinding an action clears no alternate");
        }

        [Test]
        public void TryParseKey_AcceptsDesignSpellings_RejectsPadAndMouse()
        {
            Assert.IsTrue(InputBindings.TryParseKey("w", out var k)); Assert.AreEqual(KeyCode.W, k);
            Assert.IsTrue(InputBindings.TryParseKey("space", out k)); Assert.AreEqual(KeyCode.Space, k);
            Assert.IsTrue(InputBindings.TryParseKey("up", out k)); Assert.AreEqual(KeyCode.UpArrow, k);
            Assert.IsTrue(InputBindings.TryParseKey("esc", out k)); Assert.AreEqual(KeyCode.Escape, k);
            Assert.IsTrue(InputBindings.TryParseKey("7", out k)); Assert.AreEqual(KeyCode.Alpha7, k);
            Assert.IsTrue(InputBindings.TryParseKey("LeftShift", out k)); Assert.AreEqual(KeyCode.LeftShift, k);
            Assert.IsFalse(InputBindings.TryParseKey("", out k)); Assert.AreEqual(KeyCode.None, k);
            Assert.IsFalse(InputBindings.TryParseKey(null, out _));
            Assert.IsFalse(InputBindings.TryParseKey("None", out _));
            Assert.IsFalse(InputBindings.TryParseKey("Mouse0", out _));
            Assert.IsFalse(InputBindings.TryParseKey("JoystickButton3", out _));
            Assert.IsFalse(InputBindings.TryParseKey("12345", out _), "a bare number is not a KeyCode");
            Assert.IsFalse(InputBindings.TryParseKey("NotAKey", out _));
            foreach (string action in InputBindings.KeyActions)
            {
                var key = NewBindings().GetKey(action);
                Assert.IsTrue(InputBindings.TryParseKey(InputBindings.KeyToText(key), out var back), action);
                Assert.AreEqual(key, back, action);
            }
            Assert.AreEqual("", InputBindings.KeyToText(KeyCode.None));
        }

        [Test]
        public void PadText_RoundTripsButtonsAndAxes_AndRefusesWhatDoesNotFit()
        {
            var b = NewBindings();
            foreach (string action in InputBindings.PadButtonActions)
            {
                Assert.IsTrue(b.ApplyPadText(action, "button:11"), action);
                Assert.AreEqual("button:11", b.PadToText(action), action);
                Assert.AreEqual("", b.GetPadAxis(action), action + ": binding a button clears the axis");
                Assert.IsTrue(b.ApplyPadText(action, "axis:-JoyAxis5"), action);
                Assert.AreEqual("axis:-JoyAxis5", b.PadToText(action), action);
                Assert.AreEqual(KeyCode.None, b.GetPadButton(action), action + ": binding an axis clears the button");
            }
            foreach (string action in InputBindings.PadAxisActions)
            {
                Assert.IsTrue(InputBindings.IsPadAxisAction(action));
                Assert.IsTrue(b.ApplyPadText(action, "axis:3"), action);
                Assert.AreEqual("axis:JoyAxis3", b.PadToText(action), action + ": a bare number is the generic axis");
                Assert.IsFalse(b.ApplyPadText(action, "button:4"), action + " is analogue: a button does not fit");
                Assert.AreEqual("axis:JoyAxis3", b.PadToText(action), action + ": a refused binding changes nothing");
            }
            Assert.IsFalse(b.ApplyPadText("RearBrake", "button:20"), "only JoystickButton0..19 exist");
            Assert.IsFalse(b.ApplyPadText("RearBrake", "nonsense"));
            Assert.IsFalse(b.ApplyPadText("NoSuchAction", "button:1"));
            Assert.AreEqual(-1, InputBindings.PadButtonIndex(KeyCode.Space));
            Assert.AreEqual(19, InputBindings.PadButtonIndex(KeyCode.JoystickButton19));
            Assert.AreEqual(-1, InputBindings.PadButtonIndex(KeyCode.Joystick1Button0), "per-joystick codes are not the any-joystick buttons");
        }

        [Test]
        public void RebindKey_And_RebindPad_WriteTheSave_AndApplyOverridesRestoresThem()
        {
            var settings = new GameSettingsData();
            var b = NewBindings();
            b.RebindKey(settings, "Throttle", KeyCode.I);
            b.RebindKey(settings, "LookBack", KeyCode.X);
            b.RebindPad(settings, "RearBrake", KeyCode.None, "JoyAxis3");
            b.RebindPad(settings, "ShiftUp", KeyCode.JoystickButton0, "");
            b.RebindPad(settings, "Steer", KeyCode.None, "-JoyAxis4");
            Assert.AreEqual("I", GameSettingsData.GetBinding(settings.bindings, "Throttle"));
            Assert.AreEqual("X", GameSettingsData.GetBinding(settings.bindings, "LookBack"));
            Assert.AreEqual("axis:JoyAxis3", GameSettingsData.GetBinding(settings.gamepadBindings, "RearBrake"));
            Assert.AreEqual("button:0", GameSettingsData.GetBinding(settings.gamepadBindings, "ShiftUp"));
            Assert.AreEqual("axis:-JoyAxis4", GameSettingsData.GetBinding(settings.gamepadBindings, "Steer"));
            b.RebindKey(settings, "NoSuchAction", KeyCode.I);
            Assert.AreEqual(2, settings.bindings.Count, "an unknown action stores nothing");

            var fresh = NewBindings();
            fresh.ApplyOverrides(settings);
            Assert.AreEqual(KeyCode.I, fresh.throttle);
            Assert.AreEqual(KeyCode.X, fresh.lookBack);
            Assert.AreEqual("JoyAxis3", fresh.joyRearBrakeAxis);
            Assert.AreEqual(KeyCode.None, fresh.joyRearBrake);
            Assert.AreEqual(KeyCode.JoystickButton0, fresh.joyShiftUp);
            Assert.AreEqual("-JoyAxis4", fresh.joySteerAxis);
            Assert.AreEqual(KeyCode.S, fresh.rearBrake, "actions the save does not list keep their defaults");

            var untouched = NewBindings();
            untouched.ApplyOverrides(null);
            untouched.ApplyOverrides(new GameSettingsData { bindings = null, gamepadBindings = null });
            Assert.AreEqual(KeyCode.W, untouched.throttle);
        }

        [Test]
        public void ApplyOverrides_SkipsGarbage_AndNeverLeavesOneKeyOnTwoActions()
        {
            var settings = new GameSettingsData();
            settings.bindings.Add(null);
            settings.bindings.Add(new BindingOverride { action = "Throttle", value = "NotAKey" });
            settings.bindings.Add(new BindingOverride { action = "NoSuchAction", value = "p" });
            settings.bindings.Add(new BindingOverride { action = "LookBack", value = "v" });      // V is the wheelie-assist default
            settings.bindings.Add(new BindingOverride { action = "Clutch", value = "up" });       // Up is the weight-forward default
            settings.gamepadBindings.Add(null);
            settings.gamepadBindings.Add(new BindingOverride { action = "Throttle", value = "button:3" });   // analogue action: refused
            var b = NewBindings();
            b.ApplyOverrides(settings);

            Assert.AreEqual(KeyCode.W, b.throttle, "an unreadable value keeps the default");
            Assert.AreEqual(KeyCode.V, b.lookBack);
            Assert.AreEqual(KeyCode.Tab, b.wheelieAssistToggle, "the action that lost its key takes the other one's default (a swap)");
            Assert.AreEqual(KeyCode.UpArrow, b.clutch);
            Assert.AreEqual(KeyCode.LeftControl, b.riderForward);
            Assert.AreEqual(InputAxes.Throttle, b.joyThrottleAxis);

            var seen = new HashSet<KeyCode>();
            foreach (string action in InputBindings.KeyActions)
            {
                var key = b.GetKey(action);
                if (key != KeyCode.None) Assert.IsTrue(seen.Add(key), key + " drives two actions after the overrides (" + action + ")");
            }
        }

        // ------------------------------------------------------------------ input sources

        [Test]
        public void ScriptedInputSource_ReadConsumesTheOneShots_CurrentOnlyLooks()
        {
            var src = new ScriptedInputSource
            {
                Next = new RiderInput
                {
                    Throttle = 0.7f, Steer = -0.2f, LookBack = true,
                    ShiftUp = true, ShiftDown = true, CameraToggle = true, WheelieAssistToggle = true, Pause = true, Restart = true, UnitsToggle = true,
                },
            };
            Assert.IsTrue(src.Current.Pause, "Current sees the pending press");
            Assert.IsTrue(src.Current.Pause, "and does not consume it");

            var first = src.Read();
            Assert.IsTrue(first.ShiftUp && first.ShiftDown && first.CameraToggle && first.WheelieAssistToggle && first.Pause && first.Restart && first.UnitsToggle);
            Assert.AreEqual(0.7f, first.Throttle);

            var second = src.Read();
            Assert.IsFalse(second.ShiftUp || second.ShiftDown || second.CameraToggle || second.WheelieAssistToggle || second.Pause || second.Restart || second.UnitsToggle,
                "each press is delivered by exactly one Read");
            Assert.AreEqual(0.7f, second.Throttle, "axes stay as set");
            Assert.AreEqual(-0.2f, second.Steer);
            Assert.IsTrue(second.LookBack, "hold buttons are not one-shots");
            Assert.IsFalse(src.Current.Pause);
        }

        sealed class StubSave : ISaveService
        {
            public SaveData Data { get; set; } = new SaveData();
            public void Save() { }
            public void Load() { }
            public void ResetAll() { Data = new SaveData(); }
        }

        LegacyInputSource SpawnInput(InputBindings asset, bool applySaved = true)
        {
            var go = Track(new GameObject("Input"));
            go.SetActive(false);
            var src = go.AddComponent<LegacyInputSource>();
            src.bindings = asset;
            src.applySavedBindings = applySaved;
            go.SetActive(true);
            return src;
        }

        [UnityTest]
        public IEnumerator LegacyInputSource_Registers_WorksOnACopy_AndAppliesTheSavedRebinds()
        {
            var save = new StubSave();
            GameSettingsData.SetBinding(save.Data.settings.bindings, "Throttle", "UpArrow");   // Up is the weight-forward default
            GameServices.Register<ISaveService>(save);
            var asset = NewBindings();

            var src = SpawnInput(asset);
            Assert.AreSame(src, GameServices.Input, "registered in Awake");
            Assert.AreNotSame(asset, src.bindings, "the asset is never modified: the source works on a copy");
            Assert.AreEqual(KeyCode.W, asset.throttle);
            Assert.AreEqual(KeyCode.UpArrow, src.bindings.throttle);
            Assert.AreEqual(KeyCode.W, src.bindings.riderForward, "the unlisted action swapped onto the freed key");
            Track(src.bindings);

            yield return null;
            yield return null;
            var cur = src.Current;
            Assert.AreEqual(0f, cur.Throttle); Assert.AreEqual(0f, cur.Steer); Assert.AreEqual(0f, cur.FrontBrake);
            Assert.AreEqual(0f, cur.RearBrake); Assert.AreEqual(0f, cur.RiderWeight);
            var read = src.Read();
            Assert.IsFalse(read.Pause || read.Restart || read.ShiftUp || read.ShiftDown || read.CameraToggle || read.WheelieAssistToggle || read.UnitsToggle,
                "nothing is pressed: no one-shot fires, also not from a d-pad axis on its first frame");

            // "Reset defaults": the settings screen hands over fresh settings and the copy returns to the asset.
            var copyBefore = src.bindings;
            src.ReloadBindings(new GameSettingsData());
            Track(src.bindings);
            Assert.AreNotSame(copyBefore, src.bindings);
            Assert.AreNotSame(asset, src.bindings);
            Assert.AreEqual(KeyCode.W, src.bindings.throttle);
            Assert.AreEqual(KeyCode.UpArrow, src.bindings.riderForward);

            src.inputEnabled = false;
            yield return null;
            Assert.AreEqual(0f, src.Current.Throttle);
            Assert.IsFalse(src.Current.Pause);

            UnityEngine.Object.DestroyImmediate(src.gameObject);
            Assert.IsNull(GameServices.Input, "unregistered in OnDestroy");
        }

        [Test]
        public void LegacyInputSource_WithoutSavedBindings_KeepsTheAssetValues()
        {
            var save = new StubSave();
            GameSettingsData.SetBinding(save.Data.settings.bindings, "Throttle", "P");
            GameServices.Register<ISaveService>(save);
            var asset = NewBindings();
            asset.throttle = KeyCode.T;
            var src = SpawnInput(asset, applySaved: false);
            Track(src.bindings);
            Assert.AreEqual(KeyCode.T, src.bindings.throttle);
            Assert.AreEqual(0f, LegacyInputSource.SafeAxis(""));
            Assert.AreEqual(0f, LegacyInputSource.SafeAxis(null));
            Assert.AreEqual(0f, LegacyInputSource.SafeAxis("-"));
            Assert.AreEqual(0f, LegacyInputSource.SafeAxis("NoSuchAxisInTheInputManager"), "an undefined axis reads 0 instead of throwing");
            Assert.AreEqual(0f, LegacyInputSource.SafeAxis("-NoSuchAxisInTheInputManager"));
        }

        // ------------------------------------------------------------------ services

        interface IProbeService { int Value { get; } }
        sealed class PlainProbe : IProbeService { public int Value { get; set; } }
        sealed class ProbeBehaviour : MonoBehaviour, IProbeService { public int Value => 7; }

        [Test]
        public void GameServices_RegisterGetReplaceUnregister()
        {
            Assert.IsNull(GameServices.Get<IProbeService>());
            Assert.IsFalse(GameServices.TryGet<IProbeService>(out var none));
            Assert.IsNull(none);
            Assert.Throws<InvalidOperationException>(() => GameServices.Require<IProbeService>());

            var a = new PlainProbe { Value = 1 };
            var b = new PlainProbe { Value = 2 };
            GameServices.Register<IProbeService>(a);
            Assert.AreSame(a, GameServices.Get<IProbeService>());
            Assert.IsTrue(GameServices.TryGet<IProbeService>(out var got));
            Assert.AreSame(a, got);
            Assert.AreSame(a, GameServices.Require<IProbeService>());
            Assert.IsNull(GameServices.Get<PlainProbe>(), "a service is found under the type it was registered as");

            GameServices.Register<IProbeService>(b);
            Assert.AreSame(b, GameServices.Get<IProbeService>(), "registering again replaces");
            GameServices.Unregister<IProbeService>();
            Assert.IsNull(GameServices.Get<IProbeService>());
            GameServices.Unregister<IProbeService>();   // twice is harmless

            GameServices.Register<IProbeService>(a);
            GameServices.Register<IProbeService>(null);
            Assert.IsNull(GameServices.Get<IProbeService>(), "registering null removes");

            GameServices.Register<IProbeService>(a);
            GameServices.Clear();
            Assert.IsNull(GameServices.Get<IProbeService>());
            Assert.IsNull(GameServices.Input); Assert.IsNull(GameServices.Road); Assert.IsNull(GameServices.Weather);
            Assert.IsNull(GameServices.Save); Assert.IsNull(GameServices.Player); Assert.IsNull(GameServices.Run);
        }

        [Test]
        public void GameServices_ADestroyedUnityObject_ReadsAsNotRegistered()
        {
            var go = Track(new GameObject("Probe"));
            var probe = go.AddComponent<ProbeBehaviour>();
            GameServices.Register<IProbeService>(probe);
            Assert.AreEqual(7, GameServices.Get<IProbeService>().Value);

            UnityEngine.Object.DestroyImmediate(go);   // destroyed without unregistering
            Assert.IsNull(GameServices.Get<IProbeService>(), "callers resolve interfaces: a dead MonoBehaviour would not compare equal to null for them");
            Assert.IsFalse(GameServices.TryGet<IProbeService>(out _));
        }

        // ------------------------------------------------------------------ bootstrap and event lifetime

        sealed class ProbeBootstrap : BootstrapBase
        {
            public int Built;
            protected override void Build() { Built++; Child("Made by the bootstrap", transform); }
        }

        [Test]
        public void Bootstrap_BuildsInAwake_AndItsTeardownLeavesEventsAndServicesAlone()
        {
            // A listener that lives across scenes (the SaveSystem's run payout) and a persistent service.
            int payouts = 0;
            Action<RunSummary> persistentListener = _ => payouts++;
            RunEvents.RunEnded += persistentListener;
            var persistentService = new PlainProbe();
            GameServices.Register<IProbeService>(persistentService);

            var go = Track(new GameObject("Bootstrap"));
            var boot = go.AddComponent<ProbeBootstrap>();
            Assert.AreEqual(1, boot.Built, "Build runs in Awake");
            Assert.AreEqual(1, go.transform.childCount);
            Assert.AreEqual("Made by the bootstrap", go.transform.GetChild(0).name);

            UnityEngine.Object.DestroyImmediate(go);   // the scene unloads
            RunEvents.RaiseRunEnded(new RunSummary());
            Assert.AreEqual(1, payouts, "the next scene's run still reaches the persistent listener");
            Assert.AreSame(persistentService, GameServices.Get<IProbeService>());
            RunEvents.RunEnded -= persistentListener;
        }

        [Test]
        public void RunEvents_AFailingListener_IsLogged_AndTheOthersStillRun()
        {
            // The play session installs Debug.LogException as the sink (GameServices.ResetForPlaySession).
            Assert.IsNotNull(RunEvents.HandlerFailed, "the Runtime routes handler exceptions to the console");
            int after = 0;
            RunEvents.Notification += _ => throw new InvalidOperationException("broken listener");
            RunEvents.Notification += _ => after++;
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("broken listener"));
            Assert.DoesNotThrow(() => RunEvents.RaiseNotification("hello"));
            Assert.AreEqual(1, after);
        }

        // ------------------------------------------------------------------ layers and tags

        [Test]
        public void Layers_And_Tags_MatchTheProjectSettings()
        {
            Assert.AreEqual(Layers.Bike, LayerMask.NameToLayer("Bike"));
            Assert.AreEqual(Layers.Rider, LayerMask.NameToLayer("Rider"));
            Assert.AreEqual(Layers.Road, LayerMask.NameToLayer("Road"));
            Assert.AreEqual(Layers.Traffic, LayerMask.NameToLayer("Traffic"));
            Assert.AreEqual(Layers.Police, LayerMask.NameToLayer("Police"));
            Assert.AreEqual(Layers.Environment, LayerMask.NameToLayer("Environment"));
            Assert.AreEqual(Layers.Minimap, LayerMask.NameToLayer("Minimap"));
            Assert.AreEqual((1 << Layers.Traffic) | (1 << Layers.Police), Layers.VehicleMask);
            Assert.AreEqual(1 | (1 << Layers.Road) | (1 << Layers.Environment), Layers.GroundMask);
            Assert.AreEqual(0, Layers.CollidableMask & ((1 << Layers.Bike) | (1 << Layers.Rider) | (1 << Layers.Minimap)), "the bike never collides with itself, its rider or minimap icons through this mask");
            Assert.AreEqual(Layers.GroundMask | Layers.VehicleMask, Layers.CollidableMask);
            Assert.AreEqual(0, Layers.Mask());

            var go = Track(new GameObject("Tagged"));
            foreach (string tag in new[] { Tags.Player, Tags.Traffic, Tags.Police, Tags.Road, Tags.Rider })
                Assert.DoesNotThrow(() => go.tag = tag, "tag \"" + tag + "\" is defined in the Tag Manager");
            // Every layer pair collides: the masks above only filter queries.
            Assert.IsFalse(Physics.GetIgnoreLayerCollision(Layers.Bike, Layers.Traffic));
            Assert.IsFalse(Physics.GetIgnoreLayerCollision(Layers.Bike, Layers.Road));
            Assert.IsFalse(Physics.GetIgnoreLayerCollision(Layers.Rider, Layers.Road));
            Assert.AreEqual(0.01f, Time.fixedDeltaTime, 1e-6f, "physics runs at 100 Hz (architecture §3)");
        }

        // ------------------------------------------------------------------ primitive factory

        [UnityTest]
        public IEnumerator Primitive_WithoutCollider_IsOutOfThePhysicsAtOnce_NotOnlyAfterTheDeferredDestroy()
        {
            var root = Track(new GameObject("Root"));
            var mat = PrimitiveFactory.Lit(new Color(0.31f, 0.32f, 0.33f));
            var visuals = new[]
            {
                PrimitiveFactory.Box("Box", root.transform, Vector3.zero, Vector3.one, mat),
                PrimitiveFactory.Cylinder("Cylinder", root.transform, Vector3.zero, Quaternion.identity, 0.3f, 0.2f, mat),
                PrimitiveFactory.Sphere("Sphere", root.transform, Vector3.zero, 0.3f, mat),
                PrimitiveFactory.Capsule("Capsule", root.transform, Vector3.zero, Quaternion.identity, 0.2f, 1f, mat),
            };
            foreach (var v in visuals)
            {
                // Object.Destroy has not run yet, and FixedUpdate plus the physics step come before it in the frame:
                // whatever collider is still attached must already be switched off.
                foreach (var c in v.GetComponents<Collider>()) Assert.IsFalse(c.enabled, v.name + ": a visual-only primitive must not carry a live collider for the first physics step");
                Assert.AreSame(mat, v.GetComponent<MeshRenderer>().sharedMaterial);
                Assert.AreSame(root.transform, v.transform.parent);
            }
            Assert.IsFalse(Physics.CheckSphere(root.transform.position, 0.05f), "nothing solid where the visuals are");

            yield return null;
            // TryGetComponent, not Assert.IsNull(GetComponent): in the Editor a missing component comes back as a
            // placeholder object that only Unity's == calls null, and NUnit compares references.
            foreach (var v in visuals) Assert.IsFalse(v.TryGetComponent<Collider>(out _), v.name + ": the collider is gone after the frame");
        }

        [Test]
        public void Primitive_WithCollider_KeepsItEnabled_AndTakesLayerPoseAndScale()
        {
            var root = Track(new GameObject("Root"));
            root.transform.position = new Vector3(500f, 300f, 500f);
            var box = PrimitiveFactory.Box("Wall", root.transform, new Vector3(1f, 2f, 3f), new Vector3(4f, 5f, 6f), null, true, Layers.Environment);
            var col = box.GetComponent<Collider>();
            Assert.IsNotNull(col);
            Assert.IsTrue(col.enabled);
            Assert.AreEqual(Layers.Environment, box.layer);
            Assert.AreEqual(new Vector3(1f, 2f, 3f), box.transform.localPosition);
            Assert.AreEqual(new Vector3(4f, 5f, 6f), box.transform.localScale);

            var cyl = PrimitiveFactory.Cylinder("Tyre", root.transform, Vector3.zero, Quaternion.identity, 0.3f, 0.18f, null);
            Assert.AreEqual(new Vector3(0.6f, 0.09f, 0.6f), cyl.transform.localScale, "radius and full length in metres (Unity's cylinder is 2 units tall)");
            var sphere = PrimitiveFactory.Sphere("Head", root.transform, Vector3.zero, 0.12f, null);
            Assert.AreEqual(0.24f, sphere.transform.localScale.x, 1e-6f);
            Assert.AreEqual(0, cyl.layer);
        }

        [Test]
        public void Materials_AreSharedOnlyWhenEveryParameterMatches()
        {
            var color = new Color(0.123f, 0.456f, 0.789f);
            var a = PrimitiveFactory.Lit(color, 0.55f, 0.1f);
            Assert.AreSame(a, PrimitiveFactory.Lit(color, 0.55f, 0.1f), "same request, same shared material");
            var glossy = PrimitiveFactory.Lit(color, 0.8f, 0.1f);
            Assert.AreNotSame(a, glossy, "a different smoothness used to get the first material back");
            Assert.AreNotSame(a, PrimitiveFactory.Lit(color, 0.55f, 0.9f), "metallic is part of the key");
            Assert.AreNotSame(a, PrimitiveFactory.Lit(new Color(0.9f, 0.1f, 0.1f), 0.55f, 0.1f));
            if (a.HasProperty("_Smoothness"))
            {
                Assert.AreEqual(0.55f, a.GetFloat("_Smoothness"), 1e-5f);
                Assert.AreEqual(0.8f, glossy.GetFloat("_Smoothness"), 1e-5f);
            }

            var head = new Color(1f, 0.95f, 0.8f);
            var bike = PrimitiveFactory.Emissive(head, 3f);
            var car = PrimitiveFactory.Emissive(head, 4f);
            Assert.AreNotSame(bike, car, "the bike headlight (3) and the traffic headlights (4) share a colour, not a material");
            Assert.AreSame(bike, PrimitiveFactory.Emissive(head, 3f));
            Assert.AreNotSame(bike, PrimitiveFactory.Lit(head), "lit and emissive never share");
            if (bike.HasProperty("_EmissionColor"))
            {
                Assert.AreEqual(3f, bike.GetColor("_EmissionColor").r, 1e-4f);
                Assert.AreEqual(4f, car.GetColor("_EmissionColor").r, 1e-4f);
            }
            Assert.IsTrue(bike.IsKeywordEnabled("_EMISSION"));

            // A cached material that was destroyed (editor tooling drops them) is rebuilt, not handed out dead.
            var doomed = PrimitiveFactory.Lit(new Color(0.011f, 0.022f, 0.033f), 0.4f, 0f);
            UnityEngine.Object.DestroyImmediate(doomed);
            var rebuilt = PrimitiveFactory.Lit(new Color(0.011f, 0.022f, 0.033f), 0.4f, 0f);
            Assert.IsTrue(rebuilt != null);
            Assert.IsNotNull(PrimitiveFactory.LitShader, "a lit shader is always found (URP Lit, else the fallbacks)");
        }

        [Test]
        public void BuildMesh_And_MeshObject()
        {
            var verts = new List<Vector3> { new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 1f), new Vector3(1f, 0f, 0f) };
            var tris = new List<int> { 0, 1, 2 };
            var uvs = new List<Vector2> { Vector2.zero, Vector2.up, Vector2.right };
            var mesh = Track(PrimitiveFactory.BuildMesh(verts, tris, uvs, "Tri"));
            Assert.AreEqual("Tri", mesh.name);
            Assert.AreEqual(3, mesh.vertexCount);
            Assert.AreEqual(Vector3.up, mesh.normals[0], "clockwise seen from above faces up");
            Assert.AreEqual(3, mesh.uv.Length);
            var noUv = Track(PrimitiveFactory.BuildMesh(verts, tris, new List<Vector2>()));
            Assert.AreEqual(0, noUv.uv.Length, "a UV list of the wrong length is ignored");

            var root = Track(new GameObject("Root"));
            var visual = PrimitiveFactory.MeshObject("Visual", root.transform, mesh, null, false, Layers.Minimap);
            Assert.IsFalse(visual.TryGetComponent<Collider>(out _));
            Assert.AreEqual(Layers.Minimap, visual.layer);
            Assert.AreSame(mesh, visual.GetComponent<MeshFilter>().sharedMesh);
            var solid = PrimitiveFactory.MeshObject("Solid", root.transform, mesh, null, true, Layers.Road);
            Assert.AreSame(mesh, solid.GetComponent<MeshCollider>().sharedMesh);
        }
    }
}
