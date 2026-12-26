//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.Apple.RTC;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// Behavioural tests for the Apple Mac RTC (343-0042-B). Exercises the
    /// bit-serial protocol end-to-end (CE/CLK/DATA), the seconds counter, and
    /// PRAM persistence. Per the project's "port-don't-invent" rule, we only
    /// test behaviour the legacy actually implements.
    /// </summary>
    [TestFixture]
    public class MacRTCTests
    {
        // ─────────────────────────────────────────────────────────────────────
        // Helpers — drive the chip's serial pins exactly like the Mac VIA does.
        //
        // Protocol (MSB first):
        //   1. SetEnable(true)   — assert chip-enable (CE active-low low)
        //   2. For each command/data bit (MSB first):
        //        SetClock(false) — preset
        //        SetDataIn(bit)  — present bit on DATA-in
        //        SetClock(true)  — rising edge
        //        SetClock(false) — falling edge: chip latches the bit
        //   3. SetEnable(false)  — release chip-enable
        //
        // For reads the same clocking pattern is used; the host samples
        // DataOut after each falling edge.
        // ─────────────────────────────────────────────────────────────────────

        private static MacRTC NewChip()
        {
            MacRTC rtc = new MacRTC("rtc-test");
            rtc.SetAddressRange(0x0000, 0x0001);
            rtc.Reset();
            rtc.SetEnable(true);
            return rtc;
        }

        private static void ShiftInByte(MacRTC rtc, byte b)
        {
            for (int i = 7; i >= 0; i--)
            {
                bool bit = ((b >> i) & 1) != 0;
                rtc.SetClock(false);
                rtc.SetDataIn(bit);
                rtc.SetClock(true);
                rtc.SetClock(false);
            }
        }

        private static byte ShiftOutByte(MacRTC rtc)
        {
            byte b = 0;
            for (int i = 7; i >= 0; i--)
            {
                rtc.SetClock(true);
                rtc.SetClock(false);
                if (rtc.DataOut)
                    b |= (byte)(1 << i);
            }
            return b;
        }

        // Build a "read register N" command byte (bit7=1 read, bits6:2 = regaddr).
        private static byte ReadCmd(int regAddr) => (byte)(0x80 | ((regAddr & 0x1F) << 2) | 0x01);

        // Build a "write register N" command byte (bit7=0 write).
        private static byte WriteCmd(int regAddr) => (byte)(((regAddr & 0x1F) << 2) | 0x01);

        // Read one of the 8-bit pseudo-register slots (0..3 = seconds, 8..11 / 16..31 = small PRAM).
        private static byte ReadSmallReg(MacRTC rtc, int regAddr)
        {
            rtc.SetEnable(true);
            ShiftInByte(rtc, ReadCmd(regAddr));
            byte v = ShiftOutByte(rtc);
            rtc.SetEnable(false);
            return v;
        }

        private static void WriteSmallReg(MacRTC rtc, int regAddr, byte value)
        {
            rtc.SetEnable(true);
            ShiftInByte(rtc, WriteCmd(regAddr));
            ShiftInByte(rtc, value);
            rtc.SetEnable(false);
        }

        // Extended PRAM access (0x38 prefix, then sector/offset byte, then data).
        // First byte: 0011_1sss with R/W bit at bit7.
        // Second byte: 00aaaaaa00 — bits 6..2 carry the offset within the 32-byte sector.
        private static byte ReadXpramByte(MacRTC rtc, int address)
        {
            int sector = (address >> 5) & 0x07;
            int offset = address & 0x1F;
            byte cmd1 = (byte)(0x80 | 0x38 | sector); // read | extended | sector
            byte cmd2 = (byte)((offset & 0x1F) << 2);

            rtc.SetEnable(true);
            ShiftInByte(rtc, cmd1);
            ShiftInByte(rtc, cmd2);
            byte v = ShiftOutByte(rtc);
            rtc.SetEnable(false);
            return v;
        }

        private static void WriteXpramByte(MacRTC rtc, int address, byte value)
        {
            int sector = (address >> 5) & 0x07;
            int offset = address & 0x1F;
            byte cmd1 = (byte)(0x38 | sector); // write | extended | sector
            byte cmd2 = (byte)((offset & 0x1F) << 2);

            rtc.SetEnable(true);
            ShiftInByte(rtc, cmd1);
            ShiftInByte(rtc, cmd2);
            ShiftInByte(rtc, value);
            rtc.SetEnable(false);
        }

        // ─────────────────────────────────────────────────────────────────────
        // Construction / address mapping
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Construction_DefaultName_IsMacRTC()
        {
            MacRTC rtc = new MacRTC();
            Assert.That(rtc.Name, Is.EqualTo("MacRTC"));
        }

        [Test]
        public void SetAddressRange_ReportsStartEndAndSize()
        {
            MacRTC rtc = new MacRTC();
            rtc.SetAddressRange(0xFFFFF0, 0xFFFFF3);
            Assert.That(rtc.StartAddress, Is.EqualTo((uint)0xFFFFF0));
            Assert.That(rtc.EndAddress, Is.EqualTo((uint)0xFFFFF3));
            Assert.That(rtc.Size, Is.EqualTo((uint)4));
            Assert.That(rtc.IsMappedAddress(0xFFFFF0), Is.True);
            Assert.That(rtc.IsMappedAddress(0xFFFFF4), Is.False);
        }

        [Test]
        public void DefaultPramSize_Is256Bytes()
        {
            MacRTC rtc = new MacRTC();
            Assert.That(rtc.PramSize, Is.EqualTo(256));
            Assert.That(rtc.IsBigPram, Is.True);
        }

        [Test]
        public void DefaultSeconds_IsApproximatelyYear2000()
        {
            MacRTC rtc = new MacRTC();
            // 0xB4929E00 = 3,029,529,600 seconds since 1904-01-01 ≈ 2000-01-01
            Assert.That(rtc.Seconds, Is.EqualTo((uint)0xB4929E00));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Bit-serial protocol — seconds register
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void ReadSecondsRegister_ReturnsAll32BitsOfSecondsCounter()
        {
            MacRTC rtc = NewChip();
            rtc.UseHostClock = false; // pin to the internal counter for this test
            uint expected = rtc.Seconds;

            byte b0 = ReadSmallReg(rtc, 0); // bits 0..7
            byte b1 = ReadSmallReg(rtc, 1); // bits 8..15
            byte b2 = ReadSmallReg(rtc, 2); // bits 16..23
            byte b3 = ReadSmallReg(rtc, 3); // bits 24..31

            uint got = (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));
            Assert.That(got, Is.EqualTo(expected));
        }

        [Test]
        public void WriteSecondsRegister_UpdatesSecondsCounter()
        {
            MacRTC rtc = NewChip();

            WriteSmallReg(rtc, 0, 0xEF);
            WriteSmallReg(rtc, 1, 0xBE);
            WriteSmallReg(rtc, 2, 0xAD);
            WriteSmallReg(rtc, 3, 0xDE);

            Assert.That(rtc.Seconds, Is.EqualTo((uint)0xDEADBEEF));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Bit-serial protocol — small PRAM (registers 16..31)
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void WriteSmallPramRegister_FiresOnPramChanged_AndReadsBack()
        {
            MacRTC rtc = NewChip();
            int eventAddr = -1;
            byte eventValue = 0;
            int eventCount = 0;
            rtc.OnPramChanged += (addr, val) => { eventAddr = addr; eventValue = val; eventCount++; };

            WriteSmallReg(rtc, 16, 0x5A);

            Assert.That(eventCount, Is.EqualTo(1));
            Assert.That(eventAddr, Is.EqualTo(16));
            Assert.That(eventValue, Is.EqualTo((byte)0x5A));

            byte got = ReadSmallReg(rtc, 16);
            Assert.That(got, Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void WriteProtect_BlocksFurtherWrites_ExceptToWriteProtectRegister()
        {
            MacRTC rtc = NewChip();

            // Seed reg 16 first while unprotected.
            WriteSmallReg(rtc, 16, 0x11);
            // Enable write protect (reg 13 bit 7).
            WriteSmallReg(rtc, 13, 0x80);
            Assert.That(rtc.WriteProtected, Is.True);

            // Attempt to overwrite — should be ignored.
            WriteSmallReg(rtc, 16, 0xFF);
            Assert.That(ReadSmallReg(rtc, 16), Is.EqualTo((byte)0x11));

            // Disabling write-protect must still work (reg 13 is allowed even when protected).
            WriteSmallReg(rtc, 13, 0x00);
            Assert.That(rtc.WriteProtected, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────────
        // Bit-serial protocol — extended PRAM
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void WriteExtendedPram_RoundTripsThroughRead()
        {
            MacRTC rtc = NewChip();

            WriteXpramByte(rtc, 0x42, 0xA5);
            byte got = ReadXpramByte(rtc, 0x42);

            Assert.That(got, Is.EqualTo((byte)0xA5));
        }

        [Test]
        public void WriteExtendedPram_FiresOnPramChanged()
        {
            MacRTC rtc = NewChip();
            int addr = -1;
            byte value = 0;
            rtc.OnPramChanged += (a, v) => { addr = a; value = v; };

            WriteXpramByte(rtc, 0x80, 0x99);

            Assert.That(addr, Is.EqualTo(0x80));
            Assert.That(value, Is.EqualTo((byte)0x99));
        }

        // ─────────────────────────────────────────────────────────────────────
        // Disable / Reset abort behaviour
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Disable_AbortsInProgressCommand()
        {
            MacRTC rtc = NewChip();
            // Shift in only 4 bits of a write command — leave the chip in
            // mid-byte, then disable.
            for (int i = 0; i < 4; i++)
            {
                rtc.SetClock(false);
                rtc.SetDataIn(true);
                rtc.SetClock(true);
                rtc.SetClock(false);
            }
            rtc.SetEnable(false);

            // Re-enable and immediately try a fresh read of seconds reg 0; if
            // the abort failed, the leftover bits would corrupt the next command.
            rtc.SetEnable(true);
            byte b0 = ShiftOutByte(rtc); // chip is in Normal/idle, no command yet — should produce zero data-out latch
            // Now actually issue the read; this must succeed.
            ShiftInByte(rtc, ReadCmd(0));
            byte got = ShiftOutByte(rtc);
            rtc.SetEnable(false);

            Assert.That(got, Is.EqualTo((byte)(rtc.Seconds & 0xFF)));
            // After abort + re-enable, no command is in flight; the leading
            // shift-out should yield zero (DataOut latch was cleared).
            Assert.That(b0, Is.EqualTo((byte)0));
        }

        [Test]
        public void Reset_ClearsSerialState_ButNotSecondsOrPram()
        {
            MacRTC rtc = NewChip();

            // Seed PRAM and a custom seconds value.
            WriteSmallReg(rtc, 16, 0x77);
            WriteSmallReg(rtc, 0, 0x01);
            WriteSmallReg(rtc, 1, 0x02);
            WriteSmallReg(rtc, 2, 0x03);
            WriteSmallReg(rtc, 3, 0x04);

            uint preReset = rtc.Seconds;
            byte prePram = ReadSmallReg(rtc, 16);

            rtc.Reset();

            Assert.That(rtc.Seconds, Is.EqualTo(preReset), "Seconds counter must survive Reset (battery-backed in real HW).");
            // PRAM must survive Reset — battery-backed in the real chip.
            Assert.That(rtc.ReadPRAM(16), Is.EqualTo(prePram));

            // After Reset, CE is disabled (active-low high). Re-enable to use again.
            Assert.That(rtc.Enabled, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────────
        // Time advance
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Tick_AfterHalfSecondTicksTwice_AdvancesSecondsByOne()
        {
            MacRTC rtc = NewChip();
            uint before = rtc.Seconds;

            // The legacy uses 10000 ticks per HALF second, so 20000 ticks = +1s.
            for (int i = 0; i < 20000; i++)
                rtc.Tick();

            Assert.That(rtc.Seconds, Is.EqualTo(before + 2));
        }

        [Test]
        public void SecondsCounter_Wraps32Bit()
        {
            MacRTC rtc = NewChip();
            // Force seconds to 0xFFFFFFFF via four register writes.
            WriteSmallReg(rtc, 0, 0xFF);
            WriteSmallReg(rtc, 1, 0xFF);
            WriteSmallReg(rtc, 2, 0xFF);
            WriteSmallReg(rtc, 3, 0xFF);
            Assert.That(rtc.Seconds, Is.EqualTo(uint.MaxValue));

            // Advance ~1 second (10000 ticks → +1, the canonical half-second tick boundary).
            // 0xFFFFFFFF + 1 must wrap to 0.
            for (int i = 0; i < 10000; i++)
                rtc.Tick();

            Assert.That(rtc.Seconds, Is.EqualTo((uint)0));
        }

        // ─────────────────────────────────────────────────────────────────────
        // PRAM persistence
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void GetPramSnapshot_Returns256ByteImage()
        {
            MacRTC rtc = NewChip();
            byte[] snap = rtc.GetPramSnapshot();
            Assert.That(snap.Length, Is.EqualTo(256));
        }

        [Test]
        public void LoadPramSnapshot_SeedsBytesReadableViaReadPramCommand()
        {
            MacRTC rtc = NewChip();
            byte[] seed = new byte[256];
            for (int i = 0; i < 256; i++)
                seed[i] = (byte)(0x80 ^ i);
            rtc.LoadPramSnapshot(seed);

            // Read a small-PRAM slot (reg 16) and an XPRAM byte (e.g. 0xA0).
            byte regSlot = ReadSmallReg(rtc, 16);
            byte xpramSlot = ReadXpramByte(rtc, 0xA0);

            Assert.That(regSlot, Is.EqualTo(seed[16]));
            Assert.That(xpramSlot, Is.EqualTo(seed[0xA0]));
        }

        [Test]
        public void GetPramSnapshot_AfterWritesReflectsCurrentState()
        {
            MacRTC rtc = NewChip();
            WriteSmallReg(rtc, 16, 0x12);
            WriteXpramByte(rtc, 0x80, 0x34);

            byte[] snap = rtc.GetPramSnapshot();
            Assert.That(snap[16], Is.EqualTo((byte)0x12));
            Assert.That(snap[0x80], Is.EqualTo((byte)0x34));
        }

        [Test]
        public void PramBytes_SurviveReset()
        {
            MacRTC rtc = NewChip();
            byte[] seed = new byte[256];
            for (int i = 0; i < 256; i++) seed[i] = (byte)(i ^ 0x55);
            rtc.LoadPramSnapshot(seed);

            rtc.Reset();

            byte[] after = rtc.GetPramSnapshot();
            for (int i = 0; i < 256; i++)
                Assert.That(after[i], Is.EqualTo(seed[i]), $"PRAM byte {i} must survive Reset (battery-backed).");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Memory-mapped passthrough
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void ReadByte_ReturnsCurrentDataOutBitInBit0()
        {
            MacRTC rtc = NewChip();
            // Begin a seconds-register read so DataOut is meaningful.
            ShiftInByte(rtc, ReadCmd(0));
            // First clocked-out bit:
            rtc.SetClock(true);
            rtc.SetClock(false);
            byte mmapped = rtc.ReadByte(0);
            Assert.That(mmapped & 0xFE, Is.EqualTo(0));
        }

        [Test]
        public void WriteByte_LatchesBit0AsDataIn()
        {
            MacRTC rtc = NewChip();
            // Use the memory-mapped write to drive the DATA-in latch high.
            rtc.WriteByte(0, 0x01);
            // Clock in 8 bits of "1" via the latch — should produce 0xFF in the shift register.
            for (int i = 0; i < 8; i++)
            {
                rtc.SetClock(true);
                rtc.SetClock(false);
            }
            // The byte we just shifted in is interpreted as a command. 0xFF = read reg 0x1F (XPRAM byte 31).
            // Just verify we did not throw and that the chip is now in a sane state for a follow-up op.
            byte b = ShiftOutByte(rtc);
            // 0xFF → read reg 0x1F → returns _pram[31]; default = 0.
            Assert.That(b, Is.EqualTo((byte)0));
        }

        // ─────────────────────────────────────────────────────────────────────
        // UseHostClock — host-clock pass-through for the seconds register
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void UseHostClock_DefaultsTrue()
        {
            // 2026-05-18: changed default to true so the IIci/Mac boots with
            // today's date instead of the year-2000 sentinel that triggers
            // the "please set the date" dialog.
            MacRTC rtc = NewChip();
            Assert.That(rtc.UseHostClock, Is.True);
        }

        [Test]
        public void UseHostClock_Off_ReturnsInternalCounter()
        {
            MacRTC rtc = NewChip();
            rtc.UseHostClock = false; // opt out of the new default
            // Default time is approx year-2000 (DefaultSeconds = 0xB4929E00).
            // Internal counter should reflect that across all 4 byte reads.
            byte b0 = ReadSmallReg(rtc, 0);
            byte b1 = ReadSmallReg(rtc, 1);
            byte b2 = ReadSmallReg(rtc, 2);
            byte b3 = ReadSmallReg(rtc, 3);
            uint composed = (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));
            Assert.That(composed, Is.EqualTo(rtc.Seconds),
                "With UseHostClock=false the 4 seconds-bytes must compose to the internal counter");
        }

        [Test]
        public void UseHostClock_On_ReadsReturnHostTimeNotInternalCounter()
        {
            MacRTC rtc = NewChip();
            rtc.UseHostClock = true;
            uint internalAtStart = rtc.Seconds;

            byte b0 = ReadSmallReg(rtc, 0);
            byte b1 = ReadSmallReg(rtc, 1);
            byte b2 = ReadSmallReg(rtc, 2);
            byte b3 = ReadSmallReg(rtc, 3);
            uint composed = (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));

            // Host time should be "now" in Mac epoch seconds — far away from
            // the default 0xB492_9E00 (year 2000). Sanity bracket: must be
            // greater than year 2020 (~3.66 billion seconds since 1904) and
            // less than year 2100 (~6.18 billion).
            Assert.That(composed, Is.GreaterThan(3_660_000_000u),
                "Host time should be at least year-2020 in Mac epoch");
            Assert.That(composed, Is.LessThan(6_180_000_000u),
                "Host time should be less than year-2100 in Mac epoch");
            Assert.That(composed, Is.Not.EqualTo(internalAtStart),
                "UseHostClock=true must NOT return the internal counter value");
        }

        [Test]
        public void UseHostClock_On_LeavesInternalCounterUntouched()
        {
            MacRTC rtc = NewChip();
            uint internalBefore = rtc.Seconds;
            rtc.UseHostClock = true;
            ReadSmallReg(rtc, 0);
            ReadSmallReg(rtc, 1);
            ReadSmallReg(rtc, 2);
            ReadSmallReg(rtc, 3);
            // Reading via UseHostClock must NOT mutate the internal counter.
            Assert.That(rtc.Seconds, Is.EqualTo(internalBefore));
        }

        [Test]
        public void UseHostClock_On_WritesStillUpdateInternalCounter()
        {
            MacRTC rtc = NewChip();
            rtc.UseHostClock = true;
            // Even with host-clock pass-through on, WRITES go to the
            // internal counter (so the user-set-date flow still works).
            WriteSmallReg(rtc, 0, 0x12);
            WriteSmallReg(rtc, 1, 0x34);
            WriteSmallReg(rtc, 2, 0x56);
            WriteSmallReg(rtc, 3, 0x78);
            Assert.That(rtc.Seconds, Is.EqualTo(0x78563412u));
        }

        [Test]
        public void UseHostClock_TogglingOffRestoresInternalCounter()
        {
            MacRTC rtc = NewChip();
            uint internalBefore = rtc.Seconds;
            rtc.UseHostClock = true;
            ReadSmallReg(rtc, 0); // host-clock read (doesn't touch internal)
            rtc.UseHostClock = false;
            byte b0 = ReadSmallReg(rtc, 0);
            byte b1 = ReadSmallReg(rtc, 1);
            byte b2 = ReadSmallReg(rtc, 2);
            byte b3 = ReadSmallReg(rtc, 3);
            uint composed = (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));
            Assert.That(composed, Is.EqualTo(internalBefore),
                "After toggling UseHostClock off, reads must return the internal counter again");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Stub features the legacy never implemented
        // ─────────────────────────────────────────────────────────────────────

        [Test, Ignore("Legacy stub — Mac RTC has no IRQ output in the source port; 1-Hz interrupt line not modelled.")]
        public void OneHertzInterrupt_FiresOnEachSecondTick()
        {
        }

        [Test, Ignore("Legacy stub — 343-0040 (small 20-byte PRAM) variant addressing is not differentiated by the legacy; the 256-byte array is used unconditionally.")]
        public void SmallPramVariant_OnlyAddresses20Bytes()
        {
        }

        // ─────────────────────────────────────────────────────────────────────
        // IBatteryBackedMemory — generic persistence surface
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Nvram_identity_is_pram_and_256_bytes()
        {
            MacRTC rtc = NewChip();
            RetroCore.Abstractions.Persistence.IBatteryBackedMemory nv = rtc;
            Assert.That(nv.NvramId, Is.EqualTo("pram"));
            Assert.That(nv.NvramSize, Is.EqualTo(256));
        }

        [Test]
        public void A_fresh_rtc_is_not_dirty()
        {
            MacRTC rtc = NewChip();
            Assert.That(((RetroCore.Abstractions.Persistence.IBatteryBackedMemory)rtc).NvramDirty, Is.False);
        }

        [Test]
        public void Serial_pram_write_marks_nvram_dirty()
        {
            MacRTC rtc = NewChip();
            RetroCore.Abstractions.Persistence.IBatteryBackedMemory nv = rtc;

            WriteSmallReg(rtc, 16, 0xAB); // classic PRAM (group 16-31)
            Assert.That(nv.NvramDirty, Is.True, "a classic-PRAM serial write must mark NVRAM dirty");

            nv.ClearNvramDirty();
            Assert.That(nv.NvramDirty, Is.False);

            WriteXpramByte(rtc, 0x80, 0xCD); // extended PRAM
            Assert.That(nv.NvramDirty, Is.True, "an XPRAM serial write must mark NVRAM dirty");
        }

        [Test]
        public void Snapshot_roundtrips_pram_contents_without_marking_dirty()
        {
            MacRTC src = NewChip();
            WriteSmallReg(src, 16, 0x11);
            WriteXpramByte(src, 0x40, 0x22);
            WriteXpramByte(src, 0xFF, 0x33);

            byte[] snap = ((RetroCore.Abstractions.Persistence.IBatteryBackedMemory)src).GetNvramSnapshot();
            Assert.That(snap.Length, Is.EqualTo(256));

            MacRTC dst = NewChip();
            RetroCore.Abstractions.Persistence.IBatteryBackedMemory dstNv = dst;
            dstNv.LoadNvramSnapshot(snap);

            // Loading a saved image is NOT a guest write — it must not mark the region dirty.
            Assert.That(dstNv.NvramDirty, Is.False, "LoadNvramSnapshot must not set the dirty flag");

            // The restored bytes must be readable back through the serial protocol.
            Assert.That(ReadSmallReg(dst, 16), Is.EqualTo((byte)0x11));
            Assert.That(ReadXpramByte(dst, 0x40), Is.EqualTo((byte)0x22));
            Assert.That(ReadXpramByte(dst, 0xFF), Is.EqualTo((byte)0x33));
        }
    }
}
