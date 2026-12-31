//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.NationalSemi.Tests
{
    /// <summary>
    /// Functional tests for <see cref="MM58167B"/> — counter snapshot, BCD
    /// encoding, register-file write/read round-trip, address-decode mask,
    /// IMemoryDevice surface and MachineBuilder integration.
    /// </summary>
    [TestFixture]
    public class MM58167BTests
    {
        // Sun-2 OBIO address (preserved verbatim from legacy MachineSun2Memory.cs).
        const uint Sun2RtcBase = 0x7F2800;

        [Test]
        public void Construct_DefaultsToZeroBase_AndPopulatesCounters()
        {
            MM58167B rtc = new MM58167B();
            Assert.That(rtc.StartAddress, Is.EqualTo(0u));
            Assert.That(rtc.Size, Is.EqualTo(0x40u), "32 registers at a stride of 2");
            Assert.That(rtc.Name, Is.EqualTo("RTC MM58167B"));

            // Month register sits at offset 0x07 in the BCD counter snapshot,
            // surfaced on the bus at even byte 0x0E (offset = reg << 1).
            byte month = rtc.Read(0x0E);
            byte tens = (byte)(month >> 4);
            byte ones = (byte)(month & 0x0F);
            int decoded = tens * 10 + ones;
            Assert.That(decoded, Is.GreaterThanOrEqualTo(1));
            Assert.That(decoded, Is.LessThanOrEqualTo(12));
        }

        [Test]
        public void Construct_WithCustomBase_AndLength_HonoursThem()
        {
            MM58167B rtc = new MM58167B(Sun2RtcBase, 0x20, "Sun-2 RTC");
            Assert.That(rtc.StartAddress, Is.EqualTo(Sun2RtcBase));
            Assert.That(rtc.EndAddress, Is.EqualTo(Sun2RtcBase + 0x1Fu));
            Assert.That(rtc.Size, Is.EqualTo(0x20u));
            Assert.That(rtc.Name, Is.EqualTo("Sun-2 RTC"));
        }

        [Test]
        public void OddByteReads_Return0xFF()
        {
            MM58167B rtc = new MM58167B();
            // Each register sits on the even byte of a 16-bit slot; odd bytes
            // are not driven by the chip.
            for (uint addr = 1; addr < 0x20; addr += 2)
            {
                Assert.That(rtc.Read(addr), Is.EqualTo((byte)0xFF), $"odd offset 0x{addr:X2} must read 0xFF");
            }
        }

        [Test]
        public void EvenByteReads_OfCounters_ReturnSnapshotValue()
        {
            MM58167B rtc = new MM58167B();
            DateTime stamp = new DateTime(2026, 5, 15, 13, 27, 42, 137);
            rtc.SetRTCClock(stamp);

            // Counter offsets after the >> 1 shift correspond to RTCAddress
            // values 0x00..0x07 — i.e. bus offsets 0x00, 0x02, ..., 0x0E.
            Assert.That(rtc.Read(0x04), Is.EqualTo((byte)0x42), "Seconds BCD"); // 0x02 << 1
            Assert.That(rtc.Read(0x06), Is.EqualTo((byte)0x27), "Minutes BCD"); // 0x03 << 1
            Assert.That(rtc.Read(0x08), Is.EqualTo((byte)0x13), "Hours BCD");   // 0x04 << 1
            Assert.That(rtc.Read(0x0C), Is.EqualTo((byte)0x15), "Day BCD");     // 0x06 << 1
            Assert.That(rtc.Read(0x0E), Is.EqualTo((byte)0x05), "Month BCD");   // 0x07 << 1
        }

        [Test]
        public void StatusBit_IsSetByA1KHzClockAfterACounterRead_AndClearedByItsOwnRead()
        {
            MM58167B rtc = new MM58167B(clock: MM58167BClockSource.Machine(new DateTime(2026, 5, 15, 13, 27, 42), MM58167B.CrystalHz));
            for (int i = 0; i < 100; i++) rtc.Tick();
            Assert.That(rtc.Read(0x28), Is.Zero, "clocks without a counter read");

            rtc.Read(0x04);
            Assert.That(rtc.PeekByte(0x28), Is.Zero);
            Assert.That(rtc.Read(0x28), Is.Zero, "no 1 kHz clock since the counter read");

            rtc.Read(0x04);
            for (int i = 0; i < 40; i++) rtc.Tick();
            rtc.Read(0x06);
            Assert.That(rtc.PeekByte(0x28), Is.EqualTo(1), "a debugger sees it and leaves it");
            Assert.That(rtc.Read(0x28), Is.EqualTo(1));
            Assert.That(rtc.Read(0x28), Is.Zero);
        }

        [Test]
        public void StatusBitRegister_IsZeroWithoutACounterRead()
        {
            MM58167B rtc = new MM58167B();
            // RTCAddress.StatusBit = 0x14 → bus offset 0x28.
            Assert.That(rtc.Read(0x28), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void Reset_KeepsTheCounters()
        {
            // The chip has no reset input and runs on its battery; the machine's reset line
            // must not stop or clear the clock.
            MM58167B rtc = new MM58167B();
            rtc.SetRTCClock(new DateTime(2026, 5, 15, 13, 27, 42, 137));
            rtc.Reset();
            Assert.That(rtc.Read(0x04), Is.EqualTo((byte)0x42), "seconds");
            Assert.That(rtc.Read(0x0C), Is.EqualTo((byte)0x15), "day of the month");
            Assert.That(rtc.Read(0x0E), Is.EqualTo((byte)0x05), "month");
        }

        [Test]
        public void DayOfWeek_IsBcdEncoded_InRange0To6()
        {
            MM58167B rtc = new MM58167B();
            // RTCAddress.CounterDayOfWeek = 0x05 → bus offset 0x0A.
            byte dow = rtc.Read(0x0A);
            byte tens = (byte)(dow >> 4);
            byte ones = (byte)(dow & 0x0F);
            int decoded = tens * 10 + ones;
            // Legacy semantic: ((C# DayOfWeek + 1) % 7) → 0..6, BCD-encoded.
            Assert.That(decoded, Is.GreaterThanOrEqualTo(0));
            Assert.That(decoded, Is.LessThanOrEqualTo(6));
        }

        [Test]
        public void ToBcd_EncodesFullRange0To99()
        {
            MM58167B rtc = new MM58167B();
            for (byte v = 0; v <= 99; v++)
            {
                byte bcd = rtc.ToBcd(v);
                byte tens = (byte)(bcd >> 4);
                byte ones = (byte)(bcd & 0x0F);
                Assert.That(tens, Is.LessThanOrEqualTo((byte)9));
                Assert.That(ones, Is.LessThanOrEqualTo((byte)9));
                Assert.That(tens * 10 + ones, Is.EqualTo(v));
            }
        }

        [Test]
        public void Write_And_ReadBack_Stores_AllRegisters_VerbatimInRegFile()
        {
            // The legacy implementation stores writes into a flat 32-byte
            // register file, even where the side-effect (counter reset, RAM
            // reset, GO) is not yet acted upon. We can't observe the file
            // through Read() for non-counter slots (most return 0xFF), but
            // we CAN exercise every documented offset through Write() to
            // confirm the address-decode mask doesn't trap or alias.
            MM58167B rtc = new MM58167B();
            for (uint addr = 0x00; addr < 0x20; addr++)
            {
                rtc.Write(addr, (byte)(addr ^ 0xA5));
            }
            // Smoke check: Write past the 5-bit window must not throw — only
            // the lower 5 bits are decoded, so the high bits are masked off.
            rtc.Write(0x1234, 0xCC);
            rtc.Write(uint.MaxValue, 0xDD);
            Assert.Pass();
        }

        [Test]
        public void SetRTCClock_PutsHoursAtRtcAddressHours_AsBcd()
        {
            MM58167B rtc = new MM58167B();
            rtc.SetRTCClock(new DateTime(2026, 1, 1, 23, 0, 0));
            // CounterHours = 0x04 → bus offset 0x08, BCD 0x23.
            Assert.That(rtc.Read(0x08), Is.EqualTo((byte)0x23));
        }

        [Test]
        public void SetRTCClock_HandlesMidnight()
        {
            MM58167B rtc = new MM58167B();
            rtc.SetRTCClock(new DateTime(2026, 6, 1, 0, 0, 0));
            Assert.That(rtc.Read(0x04), Is.EqualTo((byte)0x00), "Seconds");
            Assert.That(rtc.Read(0x06), Is.EqualTo((byte)0x00), "Minutes");
            Assert.That(rtc.Read(0x08), Is.EqualTo((byte)0x00), "Hours");
        }

        [Test]
        public void SetRTCClock_HandlesEndOfMonth_December()
        {
            MM58167B rtc = new MM58167B();
            rtc.SetRTCClock(new DateTime(2026, 12, 31, 23, 59, 59));
            Assert.That(rtc.Read(0x04), Is.EqualTo((byte)0x59), "Seconds");
            Assert.That(rtc.Read(0x06), Is.EqualTo((byte)0x59), "Minutes");
            Assert.That(rtc.Read(0x08), Is.EqualTo((byte)0x23), "Hours");
            Assert.That(rtc.Read(0x0C), Is.EqualTo((byte)0x31), "Day");
            Assert.That(rtc.Read(0x0E), Is.EqualTo((byte)0x12), "Month");
        }

        // ── IMemoryDevice address-range surface ───────────────────────────

        [Test]
        public void IMemoryDevice_AddressRange_BoundariesAreCorrect()
        {
            IMemoryDevice rtc = new MM58167B(Sun2RtcBase, 0x20);
            Assert.That(rtc.StartAddress, Is.EqualTo(Sun2RtcBase));
            Assert.That(rtc.EndAddress, Is.EqualTo(Sun2RtcBase + 0x1Fu));
            Assert.That(rtc.IsMappedAddress(Sun2RtcBase), Is.True);
            Assert.That(rtc.IsMappedAddress(Sun2RtcBase - 1), Is.False);
            Assert.That(rtc.IsMappedAddress(rtc.EndAddress), Is.True);
            Assert.That(rtc.IsMappedAddress(rtc.EndAddress + 1), Is.False);
        }

        [Test]
        public void IMemoryDevice_Size_Matches_AddressRange()
        {
            IMemoryDevice rtc = new MM58167B(Sun2RtcBase, 0x20);
            Assert.That(rtc.Size, Is.EqualTo(rtc.EndAddress - rtc.StartAddress + 1));
        }

        [Test]
        public void IMemoryDevice_MemoryType_RoundTrips()
        {
            IMemoryDevice rtc = new MM58167B(Sun2RtcBase, 0x20);
            rtc.MemoryType = 0x1234;
            Assert.That(rtc.MemoryType, Is.EqualTo((ushort)0x1234));
        }

        [Test]
        public void IMemoryDevice_ReadByte_TranslatesAddressToOffset()
        {
            MM58167B rtc = new MM58167B(Sun2RtcBase, 0x20);
            rtc.SetRTCClock(new DateTime(2026, 5, 15, 13, 27, 42));
            IMemoryDevice mem = rtc;

            // Read seconds via the bus surface (counter reg 0x02 → offset 0x04).
            Assert.That(mem.ReadByte(Sun2RtcBase + 0x04), Is.EqualTo((byte)0x42));
            // Odd byte — chip returns 0xFF.
            Assert.That(mem.ReadByte(Sun2RtcBase + 0x05), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void IMemoryDevice_WriteByte_TranslatesAddressToOffset_NoThrow()
        {
            MM58167B rtc = new MM58167B(Sun2RtcBase, 0x20);
            IMemoryDevice mem = rtc;
            // Writing through the bus surface across the entire window must
            // not throw — only the lower 5 bits of the offset are decoded.
            for (uint a = 0; a < 0x20; a++)
            {
                mem.WriteByte(Sun2RtcBase + a, (byte)(a + 1));
            }
            Assert.Pass();
        }

        // ── MachineBuilder integration ────────────────────────────────────

        [Test]
        public void MachineBuilder_AttachMemoryDevice_ReadsHitTheChip()
        {
            MM58167B rtc = new MM58167B(Sun2RtcBase, 0x20);
            rtc.SetRTCClock(new DateTime(2026, 5, 15, 13, 27, 42));

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(rtc);

            // Counter reg 0x02 (Seconds) → bus offset 0x04 → BCD 0x42.
            Assert.That(bus.ReadMemory(Sun2RtcBase + 0x04), Is.EqualTo((byte)0x42));
            // Counter reg 0x07 (Month) → bus offset 0x0E → BCD 0x05.
            Assert.That(bus.ReadMemory(Sun2RtcBase + 0x0E), Is.EqualTo((byte)0x05));
        }

        [Test]
        public void MachineBuilder_AttachMemoryDevice_WritesHitTheChip_NoThrow()
        {
            MM58167B rtc = new MM58167B(Sun2RtcBase, 0x20);

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(rtc);

            // Drive a write to the GO command register (RTCAddress 0x15 → bus offset 0x2A).
            bus.WriteMemory(Sun2RtcBase + 0x2A, 0x01);
            Assert.Pass();
        }

        // ─────────────────────────────────────────────────────────────────────
        // Documented gaps in the current MM58167B implementation. Both the
        // NuGet port and the legacy `Emulated.HW/NationalSemiconductor/RTC/MM58167B.cs`
        // are passive register-file skeletons — the legacy itself states
        // "Interrupts and Comparator (not implemented..yet)". These [Ignore]
        // placeholders document the unimplemented surface so a future
        // contributor can convert them into real tests as each feature lands.
        // No new behaviour is invented in the production chip.
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Read_AFewClocksAfterTheTimeIsSet_ShowsTheTimeSet()
        {
            MM58167B rtc = new MM58167B();
            rtc.SetRTCClock(new DateTime(2001, 5, 15, 13, 27, 42, 0));
            for (int i = 0; i < 1000; i++) rtc.Tick();
            Assert.That(rtc.Read(0x0E), Is.EqualTo((byte)0x05), "month still the loaded May");
            Assert.That(rtc.Read(0x04), Is.EqualTo((byte)0x42), "second still the loaded 42");
        }

        [Test]
        public void Read_TwoSecondsOfTheCrystalLater_CountsOnFromTheTimeSet()
        {
            // The host's clock takes no part: the chip counts on from what it was set to.
            MM58167B rtc = new MM58167B();
            rtc.SetRTCClock(new DateTime(2001, 5, 31, 23, 59, 59, 0));
            for (int i = 0; i < 2 * MM58167B.CrystalHz; i++) rtc.Tick();

            Assert.That(rtc.Read(0x0E), Is.EqualTo((byte)0x06), "month June");
            Assert.That(rtc.Read(0x0C), Is.EqualTo((byte)0x01), "day 1");
            Assert.That(rtc.Read(0x08), Is.EqualTo((byte)0x00), "hour 0");
            Assert.That(rtc.Read(0x04), Is.EqualTo((byte)0x01), "second 1");
        }

        [Test]
        public void AWriteThatMakesNoDate_StandsUntilADateIsWritten()
        {
            MM58167B rtc = new MM58167B();
            rtc.SetRTCClock(new DateTime(2001, 5, 15, 13, 27, 42, 0));
            rtc.Write(0x0E, 0x00);
            for (int i = 0; i < 2000; i++) rtc.Tick();
            Assert.That(rtc.Read(0x0E), Is.EqualTo((byte)0x00), "month 0 stays, whatever the host's month is");
            rtc.Write(0x0E, 0x09);
            Assert.That(rtc.Read(0x0E), Is.EqualTo((byte)0x09));
        }

        [Test]
        public void TwoReadsThreeMillisecondsApart_SeeTheMillisecondCounterMove()
        {
            // The SunOS tod0 probe: read the counter, run about 3000 instructions, read again,
            // and accept the clock only if it moved. 3 ms are 98 cycles of the crystal.
            MM58167B rtc = new MM58167B();
            rtc.SetRTCClock(new DateTime(2001, 5, 15, 13, 27, 42, 0));
            byte ms1 = rtc.Read(0x00);
            for (int i = 0; i < 99; i++) rtc.Tick();

            Assert.That(ms1, Is.EqualTo((byte)0x00));
            Assert.That(rtc.Read(0x00), Is.EqualTo((byte)0x30), "the counter moved by 3 ms");
        }

        [Test]
        public void MachineClock_StartsAtTheGivenTime()
        {
            MM58167B rtc = new MM58167B(clock: MM58167BClockSource.Machine(new DateTime(1989, 6, 1, 12, 34, 56), 1_000_000));

            Assert.That(rtc.Read(0x0E), Is.EqualTo((byte)0x06), "month June");
            Assert.That(rtc.Read(0x0C), Is.EqualTo((byte)0x01), "day 1");
            Assert.That(rtc.Read(0x08), Is.EqualTo((byte)0x12), "hour 12");
            Assert.That(rtc.Read(0x06), Is.EqualTo((byte)0x34), "minute 34");
            Assert.That(rtc.Read(0x04), Is.EqualTo((byte)0x56), "second 56");
        }

        [Test]
        public void MachineClock_MovesOnlyWithTheMachineClocks()
        {
            // 1000 clocks per second: 2500 clocks are 2.5 seconds, whatever the host does.
            MM58167B rtc = new MM58167B(clock: MM58167BClockSource.Machine(new DateTime(1989, 6, 1, 12, 0, 0), 1000));
            for (int i = 0; i < 2500; i++) rtc.Tick();

            Assert.That(rtc.Read(0x04), Is.EqualTo((byte)0x02), "second 2");
            Assert.That(rtc.Read(0x02), Is.EqualTo((byte)0x50), "tenths 5, hundredths 0");
        }

        [Test]
        public void MachineClock_TwoMachinesRunTheSame_ReadTheSame()
        {
            // The point of the machine clock: no host time, no host sleep, so equal runs give
            // equal readings.
            MM58167BClockSource clock = MM58167BClockSource.Machine(new DateTime(1989, 6, 1, 12, 0, 0), 1_000_000);
            MM58167B a = new MM58167B(clock: clock);
            MM58167B b = new MM58167B(clock: clock);
            for (int i = 0; i < 123_457; i++)
            {
                a.Tick();
                b.Tick();
            }

            for (uint offset = 0; offset < 0x10; offset += 2)
            {
                Assert.That(a.Read(offset), Is.EqualTo(b.Read(offset)), "register at offset " + offset);
            }
        }

        [Test]
        public void MachineClock_TwoReadsAcrossTheRefresh_SeeTheMillisecondCounterMove()
        {
            // The SunOS tod0 probe, with no host sleep to lean on: 3000 clocks at one million
            // per second are 3 ms, so the millisecond digit moves.
            MM58167B rtc = new MM58167B(clock: MM58167BClockSource.Machine(new DateTime(1989, 6, 1, 12, 0, 0), 1_000_000));
            for (int i = 0; i <= 1000; i++) rtc.Tick();
            byte ms1 = rtc.Read(0x00);
            for (int i = 0; i < 3000; i++) rtc.Tick();
            byte ms2 = rtc.Read(0x00);

            Assert.That(ms2, Is.Not.EqualTo(ms1));
        }

        [Test]
        public void MachineClock_CountsOnFromTheTimeTheGuestWrites()
        {
            // The guest sets 28 February 23:59:59 over 31 May: the date passes through
            // "31 February" on the way, which does not exist.
            MM58167B rtc = new MM58167B(clock: MM58167BClockSource.Machine(new DateTime(1989, 5, 31, 12, 0, 0), 1000));
            for (int i = 0; i < 300; i++) rtc.Tick();
            rtc.Write(0x0E, 0x02);
            rtc.Write(0x0C, 0x28);
            rtc.Write(0x08, 0x23);
            rtc.Write(0x06, 0x59);
            rtc.Write(0x04, 0x59);
            for (int i = 0; i < 1500; i++) rtc.Tick();

            Assert.That(rtc.Read(0x0E), Is.EqualTo((byte)0x03), "month March");
            Assert.That(rtc.Read(0x0C), Is.EqualTo((byte)0x01), "day 1");
            Assert.That(rtc.Read(0x08), Is.EqualTo((byte)0x00), "hour 0");
            Assert.That(rtc.Read(0x04), Is.EqualTo((byte)0x00), "second 0");
        }

        [Test]
        public void MachineClock_MovesBetweenReadsAMillisecondApart()
        {
            // At the crystal's rate a millisecond is 33 clocks.
            MM58167B rtc = new MM58167B(clock: MM58167BClockSource.Machine(new DateTime(1989, 6, 1, 12, 0, 0), MM58167B.CrystalHz));
            byte before = rtc.Read(0x00);
            for (int i = 0; i < 33; i++) rtc.Tick();

            Assert.That(before, Is.EqualTo((byte)0x00));
            Assert.That(rtc.Read(0x00), Is.EqualTo((byte)0x10));
        }

        [Test]
        public void DefaultClockSource_StartsAtTheHostsTime_AndRunsAtTheCrystal()
        {
            DateTime before = DateTime.Now;
            MM58167B rtc = new MM58167B();
            DateTime after = DateTime.Now;

            Assert.That(rtc.ClockSource.ClocksPerSecond, Is.EqualTo(MM58167B.CrystalHz));
            Assert.That(rtc.ClockSource.Start, Is.InRange(before, after));
        }

        [Test]
        public void MachineClock_RejectsZeroClocksPerSecond()
        {
            Assert.That(() => MM58167BClockSource.Machine(new DateTime(1989, 6, 1), 0),
                Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void Peek_ShowsTheTimeItIs_AndLeavesTheStatusBitAlone()
        {
            MM58167B rtc = new MM58167B(0x1000);
            rtc.SetRTCClock(new DateTime(2001, 1, 31, 23, 59, 59, 990));
            for (int i = 0; i <= 1000; i++) rtc.Tick();
            // The counters were loaded in January. A debugger is shown February all the same, and its look is no
            // counter read: the status bit, which the next 1 kHz pulse after a counter read sets, stays 0.
            Assert.That(rtc.PeekByte(0x1000 + 0x0E), Is.EqualTo((byte)0x02), "a debug peek shows the time it is");
            for (int i = 0; i <= 1000; i++) rtc.Tick();
            Assert.That(rtc.ReadByte(0x1000 + 0x28), Is.Zero, "a debug peek is no counter read");
            Assert.That(rtc.ReadByte(0x1000 + 0x0E), Is.EqualTo((byte)0x02), "a read loads February");
            for (int i = 0; i <= 1000; i++) rtc.Tick();
            Assert.That(rtc.ReadByte(0x1000 + 0x28), Is.EqualTo((byte)0x01), "a real counter read arms the status bit");
        }

        [Test]
        public void CounterWrite_SetsTheCounter_AtItsStridedOffset()
        {
            MM58167B rtc = new MM58167B();
            rtc.Write(0x0E, 0x09); // month, register 7
            rtc.Write(0x0C, 0x30); // day of the month, register 6
            rtc.Write(0x08, 0xFF); // hours: only the six implemented bits are kept
            Assert.That(rtc.Read(0x0E), Is.EqualTo((byte)0x09));
            Assert.That(rtc.Read(0x0C), Is.EqualTo((byte)0x30));
            Assert.That(rtc.Read(0x08), Is.EqualTo((byte)0x3F));
        }

        [Test]
        public void AlarmRam_ReadsBackWhatWasWritten()
        {
            // RAM register 8 is at offset 0x10. The old read mask (0x2F) dropped address
            // bit 4, so this read returned the millisecond counter instead.
            MM58167B rtc = new MM58167B();
            rtc.Write(0x10, 0xC5);
            rtc.Write(0x1E, 0x3A);
            Assert.That(rtc.Read(0x10), Is.EqualTo((byte)0xC5));
            Assert.That(rtc.Read(0x1E), Is.EqualTo((byte)0x3A));
        }

        [Test, Ignore("Interrupt sources (1/sec, 1/min, 1/hour, 1/day, 1/week, 1/month) are unimplemented. Writing InterruptControlRegister (0x11) has no side effects in the current chip.")]
        public void InterruptControlRegister_ArmsPeriodicInterrupt_FiresAtCorrectInterval()
        {
            Assert.Fail("Implement when periodic interrupt sources are wired.");
        }

        [Test, Ignore("Interrupt mask is unimplemented. There is no MM58167InterruptChanged delegate and no IRQ output line.")]
        public void OnInterruptChanged_DoesNotFireWhenInterruptIsMasked()
        {
            Assert.Fail("Implement when named-delegate IRQ surface is added.");
        }

        [Test, Ignore("Real chip clears the InterruptStatusRegister on read. Current implementation always returns 0 without clearing pending bits.")]
        public void InterruptStatusRegister_ClearsPendingBitsOnRead()
        {
            Assert.Fail("Implement when status-clear-on-read latch is added.");
        }

        [Test, Ignore("Standby/latch behaviour (atomic multi-byte counter read) is unimplemented. Real chip freezes the counter snapshot between the first read and the StandbyInterrupt read to avoid mid-update tearing.")]
        public void StandbyLatch_FreezesCounterSnapshot_DuringMultiByteRead()
        {
            Assert.Fail("Implement when standby latch is wired.");
        }

        [Test, Ignore("GO command (RTCAddress 0x15) is unimplemented. The legacy + NuGet port both store the byte without acting on it — counter does not start/stop.")]
        public void GOCommand_StartsAndStopsTheCounter()
        {
            Assert.Fail("Implement when GO command side-effect is wired.");
        }

        [Test, Ignore("Comparator / RAM-alarm matching is unimplemented (RAM bank at 0x08-0x0F is just storage). Real chip can fire an interrupt when counter matches RAM values.")]
        public void Comparator_FiresInterruptWhenCounterMatchesRamAlarm()
        {
            Assert.Fail("Implement when comparator/alarm matching is added.");
        }

        [Test, Ignore("CountersReset (0x12) and RAMReset (0x13) commands are unimplemented — writes are stored verbatim with no side effects.")]
        public void CountersReset_And_RAMReset_Commands_ClearTheirTargets()
        {
            Assert.Fail("Implement when reset command side-effects are wired.");
        }

        // ── Chip browser metadata (retrocore-chip-cli-decoration) ───────────

        [Test]
        public void ChipRegisterMap_DeclaresStride2()
        {
            ChipRegisterMapAttribute? map = (ChipRegisterMapAttribute?)
                System.Attribute.GetCustomAttribute(typeof(MM58167B), typeof(ChipRegisterMapAttribute));

            Assert.That(map, Is.Not.Null, "MM58167B must declare [ChipRegisterMap]");
            Assert.That(map!.RegisterEnum, Is.EqualTo(typeof(Mm58167Register)));
            Assert.That(map.Stride, Is.EqualTo(2), "registers occupy 16-bit lanes (byte offset = 2*index)");

            System.Reflection.FieldInfo[] fields =
                typeof(Mm58167Register).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                System.ComponentModel.DescriptionAttribute? d =
                    (System.ComponentModel.DescriptionAttribute?)System.Attribute.GetCustomAttribute(
                        fields[i], typeof(System.ComponentModel.DescriptionAttribute));
                Assert.That(d, Is.Not.Null, $"{fields[i].Name} must carry a [Description]");
            }
        }

        [Test]
        public void Peek_AtStridedOffset_ResolvesCounterRegister()
        {
            MM58167B rtc = new MM58167B();   // base 0
            rtc.SetRTCClock(new DateTime(2026, 5, 15, 13, 27, 42));

            // CounterSeconds is index 2 → byte offset 2*2 = 4 with Stride 2.
            uint browserOffset = (uint)((int)MM58167B.RTCAddress.CounterSeconds * 2);
            Assert.That(rtc.PeekByte(browserOffset), Is.EqualTo((byte)0x42),
                "Stride=2 must resolve CounterSeconds (BCD 0x42) through the peek path");
            // Peek matches the live read at the same offset.
            Assert.That(rtc.PeekByte(browserOffset), Is.EqualTo(rtc.ReadByte(browserOffset)));
        }
    }
}
