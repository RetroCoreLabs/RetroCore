//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Which Z80 instruction group an opcode belongs to — determined by the
    /// byte-stream prefix. The Z80 extends the 8080 instruction set by reusing
    /// previously-unused opcode bytes as prefixes that switch to alternate
    /// 256-entry dispatch tables.
    /// </summary>
    public enum Z80Prefix : byte
    {
        /// <summary>
        /// Main table — unprefixed opcodes. 8080-compatible for the common subset.
        /// </summary>
        None = 0x00,

        /// <summary>
        /// CB prefix — bit manipulation, shifts, rotates (BIT, RES, SET, RL, RR, SLA, SRL, etc.).
        /// </summary>
        CB = 0xCB,

        /// <summary>
        /// DD prefix — IX-based addressing variants of the main table (LD A,(IX+d) etc.).
        /// </summary>
        DD = 0xDD,

        /// <summary>
        /// ED prefix — extended instructions (LDIR, CPIR, RLD, IN A,(C), etc.).
        /// </summary>
        ED = 0xED,

        /// <summary>
        /// FD prefix — IY-based addressing variants of the main table.
        /// </summary>
        FD = 0xFD,

        /// <summary>
        /// DDCB prefix — IX-based bit manipulation (LD A,(IX+d) + bit op). Two-byte prefix.
        /// </summary>
        DDCB = 0xDC,

        /// <summary>
        /// FDCB prefix — IY-based bit manipulation. Two-byte prefix.
        /// </summary>
        FDCB = 0xFC,
    }
}
