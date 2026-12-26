//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Covers the virtual game pads: they take pad numbers in the same inbox as a real pad, reach a
    /// machine's port through the same router, follow the same trigger rule, and can never press a
    /// real pad.
    /// </summary>
    [TestFixture]
    public sealed class VirtualGamepadTests
    {
        private static readonly ControllerPortInfo Switches = new ControllerPortInfo("joy", "Joystick", ControllerPortKind.Switches, fireButtons: 2);
        private static readonly ControllerPortInfo Stick = new ControllerPortInfo("stick", "Stick", ControllerPortKind.AnalogStick, fireButtons: 1, axisMinimum: 0, axisMaximum: 63);

        /// <summary>
        /// A virtual pad takes the lowest free pad number next to a real pad, and the two are kept
        /// apart even when their ids are the same number.
        /// </summary>
        [Test]
        public void Plug_TakesTheLowestFreeNumber_BesideARealPad()
        {
            GamepadInbox inbox = new GamepadInbox();
            VirtualGamepads pads = new VirtualGamepads(inbox);

            int real = inbox.Connect(1, "Real pad");
            int first = pads.Plug(null);
            int second = pads.Plug("Mine");

            Assert.That(real, Is.EqualTo(0));
            Assert.That(first, Is.EqualTo(1), "the real pad has pad1, so the virtual one is pad2");
            Assert.That(second, Is.EqualTo(2));
            Assert.That(inbox.IsVirtual(0), Is.False);
            Assert.That(inbox.IsVirtual(1), Is.True);
            Assert.That(inbox.NameOf(1), Is.EqualTo("Virtual pad 1"), "the virtual pad's id 1 is not the real pad's id 1");
            Assert.That(inbox.NameOf(2), Is.EqualTo("Mine"));

            // Pulling the real pad out leaves the virtual ones where they are.
            inbox.Disconnect(1);
            Assert.That(pads.TryGetState(1, out _), Is.True);
            Assert.That(inbox.TryRead(1, out _), Is.True);

            Assert.That(pads.Unplug(1), Is.True);
            Assert.That(inbox.TryRead(1, out _), Is.False, "unplugged: the number is free");
            Assert.That(pads.Plug(null), Is.EqualTo(0), "the lowest free number again");
        }

        /// <summary>
        /// A real pad cannot be pressed, moved or unplugged through the virtual pads.
        /// </summary>
        [Test]
        public void RealPad_CannotBeDriven()
        {
            GamepadInbox inbox = new GamepadInbox();
            VirtualGamepads pads = new VirtualGamepads(inbox);
            inbox.Connect(7, "Real pad");

            Assert.That(pads.Press(0, GamepadButtons.South), Is.False);
            Assert.That(pads.SetStick(0, GamepadSide.Left, 0, -32768), Is.False);
            Assert.That(pads.Unplug(0), Is.False);
            Assert.That(inbox.TryRead(0, out GamepadState state), Is.True);
            Assert.That(state.Buttons, Is.EqualTo(GamepadButtons.None));
        }

        /// <summary>
        /// Pressed buttons and stick positions reach a machine's port through the router, exactly
        /// as a real pad's; releasing everything centres the port, unplugging lets it go.
        /// </summary>
        [Test]
        public void PressAndStick_ReachThePortThroughTheRouter()
        {
            GamepadInbox inbox = new GamepadInbox();
            VirtualGamepads pads = new VirtualGamepads(inbox);
            Machine machine = new Machine();
            ControllerRouter router = new ControllerRouter(inbox);
            router.Attach(machine);

            int pad = pads.Plug(null);
            Assert.That(pad, Is.EqualTo(0), "pad1 drives port 0 by default");

            pads.Press(pad, GamepadButtons.South);
            pads.SetStick(pad, GamepadSide.Left, 0, -32768);
            router.Update();
            Assert.That(machine.Joy.State.Directions, Is.EqualTo(ControllerDirections.Up), "Y negative is up");
            Assert.That(machine.Joy.State.Fire, Is.EqualTo(1), "south is a face button: fire 1");

            pads.Release(pad, GamepadButtons.South);
            pads.SetStick(pad, GamepadSide.Left, 32767, 0);
            pads.Press(pad, GamepadButtons.RightShoulder);
            router.Update();
            Assert.That(machine.Joy.State.Directions, Is.EqualTo(ControllerDirections.Right));
            Assert.That(machine.Joy.State.Fire, Is.EqualTo(2), "the right shoulder is fire 2 by default");

            pads.ReleaseAll(pad);
            router.Update();
            Assert.That(machine.Joy.State, Is.EqualTo(ControllerPortState.Idle));

            pads.Press(pad, GamepadButtons.DPadDown);
            router.Update();
            Assert.That(machine.Joy.State.Directions, Is.EqualTo(ControllerDirections.Down));
            pads.Unplug(pad);
            router.Update();
            Assert.That(machine.Joy.State, Is.EqualTo(ControllerPortState.Idle), "an unplugged pad lets the port go");
        }

        /// <summary>
        /// An analog port gets the virtual stick's position, scaled to its own range.
        /// </summary>
        [Test]
        public void Stick_PositionReachesAnAnalogPort()
        {
            GamepadInbox inbox = new GamepadInbox();
            VirtualGamepads pads = new VirtualGamepads(inbox);
            Machine machine = new Machine();
            ControllerRouter router = new ControllerRouter(inbox);
            router.Attach(machine);
            pads.Plug(null);
            int second = pads.Plug(null);
            Assert.That(second, Is.EqualTo(1), "pad2 drives port 1 by default");

            pads.SetStick(second, GamepadSide.Left, -32768, 32767);
            router.Update();
            Assert.That(machine.Analog.State.X, Is.EqualTo((short)-32768));
            Assert.That(machine.Analog.State.Y, Is.EqualTo((short)32767));
            Assert.That(machine.Analog.Info.ScaleAxis(machine.Analog.State.X), Is.EqualTo(0));
            Assert.That(machine.Analog.Info.ScaleAxis(machine.Analog.State.Y), Is.EqualTo(63));
        }

        /// <summary>
        /// A trigger's button bit follows its position by the half-way rule; pressing lt pulls it
        /// all the way, releasing lets it out.
        /// </summary>
        [Test]
        public void Trigger_FollowsTheHalfWayRule()
        {
            GamepadInbox inbox = new GamepadInbox();
            VirtualGamepads pads = new VirtualGamepads(inbox);
            int pad = pads.Plug(null);

            pads.SetTrigger(pad, GamepadSide.Left, GamepadState.TriggerPressed - 1);
            inbox.TryRead(pad, out GamepadState below);
            Assert.That(below.AnyDown(GamepadButtons.LeftTrigger), Is.False);
            Assert.That(below.LeftTrigger, Is.EqualTo((short)(GamepadState.TriggerPressed - 1)));

            pads.SetTrigger(pad, GamepadSide.Left, GamepadState.TriggerPressed);
            inbox.TryRead(pad, out GamepadState at);
            Assert.That(at.AnyDown(GamepadButtons.LeftTrigger), Is.True);

            pads.Press(pad, GamepadButtons.RightTrigger);
            inbox.TryRead(pad, out GamepadState right);
            Assert.That(right.RightTrigger, Is.EqualTo(VirtualGamepads.TriggerFull));
            Assert.That(right.AnyDown(GamepadButtons.RightTrigger), Is.True);

            pads.Release(pad, GamepadButtons.RightTrigger | GamepadButtons.LeftTrigger);
            inbox.TryRead(pad, out GamepadState none);
            Assert.That(none.Buttons, Is.EqualTo(GamepadButtons.None));
            Assert.That(none.LeftTrigger, Is.EqualTo((short)0));
        }

        /// <summary>
        /// The list of virtual pads, and unplugging them all.
        /// </summary>
        [Test]
        public void PadNumbers_AndUnplugAll()
        {
            GamepadInbox inbox = new GamepadInbox();
            VirtualGamepads pads = new VirtualGamepads(inbox);
            pads.Plug(null);
            pads.Plug(null);
            List<int> numbers = new List<int>();
            pads.PadNumbers(numbers);
            Assert.That(numbers, Is.EqualTo(new[] { 0, 1 }));

            pads.UnplugAll();
            Assert.That(pads.Count, Is.EqualTo(0));
            Assert.That(inbox.ConnectedCount, Is.EqualTo(0));
        }

        // A machine with a joystick port and an analog stick port.
        private sealed class Machine : IControllerPortMachine
        {
            public Machine()
            {
                Joy = new ControllerPort(Switches, 0, null);
                Analog = new ControllerPort(Stick, 1, null);
                ControllerPorts = new ControllerPortList(Joy, Analog);
            }

            public ControllerPort Joy { get; }

            public ControllerPort Analog { get; }

            public ControllerPortList ControllerPorts { get; }
        }
    }
}
