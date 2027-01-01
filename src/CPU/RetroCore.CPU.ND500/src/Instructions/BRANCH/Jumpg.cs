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
        /// JUMPG - Unconditional absolute jump
        /// 
        /// Format: JUMPG &lt;address/r/W&gt;
        /// 
        /// Assembly:
        ///   JUMPG (jump general) Hex 0x00B4
        /// 
        /// Operation: &lt;address&gt; -&gt; P
        /// 
        /// Description:
        ///   Perform a jump to the absolute address given by the operand. JUMPG 
        ///   requires a general operand. The &lt;address&gt; operand may not be 
        ///   prefixed by the operand specifier prefix ALT.
        ///   
        ///   If a descriptor range trap occurs, the next instruction to be executed 
        ///   is the one following the JUMPG instruction ("fall through").
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        ///   - Illegal operand specifier (IOS)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.2
        /// </summary>
        void Jumpg()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: JUMPG expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // The ALT prefix is not allowed here (ND-5000 003112B).
            if ((fi.Operands[0].Prefix & OperandPrefix.ALT) != 0)
            {
                cpu.TrapIllegalOperand(regs.PC, "JUMPG with ALT prefix");
                return;
            }

            // Read absolute address
            uint address = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);

            // ABORT if the operand read page-faulted. The fault has already installed the trap
            // handler PC (regs.P := handler). Overwriting it with a target read from an UNMAPPED
            // page would send the CPU to a garbage address in KERNEL context - the ND-500
            // self-hosting bug where the native assembler halted with a FALSE ENTS/CALL sequence
            // error at the garbage PC. The jump re-executes after the target is paged in.
            // Mirrors nd500x BRANCH/Jumpg.c:174. See CpuND500.Trap.cs InstructionAborted.
            if (cpu.InstructionAborted)
                return;

            // Outside a jump table in a descriptor: "the next instruction to be executed is the one following the JUMPG instruction" (13.2). P is there already.
            if ((fi.Operands[0].Prefix & OperandPrefix.DESC) != 0 && cpu.DescriptorOutside)
                return;

            // Jump to absolute address
            regs.P = address;
            cpu.NoteJump();

            // Note: ALT prefix checking and descriptor range trap would be handled by operand decoder
            // Note: Branch trap (BT) checking would be done by trap system
        }
    }
}
