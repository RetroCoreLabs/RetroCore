//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Breakpoints;
using RetroCore.Machines.Base;
using Thread = RetroCore.Debugger.Dap.Protocol.Types.Thread;

namespace RetroCore.Debugger.Dap.Server
{
    // One connection for every processor of the machine.
    //
    // Each processor is a thread of the client. Thread 1 is the one this session is bound to; for each other
    // one there is a session of its own behind this one, made when a client first asks for that processor. It
    // has the break points, the call stack and the stops of its processor, and its events go out here. A
    // request goes to the session of the processor it names: by thread, by stack frame, by variables
    // reference, by the number of a break point, or by the name in front of an address ("z80/0x100").
    //
    // The numbers of thread N lie apart from those of thread 1: break points from (N-1) million on, stack
    // frames and variables references from (N-1) * 0x1000000 on.
    //
    // A processor with a port of its own (MultiCpuDapCoordinator) is debugged there and not here.
    public sealed partial class DapDebugSession
    {
        /// <summary>The name of the processor of a machine that has one.</summary>
        internal const string OnlyProcessorName = "cpu";

        /// <summary>The stop reason text of a processor that stands still because another one was stopped.</summary>
        internal const string AnotherProcessorStoppedReason = "another processor stopped";

        private const int MainThreadId = 1;
        private const int BreakpointNumbersPerThread = 1_000_000;
        private const int ReferencesPerThread = 0x0100_0000;

        // How many instructions of the others go by at most while one processor is stepped.
        private const int MostInstructionsForOneStep = 100_000;

        private readonly Dictionary<string, int> _threadIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // The sessions behind this one. A new array at each change: the machine's thread reads it.
        private volatile DapDebugSession[] _behind = Array.Empty<DapDebugSession>();
        private DapDebugSession? _front;
        private int _threadId = MainThreadId;
        private bool _hasOwnPort;

        private delegate List<T>? ListReader<T>(object? arguments);

        private delegate object ArgumentsMaker<T>(List<T> part);

        private delegate string? NameReader<T>(T wanted);

        // The session the client talks to: this one, or the one in front of it.
        private DapDebugSession Front => _front ?? this;

        private int FirstBreakpointNumber => ((_threadId - MainThreadId) * BreakpointNumbersPerThread) + 1;

        private int ReferenceShift => (_threadId - MainThreadId) * ReferencesPerThread;

        // The name for an answer; null on a machine with one processor, where there is nothing to tell apart.
        private string? ShownProcessorName => SeveralProcessors() == null ? null : ProcessorName;

        private string OwnReferencePrefix => _front == null ? string.Empty : ProcessorName + "/";

        private string ProcessorName
        {
            get
            {
                IReadOnlyList<DebuggableCpu>? all = SeveralProcessors();
                for (int i = 0; all != null && i < all.Count; i++)
                {
                    if (ReferenceEquals(all[i].Cpu, _debugCpu)) return all[i].Name;
                }
                return OnlyProcessorName;
            }
        }

        private IReadOnlyList<DebuggableCpu>? SeveralProcessors()
        {
            if (_machine is not IMultiCpuDebugMachine machine) return null;
            IReadOnlyList<DebuggableCpu> all = machine.GetDebuggableCpus();
            return all.Count > 1 ? all : null;
        }

