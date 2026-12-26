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
    /// Tests for the MC146818 RTC / CMOS — the POST-critical behaviour (UIP reads 0,
    /// VRT reads 1), the index/data port protocol, the Register C read-clears-flags
    /// side effect and its debug-safe Peek, and the configuration checksum.
    /// </summary>
    [TestFixture]
    public class MC146818Tests
    {
        private const uint Index = 0x70;
        private const uint DataPort = 0x71;

        private static MC146818 New() => new MC146818(Index, "rtc");

        private static byte ReadReg(MC146818 rtc, byte index)
        {
            rtc.WritePort(Index, index);
            return rtc.ReadPort(DataPort);
        }

        /// <summary>Register A's UIP bit (0x80) always reads 0 so the BIOS update-in-progress poll terminates.</summary>
        [Test]
        public void RegisterA_UipAlwaysReadsZero()
        {
            MC146818 rtc = New();
            byte a = ReadReg(rtc, 0x0A);
            Assert.That(a & 0x80, Is.EqualTo(0), "UIP must read 0");
        }

        /// <summary>Register D's VRT bit (0x80) always reads 1 so the BIOS does not report a dead battery.</summary>
        [Test]
        public void RegisterD_VrtAlwaysReadsOne()
        {
            MC146818 rtc = New();
            byte d = ReadReg(rtc, 0x0D);
            Assert.That(d & 0x80, Is.EqualTo(0x80), "VRT must read 1");
        }

        /// <summary>CMOS RAM bytes round-trip through the index/data ports.</summary>
        [Test]
        public void CmosRam_RoundTripsThroughIndexAndDataPorts()
        {
            MC146818 rtc = New();
            rtc.WritePort(Index, 0x20);
            rtc.WritePort(DataPort, 0xA5);
            Assert.That(ReadReg(rtc, 0x20), Is.EqualTo((byte)0xA5));
        }

        /// <summary>Reading Register C returns the pending flags + synthesised IRQF and clears them; Peek must not.</summary>
        [Test]
        public void RegisterC_ReadClearsFlags_PeekDoesNot()
        {
            MC146818 rtc = New();
            // Enable all three interrupt sources so a pending flag synthesises IRQF (bit 7).
            rtc.WritePort(Index, 0x0B);
            rtc.WritePort(DataPort, 0x70);   // PIE | AIE | UIE
            // Seed the pending flags directly (as the time base would set them).
            rtc.WriteRegisterDirect(0x0C, 0x70);   // PF | AF | UF

            rtc.WritePort(Index, 0x0C);
            Assert.That(rtc.PeekPort(DataPort), Is.EqualTo((byte)0xF0), "peek sees flags + synthesised IRQF");
            Assert.That(rtc.PeekPort(DataPort), Is.EqualTo((byte)0xF0), "peek must NOT clear them");

            Assert.That(rtc.ReadPort(DataPort), Is.EqualTo((byte)0xF0), "live read returns flags + IRQF");
            Assert.That(rtc.ReadRegisterDirect(0x0C), Is.EqualTo((byte)0x00), "live read cleared Register C");
        }

        /// <summary>The periodic interrupt sets PF and asserts IRQ8 when enabled; reading Register C de-asserts it.</summary>
        [Test]
        public void Periodic_interrupt_sets_PF_and_asserts_IRQ8_when_enabled()
        {
            MC146818 rtc = New();
            bool asserted = false;
            rtc.OnIRQ += a => asserted = a;

            // Enable the periodic interrupt (Register B PIE | 24-hour); rate stays 1024 Hz (Reg A 0x26).
            rtc.WritePort(Index, 0x0B);
            rtc.WritePort(DataPort, 0x42);   // PIE | 24-hour

            // Clock ~4 ms in 100 µs steps — at 1024 Hz the periodic flag latches within ~1 ms.
            long t = 0;
            for (int i = 0; i < 40; i++) { rtc.Clock(new SchedulerTick(t, 0)); t += 100_000; }

            Assert.That(asserted, Is.True, "IRQ8 must assert once the periodic flag is enabled + pending");
            byte c = ReadReg(rtc, 0x0C);
            Assert.That(c & 0x40, Is.EqualTo(0x40), "PF set");
            Assert.That(c & 0x80, Is.EqualTo(0x80), "IRQF synthesised");
            Assert.That(asserted, Is.False, "reading Register C de-asserts IRQ8");
        }

        /// <summary>With every interrupt disabled the flag still latches but IRQ8 never asserts.</summary>
        [Test]
        public void No_IRQ8_when_interrupts_disabled()
        {
            MC146818 rtc = New();
            bool asserted = false;
            rtc.OnIRQ += a => asserted = a;

            // Register B default 0x02 — no interrupt enables.
            long t = 0;
            for (int i = 0; i < 40; i++) { rtc.Clock(new SchedulerTick(t, 0)); t += 100_000; }

            Assert.That(asserted, Is.False, "no IRQ8 when PIE/AIE/UIE all disabled");
            byte c = ReadReg(rtc, 0x0C);
            Assert.That(c & 0x40, Is.EqualTo(0x40), "PF latches even when disabled");
            Assert.That(c & 0x80, Is.EqualTo(0x00), "IRQF stays 0 when disabled");
        }

        /// <summary>The clock advances by one second of emulated time (BCD seconds 0 → 1).</summary>
        [Test]
        public void Clock_advances_seconds_after_one_emulated_second()
        {
            MC146818 rtc = New();
            Assert.That(ReadReg(rtc, 0x00), Is.EqualTo((byte)0x00), "seconds start at 0");

            // Clock just past one second in 1 ms steps.
            long t = 0;
            for (int i = 0; i <= 1010; i++) { rtc.Clock(new SchedulerTick(t, 0)); t += 1_000_000; }

            Assert.That(ReadReg(rtc, 0x00), Is.EqualTo((byte)0x01), "seconds advanced to BCD 01");
        }

        /// <summary>The once-per-second update-ended interrupt sets UF and asserts IRQ8 when UIE is enabled.</summary>
        [Test]
        public void Update_ended_interrupt_sets_UF_when_enabled()
        {
            MC146818 rtc = New();
            bool asserted = false;
            rtc.OnIRQ += a => asserted = a;

            rtc.WritePort(Index, 0x0B);
            rtc.WritePort(DataPort, 0x12);   // UIE | 24-hour

            long t = 0;
            for (int i = 0; i <= 1010; i++) { rtc.Clock(new SchedulerTick(t, 0)); t += 1_000_000; }

            Assert.That(asserted, Is.True, "UIE asserts IRQ8 after the per-second update");
            byte c = ReadReg(rtc, 0x0C);
            Assert.That(c & 0x10, Is.EqualTo(0x10), "UF set");
        }

        /// <summary>The SET bit (Register B bit 7) halts clock updates — seconds do not advance.</summary>
        [Test]
        public void SetBit_halts_clock_updates()
        {
            MC146818 rtc = New();
            rtc.WritePort(Index, 0x0B);
            rtc.WritePort(DataPort, 0x82);   // SET | 24-hour

            long t = 0;
            for (int i = 0; i <= 1010; i++) { rtc.Clock(new SchedulerTick(t, 0)); t += 1_000_000; }

            Assert.That(ReadReg(rtc, 0x00), Is.EqualTo((byte)0x00), "seconds frozen while SET = 1");
        }

        /// <summary>The configuration checksum is the 16-bit sum of 0x10-0x2D, stored big-endian at 0x2E/0x2F.</summary>
        [Test]
        public void RecomputeChecksum_SumsConfigRange()
        {
            MC146818 rtc = New();
            for (int i = 0x10; i <= 0x2D; i++) rtc.WriteRegisterDirect(i, 0x01);
            rtc.RecomputeChecksum();

            int expected = (0x2D - 0x10 + 1) * 0x01;   // 30 bytes of 0x01
            byte hi = rtc.ReadRegisterDirect(0x2E);
            byte lo = rtc.ReadRegisterDirect(0x2F);
            Assert.That((hi << 8) | lo, Is.EqualTo(expected));
        }

        /// <summary>The index port write also latches the NMI-disable bit (bit 7).</summary>
        [Test]
        public void IndexPort_LatchesNmiDisableBit()
        {
            MC146818 rtc = New();
            rtc.WritePort(Index, 0x80 | 0x0A);   // NMI disabled + select Register A
            Assert.That(rtc.NmiDisabled, Is.True);

            rtc.WritePort(Index, 0x0A);          // NMI enabled
            Assert.That(rtc.NmiDisabled, Is.False);
        }
    }
}
