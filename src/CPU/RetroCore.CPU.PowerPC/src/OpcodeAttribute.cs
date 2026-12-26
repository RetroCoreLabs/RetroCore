// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Attribute for registering PPC instruction handlers into the dispatch table.
/// PPC dispatch is two-level: primary opcode (6 bits) then extended opcode.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class OpcodeAttribute : Attribute
{
    /// <summary>Primary opcode (bits 0-5, value 0-63).</summary>
    public int PrimaryOpcode { get; set; }

    /// <summary>Extended opcode (XO field). -1 means no extended opcode (D-form, I-form, etc.).</summary>
    public int ExtendedOpcode { get; set; } = -1;

    /// <summary>Number of bits in the extended opcode (5, 9, or 10).</summary>
    public int ExtendedBits { get; set; } = 10;

    /// <summary>Instruction mnemonic for debugging/disassembly.</summary>
    public string Mnemonic { get; set; } = "";

    /// <summary>Minimum CPU level required.</summary>
    public CpuLevel Cpu { get; set; } = CpuLevel.PPC601;

    /// <summary>Base cycle count.</summary>
    public int BaseCycles { get; set; } = 1;

    /// <summary>Instruction form (for disassembly).</summary>
    public InstructionForm Form { get; set; } = InstructionForm.X;
}