        // Whether a break point that names a processor, in its text or in its field, is for this session.
        // One for another processor has gone to that one's session already, so here it is refused.
        private bool IsThisProcessor(string? written, string? field, out string problem)
        {
            problem = string.Empty;
            if (!string.IsNullOrEmpty(written) && !string.IsNullOrEmpty(field) && !SameName(written, field))
            {
                problem = "The text and the field processor name different processors: " + written + " and " + field;
                return false;
            }
            string? name = string.IsNullOrEmpty(written) ? field : written;
            if (string.IsNullOrEmpty(name)) return true;
            string own = ProcessorName;
            if (SameName(name, own)) return true;

            IReadOnlyList<DebuggableCpu>? all = SeveralProcessors();
            if (all == null)
            {
                problem = "This machine has one processor, called '" + own + "', and no '" + name + "'";
                return false;
            }
            int found = IndexOfProcessor(all, name);
            if (found < 0)
            {
                problem = "This machine has no processor called '" + name + "'. It has: " + all[0].Name;
                for (int i = 1; i < all.Count; i++) problem += ", " + all[i].Name;
            }
            else if (_hasOwnPort)
            {
                problem = "This connection debugs the processor '" + own + "' only, not '" + all[found].Name + "'";
            }
            else if (SessionElsewhere(all[found].Cpu) is DapDebugSession elsewhere)
            {
                problem = "The processor '" + all[found].Name + "' is debugged over a connection of its own"
                    + (elsewhere.TcpPort > 0 ? ", on port " + elsewhere.TcpPort.ToString(CultureInfo.InvariantCulture) : string.Empty)
                    + ": set the breakpoint there";
            }
            else
            {
                problem = "The breakpoint is for the processor '" + all[found].Name + "', not for '" + own + "'";
            }
            return false;
        }

        private static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        private static int IndexOfProcessor(IReadOnlyList<DebuggableCpu> all, string name)
        {
            for (int i = 0; i < all.Count; i++)
            {
                if (SameName(all[i].Name, name)) return i;
            }
            return -1;
        }

        // The session that debugs a processor over a port of its own, or null.
        private DapDebugSession? SessionElsewhere(CpuBase cpu)
        {
            return cpu.Debugger is DapDebugSession other && !ReferenceEquals(other.Front, Front) ? other : null;
        }

        private int ThreadIdOf(in DebuggableCpu cpu)
        {
            if (ReferenceEquals(cpu.Cpu, _debugCpu)) return MainThreadId;
            if (!_threadIds.TryGetValue(cpu.Name, out int id))
            {
                id = MainThreadId + 1 + _threadIds.Count;
                _threadIds[cpu.Name] = id;
            }
            return id;
        }

        // ── The sessions behind this one ──

        private DapDebugSession? SessionBehind(CpuBase cpu)
        {
            DapDebugSession[] behind = _behind;
            for (int i = 0; i < behind.Length; i++)
            {
                if (ReferenceEquals(behind[i]._debugCpu, cpu)) return behind[i];
            }
            return null;
        }

        // The session for a processor, made when there is none yet. Null for one that is debugged elsewhere.
        private DapDebugSession? SessionFor(in DebuggableCpu cpu)
        {
            if (ReferenceEquals(cpu.Cpu, _debugCpu)) return this;
            if (SessionElsewhere(cpu.Cpu) != null) return null;
            DapDebugSession? there = SessionBehind(cpu.Cpu);
            if (there != null) return there;

            DapDebugSession made = new DapDebugSession(_options)
            {
                _front = this,
                _threadId = ThreadIdOf(in cpu),
            };
            made._breakpoints.StartNumbersAt(made.FirstBreakpointNumber);
            made._nextWatchpointId = made.FirstBreakpointNumber;
            made.BindToCpu(_machine!, cpu.Cpu);
            DapDebugSession[] now = new DapDebugSession[_behind.Length + 1];
            Array.Copy(_behind, now, _behind.Length);
            now[now.Length - 1] = made;
            _behind = now;
            return made;
        }

        // Takes a session away together with its break points, and tells the clients that those are gone.
        private void EndSessionBehind(DapDebugSession session)
        {
            List<int> gone = session.AllBreakpointNumbers();
            _behind = Array.FindAll(_behind, other => !ReferenceEquals(other, session));
            session.Dispose();
            for (int i = 0; i < gone.Count; i++)
            {
                EmitEvent(new DapEvent
                {
                    Event = DapEventNames.Breakpoint,
                    Body = new BreakpointEventBody
                    {
                        Reason = DapBreakpointEventReason.Removed,
                        Breakpoint = new Breakpoint { Id = gone[i], Verified = false },
                    },
                });
            }
        }

        private void EndSessionsBehind()
        {
            DapDebugSession[] behind = _behind;
            _behind = Array.Empty<DapDebugSession>();
            for (int i = 0; i < behind.Length; i++) behind[i].Dispose();
        }

