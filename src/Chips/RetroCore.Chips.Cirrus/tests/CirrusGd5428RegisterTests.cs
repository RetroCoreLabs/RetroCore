//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Every expected value here is from the Cirrus Logic CL-GD542X Technical Reference Manual,
// January 1994 (the TRM); page numbers in the test names' comments.
//

using NUnit.Framework;

namespace RetroCore.Chips.Cirrus.Tests
{
    /// <summary>
    /// The CL-GD5428's register groups: unlock, chip ID, the Sequencer, Graphics Controller and
    /// CRT controller extensions, the cursor position index bits and the hidden DAC register.
    /// </summary>
    [TestFixture]
    public class CirrusGd5428RegisterTests
    {
        internal const uint SeqIndex = 0x3C4;
        internal const uint SeqData = 0x3C5;
        internal const uint PelMask = 0x3C6;
        internal const uint DacWriteIndex = 0x3C8;
        internal const uint GfxIndex = 0x3CE;
        internal const uint GfxData = 0x3CF;
        internal const uint CrtcIndex = 0x3D4;
        internal const uint CrtcData = 0x3D5;

        // ── SR6: unlock (TRM 9-5) ──

        [Test]
        public void Sr6_Write12h_ReadsBack12h_AndUnlocks()
        {
            CirrusGd5428 chip = new CirrusGd5428();
            Assert.That(ReadSeq(chip, 0x06), Is.EqualTo(0x0F), "reset state: locked, reads 0Fh");
            WriteSeq(chip, 0x06, 0x12);
            Assert.That(ReadSeq(chip, 0x06), Is.EqualTo(0x12));
            Assert.That(chip.ExtensionsUnlocked, Is.True);
        }

        [TestCase(0xFA)] // 1111 1010: the don't-care bits 7:5 and 3 set
        [TestCase(0x1A)] // 0001 1010: bit 3 set
        [TestCase(0xF2)] // 1111 0010: bits 7:5 set
        public void Sr6_AnyValueOfThePattern_xxx1x010_Unlocks(int value)
        {
            CirrusGd5428 chip = new CirrusGd5428();
            WriteSeq(chip, 0x06, (byte)value);
            Assert.That(ReadSeq(chip, 0x06), Is.EqualTo(0x12), "it reads 00010010 whatever was written");
        }

        [TestCase(0x00)]
        [TestCase(0x02)] // bit 4 clear
        [TestCase(0x13)] // bit 0 set
        [TestCase(0x16)] // bit 2 set
        [TestCase(0x10)] // bit 1 clear
        public void Sr6_AnyOtherValue_ReadsBack0Fh_AndLocks(int value)
        {
            CirrusGd5428 chip = Unlocked();
            WriteSeq(chip, 0x06, (byte)value);
            Assert.That(ReadSeq(chip, 0x06), Is.EqualTo(0x0F));
            Assert.That(chip.ExtensionsUnlocked, Is.False);
        }

        [Test]
        public void ExtensionRegisters_AreNeitherWrittenNorRead_WhileLocked()
        {
            CirrusGd5428 chip = new CirrusGd5428();
            WriteSeq(chip, 0x09, 0x5A);          // SR9 scratch pad, locked: not written
            WriteGfx(chip, 0x09, 0x33);          // GR9 offset 0, locked
            WriteCrtc(chip, 0x19, 0x44);         // CR19 interlace end, locked
            Assert.That(ReadSeq(chip, 0x09), Is.EqualTo(0xFF), "locked: the chip looks like a VGA with no SR9");
            Assert.That(ReadCrtc(chip, 0x27), Is.EqualTo(0xFF), "locked: no chip ID either");

            WriteSeq(chip, 0x06, 0x12);
            Assert.That(ReadSeq(chip, 0x09), Is.EqualTo(0x00), "the locked write did not land");
            Assert.That(ReadGfx(chip, 0x09), Is.EqualTo(0x00));
            Assert.That(ReadCrtc(chip, 0x19), Is.EqualTo(0x00));

            WriteSeq(chip, 0x09, 0x5A);
            WriteGfx(chip, 0x09, 0x33);
            WriteCrtc(chip, 0x19, 0x44);
            Assert.That(ReadSeq(chip, 0x09), Is.EqualTo(0x5A));
            Assert.That(ReadGfx(chip, 0x09), Is.EqualTo(0x33));
            Assert.That(ReadCrtc(chip, 0x19), Is.EqualTo(0x44));

            WriteSeq(chip, 0x06, 0x00);
            Assert.That(ReadSeq(chip, 0x09), Is.EqualTo(0xFF), "locked again: hidden again");
        }

