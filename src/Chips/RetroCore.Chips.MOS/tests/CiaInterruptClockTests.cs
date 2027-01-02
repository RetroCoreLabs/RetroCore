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
    /// The clocks of an interrupt on the first 6526. F is the clock in which the flag can first be read; bit 7 and
    /// the pin follow at F+1. Sources: W. Lorenz, A Software Model of the CIA6526, and his icr01 program; the
    /// cia-timer, irqdelay, dd0dtest, imr and cia-icr-test2 programs of the C64 test programs, recorded on real
    /// machines; G. Hug, Transactor, February 1989, page 62 (the timer B fault).
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaInterruptClockTests
    {
        private const DeviceType Part = DeviceType.CIA6526R1;

        // A chip that will show the flag of the source at the clock returned.
        private static CiaTestChip About(byte source, int mask, out long flag)
        {
            CiaTestChip cia = new CiaTestChip(Part);
            cia.Write(Interrupt, 0x80 | mask);
            cia.Prepare(source);
            flag = cia.FireLater(source, 10);
            return cia;
        }

        /// <summary>
        /// Nobody reads: flag at F, bit 7 and pin at F+1.
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        [Test]
        public void NoRead_BitSevenAndPinFollowTheFlag(
            [Values(FromTimerA, FromTimerB, FromAlarm, FromSerial, FromFlagPin)] byte source)
        {
            CiaTestChip cia = About(source, source, out long flag);
            while (cia.Now < flag + 5)
            {
                cia.Run(1);
                int expected = cia.Now < flag ? 0 : cia.Now == flag ? source : 0x80 | source;
                Assert.That(cia.Peek(Interrupt), Is.EqualTo(expected), $"F{cia.Now - flag:+0;-0;+0}");
                Assert.That(cia.LineLow, Is.EqualTo(cia.Now > flag), $"pin, F{cia.Now - flag:+0;-0;+0}");
            }
        }

        /// <summary>
        /// One read in each clock around F, with the mask bit set (icr01, cia-timer, dd0dtest): before F it gives 0 and
        /// the interrupt comes; in F it gives the flag alone and there is no interrupt; after F it gives both and lets the
        /// pin go.
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        /// <param name="offset">
        /// Clocks from F to the read.
        /// </param>
        [Test]
        public void OneRead_AroundTheFlag(
            [Values(FromTimerA, FromTimerB, FromAlarm, FromSerial, FromFlagPin)] byte source, [Range(-3, 4)] int offset)
        {
            CiaTestChip cia = About(source, source, out long flag);
            cia.RunTo(flag + offset);
            Assert.That(cia.LineLow, Is.EqualTo(offset >= 1), "before the read");
            Assert.That(cia.Read(Interrupt), Is.EqualTo(offset < 0 ? 0 : offset == 0 ? source : 0x80 | source), "value read");
            cia.Run(1);
            if (offset < 0)
            {
                while (cia.Now <= flag)
                {
                    Assert.That(cia.LineLow, Is.False, "not yet");
                    cia.Run(1);
                }
                Assert.That(cia.LineLow, Is.True, "F+1");
                cia.Run(20);
                Assert.That(cia.LineLow, Is.True);
                return;
            }
            for (int i = 0; i < 20; i++)
            {
                Assert.That(cia.LineLow, Is.False, "no interrupt after the read");
                cia.Run(1);
            }
            Assert.That(cia.Read(Interrupt), Is.Zero);
        }

        /// <summary>
        /// What the read after the early one gives: the flag and bit 7. On timer B the read in F-1 has wiped the flag that
        /// comes in F, and only bit 7 is left (cia-timer; Transactor). Timer A and FLAG never do that. For the alarm and
        /// the serial port it is not known.
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        /// <param name="offset">
        /// Clocks from F to the first read.
        /// </param>
        /// <param name="late">
        /// Clocks from F to the second read.
        /// </param>
        [Test]
        public void SecondRead_AfterOneBeforeTheFlag(
            [Values(FromTimerA, FromTimerB, FromFlagPin)] byte source, [Values(-3, -2, -1)] int offset, [Values(1, 2, 9)] int late)
        {
            CiaTestChip cia = About(source, source, out long flag);
            cia.RunTo(flag + offset);
            Assert.That(cia.Read(Interrupt), Is.Zero);
            cia.RunTo(flag + late);
            bool wiped = source == FromTimerB && offset == -1;
            Assert.That(cia.Read(Interrupt), Is.EqualTo(wiped ? 0x80 : 0x80 | source));
            cia.Run(1);
            Assert.That(cia.LineLow, Is.False);
            cia.Run(1);
            Assert.That(cia.Read(Interrupt), Is.Zero);
        }

        /// <summary>
        /// A read of an interrupt that has come, and a read in the clock after it. When the first read is later than
        /// F+1 the first chip has everything gone in the clock after it; the later chips show the old bits for that one
        /// clock more (a logic design made from the study of the 8521, compared with real chips; dd0dtest). When the
        /// first read is in F+1, the clock in which bit 7 and the pin come, the read after it has bit 7 once more, and
        /// the pin stays high: test 0D of dd0dtest makes these two reads with INC $DD0D,X, which writes the second
        /// value back and the value plus 1 after it. On a real 6526 the interrupts of timer A go on after that, so the
        /// value had bit 7 set and the mask was left as it was; with 0 the program would have cleared the mask bit.
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        /// <param name="late">
        /// Clocks from F to the first read.
        /// </param>
        [Test]
        public void ReadAgainInTheNextClock_GivesNothing_OrBitSevenRightAfterItCame(
            [Values(FromTimerA, FromTimerB, FromFlagPin)] byte source, [Values(1, 2, 9)] int late)
        {
            CiaTestChip cia = About(source, source, out long flag);
            cia.RunTo(flag + late);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(0x80 | source), "R");
            cia.Run(1);
            Assert.That(cia.LineLow, Is.False, "pin, R+1");
            Assert.That(cia.Read(Interrupt), Is.EqualTo(late == 1 ? 0x80 : 0), "R+1");
            cia.Run(1);
            Assert.That(cia.LineLow, Is.False, "pin, R+2");
            Assert.That(cia.Read(Interrupt), Is.Zero, "R+2");
        }

        /// <summary>
        /// Reads at F and F+1, as INC $DD0D,X makes them (dd0dtest): the flag, then bit 7 alone, then nothing. No
        /// interrupt comes.
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        [Test]
        public void ReadsAtTheFlagAndAfterIt(
            [Values(FromTimerA, FromTimerB, FromAlarm, FromSerial, FromFlagPin)] byte source)
        {
            CiaTestChip cia = About(source, source, out long flag);
            cia.RunTo(flag);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(source), "F");
            cia.Run(1);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(0x80), "F+1");
            cia.Run(1);
            Assert.That(cia.Read(Interrupt), Is.Zero, "F+2");
            cia.Run(20);
            Assert.That(cia.LineChanges, Is.Zero);
        }

        /// <summary>
        /// Without the mask bit a read in F or later gives the flag alone.
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        /// <param name="offset">
        /// Clocks from F to the read.
        /// </param>
        [Test]
        public void MaskedSource_ShowsItsFlagOnly(
            [Values(FromTimerA, FromTimerB, FromAlarm, FromSerial, FromFlagPin)] byte source, [Range(-2, 3)] int offset)
        {
            CiaTestChip cia = About(source, 0x1F & ~source, out long flag);
            cia.RunTo(flag + offset);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(offset < 0 ? 0 : source));
            cia.Run(20);
            Assert.That(cia.LineChanges, Is.Zero);
        }

        /// <summary>
        /// The mask bit set in W, every clock from before the flag to after it. The pin goes low at F+1 at the earliest and
        /// two clocks after the write otherwise (imr).
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        /// <param name="offset">
        /// Clocks from F to the write.
        /// </param>
        [Test]
        public void MaskSet_ThePinFollowsAfterTwoClocks(
            [Values(FromTimerA, FromTimerB, FromAlarm, FromSerial, FromFlagPin)] byte source, [Range(-5, 6)] int offset)
        {
            CiaTestChip cia = About(source, 0, out long flag);
            cia.RunTo(flag + offset);
            cia.Write(Interrupt, 0x80 | source);
            long low = Math.Max(flag + 1, cia.Now + 2);
            while (cia.Now < low + 5)
            {
                cia.Run(1);
                Assert.That(cia.LineLow, Is.EqualTo(cia.Now >= low), $"W+{cia.Now - flag - offset}");
            }
            Assert.That(cia.Read(Interrupt), Is.EqualTo(0x80 | source));
        }

        /// <summary>
        /// The mask bit cleared in W. In the clock of the flag it is too late (cia-icr-test2) and later still more so
        /// (imr); two clocks before the flag it is in time.
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        /// <param name="offset">
        /// Clocks from F to the write.
        /// </param>
        [Test]
        public void MaskCleared_AroundTheFlag(
            [Values(FromTimerA, FromTimerB)] byte source, [Values(-6, -5, -4, -3, -2, 0, 1, 2, 3)] int offset)
        {
            CiaTestChip cia = About(source, source, out long flag);
            cia.RunTo(flag + offset);
            cia.Write(Interrupt, source);
            cia.RunTo(flag + 10);
            bool comes = offset >= 0;
            Assert.That(cia.LineLow, Is.EqualTo(comes));
            if (comes)
            {
                Assert.That(cia.LineChangedAt, Is.EqualTo(flag + 1));
            }
            Assert.That(cia.Read(Interrupt), Is.EqualTo(source | (comes ? 0x80 : 0)));
        }

        /// <summary>
        /// Two mask writes in clocks that follow each other, as INC $DD0D makes them: the second one works in its own
        /// clock already (dd0dtest, test 11). The first write leaves the mask, the second one clears it in the clock of the
        /// flag.
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        [Test]
        public void SecondOfTwoMaskWrites_WorksInItsOwnClock([Values(FromTimerA, FromTimerB)] byte source)
        {
            CiaTestChip cia = About(source, source, out long flag);
            cia.RunTo(flag - 1);
            cia.Write(Interrupt, 0x00);
            cia.Run(1);
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(source));
            cia.Write(Interrupt, source);
            cia.Run(20);
            Assert.That(cia.LineChanges, Is.Zero);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(source));
        }
    }
}
