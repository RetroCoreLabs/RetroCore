//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Controllers;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// Mouse and joysticks as the program reads them. Amiga Hardware Reference Manual, chapter 8.
    /// </summary>
    [TestFixture]
    public sealed class AmigaMouseJoystickInputTests
    {
        private const uint LeftPort = 0xDFF00A;
        private const uint RightPort = 0xDFF00C;
        private const uint ButtonPins = 0xDFF016;
        private const uint ButtonControl = 0xDFF034;
        private const uint PortA = 0xBFE001;
        private const uint DirectionA = 0xBFE201;
        private const int Picture = 141_876;

        private static Amiga500Machine NewMachine() => new Amiga500Machine(0, TestRom.With(0x60FE));

        [Test]
        public void Mouse_CountsUpToTheRightAndDown()
        {
            Amiga500Machine machine = NewMachine();
            machine.MovePointer(10, -5, false, false);
            TestRom.RunClocks(machine, Picture);
            Assert.That(machine.Bus.ReadMemory16(LeftPort), Is.EqualTo(0xFB0A));
            Assert.That(machine.Bus.ReadMemory16(RightPort), Is.Zero);
            machine.MovePointer(-12, 7, false, false);
            TestRom.RunClocks(machine, Picture);
            Assert.That(machine.Bus.ReadMemory16(LeftPort), Is.EqualTo(0x02FE));
        }

        [Test]
        public void FastMouse_NeverMovesMoreThanAProgramCanTellInOnePicture()
        {
            Amiga500Machine machine = NewMachine();
            machine.MovePointer(300, 0, false, false);
            int total = 0;
            int before = 0;
            for (int i = 0; i < 5; i++)
            {
                TestRom.RunClocks(machine, Picture);
                int count = machine.Bus.ReadMemory16(LeftPort) & 0xFF;
                total += (sbyte)(count - before);
                before = count;
            }
            Assert.That(total, Is.EqualTo(300));
        }

        [Test]
        public void MouseButtons_AreOnCiaAAndPaula()
        {
            Amiga500Machine machine = NewMachine();
            machine.Bus.WriteMemory16(ButtonControl, 0xFF00);
            Assert.That(machine.Bus.ReadMemory(PortA) & 0xC0, Is.EqualTo(0xC0));
            Assert.That(machine.Bus.ReadMemory16(ButtonPins), Is.EqualTo(0x5500));
            machine.MovePointer(0, 0, true, false);
            Assert.That(machine.Bus.ReadMemory(PortA) & 0xC0, Is.EqualTo(0x80));
            machine.MovePointer(0, 0, false, true);
            Assert.That(machine.Bus.ReadMemory(PortA) & 0xC0, Is.EqualTo(0xC0));
            Assert.That(machine.Bus.ReadMemory16(ButtonPins), Is.EqualTo(0x5100));
        }

        // Table 8-4: pin 5 is bit 8 for the left port and bit 12 for the right one.
        [Test]
        public void ThirdButton_IsOnPin5_OfBothPorts()
        {
            Amiga500Machine machine = NewMachine();
            machine.Bus.WriteMemory16(ButtonControl, 0xFF00);
            machine.MoveThreeButtonPointer(0, 0, false, false, true);
            Assert.That(machine.Bus.ReadMemory16(ButtonPins), Is.EqualTo(0x5400), "middle mouse button");
            machine.MoveThreeButtonPointer(0, 0, false, false, false);
            Assert.That(machine.Bus.ReadMemory16(ButtonPins), Is.EqualTo(0x5500), "let go");
            Set(machine, 0, ControllerDirections.None, 4);
            Assert.That(machine.Bus.ReadMemory16(ButtonPins), Is.EqualTo(0x5400), "joystick in port 1");
            Set(machine, 0, ControllerDirections.None, 0);
            Set(machine, 1, ControllerDirections.None, 4);
            Assert.That(machine.Bus.ReadMemory16(ButtonPins), Is.EqualTo(0x4500), "joystick in port 2");
            Assert.That(machine.Bus.ReadMemory(PortA) & 0xC0, Is.EqualTo(0xC0), "no first button");
        }

        [Test]
        public void BothPorts_HaveThreeButtons_TheThirdOnTheLeftShoulder()
        {
            Amiga500Machine machine = NewMachine();
            for (int port = 0; port < 2; port++)
            {
                Assert.That(machine.ControllerPorts.Ports[port].Info.FireButtons, Is.EqualTo(3));
            }
            Assert.That(ControllerPortSettings.DefaultFireButton(2), Is.EqualTo(GamepadButtons.LeftShoulder));
        }

        [Test]
        public void HeldButton_IsStillDownAfterAReset()
        {
            Amiga500Machine machine = NewMachine();
            machine.MovePointer(0, 0, true, false);
            machine.Reset();
            Assert.That(machine.Bus.ReadMemory(PortA) & 0x40, Is.Zero);
        }

        [Test]
        public void FireButton_WinsOverAnOutputPin()
        {
            Amiga500Machine machine = NewMachine();
            machine.Bus.WriteMemory(PortA, 0x80);
            machine.Bus.WriteMemory(DirectionA, 0x80);
            Assert.That(machine.Bus.ReadMemory(PortA) & 0x80, Is.EqualTo(0x80));
            Set(machine, 1, ControllerDirections.None, 1);
            Assert.That(machine.Bus.ReadMemory(PortA) & 0x80, Is.Zero);
        }

        // Table 8-3: right is bit 1, left bit 9, back bit 1 XOR bit 0, forward bit 9 XOR bit 8.
        [TestCase(ControllerDirections.None, 0x0000)]
        [TestCase(ControllerDirections.Right, 0x0003)]
        [TestCase(ControllerDirections.Down, 0x0001)]
        [TestCase(ControllerDirections.Right | ControllerDirections.Down, 0x0002)]
        [TestCase(ControllerDirections.Left, 0x0300)]
        [TestCase(ControllerDirections.Up, 0x0100)]
        [TestCase(ControllerDirections.Left | ControllerDirections.Up, 0x0200)]
        public void Joystick_ShowsItsSwitches_InBothPorts(ControllerDirections directions, int lowBits)
        {
            Amiga500Machine machine = NewMachine();
            Set(machine, 0, directions, 0);
            Assert.That(machine.Bus.ReadMemory16(LeftPort) & 0x0303, Is.EqualTo(lowBits));
            Assert.That(machine.Bus.ReadMemory16(RightPort) & 0x0303, Is.Zero);
            Set(machine, 1, directions, 0);
            Assert.That(machine.Bus.ReadMemory16(RightPort) & 0x0303, Is.EqualTo(lowBits));
        }

        [Test]
        public void JoystickButtons_AreOnCiaAAndPaula()
        {
            Amiga500Machine machine = NewMachine();
            Set(machine, 1, ControllerDirections.None, 1);
            Assert.That(machine.Bus.ReadMemory(PortA) & 0xC0, Is.EqualTo(0x40));
            Set(machine, 1, ControllerDirections.None, 2);
            Assert.That(machine.Bus.ReadMemory(PortA) & 0xC0, Is.EqualTo(0xC0));
            Assert.That(machine.Bus.ReadMemory16(ButtonPins), Is.EqualTo(0x1500));
        }

        [Test]
        public void TheFirstPad_IsInPort2()
        {
            Amiga500Machine machine = NewMachine();
            Assert.That(machine.ControllerPorts.Ports[0].Settings.Pad, Is.EqualTo(2));
            Assert.That(machine.ControllerPorts.Ports[1].Settings.Pad, Is.EqualTo(1));
        }

        private static void Set(Amiga500Machine machine, int port, ControllerDirections directions, int fire)
        {
            machine.ControllerPorts.Ports[port].Set(new ControllerPortState(directions, fire, 0, 0));
        }
    }
}
