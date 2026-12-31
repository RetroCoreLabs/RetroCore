//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Protocol.Constants
{
    /// <summary>
    /// Canonical DAP command names as they appear on the wire. Constants (not an
    /// enum) because string comparisons happen in the dispatch hot path and
    /// <see cref="string"/> avoids the boxing that an enum-to-string conversion
    /// would require.
    /// </summary>
    /// <remarks>
    /// Sourced from the Microsoft DAP spec
    /// (<see href="https://microsoft.github.io/debug-adapter-protocol/specification"/>),
    /// with additions to match the <c>libdap</c> reference library — the three
    /// <c>console*</c> and <c>symbolList</c> commands are ecosystem-custom
    /// extensions used by <c>libdap</c> consumers (e.g., the ND-100 emulator).
    /// </remarks>
    public static class DapCommands
    {
        // ── Session management ─────────────────────────────────────────────

        /// <summary>Client-to-server handshake — must be the first request.</summary>
        public const string Initialize = "initialize";

        /// <summary>Start a new debuggee in the adapter.</summary>
        public const string Launch = "launch";

        /// <summary>Attach to a running debuggee.</summary>
        public const string Attach = "attach";

        /// <summary>Signal the end of configuration — breakpoints have been set.</summary>
        public const string ConfigurationDone = "configurationDone";

        /// <summary>Disconnect the client, optionally terminating or restarting the debuggee.</summary>
        public const string Disconnect = "disconnect";

        /// <summary>Gracefully terminate the debuggee.</summary>
        public const string Terminate = "terminate";

        /// <summary>Restart the debug session.</summary>
        public const string Restart = "restart";

        // ── Execution control ──────────────────────────────────────────────

        /// <summary>Resume execution of all (or a specific) thread.</summary>
        public const string Continue = "continue";

        /// <summary>Step over — execute next statement, stepping over calls.</summary>
        public const string Next = "next";

        /// <summary>Step in — descend into the next callee.</summary>
        public const string StepIn = "stepIn";

        /// <summary>Step out — run until current frame returns.</summary>
        public const string StepOut = "stepOut";

        /// <summary>Pause execution.</summary>
        public const string Pause = "pause";

        /// <summary>Reverse step — requires reverse-execution support.</summary>
        public const string StepBack = "stepBack";

        /// <summary>Reverse continue — requires reverse-execution support.</summary>
        public const string ReverseContinue = "reverseContinue";

        /// <summary>Move program counter to an arbitrary line/instruction.</summary>
        public const string Goto = "goto";

        /// <summary>Restart the current stack frame.</summary>
        public const string RestartFrame = "restartFrame";

        // ── Breakpoints ────────────────────────────────────────────────────

        /// <summary>Set source-line breakpoints.</summary>
        public const string SetBreakpoints = "setBreakpoints";

        /// <summary>Set function breakpoints (by symbol name).</summary>
        public const string SetFunctionBreakpoints = "setFunctionBreakpoints";

        /// <summary>Set exception breakpoint filters.</summary>
        public const string SetExceptionBreakpoints = "setExceptionBreakpoints";

        /// <summary>Set data breakpoints (watchpoints).</summary>
        public const string SetDataBreakpoints = "setDataBreakpoints";

        /// <summary>Introspect a prospective data-breakpoint target.</summary>
        public const string DataBreakpointInfo = "dataBreakpointInfo";

        /// <summary>Set instruction-address breakpoints.</summary>
        public const string SetInstructionBreakpoints = "setInstructionBreakpoints";

        /// <summary>Enumerate valid breakpoint locations in a source range.</summary>
        public const string BreakpointLocations = "breakpointLocations";

        // ── Inspection ─────────────────────────────────────────────────────

        /// <summary>Enumerate threads.</summary>
        public const string Threads = "threads";

        /// <summary>Terminate specific threads.</summary>
        public const string TerminateThreads = "terminateThreads";

        /// <summary>Fetch the stack trace for a thread.</summary>
        public const string StackTrace = "stackTrace";

        /// <summary>Fetch the variable scopes for a stack frame.</summary>
        public const string Scopes = "scopes";

        /// <summary>Fetch variables in a scope or composite variable.</summary>
        public const string Variables = "variables";

        /// <summary>Mutate a variable.</summary>
        public const string SetVariable = "setVariable";

        /// <summary>Evaluate an expression.</summary>
        public const string Evaluate = "evaluate";

        /// <summary>Evaluate an expression and assign to an l-value.</summary>
        public const string SetExpression = "setExpression";

        /// <summary>Fetch exception details at a stopped event.</summary>
        public const string ExceptionInfo = "exceptionInfo";

        /// <summary>Get code-completion candidates.</summary>
        public const string Completions = "completions";

        /// <summary>Fetch step-in target symbols for a frame.</summary>
        public const string StepInTargets = "stepInTargets";

        /// <summary>Fetch possible <c>goto</c> target lines for a frame.</summary>
        public const string GotoTargets = "gotoTargets";

        // ── Memory & disassembly ──────────────────────────────────────────

        /// <summary>Read a range of memory (base64-encoded).</summary>
        public const string ReadMemory = "readMemory";

        /// <summary>Write memory (base64-encoded).</summary>
        public const string WriteMemory = "writeMemory";

        /// <summary>Disassemble a range of memory.</summary>
        public const string Disassemble = "disassemble";

        // ── Source & modules ──────────────────────────────────────────────

        /// <summary>Fetch source text for a <c>Source</c> reference.</summary>
        public const string Source = "source";

        /// <summary>Enumerate loaded source files.</summary>
        public const string LoadedSources = "loadedSources";

        /// <summary>Enumerate loaded modules.</summary>
        public const string Modules = "modules";

        // ── Misc ──────────────────────────────────────────────────────────

        /// <summary>Cancel an in-flight request.</summary>
        public const string Cancel = "cancel";

        // ── Reverse requests (server → client) ────────────────────────────

        /// <summary>Adapter asks the client to run a command in a terminal.</summary>
        public const string RunInTerminal = "runInTerminal";

        /// <summary>Adapter asks the client to start an additional debug session.</summary>
        public const string StartDebugging = "startDebugging";

        // ── libdap custom extensions ──────────────────────────────────────

        /// <summary>Enable or disable console/IO capture on a terminal device (libdap-custom).</summary>
        public const string ConsoleEnable = "consoleEnable";

        /// <summary>Send input to a captured console device (libdap-custom).</summary>
        public const string ConsoleWrite = "consoleWrite";

        /// <summary>
        /// Fetch what the captured console has printed since the last read (custom; the name the
        /// MCP debugger client sends).
        /// </summary>
        public const string ConsoleRead = "consoleRead";

        /// <summary>Fetch the loaded symbol table (libdap-custom).</summary>
        public const string SymbolList = "symbolList";

        // ── RetroCore custom extensions ───────────────────────────────────
        // These let CLI / UI clients query the authoritative breakpoint state
        // and control CPU-level execution tracing — features upstream DAP has
        // no stock command for. Each follows the standard request/response
        // envelope so a client that doesn't know them just sees
        // "Command not supported".

        /// <summary>Fetch every currently-installed instruction breakpoint (RetroCore-custom).</summary>
        public const string ListInstructionBreakpoints = "listInstructionBreakpoints";

        /// <summary>Fetch every currently-installed data breakpoint / watchpoint (RetroCore-custom).</summary>
        public const string ListDataBreakpoints = "listDataBreakpoints";

        /// <summary>Fetch the processors of the machine and the programs each can tell apart (RetroCore-custom).</summary>
        public const string ListProcessors = "listProcessors";

        /// <summary>Fetch the server's list of the last requests, answers and events (RetroCore-custom).</summary>
        public const string GetServerHistory = "getServerHistory";

        /// <summary>Fetch the server's counts: its TCP port, its client connections and what went each way (RetroCore-custom).</summary>
        public const string GetServerStatistics = "getServerStatistics";

        /// <summary>Open or close the file the CPU writes its trace lines to, or ask whether one is open (RetroCore-custom).</summary>
        public const string SetCpuTraceFile = "setCpuTraceFile";

        // ── The old spellings ─────────────────────────────────────────────
        // The debugger server these machines had before took five requests under a second
        // name each. Clients written for it still send those, so the server takes both and
        // answers under the name that was sent.

        /// <summary>The old spelling of <see cref="ConsoleEnable"/>.</summary>
        public const string ConsoleEnableOld = "$console/enable";

        /// <summary>The old spelling of <see cref="ConsoleRead"/>.</summary>
        public const string ConsoleReadOld = "$console/read";

        /// <summary>The old spelling of <see cref="ConsoleWrite"/>.</summary>
        public const string ConsoleWriteOld = "$console/write";

        /// <summary>The old spelling of <see cref="SymbolList"/>.</summary>
        public const string SymbolListOld = "$symbols/list";

        /// <summary>The old spelling of <see cref="Next"/> (step over).</summary>
        public const string StepOverOld = "stepOver";

        /// <summary>Switch one break point off or on by its number, without taking it out of the list (RetroCore-custom).</summary>
        public const string SetBreakpointEnabled = "setBreakpointEnabled";

        /// <summary>Switch the number base values are shown in: octal, decimal or hex (libdap-custom).</summary>
        public const string SetRadix = "setRadix";

        /// <summary>Enable or disable CPU execution tracing, optionally allocating a ring buffer (RetroCore-custom).</summary>
        public const string SetCpuTracing = "setCpuTracing";

        /// <summary>Snapshot the most-recent N entries of the CPU trace ring buffer (RetroCore-custom).</summary>
        public const string GetCpuTraceRing = "getCpuTraceRing";
    }
}
