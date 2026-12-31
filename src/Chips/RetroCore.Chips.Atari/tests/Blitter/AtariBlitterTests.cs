//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Atari.Blitter;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.Blitter
{
    /// <summary>
    /// Tests for the Atari BLiTTER block-transfer coprocessor: register byte
    /// assembly, the HOP/LOP combination table, endmask read-modify-write, the
    /// skew shift buffer with FXSR, multi-word and multi-line transfers, the
    /// halftone path, and BUSY / completion signalling. Every test programs the
    /// registers exactly as Atari software would (big-endian byte writes), runs
    /// a blit, then asserts the resulting destination RAM.
    /// </summary>
    [TestFixture]
    public class AtariBlitterTests
    {
        private const uint Base = 0xFF8A00;

        // 64 KW of word-addressable RAM model (covers byte 0..0x1FFFE).
        private ushort[] _ram = null!;
        private AtariBlitter _blt = null!;

        [SetUp]
        public void SetUp()
        {
            _ram = new ushort[0x10000];
            _blt = new AtariBlitter("TestBLiTTER");
            _blt.Reset();
            _blt.AttachRam(ReadWord, WriteWord);
        }

        // ── RAM model (big-endian word access by byte address) ──────────────

        private ushort ReadWord(uint byteAddress) => _ram[(byteAddress >> 1) & 0xFFFF];

        private void WriteWord(uint byteAddress, ushort value) => _ram[(byteAddress >> 1) & 0xFFFF] = value;

        // ── Register programming helpers (big-endian, like the 68000 bus) ───

        private void WriteWordReg(uint offset, ushort value)
        {
            _blt.WriteByte(Base + offset, (byte)(value >> 8));
            _blt.WriteByte(Base + offset + 1, (byte)value);
        }

        private void WriteLongReg(uint offset, uint value)
        {
            _blt.WriteByte(Base + offset + 0, (byte)(value >> 24));
            _blt.WriteByte(Base + offset + 1, (byte)(value >> 16));
            _blt.WriteByte(Base + offset + 2, (byte)(value >> 8));
            _blt.WriteByte(Base + offset + 3, (byte)value);
        }

        /// <summary>Program a single-word, single-line blit with the given HOP/LOP and all-ones endmasks.</summary>
        private void SetupSingleWord(uint srcAddr, uint dstAddr, byte hop, byte lop)
        {
            WriteWordReg(0x20, 2);              // src X incr
            WriteWordReg(0x22, 0);              // src Y incr
            WriteLongReg(0x24, srcAddr);        // src addr
            WriteWordReg(0x28, 0xFFFF);         // endmask 1
            WriteWordReg(0x2A, 0xFFFF);         // endmask 2
            WriteWordReg(0x2C, 0xFFFF);         // endmask 3
            WriteWordReg(0x2E, 2);              // dst X incr
            WriteWordReg(0x30, 0);              // dst Y incr
            WriteLongReg(0x32, dstAddr);        // dst addr
            WriteWordReg(0x36, 1);              // x count
            WriteWordReg(0x38, 1);              // y count
            _blt.WriteByte(Base + 0x3A, hop);  // HOP
            _blt.WriteByte(Base + 0x3B, lop);  // LOP
        }

        /// <summary>Write the skew register then the control register (BUSY set) to start the blit.</summary>
        private void StartBlit(byte skew = 0, byte controlLow = 0)
        {
            _blt.WriteByte(Base + 0x3D, skew);
            _blt.WriteByte(Base + 0x3C, (byte)(0x80 | controlLow));   // BUSY=1 starts
        }

        // ── IMemoryDevice bounds ────────────────────────────────────────────

        [Test]
        public void Bounds_AreCorrect()
        {
            Assert.That(_blt.StartAddress, Is.EqualTo(0xFF8A00u));
            Assert.That(_blt.EndAddress, Is.EqualTo(0xFF8A3Du));
            Assert.That(_blt.Size, Is.EqualTo(0x3Eu));
            Assert.That(_blt.IsMappedAddress(0xFF8A00), Is.True);
            Assert.That(_blt.IsMappedAddress(0xFF8A3D), Is.True);
            Assert.That(_blt.IsMappedAddress(0xFF8A3E), Is.False);
            Assert.That(_blt.IsMappedAddress(0xFF89FF), Is.False);
        }

        // ── Register byte assembly ──────────────────────────────────────────

        [Test]
        public void LongRegister_AssemblesBigEndian()
        {
            WriteLongReg(0x24, 0x00123456);
            Assert.That(_blt.ReadByte(Base + 0x24), Is.EqualTo(0x00));
            Assert.That(_blt.ReadByte(Base + 0x25), Is.EqualTo(0x12));
            Assert.That(_blt.ReadByte(Base + 0x26), Is.EqualTo(0x34));
            Assert.That(_blt.ReadByte(Base + 0x27), Is.EqualTo(0x56));
        }

        [Test]
        public void Halftone_AssemblesBigEndian()
        {
            WriteWordReg(0x00, 0xBEEF);
            Assert.That(_blt.ReadByte(Base + 0x00), Is.EqualTo(0xBE));
            Assert.That(_blt.ReadByte(Base + 0x01), Is.EqualTo(0xEF));
        }

        // ── LOP / HOP combination table ─────────────────────────────────────

        [Test]
        public void Lop3_Copy_DestEqualsSource()
        {
            _ram[0x1000 >> 1] = 0xABCD;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);   // HOP=source, LOP=D'=HOP
            StartBlit();
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xABCD));
        }

        [Test]
        public void Lop0_Clear_DestIsZero()
        {
            _ram[0x2000 >> 1] = 0xFFFF;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x0);   // LOP=0 → all zero
            StartBlit();
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0x0000));
        }

        [Test]
        public void LopF_Set_DestIsAllOnes()
        {
            _ram[0x2000 >> 1] = 0x0000;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0xF);   // LOP=15 → all ones
            StartBlit();
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xFFFF));
        }

        [Test]
        public void Lop5_DestUnchanged_NoSourceNeeded()
        {
            _ram[0x1000 >> 1] = 0xAAAA;
            _ram[0x2000 >> 1] = 0x1234;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x5);   // LOP=D'=D
            StartBlit();
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0x1234));
        }

        [Test]
        public void Lop1_And_DestIsSourceAndDest()
        {
            _ram[0x1000 >> 1] = 0xF0F0;
            _ram[0x2000 >> 1] = 0xFF00;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x1);   // LOP=H&D
            StartBlit();
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xF000));
        }

        [Test]
        public void Lop6_Xor_DestIsSourceXorDest()
        {
            _ram[0x1000 >> 1] = 0x00FF;
            _ram[0x2000 >> 1] = 0x0F0F;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x6);   // LOP=H^D
            StartBlit();
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0x0FF0));
        }

        [Test]
        public void Lop7_Or_DestIsSourceOrDest()
        {
            _ram[0x1000 >> 1] = 0x00FF;
            _ram[0x2000 >> 1] = 0x0F0F;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x7);   // LOP=H|D
            StartBlit();
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0x0FFF));
        }

        [Test]
        public void LopA_NotDest_DestIsInverted()
        {
            _ram[0x2000 >> 1] = 0x0F0F;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0xA);   // LOP=~D
            StartBlit();
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xF0F0));
        }

        [Test]
        public void LopC_NotSource_DestIsInvertedSource()
        {
            _ram[0x1000 >> 1] = 0x0F0F;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0xC);   // LOP=~H
            StartBlit();
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xF0F0));
        }

        // ── Endmask (read-modify-write) ─────────────────────────────────────

        [Test]
        public void Endmask_PreservesUnmaskedDestBits()
        {
            _ram[0x1000 >> 1] = 0xABCD;
            _ram[0x2000 >> 1] = 0x00FF;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);   // copy
            WriteWordReg(0x28, 0xFF00);                           // endmask1 = high byte only
            StartBlit();
            // High byte from source (0xAB), low byte preserved from dest (0xFF).
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xABFF));
        }

        // ── Multi-word / multi-line ─────────────────────────────────────────

        [Test]
        public void MultiWord_Line_CopiesEachWord()
        {
            _ram[0x1000 >> 1] = 0xAAAA;
            _ram[0x1002 >> 1] = 0xBBBB;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            WriteWordReg(0x36, 2);   // x count = 2 words
            StartBlit();
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xAAAA));
            Assert.That(_ram[0x2002 >> 1], Is.EqualTo(0xBBBB));
        }

        [Test]
        public void MultiLine_CopiesEachLine_WithYIncrements()
        {
            _ram[0x1000 >> 1] = 0x1111;
            _ram[0x1002 >> 1] = 0x2222;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            WriteWordReg(0x22, 2);   // src Y incr = +2 (advance to next source word at EOL)
            WriteWordReg(0x30, 4);   // dst Y incr = +4 (lines spaced 4 bytes apart)
            WriteWordReg(0x38, 2);   // y count = 2 lines
            StartBlit();
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0x1111));
            Assert.That(_ram[0x2004 >> 1], Is.EqualTo(0x2222));
        }

        // ── Skew + FXSR ─────────────────────────────────────────────────────

        [Test]
        public void Skew_WithFxsr_ShiftsAcrossWordBoundary()
        {
            _ram[0x1000 >> 1] = 0xABCD;   // pre-read (FXSR)
            _ram[0x1002 >> 1] = 0x1234;   // actual source word
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            // skew = 4, FXSR set (bit 7). Combined 0xABCD1234 >> 4 = 0x0ABCD123 → low word 0xD123.
            StartBlit(skew: (byte)(0x80 | 0x04));
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xD123));
        }

        // ── NFSR (No Final Source Read) ─────────────────────────────────────

        [Test]
        public void Nfsr_FinalWord_ReusesLastBusWord_NotAFreshFetch()
        {
            // A 2-word line with NFSR set: the FINAL source word ($1002 = 0xBBBB)
            // must NOT be read from memory. Instead the blitter reuses the last word
            // that crossed the bus (the value just written, 0xAAAA). So both
            // destination words become 0xAAAA — the 0xBBBB source word is skipped.
            // (This is the Hatari bus_word behaviour; the earlier buffer-low-half
            // approximation wrote 0x0000 here, which corrupted GEM cursor/menu
            // save-restore blits.)
            _ram[0x1000 >> 1] = 0xAAAA;
            _ram[0x1002 >> 1] = 0xBBBB;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            WriteWordReg(0x36, 2);   // x count = 2 words
            StartBlit(skew: 0x40);   // NFSR (bit 6), skew 0
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xAAAA));
            Assert.That(_ram[0x2002 >> 1], Is.EqualTo(0xAAAA), "NFSR final word must reuse the last bus word, not fetch 0xBBBB");
        }

        // ── Halftone path ───────────────────────────────────────────────────

        [Test]
        public void Halftone_Hop1_WritesHalftoneLineWord()
        {
            WriteWordReg(0x00, 0x5555);   // halftone[0]
            SetupSingleWord(0x1000, 0x2000, hop: 1, lop: 0x3);   // HOP=halftone, LOP=D'=HOP
            StartBlit(controlLow: 0x00);   // halftone line = 0
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0x5555));
        }

        // ── BUSY / completion ───────────────────────────────────────────────

        [Test]
        public void Busy_ClearsAfterBlit()
        {
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            StartBlit();
            Assert.That(_blt.Busy, Is.False);
            Assert.That((_blt.ReadByte(Base + 0x3C) & 0x80), Is.EqualTo(0), "BUSY must be cleared on completion");
            Assert.That((_blt.ReadByte(Base + 0x3C) & 0x40), Is.EqualTo(0), "HOG must be cleared on completion");
        }

        [Test]
        public void OnDone_FiresOnce()
        {
            int count = 0;
            _blt.OnDone += () => count++;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            StartBlit();
            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void ControlWriteWithoutBusy_DoesNotBlit()
        {
            _ram[0x1000 >> 1] = 0xABCD;
            _ram[0x2000 >> 1] = 0x0000;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            _blt.WriteByte(Base + 0x3D, 0x00);   // skew
            _blt.WriteByte(Base + 0x3C, 0x00);   // control without BUSY → no blit
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0x0000));
        }

        [Test]
        public void HalftoneLine_RotatesForwardOnPositiveDstYInc()
        {
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            StartBlit(controlLow: 0x00);   // start at halftone line 0, dst Y incr = 0 (≥0)
            // After one line with dst_y_incr ≥ 0, the halftone line advances 0 → 1.
            Assert.That((_blt.ReadByte(Base + 0x3C) & 0x0F), Is.EqualTo(1));
        }

        // ── Values worked out from the Atari BLiTTER User Manual (15 June 1987) ─

        [Test]
        public void EqualSpansShiftedLeft_WithFxsrAndNfsr_FollowTheManualExample()
        {
            // Appendix A, page A.15, "spans equal, shift source left": the source starts at pixel 3
            // and the destination at pixel 2 of its word, 28 pixels wide, so both cover two words,
            // the skew is (2 - 3) and 15 = 15, and FXSR and NFSR are both set. Two source words are
            // read in each line: the extra one and the first normal one.
            _ram[0x1000 >> 1] = 0x1234;
            _ram[0x1002 >> 1] = 0x5678;
            _ram[0x1004 >> 1] = 0xFFFF;   // must not show anywhere
            _ram[0x2000 >> 1] = 0xC000;
            _ram[0x2002 >> 1] = 0x0003;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            WriteWordReg(0x28, 0x3FFF);
            WriteWordReg(0x2C, 0xFFFC);
            WriteWordReg(0x36, 2);
            StartBlit(skew: 0x80 | 0x40 | 15);

            // $12345678 moved left by one is $2468ACF0. The masks keep two old bits at each end.
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xE468));
            Assert.That(_ram[0x2002 >> 1], Is.EqualTo(0xACF3));
        }

        [Test]
        public void SourceYIncrement_FollowsTheLastSourceRead_WhateverFxsrAndNfsrAre(
            [Values(0x00, 0x40, 0x80, 0xC0)] int flags)
        {
            // Page 6: the Y increment is added after the last source word of a line, the X increment
            // after the others. Three words in a line: 3 reads, one more with FXSR, one fewer with NFSR.
            int reads = 3 + ((flags & 0x80) != 0 ? 1 : 0) - ((flags & 0x40) != 0 ? 1 : 0);
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            WriteWordReg(0x22, 0x100);
            WriteWordReg(0x36, 3);
            WriteWordReg(0x38, 2);
            StartBlit(skew: (byte)flags);

            int expected = 0x1000 + 2 * ((reads - 1) * 2 + 0x100);
            Assert.That(ReadLongReg(0x24), Is.EqualTo((uint)expected));
        }

        [Test]
        public void RightToLeft_PutsTheNewWordInTheUpperHalf()
        {
            // Page 4: with a negative source X increment the move in the source buffer is reversed.
            // Pixels $1234 $5678 moved right by 4, from the right end: $5678 first, then $1234.
            _ram[0x1000 >> 1] = 0x1234;
            _ram[0x1002 >> 1] = 0x5678;
            SetupSingleWord(0x1002, 0x2002, hop: 2, lop: 0x3);
            WriteWordReg(0x20, 0xFFFE);
            WriteWordReg(0x2E, 0xFFFE);
            WriteWordReg(0x36, 1);
            StartBlit(skew: 0x80 | 4);
            Assert.That(_ram[0x2002 >> 1], Is.EqualTo(0x4567));
        }

        [Test]
        public void Smudge_TakesTheHalftoneLineFromTheSkewedSource()
        {
            // Page 9: the low four bits of the skewed source data are the halftone address.
            WriteWordReg(0x00, 0x1111);
            WriteWordReg(0x0A * 2, 0xA5A5);
            _ram[0x1000 >> 1] = 0x00A0;   // skewed by 4: $000A
            SetupSingleWord(0x1000, 0x2000, hop: 1, lop: 0x3);
            StartBlit(skew: 4, controlLow: 0x20);
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xA5A5));
        }

        [Test]
        public void HalftoneLine_WrapsAndCountsDownWithANegativeDestinationYIncrement()
        {
            // Pages 8-9.
            SetupSingleWord(0x1000, 0x2000, hop: 1, lop: 0x3);
            WriteWordReg(0x30, 0xFFFE);
            WriteWordReg(0x38, 2);
            StartBlit(controlLow: 0x01);
            Assert.That(_blt.ReadByte(Base + 0x3C) & 0x0F, Is.EqualTo(15));
        }

        [Test]
        public void SettingBusyAgain_WhenYCountIsZero_LeavesTheBlitterStopped()
        {
            // Page A.16: "If the BUSY flag is reset when the Y_Count is zero, the flag will remain
            // clear indicating BLiTTER completion and the BLiTTER won't be restarted".
            int starts = 0;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            _blt.OnStarted += (_, _, _, _, _, _, _, _, _, _, _, _, _, _, _) => starts++;
            StartBlit();
            StartBlit();
            Assert.That(starts, Is.EqualTo(1));
            Assert.That(_blt.ReadByte(Base + 0x3C) & 0x80, Is.EqualTo(0));
        }

        [Test]
        public void Counts_AfterABlit_XIsBackAtItsFirstValue_YIsZero()
        {
            // Page 7.
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            WriteWordReg(0x36, 5);
            WriteWordReg(0x38, 3);
            StartBlit();
            Assert.That(ReadLongReg(0x36), Is.EqualTo(0x00050000u));
        }

        [Test]
        public void UnusedRegisterBits_ReadBackAsZero()
        {
            // Page 5, the register map.
            for (uint offset = 0; offset < 0x3E; offset++)
            {
                if (offset != 0x3C) _blt.WriteByte(Base + offset, 0xFF);
            }
            _blt.WriteByte(Base + 0x3C, 0x7F);
            Assert.That(ReadLongReg(0x20), Is.EqualTo(0xFFFEFFFEu));
            Assert.That(ReadLongReg(0x24), Is.EqualTo(0x00FFFFFEu));
            Assert.That(ReadLongReg(0x32), Is.EqualTo(0x00FFFFFEu));
            Assert.That(ReadLongReg(0x3A), Is.EqualTo(0x030F6FCFu));
        }

        [Test]
        public void WordWriteToTheLineRegister_HasTheSkewInPlaceBeforeTheBlitStarts()
        {
            // The word at $FF8A3C holds BUSY and the skew; the 68000 writes it in one bus cycle.
            _ram[0x1000 >> 1] = 0xABCD;
            _ram[0x1002 >> 1] = 0x1234;
            SetupSingleWord(0x1000, 0x2000, hop: 2, lop: 0x3);
            ((RetroCore.Abstractions.Chips.IMemoryDevice)_blt).Write16(Base + 0x3C, 0x8084, bigEndian: true);
            Assert.That(_ram[0x2000 >> 1], Is.EqualTo(0xD123));
        }

        private uint ReadLongReg(uint offset) =>
            ((uint)_blt.ReadByte(Base + offset) << 24) | ((uint)_blt.ReadByte(Base + offset + 1) << 16)
            | ((uint)_blt.ReadByte(Base + offset + 2) << 8) | _blt.ReadByte(Base + offset + 3);
    }
}
