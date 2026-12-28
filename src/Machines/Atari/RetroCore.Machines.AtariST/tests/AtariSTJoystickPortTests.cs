//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// The Atari ST's two joystick sockets as controller ports: their order, their defaults, and
    /// what reaches the IKBD.
    /// </summary>
    [TestFixture]
    public class AtariSTJoystickPortTests
    {
        [Test]
        public void Ports_AreListedInHardwareOrder_MouseSocketFirst()
        {
            AtariSTMachine machine = new AtariSTMachine();
            IReadOnlyList<ControllerPort> ports = machine.ControllerPorts.Ports;

            Assert.That(ports, Has.Count.EqualTo(2));
            Assert.That(ports[0].Id, Is.EqualTo(AtariSTMachine.Joystick0PortId));
            Assert.That(ports[1].Id, Is.EqualTo(AtariSTMachine.Joystick1PortId));
            Assert.That(ports[0].Info.Kind, Is.EqualTo(ControllerPortKind.Switches));
            Assert.That(ports[1].Info.FireButtons, Is.EqualTo(1));
        }

        [Test]
        public void Defaults_Pad1AndTheKeypadGoToJoystick1()
        {
            // The IKBD reports joystick 1 after a reset (port 0 is the mouse), so the first pad
            // and the numeric keypad go there, whatever its place in the list.
            AtariSTMachine machine = new AtariSTMachine();
            ControllerPort joystick0 = machine.ControllerPorts.Find(AtariSTMachine.Joystick0PortId)!;
            ControllerPort joystick1 = machine.ControllerPorts.Find(AtariSTMachine.Joystick1PortId)!;

            Assert.That(joystick1.Settings.Pad, Is.EqualTo(1));
            Assert.That(joystick1.Settings.Keys, Is.EqualTo(KeyboardKeySet.Numpad));
            Assert.That(joystick0.Settings.Pad, Is.EqualTo(2));
            Assert.That(joystick0.Settings.Keys, Is.EqualTo(KeyboardKeySet.ArrowsAndRightCtrl));
        }

        [Test]
        public void Joystick0Port_ReachesTheIkbdAsJoystick0()
        {
            AtariSTMachine machine = new AtariSTMachine();
            List<byte> sent = SkipSelfTest(machine);

            machine.IKBD.ReceiveFromHost(0x15);   // interrogation mode: port 0 becomes a joystick
            machine.ControllerPorts.Find(AtariSTMachine.Joystick0PortId)!
                .Set(new ControllerPortState(ControllerDirections.Up | ControllerDirections.Left, 0, short.MinValue, short.MinValue));
            machine.ControllerPorts.Find(AtariSTMachine.Joystick1PortId)!
                .Set(new ControllerPortState(ControllerDirections.Down, 1, 0, short.MaxValue));
            machine.IKBD.ReceiveFromHost(0x16);
            for (int i = 0; i < 3 * 640 + 1; i++) machine.IKBD.Tick();

            Assert.That(sent, Is.EqualTo(new byte[] { 0xFD, 0x05, 0x82 }), "joystick 0 up+left, joystick 1 down+fire");
        }

        [Test]
        public void Joystick1Fire_AtPowerUp_IsTheRightMouseButton()
        {
            AtariSTMachine machine = new AtariSTMachine();
            List<byte> sent = SkipSelfTest(machine);

            machine.ControllerPorts.Find(AtariSTMachine.Joystick1PortId)!
                .Set(new ControllerPortState(ControllerDirections.None, 1, 0, 0));
            for (int i = 0; i < 5_000 + 3 * 640 + 1; i++) machine.IKBD.Tick();

            Assert.That(sent, Is.EqualTo(new byte[] { 0xF9, 0x00, 0x00 }));
        }

        // Ticks the IKBD past its power-on self-test and returns the list of bytes it sends from
        // then on.
        private static List<byte> SkipSelfTest(AtariSTMachine machine)
        {
            List<byte> sent = new List<byte>();
            machine.IKBD.OnSendByte += b => sent.Add(b);
            for (int i = 0; i < 600_000; i++) machine.IKBD.Tick();
            sent.Clear();
            return sent;
        }
    }
}
