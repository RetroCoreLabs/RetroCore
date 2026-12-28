//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Attribute for registering SPARC instruction handlers into the dispatch table.
/// The handler is found by op (2 bits) and op3 (6 bits) or op2 (3 bits), see <see cref="DispatchTable"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class OpcodeAttribute : Attribute
{
    /// <summary>Primary opcode field (bits 31-30, value 0-3).</summary>
    public int Op { get; set; }

    /// <summary>Secondary opcode. For op=10/11: op3 (6 bits, 0-63). For op=00: op2 (3 bits, 0-7). -1 = no secondary.</summary>
    public int Op3 { get; set; } = -1;

    /// <summary>Instruction mnemonic for debugging/disassembly.</summary>
    public string Mnemonic { get; set; } = "";

    /// <summary>Minimum CPU level required.</summary>
    public CpuLevel Cpu { get; set; } = CpuLevel.MB86900;

    /// <summary>Base cycle count.</summary>
    public int BaseCycles { get; set; } = 1;

    /// <summary>Instruction format.</summary>
    public InstructionFormat Format { get; set; } = InstructionFormat.Format3_ALU;
}
