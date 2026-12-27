//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>How the bits of a table are numbered across its bytes.</summary>
    public enum BitOrder
    {
        /// <summary>
        /// ND-500 post-indexed <c>BI</c> element order (ND-05.009.4, "Post indexing always counts
        /// the data elements from the left, consequently the bit number within the addressed byte
        /// is bn = 7 - REM(index / 8)"). Element N lives in byte <c>N/8</c>, counted from the
        /// first byte in memory, at bit position <c>7 - N%8</c> of that byte - i.e. the MSB of
        /// byte 0 is element 0. The swapper indexes its STATE tables this way (<c>bi</c> with a
        /// post-index register), so this is the order both tables below are read with.
        ///
        /// <para>WHERE TO RE-CHECK IT, because the quote above is what settles the recurring
        /// argument: `ND-05.009.4 EN ND-500 Reference Manual.md` **line 2606** - "Note that
        /// post-indexing always counts the elements from the left, EVEN IF THE DATA TYPE IS BIT" -
        /// and **lines 4076-4078**, which give the formula with a worked example
        /// (<c>bn = 7-REM(403B/10B) = 7-3 = 4</c>).</para>
        ///
        /// <para>DO NOT re-derive this from §7.2.1/§7.2.2. Those say a bit operand is "the
        /// rightmost bit (bit 0, the LSB) in the addressed byte" and that bits are "numbered from
        /// the right" - which is bit numbering WITHIN a data element, a DIFFERENT question from
        /// post-indexed element ordering, and it yields the wrong set {13,14,15}. The manual
        /// anticipates exactly this confusion in the sentence at 2606. Checked 2026-09-25 after
        /// reading those sections first and provisionally concluding the opposite.</para>
        /// </summary>
        PostIndexedFromTheLeft = 0,
    }

    /// <summary>
    /// A SINTRAN/swapper membership table, read the way the machine reads it.
    ///
    /// <para>WHY THIS TYPE EXISTS. Three wrong facts about these tables survived for weeks, and
    /// each came from open-coding the bit maths at the call site:</para>
    /// <list type="number">
    ///   <item><b>The word-shift.</b> The grow word sits in memory as <c>00 E0 00 00</c>. Read as
    ///   a little-endian word shifted, it selects bits 21..23 - WRONG.</item>
    ///   <item><b>The LSB-first byte.</b> Read byte-addressed with bit 0 = LSB of the byte, the
    ///   <c>E0</c> at byte 1 gives {13,14,15}. Also WRONG for a post-indexed <c>bi</c>: the manual
    ///   counts elements FROM THE LEFT, so <c>E0</c> at byte 1 is elements {8,9,10}. That reading
    ///   was held from 2026-09-13 to 2026-09-23 and made STATE 0xA look "not growable" when it is
    ///   in the set. The allocate-on-touch table was even stored here pre-mirrored (<c>E2</c>
    ///   instead of the raw <c>47</c>) to make the LSB rule produce the right members.</item>
    ///   <item><b>The CONFLATION.</b> `{1,5,6,7}` (allocate-on-touch) and `{8,9,10}` (grow) are
    ///   DIFFERENT TABLES answering DIFFERENT QUESTIONS, and they were treated as one. A segment
    ///   can be in either, both or neither.</item>
    /// </list>
    ///
    /// <para>So each real table is a NAMED instance here, built from its RAW bytes as they sit in
    /// <c>SWAPPER-K01.DSEG</c>, with its members pinned by tests. A caller asks
    /// <c>GrowPermit.Contains(state)</c> and cannot silently ask the other question, nor
    /// re-derive the bit order and get it backwards.</para>
    /// </summary>
    public sealed class SintranBitTable
    {
        private readonly byte[] _bytes;

        /// <summary>A short name, so a diagnostic can say WHICH table answered.</summary>
        public string Name { get; }

        /// <summary>The bit order this table is read with.</summary>
        public BitOrder Order { get; }

        /// <summary>What question membership answers - printed by diagnostics beside the result.</summary>
        public string Question { get; }

        /// <summary>
        /// Builds a table from its bytes AS THEY SIT IN MEMORY, first byte first - the raw
        /// <c>SWAPPER-K01.DSEG</c> bytes, never a mirrored or re-ordered copy.
        /// </summary>
        public SintranBitTable(string name, string question, BitOrder order, byte[] bytes)
        {
            Name = name;
            Question = question;
            Order = order;
            _bytes = bytes;
        }

        /// <summary>
        /// True iff <paramref name="bit"/> is a member. A bit outside the table is NOT a member -
        /// it is never an error and never a throw, because these tables are indexed by a 4-bit
        /// STATE nibble and an out-of-range value means "no", not "crash the emulation".
        /// </summary>
        public bool Contains(int bit)
        {
            if (bit < 0)
            {
                return false;
            }
            int byteIndex = bit >> 3;
            if (byteIndex >= _bytes.Length)
            {
                return false;
            }
            // Post-indexed bi: elements counted from the left, so element 0 is the MSB of byte 0
            // (ND-05.009.4: bn = 7 - REM). The only order these tables are read with.
            int bitInByte = 7 - (bit & 0x7);
            return ((_bytes[byteIndex] >> bitInByte) & 1) != 0;
        }

        /// <summary>Every member, ascending - for diagnostics that must PRINT what they matched.</summary>
        public int[] Members()
        {
            int n = 0;
            for (int b = 0; b < _bytes.Length * 8; b++)
            {
                if (Contains(b))
                {
                    n++;
                }
            }
            var result = new int[n];
            int w = 0;
            for (int b = 0; b < _bytes.Length * 8; b++)
            {
                if (Contains(b))
                {
                    result[w++] = b;
                }
            }
            return result;
        }

        /// <summary>
        /// GROW: the STATE set the swapper's 22B handler (swapper-k01-pseg 1000021771, table at
        /// 1000224744 = <c>00 E0 00 00</c> in the raw DSEG) treats as a growable file segment.
        /// Members {8,9,10}. For a STATE in this set a page missing from the file is ALLOCATED
        /// (LALLOPAGE) when the faulting instruction is a write, and answered 22B NO SUCH PAGE
        /// when it is a read. For a STATE outside it the swapper ZERO-FILLS the page on a read
        /// (1000022510 -> 1000033046, 2048 zero bytes). Carved 2026-09-23, see ND5000UC BUGS.md B4.
        /// NOT the same question as <see cref="AllocateOnTouch"/>.
        /// </summary>
        public static readonly SintranBitTable GrowPermit = new SintranBitTable(
            "grow",
            "does the swapper's 22B handler treat a segment with this STATE as a growable file segment?",
            BitOrder.PostIndexedFromTheLeft,
            new byte[] { 0x00, 0xE0, 0x00, 0x00 });

        /// <summary>
        /// ALLOCATE-ON-TOUCH: does the descriptor installer SET byte 0o24 bit 1 for this STATE,
        /// i.e. will a page fault on an unbacked page allocate instead of consulting the file
        /// index? Members {1,5,6,7}, from the install table at <c>1000224770</c> = <c>47 00 00 00</c>
        /// in the raw DSEG (the earlier <c>E2</c> here was that byte mirrored to fit the wrong
        /// bit order).
        /// NOT the same question as <see cref="GrowPermit"/>.
        /// </summary>
        public static readonly SintranBitTable AllocateOnTouch = new SintranBitTable(
            "allocate-on-touch",
            "does the installer set descriptor byte 0o24 bit 1 for this STATE?",
            BitOrder.PostIndexedFromTheLeft,
            new byte[] { 0x47, 0x00, 0x00, 0x00 });
    }
}