        private List<int> AllBreakpointNumbers()
        {
            List<int> numbers = new List<int>();
            IReadOnlyList<DapBreakpointTable.BreakpointEntry> entries = _breakpoints.Snapshot();
            for (int i = 0; i < entries.Count; i++)
            {
                if (!entries[i].IsOneShot) numbers.Add(entries[i].Id);
            }
            Dictionary<int, DataBreakpoint>.Enumerator e = _dataBreakpointsAsSent.GetEnumerator();
            while (e.MoveNext()) numbers.Add(e.Current.Key);
            return numbers;
        }

        // Frees a processor for a session that wants it for itself.
        private static void TakeOverFromSessionBehind(CpuBase cpu)
        {
            if (cpu.Debugger is not DapDebugSession session || session._front == null) return;
            if (session.AllBreakpointNumbers().Count != 0)
            {
                throw new InvalidOperationException("The processor '" + session.ProcessorName
                    + "' has breakpoints that name it (over the main connection): remove those first.");
            }
            session._front.EndSessionBehind(session);
        }

        // A drive can be taken off or put in while the machine runs, and a machine can make itself a new
        // processor under the same name.
        private void FollowProcessors(IReadOnlyList<DebuggableCpu> all)
        {
            DapDebugSession[] behind = _behind;
            for (int i = 0; i < behind.Length; i++)
            {
                DapDebugSession session = behind[i];
                int at = -1;
                for (int k = 0; k < all.Count && at < 0; k++)
                {
                    if (_threadIds.TryGetValue(all[k].Name, out int id) && id == session._threadId) at = k;
                }
                if (at < 0 || SessionElsewhere(all[at].Cpu) != null) EndSessionBehind(session);
                else if (!ReferenceEquals(all[at].Cpu, session._debugCpu)) session.RebindCpu(all[at].Cpu);
            }
        }

        // ── Which processor a request is for ──

        // Answers a request on a machine with several processors when it is not simply for the one this
        // session is bound to. False: answer it here, as on any machine.
        private bool TryDispatchToProcessors(DapRequest request, DapResponse resp)
        {
            if (_front != null || _hasOwnPort) return false;
            IReadOnlyList<DebuggableCpu>? all = SeveralProcessors();
            if (all == null) return false;
            FollowProcessors(all);

            switch (request.Command)
            {
                case DapCommands.Threads:
                    AnswerThreads(all, resp);
                    return true;
                case DapCommands.SetInstructionBreakpoints:
                    SplitList(all, request, resp,
                        static args => DeserialiseArgs<SetInstructionBreakpointsRequest>(args)?.Breakpoints,
                        static part => new SetInstructionBreakpointsRequest { Breakpoints = part },
                        static bp => BreakpointReference.TakeProcessor(bp.InstructionReference, out _),
                        static bp => bp.Processor);
                    return true;
                case DapCommands.SetDataBreakpoints:
                    SplitList(all, request, resp,
                        static args => DeserialiseArgs<SetDataBreakpointsRequest>(args)?.Breakpoints,
                        static part => new SetDataBreakpointsRequest { Breakpoints = part },
                        static bp => BreakpointReference.TakeProcessor(bp.DataId, out _),
                        static bp => bp.Processor);
                    return true;
                case DapCommands.SetFunctionBreakpoints:
                    SplitList(all, request, resp,
                        static args => DeserialiseArgs<SetFunctionBreakpointsRequest>(args)?.Breakpoints,
                        static part => new SetFunctionBreakpointsRequest { Breakpoints = part },
                        static bp => null,
                        static bp => bp.Processor);
                    return true;
                case DapCommands.SetBreakpoints:
                {
                    Source source = DeserialiseArgs<SetBreakpointsRequest>(request.Arguments)?.Source ?? new Source();
                    SplitList(all, request, resp,
                        static args => DeserialiseArgs<SetBreakpointsRequest>(args)?.Breakpoints,
                        part => new SetBreakpointsRequest { Source = source, Breakpoints = part },
                        static bp => null,
                        static bp => bp.Processor);
                    return true;
                }
                case DapCommands.ListInstructionBreakpoints:
                    HandleListInstructionBreakpoints(resp);
                    AddListsBehind(request, ((ListInstructionBreakpointsResponseBody)resp.Body!).Breakpoints);
                    return true;
                case DapCommands.ListDataBreakpoints:
                    HandleListDataBreakpoints(resp);
                    AddListsBehind(request, ((ListDataBreakpointsResponseBody)resp.Body!).Breakpoints);
                    return true;
            }

            DapDebugSession? target = FindTarget(all, request, resp, out object? arguments);
            if (target == null) return true;   // refused, with the reason
            if (ReferenceEquals(target, this)) return false;
            target.DispatchHere(new DapRequest { Seq = request.Seq, Command = request.Command, Arguments = arguments ?? request.Arguments }, resp);
            if (resp.Success) target.MarkAnswer(resp.Body);
            return true;
        }

