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
        /// DMON - Data memory management on
        ///
        /// Format: DMON
        ///
        /// Assembly:
        ///   DMON (data memory management on)           Hex 0xFF16
        ///
        /// Operation: turn on data memory management system
        ///
        /// Description:
        ///   Privileged instruction that turns on the data memory management system.
        ///   When memory management is turned on, logical addresses are translated
        ///   to physical addresses through the memory management unit (MMU).
        ///   This instruction is used during system initialization to enable
        ///   virtual memory and memory protection features.
        ///
        /// Trap conditions: Illegal instruction code (IIC)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.13
        /// </summary>
        void Dmon()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: DMON expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check privileged mode - DMON requires privileged access
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "DMON requires privileged mode");
                return;
            }

            // Enable Data MMU for data access translation
            // Reference: f:\instructions.md Chapter 16.13
            // Following data accesses will be mapped through the Data MMU
            // Instruction fetches remain unaffected (controlled by PMON/PMOF)
            cpu.EnableDataMMU();

            // DEBUG: Logger.Log($"ND-500: DMON enabled data memory management at PC={regs.PC:X8}", Logger.LogLevel.Machine);
        }
    }
}
