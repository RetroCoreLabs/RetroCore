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
        /// PCTSB - Clear program translation speedup buffer
        ///
        /// Format: PCTSB
        ///
        /// Assembly:
        ///   PCTSB (clear prog translation speedup buffer) Hex 0xFF1C
        ///
        /// Operation: 0 -&gt; program translation speedup buffer
        ///
        /// Description:
        ///   Privileged instruction that clears the program translation speedup buffer.
        ///   The translation speedup buffer is used to cache address translations
        ///   for improved performance. This instruction invalidates all entries
        ///   in the program translation buffer, forcing subsequent address translations
        ///   to be performed from scratch.
        ///
        /// Trap conditions: Illegal instruction code (IIC)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.24
        /// </summary>
        void Pctsb()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: PCTSB expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check privileged mode - PCTSB is a privileged instruction
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "PCTSB requires privileged mode");
                return;
            }

            // EMULATOR NO-OP - Program translation speedup buffer clear not implemented in emulator
            // In hardware, this would clear the program translation speedup buffer to force
            // subsequent address translations to be performed from scratch
            // DEBUG: Logger.Log($"ND-500: PCTSB (Program Translation Speedup Buffer Clear) - EMULATOR NO-OP at PC={regs.PC:X8}", Logger.LogLevel.Machine);

            // No status bits affected for this instruction
        }
    }
}
