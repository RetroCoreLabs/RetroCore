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
        /// PMOF - Program memory management off
        ///
        /// Format: PMOF
        ///
        /// Assembly:
        ///   PMOF (program memory management off)        Hex 0xFF19
        ///
        /// Operation: turn off program memory management system; L -&gt; P
        ///
        /// Description:
        ///   Privileged instruction that turns off the program memory management system
        ///   and loads the logical address register L into the program counter P.
        ///   When program memory management is turned off, logical addresses are
        ///   treated as physical addresses, bypassing the program memory management unit.
        ///
        /// Trap conditions: Illegal instruction code (IIC)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.16
        /// </summary>
        void Pmof()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: PMOF expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check privileged mode - PMOF requires privileged access
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "PMOF requires privileged mode");
                return;
            }

            // Disable Program MMU for program memory management
            // Reference: f:\instructions.md Chapter 16.16
            // L -> P: Transfer L register to P register
            // Following instruction accesses will be interpreted directly as physical addresses
            // Data accesses remain unaffected (controlled by DMON/DMOF)
            regs.P = regs.L;
            cpu.DisableProgramMMU();

            // DEBUG: Logger.Log($"ND-500: PMOF disabled program memory management at PC={regs.PC:X8}, L->P (0x{regs.L:X8})", Logger.LogLevel.Machine);
        }
    }
}
