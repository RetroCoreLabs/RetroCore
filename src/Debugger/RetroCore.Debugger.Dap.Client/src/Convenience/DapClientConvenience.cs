//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Client.Convenience
{
    /// <summary>
    /// Typed convenience wrappers over <see cref="DapClient.SendRequest{TArgs}"/>
    /// covering every request in the DAP + libdap command set. One method per
    /// command, named after the DAP command — so IDE autocomplete on a
    /// <c>DapClient</c> instance surfaces every capability without needing to
    /// remember string constants.
    /// </summary>
    /// <remarks>
    /// Extension methods rather than instance methods so the <see cref="DapClient"/>
    /// class itself stays minimal. Callers can opt in with a single <c>using</c>.
    /// </remarks>
    public static class DapClientConvenience
    {
        // ── Session ──────────────────────────────────────────────────────
        /// <summary>Sends a DAP <c>initialize</c> request and returns the adapter's capabilities.</summary>
        /// <param name="c">DAP client to send the request through.</param>
        /// <param name="adapterId">Identifier the adapter expects ("retrocore" by default).</param>
        /// <param name="clientId">Optional identifier of the client (IDE, test harness).</param>
        /// <param name="clientName">Optional human-readable client name.</param>
        /// <returns>The adapter's <see cref="Capabilities"/> as advertised in the response.</returns>
        public static Capabilities Initialize(this DapClient c, string adapterId = "retrocore", string? clientId = null, string? clientName = null)
        {
            DapResponse r = c.SendRequest(DapCommands.Initialize, new InitializeRequest
            {
                AdapterId = adapterId,
                ClientId = clientId,
                ClientName = clientName,
            });
            return DapClient.DeserializeBody<Capabilities>(r);
        }

        /// <summary>Sends a DAP <c>launch</c> request to start the debuggee.</summary>
        /// <param name="c">DAP client to send the request through.</param>
        /// <param name="stopOnEntry">When <see langword="true"/>, the adapter halts at the program entry point.</param>
        /// <param name="noDebug">When <see langword="true"/>, the adapter runs the program without debugger instrumentation.</param>
        /// <param name="program">Optional program path or identifier passed to the adapter.</param>
        public static void Launch(this DapClient c, bool stopOnEntry = false, bool noDebug = false, string? program = null)
        {
            c.SendRequest(DapCommands.Launch, new LaunchRequest { StopOnEntry = stopOnEntry, NoDebug = noDebug, Program = program });
        }

        /// <summary>Send <c>attach</c>.</summary>
        /// <param name="c">DAP client to send the request through.</param>
        /// <param name="stop">When <see langword="true"/>, asks for a running machine to be paused as this client joins.</param>
        public static void Attach(this DapClient c, bool stop = false)
            => c.SendRequest(DapCommands.Attach, new AttachRequest { Stop = stop ? true : null });

        /// <summary>Send <c>configurationDone</c>.</summary>
        public static void ConfigurationDone(this DapClient c)
            => c.SendRequest(DapCommands.ConfigurationDone, new ConfigurationDoneRequest());

        /// <summary>Sends a DAP <c>disconnect</c> request.</summary>
        /// <param name="c">DAP client to send the request through.</param>
        /// <param name="terminateDebuggee">When <see langword="true"/>, the adapter terminates the debuggee on disconnect.</param>
        /// <param name="restart">When <see langword="true"/>, signals that a restart is about to follow.</param>
        /// <param name="suspendDebuggee">When <see langword="true"/>, asks for the machine to be left stopped, not running on.</param>
        public static void Disconnect(this DapClient c, bool terminateDebuggee = false, bool restart = false, bool suspendDebuggee = false)
            => c.SendRequest(DapCommands.Disconnect, new DisconnectRequest { TerminateDebuggee = terminateDebuggee, Restart = restart, SuspendDebuggee = suspendDebuggee ? true : null });

        /// <summary>Send <c>terminate</c>.</summary>
        public static void Terminate(this DapClient c, bool restart = false)
            => c.SendRequest(DapCommands.Terminate, new TerminateRequest { Restart = restart });

        /// <summary>Send <c>restart</c>.</summary>
        public static void Restart(this DapClient c) => c.SendRequest(DapCommands.Restart, new RestartRequest());

        // ── Execution ────────────────────────────────────────────────────
        /// <summary>Sends a DAP <c>continue</c> request to resume execution on a thread.</summary>
        /// <param name="c">DAP client to send the request through.</param>
        /// <param name="threadId">Thread to resume; defaults to 1 (the canonical CPU thread).</param>
        /// <param name="singleThread">When <see langword="true"/>, only the specified thread resumes; <see langword="null"/> defers to the adapter default.</param>
        /// <returns>Response body describing whether all threads in fact continued.</returns>
        public static ContinueResponseBody Continue(this DapClient c, int threadId = 1, bool? singleThread = null)
        {
            DapResponse r = c.SendRequest(DapCommands.Continue, new ContinueRequest { ThreadId = threadId, SingleThread = singleThread });
            return DapClient.DeserializeBody<ContinueResponseBody>(r);
        }

        /// <summary>Send <c>next</c> (step over).</summary>
        public static void Next(this DapClient c, int threadId = 1, SteppingGranularity? granularity = null)
            => c.SendRequest(DapCommands.Next, new NextRequest { ThreadId = threadId, Granularity = granularity });

        /// <summary>Send <c>stepIn</c>.</summary>
        public static void StepIn(this DapClient c, int threadId = 1, int? targetId = null, SteppingGranularity? granularity = null)
            => c.SendRequest(DapCommands.StepIn, new StepInRequest { ThreadId = threadId, TargetId = targetId, Granularity = granularity });

        /// <summary>Send <c>stepOut</c>.</summary>
        public static void StepOut(this DapClient c, int threadId = 1, SteppingGranularity? granularity = null)
            => c.SendRequest(DapCommands.StepOut, new StepOutRequest { ThreadId = threadId, Granularity = granularity });

        /// <summary>Send <c>pause</c>.</summary>
        public static void Pause(this DapClient c, int threadId = 1) => c.SendRequest(DapCommands.Pause, new PauseRequest { ThreadId = threadId });

        /// <summary>Send <c>stepBack</c>.</summary>
        public static void StepBack(this DapClient c, int threadId = 1) => c.SendRequest(DapCommands.StepBack, new StepBackRequest { ThreadId = threadId });

        /// <summary>Send <c>reverseContinue</c>.</summary>
        public static void ReverseContinue(this DapClient c, int threadId = 1) => c.SendRequest(DapCommands.ReverseContinue, new ReverseContinueRequest { ThreadId = threadId });

        // ── Breakpoints ──────────────────────────────────────────────────
        /// <summary>Send <c>setInstructionBreakpoints</c>.</summary>
        public static SetBreakpointsResponseBody SetInstructionBreakpoints(this DapClient c, params InstructionBreakpoint[] breakpoints)
        {
            DapResponse r = c.SendRequest(DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest { Breakpoints = new List<InstructionBreakpoint>(breakpoints) });
            return DapClient.DeserializeBody<SetBreakpointsResponseBody>(r);
        }

        /// <summary>Send <c>setFunctionBreakpoints</c> — resolves each function name through the attached symbol provider.</summary>
        /// <param name="c">DAP client to send the request through.</param>
        /// <param name="breakpoints">Function breakpoints to install (replaces the prior function-derived set).</param>
        public static SetBreakpointsResponseBody SetFunctionBreakpoints(this DapClient c, params FunctionBreakpoint[] breakpoints)
        {
            DapResponse r = c.SendRequest(DapCommands.SetFunctionBreakpoints, new SetFunctionBreakpointsRequest { Breakpoints = new List<FunctionBreakpoint>(breakpoints) });
            return DapClient.DeserializeBody<SetBreakpointsResponseBody>(r);
        }

        /// <summary>Send <c>setDataBreakpoints</c>.</summary>
        public static SetBreakpointsResponseBody SetDataBreakpoints(this DapClient c, params DataBreakpoint[] breakpoints)
        {
            DapResponse r = c.SendRequest(DapCommands.SetDataBreakpoints, new SetDataBreakpointsRequest { Breakpoints = new List<DataBreakpoint>(breakpoints) });
            return DapClient.DeserializeBody<SetBreakpointsResponseBody>(r);
        }

        /// <summary>Sends a DAP <c>dataBreakpointInfo</c> request and returns the matching data-breakpoint identifier.</summary>
        /// <param name="c">DAP client to send the request through.</param>
        /// <param name="name">Variable name or address expression to watch.</param>
        /// <param name="frameId">Optional stack-frame scope used to resolve <paramref name="name"/>.</param>
        /// <param name="bytes">Optional access-size in bytes; <see langword="null"/> defers to the adapter default.</param>
        /// <param name="asAddress">When <see langword="true"/>, treat <paramref name="name"/> as a literal address rather than a variable name.</param>
        /// <param name="addressSpace">Selects whether the address is virtual (post-MMU) or physical.</param>
        /// <returns>Response body with the resolved data-breakpoint id and access-type set.</returns>
        public static DataBreakpointInfoResponseBody DataBreakpointInfo(this DapClient c, string name, int? frameId = null, int? bytes = null, bool asAddress = false, DapDataAddressSpace addressSpace = DapDataAddressSpace.Virtual)
        {
            DapResponse r = c.SendRequest(DapCommands.DataBreakpointInfo, new DataBreakpointInfoRequest
            {
                Name = name,
                FrameId = frameId,
                Bytes = bytes,
                AsAddress = asAddress,
                Mode = addressSpace == DapDataAddressSpace.Physical ? "physical" : "virtual",
            });
            return DapClient.DeserializeBody<DataBreakpointInfoResponseBody>(r);
        }

        // ── Inspection ───────────────────────────────────────────────────
        /// <summary>Send <c>threads</c>.</summary>
        public static ThreadsResponseBody Threads(this DapClient c)
        {
            DapResponse r = c.SendRequest(DapCommands.Threads, new ThreadsRequest());
            return DapClient.DeserializeBody<ThreadsResponseBody>(r);
        }

        /// <summary>Send <c>stackTrace</c>.</summary>
        public static StackTraceResponseBody StackTrace(this DapClient c, int threadId = 1, int? startFrame = null, int? levels = null)
        {
            DapResponse r = c.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = threadId, StartFrame = startFrame, Levels = levels });
            return DapClient.DeserializeBody<StackTraceResponseBody>(r);
        }

        /// <summary>Send <c>scopes</c>.</summary>
        public static ScopesResponseBody Scopes(this DapClient c, int frameId)
        {
            DapResponse r = c.SendRequest(DapCommands.Scopes, new ScopesRequest { FrameId = frameId });
            return DapClient.DeserializeBody<ScopesResponseBody>(r);
        }

        /// <summary>Send <c>variables</c>.</summary>
        public static VariablesResponseBody Variables(this DapClient c, int variablesReference, DapVariableFilter filter = DapVariableFilter.None, int? start = null, int? count = null)
        {
            DapResponse r = c.SendRequest(DapCommands.Variables, new VariablesRequest { VariablesReference = variablesReference, Filter = filter, Start = start, Count = count });
            return DapClient.DeserializeBody<VariablesResponseBody>(r);
        }

        /// <summary>Send <c>setVariable</c>.</summary>
        public static SetVariableResponseBody SetVariable(this DapClient c, int variablesReference, string name, string value)
        {
            DapResponse r = c.SendRequest(DapCommands.SetVariable, new SetVariableRequest { VariablesReference = variablesReference, Name = name, Value = value });
            return DapClient.DeserializeBody<SetVariableResponseBody>(r);
        }

        /// <summary>Send <c>evaluate</c>.</summary>
        public static EvaluateResponseBody Evaluate(this DapClient c, string expression, int? frameId = null, DapEvaluationContext context = DapEvaluationContext.Repl)
        {
            DapResponse r = c.SendRequest(DapCommands.Evaluate, new EvaluateRequest { Expression = expression, FrameId = frameId, Context = context });
            return DapClient.DeserializeBody<EvaluateResponseBody>(r);
        }

        // ── Memory ───────────────────────────────────────────────────────
        /// <summary>Send <c>readMemory</c>.</summary>
        public static ReadMemoryResponseBody ReadMemory(this DapClient c, string memoryReference, int count, int offset = 0)
        {
            DapResponse r = c.SendRequest(DapCommands.ReadMemory, new ReadMemoryRequest { MemoryReference = memoryReference, Count = count, Offset = offset });
            return DapClient.DeserializeBody<ReadMemoryResponseBody>(r);
        }

        /// <summary>Send <c>writeMemory</c>.</summary>
        public static WriteMemoryResponseBody WriteMemory(this DapClient c, string memoryReference, string base64Data, int offset = 0, bool allowPartial = false)
        {
            DapResponse r = c.SendRequest(DapCommands.WriteMemory, new WriteMemoryRequest { MemoryReference = memoryReference, Data = base64Data, Offset = offset, AllowPartial = allowPartial });
            return DapClient.DeserializeBody<WriteMemoryResponseBody>(r);
        }

        /// <summary>Send <c>disassemble</c>.</summary>
        public static DisassembleResponseBody Disassemble(this DapClient c, string memoryReference, int instructionCount, int offset = 0, int? instructionOffset = null, bool resolveSymbols = true)
        {
            DapResponse r = c.SendRequest(DapCommands.Disassemble, new DisassembleRequest
            {
                MemoryReference = memoryReference,
                InstructionCount = instructionCount,
                Offset = offset,
                InstructionOffset = instructionOffset,
                ResolveSymbols = resolveSymbols,
            });
            return DapClient.DeserializeBody<DisassembleResponseBody>(r);
        }

        // ── Source & modules ─────────────────────────────────────────────
        /// <summary>Send <c>modules</c>.</summary>
        public static ModulesResponseBody Modules(this DapClient c)
        {
            DapResponse r = c.SendRequest(DapCommands.Modules, new ModulesRequest());
            return DapClient.DeserializeBody<ModulesResponseBody>(r);
        }

        /// <summary>Send <c>loadedSources</c>.</summary>
        public static LoadedSourcesResponseBody LoadedSources(this DapClient c)
        {
            DapResponse r = c.SendRequest(DapCommands.LoadedSources, new LoadedSourcesRequest());
            return DapClient.DeserializeBody<LoadedSourcesResponseBody>(r);
        }

        /// <summary>Send <c>exceptionInfo</c>.</summary>
        public static ExceptionInfoResponseBody ExceptionInfo(this DapClient c, int threadId = 1)
        {
            DapResponse r = c.SendRequest(DapCommands.ExceptionInfo, new ExceptionInfoRequest { ThreadId = threadId });
            return DapClient.DeserializeBody<ExceptionInfoResponseBody>(r);
        }

        // ── libdap custom ────────────────────────────────────────────────
        /// <summary>Send <c>symbolList</c> (libdap custom).</summary>
        public static SymbolListResponseBody SymbolList(this DapClient c)
        {
            DapResponse r = c.SendRequest(DapCommands.SymbolList, new SymbolListRequest());
            return DapClient.DeserializeBody<SymbolListResponseBody>(r);
        }

        /// <summary>Switch one break point off or on by its number (RetroCore-custom <c>setBreakpointEnabled</c>).</summary>
        /// <param name="c">The client.</param>
        /// <param name="breakpointId">The break point's number, as its list shows it.</param>
        /// <param name="enabled">True to switch it on, false to switch it off.</param>
        /// <param name="data">True when the number is from the list of data break points, false for the list of instruction break points.</param>
        /// <returns>The server's answer; not successful when there is no break point with that number.</returns>
        public static DapResponse SetBreakpointEnabled(this DapClient c, int breakpointId, bool enabled, bool data = false)
            => c.SendRequest(DapCommands.SetBreakpointEnabled, new SetBreakpointEnabledRequest
            {
                Kind = data ? SetBreakpointEnabledRequest.DataKind : SetBreakpointEnabledRequest.InstructionKind,
                BreakpointId = breakpointId,
                Enabled = enabled,
            });

        /// <summary>Send <c>consoleEnable</c> (libdap custom).</summary>
        public static void ConsoleEnable(this DapClient c, int terminal, bool enable)
            => c.SendRequest(DapCommands.ConsoleEnable, new ConsoleEnableRequest { Terminal = terminal, Enable = enable });

        /// <summary>Send <c>consoleWrite</c> (libdap custom).</summary>
        public static void ConsoleWrite(this DapClient c, int terminal, string input, bool hex = false)
            => c.SendRequest(DapCommands.ConsoleWrite, new ConsoleWriteRequest { Terminal = terminal, Input = input, Hex = hex });

        /// <summary>Send <c>consoleRead</c> (custom): what the console printed since the last read.</summary>
        public static ConsoleReadResponseBody ConsoleRead(this DapClient c)
        {
            DapResponse r = c.SendRequest<object>(DapCommands.ConsoleRead, null);
            return DapClient.DeserializeBody<ConsoleReadResponseBody>(r);
        }

        // ── Spec-declared but-stub commands (adapters override when supported) ──

        /// <summary>Send <c>goto</c>.</summary>
        public static DapResponse Goto(this DapClient c, int threadId, int targetId)
            => c.SendRequest(DapCommands.Goto, new GotoRequest { ThreadId = threadId, TargetId = targetId });

        /// <summary>Send <c>restartFrame</c>.</summary>
        public static DapResponse RestartFrame(this DapClient c, int frameId)
            => c.SendRequest(DapCommands.RestartFrame, new RestartFrameRequest { FrameId = frameId });

        /// <summary>Send <c>setExpression</c>.</summary>
        public static DapResponse SetExpression(this DapClient c, string expression, string value, int? frameId = null)
            => c.SendRequest(DapCommands.SetExpression, new SetExpressionRequest { Expression = expression, Value = value, FrameId = frameId });

        /// <summary>Send <c>stepInTargets</c>.</summary>
        public static DapResponse StepInTargets(this DapClient c, int frameId)
            => c.SendRequest(DapCommands.StepInTargets, new StepInTargetsRequest { FrameId = frameId });

        /// <summary>Send <c>gotoTargets</c>.</summary>
        public static DapResponse GotoTargets(this DapClient c, Source source, int line, int? column = null)
            => c.SendRequest(DapCommands.GotoTargets, new GotoTargetsRequest { Source = source, Line = line, Column = column });

        /// <summary>Send <c>completions</c>.</summary>
        public static DapResponse Completions(this DapClient c, string text, int column, int? line = null, int? frameId = null)
            => c.SendRequest(DapCommands.Completions, new CompletionsRequest { Text = text, Column = column, Line = line, FrameId = frameId });

        /// <summary>Send <c>terminateThreads</c>.</summary>
        public static DapResponse TerminateThreads(this DapClient c, System.Collections.Generic.List<int> threadIds)
            => c.SendRequest(DapCommands.TerminateThreads, new TerminateThreadsRequest { ThreadIds = threadIds });

        /// <summary>Send <c>breakpointLocations</c>.</summary>
        public static DapResponse BreakpointLocations(this DapClient c, Source source, int line, int? column = null, int? endLine = null, int? endColumn = null)
            => c.SendRequest(DapCommands.BreakpointLocations, new BreakpointLocationsRequest { Source = source, Line = line, Column = column, EndLine = endLine, EndColumn = endColumn });

        /// <summary>Send <c>cancel</c>.</summary>
        public static DapResponse Cancel(this DapClient c, int? requestId = null, string? progressId = null)
            => c.SendRequest(DapCommands.Cancel, new CancelRequest { RequestId = requestId, ProgressId = progressId });

        /// <summary>Send <c>source</c> — fetch text of a source reference.</summary>
        public static SourceResponseBody Source(this DapClient c, Source source)
        {
            DapResponse r = c.SendRequest(DapCommands.Source, new SourceRequest { Source = source, SourceReference = source.SourceReference });
            return DapClient.DeserializeBody<SourceResponseBody>(r);
        }
    }
}
