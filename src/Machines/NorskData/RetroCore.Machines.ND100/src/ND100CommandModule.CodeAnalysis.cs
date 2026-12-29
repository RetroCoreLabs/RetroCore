//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.ND100;
using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Machines.ND100.OldFramework.CPU;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// Code Analysis commands for the debugger console
    /// Provides static and hybrid (controlled execution) code analysis capabilities
    /// </content>
    /// <remarks>
    /// The old commands ANALYZE, AZ, ANALYZEH, AH, CFG, XREF, SYMBOLS, SYM, COVERAGE, HOTSPOTS,
    /// INDIRECT, DEADCODE, STRINGS, BLOCKS and AOPTS. The analysis itself is the old code
    /// (<see cref="CodeAnalyzer"/>), copied by the move tool. The old machine class kept the last
    /// result; here it is kept per machine by this module.
    /// </remarks>
    public sealed partial class ND100CommandModule
    {
        private const string NoAnalysisYet = "No analysis results available. Run analysis.run first.";

        // The last analysis of each machine.
        private static readonly ConditionalWeakTable<ND100Machine, AnalysisState> AnalysisStates = new();

        // ── Primary analysis commands ────────────────────────────────

        /// <summary>
        /// ANALYZE command - Perform static code analysis
        /// </summary>
        /// <param name="start">First address of the range.</param>
        /// <param name="end">Last address of the range.</param>
        /// <param name="execute">Also run the code, as the old ANALYZEH did.</param>
        /// <param name="max">With <paramref name="execute"/>: the most instructions to run.</param>
        /// <param name="ctx">Context.</param>
        [Command("analysis.run", Category = CommandCategories.Debugger, Description = "Read the code in an address range without running it: 'analysis.run START END'. With --execute it then RUNS the code from START to find more; only the program counter is put back after the run.", RequiresMachineThread = true)]
        public void AnalyzeStatic(
            [Arg(Name = "start", Description = "First address of the range.", Required = false)] string? start,
            [Arg(Name = "end", Description = "Last address of the range.", Required = false)] string? end,
            [Opt(Name = "execute", Description = "Also run the code from START, to find what only shows when it runs.")] bool execute,
            [Opt(Name = "max", Description = "With --execute: the most instructions to run. 100000 when not given.")] string? max,
            ICommandContext ctx)
        {
            if (execute)
            {
                AnalyzeHybrid(start, end, max, ctx);
                return;
            }
            if (!string.IsNullOrWhiteSpace(max))
            {
                ctx.Output.WriteError("analysis.run: --max only counts together with --execute");
                return;
            }

            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;
            AnalysisState state = AnalysisStates.GetOrCreateValue(machine);
            if (!InitializeCodeAnalyzer(machine, state, ctx)) return;

            // Parse arguments
            if (string.IsNullOrWhiteSpace(start) || string.IsNullOrWhiteSpace(end))
            {
                ctx.Output.WriteLine("Usage: analysis.run <start_addr> <end_addr> [--execute] [--max <instructions>]");
                ctx.Output.WriteLine("Example: analysis.run 0000 1000");
                return;
            }

            if (!TryParseAnalysisNumber(start, out uint startAddr, ctx)) return;
            if (!TryParseAnalysisNumber(end, out uint endAddr, ctx)) return;

            if (endAddr <= startAddr)
            {
                ctx.Output.WriteLine("End address must be greater than start address");
                return;
            }

            try
            {
                ctx.Output.WriteLine($"Performing static analysis from {FormatAnalysisAddress(startAddr)} to {FormatAnalysisAddress(endAddr)}...");

                // Perform static analysis
                state.LastStaticAnalysis = state.Analyzer!.Analyze(startAddr, endAddr, state.UserDefinedSymbols);

                // Wrap in RuntimeAnalysisResult for unified access
                state.LastHybridAnalysis = new RuntimeAnalysisResult
                {
                    StaticAnalysis = state.LastStaticAnalysis,
                };

                // Display results summary
                PrintAnalysisSummary(state.LastStaticAnalysis, ctx);

                // Check for limitations
                CheckForIndirectAddressing(state.LastStaticAnalysis, ctx);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError($"Analysis failed: {ex.Message}");
            }
        }

        /// <summary>
        /// ANALYZEH command - Perform hybrid analysis with controlled execution
        /// </summary>
        /// <param name="start">First address of the range; the run starts here.</param>
        /// <param name="end">Last address of the range.</param>
        /// <param name="maxInstructions">The most instructions to run; 100000 when not given.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// As the old command this RUNS the machine from the start address: memory, registers and
        /// cards change. Only the program counter is put back afterwards.
        /// </remarks>
        private static void AnalyzeHybrid(string? start, string? end, string? maxInstructions, ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;
            AnalysisState state = AnalysisStates.GetOrCreateValue(machine);
            if (!InitializeCodeAnalyzer(machine, state, ctx)) return;

            // Parse arguments
            if (string.IsNullOrWhiteSpace(start) || string.IsNullOrWhiteSpace(end))
            {
                ctx.Output.WriteLine("Usage: analysis.run <start_addr> <end_addr> --execute [--max <instructions>]");
                ctx.Output.WriteLine("Example: analysis.run 0000 1000 --execute --max 10000");
                return;
            }

            if (!TryParseAnalysisNumber(start, out uint startAddr, ctx)) return;
            if (!TryParseAnalysisNumber(end, out uint endAddr, ctx)) return;
            long max = 100000;
            if (!string.IsNullOrWhiteSpace(maxInstructions))
            {
                if (!TryParseAnalysisNumber(maxInstructions, out uint typedMax, ctx)) return;
                max = typedMax;
            }

            if (endAddr <= startAddr)
            {
                ctx.Output.WriteLine("End address must be greater than start address");
                return;
            }

            try
            {
                ctx.Output.WriteLine($"Performing hybrid analysis from {FormatAnalysisAddress(startAddr)} to {FormatAnalysisAddress(endAddr)}...");
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Max instructions: {max}"));

                // Save current machine state
                uint savedPC = machine.cpu.CpuRegisters.PC;

                // Configure execution options
                AnalysisExecutionOptions options = new AnalysisExecutionOptions
                {
                    MaxInstructions = max,
                    MemoryBounds = (startAddr, endAddr),
                    CaptureAllMemoryAccess = true,
                    ResolveIndirectTargets = true,
                    BuildCoverageMap = true,
                };

                // Perform hybrid analysis
                state.LastHybridAnalysis = state.Analyzer!.AnalyzeWithExecution(machine, startAddr, endAddr, options);

                state.LastStaticAnalysis = state.LastHybridAnalysis.StaticAnalysis;

                // Restore machine state
                machine.cpu.CpuRegisters.PC = savedPC;

                // Display results
                PrintHybridAnalysisSummary(state.LastHybridAnalysis, ctx);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError($"Hybrid analysis failed: {ex.Message}");
            }
        }

        // ── Analysis query commands ──────────────────────────────────

        /// <summary>
        /// CFG command - Display control flow graph
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("analysis.flow", Category = CommandCategories.Debugger, Description = "Show where control goes from each place, from the last analysis.", RequiresMachineThread = true)]
        public void ShowCfg(ICommandContext ctx)
        {
            AnalysisState? state = AnalysisWithResult(ctx);
            if (state == null) return;
            AnalysisResult analysis = state.LastStaticAnalysis!;

            ctx.Output.WriteLine("Control Flow Graph:");
            ctx.Output.WriteLine("==================");

            // Group edges by source for better display
            Dictionary<uint, List<ControlFlowEdge>> edgesBySource = new Dictionary<uint, List<ControlFlowEdge>>();
            List<uint> sources = new List<uint>();
            for (int i = 0; i < analysis.ControlFlow.Count; i++)
            {
                ControlFlowEdge edge = analysis.ControlFlow[i];
                if (!edgesBySource.TryGetValue(edge.From, out List<ControlFlowEdge>? group))
                {
                    group = new List<ControlFlowEdge>();
                    edgesBySource[edge.From] = group;
                    sources.Add(edge.From);
                }

                group.Add(edge);
            }

            sources.Sort();

            for (int s = 0; s < sources.Count; s++)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine($"{FormatAnalysisAddress(sources[s])}:");

                List<ControlFlowEdge> group = edgesBySource[sources[s]];
                for (int i = 0; i < group.Count; i++)
                {
                    ControlFlowEdge edge = group[i];
                    string targetStr = edge.To == 0 ? "RETURN" : FormatAnalysisAddress(edge.To);
                    string? symbol = GetAnalysisSymbolName(state, edge.To);

                    if (!string.IsNullOrEmpty(symbol))
                        targetStr = $"{targetStr} ({symbol})";

                    ctx.Output.WriteLine($"  -> {targetStr} [{edge.FlowType}]");
                }
            }

            ctx.Output.WriteLine("");
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Total edges: {analysis.ControlFlow.Count}"));
        }

        /// <summary>
        /// XREF command - Show cross-references for an address
        /// </summary>
        /// <param name="address">The address.</param>
        /// <param name="ctx">Context.</param>
        [Command("analysis.xref", Category = CommandCategories.Debugger, Description = "Show which places refer to an address and what it refers to, from the last analysis: 'analysis.xref ADDRESS'.", RequiresMachineThread = true)]
        public void ShowCrossRefs(
            [Arg(Name = "address", Description = "The address.", Required = false)] string? address,
            ICommandContext ctx)
        {
            AnalysisState? state = AnalysisWithResult(ctx);
            if (state == null) return;
            AnalysisResult analysis = state.LastStaticAnalysis!;

            if (string.IsNullOrWhiteSpace(address))
            {
                ctx.Output.WriteLine("Usage: analysis.xref <address>");
                return;
            }

            if (!TryParseAnalysisNumber(address, out uint addr, ctx)) return;

            ctx.Output.WriteLine($"Cross-references for {FormatAnalysisAddress(addr)}:");
            ctx.Output.WriteLine("=====================================");

            // References TO this address
            List<CrossReference> refsTo = new List<CrossReference>();
            // References FROM this address
            List<CrossReference> refsFrom = new List<CrossReference>();
            for (int i = 0; i < analysis.CrossReferences.Count; i++)
            {
                CrossReference xref = analysis.CrossReferences[i];
                if (xref.To == addr) refsTo.Add(xref);
                if (xref.From == addr) refsFrom.Add(xref);
            }

            SortInOrder(refsTo, CompareByFrom);
            SortInOrder(refsFrom, CompareByTo);

            if (refsTo.Count > 0)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Referenced BY:");
                for (int i = 0; i < refsTo.Count; i++)
                {
                    AnalyzedInstruction inst = analysis.GetInstructionAt(refsTo[i].From);
                    string instStr = inst?.RawDisassembly ?? "???";
                    ctx.Output.WriteLine($"  {FormatAnalysisAddress(refsTo[i].From)}: {instStr} [{refsTo[i].RefType}]");
                }
            }

            if (refsFrom.Count > 0)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("References TO:");
                for (int i = 0; i < refsFrom.Count; i++)
                {
                    string? symbol = GetAnalysisSymbolName(state, refsFrom[i].To);
                    string targetStr = FormatAnalysisAddress(refsFrom[i].To);
                    if (!string.IsNullOrEmpty(symbol))
                        targetStr = $"{targetStr} ({symbol})";

                    ctx.Output.WriteLine($"  {targetStr} [{refsFrom[i].RefType}]");
                }
            }

            if (refsTo.Count == 0 && refsFrom.Count == 0)
            {
                ctx.Output.WriteLine("  No cross-references found");
            }
        }

        /// <summary>
        /// SYMBOLS command - List all discovered symbols
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("analysis.symbols", Category = CommandCategories.Debugger, Description = "List the symbols the last analysis found.", RequiresMachineThread = true)]
        public void ShowAnalysisSymbols(ICommandContext ctx)
        {
            AnalysisState? state = AnalysisWithResult(ctx);
            if (state == null) return;

            List<SymbolInfo> symbols = new List<SymbolInfo>(state.LastStaticAnalysis!.Symbols);
            SortInOrder(symbols, CompareByAddress);

            ctx.Output.WriteLine("Discovered Symbols:");
            ctx.Output.WriteLine("==================");

            ctx.Output.WriteLine($"{"Address",-10} {"Name",-20} {"Type",-10} {"Size",-8}");
            ctx.Output.WriteLine(new string('-', 50));

            for (int i = 0; i < symbols.Count; i++)
            {
                SymbolInfo sym = symbols[i];
                string addrStr = FormatAnalysisAddress(sym.Address);
                string sizeStr = sym.Size > 0 ? sym.Size.ToString(CultureInfo.InvariantCulture) : "-";
                ctx.Output.WriteLine($"{addrStr,-10} {sym.Name,-20} {sym.Type,-10} {sizeStr,-8}");
            }

            ctx.Output.WriteLine("");
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Total symbols: {symbols.Count}"));

            // (The old command also listed "User-Defined Symbols" here. Nothing could put one in
            // that list: the old ADDSYM and DELSYM of the analysis were compiled out.)
        }

        /// <summary>
        /// COVERAGE command - Show code coverage from hybrid analysis
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("analysis.coverage", Category = CommandCategories.Debugger, Description = "Show how much of the analysed code the last 'analysis.run --execute' reached.", RequiresMachineThread = true)]
        public void ShowCoverage(ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;
            AnalysisState state = AnalysisStates.GetOrCreateValue(machine);

            if (state.LastHybridAnalysis?.Coverage == null)
            {
                ctx.Output.WriteLine("No coverage data available. Run analysis.run --execute first.");
                return;
            }

            CodeCoverageInfo coverage = state.LastHybridAnalysis.Coverage;

            ctx.Output.WriteLine("Code Coverage Analysis:");
            ctx.Output.WriteLine("======================");

            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Total instructions:     {coverage.TotalInstructions}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Executed instructions:  {coverage.ExecutedInstructions}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Coverage percentage:    {coverage.CoveragePercentage:F1}%"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Unexecuted reachable:   {coverage.UnexecutedButReachable.Count}"));

            if (coverage.UnexecutedButReachable.Count > 0 && coverage.UnexecutedButReachable.Count <= 20)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Unexecuted but reachable code:");
                List<uint> addresses = new List<uint>(coverage.UnexecutedButReachable);
                addresses.Sort();
                for (int i = 0; i < addresses.Count; i++)
                {
                    AnalyzedInstruction? inst = state.LastStaticAnalysis?.GetInstructionAt(addresses[i]);
                    string instStr = inst?.RawDisassembly ?? "???";
                    ctx.Output.WriteLine($"  {FormatAnalysisAddress(addresses[i])}: {instStr}");
                }
            }
        }

        /// <summary>
        /// HOTSPOTS command - Show execution hotspots
        /// </summary>
        /// <param name="threshold">How often a place must have run to be listed; 100 when not given.</param>
        /// <param name="ctx">Context.</param>
        [Command("analysis.hotspots", Category = CommandCategories.Debugger, Description = "Show the places the last 'analysis.run --execute' went through most often: 'analysis.hotspots [THRESHOLD]'.", RequiresMachineThread = true)]
        public void ShowHotspots(
            [Arg(Name = "threshold", Description = "How often a place must have run. 100 when not given.", Required = false)] string? threshold,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;
            AnalysisState state = AnalysisStates.GetOrCreateValue(machine);

            if (state.LastHybridAnalysis?.Coverage == null)
            {
                ctx.Output.WriteLine("No execution data available. Run analysis.run --execute first.");
                return;
            }

            int atLeast = 100;
            if (!string.IsNullOrWhiteSpace(threshold))
            {
                if (!TryParseAnalysisNumber(threshold, out uint typed, ctx)) return;
                atLeast = (int)typed;
            }

            List<(uint address, int count)> hotspots = state.LastHybridAnalysis.Coverage.GetHotspots(atLeast);

            if (hotspots.Count == 0)
            {
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"No hotspots found with threshold >= {atLeast} executions"));
                return;
            }

            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Execution Hotspots (>= {atLeast} executions):"));
            ctx.Output.WriteLine("==========================================");

            ctx.Output.WriteLine($"{"Address",-10} {"Count",-10} {"Instruction"}");
            ctx.Output.WriteLine(new string('-', 50));

            for (int i = 0; i < hotspots.Count; i++)
            {
                AnalyzedInstruction? inst = state.LastStaticAnalysis?.GetInstructionAt(hotspots[i].address);
                string instStr = inst?.RawDisassembly ?? "???";
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{FormatAnalysisAddress(hotspots[i].address),-10} {hotspots[i].count,-10} {instStr}"));
            }

            ctx.Output.WriteLine("");
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Total hotspots: {hotspots.Count}"));
        }

        /// <summary>
        /// INDIRECT command - Show resolved indirect jumps/calls
        /// </summary>
        /// <param name="address">The address of one indirect instruction; nothing lists all.</param>
        /// <param name="ctx">Context.</param>
        [Command("analysis.indirect", Category = CommandCategories.Debugger, Description = "Show where indirect jumps and calls went in the last 'analysis.run --execute': 'analysis.indirect [ADDRESS]'.", RequiresMachineThread = true)]
        public void ResolveIndirect(
            [Arg(Name = "address", Description = "The address of one indirect instruction. Nothing: all.", Required = false)] string? address,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;
            AnalysisState state = AnalysisStates.GetOrCreateValue(machine);

            if (state.LastHybridAnalysis == null)
            {
                ctx.Output.WriteLine("No analysis results available. Run analysis.run --execute first.");
                return;
            }

            RuntimeAnalysisResult hybrid = state.LastHybridAnalysis;

            if (string.IsNullOrWhiteSpace(address))
            {
                // Show all resolved indirects (no address argument provided)
                ctx.Output.WriteLine("All Resolved Indirect Instructions:");
                ctx.Output.WriteLine("===================================");

                if (hybrid.ResolvedIndirects.Count == 0)
                {
                    ctx.Output.WriteLine("No indirect instructions resolved. Try analysis.run --execute.");
                    return;
                }

                List<ResolvedIndirect> all = new List<ResolvedIndirect>(hybrid.ResolvedIndirects);
                SortInOrder(all, CompareByInstructionAddress);
                for (int i = 0; i < all.Count; i++)
                {
                    ctx.Output.WriteLine("");
                    ctx.Output.WriteLine($"{FormatAnalysisAddress(all[i].InstructionAddress)}: {all[i].IndirectType}");
                    ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  -> {FormatAnalysisAddress(all[i].TargetAddress)} (hit {all[i].HitCount} times)"));
                }
            }
            else
            {
                // Show specific indirect
                if (!TryParseAnalysisNumber(address, out uint addr, ctx)) return;

                List<uint>? jumpTargets = hybrid.GetIndirectJumpTarget(addr);
                List<uint>? callTargets = hybrid.GetIndirectCallTarget(addr);

                if (jumpTargets == null && callTargets == null)
                {
                    ctx.Output.WriteLine($"No indirect resolution data for {FormatAnalysisAddress(addr)}");
                    ctx.Output.WriteLine("Make sure this address has an indirect instruction and was run by analysis.run --execute");
                    return;
                }

                ctx.Output.WriteLine($"Indirect at {FormatAnalysisAddress(addr)}:");

                if (jumpTargets != null)
                {
                    ctx.Output.WriteLine("Jump targets:");
                    WriteIndirectTargets(state, jumpTargets, ctx);
                }

                if (callTargets != null)
                {
                    ctx.Output.WriteLine("Call targets:");
                    WriteIndirectTargets(state, callTargets, ctx);
                }
            }
        }

        /// <summary>
        /// DEADCODE command - Find unreachable code
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("analysis.deadcode", Category = CommandCategories.Debugger, Description = "List code in the analysed range that nothing reaches.", RequiresMachineThread = true)]
        public void FindDeadCode(ICommandContext ctx)
        {
            AnalysisState? state = AnalysisWithResult(ctx);
            if (state == null) return;
            AnalysisResult analysis = state.LastStaticAnalysis!;

            List<AnalyzedInstruction> deadCode = new List<AnalyzedInstruction>();
            for (int i = 0; i < analysis.Instructions.Count; i++)
            {
                if (!analysis.ReachableAddresses.Contains(analysis.Instructions[i].Address))
                    deadCode.Add(analysis.Instructions[i]);
            }

            SortInOrder(deadCode, CompareInstructionByAddress);

            if (deadCode.Count == 0)
            {
                ctx.Output.WriteLine("No dead code found - all instructions are reachable!");
                return;
            }

            ctx.Output.WriteLine("Unreachable Code (Dead Code):");
            ctx.Output.WriteLine("============================");

            // Group consecutive dead code addresses
            List<(uint start, uint end, int count, string first)> groups = new List<(uint start, uint end, int count, string first)>();
            uint groupStart = deadCode[0].Address;
            string groupFirst = deadCode[0].RawDisassembly;
            uint lastAddr = groupStart;
            int count = 1;

            for (int i = 1; i < deadCode.Count; i++)
            {
                if (deadCode[i].Address == lastAddr + deadCode[i - 1].Size)
                {
                    // Consecutive
                    lastAddr = deadCode[i].Address;
                    count++;
                }
                else
                {
                    // Gap - finish group
                    groups.Add((groupStart, lastAddr, count, groupFirst));
                    groupStart = deadCode[i].Address;
                    groupFirst = deadCode[i].RawDisassembly;
                    lastAddr = groupStart;
                    count = 1;
                }
            }

            groups.Add((groupStart, lastAddr, count, groupFirst));

            // Display groups
            for (int g = 0; g < groups.Count; g++)
            {
                if (groups[g].count == 1)
                {
                    ctx.Output.WriteLine($"  {FormatAnalysisAddress(groups[g].start)}: {groups[g].first}");
                }
                else
                {
                    ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {FormatAnalysisAddress(groups[g].start)} - {FormatAnalysisAddress(groups[g].end)}: {groups[g].count} instructions"));
                }
            }

            ctx.Output.WriteLine("");
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Total dead instructions: {deadCode.Count} ({deadCode.Count * 100.0 / analysis.Instructions.Count:F1}%)"));
        }

        /// <summary>
        /// STRINGS command - Find string literals
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("analysis.strings", Category = CommandCategories.Debugger, Description = "List the text strings the last analysis found in data.", RequiresMachineThread = true)]
        public void FindStrings(ICommandContext ctx)
        {
            AnalysisState? state = AnalysisWithResult(ctx);
            if (state == null) return;
            AnalysisResult analysis = state.LastStaticAnalysis!;

            List<DetectedString> allStrings = new List<DetectedString>();
            for (int s = 0; s < analysis.Segments.Count; s++)
            {
                // Text nobody refers to directly stands in the unused segments
                if (analysis.Segments[s].Type != SegmentType.Code)
                    allStrings.AddRange(analysis.Segments[s].Strings);
            }

            if (allStrings.Count == 0)
            {
                ctx.Output.WriteLine("No string literals found in data segments");
                return;
            }

            ctx.Output.WriteLine("Detected String Literals:");
            ctx.Output.WriteLine("========================");

            SortInOrder(allStrings, CompareStringByAddress);
            for (int i = 0; i < allStrings.Count; i++)
            {
                DetectedString str = allStrings[i];
                string content = str.Content;
                if (content.Length > 60)
                    content = content.Substring(0, 57) + "...";

                // Escape special characters for display
                content = content.Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");

                string terminator = str.IsNullTerminated ? "\\0" : "'";
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{FormatAnalysisAddress(str.Address)}: \"{content}\" [{str.Length} bytes, {terminator}]"));
            }

            ctx.Output.WriteLine("");
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Total strings found: {allStrings.Count}"));
        }

        /// <summary>
        /// BLOCKS command - Show basic blocks
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("analysis.blocks", Category = CommandCategories.Debugger, Description = "List the code blocks the last analysis found.", RequiresMachineThread = true)]
        public void ShowBasicBlocks(ICommandContext ctx)
        {
            AnalysisState? state = AnalysisWithResult(ctx);
            if (state == null) return;
            AnalysisResult analysis = state.LastStaticAnalysis!;

            if (analysis.BasicBlocks.Count == 0)
            {
                ctx.Output.WriteLine("No basic blocks found");
                return;
            }

            ctx.Output.WriteLine("Basic Blocks:");
            ctx.Output.WriteLine("============");

            List<BasicBlock> blocks = new List<BasicBlock>(analysis.BasicBlocks);
            SortInOrder(blocks, CompareBlockByStart);
            for (int b = 0; b < blocks.Count; b++)
            {
                BasicBlock block = blocks[b];
                string? symbol = GetAnalysisSymbolName(state, block.Start);
                string blockName = !string.IsNullOrEmpty(symbol) ? symbol : $"Block_{FormatAnalysisAddress(block.Start)}";

                ctx.Output.WriteLine("");
                ctx.Output.WriteLine($"{blockName}:");
                ctx.Output.WriteLine($"  Range: {FormatAnalysisAddress(block.Start)} - {FormatAnalysisAddress(block.End)}");
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Instructions: {block.Instructions.Count}"));

                if (block.Successors.Count > 0)
                {
                    ctx.Output.WriteLine("  Successors:");
                    for (int i = 0; i < block.Successors.Count; i++)
                    {
                        uint succ = block.Successors[i];
                        string? succSymbol = GetAnalysisSymbolName(state, succ);
                        string succStr = !string.IsNullOrEmpty(succSymbol)
                            ? $"{FormatAnalysisAddress(succ)} ({succSymbol})"
                            : FormatAnalysisAddress(succ);
                        ctx.Output.WriteLine($"    -> {succStr}");
                    }
                }

                // Note: Predecessors not available in current BasicBlock implementation
            }

            ctx.Output.WriteLine("");
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Total basic blocks: {analysis.BasicBlocks.Count}"));
        }

        // ── Analysis options ─────────────────────────────────────────

        /// <summary>
        /// AOPTS command - Show/set analysis options
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("analysis.options", Category = CommandCategories.Debugger, Description = "Show the state of the code analysis and its commands.", RequiresMachineThread = true)]
        public void AnalysisOptions(ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;
            AnalysisState state = AnalysisStates.GetOrCreateValue(machine);

            ctx.Output.WriteLine("Code Analysis Options:");
            ctx.Output.WriteLine("====================");

            ctx.Output.WriteLine($"CPU Architecture: {machine.cpu.GetType().Name}");
            ctx.Output.WriteLine($"Decoder Available: {(machine.cpu is CpuND100 ? "Yes" : "No")}");

            if (state.LastStaticAnalysis != null)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Last Analysis:");
                ctx.Output.WriteLine($"  Range: {FormatAnalysisAddress(state.LastStaticAnalysis.StartAddress)} - {FormatAnalysisAddress(state.LastStaticAnalysis.EndAddress)}");
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Instructions: {state.LastStaticAnalysis.Instructions.Count}"));
                ctx.Output.WriteLine($"  Type: {(state.LastHybridAnalysis?.ExecutionInfo != null ? "Hybrid" : "Static")}");
            }

            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("Supported CPUs:");
            ctx.Output.WriteLine("  ND-100, x86, Z80, MC68000, 8080, 6809, 6502");

            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("Analysis Commands:");
            ctx.Output.WriteLine("  analysis.run START END     - Static analysis");
            ctx.Output.WriteLine("  analysis.run ... --execute - Hybrid analysis with execution");
            ctx.Output.WriteLine("  analysis.flow              - Control flow graph");
            ctx.Output.WriteLine("  analysis.xref              - Cross-references");
            ctx.Output.WriteLine("  analysis.symbols           - Symbol list");
            ctx.Output.WriteLine("  analysis.coverage          - Code coverage");
            ctx.Output.WriteLine("  analysis.hotspots          - Execution hotspots");
            ctx.Output.WriteLine("  analysis.indirect          - Resolved indirects");
            ctx.Output.WriteLine("  analysis.deadcode          - Unreachable code");
            ctx.Output.WriteLine("  analysis.strings           - String literals");
            ctx.Output.WriteLine("  analysis.blocks            - Basic blocks");
        }

        // ── Helper methods ───────────────────────────────────────────

        /// <summary>
        /// Initialize or reinitialize the code analyzer for current CPU
        /// </summary>
        private static bool InitializeCodeAnalyzer(ND100Machine machine, AnalysisState state, ICommandContext ctx)
        {
            if (machine.cpu is not CpuND100 nd100 || nd100.disassembler == null)
            {
                ctx.Output.WriteLine($"No instruction decoder available for {machine.cpu.GetType().Name}");
                ctx.Output.WriteLine("Code analysis not supported for this CPU architecture yet.");
                return false;
            }

            try
            {
                state.Analyzer = new CodeAnalyzer(new ND100InstructionDecoder(nd100), machine.mem.Bus, nd100.disassembler);
                ctx.Output.WriteLine($"Code analyzer initialized for {machine.cpu.GetType().Name}");
                return true;
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError($"Failed to initialize code analyzer: {ex.Message}");
                return false;
            }
        }

        // The state of a machine that has an analysis result, or null after saying there is none.
        private AnalysisState? AnalysisWithResult(ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return null;
            AnalysisState state = AnalysisStates.GetOrCreateValue(machine);
            if (state.LastStaticAnalysis == null)
            {
                ctx.Output.WriteLine(NoAnalysisYet);
                return null;
            }

            return state;
        }

        /// <summary>
        /// Print analysis summary after static analysis
        /// </summary>
        private static void PrintAnalysisSummary(AnalysisResult result, ICommandContext ctx)
        {
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("Static Analysis Results:");
            ctx.Output.WriteLine("=======================");

            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Instructions found:     {result.Instructions.Count}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Reachable code:         {result.ReachableAddresses.Count} addresses"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Reachability:           {result.ReachableAddresses.Count * 100.0 / Math.Max(1, result.Instructions.Count):F1}%"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Symbols discovered:     {result.Symbols.Count}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Control flow edges:     {result.ControlFlow.Count}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Cross-references:       {result.CrossReferences.Count}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Basic blocks:           {result.BasicBlocks.Count}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Memory segments:        {result.Segments.Count}"));

            // Count segment types
            int codeSegs = 0;
            int dataSegs = 0;
            int unusedSegs = 0;
            for (int i = 0; i < result.Segments.Count; i++)
            {
                if (result.Segments[i].Type == SegmentType.Code) codeSegs++;
                else if (result.Segments[i].Type == SegmentType.Data) dataSegs++;
                else if (result.Segments[i].Type == SegmentType.Unused) unusedSegs++;
            }

            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Code segments:        {codeSegs}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Data segments:        {dataSegs}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Unused segments:      {unusedSegs}"));

            // Count instruction types
            int indirectCount = 0;
            int callCount = 0;
            int branchCount = 0;
            for (int i = 0; i < result.Instructions.Count; i++)
            {
                InstructionFlags flags = result.Instructions[i].Flags;
                if ((flags & InstructionFlags.UsesIndirectAddressing) != 0) indirectCount++;
                if ((flags & InstructionFlags.IsCallInstruction) != 0) callCount++;
                if ((flags & InstructionFlags.IsConditionalBranch) != 0) branchCount++;
            }

            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("Instruction Statistics:");
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Calls:                {callCount}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Conditional branches: {branchCount}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Indirect addressing:  {indirectCount}"));
        }

        /// <summary>
        /// Print hybrid analysis summary
        /// </summary>
        private static void PrintHybridAnalysisSummary(RuntimeAnalysisResult result, ICommandContext ctx)
        {
            // First print static analysis summary
            PrintAnalysisSummary(result.StaticAnalysis, ctx);

            // Then add hybrid-specific results
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("Hybrid Analysis Results:");
            ctx.Output.WriteLine("=======================");

            ctx.Output.WriteLine($"Execution status:       {result.ExecutionInfo.StopReason}");
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Instructions executed:  {result.ExecutionInfo.InstructionsExecuted}"));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Cycles consumed:        {result.ExecutionInfo.CyclesConsumed}"));
            ctx.Output.WriteLine($"Final PC:               {FormatAnalysisAddress(result.ExecutionInfo.FinalPC)}");

            if (result.Coverage != null)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Code Coverage:");
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Executed:             {result.Coverage.ExecutedInstructions}/{result.Coverage.TotalInstructions}"));
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Coverage:             {result.Coverage.CoveragePercentage:F1}%"));

                List<(uint address, int count)> hotspots = result.Coverage.GetHotspots(100);
                if (hotspots.Count > 0)
                {
                    ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Hotspots (>100):      {hotspots.Count} locations"));
                }
            }

            if (result.ResolvedIndirects.Count > 0)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Indirect Resolution:");
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Resolved indirects:   {result.ResolvedIndirects.Count}"));

                int jumpCount = result.IndirectJumpTargets.Count;
                int callCount = result.IndirectCallTargets.Count;
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Indirect jumps:       {jumpCount}"));
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Indirect calls:       {callCount}"));
            }

            if (result.DataAccessPatterns.Count > 0)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Data Access Patterns:");
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Tracked instructions: {result.DataAccessPatterns.Count}"));

                int totalAccesses = 0;
                foreach (KeyValuePair<uint, DataAccessPattern> pattern in result.DataAccessPatterns)
                {
                    totalAccesses += pattern.Value.AccessedAddresses.Count;
                }

                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  Total accesses:       {totalAccesses}"));
            }
        }

        /// <summary>
        /// Check for indirect addressing that needs hybrid analysis
        /// </summary>
        private static void CheckForIndirectAddressing(AnalysisResult result, ICommandContext ctx)
        {
            List<AnalyzedInstruction> indirectInstructions = new List<AnalyzedInstruction>();
            for (int i = 0; i < result.Instructions.Count; i++)
            {
                AnalyzedInstruction inst = result.Instructions[i];
                // Only jumps and calls: data read through a pointer has no target to look for.
                bool goesSomewhere = (inst.Flags & (InstructionFlags.IsCallInstruction | InstructionFlags.IsControlInstruction)) != 0;
                if (goesSomewhere && (inst.Flags & InstructionFlags.UsesIndirectAddressing) != 0 && inst.TargetAddresses.Count == 0)
                    indirectInstructions.Add(inst);
            }

            if (indirectInstructions.Count > 0)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"\u26a0 WARNING: {indirectInstructions.Count} unresolved indirect instructions found"));
                ctx.Output.WriteLine("Consider using analysis.run --execute to resolve indirect jumps/calls");

                // Show first few examples
                for (int i = 0; i < indirectInstructions.Count && i < 3; i++)
                {
                    ctx.Output.WriteLine($"  {FormatAnalysisAddress(indirectInstructions[i].Address)}: {indirectInstructions[i].RawDisassembly}");
                }

                if (indirectInstructions.Count > 3)
                {
                    ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  ... and {indirectInstructions.Count - 3} more"));
                }
            }
        }

        private static void WriteIndirectTargets(AnalysisState state, List<uint> targets, ICommandContext ctx)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                string? symbol = GetAnalysisSymbolName(state, targets[i]);
                string targetStr = FormatAnalysisAddress(targets[i]);
                if (!string.IsNullOrEmpty(symbol))
                    targetStr = $"{targetStr} ({symbol})";
                ctx.Output.WriteLine($"  -> {targetStr}");
            }
        }

        /// <summary>
        /// Get symbol name for address if available
        /// </summary>
        private static string? GetAnalysisSymbolName(AnalysisState state, uint address)
        {
            if (state.UserDefinedSymbols.TryGetValue(address, out SymbolInfo? userSymbol))
                return userSymbol.Name;

            SymbolInfo? symbol = state.LastStaticAnalysis?.GetSymbolAt(address);
            return symbol?.Name;
        }

        /// <summary>
        /// Format address according to CPU conventions for analysis output
        /// </summary>
        private static string FormatAnalysisAddress(uint address)
        {
            // The old CPU base class wrote an address with as many bytes as the address bus has
            // bits, divided by eight: 25 bits on the ND-100, so three bytes.
            return Numeric.Num2Str(address, len: 3);
        }

        // One number of an analysis command, in the number base of the prompt.
        private static bool TryParseAnalysisNumber(string text, out uint value, ICommandContext ctx)
        {
            if (Numeric.TryParseUInt32(text.Trim(), out value)) return true;
            ctx.Output.WriteError("'" + text.Trim() + "' is not a number");
            return false;
        }

        // Sorts and keeps the order of entries that compare equal, as the old code's sort did.
        private static void SortInOrder<T>(List<T> list, Comparison<T> compare)
        {
            for (int i = 1; i < list.Count; i++)
            {
                T item = list[i];
                int j = i - 1;
                while (j >= 0 && compare(list[j], item) > 0)
                {
                    list[j + 1] = list[j];
                    j--;
                }

                list[j + 1] = item;
            }
        }

        private static int CompareByFrom(CrossReference a, CrossReference b) => a.From.CompareTo(b.From);

        private static int CompareByTo(CrossReference a, CrossReference b) => a.To.CompareTo(b.To);

        private static int CompareByAddress(SymbolInfo a, SymbolInfo b) => a.Address.CompareTo(b.Address);

        private static int CompareByInstructionAddress(ResolvedIndirect a, ResolvedIndirect b) => a.InstructionAddress.CompareTo(b.InstructionAddress);

        private static int CompareInstructionByAddress(AnalyzedInstruction a, AnalyzedInstruction b) => a.Address.CompareTo(b.Address);

        private static int CompareStringByAddress(DetectedString a, DetectedString b) => a.Address.CompareTo(b.Address);

        private static int CompareBlockByStart(BasicBlock a, BasicBlock b) => a.Start.CompareTo(b.Start);

        private sealed class AnalysisState
        {
            public CodeAnalyzer? Analyzer;
            public AnalysisResult? LastStaticAnalysis;
            public RuntimeAnalysisResult? LastHybridAnalysis;

            // Always empty: nothing in the old program could add to it (see ShowAnalysisSymbols).
            public readonly Dictionary<uint, SymbolInfo> UserDefinedSymbols = new Dictionary<uint, SymbolInfo>();
        }
    }
}
