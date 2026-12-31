//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Atari.Blitter
{
    /// <summary>
    /// $FF8A3A.
    /// </summary>
    [Flags]
    public enum AtariBlitterHopBits : byte
    {
        /// <summary>
        /// 0 = all ones, 1 = halftone, 2 = source, 3 = source AND halftone.
        /// </summary>
        [Description("0 = all ones, 1 = halftone, 2 = source, 3 = source AND halftone")]
        Operation = 0x03,
    }

    /// <summary>
    /// $FF8A3B.
    /// </summary>
    [Flags]
    public enum AtariBlitterLopBits : byte
    {
        /// <summary>
        /// 0 = all zeros, 3 = source, 5 = destination, 6 = XOR, 7 = OR, 15 = all ones.
        /// </summary>
        [Description("0 = all zeros, 3 = source, 5 = destination, 6 = XOR, 7 = OR, 15 = all ones")]
        Operation = 0x0F,
    }

    /// <summary>
    /// $FF8A3C.
    /// </summary>
    [Flags]
    public enum AtariBlitterControlFields : byte
    {
        /// <summary>
        /// Halftone line in use.
        /// </summary>
        [Description("Halftone line in use")]
        HalftoneLine = 0x0F,

        /// <summary>
        /// The halftone line comes from the source.
        /// </summary>
        [Description("The halftone line comes from the source")]
        Smudge = 1 << 5,

        /// <summary>
        /// Keeps the bus until done (0 = shares it with the processor).
        /// </summary>
        [Description("Keeps the bus until done (0 = shares it with the processor)")]
        Hog = 1 << 6,

        /// <summary>
        /// Write 1 to start; 0 when done.
        /// </summary>
        [Description("Write 1 to start; 0 when done")]
        Busy = 1 << 7,
    }

    /// <summary>
    /// $FF8A3D.
    /// </summary>
    [Flags]
    public enum AtariBlitterSkewFields : byte
    {
        /// <summary>
        /// Source shifted right, in dots.
        /// </summary>
        [Description("Source shifted right, in dots")]
        Skew = 0x0F,

        /// <summary>
        /// The last source read of a line is left out.
        /// </summary>
        [Description("The last source read of a line is left out")]
        Nfsr = 1 << 6,

        /// <summary>
        /// One more source read at the start of a line.
        /// </summary>
        [Description("One more source read at the start of a line")]
        Fxsr = 1 << 7,
    }
}
