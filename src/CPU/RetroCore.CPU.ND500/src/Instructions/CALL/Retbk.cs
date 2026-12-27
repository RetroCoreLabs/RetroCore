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
    public partial class Instructionset
    {
        /// <summary>
        /// RETBK - Return from block with K flag set
        ///
        /// Format: RETBK
        ///
        /// Assembly:
        ///   RETBK (return block with K flag set)       Hex 0xFE1D
        ///
        /// Operation: Release heap-allocated local data area and return with K flag set
        ///
        /// Description:
        ///   A routine entered through ENTB may release its local data area by returning
        ///   through the RETBK instruction. This is identical to RETB except that the K
        ///   flag in the status register is SET (K=1) instead of cleared.
        ///
        ///   The K flag is used for conditional branching (IF K RET, IF K GO) and loop
        ///   control. Setting it on return allows the calling routine to test whether
        ///   the subroutine completed successfully.
        ///
        ///   The allocated heap block is returned to the free list for reuse by other
        ///   routines. The block is linked to the appropriate free list according to
        ///   the size of the element (determined by log size stored in B.LOG).
        ///
        ///   Elements are not combined automatically; buddy merging may be done by the trap
        ///   handler for the stack overflow trap condition when memory becomes fragmented.
        ///
        ///   IMPORTANT: Routines entered through ENTB MUST return through RETB/RETBK (not RET/RETK),
        ///   otherwise heap blocks will leak.
        ///
        /// Trap conditions: Addressing traps, Stack underflow (STU)
        ///
        /// Data status bits: K flag set to 1, all others unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 3.3, Page 224
        /// </summary>
        void Retbk()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: RETBK expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Stack frame offsets (same as ENTS/ENTB/RETB)
            const uint OFFSET_PREVB = 0;
            const uint OFFSET_RETA = 4;
            const uint OFFSET_SP = 8;
            const uint OFFSET_AUX_LOG = 12;  // AUX/LOG location

            // Heap variable offsets from TOS
            const uint HEAP_MAXL = 0;
            const uint HEAP_FLOG_BASE = 12;  // FLOG array starts here

            // STEP 1: Get current block address from B register
            uint blockAddr = regs.B;

            if (blockAddr == 0)
            {
                // DEBUG: Logger.Log($"ND-500: RETBK with B=0 (stack underflow)", Logger.LogLevel.Machine);
                cpu.TrapStackUnderflow(regs.PC, "RETBK with B register = 0");
                return;
            }

            // STEP 2: Read log size from B.LOG (offset 12)
            // CRITICAL: This is the log size (e.g., 6), NOT the block size (e.g., 64)
            uint logSize = ReadMemory(blockAddr + OFFSET_AUX_LOG, 4);

            // STEP 3: Read return information from stack frame
            uint prevB = ReadMemory(blockAddr + OFFSET_PREVB, 4);
            uint retAddr = ReadMemory(blockAddr + OFFSET_RETA, 4);

            // ABORT GUARD - identical reasoning to Retb.cs, which see for the full note.
            // RETBK is RETB with the K flag set instead of cleared, and carries the same three
            // frame reads, the same zero-sentinel test and the same FreeHeapBlock call. A fault
            // does not unwind (CpuND500.Memory.cs:173 returns 0, CpuND500.Trap.cs:430 states the
            // contract), so an aborted logSize read would free this block at buddy order 0 and
            // corrupt the free lists long after the fault itself is forgotten. Guard before the
            // zero test and before the free, not merely before the register commits.
            if (cpu.InstructionAborted)
            {
                cpu.CountAbortGuard(AbortGuardSite.Retbk);
                return;
            }

            // STEP 4: Validate PREVB and RETA (check for stack underflow)
            if (prevB == 0 && retAddr == 0)
            {
                // Both zero - check if we should trap or switch domains
                // DEBUG: Logger.Log($"ND-500: RETBK with PREVB=0 and RETA=0 at PC=0x{regs.PC:X8}", Logger.LogLevel.Machine);

                // In a single-domain system, this is stack underflow
                // In multi-domain, would check CAD vs CED for domain switch
                cpu.TrapStackUnderflow(regs.PC, "RETBK with PREVB and RETA both zero");
                return;
            }

            // STEP 5: Free block back to heap (reuse FreeHeapBlock from Retb)
            FreeHeapBlock(blockAddr, logSize);

            // STEP 6: Restore CPU registers
            regs.B = prevB;
            regs.P = retAddr;
            regs.L = retAddr;

            // STEP 7: SET K flag (RETBK sets, RETB clears)
            regs.ST.K = true;

            // DEBUG: Logger.Log($"ND-500: RETBK freed block at 0x{blockAddr:X8} (log size {logSize}), returned to 0x{retAddr:X8}, restored B=0x{prevB:X8}, K=1", Logger.LogLevel.Machine);

            // Data status bits: K flag set, all others unaffected
        }
    }
}
