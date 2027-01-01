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
        /// IF &gt;= GO - Conditional jump if greater or equal (signed)
        /// 
        /// Format: IF &gt;= GO &lt;&lt;displacement&gt;&gt;
        /// Alternate: IF -S GO &lt;&lt;displacement&gt;&gt;
        /// 
        /// Assembly:
        ///   IF &gt;= GO:B (jump if greater or equal byte)     Hex 0x00CC
        ///   IF &gt;= GO:H (jump if greater or equal halfword) Hex 0x00CD
        /// 
        /// Operation:
        ///   if S = 0 then
        ///     P + &lt;&lt;displacement&gt;&gt; -&gt; P
        ///   endif
        /// 
        /// Description:
        ///   Conditional jump if the sign flag is not set (result was non-negative).
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void IfGreaterEqualGo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: IF>=GO expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check S = 0 condition
            if (!regs.ST.S)
            {
                long displacement = (int)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);


                // Update program counter (relative to instruction START address)
                regs.P = (uint)((long)fi.StartAddress + displacement);
                cpu.NoteJump();
            }
        }
    }
}
