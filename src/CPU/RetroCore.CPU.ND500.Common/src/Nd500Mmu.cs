//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.ND500.Common
{
    /// <summary>Bus memory-space discriminator for a translated ND-500 access (the
    /// <c>out int space</c> of <see cref="IAddressTranslator"/>). ND-500 splits instruction text
    /// (program capability) from data (data capability), exactly like the ND-100 I-space/D-space
    /// split in the retrocore-cpu-mmu pattern.</summary>
    public enum Nd500Space
    {
        /// <summary>Instruction text - resolved through the program-capability array (pcb_pc).</summary>
        Instruction = 0,

        /// <summary>Data - resolved through the data-capability array (pcb_dc).</summary>
        Data = 1,
    }

    /// <summary>
    /// The GENERIC ND-500/5000 address translator: the capability -&gt; PST -&gt; PTE three-level walk
    /// that turns an ND-500 virtual byte address into a physical one, exposed through the ecosystem's
    /// <see cref="IAddressTranslator"/> so ONE implementation serves both the functional macrocode CPU
    /// (<c>CpuND500</c>) and the microcode CPU (<c>CpuND5000UC</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// EVIDENCE: the walk is the same three-level model implemented independently by the PROVEN
    /// functional MMU (<c>Emulated.HW\ND\CPU\ND500\CpuND500.MMU.cs</c> - runs the swapper on the 3022
    /// track) and by the microcode session's pure <c>MmsUnit</c> (<c>CPU.Microcode.ND5000UC\src\MmsUnit.cs</c>,
    /// derived from <c>spec\ND500_MMU_SPECIFICATION.md</c> + the running nd500x C emulator
    /// <c>nd500_mmu.c</c>). This class carries that walk; a differential test asserts it agrees with
    /// both. It reads PCB, PST and PTE ALL from guest physical memory (via <see cref="IPhysicalMemory"/>)
    /// - the microcode-accurate model - rooted at <see cref="PcbBase"/> / <see cref="PstBase"/>.
    /// </para>
    /// <para>
    /// CONTRACT (retrocore-cpu-mmu): sealed, hot path NEVER throws (faults via the <c>out</c> enum),
    /// <c>Translate</c> is <c>AggressiveInlining</c>, no LINQ / no allocation on the walk. The CPU
    /// caller raises the architecture trap from <see cref="TranslationFault"/>.
    /// </para>
    /// <para>
    /// DEFERRED / [OPEN] (see SHARED-ND500-MMU-DESIGN-2026-07-21.md sec 3b), none of which the swapper
    /// start path exercises: (1) INDIRECT (inter-domain CALL) program segments - matches CpuND500's
    /// current identity stub, pending the shared-enum decision; (2) the DC_PAC privileged/user-mode
    /// check - needs the PCB privilege-bit offset pinned in guest memory; (3) the byte-base mapping
    /// from the MM,PSTP=2 / MM,PUWP=3 latches to <see cref="PstBase"/> / <see cref="PcbBase"/> - the
    /// caller supplies the bases explicitly for now.
    /// </para>
    /// </remarks>
    public sealed class Nd500Mmu : IAddressTranslator
    {
        // ---- Page geometry (nd500_mmu.h:28-31; MmsUnit) ---------------------------------------
        private const int PageShift = 11;               // 2 KB pages
        private const uint OffsetMask = (1u << PageShift) - 1;   // bits 10-0

        // ---- Virtual-address split: VA = [ Seg(31-27) L1(26-20) L2(19-11) Off(10-0) ] ---------
        private const int SegmentShift = 27;
        private const uint SegmentMask = 0x1F;          // 5 bits -> 32 segments
        private const int L1Shift = 20;
        private const uint L1Mask = 0x7F;               // 7 bits
        private const int L2Shift = 11;
        private const uint L2Mask = 0x1FF;              // 9 bits

        // ---- Capability word bits (nd500_mmu.h:51-64) -----------------------------------------
        // Bit 15 means DIFFERENT things per capability kind:
        //  - PROGRAM cap: PC_TYP  (set => INDIRECT / inter-domain call segment).
        //  - DATA    cap: DC_WRP  (set => write permitted).
        private const ushort CapTypeIndirectBit = 0x8000;
        private const ushort DcWritePermitBit = 0x8000;
        private const ushort CapPsnMask = 0x1FFF;       // PSN (bits 12-0) - index into the PST

        // ---- PSTE index modes (nd500_mmu.h: PS_AZI/PS_ASI/PS_ADI) -----------------------------
        private const uint PsAzi = 0;                   // direct: whole segment is one page
        private const uint PsAsi = 1;                   // single-level: one 512-PTE table
        private const uint PsAdi = 2;                   // two-level: L1 -> L2 -> page

        // ---- PCB layout (carve ground truth: 256 B/domain; pcb_pc[32] @0, pcb_dc[32] @64) -----
        private const uint PcbStride = 256;
        private const uint PcbProgramCapOffset = 0;
        private const uint PcbDataCapOffset = 64;
        private const uint EntrySize = 4;               // PSTE / PTE are 4-byte big-endian entries

        private readonly IPhysicalMemory _mem;

        /// <summary>Constructs the translator over a physical-memory seam (the guest RAM the page
        /// tables live in). The seam is set once and lives for the CPU's lifetime.</summary>
        public Nd500Mmu(IPhysicalMemory memory)
        {
            _mem = memory;
        }

        /// <summary>Program-side (instruction fetch) MMU enable. When false, instruction fetches use
        /// identity addressing - matching CpuND500's <c>programMMUEnabled</c>.</summary>
        public bool ProgramMmuEnabled;

        /// <summary>Data-side MMU enable. When false, data accesses use identity addressing -
        /// matching CpuND500's <c>dataMMUEnabled</c>.</summary>
        public bool DataMmuEnabled;

        /// <summary>Guest byte address of PST[0]. [OPEN] mapping from the MM,PSTP latch.</summary>
        public uint PstBase;

        /// <summary>Guest byte address of PCB[0] (domain 0). [OPEN] mapping from the MM,PUWP latch.</summary>
        public uint PcbBase;

        /// <summary>The current executing domain (CED) - selects the PCB. The CPU updates this on a
        /// context switch; <see cref="TranslateAtContext"/> can override it (like ND-100's PIL).</summary>
        public uint CurrentDomain;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            // Hot path -> the walk at the CPU's current domain. contextOverride = -1 folds away.
            return Walk(virtualAddr, kind, CurrentDomain, out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel,
            int contextOverride, out uint physicalAddr, out int space, out TranslationFault fault)
        {
            uint domain = contextOverride >= 0 ? (uint)contextOverride : CurrentDomain;
            return Walk(virtualAddr, kind, domain, out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            // The walk already never mutates PTE ref/mod bits (this model has no accessed/dirty
            // write-back), so TestAddress is the same pure walk at the current context.
            return Walk(virtualAddr, kind, CurrentDomain, out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            // No software TLB yet -> nothing to invalidate. (retrocore-cpu-mmu: translators without a
            // TLB implement Flush as a no-op.)
        }

        /// <inheritdoc/>
        public void Reset()
        {
            ProgramMmuEnabled = false;
            DataMmuEnabled = false;
            PstBase = 0;
            PcbBase = 0;
            CurrentDomain = 0;
        }

        /// <inheritdoc/>
        /// <remarks>No virtual-address watchpoint surface yet - required by the interface but never
        /// raised until watchpoints land, so CS0067 (event never used) is intentionally suppressed.</remarks>
#pragma warning disable CS0067
        public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

        /// <summary>
        /// The three-level walk. NEVER throws; returns false + <paramref name="fault"/> on a fault.
        /// </summary>
        private bool Walk(uint va, AccessKind kind, uint domain,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            bool isInstruction = kind == AccessKind.InstructionFetch;
            bool isWrite = kind == AccessKind.Write;

            // Space is fixed by the access kind (program text vs data), like ND-100 I/D-space.
            space = (int)(isInstruction ? Nd500Space.Instruction : Nd500Space.Data);
            fault = TranslationFault.None;

            // MMU off for this side -> identity addressing (unchanged behaviour). Separate program/data
            // enables mirror CpuND500's four-state model (both off / prog on / data on / both on).
            bool mmuActive = isInstruction ? ProgramMmuEnabled : DataMmuEnabled;
            if (!mmuActive)
            {
                physicalAddr = va;
                return true;
            }

            // Split the VA.
            uint segment = (va >> SegmentShift) & SegmentMask;
            uint l1Index = (va >> L1Shift) & L1Mask;
            uint l2Index = (va >> L2Shift) & L2Mask;
            uint offset = va & OffsetMask;

            // LEVEL 1: VA -> capability, from the current domain's PCB (program-cap array for a fetch,
            // data-cap array otherwise), indexed by segment. 16-bit big-endian halfword from guest mem.
            uint capArrayOffset = isInstruction ? PcbProgramCapOffset : PcbDataCapOffset;
            uint capAddr = PcbBase + (domain * PcbStride) + capArrayOffset + (segment * 2u);
            ushort capability = (ushort)_mem.Read(capAddr, 2);

            // Address-Zero: a null data access (VA 0) with no capability is the IGNORABLE Address-Zero
            // condition (ND-05.009.4 p73), NOT a fatal fault. Real ND software relies on it (reads 0).
            // In the translator model that is "success, physical 0" - the CPU's trap policy decides
            // whether to also record AZ. (CpuND500.MMU.cs STEP 2b.)
            if (!isInstruction && va == 0 && capability == 0)
            {
                physicalAddr = 0;
                return true;
            }

            if (isInstruction)
            {
                // PROGRAM cap bit 15 = PC_TYP: INDIRECT (inter-domain call) segment. [DEFERRED] - the
                // CALL microcode resolves these, not a plain fetch. Matches CpuND500's identity stub
                // (return the VA unchanged) pending the shared-enum decision. Not hit on the swapper
                // startup path.
                if ((capability & CapTypeIndirectBit) != 0)
                {
                    physicalAddr = va;
                    return true;
                }
            }
            else if (isWrite && (capability & DcWritePermitBit) == 0)
            {
                // DATA cap bit 15 = DC_WRP: a write needs it set, else read-only segment.
                physicalAddr = 0;
                fault = TranslationFault.WriteToReadOnly;
                return false;
            }

            // LEVEL 2: capability -> PSTE. PSN indexes the PST; PSTE is 4 bytes:
            // bits 1-0 = index mode, bits 31-2 = PFN of the page table (or, for AZI, the single page).
            uint psn = (uint)(capability & CapPsnMask);
            uint psteWord = _mem.Read(PstBase + (psn * EntrySize), (int)EntrySize);
            uint indexMode = psteWord & 0x3;
            uint pstePfn = psteWord >> 2;

            uint finalPfn;

            switch (indexMode)
            {
                case PsAzi:
                    // Direct: whole segment is one physical page. Any non-zero L1/L2 ran off it.
                    if (l1Index != 0 || l2Index != 0)
                    {
                        physicalAddr = 0;
                        fault = TranslationFault.PageFault;
                        return false;
                    }
                    finalPfn = pstePfn;
                    break;

                case PsAsi:
                    {
                        // Single-level: one 512-PTE table indexed by L2; L1 must be zero.
                        if (l1Index != 0)
                        {
                            physicalAddr = 0;
                            fault = TranslationFault.PageFault;
                            return false;
                        }

                        uint pteAddr = (pstePfn << PageShift) + (l2Index * EntrySize);
                        uint pteWord = _mem.Read(pteAddr, (int)EntrySize);
                        if (!ResolveLeafPte(pteWord, isWrite, out finalPfn, out fault))
                        {
                            physicalAddr = 0;
                            return false;
                        }
                        break;
                    }

                case PsAdi:
                    {
                        // Two-level: L1 table -> L2 table -> page. Zero L1 PFN => L2 table not present.
                        uint l1PteAddr = (pstePfn << PageShift) + (l1Index * EntrySize);
                        uint l1PteWord = _mem.Read(l1PteAddr, (int)EntrySize);
                        uint l1Pfn = l1PteWord >> 2;
                        if (l1Pfn == 0)
                        {
                            physicalAddr = 0;
                            fault = TranslationFault.PageFault;
                            return false;
                        }

                        uint l2PteAddr = (l1Pfn << PageShift) + (l2Index * EntrySize);
                        uint l2PteWord = _mem.Read(l2PteAddr, (int)EntrySize);
                        if (!ResolveLeafPte(l2PteWord, isWrite, out finalPfn, out fault))
                        {
                            physicalAddr = 0;
                            return false;
                        }
                        break;
                    }

                default:
                    // PSTE index field is 2 bits; mode 3 is undefined. Conservative page fault
                    // (nd500x raises IOS here; PGF is the safe choice, [OPEN] pending real evidence).
                    physicalAddr = 0;
                    fault = TranslationFault.PageFault;
                    return false;
            }

            physicalAddr = (finalPfn << PageShift) | offset;
            return true;
        }

        /// <summary>
        /// Decodes a leaf PTE (final PTE of ASI, or the L2 PTE of ADI) and applies the present +
        /// protection checks. PTE is 4 bytes: bit 0 = protection (1 = read-only), bit 1 = unused,
        /// bits 31-2 = PFN. "Not present" is PFN == 0 (no dedicated present bit).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool ResolveLeafPte(uint pteWord, bool isWrite, out uint finalPfn, out TranslationFault fault)
        {
            uint pfn = pteWord >> 2;
            finalPfn = pfn;

            if (pfn == 0)
            {
                fault = TranslationFault.PageFault;   // not present
                return false;
            }

            if (isWrite && (pteWord & 0x1) != 0)
            {
                fault = TranslationFault.WriteToReadOnly;   // bit 0 set => read-only page
                return false;
            }

            fault = TranslationFault.None;
            return true;
        }
    }
}
