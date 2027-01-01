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
        /// IF &lt;&lt; GO - Conditional jump if less (unsigned)
        ///
        /// Format: IF &lt;&lt; GO displacement
        /// Alternate: IF -C GO displacement
        ///
        /// Assembly:
        ///   IF &lt;&lt; GO:B (jump if less magnitude byte)     Hex 0x00D8
        ///   IF &lt;&lt; GO:H (jump if less magnitude halfword) Hex 0x00D9
        ///
        /// Operation:
        ///   if C = 0 then (ND-500 convention: C=0 means borrow, A &lt; B)
        ///     P + displacement -&gt; P
        ///   endif
        ///
        /// Description:
        ///   Conditional jump if the carry flag is clear (borrow = less than unsigned).
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void IfUnsignedLessGo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: IF<<GO expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check C = 0 condition (borrow means A < B, ND-500 convention)
            if (!regs.ST.C)
            {
                long displacement = (int)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);


                // Update program counter (relative to instruction START address)
                regs.P = (uint)((long)fi.StartAddress + displacement);
                cpu.NoteJump();
            }
        }
    }
}
