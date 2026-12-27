//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Raw operand template flags from the ND-500 assembler.
    /// These flags define allowed operand types, sizes, and special properties.
    /// Each operand in an instruction has a template that is a combination of these flags.
    /// </summary>
    [Flags]
    public enum OperandFlags : uint
    {
        None = 0,

        // ═══════════════════════════════════════════════════════
        // SIZE SPECIFIERS (bits 0-4)
        // Define the allowed data sizes for the operand
        // ═══════════════════════════════════════════════════════

        /// <summary>Short (6-bit) size (:s)</summary>
        O_SS = 0x00001,

        /// <summary>Byte size (:b)</summary>
        O_BS = 0x00002,

        /// <summary>Halfword size (:h)</summary>
        O_HS = 0x00004,

        /// <summary>Word size (:w or :f)</summary>
        O_WS = 0x00008,

        /// <summary>Double size (:d)</summary>
        O_DS = 0x00010,

        /// <summary>Mask for all size specifiers</summary>
        O_DPLS = 0x0001F,

        // ═══════════════════════════════════════════════════════
        // ADDRESSING MODES (bits 5-15)
        // Define which addressing modes are valid for this operand
        // ═══════════════════════════════════════════════════════

        /// <summary>Local addressing mode</summary>
        O_LOC = 0x00020,

        /// <summary>Local Post-Indexed addressing mode</summary>
        O_LOCPI = 0x00040,

        /// <summary>Local Indirect addressing mode</summary>
        O_LOCIND = 0x00080,

        /// <summary>Local Indirect Post-Indexed addressing mode</summary>
        O_LIP = 0x00100,

        /// <summary>Record addressing mode</summary>
        O_REC = 0x00200,

        /// <summary>Pre-Indexed addressing mode</summary>
        O_PRE = 0x00400,

        /// <summary>Absolute addressing mode</summary>
        O_ABS = 0x00800,

        /// <summary>Absolute Post-Indexed addressing mode</summary>
        O_ABSPI = 0x01000,

        /// <summary>Constant (immediate) value</summary>
        O_CON = 0x02000,

        /// <summary>Register operand</summary>
        O_REG = 0x04000,

        /// <summary>Descriptor addressing mode</summary>
        O_DES = 0x08000,

        // ═══════════════════════════════════════════════════════
        // SPECIAL FLAGS (bits 16-19)
        // ═══════════════════════════════════════════════════════

        /// <summary>Alternative addressing mode</summary>
        O_ALT = 0x10000,

        /// <summary>Direct operand (embedded in instruction stream)</summary>
        O_DIR = 0x20000,

        /// <summary>Direct operand is a displacement value</summary>
        O_DISP = 0x40000,

        /// <summary>Repeating operand (0 or more allowed, for CALL/CALLG/POLY)</summary>
        O_REP = 0x80000,

        // ═══════════════════════════════════════════════════════
        // COMPOSITE MASKS
        // Common combinations used by the assembler
        // ═══════════════════════════════════════════════════════

        /// <summary>All operand types (non-direct)</summary>
        O_ALL = 0x3FFE0,

        /// <summary>General (non-direct) types</summary>
        O_GEN = 0x1FFE0,

        /// <summary>Basic types (general without prefixes)</summary>
        O_BASIC = 0x07FE0,

        /// <summary>Addressable basic types (basic without reg/const)</summary>
        O_ADDR = 0x01FE0,

        /// <summary>Writable general types (general without constant)</summary>
        O_DEST = 0x1DFE0,
    }
}
