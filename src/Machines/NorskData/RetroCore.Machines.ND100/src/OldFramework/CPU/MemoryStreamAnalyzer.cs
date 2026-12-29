//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.Abstractions.Diagnostics;

using RetroCore.CPU.Base; using RetroCore.Debugger.Abstractions; using RetroCore.CPU.ND100.OldFramework.CPU; namespace RetroCore.Machines.ND100.OldFramework.CPU
{
    /// <summary>
    /// Analyzes MemoryStreamer events to extract runtime analysis data.
    /// Processes execution traces to resolve indirect addressing, build coverage maps,
    /// and track data access patterns.
    ///
    /// Key capabilities:
    /// - Resolve indirect jump/call targets
    /// - Track actual data access addresses
    /// - Build code coverage maps
    /// - Identify hot paths
    /// </summary>
    public class MemoryStreamAnalyzer
    {
        /// <summary>
        /// Process memory access events and merge with static analysis.
        /// </summary>
        /// <param name="staticAnalysis">Static analysis results from CodeAnalyzer</param>
        /// <param name="executionInfo">Execution results with captured events</param>
        /// <returns>Combined runtime analysis result</returns>
        public RuntimeAnalysisResult ProcessEvents(
            AnalysisResult staticAnalysis,
            ExecutionResult executionInfo)
        {
            var result = new RuntimeAnalysisResult
            {
                StaticAnalysis = staticAnalysis,
                ExecutionInfo = executionInfo
            };

            if (executionInfo.CapturedEvents.Length == 0)
                return result;

            // Process events in order
            ReadOnlySpan<MemoryAccessEvent> events = executionInfo.CapturedEvents.AsSpan();

            // Phase 1: Build execution trace and coverage
            BuildCoverageMap(staticAnalysis, events, result.Coverage);

            // Phase 2: Resolve indirect jumps and calls
            ResolveIndirectInstructions(staticAnalysis, events, result);

            // Phase 3: Track data access patterns
            TrackDataAccessPatterns(staticAnalysis, events, result);

            // Phase 4: Identify unexecuted but reachable code
            IdentifyUnexecutedCode(staticAnalysis, result);

            return result;
        }

        /// <summary>
        /// Build code coverage map from Execute events.
        /// </summary>
        private void BuildCoverageMap(AnalysisResult staticAnalysis, ReadOnlySpan<MemoryAccessEvent> events, CodeCoverageInfo coverage)
        {
            for (int i = 0; i < events.Length; i++)
            {
                if ((events[i].AccessType & MemoryAccessType.Execute) != 0)
                {
                    uint address = events[i].Address;
                    // Coverage is of the range that was asked for; a subroutine elsewhere is not in it.
                    if (staticAnalysis != null && (address < staticAnalysis.StartAddress || address >= staticAnalysis.EndAddress))
                        continue;
                    coverage.ExecutedAddresses.Add(address);

                    // Track execution count
                    if (coverage.ExecutionCounts.TryGetValue(address, out int count))
                        coverage.ExecutionCounts[address] = count + 1;
                    else
                        coverage.ExecutionCounts[address] = 1;
                }
            }
        }

        /// <summary>
        /// Resolve indirect jumps and calls by matching execution trace.
        /// </summary>
        private void ResolveIndirectInstructions(
            AnalysisResult staticAnalysis,
            ReadOnlySpan<MemoryAccessEvent> events,
            RuntimeAnalysisResult result)
        {
            if (staticAnalysis == null)
                return;

            // Find indirect instructions from static analysis
            var indirectInstructions = new List<AnalyzedInstruction>();
            for (int i = 0; i < staticAnalysis.Instructions.Count; i++)
            {
                var inst = staticAnalysis.Instructions[i];
                if ((inst.Flags & InstructionFlags.UsesIndirectAddressing) != 0 &&
                    ((inst.Flags & InstructionFlags.IsControlInstruction) != 0 ||
                     (inst.Flags & InstructionFlags.IsCallInstruction) != 0))
                {
                    indirectInstructions.Add(inst);
                }
            }

            // Process execution trace to find actual targets
            for (int i = 0; i < events.Length - 1; i++)
            {
                if ((events[i].AccessType & MemoryAccessType.Execute) == 0)
                    continue;

                uint currentPC = events[i].Address;

                // Check if this is an indirect instruction
                AnalyzedInstruction? indirectInst = null;
                for (int j = 0; j < indirectInstructions.Count; j++)
                {
                    if (indirectInstructions[j].Address == currentPC)
                    {
                        indirectInst = indirectInstructions[j];
                        break;
                    }
                }

                if (indirectInst == null)
                    continue;

                // Find next Execute event to determine actual target
                uint actualTarget = FindNextExecuteTarget(events, i + 1);
                if (actualTarget == 0)
                    continue;

                // Record resolved indirect
                bool isCall = (indirectInst.Flags & InstructionFlags.IsCallInstruction) != 0;

                if (isCall)
                {
                    AddResolvedTarget(result.IndirectCallTargets, currentPC, actualTarget);
                }
                else
                {
                    AddResolvedTarget(result.IndirectJumpTargets, currentPC, actualTarget);
                }

                // Add to resolved indirects list
                // (or count it when it went there before)
                ResolvedIndirect? before = null;
                for (int j = 0; j < result.ResolvedIndirects.Count && before == null; j++)
                {
                    ResolvedIndirect one = result.ResolvedIndirects[j];
                    if (one.InstructionAddress == currentPC && one.TargetAddress == actualTarget) before = one;
                }
                if (before != null)
                {
                    before.HitCount++;
                    continue;
                }
                result.ResolvedIndirects.Add(new ResolvedIndirect
                {
                    InstructionAddress = currentPC,
                    TargetAddress = actualTarget,
                    IndirectType = isCall ? "Call" : "Jump"
                });
            }
        }

        /// <summary>
        /// Track data access patterns for instructions with computed addressing.
        /// </summary>
        private void TrackDataAccessPatterns(
            AnalysisResult staticAnalysis,
            ReadOnlySpan<MemoryAccessEvent> events,
            RuntimeAnalysisResult result)
        {
            if (staticAnalysis == null)
                return;

            // Track current instruction address for correlating data access
            uint currentInstructionPC = 0;

            for (int i = 0; i < events.Length; i++)
            {
                var evt = events[i];

                // Execute events update current instruction
                if ((evt.AccessType & MemoryAccessType.Execute) != 0)
                {
                    currentInstructionPC = evt.Address;
                    continue;
                }

                // Read/Write events are data access for current instruction
                if ((evt.AccessType & (MemoryAccessType.Read | MemoryAccessType.Write)) != 0)
                {
                    if (currentInstructionPC == 0)
                        continue;

                    // Get or create pattern for this instruction
                    if (!result.DataAccessPatterns.TryGetValue(currentInstructionPC, out var pattern))
                    {
                        pattern = new DataAccessPattern
                        {
                            InstructionAddress = currentInstructionPC,
                            AccessType = DetermineAccessType(evt.AccessType)
                        };
                        result.DataAccessPatterns[currentInstructionPC] = pattern;
                    }

                    // Record accessed address
                    pattern.AccessedAddresses.Add(evt.Address);
                    pattern.ExecutionCount++;
                }
            }
        }

        /// <summary>
        /// Identify code that is reachable but was not executed.
        /// </summary>
        private void IdentifyUnexecutedCode(AnalysisResult staticAnalysis, RuntimeAnalysisResult result)
        {
            if (staticAnalysis == null)
                return;

            result.Coverage.TotalInstructions = staticAnalysis.Instructions.Count;

            // Find reachable but unexecuted code
            for (int i = 0; i < staticAnalysis.Instructions.Count; i++)
            {
                uint addr = staticAnalysis.Instructions[i].Address;

                if (staticAnalysis.ReachableAddresses.Contains(addr) &&
                    !result.Coverage.ExecutedAddresses.Contains(addr))
                {
                    result.Coverage.UnexecutedButReachable.Add(addr);
                }
            }
        }

        /// <summary>
        /// Find next Execute event in trace.
        /// </summary>
        private uint FindNextExecuteTarget(ReadOnlySpan<MemoryAccessEvent> events, int startIndex)
        {
            for (int i = startIndex; i < events.Length; i++)
            {
                if ((events[i].AccessType & MemoryAccessType.Execute) != 0)
                    return events[i].Address;
            }
            return 0;
        }

        /// <summary>
        /// Add resolved target to dictionary, handling duplicates.
        /// </summary>
        private void AddResolvedTarget(Dictionary<uint, List<uint>> targets, uint instructionAddr, uint targetAddr)
        {
            if (!targets.TryGetValue(instructionAddr, out var list))
            {
                list = new List<uint>();
                targets[instructionAddr] = list;
            }

            // Only add if not already present
            bool found = false;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == targetAddr)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
                list.Add(targetAddr);
        }

        /// <summary>
        /// Determine access type string from MemoryAccessType flags.
        /// </summary>
        private string DetermineAccessType(MemoryAccessType accessType)
        {
            bool reads = (accessType & MemoryAccessType.Read) != 0;
            bool writes = (accessType & MemoryAccessType.Write) != 0;

            if (reads && writes)
                return "Read/Write";
            if (reads)
                return "Read";
            if (writes)
                return "Write";

            return "Unknown";
        }
    }
}