        // ── CR27: chip ID (TRM 9-71) ──

        [Test]
        public void Cr27_ReadsTheCLGD5428Id_100110_InBits7To2()
        {
            CirrusGd5428 chip = Unlocked();
            byte id = ReadCrtc(chip, 0x27);
            Assert.That(id >> 2, Is.EqualTo(0x26), "CL-GD5428 = 100110");
            Assert.That(id >> 2, Is.Not.EqualTo(0x24), "not the CL-GD5426");
            Assert.That(id >> 2, Is.Not.EqualTo(0x27), "not the CL-GD5429");
        }

        [Test]
        public void Cr27_IsReadOnly()
        {
            CirrusGd5428 chip = Unlocked();
            WriteCrtc(chip, 0x27, 0x00);
            Assert.That(ReadCrtc(chip, 0x27) >> 2, Is.EqualTo(0x26));
        }

        [Test]
        public void TrmIdentificationRoutine_FindsACLGD5428()
        {
            // TRM D1-18/D1-19, "Determining if VGA Controller is a CL-GD542X": unlock with SR6 = 12h,
            // read it back, then read CR27, shift right twice, compare with 26h for the 5428.
            CirrusGd5428 chip = new CirrusGd5428();
            chip.WritePort(SeqIndex, 0x06);
            chip.WritePort(SeqData, 0x12);
            Assert.That(chip.ReadPort(SeqData), Is.EqualTo(0x12));
            chip.WritePort(CrtcIndex, 0x27);
            int al = chip.ReadPort(CrtcData);
            al >>= 2;
            Assert.That(al, Is.EqualTo(0x26));
        }

        // ── Sequencer extensions (TRM 9-6 to 9-28) ──

        [Test]
        public void Sequencer_ResetValues_AreTheTrms()
        {
            CirrusGd5428 chip = Unlocked();
            // VCLK numerators and denominators at reset (TRM 9-11).
            Assert.That(ReadSeq(chip, 0x0B), Is.EqualTo(0x66));
            Assert.That(ReadSeq(chip, 0x0C), Is.EqualTo(0x5B));
            Assert.That(ReadSeq(chip, 0x0D), Is.EqualTo(0x45));
            Assert.That(ReadSeq(chip, 0x0E), Is.EqualTo(0x7E));
            Assert.That(ReadSeq(chip, 0x1B), Is.EqualTo(0x3B));
            Assert.That(ReadSeq(chip, 0x1C), Is.EqualTo(0x2F));
            Assert.That(ReadSeq(chip, 0x1D), Is.EqualTo(0x30));
            Assert.That(ReadSeq(chip, 0x1E), Is.EqualTo(0x33));
            Assert.That(ReadSeq(chip, 0x07), Is.EqualTo(0x00), "SR7 resets to a standard VGA");
        }

