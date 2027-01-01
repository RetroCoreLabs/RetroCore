//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The clocks of an interrupt on the 8520. Every source is held back one clock: flag, bit 7 and pin all come at
    /// F+1, where F is the clock of the source. Source: the transistor-level study of the 8520R4 by F. Wolf and D.
    /// Müller, section 10. The clock of a timer's source is worked out from its start and not measured.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Cia8520InterruptClockTests
    {
        private const int Latch = 9;

        private static CiaTestChip About(uint timer, int mask, out long source)
        {
            CiaTestChip cia = new CiaTestChip(DeviceType.CIA8520);
            cia.Write(Interrupt, 0x80 | mask);
            cia.SetLatch(timer, Latch);
            cia.Run(Settle);
            cia.Write(ControlOf(timer), 0x19);
            source = cia.Now + 3 + Latch;
            return cia;
        }

        /// <summary>
        /// Flag, bit 7 and pin together at F+1, for a latch of 1 to 40.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="lets">
        /// The mask lets the source through.
        /// </param>
        [Test]
        public void FlagBitSevenAndPin_ComeOneClockAfterTheSource([Values(TimerA, TimerB)] uint timer, [Values] bool lets)
        {
            CiaTestChip cia = About(timer, lets ? 0x1F : 0, out long source);
            while (cia.Now < source + 5)
            {
                cia.Run(1);
                bool come = cia.Now > source;
                Assert.That(cia.LineLow, Is.EqualTo(come && lets), $"pin, F{cia.Now - source:+0;-0;+0}");
                Assert.That(cia.Peek(Interrupt), Is.EqualTo(come ? FlagOf(timer) | (lets ? 0x80 : 0) : 0), $"F{cia.Now - source:+0;-0;+0}");
            }
        }

        /// <summary>
        /// Every source, whatever its own clock is: in the first clock in which the flag can be read, bit 7 is there with it
        /// and the pin is low (study, section 10).
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        [Test]
        public void EverySource_ComesWithBitSevenAndThePin(
            [Values(FromTimerA, FromTimerB, FromAlarm, FromSerial, FromFlagPin)] byte source)
        {
            CiaTestChip cia = new CiaTestChip(DeviceType.CIA8520);
            cia.Write(Interrupt, 0x80 | source);
            cia.Prepare(source);
            cia.Fire(source);
            int waited = 0;
            while (cia.Peek(Interrupt) == 0)
            {
                Assert.That(cia.LineLow, Is.False, "the pin before the flag");
                Assert.That(waited++, Is.LessThan(30), "the source never came");
                cia.Run(1);
            }
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(0x80 | source));
            Assert.That(cia.LineLow, Is.True);
        }

        /// <summary>
        /// A read in the clock of the source sees nothing, one at F+1 or later sees flag and bit 7.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="offset">
        /// Clocks from F to the read.
        /// </param>
        [Test]
        public void OneRead_AroundTheSource([Values(TimerA, TimerB)] uint timer, [Values(-2, -1, 0, 1, 2, 3)] int offset)
        {
            CiaTestChip cia = About(timer, 0x1F, out long source);
            cia.RunTo(source + offset);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(offset < 1 ? 0 : 0x80 | FlagOf(timer)));
        }

        /// <summary>
        /// The FLAG pin: the source is there in the clock after the edge, the flag one clock later.
        /// </summary>
        [Test]
        public void FlagPin_ShowsTwoClocksAfterTheEdge()
        {
            CiaTestChip cia = new CiaTestChip(DeviceType.CIA8520);
            cia.Write(Interrupt, 0x90);
            cia.Chip.SetFlagInput(true);
            cia.Run(Settle);
            cia.Chip.SetFlagInput(false);
            cia.Run(1);
            Assert.That(cia.Peek(Interrupt), Is.Zero, "clock after the edge");
            cia.Run(1);
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(0x90), "one clock later");
            Assert.That(cia.LineLow, Is.True);
        }
    }
}
