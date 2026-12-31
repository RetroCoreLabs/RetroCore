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
    /// Register-offset map for the Atari BLiTTER (offsets relative to the
    /// <c>$FF8A00</c> base). Drives the Cli <c>chip.*</c> browser. Multi-byte
    /// registers (halftone words, addresses, increments) are listed at their
    /// high (even) byte; the byte-level browser reads a single byte at a time.
    /// </summary>
    public enum AtariBlitterRegister
    {
        /// <summary>Halftone RAM word 0 ($FF8A00) — 16 words of pattern data follow at +2 each.</summary>
        [Description("Halftone pattern, line 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone0 = 0x00,

        /// <summary>Source X increment ($FF8A20, signed word) — added to source address per word within a line.</summary>
        [Description("Bytes added to the source address after each word (signed)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SourceXInc = 0x20,

        /// <summary>Source Y increment ($FF8A22, signed word) — added to source address at end of line.</summary>
        [Description("Bytes added to the source address after each line (signed)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SourceYInc = 0x22,

        /// <summary>Source address ($FF8A24, long) — current source word pointer.</summary>
        [Description("Source address, now")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        SourceAddr = 0x24,

        /// <summary>Endmask 1 ($FF8A28) — applied to the first word of every line.</summary>
        [Description("Mask for the first word of a line")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        EndMask1 = 0x28,

        /// <summary>Endmask 2 ($FF8A2A) — applied to the middle words of every line.</summary>
        [Description("Mask for the words between")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        EndMask2 = 0x2A,

        /// <summary>Endmask 3 ($FF8A2C) — applied to the last word of every line.</summary>
        [Description("Mask for the last word of a line")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        EndMask3 = 0x2C,

        /// <summary>Destination X increment ($FF8A2E, signed word).</summary>
        [Description("Bytes added to the destination address after each word (signed)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DestXInc = 0x2E,

        /// <summary>Destination Y increment ($FF8A30, signed word).</summary>
        [Description("Bytes added to the destination address after each line (signed)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DestYInc = 0x30,

        /// <summary>Destination address ($FF8A32, long).</summary>
        [Description("Destination address, now")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        DestAddr = 0x32,

        /// <summary>X count ($FF8A36, word) — words per line (0 means 65536).</summary>
        [Description("Words in a line; 0 = 65536")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        XCount = 0x36,

        /// <summary>Y count ($FF8A38, word) — number of lines (0 means 65536).</summary>
        [Description("Lines left; 0 written = 65536")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        YCount = 0x38,

        /// <summary>Halftone operation ($FF8A3A, bits 1-0).</summary>
        [Description("What goes in: ones, pattern, source, or both")]
        [ChipRegisterBits(typeof(AtariBlitterHopBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        Hop = 0x3A,

        /// <summary>Logical operation ($FF8A3B, bits 3-0).</summary>
        [Description("Logic function of source and destination, 0 to 15")]
        [ChipRegisterBits(typeof(AtariBlitterLopBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        Lop = 0x3B,

        /// <summary>Control / line ($FF8A3C). Writing bit 7 starts the blit.</summary>
        [Description("Start, bus use, halftone line")]
        [ChipRegisterBits(typeof(AtariBlitterControlFields), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        Control = 0x3C,

        /// <summary>Skew / edge handling ($FF8A3D).</summary>
        [Description("Shift to the right, and the extra source reads")]
        [ChipRegisterBits(typeof(AtariBlitterSkewFields), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        Skew = 0x3D,

        /// <summary>
        /// Halftone pattern, line 1.
        /// </summary>
        [Description("Halftone pattern, line 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone1 = 0x02,

        /// <summary>
        /// Halftone pattern, line 2.
        /// </summary>
        [Description("Halftone pattern, line 2")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone2 = 0x04,

        /// <summary>
        /// Halftone pattern, line 3.
        /// </summary>
        [Description("Halftone pattern, line 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone3 = 0x06,

        /// <summary>
        /// Halftone pattern, line 4.
        /// </summary>
        [Description("Halftone pattern, line 4")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone4 = 0x08,

        /// <summary>
        /// Halftone pattern, line 5.
        /// </summary>
        [Description("Halftone pattern, line 5")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone5 = 0x0A,

        /// <summary>
        /// Halftone pattern, line 6.
        /// </summary>
        [Description("Halftone pattern, line 6")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone6 = 0x0C,

        /// <summary>
        /// Halftone pattern, line 7.
        /// </summary>
        [Description("Halftone pattern, line 7")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone7 = 0x0E,

        /// <summary>
        /// Halftone pattern, line 8.
        /// </summary>
        [Description("Halftone pattern, line 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone8 = 0x10,

        /// <summary>
        /// Halftone pattern, line 9.
        /// </summary>
        [Description("Halftone pattern, line 9")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone9 = 0x12,

        /// <summary>
        /// Halftone pattern, line 10.
        /// </summary>
        [Description("Halftone pattern, line 10")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone10 = 0x14,

        /// <summary>
        /// Halftone pattern, line 11.
        /// </summary>
        [Description("Halftone pattern, line 11")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone11 = 0x16,

        /// <summary>
        /// Halftone pattern, line 12.
        /// </summary>
        [Description("Halftone pattern, line 12")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone12 = 0x18,

        /// <summary>
        /// Halftone pattern, line 13.
        /// </summary>
        [Description("Halftone pattern, line 13")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone13 = 0x1A,

        /// <summary>
        /// Halftone pattern, line 14.
        /// </summary>
        [Description("Halftone pattern, line 14")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone14 = 0x1C,

        /// <summary>
        /// Halftone pattern, line 15.
        /// </summary>
        [Description("Halftone pattern, line 15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Halftone15 = 0x1E,
    }

    /// <summary>Bit decode for the BLiTTER control register ($FF8A3C).</summary>
    [Flags]
    public enum AtariBlitterControlBits : byte
    {
        /// <summary>Halftone line counter (bits 3-0) — current line index into halftone RAM.</summary>
        [Description("Halftone line counter (bits 3-0) — index into the 16-word halftone RAM")]
        HalftoneLine = 1 << 0,

        /// <summary>SMUDGE mode — halftone word indexed by the source data instead of the line counter.</summary>
        [Description("SMUDGE (bit 5) — halftone indexed by source pixels instead of the line counter")]
        Smudge = 1 << 5,

        /// <summary>HOG mode — BLiTTER keeps the bus until the blit finishes (vs. sharing in 64-bus-access bursts).</summary>
        [Description("HOG (bit 6) — hold the bus to completion; clear = share in 64-access bursts")]
        Hog = 1 << 6,

        /// <summary>BUSY — set by software to start; cleared by the BLiTTER when the blit completes.</summary>
        [Description("BUSY (bit 7) — write 1 to start; hardware clears it (and HOG) on completion")]
        Busy = 1 << 7,
    }

    /// <summary>Bit decode for the BLiTTER skew register ($FF8A3D).</summary>
    [Flags]
    public enum AtariBlitterSkewBits : byte
    {
        /// <summary>Pixel skew (bits 3-0) — right-shift applied to the source word across word boundaries.</summary>
        [Description("Skew (bits 3-0) — source right-shift (0-15) for sub-word pixel alignment")]
        Skew = 1 << 0,

        /// <summary>NFSR — No Final Source Read; suppresses the last source fetch of each line.</summary>
        [Description("NFSR (bit 6) — No Final Source Read: suppress the last source fetch of each line")]
        Nfsr = 1 << 6,

        /// <summary>FXSR — Force eXtra Source Read; pre-loads the shift buffer at the start of each line.</summary>
        [Description("FXSR (bit 7) — Force eXtra Source Read: pre-load the skew buffer at line start")]
        Fxsr = 1 << 7,
    }
}
