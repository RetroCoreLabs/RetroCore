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
        /// AssignToBaseReg (b=:) - Store local base register
        /// 
        /// Format: B =: &lt;operand/w/W&gt;
        /// 
        /// Assembly:
        ///   B =: (store local base register)  Hex 0xFC0A
        /// 
        /// Operation: B -&gt; &lt;operand&gt;
        /// 
        /// Description:
        ///   The contents of the local base register are stored in the &lt;operand&gt;.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits:
        ///   B register = 0 -&gt; Z
        ///   B register.signbit -&gt; S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.5
        /// </summary>
        void AssignToBaseReg()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: AssignToBaseReg expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read B register value
            ulong value = regs.B;

            // Write to destination operand
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);

            // Update status flags
            SetStatusZS(value, DataType.W);
        }
    }
}
