//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Reads the CLASSIC ND-500 segment and page tables straight out of physical memory and
    /// reports every step of the walk, without translating anything and without touching machine
    /// state.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists (plan item X5, 2026-09-26)</b></para>
    /// On the MICROWORD lane the tables in memory belong to the microcode: <c>MmsChannel</c> says
    /// so in its own class remarks - "the tables in memory are the MICROCODE's business; this class
    /// never reads them" - so that lane's <c>TranslateForInspection</c> answers a different
    /// question from this one. It reports what the translation buffer holds. This reports what the
    /// TABLES hold. The whole of X5 is the gap between those two answers:
    ///  - tables carry a live entry but the buffer misses it, and the lane's translation is at fault.
    ///  - tables carry nothing, and the swapper never installed the page where this walk looks.
    /// Asking only one side cannot tell those apart, which is why both belong on one line.
    /// <para><b>It never translates, and it never throws</b></para>
    /// Table addresses are PHYSICAL, so no page table is consulted to find a page table. Every read
    /// goes through a caller-supplied reader that returns null when the address is out of range,
    /// because the microword memory raises on an out-of-range read and a probe that faults the run
    /// it is measuring is worse than no probe. A read that failed prints <c>??</c> and never a zero:
    /// zero is a REAL table value here (it is how "no mapping" is encoded), so a failed read that
    /// printed 0 would read as evidence of an unmapped page.
    /// <para><b>Layout, carved from CONT-STORE-10611, not from ND-05.009.4</b></para>
    /// The classic machine's format differs from the manual's general 32-bit layout, and the
    /// microcode wins. Entry width and index split are ONE fact - an L2 table is exactly one page,
    /// so 2-byte entries give 1024 per page and a 10-bit L2 index:
    ///  - PST entry: one HALFWORD at <c>pstBase + psn*2</c>, index mode in bits 15-14, page frame
    ///    in bits 13-0 (microcode 012116 / 012117 mask 0x3FFF).
    ///  - Address split 6+10+11: L1 index = bits 26-21, L2 index = bits 20-11, offset = bits 10-0
    ///    (microcode 012127 masks 0x07E00000, 012124 masks 0x07FFF800).
    ///  - A table's address is its page frame shifted left 11.
    ///  - Page-table entry: one HALFWORD, 2 protection bits in 15-14, 14-bit frame in 13-0.
    /// <para><b>What "not present" can and cannot mean</b></para>
    /// A zero entry is indistinguishable from an entry that was never written - the same trap the
    /// functional walker's fault message calls out. So this reports the ENTRY ADDRESS of every step,
    /// which is the one thing that lets a write history separate the two.
    /// </remarks>
    public static class Nd500ClassicPageTableProbe
    {
        /// <summary>Page offset bits; a table's address is its frame shifted left by this.</summary>
        public const int PageShift = 11;

        /// <summary>Bytes per PST entry and per page-table entry on the classic machine.</summary>
        public const uint HalfwordEntryStride = 2;

        /// <summary>Index mode 0: direct, the segment is one 2 KB page and there is no table.</summary>
        public const uint ModeDirect = 0;

        /// <summary>Index mode 1: single level, one page table reached by the L2 index.</summary>
        public const uint ModeSingle = 1;

        /// <summary>Index mode 2: double level, an L1 table of tables then an L2 table.</summary>
        public const uint ModeDouble = 2;

        /// <summary>
        /// Walks the tables for one logical address in one physical segment and returns a single
        /// line naming every entry it read, the address it read it from, and the outcome.
        /// </summary>
        /// <param name="readPhysical">
        /// Reads a big-endian value of the given byte width from a PHYSICAL address, returning null
        /// if that address cannot be read. Must not translate and must not throw.
        /// </param>
        /// <param name="pstBase">
        /// Physical byte address of the physical segment table. Read this from the machine rather
        /// than assuming it - see the caller.
        /// </param>
        /// <param name="psn">Physical segment number to index the PST with.</param>
        /// <param name="logicalAddress">
        /// The logical address whose mapping is wanted; only bits 26-0 take part in the walk.
        /// </param>
        /// <returns>
        /// One line of decoded walk, ending in either the physical address or the step that failed.
        /// </returns>
        public static string Describe(
            Func<uint, int, uint?> readPhysical,
            uint pstBase,
            int psn,
            uint logicalAddress)
        {
            if (readPhysical == null)
            {
                return "PTWALK no reader";
            }

            uint l1Index = (logicalAddress >> (PageShift + 10)) & 0x3F;
            uint l2Index = (logicalAddress >> PageShift) & 0x3FF;
            uint offset = logicalAddress & 0x7FF;

            StringBuilder sb = new StringBuilder(160);
            sb.Append("PTWALK psn=").Append(psn)
              .Append(" la=0x").Append(logicalAddress.ToString("X8"))
              .Append(" L1=").Append(l1Index)
              .Append(" L2=").Append(l2Index)
              .Append(" off=0x").Append(offset.ToString("X3"))
              .Append(" pstBase=0x").Append(pstBase.ToString("X8"));

            uint pstEntryAddr = pstBase + (uint)psn * HalfwordEntryStride;
            uint? pstRaw = readPhysical(pstEntryAddr, 2);
            sb.Append(" | PST@0x").Append(pstEntryAddr.ToString("X8")).Append('=');
            if (pstRaw == null)
            {
                sb.Append("?? UNREADABLE");
                return sb.ToString();
            }

            uint mode = (pstRaw.Value >> 14) & 3;
            uint segFrame = pstRaw.Value & 0x3FFF;
            sb.Append(pstRaw.Value.ToString("X4"))
              .Append(" mode=").Append(mode)
              .Append(" frame=0x").Append(segFrame.ToString("X4"));

            if (pstRaw.Value == 0)
            {
                // ND-05.009.4 section 4.3: a zero PST word IS the page-fault condition. Named as
                // such rather than decoded as "mode 0 frame 0", which reads like a real mapping.
                sb.Append(" -> PST WORD IS ZERO: no mapping for this segment");
                return sb.ToString();
            }

            switch (mode)
            {
                case ModeDirect:
                    // The whole segment is the one page the PST names; only the offset is valid, so
                    // a nonzero index means the caller asked about an address outside the segment.
                    if (l1Index != 0 || l2Index != 0)
                    {
                        sb.Append(" -> DIRECT segment but L1/L2 nonzero: address is outside it");
                        return sb.ToString();
                    }
                    sb.Append(" -> phys=0x").Append(((segFrame << PageShift) | offset).ToString("X8"));
                    return sb.ToString();

                case ModeSingle:
                {
                    if (l1Index != 0)
                    {
                        sb.Append(" -> SINGLE-index segment but L1 nonzero: address is outside it");
                        return sb.ToString();
                    }
                    uint tableAddr = segFrame << PageShift;
                    AppendPageTableStep(sb, readPhysical, "PTE", tableAddr, l2Index, out uint? frame);
                    if (frame == null)
                    {
                        return sb.ToString();
                    }
                    sb.Append(" -> phys=0x").Append(((frame.Value << PageShift) | offset).ToString("X8"));
                    return sb.ToString();
                }

                default:
                {
                    // Mode 2 and 3 both walk two levels here. Mode 3 is not a documented classic
                    // mode; it is reported as-is rather than silently treated as 2, because an
                    // unexpected mode is a finding about the table, not noise to smooth over.
                    if (mode == 3)
                    {
                        sb.Append(" (mode 3 is not a documented classic mode - walking as double)");
                    }
                    uint l1TableAddr = segFrame << PageShift;
                    AppendPageTableStep(sb, readPhysical, "L1", l1TableAddr, l1Index, out uint? l2Frame);
                    if (l2Frame == null)
                    {
                        return sb.ToString();
                    }
                    uint l2TableAddr = l2Frame.Value << PageShift;
                    AppendPageTableStep(sb, readPhysical, "L2", l2TableAddr, l2Index, out uint? frame);
                    if (frame == null)
                    {
                        return sb.ToString();
                    }
                    sb.Append(" -> phys=0x").Append(((frame.Value << PageShift) | offset).ToString("X8"));
                    return sb.ToString();
                }
            }
        }

        /// <summary>
        /// Reads one halfword page-table entry, appends its address and decode, and hands back the
        /// frame it names, or null when the entry is unreadable or zero.
        /// </summary>
        /// <param name="sb">
        /// Line being built; one step is appended to it.
        /// </param>
        /// <param name="readPhysical">
        /// The physical reader, as passed to <see cref="Describe"/>.
        /// </param>
        /// <param name="label">
        /// Step name for the line, such as <c>L1</c> or <c>L2</c>.
        /// </param>
        /// <param name="tableAddress">
        /// Physical byte address of the table.
        /// </param>
        /// <param name="index">
        /// Entry index within the table.
        /// </param>
        /// <param name="frame">
        /// Receives the page frame this entry names, or null when the walk cannot continue.
        /// </param>
        private static void AppendPageTableStep(
            StringBuilder sb,
            Func<uint, int, uint?> readPhysical,
            string label,
            uint tableAddress,
            uint index,
            out uint? frame)
        {
            frame = null;
            uint entryAddr = tableAddress + index * HalfwordEntryStride;
            uint? raw = readPhysical(entryAddr, 2);

            sb.Append(" | ").Append(label).Append("@0x").Append(entryAddr.ToString("X8")).Append('=');
            if (raw == null)
            {
                sb.Append("?? UNREADABLE");
                return;
            }

            uint prot = (raw.Value >> 14) & 3;
            uint pfn = raw.Value & 0x3FFF;
            sb.Append(raw.Value.ToString("X4"))
              .Append(" prot=").Append(prot)
              .Append(" pfn=0x").Append(pfn.ToString("X4"));

            if (pfn == 0)
            {
                // The functional walker treats frame 0 as "not present", and this keeps that rule so
                // the two lanes' reports mean the same thing. Note what it cannot distinguish: an
                // entry never written and an entry holding zero look identical here. The entry
                // address above is printed for exactly that reason.
                sb.Append(" NOT PRESENT (frame 0; never-written and zero are the same read)");
                return;
            }

            frame = pfn;
        }
    }
}
