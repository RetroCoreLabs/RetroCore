//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// Registers an instruction handler under its bit pattern from the spec's opcode listing.
    /// </summary>
    /// <remarks>
    /// An instruction word matches when <c>(ir AND Mask) == Match</c>. Bits outside the mask are
    /// operand fields. The decode table is built from these attributes once per extension set;
    /// nothing here is read while instructions run.
    /// A handler may carry one attribute per width when its pattern differs between RV32 and
    /// RV64 but its body does not (the immediate shifts).
    /// </remarks>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    internal sealed class OpcodeAttribute : Attribute
    {
        /// <summary>
        /// Bits that are fixed by the encoding.
        /// </summary>
        public uint Mask { get; set; }

        /// <summary>
        /// Value of the fixed bits.
        /// </summary>
        /// <remarks>
        /// Hides <see cref="Attribute.Match(object)"/>, as the 68K attribute does; the name is the spec's.
        /// </remarks>
        public new uint Match { get; set; }

        /// <summary>
        /// Assembler mnemonic, lower case as the spec prints it.
        /// </summary>
        public string Mnemonic { get; set; } = "";

        /// <summary>
        /// Extension that adds the instruction; <see cref="IsaExtensions.None"/> means the base set.
        /// </summary>
        public IsaExtensions Ext { get; set; } = IsaExtensions.None;

        /// <summary>
        /// The register widths this pattern exists in.
        /// </summary>
        public Xlen Xlen { get; set; } = Xlen.Any;

        /// <summary>
        /// Operand layout, used by the disassembler.
        /// </summary>
        public OpcodeFormat Format { get; set; } = OpcodeFormat.None;
    }
}
