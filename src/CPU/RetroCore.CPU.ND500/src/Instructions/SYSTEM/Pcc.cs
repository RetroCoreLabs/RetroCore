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
        /// PCC - Program Cache Clear
        ///
        /// Format: PCC
        ///
        /// Assembly:
        ///   PCC (program cache clear)               Hex 0xFF14
        ///
        /// Operation: Clear program cache
        ///
        /// Description:
        ///   Data in the program cache are marked as invalid. If no cache is
        ///   present, the instruction has no effect. The manual gives PCC no
        ///   operand. The body below, which stores PC in an operand, does not
        ///   come from the manual and is never reached, because the table
        ///   registers PCC with 0 operands.
        ///
        /// Trap conditions: None
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual ND-05.009.4, Chapter 16.12
        /// </summary>
        void Pcc()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: PCC expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Get current program counter value
            uint currentPC = regs.PC;

            // Write PC value to destination operand (always W type)
            WriteOperandValue(fi.Operands[0], currentPC, DataType.W, 4);

            // DEBUG: Logger.Log($"ND-500: PCC instruction implemented at PC={regs.PC:X8} (PC value: 0x{currentPC:X8})", Logger.LogLevel.Machine);

            // No status bits affected for this instruction
        }
    }
}
