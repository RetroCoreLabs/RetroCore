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
    /// <summary>
    /// ND-500 Memory Management Unit (MMU) - Three-Level Address Translation
    ///
    /// Architecture:
    /// - Segmented addressing: 32-bit virtual addresses (5-bit segment, 16-bit page, 11-bit offset)
    /// - Process Control Blocks (PCB): Per-domain capability tables (256 domains)
    /// - Physical Segment Table (PST): Maps segments to physical memory (8192 entries)
    /// - Two-level page tables: First and second level indirection
    /// - Separate I&amp;D spaces: Independent instruction and data address spaces
    ///
    /// Translation Flow:
    /// Level 1: Virtual Address → Capability (via PCB[domain].pcb_dc[segment] or pcb_pc[segment])
    /// Level 2: Capability → PST Entry (via PST[PSN])
    /// Level 3a: Direct (PS_AZI) → Physical Page
    /// Level 3b: Single-level (PS_ASI) → PTE → Physical Page
    /// Level 3c: Two-level (PS_ADI) → L1 PTE → L2 PTE → Physical Page
    ///
    /// Reference: E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\ND500\spec\ND500_MMU_SPECIFICATION.md
    /// </summary>
    public partial class CpuND500
    {
        // ═══════════════════════════════════════════════════════
        // MMU CONSTANTS
        // ═══════════════════════════════════════════════════════

        private const int NBPG = 2048;          // Bytes per page (2KB)
        private const int PGSHIFT = 11;         // LOG2(NBPG) - page offset bits
        private const int NBSG = 0x8000000;     // Bytes per segment (128MB)
        private const int SGSHIFT = 27;         // LOG2(NBSG) - segment bits start
        private const int NPTEPG = 512;         // Page table entries per page (2048/4)

        // ND-500 segment-relative address decomposition (27 bits):
        //   Bits 26-20: 7 bits = L1 index (for PS_ADI two-level paging)
        //   Bits 19-11: 9 bits = L2 index (for PS_ASI single-level, or PS_ADI second level)
        //   Bits 10-0:  11 bits = page offset
        // ⚠ THE SPLIT IS GENERATION-SPECIFIC. These constants are the ND-5000 values; the ND500
        // ND-500 divides the same 27 bits differently, and the properties below pick per lane.
        private const int L1_INDEX_SHIFT = 20;  // Shift to get L1 index (bits 26-20)
        private const int L1_INDEX_MASK = 0x7F; // 7 bits for L1 (128 entries)
        private const int L2_INDEX_SHIFT = 11;  // Shift to get L2 index (bits 19-11)
        private const int L2_INDEX_MASK = 0x1FF; // 9 bits for L2 (512 entries)

        // ND500: 6 + 10 + 11, NOT the ND-5000's 7 + 9 + 11.
        //
        // [V] CARVED from the real ND500 control store, CONT-STORE-10611. The walker loads the
        // faulting logical address into AM#31 at 011x/012074 (`ALU,ADIR A,XD,DLADDR D,AM#31`) and
        // then masks it with two LARG literals (the trailing "hi,lo" pair is one 32-bit octal
        // literal):
        //
        //   012127/ AND A,XD,LARG B,AM#31 ... 3740,0       -> 0x07E00000  bits 26..21   6 bits  L1
        //   012124/ AND A,XD,LARG B,AM#31 ... 3777,174000  -> 0x07FFF800  bits 26..11  16 bits  page no.
        //
        // Page offset is bits 10..0, page number is bits 26..11, L1 index is bits 26..21, so the
        // L2 index is bits 20..11 = 10 bits = 1024 entries. The same words also confirm the entry
        // format this file already models: 012116 masks the entry with 37777 (14-bit PFN) and
        // 012117 with 140000 (2 protection bits) - 16-bit entries, which is why the ND500 lane
        // sets Nd500HalfwordTables.
        //
        // [M] The ND-5000 really is 7 + 9 + 11 - ND-05.020.01 p.5357 verbatim: "Logical address
        // bits 20-26 give the displacement within this second-level index page ... bits 11-19 give
        // the displacement within this first-level index page ... bits 0-10 give the displacement
        // within the 2 Kbyte page", with the summary table "5 bits | 7 bits | 9 bits | 11 bits".
        // So the two generations genuinely differ and neither set is wrong in general - applying
        // one machine's split to the other is the defect.
        //
        // STRUCTURAL CHECK: 1024 entries x 2 bytes = 2048 = exactly one page. Under 7+9 an ND500
        // L2 table would be 512 x 2 = half a page, which is not a shape hardware would choose.
        //
        // WHAT IT COST, and how it was found (2026-08-28, jointly with the ND-500 session):
        // LINKAGE-LOAD-H02's DSEG is 1067 pages. SINTRAN built its L1 table with EXACTLY TWO live
        // entries. Under 6+10 two entries cover 2048 pages - the table is COMPLETE. Under our 7+9
        // it covers only 1024, so we computed L1[2] for page 1066, found the zero we ourselves
        // expected, and raised the same page fault 13,359 times. SINTRAN answered K=0 every time,
        // correctly: from its side the page IS mapped. The "SINTRAN never extends the mapping"
        // reading was ours, not the machine's.
        // DERIVED, NOT HARD-CODED, because the entry width and the split are ONE fact and must
        // never be able to drift apart (formulation owed to the ND-500 session):
        //
        //   AN INDEX TABLE OCCUPIES EXACTLY ONE PAGE.
        //
        //     ND500  2-byte entries, 2048-byte page -> 1024 entries -> 10-bit L2 -> 6+10+11 = 27
        //     ND-5000  4-byte entries, 2048-byte page ->  512 entries ->  9-bit L2 -> 7+ 9+11 = 27
        //
        // Both fill the 27 bits below the segment number exactly, with no slack and no overlap.
        // So the ND-5000's 9-bit L2 is not a coincidence that happens to match ours - it is what
        // 4-byte entries FORCE. Deriving it means a future machine with a different entry width
        // or page size is right for free, and nobody has to remember that two constants move
        // together. PageTableEntryStride is the existing single source of truth for the width.
        private int L2IndexBits
        {
            get
            {
                int entriesPerPage = NBPG / PageTableEntryStride;   // 1024 ND500, 512 ND-5000
                int bits = 0;
                while ((1 << bits) < entriesPerPage) bits++;
                return bits;
            }
        }

        private int L1IndexShift => PGSHIFT + L2IndexBits;                  // 21 ND500, 20 ND-5000
        private int L1IndexMask => (1 << (SGSHIFT - L1IndexShift)) - 1;     // 6 bits  / 7 bits
        private int L2IndexShift => PGSHIFT;                                // 11 on both
        private int L2IndexMask => (1 << L2IndexBits) - 1;                  // 0x3FF   / 0x1FF
        private const int PAGE_OFFSET_MASK = 0x7FF; // 11 bits for offset (2048 bytes)
        private const int MAXSEG = 32;          // Segments per domain
        private const int MAXDOM = 256;         // Domains per process
        private const int PCBSIZ = 256;         // Each PCB is 256 bytes
        private const int MAX_PST = 8192;       // Maximum PST entries

        // PST Indexing Modes
        public const int PS_AZI = 0;           // Direct addressed page (no indirection)
        public const int PS_ASI = 1;           // Single index page (one level)
        public const int PS_ADI = 2;           // Double index page (two levels)

        // Capability Masks (Program Capability)
        private const ushort PC_TYP = 0x8000;   // Capability Type bit
        private const ushort PC_DIR = 0x0000;   // Direct Segment
        private const ushort PC_IND = 0x8000;   // Indirect Segment
        private const ushort PC_PSN = 0x1FFF;   // Physical Segment Number mask (13 bits)
        private const ushort PC_OMC = 0x4000;   // Other Machine
        private const ushort PC_DOM = 0x1FE0;   // Domain Number mask
        private const ushort PC_SEG = 0x001F;   // Segment Number mask

        // Capability Masks (Data Capability)
        private const ushort DC_WRP = 0x8000;   // Write Permitted
        private const ushort DC_PAC = 0x4000;   // Parameter Access (user mode)
        private const ushort DC_SHS = 0x2000;   // Shared Segment (disable cache)
        private const ushort DC_PSN = 0x1FFF;   // Physical Segment Number mask

        // Permission Constants
        private const ushort SG_RW = DC_WRP;                // Kernel read/write
        private const ushort SG_RO = 0;                     // Kernel read-only
        private const ushort SG_URW = (DC_WRP | DC_PAC);    // User read/write
        private const ushort SG_URO = DC_PAC;               // User read-only

        // Page Table Entry Protection
        private const byte PG_W = 0;            // Writable
        private const byte PG_R = 1;            // Read-only

        // ───────────────────────────────────────────────────────
        // MMU FAULT-INFORMATION WORD (MMWHERE / MMINST)
        //
        // Tells the trap handler WHERE translation failed, so a demand-paging
        // kernel can service the fault instead of panicking. Values from the NDIX
        // kernel header machine/icb.h:72-78:
        //
        //     MMWHERE 0xF   mask - where the fault occurred
        //     PVWVIOL 0x2   write protect violation
        //     MMINST  0x40  fault on I-channel (instruction) access
        //     PFZPST  0xD   0 in the PST entry
        //     PFZ1    0xE   0 in the 1st-level page table
        //     PFZ2    0xF   0 in the 2nd-level page table
        //
        // NDIX's page-fault handler reads this out of cx_info: machine/trap.c:510
        // tests (info & MMWHERE) != PFZ2 and trap.c:497 derives the access type
        // from (info & MMINST) >> 5, which is why MMINST is 0x40 and not some
        // other bit. Without it the handler cannot tell a demand-paging fault
        // from a real access error.
        // ───────────────────────────────────────────────────────
        // The protect-violation codes come from the same table, named by
        // machine/trap.c decodetrap()'s mmtraptype[]: 1 "alt protect violation",
        // 2 "write protect violation", 3 "index error", 6 "Indirect capability to
        // another machine", 7 "Indirect capability within the machine", 8 "Zero in
        // the capability".
        private const uint MM_WHERE_MASK = 0xFu;
        private const uint MM_INST = 0x40u;   // I-channel access
        private const uint MM_ALTVIOL = 0x1u;    // alt protect violation
        private const uint MM_PVWVIOL = 0x2u;    // write protect violation
        private const uint MM_INDEXERR = 0x3u;    // index error (PSN out of range)
        private const uint MM_IND_OTHER = 0x6u;    // indirect capability, other machine
        private const uint MM_IND_SAME = 0x7u;    // indirect capability, this machine
        private const uint MM_ZEROCAP = 0x8u;    // zero in the capability
        private const uint MM_PFZPST = 0xDu;    // zero PST entry
        private const uint MM_PFZ1 = 0xEu;    // zero 1st-level PTE
        private const uint MM_PFZ2 = 0xFu;    // zero 2nd-level PTE

        /// <summary>
        /// Fault-location code for the CURRENT page fault (MMWHERE nibble, OR MM_INST
        /// for an instruction-channel access). Set at the faulting site in the
        /// translation walk, consumed by the trap dispatch, then cleared.
        /// 0 means "not set" - the dispatch defaults to PFZ2, the common
        /// second-level miss, exactly as nd500x does.
        /// </summary>
        internal uint MmuFaultWhere;

        /// <summary>
        /// Companion context to <see cref="MmuFaultWhere"/> for the ND-100 trap
        /// stop record (CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-BITS-2026-08-11):
        /// the MMS status word's STATE bits 31-29 encode the access direction
        /// (100 = read, 101 = write - NOT a single WR bit), and the record
        /// carries the failing physical segment (DMM,CAP low 13 bits). The walk
        /// latches both wherever it latches MmuFaultWhere; the trap sink path
        /// consumes and clears all three together (see RaiseTrap in Trap.cs).
        /// </summary>
        internal bool MmuFaultIsWrite;

        /// <summary>Physical segment number in the walk when the fault hit; 0 = not reached/known.</summary>
        internal ushort MmuFaultPsn;

        /// <summary>
        /// Latches the full MMU fault context in one place, so the trap stop
        /// record never pairs a fresh MMWHERE code with a stale direction/PSN.
        /// </summary>
        /// <summary>
        /// Counts every MMU fault latch, so a report can say WHICH fault it describes.
        /// Without it two page faults with identical reason text are indistinguishable, and
        /// LastPageFault - which nothing clears between traps - reads as fresh when it is
        /// actually the previous trap's leftover. That ambiguity is exactly what blocked the
        /// second cpu-stat page fault: it reports mms=0 psn=0 while carrying reason text
        /// identical to the first, and there was no way to tell a stale string from a
        /// cleared latch.
        /// </summary>
        internal uint MmuFaultSeq;

        /// <summary>
        /// An UNCLEARED copy of the last latched fault code. <see cref="MmuFaultWhere"/> is
        /// consumed and zeroed by the trap dispatch (Trap.cs), so anything that reads it AFTER
        /// the walk sees 0 and cannot tell "no fault was latched" from "a fault was latched and
        /// already consumed".
        /// </summary>
        /// <remarks>
        /// MEASURED 2026-08-29, and it produced a confident wrong answer for about ten minutes:
        /// a new diagnostic printed this code at the point an access gave up, got <c>(unset)</c>
        /// on all 65 rows, and that was read as "the MMU never reported a fault". It had reported
        /// one every time; RaiseTrap had already cleared the latch. Pair this with
        /// <see cref="MmuFaultSeq"/>, which only ever counts up, to say whether a latch happened
        /// during a particular access.
        /// </remarks>
        internal uint MmuFaultWhereLatched;

        /// <summary>Uncleared companion to <see cref="MmuFaultWhereLatched"/>.</summary>
        internal ushort MmuFaultPsnLatched;

        private void SetMmuFault(uint where, bool isWrite, int psn)
        {
            // AN INSPECTION MUST NOT TOUCH THE TRAP LATCH (2026-09-19). Inspections run on the
            // ND-100 thread while the ND-500 thread executes; the latch below is what RaiseTrap
            // puts in the fault record SINTRAN reads. Writing it from an inspection - and then
            // zeroing it in the "recorded, not raised" branches - could wipe the CPU thread's
            // real fault between its SetMmuFault and its RaiseTrap. LastPageFault and
            // LastProtectionViolation still say why an inspection was refused.
            //
            // A FAULT WALK (TryFindDataPageFault) is an inspection that keeps the fault context
            // in its own per-thread fields instead of the trap latch, for the same reason.
            if (t_faultWalk)
            {
                t_faultWalkWhere = where;
                t_faultWalkIsWrite = isWrite;
                t_faultWalkPsn = (ushort)(psn & 0x1FFF);
            }
            if (_suppressMmuFaults)
                return;

            // PAGE-IN COUPLING (RETROCORE_ND500_PAGEIN_COUPLE): invalidate the page-in PTE latch on
            // EVERY fault. Only the PS_ASI PTE-not-present path re-sets it, immediately after this
            // call, so a later fault of any OTHER kind cannot leave the servicer gating a parked
            // process's resume on a STALE PTE recorded by a previous fault. That stale-latch bug
            // deadlocked the CONVERT-DOM output write: a PST-entry-zero fault on the new output
            // segment (segment 8 -> PST entry 13, unallocated) was misfiled onto a leftover
            // PS_ASI segment-1 PTE (0x007FB04A) and parked forever, because that PTE is never
            // populated. See the trail sintran-monlog-convSF.txt #616-#633 (2026-09-11).
            LastPageFaultPteAddress = 0;

            MmuFaultWhere = where;
            MmuFaultIsWrite = isWrite;
            MmuFaultPsn = (ushort)(psn & 0x1FFF);
            MmuFaultWhereLatched = where;
            MmuFaultPsnLatched = (ushort)(psn & 0x1FFF);
            MmuFaultSeq++;
            // (A 2026-09-12 fault-encoding probe lived here, ND500_FAULT_ARM_PSN. It measured the
            // swapper's fault-field byte as 0o204 = WRITE BIT CLEAR - the first sighting of the bug
            // fixed 2026-09-18 in Nd500MicrocodeServicer. Removed with the other one-off probes.)
        }

        /// <summary>
        /// Write-protection bit inside a raw page-table / index entry (1 = read-only).
        /// </summary>
        /// <remarks>
        /// The entry's page number lives in bits 29-0 and is NOT shifted; bit 30 must be zero
        /// (ND-05.020.01 chapter 11, nanostate 6 CAPIT: "Index error. Bit 31 and bit 30 must be
        /// 0"). Declared here so the layout is stated in ONE place - the loader composes raw
        /// entries by hand and previously drifted to a different layout than the MMU decoded.
        /// </remarks>
        internal const uint PTE_READONLY = 1u << 31;

        // Well-Known PCB Data Capability Indices
        private const int DC_KDATA = 0;         // Kernel data
        private const int DC_KTEXT = 1;         // Kernel text
        private const int DC_PHYS = 2;          // Physical memory array
        private const int DC_SYS = 3;           // System tables
        private const int DC_UPT = 4;           // User page tables
        private const int DC_SPT = 5;           // Shadow user page tables
        private const int DC_SHSEG = 6;         // Shared segment (ND-100 ? ND-500)
        private const int DC_NCSYS = 7;         // System tables (no-cache)
        private const int DC_CXBTAB = 8;        // Context block table
        private const int DC_UTEXT = 26;        // User text
        private const int DC_PST = 27;          // PST itself
        private const int DC_PS = 28;           // Process segment (PCB table)
        private const int DC_KSTACK = 29;       // Kernel stack
        private const int DC_UDATA = 30;        // User data
        private const int DC_USTACK = 31;       // User stack

        // Well-Known PCB Program Capability Indices
        private const int PC_KTEXT = 0;         // Kernel text
        private const int PC_OM = 31;           // Other machine (ND-100)

        // PST Index Constants
        private const int ADDRPST = 0;          // Debugger assist
        private const int TEXTINDEX = 1;        // Kernel text
        private const int DATAINDEX = 2;        // Kernel data
        private const int STACKINDEX = 3;       // Kernel stack
        private const int PSTINDEX = 4;         // PST itself
        private const int SYSINDEX = 5;         // System tables
        private const int PHYSINDEX = 6;        // Physical memory array
        private const int PSINDEX = 7;          // Process segment (PCB table)
        private const int USRPTINDEX = 8;       // User page tables
        private const int SUSRPTINDEX = 9;      // Shadow user page tables
        private const int SHAREINDEX = 10;      // Shared segment
        private const int NCSYSINDEX = 11;      // Non-cached system tables
        private const int CXBTABINDEX = 12;     // Context block table
        private const int FIRST_PHYS_SEG = 13;  // First PST entry used by NDIX

        // ═══════════════════════════════════════════════════════
        // MMU DATA STRUCTURES
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Physical Segment Table Entry (PSTE) - 4 bytes
        /// Maps virtual segments to physical pages or page tables
        /// </summary>
        public struct PhysicalSegmentTableEntry
        {
            public byte IndexMode;      // PS_AZI, PS_ASI, or PS_ADI
            public uint PhysicalPFN;    // Physical page frame number (30 bits)

            public PhysicalSegmentTableEntry(byte indexMode, uint pfn)
            {
                IndexMode = indexMode;
                PhysicalPFN = pfn & 0x3FFFFFFF;  // 30 bits
            }
        }

        /// <summary>
        /// Page Table Entry (PTE) - 4 bytes
        /// Used in single-level and two-level page tables
        /// </summary>
        public struct PageTableEntry
        {
            public byte Protection;     // PG_W (0) or PG_R (1)
            public uint PhysicalPFN;    // Physical page frame number (30 bits)

            public PageTableEntry(byte prot, uint pfn)
            {
                Protection = prot;
                PhysicalPFN = pfn & 0x3FFFFFFF;  // 30 bits
            }

            public bool IsValid => PhysicalPFN != 0;
            public bool IsReadOnly => Protection == PG_R;
        }

        /// <summary>
        /// Process Control Block (PCB) - 256 bytes
        /// Contains capabilities for each segment in a domain
        /// This is a subset of the full PCB structure (see ND500_MMU_SPECIFICATION.md for complete layout)
        /// </summary>
        public class ProcessControlBlock
        {
            public ushort[] ProgramCapabilities;    // pcb_pc[32] - Program capabilities (bytes 0-63)
            public ushort[] DataCapabilities;       // pcb_dc[32] - Data capabilities (bytes 64-127)
                                                    // NOTE: StartAddressVector removed - trap handler addresses are read from memory at THA
                                                    // Reference: C implementation cpu.c lines 313-319 reads from memory, NOT from a PCB array

            // Domain call information (simplified - full structure has more fields)
            public byte CallingDomain;              // call_ce
            public byte AlternativeDomain;          // call_ca
            public uint CallingP;                   // call_p - P of calling domain
            public uint CallingB;                   // call_b - B of calling domain

            // Trap handling information
            public byte TrappedDomain;              // trap_ce
            public byte TrapAlternativeDomain;      // trap_ca
            public ulong StatusRegister;            // trap_st1, trap_st2

            // Trap enable masks (64-bit each)
            public ulong OwnTrapEnable;             // pcb_ote1, pcb_ote2
            public ulong ChildTrapEnable;           // pcb_cte1, pcb_cte2
            public ulong MotherTrapEnable;          // pcb_mte1, pcb_mte2
            public ulong TrapEnableModMask;         // pcb_temm1, pcb_temm2

            // Domain state registers (saved during domain switch)
            public uint TrapHandlerAddress;         // pcb_tha
            public byte MotherDomain;               // pcb_md
            public bool InsideTrapHandler;          // pcb_ith
            public uint TopOfStack;                 // pcb_tos
            public uint LowerLimit;                 // pcb_ll
            public uint HigherLimit;                // pcb_hl
            public bool PrivilegedInstructionsAllowed;  // pcb_pia

            public byte CurrentAlternativeDomain;   // pcb_cad
            public byte CurrentExecutingDomain;     // pcb_ced

            // Saved OTE registers (for trap handler context)
            // These are saved when entering trap handler, restored by RETT
            public uint SavedOTE1;                  // Saved OTE1 before trap
            public uint SavedOTE2;                  // Saved OTE2 before trap

            // Trap propagation context (Feature 2)
            // Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 2
            public DomainContext SavedContext;      // Complete saved context during propagation
            public byte HandlingDomain;             // Domain that is handling the trap
            public byte OriginalDomain;             // Original domain where trap occurred

            // Pending trap information (Feature 4)
            // Set by InvokeTrapHandler(), used by ENTT instruction
            // Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 4
            public int PendingTrapNumber;           // Trap number (bit position) waiting to be handled
            public ulong PendingTrapBit;            // Trap bit that triggered handler
            public uint TrappingPC;                 // PC where trap occurred (trap frame arg1, "Trapping P")

            // Trap frame arg2 ("P register" at B+24) - the address RETT returns to.
            // NOT always the same as TrappingPC: ND-05.009.4 Table 10 classifies every trap as
            // handled Before (B), During (D) or After (A) the instruction. For AFTER-class traps
            // the instruction COMPLETES (results are stored) and the resume P is the NEXT
            // instruction; for Before/During traps the instruction is retried, so arg2 == arg1.
            // Writing arg2 = TrappingPC unconditionally makes any handler that RETTs after an
            // After-class trap loop forever on the same instruction (measured with LED + CHAIN/IOV).
            public uint ResumePC;                   // PC to resume at after RETT (trap frame arg2)

            // The CALL/ENT* sequence-interlock state is NOT held per-PCB: nested traps in one
            // domain would share the single slot and the outer interlock would be lost. It
            // lives in the CPU-wide ring keyed on trap frame address - see TrapSeqPush.

            public ProcessControlBlock()
            {
                ProgramCapabilities = new ushort[MAXSEG];
                DataCapabilities = new ushort[MAXSEG];
                // StartAddressVector removed - handler addresses are read from memory at THA
            }
        }

        // ═══════════════════════════════════════════════════════
        // MMU STATE
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Physical Segment Table (PST) - array of 8192 entries
        /// Maps virtual segments to physical pages or page tables
        /// Virtual address: 0xd8000000 (segment 27)
        /// </summary>
        private PhysicalSegmentTableEntry[] PST;

        /// <summary>
        /// PSTP - Physical Segment Table Pointer. Physical BYTE address of SINTRAN's REAL physical
        /// segment table, or 0 to use the
        /// emulator-built <see cref="PST"/> array instead.
        /// </summary>
        /// <remarks>
        /// <para>
        /// On the real machine the PST is not an emulator structure at all - it is a table in
        /// memory that SINTRAN builds, and the hardware is told where it is. The address arrives
        /// in control-store cell PSTBASE (0o21), which SINTRAN patches when it loads the control
        /// store; the microcode reads it by jumping to that cell and executing it (readers at
        /// 0o14567; the sibling cell OFFSET 0o20 carries the context-block pointer the same way).
        /// The monitor also prints the table's location - "Physical segment table:" in
        /// MEMORY-CONFIGURATION, e.g. ND-500 page 164B with ADRZERO 4100B on a live SINTRAN L.
        /// </para>
        /// <para>
        /// Setting this makes translation walk that real table. Leaving it 0 keeps the previous
        /// behaviour, so nothing changes until a caller supplies a base.
        /// </para>
        /// <para>
        /// This also removes a whole class of bug rather than just this one: with the table in
        /// guest memory, a RAM snapshot covers it. The C port had to add an explicit
        /// save/restore of its emulator-side PST and capability tables around nested UECOM runs
        /// because a RAM snapshot did NOT cover them - see the note in MON_317_UECOM.cs.
        /// </para>
        /// </remarks>
        public uint PSTP;

        /// <summary>
        /// Read capabilities straight out of the domain information table at
        /// <c>regs.DITBASE</c> when there is no process segment to walk (PS = 0).
        /// Default false, so no existing configuration changes behaviour.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="TryReadGuestCapability"/> implements the documented walk, which starts at
        /// PSTP and PS. That walk cannot run under NDIX, because nothing in that boot ever
        /// establishes a process segment: PS is zeroed at CPU init (nd500x src/cpu/cpu.c),
        /// zeroed again by the emulator's mmusetup command (src/debugger/commands.c,
        /// cmd_mmusetup), and the kernel's own boot script vmunix.init never writes it. With
        /// PS = 0 the walk bails and every translation silently falls back to the
        /// <see cref="PCBTable"/> shadow - which a running OS cannot edit, so the kernel's
        /// runtime capability changes (kpcbinit, the __resume u-area remap, newproc) are lost.
        /// </para>
        /// <para>
        /// The C port reaches the same tables by a different route: it keeps a DITBASE
        /// register and indexes it flat, with no PS involved at all (nd500x
        /// src/cpu/nd500_mmu.c, the capability read in nd500_mmu_translate). The layout is the
        /// one documented for a domain information table - 256 bytes per domain, program
        /// capabilities at +0, data capabilities at +64, two big-endian bytes per segment - so
        /// only the way the table's base is found differs, not the table.
        /// </para>
        /// <para>
        /// This flag adds that same flat route as a fallback. It is opt-in because
        /// <c>MMUConfiguration.ApplyToCpu</c> already sets DITBASE for SINTRAN configurations
        /// that expect the shadow tables; switching those over on the strength of a non-zero
        /// DITBASE alone would change behaviour nobody asked to change. The C port gates its
        /// equivalent the same way, on the ND500X_MMU_GUEST_TABLES environment flag.
        /// </para>
        /// </remarks>
        public bool UseFlatDitCapabilities { get; set; }

        /// <summary>
        /// Process Control Block Table - array of 256 PCBs (one per domain)
        /// Virtual address: 0xe0000000 (segment 28)
        /// </summary>
        private ProcessControlBlock[] PCBTable;

        /// <summary>
        /// Program MMU enabled flag - controls instruction fetch translation
        /// When false, instruction fetches use physical addresses directly
        /// When true, instruction fetches are translated via Program Capabilities (PCB.pcb_pc)
        /// </summary>
        private bool programMMUEnabled = false;

        /// <summary>
        /// Data MMU enabled flag - controls data access translation
        /// When false, data accesses use physical addresses directly
        /// When true, data accesses are translated via Data Capabilities (PCB.pcb_dc)
        /// </summary>
        private bool dataMMUEnabled = false;

        /// <summary>
        /// First physical segment index - base for calculating PST indices
        /// Read from PST[FIRST_PHYS_SEG].ps_pfnum at boot
        /// </summary>
        private uint firstPhysicalSegment = 0;

        /// <summary>
        /// Page Global Used (PGU) bits - tracks which pages have been accessed
        /// Hardware automatically sets these bits on page access (for page replacement algorithms)
        /// Bit array: one bit per physical page (8192 pages for 16MB memory = 1024 bytes)
        /// Reference: f:\instructions.md Chapter 16.20-16.22
        /// </summary>
        private System.Collections.BitArray pguBits;

        /// <summary>
        /// Write In Page (WIP) bits - tracks which pages have been written
        /// Hardware automatically sets these bits on page write (for page writeback on swap)
        /// Bit array: one bit per physical page
        /// Reference: f:\instructions.md Chapter 16.17-16.19
        /// </summary>
        private System.Collections.BitArray wipBits;

        // ═══════════════════════════════════════════════════════
        // MMU INITIALIZATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Initialize MMU structures
        /// Called from CPU constructor
        /// </summary>
        private void InitializeMMU()
        {
            PST = new PhysicalSegmentTableEntry[MAX_PST];
            PCBTable = new ProcessControlBlock[MAXDOM];

            for (int i = 0; i < MAXDOM; i++)
            {
                PCBTable[i] = new ProcessControlBlock();
            }

            // Both Program and Data MMU start disabled - bootloader will enable them separately
            programMMUEnabled = false;
            dataMMUEnabled = false;

            // Initialize PGU/WIP bit arrays (8192 pages for 16MB memory)
            pguBits = new System.Collections.BitArray(8192);
            wipBits = new System.Collections.BitArray(8192);

            Logger.Log("ND-500: MMU initialized - PST: 8192 entries, PCB: 256 domains, PGU/WIP: 8192 pages", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Enable both Program and Data MMU (legacy method for backward compatibility)
        /// Typically called after bootloader sets up PST and PCB
        /// </summary>
        public void EnableMMU()
        {
            programMMUEnabled = true;
            dataMMUEnabled = true;
            Logger.Log("ND-500: Both Program and Data MMU enabled", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Disable both Program and Data MMU (legacy method for backward compatibility)
        /// Virtual addresses map directly to physical
        /// </summary>
        public void DisableMMU()
        {
            programMMUEnabled = false;
            dataMMUEnabled = false;
            Logger.Log("ND-500: Both Program and Data MMU disabled", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Enable Program MMU - instruction fetches will be translated
        /// Called by PMON instruction
        /// </summary>
        public void EnableProgramMMU()
        {
            programMMUEnabled = true;
            Logger.Log("ND-500: Program MMU enabled (instruction fetches translated)", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Disable Program MMU - instruction fetches use physical addresses
        /// Called by PMOF instruction
        /// </summary>
        public void DisableProgramMMU()
        {
            programMMUEnabled = false;
            Logger.Log("ND-500: Program MMU disabled (instruction fetches physical)", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Enable Data MMU - data accesses will be translated
        /// Called by DMON instruction
        /// </summary>
        public void EnableDataMMU()
        {
            dataMMUEnabled = true;
            Logger.Log("ND-500: Data MMU enabled (data accesses translated)", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Disable Data MMU - data accesses use physical addresses
        /// Called by DMOF instruction
        /// </summary>
        public void DisableDataMMU()
        {
            dataMMUEnabled = false;
            Logger.Log("ND-500: Data MMU disabled (data accesses physical)", Logger.LogLevel.Machine);
        }

        // ═══════════════════════════════════════════════════════
        // MMU ADDRESS TRANSLATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Translate virtual address to physical address
        /// Implements three-level address translation: Capability ? PST ? Page Tables
        /// Supports four MMU states:
        ///   - Both OFF: Physical addressing for both instruction and data
        ///   - Program ON, Data OFF: Virtual instructions, physical data
        ///   - Program OFF, Data ON: Physical instructions, virtual data
        ///   - Both ON: Virtual addressing for both instruction and data
        /// </summary>
        /// <param name="virtualAddress">32-bit virtual address</param>
        /// <param name="isWrite">True if this is a write access</param>
        /// <param name="isInstruction">True if this is an instruction fetch</param>
        /// <returns>Physical address, or 0 if translation fails</returns>
        public uint TranslateVirtualAddress(uint virtualAddress, bool isWrite, bool isInstruction)
        {
            // Check appropriate MMU flag based on access type
            bool mmuActive = isInstruction ? programMMUEnabled : dataMMUEnabled;

            // If appropriate MMU disabled, use direct physical mapping
            if (!mmuActive)
            {
                return virtualAddress;
            }

            // STEP 1: Extract segment and segment-relative address components
            // ND-500 virtual address (32 bits):
            //   Bits 31-27: 5 bits = Logical segment number (0-31)
            //   Bits 26-0:  27 bits = Segment-relative address
            // Segment-relative address decomposition (depends on indexing mode):
            //   PS_AZI: bits 26-11 must be 0 (single 2KB page)
            //   PS_ASI: bits 19-11 = L2 index (9 bits, 512 pages max = 1MB)
            //   PS_ADI: ND500 6+10+11 (bits 26-21 / 20-11), ND-5000 7+9+11 (bits 26-20 / 19-11)
            int segment = (int)((virtualAddress >> SGSHIFT) & 0x1F);        // Bits 31-27 (5 bits)
            // Split is GENERATION-SPECIFIC - ND500 6+10+11, ND-5000 7+9+11. See L2IndexBits.
            int L1_index = (int)((virtualAddress >> L1IndexShift) & L1IndexMask);
            int L2_index = (int)((virtualAddress >> L2IndexShift) & L2IndexMask);
            int offset = (int)(virtualAddress & PAGE_OFFSET_MASK);          // Bits 10-0 (11 bits)

            // STEP 2: Get capability from PCB
            //
            // CED, not CAD. ND-05.009.4 section 4.2.2: "Instructions will always be fetched
            // from CED, but data will be taken from CAD when the address code prefix ALT is
            // used. If ALT is omitted, data accesses will be done in CED." So CED is the
            // domain for BOTH channels unless an ALT prefix is present, and the ALT prefix
            // is not carried down to translation in this emulator (see the KNOWN GAP note in
            // TryReadGuestCapability, and the no-op ProcessALTPrefix).
            //
            // This used to read regs.CAD, which disagreed with the guest-table path a few
            // lines below - TryReadGuestCapability indexes the domain information table with
            // regs.CED. The two therefore picked DIFFERENT domains whenever CED and CAD
            // diverge. Almost every writer sets CED and CAD together, but trap propagation
            // does not: CpuND500.Trap.cs sets regs.CAD = motherDomain and leaves CED alone,
            // so every access made while a trap propagated up the domain hierarchy resolved
            // through the mother domain's shadow capabilities. The C reference
            // (nd500_mmu_translate in src/cpu/nd500_mmu.c) defaults to CED and takes an
            // explicit domain argument only for the ALT-prefixed accessors.
            uint currentDomain = regs.CED;

            if (currentDomain >= MAXDOM)
            {
                Logger.Log($"ND-500: MMU: Invalid domain {currentDomain}", Logger.LogLevel.Warning);
                TriggerProtectionViolation(virtualAddress, isWrite, $"invalid domain {currentDomain}");
                return 0;
            }

            ProcessControlBlock pcb = PCBTable[currentDomain];
            ushort capability;

            // THE DENOMINATOR. Count every translation OUTSIDE segment 1, whether or not it
            // ends up on the shadow, because without it the fallback count cannot be read.
            // "0 fallbacks" and "0 fallbacks out of 0 chances" print identically, and the
            // first is a result while the second is a test that measured nothing.
            //
            // That distinction is not hypothetical here. Gate 5R runs CPU-STAT, which lives
            // entirely in segment 1, so its clean "no fallbacks" line was equally consistent
            // with "the real walk works" and with "nothing ever asked". The programs that
            // would actually test it are BM-FILERE-B02 (PROG in segment 2) and LINKER-B01 /
            // LINKAGE-LOAD-H02 (segment 22). Segment 31 is excluded: it is the SINTRAN
            // trampoline and never translates through a capability at all.
            if (segment != 1 && segment != 31)
                _nonSegment1Translations++;

            // Prefer the GUEST's real capability table when the process has a process
            // segment (PS) and we know where the physical segment table is. That is the
            // hardware path; PCBTable below is an emulator shadow that a running OS
            // cannot edit. See TryReadGuestCapability for the documented walk.
            if (!TryReadGuestCapability(segment, isInstruction, virtualAddress, out capability))
            {
                if (isInstruction)
                    capability = pcb.ProgramCapabilities[segment];
                else
                    capability = pcb.DataCapabilities[segment];

                // THE SHADOW COVERS SEGMENT 1. ANY OTHER SEGMENT HERE IS A BLIND SPOT - SAY SO.
                //
                // The shadow PCBTable is built by OUR loader; a running SINTRAN cannot edit it,
                // and outside segment 1 it is usually just zero. Falling back to it therefore
                // does not fail - it returns a capability nobody wrote, and the access lands
                // somewhere plausible-looking. That already cost days once: with PSTP unset a
                // segment-0 read identity-mapped to PHYSICAL 0x18, returned the uninitialised
                // MPM fill 0x55555555, and surfaced as "Fatal error from Swapper, ERROR CODE
                // 200B" - a message that names neither the MMU nor the segment.
                //
                // It matters beyond the swapper. Measured across the vendor corpus, three
                // segment numbers are in live use and only one of them is 1:
                //     seg 1  - twelve of thirteen DOMs (PROG at 0x08000000)
                //     seg 2  - BM-FILERE-B02, whose PROG is Seg[2] (entry 0x1000A2DC)
                //     seg 22 - LINKER-B01 (entry 0xB0013B41) and LINKAGE-LOAD-H02
                // So a shadow hit on segment 2 or 22 is a program being quietly mis-placed, and
                // before this line there was nothing in any log that said so.
                //
                // Reported ONCE per (segment, space) - a translate runs on every memory access,
                // and an unthrottled line here would bury its own evidence the way the 12 MB
                // DMEMRD monlog did. Segment 1 is excluded because the shadow is legitimately
                // its home; segment 31 is excluded because it is the SINTRAN trampoline and
                // never translates through a capability at all.
                if (segment != 1 && segment != 31)
                {
                    int slot = (segment << 1) | (isInstruction ? 1 : 0);
                    if (!_shadowCapabilityReported[slot])
                    {
                        _shadowCapabilityReported[slot] = true;
                        string why = PSTP == 0
                            ? "PSTP is 0 - the control store is not loaded, or word 007771B is unpatched"
                            : (regs.PS == 0 ? "PS is 0 - this process has no process segment" : "the flat-DIT route declined");
                        Logger.Log(
                            $"ND-500 MMU: segment {segment} {(isInstruction ? "PROGRAM" : "DATA")} resolved from the "
                            + $"EMULATOR SHADOW, not SINTRAN's tables ({why}). capability=0x{capability:X4}, "
                            + $"VA=0x{virtualAddress:X8}, CED={regs.CED}, PS={regs.PS}. The shadow only covers "
                            + "segment 1, so this is a guess, not a translation.",
                            Logger.LogLevel.Error);
                    }
                    _shadowCapabilityHits++;
                }
            }

            // STEP 2b: Null-pointer DATA access (effective address == 0) with no
            // capability is the ignorable Address Zero condition, NOT a fatal trap.
            // Per ND-500 Reference Manual ND-05.009.4 p73: "An address equal to zero
            // will cause an Address Zero trap condition." AZ (bit 24) is ignorable
            // (p63): if it is not enabled in the domain's OTE, RaiseTrap only records
            // the status bit and returns - execution continues and the access
            // completes. Real ND software relies on this: the ND Linker HELP command
            // sorts its command table and, for an empty command slot, dereferences a
            // null name pointer (reads data VA 0); that domain has AZ disabled
            // (OTE bit 24 clear) so real hardware continues. Without this the access
            // falls through to PST[0] and page-faults (fatal). Map to physical 0
            // (reads as 0, writes discarded). Non-zero unmapped accesses are
            // unchanged. See nd500x docs/HANDOFF_ADDRESS_ZERO_TRAP_NOT_PV.md.
            if (!isInstruction && virtualAddress == 0 && capability == 0)
            {
                // NOT for an inspection read (TryTranslateForInspection sets _suppressMmuFaults and
                // promises "never traps"). MEASURED 2026-09-18: a diagnostic that read the locals at
                // B when B was still 0 (LINKER-B01's first fault, at its entry point) raised AZ here
                // from inside the trap report, and the CPU stopped with a DOUBLE FAULT - the
                // instrument crashed the run it was measuring.
                if (!_suppressMmuFaults)
                    RaiseTrap(TrapCondition.AZ, regs.PC, virtualAddress, "null-pointer data read (Address Zero)");
                return 0;
            }

            // A ZERO CAPABILITY IS A PROTECT VIOLATION, and it is decided HERE - before the
            // physical segment table is consulted at all.
            //
            // ND-05.020.01 chapter 11, nanostate 8 CAPT lists the conditions that divert to the
            // TRAP state after the capability has been read, and the third is "The capability is
            // 0, protect violation". The MMS trap codes agree: code 1000 (8) is "Zero in the
            // capability", a separate code from 1101 (13) "Zero in physical segment table entry".
            //
            // Without this, a zero capability fell through as physical segment number 0, and the
            // resulting zero PST entry reported a PAGE FAULT - the wrong trap, naming the wrong
            // structure. The two are not interchangeable: a page fault says "this mapping needs
            // paging in", a protect violation says "this domain has no such segment", and an
            // operating system routes them differently.
            //
            // The Address Zero case above is deliberately checked first: it is the ignorable
            // condition for a null DATA pointer, and it must not be reclassified as a violation.
            if (capability == 0)
            {
                // ... unless the segment can be DEMAND-ALLOCATED first. SINTRAN maps a scratch
                // segment on first use, and the NC C compiler's code generator addresses
                // work-segments (2..6) it never allocated with MON 422B GSWSP, relying on that.
                // Back such a segment here, re-read the capability, and fall through to the normal
                // walk; only a still-zero capability is the protect violation. Same placement and
                // conditions as nd500x src/cpu/nd500_mmu.c (nd500_mmu_translate, the demand-map
                // block after the Address Zero check).
                //
                // DATA accesses only, never instruction fetches: an instruction fetch through a
                // missing segment is a control-flow error, not a work segment being touched for
                // the first time.
                //
                // KERNEL DOMAIN ONLY (domain 0). User-domain segments are managed exclusively by
                // the NDIX kernel's paging - a missing capability there is a WILD POINTER and must
                // fault to the kernel (pagein -> SIGSEGV), not be silently backed. In the C
                // emulator this was a real bug: during an `ls -l` crash the allocator quietly
                // mapped "data segment 13 (domain 4, vaddr=0x6C656182)" - ASCII bytes used as an
                // address - which masked the actual memory corruption. Domain 0 keeps demand
                // mapping (segment 29, the u-area, and friends rely on it before the kernel tables
                // exist), and SINTRAN is unaffected either way because it is single-domain: its
                // CED is always 0, so every SINTRAN access takes exactly the same path as before.
                // NDIX-MODE GATE: this demand-segment back-fill is an NDIX-only hack (it invents a
                // backed segment + capability the ND-100 loader would have set up for the NDIX kernel).
                // It must NOT fire under real SINTRAN, which owns segment creation - there a zero
                // capability is a genuine wild fault, not a demand-map trigger. SINTRAN's CED is always
                // 0, so `currentDomain==0` alone does NOT keep it off SINTRAN; NdixMode does. Default
                // NdixMode=false => off everywhere except an explicit NDIX run. See NdixMode.
                // Nor for a look from the debugger, which changes nothing.
                if (!isInstruction
                    && !_suppressMmuFaults
                    && DemandSegmentsEnabled
                    && NdixMode
                    && currentDomain == 0
                    && segment >= DemandSegMinSegment && segment <= DemandSegMaxSegment)
                {
                    if (AllocateBackedDataSegment((byte)currentDomain, (uint)segment, DemandSegInitBytes))
                    {
                        capability = GetDataCapability(currentDomain, (uint)segment);
                        Logger.Log($"ND-500: demand-mapped data segment {segment} (domain {currentDomain}, vaddr=0x{virtualAddress:X8})", Logger.LogLevel.Machine);

                        // Segment 29 IS the kernel u-area (_u at 0xE8000000), so publish it into the
                        // PST slot NDIX expects as well.
                        //
                        // On real hardware the ND-100 loads the kernel and fills the segment table
                        // entries Pst[first_phys_seg+1 .. +12] - machdep.c: "the 100 has loaded the
                        // kernel ... left us with a single contiguous area". NDIX only DERIVES those
                        // indices: machdep.c:181-192 COMPUTES stackindex and never assigns it, and
                        // init_main.c:74 then makes proc0's u-area
                        //     p_addr = Pst[FIRST_PHYS_SEG].ps_pfnum + STACKINDEX
                        // Neither emulator has an ND-100 loader, so that slot keeps whatever value it
                        // was left with and resolves onto kernel low memory. _resume swaps segment
                        // 29's capability for pstindex|0x8000, so it read B/L out of the wrong pages
                        // and its `retd` jumped into garbage - on the C side an intermittent
                        // PC=0x4700204D halt, fixed in nd500x commit 2311468 and verified 3/3 clean
                        // against a roughly 4-in-6 failure rate.
                        //
                        // Aliasing the just-allocated entry into Pst[stackindex] makes the normal
                        // demand-backed capability and _resume's PST lookup reach the same physical
                        // pages. Guest table only (PSTP set): the handshake slot lives there.
                        if (segment == DC_KSTACK && PSTP != 0)
                        {
                            uint firstPhysSeg = ReadPstPfn((uint)FIRST_PHYS_SEG);
                            uint stackPsn = firstPhysSeg + STACKINDEX;
                            uint allocPsn = (uint)(capability & PC_PSN);

                            if (stackPsn != 0 && stackPsn < MAX_PST && allocPsn < MAX_PST)
                            {
                                // Read at the generation width. Open-coding a 32-bit read here
                                // fetched the wrong cell on an ND500 machine and published
                                // garbage into the u-area PST slot.
                                uint w = ReadPstRaw(allocPsn);
                                byte wMode = (byte)(Nd500HalfwordTables ? ((w >> 14) & 3) : (w >> 30));
                                uint wPfn = Nd500HalfwordTables ? (w & 0x3FFFu) : (w & 0x3FFFFFFFu);
                                SetPstEntry((int)stackPsn, wMode, wPfn);
                                Logger.Log($"ND-500: kernel u-area published to PST[{stackPsn}] "
                                    + $"(first_phys_seg={firstPhysSeg}) from PSN {allocPsn} = 0x{w:X8}",
                                    Logger.LogLevel.Machine);
                            }
                        }
                    }
                }
            }

            if (capability == 0)
            {
                // MMS code 8 "Zero in the capability" - reported as such, and NOT as
                // PVWVIOL: NDIX only attempts pagein() for a write-protected page, so
                // a missing segment must stay on the panic / SIGSEGV path.
                SetMmuFault(MM_ZEROCAP | (isInstruction ? MM_INST : 0u), isWrite, 0); // no PSN - cap is zero
                TriggerProtectionViolation(virtualAddress, isWrite,
                    $"capability is ZERO - segment {segment} is not in domain {currentDomain} "
                    + $"({(isInstruction ? "program" : "data")} capability table, CED={regs.CED}, "
                    + $"PS={regs.PS})");
                return 0;
            }

            // STEP 3: Check if indirect segment (inter-domain call)
            // IMPORTANT: PC_TYP (bit 15) only applies to PROGRAM capabilities!
            // For DATA capabilities, bit 15 is DC_WRP (write permission), not indirect flag.
            if (isInstruction && (capability & PC_TYP) != 0)
            {
                // An INDIRECT capability is a CALL/CALLG gate, not a PSN: the low
                // bits are a target domain (PC_DOM) and segment (PC_SEG) for the
                // indirect dispatch to resolve. Reaching the translation walk with
                // one means a plain fetch is running through a gate capability -
                // the call resolution did not happen.
                //
                // Identity-mapping it (the old behaviour) silently sent the fetch
                // at the virtual address into whatever physical memory happens to
                // sit there. The hardware traps instead, and the NDIX kernel names
                // both cases in machine/trap.c mmtraptype[]: 6 = "Indirect
                // capability to another machine" when PC_OMC marks the ND-100 /
                // SINTRAN side, 7 = "Indirect capability within the machine".
                // nd500x src/cpu/nd500_mmu.c makes the same check at the same point
                // in the walk; leaving either side alone would be a new divergence.
                Logger.Log($"ND-500: MMU: indirect program capability on a plain fetch (capability=0x{capability:X4}, segment {segment})", Logger.LogLevel.Warning);
                SetMmuFault(((capability & PC_OMC) != 0 ? MM_IND_OTHER : MM_IND_SAME) | MM_INST, isWrite, 0); // gate cap - low bits are not a PSN
                TriggerProtectionViolation(virtualAddress, isWrite, $"indirect program capability 0x{capability:X4} on a plain fetch (segment {segment})");
                return 0;
            }

            // STEP 4: Extract Physical Segment Number (PSN) from capability
            int psn = capability & PC_PSN;  // Bits 0-12

            // STEP 5: Check data capability permissions
            if (!isInstruction)
            {
                // Check write permission
                if (isWrite && (capability & DC_WRP) == 0)
                {
                    Logger.Log($"ND-500: MMU: Write to read-only segment {segment} (capability=0x{capability:X4})", Logger.LogLevel.Warning);
                    // PVWVIOL, MMINST clear (a data write by definition). This is the
                    // one protect violation NDIX tries to recover from - both its
                    // handlers call pagein() for it before signalling.
                    SetMmuFault(MM_PVWVIOL, isWrite: true, capability & PC_PSN);
                    TriggerProtectionViolation(virtualAddress, isWrite, $"write to read-only data segment {segment} (cap=0x{capability:X4}, DC_WRP clear)");
                    return 0;
                }

                // DC_PAC (bit 14) is NOT a user/kernel mode gate, and must not be checked here.
                //
                // ND-05.009.4 section 4.2.3.2: "Bit 14 indicates whether routines in OTHER
                // DOMAINS may refer to this segment through the ALT prefix." ND-05.017.01
                // says the same from the failure side: a protect violation occurs "If ALT
                // prefix is used ... without the parameter-access bit set in the capability for
                // this logical segment". So it gates ALT-prefixed accesses from another domain -
                // nothing else. An ordinary access by the owning domain never consults it.
                //
                // This used to refuse any access whose capability lacked bit 14 while the
                // emulator-built PCB was not marked privileged, which is a rule that exists in
                // no manual. MEASURED 2026-07-27: it stopped the SINTRAN swapper's first data
                // write (VA 0x08024255) against capability 0x8001 - a capability that DOES grant
                // write permission (bit 15 set). The PCB flag it consulted is meaningless for a
                // process whose capabilities come from the guest's own tables anyway.
                //
                // TODO when the ALT prefix is plumbed through to translation (see the note in
                // TryReadGuestCapability): check DC_PAC here for ALT accesses only.
            }

            // STEPS 6-9 are the PART OF THE WALK THAT STARTS FROM A PSN. They are factored out
            // so RPHS / WPHS can reach them: those instructions are handed a physical segment
            // number outright (in I4) and must NOT go through steps 1-5, which resolve a
            // capability for the CURRENT domain. See TranslatePhysicalSegmentAddress.
            return TranslateThroughPst(psn, L1_index, L2_index, offset, isWrite, isInstruction,
                                       virtualAddress, segment, capability);
        }

        /// <summary>
        /// Translate an address on a PHYSICAL SEGMENT, given the segment number outright.
        ///
        /// This is the entry point for RPHS and WPHS. ND-05.009.4 sections 16.31 / 16.32:
        /// "The physical segment number is used together with the physical segment table
        /// pointer to find the physical page number of the wanted data page or of the
        /// corresponding index page." So the walk starts at the PST - there is no capability
        /// lookup, because the caller is naming a physical segment directly rather than one of
        /// the current domain's logical segments.
        ///
        /// The segment-relative address is decomposed exactly as in TranslateVirtualAddress
        /// (L1 / L2 / offset); only the top 5 segment-select bits are absent, since the segment
        /// is supplied rather than selected.
        /// </summary>
        /// <param name="psn">Physical segment number (RPHS/WPHS take this from I4).</param>
        /// <param name="segmentRelativeAddress">Address WITHIN that physical segment (I3).</param>
        /// <param name="isWrite">True for WPHS (the physical segment is the destination).</param>
        /// <returns>Physical address, or 0 when a trap was raised.</returns>
        /// <remarks>
        /// IF A TLB IS EVER ADDED TO THIS MMU, THIS PATH MUST NOT BE CACHED IN IT.
        /// A TLB is naturally keyed on (virtual page, domain, is-instruction). A PSN-rooted
        /// access has NO logical segment and NO domain - the caller named a physical segment
        /// directly - so there is nothing to key it on, and caching it under a virtual-address
        /// key would alias with an unrelated ordinary translation.
        /// Credit: the nd500x C port hit this first and guards it with a tlb_cacheable flag on
        /// its equivalent entry point. RetroCore has no TLB today (the two "TLB" mentions in
        /// this file are both "in a full implementation..." comments), so there is nothing to
        /// guard yet - this note exists so the hazard is not rediscovered the hard way.
        /// </remarks>
        public uint TranslatePhysicalSegmentAddress(uint psn, uint segmentRelativeAddress, bool isWrite)
        {
            // ASSUMPTION (not from a manual): with the data MMU disabled, treat the
            // segment-relative address as already physical. This mirrors what
            // TranslateVirtualAddress does in the same situation. The manuals describe RPHS/WPHS
            // only in terms of the physical segment table, and say nothing about what they do
            // with paging off - so this is our convention, not ND's. Walking an unconfigured PST
            // instead would fault on a zero PSTP, which is certainly wrong.
            if (!dataMMUEnabled)
            {
                return segmentRelativeAddress;
            }

            int L1_index = (int)((segmentRelativeAddress >> L1IndexShift) & L1IndexMask);
            int L2_index = (int)((segmentRelativeAddress >> L2IndexShift) & L2IndexMask);
            int offset = (int)(segmentRelativeAddress & PAGE_OFFSET_MASK);

            // reportSegment = -1 and reportCapability = 0 mark the diagnostic strings as
            // "no logical segment / no capability was involved" rather than inventing values
            // that would read as a capability walk that never happened.
            return TranslateThroughPst((int)psn, L1_index, L2_index, offset, isWrite,
                                       isInstruction: false,
                                       reportAddress: segmentRelativeAddress,
                                       reportSegment: -1, reportCapability: 0);
        }

        /// <summary>
        /// The PSN-rooted part of the MMU walk (steps 6-9): PST entry -> indexing mode ->
        /// page tables -> physical address. Shared by the ordinary virtual-address path and by
        /// the RPHS/WPHS physical-segment path, which differ only in HOW they obtain the PSN.
        /// </summary>
        /// <param name="reportAddress">Address quoted in fault messages and passed to the fault triggers.</param>
        /// <param name="reportSegment">Logical segment for fault messages; -1 when none was involved.</param>
        /// <param name="reportCapability">Capability for fault messages; 0 when none was involved.</param>
        private uint TranslateThroughPst(int psn, int L1_index, int L2_index, int offset,
                                         bool isWrite, bool isInstruction,
                                         uint reportAddress, int reportSegment, ushort reportCapability)
        {
            uint virtualAddress = reportAddress;
            int segment = reportSegment;
            ushort capability = reportCapability;

            // STEP 6: Get PST entry
            if (psn >= MAX_PST)
            {
                Logger.Log($"ND-500: MMU: PSN {psn} out of range", Logger.LogLevel.Warning);
                SetMmuFault(MM_INDEXERR | (isInstruction ? MM_INST : 0u), isWrite, psn);
                TriggerProtectionViolation(virtualAddress, isWrite, $"PSN {psn} out of range (cap=0x{capability:X4}, segment {segment}, isInstruction={isInstruction})");
                return 0;
            }

            PhysicalSegmentTableEntry pste = ReadPstEntry(psn, out bool pstEntryIsZero);

            // A ZERO PST ENTRY IS A PAGE FAULT - it is not a direct mapping of physical page 0.
            // ND-05.009.4 section 4.3: "If the Physical Segment Table entry is 0, this means that
            // no mapping exists for the logical address that needs translation. This is a page
            // fault trap condition." Previously a zero entry decoded as PS_AZI with PFN 0 and
            // silently translated to physical page 0, which is never a mappable page.
            if (pstEntryIsZero)
            {
                SetMmuFault(MM_PFZPST | (isInstruction ? MM_INST : 0u), isWrite, psn);
                // NAME THE CELL, not just the condition. The PST is written by SINTRAN and
                // only READ by us, so "entry N is zero" is a question about whether the
                // ND-100 ever filled it - and that cannot be checked without the address.
                // MEASURED 2026-08-25: CPU-STAT faults at its entry on psn=11 and the
                // swapper then runs a full page-in (52 clean MON 377B, 440 block copies)
                // without the entry ever becoming non-zero. Printing PSTP + the raw
                // halfword says whether the swapper wrote the WRONG cell or none at all.
                // GUARDED: this runs INSIDE the fault path, so it must not be able to fault
                // or throw itself. With PSTP == 0 there is no guest table to read and the
                // address would be a bare offset into low memory - report it as absent
                // rather than dereferencing it.
                uint pstEntryAddr = PSTP == 0 ? 0u : PSTP + (uint)psn * (Nd500HalfwordTables ? 2u : 4u);
                uint pstRaw = 0;
                if (pstEntryAddr != 0)
                {
                    try
                    {
                        pstRaw = Nd500HalfwordTables
                            ? ReadPhysical16(pstEntryAddr)
                            : ReadPhysical32(pstEntryAddr);
                    }
                    catch { pstRaw = 0xFFFFFFFF; }   // unreadable - say so, do not crash the walk
                }
                TriggerPageFault(virtualAddress,
                    $"PST entry {psn} is ZERO - no mapping exists (segment {segment}, "
                    + $"cap=0x{capability:X4}, isInstruction={isInstruction}, "
                    + $"PSTP=0x{PSTP:X8} entry@0x{pstEntryAddr:X8} raw=0x{pstRaw:X4} "
                    + $"table={DumpPstNeighbourhood()})");
                return 0;
            }

            int indexMode = pste.IndexMode;
            uint pfnum = pste.PhysicalPFN;

            // STEP 7: Translate based on indexing mode
            uint finalPFN = 0;

            switch (indexMode)
            {
                case PS_AZI:  // Direct - no paging (single 2KB page)
                              // PST entry contains physical page number directly
                              // Segment-relative address must fit in one page (only offset used)
                    finalPFN = pfnum;

                    // For PS_AZI, both L1_index and L2_index must be 0 (only offset is valid)
                    if (L1_index != 0 || L2_index != 0)
                    {
                        // SetMmuFault FIRST - it is what puts the fault code and the PSN into the
                        // MMS status the page-fault MESSAGE carries. Every other fault path in this
                        // switch does it; these two boundary branches did not, and the omission was
                        // invisible until a real swapper read the message.
                        //
                        // MEASURED 2026-08-24 on the real-SINTRAN path (CPU-STAT, run 10). Two
                        // faults occurred. The first was well-formed and SINTRAN serviced it:
                        //   TRAP 46B addr=0x08000004 mms=0x8000004D psn=11   <- SetMmuFault ran
                        // and PST[11] appeared (0x0FF9). Execution then advanced to offset 0x453A -
                        // beyond a single 2 KB direct page - and took THIS branch:
                        //   TRAP 46B addr=0x0800453A mms=0x0000  psn=0       <- SetMmuFault skipped
                        // The real swapper, running on this CPU, rejected that message and printed
                        //   ND-500(0) error:      Illegal physical segment
                        // = ND-05.017.01 Appendix A, Error Codes from Swapper, 22B PAGE_FAULT,
                        // "Illegal physical segment number in a page fault". psn=0 is exactly the
                        // illegal number it means. So the swapper was right and the message was ours.
                        //
                        // MM_INDEXERR (0x3, "index error") is the code this file already uses for
                        // the sibling condition "PSN out of range" - an address indexing past what
                        // the segment's indexing mode allows is the same class of error. The PSN is
                        // now the real one, so the swapper can name the segment it is being asked
                        // about instead of segment zero.
                        SetMmuFault(MM_INDEXERR | (isInstruction ? MM_INST : 0u), isWrite, psn);
                        Logger.Log($"ND-500: MMU: Address beyond direct segment boundary (L1={L1_index}, L2={L2_index})", Logger.LogLevel.Warning);
                        TriggerPageFault(virtualAddress, $"PS_AZI direct segment but L1={L1_index} L2={L2_index} nonzero (segment {segment}, cap=0x{capability:X4}, psn={psn}, isInstruction={isInstruction})");
                        return 0;
                    }
                    break;

                case PS_ASI:  // Single-level paging (up to 512 pages = 1MB)
                {
                    // PST entry points to a single page table with up to 512 entries
                    // L2_index (9 bits) selects the page within the segment
                    // L1_index must be 0 (only single level)
                    if (L1_index != 0)
                    {
                        // Same omission as the PS_AZI boundary branch above, same fix, same reason -
                        // see that comment for the measurement. This one has NOT been observed live
                        // (the CPU-STAT run hit the direct-segment case, not this one), but the two
                        // branches are the same condition at a different indexing level and there is
                        // no argument for one carrying a PSN and the other not.
                        SetMmuFault(MM_INDEXERR | (isInstruction ? MM_INST : 0u), isWrite, psn);
                        Logger.Log($"ND-500: MMU: Address beyond single-index segment boundary (L1={L1_index})", Logger.LogLevel.Warning);
                        TriggerPageFault(virtualAddress, $"PS_ASI single-index segment but L1={L1_index} nonzero (segment {segment}, cap=0x{capability:X4}, psn={psn}, isInstruction={isInstruction})");
                        return 0;
                    }

                    // Get PTE from page table using L2_index
                    uint pageTableAddress = pfnum << PGSHIFT;
                    PageTableEntry pte = ReadPageTableEntry(pageTableAddress + (uint)(L2_index * PageTableEntryStride));

                    // NOTE: demand-zero for a genuinely-fresh PS_ASI page is NO LONGER done eagerly
                    // here. An eager demand-zero (even gated on isWrite+DC_WRP) cannot tell a fresh
                    // output page from a writable FILE-BACKED page being loaded, and zero-filled the
                    // latter during the domain LOAD (measured seg1/psn12 x4, corrupting the convert ->
                    // "NO SUCH COMMAND OR DOMAIN"). A later coupling-fallback demand-zero was removed too
                    // (2026-09-18): the fresh-output-page fault is served by real SINTRAN's LALLOPAGE once
                    // the page-fault message carries the WRITE bit (Nd500MicrocodeServicer, classic 46B).
                    // This lane never plants a page SINTRAN owns.
                    // EMULATION-LANE process working-page grow (compiled out on the real-SINTRAN
                    // lane). On the SintranEmulation lane the loader made all file content resident
                    // up front and there is no swapper, so a not-present DATA page here is the loaded
                    // program touching its own zeroed working area past the loaded content - grow it
                    // exactly as real SINTRAN grows a process's working pages. See
                    // TryGrowEmulationDataPage. Instruction fetches are excluded (a missing code page
                    // is a control-flow error, not a working-page touch).
                    // A look from the debugger grows nothing: the program has not touched the page.
                    if (!pte.IsValid && !isInstruction && !_suppressMmuFaults)
                    {
                        uint asiPteAddr = pageTableAddress + (uint)(L2_index * PageTableEntryStride);
                        if (TryGrowEmulationDataPage(asiPteAddr))
                            pte = ReadPageTableEntry(asiPteAddr);
                    }

                    if (!pte.IsValid)
                    {
                        Logger.Log($"ND-500: MMU: Page not present (ASI, L2={L2_index})", Logger.LogLevel.Warning);
                        SetMmuFault(MM_PFZ2 | (isInstruction ? MM_INST : 0u), isWrite, psn);
                        // PAGE-IN COUPLING (env-gated at the servicer, RETROCORE_ND500_PAGEIN_COUPLE):
                        // record THIS fault's PTE physical address so the bridge can gate the parked
                        // process's resume on the PTE actually becoming present. The guest ND-500
                        // swapper (PS=3) populates a faulted segment's PTEs in a LATE BATCH, well
                        // after the faulter (e.g. CONVERT, PS=10) is resumed and re-executes; without
                        // the gate the faulter re-faults before the populate lands, churns SINTRAN,
                        // and SINTRAN gives up with NO SUCH PAGE. The address is PHYSICAL so the
                        // presence re-check is context-free (no need to load the waiter's PS).
                        // MUST be set AFTER SetMmuFault: SetMmuFault clears the latch on every fault,
                        // so ONLY this PS_ASI-not-present fault leaves a PTE for the servicer to gate
                        // on. A PST-entry-zero / PS_ADI / protection fault clears it and registers no
                        // wait, which fixes the stale-latch deadlock on the CONVERT output segment.
                        LastPageFaultPteAddress = pageTableAddress + (uint)(L2_index * PageTableEntryStride);
                        TriggerPageFault(virtualAddress, $"PS_ASI PTE not present: L2={L2_index} PTE@0x{(pageTableAddress + (uint)(L2_index * PageTableEntryStride)):X8} PFN=0 (segment {segment}, cap=0x{capability:X4}, psn={psn}, pageTable@0x{pageTableAddress:X8}, isInstruction={isInstruction})");
                        return 0;
                    }

                    if (isWrite && pte.IsReadOnly)
                    {
                        Logger.Log($"ND-500: MMU: Write to read-only page", Logger.LogLevel.Warning);
                        // PVWVIOL - a write-protected PAGE, the recoverable case.
                        SetMmuFault(MM_PVWVIOL, isWrite: true, psn);
                        TriggerProtectionViolation(virtualAddress, isWrite, $"write to read-only PAGE (ASI, L2={L2_index}, PTE protection=PG_R)");
                        return 0;
                    }

                    finalPFN = pte.PhysicalPFN;
                    break;
                }

                case PS_ADI:  // Two-level paging (up to 128*512 = 65536 pages = 128MB)
                {
                    // PST entry points to L1 page table (128 entries)
                    // L1_index (7 bits) selects L2 page table
                    // L2_index (9 bits) selects page within L2 table

                    // Get L1 PTE
                    uint L1_tableAddress = pfnum << PGSHIFT;
                    PageTableEntry L1_pte = ReadPageTableEntry(L1_tableAddress + (uint)(L1_index * PageTableEntryStride));

                    if (!L1_pte.IsValid)
                    {
                        // A DEMAND-GROWN segment (MON 412B FSCNT) allocates the missing page here
                        // and lets the access retry, which is how a connected output file grows as
                        // the program writes past its current extent. Only segments registered as
                        // growable do this; everything else still faults.
                        if (GrowSegmentOnFault(virtualAddress, (byte)regs.CED))
                        {
                            L1_pte = ReadPageTableEntry(L1_tableAddress + (uint)(L1_index * PageTableEntryStride));
                        }
                    }

                    if (!L1_pte.IsValid)
                    {
                        // REPORT THE ADDRESS THIS DECISION WAS MADE FROM, not just the verdict.
                        // The old message named L1={index} and the segment, which is enough to say
                        // WHAT failed and not enough to say WHERE to look - so anyone watching for
                        // the missing write had to re-derive the table address from a PST entry by
                        // hand, and a watcher aimed by hand at the wrong window reports true and
                        // irrelevant things forever (measured 2026-08-28: PSTWATCH covered
                        // 0x00455000..0x00455100 while this walk was reading a completely different
                        // table, so it could never have contradicted the conclusion it was being
                        // used to support).
                        //
                        // pfnum comes from the PST entry for this psn, so L1_tableAddress is
                        // derived by the walk itself and cannot drift from what the walk read.
                        uint l1EntryAddr = L1_tableAddress + (uint)(L1_index * PageTableEntryStride);
                        ArmL1TableWatchIfRequested(L1_tableAddress, l1EntryAddr);
                        Logger.Log($"ND-500: MMU: L1 page table not present (ADI, L1={L1_index})", Logger.LogLevel.Warning);
                        SetMmuFault(MM_PFZ1 | (isInstruction ? MM_INST : 0u), isWrite, psn);
                        TriggerPageFault(virtualAddress, $"PS_ADI L1 PTE not present: L1={L1_index} (segment {segment}, cap=0x{capability:X4}, psn={psn}, isInstruction={isInstruction})"
                            + $" | L1TABLE=0x{L1_tableAddress:X8} pfnum=0x{pfnum:X} entry@0x{l1EntryAddr:X8} stride={PageTableEntryStride} readPFN=0x{L1_pte.PhysicalPFN:X} prot={L1_pte.Protection}");
                        // NOTE WHAT "not present" MEANS HERE: PageTableEntry.IsValid is simply
                        // PhysicalPFN != 0, so this branch fires when the entry read back as ZERO.
                        // A never-written entry and an entry legitimately holding zero are the same
                        // observation to this code - the recurring "a failed read and a real value
                        // are indistinguishable" trap - which is why entry@ is printed: it names
                        // the one address whose write history separates them.
                        return 0;
                    }

                    // Get L2 PTE
                    uint L2_tableAddress = L1_pte.PhysicalPFN << PGSHIFT;
                    PageTableEntry L2_pte = ReadPageTableEntry(L2_tableAddress + (uint)(L2_index * PageTableEntryStride));

                    if (!L2_pte.IsValid)
                    {
                        // Same demand-grow as the L1 case above: the L2 table exists but this page
                        // has never been touched, so allocate it and retry.
                        if (GrowSegmentOnFault(virtualAddress, (byte)regs.CED))
                        {
                            L2_pte = ReadPageTableEntry(L2_tableAddress + (uint)(L2_index * PageTableEntryStride));
                        }
                    }

                    if (!L2_pte.IsValid)
                    {
                        Logger.Log($"ND-500: MMU: L2 page not present (ADI, L1={L1_index}, L2={L2_index})", Logger.LogLevel.Warning);
                        SetMmuFault(MM_PFZ2 | (isInstruction ? MM_INST : 0u), isWrite, psn);
                        // Print the L2 table address, the entry address and the entry BEFORE this
                        // one. Added 2026-09-18 for LINKER-B01 (T1.8): a read at 0x08602800
                        // (segment 1, psn 14, L1=3 L2=5) faulted 11 times, and each time the
                        // swapper resumed at once without paging anything in, as if it believed the
                        // page was there. The page before it (L2=4) had just been allocated by a
                        // write fault. Printing both entries shows whether the swapper wrote page 5
                        // somewhere this walk does not read, or never wrote it at all.
                        uint l2EntryAddr = L2_tableAddress + (uint)(L2_index * PageTableEntryStride);
                        string prevEntry = "";
                        if (L2_index > 0)
                        {
                            PageTableEntry prev = ReadPageTableEntry(l2EntryAddr - (uint)PageTableEntryStride);
                            prevEntry = $" prev(L2={L2_index - 1}) PFN=0x{prev.PhysicalPFN:X} prot={prev.Protection}";
                        }
                        TriggerPageFault(virtualAddress, $"PS_ADI L2 PTE not present: L1={L1_index} L2={L2_index} (segment {segment}, cap=0x{capability:X4}, psn={psn}, isInstruction={isInstruction})"
                            + $" | L1TABLE=0x{L1_tableAddress:X8} L1PFN=0x{L1_pte.PhysicalPFN:X} L2TABLE=0x{L2_tableAddress:X8} entry@0x{l2EntryAddr:X8} stride={PageTableEntryStride} readPFN=0x{L2_pte.PhysicalPFN:X} prot={L2_pte.Protection}{prevEntry}");
                        return 0;
                    }

                    if (isWrite && L2_pte.IsReadOnly)
                    {
                        Logger.Log($"ND-500: MMU: Write to read-only page", Logger.LogLevel.Warning);
                        // PVWVIOL - a write-protected PAGE, the recoverable case.
                        SetMmuFault(MM_PVWVIOL, isWrite: true, psn);
                        TriggerProtectionViolation(virtualAddress, isWrite, $"write to read-only PAGE (ADI, L1={L1_index} L2={L2_index}, PTE protection=PG_R)");
                        return 0;
                    }

                    finalPFN = L2_pte.PhysicalPFN;
                    break;
                }

                default:
                    Logger.Log($"ND-500: MMU: Invalid PSTE index mode {indexMode}", Logger.LogLevel.Warning);
                    TriggerPageFault(virtualAddress);
                    return 0;
            }

            // STEP 8: Set hardware page tracking bits
            // Hardware automatically sets PGU (Page Global Used) on any page access
            SetPGUBit(finalPFN);

            // Hardware automatically sets WIP (Write In Page) on any page write
            if (isWrite)
            {
                SetWIPBit(finalPFN);
            }

            // STEP 9: Construct physical address
            uint physicalAddress = (finalPFN << PGSHIFT) | (uint)offset;

            return physicalAddress;
        }

        /// <summary>
        /// Read a Page Table Entry from physical memory
        /// PTE is 4 bytes: [31:2]=PFN, [1]=unused, [0]=protection
        /// </summary>
        /// <summary>Bytes per index/page-table entry: 2 on the ND500,
        /// 4 on the ND-5000. See <see cref="Nd500HalfwordTables"/>.</summary>
        private int PageTableEntryStride => Nd500HalfwordTables ? 2 : 4;

        private PageTableEntry ReadPageTableEntry(uint physicalAddress)
        {
            // Read 4 bytes from physical memory. MUST go through ReadPhysical32, not
            // SystemBus.ReadMemory32: page tables live in ND-500 physical memory, which on a
            // machine with multiport memory is the MPM window, and only ReadPhysical32 routes
            // there (RouteToMpm). Reading straight off the SystemBus fetched ND-100 memory at
            // the same numeric address instead, so every PTE came back as 0 = "page not
            // present". The sibling PST reader (ReadPstEntry) always used ReadPhysical32; this
            // one did not, and the two must agree or a walk half-resolves.
            // MEASURED 2026-07-27: with SINTRAN III L over the octobus, the swapper's page
            // table sits at physical 0x00073800, which RouteToMpm sends to the MPM.
            // ND500: halfword entries (see Nd500HalfwordTables).
            // Bit 15 write-protect, bit 14 must be zero, bits 13-0 the page -
            // the 16-bit analogue of the 32-bit layout described below.
            if (Nd500HalfwordTables)
            {
                uint half = ReadPhysical16(physicalAddress);
                byte halfProtection = (byte)((half & 0x8000u) != 0 ? PG_R : PG_W);
                return new PageTableEntry(halfProtection, half & 0x3FFFu);
            }

            uint pteValue = ReadPhysical32(physicalAddress);

            // PTE / index-entry layout:
            //   bit 31    = write protection (1 = read-only)
            //   bit 30    = must be zero
            //   bits 29-0 = physical page frame number
            // The page number is in the LOW bits and is NOT shifted. Evidence:
            //  - ND-05.020.01 chapter 11, nanostate 6 CAPIT lists as a trap cause
            //    "Index error. Bit 31 and bit 30 must be 0", which only makes sense if the
            //    page number occupies bits 29-0 and the top two bits are flags.
            //  - It matches the PST entry format (ND-05.009.4 section 4.3): bits 30-31 the
            //    mode/flags, bits 0-29 the page number. Same shape, as expected.
            //  - MEASURED 2026-07-27 on SINTRAN III L: the swapper's index page at physical
            //    0x00073800 reads 0x000000E9 0x000000EA 0x000000EB 0x000000EC ... -
            //    consecutive page numbers with bits 31/30 clear.
            // This previously decoded as "protection = bit 0, pfn = bits 31-2", which divided
            // every page number by four: page 0xE9 resolved to 0x3A, an unrelated (and empty)
            // page. That is why a correctly mapped page read back as zeros and the swapper
            // decoded opcode 0x0000. Bit 0 is part of the page number, so protection was
            // misread too.
            byte protection = (byte)((pteValue & PTE_READONLY) != 0 ? PG_R : PG_W);
            uint pfn = pteValue & 0x3FFFFFFF;

            return new PageTableEntry(protection, pfn);
        }

        /// <summary>
        /// PAGE-IN COUPLING (RETROCORE_ND500_PAGEIN_COUPLE): the physical address of the PTE that
        /// most recently raised a PS_ASI page-not-present fault. The servicer bridge reads this at
        /// trap-sink time to register a wait for the parked faulter, and re-checks presence via
        /// <see cref="IsPtePresent"/>. Set at the PS_ASI fault site in TranslateThroughPst.
        /// </summary>
        public uint LastPageFaultPteAddress { get; private set; }

        /// <summary>
        /// PAGE-IN COUPLING: true when the PTE at <paramref name="pteAddr"/> is present (PFN != 0).
        /// This is a PHYSICAL read, so it does not depend on the currently-loaded process's context
        /// - the bridge uses it to decide whether a parked faulter's page has been populated (by the
        /// guest swapper's late batch) and can therefore be resumed.
        /// </summary>
        public bool IsPtePresent(uint pteAddr) => ReadPageTableEntry(pteAddr).IsValid;

        /// <summary>
        /// Write a Page Table Entry to physical memory
        /// </summary>
        private void WritePageTableEntry(uint physicalAddress, PageTableEntry pte)
        {
            // Inverse of ReadPageTableEntry - see the layout note there.
            uint pteValue = (pte.PhysicalPFN & 0x3FFFFFFF)
                          | (pte.Protection == PG_R ? PTE_READONLY : 0u);

            // Symmetric with ReadPageTableEntry above - both must use the same physical path,
            // or a table written here reads back as absent.
            WritePhysical32(physicalAddress, pteValue);
        }

        // ═══════════════════════════════════════════════════════
        // CACHE CONTROL
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// DCTSB - Data Cache TSB Clear
        /// Clear data cache Translation Storage Buffer
        /// Must be called after modifying PTEs, PST, or PCB capabilities
        /// </summary>
        public void ClearDataCacheTSB()
        {
            // In a full implementation, this would clear TLB entries
            // For now, it's a no-op since we don't cache translations
            Logger.Log("ND-500: DCTSB - Data cache TSB cleared", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// PCTSB - Program Cache TSB Clear
        /// Clear program (instruction) cache Translation Storage Buffer
        /// Must be called after modifying code
        /// </summary>
        public void ClearProgramCacheTSB()
        {
            // In a full implementation, this would clear instruction TLB
            Logger.Log("ND-500: PCTSB - Program cache TSB cleared", Logger.LogLevel.Machine);
        }

        // ═══════════════════════════════════════════════════════
        // TRAP HANDLING - Integration with CpuND500.Trap.cs
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Trigger protection violation trap
        /// Calls existing trap system in CpuND500.Trap.cs
        /// </summary>
        /// <summary>
        /// Reason string for the most recent protection violation, including the exact MMU check
        /// that rejected the access. Diagnostic only - the MMU has several distinct reasons to
        /// raise the same trap, and "PROTECT VIOLATION" alone cannot tell them apart.
        /// </summary>
        public string LastProtectionViolation = null;

        /// <summary>
        /// While true, an MMU refusal is RECORDED but not raised: no trap, no exception.
        /// </summary>
        /// <remarks>
        /// For inspection only. A diagnostic that reads guest memory must never trap the run
        /// it is describing - a fault would both corrupt that run and, because fatal traps
        /// throw, abort the caller. Translation still returns 0 on failure, so an inspecting
        /// caller can tell success from refusal, and LastPageFault/LastProtectionViolation
        /// still say why.
        ///
        /// PER THREAD, NOT PER CPU (2026-09-19). This was one instance field. The ND-500 runs on
        /// its own host thread, and the inspecting callers (trap reports, RESTART-line dumps) run
        /// on the ND-100 thread. While an inspection was in flight there, a REAL page fault taken
        /// by the CPU thread saw the flag set, was "recorded, not raised", and FetchVirtualMemory
        /// then raised its information-free PGF (mms=0, psn=0). SINTRAN decodes that as physical
        /// segment 0, answers "Illegal physical segment", stops the swapper, and every domain
        /// after it fails the same way until reboot. Measured: two identical LED-NEW harness
        /// runs, one reached "LED:", one died at its first CALL with exactly that record.
        /// A thread-static flag suppresses only the thread that asked for the inspection.
        /// <see cref="FaultsDuringForeignInspection"/> counts the case that used to be swallowed.
        /// </remarks>
        private bool _suppressMmuFaults
        {
            get => t_suppressMmuFaults;
            set => t_suppressMmuFaults = value;
        }

        [ThreadStatic]
        private static bool t_suppressMmuFaults;

        /// <summary>Inspections currently in flight on ANY thread, for the counter below.</summary>
        private int _inspectionsInFlight;

        /// <summary>
        /// How many MMU faults this CPU raised while ANOTHER thread had an inspection in flight.
        /// Before 2026-09-19 each of these was swallowed by the shared suppress flag. Diagnostic
        /// only; a non-zero value in a run is the proof that the cross-thread case is real.
        /// </summary>
        public int FaultsDuringForeignInspection;

        private void TriggerProtectionViolation(uint address, bool isWrite, string? reason = null)
        {
            string description = isWrite
                ? $"MMU write protection violation at 0x{address:X8}"
                : $"MMU read protection violation at 0x{address:X8}";
            // Report against the TRAPPING P (the instruction that made the access), not
            // regs.PC - which ExecuteDecodedInstruction has already advanced to the NEXT
            // instruction. MEASURED 2026-07-27: the SINTRAN swapper's stop was reported at
            // 0x0800913B when the instruction responsible was the one at 0x08009137, four
            // bytes earlier, which sent the investigation to the wrong instruction entirely.
            // Labelled P1, not P: ND-05.017.01 ch.6 STEP 2 names the trapping P "P1" and reserves
            // "P" for the restart address, and this string used to print the trapping P under the
            // name P - which now that both registers exist would read as the wrong register.
            uint trappingP = _currentInstructionAddress;
            LastProtectionViolation =
                $"{description} P1=0x{trappingP:X8} <- failing instruction (P/regs.PC=0x{regs.PC:X8}) "
                + $"CED=0x{regs.CED:X8} CAD=0x{regs.CAD:X8} reason={reason ?? "(unspecified)"}"
                + $" | operand: {LastOperandAddressing ?? "(none recorded)"} [#{LastOperandSeq} for P=0x{LastOperandForInstruction:X8}{(LastOperandForInstruction == trappingP ? "" : " <== STALE: belongs to a DIFFERENT instruction than this trap, do not pair its numbers with the fault address")}]"
                // BOTH capability halves, for the process that is current RIGHT NOW, read through
                // the same walk the refusal was decided by. Standoff 275: this record reported a
                // DATA write refused with cap=0x000B, which is the value the PROGRAM capability of
                // that segment holds - so "did the walk read the wrong half?" has to be answerable
                // from the record itself. It was not: the only capability dump in the run fired at
                // the END, under whichever process was current then, which was not the faulting
                // one. DumpCapabilityTables already existed and already decodes WRITE/read-only;
                // it just was not attached to the one record that needed it.
                + $" | caps: {DumpCapabilityTables().Replace("\r", "").Replace("\n", " ")}";

            if (_suppressMmuFaults)
            {
                if (t_faultWalk && t_faultWalkKind == FaultWalkNone)
                    t_faultWalkKind = FaultWalkProtect;
                // Inspection: recorded, not raised. The latch is NOT cleared here any more
                // (2026-09-19): SetMmuFault no longer writes it for an inspection, so there is
                // nothing of ours to clear - and clearing it from this thread could wipe the
                // ND-500 thread's real fault before its RaiseTrap read it.
                return;
            }

            // Call existing trap handler (throws CPUException)
            TrapProtectViolation(trappingP, address, description);
        }

        /// <summary>
        /// Trigger page fault trap
        /// Calls existing trap system in CpuND500.Trap.cs
        /// </summary>
        /// <summary>
        /// Reason string for the most recent page fault, including the exact MMU walk step that
        /// failed. Diagnostic counterpart to <see cref="LastProtectionViolation"/>: five different
        /// walk failures raise the same "PAGE FAULT" trap.
        /// </summary>
        public string LastPageFault = null;

        /// <summary>
        /// Decode trail of the most recent RIOM (Read I/O processor Memory): the evaluated source,
        /// destination and count plus each operand's addressing mode and effective address.
        /// Diagnostic only - the live swapper's RIOM transferred to ND-500 address 0 and this is how
        /// we tell an operand-evaluation bug from a genuinely zero descriptor.
        /// </summary>
        public string LastRiomDecode = null;

        private void TriggerPageFault(uint address, string? reason = null)
        {
            string description = $"MMU page fault at 0x{address:X8}";
            // The TRAPPING P, not regs.PC - see the note in TriggerProtectionViolation.
            // P1 naming - see the note in TriggerProtectionViolation.
            uint trappingP = _currentInstructionAddress;
            LastPageFault =
                $"{description} P1=0x{trappingP:X8} <- failing instruction (P/regs.PC=0x{regs.PC:X8}) "
                + $"CED=0x{regs.CED:X8} CAD=0x{regs.CAD:X8} reason={reason ?? "(unspecified)"}"
                + $" | operand: {LastOperandAddressing ?? "(none recorded)"} [#{LastOperandSeq} for P=0x{LastOperandForInstruction:X8}{(LastOperandForInstruction == trappingP ? "" : " <== STALE: belongs to a DIFFERENT instruction than this trap, do not pair its numbers with the fault address")}]";

            if (_suppressMmuFaults)
            {
                if (t_faultWalk && t_faultWalkKind == FaultWalkNone)
                    t_faultWalkKind = FaultWalkPage;
                // Inspection: recorded, not raised. The latch is left alone, for the same
                // reason as in TriggerProtectionViolation.
                return;
            }

            // A real fault on this thread while another thread is inspecting: the case the old
            // shared flag swallowed. Counted, then raised normally.
            if (System.Threading.Volatile.Read(ref _inspectionsInFlight) > 0)
                System.Threading.Interlocked.Increment(ref FaultsDuringForeignInspection);

            // ONE INSTRUCTION MUST RAISE AT MOST ONE PAGE FAULT. [measured 2026-08-25]
            //
            // This engine's fault model does NOT unwind (CpuND500.Trap.cs:430): a non-fatal page
            // fault sets InstructionAborted, the aborted read returns 0, and EXECUTION RUNS ON to
            // the end of the handler method. Every later access in that same instruction therefore
            // re-entered translate, found the same unmapped entry, and raised ANOTHER page fault -
            // RaiseTrap's only early-out is _trapDispatchDepth > 0, which catches a fault DURING
            // dispatch, not a fault after an abort has already been recorded.
            //
            // MEASURED on LED-FORTRAN-A01, the instruction at 0x08000004:
            //     init $0x8001158,$0x1D0,$0x2EE0
            // raised SIXTEEN page faults, all with the same trapping P (P1=0x08000004), walking one
            // byte at a time through its operand structure at B=0x08001158 (1158..1163, then
            // 1168..116B) - one fault per byte of the descriptor. PST[12] read 0x0000 throughout, so
            // nothing was ever mapped and the walk was pure re-faulting, not partial progress.
            // The swapper was handed sixteen separate page-fault messages for ONE instruction before
            // it had any chance to map the page, and gave up with 0o2067.
            //
            // Real hardware stops the instruction at the FIRST fault - that is what makes the fault
            // retryable. Faults 2..N carry no information (same instruction, same missing page) and
            // actively harm, because each one is a message SINTRAN must answer.
            //
            // So: once this instruction is already aborted, RECORD the fault (LastPageFault above is
            // set before this point, so the diagnostic trail keeps every occurrence) but do not RAISE
            // it. The instruction is going to be restarted wholesale from P1.
            //
            // NOTE the sibling: TriggerProtectionViolation has the same shape and is deliberately NOT
            // changed here, to keep this measurable in isolation. If an aborted instruction is later
            // seen raising a storm of 44B protect violations, this is the pattern to copy.
            if (InstructionAborted)
            {
                MmuFaultWhere = 0;
                return;
            }

            // Call existing trap handler (throws CPUException)
            TrapPageFault(trappingP, address, description);
        }

        /// <summary>
        /// Get trap handler address from memory at THA (Trap Handler Area)
        /// Reference: ND-500 Reference Manual Chapter 6.4
        /// Reference: C implementation cpu.c lines 313-319
        ///
        /// THA points to a 64-word (256-byte) Start Address Vector in memory.
        /// Handler address = memory[THA + trapNumber * 4]
        /// If the address is 0, no handler is defined for that trap.
        /// </summary>
        /// <param name="domain">Domain number (0-255)</param>
        /// <param name="trapNumber">Trap number (bit position in Status Register, 0-63)</param>
        /// <returns>Handler address (0 = no handler defined)</returns>
        public uint GetTrapHandlerAddress(byte domain, int trapNumber)
        {
            // Validate parameters
            if (domain >= MAXDOM)
            {
                Logger.Log($"ND-500: GetTrapHandlerAddress: Invalid domain {domain}", Logger.LogLevel.Warning);
                return 0;
            }

            if (trapNumber < 0 || trapNumber >= 64)
            {
                Logger.Log($"ND-500: GetTrapHandlerAddress: Invalid trap number {trapNumber}", Logger.LogLevel.Warning);
                return 0;
            }

            // A ZERO THA IS "NO START ADDRESS VECTOR", NOT "A VECTOR AT ADDRESS 0".
            //
            // MEASURED 2026-08-28, and it is what crashed LINKAGE-LOAD-H02 under real SINTRAN
            // after the program had already printed its banner:
            //     DOUBLE FAULT: PV at PC=0xB001C78D addr=0x00000030 ... raised while fetching the
            //     THA vector for trap 12 (0o14). THA=0x00000000
            // Trap 12 is DZ, an IGNORABLE trap. 0 + 4*12 = 0x30, so the fetch read address 0x30 -
            // which is not a trap vector under any reading, it is the low end of memory.
            //
            // The non-ignorable path in CpuND500.Trap.cs already refuses this: its dispatch is
            // guarded by `regs.THA != 0`. The ignorable path (CheckPendingTraps ->
            // InvokeTrapHandler) has no such guard, and neither does the domain-propagation path.
            // Putting the check HERE fixes all three at once and keeps one rule in one place,
            // rather than three copies that can drift apart - which is how the two unguarded
            // paths came to differ from the guarded one.
            //
            // Returning 0 is not a new behaviour, it is the EXISTING contract: this method's own
            // summary says "If the address is 0, no handler is defined for that trap", and every
            // caller already handles that - the non-ignorable path falls through to the halt, and
            // the ignorable path clears the pending bit and carries on (cpu.c:321-329, "Just
            // return, don't crash!"). The machine also has a defined trap for the case, T_THM
            // (45B, "trap handler missing"), so a missing handler is an expected condition with a
            // name, not an excuse to read wherever THA happens to point.
            //
            // WHY THA CAN BE ZERO - CORRECTED 2026-08-28, and the first answer here was WRONG.
            //
            // This comment used to say we read THA from a slot the microcode never touches, so
            // SINTRAN had never written it. That came from a harness line asserting a ND-5000 fact
            // on every lane. Carving the classic store refuted it: THA is register AL#7, and the
            // context chain both saves it (010411) and restores it (010451), both at ctx+0x58 -
            // the same slot we read - and the vector fetch at 011623 computes DP := AL#7 + trapnum*4.
            //
            // So on the classic lane a zero THA is not a lost value. It means the process really
            // has no trap handler area, which is an ordinary state the machine names: T_THM, trap
            // 45B, "trap handler missing". Reporting "no handler" is the correct answer to it, not
            // a workaround for a loading bug.
            //
            // The ND-5000 is a different machine here, not a different offset: TRAP_EN1 reads the
            // handler table base out of the DIT at displacement 0x36, fresh at dispatch time
            // (raw-decoded, not cited - see TrapEn1_HandlerTableBase_RawDecodeDump), so there is no
            // THA register for a context load to restore at all. Whether our shared loader should
            // keep one on that lane is open, and is NOT what this guard is about.
            if (regs.THA == 0)
            {
                Logger.Log(
                    $"ND-500: GetTrapHandlerAddress: THA is 0, so domain {domain} has no trap "
                    + $"handler vector at all - reporting 'no handler' for trap {trapNumber} "
                    + "rather than reading low memory at 0x"
                    + $"{(uint)(trapNumber * 4):X8}.",
                    Logger.LogLevel.Warning);
                return 0;
            }

            // Calculate handler pointer: THA + trapNumber * 4
            // THA register points to Start Address Vector (64 words = 256 bytes)
            // Each entry is 4 bytes (32-bit address)
            // Reference: C implementation cpu.c line 314:
            //   uint32_t handlerPointer = cpu->THA + (trapNumber * 4);
            uint handlerPointer = regs.THA + (uint)(trapNumber * 4);

            // Read handler address from DATA space memory (big-endian)
            // Reference: C implementation cpu.c lines 316-317:
            //   uint32_t paddr_tha = nd500_mmu_translate(cpu, handlerPointer, 0, 0);
            //   uint32_t handlerAddr = nd500_bus_read32(cpu->machine, paddr_tha);
            uint handlerAddress = ReadVirtualMemory32(handlerPointer);

            Logger.Log($"ND-500: Trap {trapNumber} in domain {domain}: THA=0x{regs.THA:X8}, ptr=0x{handlerPointer:X8} -> handler at 0x{handlerAddress:X8}", Logger.LogLevel.Machine);

            return handlerAddress;
        }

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

        // ═══════════════════════════════════════════════════════
        // PHYLADR - VIRTUAL TO PHYSICAL ADDRESS TRANSLATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// phyladr - Translate virtual address to physical address
        /// Public wrapper around TranslateVirtualAddress for debugging and system use
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 1571-1586
        ///
        /// This function is used by:
        /// - Debugger for inspecting memory mappings
        /// - DMA controllers that need physical addresses
        /// - Kernel operations setting up page tables
        /// - System diagnostics and monitoring
        /// </summary>
        /// <param name="virtualAddress">32-bit virtual address</param>
        /// <returns>Corresponding physical address, or virtualAddress if MMU disabled</returns>
        public uint PhysicalAddress(uint virtualAddress)
        {
            // Use TranslateVirtualAddress with read access, not instruction fetch
            // This prevents protection violations during debug operations
            return TranslateVirtualAddress(virtualAddress, isWrite: false, isInstruction: false);
        }

        /// <summary>
        /// phyladr variant with explicit access type specification
        /// Allows caller to specify if this is for read, write, or instruction fetch
        /// </summary>
        /// <param name="virtualAddress">32-bit virtual address</param>
        /// <param name="isWrite">True if translating for write access</param>
        /// <param name="isInstruction">True if translating for instruction fetch</param>
        /// <returns>Corresponding physical address</returns>
        public uint PhysicalAddress(uint virtualAddress, bool isWrite, bool isInstruction)
        {
            return TranslateVirtualAddress(virtualAddress, isWrite, isInstruction);
        }

        // ═══════════════════════════════════════════════════════
        // PAGE TABLE BIT MANAGEMENT (PGU/WIP)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Get PGU (Page Global Used) bit for a physical page
        /// Reference: f:\instructions.md Chapter 16.20 (RPGU)
        /// </summary>
        /// <summary>
        /// How many times ND-500 code has READ or CLEARED a PGU/WIP bit through the
        /// RPGU/RWIP/ZPGU/ZWIP instructions.
        ///
        /// WHY THIS IS COUNTED. These bits live in emulator-local BitArrays, not in the
        /// WIP/PGU table in shared memory. That is self-consistent ONLY IF whoever needs them
        /// asks through these instructions. SINTRAN's swapper decides two things with them -
        /// which page to evict (PGU) and whether it must be written back first (WIP) - and on
        /// the NC-A06 lane it evicted a page the program was actively writing and never saved
        /// its contents, which is exactly what "every page looks unused and unmodified" would
        /// produce. If this counter stays ZERO across a run where the swapper is clearly
        /// making eviction decisions, then it is NOT reading our bits, and the bits are
        /// set-but-never-read.
        /// </summary>
        public long PguWipBitQueries;

        public bool GetPGUBit(uint pageNumber)
        {
            PguWipBitQueries++;
            if (pageNumber >= pguBits.Length)
                return false;
            return pguBits.Get((int)pageNumber);
        }

        /// <summary>
        /// Set PGU (Page Global Used) bit for a physical page
        /// Called automatically by hardware on page access
        /// </summary>
        public void SetPGUBit(uint pageNumber)
        {
            if (pageNumber < pguBits.Length)
                pguBits.Set((int)pageNumber, true);
        }

        /// <summary>
        /// Clear PGU bit for a physical page
        /// Reference: f:\instructions.md Chapter 16.21 (ZPGU)
        /// </summary>
        public void ClearPGUBit(uint pageNumber)
        {
            PguWipBitQueries++;
            if (pageNumber < pguBits.Length)
                pguBits.Set((int)pageNumber, false);
        }

        /// <summary>
        /// Clear all PGU bits
        /// Reference: f:\instructions.md Chapter 16.22 (CPGU)
        /// </summary>
        public void ClearAllPGUBits()
        {
            pguBits.SetAll(false);
        }

        /// <summary>
        /// Get WIP (Write In Page) bit for a physical page
        /// Reference: f:\instructions.md Chapter 16.17 (RWIP)
        /// </summary>
        public bool GetWIPBit(uint pageNumber)
        {
            PguWipBitQueries++;
            if (pageNumber >= wipBits.Length)
                return false;
            return wipBits.Get((int)pageNumber);
        }

        /// <summary>
        /// Set WIP (Write In Page) bit for a physical page
        /// Called automatically by hardware on page write
        /// </summary>
        public void SetWIPBit(uint pageNumber)
        {
            if (pageNumber < wipBits.Length)
                wipBits.Set((int)pageNumber, true);
        }

        /// <summary>
        /// Clear WIP bit for a physical page
        /// Reference: f:\instructions.md Chapter 16.18 (ZWIP)
        /// </summary>
        public void ClearWIPBit(uint pageNumber)
        {
            PguWipBitQueries++;
            if (pageNumber < wipBits.Length)
                wipBits.Set((int)pageNumber, false);
        }

        /// <summary>
        /// Clear all WIP bits
        /// Reference: f:\instructions.md Chapter 16.19 (CWIP)
        /// </summary>
        public void ClearAllWIPBits()
        {
            wipBits.SetAll(false);
        }

        // ── THE L1-TABLE WRITE WATCH (2026-08-28) ────────────────────────────
        // "The L1 entry is never filled" is an ASSUMPTION until something has
        // actually looked. Four different states produce the identical fault:
        // the entry is never written; it is written somewhere the walk does not
        // read; it is written and then invalidated; or it is written correctly
        // and this walk is reading a different table than the one being filled.
        // Only a record of the writes to that exact page separates them.
        //
        // THE INSTRUMENT AIMS ITSELF. The watch window is taken from the SAME
        // L1_tableAddress the failing walk just computed, so it cannot drift
        // from the subject. That is the fix for the failure this replaces:
        // PSTWATCH was aimed by hand at 0x00455000..0x00455100 while the walk
        // was reading a completely different table, so it reported true and
        // irrelevant things forever and could never have contradicted the
        // conclusion it was cited to support (measured 2026-08-28).
        //
        // READS ARE CAPTURED ON PURPOSE - they are the instrument's DENOMINATOR.
        // The walk itself reads the entry on every fault, so those reads MUST
        // appear in the dump. If they do not, the watch is not covering the cell
        // and any "no writes" reading of it is void. A watch that can only ever
        // report one number can be believed but never checked; this one carries
        // a second count that has to agree.
        //
        // The trace lives in the shared MPM RAM object (TracingRam), which BOTH
        // sides go through - ND-100/SINTRAN via ND100Memory.FindMemoryBank and
        // the ND-500 via Port B - so it is blind to neither writer. The CPU's
        // own MpmActivityTrace would have seen only the ND-500 side, i.e. not
        // the side SINTRAN fills page tables from.

        /// <summary>
        /// When true, the first PS_ADI L1 page-table fault opens a write/read watch
        /// over the L1 table page it derived. Off by default - one bool test per fault.
        /// </summary>
        public bool ArmL1FaultWatch { get; set; }

        /// <summary>
        /// What the L1-table watch actually covers, in its own words. Print this next to
        /// any conclusion drawn from the watch: an unarmed or mis-aimed watch reports
        /// silence that reads exactly like "nothing was written".
        /// </summary>
        public string L1FaultWatchReport { get; private set; } = "not armed";

        private bool _l1WatchArmed;

        private void ArmL1TableWatchIfRequested(uint l1TableAddress, uint l1EntryAddress)
        {
            if (!ArmL1FaultWatch || _l1WatchArmed) return;

            // The trace is owned by the RAM object, not by this CPU. A plain RAM means the
            // harness attached shared memory that carries no tracer - say so rather than
            // arming nothing and leaving the report claiming coverage.
            RetroCore.CPU.ND500.SharedMemory.TracingRam tracing = _mpmMemory as RetroCore.CPU.ND500.SharedMemory.TracingRam;
            if (tracing == null || tracing.Trace == null)
            {
                _l1WatchArmed = true;   // do not retry on every one of ~88 identical faults
                L1FaultWatchReport = "NOT ARMED - the attached MPM is not a TracingRam, so no "
                    + "write to the L1 table can be observed. Any 'never written' conclusion is VOID.";
                return;
            }

            // Whole PAGE, not just the one entry: "written at another index" and "not written
            // at all" are different answers and both matter. NBPG bytes from the table base.
            uint lo = _mpmStartAddress + l1TableAddress;
            // BIG ENOUGH TO HOLD THE WHOLE RUN. At 4096 the first measurement dropped 13940
            // of 18036 events - and because the walk's own reads flood the ring, what it
            // dropped was exactly the early part where a write would have been. A saturated
            // ring reports its oldest survivor as though it were the first event, so "no
            // write seen" meant nothing. 65536 covers the measured volume with room to spare.
            // DO NOT TAKE THE RING AWAY FROM AN EARLIER WATCH. This used to call
            // SetCapacity(65536) then Clear() then EnableWindow(), which destroyed whatever the
            // harness's PST watch had recorded in TWO separate ways - SetCapacity allocates a
            // fresh ring and zeroes the counter, and Clear() drops the rest. The reasoning was
            // sound (two subjects in one dump under one heading is how a transcript comes to say
            // something nobody measured) but the cost was worse: the PST watch then printed
            // NOTHING, and "no PST writes were seen" cannot be told apart from "the ring was
            // emptied under it".
            // MEASURED 2026-08-30: in a capture with both armed, [PSTWATCH] printed only its
            // ARMED line, and that silence was one step from being published as "SINTRAN never
            // fills PST entry 14".
            // Entries carry their addresses, so a second WINDOW keeps both subjects separable
            // without either losing its evidence.
            bool hadEarlierWindow = tracing.Trace.FilterHi != 0;
            // Grow only if we must: SetCapacity discards the ring, so calling it when the ring
            // is already big enough would reintroduce exactly the wipe this is removing.
            if (tracing.Trace.Capacity < 65536)
            {
                tracing.Trace.SetCapacity(65536);
            }
            tracing.Trace.CaptureReads = true;    // the denominator - see the note above
            tracing.Trace.CaptureWrites = true;
            if (hadEarlierWindow)
            {
                tracing.Trace.AddWindow(lo, (uint)NBPG);
            }
            else
            {
                tracing.Trace.EnableWindow(lo, (uint)NBPG);
            }
            _l1WatchArmed = true;

            L1FaultWatchReport =
                (hadEarlierWindow
                    ? "ADDED a second window to the shared MPM ring, keeping the earlier watch's "
                      + "window AND its recorded entries (both subjects are in the dump below; "
                      + "tell them apart by address). "
                    : "ARMED as the only window on the shared MPM ring. ")
                + $"ARMED on ND-100 phys 0x{lo:X8}..0x{(lo + (uint)NBPG):X8} "
                + $"(ND-500 phys 0x{l1TableAddress:X8}, {NBPG} bytes = the whole L1 table page); "
                + $"the faulting entry is ND-500 phys 0x{l1EntryAddress:X8} "
                + $"= ND-100 phys 0x{(_mpmStartAddress + l1EntryAddress):X8}. "
                + "Reads are captured too: the walk re-reads that entry on EVERY fault, so if no "
                + "read appears below the watch is not covering the cell and the dump proves nothing.";
        }

    }
}
