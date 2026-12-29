//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.CPU.Base; using RetroCore.Debugger.Abstractions; using RetroCore.CPU.ND100.OldFramework.CPU; namespace RetroCore.Machines.ND100.OldFramework.CPU
{
    /// <summary>
    /// Advanced code analysis interface for static analysis, control flow graphs, and symbol discovery.
    /// Separate from IDisassembler which focuses on immediate disassembly for debugging/tracing.
    ///
    /// Use cases:
    /// - Building control flow graphs (CFG)
    /// - Symbol discovery and resolution
    /// - Cross-reference generation
    /// - Code vs data differentiation
    /// - Subroutine boundary detection
    /// - Constant table identification
    /// </summary>
    public interface ICodeAnalyzer
    {
        /// <summary>
        /// Analyze a range of memory addresses and return structured analysis results.
        /// This is a batch operation that performs deep analysis including:
        /// - Instruction disassembly with effective address calculation
        /// - Control flow edge detection
        /// - Symbol discovery
        /// - Cross-reference tracking
        /// </summary>
        /// <param name="startAddress">Starting address to analyze</param>
        /// <param name="endAddress">Ending address (exclusive)</param>
        /// <param name="existingSymbols">Optional pre-existing symbol table to use for resolution</param>
        /// <returns>Complete analysis results including instructions, symbols, CFG, and cross-references</returns>
        AnalysisResult Analyze(uint startAddress, uint endAddress, Dictionary<uint, SymbolInfo>? existingSymbols = null);

        /// <summary>
        /// Analyze single instruction and populate analysis result.
        /// Lighter-weight than full Analyze() - useful for incremental analysis.
        /// </summary>
        /// <param name="address">Address of instruction to analyze</param>
        /// <param name="existingSymbols">Optional symbol table for resolution</param>
        /// <returns>Analyzed instruction with metadata</returns>
        AnalyzedInstruction AnalyzeSingleInstruction(uint address, Dictionary<uint, SymbolInfo>? existingSymbols = null);

        /// <summary>
        /// Format analyzed instruction for display using specified formatting options.
        /// Supports octal/hex/decimal, symbol resolution, and effective address display.
        /// </summary>
        /// <param name="instruction">Analyzed instruction to format</param>
        /// <param name="options">Formatting options (numeric base, show EA, etc.)</param>
        /// <returns>Formatted disassembly string</returns>
        string FormatInstruction(AnalyzedInstruction instruction, DisassemblyFormatterOptions options);
    }
}
