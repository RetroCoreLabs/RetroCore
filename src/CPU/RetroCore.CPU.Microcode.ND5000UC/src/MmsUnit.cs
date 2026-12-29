//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// The classification of a translation outcome. <see cref="MmsFaultKind.None"/> means the
    /// walk produced a physical address; every other value means the walk faulted and the
    /// caller must raise the corresponding CPU trap.
    /// </summary>
    public enum MmsFaultKind
    {
        /// <summary>Translation succeeded; <see cref="MmsResult.PhysicalAddress"/> is valid.</summary>
        None = 0,

        /// <summary>A page-table entry was "not present" (PFN == 0), or an addressing-mode
        /// invariant (e.g. AZI with a non-zero page index) was violated. Trap PGF (octal 46).</summary>
        PageFault,

        /// <summary>A write to a read-only page, or a write to a segment whose data capability
        /// lacks the write-permit bit (DC_WRP). Trap PV (octal 44).</summary>
        ProtectionViolation,

        /// <summary>The capability is an INDIRECT (inter-domain call) segment to ANOTHER MACHINE -
        /// PC_OMC (bit 14) is set, so the target is the ND-100 / SINTRAN side. This is MMU fault
        /// information code 6.</summary>
        /// <remarks>
        /// <para><b>What is verified</b></para>
        /// ND-05.020.01 (ND-5000 Hardware Description) tabulates the MMU fault-information codes,
        /// and rows 6 and 7 are the two indirect-capability cases:
        ///  - <c>0110</c> = 6 = "Indirect capability to another computer".
        ///  - <c>0111</c> = 7 = "Indirect capability within the computer".
        /// The same manual gives the ND-5000 capability layout ("1 bit Indirect=1, 1 bit other
        /// computer, 8 bits domain, 5 bits segment") and states it "has the same layout as for the
        /// ND-500", which is why the ND-500 constant PC_OMC applies unchanged here. This is the
        /// same field nd500x calls <c>mmu_pgf_where</c> (the MMWHERE nibble) and RetroCore's macro
        /// CPU calls <c>MM_IND_OTHER</c> / <c>MM_IND_SAME</c>.
        /// <para><b>The microcode dispatch, read from the raw B30 store [V]</b></para>
        /// The B30 DOES enter the monitor path by comparing this code. The routine is
        /// <c>TRAP_MONC</c> at octal 012740, reached from <c>TRAP_IFC</c> (012743), which first
        /// extracts the fault code into SC3 with <c>ALU,AND A,SC14 B,SC7 D,SC3</c>:
        /// <code>
        /// 012740 TRAP_MONC  ALU,XOR A,MARG MARG=006 B,SC3            ; SC3 XOR 6
        /// 012741            ALU,XOR A,MARG MARG=007 B,SC3  COND,MZRO JMP CALL_MON
        /// 012742            ALU,FZRO ...                   COND,MZRO JMP CALL_DOM
        /// </code>
        /// Read it with the B30's ONE-WORD CONDITION DELAY: a word's COND tests the flags left by
        /// the PREVIOUS word. So 012741's <c>COND,MZRO</c> tests 012740's <c>SC3 XOR 6</c> - zero
        /// means SC3 == 6, and it jumps to <c>CALL_MON</c> (0o3744); 012742's tests 012741's
        /// <c>SC3 XOR 7</c> and jumps to <c>CALL_DOM</c> (0o4020). Reading it without the delay
        /// shifts the whole dispatch by one word and still looks plausible.
        /// The MARG constants 006 and 007 were confirmed in the RAW store, not the rendered
        /// listing (which mis-renders MARG/ORCON): word 012740 ends <c>15 e1 00 06</c> and 012741
        /// ends <c>07 e4 00 07</c> in MICRO-5800-B30.DATA at byte offsets 89600 and 89616.
        /// <para><b>Generational difference - do not carry the classic ND-500 model over</b></para>
        /// The classic ND-500 store does NOT work this way: it marks a monitor call with bit 15 of
        /// the halfword segment descriptor (tested at 012253B) and has no other-machine /
        /// within-machine split at all. That is a real ND-500-vs-ND-5000 divergence, not a
        /// contradiction of the above.
        /// </remarks>
        IndirectOtherMachine,

        /// <summary>The capability is an INDIRECT (inter-domain call) segment WITHIN this machine -
        /// PC_OMC (bit 14) is clear, so the low bits are a target domain
        /// (<see cref="MmsUnit.CapDomainMask"/>) and segment (<see cref="MmsUnit.CapSegmentMask"/>)
        /// for a local inter-domain call. This is MMU
        /// fault information code 7 (see <see cref="IndirectOtherMachine"/> for the evidence
        /// grading, including what is NOT verified about the microcode's entry mechanism). A plain
        /// data/instruction access does not resolve one of these; the microcode's CALL machinery
        /// does. Surfaced so the caller can decide, rather than silently producing a wrong physical
        /// address.</summary>
        IndirectWithinMachine,
    }

    /// <summary>
    /// The result of one MMS translation. A value type - no allocation on the hot path.
    /// </summary>
    public readonly struct MmsResult
    {
        /// <summary>The resolved physical byte address (valid only when <see cref="Kind"/> is
        /// <see cref="MmsFaultKind.None"/>).</summary>
        public readonly uint PhysicalAddress;

        /// <summary>The outcome classification.</summary>
        public readonly MmsFaultKind Kind;

        /// <summary>The CPU trap number to raise (octal 46 PGF / octal 44 PV), or 0 on success and
        /// for the two indirect-capability kinds
        /// (<see cref="MmsFaultKind.IndirectOtherMachine"/> and
        /// <see cref="MmsFaultKind.IndirectWithinMachine"/>), which are MMU fault codes 6 and 7
        /// rather than numbered CPU traps and which the caller handles specially.</summary>
        public readonly int TrapNumber;

        /// <summary>
        /// The MMS fault information code (the MMWHERE nibble the hardware latches in IMM,STS /
        /// DMM,STS bits 3-0 and TRAP_IFC/TRAP_DFC read back): 0 on success; 0xD zero PST entry
        /// (MM_PFZPST), 0xE zero first-level PTE (MM_PFZ1), 0xF zero leaf PTE or index-mode
        /// violation (MM_PFZ2), 0x2 write-protect violation (MM_PVWVIOL), 0x8 zero capability
        /// (MM_ZEROCAP), 6/7 the indirect kinds. Same numbering as the macro CpuND500.MMU and
        /// nd500x's mmu_pgf_where.
        /// </summary>
        public readonly uint FaultCode;

        /// <summary>
        /// The capability word the walk read for the faulting segment (the IMM,CAP / DMM,CAP latch the
        /// hardware presents to TRAP_IFC2 / TRAP_DFC: 012761 A,IMM,CAP -> SC6 -> TRAP_TO_SRF -> the trap
        /// record's halfword 17 via TRAP_GEN4C+7 013603). For a PROGRAM capability the low bits are the
        /// PSN; SINTRAN copies exactly this halfword into the swapper's work order, and the swapper's
        /// physical-segment check (SWAPPER-K01 1000042246-1000042301) answers 2067B "illegal physical
        /// segment number" when it is 0 (ND5000UC run676). 0 on the physical-segment (RPHS/WPHS) path.
        /// </summary>
        public readonly uint Capability;

        /// <summary>The physical segment number the walk resolved (IMM,PHYS / DMM,PHYS at the fault).</summary>
        public readonly uint Psn;

        /// <summary>Creates a result.</summary>
        public MmsResult(uint physicalAddress, MmsFaultKind kind, int trapNumber)
            : this(physicalAddress, kind, trapNumber, 0, 0, 0)
        {
        }

        /// <summary>Creates a result with its MMS fault information code.</summary>
        public MmsResult(uint physicalAddress, MmsFaultKind kind, int trapNumber, uint faultCode)
            : this(physicalAddress, kind, trapNumber, faultCode, 0, 0)
        {
        }

        /// <summary>Creates a result with its fault code and the segment the walk was on.</summary>
        public MmsResult(uint physicalAddress, MmsFaultKind kind, int trapNumber, uint faultCode, uint capability, uint psn)
        {
            PhysicalAddress = physicalAddress;
            Kind = kind;
            TrapNumber = trapNumber;
            FaultCode = faultCode;
            Capability = capability;
            Psn = psn;
        }

        /// <summary>The same result stamped with the capability word and PSN the walk was on.</summary>
        public MmsResult WithSegment(uint capability, uint psn)
            => new MmsResult(PhysicalAddress, Kind, TrapNumber, FaultCode, capability, psn);

        /// <summary>True when the walk produced a physical address.</summary>
        public bool Success => Kind == MmsFaultKind.None;
    }

    /// <summary>
    /// The Memory Management System (MMS) address-translation unit: the capability -> PST -> PTE
    /// walk that turns an ND-500/5000 virtual address into a physical one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// EVIDENCE GRADE: the walk MECHANICS below are [D] - derived from the documented ND-500
    /// three-level model (spec\ND500_MMU_SPECIFICATION.md) and cross-checked against the RUNNING
    /// nd500x C emulator (src/cpu/nd500_mmu.c: <c>nd500_mmu_translate_domain</c>), which is the
    /// strongest oracle available. They are NOT [V] against the real B30 microcode: no boot path
    /// or instruction-family test in this suite ever issues a virtual (MEMORY = READ/WRITE = 15/7)
    /// access through a populated PST - every real path so far uses POF/PHYS/immediate operands.
    /// So this unit is validated against the spec MODEL (MmsUnitTests hand-build the tables), not
    /// against hardware-observed translation.
    /// </para>
    /// <para>
    /// DIVERGENCE FROM nd500x [intentional]: nd500x keeps the PST and PCB in HOST-side C arrays
    /// (<c>g_pst</c>/<c>g_pcb_table</c>) and only reads PTEs from guest memory. That is wrong
    /// fidelity for a microcode-level emulator - the real MMS walks GUEST physical memory for all
    /// three structures, rooted at the <c>MM,PSTP</c> / <c>MM,PUWP</c> latches the boot microcode
    /// writes (MM,PSTP := 2, MM,PUWP := 3). This unit therefore reads PST, PCB and PTE all from
    /// guest memory via <see cref="IMicroMemory"/>.
    /// </para>
    /// <para>
    /// [OPEN]: the exact meaning of MM,PSTP = 2 / MM,PUWP = 3 - they are small values (a PSN
    /// index or a page-frame number, NOT a byte address), so the mapping from those latches to
    /// <see cref="PstBase"/> / <see cref="PcbBase"/> is not yet pinned to real hardware. Until a
    /// real B30 virtual-translation event is captured, the caller supplies the byte bases
    /// explicitly and the unit is left <see cref="Enabled"/> = false by default, so identity
    /// addressing (today's behaviour) is unchanged and boot + all instruction tests stay green.
    /// </para>
    /// <para>
    /// The unit is deliberately PURE: it takes the domain, the table bases and the memory seam as
    /// explicit inputs and returns an <see cref="MmsResult"/>. It never raises the trap itself and
    /// holds no reference to the CPU, so it is testable in isolation.
    /// </para>
    /// </remarks>
    public sealed class MmsUnit
    {
        // ---- Page geometry (nd500_mmu.h:28-31) -------------------------------------------------

        /// <summary>log2(page size). Pages are 2 KB. (nd500_mmu.h: PGSHIFT 11.)</summary>
        public const int PageShift = 11;

        /// <summary>Page size in bytes: 2048. (nd500_mmu.h: NBPG 2048.)</summary>
        public const uint PageSize = 1u << PageShift;

        /// <summary>Mask for the in-page byte offset (bits 10-0).</summary>
        public const uint OffsetMask = PageSize - 1;

        // ---- Virtual-address split (nd500_mmu.h:31-39, nd500_mmu.c:207-210) --------------------
        // VA = [ Seg(31-27, 5b) | L1(26-20, 7b) | L2(19-11, 9b) | Offset(10-0, 11b) ].

        private const int SegmentShift = 27;
        private const uint SegmentMask = 0x1F;   // 5 bits -> 32 segments
        private const int L1Shift = 20;
        private const uint L1Mask = 0x7F;        // 7 bits -> 128 L1 entries
        private const int L2Shift = 11;
        private const uint L2Mask = 0x1FF;       // 9 bits -> 512 L2 entries

        // ---- Capability word bits (nd500_mmu.h:51-64) -----------------------------------------

        /// <summary>PC_TYP / PC_IND (bit 15): set => INDIRECT (inter-domain call) segment.</summary>
        public const ushort CapTypeIndirectBit = 0x8000;

        /// <summary>PC_OMC (bit 14 of an INDIRECT program capability): the target is ANOTHER
        /// MACHINE (the ND-100 / SINTRAN side) rather than another domain in this one.</summary>
        /// <remarks>
        /// With PC_TYP set, PC_OMC picks between the two indirect-capability MMU fault codes:
        ///  - PC_OMC set -> fault information code 6, "to another computer".
        ///  - PC_OMC clear -> fault information code 7, "within the computer".
        /// The microcode then reaches <c>CALL_MON</c> (0o3744) / <c>CALL_DOM</c> (0o4020) by
        /// comparing that code at <c>TRAP_MONC</c> (0o12740) - see
        /// <see cref="MmsFaultKind.IndirectOtherMachine"/> for the decoded words.
        /// Value and position are confirmed three ways: ND-05.020.01's capability layout for the
        /// ND-5000 ("1 bit Indirect=1, 1 bit other computer=1, 14 bits computer number", and the
        /// note that the layout is the same as the ND-500's); nd500x <c>nd500_mmu.h:57</c>
        /// <c>PC_OMC 0x4000</c>; and RetroCore's own macro CPU, <c>CpuND500.MMU.cs:133</c>.
        /// </remarks>
        public const ushort CapOtherMachineBit = 0x4000;

        /// <summary>PC_DOM (bits 12-5) of an INDIRECT capability: the target DOMAIN number, 8 bits.
        /// Shift right by <see cref="CapDomainShift"/> after masking. Meaningful only when
        /// <see cref="CapOtherMachineBit"/> is CLEAR (an other-machine capability spends bits 13-0
        /// on a computer number instead).</summary>
        public const ushort CapDomainMask = 0x1FE0;

        /// <summary>Bit position of the low end of <see cref="CapDomainMask"/>.</summary>
        public const int CapDomainShift = 5;

        /// <summary>PC_SEG (bits 4-0) of an INDIRECT capability: the target SEGMENT number, 5 bits
        /// (0-31). Meaningful only when <see cref="CapOtherMachineBit"/> is CLEAR.</summary>
        public const ushort CapSegmentMask = 0x001F;

        /// <summary>PC_PSN / DC_PSN (bits 12-0): the Physical Segment Number, index into the PST.
        /// Meaningful only on a DIRECT capability - on an indirect one the low bits are a
        /// domain/segment pair, not a PSN.</summary>
        public const ushort CapPsnMask = 0x1FFF;

        /// <summary>DC_WRP (bit 15 of a DATA capability): write is permitted to this segment.</summary>
        public const ushort DcWritePermitBit = 0x8000;

        // ---- PSTE indexing modes (nd500_mmu.h: PS_AZI/PS_ASI/PS_ADI) --------------------------

        /// <summary>Direct: the whole segment is one physical page (no page table).</summary>
        public const uint PsAzi = 0;

        /// <summary>Single-level paging: one page table of 512 PTEs indexed by L2.</summary>
        public const uint PsAsi = 1;

        /// <summary>Two-level paging: L1 table -> L2 table -> page.</summary>
        public const uint PsAdi = 2;

        // ---- Trap numbers (octal, matching TrapTests + CpuND5000UC.RaiseTrap convention) --------

        /// <summary>Page fault, octal 46 (= 0x26). One of the enable-byte-bypass trio.</summary>
        public const int TrapPageFault = 0x26;

        /// <summary>Protection violation, octal 44 (= 0x24).</summary>
        public const int TrapProtectionViolation = 0x24;

        // ---- PCB / DIT layout (SHARED, transport-neutral; used identically whether the ND-500/5000
        //      CPU is driven over the octobus or the 3022 bus). The DIT ("Domain Information Table")
        //      IS the Process Control Block. Byte layout is byte-verified three ways that all agree:
        //      the ND-500 Reference Manual Table 6, NDIX's real ND-500 Unix `struct pcb`
        //      ($RETRO_REPOS\NDIX-C\kernel\MASTER\machine\pcb.h; 256 B, byte-packed, KDOM=domain 0),
        //      and the B30 microcode's CNTXTLOAD/CED_TO_DIT/TRAPSET reads. Offsets below carry the
        //      NDIX field names so both CPU models and either transport reference ONE source of truth.
        //      DOMAIN-INFORMATION-TABLE-SYNTHESIS-2026-07-23.md. ------------------------------------

        /// <summary>Bytes per Process Control Block / DIT (one per domain). NDIX PCBSIZ.</summary>
        public const uint PcbStride = 256;

        /// <summary>pcb_pc[32] - program-capability array (32 * 2-byte halfwords).</summary>
        public const uint PcbProgramCapOffset = 0x00;

        /// <summary>pcb_dc[32] - data-capability array (32 * 2-byte halfwords).</summary>
        public const uint PcbDataCapOffset = 0x40;

        /// <summary>pcb_call - domain call info (call_ce/ca/x, call_p, call_b). The B30 microcode's
        /// CED_TO_DIT points DPA here (DPA = PcbBase + domain*PcbStride + 0x80) and reads the trap/
        /// limit/PIA fields at DPA-relative offsets.</summary>
        public const uint PcbCallOffset = 0x80;

        // TRAP-ENABLE AND LIMIT BLOCK - the full verified map.
        //
        // Every one of these is a field START in `struct pcb` (NDIX-C machine/pcb.h, MAXSEG 32),
        // and SINTRAN writes exactly this block during place-domain: twelve 4-byte PHYSWR at
        // ND-500 physical 0x96..0xC7, each landing on one of the offsets below. The two bytes it
        // never writes - 0xBA pcb_md and 0xBB pcb_ith - are the only single-BYTE fields in the
        // span, which a 4-byte write cannot express. Confirmed three ways: the struct, the live
        // 2026-07-28 capture, and a RAW microword decode of the DIT read path
        // (MicrowordDecodeTests.Dit_AddressingPath_RawDecodeDump). Standoff sections 115 and 117.
        //
        // The DPA-relative offsets in the comments are what the microcode uses:
        // DPA = PcbBase + domain*PcbStride + 0x80, so DPA+n == PCB offset 0x80+n.

        /// <summary>pcb_ote1 - own trap enable, low half (microcode DPA+0x16).</summary>
        public const uint PcbOwnTrapEnableOffset = 0x96;

        /// <summary>pcb_ote2 - own trap enable, high half (microcode DPA+0x1A).</summary>
        public const uint PcbOwnTrapEnableHighOffset = 0x9A;

        /// <summary>pcb_cte1 - CHILD trap enable, low half (microcode DPA+0x1E).</summary>
        /// <remarks>
        /// CORRECTED 2026-08-31. This name used to sit on <c>0xA6</c>, which is <c>pcb_mte1</c> -
        /// the MOTHER trap enable. The ADDRESS was right for what the microcode reads at DPA+0x26
        /// and only the NAME was wrong, so it would have survived any check that verified the
        /// number. Nothing consumed it yet, so nothing was miscomputed - but the next person to
        /// wire trap-enable loading would have read "child" and got "mother".
        /// </remarks>
        public const uint PcbChildTrapEnableOffset = 0x9E;

        /// <summary>pcb_cte2 - child trap enable, high half (microcode DPA+0x22).</summary>
        public const uint PcbChildTrapEnableHighOffset = 0xA2;

        /// <summary>pcb_mte1 - MOTHER trap enable, low half (microcode DPA+0x26).</summary>
        public const uint PcbMotherTrapEnableOffset = 0xA6;

        /// <summary>pcb_mte2 - mother trap enable, high half (microcode DPA+0x2A).</summary>
        public const uint PcbMotherTrapEnableHighOffset = 0xAA;

        /// <summary>pcb_temm1 - trap enable modification mask, low half (microcode DPA+0x2E).</summary>
        public const uint PcbTrapEnableModMaskOffset = 0xAE;

        /// <summary>pcb_temm2 - trap enable modification mask, high half (microcode DPA+0x32).</summary>
        public const uint PcbTrapEnableModMaskHighOffset = 0xB2;

        /// <summary>pcb_tha - trap handler address / Start Address Vector (microcode DPA+0x36).</summary>
        public const uint PcbTrapHandlerAddressOffset = 0xB6;

        /// <summary>pcb_md - mother domain. A single BYTE (microcode DPA+0x3A).</summary>
        public const uint PcbMotherDomainOffset = 0xBA;

        /// <summary>pcb_ith - inside-trap-handler flag (microcode DPA+0x3B).</summary>
        public const uint PcbInsideTrapHandlerOffset = 0xBB;

        /// <summary>pcb_tos - top of stack (microcode DPA+0x3C).</summary>
        public const uint PcbTopOfStackOffset = 0xBC;

        /// <summary>pcb_ll - low limit register (microcode DPA+0x40).</summary>
        public const uint PcbLowLimitOffset = 0xC0;

        /// <summary>pcb_hl - high limit register (microcode DPA+0x44).</summary>
        public const uint PcbHighLimitOffset = 0xC4;

        /// <summary>pcb_pia - Privileged Instructions Allowed. PIA = bit 0. Copied into macrostatus
        /// (dest 84H) bit 1 at context load (microcode DPA+0x48); privileged instructions trap when
        /// it is clear (== ND-500 manual 310B).</summary>
        public const uint PcbPiaOffset = 0xC8;

        /// <summary>The PIA bit within <see cref="PcbPiaOffset"/> (bit 0).</summary>
        public const byte PcbPiaBit = 0x01;

        /// <summary>pcb_cad - alternative to this domain.</summary>
        public const uint PcbCadOffset = 0xCC;

        /// <summary>pcb_ced - this domain (CED).</summary>
        public const uint PcbCedOffset = 0xCD;

        /// <summary>
        /// Sets pcb_pia (PIA = bit 0) for <paramref name="domain"/> in the PCB/DIT table based at
        /// <paramref name="pcbBase"/>, so that domain's privileged instructions are allowed. Shared
        /// helper usable by any bring-up harness (octobus or 3022) and by a future full DIT model.
        /// </summary>
        public static void SetDomainPia(IMicroMemory mem, uint pcbBase, uint domain)
        {
            uint piaAddr = pcbBase + (domain * PcbStride) + PcbPiaOffset;
            uint cur = mem.Read(piaAddr, 1);
            mem.Write(piaAddr, 1, cur | PcbPiaBit);
        }

        /// <summary>Bytes per PSTE / PTE (both are 4-byte big-endian entries).</summary>
        public const uint EntrySize = 4;

        // ---- MMU fault INFORMATION codes (ND-05.020.01) -----------------------------------------
        // These are the values the microcode's trap triage reads out of the MMU status register,
        // NOT CPU trap numbers. TRAP_SAM masks the status register with SC7 = 0x0F (BM04-1) before
        // comparing, so only the low 4 bits carry the code - matching the manual's TRAP3..0 field.

        /// <summary>Width mask of the fault-information field: the low 4 bits. The microcode forms
        /// this as <c>SC7 := BM04-1</c> at octal 012566 / 012571.</summary>
        public const uint FaultCodeMask = 0x0F;

        /// <summary>MMS fault code 0xD: zero PST entry (no mapping exists) - MM_PFZPST.</summary>
        public const uint FaultCodeZeroPst = 0xD;

        /// <summary>MMS fault code 0xE: zero first-level page-table entry - MM_PFZ1.</summary>
        public const uint FaultCodeZeroPte1 = 0xE;

        /// <summary>MMS fault code 0xF: zero leaf page-table entry (or index-mode violation) - MM_PFZ2.</summary>
        public const uint FaultCodeZeroPte2 = 0xF;

        /// <summary>MMS fault code 0x2: write-protect violation - MM_PVWVIOL.</summary>
        public const uint FaultCodeWriteProtect = 0x2;

        /// <summary>MMS fault code 0x8: zero capability - MM_ZEROCAP.</summary>
        public const uint FaultCodeZeroCapability = 0x8;

        /// <summary>Fault information code 6 - "indirect capability to another computer". The
        /// dispatcher <c>TRAP_MONC</c> (0o12740) routes this to <c>CALL_MON</c> (0o3744).</summary>
        public const uint FaultCodeIndirectOtherMachine = 6;

        /// <summary>Fault information code 7 - "indirect capability within the computer", routed to
        /// <c>CALL_DOM</c> (0o4020).</summary>
        public const uint FaultCodeIndirectWithinMachine = 7;

        /// <summary>
        /// When false (the default) the caller must NOT call <see cref="Translate"/> for real
        /// address resolution - identity addressing is used instead, preserving current
        /// behaviour. Set true only once a PST/PCB has been configured in guest memory.
        /// </summary>
        public bool Enabled;

        /// <summary>
        /// Guest byte address of PST[0]. [OPEN] mapping from the <c>MM,PSTP</c> latch.
        /// </summary>
        public uint PstBase;

        /// <summary>
        /// Guest byte address of PCB[0] (domain 0). [OPEN] mapping from the <c>MM,PUWP</c> latch.
        /// </summary>
        public uint PcbBase;

        /// <summary>
        /// Translates a virtual byte address to a physical byte address for the given domain.
        /// </summary>
        /// <param name="mem">The guest physical memory (big-endian).</param>
        /// <param name="virtualAddress">The virtual byte address to translate.</param>
        /// <param name="domain">The current executing domain (CED); selects the PCB.</param>
        /// <param name="isWrite">True for a write access (drives the protection checks).</param>
        /// <param name="isInstruction">True for an instruction fetch (uses pcb_pc); false for a
        /// data access (uses pcb_dc + the DC_WRP write check).</param>
        /// <returns>The translation outcome; check <see cref="MmsResult.Success"/>.</returns>
        public MmsResult Translate(IMicroMemory mem, uint virtualAddress, uint domain, bool isWrite, bool isInstruction)
        {
            if (mem == null)
            {
                throw new ArgumentNullException(nameof(mem));
            }

            // Split the VA. (nd500_mmu.c:207-210.)
            uint segment = (virtualAddress >> SegmentShift) & SegmentMask;
            uint l1Index = (virtualAddress >> L1Shift) & L1Mask;
            uint l2Index = (virtualAddress >> L2Shift) & L2Mask;
            uint offset = virtualAddress & OffsetMask;

            // Level 1: VA -> capability. The capability lives in the current domain's PCB, in the
            // program-cap array for an instruction fetch or the data-cap array otherwise, indexed
            // by the segment number. Read as a 16-bit big-endian halfword from GUEST memory.
            // (nd500_mmu.c:216-223, but from guest memory here - see the divergence note.)
            uint capArrayOffset = isInstruction ? PcbProgramCapOffset : PcbDataCapOffset;
            uint capAddr = PcbBase + (domain * PcbStride) + capArrayOffset + (segment * 2u);
            uint capability = mem.Read(capAddr, 2);

            // CRITICAL: bit 15 means DIFFERENT things on the two capability kinds.
            //  - PROGRAM capability (pcb_pc, instruction fetch): bit 15 = PC_TYP. Set => an
            //    INDIRECT (inter-domain call) segment, resolved by the CALL microcode, not by a
            //    plain fetch. Surface it rather than mis-decoding the PSN. (nd500_mmu.h:52-53.)
            //  - DATA capability (pcb_dc, data access): bit 15 = DC_WRP (write permit). There is
            //    no indirect concept for data. (nd500_mmu.h:62-63.)
            if (isInstruction)
            {
                if ((capability & CapTypeIndirectBit) != 0)
                {
                    // SPLIT THE TWO HARDWARE FAULT CODES (2026-09-07). This used to return one
                    // collapsed IndirectSegment, which threw away the single bit that tells an
                    // ND-100/SINTRAN target apart from a local inter-domain call - a distinction
                    // ND-05.020.01 makes explicitly (fault codes 6 and 7).
                    //
                    // The other two cores in this project already make exactly this split at this
                    // same point in the walk, so leaving it collapsed here was the outlier:
                    //   - nd500x (C):        nd500_mmu.c:944  MMW_IND_OTHER : MMW_IND_SAME
                    //   - macro CpuND500:    CpuND500.MMU.cs:914  MM_IND_OTHER : MM_IND_SAME
                    return ((capability & CapOtherMachineBit) != 0
                        ? new MmsResult(0, MmsFaultKind.IndirectOtherMachine, 0)  // code 6 -> CALL_MON
                        : new MmsResult(0, MmsFaultKind.IndirectWithinMachine, 0)) // code 7 -> CALL_DOM
                        .WithSegment(capability, capability & CapPsnMask);
                }
            }
            else if (isWrite && (capability & DcWritePermitBit) == 0)
            {
                // A DATA write needs the capability's write-permit bit. (nd500_mmu.c:270-276.)
                return new MmsResult(0, MmsFaultKind.ProtectionViolation, TrapProtectionViolation, FaultCodeWriteProtect)
                    .WithSegment(capability, capability & CapPsnMask);
            }

            // Level 2: capability -> PSTE. The PSN indexes the PST; each PSTE is 4 bytes:
            // bits 31-30 = index mode, bits 29-0 = the PFN of the segment's page table (or, for
            // AZI, of the segment's single page). (nd500x nd500_mmu.c:303-304; CONFIRMED against the
            // real B30 PST 2026-08-17. The earlier "bits 1-0 / 31-2" reading came from the spec model
            // and is WRONG vs hardware - the real PST[1]=0x400000E6 only decodes sanely this way.)
            uint psn = (uint)(capability & CapPsnMask);
            uint psteAddr = PstBase + (psn * EntrySize);
            uint psteWord = mem.Read(psteAddr, (int)EntrySize);
            // A ZERO PSTE is "no mapping exists" - the segment has no pages in yet. Decoded as a
            // word it would read as mode 0 (AZI) with PFN 0 and map the access onto physical page 0,
            // which is what happened on ND5000UC run668/669 (2026-09-08): SINTRAN's `run` started a
            // process whose instruction segment (psn 11) had not been paged in, PST[11] = 0, and the
            // first fetch at 0x08000004 came back as opcode 0 from physical address 4 instead of the
            // page fault the swapper waits for. The macro CpuND500.MMU reports the same entry as
            // "PST entry 11 is ZERO - no mapping exists" and traps PGF; nd500x's pte rule is the same
            // (valid = pfnum != 0). Segment-level absence is a page fault, like a zero leaf PTE.
            if (psteWord == 0)
            {
                return new MmsResult(0, MmsFaultKind.PageFault, TrapPageFault, FaultCodeZeroPst).WithSegment(capability, psn);
            }
            // PSTE layout (nd500x nd500_mmu.c:303-304, CONFIRMED against the real B30 PST 2026-08-17:
            // PST[1]=0x400000E6 => mode 1 (ASI), PFN 0xE6 - sane; the old &0x3 / >>2 gave mode 2 + a
            // 0x10000039 PFN that indexed OOB and crashed the swapper fetch): index mode = bits 31-30,
            // physical PFN = bits 29-0. NOT bits 1-0 / 31-2.
            return WalkFromPste(mem, psteWord, l1Index, l2Index, offset, isWrite).WithSegment(capability, psn);
        }

        /// <summary>
        /// Levels 2 and 3 of the walk, shared by the capability path (<see cref="Translate"/>) and
        /// the physical-segment path (<see cref="TranslatePhysicalSegment"/>): a PST entry word plus
        /// the page indices and offset of the address, to a physical byte address or a fault.
        /// </summary>
        private MmsResult WalkFromPste(IMicroMemory mem, uint psteWord, uint l1Index, uint l2Index, uint offset, bool isWrite)
        {
            uint indexMode = psteWord >> 30;
            uint pstePfn = psteWord & 0x3FFFFFFF;

            uint finalPfn;

            switch (indexMode)
            {
                case PsAzi:
                    // Direct: the whole segment is a single physical page. Only the 11-bit page
                    // offset is meaningful, so any non-zero L1/L2 index means the access ran off
                    // the single page -> page fault. (nd500_mmu.c:289-300.)
                    if (l1Index != 0 || l2Index != 0)
                    {
                        return new MmsResult(0, MmsFaultKind.PageFault, TrapPageFault, FaultCodeZeroPte2);
                    }
                    finalPfn = pstePfn;
                    break;

                case PsAsi:
                {
                    // Single-level paging: one page table of 512 PTEs indexed by L2. The L1
                    // index must be zero (the table cannot span more than one L1 slot).
                    // (nd500_mmu.c:303-337.)
                    if (l1Index != 0)
                    {
                        return new MmsResult(0, MmsFaultKind.PageFault, TrapPageFault, FaultCodeZeroPte2);
                    }

                    uint pteAddr = (pstePfn << PageShift) + (l2Index * EntrySize);
                    uint pteWord = mem.Read(pteAddr, (int)EntrySize);

                    MmsResult pteResult = ResolveLeafPte(pteWord, offset, isWrite, out finalPfn);
                    if (!pteResult.Success)
                    {
                        return pteResult;
                    }
                    break;
                }

                case PsAdi:
                {
                    // Two-level paging: L1 table (indexed by L1) -> L2 table (indexed by L2)
                    // -> page. The L1 PTE's "PFN" is the base of the L2 table, and a zero L1
                    // PFN means that L2 table is not present. (nd500_mmu.c:340-392.)
                    uint l1PteAddr = (pstePfn << PageShift) + (l1Index * EntrySize);
                    uint l1PteWord = mem.Read(l1PteAddr, (int)EntrySize);
                    uint l1Pfn = l1PteWord & 0x3FFFFFFF;   // PFN = bits 29-0 (nd500x nd500_mmu.c)
                    if (l1Pfn == 0)
                    {
                        return new MmsResult(0, MmsFaultKind.PageFault, TrapPageFault, FaultCodeZeroPte1);
                    }

                    uint l2PteAddr = (l1Pfn << PageShift) + (l2Index * EntrySize);
                    uint l2PteWord = mem.Read(l2PteAddr, (int)EntrySize);

                    MmsResult pteResult = ResolveLeafPte(l2PteWord, offset, isWrite, out finalPfn);
                    if (!pteResult.Success)
                    {
                        return pteResult;
                    }
                    break;
                }

                default:
                    // The PSTE index field is 2 bits so this cannot occur (values 0-2 handled,
                    // 3 is undefined). Treat an undefined mode as a page fault rather than
                    // silently mapping. nd500x raises IOS here; PGF is the conservative choice
                    // and is marked [OPEN] pending real evidence.
                    return new MmsResult(0, MmsFaultKind.PageFault, TrapPageFault);
            }

            uint physical = (finalPfn << PageShift) | offset;
            return new MmsResult(physical, MmsFaultKind.None, 0);
        }

        /// <summary>
        /// "Physical segment address translation" (ND-05.020.01 memory references RPHS/WPHS; the
        /// microcode memory ops RD,PHYS = 12 and WR,PHYS = 4): <paramref name="segmentRelativeAddress"/>
        /// is an offset within the physical segment <paramref name="psn"/> - the value the microcode
        /// keeps in the MM,PHS register (D,DMM,PHS := X4 in RPHS_1/WPHS_1 @010671/010576; MM,PHS := PS
        /// at NEW_PS_1 @015044 and in the trap paths @013611/013726/013731). The walk is the capability
        /// walk from the PST entry down, with the page indices taken from the offset. A zero PST entry
        /// is "no mapping exists" (page fault), as in <see cref="Translate"/>.
        /// </summary>
        public MmsResult TranslatePhysicalSegment(IMicroMemory mem, uint psn, uint segmentRelativeAddress, bool isWrite)
        {
            if (mem == null)
            {
                throw new ArgumentNullException(nameof(mem));
            }
            uint l1Index = (segmentRelativeAddress >> L1Shift) & L1Mask;
            uint l2Index = (segmentRelativeAddress >> L2Shift) & L2Mask;
            uint offset = segmentRelativeAddress & OffsetMask;
            uint psteWord = mem.Read(PstBase + (psn * EntrySize), (int)EntrySize);
            if (psteWord == 0)
            {
                return new MmsResult(0, MmsFaultKind.PageFault, TrapPageFault, FaultCodeZeroPst).WithSegment(0, psn);
            }
            return WalkFromPste(mem, psteWord, l1Index, l2Index, offset, isWrite).WithSegment(0, psn);
        }

        /// <summary>
        /// Resolves a PHYSICAL SEGMENT NUMBER (typically the <c>MM,PS</c> process-segment register) to
        /// the guest byte address of its FIRST page (page 0). This is the capability/DIT base: per
        /// ND-05.020.01 ch.6, Figure 31, a domain's capability tables live ON the process segment named
        /// by the PS register, and PS is itself resolved through the PST exactly like any other physical
        /// segment. Reuses the PSTE index-mode decode (AZI direct / ASI one-level / ADI two-level) for
        /// page 0 (L1 = L2 = offset = 0). Returns the page-0 byte address; a not-present leaf returns 0.
        /// [2026-08-18: the missing step that made the live SINTRAN swapper read the wrong capability -
        /// MmsUnit previously used a FLAT pcb_base and read caps from physical page 0, picking the DATA
        /// capability (PSN 1 -> the system-table region) instead of the program one (PSN 2 -> the code).]
        /// </summary>
        public uint ResolvePhysicalSegmentBase(IMicroMemory mem, uint physicalSegmentNumber)
        {
            if (mem == null)
            {
                throw new ArgumentNullException(nameof(mem));
            }

            uint psteWord = mem.Read(PstBase + (physicalSegmentNumber * EntrySize), (int)EntrySize);
            uint indexMode = psteWord >> 30;
            uint pstePfn = psteWord & 0x3FFFFFFF;

            uint pagePfn;
            switch (indexMode)
            {
                case PsAzi:
                    // The whole segment is a single physical page - that page IS page 0.
                    pagePfn = pstePfn;
                    break;
                case PsAsi:
                    // One page table; page 0 = its first PTE (L2 index 0).
                    pagePfn = mem.Read(pstePfn << PageShift, (int)EntrySize) & 0x3FFFFFFF;
                    break;
                case PsAdi:
                {
                    // Two-level; page 0 = first entry of the first L2 table.
                    uint l1Pfn = mem.Read(pstePfn << PageShift, (int)EntrySize) & 0x3FFFFFFF;
                    pagePfn = mem.Read(l1Pfn << PageShift, (int)EntrySize) & 0x3FFFFFFF;
                    break;
                }
                default:
                    return 0;
            }

            return pagePfn << PageShift;
        }

        /// <summary>
        /// Decodes a leaf PTE (the final one, in ASI or in the L2 table of ADI) and applies the
        /// present + protection checks. A PTE is 4 bytes: bit 31 = write-protection (1 = read-only),
        /// bits 29-0 = PFN. "Not present" is PFN == 0 (there is no dedicated present bit).
        /// (nd500x nd500_mmu.c:1317-1319; CONFIRMED vs the real B30 tables 2026-08-17.)
        /// </summary>
        private static MmsResult ResolveLeafPte(uint pteWord, uint offset, bool isWrite, out uint finalPfn)
        {
            // Leaf PTE layout (nd500x nd500_mmu.c:1317-1319): PFN = bits 29-0; write-protection = bit 31;
            // "not present" = PFN 0 (there is no dedicated present bit). NOT the old >>2 / bit-0 layout.
            uint pfn = pteWord & 0x3FFFFFFF;
            finalPfn = pfn;

            // Not present.
            if (pfn == 0)
            {
                return new MmsResult(0, MmsFaultKind.PageFault, TrapPageFault, FaultCodeZeroPte2);
            }

            // Protection: bit 31 set => write-protected page, so a write faults.
            bool readOnly = ((pteWord >> 31) & 0x1) != 0;
            if (isWrite && readOnly)
            {
                return new MmsResult(0, MmsFaultKind.ProtectionViolation, TrapProtectionViolation, FaultCodeWriteProtect);
            }

            // Success is signalled with the physical address filled in by the caller (which knows
            // the offset context); here we only report "no fault".
            _ = offset;
            return new MmsResult(0, MmsFaultKind.None, 0);
        }
    }
}
