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
        /// LCNTXT - Load context block
        ///
        /// Format: LCNTXT &lt;mask/r/W&gt;, &lt;address/r/W&gt;, &lt;process number/r/W&gt;
        ///
        /// Assembly:
        ///   LCNTXT (load context)                    Hex 0xFFF8
        ///
        /// Operation: Load context block registers from specified address according to mask.
        ///
        /// Description:
        ///   Privileged instruction that loads context block registers from the specified
        ///   address according to the mask. The mask determines which registers are loaded.
        ///   This instruction is used for process context switching and system operations.
        ///   The process number parameter is used for addressing the context save area.
        ///
        /// Trap conditions: Illegal instruction code (IIC), Illegal operand value (IOV)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.27.4
        /// </summary>
        void Lcntxt()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: LCNTXT expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "LCNTXT requires privileged mode");
                return;
            }

            // Read operands
            uint mask = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint address = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);
            uint processNumber = (uint)ReadOperandValue(fi.Operands[2], DataType.W, 4);

            // Manual 16.27.4 and B30 LOADCT_13 @010777: a NONZERO address IS the context
            // block; only an address of zero means the save area at (process + 1) times
            // 400B plus an operating system base. The two were being added together.
            uint block = address != 0 ? address : (processNumber + 1) * 256u;
            LoadRegisterBlock(mask, block, true);
        }
    }
}
