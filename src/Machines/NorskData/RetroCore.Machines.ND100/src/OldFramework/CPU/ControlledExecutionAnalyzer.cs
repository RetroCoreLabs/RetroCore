//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.ND100;

using RetroCore.CPU.Base; using RetroCore.Debugger.Abstractions; using RetroCore.CPU.ND100.OldFramework.CPU; namespace RetroCore.Machines.ND100.OldFramework.CPU
{
    /// <summary>
    /// Stop reason for controlled execution.
    /// Indicates why execution halted during analysis.
    /// </summary>
    public enum StopReason
    {
        Unknown,
        MaxInstructions,    // Reached instruction limit
        BreakpointHit,      // Hit breakpoint
        AddressBoundary,    // PC left valid memory region
        Crashed,            // Invalid opcode/CPU crash
        StopAddress,        // Reached specific stop address
        UserRequested       // Manual stop
    }

    /// <summary>
    /// Options for controlled execution during analysis.
    /// All safety limits to prevent infinite execution.
    /// </summary>
    public class AnalysisExecutionOptions
    {
        /// <summary>
        /// Maximum number of instructions to execute (default: 100,000)
        /// </summary>
        public long MaxInstructions { get; set; } = 100000;

        /// <summary>
        /// Stop execution when PC reaches this address
        /// </summary>
        public int? StopAtAddress { get; set; } = null;

        /// <summary>
        /// Valid memory region (start, end inclusive)
        /// Execution stops if PC leaves this range
        /// </summary>
        public (uint start, uint end)? MemoryBounds { get; set; } = null;

        /// <summary>
        /// Breakpoint addresses to set automatically
        /// </summary>
        public List<uint> BreakpointAddresses { get; set; } = new List<uint>();

        /// <summary>
        /// Capture all memory access (Read/Write/Execute) vs Execute-only
        /// </summary>
        public bool CaptureAllMemoryAccess { get; set; } = true;

        /// <summary>
        /// Resolve indirect jump/call targets from execution trace
        /// </summary>
        public bool ResolveIndirectTargets { get; set; } = true;

        /// <summary>
        /// Build code coverage map from execution
        /// </summary>
        public bool BuildCoverageMap { get; set; } = true;
    }

    /// <summary>
    /// Result of controlled execution with safety information.
    /// </summary>
    public class ExecutionResult
    {
        /// <summary>
        /// Final program counter when execution stopped
        /// </summary>
        public uint FinalPC { get; set; }

        /// <summary>
        /// Reason execution stopped
        /// </summary>
        public StopReason StopReason { get; set; }

        /// <summary>
        /// Number of instructions actually executed
        /// </summary>
        public long InstructionsExecuted { get; set; }

        /// <summary>
        /// Total CPU cycles consumed
        /// </summary>
        public ulong CyclesConsumed { get; set; }

        /// <summary>
        /// Captured memory access events from MemoryStreamer
        /// </summary>
        public MemoryAccessEvent[] CapturedEvents { get; set; } = Array.Empty<MemoryAccessEvent>();

        /// <summary>
        /// Number of events captured
        /// </summary>
        public int EventCount => CapturedEvents.Length;

        /// <summary>
        /// Was execution successful (no crash)?
        /// </summary>
        public bool Success => StopReason != StopReason.Crashed;
    }

    /// <summary>
    /// Controlled execution wrapper for code analysis.
    /// Provides safe execution with multiple stop conditions to prevent infinite loops.
    /// Integrates with MemoryStreamer to capture runtime data for static analysis enhancement.
    /// </summary>
    public class ControlledExecutionAnalyzer
    {
        private readonly ND100Machine _machine;
        private readonly CpuBase _cpu;
        // (old: List<AdvancedBreakpoint>, kept in the CPU's own break point manager. Here break
        // points belong to the debugger attached to the CPU, so for the length of the run this
        // class stands in front of that debugger with its own list of addresses.)
        private readonly List<uint> _temporaryBreakpoints = new List<uint>();
        private AnalysisBreakpoints? _analysisBreakpoints;

        // What the run did, in order: one Execute event per instruction with its address as the
        // program sees it, and after it the memory accesses of that instruction when a recorder is
        // attached to the bus (the recorder gives the address on the bus, in bytes).
        private readonly List<MemoryAccessEvent> _events = new List<MemoryAccessEvent>();
        private bool _opcodeReadIsNext;
        private bool _keepMemoryAccesses;

        // The memory recorder of the bus, when one is attached and it is the kind that keeps events.
        private MemoryStreamer? Streamer => _machine.mem.Bus.MemoryStreamer as MemoryStreamer;

        /// <summary>
        /// Create controlled execution analyzer for machine.
        /// </summary>
        /// <param name="machine">Machine to analyze</param>
        public ControlledExecutionAnalyzer(ND100Machine machine)
        {
            _machine = machine ?? throw new ArgumentNullException(nameof(machine));
            _cpu = machine.cpu ?? throw new InvalidOperationException("Machine has no CPU");
        }

        /// <summary>
        /// Execute code with safety controls for analysis purposes.
        /// Captures MemoryStreamer events to resolve indirect addressing.
        /// </summary>
        /// <param name="startPC">Starting program counter</param>
        /// <param name="options">Execution options with safety limits</param>
        /// <returns>Execution result with captured data</returns>
        public ExecutionResult ExecuteForAnalysis(uint startPC, AnalysisExecutionOptions options)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));

            // Validate start address
            if (!IsValidAddress(startPC, options.MemoryBounds))
                throw new ArgumentException($"Start address 0x{startPC:X4} is outside valid memory bounds");

            ulong startCycles = (ulong)_cpu.TotalCycles;
            long startInstructions = _cpu.TotalInstructionsExecuted;
            _events.Clear();
            _opcodeReadIsNext = false;
            _keepMemoryAccesses = options.CaptureAllMemoryAccess;
            StandInFrontOfTheDebugger();
            long instructionsExecuted = 0;

            try
            {
                // Set up boundary breakpoints if memory bounds specified
                if (options.MemoryBounds.HasValue)
                {
                    SetBoundaryBreakpoints(options.MemoryBounds.Value);
                }

                // Set user-requested breakpoints
                for (int i = 0; i < options.BreakpointAddresses.Count; i++)
                {
                    // (old: AdvancedBreakpoint.CreateTemporary(0, address, "Analysis breakpoint") with
                    // ID auto-assigned by BreakpointManager
                    // then added to the CPU's break point manager and to the list.)
                    AddTemporaryBreakpoint(options.BreakpointAddresses[i]);
                }

                // Enable MemoryStreamer if available
                if (Streamer != null)
                {
                    Streamer.IsEnabled = options.CaptureAllMemoryAccess;
                    Streamer.Clear();
                }

                // Execute with safety limits
                uint finalPC = _machine.Run(
                    address: startPC,
                    maxTicks: options.MaxInstructions,
                    exitOnVsync: false,
                    exitOnAudio: false,
                    stopAddress: options.StopAtAddress ?? -1,
                    IsStepping: false
                );

                // Determine why execution stopped
                StopReason stopReason = DetermineStopReason(finalPC, options);

                // Collect captured events
                MemoryAccessEvent[] events = CollectMemoryStreamEvents();

                // Calculate instructions executed (approximate from cycles)
                // (not from the cycles any more: the CPU counts its instructions, and that count is used)
                ulong cyclesConsumed = (ulong)_cpu.TotalCycles - startCycles;
                instructionsExecuted = _cpu.TotalInstructionsExecuted - startInstructions;

                return new ExecutionResult
                {
                    FinalPC = finalPC,
                    StopReason = stopReason,
                    InstructionsExecuted = instructionsExecuted,
                    CyclesConsumed = cyclesConsumed,
                    CapturedEvents = events
                };
            }
            finally
            {
                // Clean up temporary breakpoints
                CleanupTemporaryBreakpoints();

                // Disable MemoryStreamer to save performance
                if (Streamer != null)
                {
                    Streamer.IsEnabled = false;
                }
            }
        }

        /// <summary>
        /// Validate if address is within valid memory bounds.
        /// </summary>
        private bool IsValidAddress(uint address, (uint start, uint end)? bounds)
        {
            if (!bounds.HasValue)
                return true; // No bounds = all addresses valid

            return address >= bounds.Value.start && address <= bounds.Value.end;
        }

        /// <summary>
        /// Set breakpoints at memory boundaries to catch execution leaving valid region.
        /// </summary>
        private void SetBoundaryBreakpoints((uint start, uint end) bounds)
        {
            // Set breakpoint just outside the upper bound
            if (bounds.end < uint.MaxValue)
            {
                // (old: AdvancedBreakpoint.CreateTemporary(0, bounds.end + 1, "Memory boundary guard") with
                // ID auto-assigned by BreakpointManager
                // then added to the CPU's break point manager and to the list.)
                AddTemporaryBreakpoint(bounds.end + 1);
            }
        }

        /// <summary>
        /// Determine why execution stopped.
        /// </summary>
        private StopReason DetermineStopReason(uint finalPC, AnalysisExecutionOptions options)
        {
            // Check if crashed
            if ((_cpu.StopMode & StopMode.CRASHED) != 0)
                return StopReason.Crashed;

            // Check if hit breakpoint
            if (_analysisBreakpoints != null && _analysisBreakpoints.Hit)
                return StopReason.BreakpointHit;

            // Check if hit stop address
            if (options.StopAtAddress.HasValue && finalPC == options.StopAtAddress.Value)
                return StopReason.StopAddress;

            // Check if left memory bounds
            if (options.MemoryBounds.HasValue && !IsValidAddress(finalPC, options.MemoryBounds))
                return StopReason.AddressBoundary;

            // Otherwise assume max instructions reached
            return StopReason.MaxInstructions;
        }

        /// <summary>
        /// Collect captured memory access events from MemoryStreamer.
        /// </summary>
        private MemoryAccessEvent[] CollectMemoryStreamEvents()
        {
            TakeMemoryAccesses();
            return _events.ToArray();
        }

        // Moves what the recorder has into the list. It is done at every instruction, so the order
        // is right and the recorder's ring never runs over.
        private void TakeMemoryAccesses()
        {
            MemoryStreamer? streamer = Streamer;
            if (streamer == null || streamer.AvailableEvents == 0)
                return;

            // Collect all available events
            var before = streamer.OnEventsBatch;
            streamer.OnEventsBatch = (batch) =>
            {
                for (int i = 0; i < batch.Length; i++)
                {
                    // The CPU reads the instruction word first, once; that is no data access.
                    if (_opcodeReadIsNext && (batch[i].AccessType & MemoryAccessType.Read) != 0)
                    {
                        _opcodeReadIsNext = false;
                        continue;
                    }
                    _events.Add(batch[i]);
                }
            };
            streamer.ProcessEvents();
            streamer.OnEventsBatch = before;
        }

        // The CPU is about to run the instruction at this address.
        private void RecordInstruction(uint pc)
        {
            TakeMemoryAccesses();
            _events.Add(new MemoryAccessEvent(pc, 0, MemoryAccessType.Execute));
            _opcodeReadIsNext = _keepMemoryAccesses;
        }

        /// <summary>
        /// Clean up temporary breakpoints set for analysis.
        /// </summary>
        private void CleanupTemporaryBreakpoints()
        {
            // (old: each break point was taken out of the CPU's break point manager by its id.
            // Here the debugger that was attached before the run is put back.)
            if (_analysisBreakpoints != null)
            {
                _cpu.Debugger = _analysisBreakpoints.Before;
                _analysisBreakpoints = null;
            }
            _temporaryBreakpoints.Clear();
        }

        // Puts one address on the list of places the run stops at. The first one puts this class's
        // own break point check in front of the debugger that is attached to the CPU.
        private void AddTemporaryBreakpoint(uint address)
        {
            StandInFrontOfTheDebugger();
            _temporaryBreakpoints.Add(address);
        }

        private void StandInFrontOfTheDebugger()
        {
            if (_analysisBreakpoints == null)
            {
                _analysisBreakpoints = new AnalysisBreakpoints(this, _cpu.Debugger, _temporaryBreakpoints);
                _cpu.Debugger = _analysisBreakpoints;
            }
        }

        // Answers the CPU's question "stop here?" during an analysis run: yes at one of the
        // analysis addresses, otherwise whatever the debugger that was attached before says.
        private sealed class AnalysisBreakpoints : IDebuggerHost
        {
            private readonly ControlledExecutionAnalyzer _run;
            private readonly List<uint> _addresses;

            public AnalysisBreakpoints(ControlledExecutionAnalyzer run, IDebuggerHost? before, List<uint> addresses)
            {
                _run = run;
                Before = before;
                _addresses = addresses;
            }

            public IDebuggerHost? Before { get; }

            // True once the run was stopped by a break point, an analysis one or one of the user's.
            public bool Hit { get; private set; }

            public bool ShouldBreak(uint pc)
            {
                for (int i = 0; i < _addresses.Count; i++)
                {
                    if (_addresses[i] == pc)
                    {
                        Hit = true;
                        return true;
                    }
                }

                if (Before != null && Before.ShouldBreak(pc))
                {
                    Hit = true;
                    return true;
                }

                _run.RecordInstruction(pc);
                return false;
            }

            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
                Before?.OnInstructionExecuted(pc, flags);
            }
        }

        /// <summary>
        /// Get average cycles per instruction for this CPU (estimate).
        /// </summary>
        private int GetAverageCyclesPerInstruction()
        {
            // Most CPUs average 3-5 cycles per instruction
            // This is a rough estimate for instruction counting
            return 4;
        }
    }
}
