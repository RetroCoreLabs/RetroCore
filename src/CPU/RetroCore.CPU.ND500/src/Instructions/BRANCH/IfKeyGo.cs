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
        /// IF -K GO - Conditional jump if K flag is NOT set
        ///
        /// Format: IF -K GO &lt;&lt;displacement&gt;&gt;
        ///
        /// Assembly:
        ///   IF -K GO:B (jump if K flag clear byte)     Hex 0x00D2
        ///   IF -K GO:H (jump if K flag clear halfword) Hex 0x00D3
        ///
        /// Operation:
        ///   if K = 0 then
        ///     P + &lt;&lt;displacement&gt;&gt; -&gt; P
        ///   endif
        ///
        /// Description:
        ///   Conditional jump if the K (key) flag is NOT set (K=0).
        ///   Typically used to skip error handling after successful MON calls.
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void IfKeyGo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: IF -K GO expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check K flag condition - IF -K GO branches when K is NOT set
            if (!regs.ST.K)
            {
                long displacement = (int)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);


                // Update program counter (relative to instruction START address)
                regs.P = (uint)((long)fi.StartAddress + displacement);
                cpu.NoteJump();
            }
        }
    }
}
