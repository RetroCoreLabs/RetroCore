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
    /// The clocks of an interrupt on the 6526A and the 8521. F is the clock of the source; flag, bit 7 and pin all come
    /// in it. Sources: the transistor-level study of the 8521 by F. Wolf and D. Müller, sections 10a and 10b; the
    /// irqdelay, cia-timer, dd0dtest and imr programs of the C64 test programs.
    /// </summary>
    /// <remarks>
    /// These tests need a chip type for the 6526A and 8521 with clocks of its own. The device type
    /// <see cref="DeviceType.CIA6526R2"/>, the second 6526, is taken for it; a chip that gets another name for it needs
    /// a change in <see cref="NewPart"/> only. The clock F of a timer is worked out from its start and not measured.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaNewChipTests
    {
        private const DeviceType NewPart = DeviceType.CIA6526R2;
        private const int Latch = 9;

        // Load and start; the source comes at the clock returned.
        private static CiaTestChip About(uint timer, int mask, out long source)
        {
            CiaTestChip cia = new CiaTestChip(NewPart);
            cia.Write(Interrupt, 0x80 | mask);
            cia.SetLatch(timer, Latch);
            cia.Run(Settle);
            cia.Write(ControlOf(timer), 0x19);
            source = cia.Now + 3 + Latch;
            return cia;
        }

        /// <summary>
        /// Flag, bit 7 and pin come in the same clock (irqdelay, cia-timer; study, section 10a).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void FlagBitSevenAndPin_ComeTogether([Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = About(timer, 0x1F, out long source);
            while (cia.Now < source + 4)
            {
                cia.Run(1);
                bool come = cia.Now >= source;
                Assert.That(cia.Peek(Interrupt), Is.EqualTo(come ? 0x80 | FlagOf(timer) : 0), $"F{cia.Now - source:+0;-0;+0}");
                Assert.That(cia.LineLow, Is.EqualTo(come), $"pin, F{cia.Now - source:+0;-0;+0}");
            }
        }

        /// <summary>
        /// Every source, whatever its own clock is: in the first clock in which the flag can be read, bit 7 is there with it
        /// and the pin is low (study, section 10a).
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        [Test]
        public void EverySource_ComesWithBitSevenAndThePin(
            [Values(FromTimerA, FromTimerB, FromAlarm, FromSerial, FromFlagPin)] byte source)
        {
            CiaTestChip cia = new CiaTestChip(NewPart);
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
        /// The edge of FLAG: the flag comes in the clock after it (study, section 5a), with bit 7 and the pin.
        /// </summary>
        [Test]
        public void FlagPin_InterruptsInTheClockAfterTheEdge()
        {
            CiaTestChip cia = new CiaTestChip(NewPart);
            cia.Write(Interrupt, 0x90);
            cia.Chip.SetFlagInput(true);
            cia.Run(Settle);
            cia.Chip.SetFlagInput(false);
            cia.Run(1);
            Assert.That(cia.LineLow, Is.True);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(0x90));
        }

        /// <summary>
        /// One read around F. In F-1 it gives 0; bit 7 comes at F all the same and the pin one clock later than usual, at
        /// F+1 (study, section 10b). In F and later it gives flag and bit 7, and the pin is let go by the next clock.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="offset">
        /// Clocks from F to the read.
        /// </param>
        [Test]
        public void OneRead_AroundTheSource([Values(TimerA, TimerB)] uint timer, [Range(-3, 4)] int offset)
        {
            CiaTestChip cia = About(timer, 0x1F, out long source);
            cia.RunTo(source + offset);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(offset < 0 ? 0 : 0x80 | FlagOf(timer)));
            if (offset >= 0)
            {
                cia.Run(1);
                Assert.That(cia.LineLow, Is.False, "released");
                cia.Run(2);
                Assert.That(cia.Read(Interrupt), Is.Zero);
                return;
            }
            cia.RunTo(source + 10);
            Assert.That(cia.LineLow, Is.True);
            Assert.That(cia.LineChangedAt, Is.EqualTo(offset == -1 ? source + 1 : source));
        }

        /// <summary>
        /// No timer B fault (cia-timer), and a source that comes in the clock of the clearing is never lost (study,
        /// section 10a): after a read in F-1 the flag can be read in F with its bit 7.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="late">
        /// Clocks from F to the second read.
        /// </param>
        [Test]
        public void SourceInTheClockOfTheClearing_IsKept([Values(TimerA, TimerB)] uint timer, [Values(0, 1, 5)] int late)
        {
            CiaTestChip cia = About(timer, 0x1F, out long source);
            cia.RunTo(source - 1);
            Assert.That(cia.Read(Interrupt), Is.Zero);
            cia.RunTo(source + late);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(0x80 | FlagOf(timer)));
        }

        /// <summary>
        /// After a read a second one in the very next clock still sees the old bits; one clock later they are gone
        /// (dd0dtest; a logic design made from the study, seen on real chips).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="first">
        /// Clocks from F to the first read.
        /// </param>
        [Test]
        public void SecondReadInTheNextClock_SeesTheOldBits([Values(TimerA, TimerB)] uint timer, [Values(0, 1, 2, 7)] int first)
        {
            CiaTestChip cia = About(timer, 0x1F, out long source);
            cia.RunTo(source + first);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(0x80 | FlagOf(timer)), "R");
            cia.Run(1);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(0x80 | FlagOf(timer)), "R+1");
            cia.Run(1);
            Assert.That(cia.Read(Interrupt), Is.Zero, "R+2");
        }

        /// <summary>
        /// The flags are gone two clocks after a single read.
        /// </summary>
        [Test]
        public void FlagsAreGone_TwoClocksAfterTheRead()
        {
            CiaTestChip cia = About(TimerA, 0x1F, out long source);
            cia.RunTo(source + 3);
            _ = cia.Read(Interrupt);
            cia.Run(2);
            Assert.That(cia.Read(Interrupt), Is.Zero);
        }

        /// <summary>
        /// The mask bit set in W with the flag waiting: the pin is low at W+1 (imr; study, sections 10a and 10b).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="offset">
        /// Clocks from F to the write.
        /// </param>
        [Test]
        public void MaskSet_ThePinFollowsInTheNextClock([Values(TimerA, TimerB)] uint timer, [Range(-4, 5)] int offset)
        {
            CiaTestChip cia = About(timer, 0, out long source);
            cia.RunTo(source + offset);
            cia.Write(Interrupt, 0x80 | FlagOf(timer));
            long low = Math.Max(source, cia.Now + 1);
            while (cia.Now < low + 4)
            {
                cia.Run(1);
                Assert.That(cia.LineLow, Is.EqualTo(cia.Now >= low), $"F{cia.Now - source:+0;-0;+0}");
            }
        }

        /// <summary>
        /// A mask bit cleared after the pin went low changes nothing, as on the first chip (imr).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="late">
        /// Clocks from F to the write.
        /// </param>
        [Test]
        public void MaskClearedAfterTheInterrupt_IsTooLate([Values(TimerA, TimerB)] uint timer, [Values(1, 2, 3, 9)] int late)
        {
            CiaTestChip cia = About(timer, 0x1F, out long source);
            cia.RunTo(source + late);
            cia.Write(Interrupt, 0x7F);
            cia.Run(20);
            Assert.That(cia.LineLow, Is.True);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(0x80 | FlagOf(timer)));
        }

        /// <summary>
        /// The timers themselves are those of the first chip (cia1ta, cia1tb: the same table for both).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void Timers_AreTheSame([Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip first = new CiaTestChip();
            CiaTestChip second = new CiaTestChip(NewPart);
            for (int i = 0; i < 2000; i++)
            {
                if (i % 23 == 0)
                {
                    int control = (i * 7) & 0x19;
                    first.SetLatch(timer, i % 19 + 1);
                    second.SetLatch(timer, i % 19 + 1);
                    first.Write(ControlOf(timer), control);
                    second.Write(ControlOf(timer), control);
                }
                first.Run(1);
                second.Run(1);
                Assert.That(second.Counter(timer), Is.EqualTo(first.Counter(timer)), $"clock {i}");
            }
        }
    }
}
