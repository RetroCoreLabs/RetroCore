//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Covers the controller code every machine shares: mapping a game pad or a set of keys onto a
    /// port, the default mapping, the settings and their .ini line, the pad inbox, the router and
    /// the settings keeper.
    /// </summary>
    [TestFixture]
    public sealed class ControllerInputTests
    {
        // A port with every direction and two fire buttons, and an analog stick with three.
        private static readonly ControllerPortInfo Switches = new ControllerPortInfo("joy", "Joystick", ControllerPortKind.Switches, fireButtons: 2);
        private static readonly ControllerPortInfo Stick = new ControllerPortInfo("stick", "Stick", ControllerPortKind.AnalogStick, fireButtons: 3, axisMinimum: 0, axisMaximum: 255);

        // ── ControllerMapper.FromPad ──

        /// <summary>
        /// The left stick past the dead zone closes the matching switches and passes its position
        /// on; inside the dead zone no switch closes, but the position still goes through.
        /// </summary>
        [Test]
        public void FromPad_Stick_DeadZoneAndSigns()
        {
            ControllerPortSettings settings = ControllerPortSettings.DefaultFor(Switches, 0);

            ControllerPortState upLeft = ControllerMapper.FromPad(Switches, settings, Pad(GamepadButtons.None, -20000, -20000));
            Assert.That(upLeft.Directions, Is.EqualTo(ControllerDirections.Up | ControllerDirections.Left), "Y negative is up, X negative is left");
            Assert.That(upLeft.X, Is.EqualTo((short)-20000));
            Assert.That(upLeft.Y, Is.EqualTo((short)-20000));

            ControllerPortState small = ControllerMapper.FromPad(Switches, settings, Pad(GamepadButtons.None, ControllerMapper.DeadZone, -ControllerMapper.DeadZone));
            Assert.That(small.Directions, Is.EqualTo(ControllerDirections.None), "the dead zone edge itself closes nothing");
            Assert.That(small.X, Is.EqualTo(ControllerMapper.DeadZone));

            // Our own choice, about a quarter of the way: a light push of an eighth closes nothing,
            // so a worn stick that does not centre does not walk the player.
            ControllerPortState light = ControllerMapper.FromPad(Switches, settings, Pad(GamepadButtons.None, 4096, -4096));
            Assert.That(light.Directions, Is.EqualTo(ControllerDirections.None), "an eighth of the way closes nothing");

            ControllerPortState downRight = ControllerMapper.FromPad(Switches, settings, Pad(GamepadButtons.None, ControllerMapper.DeadZone + 1, ControllerMapper.DeadZone + 1));
            Assert.That(downRight.Directions, Is.EqualTo(ControllerDirections.Down | ControllerDirections.Right));
        }

        /// <summary>
        /// A d-pad press wins on its axis over the stick, for both the switches and the position.
        /// </summary>
        [Test]
        public void FromPad_DPadWinsOnItsAxis()
        {
            ControllerPortSettings settings = ControllerPortSettings.DefaultFor(Switches, 0);

            ControllerPortState state = ControllerMapper.FromPad(Switches, settings, Pad(GamepadButtons.DPadUp, 30000, 30000));

            Assert.That(state.Directions, Is.EqualTo(ControllerDirections.Up | ControllerDirections.Right), "d-pad up beats the stick's down; the stick's right stays");
            Assert.That(state.Y, Is.EqualTo(short.MinValue), "d-pad up is the top end");
            Assert.That(state.X, Is.EqualTo((short)30000), "X still follows the stick");
        }

        /// <summary>
        /// The direction source picks what moves the stick: only the stick, only the d-pad.
        /// </summary>
        [Test]
        public void FromPad_DirectionSource()
        {
            ControllerPortSettings stickOnly = ControllerPortSettings.DefaultFor(Switches, 0);
            stickOnly.Directions = PadDirectionSource.Stick;
            ControllerPortSettings dpadOnly = ControllerPortSettings.DefaultFor(Switches, 0);
            dpadOnly.Directions = PadDirectionSource.DPad;

            GamepadState pad = Pad(GamepadButtons.DPadLeft, 0, 30000);
            Assert.That(ControllerMapper.FromPad(Switches, stickOnly, pad).Directions, Is.EqualTo(ControllerDirections.Down));
            Assert.That(ControllerMapper.FromPad(Switches, dpadOnly, pad).Directions, Is.EqualTo(ControllerDirections.Left));
            Assert.That(ControllerMapper.FromPad(Switches, dpadOnly, pad).Y, Is.EqualTo((short)0), "the d-pad only: the stick's Y is ignored");
        }

        /// <summary>
        /// The default fire mapping: any face button is fire 1, the right shoulder fire 2, the left
        /// shoulder fire 3; a port with fewer fire buttons never sees the others.
        /// </summary>
        [Test]
        public void FromPad_DefaultFireButtons()
        {
            ControllerPortSettings stick = ControllerPortSettings.DefaultFor(Stick, 0);
            Assert.That(ControllerMapper.FromPad(Stick, stick, Pad(GamepadButtons.North, 0, 0)).Fire, Is.EqualTo(1), "Y is a face button: fire 1");
            Assert.That(ControllerMapper.FromPad(Stick, stick, Pad(GamepadButtons.RightShoulder, 0, 0)).Fire, Is.EqualTo(2));
            Assert.That(ControllerMapper.FromPad(Stick, stick, Pad(GamepadButtons.LeftShoulder | GamepadButtons.East, 0, 0)).Fire, Is.EqualTo(5));

            ControllerPortInfo one = new ControllerPortInfo("one", "One", ControllerPortKind.Switches, fireButtons: 1);
            ControllerPortSettings oneSettings = ControllerPortSettings.DefaultFor(one, 0);
            Assert.That(ControllerMapper.FromPad(one, oneSettings, Pad(GamepadButtons.RightShoulder, 0, 0)).Fire, Is.EqualTo(0), "a one-button port has no fire 2");
        }

        /// <summary>
        /// A port without some directions never sees them.
        /// </summary>
        [Test]
        public void FromPad_MasksDirectionsThePortLacks()
        {
            ControllerPortInfo upDown = new ControllerPortInfo("ud", "Up and down", ControllerPortKind.Switches, fireButtons: 1,
                directions: ControllerDirections.Up | ControllerDirections.Down);
            ControllerPortSettings settings = ControllerPortSettings.DefaultFor(upDown, 0);

            ControllerPortState state = ControllerMapper.FromPad(upDown, settings, Pad(GamepadButtons.DPadLeft | GamepadButtons.DPadUp, 0, 0));

            Assert.That(state.Directions, Is.EqualTo(ControllerDirections.Up));
        }

        // ── ControllerMapper.FromKeys and the key sets ──

        /// <summary>
        /// The numeric keypad: 8 2 4 6 are the four directions, 7 9 1 3 the corners, 0 fire 1 and
        /// 5 fire 2; a held direction key puts its axis at the end.
        /// </summary>
        [Test]
        public void FromKeys_Numpad()
        {
            List<KeyboardJoystickBinding> keys = new List<KeyboardJoystickBinding>();
            KeyboardJoystickKeys.Collect(KeyboardKeySet.Numpad, null, Switches.FireButtons, keys);
            bool[] held = new bool[256];

            held[(int)HostKey.NumPad9] = true;
            held[(int)HostKey.NumPad5] = true;
            ControllerPortState state = ControllerMapper.FromKeys(Switches, keys, held);

            Assert.That(state.Directions, Is.EqualTo(ControllerDirections.Up | ControllerDirections.Right));
            Assert.That(state.Fire, Is.EqualTo(2), "NumPad5 is fire 2");
            Assert.That(state.X, Is.EqualTo(short.MaxValue));
            Assert.That(state.Y, Is.EqualTo(short.MinValue));
        }

        /// <summary>
        /// Only as many fire keys as the port has fire buttons are taken, so the third fire key of
        /// a set stays a plain key on a two-button port.
        /// </summary>
        [Test]
        public void KeySets_ClaimOnlyThePortsFireButtons()
        {
            List<KeyboardJoystickBinding> keys = new List<KeyboardJoystickBinding>();
            KeyboardJoystickKeys.Collect(KeyboardKeySet.ArrowsAndRightCtrl, null, 1, keys);

            Assert.That(Contains(keys, HostKey.RightCtrl), Is.True, "fire 1 of the arrow set");
            Assert.That(Contains(keys, HostKey.RightShift), Is.False, "fire 2 is not claimed on a one-button port");
            Assert.That(Contains(keys, HostKey.Up), Is.True);
        }

        /// <summary>
        /// Custom keys: up, down, left, right, then fire 1 and up, in that order.
        /// </summary>
        [Test]
        public void KeySets_Custom()
        {
            List<KeyboardJoystickBinding> keys = new List<KeyboardJoystickBinding>();
            HostKey[] custom = { HostKey.I, HostKey.K, HostKey.J, HostKey.L, HostKey.Space };
            KeyboardJoystickKeys.Collect(KeyboardKeySet.Custom, custom, 1, keys);
            bool[] held = new bool[256];
            held[(int)HostKey.J] = true;
            held[(int)HostKey.Space] = true;

            ControllerPortState state = ControllerMapper.FromKeys(Switches, keys, held);

            Assert.That(state.Directions, Is.EqualTo(ControllerDirections.Left));
            Assert.That(state.Fire, Is.EqualTo(1));
        }

        // ── ControllerPortState ──

        /// <summary>
        /// The switch bits come out in whatever bit order the hardware uses.
        /// </summary>
        [Test]
        public void ToSwitchBits_UsesTheGivenBits()
        {
            ControllerPortState state = new ControllerPortState(ControllerDirections.Down | ControllerDirections.Left, 1, 0, 0);

            Assert.That(state.ToSwitchBits(0x01, 0x02, 0x04, 0x08, 0x10), Is.EqualTo((byte)0x16));
            Assert.That(state.ToSwitchBits(0x08, 0x04, 0x02, 0x01, 0x80), Is.EqualTo((byte)0x86));
        }

        // ── ControllerPortSettings ──

        /// <summary>
        /// A switch port can take the pad and keys of another place than its own, and keeps its own id.
        /// </summary>
        [Test]
        public void SwitchPort_TakesTheDefaultsOfTheGivenPlace()
        {
            ControllerPortInfo info = ControllerPortInfo.SwitchPort("second", "Second port", fireButtons: 2, padIndex: 0);
            ControllerPort port = new ControllerPort(info, 1, null);
            Assert.That(port.Settings.Port, Is.EqualTo("second"));
            Assert.That(port.Settings.Pad, Is.EqualTo(1));
            Assert.That(port.Settings.Keys, Is.EqualTo(KeyboardKeySet.Numpad));
            Assert.That(info.Kind, Is.EqualTo(ControllerPortKind.Switches));
            Assert.That(info.FireButtons, Is.EqualTo(2));
        }

        /// <summary>
        /// The default mapping: port i takes pad i+1; the key sets are the numeric keypad, the
        /// arrows and W A S D for the first three ports.
        /// </summary>
        [Test]
        public void DefaultFor_PadAndKeysByPlace()
        {
            Assert.That(ControllerPortSettings.DefaultFor(Switches, 0).Pad, Is.EqualTo(1));
            Assert.That(ControllerPortSettings.DefaultFor(Switches, 1).Pad, Is.EqualTo(2));
            Assert.That(ControllerPortSettings.DefaultFor(Switches, 0).Keys, Is.EqualTo(KeyboardKeySet.Numpad));
            Assert.That(ControllerPortSettings.DefaultFor(Switches, 1).Keys, Is.EqualTo(KeyboardKeySet.ArrowsAndRightCtrl));
            Assert.That(ControllerPortSettings.DefaultFor(Switches, 2).Keys, Is.EqualTo(KeyboardKeySet.WasdAndSpace));
            Assert.That(ControllerPortSettings.DefaultFor(Switches, 0).Source, Is.EqualTo(ControllerSource.Pad));
        }

        /// <summary>
        /// A machine's own default for a port wins over the default of its place.
        /// </summary>
        [Test]
        public void DefaultFor_MachineOverride()
        {
            ControllerPortSettings own = new ControllerPortSettings { Source = ControllerSource.Keyboard, Pad = 2, Keys = KeyboardKeySet.WasdAndSpace };
            ControllerPortInfo info = new ControllerPortInfo("p", "P", ControllerPortKind.Switches, fireButtons: 1, defaults: own);

            ControllerPortSettings settings = ControllerPortSettings.DefaultFor(info, 0);

            Assert.That(settings.Source, Is.EqualTo(ControllerSource.Keyboard));
            Assert.That(settings.Keys, Is.EqualTo(KeyboardKeySet.WasdAndSpace));
            Assert.That(settings.Port, Is.EqualTo("p"));
            own.Pad = 9;
            Assert.That(ControllerPortSettings.DefaultFor(info, 0).Pad, Is.EqualTo(2), "the port keeps its own copy");
        }

        /// <summary>
        /// The .ini line reads back to the same settings.
        /// </summary>
        [Test]
        public void IniLine_RoundTrips()
        {
            ControllerPortSettings settings = new ControllerPortSettings
            {
                Port = "control2",
                Source = ControllerSource.Pad,
                Pad = 3,
                Directions = PadDirectionSource.DPad,
                Fire = new[] { GamepadButtons.FaceButtons, GamepadButtons.South | GamepadButtons.RightShoulder },
                Keys = KeyboardKeySet.Custom,
                CustomKeys = new[] { HostKey.W, HostKey.S, HostKey.None, HostKey.D, HostKey.Space },
            };

            string line = settings.ToIniLine();
            Assert.That(line, Is.EqualTo("machine.controller.setup control2 source=pad3 directions=dpad fire1=face fire2=a+rb keys=custom custom=W,S,None,D,Space"));

            string rest = line.Substring(ControllerPortSettings.CommandName.Length + 1 + "control2".Length + 1);
            Assert.That(ControllerPortSettings.TryParse(rest, new ControllerPortSettings { Port = "control2" }, out ControllerPortSettings back, out string error), Is.True, error);
            Assert.That(back.ToIniLine(), Is.EqualTo(line));
        }

        /// <summary>
        /// A setting left out keeps what it was; a bad one is refused in plain words.
        /// </summary>
        [Test]
        public void TryParse_KeepsLeftOutAndRefusesBad()
        {
            ControllerPortSettings start = ControllerPortSettings.DefaultFor(Switches, 1);

            Assert.That(ControllerPortSettings.TryParse("source=keyboard", start, out ControllerPortSettings parsed, out _), Is.True);
            Assert.That(parsed.Source, Is.EqualTo(ControllerSource.Keyboard));
            Assert.That(parsed.Pad, Is.EqualTo(2), "pad kept");
            Assert.That(parsed.Keys, Is.EqualTo(KeyboardKeySet.ArrowsAndRightCtrl), "keys kept");
            Assert.That(start.Source, Is.EqualTo(ControllerSource.Pad), "the start is not changed");

            Assert.That(ControllerPortSettings.TryParse("source=pad0", start, out _, out string e1), Is.False);
            Assert.That(e1, Does.Contain("pad1"));
            Assert.That(ControllerPortSettings.TryParse("fire1=zz", start, out _, out _), Is.False);
            Assert.That(ControllerPortSettings.TryParse("fire9=a", start, out _, out _), Is.False);
            Assert.That(ControllerPortSettings.TryParse("custom=W,Banana", start, out _, out _), Is.False);
            Assert.That(ControllerPortSettings.TryParse("colour=red", start, out _, out _), Is.False);
        }

        /// <summary>
        /// Applying settings with a fire button the port does not have is refused, and the port
        /// keeps what it had.
        /// </summary>
        [Test]
        public void ApplyTo_RefusesFireButtonThePortLacks()
        {
            ControllerPort port = new ControllerPort(Switches, 0, null);
            ControllerPortSettings before = port.Settings;
            ControllerPortSettings bad = new ControllerPortSettings { Fire = new[] { GamepadButtons.South, GamepadButtons.East, GamepadButtons.West } };

            Assert.That(bad.ApplyTo(port, out string problem), Is.False);
            Assert.That(problem, Does.Contain("2 fire button"));
            Assert.That(port.Settings, Is.SameAs(before));
            Assert.That(port.IsSetUp, Is.False);
        }

        /// <summary>
        /// Merge keeps the saved settings of a port the window did not show.
        /// </summary>
        [Test]
        public void Merge_KeepsPortsNotShown()
        {
            List<ControllerPortSettings> saved = new List<ControllerPortSettings>
            {
                new ControllerPortSettings { Port = "a", Pad = 1 },
                new ControllerPortSettings { Port = "card", Pad = 4 },
            };
            List<ControllerPortSettings> shown = new List<ControllerPortSettings> { new ControllerPortSettings { Port = "a", Pad = 2 } };

            List<ControllerPortSettings> merged = ControllerPortSettings.Merge(saved, shown);

            Assert.That(merged.Count, Is.EqualTo(2));
            Assert.That(merged[0].Pad, Is.EqualTo(2), "the shown one wins");
            Assert.That(merged[1].Port, Is.EqualTo("card"));
        }

        // ── GamepadInbox ──

        /// <summary>
        /// Each pad gets the lowest free number, a pad plugged in after one was pulled out takes
        /// the free number, and reading a pulled-out pad fails.
        /// </summary>
        [Test]
        public void Inbox_HotPlugByInstanceId()
        {
            GamepadInbox inbox = new GamepadInbox();
            Assert.That(inbox.Connect(100, "first"), Is.EqualTo(0));
            Assert.That(inbox.Connect(200, "second"), Is.EqualTo(1));
            inbox.Publish(200, Pad(GamepadButtons.South, 0, 0));

            inbox.Disconnect(100);
            Assert.That(inbox.TryRead(0, out _), Is.False, "pad 1 is gone");
            Assert.That(inbox.TryRead(1, out GamepadState second), Is.True);
            Assert.That(second.Buttons, Is.EqualTo(GamepadButtons.South));

            Assert.That(inbox.Connect(300, "third"), Is.EqualTo(0), "the free number is used again");
            Assert.That(inbox.NameOf(0), Is.EqualTo("third"));
            Assert.That(inbox.ConnectedCount, Is.EqualTo(2));
        }

        // ── ControllerRouter ──

        /// <summary>
        /// The router maps pads onto ports by their settings, lets a port go when its pad leaves,
        /// and lets every port go on detach.
        /// </summary>
        [Test]
        public void Router_PadsToPorts()
        {
            FakeMachine machine = new FakeMachine();
            GamepadInbox inbox = new GamepadInbox();
            ControllerRouter router = new ControllerRouter(inbox);
            router.Attach(machine);
            inbox.Connect(1, "a");
            inbox.Connect(2, "b");
            inbox.Publish(1, Pad(GamepadButtons.DPadLeft, 0, 0));
            inbox.Publish(2, Pad(GamepadButtons.South, 0, 0));

            router.Update();
            Assert.That(machine.First.State.Directions, Is.EqualTo(ControllerDirections.Left), "pad 1 to the first port");
            Assert.That(machine.Second.State.Fire, Is.EqualTo(1), "pad 2 to the second port");
            int changes = machine.Changes;

            router.Update();
            Assert.That(machine.Changes, Is.EqualTo(changes), "nothing changed: the machine is not called");

            inbox.Disconnect(1);
            router.Update();
            Assert.That(machine.First.State, Is.EqualTo(ControllerPortState.Idle));

            router.Detach();
            Assert.That(machine.Second.State, Is.EqualTo(ControllerPortState.Idle));
        }

        /// <summary>
        /// The keyboard joystick: a key is claimed only while the switch is on and a port takes its
        /// input from the keyboard, and held keys drive that port; switching off lets the port go.
        /// </summary>
        [Test]
        public void Router_KeyboardJoystick()
        {
            FakeMachine machine = new FakeMachine();
            ControllerRouter router = new ControllerRouter(new GamepadInbox());
            router.Attach(machine);
            Assert.That(new ControllerPortSettings { Port = "second", Source = ControllerSource.Keyboard, Keys = KeyboardKeySet.WasdAndSpace, Fire = new[] { GamepadButtons.South } }
                .ApplyTo(machine.Second, out string problem), Is.True, problem);
            router.Update();

            Assert.That(router.ClaimsKey(HostKey.W), Is.False, "switch off: no key is claimed");
            machine.ControllerPorts.KeyboardJoystick = true;
            Assert.That(router.ClaimsKey(HostKey.W), Is.True);
            Assert.That(router.ClaimsKey(HostKey.Space), Is.True);
            Assert.That(router.ClaimsKey(HostKey.LeftShift), Is.False, "fire 2 of the set: the port has one fire button");
            Assert.That(router.ClaimsKey(HostKey.NumPad8), Is.False, "the first port uses a pad");

            router.KeyDown(HostKey.W);
            router.KeyDown(HostKey.Space);
            router.Update();
            Assert.That(machine.Second.State.Directions, Is.EqualTo(ControllerDirections.Up));
            Assert.That(machine.Second.State.Fire, Is.EqualTo(1));

            router.KeyUp(HostKey.Space);
            router.Update();
            Assert.That(machine.Second.State.Fire, Is.EqualTo(0));

            machine.ControllerPorts.KeyboardJoystick = false;
            router.Update();
            Assert.That(machine.Second.State, Is.EqualTo(ControllerPortState.Idle), "switch off: the port is let go");
        }

        // ── ControllerSettingsKeeper ──

        /// <summary>
        /// The keeper applies saved settings and the keyboard switch on attach, gives a port that
        /// comes later its saved settings, and keeps a port already set up as it is.
        /// </summary>
        [Test]
        public void Keeper_AppliesSavedSettingsNowAndLater()
        {
            FakeMachine machine = new FakeMachine();
            List<ControllerPortSettings> saved = new List<ControllerPortSettings>
            {
                new ControllerPortSettings { Port = "joy", Source = ControllerSource.None },
                new ControllerPortSettings { Port = "card", Source = ControllerSource.Pad, Pad = 4 },
            };
            ControllerSettingsKeeper keeper = new ControllerSettingsKeeper();
            List<string> problems = new List<string>();

            keeper.Attach(machine, saved, keyboardJoystick: true, problems);

            Assert.That(problems, Is.Empty, "a port the machine does not have yet is not a problem");
            Assert.That(machine.First.Settings.Source, Is.EqualTo(ControllerSource.None));
            Assert.That(machine.Second.IsSetUp, Is.False, "not named: keeps its default");
            Assert.That(machine.ControllerPorts.KeyboardJoystick, Is.True);

            Assert.That(ControllerPortSettings.TryParse("source=pad2", machine.First.Settings, out ControllerPortSettings typed, out _), Is.True);
            typed.ApplyTo(machine.First, out _);

            machine.FitCard();
            Assert.That(machine.Card.Settings.Pad, Is.EqualTo(4), "the card's port got its saved settings when it came");
            Assert.That(machine.First.Settings.Pad, Is.EqualTo(2), "a port already set up keeps what it has");

            keeper.Detach();
            machine.FitCard();
        }

        /// <summary>
        /// A change made while the machine runs sets a port up again at once, even one already set
        /// up, and a port that comes later gets the new settings.
        /// </summary>
        [Test]
        public void Keeper_Update_ChangesPortsAlreadySetUp()
        {
            FakeMachine machine = new FakeMachine();
            ControllerSettingsKeeper keeper = new ControllerSettingsKeeper();
            List<string> problems = new List<string>();
            keeper.Attach(machine, new List<ControllerPortSettings> { new ControllerPortSettings { Port = "joy", Pad = 1 } }, null, problems);
            Assert.That(machine.First.IsSetUp, Is.True);

            keeper.Update(new List<ControllerPortSettings>
            {
                new ControllerPortSettings { Port = "joy", Source = ControllerSource.Keyboard },
                new ControllerPortSettings { Port = "card", Pad = 3 },
            }, keyboardJoystick: true, problems);

            Assert.That(problems, Is.Empty);
            Assert.That(machine.First.Settings.Source, Is.EqualTo(ControllerSource.Keyboard), "a port already set up takes the change");
            Assert.That(machine.ControllerPorts.KeyboardJoystick, Is.True);
            machine.FitCard();
            Assert.That(machine.Card.Settings.Pad, Is.EqualTo(3), "a later port gets the new settings");
        }

        // ── Helpers ──

        private static GamepadState Pad(GamepadButtons buttons, int leftX, int leftY)
        {
            return new GamepadState(buttons, (short)leftX, (short)leftY, 0, 0, 0, 0);
        }

        private static bool Contains(List<KeyboardJoystickBinding> keys, HostKey key)
        {
            for (int i = 0; i < keys.Count; i++)
            {
                if (keys[i].Key == key) return true;
            }
            return false;
        }

        // A machine with two fixed ports and one a card brings.
        private sealed class FakeMachine : IControllerPortMachine
        {
            private bool _cardFitted;

            public FakeMachine()
            {
                First = new ControllerPort(Switches, 0, OnChanged);
                Second = new ControllerPort(new ControllerPortInfo("second", "Second", ControllerPortKind.Switches, fireButtons: 1), 1, OnChanged);
                Card = new ControllerPort(new ControllerPortInfo("card", "Card", ControllerPortKind.AnalogStick, fireButtons: 2), 2, OnChanged);
                ControllerPorts = new ControllerPortList(Collect);
            }

            public ControllerPort First { get; }

            public ControllerPort Second { get; }

            public ControllerPort Card { get; }

            public int Changes { get; private set; }

            public ControllerPortList ControllerPorts { get; }

            public void FitCard()
            {
                _cardFitted = true;
                ControllerPorts.Changed();
            }

            private void Collect(List<ControllerPort> into)
            {
                into.Add(First);
                into.Add(Second);
                if (_cardFitted) into.Add(Card);
            }

            private void OnChanged(ControllerPort port)
            {
                Changes++;
            }
        }
    }
}