        [Test]
        public void Sr17_BusTypeBits_ReadIsa_AndAreReadOnly()
        {
            CirrusGd5428 chip = Unlocked();
            Assert.That((ReadSeq(chip, 0x17) >> 3) & 0x07, Is.EqualTo(0x07), "CF[14,7,5] = 111 is the ISA bus (TRM 3-37)");
            Assert.That(ReadSeq(chip, 0x17) & 0x01, Is.EqualTo(0x01), "bit 0 resets to 1 (TRM 9-21)");
            WriteSeq(chip, 0x17, 0x00);
            Assert.That(ReadSeq(chip, 0x17), Is.EqualTo(0x38), "bits 5:3 stay; bit 0 is writable");
        }

        [Test]
        public void Srf_Bits2To0_AreReadOnly_TheRestWritable()
        {
            CirrusGd5428 chip = Unlocked();
            WriteSeq(chip, 0x0F, 0x98);
            Assert.That(ReadSeq(chip, 0x0F), Is.EqualTo(0x9F), "bits 7:3 as written, bits 2:0 the pins (TRM 9-12)");
            WriteSeq(chip, 0x0F, 0x00);
            Assert.That(ReadSeq(chip, 0x0F) & 0x07, Is.EqualTo(0x07));
        }

        [Test]
        public void Sr10_CursorX_TakesItsLowThreeBitsFromIndexBits7To5()
        {
            CirrusGd5428 chip = Unlocked();
            // TRM 9-14: OUT DX,AX with DX = 3C4h, AX[15:5] = the offset, AX[4:0] = 10000.
            int x = 0x4D5;
            ushort ax = (ushort)((x << 5) | 0x10);
            chip.WritePort(SeqIndex, (byte)ax);
            chip.WritePort(SeqData, (byte)(ax >> 8));
            Assert.That(chip.CursorX, Is.EqualTo(x));
            Assert.That(chip.ReadPort(SeqIndex), Is.EqualTo((byte)ax), "3C4h reads back the stored three bits");
        }

        [Test]
        public void Sr10_IndexWriteWithoutData_DoesNotChangeTheStoredBits()
        {
            CirrusGd5428 chip = Unlocked();
            chip.WritePort(SeqIndex, 0xB0);   // index 10h, bits 7:5 = 101
            chip.WritePort(SeqData, 0x20);
            chip.WritePort(SeqIndex, 0x10);   // index 10h, bits 7:5 = 000, no data write
            Assert.That(chip.ReadPort(SeqIndex), Is.EqualTo(0xB0), "TRM 9-14: a read of 3C4 returns the previously stored three bits");
            Assert.That(chip.CursorX, Is.EqualTo((0x20 << 3) | 5));
        }

        [Test]
        public void Sr11_CursorY_TakesItsLowThreeBitsFromIndexBits7To5()
        {
            CirrusGd5428 chip = Unlocked();
            int y = 0x123;
            ushort ax = (ushort)((y << 5) | 0x11);
            chip.WritePort(SeqIndex, (byte)ax);
            chip.WritePort(SeqData, (byte)(ax >> 8));
            Assert.That(chip.CursorY, Is.EqualTo(y));
        }

        [Test]
        public void Sr7_LinearWindow_StopsLoudly()
        {
            CirrusGd5428 chip = Unlocked();
            chip.WritePort(SeqIndex, 0x07);
            Assert.Throws<CirrusNotModeledException>(() => chip.WritePort(SeqData, 0xE1));
        }

        [Test]
        public void Sr12_CursorAttributesHold_AndTurnTheCursorOn()
        {
            CirrusGd5428 chip = Unlocked();
            WriteSeq(chip, 0x12, 0x86);   // overscan protect, DAC extended colours, 64x64, cursor off
            Assert.That(ReadSeq(chip, 0x12), Is.EqualTo(0x86));
            Assert.That(chip.CursorEnabled, Is.False);
            Assert.That(chip.CursorSize, Is.EqualTo(64));
            WriteSeq(chip, 0x12, 0x01);
            Assert.That(chip.CursorEnabled, Is.True);
            Assert.That(chip.CursorSize, Is.EqualTo(32));
        }

