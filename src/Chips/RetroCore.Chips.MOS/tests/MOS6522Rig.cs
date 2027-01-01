//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// What the table tests of the 6522 share: register numbers, flag bits, and the way clocks are
    /// counted.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Clocks. The access that starts something happens in clock 0. After <c>n</c> calls of
    /// <see cref="MOS6522VIA.Tick"/> the chip is in clock <c>n</c>: a look at a register then gives
    /// what a processor read in clock <c>n</c> gets, and an access then is an access in clock
    /// <c>n</c>. A write acts at the start of the clock after it, so nothing is looked at before one
    /// clock has gone by.
    /// </para>
    /// <para>Marks in the comments of the tests, each followed by a section, figure or page:</para>
    ///  - [R] Rockwell R6522 data sheet.
    ///  - [M] MOS Technology MCS6522 preliminary data sheet, November 1977.
    ///  - [S] Synertek application note AN5, SY6522 Versatile Interface Adapter, March 1982.
    ///  - [W] WDC W65C22 data sheet.
    ///  - [D] MOS 6522 dissection (NMOS), 6502.org forum topic 7241; numbered part.
    ///  - [T] measured on real chips; the test program is named.
    /// </remarks>
    internal static class ViaRig
    {
        /// <summary>
        /// Register 0: port B.
        /// </summary>
        public const uint PortB = 0;

        /// <summary>
        /// Register 1: port A with handshake.
        /// </summary>
        public const uint PortA = 1;

        /// <summary>
        /// Register 2: direction of port B, 1 = output.
        /// </summary>
        public const uint DirectionB = 2;

        /// <summary>
        /// Register 3: direction of port A, 1 = output.
        /// </summary>
        public const uint DirectionA = 3;

        /// <summary>
        /// Register 4: timer 1, read low counter, write low latch.
        /// </summary>
        public const uint Timer1Low = 4;

        /// <summary>
        /// Register 5: timer 1 high counter; a write starts the timer.
        /// </summary>
        public const uint Timer1High = 5;

        /// <summary>
        /// Register 6: timer 1 low latch.
        /// </summary>
        public const uint Timer1LatchLow = 6;

        /// <summary>
        /// Register 7: timer 1 high latch.
        /// </summary>
        public const uint Timer1LatchHigh = 7;

        /// <summary>
        /// Register 8: timer 2, read low counter, write low latch.
        /// </summary>
        public const uint Timer2Low = 8;

        /// <summary>
        /// Register 9: timer 2 high counter; a write starts the timer.
        /// </summary>
        public const uint Timer2High = 9;

        /// <summary>
        /// Register 10: shift register.
        /// </summary>
        public const uint Shift = 10;

        /// <summary>
        /// Register 11: auxiliary control.
        /// </summary>
        public const uint Auxiliary = 11;

        /// <summary>
        /// Register 12: peripheral control.
        /// </summary>
        public const uint Peripheral = 12;

        /// <summary>
        /// Register 13: interrupt flags.
        /// </summary>
        public const uint Flags = 13;

        /// <summary>
        /// Register 14: interrupt enables.
        /// </summary>
        public const uint Enables = 14;

        /// <summary>
        /// Register 15: port A without handshake.
        /// </summary>
        public const uint PortAPlain = 15;

        /// <summary>
        /// Flag of CA2.
        /// </summary>
        public const int FlagCa2 = 0x01;

        /// <summary>
        /// Flag of CA1.
        /// </summary>
        public const int FlagCa1 = 0x02;

        /// <summary>
        /// Flag of the shift register.
        /// </summary>
        public const int FlagShift = 0x04;

        /// <summary>
        /// Flag of CB2.
        /// </summary>
        public const int FlagCb2 = 0x08;

        /// <summary>
        /// Flag of CB1.
        /// </summary>
        public const int FlagCb1 = 0x10;

        /// <summary>
        /// Flag of timer 2.
        /// </summary>
        public const int FlagTimer2 = 0x20;

        /// <summary>
        /// Flag of timer 1.
        /// </summary>
        public const int FlagTimer1 = 0x40;

        /// <summary>
        /// A new chip after a reset, at address 0.
        /// </summary>
        /// <returns>
        /// The chip.
        /// </returns>
        public static MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-table-test");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            return via;
        }

        /// <summary>
        /// Lets clocks go by.
        /// </summary>
        /// <param name="via">
        /// The chip.
        /// </param>
        /// <param name="clocks">
        /// How many.
        /// </param>
        public static void Run(MOS6522VIA via, int clocks)
        {
            for (int i = 0; i < clocks; i++)
            {
                via.Tick();
            }
        }

        /// <summary>
        /// One write and the clock after it: a processor does at most one access in a clock.
        /// </summary>
        /// <param name="via">
        /// The chip.
        /// </param>
        /// <param name="register">
        /// Register number.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public static void Put(MOS6522VIA via, uint register, int value)
        {
            via.WriteByte(register, (byte)value);
            via.Tick();
        }

        /// <summary>
        /// One read and the clock after it.
        /// </summary>
        /// <param name="via">
        /// The chip.
        /// </param>
        /// <param name="register">
        /// Register number.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public static int Get(MOS6522VIA via, uint register)
        {
            int value = via.ReadByte(register);
            via.Tick();
            return value;
        }

        /// <summary>
        /// Bits 6-0 of the flag register, looked at without side effects.
        /// </summary>
        /// <param name="via">
        /// The chip.
        /// </param>
        /// <returns>
        /// The flags.
        /// </returns>
        public static int FlagsOf(MOS6522VIA via)
        {
            return via.PeekByte(Flags) & 0x7F;
        }

        /// <summary>
        /// One flag, looked at without side effects.
        /// </summary>
        /// <param name="via">
        /// The chip.
        /// </param>
        /// <param name="flag">
        /// The bit.
        /// </param>
        /// <returns>
        /// 1 when the flag is set, else 0.
        /// </returns>
        public static int Flag(MOS6522VIA via, int flag)
        {
            return (via.PeekByte(Flags) & flag) != 0 ? 1 : 0;
        }

        /// <summary>
        /// Both counter bytes of timer 1, looked at without side effects.
        /// </summary>
        /// <param name="via">
        /// The chip.
        /// </param>
        /// <returns>
        /// The counter.
        /// </returns>
        public static int Counter1(MOS6522VIA via)
        {
            return (via.PeekByte(Timer1High) << 8) | via.PeekByte(Timer1Low);
        }

        /// <summary>
        /// Both counter bytes of timer 2, looked at without side effects.
        /// </summary>
        /// <param name="via">
        /// The chip.
        /// </param>
        /// <returns>
        /// The counter.
        /// </returns>
        public static int Counter2(MOS6522VIA via)
        {
            return (via.PeekByte(Timer2High) << 8) | via.PeekByte(Timer2Low);
        }

        /// <summary>
        /// Starts timer 1. The write of the high byte is clock 0; that clock has not ended yet.
        /// </summary>
        /// <param name="via">
        /// The chip.
        /// </param>
        /// <param name="value">
        /// What it counts down from.
        /// </param>
        public static void StartTimer1(MOS6522VIA via, int value)
        {
            Put(via, Timer1LatchLow, value & 0xFF);
            via.WriteByte(Timer1High, (byte)(value >> 8));
        }

        /// <summary>
        /// Starts timer 2. The write of the high byte is clock 0; that clock has not ended yet.
        /// </summary>
        /// <param name="via">
        /// The chip.
        /// </param>
        /// <param name="value">
        /// What it counts down from.
        /// </param>
        public static void StartTimer2(MOS6522VIA via, int value)
        {
            Put(via, Timer2Low, value & 0xFF);
            via.WriteByte(Timer2High, (byte)(value >> 8));
        }

        /// <summary>
        /// A byte turned round to the left.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <param name="places">
        /// How many places, 0 or more.
        /// </param>
        /// <returns>
        /// The turned byte.
        /// </returns>
        public static int Turned(int value, int places)
        {
            int by = places & 7;
            return ((value << by) | (value >> (8 - by))) & 0xFF;
        }

        /// <summary>
        /// A register that has taken in some bits of a byte, highest bit first.
        /// </summary>
        /// <param name="before">
        /// What it held before.
        /// </param>
        /// <param name="data">
        /// The byte that comes in.
        /// </param>
        /// <param name="bits">
        /// How many bits have come, 0 to 8.
        /// </param>
        /// <returns>
        /// The register.
        /// </returns>
        public static int TakenIn(int before, int data, int bits)
        {
            return ((before << bits) | (data >> (8 - bits))) & 0xFF;
        }

        /// <summary>
        /// The course of timer 1 as section "Timer 1" of the data sheets draws it: the value for one
        /// clock each down to 0, then $FFFF, then the latch.
        /// </summary>
        /// <param name="first">
        /// What was loaded in clock 0.
        /// </param>
        /// <param name="latch">
        /// The latch until it is changed.
        /// </param>
        /// <param name="changedIn">
        /// Clock in which a new latch value is written. A reload takes it when it was written up to
        /// and including the clock that shows $FFFF.
        /// </param>
        /// <param name="newLatch">
        /// The latch after that.
        /// </param>
        /// <param name="counter">
        /// Gets the counter for each clock from 1 on.
        /// </param>
        /// <param name="timeOut">
        /// Gets true for the clocks in which the counter shows $FFFF after 0.
        /// </param>
        public static void Timer1Course(int first, int latch, int changedIn, int newLatch, int[] counter, bool[] timeOut)
        {
            int value = first;
            int clock = 1;
            counter[0] = 0;
            timeOut[0] = false;
            while (clock < counter.Length)
            {
                for (int count = value; count >= 0 && clock < counter.Length; count--)
                {
                    counter[clock] = count;
                    timeOut[clock] = false;
                    clock++;
                }

                if (clock < counter.Length)
                {
                    counter[clock] = 0xFFFF;
                    timeOut[clock] = true;
                    value = clock >= changedIn ? newLatch : latch;
                    clock++;
                }
            }
        }
    }

    /// <summary>
    /// Counts the comparisons of a loop and keeps the first ones that went wrong, so that a loop over
    /// a whole table is one test and still says where it failed.
    /// </summary>
    internal sealed class Comparison
    {
        private const int Shown = 6;
        private string _text = string.Empty;
        private int _wrong;
        private int _checked;

        /// <summary>
        /// Compares two numbers.
        /// </summary>
        /// <param name="what">
        /// What they are; {0} to {3} stand for the numbers that follow.
        /// </param>
        /// <param name="expected">
        /// The number from the document.
        /// </param>
        /// <param name="actual">
        /// The number the chip gave.
        /// </param>
        /// <param name="a">
        /// First number of the text.
        /// </param>
        /// <param name="b">
        /// Second number of the text.
        /// </param>
        /// <param name="c">
        /// Third number of the text.
        /// </param>
        /// <param name="d">
        /// Fourth number of the text.
        /// </param>
        public void Same(string what, int expected, int actual, int a = 0, int b = 0, int c = 0, int d = 0)
        {
            _checked++;
            if (expected == actual)
            {
                return;
            }

            _wrong++;
            if (_wrong <= Shown)
            {
                _text += "\n  " + string.Format(System.Globalization.CultureInfo.InvariantCulture, what, a, b, c, d)
                    + ": expected $" + expected.ToString("X2") + ", was $" + actual.ToString("X2");
            }
        }

        /// <summary>
        /// Fails the test when a comparison went wrong, or when too few were made.
        /// </summary>
        /// <param name="atLeast">
        /// How many comparisons the loop must have made.
        /// </param>
        public void AssertAllSame(int atLeast = 1)
        {
            Assert.That(_wrong, Is.Zero, _wrong + " of " + _checked + " comparisons:" + _text);
            Assert.That(_checked, Is.GreaterThanOrEqualTo(atLeast), "comparisons made");
        }
    }
}
