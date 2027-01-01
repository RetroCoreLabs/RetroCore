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
    /// The interrupt register: every source with every mask, for all chips alike. Source: MOS 6526 data sheet,
    /// section Interrupt control; the mask that is cleared too late: the imr program of the C64 test programs.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaInterruptRegisterTests
    {
        private static readonly byte[] s_sources = { FromTimerA, FromTimerB, FromAlarm, FromSerial, FromFlagPin };

        /// <summary>
        /// Every source with every one of the 32 masks. The flag comes with or without its mask bit; bit 7 and the
        /// pin only with it. A read gives the flag once and lets the pin go.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        [Test]
        public void EverySource_WithEveryMask(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part,
            [Values(FromTimerA, FromTimerB, FromAlarm, FromSerial, FromFlagPin)] byte source)
        {
            for (int mask = 0; mask < 32; mask++)
            {
                CiaTestChip cia = new CiaTestChip(part);
                cia.Write(Interrupt, 0x80 | mask);
                cia.Prepare(source);
                Assert.That(cia.Peek(Interrupt), Is.Zero);
                cia.Fire(source);
                cia.Run(30);
                bool lets = (mask & source) != 0;
                Assert.That(cia.LineLow, Is.EqualTo(lets), $"pin, mask ${mask:X2}");
                Assert.That(cia.Chip.FlagIrq, Is.EqualTo(lets));
                Assert.That(cia.LineChanges, Is.EqualTo(lets ? 1 : 0), "told once");
                cia.Run(1000);
                Assert.That(cia.Read(Interrupt), Is.EqualTo(source | (lets ? 0x80 : 0)), $"register, mask ${mask:X2}");
                cia.Run(3);
                Assert.That(cia.LineLow, Is.False, "released by the read");
                Assert.That(cia.LineChanges, Is.EqualTo(lets ? 2 : 0), "told once");
                Assert.That(cia.Read(Interrupt), Is.Zero, "cleared by the read");
                cia.Run(30);
                Assert.That(cia.LineLow, Is.False);
            }
        }

        /// <summary>
        /// All 32 sets of sources that have come, with all 32 masks, in one read.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        [Test]
        public void SeveralSources_ShowTogether([Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part)
        {
            for (int mask = 0; mask < 32; mask++)
            {
                for (int come = 0; come < 32; come++)
                {
                    CiaTestChip cia = new CiaTestChip(part);
                    cia.Write(Interrupt, 0x80 | mask);
                    PrepareAndFire(cia, come);
                    Assert.That(cia.LineLow, Is.EqualTo((mask & come) != 0), $"mask ${mask:X2}, come ${come:X2}");
                    Assert.That(cia.Read(Interrupt), Is.EqualTo(come | ((mask & come) != 0 ? 0x80 : 0)), $"mask ${mask:X2}, come ${come:X2}");
                }
            }
        }

        /// <summary>
        /// A write with bit 7 = 1 sets the mask bits written as 1, one with bit 7 = 0 clears them; the others stay. All
        /// 256 values on all 32 masks. The mask cannot be read, so it is tried with each source.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="source">
        /// The source that tries it.
        /// </param>
        [Test]
        public void MaskWrite_SetsOrClearsItsBits(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part,
            [Values(FromTimerA, FromTimerB, FromFlagPin)] byte source)
        {
            for (int mask = 0; mask < 32; mask++)
            {
                for (int written = 0; written < 256; written++)
                {
                    CiaTestChip cia = new CiaTestChip(part);
                    cia.Write(Interrupt, 0x80 | mask);
                    cia.Run(4);
                    cia.Write(Interrupt, written);
                    cia.Prepare(source);
                    cia.Fire(source);
                    cia.Run(16);
                    int now = (written & 0x80) != 0 ? mask | written : mask & ~written;
                    bool expected = (now & source) != 0;
                    if (cia.LineLow != expected)
                    {
                        Assert.That(cia.LineLow, Is.EqualTo(expected), $"${written:X2} written on mask ${mask:X2}");
                    }
                }
            }
        }

        /// <summary>
        /// The same for the two sources that take longer to bring about, with the writes that matter to them.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="source">
        /// The source that tries it.
        /// </param>
        [Test]
        public void MaskWrite_AlarmAndSerial(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part,
            [Values(FromAlarm, FromSerial)] byte source)
        {
            for (int mask = 0; mask < 32; mask += source)
            {
                for (int written = 0; written < 256; written += source)
                {
                    CiaTestChip cia = new CiaTestChip(part);
                    cia.Write(Interrupt, 0x80 | mask);
                    cia.Run(4);
                    cia.Write(Interrupt, written);
                    cia.Prepare(source);
                    cia.Fire(source);
                    cia.Run(16);
                    int now = (written & 0x80) != 0 ? mask | written : mask & ~written;
                    Assert.That(cia.LineLow, Is.EqualTo((now & source) != 0), $"${written:X2} written on mask ${mask:X2}");
                }
            }
        }

        /// <summary>
        /// Only a read of register D clears a flag. Writes of every value to every register, and reads of the fifteen
        /// others, leave all five.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        [Test]
        public void Flags_StayUntilTheRegisterIsRead([Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part)
        {
            CiaTestChip cia = new CiaTestChip(part);
            PrepareAndFire(cia, 0x1F);
            for (uint register = 0; register < 16; register++)
            {
                for (int value = 0; value < 256; value++)
                {
                    cia.Write(register, value);
                    cia.Run(3);
                    if (register != Interrupt)
                    {
                        _ = cia.Read(register);
                    }
                    Assert.That(cia.Peek(Interrupt) & 0x7F, Is.EqualTo(0x1F), $"register {register:X}, ${value:X2}");
                }
            }
            Assert.That(cia.Read(Interrupt) & 0x7F, Is.EqualTo(0x1F));
            cia.Chip.Reset();
            Assert.That(cia.Peek(Interrupt), Is.Zero);
        }

        /// <summary>
        /// Clearing the mask bit after the pin has gone low changes nothing: the pin stays low and bit 7 stays, until
        /// the register is read (imr).
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        [Test]
        public void MaskClearedAfterTheInterrupt_IsTooLate(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part,
            [Values(FromTimerA, FromTimerB, FromAlarm, FromSerial, FromFlagPin)] byte source)
        {
            CiaTestChip cia = new CiaTestChip(part);
            cia.Write(Interrupt, 0x80 | source);
            cia.Prepare(source);
            cia.Fire(source);
            cia.Run(30);
            cia.Write(Interrupt, 0x7F);
            cia.Run(30);
            Assert.That(cia.LineLow, Is.True);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(0x80 | source));
            cia.Run(3);
            Assert.That(cia.LineLow, Is.False);
        }

        /// <summary>
        /// Another source that comes while the pin is low adds its flag and nothing else.
        /// </summary>
        /// <param name="first">
        /// The source that pulls the pin.
        /// </param>
        /// <param name="second">
        /// The one that comes after it.
        /// </param>
        [Test]
        public void SecondSource_WhileThePinIsLow(
            [Values(FromTimerA, FromTimerB, FromFlagPin)] byte first, [Values(FromTimerA, FromTimerB, FromFlagPin)] byte second)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Write(Interrupt, 0x9F);
            cia.Prepare(first);
            cia.Prepare(second);
            cia.Fire(first);
            cia.Run(20);
            Assert.That(cia.LineChanges, Is.EqualTo(1));
            cia.Prepare(second);
            cia.Fire(second);
            cia.Run(20);
            Assert.That(cia.LineChanges, Is.EqualTo(1), "still low");
            Assert.That(cia.Read(Interrupt), Is.EqualTo(0x80 | first | second));
        }

        /// <summary>
        /// A timer that runs on interrupts once in each period when every interrupt is read.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void RunningTimer_InterruptsInEveryPeriod(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part, [Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = new CiaTestChip(part);
            cia.Write(Interrupt, 0x80 | FlagOf(timer));
            cia.SetLatch(timer, 24);
            cia.Write(ControlOf(timer), 0x11);
            long last = -1;
            int interrupts = 0;
            for (int i = 0; i < 1000; i++)
            {
                cia.Run(1);
                if (!cia.LineLow)
                {
                    continue;
                }
                if (last >= 0)
                {
                    Assert.That(cia.Now - last, Is.EqualTo(25));
                }
                last = cia.Now;
                interrupts++;
                Assert.That(cia.Read(Interrupt), Is.EqualTo(0x80 | FlagOf(timer)));
            }
            Assert.That(interrupts, Is.EqualTo(39));
        }

        /// <summary>
        /// Only a falling edge of FLAG sets its bit (data sheet, Handshaking). The flag comes in the clock after the
        /// edge (transistor-level study of the 8521, section 5a).
        /// </summary>
        [Test]
        public void FlagPin_OnlyTheFallingEdgeCounts()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetFlagInput(true);
            cia.Run(Settle);
            _ = cia.Read(Interrupt);
            for (int i = 0; i < 5; i++)
            {
                cia.Chip.SetFlagInput(false);
                cia.Run(1);
                Assert.That(cia.Peek(Interrupt), Is.EqualTo(FromFlagPin), "clock after the edge");
                cia.Run(5);
                Assert.That(cia.Read(Interrupt), Is.EqualTo(FromFlagPin));
                cia.Chip.SetFlagInput(false);
                cia.Run(10);
                Assert.That(cia.Read(Interrupt), Is.Zero, "the pin stays low");
                cia.Chip.SetFlagInput(true);
                cia.Run(10);
                Assert.That(cia.Read(Interrupt), Is.Zero, "rising edge");
            }
        }

        // The alarm and the serial port come first: getting them ready writes registers the timers use too.
        private static void PrepareAndFire(CiaTestChip cia, int sources)
        {
            for (int i = s_sources.Length - 1; i >= 0; i--)
            {
                if ((sources & s_sources[i]) != 0)
                {
                    cia.Prepare(s_sources[i]);
                    cia.Fire(s_sources[i]);
                    cia.Run(16);
                }
            }
        }
    }
}
