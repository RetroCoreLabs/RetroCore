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
        /// IF = GO - Conditional jump if equal
        /// 
        /// Format: IF = GO &lt;&lt;displacement&gt;&gt;
        /// Alternate: IF Z GO &lt;&lt;displacement&gt;&gt;
        /// 
        /// Assembly:
        ///   IF = GO:B (jump if equal byte)     Hex 0x00C4
        ///   IF = GO:H (jump if equal halfword) Hex 0x00C5
        /// 
        /// Operation:
        ///   if Z = 1 then
        ///     P + &lt;&lt;displacement&gt;&gt; -&gt; P
        ///   endif
        /// 
        /// Description:
        ///   A conditional jump causes transfer of control if and only if a 
        ///   specified condition is true. The condition is specified in terms 
        ///   of the status bits set by instructions operating on data values. 
        ///   If the condition indicated by the instruction is true, the 
        ///   sign-extended byte or halfword &lt;&lt;displacement&gt;&gt; is added to 
        ///   the program counter.
        ///   
        ///   This instruction jumps if Z (zero) flag is set.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void IfEqualGo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: IF=GO expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check Z flag condition
            if (regs.ST.Z)
            {
                // Read displacement (signed)
                long displacement = (int)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

                // Sign extend if needed

                // Update program counter (relative to instruction START address)
                regs.P = (uint)((long)fi.StartAddress + displacement);
                cpu.NoteJump();
            }
            // else: fall through to next instruction
        }
    }
}
