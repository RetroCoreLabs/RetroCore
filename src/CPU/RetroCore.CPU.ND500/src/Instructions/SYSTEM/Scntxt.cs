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
        /// SCNTXT - Save context block
        ///
        /// Format: SCNTXT &lt;mask/r/W&gt;, &lt;address/r/W&gt;
        ///
        /// Assembly:
        ///   SCNTXT (save context)                    Hex 0xFFF9
        ///
        /// Operation: Store context block registers in specified address according to 'mask'.
        ///
        /// Description:
        ///   Privileged instruction that stores context block registers to the specified
        ///   address according to the mask. The mask determines which registers are saved.
        ///   This instruction is used for process context switching and system operations.
        ///   When context save area is used, this is addressed by:
        ///   (process number+1)*400B + an operating system defined address.
        ///
        /// Trap conditions: Illegal instruction code (IIC), Illegal operand value (IOV)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.27.3
        /// </summary>
        void Scntxt()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: SCNTXT expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "SCNTXT requires privileged mode");
                return;
            }

            // Read operands
            uint mask = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint address = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);

            StoreRegisterBlock(mask, address, true);
        }
    }
}
