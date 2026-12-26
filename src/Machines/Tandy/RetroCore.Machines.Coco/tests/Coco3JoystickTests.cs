//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// The CoCo 3's joysticks: two buttons each on FF00 bits 0-3 (Color Computer 3 Service
    /// Manual, section 1.4), the stick voltages compared with the DAC through the PIAs.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("Coco3")]
    [Category("Joystick")]
    public class Coco3JoystickWiringTests
    {
        /// <summary>
        /// The right joystick is listed first; each has two buttons.
        /// </summary>
        [Test]
        public void ControllerPorts_RightFirst_TwoButtonsEach()
        {
            Coco3Machine machine = new Coco3Machine();
            IReadOnlyList<ControllerPort> ports = machine.ControllerPorts.Ports;
            Assert.That(ports.Count, Is.EqualTo(2));
            Assert.That(ports[0].Id, Is.EqualTo("right"));
            Assert.That(ports[1].Id, Is.EqualTo("left"));
            Assert.That(ports[0].Info.FireButtons, Is.EqualTo(2));
        }

        /// <summary>
        /// "BIT 0 = ... right joystick switch 1, BIT 1 = ... left joystick switch 1, BIT 2 = ...
        /// right joystick switch 2, BIT 3 = ... left joystick switch 2", read at FF00.
        /// </summary>
        [Test]
        public void Buttons_ReadOnFf00Bits0To3()
        {
            Coco3Machine machine = new Coco3Machine();
            CocoPias.SelectDataRegisters(machine);
            machine.ControllerPorts.Find("right")!.Set(new ControllerPortState(ControllerDirections.None, 2, 0, 0));
            Assert.That(machine.Bus.ReadMemory(0xFF00) & 0x0F, Is.EqualTo(0x0B), "right switch 2 = bit 2");
            machine.ControllerPorts.Find("left")!.Set(new ControllerPortState(ControllerDirections.None, 1 | 2, 0, 0));
            Assert.That(machine.Bus.ReadMemory(0xFF00) & 0x0F, Is.EqualTo(0x01), "left switches 1 and 2 = bits 1 and 3");
        }

        /// <summary>
        /// The right stick centred falls between DAC 31 and 32; full right is above DAC 63.
        /// </summary>
        [Test]
        public void RightStick_ThroughThePias_ComparesWithTheDac()
        {
            Coco3Machine machine = new Coco3Machine();
            CocoPias.SelectDataRegisters(machine);
            ControllerPort right = machine.ControllerPorts.Find("right")!;
            right.Set(ControllerPortState.Idle);
            Assert.That(CocoPias.ComparatorAt(machine, 31), Is.True);
            Assert.That(CocoPias.ComparatorAt(machine, 32), Is.False);
            right.Set(new ControllerPortState(ControllerDirections.Right, 0, short.MaxValue, 0));
            Assert.That(CocoPias.ComparatorAt(machine, 63), Is.True);
        }
    }

    /// <summary>
    /// The CoCo 1 and 2: the joysticks are connected, one button each (TRS-80 Color Computer
    /// Technical Reference Manual, 1981, pages 30 and 40).
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("Joystick")]
    public class Coco12JoystickWiringTests
    {
        /// <summary>
        /// Both models list the right and the left joystick, one button each.
        /// </summary>
        [Test]
        public void ControllerPorts_RightAndLeft_OneButtonEach()
        {
            Coco1Machine coco1 = new Coco1Machine();
            Coco2Machine coco2 = new Coco2Machine();
            Assert.That(coco1.ControllerPorts.Ports.Count, Is.EqualTo(2));
            Assert.That(coco2.ControllerPorts.Ports[0].Id, Is.EqualTo("right"));
            Assert.That(coco2.ControllerPorts.Ports[1].Id, Is.EqualTo("left"));
            Assert.That(coco2.ControllerPorts.Ports[1].Info.FireButtons, Is.EqualTo(1));
        }

        /// <summary>
        /// The left stick, picked with SEL 2 high through PIA0 CB2, compared with the DAC written
        /// through PIA1 (centred, it falls between DAC 31 and 32); its button clears FF00 bit 1.
        /// </summary>
        [Test]
        public void LeftStick_AndButton_ThroughThePias()
        {
            Coco2Machine machine = new Coco2Machine();
            CocoPias.SelectDataRegisters(machine);
            machine.Bus.WriteMemory(0xFF01, 0x3C); // CA2 = 1: SEL 1, the Y axis
            machine.Bus.WriteMemory(0xFF03, 0x3C); // CB2 = 1: SEL 2, the left joystick
            ControllerPort left = machine.ControllerPorts.Find("left")!;

            left.Set(new ControllerPortState(ControllerDirections.Down, 1, 0, short.MaxValue));
            Assert.That(CocoPias.ComparatorAt(machine, 63), Is.True, "Y full down, 5 V");
            Assert.That(machine.Bus.ReadMemory(0xFF00) & 0x03, Is.EqualTo(0x01), "left button = bit 1");

            left.Set(new ControllerPortState(ControllerDirections.Up, 0, 0, short.MinValue));
            Assert.That(CocoPias.ComparatorAt(machine, 0), Is.False, "Y full up, 0 V");

            left.Set(ControllerPortState.Idle);
            Assert.That(CocoPias.ComparatorAt(machine, 31), Is.True, "centred, 2.5 V above 2.4665 V");
            Assert.That(CocoPias.ComparatorAt(machine, 32), Is.False, "centred, 2.5 V below 2.538 V");
        }

        /// <summary>
        /// A held stick stays held over a reset.
        /// </summary>
        [Test]
        public void Reset_KeepsTheStick()
        {
            Coco1Machine machine = new Coco1Machine();
            machine.ControllerPorts.Find("right")!.Set(new ControllerPortState(ControllerDirections.Right, 0, short.MaxValue, 0));
            machine.Reset();
            Assert.That(machine.Joystick.Microvolts(0, 0), Is.EqualTo(5_000_000));
        }
    }

    /// <summary>
    /// The CoCo 3 mouse (gshell, MultiVue): the host pointer drives the right joystick.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("Coco3")]
    [Category("Joystick")]
    public class Coco3MouseTests
    {
        /// <summary>
        /// Far top left gives 0 V on both axes of the right joystick.
        /// </summary>
        [Test]
        public void MovePointer_FarTopLeft_DrivesRightJoystickToOrigin()
        {
            Coco3Machine machine = new Coco3Machine();
            IPointerInputMachine ptr = machine;
            ptr.MovePointer(-100000, -100000, false, false);
            Assert.That(machine.Joystick.Microvolts(0, 0), Is.EqualTo(0), "X at left edge");
            Assert.That(machine.Joystick.Microvolts(0, 1), Is.EqualTo(0), "Y at top edge");
        }

        /// <summary>
        /// Far bottom right gives 5 V on both axes.
        /// </summary>
        [Test]
        public void MovePointer_FarBottomRight_DrivesRightJoystickToMax()
        {
            Coco3Machine machine = new Coco3Machine();
            IPointerInputMachine ptr = machine;
            ptr.MovePointer(100000, 100000, false, false);
            Assert.That(machine.Joystick.Microvolts(0, 0), Is.EqualTo(5_000_000), "X at right edge");
            Assert.That(machine.Joystick.Microvolts(0, 1), Is.EqualTo(5_000_000), "Y at bottom edge");
        }

        /// <summary>
        /// The left mouse button is the right joystick's button 1.
        /// </summary>
        [Test]
        public void MovePointer_LeftButton_PressesAndReleasesRightButton1()
        {
            Coco3Machine machine = new Coco3Machine();
            IPointerInputMachine ptr = machine;
            ptr.MovePointer(0, 0, true, false);
            Assert.That(machine.Joystick.IsButtonDown(0, 1), Is.True, "left button presses select");
            ptr.MovePointer(0, 0, false, false);
            Assert.That(machine.Joystick.IsButtonDown(0, 1), Is.False, "release clears select");
        }

        /// <summary>
        /// The mouse moves only the right joystick.
        /// </summary>
        [Test]
        public void MovePointer_LeavesLeftJoystickCentred()
        {
            Coco3Machine machine = new Coco3Machine();
            IPointerInputMachine ptr = machine;
            ptr.MovePointer(100000, 100000, true, false);
            Assert.That(machine.Joystick.Microvolts(1, 0), Is.EqualTo(2_500_000));
        }
    }

    /// <summary>
    /// PIA access for the joystick tests.
    /// </summary>
    internal static class CocoPias
    {
        /// <summary>
        /// Points FF00 and FF02 at their data registers (CRA / CRB bit 2), with CA2 and CB2
        /// outputs at 0, and makes PIA1 port A bits 7-2 outputs.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        public static void SelectDataRegisters(MachineBase machine)
        {
            machine.Bus.WriteMemory(0xFF01, 0x34);
            machine.Bus.WriteMemory(0xFF03, 0x34);
            machine.Bus.WriteMemory(0xFF21, 0x00);
            machine.Bus.WriteMemory(0xFF20, 0xFC);
            machine.Bus.WriteMemory(0xFF21, 0x34);
        }

        /// <summary>
        /// Writes the DAC through FF20 and reads the comparator at FF00 bit 7.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="dac">
        /// The DAC value, 0 to 63.
        /// </param>
        /// <returns>
        /// True when the comparator reads 1.
        /// </returns>
        public static bool ComparatorAt(MachineBase machine, int dac)
        {
            machine.Bus.WriteMemory(0xFF20, (byte)(dac << 2));
            return (machine.Bus.ReadMemory(0xFF00) & 0x80) != 0;
        }
    }
}
