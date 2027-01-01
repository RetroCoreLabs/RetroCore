//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

using Avalonia.Threading;

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;

using RetroCore.Desktop.Debugger.Models;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>Is told how connecting or starting a program went.</summary>
    /// <param name="problem">Why it did not work; empty when it did.</param>
    public delegate void DebuggerAnswered(string problem);

    /// <summary>
    /// Which machine the window looks at: the one in this program, or one in another program that is reached with the
    /// debug protocol.
    /// </summary>
    public partial class DapSession
    {
        // How often the panels are read again when nothing has happened. Another client may have changed something.
        private const int RemoteReadMs = 1000;

        private RemoteDebugger? _remote;

        private delegate void Answered(DapResponse answer);

        /// <summary>Gets whether the window looks at a machine in another program.</summary>
        public bool IsRemote => _remote != null;

        /// <summary>Gets whether the window looks at the machine in this program.</summary>
        public bool IsAttachedHere => _remote == null && _panelEnabled;

        /// <summary>Gets whether there is a machine in this program that the window does not look at.</summary>
        public bool CanAttachHere => !IsAttachedHere && _engine?.CurrentMachine != null;

        /// <summary>Gets whether there is a connection to leave.</summary>
        public bool CanDisconnect => _remote != null || _panelEnabled;

        /// <summary>Gets why <see cref="AttachHere"/> can or cannot be used.</summary>
        public string AttachTip => CanAttachHere ? "Look at the machine that runs in this program"
            : IsAttachedHere ? "The window looks at the machine in this program already"
            : "No machine runs in this program";

        /// <summary>Connects to the debugger of another program.</summary>
        /// <param name="place">Where it is, and what to do there.</param>
        /// <param name="done">Is told how it went, on the UI thread.</param>
        public void Connect(DebuggerPlace place, DebuggerAnswered done)
        {
            Task.Run(() =>
            {
                RemoteDebugger? remote = RemoteDebugger.Open(place, out string problem);
                Dispatcher.UIThread.Post(() =>
                {
                    if (remote != null) Adopt(remote);
                    done(problem);
                });
            });
        }

        /// <summary>Goes back to the machine that runs in this program.</summary>
        public void AttachHere()
        {
            if (!CanAttachHere) return;
            LeaveRemote();
            ClearPanels();
            _engine!.Debug.EnableForPanel();
            _panelEnabled = true;
            SupportsDataBreakpoints = true;
            SupportsStepBack = false;
            LinkChanged();
            Refresh();
        }

        /// <summary>
        /// Starts a program in the machine the window looks at. The debugger is asked to load it and, unless it has
        /// to stop at its first instruction, to let it run.
        /// </summary>
        /// <param name="launch">The program.</param>
        /// <param name="done">Is told how it went, on the UI thread.</param>
        public void Launch(LaunchRequest launch, DebuggerAnswered done)
        {
            Ask(DapCommands.Launch, launch, answer =>
            {
                if (!answer.Success)
                {
                    done(Reason(answer) + ".");
                    return;
                }
                Ask(DapCommands.ConfigurationDone, new ConfigurationDoneRequest(), ready =>
                {
                    done(ready.Success ? string.Empty : Reason(ready) + ".");
                    RefreshNow();
                });
            });
        }

        /// <summary>
        /// Leaves the machine. It runs on: one that the debugger had stopped is continued, unless another debugger
        /// looks at it too.
        /// </summary>
        public void Disconnect()
        {
            if (_remote != null) LeaveRemote();
            else LeaveHere();
            ClearPanels();
            State = DebuggerState.Disconnected;
            ConnectionLabel = "Not connected";
            LinkChanged();
        }

        // ── Requests ────────────────────────────────────────────────────────────────────

        // Sends what the user's action asks for. The machine in this program answers at once; one in another
        // program when it can. The answer is taken on the UI thread either way.
        private void Ask(string command, object? arguments, Answered then)
        {
            AppendProtocolLine("request: " + command);
            RemoteDebugger? remote = _remote;
            if (remote != null)
            {
                remote.Post(() =>
                {
                    DapResponse answer = remote.Send(command, arguments);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (ReferenceEquals(remote, _remote)) Take(answer, then);
                    });
                });
                return;
            }
            DapDebugSession? session = _panelEnabled ? _engine?.Debug.Session : null;
            Take(session == null
                ? new DapResponse { Command = command, Success = false, Message = "No machine is connected" }
                : session.SendRequest(new DapRequest { Command = command, Arguments = arguments }), then);
        }

        private void Take(DapResponse answer, Answered then)
        {
            if (!answer.Success) AppendProtocolLine("refused: " + answer.Command + ": " + answer.Message);
            then(answer);
        }

        // Shows at once what an action changed.
        private void RefreshNow()
        {
            if (_remote != null) _remote.ReadWanted = true;
            Refresh();
        }

        // ── Changing the machine ────────────────────────────────────────────────────────

        private void Adopt(RemoteDebugger remote)
        {
            if (_remote != null) LeaveRemote();
            else LeaveHere();
            ClearPanels();
            _remote = remote;
            remote.Client.Output += OnOutput;
            remote.Client.Stopped += OnRemoteStopped;
            remote.Client.Continued += OnRemoteContinued;
            remote.ConnectionLost += OnConnectionLost;
            SupportsDataBreakpoints = remote.Capabilities.SupportsDataBreakpoints;
            SupportsStepBack = remote.Capabilities.SupportsStepBack;
            ConnectionLabel = remote.Place;
            AppendLine(ConsoleLog, "Connected to " + remote.Place, "info");
            LinkChanged();
            Refresh();
        }

        private void LeaveRemote()
        {
            RemoteDebugger? remote = _remote;
            if (remote == null) return;
            _remote = null;
            remote.Leave();
        }

        private void LeaveHere()
        {
            if (_engine == null || !_panelEnabled) return;
            StopListening();
            DapDebugSession? session = _engine.Debug.Session;
            // Nobody else looks at it, so nobody else could let it go on.
            if (session != null && !session.HasClient && IsStopped) session.Continue();
            _engine.Debug.DisableForPanel();
            _panelEnabled = false;
        }

        private void OnRemoteStopped(StoppedEventBody body)
        {
            AppendProtocolLine("event: stopped");
            WantRead();
        }

        private void OnRemoteContinued(ContinuedEventBody body)
        {
            AppendProtocolLine("event: continued");
            WantRead();
        }

        private void WantRead()
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_remote != null) RefreshNow();
            });
        }

        private void OnConnectionLost(RemoteDebugger remote)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(remote, _remote)) return;
                _remote = null;
                remote.Dispose();
                ClearPanels();
                State = DebuggerState.Disconnected;
                ConnectionLabel = "Connection lost";
                StepMessage = "The connection to " + remote.Place + " was lost.";
                AppendLine(ConsoleLog, StepMessage, "error");
                LinkChanged();
            });
        }

        private void LinkChanged()
        {
            OnPropertyChanged(nameof(IsRemote));
            OnPropertyChanged(nameof(IsAttachedHere));
            OnPropertyChanged(nameof(CanAttachHere));
            OnPropertyChanged(nameof(CanDisconnect));
            OnPropertyChanged(nameof(AttachTip));
        }

        // Nothing of one machine stays on the screen when the window looks at another, or at none.
        private void ClearPanels()
        {
            _standing = false;
            _before.Clear();
            _atStop.Clear();
            _lastDisasmPc = 0xFFFFFFFF;
            _lastBreakpointMarks = -1;
            _allSymbols.Clear();
            _sourcePath = string.Empty;
            Registers.Clear();
            Disassembly.Clear();
            StackFrames.Clear();
            SourceLines.Clear();
            SourceBreakpoints.Clear();
            LineBreakpoints.Clear();
            Watchpoints.Clear();
            MemoryRows.Clear();
            TraceEntries.Clear();
            Threads.Clear();
            Symbols.Clear();
            Modules.Clear();
            TerminalCapture = false;
            TraceEnabled = false;
            TraceStatus = "Trace is off.";
            StepMessage = string.Empty;
            BreakpointMessage = string.Empty;
            StopReason = string.Empty;
            Location = string.Empty;
            ProcessName = string.Empty;
            StatusReport = "Not connected.";
            for (int i = 0; i < Watches.Count; i++)
            {
                Watches[i].Value = "(not evaluated)";
                Watches[i].Changed = false;
            }
        }

        // ── Reading another program ─────────────────────────────────────────────────────

        private void RefreshRemote()
        {
            RemoteDebugger remote = _remote!;
            long now = Environment.TickCount64;
            if (remote.Reading || (!remote.ReadWanted && now - remote.LastRead < RemoteReadMs)) return;
            remote.Reading = true;
            remote.ReadWanted = false;
            remote.LastRead = now;

            // What the panels ask for is taken here, on the thread they live on.
            RemoteView view = new RemoteView
            {
                Memory = ParseHex(MemoryAddressText),
                BytesPerRow = MemoryBytesPerRow < 1 ? 16 : MemoryBytesPerRow,
                Rows = MemoryRowCount < 1 ? 16 : MemoryRowCount,
                UnitBytes = MemoryWidth == Models.MemoryWidthChoice.Word ? 2 : 1,
                Base = MemoryRadix == Models.MemoryRadixChoice.Octal ? NumberBase.Octal : MemoryRadix == Models.MemoryRadixChoice.Decimal ? NumberBase.Decimal : NumberBase.Hex,
                LinesBefore = _disasmLinesBefore,
                Terminal = TerminalCapture,
            };
            for (int i = 0; i < Watches.Count; i++) view.Watches.Add(Watches[i].Expression);

            remote.Post(() =>
            {
                DebugPicture picture = ReadRemote(remote, view);
                Dispatcher.UIThread.Post(() =>
                {
                    remote.Reading = false;
                    if (!ReferenceEquals(remote, _remote)) return;
                    if (remote.Stops.StillTrue(picture))
                    {
                        Show(picture);
                        return;
                    }
                    // It stopped or went on while it was read: some panels would be of the stop before. Read again.
                    AppendTerminal(picture.ConsoleOutput);
                    RefreshNow();
                });
            });
        }

        private sealed class RemoteView
        {
            internal readonly List<string> Watches = new List<string>();
            internal uint Memory;
            internal int BytesPerRow;
            internal int Rows;
            internal int UnitBytes;
            internal NumberBase Base;
            internal int LinesBefore;
            internal bool Terminal;
        }

        // Runs on the connection's thread.
        private static DebugPicture ReadRemote(RemoteDebugger remote, RemoteView view)
        {
            DapAsk ask = remote.Send;
            DebugPicture picture = new DebugPicture
            {
                HasMachine = true,
                Process = remote.Process,
            };
            picture.Running = remote.Stops.Fill(picture);
            picture.Breakpoints = DapReader.Breakpoints(ask);
            picture.Watchpoints = DapReader.Watchpoints(ask);
            picture.Threads = DapReader.Threads(ask);
            DapReader.Stack(ask, picture);
            if (picture.Stack != null && picture.Stack.Count != 0) DapReader.TryAddress(picture.Stack[0].Address, out picture.Pc);
            DapReader.Trace(ask, picture);
            picture.Registers = ReadRemoteRegisters(ask);
            picture.Disassembly = ReadRemoteCode(ask, picture, view.LinesBefore);
            picture.Memory = ReadRemoteMemory(ask, view);
            picture.WatchNames = view.Watches;
            picture.WatchValues = new List<string>(view.Watches.Count);
            for (int i = 0; i < view.Watches.Count; i++) picture.WatchValues.Add(DapReader.Evaluate(ask, view.Watches[i].Trim()));
            if (view.Terminal) picture.ConsoleOutput = DapReader.Body<ConsoleReadResponseBody>(ask, DapCommands.ConsoleRead, null)?.Output ?? string.Empty;
            return picture;
        }

        private static List<RegisterItem>? ReadRemoteRegisters(DapAsk ask)
        {
            List<Scope>? scopes = DapReader.Body<ScopesResponseBody>(ask, DapCommands.Scopes, new ScopesRequest { FrameId = 0 })?.Scopes;
            int reference = 0;
            for (int i = 0; scopes != null && i < scopes.Count && reference == 0; i++)
            {
                if (scopes[i].WellKnownName == DapScopeName.Registers || scopes[i].Name.Contains("egister", StringComparison.Ordinal)) reference = scopes[i].VariablesReference;
            }
            if (reference == 0) return null;
            List<Variable>? values = DapReader.Body<VariablesResponseBody>(ask, DapCommands.Variables, new VariablesRequest { VariablesReference = reference })?.Variables;
            if (values == null) return null;
            List<RegisterItem> list = new List<RegisterItem>(values.Count);
            for (int i = 0; i < values.Count; i++) list.Add(new RegisterItem { Name = values[i].Name, Value = values[i].Value, Width = values[i].Type ?? string.Empty });
            return list;
        }

        private static List<DisasmLineItem>? ReadRemoteCode(DapAsk ask, DebugPicture picture, int before)
        {
            DisassembleRequest request = new DisassembleRequest
            {
                MemoryReference = "0x" + picture.Pc.ToString("X", CultureInfo.InvariantCulture),
                InstructionOffset = -before,
                InstructionCount = before + 32,
            };
            List<DisassembledInstruction>? lines = DapReader.Body<DisassembleResponseBody>(ask, DapCommands.Disassemble, request)?.Instructions;
            if (lines == null) return null;
            List<DisasmLineItem> list = new List<DisasmLineItem>(lines.Count);
            for (int i = 0; i < lines.Count; i++)
            {
                if (!DapReader.TryAddress(lines[i].Address, out uint address)) continue;
                DisasmLineItem line = new DisasmLineItem
                {
                    Addr = address,
                    Address = DapReader.AddressText(address),
                    Text = lines[i].Instruction,
                    IsCurrent = address == picture.Pc,
                };
                CPU.Base.DisassemblyLineKind kind = lines[i].Origin switch
                {
                    "executed" => CPU.Base.DisassemblyLineKind.Executed,
                    "unsure" => CPU.Base.DisassemblyLineKind.Unsure,
                    _ => line.IsCurrent ? CPU.Base.DisassemblyLineKind.Current : CPU.Base.DisassemblyLineKind.Decoded,
                };
                line.Origin = OriginMark(kind);
                line.OriginTip = OriginTip(kind);
                for (int j = 0; picture.Breakpoints != null && j < picture.Breakpoints.Count; j++)
                {
                    if (picture.Breakpoints[j].Address != address) continue;
                    line.HasBreakpoint = picture.Breakpoints[j].Enabled;
                    line.HasBreakpointOff = !picture.Breakpoints[j].Enabled;
                }
                list.Add(line);
            }
            return list;
        }

        private static List<MemoryRowItem>? ReadRemoteMemory(DapAsk ask, RemoteView view)
        {
            ReadMemoryRequest request = new ReadMemoryRequest
            {
                MemoryReference = "0x" + view.Memory.ToString("X", CultureInfo.InvariantCulture),
                Count = view.BytesPerRow * view.Rows,
            };
            ReadMemoryResponseBody? body = DapReader.Body<ReadMemoryResponseBody>(ask, DapCommands.ReadMemory, request);
            if (body?.Data == null) return null;
            byte[] data = Convert.FromBase64String(body.Data);
            return FormatMemory(data, view.Memory, view.BytesPerRow, view.UnitBytes, body.BytesPerAddress ?? 1, view.Memory > 0xFFFF ? 32 : 16, body.BigEndian ?? false, view.Base);
        }
    }
}
