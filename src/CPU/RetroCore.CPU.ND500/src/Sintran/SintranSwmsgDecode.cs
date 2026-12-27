//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// Canonical decoders for the ND-500 swapper install message (SWMSG / idx-24 install record)
    /// and the swapper grow-permit rule. One authoritative place so no instrument hand-rolls the
    /// bit math and gets the endianness or the byte-addressing wrong again (that mistake cost this
    /// investigation a full round of "STATE is unreadable / refuted").
    ///
    /// <para>
    /// ALL VALUES HERE ARE MEASURED AND CROSS-VALIDATED (2026-09-14). The STATE decode was read
    /// directly off the microcode ALLOCGATE capture (the correct instrument — it samples the record
    /// AT the per-PSN grow-gate, unlike the RESTART-log census which sampled at fixed doorbells and
    /// read a stale, mislabelled halfword). It reproduces the field dossier's independently-measured
    /// table exactly, and the PSN and file-character fields cross-check against the ALLOCGATE b24 and
    /// the MON 412B FSCNT args. See N5SWAP-SWMSG-FIELD-DOSSIER-RELAY-2026-08-17.md (ADDENDUM
    /// 2026-09-13) and ND-05.009.4 for the byte-addressing rule.
    /// </para>
    ///
    /// <para>
    /// The idx-24 install record base is the RIOM intake (nd500 logical 0x080240BC in the captures).
    /// It is read BIG-ENDIAN halfword, and the dossier's octal field offsets are BYTE offsets from
    /// that base. Verified fields:
    /// <list type="bullet">
    ///   <item>0o20 PSN            — halfword, e.g. 0x000A = PSN 10, 0x000E = PSN 14 (the output).</item>
    ///   <item>0o34 open-file number (OFT slot) — halfword, e.g. 0x0042 = 102 octal (matches FSCNT
    ///         arg[0] = FileNo, valid 100-177 octal; NOT a file-first-char — the value only coincidentally
    ///         equals ASCII 'B', and it is NOT the on-disk directory FileNumber, which is a different id).</item>
    ///   <item>0o36 packed STATE    — halfword; STATE nibble = (word &gt;&gt; 10) &amp; 0xF.</item>
    /// </list>
    /// </para>
    /// </summary>
    public static class SintranSwmsgDecode
    {
        /// <summary>Byte offset (from the install-record base) of the PSN halfword. Dossier 0o20.</summary>
        public const int PsnByteOffset = 0x10;        // octal 0o20

        /// <summary>Byte offset of the open-file-number (OFT slot) halfword. Dossier 0o34.
        /// FSCNT arg[0] = FileNo (open-file number, valid 100-177 octal); the output's 0x0042 = 102 octal.
        /// NOT a file-first-char (it only coincidentally equals ASCII 'B') and NOT the on-disk directory
        /// FileNumber (a different id). Confirmed against MON_412_FSCNT.cs / mon_412B_FileAsSegment.c and
        /// the 50B OPEN "file 102B" trace (2026-09-15).</summary>
        public const int OpenFileNumberByteOffset = 0x1C;  // octal 0o34

        /// <summary>Byte offset of the packed STATE-descriptor halfword. Dossier 0o36.</summary>
        public const int StateWordByteOffset = 0x1E;  // octal 0o36

        // The grow-permit bytes used to be open-coded here. They now live in
        // SintranBitTable.GrowPermit, together with the OTHER table they were repeatedly confused
        // with (allocate-on-touch, {1,5,6,7}). One implementation, named, with its members and
        // its DISTINCTNESS from the other table pinned by SintranBitTableTests.

        /// <summary>
        /// Decode the 4-bit segment STATE nibble from the packed STATE halfword found at
        /// <see cref="StateWordByteOffset"/> of the install record. MEASURED formula
        /// (microcode ALLOCGATE + dossier): STATE = (word &gt;&gt; 10) &amp; 0xF.
        /// Cross-validated: 0x8340 → 0, 0xE580 → 9, 0xEB2C → 0xA.
        /// </summary>
        public static int StateFromInstallWord(ushort packedStateWord)
        {
            return (packedStateWord >> 10) & 0xF;
        }

        /// <summary>
        /// True iff the swapper's 22B handler treats a segment with this STATE nibble as a growable
        /// file segment — i.e. the STATE is in {8,9,10}: a page missing from the file is allocated
        /// on a write and answered 22B NO SUCH PAGE on a read; outside the set a read is zero-filled.
        /// Table 1000224744 = 00 E0 00 00 read as a post-indexed bi, elements counted FROM THE LEFT
        /// (ND-05.009.4); NOT LSB-first ({13,14,15}, held wrongly until 2026-09-23) and NOT a
        /// little-endian word-shift ({21..23}). A STATE outside 0..15 is never a member.
        /// </summary>
        public static bool IsGrowPermitted(int state)
        {
            // Delegates, so this fact has exactly one implementation. A STATE outside 0..15 is
            // never a member, which the table handles without throwing - a guest handing us an
            // odd number must not crash the emulation.
            return state >= 0 && state <= 15 && SintranBitTable.GrowPermit.Contains(state);
        }

        /// <summary>
        /// Read a BIG-ENDIAN 16-bit halfword at <paramref name="byteOffset"/> of the install record.
        /// The record is stored big-endian within each 32-bit word as the swapper DMAs it, so the
        /// halfword at an even byte offset is (record[offset] &lt;&lt; 8) | record[offset+1].
        /// </summary>
        public static ushort ReadBigEndianHalfword(byte[] record, int byteOffset)
        {
            if (record == null)
            {
                throw new System.ArgumentNullException(nameof(record));
            }
            if (byteOffset < 0 || byteOffset + 1 >= record.Length)
            {
                throw new System.ArgumentOutOfRangeException(nameof(byteOffset));
            }
            return (ushort)((record[byteOffset] << 8) | record[byteOffset + 1]);
        }
    }
}
