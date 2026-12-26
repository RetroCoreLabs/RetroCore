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

namespace RetroCore.Chips.Mostek.Tests
{
    /// <summary>
    /// Functional tests for <see cref="Mostek48T02"/> — NVRAM round-trip,
    /// BCD time-of-day population, control-register WRITE/READ gating,
    /// MK48T08 size variant, and direct NVRAM-data access used for IDPROM
    /// seeding.
    /// </summary>
    [TestFixture]
    public class Mostek48T02Tests
    {
        const uint CLOCK_BASE_2K = 0x7F8;

        [Test]
        public void Construct_AllocatesRequestedSize_AndSeedsClock()
        {
            Mostek48T02 rtc = new Mostek48T02();
            Assert.That(rtc.NvramSize, Is.EqualTo(2048));
            // Month must be 1..12 (BCD 0x01..0x12)
            byte month = rtc.Read(CLOCK_BASE_2K + 6);
            Assert.That(month, Is.GreaterThanOrEqualTo((byte)0x01));
            Assert.That(month, Is.LessThanOrEqualTo((byte)0x12));
        }

        [Test]
        public void Nvram_RoundTrips_EveryByte_AcrossLowRegion()
        {
            Mostek48T02 rtc = new Mostek48T02();
            for (uint addr = 0; addr < CLOCK_BASE_2K; addr++)
            {
                rtc.Write(addr, (byte)(addr & 0xFF));
            }
            for (uint addr = 0; addr < CLOCK_BASE_2K; addr++)
            {
                Assert.That(rtc.Read(addr), Is.EqualTo((byte)(addr & 0xFF)));
            }
        }

