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
        /// RETD - Return from direct subroutine
        /// 
        /// Assembly:
        ///   RETD (return from direct subroutine) Hex 0x0082
        /// 
        /// Operation:
        ///   L → P
        /// 
        /// Description:
        ///   Return from a subroutine entered through ENTD.
        ///   ENTD subroutines have no stack frame - just the L register holds
        ///   the return address. This is the simplest form of subroutine.
        ///   
        ///   RETD simply loads P from L and execution continues at the caller.
        ///   No stack frame to restore, no arguments, no local variables.
        ///   
        ///   Use ENTD/RETD for:
        ///   - Leaf functions (don't call other functions)
        ///   - Functions with no local variables
        ///   - Functions with no parameters
        ///   - Fast, lightweight function calls
        /// 
        /// Trap conditions:
        ///   - Address trap fetch (ATF)
        ///   - Stack underflow (STU)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.11
        /// </summary>
        void Retd()
        {
            // RETD is the simplest return - just restore P from L
            // No stack frame to unwind, no arguments to clean up

            // DEBUG: Logger.Log($"ND-500: RETD from P=0x{regs.P:X8}, return to L=0x{regs.L:X8}", Logger.LogLevel.Machine);

            // L = 0 is a stack underflow, as a return address of 0 in a frame (002551B-002553B; ND-5000: 004416B).
            if (regs.L == 0)
            {
                if (HasDomainToReturnTo())
                {
                    cpu.PerformDomainReturn();
                    return;
                }
                if (StackUnderflowGoesToHandler("RETD"))
                {
                    return;
                }
            }

            // Jump to return address
            regs.P = regs.L;
            cpu.NoteJump();

            // That's it! ENTD/RETD is very lightweight
        }
    }
}
