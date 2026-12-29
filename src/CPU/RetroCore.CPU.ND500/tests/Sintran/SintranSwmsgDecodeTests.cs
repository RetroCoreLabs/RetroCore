//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: SintranSwmsgDecodeTests.cs
// PURPOSE: Lock in the MEASURED decode of the ND-500 swapper install message
//          (idx-24 install record) and the grow-set rule, so no instrument can
//          silently drift back to the wrong endianness / wrong bit-positions.
//          The grow set is {8,9,10} (post-indexed bi, elements counted from the
//          left - ND-05.009.4); it was wrongly held as {13,14,15} until 2026-09-23.
//
//   WHY THIS EXISTS. The CONVERT-DOM "NO SUCH PAGE" investigation lost a full round
//   to a mis-decoded STATE field: the RESTART-log census sampled the record at the
//   wrong moment AND read the wrong halfword, printing a rotating address flagged
//   "!OUT-OF-RANGE", which got read as "STATE is unreadable / STATE-0xA refuted".
//   Decoding the microcode ALLOCGATE capture (sampled AT the per-PSN grow-gate) with
//   the correct big-endian halfword + byte-addressed permit reading recovered the
//   real values, cross-validated three ways. These tests are those values.
// ============================================================================

using RetroCore.CPU.ND500.Sintran;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    public class SintranSwmsgDecodeTests
    {
        // STATE = (packed halfword @0o36 >> 10) & 0xF. The three points below are the field
        // dossier's independently-measured samples (ADDENDUM 2026-09-13) and were re-confirmed
        // this session against the microcode ALLOCGATE SWMSG dumps.
        [TestCase((ushort)0x8340, 0)]   // a system / already-backed segment
        [TestCase((ushort)0xE580, 9)]   // a source segment (STATE 9, backs via LNEWSWAP)
        [TestCase((ushort)0xEB2C, 10)]  // the fresh CONVERT-DOM OUTPUT (PSN 14): STATE 0xA
        public void StateFromInstallWord_DecodesMeasuredSamples(ushort packedWord, int expectedState)
        {
            Assert.That(SintranSwmsgDecode.StateFromInstallWord(packedWord), Is.EqualTo(expectedState));
        }

        // The grow table 1000224744 = 00 E0 00 00 (raw SWAPPER-K01.DSEG) is read by the swapper with a
        // post-indexed bi, and ND-05.009.4 says post indexing counts the elements FROM THE LEFT
        // (bn = 7 - REM): the E0 at byte 1 is elements 8,9,10. The LSB-first reading {13,14,15} held
        // from 2026-09-13 to 2026-09-23 was wrong; a little-endian word-shift {21..23} is wrong too.
        // This test fails if anyone reintroduces either reading.
        [TestCase(8, true)]
        [TestCase(9, true)]     // an NRF input (AccessType 2) - in the grow set
        [TestCase(10, true)]    // STATE 0xA, the fresh type-1 output - in the grow set
        [TestCase(0, false)]
        [TestCase(7, false)]
        [TestCase(11, false)]
        [TestCase(12, false)]
        [TestCase(13, false)]   // the old wrong reading's members
        [TestCase(14, false)]
        [TestCase(15, false)]
        public void IsGrowPermitted_MatchesTheFromTheLeftSet(int state, bool expected)
        {
            Assert.That(SintranSwmsgDecode.IsGrowPermitted(state), Is.EqualTo(expected));
        }

        [TestCase(-1)]
        [TestCase(16)]
        [TestCase(21)]   // the WRONG little-endian reading would light up 21..23; the correct one must not
        [TestCase(22)]
        [TestCase(23)]
        public void IsGrowPermitted_RejectsOutOfRangeAndTheWrongBits(int state)
        {
            Assert.That(SintranSwmsgDecode.IsGrowPermitted(state), Is.False);
        }

        // What membership MEANS (swapper carve 2026-09-23, ND5000UC BUGS.md B4): for a STATE in the
        // grow set a page missing from the file is allocated on a WRITE and answered 22B NO SUCH
        // PAGE on a READ; outside the set the swapper zero-fills the page on a read. The fresh
        // type-1 output (STATE 0xA) is IN the set, which is why the linker's read of a page it has
        // not written yet ends in NO SUCH PAGE.
        [Test]
        public void FreshOutputState0xA_IsInTheGrowSet()
        {
            Assert.That(SintranSwmsgDecode.IsGrowPermitted(0xA), Is.True, "fresh type-1 output STATE 0xA is in the grow set");
            Assert.That(SintranSwmsgDecode.IsGrowPermitted(8), Is.True);
            Assert.That(SintranSwmsgDecode.IsGrowPermitted(9), Is.True);
        }

        // Big-endian halfword read at the dossier byte offsets, exercised on the measured PSN-14
        // install record (microcode ALLOCGATE: word4=0x000E0021 -> PSN 0x000E at 0o20;
        // word7=0x0042EB2C -> file-char 0x42 at 0o34, STATE word 0xEB2C at 0o36).
        [Test]
        public void ReadBigEndianHalfword_DecodesPsn14InstallRecord()
        {
            // Install record bytes as captured, big-endian within each 32-bit word.
            // word0..word7 = FFFFFFFF 00060001 00000000 0005000F 000E0021 28000002 000A0000 0042EB2C
            byte[] record =
            {
                0xFF, 0xFF, 0xFF, 0xFF, // word0
                0x00, 0x06, 0x00, 0x01, // word1
                0x00, 0x00, 0x00, 0x00, // word2
                0x00, 0x05, 0x00, 0x0F, // word3
                0x00, 0x0E, 0x00, 0x21, // word4  -> 0o20 (byte 0x10) = 0x000E = PSN 14
                0x28, 0x00, 0x00, 0x02, // word5
                0x00, 0x0A, 0x00, 0x00, // word6
                0x00, 0x42, 0xEB, 0x2C  // word7  -> 0o34 (byte 0x1C) = 0x0042 = 102 octal (open-file number); 0o36 (byte 0x1E) = 0xEB2C
            };

            ushort psn = SintranSwmsgDecode.ReadBigEndianHalfword(record, SintranSwmsgDecode.PsnByteOffset);
            ushort openFileNo = SintranSwmsgDecode.ReadBigEndianHalfword(record, SintranSwmsgDecode.OpenFileNumberByteOffset);
            ushort stateWord = SintranSwmsgDecode.ReadBigEndianHalfword(record, SintranSwmsgDecode.StateWordByteOffset);

            Assert.That(psn, Is.EqualTo(0x000E), "PSN halfword @0o20");
            Assert.That(openFileNo, Is.EqualTo(0x0042), "open-file number 102 octal @0o34 (FSCNT FileNo, not a char)");
            Assert.That(stateWord, Is.EqualTo(0xEB2C), "packed STATE word @0o36");
            Assert.That(SintranSwmsgDecode.StateFromInstallWord(stateWord), Is.EqualTo(0xA), "decoded STATE nibble = 0xA");
            Assert.That(SintranSwmsgDecode.IsGrowPermitted(SintranSwmsgDecode.StateFromInstallWord(stateWord)), Is.True,
                "the fresh output's STATE 0xA is in the grow set -> a read of an unwritten page is 22B NO SUCH PAGE");
        }
    }
}