        private void AnswerThreads(IReadOnlyList<DebuggableCpu> all, DapResponse resp)
        {
            List<Thread> threads = new List<Thread>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                DebuggableCpu cpu = all[i];
                if (SessionElsewhere(cpu.Cpu) == null) threads.Add(new Thread { Id = ThreadIdOf(in cpu), Name = cpu.Name });
            }
            resp.Success = true;
            resp.Body = new ThreadsResponseBody { Threads = threads };
        }

        // A list of break points is the whole list of its kind, for all processors. Each session gets its
        // part, also an empty one: what is no longer named goes. The answers come back in the order asked.
        private void SplitList<T>(IReadOnlyList<DebuggableCpu> all, DapRequest request, DapResponse resp,
            ListReader<T> read, ArgumentsMaker<T> make, NameReader<T> written, NameReader<T> field)
        {
            List<T> wanted = read(request.Arguments) ?? new List<T>();
            DapDebugSession[] owners = new DapDebugSession[wanted.Count];
            for (int i = 0; i < owners.Length; i++)
            {
                string? inText = written(wanted[i]);
                string? inField = field(wanted[i]);
                owners[i] = this;
                // Two different names, or an unknown one: this session refuses it and says why.
                if (!string.IsNullOrEmpty(inText) && !string.IsNullOrEmpty(inField) && !SameName(inText, inField)) continue;
                string? name = string.IsNullOrEmpty(inText) ? inField : inText;
                int at = string.IsNullOrEmpty(name) ? -1 : IndexOfProcessor(all, name);
                if (at >= 0) owners[i] = SessionFor(all[at]) ?? this;
            }

            Breakpoint[] answers = new Breakpoint[wanted.Count];
            DapDebugSession[] behind = _behind;
            for (int s = -1; s < behind.Length; s++)
            {
                DapDebugSession session = s < 0 ? this : behind[s];
                List<T> part = new List<T>();
                for (int i = 0; i < owners.Length; i++)
                {
                    if (ReferenceEquals(owners[i], session)) part.Add(wanted[i]);
                }

                DapResponse answer = new DapResponse();
                session.DispatchHere(new DapRequest { Seq = request.Seq, Command = request.Command, Arguments = make(part) }, answer);
                if (!answer.Success || answer.Body is not SetBreakpointsResponseBody body)
                {
                    resp.Success = false;
                    resp.Message = answer.Message;
                    return;
                }
                int next = 0;
                for (int i = 0; i < owners.Length; i++)
                {
                    if (ReferenceEquals(owners[i], session)) answers[i] = body.Breakpoints[next++];
                }
            }
            resp.Success = true;
            resp.Body = new SetBreakpointsResponseBody { Breakpoints = new List<Breakpoint>(answers) };
        }

        private void AddListsBehind(DapRequest request, List<Breakpoint> list)
        {
            DapDebugSession[] behind = _behind;
            for (int i = 0; i < behind.Length; i++)
            {
                DapResponse answer = new DapResponse();
                behind[i].DispatchHere(request, answer);
                if (answer.Body is ListInstructionBreakpointsResponseBody instructions) list.AddRange(instructions.Breakpoints);
                else if (answer.Body is ListDataBreakpointsResponseBody data) list.AddRange(data.Breakpoints);
            }
        }