        // ── Graphics Controller extensions (TRM 9-29 to 9-63) ──

        [Test]
        public void Gr_IndexIsSixBits_AndReadsBack()
        {
            CirrusGd5428 chip = Unlocked();
            chip.WritePort(GfxIndex, 0xE7);
            Assert.That(chip.ReadPort(GfxIndex), Is.EqualTo(0x27), "bits 5:0 (TRM 7-3)");
        }

        [Test]
        public void Gr_ExtensionAboveIndexF_DoesNotFallIntoAVgaRegister()
        {
            CirrusGd5428 chip = Unlocked();
            WriteGfx(chip, 0x08, 0xFF);   // GR8 bit mask
            WriteGfx(chip, 0x18, 0x00);   // no such register; a 4-bit index would hit GR8
            Assert.That(ReadGfx(chip, 0x08), Is.EqualTo(0xFF));
        }

        [Test]
        public void Gr_BltRegisters_HoldTheirValues()
        {
            CirrusGd5428 chip = Unlocked();
            for (int index = 0x20; index <= 0x2E; index++)
            {
                if (index == 0x2B) continue;
                WriteGfx(chip, (byte)index, (byte)(index ^ 0xA5));
            }
            Assert.That(ReadGfx(chip, 0x20), Is.EqualTo(0x20 ^ 0xA5));
            Assert.That(ReadGfx(chip, 0x2E), Is.EqualTo(0x2E ^ 0xA5));
        }

        [Test]
        public void Grc_ColourKey_ResetsToFFh()
        {
            CirrusGd5428 chip = Unlocked();
            Assert.That(ReadGfx(chip, 0x0C), Is.EqualTo(0xFF), "TRM 9-34 reset state");
            Assert.That(ReadGfx(chip, 0x0D), Is.EqualTo(0x00), "TRM 9-35 reset state");
        }

        // ── CRT controller extensions (TRM 9-64 to 9-71) ──

        [Test]
        public void Cr1b_HoldsItsValue_AndCr25IsReadOnly()
        {
            CirrusGd5428 chip = Unlocked();
            WriteCrtc(chip, 0x1B, 0x32);
            Assert.That(ReadCrtc(chip, 0x1B), Is.EqualTo(0x32));
            WriteCrtc(chip, 0x25, 0x77);
            Assert.That(ReadCrtc(chip, 0x25), Is.EqualTo(0x00));
        }

        // ── Hidden DAC register (TRM 9-72) ──

        [Test]
        public void HiddenDac_IsReachedAfterFourReadsOf3C6()
        {
            CirrusGd5428 chip = Unlocked();
            chip.WritePort(PelMask, 0xFF);
            for (int i = 0; i < 4; i++)
            {
                Assert.That(chip.ReadPort(PelMask), Is.EqualTo(0xFF), "the four dummy reads return the pixel mask");
            }
            chip.WritePort(PelMask, 0xE1);
            Assert.That(chip.HiddenDac, Is.EqualTo(0xE1));
            Assert.That(chip.ReadPort(PelMask), Is.EqualTo(0xFF), "the write reset the counter: this is the pixel mask again");
        }

        /// <summary>
        /// SR16 resets to F0h (TRM 1995 edition 9-19: bits 7:4 = 1, bits 3:0 = 0).
        /// </summary>
        [Test]
        public void Sr16_ResetsToF0h()
        {
            CirrusGd5428 chip = Unlocked();
            Assert.That(ReadSeq(chip, 0x16), Is.EqualTo(0xF0));
        }

        /// <summary>
        /// The TRM gives the way in with no lock (9-80 and B6-1 of the 1995 edition): four reads
        /// of 3C6h reach the hidden DAC register with the extensions still locked.
        /// </summary>
        [Test]
        public void HiddenDac_IsReachedWithTheExtensionsLocked()
        {
            CirrusGd5428 chip = Unlocked();
            WriteSeq(chip, 0x06, 0x00);
            Assert.That(chip.ExtensionsUnlocked, Is.False);
            for (int i = 0; i < 4; i++)
            {
                chip.ReadPort(PelMask);
            }
            chip.WritePort(PelMask, 0xC9);
            Assert.That(chip.HiddenDac, Is.EqualTo(0xC9));
        }

