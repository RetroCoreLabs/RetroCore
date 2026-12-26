//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// One instruction as the decode table knows it: pattern, name and operand layout.
    /// </summary>
    /// <remarks>
    /// Shared by the executor, the disassembler and the debugger, so all three agree on what
    /// an encoding is.
    /// </remarks>
    public sealed class OpcodeInfo
    {
        /// <summary>
        /// Creates the description of one instruction.
        /// </summary>
        /// <param name="mask">
        /// Bits fixed by the encoding.
        /// </param>
        /// <param name="match">
        /// Value of the fixed bits.
        /// </param>
        /// <param name="mnemonic">
        /// Assembler mnemonic.
        /// </param>
        /// <param name="ext">
        /// Extension that adds the instruction.
        /// </param>
        /// <param name="format">
        /// Operand layout.
        /// </param>
        public OpcodeInfo(uint mask, uint match, string mnemonic, IsaExtensions ext, OpcodeFormat format)
        {
            Mask = mask;
            Match = match;
            Mnemonic = mnemonic;
            Ext = ext;
            Format = format;
        }

        /// <summary>
        /// Bits fixed by the encoding.
        /// </summary>
        public uint Mask { get; }

        /// <summary>
        /// Value of the fixed bits.
        /// </summary>
        public uint Match { get; }

        /// <summary>
        /// Assembler mnemonic, lower case.
        /// </summary>
        public string Mnemonic { get; }

        /// <summary>
        /// Extension that adds the instruction; <see cref="IsaExtensions.None"/> is the base set.
        /// </summary>
        public IsaExtensions Ext { get; }

        /// <summary>
        /// Operand layout.
        /// </summary>
        public OpcodeFormat Format { get; }
    }
}
