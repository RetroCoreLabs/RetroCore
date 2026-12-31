// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs
//
// Follows m68kmmu.h of MAME (https://github.com/mamedev/mame) in places,
// Copyright R. Belmont, Hans Ostermeyer, Sven Schnelle, BSD-3-Clause. See THIRD-PARTY-NOTICES.txt.

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// 68030 MMU page table walker. Translates logical addresses to physical addresses
    /// using the TC, CRP/SRP registers and multi-level page table descriptors.
    ///
    /// Translation algorithm:
    /// 1. Check Transparent Translation registers (TTR) for direct match
    /// 2. If MMU disabled (TC bit 31 = 0), return identity mapping
    /// 3. Select root pointer (SRP for supervisor if SRE, else CRP)
    /// 4. Walk table levels A, B, C using TC bit field widths
    /// 5. At each level, check descriptor type (DT bits 1:0)
    /// 6. Final page descriptor: extract physical address + page offset
    /// 7. Invalid descriptor → bus error exception
    /// </summary>
    internal static class MmuTranslator
    {
        private const uint DT_INVALID = 0;
        private const uint DT_PAGE = 1;
        private const uint DT_VALID_4BYTE = 2;
        private const uint DT_VALID_8BYTE = 3;

        /// <summary>
        /// Software-TLB size (direct-mapped). 4096 entries = 32 KB of arrays per CPU; large
        /// enough that a boot working set rarely collides. Must stay a power of two so the
        /// slot index is a single mask (<c>tag &amp; (TlbSize - 1)</c>).
        /// </summary>
        internal const int TlbSize = 4096;

        /// <summary>Tag value marking an empty TLB slot (no valid translation can produce it).</summary>
        private const uint TlbEmpty = 0xFFFFFFFFu;

        /// <summary>
        /// Translate a logical address to a physical address.
        /// Throws Cpu68KTrapException (BusError) on invalid descriptor.
        /// </summary>
        /// <remarks>Not inlined: see the note at the translated accesses in <see cref="MemoryAccess"/>.</remarks>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static uint TranslateAddress(ref CpuState cpu, uint logicalAddr, bool isRead)
        {
            // Step 1: Check Transparent Translation registers
            if (CheckTTR(ref cpu, logicalAddr, out uint ttrPhys))
                return ttrPhys;

            // Step 2: If MMU disabled, identity mapping
            if (cpu.MmuEnabled == 0)
                return logicalAddr;

            // Step 2.5: single-entry PLOAD ATC. The 68030 ROM preloads the ATC entry for an
            // address with PLOAD, then swaps CRP via PMOVEFD (FD = keep the ATC) before reading
            // that address — the read MUST use the preloaded translation, not a fresh walk against
            // the half-updated CRP/TC. Hit only on the exact preloaded page; all else still walks.
            if (cpu.AtcValid != 0 && (logicalAddr >> cpu.AtcPsBits) == cpu.AtcVpage)
                return cpu.AtcPhysBase | (logicalAddr & ((1u << cpu.AtcPsBits) - 1u));

            // Step 2.6: software TLB. The page table is static once the OS has built it, so a
            // successful translation can be cached and reused instead of re-walking 2-4 descriptors
            // on every access. This is the single biggest throughput win for an always-MMU machine
            // like the Mac IIci. The table is flushed wholesale on PMOVE TC/CRP/SRP, PFLUSH, and
            // reset (see FlushTlb), so cached entries can never outlive the mapping that produced
            // them. Page size (TC.PS) is >= 8 whenever the MMU is enabled, so vpage<<1 can never
            // collide with the TlbEmpty sentinel.
            uint[] tlbTag = cpu.MmuTlbTag;
            if (tlbTag == null)
            {
                AllocateTlb(ref cpu);
                tlbTag = cpu.MmuTlbTag;
            }
            int ps = (int)((cpu.TC >> 20) & 0xF);
            uint vpage = logicalAddr >> ps;
            uint tag = (vpage << 1) | (cpu.SupervisorFlag != 0 ? 1u : 0u);
            int slot = (int)(tag & (TlbSize - 1));
            if (tlbTag[slot] == tag)
                return cpu.MmuTlbPhys[slot] | (logicalAddr & ((1u << ps) - 1u));

            // Step 3: Walk page tables (may throw Cpu68KTrapException on an invalid descriptor —
            // in which case we deliberately do NOT cache anything).
            uint phys = WalkPageTables(ref cpu, logicalAddr, isRead);
            tlbTag[slot] = tag;
            cpu.MmuTlbPhys[slot] = phys & ~((1u << ps) - 1u);
            return phys;
        }

        /// <summary>
        /// The physical address <see cref="TranslateAddress"/> would give now, for a debugger.
        /// </summary>
        /// <remarks>
        /// The same order as <see cref="TranslateAddress"/>, the translations it has kept included, because the
        /// program uses those until they are flushed. Nothing is kept, nothing is thrown, and the tables are read
        /// without any effect on the machine.
        /// </remarks>
        /// <param name="cpu">
        /// The CPU state with the MMU registers. Not changed.
        /// </param>
        /// <param name="logicalAddr">
        /// The logical address.
        /// </param>
        /// <param name="physicalAddr">
        /// The physical address; the logical one with the MMU off.
        /// </param>
        /// <returns>
        /// False when no page maps the address: an access of the program would be a bus error.
        /// </returns>
        internal static bool TryLook(ref CpuState cpu, uint logicalAddr, out uint physicalAddr)
        {
            physicalAddr = logicalAddr;
            if (cpu.MmuEnabled == 0 || CheckTTR(ref cpu, logicalAddr, out _)) return true;
            if (cpu.AtcValid != 0 && (logicalAddr >> cpu.AtcPsBits) == cpu.AtcVpage)
            {
                physicalAddr = cpu.AtcPhysBase | (logicalAddr & ((1u << cpu.AtcPsBits) - 1u));
                return true;
            }

            if (cpu.MmuTlbTag != null)
            {
                int ps = (int)((cpu.TC >> 20) & 0xF);
                uint tag = ((logicalAddr >> ps) << 1) | (cpu.SupervisorFlag != 0 ? 1u : 0u);
                int slot = (int)(tag & (TlbSize - 1));
                if (cpu.MmuTlbTag[slot] == tag)
                {
                    physicalAddr = cpu.MmuTlbPhys[slot] | (logicalAddr & ((1u << ps) - 1u));
                    return true;
                }
            }

            return Mc68030Pmmu.WalkPageTables(ref cpu, logicalAddr, look: true, out physicalAddr, out _, out _);
        }

        /// <summary>
        /// Allocate the per-CPU software-TLB arrays and mark every slot empty. Called lazily the
        /// first time an MMU-on translation happens after construction or reset (which leave the
        /// <see cref="CpuState"/> arrays null).
        /// </summary>
        private static void AllocateTlb(ref CpuState cpu)
        {
            uint[] tags = new uint[TlbSize];
            for (int i = 0; i < TlbSize; i++)
                tags[i] = TlbEmpty;
            cpu.MmuTlbTag = tags;
            cpu.MmuTlbPhys = new uint[TlbSize];
        }

        /// <summary>
        /// Flush the entire software TLB. Must be called whenever the active mapping changes:
        /// a PMOVE to TC/CRP/SRP, a PFLUSH/PFLUSHA, or a CPU reset. Cheap and rare relative to
        /// the translations it protects. Safe to call before the arrays are allocated (no-op).
        /// </summary>
        internal static void FlushTlb(ref CpuState cpu)
        {
            uint[] tags = cpu.MmuTlbTag;
            if (tags == null)
                return;
            for (int i = 0; i < tags.Length; i++)
                tags[i] = TlbEmpty;
        }

        /// <summary>
        /// PLOAD: preload the single-entry ATC with the translation of <paramref name="addr"/>
        /// using the CURRENT MMU state, so a later access to the same page hits this entry even
        /// after a PMOVEFD CRP/SRP swap (which keeps the ATC). No-op when the MMU is off or the
        /// address is transparently translated; leaves the entry unchanged if the walk faults.
        /// </summary>
        /// <param name="cpu">CPU state to update.</param>
        /// <param name="addr">Logical address whose translation to preload.</param>
        internal static void PreloadAtc(ref CpuState cpu, uint addr)
        {
            if (cpu.MmuEnabled == 0)
                return;
            if (CheckTTR(ref cpu, addr, out _))
                return; // transparently translated — no ATC entry needed
            try
            {
                uint phys = WalkPageTables(ref cpu, addr, isRead: true);
                int ps = (int)((cpu.TC >> 20) & 0xF);
                cpu.AtcPsBits = ps;
                cpu.AtcVpage = addr >> ps;
                cpu.AtcPhysBase = phys & ~((1u << ps) - 1u);
                cpu.AtcValid = 1;
            }
            catch (Cpu68KTrapException)
            {
                // Invalid descriptor on preload — do not cache garbage; leave the entry as-is.
            }
        }

        /// <summary>
        /// Check TTR (Transparent Translation Registers) for a direct match.
        /// On 68030: TT0/TT1 (stored in ITT0/ITT1)
        /// On 68040: ITT0/ITT1 for instruction, DTT0/DTT1 for data
        /// </summary>
        private static bool CheckTTR(ref CpuState cpu, uint addr, out uint physAddr)
        {
            physAddr = addr; // Transparent = identity

            if (MatchesTTR(cpu.ITT0, addr, cpu.SupervisorFlag != 0))
                return true;
            if (MatchesTTR(cpu.ITT1, addr, cpu.SupervisorFlag != 0))
                return true;
            if (cpu.Is040Plus != 0)
            {
                if (MatchesTTR(cpu.DTT0, addr, cpu.SupervisorFlag != 0))
                    return true;
                if (MatchesTTR(cpu.DTT1, addr, cpu.SupervisorFlag != 0))
                    return true;
            }

            return false;
        }

        private static bool MatchesTTR(uint ttr, uint addr, bool isSupervisor)
        {
            // Bit 15: Enable
            if ((ttr & 0x8000) == 0)
                return false;

            // Bits 14-13: S field
            int sField = (int)((ttr >> 13) & 3);
            if (sField == 2 && !isSupervisor) return false; // Supervisor only
            // sField == 0: match both; sField == 1: reserved; sField == 3: reserved

            // Match address bits 31-24 with base/mask
            uint logBase = ttr & 0xFF000000;
            uint logMask = (ttr & 0x00FF0000) << 8; // Mask bits → address position
            uint addrHigh = addr & 0xFF000000;

            return ((addrHigh ^ logBase) & ~logMask) == 0;
        }

        /// <summary>
        /// Walk the 68030 page table hierarchy.
        /// Uses TC register to determine table level widths.
        /// </summary>
        private static uint WalkPageTables(ref CpuState cpu, uint logicalAddr, bool isRead)
        {
            uint tc = cpu.TC;

            // Extract TC fields — per Musashi m68kmmu.h and MC68030 User's Manual:
            //   Bit 31: E (enable)
            //   Bit 25: SRE (supervisor root pointer enable)
            //   Bit 24: FCL (function code lookup)
            //   Bits 23-20: PS (page size, 2^PS bytes)
            //   Bits 19-16: IS (initial shift)
            //   Bits 15-12: TIA (table A index width)
            //   Bits 11-8:  TIB (table B index width)
            //   Bits 7-4:   TIC (table C index width)
            //   Bits 3-0:   TID (table D index width)
            int psBits = (int)((tc >> 20) & 0xF); // PS — page size (2^PS bytes); frame-mask width
            int isBits = (int)((tc >> 16) & 0xF); // Initial shift
            int taBits = (int)((tc >> 12) & 0xF); // Table A index bits
            int tbBits = (int)((tc >> 8) & 0xF);  // Table B index bits
            int tcBits = (int)((tc >> 4) & 0xF);  // Table C index bits
            int tdBits = (int)(tc & 0xF);          // Table D index bits

            // Select root pointer: SRP for supervisor (if SRE set), else CRP
            bool useSRP = (tc & 0x02000000) != 0 && cpu.SupervisorFlag != 0;
            uint rootAddr = useSRP ? cpu.SRP : cpu.CRP;
            uint rootLimit = useSRP ? cpu.SRPLimit : cpu.CRPLimit;

            // Safety: if root pointer is zero or DT is not a valid table type, return identity mapping.
            // This handles the case where the ROM enables MMU (sets TC bit 31) before
            // fully populating the page tables, OR when garbage data is loaded via PMOVE (e.g.
            // ADB MMU context blocks contain XOR-walk test residue after DiagMon RAM test).
            //
            // CRP/SRP upper 32 bits (rootLimit) format:
            //   Bit 31: L/U (limit direction)
            //   Bits 30-16: Limit value
            //   Bits 15-2: Reserved
            //   Bits 1-0: DT (descriptor type)
            //
            // Valid root-pointer DT values are DT_VALID_4BYTE (2) and DT_VALID_8BYTE (3).
            // DT_INVALID (0) means no table; DT_PAGE (1) is a page descriptor — both are
            // illegal for a root pointer and indicate garbage content. Fall back to identity.
            int rootDT = (int)(rootLimit & 3);
            if (rootAddr == 0 || rootDT < DT_VALID_4BYTE)
                return logicalAddr;

            // Determine descriptor size from root pointer DT field
            int descSize = (rootDT == 3) ? 8 : 4; // DT=11 → 8-byte, DT=10 → 4-byte

            // Current state
            uint tableBase = rootAddr & 0xFFFFFFFC; // Align to 4 bytes
            int bitPos = isBits; // Current bit position in logical address

            // Walk Table A
            if (taBits > 0)
            {
                int index = ExtractBits(logicalAddr, bitPos, taBits);
                uint descAddr = tableBase + (uint)(index * descSize);
                uint desc = cpu.Bus.ReadMemory32(descAddr);
                int dt = (int)(desc & 3);



                if (dt == DT_INVALID)
                    ThrowMmuFault(ref cpu, logicalAddr, isRead);

                if (dt == DT_PAGE)
                {
                    uint pageDesc = (descSize == 8) ? cpu.Bus.ReadMemory32(descAddr + 4) : desc;
                    return ExtractPageAddress(pageDesc, logicalAddr, bitPos + taBits, psBits);
                }

                // For 8-byte descriptors: first long = limit/DT, second long = table base address.
                // For 4-byte descriptors: single long = table base address | DT.
                if (descSize == 8)
                    tableBase = cpu.Bus.ReadMemory32(descAddr + 4) & 0xFFFFFFF0;
                else
                    tableBase = desc & 0xFFFFFFF0;

                descSize = (dt == DT_VALID_8BYTE) ? 8 : 4;
                bitPos += taBits;
            }

            // Walk Table B
            if (tbBits > 0)
            {
                int index = ExtractBits(logicalAddr, bitPos, tbBits);
                uint descAddr = tableBase + (uint)(index * descSize);
                uint desc = cpu.Bus.ReadMemory32(descAddr);
                int dt = (int)(desc & 3);



                if (dt == DT_INVALID)
                    ThrowMmuFault(ref cpu, logicalAddr, isRead);

                if (dt == DT_PAGE)
                {
                    uint pageDesc = (descSize == 8) ? cpu.Bus.ReadMemory32(descAddr + 4) : desc;
                    return ExtractPageAddress(pageDesc, logicalAddr, bitPos + tbBits, psBits);
                }

                if (descSize == 8)
                    tableBase = cpu.Bus.ReadMemory32(descAddr + 4) & 0xFFFFFFF0;
                else
                    tableBase = desc & 0xFFFFFFF0;

                descSize = (dt == DT_VALID_8BYTE) ? 8 : 4;
                bitPos += tbBits;
            }

            // Walk Table C
            if (tcBits > 0)
            {
                int index = ExtractBits(logicalAddr, bitPos, tcBits);
                uint descAddr = tableBase + (uint)(index * descSize);
                uint desc = cpu.Bus.ReadMemory32(descAddr);
                int dt = (int)(desc & 3);



                if (dt == DT_INVALID)
                    ThrowMmuFault(ref cpu, logicalAddr, isRead);

                if (dt == DT_PAGE)
                {
                    uint pageDesc = (descSize == 8) ? cpu.Bus.ReadMemory32(descAddr + 4) : desc;
                    return ExtractPageAddress(pageDesc, logicalAddr, bitPos + tcBits, psBits);
                }

                if (descSize == 8)
                    tableBase = cpu.Bus.ReadMemory32(descAddr + 4) & 0xFFFFFFF0;
                else
                    tableBase = desc & 0xFFFFFFF0;
                descSize = (dt == DT_VALID_8BYTE) ? 8 : 4;
                bitPos += tcBits;
            }

            // Walk Table D
            if (tdBits > 0)
            {
                int index = ExtractBits(logicalAddr, bitPos, tdBits);
                uint descAddr = tableBase + (uint)(index * descSize);
                uint desc = cpu.Bus.ReadMemory32(descAddr);
                int dt = (int)(desc & 3);

                if (dt == DT_INVALID)
                    ThrowMmuFault(ref cpu, logicalAddr, isRead);

                if (dt == DT_PAGE)
                {
                    uint pageDesc = (descSize == 8) ? cpu.Bus.ReadMemory32(descAddr + 4) : desc;
                    return ExtractPageAddress(pageDesc, logicalAddr, bitPos + tdBits, psBits);
                }

                // No more levels after D — treat as invalid
                ThrowMmuFault(ref cpu, logicalAddr, isRead);
            }

            // Should not reach here — means no table levels had page descriptors
            ThrowMmuFault(ref cpu, logicalAddr, isRead);
            return 0; // Unreachable
        }

        /// <summary>
        /// Extract index bits from a logical address.
        /// bitPos = starting bit position (0 = MSB), width = number of bits.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int ExtractBits(uint addr, int bitPos, int width)
        {
            if (width == 0) return 0;
            return (int)((addr << bitPos) >> (32 - width));
        }

        /// <summary>
        /// Extract physical address from a page descriptor (DT=01).
        /// Page base in upper bits, combined with page offset from logical address.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint ExtractPageAddress(uint descriptor, uint logicalAddr, int usedBits, int pageSizeBits)
        {
            // Page-frame base is masked to the PAGE SIZE (TC.PS), exactly like the MC68030 and
            // MAME's m68kmmu.h:441 (`table &= ~0 << pagesize`). It is NOT masked to the
            // accumulated table-index bit count: for an EARLY-TERMINATION page descriptor those
            // differ, and masking by the index count wrongly zeroes the high frame bits — which
            // collapsed the Mac IIci slot-0xB framebuffer to physical 0 and let its VRAM fill
            // overwrite the live code, derailing the boot just after the PMMU was enabled.
            uint frameMask = 0xFFFFFFFFu << pageSizeBits;
            uint pageBase = descriptor & frameMask;
            // Page offset = the logical-address bits below the consumed index bits (low
            // 32-usedBits bits — wider than PS for an early-termination descriptor). This is
            // MAME's `addr_in >> pageshift` (m68kmmu.h:442); our usedBits == MAME's pageshift.
            uint offset = usedBits >= 32 ? 0u : (logicalAddr & (0xFFFFFFFFu >> usedBits));
            // ADD (not OR) to match MAME (:442); for a page-size-aligned frame this equals OR.
            return pageBase + offset;
        }

        /// <summary>
        /// Throw an MMU bus error for an invalid translation.
        /// </summary>
        private static void ThrowMmuFault(ref CpuState cpu, uint logicalAddr, bool isRead)
        {
            throw new Cpu68KTrapException(
                TrapVector.BusError,
                cpu.PC,
                cpu.PPC,
                logicalAddr,
                isRead);
        }

        /// <summary>
        /// Perform PTEST — test translation and populate MMUSR.
        /// </summary>
        internal static void TestAddress(ref CpuState cpu, uint logicalAddr, bool isRead)
        {
            cpu.MMUSR = 0;

            // Check TTR first
            if (CheckTTR(ref cpu, logicalAddr, out uint ttrPhys))
            {
                cpu.MMUSR = (ttrPhys & 0xFFFFF000) | 0x0003; // T=1, R=1
                return;
            }

            if (cpu.MmuEnabled == 0)
            {
                cpu.MMUSR = (logicalAddr & 0xFFFFF000) | 0x0001; // R=1 (identity)
                return;
            }

            // Try the walk — catch bus error to set B bit
            try
            {
                uint physAddr = WalkPageTables(ref cpu, logicalAddr, isRead);
                cpu.MMUSR = (physAddr & 0xFFFFF000) | 0x0001; // R=1 (resident)
            }
            catch (Cpu68KTrapException)
            {
                cpu.MMUSR = (logicalAddr & 0xFFFFF000) | 0x0800; // B=1 (bus error)
            }
        }
    }
}
