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
        /// IF &lt;&lt;= GO - Conditional jump if less or equal (unsigned)
        ///
        /// Format: IF &lt;&lt;= GO displacement
        ///
        /// Assembly:
        ///   IF &lt;&lt;= GO:B (jump if less or equal magnitude byte)     Hex 0x00DA
        ///   IF &lt;&lt;= GO:H (jump if less or equal magnitude halfword) Hex 0x00DB
        ///
        /// Operation:
        ///   if C = 0 or Z = 1 then (ND-500 convention: C=0 means borrow, A &lt; B; Z=1 means equal)
        ///     P + displacement -&gt; P
        ///   endif
        ///
        /// Description:
        ///   Conditional jump if carry is clear (borrow) or zero flag is set (equal).
        ///   ND-500: C=0 means borrow occurred (A &lt; B), C=1 means no borrow (A &gt;= B).
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void IfUnsignedLessEqualGo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: IF<<=GO expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check C = 0 or Z = 1 condition (borrow OR equal means A <= B, ND-500 convention)
            if (!regs.ST.C || regs.ST.Z)
            {
                long displacement = (int)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);


                // Update program counter (relative to instruction START address)
                regs.P = (uint)((long)fi.StartAddress + displacement);
                cpu.NoteJump();
            }
        }
    }
}