        // The session a request is for. The arguments come back changed when they hold a number that lies in
        // the range of a thread. Null when the request names a processor that is not there or not free.
        private DapDebugSession? FindTarget(IReadOnlyList<DebuggableCpu> all, DapRequest request, DapResponse resp, out object? arguments)
        {
            arguments = null;
            int thread = MainThreadId;
            string? name = null;
            switch (request.Command)
            {
                case DapCommands.StackTrace:
                    thread = DeserialiseArgs<StackTraceRequest>(request.Arguments)?.ThreadId ?? MainThreadId;
                    break;
                case DapCommands.Next:
                case DapCommands.StepOverOld:
                case DapCommands.StepIn:
                case DapCommands.StepOut:
                    thread = DeserialiseArgs<NextRequest>(request.Arguments)?.ThreadId ?? MainThreadId;
                    break;
                case DapCommands.Pause:
                    thread = DeserialiseArgs<PauseRequest>(request.Arguments)?.ThreadId ?? MainThreadId;
                    break;
                case DapCommands.Goto:
                    thread = DeserialiseArgs<GotoRequest>(request.Arguments)?.ThreadId ?? MainThreadId;
                    break;
                case DapCommands.ExceptionInfo:
                    thread = DeserialiseArgs<ExceptionInfoRequest>(request.Arguments)?.ThreadId ?? MainThreadId;
                    break;
                case DapCommands.Scopes:
                    thread = TakeThread(DeserialiseArgs<ScopesRequest>(request.Arguments)?.FrameId ?? 0, out _);
                    break;
                case DapCommands.Evaluate:
                    thread = TakeThread(DeserialiseArgs<EvaluateRequest>(request.Arguments)?.FrameId ?? 0, out _);
                    break;
                case DapCommands.Variables:
                {
                    VariablesRequest? args = DeserialiseArgs<VariablesRequest>(request.Arguments);
                    if (args == null) break;
                    thread = TakeThread(args.VariablesReference, out int own);
                    args.VariablesReference = own;
                    arguments = args;
                    break;
                }
                case DapCommands.SetVariable:
                {
                    SetVariableRequest? args = DeserialiseArgs<SetVariableRequest>(request.Arguments);
                    if (args == null) break;
                    thread = TakeThread(args.VariablesReference, out int own);
                    args.VariablesReference = own;
                    arguments = args;
                    break;
                }
                case DapCommands.DataBreakpointInfo:
                {
                    DataBreakpointInfoRequest? args = DeserialiseArgs<DataBreakpointInfoRequest>(request.Arguments);
                    if (args == null) break;
                    thread = TakeThread(args.VariablesReference ?? args.FrameId ?? 0, out _);
                    name = BreakpointReference.TakeProcessor(args.Name, out string rest);
                    if (name != null && IndexOfProcessor(all, name) >= 0) args.Name = rest;
                    arguments = args;
                    break;
                }
                case DapCommands.SetBreakpointEnabled:
                {
                    int number = DeserialiseArgs<SetBreakpointEnabledRequest>(request.Arguments)?.BreakpointId ?? 0;
                    thread = MainThreadId + (Math.Max(number - 1, 0) % DataBreakpoint.RegisterNumberBase / BreakpointNumbersPerThread);
                    break;
                }
                case DapCommands.ReadMemory:
                    name = BreakpointReference.TakeProcessor(DeserialiseArgs<ReadMemoryRequest>(request.Arguments)?.MemoryReference, out _);
                    break;
                case DapCommands.WriteMemory:
                    name = BreakpointReference.TakeProcessor(DeserialiseArgs<WriteMemoryRequest>(request.Arguments)?.MemoryReference, out _);
                    break;
                case DapCommands.Disassemble:
                    name = BreakpointReference.TakeProcessor(DeserialiseArgs<DisassembleRequest>(request.Arguments)?.MemoryReference, out _);
                    break;
                default:
                    return this;
            }

            if (name == null && thread <= MainThreadId) return this;
            for (int i = 0; i < all.Count; i++)
            {
                DebuggableCpu cpu = all[i];
                if (name != null ? !SameName(cpu.Name, name) : ThreadIdOf(in cpu) != thread) continue;
                DapDebugSession? session = SessionFor(in cpu);
                if (session != null) return session;
                name = cpu.Name;
                break;
            }
            resp.Success = false;
            if (name == null) resp.Message = "There is no thread " + thread.ToString(CultureInfo.InvariantCulture) + " on this machine now";
            else if (IsThisProcessor(name, null, out string problem)) return this;
            else resp.Message = problem;
            return null;
        }

