//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.MOS.Rtc.MSM58321;
using NUnit.Framework;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Validation of the OKI MSM58321 RTC as driven over the Commodore LCD's VIA1 port A: the
    /// 4-bit data bus plus the READ / WRITE / ADDRESS-WRITE strobes, the CS1/CS2 gating, and the
    /// register read-back of a pinned wall-clock instant in the Commodore LCD encoding (24-hour
    /// hours, weekday read 0-based, RESET register reads 0).
    /// </summary>
    [TestFixture]
    public class Msm58321Tests
    {
        // VIA1 port-A bit assignments (the Commodore LCD wiring).
        private const byte BitData = 0x0F;     // PA0-3
        private const byte BitRead = 0x10;     // PA4
        private const byte BitWrite = 0x20;    // PA5
        private const byte BitAddrWrite = 0x40; // PA6

        // Register indices.
        private const int RegS1 = 0, RegS10 = 1, RegMi1 = 2, RegMi10 = 3, RegH1 = 4, RegH10 = 5;
        private const int RegW = 6, RegReset = 13;

        // ── Helpers ────────────────────────────────────────────────────────
        // Build an RTC pinned to a fixed instant, selected (CS2 high), with a captured output nibble.
        private static MSM58321 NewSelectedRtc(DateTime fixedNow, out byte[] lastOut)
        {
            byte[] captured = { 0x0F };
            MSM58321 rtc = new MSM58321(() => fixedNow, "TEST-RTC");
            rtc.OnDataOut = nib => captured[0] = nib;
            rtc.SetChipSelect2(true);   // CS1 is tied high in the ctor; CS2 selects the chip
            lastOut = captured;
            return rtc;
        }

        // Drive the VIA-style protocol to read one nibble register: latch the address (ADDRESS-WRITE
        // strobe), then assert READ and sample the driven nibble, then release.
        private static byte ReadRegister(MSM58321 rtc, byte[] lastOut, int register)
        {
            // Clear strobes / data.
            rtc.OnViaPortAWrite(0x00);
            // Latch the register index: present it on D0-3 with ADDRESS-WRITE high, then drop the strobe.
            rtc.OnViaPortAWrite((byte)(BitAddrWrite | (register & BitData)));
            rtc.OnViaPortAWrite((byte)(register & BitData));
            // Assert READ — the chip drives the nibble onto D0-3 (captured by OnDataOut).
            rtc.OnViaPortAWrite(BitRead);
            byte value = (byte)(lastOut[0] & 0x0F);
            // Release READ (bus floats back to 0x0F).
            rtc.OnViaPortAWrite(0x00);
            return value;
        }

        // ── Tests ──────────────────────────────────────────────────────────
        [Test]
        public void KnownTime_ReadsBackAsExpectedBcd()
        {
            // 2023-11-07 03:04:05 is a Tuesday (.NET DayOfWeek.Tuesday = 2).
            DateTime now = new DateTime(2023, 11, 7, 3, 4, 5);
            MSM58321 rtc = NewSelectedRtc(now, out byte[] outNib);

            Assert.Multiple(() =>
            {
                Assert.That(ReadRegister(rtc, outNib, RegS1), Is.EqualTo(5), "seconds units");
                Assert.That(ReadRegister(rtc, outNib, RegS10), Is.EqualTo(0), "seconds tens");
                Assert.That(ReadRegister(rtc, outNib, RegMi1), Is.EqualTo(4), "minutes units");
                Assert.That(ReadRegister(rtc, outNib, RegMi10), Is.EqualTo(0), "minutes tens");
                Assert.That(ReadRegister(rtc, outNib, RegH1), Is.EqualTo(3), "hours units");
                // 24-hour mode: H10 = hour-tens (0) OR'd with the 24-hour flag bit (bit 3 = 8).
                Assert.That(ReadRegister(rtc, outNib, RegH10), Is.EqualTo(0x08), "hours tens + 24h flag");
                // Weekday is stored 1-based and read 0-based (Sunday = 0); Tuesday = 2.
                Assert.That(ReadRegister(rtc, outNib, RegW), Is.EqualTo(2), "weekday (0=Sunday)");
                // RESET register always reads 0.
                Assert.That(ReadRegister(rtc, outNib, RegReset), Is.EqualTo(0), "RESET reads 0");
            });
        }

        [Test]
        public void BusReleased_WhenChipDeselected()
        {
            DateTime now = new DateTime(2023, 11, 7, 3, 4, 5);
            MSM58321 rtc = NewSelectedRtc(now, out byte[] outNib);

            // Confirm a real read first.
            Assert.That(ReadRegister(rtc, outNib, RegS1), Is.EqualTo(5));

            // Deselect (CS2 low) and assert READ — the chip must float the bus to all-ones (0x0F).
            rtc.SetChipSelect2(false);
            rtc.OnViaPortAWrite(BitRead);
            Assert.That(outNib[0] & 0x0F, Is.EqualTo(0x0F), "Deselected chip must release the data bus (0x0F).");
        }

        [Test]
        public void Snapshot_IsSelfConsistentAcrossAReadBurst()
        {
            // Two consecutive instants; the provider would roll seconds if read twice mid-burst, but the
            // snapshot hold must keep one burst self-consistent. Read seconds units twice — same value.
            DateTime now = new DateTime(2024, 1, 1, 0, 0, 9);
            MSM58321 rtc = NewSelectedRtc(now, out byte[] outNib);

            byte first = ReadRegister(rtc, outNib, RegS1);
            byte second = ReadRegister(rtc, outNib, RegS1);
            Assert.That(second, Is.EqualTo(first), "A read burst must see a single, consistent snapshot.");
            Assert.That(first, Is.EqualTo(9));
        }

        /// <summary>
        /// The chip divides its 32,768 Hz crystal down to seconds, so one second is 32,768 of its
        /// clocks, however long the host takes over them.
        /// </summary>
        [Test]
        public void OneSecondOfTheCrystal_MovesTheSecondsByOne()
        {
            MSM58321 rtc = NewSelectedRtc(new DateTime(2024, 1, 1, 0, 0, 9), out byte[] outNib);
            Assert.That(ReadRegister(rtc, outNib, RegS1), Is.EqualTo(9));

            for (int i = 0; i < 32_768; i++) rtc.Tick();

            Assert.That(ReadRegister(rtc, outNib, RegS1), Is.EqualTo(0), "seconds units");
            Assert.That(ReadRegister(rtc, outNib, RegS10), Is.EqualTo(1), "seconds tens");
        }

        /// <summary>
        /// The host's clock gives the start time only. A machine reset neither stops the clock nor
        /// loads the host's time again: the chip runs from its own battery.
        /// </summary>
        [Test]
        public void TheHostsClockMovingOn_ChangesNothing_AlsoNotAfterAReset()
        {
            DateTime host = new DateTime(2024, 1, 1, 10, 0, 5);
            byte[] outNib = { 0x0F };
            MSM58321 rtc = new MSM58321(() => host, "TEST-RTC");
            rtc.OnDataOut = nib => outNib[0] = nib;
            rtc.SetChipSelect2(true);
            Assert.That(ReadRegister(rtc, outNib, RegS1), Is.EqualTo(5));

            host = new DateTime(2024, 1, 1, 11, 7, 8);
            rtc.Reset();
            rtc.SetChipSelect2(true);

            Assert.That(ReadRegister(rtc, outNib, RegS1), Is.EqualTo(5), "seconds units");
            Assert.That(ReadRegister(rtc, outNib, RegMi1), Is.EqualTo(0), "minutes units");
            Assert.That(ReadRegister(rtc, outNib, RegH1), Is.EqualTo(0), "hours units");
        }

        [Test]
        public void Reset_ClearsSelectionAndReleasesBus()
        {
            DateTime now = new DateTime(2023, 11, 7, 3, 4, 5);
            MSM58321 rtc = NewSelectedRtc(now, out byte[] outNib);
            ReadRegister(rtc, outNib, RegS1);

            rtc.Reset();
            // After reset CS2 is deselected; even with READ asserted the bus is released.
            rtc.OnViaPortAWrite(BitRead);
            Assert.That(outNib[0] & 0x0F, Is.EqualTo(0x0F));
        }
    }
}
