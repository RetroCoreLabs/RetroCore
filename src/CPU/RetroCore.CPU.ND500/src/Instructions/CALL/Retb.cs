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
        /// RETB - Return from block (Return from buddy-allocated subroutine)
        ///
        /// Format: RETB
        ///
        /// Assembly:
        ///   RETB (return block)                        Hex 0xFE1C
        ///
        /// Operation: Release heap-allocated local data area and return
        ///
        /// Description:
        ///   A routine entered through ENTB may release its local data area by returning
        ///   through the RETB instruction. The allocated heap block is returned to the
        ///   free list for reuse by other routines. The block is linked to the appropriate
        ///   free list according to the size of the element (determined by log size stored
        ///   in B.LOG).
        ///
        ///   Elements are not combined automatically; buddy merging may be done by the trap
        ///   handler for the stack overflow trap condition when memory becomes fragmented.
        ///
        ///   IMPORTANT: Routines entered through ENTB MUST return through RETB (not RET),
        ///   otherwise heap blocks will leak.
        ///
        /// Trap conditions: Addressing traps, Stack underflow (STU)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 3.3, Page 224
        /// </summary>
        void Retb()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: RETB expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Stack frame offsets (same as ENTS/ENTB)
            const uint OFFSET_PREVB = 0;
            const uint OFFSET_RETA = 4;
            const uint OFFSET_SP = 8;
            const uint OFFSET_AUX_LOG = 12;  // AUX/LOG location

            // STEP 1: Get current block address from B register
            uint blockAddr = regs.B;

            if (blockAddr == 0)
            {
                // DEBUG: Logger.Log($"ND-500: RETB with B=0 (stack underflow)", Logger.LogLevel.Machine);
                cpu.TrapStackUnderflow(regs.PC, "RETB with B register = 0");
                return;
            }

            // STEP 2: Read log size from B.LOG (offset 12)
            // CRITICAL: This is the log size (e.g., 6), NOT the block size (e.g., 64)
            uint logSize = ReadMemory(blockAddr + OFFSET_AUX_LOG, 4);

            // STEP 3: Read return information from stack frame
            uint prevB = ReadMemory(blockAddr + OFFSET_PREVB, 4);

            uint retAddr = ReadMemory(blockAddr + OFFSET_RETA, 4);

            // ABORT GUARD - after all three reads, before the zero test AND before the free.
            //
            // A fault does not unwind: CpuND500.Memory.cs:173 returns 0 for an aborted read and
            // execution runs to the end of the method (contract at CpuND500.Trap.cs:430). All
            // three values above are read out of the stack frame, which is exactly the memory that
            // pages out under this workload.
            //
            // Placement matters twice over here, and the second one is the damaging one:
            //   - prevB and retAddr both read back 0 -> the test below reclassifies a page fault
            //     as a stack underflow, so a guard placed after it would never fire.
            //   - logSize reads back 0 -> STEP 5 frees this block at buddy order 0 instead of its
            //     real order. That is not a lost register value, it is CORRUPTION OF THE FREE
            //     LISTS: FreeHeapBlock writes the block into the wrong FLOG chain and may merge it
            //     with a buddy that is not its buddy. The damage outlives the instruction, outlives
            //     the retry, and shows up later as an allocation returning an overlapping block -
            //     nowhere near the page fault that caused it. This is the same buddy heap whose
            //     allocator (GETB / AllocateHeapBlock) was fixed earlier in this session.
            // So the guard belongs before both, not merely before the register commits at STEP 6.
            if (cpu.InstructionAborted)
            {
                cpu.CountAbortGuard(AbortGuardSite.Retb);
                return;
            }

            // STEP 4: Validate PREVB and RETA (check for stack underflow)
            if (prevB == 0 && retAddr == 0)
            {
                // Both zero - check if we should trap or switch domains
                // DEBUG: Logger.Log($"ND-500: RETB with PREVB=0 and RETA=0 at PC=0x{regs.PC:X8}", Logger.LogLevel.Machine);

                // In a single-domain system, this is stack underflow
                // In multi-domain, would check CAD vs CED for domain switch
                cpu.TrapStackUnderflow(regs.PC, "RETB with PREVB and RETA both zero");
                return;
            }

            // STEP 5: Free block back to heap (using shared buddy system helper)
            if (!FreeHeapBlock(blockAddr, logSize))
            {
                // FreeHeapBlock failed - error already logged
                cpu.TrapInvalidOperation(regs.PC, $"RETB: failed to free block at 0x{blockAddr:X8}");
                return;
            }

            // STEP 6: Restore CPU registers
            regs.B = prevB;
            regs.P = retAddr;
            regs.L = retAddr;

            // STEP 7: Clear K flag (RETB clears, RETBK sets)
            regs.ST.K = false;

            // DEBUG: Logger.Log($"ND-500: RETB freed block at 0x{blockAddr:X8} (log size {logSize}), returned to 0x{retAddr:X8}, restored B=0x{prevB:X8}", Logger.LogLevel.Machine);

            // Data status bits are unaffected
        }
    }
}
