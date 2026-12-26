//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// PIC16C5x instruction descriptor — one per decoded mnemonic. Extends the generic
    /// <see cref="InstructionBase"/> only with the convenience constructor; the base
    /// already carries the mnemonic, base cycle count, and execute delegate.
    /// </summary>
    /// <remarks>
    /// Unlike a byte-opcode CPU there is no 1:1 opcode→descriptor mapping: a single
    /// PIC mnemonic (e.g. <c>addwf</c>) occupies several slots of the 256-entry main
    /// dispatch table because the low bits of the 12-bit word are operand bits, not
    /// opcode bits. The same descriptor instance is therefore placed in every slot
    /// that decodes to it. Base cycle counts follow the main and system opcode
    /// tables: 1 for most ops, 2 for
    /// CALL / GOTO / RETLW. Handlers add +1 at runtime for a taken skip or a PCL write.
    /// </remarks>
    public class Pic16C5xInstruction : InstructionBase
    {
        /// <summary>
        /// Build a descriptor from its mnemonic, execute delegate, and base cycle count.
        /// </summary>
        /// <param name="mnemonic">
        /// Lower-case mnemonic, matching the disassembler (e.g. <c>addwf</c>).
        /// </param>
        /// <param name="execute">
        /// Delegate the CPU invokes to run this instruction.
        /// </param>
        /// <param name="cycles">
        /// Base instruction-cycle count (1 or 2).
        /// </param>
        public Pic16C5xInstruction(string mnemonic, InstructionExecute execute, byte cycles)
        {
            OpCodeName = mnemonic;
            Execute = execute;
            Cycles = cycles;
        }
    }
}
