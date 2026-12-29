//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    // Process control blocks, the physical segment table and the capabilities of a segment.
    public partial class CpuND500
    {
        // ═══════════════════════════════════════════════════════
        // PUBLIC DEBUGGER ACCESSORS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Get Process Control Block for a domain (debugger access)
        /// </summary>
        /// <param name="domain">Domain number (0-255)</param>
        /// <returns>PCB for the specified domain</returns>
        public ProcessControlBlock GetPCB(byte domain)
        {
            if (domain >= MAXDOM)
                throw new ArgumentOutOfRangeException(nameof(domain), "Domain must be 0-255");

            return PCBTable[domain];
        }

        // <summary>
        // Get Physical Segment Table Entry (debugger access)
        // </summary>
        // <param name="psn">Physical Segment Number (0-8191)</param>
        // <returns>PST entry for the specified PSN</returns>

        /// <summary>
        /// Fetches one physical-segment-table entry, from SINTRAN's real table when
        /// <see cref="PSTP"/> is set and from the emulator-built array otherwise.
        /// </summary>
        /// <param name="psn">Physical segment number (0..8191 - the capability's 13-bit field).</param>
        /// <param name="isZero">
        /// True when the raw entry is zero, which the architecture defines as "no mapping".
        /// </param>
        /// <returns>The decoded entry.</returns>
        /// <remarks>
        /// Entry format, ND-05.009.4 section 4.3 / ND-05.020.01 chapter 6: 4 bytes, bits 30-31 =
        /// access mode (0 direct, 1 single indexing, 2 double indexing, 3 unused), bits 0-29 =
        /// physical page number. The emulator-built path cannot report "zero" the same way - its
        /// entries are constructed, not raw - so it reports zero only for the all-default entry,
        /// which carries the same meaning.
        /// </remarks>
        /// <summary>
        /// TRUE when the guest's Physical Segment Table uses the ND500
        /// layout: <b>16-bit</b> entries on a 2-byte stride, with the index mode
        /// in bits 15-14. FALSE keeps the 32-bit layout (4-byte stride, mode in
        /// bits 31-30) that <see cref="MMUConfiguration"/> and the MMU tests use.
        /// <para>MEASURED on a real SINTRAN III VSX/500 L boot 2026-08-23, from
        /// the microword lane's own log. EVERY access the microcode's TSB walker
        /// makes to the PST is a HALFWORD at an even offset, and the contents
        /// decode exactly as 16-bit entries:</para>
        /// <code>
        /// MEM 0x00035000: 000040DC 40DD00DE 40AD0000 40B00000
        ///                 00000000 016C41AA 41A841A5 00000000
        ///   index  3 = 0x00DE  mode 00 (single page)  page 0x0DE -> 0x6F000
        ///   index 10 = 0x016C  mode 00 (single page)  page 0x16C -> 0xB6000
        ///   index 13 = 0x41A5  mode 01 (indexed)
        /// </code>
        /// <para>Indices 3 and 10 are the two live processes' PROCESS segments,
        /// and 0x6F000 / 0xB6000 are exactly the capability-table bases those
        /// processes use (AM#35 in the microword log). Index 13 is where
        /// segment 0's data capability 0xC00D points (low 5 bits = 13), and it
        /// resolves to the data segment the swapper actually reads. Three
        /// independent cross-checks, one layout.</para>
        /// <para>The 32-bit path was never validated against hardware - nothing
        /// outside the tests ever set <see cref="PSTP"/>, so it had never run
        /// (see the ND500 bridge, which now sets it).</para>
        /// </summary>
        /// <para>The SAME layout applies to the INDEX / PAGE tables an indexed
        /// PST entry points at. MEASURED on the same boot - every index-table
        /// read the microcode makes is a halfword at an even offset:</para>
        /// <code>
        /// R  D ph=0006E002 w=2 val=0000004A
        /// R  D ph=0006E042 w=2 val=0000006A
        /// R  D ph=0006E04A w=2 val=0000006E
        /// </code>
        /// <para>Values are plain page numbers with the top bits clear, the
        /// halfword analogue of the 32-bit layout (bit 15 write-protect, bit 14
        /// must be zero, bits 13-0 the page). The 32-bit form stays the default:
        /// it was MEASURED on SINTRAN III L over the octobus 2026-07-27, where
        /// the swapper's index page reads 0x000000E9 0x000000EA 0x000000EB - so
        /// the width is a property of the MACHINE, not a bug in either reader.
        /// </para>
        public bool Nd500HalfwordTables;

        /// <summary>
        /// DIAGNOSTIC: the first 16 PST entries as raw halfwords.
        /// <para>
        /// WHY. "entry 11 is zero" only means something if PSTP points at the table SINTRAN
        /// actually writes. The PST lives in memory owned by the ND-100 and is written with
        /// ordinary ND-100 stores through the shared MPM window - NOT via a mailbox copy -
        /// so the absence of any 14B ResidentWrite targeting it proves nothing on its own
        /// (MEASURED 2026-08-25: all 44 RESIWR destinations are 0x24800 / 0x68000-0x6F000,
        /// none in the 0x35xxx region).
        /// </para>
        /// <para>
        /// The neighbourhood settles it. Entries for the RUNNING swapper must be populated,
        /// so a table that is entirely zero means we are reading the WRONG ADDRESS, while a
        /// table with live neighbours and a zero at psn means SINTRAN genuinely never mapped
        /// that segment. Those are opposite bugs.
        /// </para>
        /// </summary>
        private string DumpPstNeighbourhood()
        {
            if (PSTP == 0) return "(no PSTP)";
            var sb = new System.Text.StringBuilder();
            int nonZero = 0;
            for (int i = 0; i < 16; i++)
            {
                uint v;
                try { v = Nd500HalfwordTables ? ReadPhysical16(PSTP + (uint)i * 2) : ReadPhysical32(PSTP + (uint)i * 4); }
                catch { v = 0xFFFFFFFF; }
                if (v != 0 && v != 0xFFFFFFFF) nonZero++;
                if (i > 0) sb.Append(',');
                sb.Append(v.ToString("X4"));
            }
            sb.Append(" nonZero=").Append(nonZero);
            return sb.ToString();
        }

        /// <summary>
        /// Byte address of one guest PST entry, at the width THIS generation uses.
        /// </summary>
        /// <remarks>
        /// Exists so the stride cannot be written out by hand again. Every open-coded
        /// <c>PSTP + psn * 4</c> is a latent ND500-machine bug: the ND500 walk reads a
        /// HALFWORD at psn*2, so a hand-written stride of 4 addresses a different entry
        /// entirely. That mistake has now been found three times in this file and its
        /// siblings - SetPstEntry, GrowableSegments.WritePte, and the free-slot scan - so the
        /// arithmetic lives in one place from here on.
        /// </remarks>
        private uint PstEntryAddress(uint psn) => PSTP + psn * (Nd500HalfwordTables ? 2u : 4u);

        /// <summary>Raw guest PST entry, read at this generation's width.</summary>
        private uint ReadPstRaw(uint psn)
            => Nd500HalfwordTables ? ReadPhysical16(PstEntryAddress(psn)) : ReadPhysical32(PstEntryAddress(psn));

        /// <summary>
        /// Page frame out of a guest PST entry, masked at this generation's width: 14 bits on
        /// the ND500 machine (bits 13-0, mode in 15-14), 30 bits otherwise (mode in 31-30).
        /// Masking with the 30-bit constant on an ND500 entry would fold the MODE BITS into
        /// the page number.
        /// </summary>
        private uint ReadPstPfn(uint psn)
            => Nd500HalfwordTables ? (ReadPstRaw(psn) & 0x3FFFu) : (ReadPstRaw(psn) & 0x3FFFFFFFu);

        private PhysicalSegmentTableEntry ReadPstEntry(int psn, out bool isZero)
        {
            if (PSTP != 0 && Nd500HalfwordTables)
            {
                // ND-500: halfword entry, mode in bits 15-14, page in bits 13-0.
                uint raw = ReadPhysical16(PSTP + (uint)psn * 2);
                isZero = raw == 0;
                return new PhysicalSegmentTableEntry((byte)((raw >> 14) & 3), raw & 0x3FFF);
            }

            if (PSTP != 0)
            {
                uint raw = ReadPhysical32(PSTP + (uint)psn * 4);
                isZero = raw == 0;
                return new PhysicalSegmentTableEntry((byte)(raw >> 30), raw);
            }

            PhysicalSegmentTableEntry built = PST[psn];
            isZero = built.IndexMode == PS_AZI && built.PhysicalPFN == 0;
            return built;
        }

        /// <summary>
        /// Installs one physical-segment-table entry in BOTH the emulator-built <see cref="PST"/>
        /// array and, when <see cref="PSTP"/> is set, the guest's own table at PSTP + psn*4.
        /// </summary>
        /// <param name="psn">Physical segment number (0..8191).</param>
        /// <param name="indexMode">PS_AZI, PS_ASI or PS_ADI.</param>
        /// <param name="pfn">Physical page frame the entry points at (30 bits).</param>
        /// <remarks>
        /// The mirror is not optional. <see cref="ReadPstEntry"/> reads the GUEST table whenever
        /// PSTP is set, so an entry written only to the emulator array is invisible to the walk:
        /// the capability resolves to a PSN whose guest word is still zero, which ND-05.009.4
        /// section 4.3 defines as a PAGE FAULT. MEASURED before this existed: a demand-allocated
        /// segment 5 got capability 0x8001 and then failed translation with "PST entry 1 is ZERO -
        /// no mapping exists" on the very access that allocated it, and on every access after.
        /// Entry layout, same as the C emulator's nd500_mmu_set_pst_entry: access mode in bits
        /// 31-30, physical page number in bits 29-0.
        /// </remarks>
        private void SetPstEntry(int psn, byte indexMode, uint pfn)
        {
            if (PST == null || psn < 0 || psn >= MAX_PST) return;

            PST[psn] = new PhysicalSegmentTableEntry(indexMode, pfn);

            if (PSTP != 0)
            {
                // MIRROR ReadPstEntry, WHICH IS GENERATION-DEPENDENT. Writing the 32-bit form
                // unconditionally put the entry at the wrong ADDRESS and in the wrong WIDTH on a
                // ND500 machine: the walk reads a halfword at PSTP + psn*2 (mode in bits 15-14,
                // page in bits 13-0), so a 32-bit write at PSTP + psn*4 landed on a different
                // entry entirely and the one just "installed" still read as zero.
                //
                // The visible effect was that DEMAND-ALLOCATED segments never took on the ND500
                // lane: AllocateBackedDataSegment succeeded, published here, and the very next
                // read of the same PSN found nothing - while the identical path worked on an
                // ND-5000. Caught by Nd500GenerationContractTests, which runs the same behaviour
                // against both generations for exactly this reason.
                if (Nd500HalfwordTables)
                {
                    WritePhysical16(PSTP + (uint)psn * 2,
                        (ushort)(((uint)(indexMode & 0x3) << 14) | (pfn & 0x3FFF)));
                }
                else
                {
                    WritePhysical32(PSTP + (uint)psn * 4, ((uint)(indexMode & 0x3) << 30) | (pfn & 0x3FFFFFFF));
                }
            }
        }

        /// <summary>
        /// Reads a segment's capability out of the GUEST's own capability table, the way the
        /// hardware does, instead of out of the emulator's <see cref="PCBTable"/> shadow.
        /// </summary>
        /// <param name="segment">Logical segment number, 0-31 (the 5 top address bits).</param>
        /// <param name="isInstruction">True selects the program capability table, false the data one.</param>
        /// <param name="virtualAddress">The address being translated, for fault reporting only.</param>
        /// <param name="capability">The 16-bit capability on success.</param>
        /// <returns>
        /// False when this CPU has no guest tables to read (no PSTP or no PS), so the caller
        /// keeps its previous shadow-table behaviour. True when a capability was produced OR a
        /// fault was raised - check <c>TrapOccurred</c>-equivalent state via the returned
        /// capability being 0 together with a raised page fault.
        /// </returns>
        /// <remarks>
        /// <para><b>The documented walk</b></para>
        /// ND-05.009.4 section 4.3, text accompanying Figure 16 "Addressing a program
        /// capability": "The capability table holds the physical segment numbers of all logical
        /// segments in a domain. The capabilities are found on the segment specified by the
        /// process segment register (PS) of the process. On this segment, the currently executing
        /// domain register (CED) selects a 256 byte domain information table which includes the
        /// capability tables. The current logical segment number selects an entry in the
        /// capability table." ND-05.020.01 chapter 6 repeats this for the ND-5000 verbatim.
        /// <para>
        /// Table 6 "Domain Information Table" (ND-05.009.4 section 4.2.3.3) gives the offsets
        /// inside one 256-byte table: program capability table at 0B for 64 bytes, data
        /// capability table at 100B (= 64 decimal) for 64 bytes. 64 bytes / 32 segments = 2 bytes
        /// per capability, which is also what Figure 16 ("The 2*3" for segment 3) and
        /// ND-05.020.01 Figure 31 ("The addressed capability is: 2 * 3") annotate. So:
        /// </para>
        /// <code>
        ///   offset_in_process_segment = CED*256 + (isInstruction ? 0 : 64) + segment*2
        /// </code>
        /// <para><b>Reaching the process segment</b></para>
        /// PS is an index into the physical segment table, not an address - ND-05.020.01 section
        /// 6.6: "This register points to an element of the Physical Segment Table. The PST element
        /// addresses the process segment of the process." The nanostate machine walks it in
        /// exactly two steps (ND-05.020.01 chapter 11): state 2 PSCAPA "uses PSTP and PS to
        /// generate an address inside PST", then state 4 PSCAPT tests that entry - "The indexing
        /// for this physical segment has two levels. This is not allowed for a process segment" -
        /// so DIRECT and SINGLE indexing are legal here and DOUBLE is a trap. With no indexing it
        /// goes straight to state 7 to fetch the capability; with single indexing it passes
        /// through states 5/6 (one index page) first.
        /// <para><b>Which domain register</b></para>
        /// CED, per the quote above. ND-05.009.4 section 4.2.2: "Instructions will always be
        /// fetched from CED, but data will be taken from CAD when the address code prefix ALT is
        /// used. If ALT is omitted, data accesses will be done in CED."
        /// <para>
        /// KNOWN GAP: this emulator does not carry the ALT prefix down to translation time (the
        /// wider code base also uses CAD loosely as "the current domain"), so an ALT data access
        /// reads the CED table here and gets the wrong domain's capability. Left explicit rather
        /// than papered over - it needs the prefix plumbed through, not a guess at this level.
        /// </para>
        /// </remarks>
        /// <param name="raiseFaults">
        /// False makes this a pure inspection: a broken walk returns false instead of raising a
        /// page fault. Diagnostics MUST pass false - a dump that traps would both corrupt the
        /// run it is trying to describe and, since faults throw, abort the caller.
        /// </param>
        /// <summary>
        /// One flag per (logical segment, program/data) pair: has a shadow-capability fallback for
        /// that combination already been reported? 32 segments * 2 spaces = 64. Fixed array, no
        /// allocation and no dictionary lookup on the translate path, which runs on every access.
        /// </summary>
        private readonly bool[] _shadowCapabilityReported = new bool[64];

        /// <summary>
        /// How many times a translation outside segment 1 fell back to the emulator's shadow
        /// capability table instead of walking SINTRAN's own. Non-zero means some access was
        /// resolved from a table the guest never wrote - see the report at the fallback site.
        /// A run that ends with this at zero has translated every non-segment-1 access for real.
        /// </summary>
        public long ShadowCapabilityHits => _shadowCapabilityHits;
        private long _shadowCapabilityHits;

        /// <summary>
        /// How many address translations OUTSIDE segment 1 were attempted at all - the
        /// denominator for <see cref="ShadowCapabilityHits"/>. Segment 31 is excluded because
        /// it is the SINTRAN trampoline and never translates through a capability.
        /// <para>Read the pair together, never the numerator alone: 0 fallbacks out of a large
        /// number is a real result, and 0 out of 0 is a run that never exercised the thing.</para>
        /// </summary>
        public long NonSegment1Translations => _nonSegment1Translations;
        private long _nonSegment1Translations;

        /// <summary>
        /// One line saying what the segment-translation instrument actually observed, phrased so
        /// it cannot be misread as a pass when nothing was measured.
        /// </summary>
        public string SegmentTranslationReport()
        {
            if (_nonSegment1Translations == 0)
                return "NOTHING MEASURED - no address outside segment 1 was translated in this run, "
                     + "so the shadow-fallback count says nothing either way. Run a program that "
                     + "lives outside segment 1 (BM-FILERE-B02 is segment 2; LINKER-B01 and "
                     + "LINKAGE-LOAD-H02 are segment 22).";
            if (_shadowCapabilityHits == 0)
                return $"{_nonSegment1Translations} translations outside segment 1, ALL walked "
                     + "SINTRAN's own tables - no shadow fallbacks.";
            return $"{_shadowCapabilityHits} of {_nonSegment1Translations} translations outside "
                 + "segment 1 were resolved from the EMULATOR SHADOW, not SINTRAN's tables - see "
                 + "the per-segment ND-500 MMU lines for which segment and why.";
        }

        private bool TryReadGuestCapability(int segment, bool isInstruction, uint virtualAddress,
            out ushort capability, bool raiseFaults = true)
        {
            capability = 0;

            // No physical segment table, or no process segment: the documented walk has no
            // starting point. Fall back to the flat DITBASE route if it is enabled - that is
            // the only way to reach the guest's capabilities under NDIX, which never sets PS.
            // See UseFlatDitCapabilities for why the two routes exist.
            if (PSTP == 0 || regs.PS == 0)
                return TryReadFlatDitCapability(segment, isInstruction, out capability);

            // Step 1: the PST entry describing the PROCESS segment (nanostate 2, PSCAPA).
            PhysicalSegmentTableEntry psEntry = ReadPstEntry((int)regs.PS, out bool psIsZero);
            if (psIsZero)
            {
                // Nanostate 4 PSCAPT: "The PST entry contains zero. Page fault." MMS trap code
                // 1011/1100 name this leg "for PS" specifically.
                if (!raiseFaults)
                    return false;
                TriggerPageFault(virtualAddress,
                    $"PST entry for PROCESS SEGMENT PS={regs.PS} is ZERO (segment {segment}, "
                    + $"CED={regs.CED}, isInstruction={isInstruction})");
                return true;
            }

            // Byte offset of the wanted capability within the process segment.
            uint dit = (uint)regs.CED * 256u;
            uint offsetInSegment = dit + (isInstruction ? 0u : 64u) + (uint)segment * 2u;

            uint capPhysical;
            switch (psEntry.IndexMode)
            {
                case PS_AZI:  // No indexing - the process segment is one 2KB page.
                    if (offsetInSegment >= (1u << PGSHIFT))
                    {
                        if (!raiseFaults)
                            return false;
                        TriggerPageFault(virtualAddress,
                            $"process segment is direct (single page) but capability offset "
                            + $"0x{offsetInSegment:X} is beyond it (CED={regs.CED}, segment {segment})");
                        return true;
                    }
                    capPhysical = (psEntry.PhysicalPFN << PGSHIFT) + offsetInSegment;
                    break;

                case PS_ASI:  // Single indexing - one index page (nanostates 5/6, CAPIR/CAPIT).
                {
                    uint indexTable = psEntry.PhysicalPFN << PGSHIFT;
                    uint pageInSegment = offsetInSegment >> PGSHIFT;
                    // The entry is 2 bytes on the ND-500 and 4 on the ND-5000, as in every other
                    // table. (old: pageInSegment * 4, which on the ND-500 read entry 2 for page 1,
                    // so the capabilities of domains 8 and up came from the wrong page.)
                    PageTableEntry pte = ReadPageTableEntry(indexTable + pageInSegment * (uint)PageTableEntryStride);
                    if (!pte.IsValid)
                    {
                        // Nanostate 6 CAPIT: "The index-entry contains zero. Page fault."
                        if (!raiseFaults)
                            return false;
                        TriggerPageFault(virtualAddress,
                            $"process segment index entry {pageInSegment} is ZERO "
                            + $"(PS={regs.PS}, CED={regs.CED}, segment {segment})");
                        return true;
                    }
                    capPhysical = (pte.PhysicalPFN << PGSHIFT)
                                + (offsetInSegment & ((1u << PGSHIFT) - 1u));
                    break;
                }

                default:
                    // Nanostate 4 PSCAPT: two-level indexing "is not allowed for a process segment".
                    if (!raiseFaults)
                        return false;
                    TriggerPageFault(virtualAddress,
                        $"process segment PS={regs.PS} has index mode {psEntry.IndexMode} - "
                        + "double indexing is not allowed for a process segment");
                    return true;
            }

            // The capability is a 16-bit halfword; ReadPhysical16 already applies the ND-500's
            // big-endian byte order, the same pair Port A exposes.
            capability = ReadPhysical16(capPhysical);
            return true;
        }

        /// <summary>
        /// Reads a capability out of the domain information table at <c>regs.DITBASE</c>,
        /// indexing it directly instead of walking PSTP and PS.
        /// </summary>
        /// <returns>
        /// False when the flat route is disabled or DITBASE is unset, so the caller keeps its
        /// shadow-table behaviour. True when a capability was read.
        /// </returns>
        /// <remarks>
        /// The offsets are the documented domain information table layout (ND-05.009.4 section
        /// 4.2.3.3, Table 6): 256 bytes per domain, the program capability table at 0B for 64
        /// bytes, the data capability table at 100B (64 decimal) for 64 bytes, two bytes per
        /// segment. Only the base differs from <see cref="TryReadGuestCapability"/> - that one
        /// finds the table on the process segment, this one is told where it is outright.
        /// <para>
        /// CED selects the table, matching both the documented rule (ND-05.009.4 section 4.2.2:
        /// instructions always fetch from CED, and data does too unless an ALT prefix names
        /// CAD) and the walking path above. The same ALT gap noted there applies here.
        /// </para>
        /// <para>
        /// No fault is raised on a bad read. There is no table walk here to fault in the middle
        /// of - an out-of-range or unmapped DITBASE simply yields whatever memory holds, and a
        /// zero capability is already handled by the caller as "segment not in this domain".
        /// </para>
        /// </remarks>
        private bool TryReadFlatDitCapability(int segment, bool isInstruction, out ushort capability)
        {
            capability = 0;

            if (!UseFlatDitCapabilities || regs.DITBASE == 0)
                return false;

            uint capPhysical = regs.DITBASE
                             + regs.CED * 256u
                             + (isInstruction ? 0u : 64u)
                             + (uint)segment * 2u;

            // ReadPhysical16 applies the ND-500's big-endian halfword order, the same pair the
            // C port assembles by hand from two byte reads.
            capability = ReadPhysical16(capPhysical);
            return true;
        }
    }
}
