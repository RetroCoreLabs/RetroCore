//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using RetroCore.Machines.Dragon.Joystick;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The Dragon's two joystick sockets as its manual names them (Dragon 32 BASIC Programming
    /// Manual, pages 86 and 87): JOYSTK(0) and (1) are the left joystick, the left button clears
    /// bit 1 of 65280 and the right button bit 0.
    /// </summary>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Joystick")]
    public class DragonJoystickTests
    {
        /// <summary>
        /// The left joystick is socket 0 (SEL 2 low, JOYSTK(0)), the right socket 1; each is an
        /// analog stick of 0 to 5 V with one button.
        /// </summary>
        [Test]
        public void Ports_LeftIsSocket0_OneButtonEach()
        {
            DragonJoystick joy = new DragonJoystick();
            Assert.That(joy.Ports[0].Id, Is.EqualTo("left"));
            Assert.That(joy.Ports[1].Id, Is.EqualTo("right"));
            Assert.That(joy.Ports[0].Kind, Is.EqualTo(ControllerPortKind.AnalogStick));
            Assert.That(joy.Ports[0].FireButtons, Is.EqualTo(1));
            Assert.That(joy.Ports[0].AxisMaximum, Is.EqualTo(5_000_000));
        }

        /// <summary>
        /// "If you press the left button it will change to 125 or 253, press the right and it will
        /// change to 126 or 254" (page 87), from 255.
        /// </summary>
        [Test]
        public void Buttons_LeftClearsBit1_RightClearsBit0()
        {
            DragonJoystick joy = new DragonJoystick();
            joy.SetMicrovolts(0, 0, 5_000_000); // comparator 1, as with the stick above the DAC
            Assert.That(joy.OverlayPortAByte(0xFF), Is.EqualTo(255));
            joy.SetButton(0, 1, true);
            Assert.That(joy.OverlayPortAByte(0xFF), Is.EqualTo(253), "left");
            joy.SetButton(0, 1, false);
            joy.SetButton(1, 1, true);
            Assert.That(joy.OverlayPortAByte(0xFF), Is.EqualTo(254), "right");
            joy.SetButton(0, 1, true);
            Assert.That(joy.OverlayPortAByte(0xFF), Is.EqualTo(252), "both");
        }
    }

    /// <summary>
    /// The joysticks wired into the Dragon 32: the controller ports, PIA0 CA2 / CB2, the DAC on
    /// PIA1 port A and the comparator and buttons on PIA0 port A.
    /// </summary>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Joystick")]
    public class Dragon32JoystickWiringTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
        }

        /// <summary>
        /// The machine lists the left joystick first, so host pad 1 drives JOYSTK(0).
        /// </summary>
        [Test]
        public void ControllerPorts_LeftFirst()
        {
            Dragon32Machine machine = new Dragon32Machine();
            IReadOnlyList<ControllerPort> ports = machine.ControllerPorts.Ports;
            Assert.That(ports.Count, Is.EqualTo(2));
            Assert.That(ports[0].Id, Is.EqualTo("left"));
            Assert.That(ports[1].Id, Is.EqualTo("right"));
        }

        /// <summary>
        /// Button 1 on the left port reaches the left joystick; letting go lets go.
        /// </summary>
        [Test]
        public void LeftPort_Button_HoldsAndReleases()
        {
            Dragon32Machine machine = new Dragon32Machine();
            ControllerPort left = machine.ControllerPorts.Find("left")!;
            left.Set(new ControllerPortState(ControllerDirections.None, 1, 0, 0));
            Assert.That(machine.Joystick.IsButtonDown(0, 1), Is.True);
            left.Release();
            Assert.That(machine.Joystick.IsButtonDown(0, 1), Is.False);
        }

        /// <summary>
        /// Through the PIAs: the right stick full right reads above every DAC value; centred it
        /// falls between DAC 31 and 32 (2.5 V against 2.4665 V and 2.538 V); full left it is never
        /// above the DAC.
        /// </summary>
        [Test]
        public void RightStick_ThroughThePias_ComparesWithTheDac()
        {
            Dragon32Machine machine = new Dragon32Machine();
            ControllerPort right = machine.ControllerPorts.Find("right")!;
            // PIA0 control registers: port A data (not direction), CA2 an output at 0 (SEL 1, X),
            // CB2 an output at 1 (SEL 2, socket 1).
            machine.Bus.WriteMemory(0xFF01, 0x34);
            machine.Bus.WriteMemory(0xFF03, 0x3C);

            right.Set(new ControllerPortState(ControllerDirections.Right, 0, short.MaxValue, 0));
            Assert.That(ComparatorAt(machine, 63), Is.True, "5 V above 4.7545 V");

            right.Set(ControllerPortState.Idle);
            Assert.That(ComparatorAt(machine, 31), Is.True);
            Assert.That(ComparatorAt(machine, 32), Is.False);

            right.Set(new ControllerPortState(ControllerDirections.Left, 0, short.MinValue, 0));
            Assert.That(ComparatorAt(machine, 0), Is.False, "0 V below 0.25 V");
        }

        // Writes the DAC through PIA1 port A ($FF20, bits 7-2 made outputs first) and reads the
        // comparator through PIA0 port A ($FF00).
        private static bool ComparatorAt(Dragon32Machine machine, int dac)
        {
            machine.Bus.WriteMemory(0xFF21, 0x00);
            machine.Bus.WriteMemory(0xFF20, 0xFC);
            machine.Bus.WriteMemory(0xFF21, 0x04);
            machine.Bus.WriteMemory(0xFF20, (byte)(dac << 2));
            return (machine.Bus.ReadMemory(0xFF00) & 0x80) != 0;
        }
    }
}
