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
        /// IF >> GO - Conditional jump if greater (unsigned)
        ///
        /// Format: IF >> GO displacement
        ///
        /// Assembly:
        ///   IF >> GO:B (jump if greater magnitude byte)     Hex 0x00D4
        ///   IF >> GO:H (jump if greater magnitude halfword) Hex 0x00D5
        ///
        /// Operation:
        ///   if C = 1 and Z = 0 then (ND-500 convention: C=1 no borrow AND not equal means A > B)
        ///     P + displacement -> P
        ///   endif
        ///
        /// Description:
        ///   Conditional jump if the result was greater (unsigned comparison).
        ///   Tests carry (C=1 no borrow) and zero (Z=0 not equal) flags.
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void IfUnsignedGreaterGo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: IF>>GO expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check C = 1 and Z = 0 condition (no borrow AND not equal means A > B, ND-500 convention)
            if (regs.ST.C && !regs.ST.Z)
            {
                long displacement = (int)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);


                // Update program counter (relative to instruction START address)
                regs.P = (uint)((long)fi.StartAddress + displacement);
                cpu.NoteJump();
            }
        }
    }
}
