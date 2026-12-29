//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.CPU.Base; using RetroCore.Debugger.Abstractions; using RetroCore.CPU.ND100.OldFramework.CPU; namespace RetroCore.Machines.ND100.OldFramework.CPU
{
    /// <summary>
    /// Information about a resolved indirect jump or call.
    /// Combines static instruction location with runtime target resolution.
    /// </summary>
    public class ResolvedIndirect
    {
        /// <summary>
        /// Address of the indirect instruction (JMP (TABLE,X), CALL (VECTOR), etc.)
        /// </summary>
        public uint InstructionAddress { get; set; }

        /// <summary>
        /// Actual target address observed during execution
        /// </summary>
        public uint TargetAddress { get; set; }

        /// <summary>
        /// Number of times this indirect resolved to this target
        /// </summary>
        public int HitCount { get; set; } = 1;

        /// <summary>
        /// Type of indirect (jump, call, load, store)
        /// </summary>
        public string IndirectType { get; set; } = "Unknown";
    }

    /// <summary>
    /// Data access pattern for a specific instruction.
    /// Tracks actual memory addresses accessed by instructions with computed addressing.
    /// </summary>
    public class DataAccessPattern
    {
        /// <summary>
        /// Address of instruction performing data access
        /// </summary>
        public uint InstructionAddress { get; set; }

        /// <summary>
        /// All actual addresses accessed by this instruction during execution
        /// </summary>
        public HashSet<uint> AccessedAddresses { get; set; } = new HashSet<uint>();

        /// <summary>
        /// Access type (Read, Write, or both)
        /// </summary>
        public string AccessType { get; set; } = "Unknown";

        /// <summary>
        /// Total number of times this instruction executed
        /// </summary>
        public int ExecutionCount { get; set; }
    }

    /// <summary>
    /// Code coverage information from execution trace.
    /// </summary>
    public class CodeCoverageInfo
    {
        /// <summary>
        /// Addresses that were executed at least once
        /// </summary>
        public HashSet<uint> ExecutedAddresses { get; set; } = new HashSet<uint>();

        /// <summary>
        /// Execution count per address (hotspot analysis)
        /// </summary>
        public Dictionary<uint, int> ExecutionCounts { get; set; } = new Dictionary<uint, int>();

        /// <summary>
        /// Addresses that are reachable but were not executed
        /// </summary>
        public HashSet<uint> UnexecutedButReachable { get; set; } = new HashSet<uint>();

        /// <summary>
        /// Total instructions in analyzed region
        /// </summary>
        public int TotalInstructions { get; set; }

        /// <summary>
        /// Number of instructions executed
        /// </summary>
        public int ExecutedInstructions => ExecutedAddresses.Count;

        /// <summary>
        /// Code coverage percentage (0.0 - 100.0)
        /// </summary>
        public double CoveragePercentage
        {
            get
            {
                if (TotalInstructions == 0) return 0.0;
                return (ExecutedInstructions * 100.0) / TotalInstructions;
            }
        }

        /// <summary>
        /// Hot addresses (executed more than threshold times)
        /// </summary>
        public List<(uint address, int count)> GetHotspots(int threshold = 100)
        {
            var hotspots = new List<(uint, int)>();
            foreach (var kvp in ExecutionCounts)
            {
                if (kvp.Value >= threshold)
                    hotspots.Add((kvp.Key, kvp.Value));
            }
            // Sort by count descending
            hotspots.Sort((a, b) => b.Item2.CompareTo(a.Item2));
            return hotspots;
        }
    }

    /// <summary>
    /// Combined static and runtime analysis results.
    /// Merges CodeAnalyzer static analysis with execution trace data to provide
    /// complete program understanding including resolved indirect addressing.
    /// </summary>
    public class RuntimeAnalysisResult
    {
        /// <summary>
        /// Static analysis results from CodeAnalyzer
        /// </summary>
        public AnalysisResult StaticAnalysis { get; set; }

        /// <summary>
        /// Execution results with safety information
        /// </summary>
        public ExecutionResult ExecutionInfo { get; set; }

        /// <summary>
        /// Resolved indirect jump targets.
        /// Key: Indirect instruction address
        /// Value: Actual target addresses observed
        /// </summary>
        public Dictionary<uint, List<uint>> IndirectJumpTargets { get; set; } = new Dictionary<uint, List<uint>>();

        /// <summary>
        /// Resolved indirect call targets.
        /// Key: Indirect call instruction address
        /// Value: Actual target addresses observed
        /// </summary>
        public Dictionary<uint, List<uint>> IndirectCallTargets { get; set; } = new Dictionary<uint, List<uint>>();

        /// <summary>
        /// Data access patterns for instructions with computed addressing.
        /// Key: Instruction address
        /// Value: Pattern of addresses accessed
        /// </summary>
        public Dictionary<uint, DataAccessPattern> DataAccessPatterns { get; set; } = new Dictionary<uint, DataAccessPattern>();

        /// <summary>
        /// Code coverage information from execution
        /// </summary>
        public CodeCoverageInfo Coverage { get; set; } = new CodeCoverageInfo();

        /// <summary>
        /// All resolved indirect instructions (jumps + calls)
        /// </summary>
        public List<ResolvedIndirect> ResolvedIndirects { get; set; } = new List<ResolvedIndirect>();

        /// <summary>
        /// Get resolved target for indirect jump at address.
        /// Returns null if no resolution data available.
        /// </summary>
        public List<uint>? GetIndirectJumpTarget(uint jumpAddress)
        {
            if (IndirectJumpTargets.TryGetValue(jumpAddress, out var targets))
                return targets;
            return null;
        }

        /// <summary>
        /// Get resolved target for indirect call at address.
        /// Returns null if no resolution data available.
        /// </summary>
        public List<uint>? GetIndirectCallTarget(uint callAddress)
        {
            if (IndirectCallTargets.TryGetValue(callAddress, out var targets))
                return targets;
            return null;
        }

        /// <summary>
        /// Get data access pattern for instruction at address.
        /// Returns null if no pattern data available.
        /// </summary>
        public DataAccessPattern? GetDataAccessPattern(uint instructionAddress)
        {
            if (DataAccessPatterns.TryGetValue(instructionAddress, out var pattern))
                return pattern;
            return null;
        }

        /// <summary>
        /// Check if instruction at address was executed.
        /// </summary>
        public bool WasExecuted(uint address)
        {
            return Coverage.ExecutedAddresses.Contains(address);
        }

        /// <summary>
        /// Get execution count for address.
        /// Returns 0 if not executed.
        /// </summary>
        public int GetExecutionCount(uint address)
        {
            if (Coverage.ExecutionCounts.TryGetValue(address, out int count))
                return count;
            return 0;
        }

        /// <summary>
        /// Get summary statistics combining static and runtime analysis.
        /// </summary>
        public (int totalInstructions, int executed, double coverage, int indirectsResolved, int hotspots) GetSummary()
        {
            int totalInstructions = StaticAnalysis?.Instructions.Count ?? 0;
            int executed = Coverage.ExecutedInstructions;
            double coverage = Coverage.CoveragePercentage;
            int indirectsResolved = ResolvedIndirects.Count;
            int hotspots = Coverage.GetHotspots(100).Count;

            return (totalInstructions, executed, coverage, indirectsResolved, hotspots);
        }

        /// <summary>
        /// Compare static predictions with runtime reality.
        /// Returns differences between predicted and actual control flow.
        /// </summary>
        public List<(uint address, string prediction, string reality)> GetPredictionAccuracy()
        {
            var differences = new List<(uint, string, string)>();

            if (StaticAnalysis == null)
                return differences;

            // Compare static control flow predictions with actual execution
            for (int i = 0; i < StaticAnalysis.ControlFlow.Count; i++)
            {
                var edge = StaticAnalysis.ControlFlow[i];

                // Check if source instruction was executed
                if (!WasExecuted(edge.From))
                    continue;

                // For indirect jumps/calls, check if static prediction matches runtime
                var inst = StaticAnalysis.GetInstructionAt(edge.From);
                if (inst != null && (inst.Flags & InstructionFlags.UsesIndirectAddressing) != 0)
                {
                    var actualTargets = GetIndirectJumpTarget(edge.From) ?? GetIndirectCallTarget(edge.From);
                    if (actualTargets != null)
                    {
                        bool predicted = false;
                        for (int j = 0; j < actualTargets.Count; j++)
                        {
                            if (actualTargets[j] == edge.To)
                            {
                                predicted = true;
                                break;
                            }
                        }

                        if (!predicted && edge.To != 0)
                        {
                            differences.Add((
                                edge.From,
                                $"Predicted: 0x{edge.To:X4}",
                                $"Actual: 0x{actualTargets[0]:X4}"
                            ));
                        }
                    }
                }
            }

            return differences;
        }
    }
}
