//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Desktop.Debugger.Models;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>
    /// Everything the debugger's panels show, read from the machine at one moment. It is read where the machine may
    /// be read (under the engine's lock, or on the thread that talks to another program) and shown on the UI thread.
    /// A list that is null was not read and stays on the screen as it is.
    /// </summary>
    internal sealed class DebugPicture
    {
        /// <summary>Whether there is a machine.</summary>
        internal bool HasMachine;

        /// <summary>Whether it runs.</summary>
        internal bool Running;

        /// <summary>The machine's name.</summary>
        internal string Process = "(no machine)";

        /// <summary>The program counter.</summary>
        internal uint Pc;

        /// <summary>How many instructions the processor has finished; 0 for a machine in another program.</summary>
        internal long Instructions;

        /// <summary>How many stops had been told when this was read.</summary>
        internal int StopsTold;

        /// <summary>What was told about the stop this was read in, or null.</summary>
        internal RetroCore.Debugger.Dap.Protocol.Events.StoppedEventBody? Stop;

        /// <summary>How many stops and continues had been told when the reading began.</summary>
        internal int Changes;

        /// <summary>Why the processor itself says it stands still.</summary>
        internal string ProcessorStopReason = string.Empty;

        /// <summary>The registers.</summary>
        internal List<RegisterItem>? Registers;

        /// <summary>The code around the program counter.</summary>
        internal List<DisasmLineItem>? Disassembly;

        /// <summary>The breakpoints on instructions, those set on source lines included.</summary>
        internal List<BreakpointItem>? Breakpoints;

        /// <summary>The breakpoints on memory, I/O ports and registers.</summary>
        internal List<BreakpointItem>? Watchpoints;

        /// <summary>The call stack.</summary>
        internal List<StackFrameItem>? Stack;

        /// <summary>The source file of the current instruction, or null.</summary>
        internal string? SourcePath;

        /// <summary>The current line in <see cref="SourcePath"/>.</summary>
        internal int SourceLine;

        /// <summary>The memory dump.</summary>
        internal List<MemoryRowItem>? Memory;

        /// <summary>Whether the processor keeps its last instructions.</summary>
        internal bool Tracing;

        /// <summary>The state of the trace in words.</summary>
        internal string TraceStatus = string.Empty;

        /// <summary>The last instructions.</summary>
        internal List<TraceItem>? Trace;

        /// <summary>The watched expressions, in the order of the list on the screen.</summary>
        internal List<string>? WatchNames;

        /// <summary>Their values.</summary>
        internal List<string>? WatchValues;

        /// <summary>The processors.</summary>
        internal List<ThreadItem>? Threads;

        /// <summary>What the machine wrote on its console since the last time.</summary>
        internal string ConsoleOutput = string.Empty;
    }
}
