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
        /// CWIP - Clear Written In Page table
        ///
        /// Format: CWIP
        ///
        /// Assembly:
        ///   CWIP (clear WIP table)                   Hex 0xFF1B
        ///
        /// Operation: 0 -&gt; entire WIP table
        ///
        /// Description:
        ///   Privileged instruction that clears the entire Written In Page table.
        ///   The WIP table tracks which pages have been written to and must be
        ///   written back to disk before being replaced. This instruction is used
        ///   by the swapper routines to reset the WIP tracking state.
        ///
        /// Trap conditions: Illegal instruction code (IIC)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.19
        /// </summary>
        void Cwip()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: CWIP expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check privileged mode - CWIP requires privileged access
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "CWIP requires privileged mode");
                return;
            }

            // Clear entire Written In Page table
            // Reference: f:\instructions.md Chapter 16.19
            cpu.ClearAllWIPBits();

            // DEBUG: Logger.Log($"ND-500: CWIP cleared entire WIP table at PC={regs.PC:X8}", Logger.LogLevel.Machine);
        }
    }
}
