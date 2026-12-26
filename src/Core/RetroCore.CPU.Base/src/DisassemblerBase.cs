//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Common surface for CPU-specific disassemblers. Every CPU package's concrete
    /// disassembler (e.g., <c>Cpu8080Disassembler</c>, <c>MC68KDisassembler</c>) inherits
    /// from this so cross-CPU tools — debugger UI, listing generator, code-trace
    /// formatter — can render disassembly without knowing the concrete CPU type.
    ///
    /// Concrete disassemblers hold <b>typed</b> references to their CPU's Registers
    /// and <see cref="RetroCore.Abstractions.ISystemBus"/>. No runtime
    /// casts; no <c>CpuContext</c> indirection. Constructors take exactly the
    /// references the disassembler needs.
    ///
    /// Zero-allocation variants (<see cref="RetroCore.CPU.Base.Registers.RegisterInfo"/>-style
    /// <c>DisassemblyResult</c> / <c>DisassemblyResultPool</c>) belong in the
    /// <c>Debugger.Abstractions</c> package because they are debugger-facing, not
    /// CPU-core infrastructure.
    /// </summary>
    public abstract class DisassemblerBase
    {
        /// <summary>
        /// Disassemble instructions in the inclusive address range <c>[startAddress, endAddress)</c>
        /// and return the results as a sorted mapping of address → mnemonic+operands string.
        /// Allocates — used by listing generation and debugger UI refreshes, not by the
        /// hot execution loop.
        /// </summary>
        /// <param name="startAddress">First address to disassemble.</param>
        /// <param name="endAddress">Address one past the last instruction to disassemble.</param>
        public abstract Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress);

        /// <summary>
        /// Disassemble exactly one instruction at <paramref name="address"/>. Returns the
        /// formatted mnemonic+operands string. Useful for debugger "current instruction"
        /// displays and test assertions.
        /// </summary>
        public abstract string DisassembleSingleInstruction(uint address);

        /// <summary>
        /// Return only the bare mnemonic token (e.g. <c>MOV</c>, <c>LDA</c>, <c>JSR</c>) for
        /// the instruction at <paramref name="address"/>, without operands. Used to populate
        /// <see cref="ExecutionTrace.OpCodeName"/> on the trace ring so a debugger / DAP client
        /// can filter or group by opcode cheaply. Implementations may decode directly or reuse
        /// <see cref="DisassembleSingleInstruction"/> via <see cref="ExtractMnemonic"/>.
        /// </summary>
        /// <param name="address">Address of the instruction whose mnemonic to return.</param>
        public abstract string GetMnemonicOnly(uint address);

        /// <summary>
        /// The longest instruction this CPU has, in address units. Bounds how far back
        /// <see cref="DisassemblyWindow"/> looks for the start of the instructions before an
        /// address, and how many bytes the DAP <c>disassemble</c> answer shows per line. The
        /// default of 8 covers the 8-bit CPUs; a CPU with longer instructions overrides it
        /// (the x86 is 15).
        /// </summary>
        public virtual int MaxInstructionLength => 8;

        /// <summary>
        /// The address step every instruction starts on, in address units: 1 for a
        /// byte-aligned instruction set (the 8-bit CPUs, the x86), 2 for the 68000 family,
        /// 4 for a fixed 32-bit RISC set. <see cref="DisassemblyWindow"/> only tries start
        /// addresses on this step when it decodes backwards from an address.
        /// </summary>
        public virtual int InstructionAlignment => 1;

        /// <summary>
        /// Return the first whitespace-delimited token of a formatted disassembly line —
        /// the mnemonic for every CPU whose <see cref="DisassembleSingleInstruction"/> output
        /// begins with the mnemonic (i.e. carries no leading prefix token). Allocation-light:
        /// scans for the token bounds and returns a single substring. Returns an empty string
        /// for null/empty/whitespace-only input.
        /// </summary>
        /// <param name="disassembly">A formatted disassembly line.</param>
        protected static string ExtractMnemonic(string disassembly)
        {
            if (string.IsNullOrEmpty(disassembly)) return string.Empty;

            int length = disassembly.Length;
            int i = 0;
            while (i < length && char.IsWhiteSpace(disassembly[i])) i++;
            int start = i;
            while (i < length && !char.IsWhiteSpace(disassembly[i])) i++;
            return i > start ? disassembly.Substring(start, i - start) : string.Empty;
        }
    }
}
