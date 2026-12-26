//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Motorola.RTC.MC146818;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.RTC
{
    /// <summary>
    /// The MC146818's coin cell: all 128 registers are saved and restored, a restore is a
    /// power-on with a good battery (VRT set, the RESET pin's clearing of the interrupt enables
    /// and flags), and only writes mark the contents changed, never the clock ticking.
    /// </summary>
    [TestFixture]
    public class MC146818BatteryTests
    {
        private const uint Index = 0x70;
        private const uint DataPort = 0x71;

        [Test]
        public void ASnapshot_RestoresEveryRegisterIntoAFreshChip()
        {
            MC146818 first = New();
            Write(first, 0x10, 0x40);   // floppy types
            Write(first, 0x12, 0xF0);   // drive C: type in 0x19
            Write(first, 0x19, 36);
            Write(first, 0x7F, 0x5A);   // the last byte of the 128
            byte[] image = first.GetNvramSnapshot();

            MC146818 second = New();
            second.LoadNvramSnapshot(image);

            Assert.That(image.Length, Is.EqualTo(128));
            Assert.That(second.ReadRegisterDirect(0x10), Is.EqualTo(0x40));
            Assert.That(second.ReadRegisterDirect(0x12), Is.EqualTo(0xF0));
            Assert.That(second.ReadRegisterDirect(0x19), Is.EqualTo(36));
            Assert.That(second.ReadRegisterDirect(0x7F), Is.EqualTo(0x5A));
        }

        [Test]
        public void ARestore_IsAPowerOn_VrtSet_EnablesAndFlagsCleared()
        {
            byte[] image = new byte[128];
            image[0x0B] = 0x72;   // PIE, AIE, UIE + 24-hour
            image[0x0C] = 0xF0;   // every flag
            image[0x0D] = 0x00;   // VRT clear in the image
            image[0x00] = 0x45;   // seconds

            MC146818 rtc = New();
            rtc.LoadNvramSnapshot(image);

            Assert.That(rtc.ReadRegisterDirect(0x0B), Is.EqualTo(0x02), "the enables go, the data-mode bits stay");
            Assert.That(rtc.ReadRegisterDirect(0x0C), Is.EqualTo(0x00));
            Assert.That(rtc.ReadRegisterDirect(0x0D) & 0x80, Is.EqualTo(0x80), "valid RAM and time");
            Assert.That(rtc.ReadRegisterDirect(0x00), Is.EqualTo(0x45), "the time is kept");
            Assert.That(rtc.NvramDirty, Is.False, "a restore is not a guest write");
        }

        [Test]
        public void AWrite_MarksTheContentsChanged_TheClockTickingDoesNot()
        {
            MC146818 rtc = New();
            rtc.ClearNvramDirty();

            long t = 0;
            for (int i = 0; i < 30; i++)
            {
                rtc.Clock(new SchedulerTick(t, 0));
                t += 100_000_000;   // three seconds of clock updates in all
            }
            Assert.That(rtc.NvramDirty, Is.False, "the time moving is not a change to save");

            Write(rtc, 0x2D, 0x01);
            Assert.That(rtc.NvramDirty, Is.True);
        }

        [Test]
        public void ARegisterCWrite_IsIgnored_AndChangesNothing()
        {
            MC146818 rtc = New();
            rtc.ClearNvramDirty();

            Write(rtc, 0x0C, 0xFF);

            Assert.That(rtc.NvramDirty, Is.False, "Register C is read-only");
        }

        private static MC146818 New() => new MC146818(Index, "rtc");

        private static void Write(MC146818 rtc, byte index, byte value)
        {
            rtc.WritePort(Index, index);
            rtc.WritePort(DataPort, value);
        }
    }
}