        [Test]
        public void HiddenDac_ThreeReadsAreNotEnough()
        {
            CirrusGd5428 chip = Unlocked();
            chip.WritePort(PelMask, 0xFF);
            chip.ReadPort(PelMask);
            chip.ReadPort(PelMask);
            chip.ReadPort(PelMask);
            chip.WritePort(PelMask, 0x0F);
            Assert.That(chip.HiddenDac, Is.EqualTo(0x00));
        }

        [Test]
        public void HiddenDac_OnTheCLGD5428_ReadsDoNotLockIt()
        {
            CirrusGd5428 chip = Unlocked();
            for (int i = 0; i < 4; i++) chip.ReadPort(PelMask);
            chip.WritePort(PelMask, 0xC5);
            for (int i = 0; i < 4; i++) chip.ReadPort(PelMask);
            Assert.That(chip.ReadPort(PelMask), Is.EqualTo(0xC5));
            Assert.That(chip.ReadPort(PelMask), Is.EqualTo(0xC5), "TRM 9-72: for the CL-GD5428 only, reads from 3C6 do not lock the hidden DAC register");
        }

        [Test]
        public void HiddenDac_AnotherDacPortInBetween_StartsTheCountAgain()
        {
            CirrusGd5428 chip = Unlocked();
            chip.WritePort(PelMask, 0xFF);
            chip.ReadPort(PelMask);
            chip.ReadPort(PelMask);
            chip.WritePort(DacWriteIndex, 0x00);
            chip.ReadPort(PelMask);
            chip.ReadPort(PelMask);
            chip.WritePort(PelMask, 0x0F);
            Assert.That(chip.HiddenDac, Is.EqualTo(0x00));
        }

        [Test]
        public void HiddenDac_ResetsToVgaMode()
        {
            CirrusGd5428 chip = Unlocked();
            for (int i = 0; i < 4; i++) chip.ReadPort(PelMask);
            chip.WritePort(PelMask, 0xE1);
            chip.Reset();
            Assert.That(chip.HiddenDac, Is.EqualTo(0x00), "cleared to all zeroes at RESET");
            Assert.That(chip.ExtensionsUnlocked, Is.False);
        }

        // ── Helpers ──

        internal static CirrusGd5428 Unlocked()
        {
            CirrusGd5428 chip = new CirrusGd5428();
            WriteSeq(chip, 0x06, 0x12);
            return chip;
        }

        internal static void WriteSeq(CirrusGd5428 chip, byte index, byte value)
        {
            chip.WritePort(SeqIndex, index);
            chip.WritePort(SeqData, value);
        }

        internal static byte ReadSeq(CirrusGd5428 chip, byte index)
        {
            chip.WritePort(SeqIndex, index);
            return chip.ReadPort(SeqData);
        }

        internal static void WriteGfx(CirrusGd5428 chip, byte index, byte value)
        {
            chip.WritePort(GfxIndex, index);
            chip.WritePort(GfxData, value);
        }

        internal static byte ReadGfx(CirrusGd5428 chip, byte index)
        {
            chip.WritePort(GfxIndex, index);
            return chip.ReadPort(GfxData);
        }

        internal static void WriteCrtc(CirrusGd5428 chip, byte index, byte value)
        {
            chip.WritePort(CrtcIndex, index);
            chip.WritePort(CrtcData, value);
        }

        internal static byte ReadCrtc(CirrusGd5428 chip, byte index)
        {
            chip.WritePort(CrtcIndex, index);
            return chip.ReadPort(CrtcData);
        }
    }
}