        private static int TakeThread(int reference, out int own)
        {
            own = reference % ReferencesPerThread;
            return MainThreadId + (reference / ReferencesPerThread);
        }

        // Moves the numbers in an answer into the range of this session's thread, and puts the name of the
        // processor in front of each address the client can send back.
        private void MarkAnswer(object? body)
        {
            int shift = ReferenceShift;
            string prefix = OwnReferencePrefix;
            switch (body)
            {
                case StackTraceResponseBody trace:
                    for (int i = 0; i < trace.StackFrames.Count; i++)
                    {
                        trace.StackFrames[i].Id += shift;
                        trace.StackFrames[i].InstructionPointerReference = Prefixed(prefix, trace.StackFrames[i].InstructionPointerReference);
                    }
                    break;
                case ScopesResponseBody scopes:
                    for (int i = 0; i < scopes.Scopes.Count; i++) scopes.Scopes[i].VariablesReference += shift;
                    break;
                case VariablesResponseBody variables:
                    for (int i = 0; i < variables.Variables.Count; i++)
                    {
                        Variable variable = variables.Variables[i];
                        if (variable.VariablesReference != 0) variable.VariablesReference += shift;
                        variable.MemoryReference = Prefixed(prefix, variable.MemoryReference);
                    }
                    break;
                case EvaluateResponseBody value:
                    if (value.VariablesReference != 0) value.VariablesReference += shift;
                    value.MemoryReference = Prefixed(prefix, value.MemoryReference);
                    break;
                case DataBreakpointInfoResponseBody info:
                    info.DataId = Prefixed(prefix, info.DataId);
                    break;
            }
        }

        private static string? Prefixed(string prefix, string? reference)
        {
            return string.IsNullOrEmpty(reference) ? reference : prefix + reference;
        }

        // ── Stopping and going on ──

        // One processor stopped, so the whole machine stands: the others are held where they are. They say
        // nothing about it themselves. One that is debugged over its own port is left alone.
        private void HoldOtherProcessors()
        {
            if (_hasOwnPort) return;
            EndStepsOfOthers();
            IReadOnlyList<DebuggableCpu>? all = SeveralProcessors();
            for (int i = 0; all != null && i < all.Count; i++)
            {
                CpuBase cpu = all[i].Cpu;
                if (ReferenceEquals(cpu, _debugCpu) || cpu.StopMode != StopMode.NONE || SessionElsewhere(cpu) != null) continue;
                cpu.EnterStopMode(StopMode.PAUSED, AnotherProcessorStoppedReason);
            }
        }

        // One stop is the end of every step of this connection, also of one by a processor that waits in its own
        // halt instruction and so is not held.
        private void EndStepsOfOthers()
        {
            if (!ReferenceEquals(Front, this)) Front.EndStep();
            DapDebugSession[] behind = Front._behind;
            for (int i = 0; i < behind.Length; i++)
            {
                if (!ReferenceEquals(behind[i], this)) behind[i].EndStep();
            }
        }

        // The processor that stopped runs again, so those that were held for it run too.
        private void ReleaseHeldProcessors()
        {
            if (_hasOwnPort) return;
            IReadOnlyList<DebuggableCpu>? all = SeveralProcessors();
            for (int i = 0; all != null && i < all.Count; i++)
            {
                CpuBase cpu = all[i].Cpu;
                if (cpu.StopMode == StopMode.PAUSED && cpu.LastStopReason == AnotherProcessorStoppedReason) cpu.ClearStopMode();
            }
        }

