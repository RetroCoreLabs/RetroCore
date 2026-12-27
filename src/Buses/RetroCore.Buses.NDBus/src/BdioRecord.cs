//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// BDIO block-I/O function code (the DSCMD word of a BDIO message record).
    /// </summary>
    /// <remarks>
    /// Byte-verified from the SINTRAN L07 in-kernel DOMINO driver STRBDIO
    /// (carve NDInsight domino-nucleus-io/BDIO-DOMINO-DRIVER-CARVE.md, the DSCMD
    /// column and the STRBD 074152/074160/074163 loads). Values are octal in the
    /// source; the hex here is the same number.
    /// </remarks>
    public enum BdioFunction : ushort
    {
        /// <summary>
        /// No function / uninitialized.
        /// </summary>
        None = 0,

        /// <summary>
        /// Read blocks from the media into DOMINO memory (166B).
        /// </summary>
        Read = 0x76,

        /// <summary>
        /// Write blocks from DOMINO memory to the media (167B).
        /// </summary>
        Write = 0x77,

        /// <summary>
        /// Compare media blocks against DOMINO memory (213B).
        /// </summary>
        Compare = 0x8B
    }

    /// <summary>
    /// One decoded BDIO message record - the block-I/O request SINTRAN's
    /// in-kernel DOMINO driver builds in shared MPM and hands to the DIOC.
    /// </summary>
    /// <remarks>
    /// The record starts at DSVER (= DOMDF+20B) and is what NKWRI/NKREA transfer;
    /// word 0 of the decoded span is DSVER. All field offsets below are the "msg
    /// rel" WORD offsets from the carve table (octal there, decimal here), every
    /// one tagged [V] byte-verified in
    /// NDInsight domino-nucleus-io/BDIO-DOMINO-DRIVER-CARVE.md:
    ///  - DSSTS  words 8-9   (DOMDF+30B) - completion status double.
    ///  - DSCMD  word 10     (DOMDF+32B) - function code (166B/167B/213B).
    ///  - DXPOO  words 12-13 (DOMDF+34B) - pool index double (DIPO1,DIPO2).
    ///  - DSQCN  words 14-15 (DOMDF+36B) - 0; -1,-1 on completion = mirror/reject.
    ///  - OPAIN  words 16-17 (DOMDF+40B) - area index double (OPAIX).
    ///  - DSTBL  words 18-19 (DOMDF+42B) - media (disk block) address double.
    ///  - DMYAD  words 20-21 (DOMDF+44B) - DOMINO memory byte address, bit 31 set.
    ///  - DNRPG  words 24-25 (DOMDF+50B) - number of pages (0 : ABP31).
    /// ND doubles are high-word-first (big-endian): a double is the high word
    /// shifted left 16 bits, OR the low word.
    /// The DSVER+32B..67B tail is the swept zero remainder of DOMDF and is
    /// explicitly DON'T CARE for the DIOC (carve section 11).
    /// </remarks>
    public readonly struct BdioRecord
    {
        // ---- Verified WORD offsets from DSVER (decimal; see the carve table) ----

        /// <summary>
        /// DSOW1 "abstrans message" marker word (word 2): 1 for a BDIO record.
        /// Layout/signature only - not decoded into a field.
        /// </summary>
        public const int WordDsOw1 = 2;

        /// <summary>
        /// DSSTS completion-status double (words 8-9): (0,0)=OK on completion,
        /// else status in the low word; the DIOC writes this when done.
        /// </summary>
        public const int WordDsSts = 8;

        /// <summary>
        /// DSCMD function-code word (word 10): 166B read / 167B write / 213B compare.
        /// </summary>
        public const int WordDsCmd = 10;

        /// <summary>
        /// DXPOO pool-index double (words 12-13).
        /// </summary>
        public const int WordDxPoo = 12;

        /// <summary>
        /// DSQCN queue/mirror marker double (words 14-15).
        /// </summary>
        public const int WordDsQcn = 14;

        /// <summary>
        /// DSTBL media (disk block) address double (words 18-19).
        /// </summary>
        public const int WordDsTbl = 18;

        /// <summary>
        /// DMYAD DOMINO memory byte-address double (words 20-21), bit 31 set.
        /// </summary>
        public const int WordDmyAd = 20;

        /// <summary>
        /// DNRPG page-count double (words 24-25).
        /// </summary>
        public const int WordDnrPg = 24;

        /// <summary>
        /// Number of decoded words required to read the whole verified header.
        /// </summary>
        public const int MinWords = 26;

        /// <summary>
        /// The BDIO function requested (DSCMD).
        /// </summary>
        public readonly BdioFunction Function;

        /// <summary>
        /// Media (disk) block address (DSTBL). A LOGICAL 2KB-page/block index:
        /// SINTRAN copies it verbatim (no page-to-sector conversion) on the
        /// DOMINO path, so disk byte offset = DiskBlockAddress * 2048.
        /// </summary>
        /// <remarks>
        /// Address model verified in
        /// NDInsight domino-nucleus-io/QUDF-ABPA2-PRODUCER-CARVE-2026-07-23.md
        /// (GAPFU/GAPFD verbatim copy; DOMINO BDMTR skips the SMD TOSECT).
        /// </remarks>
        public readonly uint DiskBlockAddress;

        /// <summary>
        /// DOMINO memory byte address (DMYAD), exactly as on the wire (bit 31 set).
        /// Once bit 31 is stripped this is already the MPM WINDOW-RELATIVE byte
        /// offset (ADRZERO cancels), so the engine resolves it as
        /// mpm.Start + (MemoryByteAddress and 0x7FFFFFFF).
        /// </summary>
        public readonly uint MemoryByteAddress;

        /// <summary>
        /// Number of pages to transfer (DNRPG). One ND page = 1KW = 1024 words.
        /// </summary>
        public readonly uint PageCount;

        /// <summary>
        /// Pool index double (DXPOO), carried for the completion / mirror-pool logic.
        /// </summary>
        public readonly uint PoolIndex;

        /// <summary>
        /// Create a decoded BDIO record from its individual fields.
        /// </summary>
        /// <param name="function">
        /// The BDIO function (DSCMD).
        /// </param>
        /// <param name="diskBlockAddress">
        /// Media block address (DSTBL).
        /// </param>
        /// <param name="memoryByteAddress">
        /// DOMINO memory byte address (DMYAD), bit 31 as on the wire.
        /// </param>
        /// <param name="pageCount">
        /// Number of pages to transfer (DNRPG).
        /// </param>
        /// <param name="poolIndex">
        /// Pool index double (DXPOO).
        /// </param>
        public BdioRecord(BdioFunction function, uint diskBlockAddress, uint memoryByteAddress, uint pageCount, uint poolIndex)
        {
            Function = function;
            DiskBlockAddress = diskBlockAddress;
            MemoryByteAddress = memoryByteAddress;
            PageCount = pageCount;
            PoolIndex = poolIndex;
        }

        /// <summary>
        /// Decode a BDIO record from the message words (word 0 = DSVER), as the
        /// nucleus transferred them.
        /// </summary>
        /// <param name="words">
        /// The message words, big-endian already decoded to <see cref="ushort"/>.
        /// Must be at least <see cref="MinWords"/> long.
        /// </param>
        /// <returns>
        /// The decoded record.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="words"/> is shorter than <see cref="MinWords"/>.
        /// </exception>
        public static BdioRecord Decode(ReadOnlySpan<ushort> words)
        {
            if (words.Length < MinWords)
                throw new ArgumentException($"BDIO record needs at least {MinWords} words, got {words.Length}.", nameof(words));

            BdioFunction function = (BdioFunction)words[WordDsCmd];
            uint block = Double(words, WordDsTbl);
            uint memory = Double(words, WordDmyAd);
            uint pages = Double(words, WordDnrPg);
            uint pool = Double(words, WordDxPoo);
            return new BdioRecord(function, block, memory, pages, pool);
        }

        // Read an ND double (two 16-bit words, high word first) at the given word
        // index. ND-100/ND-500 are big-endian, so the high half is the lower word.
        private static uint Double(ReadOnlySpan<ushort> words, int wordIndex)
            => ((uint)words[wordIndex] << 16) | words[wordIndex + 1];
    }
}