        [Test]
        public void OutOfRange_Read_Returns0xFF_AndWrite_Ignored()
        {
            Mostek48T02 rtc = new Mostek48T02();
            rtc.Write(2048, 0x42);
            Assert.That(rtc.Read(2048), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void TimeRegisters_OnlyWritable_When_WriteBitSet()
        {
            Mostek48T02 rtc = new Mostek48T02();
            // Without WRITE bit set, write to seconds is dropped
            byte before = rtc.Read(CLOCK_BASE_2K + 1);
            rtc.Write(CLOCK_BASE_2K + 1, 0x42);
            // Reading triggers refresh from host clock if READ bit not set, so
            // assert that the explicit value did NOT survive.
            Assert.That(rtc.Read(CLOCK_BASE_2K + 1), Is.Not.EqualTo((byte)0x42));

            // With WRITE bit set, the write IS accepted; with READ also set, the
            // value is not overwritten on subsequent reads.
            rtc.Write(CLOCK_BASE_2K + 0, 0xC0); // CTRL = WRITE | READ
            rtc.Write(CLOCK_BASE_2K + 1, 0x42);
            Assert.That(rtc.Read(CLOCK_BASE_2K + 1), Is.EqualTo((byte)0x42));
        }

        [Test]
        public void ReadBit_FreezesClock_NoRefreshOnRead()
        {
            Mostek48T02 rtc = new Mostek48T02();
            rtc.Write(CLOCK_BASE_2K + 0, 0x40); // CTRL = READ
            // After freezing, write the seconds register through WRITE bit then re-freeze:
            rtc.Write(CLOCK_BASE_2K + 0, 0x80); // WRITE only
            rtc.Write(CLOCK_BASE_2K + 1, 0x33);
            rtc.Write(CLOCK_BASE_2K + 0, 0x40); // READ only
            Assert.That(rtc.Read(CLOCK_BASE_2K + 1), Is.EqualTo((byte)0x33));
        }

        [Test]
        public void SettingReadBit_LoadsTheCurrentTime()
        {
            // "After a halt is issued, the registers reflect the count; that is, the day, date,
            // and the time that were current at the moment the halt command was issued" (ST
            // M48T02 datasheet). 0x99 is no BCD second, so it can only survive if the set of
            // READ loaded nothing. The SS2 OpenBoot 2.9 TOD test only reads with READ set.
            Mostek48T02 rtc = new Mostek48T02();
            rtc.NvramData[CLOCK_BASE_2K + 1] = 0x99;
            rtc.Write(CLOCK_BASE_2K + 0, 0x40); // CTRL = READ
            byte sec = (byte)(rtc.Read(CLOCK_BASE_2K + 1) & 0x7F);
            Assert.That(sec, Is.Not.EqualTo((byte)0x19), "0x99 with the stop bit masked");
            Assert.That(sec >> 4, Is.LessThanOrEqualTo(5), "seconds tens digit 0..5");
            Assert.That(sec & 0x0F, Is.LessThanOrEqualTo(9));
        }

        [Test]
        public void ReadBitAlreadySet_DoesNotLoadAgain()
        {
            // Only the 0 to 1 change of READ issues a halt; a second store with READ set keeps
            // the registers as they were.
            Mostek48T02 rtc = new Mostek48T02();
            rtc.Write(CLOCK_BASE_2K + 0, 0x40);
            rtc.NvramData[CLOCK_BASE_2K + 1] = 0x99;
            rtc.Write(CLOCK_BASE_2K + 0, 0x40);
            Assert.That(rtc.Read(CLOCK_BASE_2K + 1), Is.EqualTo((byte)0x99));
        }

        [Test]
        public void WriteBitAlone_HaltsUpdates_SoAStoredZeroReadsBack()
        {
            // "Setting the WRITE Bit to a '1,' like the READ Bit, halts updates to the TIMEKEEPER
            // registers" (ST M48T02 datasheet). The SS2 OpenBoot 2.9 TOD bit test sets WRITE with
            // READ clear, stores 0 to each time register and wants 0 back.
            Mostek48T02 rtc = new Mostek48T02();
            rtc.Write(CLOCK_BASE_2K + 0, 0x80); // CTRL = WRITE
            for (uint reg = 1; reg < 8; reg++)
            {
                rtc.Write(CLOCK_BASE_2K + reg, 0x00);
                Assert.That(rtc.Read(CLOCK_BASE_2K + reg), Is.EqualTo((byte)0x00), $"register 0x{0x7F8 + reg:X3}");
            }
        }

        [Test]
        public void NvramData_ExposesBackingStore_ForIdpromSeed()
        {
            Mostek48T02 rtc = new Mostek48T02();
            byte[] mem = rtc.NvramData;
            Assert.That(mem.Length, Is.EqualTo(2048));
            mem[0x10] = 0xAB;
            Assert.That(rtc.Read(0x10), Is.EqualTo((byte)0xAB));
        }

        [Test]
        public void MK48T08_Variant_PlacesClock_AtTop_OfLargerNvram()
        {
            Mostek48T02 rtc = new Mostek48T02(nvramSize: 8192);
            Assert.That(rtc.NvramSize, Is.EqualTo(8192));
            // Clock now sits at 0x1FF8..0x1FFF
            byte month = rtc.Read(0x1FFE);
            Assert.That(month, Is.GreaterThanOrEqualTo((byte)0x01));
            Assert.That(month, Is.LessThanOrEqualTo((byte)0x12));
            // Last regular NVRAM byte (just below clock) must round-trip
            rtc.Write(0x1FF7, 0x77);
            Assert.That(rtc.Read(0x1FF7), Is.EqualTo((byte)0x77));
        }

        [Test]
        public void Year_Encoding_Is_BCD_Of_YearMinus1968()
        {
            Mostek48T02 rtc = new Mostek48T02();
            byte year = rtc.Read(CLOCK_BASE_2K + 7);
            int hostYear = DateTime.Now.Year;
            int expectedOffset = (hostYear - 1968) % 100;
            byte expectedBcd = (byte)(((expectedOffset / 10) << 4) | (expectedOffset % 10));
            Assert.That(year, Is.EqualTo(expectedBcd));
        }

        [Test]
        public void TimeRegisters_Are_BCD_Encoded()
        {
            // Freeze the clock so subsequent reads don't refresh from host time.
            Mostek48T02 rtc = new Mostek48T02();
            rtc.Write(CLOCK_BASE_2K + 0, 0x40); // CTRL = READ -> freeze
            byte sec = (byte)(rtc.Read(CLOCK_BASE_2K + 1) & 0x7F); // mask osc-stop bit
            byte min = rtc.Read(CLOCK_BASE_2K + 2);
            byte hour = rtc.Read(CLOCK_BASE_2K + 3);
            byte date = rtc.Read(CLOCK_BASE_2K + 5);

            // Each BCD nibble must be 0..9.
            Assert.That(sec >> 4, Is.LessThanOrEqualTo(5), "Seconds tens digit 0..5");
            Assert.That(sec & 0x0F, Is.LessThanOrEqualTo(9));
            Assert.That(min >> 4, Is.LessThanOrEqualTo(5));
            Assert.That(min & 0x0F, Is.LessThanOrEqualTo(9));
            Assert.That(hour >> 4, Is.LessThanOrEqualTo(2));
            Assert.That(hour & 0x0F, Is.LessThanOrEqualTo(9));
            Assert.That(date >> 4, Is.LessThanOrEqualTo(3));
            Assert.That(date & 0x0F, Is.LessThanOrEqualTo(9));
        }

        [Test]
        public void DayOfWeek_IsInRange1To7()
        {
            Mostek48T02 rtc = new Mostek48T02();
            byte dow = rtc.Read(CLOCK_BASE_2K + 4);
            Assert.That(dow, Is.GreaterThanOrEqualTo((byte)1));
            Assert.That(dow, Is.LessThanOrEqualTo((byte)7));
        }

        [Test]
        public void ClearingWrite_TransfersTheWrittenTimeToTheCounters()
        {
            // "Resetting the WRITE bit to a '0' then transfers the values of all time registers
            // (7F9h-7FFh) to the actual TIMEKEEPER counters" (ST M48T02/M48T12 datasheet, July
            // 2000, p.9). This test used to require the date to come back as the host's date
            // after WRITE was cleared, which is the opposite of that transfer.
            Mostek48T02 rtc = new Mostek48T02();
            rtc.Write(CLOCK_BASE_2K + 0, 0x80); // CTRL = WRITE
            rtc.Write(CLOCK_BASE_2K + 5, 0x15); // Date = 15
            rtc.Write(CLOCK_BASE_2K + 0, 0x00); // CTRL cleared: the date goes to the counters
            Assert.That(rtc.Read(CLOCK_BASE_2K + 5), Is.EqualTo((byte)0x15));

            rtc.Clock(new RetroCore.Abstractions.Scheduling.SchedulerTick(0, 0));
            Assert.That(rtc.Read(CLOCK_BASE_2K + 5), Is.EqualTo((byte)0x15),
                "the next once-a-second update copies the counters, which hold the written date");
        }

        [Test]
        public void OutOfRange_Write_DoesNotCorruptInRangeData()
        {
            Mostek48T02 rtc = new Mostek48T02();
            rtc.Write(0x100, 0x55);
            rtc.Write(2048, 0xFF);
            rtc.Write(uint.MaxValue, 0xFF);
            Assert.That(rtc.Read(0x100), Is.EqualTo((byte)0x55));
        }

        [Test]
        public void ControlRegister_Itself_Is_Always_Writable()
        {
            // The CTRL register at offset 0 of the clock area is writable
            // even with WRITE clear (it's how you arm the WRITE/READ bits).
            Mostek48T02 rtc = new Mostek48T02();
            rtc.Write(CLOCK_BASE_2K + 0, 0x80);
            Assert.That(rtc.Read(CLOCK_BASE_2K + 0), Is.EqualTo((byte)0x80));
            rtc.Write(CLOCK_BASE_2K + 0, 0x40);
            Assert.That(rtc.Read(CLOCK_BASE_2K + 0), Is.EqualTo((byte)0x40));
        }

        [Test]
        public void NvramData_Equals_Length_NvramSize()
        {
            Mostek48T02 small = new Mostek48T02();
            Mostek48T02 large = new Mostek48T02(nvramSize: 8192);
            Assert.That(small.NvramData.Length, Is.EqualTo(small.NvramSize));
            Assert.That(large.NvramData.Length, Is.EqualTo(large.NvramSize));
        }

        [Test]
        public void MK48T08_Variant_GeneralNvram_RoundTrips_Below_ClockArea()
        {
            // 8 KB variant clock sits at 0x1FF8..0x1FFF; everything below is plain NVRAM.
            Mostek48T02 rtc = new Mostek48T02(nvramSize: 8192);
            for (uint addr = 0x800; addr < 0x900; addr++)
                rtc.Write(addr, (byte)(addr & 0xFF));
            for (uint addr = 0x800; addr < 0x900; addr++)
                Assert.That(rtc.Read(addr), Is.EqualTo((byte)(addr & 0xFF)));
        }

        // ── IMemoryDevice bus-attach surface ───────────────────────────────

        const uint NvramBase = 0xF2000000;

        [Test]
        public void IMemoryDevice_AddressRange_BoundariesAreCorrect_2K()
        {
            IMemoryDevice rtc = new Mostek48T02(startAddress: NvramBase);
            Assert.That(rtc.StartAddress, Is.EqualTo(NvramBase));
            Assert.That(rtc.EndAddress, Is.EqualTo(NvramBase + 0x7FFu));
            Assert.That(rtc.IsMappedAddress(NvramBase), Is.True);
            Assert.That(rtc.IsMappedAddress(NvramBase - 1), Is.False);
            Assert.That(rtc.IsMappedAddress(rtc.EndAddress), Is.True);
            Assert.That(rtc.IsMappedAddress(rtc.EndAddress + 1), Is.False);
        }

        [Test]
        public void IMemoryDevice_AddressRange_BoundariesAreCorrect_8K()
        {
            IMemoryDevice rtc = new Mostek48T02(nvramSize: 8192, startAddress: NvramBase);
            Assert.That(rtc.Size, Is.EqualTo(8192u));
            Assert.That(rtc.EndAddress, Is.EqualTo(NvramBase + 0x1FFFu));
        }

        [Test]
        public void IMemoryDevice_Size_Matches_AddressRange()
        {
            IMemoryDevice rtc = new Mostek48T02(startAddress: NvramBase);
            Assert.That(rtc.Size, Is.EqualTo(rtc.EndAddress - rtc.StartAddress + 1));
        }

        [Test]
        public void IMemoryDevice_ReadByte_WriteByte_RoundTrip_MatchesOffsetSurface()
        {
            Mostek48T02 rtc = new Mostek48T02(startAddress: NvramBase);
            IMemoryDevice mem = rtc;

            // Plain NVRAM byte (below clock area) — write through the bus surface,
            // confirm both surfaces agree.
            mem.WriteByte(NvramBase + 0x100, 0xAB);
            Assert.That(rtc.Read(0x100), Is.EqualTo((byte)0xAB));
            Assert.That(mem.ReadByte(NvramBase + 0x100), Is.EqualTo((byte)0xAB));
        }

        [Test]
        public void MachineBuilder_AttachMemoryDevice_ReadsAndWrites_Hit_TheChip()
        {
            Mostek48T02 rtc = new Mostek48T02(startAddress: NvramBase);

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Build();
            bus.AttachMemoryDevice(rtc);

            // Plain NVRAM round-trip through the bus.
            bus.WriteMemory(NvramBase + 0x42, 0x5A);
            Assert.That(rtc.Read(0x42), Is.EqualTo((byte)0x5A));
            Assert.That(bus.ReadMemory(NvramBase + 0x42), Is.EqualTo((byte)0x5A));
        }

        // ── [ChipRegisterMap] decoration ─────────────────────────────────

        [Test]
        public void ChipRegisterMap_PointsAt_ClockRegisterEnum_WithBaseOffset_0x7F8()
        {
            // 2KB variant: clock window at 0x7F8..0x7FF inside the chip's
            // memory map. The Cli chip browser resolves a register's byte
            // offset as BaseOffset + (int)enumValue.
            object[] maps = typeof(Mostek48T02).GetCustomAttributes(typeof(ChipRegisterMapAttribute), false);
            Assert.That(maps, Has.Length.EqualTo(1));
            ChipRegisterMapAttribute m = (ChipRegisterMapAttribute)maps[0];
            Assert.That(m.RegisterEnum, Is.EqualTo(typeof(Mostek48TxxClockRegister)));
            Assert.That(m.BaseOffset, Is.EqualTo(0x7F8));
            Assert.That(m.Stride, Is.EqualTo(1));
        }

        [Test]
        public void PeekByte_ClockRegister_DoesNotRefreshFromHostTime()
        {
            // The chip browser's --peek path MUST be side-effect free. The
            // chip's own Read() refreshes seconds..year from DateTime.Now on
            // every read when control's READ-freeze bit is clear; the
            // PeekByte override is required to skip that.
            const uint NvramBase = 0xF2000000;
            Mostek48T02 rtc = new Mostek48T02(startAddress: NvramBase);

            // Stamp a sentinel byte into the seconds slot through direct NVRAM
            // access (the only way to set a value Read() would otherwise
            // overwrite).
            rtc.NvramData[CLOCK_BASE_2K + 1] = 0xAB;

            byte peeked = ((IMemoryDevice)rtc).PeekByte(NvramBase + CLOCK_BASE_2K + 1);
            Assert.That(peeked, Is.EqualTo((byte)0xAB),
                "PeekByte must return the stored snapshot verbatim; no refresh from host time.");

            // A read is not an update either: "The eight clock bytes are not the actual clock
            // counters themselves; they are memory locations" that a control circuit "updates
            // with current information once per second" (ST M48T02/M48T12 datasheet, July 2000,
            // p.3). This test used to require a read to replace the sentinel with the host's
            // seconds. The once-a-second update does replace it.
            Assert.That(rtc.Read(CLOCK_BASE_2K + 1), Is.EqualTo((byte)0xAB));
            rtc.Clock(new RetroCore.Abstractions.Scheduling.SchedulerTick(0, 0));
            Assert.That(rtc.Read(CLOCK_BASE_2K + 1), Is.Not.EqualTo((byte)0xAB),
                "the update copies the counted seconds over the sentinel");
        }

        [Test]
        public void PeekByte_NvramSlot_ReturnsStoredByte()
        {
            // PeekByte path also covers the plain NVRAM region — must be a
            // straight array read with no synthetic behaviour.
            const uint NvramBase = 0xF2000000;
            Mostek48T02 rtc = new Mostek48T02(startAddress: NvramBase);
            rtc.NvramData[0x100] = 0x42;

            byte peeked = ((IMemoryDevice)rtc).PeekByte(NvramBase + 0x100);
            Assert.That(peeked, Is.EqualTo((byte)0x42));
        }

        [Test]
        public void PeekByte_OutOfRange_Returns_0xFF()
        {
            const uint NvramBase = 0xF2000000;
            Mostek48T02 rtc = new Mostek48T02(startAddress: NvramBase);
            byte peeked = ((IMemoryDevice)rtc).PeekByte(NvramBase + 2048);
            Assert.That(peeked, Is.EqualTo((byte)0xFF));
        }
    }
}
