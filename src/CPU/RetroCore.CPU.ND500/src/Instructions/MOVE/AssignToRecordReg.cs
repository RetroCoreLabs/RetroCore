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
        /// AssignToRecordReg (r=:) - Store record register
        /// 
        /// Format: R =: &lt;operand/w/W&gt;
        /// 
        /// Assembly:
        ///   R =: (store record register)  Hex 0xFC09
        /// 
        /// Operation: R -&gt; &lt;operand&gt;
        /// 
        /// Description:
        ///   The contents of the record register are stored in the &lt;operand&gt;.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits:
        ///   R register = 0 -&gt; Z
        ///   R register.signbit -&gt; S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.6
        /// </summary>
        void AssignToRecordReg()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: AssignToRecordReg expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read R register value
            ulong value = regs.R;

            // Write to destination operand
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);

            // Update status flags
            SetStatusZS(value, DataType.W);
        }
    }
}
