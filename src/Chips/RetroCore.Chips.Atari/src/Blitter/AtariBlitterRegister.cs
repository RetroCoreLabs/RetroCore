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
        [Description("Halftone RAM (16 words $FF8A00–$FF8A1E) — pattern for HOP halftone / SMUDGE modes")]
        Halftone0 = 0x00,

        /// <summary>Source X increment ($FF8A20, signed word) — added to source address per word within a line.</summary>
        [Description("Source X increment (signed word) — bytes added to source addr per word; sign sets shift direction")]
        SourceXInc = 0x20,

        /// <summary>Source Y increment ($FF8A22, signed word) — added to source address at end of line.</summary>
        [Description("Source Y increment (signed word) — bytes added to source addr at end of each line")]
        SourceYInc = 0x22,

        /// <summary>Source address ($FF8A24, long) — current source word pointer.</summary>
        [Description("Source address (long) — current source word pointer in RAM")]
        SourceAddr = 0x24,

        /// <summary>Endmask 1 ($FF8A28) — applied to the first word of every line.</summary>
        [Description("Endmask 1 (word) — bit mask applied to the FIRST destination word of each line")]
        EndMask1 = 0x28,

        /// <summary>Endmask 2 ($FF8A2A) — applied to the middle words of every line.</summary>
        [Description("Endmask 2 (word) — bit mask applied to the MIDDLE destination words of each line")]
        EndMask2 = 0x2A,

        /// <summary>Endmask 3 ($FF8A2C) — applied to the last word of every line.</summary>
        [Description("Endmask 3 (word) — bit mask applied to the LAST destination word of each line")]
        EndMask3 = 0x2C,

        /// <summary>Destination X increment ($FF8A2E, signed word).</summary>
        [Description("Destination X increment (signed word) — bytes added to dest addr per word within a line")]
        DestXInc = 0x2E,

        /// <summary>Destination Y increment ($FF8A30, signed word).</summary>
        [Description("Destination Y increment (signed word) — bytes added to dest addr at end of each line")]
        DestYInc = 0x30,

        /// <summary>Destination address ($FF8A32, long).</summary>
        [Description("Destination address (long) — current destination word pointer in RAM")]
        DestAddr = 0x32,

        /// <summary>X count ($FF8A36, word) — words per line (0 means 65536).</summary>
        [Description("X count (word) — words transferred per line; 0 = 65536")]
        XCount = 0x36,

        /// <summary>Y count ($FF8A38, word) — number of lines (0 means 65536).</summary>
        [Description("Y count (word) — number of lines to transfer; 0 = 65536; reaching 0 ends the blit")]
        YCount = 0x38,

        /// <summary>Halftone operation ($FF8A3A, bits 1-0).</summary>
        [Description("HOP — halftone operation: 0=all-ones, 1=halftone, 2=source, 3=source AND halftone")]
        Hop = 0x3A,

        /// <summary>Logical operation ($FF8A3B, bits 3-0).</summary>
        [Description("LOP — logical op (0-15) combining the HOP source term with the destination")]
        Lop = 0x3B,

        /// <summary>Control / line ($FF8A3C). Writing bit 7 starts the blit.</summary>
        [Description("Control — BUSY(b7, write=start) / HOG(b6) / SMUDGE(b5) / halftone line(b3-0)")]
        [ChipRegisterBits(typeof(AtariBlitterControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 0x3C,

        /// <summary>Skew / edge handling ($FF8A3D).</summary>
        [Description("Skew — FXSR(b7) / NFSR(b6) / pixel skew shift(b3-0)")]
        [ChipRegisterBits(typeof(AtariBlitterSkewBits), Access = RegisterAccess.ReadWrite)]
        Skew = 0x3D,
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
