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
        /// DMOF - Data memory management off
        ///
        /// Format: DMOF
        ///
        /// Assembly:
        ///   DMOF (data memory management off)          Hex 0xFF18
        ///
        /// Operation: turn off data memory management system
        ///
        /// Description:
        ///   Privileged instruction that turns off the data memory management system.
        ///   When memory management is turned off, logical addresses are treated
        ///   as physical addresses, bypassing the memory management unit (MMU).
        ///   This instruction is used during system initialization or when direct
        ///   physical memory access is required.
        ///
        /// Trap conditions: Illegal instruction code (IIC)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.15
        /// </summary>
        void Dmof()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: DMOF expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check privileged mode - DMOF requires privileged access
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "DMOF requires privileged mode");
                return;
            }

            // Disable Data MMU for data memory management
            // Reference: f:\instructions.md Chapter 16.15
            // Following data accesses will be interpreted directly as physical addresses
            // Instruction fetches remain unaffected (controlled by PMON/PMOF)
            cpu.DisableDataMMU();

            // DEBUG: Logger.Log($"ND-500: DMOF disabled data memory management at PC={regs.PC:X8}", Logger.LogLevel.Machine);

            // No status bits affected for this instruction
        }
    }
}
