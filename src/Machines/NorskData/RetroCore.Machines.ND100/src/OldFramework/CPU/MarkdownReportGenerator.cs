//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using RetroCore.CPU.Base; using RetroCore.Debugger.Abstractions; using RetroCore.CPU.ND100.OldFramework.CPU; namespace RetroCore.Machines.ND100.OldFramework.CPU
{
    /// <summary>
    /// Generates comprehensive markdown reports from CodeAnalyzer results.
    /// Produces human-readable analysis documentation for developers and end users.
    /// </summary>
    public class MarkdownReportGenerator
    {
        #region Configuration

        /// <summary>
        /// Report generation options
        /// </summary>
        public class ReportOptions
        {
            /// <summary>Include full disassembly listing (can be very large)</summary>
            public bool IncludeFullDisassembly { get; set; } = true;

            /// <summary>Maximum instructions to include in disassembly (0 = unlimited)</summary>
            public int MaxDisassemblyLines { get; set; } = 5000;

            /// <summary>Include all symbols or limit count</summary>
            public int MaxSymbols { get; set; } = 500;

            /// <summary>Include basic block details</summary>
            public bool IncludeBasicBlocks { get; set; } = true;

            /// <summary>Maximum basic blocks to list (0 = unlimited)</summary>
            public int MaxBasicBlocks { get; set; } = 200;

            /// <summary>Include cross-reference listing</summary>
            public bool IncludeCrossReferences { get; set; } = true;

            /// <summary>Maximum cross-references to list</summary>
            public int MaxCrossReferences { get; set; } = 500;

            /// <summary>Include memory segment details</summary>
            public bool IncludeMemorySegments { get; set; } = true;

            /// <summary>Maximum segments to list</summary>
            public int MaxSegments { get; set; } = 100;

            /// <summary>Include detected strings</summary>
            public bool IncludeStrings { get; set; } = true;

            /// <summary>Include Mermaid control flow diagrams</summary>
            public bool IncludeMermaidDiagrams { get; set; } = true;

            /// <summary>Maximum nodes in Mermaid CFG diagram</summary>
            public int MaxMermaidNodes { get; set; } = 50;

            /// <summary>Maximum nodes in Mermaid call graph</summary>
            public int MaxCallGraphNodes { get; set; } = 30;

            /// <summary>Program/file name for report header</summary>
            public string ProgramName { get; set; } = "Unknown Program";

            /// <summary>Source file path (if known)</summary>
            public string SourceFilePath { get; set; } = "";

            /// <summary>CPU architecture name</summary>
            public string Architecture { get; set; } = "Unknown";

            /// <summary>Entry point address (if known)</summary>
            public uint? EntryPoint { get; set; }

            /// <summary>Additional metadata about the source</summary>
            public Dictionary<string, string> SourceMetadata { get; set; } = new Dictionary<string, string>();

            /// <summary>Numeric base for addresses</summary>
            public NumericBase AddressBase { get; set; } = NumericBase.Hexadecimal;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Generate markdown report and write to file.
        /// </summary>
        /// <param name="result">Analysis result to report on</param>
        /// <param name="outputPath">Path to write markdown file</param>
        /// <param name="options">Report generation options (null for defaults)</param>
        public static void WriteReport(AnalysisResult result, string outputPath, ReportOptions? options = null)
        {
            if (result == null)
                throw new ArgumentNullException(nameof(result));
            if (string.IsNullOrEmpty(outputPath))
                throw new ArgumentNullException(nameof(outputPath));

            options = options ?? new ReportOptions();

            string markdown = GenerateReport(result, options);
            File.WriteAllText(outputPath, markdown, Encoding.UTF8);
        }

        /// <summary>
        /// Generate markdown report as string.
        /// </summary>
        /// <param name="result">Analysis result to report on</param>
        /// <param name="options">Report generation options (null for defaults)</param>
        /// <returns>Complete markdown report</returns>
        public static string GenerateReport(AnalysisResult result, ReportOptions? options = null)
        {
            if (result == null)
                throw new ArgumentNullException(nameof(result));

            options = options ?? new ReportOptions();

            StringBuilder sb = new StringBuilder(65536); // Pre-allocate for large reports

            // Header
            WriteHeader(sb, result, options);

            // Executive Summary (with instruction classification at top)
            WriteSummary(sb, result, options);

            // Mermaid Control Flow Diagrams
            if (options.IncludeMermaidDiagrams)
            {
                WriteMermaidControlFlowGraph(sb, result, options);
                WriteMermaidCallGraph(sb, result, options);
            }

            // Symbols Table
            WriteSymbols(sb, result, options);

            // Basic Blocks
            if (options.IncludeBasicBlocks)
                WriteBasicBlocks(sb, result, options);

            // Control Flow Summary (detailed)
            WriteControlFlowSummary(sb, result);

            // Cross-References
            if (options.IncludeCrossReferences)
                WriteCrossReferences(sb, result, options);

            // Memory Segments
            if (options.IncludeMemorySegments)
                WriteMemorySegments(sb, result, options);

            // Detected Strings
            if (options.IncludeStrings)
                WriteDetectedStrings(sb, result);

            // Full Disassembly Listing
            if (options.IncludeFullDisassembly)
                WriteDisassemblyListing(sb, result, options);

            // Footer
            WriteFooter(sb);

            return sb.ToString();
        }

        #endregion

        #region Report Sections

        private static void WriteHeader(StringBuilder sb, AnalysisResult result, ReportOptions options)
        {
            sb.AppendLine("# Code Analysis Report");
            sb.AppendLine();
            sb.AppendLine($"**Program:** {options.ProgramName}");
            sb.AppendLine($"**Architecture:** {options.Architecture}");
            if (!string.IsNullOrEmpty(options.SourceFilePath))
                sb.AppendLine($"**Source File:** `{options.SourceFilePath}`");
            if (options.EntryPoint.HasValue)
                sb.AppendLine($"**Entry Point:** `{FormatAddress(options.EntryPoint.Value, options.AddressBase)}`");
            sb.AppendLine($"**Generated:** {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine();

            // Additional source metadata
            if (options.SourceMetadata.Count > 0)
            {
                sb.AppendLine("### Source Information");
                sb.AppendLine();
                foreach (var kvp in options.SourceMetadata)
                {
                    sb.AppendLine($"- **{kvp.Key}:** {kvp.Value}");
                }
                sb.AppendLine();
            }

            sb.AppendLine("---");
            sb.AppendLine();
        }

        private static void WriteSummary(StringBuilder sb, AnalysisResult result, ReportOptions options)
        {
            sb.AppendLine("## Executive Summary");
            sb.AppendLine();

            // Analysis overview table
            sb.AppendLine("### Analysis Overview");
            sb.AppendLine();
            sb.AppendLine("| Metric | Value |");
            sb.AppendLine("|--------|------:|");
            sb.AppendLine($"| Analysis Range | `{FormatAddress(result.StartAddress, options.AddressBase)}` - `{FormatAddress(result.EndAddress, options.AddressBase)}` |");
            sb.AppendLine($"| Total Size | {result.EndAddress - result.StartAddress:N0} bytes ({(result.EndAddress - result.StartAddress) / 1024.0:F1} KB) |");
            sb.AppendLine($"| Instructions Found | {result.Instructions.Count:N0} |");
            sb.AppendLine($"| Symbols Discovered | {result.Symbols.Count:N0} |");
            sb.AppendLine($"| Basic Blocks | {result.BasicBlocks.Count:N0} |");
            sb.AppendLine($"| Control Flow Edges | {result.ControlFlow.Count:N0} |");
            sb.AppendLine($"| Cross-References | {result.CrossReferences.Count:N0} |");
            sb.AppendLine($"| Reachable Addresses | {result.ReachableAddresses.Count:N0} |");
            sb.AppendLine($"| Data Addresses | {result.DataAddresses.Count:N0} |");
            sb.AppendLine($"| Memory Segments | {result.Segments.Count:N0} |");
            sb.AppendLine();

            // Instruction Classification (quick summary at top)
            WriteInstructionClassificationSummary(sb, result);
        }

        private static void WriteInstructionClassificationSummary(StringBuilder sb, AnalysisResult result)
        {
            sb.AppendLine("### Instruction Classification");
            sb.AppendLine();

            // Count instruction types using flags
            int callCount = 0;
            int returnCount = 0;
            int branchCount = 0;
            int jumpCount = 0;
            int loadCount = 0;
            int storeCount = 0;
            int stackCount = 0;
            int systemCount = 0;

            for (int i = 0; i < result.Instructions.Count; i++)
            {
                var inst = result.Instructions[i];
                InstructionFlags flags = inst.Flags;

                if ((flags & InstructionFlags.IsCallInstruction) != 0)
                    callCount++;
                if ((flags & InstructionFlags.IsReturnInstruction) != 0)
                    returnCount++;
                if ((flags & InstructionFlags.IsConditionalBranch) != 0)
                    branchCount++;
                if ((flags & InstructionFlags.IsControlInstruction) != 0 &&
                    (flags & InstructionFlags.IsCallInstruction) == 0 &&
                    (flags & InstructionFlags.IsReturnInstruction) == 0 &&
                    (flags & InstructionFlags.IsConditionalBranch) == 0)
                    jumpCount++;
                if ((flags & InstructionFlags.ReadsMemory) != 0)
                    loadCount++;
                if ((flags & InstructionFlags.WritesMemory) != 0)
                    storeCount++;
                if ((flags & InstructionFlags.IsStackInstruction) != 0)
                    stackCount++;
                // System/privileged instructions detected by instruction type
                if (inst.Type == InstructionType.System)
                    systemCount++;
            }

            sb.AppendLine("| Category | Count |");
            sb.AppendLine("|----------|------:|");
            sb.AppendLine($"| Call Instructions | {callCount:N0} |");
            sb.AppendLine($"| Return Instructions | {returnCount:N0} |");
            sb.AppendLine($"| Branch Instructions | {branchCount:N0} |");
            sb.AppendLine($"| Jump Instructions | {jumpCount:N0} |");
            sb.AppendLine($"| Memory Loads | {loadCount:N0} |");
            sb.AppendLine($"| Memory Stores | {storeCount:N0} |");
            sb.AppendLine($"| Stack Operations | {stackCount:N0} |");
            sb.AppendLine($"| System/Privileged | {systemCount:N0} |");
            sb.AppendLine();
        }

        private static void WriteInstructionClassification(StringBuilder sb, AnalysisResult result)
        {
            sb.AppendLine("## Instruction Classification");
            sb.AppendLine();

            // Count instruction types using flags
            int callCount = 0;
            int returnCount = 0;
            int branchCount = 0;
            int jumpCount = 0;
            int loadCount = 0;
            int storeCount = 0;
            int stackCount = 0;
            int arithmeticCount = 0;
            int systemCount = 0;
            int unknownCount = 0;

            for (int i = 0; i < result.Instructions.Count; i++)
            {
                var inst = result.Instructions[i];
                InstructionFlags flags = inst.Flags;

                if ((flags & InstructionFlags.IsCallInstruction) != 0)
                    callCount++;
                else if ((flags & InstructionFlags.IsReturnInstruction) != 0)
                    returnCount++;
                else if ((flags & InstructionFlags.IsConditionalBranch) != 0)
                    branchCount++;
                else if ((flags & InstructionFlags.IsControlInstruction) != 0)
                    jumpCount++;
                else if ((flags & InstructionFlags.ReadsMemory) != 0)
                    loadCount++;
                else if ((flags & InstructionFlags.WritesMemory) != 0)
                    storeCount++;
                else if ((flags & InstructionFlags.IsStackInstruction) != 0)
                    stackCount++;
                else if ((flags & InstructionFlags.AffectsFlags) != 0)
                    arithmeticCount++;
                else if (inst.Type == InstructionType.System)
                    systemCount++;
                else if (inst.Type == InstructionType.Unknown)
                    unknownCount++;
            }

            sb.AppendLine("### By Category");
            sb.AppendLine();
            sb.AppendLine("| Category | Count | Percentage |");
            sb.AppendLine("|----------|------:|-----------:|");

            int total = result.Instructions.Count;
            if (total > 0)
            {
                WriteClassificationRow(sb, "Call Instructions", callCount, total);
                WriteClassificationRow(sb, "Return Instructions", returnCount, total);
                WriteClassificationRow(sb, "Conditional Branches", branchCount, total);
                WriteClassificationRow(sb, "Unconditional Jumps", jumpCount, total);
                WriteClassificationRow(sb, "Memory Loads", loadCount, total);
                WriteClassificationRow(sb, "Memory Stores", storeCount, total);
                WriteClassificationRow(sb, "Stack Operations", stackCount, total);
                WriteClassificationRow(sb, "Arithmetic/Logic", arithmeticCount, total);
                WriteClassificationRow(sb, "System/Privileged", systemCount, total);
                WriteClassificationRow(sb, "Unknown/Other", unknownCount, total);
            }
            sb.AppendLine();

            // Instruction type distribution
            sb.AppendLine("### By Type");
            sb.AppendLine();
            Dictionary<InstructionType, int> typeCounts = new Dictionary<InstructionType, int>();
            for (int i = 0; i < result.Instructions.Count; i++)
            {
                InstructionType t = result.Instructions[i].Type;
                if (typeCounts.ContainsKey(t))
                    typeCounts[t]++;
                else
                    typeCounts[t] = 1;
            }

            sb.AppendLine("| Type | Count |");
            sb.AppendLine("|------|------:|");
            foreach (var kvp in typeCounts)
            {
                sb.AppendLine($"| {kvp.Key} | {kvp.Value:N0} |");
            }
            sb.AppendLine();
        }

        private static void WriteClassificationRow(StringBuilder sb, string category, int count, int total)
        {
            double pct = total > 0 ? (count * 100.0 / total) : 0;
            sb.AppendLine($"| {category} | {count:N0} | {pct:F1}% |");
        }

        private static void WriteSymbols(StringBuilder sb, AnalysisResult result, ReportOptions options)
        {
            sb.AppendLine("## Symbols");
            sb.AppendLine();

            if (result.Symbols.Count == 0)
            {
                sb.AppendLine("*No symbols discovered*");
                sb.AppendLine();
                return;
            }

            // Group symbols by type
            List<SymbolInfo> codeSymbols = new List<SymbolInfo>();
            List<SymbolInfo> dataSymbols = new List<SymbolInfo>();
            List<SymbolInfo> unknownSymbols = new List<SymbolInfo>();

            for (int i = 0; i < result.Symbols.Count; i++)
            {
                SymbolInfo sym = result.Symbols[i];
                switch (sym.Type)
                {
                    case SymbolType.Code:
                    case SymbolType.Text:
                        codeSymbols.Add(sym);
                        break;
                    case SymbolType.Data:
                    case SymbolType.Bss:
                    case SymbolType.Absolute:
                        dataSymbols.Add(sym);
                        break;
                    default:
                        unknownSymbols.Add(sym);
                        break;
                }
            }

            sb.AppendLine($"**Total Symbols:** {result.Symbols.Count:N0}");
            sb.AppendLine($"- Code/Function Symbols: {codeSymbols.Count:N0}");
            sb.AppendLine($"- Data Symbols: {dataSymbols.Count:N0}");
            sb.AppendLine($"- Unknown Symbols: {unknownSymbols.Count:N0}");
            sb.AppendLine();

            // Code symbols table
            if (codeSymbols.Count > 0)
            {
                sb.AppendLine("### Code Symbols (Functions/Labels)");
                sb.AppendLine();
                WriteSymbolTable(sb, codeSymbols, options);
            }

            // Data symbols table
            if (dataSymbols.Count > 0)
            {
                sb.AppendLine("### Data Symbols");
                sb.AppendLine();
                WriteSymbolTable(sb, dataSymbols, options);
            }
        }

        private static void WriteSymbolTable(StringBuilder sb, List<SymbolInfo> symbols, ReportOptions options)
        {
            sb.AppendLine("| Address | Name | Type | Size |");
            sb.AppendLine("|---------|------|------|-----:|");

            int limit = options.MaxSymbols > 0 && symbols.Count > options.MaxSymbols
                ? options.MaxSymbols
                : symbols.Count;

            for (int i = 0; i < limit; i++)
            {
                SymbolInfo sym = symbols[i];
                string addr = FormatAddress(sym.Address, options.AddressBase);
                string size = sym.Size > 0 ? sym.Size.ToString() : "-";
                sb.AppendLine($"| `{addr}` | {EscapeMarkdown(sym.Name)} | {sym.Type} | {size} |");
            }

            if (symbols.Count > limit)
            {
                sb.AppendLine($"| ... | *({symbols.Count - limit} more symbols)* | | |");
            }
            sb.AppendLine();
        }

        private static void WriteBasicBlocks(StringBuilder sb, AnalysisResult result, ReportOptions options)
        {
            sb.AppendLine("## Basic Blocks");
            sb.AppendLine();

            if (result.BasicBlocks.Count == 0)
            {
                sb.AppendLine("*No basic blocks identified*");
                sb.AppendLine();
                return;
            }

            sb.AppendLine($"**Total Basic Blocks:** {result.BasicBlocks.Count:N0}");
            sb.AppendLine();

            // Calculate statistics
            int totalInstructions = 0;
            int minSize = int.MaxValue;
            int maxSize = 0;
            for (int i = 0; i < result.BasicBlocks.Count; i++)
            {
                int count = result.BasicBlocks[i].Instructions.Count;
                totalInstructions += count;
                if (count < minSize) minSize = count;
                if (count > maxSize) maxSize = count;
            }

            double avgSize = result.BasicBlocks.Count > 0
                ? (double)totalInstructions / result.BasicBlocks.Count
                : 0;

            sb.AppendLine("### Statistics");
            sb.AppendLine();
            sb.AppendLine($"- Minimum Block Size: {minSize} instructions");
            sb.AppendLine($"- Maximum Block Size: {maxSize} instructions");
            sb.AppendLine($"- Average Block Size: {avgSize:F1} instructions");
            sb.AppendLine();

            // Block listing
            sb.AppendLine("### Block Listing");
            sb.AppendLine();
            sb.AppendLine("| # | Start | End | Instructions | Successors |");
            sb.AppendLine("|--:|-------|-----|-------------:|------------|");

            int limit = options.MaxBasicBlocks > 0 && result.BasicBlocks.Count > options.MaxBasicBlocks
                ? options.MaxBasicBlocks
                : result.BasicBlocks.Count;

            for (int i = 0; i < limit; i++)
            {
                BasicBlock block = result.BasicBlocks[i];
                string start = FormatAddress(block.Start, options.AddressBase);
                string end = FormatAddress(block.End, options.AddressBase);
                string successors = FormatSuccessors(block.Successors, options.AddressBase);
                sb.AppendLine($"| {i + 1} | `{start}` | `{end}` | {block.Instructions.Count} | {successors} |");
            }

            if (result.BasicBlocks.Count > limit)
            {
                sb.AppendLine($"| ... | | | *({result.BasicBlocks.Count - limit} more blocks)* | |");
            }
            sb.AppendLine();
        }

        private static string FormatSuccessors(List<uint> successors, NumericBase numBase)
        {
            if (successors.Count == 0)
                return "*none*";

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < successors.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('`');
                sb.Append(FormatAddress(successors[i], numBase));
                sb.Append('`');
            }
            return sb.ToString();
        }

        private static void WriteControlFlowSummary(StringBuilder sb, AnalysisResult result)
        {
            sb.AppendLine("## Control Flow Analysis");
            sb.AppendLine();

            if (result.ControlFlow.Count == 0)
            {
                sb.AppendLine("*No control flow edges identified*");
                sb.AppendLine();
                return;
            }

            // Count edge types
            Dictionary<ControlFlowType, int> edgeCounts = new Dictionary<ControlFlowType, int>();
            for (int i = 0; i < result.ControlFlow.Count; i++)
            {
                ControlFlowType t = result.ControlFlow[i].FlowType;
                if (edgeCounts.ContainsKey(t))
                    edgeCounts[t]++;
                else
                    edgeCounts[t] = 1;
            }

            sb.AppendLine("### Edge Type Distribution");
            sb.AppendLine();
            sb.AppendLine("| Edge Type | Count | Percentage |");
            sb.AppendLine("|-----------|------:|-----------:|");

            int total = result.ControlFlow.Count;
            foreach (var kvp in edgeCounts)
            {
                double pct = total > 0 ? (kvp.Value * 100.0 / total) : 0;
                sb.AppendLine($"| {kvp.Key} | {kvp.Value:N0} | {pct:F1}% |");
            }
            sb.AppendLine();
        }

        private static void WriteCrossReferences(StringBuilder sb, AnalysisResult result, ReportOptions options)
        {
            sb.AppendLine("## Cross-References");
            sb.AppendLine();

            if (result.CrossReferences.Count == 0)
            {
                sb.AppendLine("*No cross-references found*");
                sb.AppendLine();
                return;
            }

            // Count reference types
            Dictionary<ReferenceType, int> refCounts = new Dictionary<ReferenceType, int>();
            for (int i = 0; i < result.CrossReferences.Count; i++)
            {
                ReferenceType t = result.CrossReferences[i].RefType;
                if (refCounts.ContainsKey(t))
                    refCounts[t]++;
                else
                    refCounts[t] = 1;
            }

            sb.AppendLine("### Reference Type Distribution");
            sb.AppendLine();
            sb.AppendLine("| Reference Type | Count |");
            sb.AppendLine("|----------------|------:|");
            foreach (var kvp in refCounts)
            {
                sb.AppendLine($"| {kvp.Key} | {kvp.Value:N0} |");
            }
            sb.AppendLine();

            // Sample of cross-references
            sb.AppendLine("### Cross-Reference Listing");
            sb.AppendLine();
            sb.AppendLine("| From | To | Type |");
            sb.AppendLine("|------|----|----- |");

            int limit = options.MaxCrossReferences > 0 && result.CrossReferences.Count > options.MaxCrossReferences
                ? options.MaxCrossReferences
                : result.CrossReferences.Count;

            for (int i = 0; i < limit; i++)
            {
                CrossReference xref = result.CrossReferences[i];
                string from = FormatAddress(xref.From, options.AddressBase);
                string to = FormatAddress(xref.To, options.AddressBase);
                sb.AppendLine($"| `{from}` | `{to}` | {xref.RefType} |");
            }

            if (result.CrossReferences.Count > limit)
            {
                sb.AppendLine($"| ... | ... | *({result.CrossReferences.Count - limit} more)* |");
            }
            sb.AppendLine();
        }

        private static void WriteMemorySegments(StringBuilder sb, AnalysisResult result, ReportOptions options)
        {
            sb.AppendLine("## Memory Segments");
            sb.AppendLine();

            if (result.Segments.Count == 0)
            {
                sb.AppendLine("*No memory segments identified*");
                sb.AppendLine();
                return;
            }

            // Count segment types
            Dictionary<SegmentType, int> segCounts = new Dictionary<SegmentType, int>();
            Dictionary<SegmentType, uint> segSizes = new Dictionary<SegmentType, uint>();

            for (int i = 0; i < result.Segments.Count; i++)
            {
                MemorySegment seg = result.Segments[i];
                uint size = seg.EndAddress - seg.StartAddress + 1;

                if (segCounts.ContainsKey(seg.Type))
                {
                    segCounts[seg.Type]++;
                    segSizes[seg.Type] += size;
                }
                else
                {
                    segCounts[seg.Type] = 1;
                    segSizes[seg.Type] = size;
                }
            }

            sb.AppendLine("### Segment Type Summary");
            sb.AppendLine();
            sb.AppendLine("| Type | Count | Total Size |");
            sb.AppendLine("|------|------:|-----------:|");
            foreach (var kvp in segCounts)
            {
                uint totalSize = segSizes[kvp.Key];
                sb.AppendLine($"| {kvp.Key} | {kvp.Value:N0} | {totalSize:N0} bytes |");
            }
            sb.AppendLine();

            // Segment listing (condensed)
            sb.AppendLine("### Segment Listing");
            sb.AppendLine();
            sb.AppendLine("| Start | End | Type | Size |");
            sb.AppendLine("|-------|-----|------|-----:|");

            int limit = options.MaxSegments > 0 && result.Segments.Count > options.MaxSegments
                ? options.MaxSegments
                : result.Segments.Count;

            for (int i = 0; i < limit; i++)
            {
                MemorySegment seg = result.Segments[i];
                string start = FormatAddress(seg.StartAddress, options.AddressBase);
                string end = FormatAddress(seg.EndAddress, options.AddressBase);
                uint size = seg.EndAddress - seg.StartAddress + 1;
                sb.AppendLine($"| `{start}` | `{end}` | {seg.Type} | {size:N0} |");
            }

            if (result.Segments.Count > limit)
            {
                sb.AppendLine($"| ... | ... | ... | *({result.Segments.Count - limit} more)* |");
            }
            sb.AppendLine();
        }

        private static void WriteDetectedStrings(StringBuilder sb, AnalysisResult result)
        {
            sb.AppendLine("## Detected Strings");
            sb.AppendLine();

            // Collect all strings from all segments
            List<DetectedString> allStrings = new List<DetectedString>();
            for (int i = 0; i < result.Segments.Count; i++)
            {
                for (int j = 0; j < result.Segments[i].Strings.Count; j++)
                {
                    allStrings.Add(result.Segments[i].Strings[j]);
                }
            }

            if (allStrings.Count == 0)
            {
                sb.AppendLine("*No strings detected*");
                sb.AppendLine();
                return;
            }

            sb.AppendLine($"**Total Strings Found:** {allStrings.Count:N0}");
            sb.AppendLine();
            sb.AppendLine("| Address | Length | Content |");
            sb.AppendLine("|---------|-------:|---------|");

            int limit = allStrings.Count > 100 ? 100 : allStrings.Count;
            for (int i = 0; i < limit; i++)
            {
                DetectedString str = allStrings[i];
                string addr = $"0x{str.Address:X8}";
                string content = EscapeMarkdown(str.Content);
                if (content.Length > 60)
                    content = content.Substring(0, 57) + "...";
                sb.AppendLine($"| `{addr}` | {str.Length} | `{content}` |");
            }

            if (allStrings.Count > limit)
            {
                sb.AppendLine($"| ... | | *({allStrings.Count - limit} more strings)* |");
            }
            sb.AppendLine();
        }

        private static void WriteDisassemblyListing(StringBuilder sb, AnalysisResult result, ReportOptions options)
        {
            sb.AppendLine("## Disassembly Listing");
            sb.AppendLine();

            if (result.Instructions.Count == 0)
            {
                sb.AppendLine("*No instructions to display*");
                sb.AppendLine();
                return;
            }

            int limit = options.MaxDisassemblyLines > 0 && result.Instructions.Count > options.MaxDisassemblyLines
                ? options.MaxDisassemblyLines
                : result.Instructions.Count;

            sb.AppendLine($"*Showing {limit:N0} of {result.Instructions.Count:N0} instructions*");
            sb.AppendLine();
            sb.AppendLine("```asm");

            for (int i = 0; i < limit; i++)
            {
                AnalyzedInstruction inst = result.Instructions[i];

                // Check if this address has a symbol
                SymbolInfo sym = result.GetSymbolAt(inst.Address);
                if (sym != null && !string.IsNullOrEmpty(sym.Name))
                {
                    sb.AppendLine();
                    sb.AppendLine($"; === {sym.Name} ===");
                }

                // Format: ADDRESS: DISASSEMBLY
                string addr = FormatAddress(inst.Address, options.AddressBase);
                string disasm = !string.IsNullOrEmpty(inst.RawDisassembly)
                    ? inst.RawDisassembly
                    : "???";

                sb.AppendLine($"{addr}:  {disasm}");
            }

            sb.AppendLine("```");
            sb.AppendLine();

            if (result.Instructions.Count > limit)
            {
                sb.AppendLine($"*... {result.Instructions.Count - limit:N0} more instructions not shown*");
                sb.AppendLine();
            }
        }

        private static void WriteFooter(StringBuilder sb)
        {
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine("*Report generated by RetroCore CodeAnalyzer*");
            sb.AppendLine();
            sb.AppendLine("*https://github.com/RetroCoreLabs/RetroCore*");
        }

        #endregion

        #region Mermaid Diagrams

        /// <summary>
        /// Generate Mermaid control flow graph showing basic block connections
        /// </summary>
        private static void WriteMermaidControlFlowGraph(StringBuilder sb, AnalysisResult result, ReportOptions options)
        {
            sb.AppendLine("## Control Flow Graph");
            sb.AppendLine();

            if (result.BasicBlocks.Count == 0)
            {
                sb.AppendLine("*No control flow graph available*");
                sb.AppendLine();
                return;
            }

            int nodeLimit = options.MaxMermaidNodes > 0 ? options.MaxMermaidNodes : 50;
            int blockCount = result.BasicBlocks.Count < nodeLimit ? result.BasicBlocks.Count : nodeLimit;

            sb.AppendLine($"*Showing {blockCount} of {result.BasicBlocks.Count} basic blocks*");
            sb.AppendLine();
            sb.AppendLine("```mermaid");
            sb.AppendLine("flowchart TD");

            // Create a map of block start addresses to block indices for quick lookup
            Dictionary<uint, int> blockIndexMap = new Dictionary<uint, int>();
            for (int i = 0; i < blockCount; i++)
            {
                blockIndexMap[result.BasicBlocks[i].Start] = i;
            }

            // Generate nodes
            for (int i = 0; i < blockCount; i++)
            {
                BasicBlock block = result.BasicBlocks[i];
                string nodeId = $"B{i}";
                string startAddr = FormatAddress(block.Start, options.AddressBase);
                string endAddr = FormatAddress(block.End, options.AddressBase);
                int instCount = block.Instructions.Count;

                // Get first instruction mnemonic if available
                string firstInst = "";
                if (block.Instructions.Count > 0 && !string.IsNullOrEmpty(block.Instructions[0].RawDisassembly))
                {
                    firstInst = block.Instructions[0].RawDisassembly;
                    if (firstInst.Length > 20)
                        firstInst = firstInst.Substring(0, 17) + "...";
                    firstInst = EscapeMermaid(firstInst);
                }

                // Node shape based on block type
                string lastInstFlags = block.Instructions.Count > 0
                    ? block.Instructions[block.Instructions.Count - 1].Flags.ToString()
                    : "";

                bool isReturn = block.Instructions.Count > 0 &&
                    (block.Instructions[block.Instructions.Count - 1].Flags & InstructionFlags.IsReturnInstruction) != 0;
                bool isCall = block.Instructions.Count > 0 &&
                    (block.Instructions[block.Instructions.Count - 1].Flags & InstructionFlags.IsCallInstruction) != 0;
                bool isBranch = block.Instructions.Count > 0 &&
                    (block.Instructions[block.Instructions.Count - 1].Flags & InstructionFlags.IsConditionalBranch) != 0;

                if (isReturn)
                {
                    // Rounded box for return blocks
                    sb.AppendLine($"    {nodeId}([\"**{startAddr}**<br/>{instCount} instr<br/>RETURN\"])");
                }
                else if (isBranch)
                {
                    // Diamond for conditional branches
                    sb.AppendLine($"    {nodeId}{{\"**{startAddr}**<br/>{instCount} instr\"}}");
                }
                else if (isCall)
                {
                    // Subroutine shape for call blocks
                    sb.AppendLine($"    {nodeId}[[\"**{startAddr}**<br/>{instCount} instr<br/>CALL\"]]");
                }
                else
                {
                    // Regular box
                    sb.AppendLine($"    {nodeId}[\"**{startAddr}**<br/>{instCount} instr\"]");
                }
            }

            sb.AppendLine();

            // Generate edges
            for (int i = 0; i < blockCount; i++)
            {
                BasicBlock block = result.BasicBlocks[i];
                string sourceId = $"B{i}";

                for (int j = 0; j < block.Successors.Count; j++)
                {
                    uint targetAddr = block.Successors[j];
                    if (blockIndexMap.ContainsKey(targetAddr))
                    {
                        int targetIdx = blockIndexMap[targetAddr];
                        string targetId = $"B{targetIdx}";

                        // Determine edge style
                        bool isConditional = block.Instructions.Count > 0 &&
                            (block.Instructions[block.Instructions.Count - 1].Flags & InstructionFlags.IsConditionalBranch) != 0;

                        if (isConditional && j == 0)
                        {
                            // First successor is typically the taken branch
                            sb.AppendLine($"    {sourceId} -->|true| {targetId}");
                        }
                        else if (isConditional && j == 1)
                        {
                            // Second is fall-through
                            sb.AppendLine($"    {sourceId} -.->|false| {targetId}");
                        }
                        else
                        {
                            sb.AppendLine($"    {sourceId} --> {targetId}");
                        }
                    }
                }
            }

            sb.AppendLine("```");
            sb.AppendLine();

            if (result.BasicBlocks.Count > nodeLimit)
            {
                sb.AppendLine($"> **Note:** Only showing first {nodeLimit} basic blocks. Full graph has {result.BasicBlocks.Count} blocks.");
                sb.AppendLine();
            }
        }

        /// <summary>
        /// Generate Mermaid call graph showing function call relationships
        /// </summary>
        private static void WriteMermaidCallGraph(StringBuilder sb, AnalysisResult result, ReportOptions options)
        {
            sb.AppendLine("## Call Graph");
            sb.AppendLine();

            // Extract call relationships from control flow
            Dictionary<uint, List<uint>> callGraph = new Dictionary<uint, List<uint>>();
            HashSet<uint> allCalledAddresses = new HashSet<uint>();

            for (int i = 0; i < result.ControlFlow.Count; i++)
            {
                ControlFlowEdge edge = result.ControlFlow[i];
                if (edge.FlowType == ControlFlowType.Call && edge.To != 0)
                {
                    // Find which function the call is from (basic block containing the call)
                    uint callerBlock = 0;
                    for (int j = 0; j < result.BasicBlocks.Count; j++)
                    {
                        BasicBlock block = result.BasicBlocks[j];
                        if (edge.From >= block.Start && edge.From <= block.End)
                        {
                            callerBlock = block.Start;
                            break;
                        }
                    }

                    if (callerBlock != 0)
                    {
                        if (!callGraph.ContainsKey(callerBlock))
                            callGraph[callerBlock] = new List<uint>();

                        // Avoid duplicates
                        bool exists = false;
                        for (int k = 0; k < callGraph[callerBlock].Count; k++)
                        {
                            if (callGraph[callerBlock][k] == edge.To)
                            {
                                exists = true;
                                break;
                            }
                        }
                        if (!exists)
                        {
                            callGraph[callerBlock].Add(edge.To);
                            allCalledAddresses.Add(edge.To);
                        }
                    }
                }
            }

            if (callGraph.Count == 0)
            {
                sb.AppendLine("*No call relationships found*");
                sb.AppendLine();
                return;
            }

            int nodeLimit = options.MaxCallGraphNodes > 0 ? options.MaxCallGraphNodes : 30;

            // Collect unique nodes
            HashSet<uint> allNodes = new HashSet<uint>();
            foreach (var kvp in callGraph)
            {
                allNodes.Add(kvp.Key);
                for (int i = 0; i < kvp.Value.Count; i++)
                    allNodes.Add(kvp.Value[i]);
            }

            sb.AppendLine($"*Showing call relationships ({callGraph.Count} callers, {allCalledAddresses.Count} callees)*");
            sb.AppendLine();
            sb.AppendLine("```mermaid");
            sb.AppendLine("flowchart LR");

            // Create node mapping
            Dictionary<uint, string> nodeNames = new Dictionary<uint, string>();
            int nodeIndex = 0;
            foreach (uint addr in allNodes)
            {
                if (nodeIndex >= nodeLimit)
                    break;

                string nodeId = $"F{nodeIndex}";
                nodeNames[addr] = nodeId;

                // Get symbol name if available
                SymbolInfo sym = result.GetSymbolAt(addr);
                string label = sym != null && !string.IsNullOrEmpty(sym.Name)
                    ? EscapeMermaid(sym.Name)
                    : FormatAddress(addr, options.AddressBase);

                // Mark entry points differently
                bool isCallee = allCalledAddresses.Contains(addr);
                if (isCallee)
                {
                    sb.AppendLine($"    {nodeId}([{label}])");
                }
                else
                {
                    sb.AppendLine($"    {nodeId}[{label}]");
                }
                nodeIndex++;
            }

            sb.AppendLine();

            // Generate edges
            foreach (var kvp in callGraph)
            {
                if (!nodeNames.ContainsKey(kvp.Key))
                    continue;

                string callerId = nodeNames[kvp.Key];
                for (int i = 0; i < kvp.Value.Count; i++)
                {
                    uint calleeAddr = kvp.Value[i];
                    if (nodeNames.ContainsKey(calleeAddr))
                    {
                        string calleeId = nodeNames[calleeAddr];
                        sb.AppendLine($"    {callerId} --> {calleeId}");
                    }
                }
            }

            sb.AppendLine("```");
            sb.AppendLine();

            if (allNodes.Count > nodeLimit)
            {
                sb.AppendLine($"> **Note:** Only showing first {nodeLimit} nodes. Full call graph has {allNodes.Count} nodes.");
                sb.AppendLine();
            }
        }

        private static string EscapeMermaid(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            StringBuilder sb = new StringBuilder(text.Length + 8);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '"':
                        sb.Append("#quot;");
                        break;
                    case '<':
                        sb.Append("#lt;");
                        break;
                    case '>':
                        sb.Append("#gt;");
                        break;
                    case '&':
                        sb.Append("#amp;");
                        break;
                    case '[':
                    case ']':
                    case '(':
                    case ')':
                    case '{':
                    case '}':
                        sb.Append(' ');
                        break;
                    case '\n':
                    case '\r':
                        sb.Append(' ');
                        break;
                    default:
                        if (c >= 32 && c < 127)
                            sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        #endregion

        #region Helpers

        private static string FormatAddress(uint address, NumericBase numBase)
        {
            switch (numBase)
            {
                case NumericBase.Octal:
                    return Convert.ToString(address, 8).PadLeft(8, '0');
                case NumericBase.Decimal:
                    return address.ToString();
                case NumericBase.Hexadecimal:
                default:
                    return $"0x{address:X8}";
            }
        }

        private static string EscapeMarkdown(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            // Escape markdown special characters
            StringBuilder sb = new StringBuilder(text.Length + 16);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '|':
                        sb.Append("\\|");
                        break;
                    case '`':
                        sb.Append("\\`");
                        break;
                    case '*':
                        sb.Append("\\*");
                        break;
                    case '_':
                        sb.Append("\\_");
                        break;
                    case '[':
                        sb.Append("\\[");
                        break;
                    case ']':
                        sb.Append("\\]");
                        break;
                    case '\n':
                        sb.Append(" ");
                        break;
                    case '\r':
                        break;
                    case '\t':
                        sb.Append("    ");
                        break;
                    default:
                        if (c >= 32 && c < 127)
                            sb.Append(c);
                        else
                            sb.Append('.');
                        break;
                }
            }
            return sb.ToString();
        }

        #endregion
    }
}
