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
    /// Optional cross-CPU surface for instruction tables. Implemented by each CPU
    /// package's concrete <c>Instructionset</c> class (e.g., <c>Intel8080Instructionset</c>,
    /// <c>MC68KInstructionset</c>). Consumed by cross-CPU tools — debuggers listing
    /// opcodes, coverage reporters, instruction-set documentation generators.
    ///
    /// Deliberately an <i>interface</i>, not a base class. Hot-path code on the CPU
    /// calls the concrete instructionset directly (typed field, non-virtual) and
    /// never routes through this surface.
    /// </summary>
    public interface IInstructionset
    {
        /// <summary>Total number of entries in the instruction table.</summary>
        int InstructionCount { get; }

        /// <summary>
        /// Resolve an opcode to its <see cref="InstructionBase"/> entry, or return
        /// <c>null</c> when the opcode is undefined for this CPU variant.
        /// </summary>
        /// <param name="opcode">Opcode byte. CPUs with 16/32-bit opcodes take only the low 8 bits here — wider opcodes go through CPU-specific lookups.</param>
        InstructionBase? LookupInstruction(byte opcode);

        /// <summary>
        /// Emit a human-readable dump of the entire instruction table — one entry per
        /// line, typically formatted as <c>"$OP  MNEMONIC  cycles=N  flags=...";</c>.
        /// Used by CLI tooling and documentation; not on the hot path, so allocations
        /// are acceptable.
        /// </summary>
        IReadOnlyList<string> DumpOpCodes();
    }
}
