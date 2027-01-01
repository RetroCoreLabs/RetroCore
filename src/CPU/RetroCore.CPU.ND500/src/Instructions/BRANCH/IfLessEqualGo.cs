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
        /// IF &lt;= GO - Conditional jump if less or equal (signed)
        /// 
        /// Format: IF &lt;= GO &lt;&lt;displacement&gt;&gt;
        /// 
        /// Assembly:
        ///   IF &lt;= GO:B (jump if less or equal byte)     Hex 0x00CE
        ///   IF &lt;= GO:H (jump if less or equal halfword) Hex 0x00CF
        /// 
        /// Operation:
        ///   if S = 1 or Z = 1 then
        ///     P + &lt;&lt;displacement&gt;&gt; -&gt; P
        ///   endif
        /// 
        /// Description:
        ///   Conditional jump if the sign flag is set or zero flag is set 
        ///   (result was negative or zero).
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void IfLessEqualGo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: IF<=GO expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check S = 1 or Z = 1 condition
            if (regs.ST.S || regs.ST.Z)
            {
                long displacement = (int)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);


                // Update program counter (relative to instruction START address)
                regs.P = (uint)((long)fi.StartAddress + displacement);
                cpu.NoteJump();
            }
        }
    }
}
