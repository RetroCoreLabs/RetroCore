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
    /// The table of the 16 registers of the 6522, row by row, and what a reset changes and leaves.
    /// </summary>
    /// <remarks>
    /// Sources: [R] Figures 5 to 17, 20, 29 and 30, and Reset; [M] p.3, p.4; [W] 3.9 and Table 2-7;
    /// [T: via_t1irqack, defaults]. The marks are explained at <see cref="ViaRig"/>.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522RegisterTableTests
    {
        private const int AllFlags = 0x7F;

        /// <summary>
        /// A chip with all seven flags set, each by its own cause: edges on the four lines, both timers
        /// run out, a byte shifted. Nothing is under way any more that could set one again soon.
        /// </summary>
        private static MOS6522VIA NewChipWithAllFlags()
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Auxiliary, 0x18);
            ViaRig.Put(via, ViaRig.Shift, 0x5A);
            ViaRig.StartTimer1(via, 3);
            via.Tick();
            ViaRig.StartTimer2(via, 3);
            ViaRig.Run(via, 60);
            via.SetCa1(true);
            via.SetCa2Input(true);
            via.SetCb1(true);
            via.SetCb2Input(true);
            ViaRig.Run(via, 3);
            via.SetCa1(false);
            via.SetCa2Input(false);
            via.SetCb1(false);
            via.SetCb2Input(false);
            ViaRig.Run(via, 3);
            return via;
        }

        /// <summary>
        /// Every register read and written with all seven flags set: exactly the flags of the table are
        /// cleared. Register 0: CB1, CB2. Register 1: CA1, CA2. Register 4 read, 5 and 7 written: timer
        /// 1. Register 8 read, 9 written: timer 2. Register 10: shift register. Register 13 written:
        /// the ones. Nothing else clears any. [R] Figure 29 and the figure of each register; register
        /// 7: [M] p.6 and p.13, [W] Table 2-7, [T: via_t1irqack, on chips of MOS and Synertek].
        /// </summary>
        /// <param name="register">
        /// The register.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        [Test]
        public void Access_ClearsExactlyTheFlagsOfTheTable([Range(0, 15)] int register, [Values] bool isWrite)
        {
            int cleared = 0;
            switch (register)
            {
                case 0:
                    cleared = ViaRig.FlagCb1 | ViaRig.FlagCb2;
                    break;
                case 1:
                    cleared = ViaRig.FlagCa1 | ViaRig.FlagCa2;
                    break;
                case 4:
                    cleared = isWrite ? 0 : ViaRig.FlagTimer1;
                    break;
                case 5:
                case 7:
                    cleared = isWrite ? ViaRig.FlagTimer1 : 0;
                    break;
                case 8:
                    cleared = isWrite ? 0 : ViaRig.FlagTimer2;
                    break;
                case 9:
                    cleared = isWrite ? ViaRig.FlagTimer2 : 0;
                    break;
                case 10:
                    cleared = ViaRig.FlagShift;
                    break;
                case 13:
                    cleared = isWrite ? 0x2A : 0;
                    break;
            }

            MOS6522VIA via = NewChipWithAllFlags();
            Assert.That(ViaRig.FlagsOf(via), Is.EqualTo(AllFlags), "all seven flags set, each by its own cause");

            if (isWrite)
            {
                // Register 11 keeps its value: another shift mode is a test of its own.
                ViaRig.Put(via, (uint)register, register == 11 ? 0x18 : register == 13 ? 0xAA : register == 12 ? 0x00 : 0x40);
            }
            else
            {
                ViaRig.Get(via, (uint)register);
            }

            Assert.That(ViaRig.FlagsOf(via), Is.EqualTo(AllFlags & ~cleared));
        }

        /// <summary>
        /// The registers that read back what was written, every value: directions, the latches of timer
        /// 1 (register 4 writes the low one), auxiliary and peripheral control. [R] Figures 7, 8, 11 to
        /// 14.
        /// </summary>
        /// <param name="written">
        /// Register written.
        /// </param>
        /// <param name="read">
        /// Register read.
        /// </param>
        [TestCase(2u, 2u)]
        [TestCase(3u, 3u)]
        [TestCase(4u, 6u)]
        [TestCase(6u, 6u)]
        [TestCase(5u, 7u)]
        [TestCase(7u, 7u)]
        [TestCase(11u, 11u)]
        [TestCase(12u, 12u)]
        public void ReadsBackEveryValue(uint written, uint read)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = ViaRig.NewChip();
            for (int value = 0; value < 256; value++)
            {
                ViaRig.Put(via, written, value);
                all.Same("value {0}, look", value, via.PeekByte(read), value);
                all.Same("value {0}, read", value, ViaRig.Get(via, read), value);
                all.Same("value {0}, read again", value, ViaRig.Get(via, read), value);
            }

            all.AssertAllSame(256 * 3);
        }

        /// <summary>
        /// A write of one register shows in no other register that holds a written value. Section 2 of
        /// the description: each row sets only its own; register 5 sets the high latch, register 4 the
        /// low one, register 15 the output of register 1.
        /// </summary>
        [Test]
        public void EachWrite_ReachesOnlyItsOwnRegister()
        {
            Comparison all = new Comparison();
            for (uint written = 0; written < 16; written++)
            {
                MOS6522VIA via = ViaRig.NewChip();
                int[] expected = new int[16];
                expected[ViaRig.Timer1LatchLow] = 0x11;
                expected[ViaRig.Timer1LatchHigh] = 0x22;
                ViaRig.Put(via, ViaRig.Timer1LatchLow, 0x11);
                ViaRig.Put(via, ViaRig.Timer1LatchHigh, 0x22);
                expected[ViaRig.Enables] = 0x80;
                int value = written == ViaRig.Enables ? 0xC3 : 0x43;
                ViaRig.Put(via, written, value);
                switch (written)
                {
                    case ViaRig.Timer1Low:
                        expected[ViaRig.Timer1LatchLow] = value;
                        break;
                    case ViaRig.Timer1High:
                        expected[ViaRig.Timer1LatchHigh] = value;
                        break;
                    case ViaRig.PortB:
                    case ViaRig.PortA:
                    case ViaRig.PortAPlain:
                    case ViaRig.Flags:
                        break;
                    default:
                        expected[written] = value;
                        break;
                }

                uint[] kept = { ViaRig.DirectionB, ViaRig.DirectionA, ViaRig.Timer1LatchLow, ViaRig.Timer1LatchHigh, ViaRig.Auxiliary, ViaRig.Peripheral, ViaRig.Enables };
                for (int i = 0; i < kept.Length; i++)
                {
                    all.Same("write of register {0}, register {1}", expected[kept[i]], via.PeekByte(kept[i]), (int)written, (int)kept[i]);
                }

                all.Same("write of register {0}, output B", written == ViaRig.PortB ? value : 0, via.PortBOutputRegister, (int)written);
                all.Same("write of register {0}, output A", written == ViaRig.PortA || written == ViaRig.PortAPlain ? value : 0, via.PortAOutputRegister, (int)written);
                all.Same("write of register {0}, direction B", written == ViaRig.DirectionB ? value : 0, via.PortBDirection, (int)written);
                all.Same("write of register {0}, direction A", written == ViaRig.DirectionA ? value : 0, via.PortADirection, (int)written);
            }

            all.AssertAllSame(16 * 11);
        }

        /// <summary>
        /// Reading any register twice in a row gives the same byte twice when nothing counts: a read
        /// changes no stored value. [R] Figures 5 to 14.
        /// </summary>
        [Test]
        public void Reads_ChangeNoStoredValue()
        {
            Comparison all = new Comparison();
            for (int number = 0; number < 64; number++)
            {
                MOS6522VIA via = ViaRig.NewChip();
                int seed = (number * 41) + 7;
                uint[] kept = { 0, 1, 2, 3, 6, 7, 11, 12, 14, 15 };
                int[] value = new int[16];
                ViaRig.Put(via, ViaRig.DirectionB, 0xFF);
                for (int i = 0; i < kept.Length; i++)
                {
                    seed = (seed * 73) + 11;
                    value[kept[i]] = (seed >> 3) & (kept[i] == 11 ? 0x40 : kept[i] == 12 ? 0x11 : 0xFF);
                    if (kept[i] == 2)
                    {
                        value[2] = 0xFF; // so that register 0 reads its own output bits
                    }

                    if (kept[i] == 14)
                    {
                        value[14] |= 0x80;
                    }

                    ViaRig.Put(via, kept[i], value[kept[i]]);
                }

                via.SetPortAInput(0xFF);
                value[1] = value[15] | (~value[3] & 0xFF); // output bits, and input pins that are high
                value[15] = value[1];
                for (uint first = 0; first < 16; first++)
                {
                    ViaRig.Get(via, first);
                    for (int i = 0; i < kept.Length; i++)
                    {
                        all.Same("set {0}, register {1} after a read of register {2}", value[kept[i]], ViaRig.Get(via, kept[i]), number, (int)kept[i], (int)first);
                    }
                }
            }

            all.AssertAllSame(64 * 160);
        }

        /// <summary>
        /// The low four address bits choose the register, wherever the chip is in memory: every
        /// register written and read at another base address and in a mirror. Section 11.2 of the
        /// description.
        /// </summary>
        [Test]
        public void LowFourAddressBits_ChooseTheRegister([Values(0x0000u, 0x1800u, 0xFE40u, 0xC400u)] uint start)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = new MOS6522VIA("via-address-test");
            via.SetAddressRange(start, start + 0x3F);
            via.Reset();
            for (uint mirror = 0; mirror < 4; mirror++)
            {
                uint[] kept = { 2, 3, 6, 7, 11, 12 };
                for (int i = 0; i < kept.Length; i++)
                {
                    via.WriteByte(start + (mirror * 16) + kept[i], (byte)(0x40 + (16 * mirror) + kept[i]));
                    via.Tick();
                }

                for (int i = 0; i < kept.Length; i++)
                {
                    int expected = (int)(0x40 + (16 * mirror) + kept[i]);
                    all.Same("mirror {0}, register {1}", expected, via.ReadByte(start + ((mirror ^ 1) * 16) + kept[i]), (int)mirror, (int)kept[i]);
                    all.Same("mirror {0}, register {1}, look", expected, via.PeekByte(start + ((mirror ^ 2) * 16) + kept[i]), (int)mirror, (int)kept[i]);
                }
            }

            all.AssertAllSame(48);
        }

        // ---- Reset -------------------------------------------------------------------------

        /// <summary>
        /// After a reset registers 0 to 3 and 11 to 14 are 0, register 14 then reads $80, whatever was
        /// in them. [R] Reset, [M] p.3, [W] 3.9.
        /// </summary>
        /// <param name="value">
        /// What was written before.
        /// </param>
        [Test]
        public void Reset_ClearsTheControlRegisters([Values(0xFF, 0xA5, 0x5A)] int value)
        {
            MOS6522VIA via = NewChipWithAllFlags();
            uint[] written = { 0, 1, 2, 3, 11, 12 };
            for (int i = 0; i < written.Length; i++)
            {
                ViaRig.Put(via, written[i], value);
            }

            ViaRig.Put(via, ViaRig.Enables, 0xFF);

            via.Reset();
            via.Tick();

            Assert.That(via.PortBOutputRegister, Is.Zero, "output register B");
            Assert.That(via.PortAOutputRegister, Is.Zero, "output register A");
            Assert.That(via.PeekByte(ViaRig.DirectionB), Is.Zero, "direction B");
            Assert.That(via.PeekByte(ViaRig.DirectionA), Is.Zero, "direction A");
            Assert.That(via.PeekByte(ViaRig.Auxiliary), Is.Zero, "register 11");
            Assert.That(via.PeekByte(ViaRig.Peripheral), Is.Zero, "register 12");
            Assert.That(via.PeekByte(ViaRig.Flags), Is.Zero, "register 13");
            Assert.That(via.PeekByte(ViaRig.Enables), Is.EqualTo((byte)0x80), "register 14");
        }

        /// <summary>
        /// A chip that was made and not reset is in the same state. Section 11.1 of the description.
        /// </summary>
        [Test]
        public void NewChip_IsInItsResetState()
        {
            MOS6522VIA via = new MOS6522VIA();
            via.SetAddressRange(0, 15);
            uint[] zero = { 2, 3, 11, 12, 13 };
            for (int i = 0; i < zero.Length; i++)
            {
                Assert.That(via.PeekByte(zero[i]), Is.Zero, "register " + zero[i]);
            }

            Assert.That(via.PeekByte(ViaRig.Enables), Is.EqualTo((byte)0x80));
            Assert.That(via.InterruptAck(0), Is.False, "interrupt output");
        }

        /// <summary>
        /// The counters go on counting through a reset, both latches of timer 1 and the byte in the
        /// shift register stay; the low latch of timer 2 is seen in the next load. A reset in each
        /// clock of a turn. [R] Reset, [M] p.3, [W] 3.9, [T: defaults].
        /// </summary>
        [Test]
        public void Reset_LeavesTimersAndShiftRegister()
        {
            Comparison all = new Comparison();
            for (int resetIn = 2; resetIn < 40; resetIn++)
            {
                MOS6522VIA via = ViaRig.NewChip();
                ViaRig.Put(via, ViaRig.Shift, 0xC9);
                ViaRig.StartTimer2(via, 0x1234);
                via.Tick();
                ViaRig.StartTimer1(via, 0x0567);
                ViaRig.Run(via, resetIn);
                int counter1 = ViaRig.Counter1(via);
                int counter2 = ViaRig.Counter2(via);
                via.Reset();
                all.Same("reset in clock {0}, latch low", 0x67, via.PeekByte(ViaRig.Timer1LatchLow), resetIn);
                all.Same("reset in clock {0}, latch high", 0x05, via.PeekByte(ViaRig.Timer1LatchHigh), resetIn);
                all.Same("reset in clock {0}, shift register", 0xC9, via.PeekByte(ViaRig.Shift), resetIn);
                for (int clock = 1; clock < 10; clock++)
                {
                    via.Tick();
                    all.Same("reset in clock {0}, timer 1 {1} clocks later", counter1 - clock, ViaRig.Counter1(via), resetIn, clock);
                    all.Same("reset in clock {0}, timer 2 {1} clocks later", counter2 - clock, ViaRig.Counter2(via), resetIn, clock);
                }

                ViaRig.Put(via, ViaRig.Timer2High, 0x01);
                all.Same("reset in clock {0}, low latch of timer 2", 0x0134, ViaRig.Counter2(via), resetIn);
            }

            all.AssertAllSame(38 * 22);
        }

        /// <summary>
        /// A time-out that was awaited gives no flag after a reset, in either timer and either mode of
        /// timer 1, until the high counter byte is written again. [R] Reset ("timers disabled").
        /// </summary>
        /// <param name="mode">
        /// Register 11 before the reset, and set again after it.
        /// </param>
        [Test]
        public void Reset_TheAwaitedTimeOutGivesNoFlag([Values(0x00, 0x40)] int mode)
        {
            Comparison all = new Comparison();
            for (int resetIn = 1; resetIn < 12; resetIn++)
            {
                MOS6522VIA via = ViaRig.NewChip();
                ViaRig.Put(via, ViaRig.Auxiliary, mode);
                ViaRig.StartTimer2(via, 14);
                via.Tick();
                ViaRig.StartTimer1(via, 12);
                ViaRig.Run(via, resetIn);
                via.Reset();
                ViaRig.Put(via, ViaRig.Auxiliary, mode);
                for (int clock = 1; clock < 80; clock++)
                {
                    via.Tick();
                    all.Same("reset in clock {0}, flags {1} clocks later", 0, ViaRig.FlagsOf(via), resetIn, clock);
                }

                ViaRig.Put(via, ViaRig.Timer1High, 0);
                ViaRig.Put(via, ViaRig.Timer2High, 0);
                ViaRig.Run(via, 20);
                all.Same("reset in clock {0}, flags after a new start", ViaRig.FlagTimer1 | ViaRig.FlagTimer2, ViaRig.FlagsOf(via), resetIn);
            }

            all.AssertAllSame(11 * 80);
        }

        /// <summary>
        /// A transfer of the shift register stops at a reset, because the mode is 0, and gives no flag.
        /// [R] Reset.
        /// </summary>
        [Test]
        public void Reset_StopsATransfer([Values(1, 2, 4, 5, 6)] int shiftMode)
        {
            Comparison all = new Comparison();
            for (int resetIn = 2; resetIn < 16; resetIn += 2)
            {
                MOS6522VIA via = ViaRig.NewChip();
                ViaRig.Put(via, ViaRig.Auxiliary, shiftMode << 2);
                ViaRig.StartTimer2(via, 0xFF00);
                via.Tick();
                via.WriteByte(ViaRig.Shift, 0xA6);
                ViaRig.Run(via, resetIn);
                via.Reset();
                via.Tick();
                int left = via.PeekByte(ViaRig.Shift);
                for (int clock = 1; clock < 60; clock++)
                {
                    via.Tick();
                    all.Same("reset in clock {0}, register {1} clocks later", left, via.PeekByte(ViaRig.Shift), resetIn, clock);
                    all.Same("reset in clock {0}, flag {1} clocks later", 0, ViaRig.Flag(via, ViaRig.FlagShift), resetIn, clock);
                }
            }

            all.AssertAllSame(7 * 118);
        }

        /// <summary>
        /// The interrupt output is released by a reset, at once. [R] Reset; [D 2e].
        /// </summary>
        [Test]
        public void Reset_ReleasesTheInterruptOutput()
        {
            MOS6522VIA via = NewChipWithAllFlags();
            bool level = false;
            via.OnInterruptChanged += isActive => level = isActive;
            ViaRig.Put(via, ViaRig.Enables, 0xFF);
            Assert.That(level, Is.True, "active before");

            via.Reset();

            Assert.That(level, Is.False, "the notice");
            Assert.That(via.InterruptAck(0), Is.False, "asked");
        }

        /// <summary>
        /// After a reset the active edge of all four lines is the falling one, and CA2 and CB2 are
        /// inputs again. Follows from register 12 = 0, [R] Reset and Figure 11.
        /// </summary>
        [Test]
        public void Reset_MakesTheFallingEdgeActive()
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Peripheral, 0xDD);
            via.Reset();
            ViaRig.Run(via, 2);
            via.SetCa1(true);
            via.SetCa2Input(true);
            via.SetCb1(true);
            via.SetCb2Input(true);
            via.Tick();
            Assert.That(ViaRig.FlagsOf(via), Is.Zero, "the rising edge is not the active one");

            via.SetCa1(false);
            via.SetCa2Input(false);
            via.SetCb1(false);
            via.SetCb2Input(false);
            via.Tick();

            Assert.That(ViaRig.FlagsOf(via), Is.EqualTo(ViaRig.FlagCa1 | ViaRig.FlagCa2 | ViaRig.FlagCb1 | ViaRig.FlagCb2));
        }
    }
}
