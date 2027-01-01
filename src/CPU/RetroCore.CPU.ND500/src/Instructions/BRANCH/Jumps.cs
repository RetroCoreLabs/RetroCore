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
        /// JUMPS - Unconditional absolute jump (short form)
        /// 
        /// Format: JUMPS &lt;address/r/W&gt;
        /// 
        /// Assembly:
        ///   JUMPS (jump short) Hex 0x00B5
        /// 
        /// Operation: &lt;address&gt; -&gt; P
        /// 
        /// Description:
        ///   Perform a jump to the absolute address given by the operand. JUMPS 
        ///   is similar to JUMPG but is optimized for shorter instruction encoding.
        ///   The &lt;address&gt; operand may not be prefixed by the operand specifier 
        ///   prefix ALT.
        ///   
        ///   If a descriptor range trap occurs, the next instruction to be executed 
        ///   is the one following the JUMPS instruction ("fall through").
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        ///   - Illegal operand specifier (IOS)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void Jumps()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: JUMPS expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read absolute address
            uint address = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);

            // ABORT if the operand read page-faulted - same self-hosting hazard as JUMPG: a fault
            // has installed the handler PC, and overwriting it with a garbage target read from an
            // unmapped page runs the CPU off in kernel context. Re-executes after pagein.
            // Sibling of the nd500x BRANCH/Jumpg.c:174 guard. See CpuND500.Trap.cs InstructionAborted.
            if (cpu.InstructionAborted)
                return;

            // Jump to absolute address
            regs.P = address;
            cpu.NoteJump();

            // Note: ALT prefix checking and descriptor range trap would be handled by operand decoder
            // Note: Branch trap (BT) checking would be done by trap system
        }
    }
}
