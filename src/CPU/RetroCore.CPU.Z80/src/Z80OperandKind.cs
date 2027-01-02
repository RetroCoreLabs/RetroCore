//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Kind of operand bytes that follow a Z80 opcode. The fetch pipeline uses
    /// this to know how many bytes to read after the opcode (and prefix, if
    /// any).
    /// </summary>
    public enum Z80OperandKind : byte
    {
        /// <summary>
        /// No operand.
        /// </summary>
        None,

        /// <summary>
        /// One byte of immediate data (e.g., <c>LD A,n</c>).
        /// </summary>
        Immediate8,

        /// <summary>
        /// Two bytes of immediate data (e.g., <c>LD HL,nn</c>). Little-endian.
        /// </summary>
        Immediate16,

        /// <summary>
        /// One signed byte — PC-relative displacement (e.g., <c>JR d</c>, <c>DJNZ d</c>).
        /// </summary>
        Relative8,

        /// <summary>
        /// One signed byte — index-register displacement (e.g., <c>LD A,(IX+d)</c>). Used inside DD/FD prefixed
        /// instructions.
        /// </summary>
        Displacement8,

        /// <summary>
        /// Two bytes forming a 16-bit address (e.g., <c>JP nn</c>, <c>LD (nn),HL</c>). Little-endian.
        /// </summary>
        Address16,
    }
}
