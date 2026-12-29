//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: KernelDisassembler.cs
// PURPOSE: The ND-500 disassembler with its line given in parts, for the kernel tests, which lay the parts out in
//          columns of their own.
// ============================================================================

using System.Text;
using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>One disassembled instruction in parts.</summary>
    internal sealed class DisassemblyResult
    {
        /// <summary>Gets or sets the length of the instruction in bytes.</summary>
        public uint InstructionSize { get; set; }

        /// <summary>Gets the instruction's bytes as text.</summary>
        public StringBuilder InstructionBytesBuilder { get; } = new StringBuilder();

        /// <summary>Gets the name and the operands of the instruction as text.</summary>
        public StringBuilder InstructionBuilder { get; } = new StringBuilder();
    }

    /// <summary>The ND-500 disassembler, giving the parts of a line.</summary>
    internal sealed class KernelDisassembler : DisAssembler
    {
        /// <summary>Makes a disassembler for one CPU.</summary>
        /// <param name="cpu">The CPU whose memory is read.</param>
        public KernelDisassembler(CpuND500 cpu) : base(cpu)
        {
        }

        /// <summary>Takes one instruction apart.</summary>
        /// <param name="address">The address of the instruction.</param>
        /// <param name="result">Filled with the parts.</param>
        /// <returns>False when no instruction could be fetched there.</returns>
        public bool DisassembleToResult(uint address, DisassemblyResult result)
        {
            result.InstructionBytesBuilder.Clear();
            result.InstructionBuilder.Clear();

            FetchedInstruction? fetched = (FetchedInstruction?)FetchInstruction(address);
            if (fetched == null) return false;

            result.InstructionSize = (uint)fetched.TotalLength;
            FormatInstructionBytes(fetched, address, result.InstructionBytesBuilder);
            FormatInstructionText(fetched, address, result.InstructionBuilder);
            return true;
        }
    }
}
