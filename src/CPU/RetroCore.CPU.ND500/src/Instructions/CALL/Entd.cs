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
        /// ENTD - Enter subroutine directly
        /// 
        /// Assembly:
        ///   ENTD (enter subroutine directly) Hex 0x009C
        /// 
        /// Operation:
        ///   return address → L
        /// 
        /// Description:
        ///   Enter a "direct" subroutine with minimal overhead.
        ///   No stack frame is created, no local variables, no arguments.
        ///   
        ///   The only operation is saving the return address in L.
        ///   If the subroutine needs to call other subroutines, it must
        ///   manually save and restore L.
        ///   
        ///   The CALL to ENTD MUST have zero arguments.
        ///   Non-zero argument count causes instruction sequence error trap.
        ///   
        ///   Use ENTD for:
        ///   - Leaf functions (don't call other functions)
        ///   - Functions with no local variables
        ///   - Functions with no parameters
        ///   - Maximum performance (no stack overhead)
        ///   
        ///   Example:
        ///     CALL SIMPLE_FUNC, 0    ; Must have 0 arguments
        ///     ...
        ///   SIMPLE_FUNC:
        ///     ENTD                   ; No stack frame
        ///     ; ... do work ...
        ///     RETD                   ; Return via L
        /// 
        /// Trap conditions:
        ///   - Address trap fetch (ATF)
        ///   - Instruction sequence error (ISE) if arg count != 0
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.10
        /// </summary>
        void Entd()
        {
            // ENTD is the simplest entry point - no stack frame at all
            // Just save the return address in L

            // Validate instruction sequence
            if (cpu.PendingCallReturnAddress == 0)
            {
                // DEBUG: Logger.Log($"ND-500: ENTD instruction sequence error - not preceded by CALL", Logger.LogLevel.Machine);
                cpu.TrapInstructionSequenceError(regs.PC, "ENTD must follow CALL");
                return;
            }

            // Validate that argument count is zero
            if (cpu.PendingCallArgCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: ENTD instruction sequence error - must have 0 arguments, got {cpu.PendingCallArgCount}", Logger.LogLevel.Machine);
                cpu.TrapInstructionSequenceError(regs.PC, "ENTD requires 0 arguments");
                return;
            }

            // Store return address in L register
            regs.L = cpu.PendingCallReturnAddress;

            // Clear pending call state
            cpu.PendingCallReturnAddress = 0;
            cpu.PendingCallArgCount = 0;

            // DEBUG: Logger.Log($"ND-500: ENTD saved return address L=0x{regs.L:X8}", Logger.LogLevel.Machine);

            // That's all! No stack frame, no arguments, minimal overhead
            // The subroutine must manually save L if it calls other functions
        }
    }
}
