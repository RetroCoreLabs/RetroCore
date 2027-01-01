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
        /// GO - Unconditional relative jump
        /// 
        /// Format: GO &lt;&lt;displacement&gt;&gt;
        /// 
        /// Assembly:
        ///   GO:B (jump byte)     Hex 0x00C0
        ///   GO:H (jump halfword) Hex 0x00C1
        ///   GO:W (jump word)     Hex 0x00C2
        /// 
        /// Operation: P + &lt;&lt;displacement&gt;&gt; -&gt; P
        /// 
        /// Description:
        ///   Perform a jump relative to the current program counter value. GO uses 
        ///   a direct operand and has three formats, with a byte, halfword, or word 
        ///   displacement part. The displacement is signed and is found in the 1, 2 
        ///   or 4 bytes following the instruction code.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.1
        /// </summary>
        void Go()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: GO expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read displacement (signed)
            long displacement = (int)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Sign extend if needed

            // Update program counter (relative to instruction START address)
            regs.P = (uint)((long)fi.StartAddress + displacement);
            cpu.NoteJump();

            // Note: Branch trap (BT) checking would be done by trap system
        }
    }
}
