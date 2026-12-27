//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.CPU.Base; using RetroCore.Debugger.Abstractions; namespace RetroCore.CPU.ND100.OldFramework.CPU
{
    /// <summary>
    /// Declarative metadata attribute for CPU architecture analysis characteristics.
    /// Enables CodeAnalyzer to adapt behavior based on architecture-specific details
    /// without requiring CPU-specific code or subclassing.
    ///
    /// This attribute allows CPUs to declare:
    /// - Memory organization (word size, endianness)
    /// - Numeric presentation defaults (octal, hex, decimal)
    /// - Instruction encoding details (prefix bytes, max size)
    /// - String handling conventions (terminator character)
    /// - Embedded data patterns (common in some architectures)
    ///
    /// Usage Example:
    /// <code>
    /// [ArchitectureMetadata(
    ///     WordSize = 16,                          // ND-100 uses 16-bit words
    ///     DefaultNumericBase = NumericBase.Octal, // ND-100 convention
    ///     HasPrefixBytes = false,                 // No prefix instructions
    ///     StringTerminator = '\'',                // Quote-terminated strings
    ///     MaxInstructionSize = 1,                 // Always 1 word
    ///     EmbeddedDataPattern = EmbeddedDataPattern.JumpOverData
    /// )]
    /// public class ND100InstructionDecoder : IInstructionDecoder
    /// {
    ///     // Implementation...
    /// }
    /// </code>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public class ArchitectureMetadataAttribute : Attribute
    {
        /// <summary>
        /// Size of basic memory unit in bits.
        /// Default: 8 (byte-based architectures like x86, Z80, 6502, MC68K)
        ///
        /// Common Values:
        /// - 8: Byte-based CPUs (x86, Z80, 6502, MC68K, RISC-V)
        /// - 16: Word-based CPUs (ND-100, PDP-11)
        /// - 32: Word-based RISC (ARM, MIPS - though memory is still byte-addressable)
        ///
        /// Impact:
        /// - Affects how InstructionSize is interpreted
        /// - Affects memory segmentation granularity
        /// - Affects address arithmetic in disassembly
        /// </summary>
        public int WordSize { get; set; } = 8;

        /// <summary>
        /// Default numeric base for address/operand formatting.
        /// Default: Hexadecimal (most common for retro CPUs)
        ///
        /// Architecture Conventions:
        /// - Octal: ND-100, PDP-11 (mini/mainframe tradition)
        /// - Hexadecimal: x86, Z80, 6502, MC68K, RISC-V (microprocessor tradition)
        /// - Decimal: Rare, sometimes used for offsets
        ///
        /// Impact:
        /// - CodeAnalyzer formats addresses/operands in this base
        /// - Disassembly output follows architecture convention
        /// - Symbol names may include numeric suffixes in this base
        /// </summary>
        public NumericBase DefaultNumericBase { get; set; } = NumericBase.Hexadecimal;

        /// <summary>
        /// Whether architecture uses prefix bytes for instruction encoding.
        /// Default: false (most architectures have simple opcode structure)
        ///
        /// Prefix Byte Examples:
        /// - x86: REP, LOCK, segment override (0x26, 0x2E, 0x36, 0x3E, 0x64, 0x65, 0xF0, 0xF2, 0xF3)
        /// - Z80: CB, DD, ED, FD, DDCB, FDCB (instruction set extensions)
        /// - MC6809: 0x10, 0x11 (page 2/3 opcodes)
        ///
        /// Impact:
        /// - Affects instruction size calculation
        /// - May require special handling in disassembly
        /// - Affects opcode lookup strategy
        /// </summary>
        public bool HasPrefixBytes { get; set; } = false;

        /// <summary>
        /// String termination character for this architecture.
        /// Default: '\0' (null-terminated C-style strings)
        ///
        /// Architecture Conventions:
        /// - '\0' (null): x86, Z80, 6502, MC68K, RISC-V (C convention)
        /// - '\'' (quote): ND-100 (SINTRAN OS convention)
        /// - '$' (dollar): Some assemblers use $ as terminator
        /// - Length-prefixed: Pascal strings (not terminated, length byte at start)
        ///
        /// Impact:
        /// - DetectStringsInSegments() uses this to find string boundaries
        /// - Affects string extraction accuracy
        /// - Affects cross-reference generation for string constants
        /// </summary>
        public char StringTerminator { get; set; } = '\0';

        /// <summary>
        /// Maximum instruction size in memory units (bytes/words).
        /// Default: 15 (x86 maximum with all prefixes)
        ///
        /// Architecture Maximums:
        /// - 1: ND-100 (always single 16-bit word)
        /// - 2-3: PDP-11 (word + optional extension words)
        /// - 1-3: 6502 (opcode + 0-2 operand bytes)
        /// - 1-4: Z80 (opcode + optional prefix + operands)
        /// - 2-10: MC68K (word-aligned, variable extension words)
        /// - 4: RISC-V (fixed 32-bit instructions)
        /// - 15: x86 (worst case: prefixes + opcode + ModR/M + SIB + disp + immediate)
        ///
        /// Impact:
        /// - Safety check during instruction fetching
        /// - Buffer allocation for instruction decoding
        /// - Error detection for malformed code
        /// </summary>
        public int MaxInstructionSize { get; set; } = 15;

        /// <summary>
        /// Common pattern for embedded data within code segments.
        /// Default: None (most architectures separate code and data)
        ///
        /// Embedded Data Patterns:
        /// - None: Clean code/data separation (x86, RISC-V, most modern CPUs)
        /// - JumpOverData: Common in ND-100, PDP-11 (JMP *n; data; data; code)
        /// - BranchAround: ARM/Thumb literal pools (B +n; data; code)
        /// - TableFollowsCode: Jump tables immediately after code block
        ///
        /// Impact:
        /// - Affects memory segmentation strategy
        /// - Helps distinguish embedded data from unreachable code
        /// - Improves accuracy of EmbeddedData segment classification
        /// </summary>
        public EmbeddedDataPattern EmbeddedDataPattern { get; set; } = EmbeddedDataPattern.None;

        /// <summary>
        /// Byte order for multi-byte values.
        /// Default: LittleEndian (most common for retro CPUs)
        ///
        /// Endianness by Architecture:
        /// - Little Endian: x86, Z80, 6502, RISC-V (LSB first)
        /// - Big Endian: MC68K, ND-100, PDP-11 (MSB first)
        /// - Bi-Endian: ARM, MIPS, PowerPC (configurable)
        ///
        /// Impact:
        /// - Affects multi-byte operand interpretation
        /// - Affects address calculation in disassembly
        /// - Affects constant value extraction
        /// </summary>
        public Endianness ByteOrder { get; set; } = Endianness.LittleEndian;

        /// <summary>
        /// Default constructor with sensible defaults for most byte-based CPUs.
        /// </summary>
        public ArchitectureMetadataAttribute()
        {
        }
    }

    /// <summary>
    /// Common patterns for embedded data within code segments.
    /// Some architectures mix code and data, requiring special handling.
    /// </summary>
    public enum EmbeddedDataPattern
    {
        /// <summary>
        /// No embedded data - clean code/data separation.
        /// Most modern architectures (x86, RISC-V, ARM).
        /// </summary>
        None,

        /// <summary>
        /// Jump-over-data pattern: JMP *n; data; data; code
        /// Common in: ND-100, PDP-11, some assembly conventions.
        /// Analyzer detects unreachable instructions as embedded data.
        /// </summary>
        JumpOverData,

        /// <summary>
        /// Branch-around pattern: B +n; data; code
        /// Common in: ARM Thumb literal pools.
        /// Short branch skips over data pool.
        /// </summary>
        BranchAround,

        /// <summary>
        /// Table-follows-code pattern: code; JMP [table+offset]; table: .word addr1, addr2, ...
        /// Common in: Switch/case implementations, jump tables.
        /// Consecutive addresses immediately follow branch instruction.
        /// </summary>
        TableFollowsCode
    }

    /// <summary>
    /// Byte order for multi-byte values in memory.
    /// </summary>
    public enum Endianness
    {
        /// <summary>Little Endian: Least significant byte first (x86, Z80, 6502, RISC-V)</summary>
        LittleEndian,

        /// <summary>Big Endian: Most significant byte first (MC68K, ND-100, PDP-11)</summary>
        BigEndian
    }
}
