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
        /// AssignBaseRegTo (b:=) - Load local base register
        /// 
        /// Format: B := &lt;source/r/W&gt;
        /// 
        /// Assembly:
        ///   B := (load base register)  Hex 0xFC08
        /// 
        /// Operation: &lt;source&gt; -&gt; B
        /// 
        /// Description:
        ///   The contents of &lt;source&gt; are loaded into the local base register.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits:
        ///   &lt;source&gt; = 0 -&gt; Z
        ///   &lt;source&gt;.signbit -&gt; S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.2
        /// </summary>
        void AssignBaseRegTo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: AssignBaseRegTo expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source operand (always word)
            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);

            // Load into B register
            regs.B = (uint)value;

            // Update status flags
            SetStatusZS(value, DataType.W);
        }
    }
}
