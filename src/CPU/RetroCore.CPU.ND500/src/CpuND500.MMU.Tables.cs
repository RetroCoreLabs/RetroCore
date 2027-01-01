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
    // What an entry in the segment and page tables and a process control block hold.
    public partial class CpuND500
    {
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

            // The status that ENTT keeps outside the trap frame; RETT takes the bits a handler may not change from it
            public uint KeptST1;
            public uint KeptST2;

            // Trap propagation context (Feature 2)
            // Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 2
            public DomainContext SavedContext;      // Complete saved context during propagation
            public byte HandlingDomain;             // Domain that is handling the trap
            public byte OriginalDomain;             // Original domain where trap occurred

            // Pending trap information (Feature 4)
            // Set by InvokeTrapHandler(), used by ENTT instruction
            // Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 4
            public int PendingTrapNumber;           // Trap number (bit position) waiting to be handled
            public ulong PendingTrapBit;            // Trap bit that triggered handler, 0 when its ENTT has run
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
    }
}
