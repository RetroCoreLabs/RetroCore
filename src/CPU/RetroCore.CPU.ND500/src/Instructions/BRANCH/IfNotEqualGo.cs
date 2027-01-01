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
        /// IF &gt;&lt; GO - Conditional jump if not equal
        ///
        /// Format: IF &gt;&lt; GO &lt;&lt;displacement&gt;&gt;
        /// Alternate: IF -Z GO &lt;&lt;displacement&gt;&gt;
        ///
        /// Assembly:
        ///   IF &gt;&lt; GO:B (jump if not equal byte)     Hex 0x00C6
        ///   IF &gt;&lt; GO:H (jump if not equal halfword) Hex 0x00C7
        ///
        /// Operation:
        ///   if Z = 0 then
        ///     P + &lt;&lt;displacement&gt;&gt; -&gt; P
        ///   endif
        ///
        /// Description:
        ///   Conditional jump if the zero flag is not set (result was non-zero).
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void IfNotEqualGo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: IF<>GO expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check NOT Z flag condition
            if (!regs.ST.Z)
            {
                // ReadOperandValue returns ulong with sign extension applied based on operand.DataSize.
                // For byte constant 0xC7, it returns 0x00000000FFFFFFC7 (byte sign-extended to word).
                // Cast to int first to preserve sign when widening to 64-bit.
                long displacement = (int)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

                // Update program counter (relative to instruction START address)
                regs.P = (uint)((long)fi.StartAddress + displacement);
                cpu.NoteJump();
            }
        }
    }
}
