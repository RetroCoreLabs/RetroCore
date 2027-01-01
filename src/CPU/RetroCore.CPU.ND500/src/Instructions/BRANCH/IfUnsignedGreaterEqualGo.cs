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
        /// IF >>= GO - Conditional jump if greater or equal (unsigned)
        ///
        /// Format: IF >>= GO displacement
        /// Alternate: IF C GO displacement
        ///
        /// Assembly:
        ///   IF >>= GO:B (jump if greater or equal magnitude byte)     Hex 0x00D6
        ///   IF >>= GO:H (jump if greater or equal magnitude halfword) Hex 0x00D7
        ///
        /// Operation:
        ///   if C = 1 then (ND-500 convention: C=1 means no borrow, A >= B)
        ///     P + displacement -> P
        ///   endif
        ///
        /// Description:
        ///   Conditional jump if the carry flag is set (no borrow = greater or equal unsigned).
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void IfUnsignedGreaterEqualGo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: IF>>=GO expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check C = 1 condition (no borrow means A >= B, ND-500 convention)
            if (regs.ST.C)
            {
                long displacement = (int)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);


                // Update program counter (relative to instruction START address)
                regs.P = (uint)((long)fi.StartAddress + displacement);
                cpu.NoteJump();
            }
        }
    }
}
