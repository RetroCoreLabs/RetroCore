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
    /// Data types for ND-500 instructions (RUNTIME VALUE)
    /// Determines how registers are interpreted and operation width
    /// This is the ACTUAL data type being used by a decoded instruction instance
    /// (Compare to InstructionPrefixes which indicates SUPPORTED types in metadata)
    /// </summary>
    public enum DataType : byte
    {
        /// <summary>
        /// No data type (instructions like ret, nop, b:=, r:=)
        /// </summary>
        NONE = 0,

        /// <summary>
        /// BI - Bit field (1-32 bits variable)
        /// Used for bit field operations
        /// </summary>
        BI = 1,

        /// <summary>
        /// BY - Byte (8 bits)
        /// Lower 8 bits of integer register
        /// </summary>
        BY = 2,

        /// <summary>
        /// H - Halfword (16 bits)
        /// Lower 16 bits of integer register
        /// </summary>
        H = 3,

        /// <summary>
        /// W - Word (32 bits)
        /// Full 32 bits of integer register
        /// </summary>
        W = 4,

        /// <summary>
        /// F - Float (32 bits)
        /// Single precision floating point (uses A registers)
        /// </summary>
        F = 5,

        /// <summary>
        /// D - Double (64 bits)
        /// Double precision floating point (uses A+E register pairs)
        /// </summary>
        D = 6
    }

    /// <summary>
    /// Addressing modes for ND-500 operands
    /// Based on address code byte classification (bits 7-6)
    /// </summary>
    public enum AddressingMode : byte
    {
        /// <summary>
        /// Constant short (0x00-0x3F)
        /// Value embedded in address code byte bits 5-0
        /// Format: $value
        /// </summary>
        CONSTANT_SHORT = 0,

        /// <summary>
        /// Local short (0x40-0x7F)
        /// Displacement embedded in bits 5-0, multiplied by 4
        /// Format: b.displacement
        /// No data part
        /// </summary>
        LOCAL_SHORT = 1,

        /// <summary>
        /// Record short (0x80-0xBF)
        /// Displacement embedded in bits 5-0, multiplied by 4
        /// Format: r.displacement
        /// No data part
        /// </summary>
        RECORD_SHORT = 2,

        /// <summary>
        /// Local (0xC1-0xC3)
        /// Local addressing with separate data part
        /// Format: b.N
        /// Data part: 1, 2, or 4 bytes
        /// </summary>
        LOCAL = 3,

        /// <summary>
        /// Local post-indexed (0xD4-0xDF)
        /// Local with auto-increment after use
        /// Format: b.N+
        /// Register in bits 1-0
        /// Data part: 1, 2, or 4 bytes
        /// </summary>
        LOCAL_PI = 4,

        /// <summary>
        /// Local indirect (0xC5-0xC7)
        /// Pointer dereference from local
        /// Format: @b.N
        /// Data part: 1, 2, or 4 bytes
        /// </summary>
        LOCAL_IND = 5,

        /// <summary>
        /// Local indirect post-indexed (0xE4-0xEF)
        /// Pointer dereference with auto-increment
        /// Format: @b.N+
        /// Register in bits 1-0
        /// Data part: 1, 2, or 4 bytes
        /// </summary>
        LOCAL_IND_PI = 6,

        /// <summary>
        /// Record (0xC9-0xCB)
        /// Record addressing with separate data part
        /// Format: r.N
        /// Data part: 1, 2, or 4 bytes
        /// </summary>
        RECORD = 7,

        /// <summary>
        /// Pre-indexed (0xF4-0xFF)
        /// Register with displacement: [register + offset]
        /// Format: rN.(disp)
        /// Register in bits 1-0
        /// Data part: 1, 2, or 4 bytes
        /// </summary>
        PREINDEXED = 8,

        /// <summary>
        /// Absolute (0xC4)
        /// Direct 32-bit memory address
        /// Format: $address
        /// Data part: 4 bytes
        /// </summary>
        ABSOLUTE = 9,

        /// <summary>
        /// Absolute post-indexed (0xE0-0xE3)
        /// Absolute address with auto-increment
        /// Format: $address+
        /// Register in bits 1-0
        /// Data part: 4 bytes
        /// </summary>
        ABSOLUTE_PI = 10,

        /// <summary>
        /// Constant (0xCD-0xCF, 0xCC)
        /// Immediate value with separate data part
        /// Format: $value
        /// Data part: 1, 2, 4, or 8 bytes
        /// </summary>
        CONSTANT = 11,

        /// <summary>
        /// Register (0xD0-0xD3)
        /// Direct register access
        /// Format: r1, r2, r3, r4
        /// Register in bits 1-0
        /// No data part
        /// </summary>
        REGISTER = 12,

        /// <summary>
        /// Descriptor (0xF0-0xF3)
        /// Descriptor-based addressing
        /// Register in bits 1-0
        /// No data part
        /// </summary>
        DESCRIPTOR = 13,

        /// <summary>
        /// Alternative (0xC8)
        /// Alternative addressing mode prefix
        /// No data part
        /// </summary>
        ALTERNATIVE = 14,

        /// <summary>
        /// Unknown or invalid addressing mode
        /// </summary>
        UNKNOWN = 255
    }

    /// <summary>
    /// Instruction categories for execution dispatch
    /// Based on operation type
    /// Order matches nd500-opcodes tool output (C enum InstructionClass)
    /// </summary>
    public enum InstructionClass : byte
    {
        ARITHMETIC = 0,   // +, -, *, /, add2, sub2, mul3, div4, padd, pmpy, axi, ixi, etc. (117 variants)
        BITFIELD = 1,     // getbi, putbi, getbf, putbf, setbi, clebi (19 variants)
        BRANCH = 2,       // go, if=go, if<go, if>go, if>=go, jump, loop, loopi, loopd (63 variants)
        CALL = 3,         // call, ret, entm, entb, entf, retk, retd, chain (18 variants)
        COMPARE = 4,      // comp, comp2, test, scomp, pcomp (20 variants)
        CONTROL = 5,      // nop, halt, init, setk, sete, bp, solo, clte (14 variants)
        DECIMAL = 6,      // Decimal/BCD operations (currently 0 variants - decr is in ARITHMETIC)
        FLOAT_MATH = 7,   // sin, cos, sqrt, exp, log, atan2, byconv, fconv, dconv, *conr (66 variants)
        IO = 8,           // riom (1 variant)
        LOGICAL = 9,      // and, or, xor, inv, invc (17 variants)
        MOVE = 10,        // :=, =:, a1:=, e2=:, move, swap, clr, bmove, stz (90 variants)
        SHIFT = 11,       // shl, shr, sha, pshift, pshiftr (11 variants)
        STACK = 12,       // push, pop operations (currently 0 variants)
        STRING = 13,      // smove, sfill, sspan, smatch, scotr, smv* (38 variants)
        SYNC = 14,        // Synchronization primitives (currently 0 variants)
        SYSTEM = 15,      // phyladr, laddr, regbl, pmon, tutti, wdus, pgu, wip, phs (64 variants)
        UNKNOWN = 16      // Unknown or not yet classified (should be 0 with current implementation)
    }

    /// <summary>
    /// Operand prefix types
    /// Can appear before address code byte
    /// </summary>
    [Flags]
    public enum OperandPrefix : byte
    {
        /// <summary>
        /// No prefix
        /// </summary>
        NONE = 0,

        /// <summary>
        /// ALT - Alternative addressing prefix (0xC8)
        /// Modifies next operand addressing behavior
        /// </summary>
        ALT = 1 << 0,

        /// <summary>
        /// DESC - Descriptor prefix (0xF0-0xF3)
        /// Uses descriptor register for base
        /// Register number in bits 1-0
        /// </summary>
        DESC = 1 << 1
    }

    /// <summary>
    /// Data part size categories
    /// Determined by address code byte
    /// </summary>
    public enum DataPartSize : byte
    {
        /// <summary>
        /// No data part (embedded or register mode)
        /// </summary>
        NONE = 0,

        /// <summary>
        /// 1 byte data part
        /// </summary>
        BYTE = 1,

        /// <summary>
        /// 2 bytes (halfword) data part
        /// </summary>
        HALFWORD = 2,

        /// <summary>
        /// 4 bytes (word) data part
        /// </summary>
        WORD = 4,

        /// <summary>
        /// 8 bytes (double) data part
        /// </summary>
        DOUBLE = 8
    }

    /// <summary>
    /// Base register selection for addressing modes
    /// </summary>
    public enum BaseRegister : byte
    {
        /// <summary>
        /// No base register (constant, absolute, register modes)
        /// </summary>
        NONE = 0,

        /// <summary>
        /// B - Base register (local addressing)
        /// Used for local variable frame
        /// </summary>
        B = 1,

        /// <summary>
        /// R - Record register (record addressing)
        /// Used for structure/record access
        /// </summary>
        R = 2,

        /// <summary>
        /// I1-I4 - Integer register used as base (pre-indexed mode)
        /// Register number stored separately
        /// </summary>
        I_REG = 3
    }

    // ═══════════════════════════════════════════════════════════════════════
    // INSTRUCTION METADATA ENUMS (for Instruction class)
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Instruction prefix flags for ND-500 instructions
    /// Determines which data type variants and register variants are supported
    /// Matches the assembler's prefixes field
    /// </summary>
    [Flags]
    public enum InstructionPrefixes : byte
    {
        /// <summary>
        /// No prefixes (instructions like ret, nop, b:=, r:=)
        /// </summary>
        NONE = 0,

        /// <summary>
        /// BI - Bit field prefix (0x01)
        /// Instruction supports bit field operations
        /// </summary>
        BI = 1 << 0,

        /// <summary>
        /// BY - Byte prefix (0x02)
        /// Instruction supports byte operations
        /// </summary>
        BY = 1 << 1,

        /// <summary>
        /// H - Halfword prefix (0x04)
        /// Instruction supports 16-bit halfword operations
        /// </summary>
        H = 1 << 2,

        /// <summary>
        /// W - Word prefix (0x08)
        /// Instruction supports 32-bit word operations
        /// </summary>
        W = 1 << 3,

        /// <summary>
        /// F - Float prefix (0x10)
        /// Instruction supports single-precision float operations
        /// </summary>
        F = 1 << 4,

        /// <summary>
        /// D - Double prefix (0x20)
        /// Instruction supports double-precision float operations
        /// </summary>
        D = 1 << 5,

        /// <summary>
        /// R_N - Register number prefix (0x40)
        /// Instruction has register variants (r1-r4 specified in opcode bits 1-0)
        /// </summary>
        R_N = 1 << 6
    }

    /// <summary>
    /// Addressing modes allowed for an operand (bitmask)
    /// Used in Instruction.AllowedModes[] to validate operands
    /// Matches O_* constants from assembler literals.h
    /// </summary>
    [Flags]
    public enum AddressingModes : uint
    {
        NONE = 0,

        // Individual addressing modes (each bit represents one mode)
        LOCAL = 0x00000001,          // O_LOC - b.xxx (local/base-relative)
        RECORD = 0x00000002,         // O_REC - r.xxx (record-relative)
        CONSTANT = 0x00000004,       // O_CON - $xxx (immediate constant)
        REGISTER = 0x00000008,       // O_REG - r1-r4 (direct register)
        PRE_INDEXED = 0x00000010,    // O_PRE - rN.xxx (pre-indexed)
        ABSOLUTE = 0x00000020,       // O_ABS - absolute address
        LOCAL_INDIRECT = 0x00000040,      // O_LOCIND - @b.xxx
        LOCAL_POST_INDEXED = 0x00000080,  // O_LOCPI - b.xxx+
        LOCAL_INDIRECT_PI = 0x00000100,   // O_LOCINDPI - @b.xxx+
        ABSOLUTE_PI = 0x00000200,         // O_ABSPI - abs+
        ALTERNATIVE_PREFIX = 0x00000400,  // O_ALT - with ALT prefix
        DESCRIPTOR_PREFIX = 0x00000800,   // O_DES - with DESC prefix

        /// <summary>
        /// O_DIR (0x20000) - Direct operand flag
        ///
        /// This is a SEMANTIC flag, not an addressing mode in itself.
        /// It marks operands that represent direct/immediate values.
        ///
        /// IMPORTANT: O_DIR operands still use address codes and can be encoded as:
        ///   - CONSTANT_SHORT (0x00-0x3F): value 0-63 embedded in address code
        ///   - CONSTANT (0xCC-0xCF): immediate value with data bytes
        ///
        /// Example: INIT $20,$10,100
        ///   - All 3 operands have O_DIR flag set
        ///   - Operand 0: $20 → CONSTANT_SHORT with address code 0x20
        ///   - Operand 1: $10 → CONSTANT_SHORT with address code 0x10
        ///   - Operand 2: 100 → CONSTANT with address code 0xCC + 4 bytes
        ///
        /// When O_DIR is set in AllowedModes, the fetch logic should permit
        /// CONSTANT and CONSTANT_SHORT addressing modes.
        /// </summary>
        O_DIR = 0x00020000,               // O_DIR - direct operand (allows CONSTANT modes)

        // Common combinations (shortcuts for frequently used patterns)
        ALL = 0xFFFFFFFF,                       // O_ALL - any mode allowed
        ALL_EXCEPT_CONSTANT = 0xFFFFFFFB,       // For destinations (can't write to constant)
        MEMORY_ONLY = LOCAL | RECORD | ABSOLUTE | LOCAL_INDIRECT | LOCAL_POST_INDEXED | LOCAL_INDIRECT_PI | ABSOLUTE_PI,
        REGISTERS_ONLY = REGISTER
    }

    /// <summary>
    /// Role/purpose of an operand in the instruction
    /// </summary>
    public enum OperandRole : byte
    {
        Source = 0,        // Input operand (read from)
        Destination = 1,   // Output operand (written to)
        Operand = 2,       // Generic operand (for 3+ operand instructions)
        Accumulator = 3    // Special accumulator operand
    }

    /// <summary>
    /// Access pattern for an operand
    /// </summary>
    [Flags]
    public enum OperandAccess : byte
    {
        None = 0,
        Read = 1,          // Operand is read (input)
        Write = 2,         // Operand is written (output)
        ReadWrite = 3      // Operand is both read and written (Read | Write)
    }

    /// <summary>
    /// Data type constraint for an operand
    /// Overrides the instruction's data type prefix
    /// </summary>
    public enum OperandDataTypeConstraint : byte
    {
        SameAsInstruction = 0,  // 't' - Use instruction's data type prefix (BI/BY/H/W/F/D)
        WordOnly = 1,           // 'W' - Must be 32-bit word
        ByteOnly = 2,           // 'BY' - Must be byte
        HalfwordOnly = 3,       // 'H' - Must be 16-bit
        FloatOnly = 4,          // 'F' - Must be float
        DoubleOnly = 5,         // 'D' - Must be double
        BitfieldOnly = 6        // 'BI' - Must be bitfield
    }

    /// <summary>
    /// Complete metadata for one operand
    /// Combines role, access pattern, and data type constraint
    /// </summary>
    public struct OperandMetadata
    {
        public OperandRole Role { get; set; }
        public OperandAccess Access { get; set; }
        public OperandDataTypeConstraint DataTypeConstraint { get; set; }

        public OperandMetadata(OperandRole role, OperandAccess access, OperandDataTypeConstraint dataType)
        {
            Role = role;
            Access = access;
            DataTypeConstraint = dataType;
        }

        /// <summary>
        /// Helper to check if operand is readable
        /// </summary>
        public bool IsReadable => (Access & OperandAccess.Read) != 0;

        /// <summary>
        /// Helper to check if operand is writable
        /// </summary>
        public bool IsWritable => (Access & OperandAccess.Write) != 0;
    }
}
