//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Named delegate used for instruction handler callbacks. Explicitly named so a
    /// reviewer searching for <c>Execute</c> handlers finds them by type rather than
    /// by an anonymous <c>Action</c> lambda shape (PACKAGE-STANDARD.md §5.1).
    /// </summary>
    public delegate void InstructionExecute();

    /// <summary>
    /// Neutral POCO describing a single instruction definition — one entry in a CPU's
    /// instruction table. Concrete CPU packages subclass to add per-architecture
    /// fields (e.g., <c>Cycles8085</c> for the Intel 8085, <c>ValidEA</c> flags for
    /// the MC68K, etc.). Hot-path code reads these fields by ref — keep them public.
    /// </summary>
    public class InstructionBase
    {
        /// <summary>
        /// Instruction OpCode. Width is architecture-dependent:
        /// 8 bits (i8080, MOS6502), 16 bits (PDP, ND), 32 bits (RISC-V, PowerPC).
        /// Stored as <c>uint</c> so every CPU fits without boxing.
        /// </summary>
        public uint OpCode;

        /// <summary>Mnemonic / disassembler name (e.g., "ADD", "MOV", "JMP"). Populated at table build-time.</summary>
        public string OpCodeName = string.Empty;

        /// <summary>Base cycle count consumed when the instruction executes. Cycle-accurate schedulers decrement from this.</summary>
        public byte Cycles;

        /// <summary>
        /// Generic instruction flags for code analysis and metadata-driven behaviour.
        /// Used by the code analyzer / call-stack tracker to classify instructions
        /// without CPU-specific string matching.
        /// </summary>
        public InstructionFlags Flags = InstructionFlags.None;

        /// <summary>
        /// Function pointer to the instruction implementation. Assigned at table
        /// build time (typically a named method on the CPU's <c>Instructionset</c>
        /// partial class). Invoked by the CPU's ExecuteOneCycle once the instruction
        /// has been fetched + decoded.
        /// </summary>
        public InstructionExecute? Execute;
    }
}
