//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

using RetroCore.CPU.Base; using RetroCore.Debugger.Abstractions; namespace RetroCore.CPU.ND100.OldFramework.CPU
{
    #region Enums

    /// <summary>
    /// Numeric base for formatting addresses and operands.
    /// CPU-specific analyzers should default to architecture-appropriate base.
    /// </summary>
    public enum NumericBase
    {
        /// <summary>Octal (base 8) - default for ND-100, PDP-11</summary>
        Octal,
        /// <summary>Hexadecimal (base 16) - default for x86, 68K, Z80</summary>
        Hexadecimal,
        /// <summary>Decimal (base 10) - rarely used for addresses</summary>
        Decimal
    }

    /// <summary>
    /// High-level instruction classification for analysis purposes.
    /// Based on instruction behavior not CPU-specific opcode names.
    /// </summary>
    public enum InstructionType
    {
        Unknown,
        /// <summary>Load from memory to register (LDA, MOV r,[m], LD)</summary>
        Load,
        /// <summary>Store from register to memory (STA, MOV [m],r, ST)</summary>
        Store,
        /// <summary>Arithmetic operations (ADD, SUB, MUL, DIV)</summary>
        Arithmetic,
        /// <summary>Logical operations (AND, OR, XOR, NOT)</summary>
        Logical,
        /// <summary>Unconditional jump (JMP, BR, B)</summary>
        Jump,
        /// <summary>Conditional jump/branch (JZ, BEQ, Bcc)</summary>
        ConditionalJump,
        /// <summary>Subroutine call (CALL, JSR, BL, JAL)</summary>
        Call,
        /// <summary>Return from subroutine (RET, RTS, BX)</summary>
        Return,
        /// <summary>Shift/rotate operations (SHL, ROR, ASL)</summary>
        Shift,
        /// <summary>Comparison (CMP, TEST, BIT)</summary>
        Compare,
        /// <summary>Stack operations (PUSH, POP)</summary>
        Stack,
        /// <summary>I/O operations (IN, OUT, IOT)</summary>
        IO,
        /// <summary>System/privileged (HALT, INT, MON)</summary>
        System,
        /// <summary>No operation (NOP)</summary>
        Nop,
        /// <summary>Other/miscellaneous</summary>
        Misc
    }

    // Note: SymbolType enum is defined in CpuBase.cs (shared across all CPUs)

    /// <summary>
    /// Control flow edge types for CFG construction.
    /// </summary>
    public enum ControlFlowType
    {
        /// <summary>Sequential fall-through to next instruction</summary>
        Sequential,
        /// <summary>Unconditional jump</summary>
        Jump,
        /// <summary>Conditional jump (may or may not be taken)</summary>
        ConditionalJump,
        /// <summary>Subroutine call</summary>
        Call,
        /// <summary>Return from subroutine</summary>
        Return,
        /// <summary>Indirect jump (computed target)</summary>
        IndirectJump,
        /// <summary>Indirect call (computed target)</summary>
        IndirectCall
    }

    /// <summary>
    /// Cross-reference types for data flow analysis.
    /// </summary>
    public enum ReferenceType
    {
        /// <summary>Read from memory address</summary>
        Read,
        /// <summary>Write to memory address</summary>
        Write,
        /// <summary>Execute at address (jump/call target)</summary>
        Execute,
        /// <summary>Branch to address (conditional jump)</summary>
        Branch,
        /// <summary>Call to address</summary>
        Call
    }

    #endregion

    #region Options

    /// <summary>
    /// Formatting options for disassembly output.
    /// Controls numeric base, symbol resolution, and display details.
    /// </summary>
    public class DisassemblyFormatterOptions
    {
        /// <summary>Numeric base for addresses and immediates (default: Hexadecimal)</summary>
        public NumericBase DefaultBase { get; set; } = NumericBase.Hexadecimal;

        /// <summary>Show computed effective addresses in output</summary>
        public bool ShowEffectiveAddress { get; set; } = true;

        /// <summary>Resolve and display symbol names when available</summary>
        public bool ResolveSymbols { get; set; } = true;

        /// <summary>Show instruction bytes/opcodes in output</summary>
        public bool ShowInstructionBytes { get; set; } = false;

        /// <summary>Show cycle counts if available</summary>
        public bool ShowCycles { get; set; } = false;

        /// <summary>Pad address field to this width (0 = auto)</summary>
        public int AddressWidth { get; set; } = 0;
    }

    #endregion

    #region Core Data Structures

    /// <summary>
    /// Analyzed instruction with full metadata for code analysis.
    /// Generic across all CPU architectures.
    /// </summary>
    public class AnalyzedInstruction
    {
        /// <summary>Address where instruction is located</summary>
        public uint Address { get; set; }

        /// <summary>Size of instruction in bytes</summary>
        public uint Size { get; set; }

        /// <summary>Basic disassembly string (no symbols/EA)</summary>
        public string RawDisassembly { get; set; } = string.Empty;

        /// <summary>Advanced disassembly with symbols and effective addresses</summary>
        public string AdvancedDisassembly { get; set; } = string.Empty;

        /// <summary>Computed effective address (for memory operations)</summary>
        public uint? EffectiveAddress { get; set; }

        /// <summary>Resolved symbol name at effective address</summary>
        public string SymbolName { get; set; } = string.Empty;

        /// <summary>High-level instruction type classification</summary>
        public InstructionType Type { get; set; } = InstructionType.Unknown;

        /// <summary>Generic instruction flags (call, return, control flow, etc.)</summary>
        public InstructionFlags Flags { get; set; } = InstructionFlags.None;

        /// <summary>Possible control flow target addresses (jumps, calls)</summary>
        public List<uint> TargetAddresses { get; set; } = new List<uint>();

        /// <summary>Memory addresses referenced by this instruction (loads, stores)</summary>
        public List<uint> ReferencedData { get; set; } = new List<uint>();

        /// <summary>Raw instruction bytes (for display)</summary>
        public byte[] InstructionBytes { get; set; } = new byte[0];

        /// <summary>Cycle count (CPU-specific, 0 if unknown)</summary>
        public int Cycles { get; set; }
    }

    /// <summary>
    /// Symbol information discovered or resolved during analysis.
    /// </summary>
    public class SymbolInfo
    {
        /// <summary>Address where symbol is located</summary>
        public uint Address { get; set; }

        /// <summary>Symbol name (user-defined or auto-generated)</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Symbol type classification</summary>
        public SymbolType Type { get; set; } = SymbolType.Unknown;

        /// <summary>Size of symbol in bytes (0 if unknown)</summary>
        public uint Size { get; set; }

        /// <summary>Optional comment or description</summary>
        public string Comment { get; set; } = string.Empty;
    }

    /// <summary>
    /// Control flow graph edge connecting instructions.
    /// </summary>
    public class ControlFlowEdge
    {
        /// <summary>Source instruction address</summary>
        public uint From { get; set; }

        /// <summary>Target instruction address (0 for returns)</summary>
        public uint To { get; set; }

        /// <summary>Type of control flow</summary>
        public ControlFlowType FlowType { get; set; }
    }

    /// <summary>
    /// Cross-reference linking instructions to memory locations.
    /// </summary>
    public class CrossReference
    {
        /// <summary>Instruction address that makes the reference</summary>
        public uint From { get; set; }

        /// <summary>Memory address being referenced</summary>
        public uint To { get; set; }

        /// <summary>Type of reference (read, write, execute, etc.)</summary>
        public ReferenceType RefType { get; set; }
    }

    /// <summary>
    /// Memory segment classification for reachability analysis.
    /// </summary>
    public enum SegmentType
    {
        /// <summary>Unknown or unanalyzed region</summary>
        Unknown,
        /// <summary>Executable code (reachable)</summary>
        Code,
        /// <summary>Data (referenced by instructions)</summary>
        Data,
        /// <summary>Unreachable or unused memory</summary>
        Unused,
        /// <summary>Embedded data within code segment (e.g., ND-100 JMP skip pattern)</summary>
        EmbeddedData
    }

    /// <summary>
    /// Memory segment with classification and data type information.
    /// </summary>
    public class MemorySegment
    {
        /// <summary>Start address of segment</summary>
        public uint StartAddress { get; set; }

        /// <summary>End address of segment (inclusive)</summary>
        public uint EndAddress { get; set; }

        /// <summary>Segment type classification</summary>
        public SegmentType Type { get; set; }

        /// <summary>Raw data bytes in this segment</summary>
        public List<byte> Data { get; set; } = new List<byte>();

        /// <summary>Detected ASCII strings in this segment</summary>
        public List<DetectedString> Strings { get; set; } = new List<DetectedString>();

        /// <summary>Formatted data representation (hex dump, words, etc.)</summary>
        public string FormattedData { get; set; } = string.Empty;
    }

    /// <summary>
    /// Detected ASCII string in memory.
    /// </summary>
    public class DetectedString
    {
        /// <summary>Address where string starts</summary>
        public uint Address { get; set; }

        /// <summary>Length in bytes</summary>
        public uint Length { get; set; }

        /// <summary>String content</summary>
        public string Content { get; set; } = string.Empty;

        /// <summary>Is null-terminated?</summary>
        public bool IsNullTerminated { get; set; }
    }

    /// <summary>
    /// Complete analysis result containing all discovered metadata.
    /// Generic across all CPU architectures.
    /// </summary>
    public class AnalysisResult
    {
        /// <summary>All analyzed instructions in address order</summary>
        public List<AnalyzedInstruction> Instructions { get; } = new List<AnalyzedInstruction>();

        /// <summary>Discovered or confirmed symbols</summary>
        public List<SymbolInfo> Symbols { get; } = new List<SymbolInfo>();

        /// <summary>Control flow graph edges</summary>
        public List<ControlFlowEdge> ControlFlow { get; } = new List<ControlFlowEdge>();

        /// <summary>Cross-references for data flow analysis</summary>
        public List<CrossReference> CrossReferences { get; } = new List<CrossReference>();

        /// <summary>Basic blocks (straight-line code sequences)</summary>
        public List<BasicBlock> BasicBlocks { get; } = new List<BasicBlock>();

        /// <summary>Memory segments with classification (code, data, unused)</summary>
        public List<MemorySegment> Segments { get; } = new List<MemorySegment>();

        /// <summary>Addresses that are reachable via control flow</summary>
        public HashSet<uint> ReachableAddresses { get; } = new HashSet<uint>();

        /// <summary>Addresses that are referenced for data access</summary>
        public HashSet<uint> DataAddresses { get; } = new HashSet<uint>();

        /// <summary>Address range analyzed (start address)</summary>
        public uint StartAddress { get; set; }

        /// <summary>Address range analyzed (end address, exclusive)</summary>
        public uint EndAddress { get; set; }

        /// <summary>
        /// Get instruction at specific address.
        /// Returns null if address not in analyzed range.
        /// </summary>
        public AnalyzedInstruction GetInstructionAt(uint address)
        {
            for (int i = 0; i < Instructions.Count; i++)
            {
                if (Instructions[i].Address == address)
                    return Instructions[i];
            }
            return null;
        }

        /// <summary>
        /// Get symbol at specific address.
        /// Returns null if no symbol at address.
        /// </summary>
        public SymbolInfo GetSymbolAt(uint address)
        {
            for (int i = 0; i < Symbols.Count; i++)
            {
                if (Symbols[i].Address == address)
                    return Symbols[i];
            }
            return null;
        }

        /// <summary>
        /// Get all control flow edges originating from address.
        /// </summary>
        public List<ControlFlowEdge> GetEdgesFrom(uint address)
        {
            List<ControlFlowEdge> result = new List<ControlFlowEdge>();
            for (int i = 0; i < ControlFlow.Count; i++)
            {
                if (ControlFlow[i].From == address)
                    result.Add(ControlFlow[i]);
            }
            return result;
        }

        /// <summary>
        /// Get all control flow edges targeting address.
        /// </summary>
        public List<ControlFlowEdge> GetEdgesTo(uint address)
        {
            List<ControlFlowEdge> result = new List<ControlFlowEdge>();
            for (int i = 0; i < ControlFlow.Count; i++)
            {
                if (ControlFlow[i].To == address)
                    result.Add(ControlFlow[i]);
            }
            return result;
        }

        /// <summary>
        /// Get all cross-references from instruction at address.
        /// </summary>
        public List<CrossReference> GetReferencesFrom(uint address)
        {
            List<CrossReference> result = new List<CrossReference>();
            for (int i = 0; i < CrossReferences.Count; i++)
            {
                if (CrossReferences[i].From == address)
                    result.Add(CrossReferences[i]);
            }
            return result;
        }

        /// <summary>
        /// Get all cross-references to memory address.
        /// </summary>
        public List<CrossReference> GetReferencesTo(uint address)
        {
            List<CrossReference> result = new List<CrossReference>();
            for (int i = 0; i < CrossReferences.Count; i++)
            {
                if (CrossReferences[i].To == address)
                    result.Add(CrossReferences[i]);
            }
            return result;
        }
    }

    #endregion
}
