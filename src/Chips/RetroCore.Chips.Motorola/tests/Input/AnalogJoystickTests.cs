//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Controllers;
using RetroCore.Chips.Motorola.Input;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.Input
{
    /// <summary>
    /// The CoCo / Dragon analog joystick interface: stick voltages 0 to 5 V, the 6-bit DAC
    /// (N x 0.0715 V + 0.25 V), the multiplexer and the comparator (TRS-80 Color Computer
    /// Technical Reference Manual, 1981, pages 30 and 40).
    /// </summary>
    [TestFixture]
    [Category("Motorola")]
    [Category("Joystick")]
    public class AnalogJoystickTests
    {
        /// <summary>
        /// The DAC follows the book's formula: 0.25 V at 0, 4.7545 V at 63.
        /// </summary>
        [Test]
        public void Dac_FollowsTheFormula()
        {
            Assert.That(AnalogJoystick.DacMicrovolts(0), Is.EqualTo(250_000));
            Assert.That(AnalogJoystick.DacMicrovolts(32), Is.EqualTo(2_538_000));
            Assert.That(AnalogJoystick.DacMicrovolts(63), Is.EqualTo(4_754_500));
        }

        /// <summary>
        /// A stick position becomes a voltage through the shared conversion: full left 0 V, the
        /// centre 2.5 V (rounded down), full right 5 V.
        /// </summary>
        [Test]
        public void Set_TurnsTheStickIntoVoltages()
        {
            AnalogJoystick joy = TwoSockets();
            joy.Set(1, new ControllerPortState(ControllerDirections.None, 0, short.MinValue, short.MaxValue));
            Assert.That(joy.Microvolts(1, 0), Is.EqualTo(0));
            Assert.That(joy.Microvolts(1, 1), Is.EqualTo(5_000_000));
            joy.Set(1, ControllerPortState.Idle);
            Assert.That(joy.Microvolts(1, 0), Is.EqualTo(AnalogInput.Microvolts(0, 0, 5_000_000)));
        }

        /// <summary>
        /// Stepping the DAC up from 0 and stopping where the comparator falls finds the stick: the
        /// first N whose voltage is not below the stick's.
        /// </summary>
        /// <param name="microvolts">
        /// The stick's voltage.
        /// </param>
        /// <param name="expected">
        /// The DAC value the comparator falls at.
        /// </param>
        [TestCase(0L, 0)]
        [TestCase(250_000L, 0)]
        [TestCase(250_001L, 1)]
        [TestCase(2_500_000L, 32)]
        [TestCase(4_754_500L, 63)]
        [TestCase(5_000_000L, 64)]
        public void Comparator_FallsWhereTheDacPassesTheStick(long microvolts, int expected)
        {
            AnalogJoystick joy = TwoSockets();
            joy.SetMicrovolts(0, 0, microvolts);
            Assert.That(Step(joy), Is.EqualTo(expected));
        }

        /// <summary>
        /// SEL 1 picks the axis and SEL 2 the socket.
        /// </summary>
        [Test]
        public void Multiplexer_PicksSocketAndAxis()
        {
            AnalogJoystick joy = TwoSockets();
            joy.SetMicrovolts(0, 0, 1_000_000);
            joy.SetMicrovolts(0, 1, 2_000_000);
            joy.SetMicrovolts(1, 0, 3_000_000);
            joy.SetMicrovolts(1, 1, 4_000_000);
            joy.SelectPort(false); joy.SelectAxis(false);
            Assert.That(Step(joy), Is.EqualTo(11), "socket 0 X, 1.0 V");
            joy.SelectAxis(true);
            Assert.That(Step(joy), Is.EqualTo(25), "socket 0 Y, 2.0 V");
            joy.SelectPort(true); joy.SelectAxis(false);
            Assert.That(Step(joy), Is.EqualTo(39), "socket 1 X, 3.0 V");
            joy.SelectAxis(true);
            Assert.That(Step(joy), Is.EqualTo(53), "socket 1 Y, 4.0 V");
        }

        /// <summary>
        /// The DAC is bits 7-2 of the byte on PIA1 port A.
        /// </summary>
        [Test]
        public void Dac_IsBits7To2OfPortA()
        {
            AnalogJoystick joy = TwoSockets();
            joy.SetDacFromPortA(0xFF);
            Assert.That(joy.DacValue, Is.EqualTo(63));
            joy.SetDacFromPortA(0x83);
            Assert.That(joy.DacValue, Is.EqualTo(32));
        }

        /// <summary>
        /// Each button pulls its own bit low; the keyboard's other bits pass; bit 7 is the
        /// comparator.
        /// </summary>
        [Test]
        public void Overlay_ButtonsPullTheirBitsLow_Bit7IsTheComparator()
        {
            AnalogJoystick joy = TwoSockets();
            joy.SetMicrovolts(0, 0, 0);
            Assert.That(joy.OverlayPortAByte(0xFF), Is.EqualTo(0x7F), "no button, stick below the DAC");

            joy.SetButton(0, 2, true);
            Assert.That(joy.OverlayPortAByte(0xFF), Is.EqualTo(0x7B), "socket 0 button 2 = bit 2");
            joy.SetButton(1, 1, true);
            Assert.That(joy.OverlayPortAByte(0xFF), Is.EqualTo(0x79), "socket 1 button 1 = bit 1");
            Assert.That(joy.OverlayPortAByte(0xF7), Is.EqualTo(0x71), "a key on bit 3 still reads 0");

            joy.SetMicrovolts(0, 0, 5_000_000);
            Assert.That(joy.OverlayPortAByte(0x00) & 0x80, Is.EqualTo(0x80), "stick above the DAC");
        }

        /// <summary>
        /// The buttons of a port state land on the buttons of the socket.
        /// </summary>
        [Test]
        public void Set_TakesEveryButton()
        {
            AnalogJoystick joy = TwoSockets();
            joy.Set(0, new ControllerPortState(ControllerDirections.None, 2, 0, 0));
            Assert.That(joy.IsButtonDown(0, 1), Is.False);
            Assert.That(joy.IsButtonDown(0, 2), Is.True);
        }

        /// <summary>
        /// A reset puts the select lines and the DAC back to 0 and leaves the sticks and the
        /// buttons where they are.
        /// </summary>
        [Test]
        public void Reset_KeepsTheSticks()
        {
            AnalogJoystick joy = TwoSockets();
            joy.SetMicrovolts(1, 1, 4_000_000);
            joy.SetButton(1, 1, true);
            joy.SelectPort(true);
            joy.SetDacFromPortA(0xFC);

            joy.Reset();

            Assert.That(joy.DacValue, Is.EqualTo(0));
            Assert.That(joy.Microvolts(1, 1), Is.EqualTo(4_000_000));
            Assert.That(joy.IsButtonDown(1, 1), Is.True);
            Assert.That(joy.ComparatorHigh, Is.True, "socket 0 X (2.5 V) above 0.25 V");
        }

        // A CoCo 3 style interface: socket 0 buttons on bits 0 and 2, socket 1 on bits 1 and 3.
        private static AnalogJoystick TwoSockets()
        {
            return new AnalogJoystick(AnalogJoystick.SocketPort("a", "A", 2), new byte[] { 0x01, 0x04 },
                                      AnalogJoystick.SocketPort("b", "B", 2), new byte[] { 0x02, 0x08 });
        }

        // Steps the DAC up from 0 (a plain search, not BASIC's own routine) and gives the first
        // value at which the comparator reads 0 (64 when it never does).
        private static int Step(AnalogJoystick joy)
        {
            for (int n = 0; n <= 63; n++)
            {
                joy.SetDacFromPortA((byte)(n << 2));
                if (!joy.ComparatorHigh) return n;
            }
            return 64;
        }
    }
}
