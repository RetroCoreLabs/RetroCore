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
    // Looking at memory and tables without causing a fault, for the debugger and the monitor calls.
    public partial class CpuND500
    {
        /// <summary>
        /// Renders the current domain's program and data capability tables as text, read the
        /// same way translation reads them.
        /// </summary>
        /// <remarks>
        /// Decodes the documented fields (ND-05.009.4 section 4.2.3.2, Figure 9): for a program
        /// capability bit 15 direct/indirect and bits 0-12 the physical segment number; for a
        /// data capability bit 15 write permitted, bit 14 parameter access, bit 13 shared, bits
        /// 0-12 the physical segment number. Zero entries are omitted - a zero capability means
        /// the segment is simply not in the domain.
        /// </remarks>
        public string DumpCapabilityTables()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"capability tables for CED={regs.CED} (PS={regs.PS}, PSTP=0x{PSTP:X8})\n");

            for (int pass = 0; pass < 2; pass++)
            {
                bool isInstruction = pass == 0;
                sb.Append(isInstruction ? "  PROGRAM:\n" : "  DATA:\n");
                int shown = 0;
                for (int seg = 0; seg < MAXSEG; seg++)
                {
                    if (!TryReadGuestCapability(seg, isInstruction, 0, out ushort cap, false) || cap == 0)
                        continue;
                    shown++;
                    if (isInstruction)
                    {
                        sb.Append($"    seg {seg,2}: 0x{cap:X4} psn={cap & PC_PSN}"
                                + $"{((cap & PC_TYP) != 0 ? " INDIRECT" : "")}\n");
                    }
                    else
                    {
                        sb.Append($"    seg {seg,2}: 0x{cap:X4} psn={cap & DC_PSN}"
                                + $"{((cap & DC_WRP) != 0 ? " WRITE" : " read-only")}"
                                + $"{((cap & DC_PAC) != 0 ? " PARAM" : "")}"
                                + $"{((cap & DC_SHS) != 0 ? " SHARED" : "")}\n");
                    }
                }
                if (shown == 0)
                    sb.Append("    (none)\n");
            }
            return sb.ToString();
        }

        /// <summary>
        /// Reads one 32-bit word from PHYSICAL memory for inspection. Routes through the same
        /// physical path translation uses, so it sees the MPM window like the CPU does.
        /// </summary>
        public uint ReadPhysicalWord32ForInspection(uint physicalAddress) => ReadPhysical32(physicalAddress);

        /// <summary>Which MMU fault the latch currently describes - see <see cref="MmuFaultSeq"/>.</summary>
        public uint MmuFaultSeqForDiagnostics => MmuFaultSeq;

        /// <summary>Test/tooling helper: write a 32-bit word to PHYSICAL memory through the same path
        /// <see cref="ReadPhysical32"/> reads, so a hand-built structure (e.g. a context block for
        /// <c>StartProcessFromContextBlock</c>) round-trips with the CPU's own reads regardless of the
        /// host memory's endianness. Used by the nd-500-mon load-path helper test (task #46).</summary>
        public void WritePhysicalWord32ForInspection(uint physicalAddress, uint value) => WritePhysical32(physicalAddress, value);

        /// <summary>
        /// Translates a data address for INSPECTION - never traps, never throws.
        /// </summary>
        /// <param name="virtualAddress">Data-space virtual address.</param>
        /// <param name="physical">Physical address on success, 0 on refusal.</param>
        /// <returns>True if the address translates.</returns>
        public bool TryTranslateDataForInspection(uint virtualAddress, out uint physical)
            => TryTranslateForInspection(virtualAddress, false, out physical);

        private const int FaultWalkNone = 0;
        private const int FaultWalkPage = 1;
        private const int FaultWalkProtect = 2;

        // Per thread, like t_suppressMmuFaults: the walk runs on the servicer's thread.
        [ThreadStatic] private static bool t_faultWalk;
        [ThreadStatic] private static int t_faultWalkKind;
        [ThreadStatic] private static uint t_faultWalkWhere;
        [ThreadStatic] private static bool t_faultWalkIsWrite;
        [ThreadStatic] private static ushort t_faultWalkPsn;

        /// <summary>
        /// Walks a run of DATA bytes through the MMU, as a data access does, and reports the
        /// first PAGE FAULT it meets, with the fault context the walk would have latched for a
        /// trap - without raising a trap and without touching the trap latch.
        /// </summary>
        /// <param name="logicalAddress">First data-space logical address.</param>
        /// <param name="count">How many bytes.</param>
        /// <param name="isWrite">Walk as a write (true) or a read (false).</param>
        /// <param name="faultAddress">The first byte whose walk ended in a page fault.</param>
        /// <param name="where">MMWHERE code the walk set (0 = the walk path sets none).</param>
        /// <param name="faultIsWrite">Direction the walk recorded with the fault.</param>
        /// <param name="psn">Physical segment the walk used.</param>
        /// <returns>
        /// True when the first refused byte was refused with a page fault. False when every
        /// byte translates, or when the first refusal is a protect violation or any other
        /// refusal (null address, invalid domain).
        /// </returns>
        /// <remarks>
        /// For the servicer's DMEMRD/DMEMWR page-fault record (INd500ProcessHost.TryFindDataFault,
        /// nd500x fb39715 / nd100x db2b11b mfbus_find_nd500_data_fault). It runs the SAME walk
        /// (TranslateVirtualAddress) a data access runs; only the delivery differs. nd100x lets
        /// the walk raise the trap and then puts P1, the trap_saved fields and the trap state
        /// back; here the walk runs in inspection mode, which never raises and never writes the
        /// trap latch, so the parked process has nothing to put back. The fault context the
        /// walk passes to SetMmuFault and which of TriggerPageFault / TriggerProtectionViolation
        /// it calls are captured in per-thread fields instead.
        /// </remarks>
        public bool TryFindDataPageFault(uint logicalAddress, int count, bool isWrite,
            out uint faultAddress, out uint where, out bool faultIsWrite, out ushort psn)
        {
            faultAddress = 0;
            where = 0;
            faultIsWrite = false;
            psn = 0;

            bool savedSuppress = _suppressMmuFaults;
            bool savedWalk = t_faultWalk;
            _suppressMmuFaults = true;
            t_faultWalk = true;
            System.Threading.Interlocked.Increment(ref _inspectionsInFlight);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    uint va = logicalAddress + (uint)i;
                    t_faultWalkKind = FaultWalkNone;
                    t_faultWalkWhere = 0;
                    t_faultWalkIsWrite = false;
                    t_faultWalkPsn = 0;
                    if (TranslateVirtualAddress(va, isWrite, false) != 0)
                        continue;
                    if (t_faultWalkKind != FaultWalkPage)
                        return false;
                    faultAddress = va;
                    where = t_faultWalkWhere;
                    faultIsWrite = t_faultWalkIsWrite;
                    psn = t_faultWalkPsn;
                    return true;
                }
                return false;
            }
            finally
            {
                System.Threading.Interlocked.Decrement(ref _inspectionsInFlight);
                t_faultWalk = savedWalk;
                _suppressMmuFaults = savedSuppress;
            }
        }

        /// <summary>
        /// Translates for INSPECTION through either the program or the data capability table -
        /// never traps, never throws.
        /// </summary>
        /// <param name="virtualAddress">The address.</param>
        /// <param name="isInstruction">True to use the PROGRAM capability table.</param>
        /// <param name="physical">Physical address on success, 0 on refusal.</param>
        public bool TryTranslateForInspection(uint virtualAddress, bool isInstruction, out uint physical)
        {
            bool saved = _suppressMmuFaults;
            _suppressMmuFaults = true;
            System.Threading.Interlocked.Increment(ref _inspectionsInFlight);
            try
            {
                physical = TranslateVirtualAddress(virtualAddress, false, isInstruction);
                return physical != 0;
            }
            finally
            {
                System.Threading.Interlocked.Decrement(ref _inspectionsInFlight);
                _suppressMmuFaults = saved;
            }
        }

        /// <summary>
        /// Dumps raw CODE bytes in octal, the notation the ND listings use, so a stretch of
        /// instructions can be decoded by hand against the manual.
        /// </summary>
        /// <param name="virtualAddress">First address (program space).</param>
        /// <param name="count">How many bytes.</param>
        /// <remarks>
        /// Raw bytes deliberately, and physical reads only: running the DISASSEMBLER here would
        /// decode operands - which reads memory and can trap - on a CPU another thread may still
        /// be running. Bytes are inert. They are also the right evidence when a listing's
        /// instruction boundaries are in question, since they presume nothing.
        /// </remarks>
        public string DumpCodeBytesOctal(uint virtualAddress, int count)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < count; i++)
            {
                uint va = virtualAddress + (uint)i;
                if ((i % 8) == 0)
                {
                    sb.AppendLine();
                    sb.Append($"  VA 0x{va:X8} (0o{System.Convert.ToString(va, 8)}):");
                }
                if (!TryTranslateForInspection(va, true, out uint pa))
                {
                    sb.Append(" ??");
                    continue;
                }
                sb.Append($" {System.Convert.ToString(ReadPhysical8ForInspection(pa), 8).PadLeft(3, '0')}");
            }
            return sb.ToString();
        }

        /// <summary>Reads one byte from PHYSICAL memory for inspection.</summary>
        public byte ReadPhysical8ForInspection(uint physicalAddress)
            => (byte)(ReadPhysical32(physicalAddress & ~3u) >> (8 * (3 - (int)(physicalAddress & 3))));

        /// <summary>
        /// Reads one byte from PHYSICAL memory, bypassing translation - the monitor-call
        /// equivalent of the nd500x MonContext read_phys_byte callback.
        /// </summary>
        /// <param name="physicalAddress">Physical byte address.</param>
        /// <returns>The byte at that physical address.</returns>
        /// <remarks>
        /// Needed by MON 600B NDIX: every fecall except FE_INIT passes its packets as ND-100 WORD
        /// addresses, which the handler converts to ND-500 physical bytes ((word &lt;&lt; 1) -
        /// private). Those accesses must NOT go through the MMU.
        /// </remarks>
        public byte ReadPhysicalByteForMonitor(uint physicalAddress)
            => ReadPhysical8(physicalAddress, RetroCore.Abstractions.Memory.MemoryAccessType.Read);

        /// <summary>
        /// Writes one byte to PHYSICAL memory, bypassing translation - the monitor-call equivalent
        /// of the nd500x MonContext write_phys_byte callback.
        /// </summary>
        /// <param name="physicalAddress">Physical byte address.</param>
        /// <param name="value">Byte to store.</param>
        /// <remarks>See <see cref="ReadPhysicalByteForMonitor"/> for why MON 600B needs this.</remarks>
        public void WritePhysicalByteForMonitor(uint physicalAddress, byte value)
            => WritePhysical8(physicalAddress, value, RetroCore.Abstractions.Memory.MemoryAccessType.Write);

        /// <summary>
        /// Reads consecutive 32-bit words from DATA virtual memory for inspection, showing the
        /// physical address each resolves to. Never traps.
        /// </summary>
        /// <param name="virtualAddress">First address.</param>
        /// <param name="count">How many words.</param>
        public string DumpVirtualWords(uint virtualAddress, int count)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < count; i++)
            {
                uint va = virtualAddress + (uint)i * 4;
                if (!TryTranslateDataForInspection(va, out uint pa))
                {
                    sb.Append($"  VA 0x{va:X8} -> UNMAPPED ({LastPageFault ?? LastProtectionViolation ?? "no reason"})\n");
                    continue;
                }
                sb.Append($"  VA 0x{va:X8} -> PA 0x{pa:X8} = 0x{ReadPhysical32(pa):X8}\n");
            }
            return sb.ToString();
        }

        /// <summary>
        /// Walks a singly-linked list in PHYSICAL memory and reports each element, the way the
        /// swapper does with the data MMU switched off (DMOF).
        /// </summary>
        /// <param name="headPhysical">Physical address of the first element (0 = empty list).</param>
        /// <param name="linkOffset">Byte offset of the 32-bit link to the next element.</param>
        /// <param name="maxElements">Safety bound - a corrupt link must not spin forever.</param>
        /// <remarks>
        /// Reports the halfword at +8 for each element as well, because that is the field the
        /// swapper's startup scan tests against 1 before counting an element; a walk that finds
        /// elements but no match looks identical to an empty list from the fatal code alone.
        /// </remarks>
        public string DumpPhysicalList(uint headPhysical, uint linkOffset = 4, int maxElements = 32)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"physical list from 0x{headPhysical:X8} (link at +{linkOffset})\n");
            if (headPhysical == 0)
            {
                sb.Append("  (head is ZERO - empty list)");
                return sb.ToString();
            }

            uint cur = headPhysical;
            int n = 0;
            while (cur != 0 && n < maxElements)
            {
                uint link = ReadPhysical32(cur + linkOffset);
                ushort at8 = ReadPhysical16(cur + 8);
                sb.Append($"  [{n}] @0x{cur:X8} +8=0x{at8:X4}{(at8 == 1 ? " MATCH" : "")} link=0x{link:X8}\n");
                cur = link;
                n++;
            }
            if (cur != 0)
                sb.Append($"  ... stopped at {maxElements} elements (link still 0x{cur:X8})");
            else
                sb.Append($"  -> {n} elements");
            return sb.ToString();
        }

        /// <summary>
        /// Renders the NON-ZERO physical-segment-table entries as text, reading whichever table
        /// translation itself would read (SINTRAN's real one when <see cref="PSTP"/> is set,
        /// the emulator-built array otherwise).
        /// </summary>
        /// <param name="count">How many entries to scan from PSN 0. 64 covers the low segments.</param>
        /// <remarks>
        /// Diagnostic only, and deliberately NOT a page-faulting read - it goes through
        /// <see cref="ReadPstEntry"/>, which is a plain physical fetch, so dumping cannot itself
        /// disturb the run or raise a trap. Zero entries are omitted because on a real table they
        /// are the overwhelming majority and carry no information beyond "unmapped"; the summary
        /// line reports how many were skipped so an all-zero table is still obvious.
        /// </remarks>
        public string DumpPhysicalSegmentTable(int count = 64)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("PST source=").Append(PSTP != 0 ? $"GUEST @0x{PSTP:X8}" : "emulator-built");
            sb.Append(", scanning PSN 0..").Append(count - 1).Append('\n');

            int nonZero = 0;
            for (int psn = 0; psn < count && psn < MAX_PST; psn++)
            {
                PhysicalSegmentTableEntry e = ReadPstEntry(psn, out bool isZero);
                if (isZero)
                    continue;
                nonZero++;
                // Index mode names per ND-05.009.4 section 4.3: 0 direct, 1 single, 2 double.
                sb.Append($"  PSN {psn,4}: mode={e.IndexMode} pfn=0x{e.PhysicalPFN:X8} "
                        + $"(phys byte 0x{(e.PhysicalPFN << 11):X8})\n");

                // For an indexed segment, show the first few RAW index/page-table words. Raw,
                // deliberately: the whole question when a mapped page reads as zeros is whether
                // we are decoding the entry correctly, and a decoded view cannot answer that.
                if (e.IndexMode != PS_AZI)
                {
                    uint tableBase = e.PhysicalPFN << PGSHIFT;
                    sb.Append($"        raw index words @0x{tableBase:X8}:");
                    for (uint w = 0; w < 6; w++)
                        sb.Append($" [{w}]=0x{ReadPhysical32(tableBase + w * 4):X8}");
                    sb.Append('\n');
                }
            }
            sb.Append($"  -> {nonZero} mapped, {count - nonZero} ZERO (unmapped)");
            return sb.ToString();
        }

        public PhysicalSegmentTableEntry GetPSTEntry(int psn)
        {
            if (psn < 0 || psn >= MAX_PST)
                throw new ArgumentOutOfRangeException(nameof(psn), "PSN must be 0-8191");

            return PST[psn];
        }

        /// <summary>
        /// Check if MMU is enabled (debugger access)
        /// Returns true if either Program or Data MMU is enabled
        /// </summary>
        /// <returns>True if any MMU is enabled</returns>
        public bool IsMMUEnabled()
        {
            return programMMUEnabled || dataMMUEnabled;
        }

        /// <summary>
        /// Check if Program MMU is enabled
        /// </summary>
        /// <returns>True if Program MMU is enabled</returns>
        public bool IsProgramMMUEnabled()
        {
            return programMMUEnabled;
        }

        /// <summary>
        /// Check if Data MMU is enabled
        /// </summary>
        /// <returns>True if Data MMU is enabled</returns>
        public bool IsDataMMUEnabled()
        {
            return dataMMUEnabled;
        }
    }
}
