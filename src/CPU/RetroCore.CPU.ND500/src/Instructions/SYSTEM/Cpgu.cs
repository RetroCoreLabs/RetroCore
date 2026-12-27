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
        /// CPGU - Clear Page Used table
        ///
        /// Format: CPGU
        ///
        /// Assembly:
        ///   CPGU (clear PGU table)                   Hex 0xFF1A
        ///
        /// Operation: 0 -&gt; entire PGU table
        ///
        /// Description:
        ///   Privileged instruction that clears the entire Page Used table.
        ///   The PGU table tracks which pages have been used in some instruction
        ///   since the last time the bit was cleared. This instruction is used
        ///   by the swapping routines to reset the PGU tracking state.
        ///
        /// Trap conditions: Illegal instruction code (IIC)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.22
        /// </summary>
        void Cpgu()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: CPGU expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check privileged mode - CPGU requires privileged access
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(fi.StartAddress, "CPGU requires privileged mode");
                return;
            }

            // Clear entire Page Used table
            // Reference: f:\instructions.md Chapter 16.22
            cpu.ClearAllPGUBits();

            // DEBUG: Logger.Log($"ND-500: CPGU cleared entire PGU table at PC={regs.PC:X8}", Logger.LogLevel.Machine);
        }
    }
}
