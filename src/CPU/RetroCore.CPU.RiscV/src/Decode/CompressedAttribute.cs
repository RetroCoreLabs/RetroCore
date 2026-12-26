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
    /// Registers an expander for one 16-bit C instruction under its bit pattern from the spec's
    /// RVC listing.
    /// </summary>
    /// <remarks>
    /// A 16-bit code matches when <c>(c AND Mask) == Match</c>. Patterns may overlap only when one
    /// fixes every bit the other fixes and more: the more specific one wins. That is how the
    /// listing itself defines C.EBREAK inside C.JALR inside C.ADD, and C.ADDI16SP inside C.LUI.
    /// Every C instruction needs the C flag; <see cref="Ext"/> names any other extension it needs
    /// (F or D for the floating-point loads and stores).
    /// </remarks>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    internal sealed class CompressedAttribute : Attribute
    {
        /// <summary>
        /// Bits that are fixed by the encoding.
        /// </summary>
        public uint Mask { get; set; }

        /// <summary>
        /// Value of the fixed bits.
        /// </summary>
        /// <remarks>
        /// Hides <see cref="Attribute.Match(object)"/>, as <see cref="OpcodeAttribute"/> does.
        /// </remarks>
        public new uint Match { get; set; }

        /// <summary>
        /// Assembler mnemonic, lower case as the spec prints it (<c>c.addi</c>).
        /// </summary>
        public string Mnemonic { get; set; } = "";

        /// <summary>
        /// The register widths this pattern exists in.
        /// </summary>
        public Xlen Xlen { get; set; } = Xlen.Any;

        /// <summary>
        /// Extensions the instruction needs besides C. Without them its code points are illegal.
        /// </summary>
        public IsaExtensions Ext { get; set; } = IsaExtensions.None;
    }

    /// <summary>
    /// Expands a 16-bit C instruction into the 32-bit instruction it stands for.
    /// </summary>
    /// <param name="c">
    /// The 16-bit instruction, in the low half.
    /// </param>
    /// <returns>
    /// The 32-bit instruction word, or 0 for a reserved code point (illegal).
    /// </returns>
    internal delegate uint CompressedExpander(uint c);
}