        // Every processor of this connection runs on.
        private void ClearStops()
        {
            DebugCpu!.ClearStopMode();
            PassBreakpointAfterStep();
            if (_hasOwnPort) return;
            IReadOnlyList<DebuggableCpu>? all = SeveralProcessors();
            for (int i = 0; all != null && i < all.Count; i++)
            {
                CpuBase cpu = all[i].Cpu;
                if (cpu.StopMode == StopMode.PAUSED && SessionElsewhere(cpu) == null) cpu.ClearStopMode();
            }
            if (!ReferenceEquals(Front, this)) Front.PassBreakpointAfterStep();
            DapDebugSession[] behind = Front._behind;
            for (int i = 0; i < behind.Length; i++) behind[i].PassBreakpointAfterStep();
        }

        // Runs one instruction of this session's processor. On a machine with several the others may have to
        // go first: only one of the two processors of a C128 has the bus. stopped: a break point of one of
        // them came first, and its own event has told so.
        private long RunOneInstruction(MachineBase machine, out bool stopped)
        {
            stopped = false;
            IReadOnlyList<DebuggableCpu>? all = _hasOwnPort ? null : SeveralProcessors();
            if (all == null) return machine.Run(1);

            long before = DebugCpu!.TotalInstructionsExecuted;
            for (int i = 0; i < MostInstructionsForOneStep; i++)
            {
                machine.Run(1);
                for (int k = 0; k < all.Count; k++)
                {
                    if (all[k].Cpu.StopMode == StopMode.PAUSED && SessionElsewhere(all[k].Cpu) == null) stopped = true;
                }
                long done = DebugCpu!.TotalInstructionsExecuted - before;
                if (stopped || done != 0) return done;
                if (DebugCpu.StopMode != StopMode.NONE) return 0;
            }
            return 0;
        }

        // Whether an access on the bus is this session's processor's own.
        private bool HasTheBus() => _machine is not IMultiCpuDebugMachine several || several.HasBus(_debugCpu!);

        // ── listProcessors ──

        private void HandleListProcessors(DapResponse resp)
        {
            resp.Success = _machine != null;
            if (_machine == null)
            {
                resp.Message = "No machine attached.";
                return;
            }
            ListProcessorsResponseBody body = new ListProcessorsResponseBody();
            IReadOnlyList<DebuggableCpu>? all = SeveralProcessors();
            if (all == null) body.Processors.Add(DescribeProcessor(new DebuggableCpu(OnlyProcessorName, _debugCpu!, true, 0)));
            for (int i = 0; all != null && i < all.Count; i++) body.Processors.Add(DescribeProcessor(all[i]));
            resp.Body = body;
        }

        private ProcessorInfo DescribeProcessor(DebuggableCpu cpu)
        {
            DapDebugSession? elsewhere = SessionElsewhere(cpu.Cpu);
            bool here = _hasOwnPort ? ReferenceEquals(cpu.Cpu, _debugCpu) : elsewhere == null;
            string type = cpu.Cpu.GetType().Name;
            ProcessorInfo info = new ProcessorInfo
            {
                ThreadId = here ? ThreadIdOf(in cpu) : null,
                Name = cpu.Name,
                Type = type.StartsWith("Cpu", StringComparison.Ordinal) && type.Length > 3 ? type.Substring(3) : type,
                Primary = cpu.IsPrimary,
                Port = elsewhere != null && elsewhere.TcpPort > 0 ? elsewhere.TcpPort : null,
            };
            info.InstructionAddressSpaces.Add(DapDataAddressSpace.Virtual);
            info.InstructionAddressSpaces.Add(DapDataAddressSpace.ISpace);
            if (cpu.Cpu.PhysicalFetchAddressMask != 0) info.InstructionAddressSpaces.Add(DapDataAddressSpace.Physical);

            DebuggerProgramKind[] kinds = cpu.Cpu.DebuggerProgramKinds;
            for (int i = 0; i < kinds.Length; i++)
            {
                info.Programs.Add(new ProgramKindInfo
                {
                    Kind = kinds[i].Name,
                    Description = kinds[i].Description,
                    Current = cpu.Cpu.TryGetDebuggerProgram(i, out ulong value) ? kinds[i].Name + ":" + ShowProgramNumber(kinds[i], value) : null,
                });
            }
            return info;
        }
    }
}
