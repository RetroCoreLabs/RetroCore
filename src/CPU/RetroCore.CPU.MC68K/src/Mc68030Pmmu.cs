// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs
//
// Follows m68kmmu.h of MAME (https://github.com/mamedev/mame) in places,
// Copyright R. Belmont, Hans Ostermeyer, Sven Schnelle, BSD-3-Clause. See THIRD-PARTY-NOTICES.txt.

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// 68030 / 68040 on-chip PMMU as a pluggable <see cref="IAddressTranslator"/>.
    ///
    /// <para>
    /// Implements the Option E MMU architecture: machines plug this into
    /// <see cref="CpuState.Translator"/> when they have a 68030 with PMMU
    /// (Sun-3x, Mac SE/30, Mac IIci, NeXTstation). 68000/010/020-based machines
    /// leave the translator null. Sun-3 with 68020 + external Sun-3 MMU plugs
    /// in a separate <c>Sun3MMU</c> implementation from <c>Chips.Sun</c> instead.
    /// </para>
    ///
    /// <para>
    /// MMU register state (TC, SRP, CRP, ITT0/1, DTT0/1, MMUSR, MmuEnabled)
    /// stays on <see cref="CpuState"/> so the existing PMOVE / PFLUSH / PTEST
    /// instruction handlers in <c>Templates\MMU.template.cs</c> keep working
    /// without modification — they continue to mutate <c>cpu.TC</c>,
    /// <c>cpu.SRP</c>, etc. directly. After a TC write, the handler should
    /// call <see cref="Flush"/> to drop any cached translations.
    /// </para>
    ///
    /// <para>
    /// This class is the canonical home of the page-table walk logic. The
    /// algorithm is lifted verbatim from the previous <c>MmuTranslator</c>
    /// static helper (preserved per the no-rewrite porting rule); only the
    /// dispatch shell changed from static method to instance method on a
    /// sealed class implementing <see cref="IAddressTranslator"/>.
    /// </para>
    /// </summary>
    public sealed class Mc68030Pmmu : IAddressTranslator
    {
        private readonly MC68KCpu _cpu;

        /// <summary>
        /// Construct the PMMU bound to a CPU instance. The PMMU reads its
        /// register state from <c>_cpu.State</c> on every translation, so the
        /// existing PMOVE handlers don't need to know the PMMU exists.
        /// </summary>
        /// <param name="cpu">Owning CPU; back-reference so we can read TC / CRP / SRP / ITT0 / ITT1 / supervisor flag / MmuEnabled.</param>
        public Mc68030Pmmu(MC68KCpu cpu)
        {
            _cpu = cpu;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Never raised. A data breakpoint on a logical address is served by the CPU, for every way it has to
        /// memory: see <see cref="MC68KCpu.WatchLogicalAccesses"/>.
        /// </remarks>
#pragma warning disable CS0067 // Event is never used: the interface asks for it, the CPU reports the accesses itself.
        public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            ref CpuState cpu = ref _cpu.State;

            // Step 1: Check Transparent Translation registers
            if (CheckTTR(ref cpu, virtualAddr, out uint ttrPhys))
            {
                physicalAddr = ttrPhys;
                space = 0;
                fault = TranslationFault.None;
                return true;
            }

            // Step 2: If MMU disabled, identity mapping
            if (cpu.MmuEnabled == 0)
            {
                physicalAddr = virtualAddr;
                space = 0;
                fault = TranslationFault.None;
                return true;
            }

            // Step 3: Walk page tables — non-throwing variant.
            return WalkPageTables(ref cpu, virtualAddr, look: false,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            // 68030 PMMU has no per-context page tables — contextOverride is
            // ignored. Same algorithm as Translate, but the descriptors are
            // looked at and not read: the caller is the debugger, not the program.
            ref CpuState cpu = ref _cpu.State;

            if (CheckTTR(ref cpu, virtualAddr, out uint ttrPhys))
            {
                physicalAddr = ttrPhys;
                space = 0;
                fault = TranslationFault.None;
                return true;
            }

            if (cpu.MmuEnabled == 0)
            {
                physicalAddr = virtualAddr;
                space = 0;
                fault = TranslationFault.None;
                return true;
            }

            return WalkPageTables(ref cpu, virtualAddr, look: true,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            // Implemented in MmuTranslator.TestAddress today via try/catch around
            // the throwing walker. After this refactor the walker is non-
            // throwing, so TestAddress and Translate are the same code modulo
            // ref/mod-bit updates. PTEST mutates MMUSR but NOT the PTE itself.
            return TranslateAtContext(virtualAddr, kind, sideChannel, -1,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// No software TLB cached yet — the existing 68030 PMMU implementation
        /// walks page tables on every access. PFLUSH/PFLUSHA/PFLUSHN are no-ops
        /// at this layer. When a software TLB is added (see retrocore-cpu-mmu
        /// §"Software TLB"), the scope/context/virtualAddr arguments become
        /// load-bearing.
        /// </remarks>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            // No-op until software TLB is added.
        }

        /// <inheritdoc/>
        public void Reset()
        {
            // PMMU register state lives on CpuState — the CPU's Reset() clears
            // it. Nothing to reset on the translator itself.
        }

        // ── Internal helpers — algorithm preserved from MmuTranslator ──────

        private const uint DT_INVALID = 0;
        private const uint DT_PAGE = 1;
        private const uint DT_VALID_4BYTE = 2;
        private const uint DT_VALID_8BYTE = 3;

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
        /// Walk the 68030 page table hierarchy. Non-throwing variant of the
        /// previous MmuTranslator.WalkPageTables — returns false + fault enum
        /// on invalid descriptors so the CPU's MemoryAccess wrapper can throw
        /// the architecture-specific trap on the cold path only.
        ///
        /// Uses TC register to determine table level widths.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state with the MMU registers. Not changed.
        /// </param>
        /// <param name="logicalAddr">
        /// The logical address.
        /// </param>
        /// <param name="look">
        /// True for a debugger: the descriptors are read without any effect on the machine.
        /// </param>
        /// <param name="physicalAddr">
        /// The physical address when a page maps the logical one.
        /// </param>
        /// <param name="space">
        /// Always 0.
        /// </param>
        /// <param name="fault">
        /// Why there is no physical address.
        /// </param>
        /// <returns>
        /// True when a page maps the address.
        /// </returns>
        internal static bool WalkPageTables(ref CpuState cpu, uint logicalAddr, bool look,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            space = 0;
            physicalAddr = 0;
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
            {
                physicalAddr = logicalAddr;
                fault = TranslationFault.None;
                return true;
            }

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
                uint desc = ReadDescriptor(ref cpu, look, descAddr);
                int dt = (int)(desc & 3);

                if (dt == DT_INVALID)
                { fault = TranslationFault.PageFault; return false; }

                if (dt == DT_PAGE)
                {
                    uint pageDesc = (descSize == 8) ? ReadDescriptor(ref cpu, look, descAddr + 4) : desc;
                    physicalAddr = ExtractPageAddress(pageDesc, logicalAddr, bitPos + taBits, psBits);
                    fault = TranslationFault.None;
                    return true;
                }

                // For 8-byte descriptors: first long = limit/DT, second long = table base address.
                // For 4-byte descriptors: single long = table base address | DT.
                if (descSize == 8)
                    tableBase = ReadDescriptor(ref cpu, look, descAddr + 4) & 0xFFFFFFF0;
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
                uint desc = ReadDescriptor(ref cpu, look, descAddr);
                int dt = (int)(desc & 3);

                if (dt == DT_INVALID)
                { fault = TranslationFault.PageFault; return false; }

                if (dt == DT_PAGE)
                {
                    uint pageDesc = (descSize == 8) ? ReadDescriptor(ref cpu, look, descAddr + 4) : desc;
                    physicalAddr = ExtractPageAddress(pageDesc, logicalAddr, bitPos + tbBits, psBits);
                    fault = TranslationFault.None;
                    return true;
                }

                if (descSize == 8)
                    tableBase = ReadDescriptor(ref cpu, look, descAddr + 4) & 0xFFFFFFF0;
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
                uint desc = ReadDescriptor(ref cpu, look, descAddr);
                int dt = (int)(desc & 3);

                if (dt == DT_INVALID)
                { fault = TranslationFault.PageFault; return false; }

                if (dt == DT_PAGE)
                {
                    uint pageDesc = (descSize == 8) ? ReadDescriptor(ref cpu, look, descAddr + 4) : desc;
                    physicalAddr = ExtractPageAddress(pageDesc, logicalAddr, bitPos + tcBits, psBits);
                    fault = TranslationFault.None;
                    return true;
                }

                if (descSize == 8)
                    tableBase = ReadDescriptor(ref cpu, look, descAddr + 4) & 0xFFFFFFF0;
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
                uint desc = ReadDescriptor(ref cpu, look, descAddr);
                int dt = (int)(desc & 3);

                if (dt == DT_INVALID)
                { fault = TranslationFault.PageFault; return false; }

                if (dt == DT_PAGE)
                {
                    uint pageDesc = (descSize == 8) ? ReadDescriptor(ref cpu, look, descAddr + 4) : desc;
                    physicalAddr = ExtractPageAddress(pageDesc, logicalAddr, bitPos + tdBits, psBits);
                    fault = TranslationFault.None;
                    return true;
                }

                // No more levels after D — treat as invalid
                fault = TranslationFault.PageFault;
                return false;
            }

            // Should not reach here — means no table levels had page descriptors
            fault = TranslationFault.PageFault;
            return false;
        }

        // One long of a descriptor: read as the program's walk reads it, or looked at for a debugger, so that a
        // root pointer that names a chip by mistake does not read the chip.
        private static uint ReadDescriptor(ref CpuState cpu, bool look, uint address)
            => look ? cpu.Bus.ReadMemory32(address, ReadFlags.Debugger) : cpu.Bus.ReadMemory32(address);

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
            // Page-frame base is masked to the PAGE SIZE (TC.PS), per the MC68030 manual
            // (Fig. 5-20 early-termination descriptor: address field PA31-PA8, masked to the
            // page boundary — for a 32K page the low 15 bits are discarded) and MAME
            // m68kmmu.h:441 (`table &= ~0 << pagesize`). NOT masked to the accumulated index
            // bit count — for an EARLY-TERMINATION descriptor (the Mac IIci's NuBus-slot /
            // framebuffer mappings) those differ, and masking by the index count wrongly zeroes
            // the high frame bits, collapsing the slot-0xB framebuffer to physical 0.
            uint frameMask = 0xFFFFFFFFu << pageSizeBits;
            uint pageBase = descriptor & frameMask;
            // Page offset = the logical-address bits below the consumed index bits (low
            // 32-usedBits bits — wider than PS for early termination). MAME: addr_in >> pageshift.
            uint offset = usedBits >= 32 ? 0u : (logicalAddr & (0xFFFFFFFFu >> usedBits));
            return pageBase + offset; // ADD per MAME (:442); equals OR for a page-aligned frame
        }
    }
}
