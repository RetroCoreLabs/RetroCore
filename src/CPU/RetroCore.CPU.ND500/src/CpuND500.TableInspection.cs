//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    // Looking at the processor's segment and page tables without disturbing it: no trap, no page
    // marked as used, no register written. Used by the nd500.* commands. Written new for this
    // repository. The old commands decoded the page tables themselves, with a page number shifted
    // two places and always four bytes to an entry; the address translation has since been
    // corrected (see ReadPageTableEntry), so this reads the tables with the translation's own
    // methods and cannot differ from it.
    public partial class CpuND500
    {
        /// <summary>Where a capability was read.</summary>
        public enum CapabilitySource
        {
            /// <summary>The emulator's own tables, which its program loader fills in.</summary>
            Loader,

            /// <summary>The operating system's table, on the process segment (register PS).</summary>
            ProcessSegment,

            /// <summary>The operating system's table at the address in register DITBASE.</summary>
            DomainTable,
        }

        /// <summary>Every step of one address translation, with the reason when it stops.</summary>
        public struct TranslationSteps
        {
            /// <summary>Domain the address was looked up in.</summary>
            public byte Domain;

            /// <summary>Logical segment, 0 to 31: the five top bits of the address.</summary>
            public int Segment;

            /// <summary>Index into the first table of a segment with two table levels.</summary>
            public int L1Index;

            /// <summary>Index into the page table.</summary>
            public int L2Index;

            /// <summary>Byte within the 2048-byte page.</summary>
            public int Offset;

            /// <summary>The capability of the segment; 0 when the segment is not in the domain.</summary>
            public ushort Capability;

            /// <summary>Where the capability was read.</summary>
            public CapabilitySource Source;

            /// <summary>Physical segment number out of the capability.</summary>
            public int PhysicalSegment;

            /// <summary>The physical segment's entry in the segment table.</summary>
            public PhysicalSegmentTableEntry SegmentEntry;

            /// <summary>Physical address of the entry read in the first table; 0 when none was read.</summary>
            public uint L1EntryAddress;

            /// <summary>The entry read in the first table.</summary>
            public PageTableEntry L1Entry;

            /// <summary>Physical address of the entry read in the page table; 0 when none was read.</summary>
            public uint L2EntryAddress;

            /// <summary>The entry read in the page table.</summary>
            public PageTableEntry L2Entry;

            /// <summary>The physical address; only right when <see cref="Refusal"/> is null.</summary>
            public uint Physical;

            /// <summary>Why the address has no physical address, or null when it has one.</summary>
            public string? Refusal;
        }

        /// <summary>Entries in one page table: it fills one page, so 1024 on the ND-500 and 512 on the ND-5000.</summary>
        public int PageTableEntries => L2IndexMask + 1;

        /// <summary>Entries in the first table of a segment with two levels: 64 on the ND-500 and 128 on the ND-5000.</summary>
        public int FirstTableEntries => L1IndexMask + 1;

        /// <summary>Bytes in one table entry: 2 on the ND-500 and 4 on the ND-5000.</summary>
        public int TableEntryBytes => PageTableEntryStride;

        /// <summary>Whether the segment table is the operating system's own, in memory, and not the one the program loader fills in.</summary>
        public bool UsesGuestSegmentTable => PSTP != 0;

        /// <summary>Reads one entry of the segment table that address translation uses.</summary>
        /// <param name="physicalSegment">Physical segment number, 0 to 8191.</param>
        /// <param name="isZero">True when the entry is empty: no such segment.</param>
        /// <returns>The entry.</returns>
        public PhysicalSegmentTableEntry InspectSegmentEntry(int physicalSegment, out bool isZero)
        {
            return ReadPstEntry(physicalSegment, out isZero);
        }

        /// <summary>Reads one entry of a page table, in the layout of this processor.</summary>
        /// <param name="physicalAddress">Physical address of the entry.</param>
        /// <param name="raw">The entry as it stands in memory.</param>
        /// <returns>The entry, taken apart.</returns>
        public PageTableEntry InspectPageTableEntry(uint physicalAddress, out uint raw)
        {
            raw = PageTableEntryStride == 2 ? ReadPhysical16(physicalAddress) : ReadPhysical32(physicalAddress);
            return ReadPageTableEntry(physicalAddress);
        }

        /// <summary>
        /// Reads the capability of one segment of any domain, from the table that address
        /// translation would use.
        /// </summary>
        /// <param name="domain">Domain number.</param>
        /// <param name="segment">Logical segment, 0 to 31.</param>
        /// <param name="isInstruction">True for the program capability, false for the data capability.</param>
        /// <param name="source">Where it was read.</param>
        /// <returns>The capability; 0 when the segment is not in the domain.</returns>
        /// <remarks>
        /// The order of the three places is that of the translation: the process segment, the
        /// table at DITBASE, the loader's own. The table layout is the domain information table
        /// (ND-05.009.4 section 4.2.3.3, Table 6): 256 bytes to a domain, the program
        /// capabilities first, the data capabilities from byte 64, two bytes to a segment.
        /// </remarks>
        public ushort InspectCapability(byte domain, int segment, bool isInstruction, out CapabilitySource source)
        {
            uint offset = domain * 256u + (isInstruction ? 0u : 64u) + (uint)segment * 2u;

            if (PSTP != 0 && regs.PS != 0)
            {
                PhysicalSegmentTableEntry process = ReadPstEntry((int)regs.PS, out bool isZero);
                TranslationSteps steps = default;
                steps.SegmentEntry = process;
                steps.L2Index = (int)(offset >> PGSHIFT);
                steps.Offset = (int)(offset & PAGE_OFFSET_MASK);
                if (!isZero) WalkSegment(ref steps);

                // The hardware refuses two table levels on a process segment (ND-05.020.01 chapter
                // 11, nanostate 4), and so does TryReadGuestCapability.
                source = CapabilitySource.ProcessSegment;
                if (isZero || process.IndexMode > PS_ASI || steps.Refusal != null) return 0;
                return ReadPhysical16(steps.Physical);
            }

            if (UseFlatDitCapabilities && regs.DITBASE != 0)
            {
                source = CapabilitySource.DomainTable;
                return ReadPhysical16(regs.DITBASE + offset);
            }

            source = CapabilitySource.Loader;
            ProcessControlBlock block = PCBTable[domain];
            return isInstruction ? block.ProgramCapabilities[segment] : block.DataCapabilities[segment];
        }

        /// <summary>Follows an address through the tables and keeps every step.</summary>
        /// <param name="domain">Domain to look it up in.</param>
        /// <param name="address">The program's address.</param>
        /// <param name="isInstruction">True for an instruction fetch, false for data.</param>
        /// <param name="isWrite">True when the access is a write, which a read-only segment or page refuses.</param>
        /// <returns>The steps.</returns>
        /// <remarks>
        /// The tables are followed whether address translation is switched on or not. With it off
        /// the processor uses the address as it is.
        /// </remarks>
        public TranslationSteps InspectTranslation(byte domain, uint address, bool isInstruction, bool isWrite)
        {
            TranslationSteps steps = default;
            steps.Domain = domain;
            steps.Segment = (int)((address >> SGSHIFT) & 0x1F);
            steps.L1Index = (int)((address >> L1IndexShift) & L1IndexMask);
            steps.L2Index = (int)((address >> L2IndexShift) & L2IndexMask);
            steps.Offset = (int)(address & PAGE_OFFSET_MASK);
            steps.Capability = InspectCapability(domain, steps.Segment, isInstruction, out steps.Source);
            steps.PhysicalSegment = steps.Capability & PC_PSN;

            if (steps.Capability == 0)
            {
                steps.Refusal = "the segment is not in the domain";
                return steps;
            }

            if (isInstruction && (steps.Capability & PC_TYP) != 0)
            {
                steps.Refusal = "the capability is a gate to another domain, which only a call can go through";
                return steps;
            }

            if (isWrite && !isInstruction && (steps.Capability & DC_WRP) == 0)
            {
                steps.Refusal = "the segment is read-only";
                return steps;
            }

            steps.SegmentEntry = ReadPstEntry(steps.PhysicalSegment, out bool isZero);
            if (isZero)
            {
                steps.Refusal = "the physical segment has no entry in the segment table";
                return steps;
            }

            WalkSegment(ref steps);
            if (steps.Refusal == null && isWrite && steps.L2EntryAddress != 0 && steps.L2Entry.IsReadOnly)
            {
                steps.Refusal = "the page is read-only";
            }

            return steps;
        }

        /// <summary>Reads data at a program's address for a command, without a trap when it cannot be read.</summary>
        /// <param name="address">Address in the data space of the executing domain.</param>
        /// <param name="value">The 32-bit word, most significant byte first; 0 when it cannot be read.</param>
        /// <returns>False when a byte of it has no physical address.</returns>
        public bool TryInspectData32(uint address, out uint value)
        {
            value = 0;
            for (uint i = 0; i < 4; i++)
            {
                uint physical = address + i;
                if (dataMMUEnabled)
                {
                    TranslationSteps steps = InspectTranslation((byte)regs.CED, physical, isInstruction: false, isWrite: false);
                    if (steps.Refusal != null)
                    {
                        value = 0;
                        return false;
                    }

                    physical = steps.Physical;
                }

                value = (value << 8) | ReadPhysical8(physical, RetroCore.Abstractions.Memory.MemoryAccessType.Read);
            }

            return true;
        }

        // From the segment's entry to the physical address, as TranslateThroughPst does it, but
        // without its traps and without marking the page as used.
        private void WalkSegment(ref TranslationSteps steps)
        {
            uint table = steps.SegmentEntry.PhysicalPFN << PGSHIFT;
            uint page;

            switch (steps.SegmentEntry.IndexMode)
            {
                case PS_AZI:
                    if (steps.L1Index != 0 || steps.L2Index != 0)
                    {
                        steps.Refusal = "the segment is one page, and the address is beyond it";
                        return;
                    }

                    page = steps.SegmentEntry.PhysicalPFN;
                    break;

                case PS_ASI:
                    if (steps.L1Index != 0)
                    {
                        steps.Refusal = "the segment has one page table, and the address is beyond it";
                        return;
                    }

                    if (!ReadLastTable(ref steps, table)) return;
                    page = steps.L2Entry.PhysicalPFN;
                    break;

                case PS_ADI:
                    steps.L1EntryAddress = table + (uint)(steps.L1Index * PageTableEntryStride);
                    steps.L1Entry = ReadPageTableEntry(steps.L1EntryAddress);
                    if (!steps.L1Entry.IsValid)
                    {
                        steps.Refusal = "the entry in the first table is empty";
                        return;
                    }

                    if (!ReadLastTable(ref steps, steps.L1Entry.PhysicalPFN << PGSHIFT)) return;
                    page = steps.L2Entry.PhysicalPFN;
                    break;

                default:
                    steps.Refusal = "the segment's entry has index mode 3, which does not exist";
                    return;
            }

            steps.Physical = (page << PGSHIFT) | (uint)steps.Offset;
        }

        private bool ReadLastTable(ref TranslationSteps steps, uint table)
        {
            steps.L2EntryAddress = table + (uint)(steps.L2Index * PageTableEntryStride);
            steps.L2Entry = ReadPageTableEntry(steps.L2EntryAddress);
            if (steps.L2Entry.IsValid) return true;
            steps.Refusal = "the page is not in memory: its page table entry is empty";
            return false;
        }
    }
}
