//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// ND-500 segment descriptor STATE nibble and the swapper's grow-set rule.
    ///
    /// <para>
    /// *** CORRECTED 2026-09-23 (swapper-k01-pseg carve, ND5000UC BUGS.md B4). *** The grow set
    /// is <b>{8,9,10}</b>, not {13,14,15}. The table at 1000224744 is <c>00 E0 00 00</c> in the
    /// raw SWAPPER-K01.DSEG and the swapper reads it with a post-indexed <c>bi</c>; ND-05.009.4
    /// says post indexing counts the elements FROM THE LEFT (bn = 7 - REM), so the <c>E0</c> at
    /// byte 1 is elements 8,9,10. The LSB-first reading {13,14,15} recorded here from 2026-09-13
    /// was wrong, and so was every conclusion built on "0xA is not in the set". The one
    /// implementation is <see cref="SintranBitTable.GrowPermit"/>.
    /// </para>
    ///
    /// <para>
    /// WHAT MEMBERSHIP MEANS (carved 2026-09-23, 22B handler at 1000021771): for a STATE in the
    /// grow set a page that is not in the file is ALLOCATED (LALLOPAGE, MON 377B function 4) when
    /// the faulting access is a write, and answered 22B NO SUCH PAGE when it is a read. For a
    /// STATE outside the set the swapper ZERO-FILLS the page on a read (1000022510 ->
    /// 1000033046, 2048 zero bytes) - the manual's "the Monitor will zero fill the page"
    /// (ND-60.136 line 2987), done by the swapper, not by the ND-100. "Was it a write" comes
    /// from bit 9 of the status halfword we post (link.22) or, failing that, from the swapper's
    /// own probe of the faulting instruction's first bytes (1000020324).
    /// </para>
    ///
    /// <para>
    /// WHAT WAS MEASURED, RE-READ WITH THE RIGHT SET:
    /// (1) STATE 0xA for the fresh output of CONVERT-DOM (AccessType 3) and of the linker
    ///     (AccessType 1) is measured: install word 0xEB2C / 0xEB28, STATE = (word &gt;&gt; 10) &amp; 0xF.
    ///     0xA IS in the grow set. CONVERT-DOM's NO SUCH PAGE was our page-fault report lacking
    ///     the WRITE bit (fixed, RetroCore 2e5cd013a) - the swapper then handled a store into a
    ///     fresh page as a read and answered 22B. With the bit it asks LALLOPAGE. That was the
    ///     whole CONVERT-DOM defect; the STATE was never wrong.
    /// (2) The linker (LINKER-B01) READS a page of its output it has not written yet
    ///     (0xB00242E5, `w1 := @b.0x1C`; nd500x runs the same read). With STATE 0xA that read is
    ///     22B by the swapper's design. Open: which STATE real SINTRAN's S3SM5 gives a type-1
    ///     ("uninitialized, empty file") connect, and whether it is the same 0xA.
    /// (3) STATE 9 is what an NRF input gets (AccessType 2); it is in the grow set too and backs
    ///     from its file pages via LNEWSWAP. STATE 7 (psn 12, allocate-on-touch) is not in it.
    /// (4) Nothing in our C# reads the grow word for behaviour: the decision is the ND-500
    ///     swapper's own code running on our CPU. The set is recorded here to explain what that
    ///     code does and for the decoded STATE cell in the bridge's diagnostics.
    /// </para>
    ///
    /// <para>
    /// This type is PURELY DECLARATIVE - constants, enums and documentation. It holds no logic
    /// and drives no runtime behaviour.
    /// </para>
    ///
    /// <remarks>
    /// <para>
    /// STATE nibble (VERIFIED): every ND-500 segment descriptor carries a 4-bit STATE field
    /// (values 0..15). In the install record it is bits 10-13 of the halfword at 0o36
    /// (<c>getbf +4,$32,$4</c> in the swapper; manual line 2604: bits within an element are
    /// numbered right-to-left, bit 0 LSB).
    /// </para>
    ///
    /// <para>
    /// CONNECT-FILE forwarded flow (for reference only - NOT implemented here): on the ND-100
    /// side this is MON 412B. A pre-phase copies the file name and the AccessType from the
    /// ND-500 user's parameter across the bridge; the ND-500 system monitor (S3SM5) builds the
    /// segment descriptor plus the swapper install message (which carries STATE); a post-phase
    /// returns the open-file number. S3SM5 has two STATE builders seen in ND-100 traces:
    /// 0xBB71 (SAA 0xA) and 0xBCCD (SAA 9), selected upstream by a segment-type selector.
    /// </para>
    /// </remarks>
    /// </summary>
    public enum SintranSegmentState : byte
    {
        /// <summary>STATE 0 (observed on system / already-backed segments; meaning not yet verified).</summary>
        State0 = 0,
        /// <summary>STATE 1 (allocate-on-touch set; meaning not yet verified).</summary>
        State1 = 1,
        /// <summary>STATE 2 (observed; meaning not yet verified).</summary>
        State2 = 2,
        /// <summary>STATE 3 (observed; meaning not yet verified).</summary>
        State3 = 3,
        /// <summary>STATE 4 (observed; meaning not yet verified).</summary>
        State4 = 4,
        /// <summary>STATE 5 (allocate-on-touch set; meaning not yet verified).</summary>
        State5 = 5,
        /// <summary>STATE 6 (allocate-on-touch set; meaning not yet verified).</summary>
        State6 = 6,
        /// <summary>STATE 7 (allocate-on-touch set; psn 12's, a segment that works).</summary>
        State7 = 7,
        /// <summary>STATE 8: in the swapper's grow set {8,9,10} (VERIFIED 2026-09-23).</summary>
        State8 = 8,
        /// <summary>
        /// STATE 9 (VERIFIED observation): an NRF input connected with AccessType 2. In the grow
        /// set; backs from its file pages via LNEWSWAP.
        /// </summary>
        State9 = 9,
        /// <summary>
        /// STATE 10 / 0xA (VERIFIED observation): the STATE stamped on a FRESH output file
        /// segment (CONVERT-DOM AccessType 3, LINKER-B01 AccessType 1). In the grow set: a write
        /// to a page not in the file allocates it, a READ of such a page is 22B NO SUCH PAGE.
        /// </summary>
        State10 = 10,
        /// <summary>STATE 11 / 0xB (observed on psn 13/14 in the CONVERT-DOM hunt; in neither table).</summary>
        State11 = 11,
        /// <summary>STATE 12 / 0xC (observed; meaning not yet verified).</summary>
        State12 = 12,
        /// <summary>STATE 13 / 0xD: NOT in the grow set (it was wrongly listed there until 2026-09-23).</summary>
        State13 = 13,
        /// <summary>STATE 14 / 0xE: NOT in the grow set (it was wrongly listed there until 2026-09-23).</summary>
        State14 = 14,
        /// <summary>STATE 15 / 0xF: NOT in the grow set (it was wrongly listed there until 2026-09-23).</summary>
        State15 = 15
    }

    /// <summary>
    /// Documented constants for the ND-500 swapper grow-set bit table. Declarative only - no
    /// logic; the one implementation of membership is <see cref="SintranBitTable.GrowPermit"/>.
    /// </summary>
    public static class SintranSegmentStateGrowPermit
    {
        /// <summary>
        /// The grow table exactly as it sits in memory at 1000224744: bytes <c>00 E0 00 00</c>.
        /// <para>
        /// READ IT AS A POST-INDEXED BI TABLE, elements counted FROM THE LEFT (ND-05.009.4:
        /// "Post indexing always counts the data elements from the left ... bn = 7 - REM"). The
        /// <c>E0</c> at byte 1 is elements 8,9,10 -&gt; the grow set {8,9,10}.
        /// </para>
        /// <para>
        /// WARNING: a byte-addressed LSB-first reading gives {13,14,15} and a little-endian
        /// word-shift gives {21,22,23}. Both are WRONG and both have been recorded here before.
        /// </para>
        /// </summary>
        public const uint GrowPermitByteAddressedWord = 0x00E00000u;

        /// <summary>STATE value in the grow set (VERIFIED member of {8,9,10}).</summary>
        public const byte PermittedStateLow = 8;

        /// <summary>STATE value in the grow set (VERIFIED member of {8,9,10}).</summary>
        public const byte PermittedStateMid = 9;

        /// <summary>STATE value in the grow set (VERIFIED member of {8,9,10}).</summary>
        public const byte PermittedStateHigh = 10;
    }
}

#endif
