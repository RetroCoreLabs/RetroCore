//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.Intelx86;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The time a CPU port access takes on the PC/AT boards' expansion bus: the CS4031 board's
    /// ISA cycle from its registers 05h-07h (CS4031 data sheet, Rev 1.0, May 1993, p.31-32 and
    /// p.69-71), and the IBM AT's fixed wait states (IBM PC AT Technical Reference, March 1984,
    /// p.1-7 and p.1-27).
    /// </summary>
    [TestFixture]
    public class PcAtIoBusTimingTests
    {
        private const uint CodeAt = 0x2000;

        /// <summary>
        /// "Normal ISA timing" (index 06h = 24h, p.32) with the default 0.5 BUSCLK command delay
        /// (05h = 05h, p.31) and BUSCLK = CLK2/6 (07h = 0Ah, the 25 MHz setting, p.32): an 8-bit
        /// cycle is 6 BUSCLKs from BALE to the next BALE ("4 ISA wait states represents 6
        /// BUSCLKs total"). From a start on a BUSCLK fall: 1 BUSCLK to BALE, 0.5 BALE, 0.5
        /// delay, 4.5 command = 6.5 BUSCLKs (19.5 CPU clocks), the next SCLK rise (20), one SCLK
        /// to RDY# and the clock it is sampled on: 22 CPU clocks.
        /// </summary>
        [Test]
        public void Cs4031_NormalIsaTiming_EightBitCycle_Is22Clocks()
        {
            Cs4031Chipset chip = NormalTiming();
            Assert.That(chip.IsaIoAccessClocks(1, sixteenBit: false, startCpuClock: 0), Is.EqualTo(22));
        }

        /// <summary>
        /// A start between BUSCLK falls waits for the next one (A to B, p.69): one CPU clock into
        /// a 3-clock BUSCLK waits 2 clocks more, and ends on the same edges as a start at 3.
        /// </summary>
        [Test]
        public void Cs4031_StartBetweenBusClockEdges_WaitsForTheNextFall()
        {
            Cs4031Chipset chip = NormalTiming();
            Assert.That(chip.IsaIoAccessClocks(1, false, 1), Is.EqualTo(24));
            Assert.That(chip.IsaIoAccessClocks(1, false, 3), Is.EqualTo(22));
            Assert.That(chip.IsaIoAccessClocks(1, false, 2), Is.EqualTo(23));
        }

        /// <summary>
        /// A 16-bit cycle (IOCS16#) takes index 06h bits 5:4: 24h gives 1 wait state, so the
        /// command is 1.5 BUSCLKs: 3.5 BUSCLKs to its end (10.5 clocks), SCLK at 11, RDY# 13.
        /// </summary>
        [Test]
        public void Cs4031_SixteenBitCycle_UsesThe16BitWaitStates()
        {
            Cs4031Chipset chip = NormalTiming();
            Assert.That(chip.IsaIoAccessClocks(1, sixteenBit: true, startCpuClock: 0), Is.EqualTo(13));
        }

        /// <summary>
        /// Two 8-bit cycles of one access (a word to an 8-bit port) are 0.5 BUSCLK apart (H to
        /// I, p.71): 1 + 5.5 + 0.5 + 5.5 = 12.5 BUSCLKs (37.5 clocks), SCLK 38, RDY# 40.
        /// </summary>
        [Test]
        public void Cs4031_WordToAnEightBitPort_IsTwoCyclesHalfABusClockApart()
        {
            Cs4031Chipset chip = NormalTiming();
            Assert.That(chip.IsaIoAccessClocks(2, false, 0), Is.EqualTo(40));
        }

        /// <summary>
        /// The power-on registers: 05h = 05h, 06h = 00h (5 wait states), 07h = 00h (CLK2/20, a
        /// 10-clock BUSCLK): 1 + 0.5 + 0.5 + 5.5 = 7.5 BUSCLKs (75 clocks), RDY# at 77.
        /// </summary>
        [Test]
        public void Cs4031_PowerOnRegisters_TimeTheCycleWithTheirDefaults()
        {
            Cs4031Chipset chip = new Cs4031Chipset(new[] { Cs4031DramDepth.Deep1M });
            Assert.That(chip.IsaIoAccessClocks(1, false, 0), Is.EqualTo(77));
        }

        /// <summary>
        /// Each register moves the cycle by what the data sheet says: a 1.5 BUSCLK command delay
        /// (05h bits 1:0 = 11) adds 1 BUSCLK to the 0.5 default; 2 wait states (06h bits 3:2 =
        /// 11) take 2 BUSCLKs off the 4 of 24h; CLK2/10 (07h = 08h) makes every BUSCLK 5 clocks.
        /// </summary>
        [Test]
        public void Cs4031_EachRegister_MovesTheCycle()
        {
            Cs4031Chipset delay = NormalTiming();
            Write(delay, 0x05, 0x07);
            Assert.That(delay.IsaIoAccessClocks(1, false, 0), Is.EqualTo(25), "1.5 BUSCLK delay: 7.5 BUSCLKs = 22.5, SCLK 23, RDY# 25");

            Cs4031Chipset fast = NormalTiming();
            Write(fast, 0x06, 0x2C);
            Assert.That(fast.IsaIoAccessClocks(1, false, 0), Is.EqualTo(16), "2 wait states: 4.5 BUSCLKs = 13.5, SCLK 14, RDY# 16");

            Cs4031Chipset slowClock = NormalTiming();
            Write(slowClock, 0x07, 0x08);
            Assert.That(slowClock.IsaIoAccessClocks(1, false, 0), Is.EqualTo(35), "CLK2/10: 6.5 BUSCLKs = 32.5, SCLK 33, RDY# 35");
        }

        /// <summary>
        /// The address hold (06h bit 7) delays ready "by an extra clock" without saying which
        /// clock, and a reserved bus clock divider has no bus clock: both fail loudly.
        /// </summary>
        [Test]
        public void Cs4031_AddressHoldAndReservedDivider_FailLoudly()
        {
            Cs4031Chipset hold = NormalTiming();
            Write(hold, 0x06, 0xA4);
            Assert.Throws<NotSupportedException>(() => hold.IsaIoAccessClocks(1, false, 0));

            Cs4031Chipset reserved = NormalTiming();
            Write(reserved, 0x07, 0x03);
            Assert.Throws<InvalidOperationException>(() => reserved.IsaIoAccessClocks(1, false, 0));
        }

        /// <summary>
        /// On the CS4031 board the IDE data port pulls IOCS16# (one 16-bit cycle for a word),
        /// and the chipset's own port 23h is an 8-bit ISA cycle like any other port (p.73).
        /// </summary>
        [Test]
        public void Cs4031Board_IdeDataPortIsSixteenBit_ChipsetPortIsEightBit()
        {
            PcAt486Cs4031Machine machine = new PcAt486Cs4031Machine();
            try
            {
                SetNormalTiming(machine);
                IIoBusTiming timing = machine.Cpu80x86.IoBusTiming!;
                Assert.That(timing, Is.InstanceOf<Cs4031IoBusTiming>());
                Assert.That(timing.IoAccessClocks(0x1F0, 2, 0), Is.EqualTo(13), "one 16-bit cycle");
                Assert.That(timing.IoAccessClocks(0x1F1, 1, 0), Is.EqualTo(22), "the error register is 8-bit");
                Assert.That(timing.IoAccessClocks(0x23, 1, 0), Is.EqualTo(22), "the chipset's own data port");
                Assert.That(timing.IoAccessClocks(0x60, 2, 0), Is.EqualTo(40), "a word to an 8-bit port: two cycles");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The Sound Blaster reset as Windows 95's driver does it (MSSBLST.VXD): OUT 1, two INs of
        /// the same port, XOR AL,AL, OUT 0. With the board's I/O cycles the 1 is held for more
        /// than 2 microseconds at 25 MHz; without them it was 45 clocks, 1.8 microseconds
        /// (BUGS.md, measured 2026-11-18), too short for the DSP's 8051.
        /// </summary>
        [Test]
        public void Cs4031Board_DspResetSequence_HoldsTheResetOver2Microseconds()
        {
            long timed = ResetPulseClocks(withBusTiming: true);
            long untimed = ResetPulseClocks(withBusTiming: false);

            Assert.That(timed, Is.GreaterThan(2 * 25), "more than 2 us at 25 MHz");
            Assert.That(untimed, Is.LessThan(2 * 25), "without the bus time the pulse is short (the fault this fixes)");
            Assert.That(timed - untimed, Is.GreaterThanOrEqualTo(3 * 22), "three 8-bit ISA cycles of at least 22 clocks each");
        }

        /// <summary>
        /// The IBM AT board: an 8-bit cycle is 6 clocks with 4 wait states, a word to an 8-bit
        /// device 12 clocks, a 16-bit I/O cycle 3 clocks (p.1-7, p.1-27); the 80286's own 2-clock
        /// bus cycle is in its instruction count, so the board adds 4, 10 and 1.
        /// </summary>
        [Test]
        public void IbmAtBoard_WaitStatesFromTheTechnicalReference()
        {
            PcAt286Machine machine = new PcAt286Machine();
            try
            {
                IIoBusTiming timing = machine.Cpu80x86.IoBusTiming!;
                Assert.That(timing, Is.InstanceOf<IbmAtIoBusTiming>());
                Assert.That(timing.IoAccessClocks(0x61, 1, 12345), Is.EqualTo(4));
                Assert.That(timing.IoAccessClocks(0x61, 2, 0), Is.EqualTo(10));
                Assert.That(timing.IoAccessClocks(0x1F0, 2, 0), Is.EqualTo(1));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The 386 board and the plain 486 board have no document for their bus timing: their
        /// port accesses add nothing (BUGS.md, "PC/AT 386 and plain 486 boards: I/O bus cycles
        /// take no time").
        /// </summary>
        [Test]
        public void BoardsWithoutADocument_HaveNoIoBusTiming()
        {
            PcAt386Machine m386 = new PcAt386Machine();
            PcAt486Machine m486 = new PcAt486Machine();
            try
            {
                Assert.That(m386.Cpu80x86.IoBusTiming, Is.Null);
                Assert.That(m486.Cpu80x86.IoBusTiming, Is.Null);
            }
            finally
            {
                m386.Dispose();
                m486.Dispose();
            }
        }

        // The CPU clocks from the instruction that writes 1 to port 226h to the one that writes
        // 0: the devices are clocked after each instruction by its count, so this is how long
        // the card sees the reset held.
        private static long ResetPulseClocks(bool withBusTiming)
        {
            PcAt486Cs4031Machine machine = new PcAt486Cs4031Machine();
            try
            {
                SetNormalTiming(machine);
                // Bank 0: 1M deep chips from address 0 (index 12h, p.33), so the code runs from DRAM.
                machine.Bus.WriteIO(0x22, 0x12);
                machine.Bus.WriteIO(0x23, 0x02);
                if (!withBusTiming)
                {
                    machine.Cpu80x86.IoBusTiming = null;
                }
                List<long> writes = new List<long>();
                machine.Bus.AttachIODevice(new LambdaIOHandler(0x226, 0x226,
                    port => 0xFF,
                    (port, value) => writes.Add(machine.Cpu80x86.TotalCycles),
                    "reset port probe"));
                byte[] code = { 0xB0, 0x01, 0xEE, 0xEC, 0xEC, 0x30, 0xC0, 0xEE };
                for (int i = 0; i < code.Length; i++)
                {
                    machine.Bus.WriteMemory(CodeAt + (uint)i, code[i]);
                }
                machine.Cpu80x86.Registers.State.CS = 0x0000;
                machine.Cpu80x86.Registers.State.EIP = CodeAt;
                machine.Cpu80x86.Registers.State.EDX = 0x226;
                for (int i = 0; i < 6; i++)
                {
                    machine.Cpu80x86.ExecuteOne();
                }
                Assert.That(writes.Count, Is.EqualTo(2), "the two writes to the reset port");
                return writes[1] - writes[0];
            }
            finally
            {
                machine.Dispose();
            }
        }

        private static Cs4031Chipset NormalTiming()
        {
            Cs4031Chipset chip = new Cs4031Chipset(new[] { Cs4031DramDepth.Deep1M });
            Write(chip, 0x05, 0x05);
            Write(chip, 0x06, 0x24);
            Write(chip, 0x07, 0x0A);
            return chip;
        }

        private static void SetNormalTiming(PcAt486Cs4031Machine machine)
        {
            machine.Bus.WriteIO(0x22, 0x05);
            machine.Bus.WriteIO(0x23, 0x05);
            machine.Bus.WriteIO(0x22, 0x06);
            machine.Bus.WriteIO(0x23, 0x24);
            machine.Bus.WriteIO(0x22, 0x07);
            machine.Bus.WriteIO(0x23, 0x0A);
        }

        private static void Write(Cs4031Chipset chip, byte index, byte value)
        {
            chip.WritePort(0x22, index);
            chip.WritePort(0x23, value);
        }
    }
}
