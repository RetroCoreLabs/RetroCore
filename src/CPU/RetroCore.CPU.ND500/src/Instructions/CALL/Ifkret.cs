//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// IF K RET - Conditional return if K flag set
        /// 
        /// Assembly:
        ///   IF K RET (conditional return) Hex 0x009D
        /// 
        /// Operation (ND-05.009.4 EN, "IF K RET", line 8158):
        ///   if K = 1 then
        ///     (K REMAINS SET - it is NOT cleared, unlike plain RET)
        ///     B.RETA → P → L
        ///     B.PREVB → B
        ///   endif
        /// 
        /// Description:
        ///   Conditional return from subroutine if K flag is set.
        ///   If K flag is clear, execution continues with next instruction.
        ///   
        ///   This is used for early return based on conditions:
        ///   - Error conditions
        ///   - Search not found
        ///   - Validation failures
        ///   - Short-circuit optimization
        ///   
        ///   When the return executes, K REMAINS SET (unlike RET, which clears
        ///   it) - this is how an error propagates up a chain of ifkret wrappers.
        ///   
        ///   Example:
        ///     SEARCH:
        ///       ENTS 100H
        ///       ; ... search for item ...
        ///       IF = GO FOUND    ; If found, continue
        ///       SETK             ; Not found - set K flag
        ///       IF K RET         ; Early return with K remaining SET (error)
        ///     FOUND:
        ///       ; ... process found item ...
        ///       RET              ; Normal return
        ///   
        ///   The caller can test the K flag:
        ///     CALL SEARCH, 1, KEY
        ///     IF K GO NOT_FOUND
        /// 
        /// Trap conditions:
        ///   - Address trap fetch (ATF)
        ///   - Stack underflow (STU)
        /// 
        /// Data status bits: Unaffected (K REMAINS SET on the return path)
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.11
        /// </summary>
        void Ifkret()
        {
            // Check K flag condition
            if (!regs.ST.K)
            {
                // K flag is clear - don't return, continue to next instruction
                // DEBUG: Logger.Log($"ND-500: IF K RET condition false (K=0), continuing at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // K flag is set - perform return WITH K REMAINING SET (this is RETK's
            // behaviour, NOT RET's).
            // DEBUG: Logger.Log($"ND-500: IF K RET condition true (K=1), returning at PC={regs.PC:X8}", Logger.LogLevel.Machine);

            // VALIDATED AGAINST THE MANUAL: ND-05.009.4 EN, "IF K RET" (line 8158):
            // "If the flag bit K is set when the IF K RET instruction is executed,
            //  a subroutine return is performed WITH THE FLAG BIT REMAINING SET."
            // That is the entire purpose of IFKRET: it propagates an error (K set
            // by a MON call or a failed op) up a chain of "MON ...; ifkret" wrapper
            // routines to the caller that finally checks it. The OLD code here
            // cleared K (regs.ST.K = false), which silently swallowed the error
            // after ONE level and broke multi-level error propagation. Mirrors
            // nd500x src/cpu/instructions/CALL/Ifkret.c. DO NOT clear K here.

            // Read PREVB and RETA from stack frame
            uint prevB = ReadMemory(regs.B + 0, 4);  // B.PREVB at offset 0
            uint retAddr = ReadMemory(regs.B + 4, 4); // B.RETA at offset 4

            // DEBUG: Logger.Log($"ND-500: IF K RET from B=0x{regs.B:X8}, PREVB=0x{prevB:X8}, RETA=0x{retAddr:X8}", Logger.LogLevel.Machine);

            // ABORT GUARD - a page fault reads as 0, which is a stack underflow below. Same guard as in Ret.cs.
            if (cpu.InstructionAborted)
                return;

            // The test for a domain boundary or a stack underflow, and the return itself.
            // From ND-500 Reference Manual Page 50:
            // "A return instruction with 0 in PREVB or RETA will only change domains
            //  if there is a domain to return to. If CAD is unequal to CED and non-zero,
            //  return is to the domain saved in the domain information table."
            ReturnThroughFrame(prevB, retAddr, "IF K RET");
        }
    }
}
