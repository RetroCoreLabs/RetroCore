//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using RetroCore.Common;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Transport;
using RetroCore.Debugger.Dap.Server.Breakpoints;
using RetroCore.Debugger.Dap.Server.CallStack;
using RetroCore.Debugger.Dap.Server.Hosting;
using RetroCore.Debugger.Dap.Server.Transport;
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Server
{
    /// <summary>
    /// Attachable DAP debug session. Implements every contract
    /// <see cref="MachineBase.AttachDebugger"/> recognises
    /// (<see cref="IDebuggerHost"/>, <see cref="ICpuTracer"/>,
    /// <see cref="IWatchpointManager"/>), plus
    /// <see cref="ICallStackTracker"/> and <see cref="IMemoryHookProvider"/>
    /// for richer inspection. A single instance exposes both the in-process
    /// facade (<see cref="IDapRequestSink"/>) and — via <see cref="StartTcp"/>
    /// etc. — any number of external transports.
    /// </summary>
    /// <remarks>
    /// Request routing in this v0.1 skeleton is intentionally minimal: only
    /// <c>initialize</c>, <c>launch</c>, <c>attach</c>, <c>configurationDone</c>,
    /// <c>threads</c>, <c>continue</c>, <c>pause</c>, and
    /// <c>setInstructionBreakpoints</c> are handled; everything else returns
    /// <c>success=false</c> with <see cref="DapErrorCodes.NotSupported"/>.
    /// Additional handlers plug in over time — the routing table is a simple
    /// switch in <see cref="Dispatch"/>.
    /// </remarks>
    public sealed partial class DapDebugSession :
        IDebuggerHost,
        ICallStackTracker,
        IWatchpointManager,
        IVirtualAccessCheck,
        IMemoryHookProvider,
        IDapRequestSink,
        IDisposable
    {
        private readonly DapSessionOptions _options;
        private readonly DapBreakpointTable _breakpoints = new DapBreakpointTable();
        // PCs in _breakpoints that came from the most recent setFunctionBreakpoints
        // request. Tracked separately so re-issuing setFunctionBreakpoints replaces
        // ONLY the function-derived breakpoints — instruction-set BPs co-exist on
        // the same table and must survive a function-BP refresh (DAP wire contract:
        // each setX request is the full state of its own kind, not the global set).
        private readonly HashSet<BreakpointPlace> _functionBreakpointAddresses = new HashSet<BreakpointPlace>();
        private readonly DapCallStackTracker _callStack = new DapCallStackTracker();
        private readonly Dictionary<int, WatchpointEntry> _watchpoints = new Dictionary<int, WatchpointEntry>();

        // The condition and hit count rule of the break points on memory that have one, by the
        // break point's number. Most have none.
        private readonly Dictionary<int, DapBreakpointCheck> _watchpointChecks = new Dictionary<int, DapBreakpointCheck>();
        private int _nextWatchpointId = 1;
        // Exception-filter ids the IDE has enabled via setExceptionBreakpoints.
        // Default: the "cpu" filter is on so a freshly-attached debugger
        // stops on CRASHED/HALT without the user having to flip a toggle.
        private readonly HashSet<string> _activeExceptionFilters = new HashSet<string>(StringComparer.Ordinal) { "cpu" };

        private MachineBase? _machine;
        // The specific CPU this session debugs. For the PRIMARY session this is
        // set to the machine's primary CPU (identical to the historical
        // behaviour). For a
        // SECONDARY per-CPU session (e.g. the C128's Z80, or the LLE-1571
        // drive's 6502) it points at that CPU instead, so breakpoints,
        // register reads, stepping and stop-mode events all operate on the
        // chosen CPU rather than the machine's primary one. Kept in lockstep
        // with _machine: non-null exactly when _machine is non-null.
        private CpuBase? _debugCpu;
        // True when this session was attached to a NON-primary CPU via
        // AttachToCpu. Such a session wires the CPU hooks itself (it does NOT
        // call MachineBase.AttachDebugger, which owns the single primary-CPU
        // Debugger slot) and must therefore unwire them itself on Detach.
        private bool _secondaryCpu;
        // The bus this session is subscribed to for physical watchpoints, and the exact delegate it
        // subscribed, so the subscription can be removed again. Both are null while the session
        // holds no physical watchpoint: see RefreshBusWatch.
        private ISystemBus? _watchedBus;
        private MemoryAccessedHandler? _busHandler;
        private CpuBase? _cacheWatchedCpu;
        private int _nextSeq;
        private bool _disposed;
        private readonly List<IDapServerTransport> _transports = new List<IDapServerTransport>();
        private readonly object _transportsLock = new object();
        private TcpServerTransport? _tcpTransport;
        private bool _waitForClient;
        private DapEventEmittedHandler? _eventEmitted;

        /// <summary>Raised when the DAP client issues <c>continue</c>. Hosts that own a per-frame auto-tick (retrocore-cli, future Avalonia host) wire this to their run-control gate so the CPU resumes ticking when the IDE clicks Continue.</summary>
        public delegate void RunRequestedHandler();

        /// <summary>Raised when the DAP client issues <c>pause</c>, or when <see cref="WaitForClient"/> is set and the session attaches. Hosts wire this to their run-control gate.</summary>
        public delegate void PauseRequestedHandler();

        /// <summary>Fires when the DAP client requests <c>continue</c>.</summary>
        public event RunRequestedHandler? RunRequested;

        /// <summary>Fires when the DAP client requests <c>pause</c>, or when <see cref="WaitForClient"/> is set at attach time.</summary>
        public event PauseRequestedHandler? PauseRequested;

        /// <summary>
        /// When <see langword="true"/>, the session emits a <c>stopped</c> event with
        /// reason <c>entry</c> in response to the client's <c>launch</c> / <c>attach</c>
        /// request, and raises <see cref="PauseRequested"/> on <see cref="Attach"/> so
        /// the host's auto-tick stays gated until the IDE issues <c>continue</c>.
        /// Mirrors nd100x's <c>launch(stopAtEntry=true)</c> pattern. Set before
        /// calling <see cref="Attach"/> for the most predictable behaviour.
        /// </summary>
        public bool WaitForClient
        {
            get => _waitForClient;
            set => _waitForClient = value;
        }

        /// <summary>Options the session was constructed with.</summary>
        public DapSessionOptions Options => _options;

        /// <summary>Underlying breakpoint table — useful for tests and diagnostics.</summary>
        public DapBreakpointTable Breakpoints => _breakpoints;

        /// <summary>True between a successful <see cref="Attach"/> and the next <see cref="Detach"/>.</summary>
        public bool IsAttached => _machine != null;

        /// <summary>The currently-attached machine, or null.</summary>
        public MachineBase? Machine => _machine;

        /// <summary>
        /// The specific CPU this session debugs, or null when detached. Equals
        /// the machine's primary CPU for the default session and the chosen
        /// secondary CPU for a per-CPU session created via
        /// <see cref="AttachToCpu"/>. Non-null exactly when
        /// <see cref="IsAttached"/> is true.
        /// </summary>
        public CpuBase? DebugCpu => _debugCpu;

        /// <summary>Constructor.</summary>
        public DapDebugSession(DapSessionOptions? options = null)
        {
            _options = options ?? new DapSessionOptions();
            _breakpoints.HasAnyChanged += OnHasBreakpointsChanged;
        }

        /// <summary>
        /// Attach the session to <paramref name="machine"/>. Delegates to
        /// <see cref="MachineBase.AttachDebugger"/> which wires
        /// <c>cpu.Debugger</c>, <c>cpu.Tracer</c>, and the bus-level watchpoint
        /// handler automatically. Additionally subscribes to
        /// <c>cpu.StopModeChanged</c> so the session can emit <c>stopped</c>
        /// events when the CPU transitions state.
        /// </summary>
        public void Attach(MachineBase machine)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapDebugSession));
            if (_machine != null) throw new InvalidOperationException("Session is already attached.");
            _machine = machine ?? throw new ArgumentNullException(nameof(machine));
            // Primary session: the debugged CPU is the machine's primary CPU.
            // Keep _debugCpu in lockstep with _machine so DebugCpu is non-null
            // exactly when attached.
            _debugCpu = machine.Cpu;
            _secondaryCpu = false;
            _machine.AttachDebugger(this);
            _callStack.Cpu = _debugCpu;
            // A machine that makes itself a new bus and CPU (MachineBase.ReplaceBusAndCpu) says so,
            // and the session moves over to the new CPU.
            _machine.BusAndCpuReplaced += OnMachineBusAndCpuReplaced;
            RefreshLogicalWatch();
            DebugCpu!.StopModeChanged += OnCpuStopModeChanged;
            // Stream formatted trace lines to the client as output events. The CPU's
            // tracer is the shared GenericDisassemblyTracer (bound on setCpuTracing),
            // not the session — this is the unified, no-stub replacement for the old
            // session-as-ICpuTracer wiring.
            DebugCpu!.OnTraceLine += EmitTraceOutput;

            // WaitForClient: hold the CPU at entry until the IDE issues
            // continue. Two gates need closing: the CPU's own StopMode (so
            // any in-flight Run() bails immediately) and the host's
            // per-frame auto-tick (via PauseRequested). The matching
            // stopped/entry event is emitted from HandleLaunch / HandleAttach
            // so the client sees it as the response to its first DAP request,
            // not before any client has even connected.
            if (_waitForClient)
            {
                StopCpu("entry");
            }

            // nd100x parity: emit thread { reason: started } when the
            // session attaches so the IDE populates its Threads pane
            // without having to call `threads` first. Single-threaded
            // model — ThreadId 1 is the only thread we ever emit.
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Thread,
                Body = new ThreadEventBody
                {
                    Reason = DapThreadEventReason.Started,
                    ThreadId = _threadId,
                }
            });
        }

        /// <summary>
        /// Attach the session to a SPECIFIC non-primary CPU of
        /// <paramref name="machine"/> — the multi-CPU debugging entry point.
        /// Used for the C128's Z80, the LLE-1571 drive's 6502, and any other
        /// secondary CPU a machine exposes via
        /// <see cref="Machines.Base.IMultiCpuDebugMachine"/>.
        /// </summary>
        /// <remarks>
        /// Unlike <see cref="Attach(MachineBase)"/> this does NOT call
        /// <see cref="MachineBase.AttachDebugger"/> — that method owns the
        /// machine's single primary-CPU <c>Debugger</c> slot and would throw if
        /// a primary session is already attached. Instead this wires the
        /// debugger hooks directly onto <paramref name="cpu"/>: its
        /// <c>Debugger</c> (breakpoints), <c>CallStack</c> (stack trace), the
        /// bus watchpoint handler on that CPU's own bus, and the stop-mode /
        /// trace-line events. Each secondary CPU therefore has its own
        /// independent breakpoint/watchpoint/stop state, driven from its own
        /// TCP port.
        /// </remarks>
        /// <param name="machine">The owning machine (needed for whole-machine Run/Reset during stepping).</param>
        /// <param name="cpu">The specific CPU to debug. Must belong to (or be reachable from) the machine.</param>
        public void AttachToCpu(MachineBase machine, CpuBase cpu)
        {
            if (cpu != null && _machine == null) TakeOverFromSessionBehind(cpu);
            BindToCpu(machine, cpu!);
            _hasOwnPort = true;
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Thread,
                Body = new ThreadEventBody
                {
                    Reason = DapThreadEventReason.Started,
                    ThreadId = _threadId,
                }
            });
        }

        private void BindToCpu(MachineBase machine, CpuBase cpu)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapDebugSession));
            if (_machine != null) throw new InvalidOperationException("Session is already attached.");
            _machine = machine ?? throw new ArgumentNullException(nameof(machine));
            _debugCpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _secondaryCpu = true;

            // Wire the debugger hooks directly onto the chosen CPU. This mirrors
            // MachineBase.AttachDebugger's default wiring, but targets `cpu`
            // instead of machine.Cpu so the primary session (if any) is
            // untouched.
            cpu.Debugger = this;
            cpu.CallStack = this;
            _callStack.Cpu = cpu;
            // Physical watchpoints ride the CPU's own bus. For the Z80 this is
            // the same SystemBus as the 8502; for the LLE-1571 drive it is the
            // drive's private bus. Subscribed only while a physical watchpoint exists.
            RefreshBusWatch();
            RefreshLogicalWatch();

            DebugCpu!.StopModeChanged += OnCpuStopModeChanged;
            DebugCpu!.OnTraceLine += EmitTraceOutput;

            if (_waitForClient)
            {
                StopCpu("entry");
            }
        }

        /// <summary>Detach the session from its current machine.</summary>
        public void Detach()
        {
            if (_machine == null) return;
            EndSessionsBehind();
            _machine.BusAndCpuReplaced -= OnMachineBusAndCpuReplaced;
            // Let go of the machine's console: its output is no longer kept for this session.
            _consoleCapture.Disable();
            DebugCpu!.StopModeChanged -= OnCpuStopModeChanged;
            DebugCpu!.OnTraceLine -= EmitTraceOutput;
            // Release the trace tracer we may have bound via setCpuTracing so the
            // detached CPU's hot path returns to zero-cost.
            DebugCpu!.Tracer = null;
            DebugCpu!.TracingEnabled = false;

            // The session subscribes to the bus itself (in both kinds of session), so it
            // unsubscribes itself too.
            StopWatchingBus();
            DebugCpu!.WatchLogicalAccesses(null);

            if (_secondaryCpu)
            {
                // Secondary session wired the CPU hooks itself — unwire them
                // symmetrically (MachineBase.DetachDebugger only knows about
                // the primary CPU it wired in AttachDebugger).
                if (ReferenceEquals(DebugCpu!.CallStack, this)) DebugCpu!.CallStack = null;
                if (ReferenceEquals(DebugCpu!.Debugger, this)) DebugCpu!.Debugger = null;
            }
            else
            {
                _machine.DetachDebugger();
            }

            _secondaryCpu = false;
            _hasOwnPort = false;
            _debugCpu = null;
            _machine = null;
        }

        /// <summary>
        /// The machine has put a new bus and a new CPU in the place of the ones this session was
        /// attached to (<c>MachineBase.ReplaceBusAndCpu</c>). The machine base has already moved the
        /// debugger slot, the call stack and the tracer slot to the new CPU; the session moves its
        /// own hooks here.
        /// </summary>
        /// <remarks>
        /// A session that is looking at another CPU of the machine (after <see cref="RebindCpu"/>)
        /// is left alone. Instruction tracing that was switched on for the old CPU is switched off:
        /// its tracer was built for that CPU object. Break points stay, they are kept by address.
        /// </remarks>
        /// <param name="oldBus">The bus the machine had before.</param>
        /// <param name="oldCpu">The CPU the machine had before.</param>
        private void OnMachineBusAndCpuReplaced(ISystemBus oldBus, CpuBase oldCpu)
        {
            if (_machine == null || _secondaryCpu || !ReferenceEquals(_debugCpu, oldCpu)) return;

            oldCpu.StopModeChanged -= OnCpuStopModeChanged;
            oldCpu.OnTraceLine -= EmitTraceOutput;
            oldCpu.Tracer = null;
            oldCpu.TracingEnabled = false;
            StopWatchingBus();
            oldCpu.WatchLogicalAccesses(null);

            EndStep();
            _debugCpu = _machine.Cpu;
            _callStack.Cpu = _debugCpu;
            _debugCpu.StopModeChanged += OnCpuStopModeChanged;
            _debugCpu.OnTraceLine += EmitTraceOutput;
            RefreshBusWatch();
            RefreshLogicalWatch();
        }

        /// <summary>
        /// Re-point an ALREADY-ATTACHED session at a different CPU of the same
        /// machine, keeping the machine attachment, transports and breakpoint
        /// table intact. This is what the CLI <c>cpu.switch</c> command uses so
        /// that <c>cpu.pc</c>, <c>cpu.reg</c>, stepping, etc. — all of which
        /// route through this session — operate on the newly-selected CPU.
        /// </summary>
        /// <remarks>
        /// The current CPU's debugger hooks are unwired and the target CPU's are
        /// wired directly (the same direct-wire path <see cref="AttachToCpu"/>
        /// uses). Rebinding to the machine's primary CPU is allowed and simply
        /// re-selects it. No-op when already bound to <paramref name="cpu"/>.
        /// </remarks>
        /// <param name="cpu">The CPU to switch this session's focus to.</param>
        public void RebindCpu(CpuBase cpu)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapDebugSession));
            if (_machine == null) throw new InvalidOperationException("Session is not attached.");
            if (cpu == null) throw new ArgumentNullException(nameof(cpu));
            if (ReferenceEquals(_debugCpu, cpu)) return;
            TakeOverFromSessionBehind(cpu);
            // A step belongs to the processor that was to make it.
            EndStep();
            _standsAfterStep = false;

            // ── Unwire the CPU we are leaving ──
            CpuBase? old = _debugCpu;
            if (old != null)
            {
                old.StopModeChanged -= OnCpuStopModeChanged;
                old.OnTraceLine -= EmitTraceOutput;
                old.Tracer = null;
                old.TracingEnabled = false;
                StopWatchingBus();
                old.WatchLogicalAccesses(null);
                if (_secondaryCpu)
                {
                    if (ReferenceEquals(old.CallStack, this)) old.CallStack = null;
                    if (ReferenceEquals(old.Debugger, this)) old.Debugger = null;
                }
                else
                {
                    // The leaving CPU was wired through MachineBase.AttachDebugger —
                    // unwind that so the machine's primary Debugger slot is freed.
                    _machine.DetachDebugger();
                }
            }

            // ── Wire the CPU we are switching to (direct-wire path) ──
            _debugCpu = cpu;
            _secondaryCpu = true;
            cpu.Debugger = this;
            cpu.CallStack = this;
            _callStack.Cpu = cpu;
            RefreshBusWatch();
            RefreshLogicalWatch();
            cpu.StopModeChanged += OnCpuStopModeChanged;
            cpu.OnTraceLine += EmitTraceOutput;
        }

        // ── Transport control (extension points — v0.1 is in-proc-only) ──

        /// <summary>
        /// Start a TCP listener on <paramref name="port"/>. Any number of clients
        /// can connect; events broadcast to all of them, requests route through
        /// <see cref="SendRequest"/>. Pass <c>0</c> to let the OS assign a port —
        /// read <see cref="TcpPort"/> afterwards to find out which.
        /// </summary>
        /// <param name="port">TCP port to bind. <c>0</c> = OS-assigned.</param>
        /// <param name="bindAddress">
        /// Network interface to bind. <see langword="null"/> defaults to <see cref="System.Net.IPAddress.Loopback"/>
        /// (127.0.0.1) — same-machine connections only. Pass <see cref="System.Net.IPAddress.Any"/> (0.0.0.0)
        /// to accept connections from any interface, including WSL or remote hosts. WARNING: doing so on a
        /// machine reachable from an untrusted network exposes the debugger; consider firewall rules.
        /// </param>
        public void StartTcp(int port = Protocol.Constants.DapProtocolVersion.DefaultTcpPort, System.Net.IPAddress? bindAddress = null)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapDebugSession));
            if (_tcpTransport != null) return;
            System.Net.IPAddress address = bindAddress ?? System.Net.IPAddress.Loopback;
            TcpServerTransport tcp = new TcpServerTransport(address, port);
            tcp.ClientConnected += OnTcpClientConnected;
            tcp.ClientDisconnected += OnTcpClientDisconnected;
            tcp.MessageTransferred += Statistics.RecordMessage;
            StartServing(tcp);
            Statistics.Initialize(tcp.ActualPort);
            _tcpTransport = tcp;
            lock (_transportsLock) { _transports.Add(tcp); }
            ClientsChanged();
        }

        /// <summary>Port the TCP listener is actually bound to (0 when <see cref="StartTcp"/> hasn't been called).</summary>
        public int TcpPort => _tcpTransport?.ActualPort ?? 0;

        /// <summary>
        /// Registers a custom <see cref="IDapServerTransport"/> (e.g. a browser WebSocket bridge that cannot
        /// open a raw socket) onto this session, wired to the same request-dispatch + event-broadcast path
        /// the built-in transports use. The transport then drives — and receives events from — the SAME
        /// single debug session, so an external DAP client tunnelled through it is just another client
        /// alongside the in-process panel.
        /// </summary>
        /// <param name="transport">The transport to start and register. Must not be <see langword="null"/>.</param>
        public void AddTransport(IDapServerTransport transport)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapDebugSession));
            if (transport == null) throw new ArgumentNullException(nameof(transport));
            StartServing(transport);
            lock (_transportsLock) { _transports.Add(transport); }
            ClientsChanged();
        }

        /// <summary>Stops and unregisters a transport previously added via <see cref="AddTransport"/>.</summary>
        /// <param name="transport">The transport to remove. Ignored when <see langword="null"/>.</param>
        public void RemoveTransport(IDapServerTransport transport)
        {
            if (transport == null) return;
            lock (_transportsLock) { _transports.Remove(transport); }
            ClientsChanged();
            transport.Stop();
        }

        /// <summary>Stop every transport that was started on this session.</summary>
        public void StopTransports()
        {
            IDapServerTransport[] snapshot;
            lock (_transportsLock)
            {
                snapshot = _transports.ToArray();
                _transports.Clear();
            }
            ClientsChanged();
            for (int i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].Dispose();
            }
            _tcpTransport = null;
        }

        /// <summary>Start a Unix-domain-socket listener at <paramref name="path"/>.</summary>
        public void StartUnixSocket(string path)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapDebugSession));
            UnixSocketServerTransport u = new UnixSocketServerTransport(path);
            StartServing(u);
            lock (_transportsLock) { _transports.Add(u); }
            ClientsChanged();
        }

        /// <summary>Start a named-pipe listener at <paramref name="pipeName"/>.</summary>
        public void StartNamedPipe(string pipeName)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapDebugSession));
            NamedPipeServerTransport p = new NamedPipeServerTransport(pipeName);
            StartServing(p);
            lock (_transportsLock) { _transports.Add(p); }
            ClientsChanged();
        }

        /// <summary>Start stdio adapter mode — reads from stdin, writes to stdout.</summary>
        public void StartStdio()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapDebugSession));
            StdioServerTransport s = new StdioServerTransport();
            StartServing(s);
            lock (_transportsLock) { _transports.Add(s); }
            ClientsChanged();
        }

        /// <summary>
        /// Overload for tests — lets callers inject arbitrary streams instead of
        /// binding to the real process's stdin/stdout.
        /// </summary>
        public void StartStdio(System.IO.Stream input, System.IO.Stream output)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapDebugSession));
            StdioServerTransport s = new StdioServerTransport(input, output);
            StartServing(s);
            lock (_transportsLock) { _transports.Add(s); }
            ClientsChanged();
        }

        // ── IDapRequestSink ───────────────────────────────────────────────

        /// <inheritdoc/>
        /// <remarks>Somebody who listens counts as a client (<see cref="HasClient"/>).</remarks>
        public event DapEventEmittedHandler? EventEmitted
        {
            add
            {
                lock (_transportsLock) { _eventEmitted += value; }
                ClientsChanged();
            }
            remove
            {
                bool last;
                lock (_transportsLock)
                {
                    _eventEmitted -= value;
                    last = _eventEmitted == null;
                }
                ClientsChanged();
                if (last) ClientGone(s_clientInThisProgram);
            }
        }

        /// <inheritdoc/>
        public DapResponse SendRequest(DapRequest request)
        {
            return Answer(request, noted: true);
        }

        /// <summary>
        /// Answers a request as <see cref="SendRequest"/> does, without a note of it in the history and the activity
        /// log: for a window in the same program that looks several times a second and would fill both with its own
        /// questions.
        /// </summary>
        /// <param name="command">The request, one of <see cref="DapCommands"/>.</param>
        /// <param name="arguments">Its arguments, or null.</param>
        /// <returns>The answer.</returns>
        public DapResponse Look(string command, object? arguments = null)
        {
            return Answer(new DapRequest { Command = command, Arguments = arguments }, noted: false);
        }

        private DapResponse Answer(DapRequest request, bool noted)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DapDebugSession));
            if (request == null) throw new ArgumentNullException(nameof(request));

            DapResponse resp = new DapResponse
            {
                Seq = System.Threading.Interlocked.Increment(ref _nextSeq),
                RequestSeq = request.Seq,
                Command = request.Command,
                Success = false,
            };

            // Every request and its answer go into the history and the activity log, with the
            // time the request took (the host's clock - it is the person at the debugger who waits).
            // The two requests that read those lists are not noted in them: a window that asks
            // once a second would fill the lists with its own questions.
            noted &= request.Command != DapCommands.GetServerHistory && request.Command != DapCommands.GetServerStatistics;
            if (noted) NoteRequestIn(request);
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                TakeTurn(() => DispatchForRequester(request, resp));
            }
            catch (Exception ex)
            {
                resp.Success = false;
                resp.Message = ex.Message;
                resp.Body = null;
            }
            if (noted) NoteAnswerOut(resp, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return resp;
        }

        /// <summary>Emit <paramref name="evt"/> to every currently-subscribed transport.</summary>
        /// <remarks>
        /// An event that a connected client's request causes goes out after the answer to it.
        /// </remarks>
        /// <param name="evt">The event.</param>
        public void EmitEvent(DapEvent evt)
        {
            if (_front != null)
            {
                _front.EmitEvent(evt);
                return;
            }
            if (HoldEvent(evt)) return;
            evt.Seq = System.Threading.Interlocked.Increment(ref _nextSeq);
            NoteEventOut(evt);
            _eventEmitted?.Invoke(evt);
            IDapServerTransport[] snapshot;
            lock (_transportsLock) { snapshot = _transports.ToArray(); }
            for (int i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].Broadcast(evt);
            }
        }

        /// <inheritdoc/>
        public event DapReverseRequestEmittedHandler? ReverseRequestEmitted;

        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, System.Threading.ManualResetEventSlim> _reverseWaiters
            = new System.Collections.Concurrent.ConcurrentDictionary<int, System.Threading.ManualResetEventSlim>();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, DapResponse> _reverseResponses
            = new System.Collections.Concurrent.ConcurrentDictionary<int, DapResponse>();

        /// <summary>
        /// Issue a reverse request (<c>runInTerminal</c> / <c>startDebugging</c>) to
        /// the attached client and block until the client replies or
        /// <paramref name="timeoutMs"/> elapses.
        /// </summary>
        /// <param name="command">Reverse-request command name.</param>
        /// <param name="arguments">Typed argument DTO.</param>
        /// <param name="timeoutMs">Wait budget for the client's response.</param>
        /// <returns>The client's response; <see cref="DapResponse.Success"/>=false on timeout.</returns>
        public DapResponse SendReverseRequest(string command, object? arguments, int timeoutMs = 5000)
        {
            int seq = System.Threading.Interlocked.Increment(ref _nextSeq);
            DapRequest req = new DapRequest { Seq = seq, Command = command, Arguments = arguments };

            System.Threading.ManualResetEventSlim gate = new System.Threading.ManualResetEventSlim(false);
            _reverseWaiters[seq] = gate;

            // In-proc path: deliver to the subscribed client via IDapRequestSink.
            ReverseRequestEmitted?.Invoke(req);

            // TCP path: broadcast the request to connected clients. Spec says the adapter
            // routes reverse requests to the session client; with multiple clients we route
            // to all and accept the first response.
            IDapServerTransport[] snapshot;
            lock (_transportsLock) { snapshot = _transports.ToArray(); }
            for (int i = 0; i < snapshot.Length; i++)
            {
                // Encode as an "event" frame on the wire? No — reverse requests are a request
                // frame from server side. TcpServerTransport's current API exposes Broadcast(event)
                // only, so we document the limitation: reverse requests are in-proc only for v1.
                // A TCP transport that wants to carry them should add a BroadcastRequest method.
            }

            try
            {
                if (!gate.Wait(timeoutMs))
                {
                    return new DapResponse
                    {
                        RequestSeq = seq,
                        Command = command,
                        Success = false,
                        Message = "Reverse request '" + command + "' timed out after " + timeoutMs + " ms",
                    };
                }
                _reverseResponses.TryRemove(seq, out DapResponse? resp);
                return resp ?? new DapResponse { RequestSeq = seq, Command = command, Success = false, Message = "no response" };
            }
            finally
            {
                _reverseWaiters.TryRemove(seq, out _);
                gate.Dispose();
            }
        }

        /// <inheritdoc/>
        public void DeliverReverseResponse(DapResponse response)
        {
            if (response == null) return;
            _reverseResponses[response.RequestSeq] = response;
            if (_reverseWaiters.TryGetValue(response.RequestSeq, out System.Threading.ManualResetEventSlim? gate))
            {
                gate.Set();
            }
        }

        // ── Request dispatch ──────────────────────────────────────────────

        private void Dispatch(DapRequest request, DapResponse resp)
        {
            if (!TryDispatchToProcessors(request, resp)) DispatchHere(request, resp);
        }

        // Answers a request for the processor this session is bound to.
        private void DispatchHere(DapRequest request, DapResponse resp)
        {
            switch (request.Command)
            {
                case DapCommands.Initialize:
                    HandleInitialize(resp);
                    return;
                case DapCommands.Launch:
                    HandleLaunch(request, resp);
                    return;
                case DapCommands.Attach:
                    HandleAttach(request, resp);
                    return;
                case DapCommands.ConfigurationDone:
                    HandleConfigurationDone(resp);
                    return;
                case DapCommands.Disconnect:
                    HandleDisconnect(request, resp);
                    return;
                case DapCommands.Terminate:
                    HandleTerminate(resp);
                    return;
                case DapCommands.Restart:
                    HandleRestart(request, resp);
                    return;
                case DapCommands.Threads:
                    HandleThreads(resp);
                    return;
                case DapCommands.Continue:
                    HandleContinue(resp);
                    return;
                case DapCommands.Pause:
                    HandlePause(resp);
                    return;
                case DapCommands.StepOut:
                    HandleStepOut(request, resp);
                    return;
                case DapCommands.Next:
                case DapCommands.StepOverOld:
                case DapCommands.StepIn:
                case DapCommands.StepBack:
                case DapCommands.ReverseContinue:
                    HandleStep(request, resp);
                    return;
                case DapCommands.Goto:
                    HandleGoto(request, resp);
                    return;
                case DapCommands.RestartFrame:
                    HandleRestartFrame(resp);
                    return;
                case DapCommands.SetExpression:
                    HandleSetExpression(resp);
                    return;
                case DapCommands.StepInTargets:
                    HandleStepInTargets(resp);
                    return;
                case DapCommands.GotoTargets:
                    HandleGotoTargets(request, resp);
                    return;
                case DapCommands.Completions:
                    HandleCompletions(resp);
                    return;
                case DapCommands.TerminateThreads:
                    HandleTerminateThreads(resp);
                    return;
                case DapCommands.BreakpointLocations:
                    HandleBreakpointLocations(request, resp);
                    return;
                case DapCommands.SetInstructionBreakpoints:
                    HandleSetInstructionBreakpoints(request, resp);
                    return;
                case DapCommands.SetBreakpoints:
                    HandleSetBreakpoints(request, resp);
                    return;
                case DapCommands.SetFunctionBreakpoints:
                    HandleSetFunctionBreakpoints(request, resp);
                    return;
                case DapCommands.SetDataBreakpoints:
                    HandleSetDataBreakpoints(request, resp);
                    return;
                case DapCommands.DataBreakpointInfo:
                    HandleDataBreakpointInfo(request, resp);
                    return;
                case DapCommands.SetExceptionBreakpoints:
                    HandleSetExceptionBreakpoints(request, resp);
                    return;
                case DapCommands.StackTrace:
                    HandleStackTrace(request, resp);
                    return;
                case DapCommands.Scopes:
                    HandleScopes(resp);
                    return;
                case DapCommands.Variables:
                    HandleVariables(request, resp);
                    return;
                case DapCommands.SetVariable:
                    HandleSetVariable(request, resp);
                    return;
                case DapCommands.Evaluate:
                    HandleEvaluate(request, resp);
                    return;
                case DapCommands.ReadMemory:
                    HandleReadMemory(request, resp);
                    return;
                case DapCommands.WriteMemory:
                    HandleWriteMemory(request, resp);
                    return;
                case DapCommands.Disassemble:
                    HandleDisassemble(request, resp);
                    return;
                case DapCommands.Modules:
                    HandleModules(resp);
                    return;
                case DapCommands.LoadedSources:
                    HandleLoadedSources(resp);
                    return;
                case DapCommands.Source:
                    HandleSource(request, resp);
                    return;
                case DapCommands.ExceptionInfo:
                    HandleExceptionInfo(resp);
                    return;
                case DapCommands.SymbolList:
                case DapCommands.SymbolListOld:
                    HandleSymbolList(resp);
                    return;
                case DapCommands.ConsoleEnable:
                case DapCommands.ConsoleEnableOld:
                    HandleConsoleEnable(request, resp);
                    return;
                case DapCommands.ConsoleRead:
                case DapCommands.ConsoleReadOld:
                    HandleConsoleRead(resp);
                    return;
                case DapCommands.ConsoleWrite:
                case DapCommands.ConsoleWriteOld:
                    HandleConsoleWrite(request, resp);
                    return;
                case DapCommands.ListInstructionBreakpoints:
                    HandleListInstructionBreakpoints(resp);
                    return;
                case DapCommands.GetServerHistory:
                    HandleGetServerHistory(request, resp);
                    return;
                case DapCommands.GetServerStatistics:
                    HandleGetServerStatistics(resp);
                    return;
                case DapCommands.SetBreakpointEnabled:
                    HandleSetBreakpointEnabled(request, resp);
                    return;
                case DapCommands.ListDataBreakpoints:
                    HandleListDataBreakpoints(resp);
                    return;
                case DapCommands.SetRadix:
                    HandleSetRadix(request, resp);
                    return;
                case DapCommands.ListProcessors:
                    HandleListProcessors(resp);
                    return;
                case DapCommands.SetCpuTracing:
                    HandleSetCpuTracing(request, resp);
                    return;
                case DapCommands.GetCpuTraceRing:
                    HandleGetCpuTraceRing(request, resp);
                    return;
                case DapCommands.SetCpuTraceFile:
                    HandleSetCpuTraceFile(request, resp);
                    return;
                case DapCommands.Cancel:
                    resp.Success = true;
                    return;
            }

            resp.Success = false;
            resp.Message = "Command not supported: " + request.Command;
        }

        private void HandleInitialize(DapResponse resp)
        {
            resp.Success = true;
            resp.Body = _options.Capabilities;
            // A client begins: its launch waits for its own "configurationDone".
            _configurationDone = false;
            // Goes out after the answer (Serve): the protocol allows no event before it.
            EmitEvent(new DapEvent { Event = DapEventNames.Initialized });
        }

        private void HandleLaunch(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.LaunchRequest? launch = DeserialiseArgs<Protocol.Requests.LaunchRequest>(req.Arguments);
            if (!TryTakeRadixArgument(launch?.Radix, resp)) return;
            // A program file named in the launch is handed to the machine first; a launch whose
            // program cannot be loaded is refused and changes nothing.
            bool programLoaded = false;
            bool startsItself = false;
            uint programStart = 0;
            if (launch != null && !string.IsNullOrEmpty(launch.Program))
            {
                // A machine that starts its programs itself is let to, and stops at the first instruction.
                if (launch.StopOnEntry && string.IsNullOrWhiteSpace(launch.TextStart) && _machine is IProgramStartAddress starter)
                {
                    startsItself = starter.TryFindProgramStart(launch.Program, out programStart);
                }
                if (!TryLoadLaunchProgram(launch.Program, launch.TextStart, launch.StopOnEntry && !startsItself, out string loadProblem))
                {
                    resp.Success = false;
                    resp.Message = loadProblem;
                    return;
                }
                programLoaded = true;
                if (startsItself) StopAtProgramStart(programStart);
            }
            resp.Success = true;
            _startedByLaunch = true;
            // In-proc launch has no debuggee to spawn — the machine is already running in the host process.
            // Fire process event so clients get a populated threads view.
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Process,
                Body = new ProcessEventBody
                {
                    Name = _options.ServerName,
                    IsLocalProcess = true,
                    StartMethod = "launch",
                }
            });
            // A machine held for the first client is reported as stopped at entry; otherwise
            // the client's own wish to stop at entry is carried out.
            if (!EmitWaitForClientStoppedIfRequested())
            {
                if (launch != null && launch.StopOnEntry && !startsItself) StopAtEntryForClient();
                // Its break points may not have come yet.
                else if (programLoaded && !_configurationDone) HoldForConfiguration();
                // A program that was loaded is started, as the client asked by not asking for a
                // stop at entry: a machine that stood paused runs on.
                else if (programLoaded) StartLaunchedProgram();
            }
        }

        private void HandleAttach(DapRequest req, DapResponse resp)
        {
            resp.Success = _machine != null;
            if (!resp.Success)
            {
                resp.Message = "No machine attached — call Attach() before requests.";
                return;
            }
            Protocol.Requests.AttachRequest? args = DeserialiseArgs<Protocol.Requests.AttachRequest>(req.Arguments);
            if (!TryTakeRadixArgument(args?.Radix, resp)) return;
            _startedByLaunch = false;
            if (!EmitWaitForClientStoppedIfRequested())
            {
                WelcomeJoiningClient(args != null && (args.Stop == true || args.StopOnEntry == true));
            }
        }

        // Mirror nd100x's launch(stopAtEntry=true) pattern: when the host
        // requested wait-for-client at attach time, send a synthetic
        // stopped/entry event in response to the first launch/attach
        // request so the IDE knows to inspect CPU state before any
        // instruction executes. Single-shot — flips _waitForClient off so a
        // later client re-attach doesn't re-stop.
        // Says whether the machine was held for the client and reported as stopped at entry.
        private bool EmitWaitForClientStoppedIfRequested()
        {
            if (!_waitForClient) return false;
            _waitForClient = false;
            // Set running since then by its user: it does not wait any more, and it does not stand at entry.
            if (DebugCpu!.StopMode == StopMode.NONE) return false;
            TellStopped(new StoppedEventBody
            {
                Reason = DapStopReason.Entry,
                ThreadId = _threadId,
                AllThreadsStopped = true,
                Description = "Stopped at entry — waiting for debugger.",
            });
            return true;
        }

        private void HandleThreads(DapResponse resp)
        {
            resp.Success = true;
            resp.Body = new Protocol.Responses.ThreadsResponseBody
            {
                Threads = new List<Protocol.Types.Thread>
                {
                    new Protocol.Types.Thread { Id = 1, Name = _options.ServerName }
                }
            };
        }

        /// <summary>
        /// Resumes the CPU and notifies clients — the host-initiated equivalent of a DAP continue.
        /// </summary>
        /// <remarks>
        /// Clears the CPU stop mode, emits the <c>continued</c> event (so an attached IDE leaves its
        /// paused state), and raises <see cref="RunRequested"/> so the host re-opens its auto-tick.
        /// An in-app debugger's Run button calls this so it drives the same path as a DAP client.
        /// </remarks>
        public void Continue() => TakeTurn(ContinueNow);

        private void ContinueNow()
        {
            MachineBase? m = _machine;
            if (m == null)
            {
                return;
            }

            Front._heldForConfiguration = false;
            ClearStops();
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Continued,
                Body = new ContinuedEventBody { ThreadId = _threadId, AllThreadsContinued = true }
            });
            LetMachineRun();
        }

        /// <summary>
        /// Stops the CPU and notifies clients — the host-initiated equivalent of a DAP pause.
        /// </summary>
        /// <remarks>
        /// Enters the PAUSED stop mode (which emits a <c>stopped</c> event via the CPU's
        /// StopModeChanged hook, so an attached IDE shows the pause) and raises
        /// <see cref="PauseRequested"/> so the host parks its auto-tick. An in-app debugger's Pause
        /// button calls this so it drives the same path as a DAP client.
        /// </remarks>
        public void Pause() => TakeTurn(PauseNow);

        private void PauseNow()
        {
            MachineBase? m = _machine;
            if (m == null)
            {
                return;
            }

            if (Front._heldForConfiguration)
            {
                // The CPU stands already, and nobody was told: to the clients the program runs.
                Front._heldForConfiguration = false;
                TellStopped(new StoppedEventBody { Reason = DapStopReason.Pause, Description = "user pause", ThreadId = _threadId, AllThreadsStopped = true });
                return;
            }
            StopCpu("user pause");
        }

        private void HandleContinue(DapResponse resp)
        {
            MachineBase? m = _machine;
            if (m == null)
            {
                resp.Success = false;
                resp.Message = "No machine attached.";
                return;
            }

            Continue();
            resp.Success = true;
            resp.Body = new Protocol.Responses.ContinueResponseBody { AllThreadsContinued = true };
        }

        private void HandlePause(DapResponse resp)
        {
            MachineBase? m = _machine;
            if (m == null)
            {
                resp.Success = false;
                resp.Message = "No machine attached.";
                return;
            }

            Pause();
            resp.Success = true;
        }

        private void HandleSetInstructionBreakpoints(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.SetInstructionBreakpointsRequest? args = DeserialiseArgs<Protocol.Requests.SetInstructionBreakpointsRequest>(req.Arguments);

            // Capture existing state so we can emit `breakpoint` events for every
            // net-new / removed breakpoint. Spec requires per-change events.
            List<int> previousIds = new List<int>();
            foreach (DapBreakpointTable.BreakpointEntry entry in _breakpoints.Snapshot())
            {
                // A one-time stop of a step over or step out is not the client's break point
                // and is not taken away below.
                // A break point of a function list or of a source file's list stays as well.
                if (entry.IsOneShot) continue;
                if (_functionBreakpointAddresses.Contains(entry.Place) || IsSourceBreakpoint(entry.Place)) continue;
                previousIds.Add(entry.Id);
            }
            _instructionBreakpointAddresses.Clear();

            // A break point that is in the new list unchanged stays as it is.
            HashSet<int> kept = new HashSet<int>();
            List<Protocol.Types.Breakpoint> result = new List<Protocol.Types.Breakpoint>();
            List<Protocol.Types.Breakpoint> added = new List<Protocol.Types.Breakpoint>();
            if (args?.Breakpoints != null)
            {
                for (int i = 0; i < args.Breakpoints.Count; i++)
                {
                    Protocol.Types.InstructionBreakpoint bp = args.Breakpoints[i];
                    if (!TryReadPlace(bp, out BreakpointPlace place, out string placeError))
                    {
                        result.Add(RefusedBreakpoint(placeError));
                        continue;
                    }
                    // A condition or hit count that cannot be read is refused here, with the
                    // reason: a break point that silently never fires looks like a program
                    // that never gets there.
                    if (!TryReadBreakpointCheck(bp.Condition, bp.HitCondition, out DapBreakpointCheck? check, out string checkError, logMessage: bp.LogMessage))
                    {
                        Protocol.Types.Breakpoint refused = RefusedBreakpoint(checkError);
                        refused.InstructionReference = WriteReference(in place);
                        result.Add(refused);
                        continue;
                    }
                    bool same = _breakpoints.TryFindSame(place, bp.Condition, bp.HitCondition, bp.LogMessage, out int id);
                    if (!same) id = _breakpoints.AddAt(place, bp.Condition, bp.HitCondition, check, bp.LogMessage);
                    kept.Add(id);
                    _instructionBreakpointAddresses.Add(place);
                    Protocol.Types.Breakpoint resolved = new Protocol.Types.Breakpoint { Id = id, Verified = true };
                    DescribePlace(resolved, in place);
                    result.Add(resolved);
                    if (!same) added.Add(resolved);
                }
            }

            // The rest of the old list goes: what is not in the new one, and what was replaced at
            // its address. A one-time stop that lies on top of one of them stays.
            int gone = 0;
            for (int i = 0; i < previousIds.Count; i++)
            {
                int id = previousIds[i];
                if (kept.Contains(id) && _breakpoints.TryGetPlace(id, out _)) continue;
                _breakpoints.Remove(id);
                previousIds[gone++] = id;
            }
            previousIds.RemoveRange(gone, previousIds.Count - gone);
            resp.Success = true;
            resp.Body = new Protocol.Responses.SetBreakpointsResponseBody { Breakpoints = result };

            // Spec: emit a `breakpoint` event for each added + each removed bp so UIs stay in sync.
            for (int i = 0; i < added.Count; i++)
            {
                EmitEvent(new DapEvent
                {
                    Event = DapEventNames.Breakpoint,
                    Body = new BreakpointEventBody
                    {
                        Reason = DapBreakpointEventReason.New,
                        Breakpoint = added[i],
                    }
                });
            }
            for (int i = 0; i < previousIds.Count; i++)
            {
                EmitEvent(new DapEvent
                {
                    Event = DapEventNames.Breakpoint,
                    Body = new BreakpointEventBody
                    {
                        Reason = DapBreakpointEventReason.Removed,
                        Breakpoint = new Protocol.Types.Breakpoint { Id = previousIds[i], Verified = false },
                    }
                });
            }
        }

        private void HandleDisconnect(DapRequest req, DapResponse resp)
        {
            Front.EndStepsAskedForBy(Front._requester);
            MachineBase? m = _machine;
            if (m != null)
            {
                // The client may ask for the machine to be left stopped when it goes ("end the
                // machine" or "leave it suspended": for an emulated machine both mean stopped
                // and kept). Without a wish the Debug Adapter Protocol decides by how the session
                // began: what a launch started is ended, what was attached to runs on.
                Protocol.Requests.DisconnectRequest? args = DeserialiseArgs<Protocol.Requests.DisconnectRequest>(req.Arguments);
                if (args?.Restart != true) ForgetSourceBreakpoints();
                if (LeavingEndsTheMachine(args))
                {
                    LeaveMachineStoppedForLeavingClient();
                }
                else
                {
                    ClearStops();
                    // What the debugger held runs on, as it did before the client came.
                    if (Front._holdsMachine) LetMachineRun();
                }
                _heldForConfiguration = false;
            }
            resp.Success = true;
            // nd100x parity: emit thread { reason: exited } and exited
            // (exit-code 0) ahead of terminated so the IDE collapses its
            // Threads pane cleanly. Terminated is the session-level event;
            // exited is the debuggee-process event — both are expected by
            // VS Code's lifecycle state machine.
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Thread,
                Body = new ThreadEventBody
                {
                    Reason = DapThreadEventReason.Exited,
                    ThreadId = _threadId,
                }
            });
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Exited,
                Body = new ExitedEventBody { ExitCode = 0 }
            });
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Terminated,
                Body = new TerminatedEventBody()
            });
        }

        private void HandleRestart(DapRequest req, DapResponse resp)
        {
            MachineBase? m = _machine;
            if (m == null)
            {
                resp.Success = false;
                resp.Message = "No machine attached.";
                return;
            }
            m.Reset();
            // The user's break points stay (decided by Ronny, 2026-12-29); the Debug Adapter Protocol says
            // nothing about them. A step that was under way ends, and its hidden stop with it.
            EndStep();
            EndStepsOfOthers();
            _callStack.Clear();
            resp.Success = true;
            // The client sends its launch or attach settings again; "stop at entry" among them counts.
            Protocol.Requests.RestartRequest? args = DeserialiseArgs<Protocol.Requests.RestartRequest>(req.Arguments);
            if (args?.Arguments?.StopOnEntry == true) StopAtEntryForClient();
        }

        /// <summary>
        /// Handle the DAP <c>stepOut</c> command: query the attached
        /// call-stack tracker for the deepest frame's return PC, install a
        /// one-shot instruction breakpoint at that PC, and resume execution.
        /// When the BP fires, the existing breakpoint-hit path emits the
        /// <c>stopped</c> event.
        /// </summary>
        /// <remarks>
        /// <para>The CPU's attached <c>ICallStackTracker</c> is the source of
        /// truth. Since 2026-12-28 the session's own
        /// <see cref="CallStack.DapCallStackTracker"/> keeps the return address the
        /// CPU reports with each call, as the rich
        /// <c>RetroCore.Debugger.Symbols.CallStackTracker</c> does, so the call
        /// succeeds whenever a call is tracked. With no call tracked (the CPU
        /// reports none, or the program is in no subroutine) the request is refused,
        /// with the reason.</para>
        /// <para>The one-shot BP is wired through the same
        /// <c>SetInstructionBreakpoints</c> machinery that the IDE uses for
        /// explicit BPs; the difference is that we tag the entry as
        /// <see cref="DapBreakpointTable.BreakpointEntry.IsOneShot"/> so
        /// the breakpoint-hit handler can clean it up after the first hit.</para>
        /// </remarks>
        private void HandleStepOut(DapRequest req, DapResponse resp)
        {
            if (!CanStep(resp)) return;

            uint? target = DebugCpu!.CallStack?.GetStepOutTarget();
            if (target == null)
            {
                // Nothing has moved, so nothing has "stopped": the client is told why instead.
                resp.Message = "No call is known to step out of: the program is in no subroutine, or was in it before the debugger was attached.";
                return;
            }

            resp.Success = true;
            // The call to leave is the last one; it counts as open until the subroutine has returned.
            StepToAddress(DebugCpu!.GetStepOutTarget(target.Value), FrameOfLastCall());
        }

        private void HandleStep(DapRequest req, DapResponse resp)
        {
            // Reverse execution (stepBack / reverseContinue) is permanently
            // unsupported: this is a forward-only instruction-stepping emulator and
            // we will never record the full per-instruction CPU-state snapshots that
            // true rewinding requires. The supportsStepBack capability is advertised
            // as false (the machine-readable half of this report); reject explicitly
            // here so the client greys out the button instead of silently producing a
            // bogus "stopped/step" that never actually moved. Point the user at the
            // CPU trace ring (setCpuTracing / getCpuTraceRing) — the supported way to
            // inspect the last N executed instructions after a breakpoint or crash.
            string cmd = req.Command ?? string.Empty;
            if (_machine != null && (cmd == DapCommands.StepBack || cmd == DapCommands.ReverseContinue))
            {
                resp.Success = false;
                resp.Message = "Reverse execution (stepBack / reverseContinue) is not supported and will never be supported — this is a forward-only emulator. To inspect execution history, enable the CPU trace ring with 'setCpuTracing' and read it back with 'getCpuTraceRing'.";
                return;
            }
            if (!CanStep(resp)) return;

            // "stepOver" is the old spelling of "next".
            bool over = cmd == DapCommands.Next || cmd == DapCommands.StepOverOld;
            Protocol.Requests.NextRequest? args = DeserialiseArgs<Protocol.Requests.NextRequest>(req.Arguments);
            resp.Success = true;
            if (TryStepByLine(args?.Granularity, into: !over)) return;

            // Step over ("next") in front of a call runs the whole subroutine: the machine runs until
            // it is behind the call. A CPU that does not say what its calls are steps one instruction,
            // like step in.
            if (over && DebugCpu!.TryGetStepOverTarget(out uint afterCall))
            {
                StepToAddress(afterCall, FrameHere());
                return;
            }

            // Run(1) is the canonical "execute exactly N instructions" API every concrete
            // MachineBase implements (PACKAGE-STANDARD.md §6.9).
            StepOneInstruction(_machine!, resp);
        }

        /// <summary>
        /// Handle the DAP <c>setFunctionBreakpoints</c> command: resolve each
        /// requested function name through the attached machine's
        /// <see cref="ISymbolProvider"/> and install an instruction
        /// breakpoint at the resolved PC.
        /// </summary>
        /// <remarks>
        /// <para>The wire contract says every <c>setFunctionBreakpoints</c>
        /// request is the complete new state of the function-derived
        /// breakpoints (not additive). We track the addresses we installed
        /// from the previous request in <see cref="_functionBreakpointAddresses"/>
        /// and remove only those from the shared <see cref="_breakpoints"/>
        /// table — instruction-set BPs the IDE installed via
        /// <c>setInstructionBreakpoints</c> are left untouched, which mirrors
        /// the per-command-kind isolation IDEs expect.</para>
        /// <para>When no machine is attached, no symbol provider is wired,
        /// or the provider has <see cref="ISymbolProvider.HasSymbols"/> =
        /// <see langword="false"/>, every requested entry is returned with
        /// <c>verified=false</c> and a message — the request itself still
        /// succeeds so VS Code displays the breakpoints as unverified rather
        /// than erroring out the whole session.</para>
        /// </remarks>
        /// <param name="req">The inbound DAP request, carrying the function-breakpoint list.</param>
        /// <param name="resp">The outgoing DAP response to populate.</param>
        private void HandleSetFunctionBreakpoints(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.SetFunctionBreakpointsRequest? args = DeserialiseArgs<Protocol.Requests.SetFunctionBreakpointsRequest>(req.Arguments);

            // Capture the previous function-derived BP ids so the per-removal
            // `breakpoint` events emit with the right ids. Snapshot first,
            // then drop them from the live table.
            List<int> removedIds = new List<int>(_functionBreakpointAddresses.Count);
            BreakpointPlace[] previousAddrs = new BreakpointPlace[_functionBreakpointAddresses.Count];
            _functionBreakpointAddresses.CopyTo(previousAddrs);
            _functionBreakpointAddresses.Clear();
            for (int i = 0; i < previousAddrs.Length; i++)
            {
                // An address that another list names too keeps its break point.
                if (_instructionBreakpointAddresses.Contains(previousAddrs[i]) || IsSourceBreakpoint(previousAddrs[i])) continue;
                int id = _breakpoints.GetIdAt(previousAddrs[i]);
                if (id != 0) removedIds.Add(id);
            }
            // A break point that is in the new list unchanged stays as it is; the others of the
            // old list are taken away below, when the new list has been read.
            HashSet<int> kept = new HashSet<int>();

            List<Protocol.Types.Breakpoint> result = new List<Protocol.Types.Breakpoint>();
            List<Protocol.Types.Breakpoint> added = new List<Protocol.Types.Breakpoint>();

            // Look up the symbol provider once — provider lifetime is bound
            // to the attached machine, so a per-request snapshot is safe.
            MachineBase? machine = _machine;
            ISymbolProvider? provider = DebugCpu?.SymbolProvider;
            bool hasProvider = provider != null && provider.HasSymbols;

            if (args?.Breakpoints != null)
            {
                for (int i = 0; i < args.Breakpoints.Count; i++)
                {
                    Protocol.Types.FunctionBreakpoint bp = args.Breakpoints[i];
                    string name = bp.Name ?? string.Empty;

                    if (!hasProvider)
                    {
                        result.Add(new Protocol.Types.Breakpoint
                        {
                            Verified = false,
                            Message = machine == null
                                ? "No machine attached — cannot resolve function symbol: " + name
                                : "No symbol provider — cannot resolve function symbol: " + name,
                        });
                        continue;
                    }

                    if (!provider!.TryResolveName(name, out SymbolEntry entry))
                    {
                        result.Add(new Protocol.Types.Breakpoint
                        {
                            Verified = false,
                            Message = "function symbol not found: " + name,
                        });
                        continue;
                    }

                    if (!TryReadPlaceOfCode(entry.Address, bp.Processor, bp.Program, out BreakpointPlace place, out string placeError))
                    {
                        result.Add(RefusedBreakpoint(placeError));
                        continue;
                    }
                    if (!TryReadBreakpointCheck(bp.Condition, bp.HitCondition, out DapBreakpointCheck? check, out string checkError, logMessage: bp.LogMessage))
                    {
                        result.Add(RefusedBreakpoint(checkError));
                        continue;
                    }
                    bool same = _breakpoints.TryFindSame(place, bp.Condition, bp.HitCondition, bp.LogMessage, out int id);
                    if (!same) id = _breakpoints.AddAt(place, bp.Condition, bp.HitCondition, check, bp.LogMessage);
                    kept.Add(id);
                    _functionBreakpointAddresses.Add(place);
                    Protocol.Types.Breakpoint resolved = new Protocol.Types.Breakpoint { Id = id, Verified = true };
                    DescribePlace(resolved, in place);
                    result.Add(resolved);
                    if (!same) added.Add(resolved);
                }
            }

            int gone = 0;
            for (int i = 0; i < removedIds.Count; i++)
            {
                int id = removedIds[i];
                if (kept.Contains(id) && _breakpoints.TryGetPlace(id, out _)) continue;
                _breakpoints.Remove(id);
                removedIds[gone++] = id;
            }
            removedIds.RemoveRange(gone, removedIds.Count - gone);

            resp.Success = true;
            resp.Body = new Protocol.Responses.SetBreakpointsResponseBody { Breakpoints = result };

            // Mirror HandleSetInstructionBreakpoints — emit per-change events
            // so any IDE listening to the `breakpoint` stream stays in sync.
            for (int i = 0; i < added.Count; i++)
            {
                EmitEvent(new DapEvent
                {
                    Event = DapEventNames.Breakpoint,
                    Body = new BreakpointEventBody
                    {
                        Reason = DapBreakpointEventReason.New,
                        Breakpoint = added[i],
                    }
                });
            }
            for (int i = 0; i < removedIds.Count; i++)
            {
                EmitEvent(new DapEvent
                {
                    Event = DapEventNames.Breakpoint,
                    Body = new BreakpointEventBody
                    {
                        Reason = DapBreakpointEventReason.Removed,
                        Breakpoint = new Protocol.Types.Breakpoint { Id = removedIds[i], Verified = false },
                    }
                });
            }
        }

        private void HandleSetExceptionBreakpoints(DapRequest req, DapResponse resp)
        {
            // Update the active filter set from the IDE's request. Empty
            // list means "turn everything off" — match DAP spec semantics.
            // Per spec the response body contains a Breakpoint[] paralleling
            // the filter list; we emit verified=true for every filter we
            // know about, verified=false for anything unrecognised so the
            // IDE doesn't silently drop the toggle.
            Protocol.Requests.SetExceptionBreakpointsRequest? args = DeserialiseArgs<Protocol.Requests.SetExceptionBreakpointsRequest>(req.Arguments);
            Front._activeExceptionFilters.Clear();
            List<Protocol.Types.Breakpoint> verified = new List<Protocol.Types.Breakpoint>();
            if (args?.Filters != null)
            {
                for (int i = 0; i < args.Filters.Count; i++)
                {
                    string f = args.Filters[i];
                    bool known = f == "cpu";
                    if (known) Front._activeExceptionFilters.Add(f);
                    verified.Add(new Protocol.Types.Breakpoint { Verified = known });
                }
            }
            resp.Success = true;
            resp.Body = new Protocol.Responses.SetBreakpointsResponseBody { Breakpoints = verified };
        }

        private void HandleSetDataBreakpoints(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.SetDataBreakpointsRequest? args = DeserialiseArgs<Protocol.Requests.SetDataBreakpointsRequest>(req.Arguments);
            IWatchpointManager wm = this;
            // DAP wire contract: the request is the complete list. What is in it unchanged stays
            // as it is, with its number, count and switch; everything else of the old list goes.
            // Register watches are armed on the CPU, not in the memory-watchpoint
            // table — those not in the new list are cleared here too.
            int[] same = FindSameDataBreakpoints(args?.Breakpoints);
            RemoveDataBreakpointsExcept(same);

            // A machine that knows its own break points on memory (address unit, address spaces,
            // program level, change of program level). Its level break points are part of the
            // complete list too, so they are taken away first.
            IMachineDataBreakpoints? machineBreakpoints = _machine as IMachineDataBreakpoints;
            machineBreakpoints?.ClearLevelChangeBreakpoints();
            List<Protocol.Types.Breakpoint> result = new List<Protocol.Types.Breakpoint>();
            if (args?.Breakpoints != null)
            {
                for (int i = 0; i < args.Breakpoints.Count; i++)
                {
                    Protocol.Types.DataBreakpoint bp = args.Breakpoints[i];

                    if (same[i] != 0)
                    {
                        result.Add(new Protocol.Types.Breakpoint { Id = same[i], Verified = true });
                        continue;
                    }

                    if (!IsOnMemory(bp.DataId) && !TryTakeOffProcessor(bp, out bp, out string bindingError))
                    {
                        result.Add(RefusedBreakpoint(bindingError));
                        continue;
                    }

                    // Register watch (reg:NAME) — arm a CPU register watch instead of a
                    // memory watchpoint. Checked BEFORE TryParseMemoryReference because a
                    // "reg:" dataId is not a numeric/octal memory address.
                    if (IsRegisterWatchDataId(bp.DataId))
                    {
                        result.Add(ArmRegisterWatchFromDataBreakpoint(bp));
                        continue;
                    }

                    // Break point on a change of program level (level:N): the machine keeps it and
                    // its CPU stops itself. Checked before the address parse, like reg:NAME.
                    if (bp.DataId != null && bp.DataId.StartsWith(LevelChangeDataIdPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(AddLevelChangeBreakpoint(machineBreakpoints, bp.DataId));
                        continue;
                    }

                    // Break point on an I/O port (io:PORT): kept by the session, apart from memory.
                    if (bp.DataId != null && bp.DataId.StartsWith(IoDataIdPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(AddIoBreakpoint(bp));
                        continue;
                    }

                    // libdap-aligned parse: pulls (addr, space, pil) from the dataId
                    // string. Structured fields on the DataBreakpoint then take
                    // priority when present (non-default).
                    if (!TryReadDataPlace(bp, out DataPlace place, out string placeError))
                    {
                        result.Add(RefusedBreakpoint(placeError));
                        continue;
                    }
                    uint addr = place.First;
                    uint last = place.Last;

                    // A condition or hit count that cannot be read is refused, with the reason.
                    if (!TryReadBreakpointCheck(bp.Condition, bp.HitCondition, out DapBreakpointCheck? check, out string checkError, onMemory: true, logMessage: bp.LogMessage))
                    {
                        result.Add(new Protocol.Types.Breakpoint { Verified = false, Message = checkError });
                        continue;
                    }

                    Protocol.Enums.DapDataAddressSpace effectiveSpace = place.Space;
                    sbyte effectivePil = place.Level;

                    // The machine says what to watch: its address unit, its address spaces, its levels.
                    if (machineBreakpoints != null)
                    {
                        DebugMemoryReference reference = default;
                        reference.Space = (DebugAddressSpace)(int)effectiveSpace;
                        reference.Pil = effectivePil;
                        reference.Address = addr;
                        if (!machineBreakpoints.TryMapDataBreakpoint(reference, out DebugWatchRange range, out string? refusal))
                        {
                            result.Add(new Protocol.Types.Breakpoint { Verified = false, Message = refusal ?? "The machine cannot watch " + bp.DataId });
                            continue;
                        }
                        int machineId = _nextWatchpointId++;
                        _watchpoints[machineId] = new WatchpointEntry(range.Start, range.End, MapAccessType(bp.AccessType), range.IsVirtual, range.Space, effectivePil, place.Kind, place.Program, chip: place.Chip);
                        if (check != null) _watchpointChecks[machineId] = check;
                        RefreshBusWatch();
                        result.Add(new Protocol.Types.Breakpoint { Id = machineId, Verified = true });
                        continue;
                    }

                    // Reject PIL filter if machine doesn't support it. Better UX
                    // than silent never-match on a non-ND-100 machine.
                    if (effectivePil != -1 && !wm.SupportsPilFiltering)
                    {
                        result.Add(new Protocol.Types.Breakpoint
                        {
                            Verified = false,
                            Message = "Machine does not support PIL filtering (pil != -1 requires an Nd100-class machine)"
                        });
                        continue;
                    }

                    MemoryAccessType access = MapAccessType(bp.AccessType);

                    // Space dispatch:
                    //   Physical → AddPhysical with WatchpointSpace.Any (sub-space
                    //   discrimination is by address range on multi-bus machines).
                    //   Virtual / DSpace → AddVirtual; the machine's
                    //   per-VA-space mapping (Nd100Space.Inst / .Data) is encoded
                    //   in the space int when ND-100 lands. ISpace is refused: the CPU
                    //   reports data accesses only (OnLogicalDataAccess).
                    if (effectiveSpace == Protocol.Enums.DapDataAddressSpace.ISpace)
                    {
                        result.Add(new Protocol.Types.Breakpoint
                        {
                            Verified = false,
                            Message = "A data breakpoint cannot be in the instruction space, only data accesses are watched: use an instruction breakpoint, or the address without 'ispace:'",
                        });
                        continue;
                    }

                    int id;
                    switch (effectiveSpace)
                    {
                        case Protocol.Enums.DapDataAddressSpace.Physical:
                            id = wm.AddPhysicalRange(addr, last, WatchpointSpace.Any, access);
                            break;
                        case Protocol.Enums.DapDataAddressSpace.DSpace:
                            // Encoded space-id will be resolved by the machine-aware
                            // wm subclass (Nd100WatchpointManager) when the ND-100
                            // port lands. For now treat as virtual with the libdap
                            // ordinal as the space hint so the manager can filter.
                            id = wm.AddVirtualRange(addr, last, (int)effectiveSpace, access);
                            break;
                        default: // Virtual
                            id = wm.AddVirtualRange(addr, last, WatchpointSpace.Any, access);
                            break;
                    }
                    if (effectiveSpace != Protocol.Enums.DapDataAddressSpace.Physical && !RefreshLogicalWatch())
                    {
                        wm.Remove(id);
                        result.Add(new Protocol.Types.Breakpoint
                        {
                            Verified = false,
                            Message = "This CPU does not report the program's data accesses, so a data breakpoint on a program address would never stop: use 'phys:' and the address on the bus",
                        });
                        continue;
                    }
                    if (place.Kind >= 0 || place.NamesProcessor || place.Chip != 0) _watchpoints[id] = _watchpoints[id].BoundTo(in place);
                    if (check != null) _watchpointChecks[id] = check;
                    result.Add(new Protocol.Types.Breakpoint { Id = id, Verified = true });
                }

                // Each break point that was taken, as it was sent (one answer for each).
                for (int i = 0; i < result.Count; i++)
                {
                    if (!result[i].Verified || !result[i].Id.HasValue) continue;
                    _dataBreakpointsAsSent[result[i].Id!.Value] = args.Breakpoints[i];
                    DescribeDataPlace(result[i], args.Breakpoints[i]);
                }
            }
            resp.Success = true;
            resp.Body = new Protocol.Responses.SetBreakpointsResponseBody { Breakpoints = result };
        }

        /// <summary>The start of a data break point id that means "stop on a change of program level": <c>level:12</c>.</summary>
        internal const string LevelChangeDataIdPrefix = "level:";

        // Sets one break point on a change of program level on the machine.
        private Protocol.Types.Breakpoint AddLevelChangeBreakpoint(IMachineDataBreakpoints? machineBreakpoints, string dataId)
        {
            if (machineBreakpoints == null)
            {
                return new Protocol.Types.Breakpoint { Verified = false, Message = "This machine has no break point on a change of program level" };
            }
            if (!int.TryParse(dataId.AsSpan(LevelChangeDataIdPrefix.Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int level))
            {
                return new Protocol.Types.Breakpoint { Verified = false, Message = "Bad dataId: " + dataId + ". Expected level:N" };
            }
            if (!machineBreakpoints.TryAddLevelChangeBreakpoint(level, out string? refusal))
            {
                return new Protocol.Types.Breakpoint { Verified = false, Message = refusal ?? "The machine has no program level " + level };
            }
            return new Protocol.Types.Breakpoint { Id = _nextWatchpointId++, Verified = true };
        }

        private static MemoryAccessType MapAccessType(Protocol.Enums.DapDataAccessType a)
        {
            switch (a)
            {
                case Protocol.Enums.DapDataAccessType.Read: return MemoryAccessType.Read;
                case Protocol.Enums.DapDataAccessType.Write: return MemoryAccessType.Write;
                default: return MemoryAccessType.Read | MemoryAccessType.Write;
            }
        }

        private static Protocol.Enums.DapDataAccessType MapAccessType(MemoryAccessType a)
        {
            bool read = (a & MemoryAccessType.Read) != 0;
            bool write = (a & MemoryAccessType.Write) != 0;
            if (read == write) return Protocol.Enums.DapDataAccessType.ReadWrite;
            return read ? Protocol.Enums.DapDataAccessType.Read : Protocol.Enums.DapDataAccessType.Write;
        }

        // Whether a data break point can be set on the name, asked the way HandleSetDataBreakpoints reads it.
        // A program level and an I/O port have a list of their own there, which says more.
        private bool CanWatch(string? name, out string whyNot)
        {
            whyNot = string.Empty;
            if (name != null && (name.StartsWith(LevelChangeDataIdPrefix, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(IoDataIdPrefix, StringComparison.OrdinalIgnoreCase))) return true;
            if (TryParseDataRange(name, out _, out _, out _, out _)) return true;
            whyNot = "'" + name + "' is no register of this CPU and no memory address.";
            return false;
        }

        private void HandleDataBreakpointInfo(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.DataBreakpointInfoRequest? args = DeserialiseArgs<Protocol.Requests.DataBreakpointInfoRequest>(req.Arguments);
            if (args == null)
            {
                resp.Success = false;
                resp.Message = "Missing dataBreakpointInfo arguments.";
                return;
            }

            // Register watch entry point: when the requested Name resolves to a watchable
            // register on the attached CPU (the "Registers" scope VariablesReference is the
            // spec hint, but name resolution is authoritative and also covers CLI/GUI clients
            // that don't send the scope ref), fabricate a reg:NAME dataId. The follow-up
            // setDataBreakpoints then arms a CPU register watch. A register write is not
            // memory-observable, so we advertise Write + ReadWrite (the value-change semantics);
            // the watch itself samples at the instruction boundary. Read is there only for a CPU that
            // reports which registers an instruction uses.
            if (TryResolveRegisterDataId(args.Name, out string regDataId))
            {
                List<Protocol.Enums.DapDataAccessType> kinds = new List<Protocol.Enums.DapDataAccessType>();
                if (DebugCpu!.RegisterUseBit(args.Name) != 0) kinds.Add(Protocol.Enums.DapDataAccessType.Read);
                kinds.Add(Protocol.Enums.DapDataAccessType.Write);
                kinds.Add(Protocol.Enums.DapDataAccessType.ReadWrite);
                resp.Success = true;
                resp.Body = new Protocol.Responses.DataBreakpointInfoResponseBody
                {
                    DataId = regDataId,
                    Description = "Register " + args.Name,
                    AccessTypes = kinds,
                    CanPersist = false,
                };
                return;
            }

            resp.Success = true;
            if (!CanWatch(args.Name, out string whyNot))
            {
                // The Debug Adapter Protocol: no data id, and the reason in the description.
                resp.Body = new Protocol.Responses.DataBreakpointInfoResponseBody { DataId = null, Description = whyNot };
                return;
            }
            resp.Body = new Protocol.Responses.DataBreakpointInfoResponseBody
            {
                DataId = args.Name,
                Description = "Watchpoint at " + args.Name,
                AccessTypes = new List<Protocol.Enums.DapDataAccessType>
                {
                    Protocol.Enums.DapDataAccessType.Read,
                    Protocol.Enums.DapDataAccessType.Write,
                    Protocol.Enums.DapDataAccessType.ReadWrite,
                },
                CanPersist = false,
            };
        }

        /// <summary>
        /// Hard ceiling on the number of stack frames serialised in a single
        /// <c>stackTrace</c> response. A buggy / imbalanced call-stack tracker (e.g.
        /// the MC6809 interrupt-unwind-via-<c>leas</c> leak — see
        /// <c>DOCS/BUG_MC6809_CallStack_PulsPC_Leak.md</c>) can otherwise report tens
        /// of thousands of frames, producing a multi-megabyte response that overruns
        /// the client. The most-recent frames (PC + nearest callers) are the useful
        /// ones, so we cap from the top and report the honest <c>TotalFrames</c> so a
        /// client can still page with <c>startFrame</c> if it wants the tail.
        /// </summary>
        private const int MaxStackFrames = 256;

        private void HandleStackTrace(DapRequest req, DapResponse resp)
        {
            MachineBase? m = _machine;
            ISymbolProvider? sp = DebugCpu?.SymbolProvider;

            Protocol.Requests.StackTraceRequest? args =
                DeserialiseArgs<Protocol.Requests.StackTraceRequest>(req.Arguments);

            // Current frame: the CPU's current instruction is always frame index 0.
            // LastFaultingPC is only set on faults — prefer the live address from the
            // register file, which is correct for HLT / BRK / any stopped state. It is
            // BreakpointAddress, not PC: on a segmented CPU (the x86) PC is the offset in
            // the code segment, and the address a breakpoint and a disassembly name is the
            // linear one (CpuBase.BreakpointAddress); on every other CPU the two are equal.
            uint currentPc = 0;
            if (m != null)
            {
                if (DebugCpu!.CpuRegisters != null) currentPc = DebugCpu!.BreakpointAddress;
                else currentPc = DebugCpu!.LastFaultingPC;
            }

            // Older frames from whichever tracker is currently attached to the CPU
            // (see note: DebugCpu.CallStack is the single source of truth at the wire).
            IReadOnlyList<uint> stack = m != null && DebugCpu!.CallStack != null
                ? DebugCpu!.CallStack.GetFrames()
                : _callStack.GetFrames();

            // Logical ordered list: index 0 = current PC, then most-recent call
            // first — index k (1..stack.Count) maps to stack[stack.Count - k].
            int total = 1 + stack.Count;

            // Honour the client's window (startFrame / levels) and ALWAYS clamp the
            // number of frames built to MaxStackFrames, so a tracker imbalance can
            // never produce a runaway response. levels<=0 / absent = "all" (clamped).
            int start = args?.StartFrame ?? 0;
            if (start < 0) start = 0;
            if (start > total) start = total;
            int requested = (args?.Levels ?? 0) > 0 ? args!.Levels!.Value : total - start;
            int window = requested > MaxStackFrames ? MaxStackFrames : requested;
            if (window < 0) window = 0;
            if (start + window > total) window = total - start;

            List<Protocol.Types.StackFrame> frames = new List<Protocol.Types.StackFrame>(window);
            for (int idx = start; idx < start + window; idx++)
            {
                uint pc = idx == 0 ? currentPc : stack[stack.Count - idx];
                Protocol.Types.StackFrame frame = new Protocol.Types.StackFrame
                {
                    Id = idx,
                    Name = RenderFrameName(pc, sp, ShownBase),
                    Line = 0,
                    Column = 0,
                    InstructionPointerReference = "0x" + pc.ToString("X"),
                };
                FillFrameSource(frame, pc, sp);
                frames.Add(frame);
            }

            resp.Success = true;
            resp.Body = new Protocol.Responses.StackTraceResponseBody
            {
                StackFrames = frames,
                TotalFrames = total,   // honest total — client may page for the tail
            };
        }

        /// <summary>Render a stack-frame label — symbol+offset if a symbol resolves, raw hex PC otherwise.</summary>
        /// <summary>
        /// Maximum offset (bytes) between a PC and the nearest-preceding
        /// symbol where we still annotate. Beyond this, render raw hex.
        /// Nearest-preceding lookup will "resolve" a PROM PC to the
        /// highest-addressed kernel symbol when only kernel symbols are
        /// loaded — capping at 64 KB keeps intra-function offsets (always
        /// a few KB) while hiding cross-region misresolution.
        /// </summary>
        private const uint MaxRenderedSymbolOffset = 0x10000u;

        /// <summary>Render a stack-frame label — symbol+offset if a symbol resolves within <see cref="MaxRenderedSymbolOffset"/> of the PC, the bare address otherwise.</summary>
        private static string RenderFrameName(uint pc, ISymbolProvider? symbols, NumberBase shown)
        {
            if (symbols != null && symbols.HasSymbols
                && symbols.TryResolveAddress(pc, out SymbolEntry entry))
            {
                uint offset = pc - entry.Address;
                if (offset == 0) return entry.Name;
                if (offset <= MaxRenderedSymbolOffset)
                    return entry.Name + "+" + NumberText.Format(offset, shown) + " (" + NumberText.Format(pc, shown) + ")";
                // Cap exceeded — the resolved symbol is too far away to
                // be a meaningful annotation. Fall through to raw hex.
            }
            return NumberText.Format(pc, shown);
        }

        /// <summary>The names at a symbol's address for a disassembly line: the main name first, then the others after commas.</summary>
        /// <param name="symbols">The symbols.</param>
        /// <param name="main">The symbol the lookup by address gave.</param>
        private static string AllNamesAt(ISymbolProvider symbols, in SymbolEntry main)
        {
            IReadOnlyList<SymbolEntry> all = symbols.GetSymbolsAt(main.Address);
            if (all.Count < 2) return main.Name;

            System.Text.StringBuilder names = new System.Text.StringBuilder(main.Name);
            for (int i = 0; i < all.Count; i++)
            {
                if (!string.Equals(all[i].Name, main.Name, StringComparison.Ordinal)) names.Append(", ").Append(all[i].Name);
            }
            return names.ToString();
        }

        private void HandleScopes(DapResponse resp)
        {
            List<Protocol.Types.Scope> scopes = new List<Protocol.Types.Scope>
            {
                new Protocol.Types.Scope
                {
                    Name = "Registers",
                    VariablesReference = VariablesRefRegisters,
                    Expensive = false,
                    WellKnownName = Protocol.Enums.DapScopeName.Registers,
                }
            };

            // MMU-based machines expose per-space memory; surface those as a
            // second scope so the DAP client can browse "what chips live in
            // OBIO?" without having to reach into the machine's internals.
            // Flat machines have bus.MemorySpaces == null and the scope is
            // omitted so the variable browser stays uncluttered.
            if (_machine?.Bus.MemorySpaces != null)
            {
                scopes.Add(new Protocol.Types.Scope
                {
                    Name = "Memory Spaces",
                    VariablesReference = VariablesRefMemorySpaces,
                    Expensive = false,
                });
            }

            // The MMU's registers and mappings: what the mmu.status and mmu.map commands show.
            if (_machine != null && MmuInspection.HasAny(DebugCpu, _machine.Bus))
            {
                scopes.Add(new Protocol.Types.Scope
                {
                    Name = "MMU",
                    VariablesReference = VariablesRefMmu,
                    Expensive = false,
                });
            }

            // The "Memory" view: one line with the size of the memory on the bus. Left out for
            // a machine whose memory is all in named spaces - "Memory Spaces" shows that.
            if (_machine != null && TryGetBusMemorySize(_machine.Bus, out _))
            {
                scopes.Add(new Protocol.Types.Scope
                {
                    Name = "Memory",
                    VariablesReference = VariablesRefMemory,
                    Expensive = true,
                });
            }

            // A machine with views of its own (the ND-100's interrupt levels, terminals, HDLC
            // lines) hands them in here; they follow the views every machine has.
            if (_machine is IMachineDebugViews machineViews)
            {
                List<MachineDebugView> own = new List<MachineDebugView>();
                machineViews.AddDebugViews(own);
                for (int i = 0; i < own.Count; i++)
                {
                    MachineDebugView view = own[i];
                    // A number below the machine range would be answered as one of the debugger's
                    // own views, so such a view is left out and named in the log.
                    if (view.VariablesReference < MachineDebugViewReferences.Base)
                    {
                        RetroCore.Common.Logger.Log($"[DAP] machine view '{view.Name}' uses reference {view.VariablesReference}, below {MachineDebugViewReferences.Base}: left out", RetroCore.Common.Logger.LogLevel.Error);
                        continue;
                    }
                    scopes.Add(new Protocol.Types.Scope
                    {
                        Name = view.Name,
                        VariablesReference = view.VariablesReference,
                        Expensive = view.Expensive,
                    });
                }
            }

            resp.Success = true;
            resp.Body = new Protocol.Responses.ScopesResponseBody { Scopes = scopes };
        }

        private const int VariablesRefRegisters = 1;

        /// <summary>Top-level "Memory Spaces" scope — expands to one entry per <see cref="IMemorySpace"/>.</summary>
        private const int VariablesRefMemorySpaces = 2;

        /// <summary>
        /// Top-level "MMU" scope: the status lines and mappings of every <see cref="IMmuInspectable"/> of the machine.
        /// </summary>
        private const int VariablesRefMmu = 3;

        /// <summary>Per-space device-list refs occupy <see cref="VariablesRefSpaceDevicesBase"/> + space-index. Reserves up to 64 spaces, which is more than any current MMU machine declares.</summary>
        private const int VariablesRefSpaceDevicesBase = 1024;

        /// <summary>The "Memory" view: one line with the size of the memory on the bus.</summary>
        private const int VariablesRefMemory = 4;

        private void HandleVariables(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.VariablesRequest? args = DeserialiseArgs<Protocol.Requests.VariablesRequest>(req.Arguments);
            List<Protocol.Types.Variable> vars = new List<Protocol.Types.Variable>();
            int reference = args?.VariablesReference ?? 0;

            if (_machine != null)
            {
                if (reference == VariablesRefRegisters)
                {
                    EmitRegisterVariables(vars, _machine, BaseFor(args?.Format));
                }
                else if (reference == VariablesRefMemorySpaces)
                {
                    EmitMemorySpaceVariables(vars, _machine);
                }
                else if (reference == VariablesRefMemory)
                {
                    EmitMemorySizeVariable(vars, _machine);
                }
                else if (reference >= MachineDebugViewReferences.Base)
                {
                    // The machine's own views and the lines below them.
                    if (_machine is IMachineDebugViews machineViews)
                    {
                        List<MachineDebugVariable> own = new List<MachineDebugVariable>();
                        if (machineViews.TryGetDebugVariables(reference, own))
                        {
                            for (int i = 0; i < own.Count; i++)
                            {
                                MachineDebugVariable v = own[i];
                                vars.Add(new Protocol.Types.Variable
                                {
                                    Name = v.Name,
                                    Value = v.Value,
                                    Type = v.Type,
                                    VariablesReference = v.VariablesReference,
                                });
                            }
                        }
                    }
                }
                else if (reference == VariablesRefMmu)
                {
                    EmitMmuVariables(vars, _machine);
                }
                else if (reference >= VariablesRefSpaceDevicesBase)
                {
                    int spaceIdx = reference - VariablesRefSpaceDevicesBase;
                    EmitSpaceDeviceVariables(vars, _machine, spaceIdx);
                }
            }

            resp.Success = true;
            resp.Body = new Protocol.Responses.VariablesResponseBody { Variables = vars };
        }

        /// <summary>Emit CPU registers as Variables. Extracted from <see cref="HandleVariables"/> so the dispatch above stays a clean switch.</summary>
        private void EmitRegisterVariables(List<Protocol.Types.Variable> vars, MachineBase machine, NumberBase shown)
        {
            RegistersBase? regs = DebugCpu!.CpuRegisters;
            if (regs == null) return;
            RegisterInfo info = regs.GetRegisterInfo();
            // RegisterInfo.Registers is a Dictionary<string, RegisterDetail>.
            // Enumerate its values once — this is a cold debugger refresh path, not a hot path.
            foreach (RegisterDetail rd in info.Registers.Values)
            {
                if (rd.registerSize == 0) continue;
                vars.Add(new Protocol.Types.Variable
                {
                    Name = rd.registerName,
                    Value = rd.IsStringValue ? rd.registerStringValue : NumberText.Format(rd.registerValue, shown, rd.registerBits),
                    // rd.registerSize is an internal storage-code (1=bool, 2=byte, 4=ushort, 8=int)
                    // — NOT a bit count. rd.registerBits does the correct mapping to 8/16/32.
                    // "string" for string-valued registers (mode enums, names).
                    Type = rd.IsStringValue ? "string" : (rd.registerBits + "-bit"),
                    Description = rd.registerDescription.Length > 0 ? rd.registerDescription : null,
                    VariablesReference = 0,
                });
            }
        }

        /// <summary>Emit one Variable per configured memory space. Clicking the variable in the DAP client expands to its device list via <see cref="VariablesRefSpaceDevicesBase"/>+index.</summary>
        private static void EmitMemorySpaceVariables(List<Protocol.Types.Variable> vars, MachineBase machine)
        {
            IReadOnlyList<IMemorySpace>? spaces = machine.Bus.MemorySpaces;
            if (spaces == null) return;
            for (int i = 0; i < spaces.Count; i++)
            {
                IMemorySpace ms = spaces[i];
                int deviceCount = ms.GetDevices().Count;
                vars.Add(new Protocol.Types.Variable
                {
                    Name = ms.Name,
                    Value = "space " + i + " (" + deviceCount + (deviceCount == 1 ? " chip)" : " chips)"),
                    Type = "MemorySpace",
                    VariablesReference = VariablesRefSpaceDevicesBase + i,
                });
            }
        }

        /// <summary>
        /// Adds the MMU's status lines, then one variable per mapping: the logical range as its name.
        /// </summary>
        /// <param name="vars">
        /// The list to fill.
        /// </param>
        /// <param name="machine">
        /// The attached machine.
        /// </param>
        private void EmitMmuVariables(List<Protocol.Types.Variable> vars, MachineBase machine)
        {
            List<IMmuInspectable> mmus = MmuInspection.FindAll(DebugCpu, machine.Bus);
            for (int m = 0; m < mmus.Count; m++)
            {
                MmuSnapshot mmu = new MmuSnapshot(mmus[m]);
                vars.Add(MmuVariable(mmu.Name, mmu.Enabled ? "enabled" : "disabled"));
                for (int i = 0; i < mmu.Status.Count; i++)
                {
                    vars.Add(MmuVariable(mmu.Status[i].Name, mmu.Status[i].Value));
                }
                for (int i = 0; i < mmu.Mappings.Count; i++)
                {
                    MmuMappingEntry e = mmu.Mappings[i];
                    vars.Add(MmuVariable(mmu.FormatAddress(e.LogicalStart) + "-" + mmu.FormatAddress(e.LogicalEnd),
                        mmu.FormatAddress(e.PhysicalStart) + " " + e.Kind + ", " + e.Detail));
                }
            }
        }

        private static Protocol.Types.Variable MmuVariable(string name, string value)
            => new Protocol.Types.Variable { Name = name, Value = value, Type = "MMU", VariablesReference = 0 };

        /// <summary>Emit one Variable per device in <paramref name="spaceIdx"/>, formatted as <c>name = 0xSTART-0xEND</c>.</summary>
        private static void EmitSpaceDeviceVariables(List<Protocol.Types.Variable> vars, MachineBase machine, int spaceIdx)
        {
            IReadOnlyList<IMemorySpace>? spaces = machine.Bus.MemorySpaces;
            if (spaces == null || spaceIdx < 0 || spaceIdx >= spaces.Count) return;
            IReadOnlyList<IMemoryDevice> devices = spaces[spaceIdx].GetDevices();
            for (int i = 0; i < devices.Count; i++)
            {
                IMemoryDevice dev = devices[i];
                vars.Add(new Protocol.Types.Variable
                {
                    Name = dev.Name,
                    Value = "0x" + dev.StartAddress.ToString("X") + "-0x" + dev.EndAddress.ToString("X"),
                    Type = dev.GetType().Name,
                    VariablesReference = 0,
                });
            }
        }

        private void HandleSetVariable(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.SetVariableRequest? args = DeserialiseArgs<Protocol.Requests.SetVariableRequest>(req.Arguments);
            if (args == null || _machine == null)
            {
                resp.Success = false;
                resp.Message = "No machine or missing arguments.";
                return;
            }
            RegistersBase? regs = DebugCpu!.CpuRegisters;
            if (regs == null)
            {
                resp.Success = false;
                resp.Message = "CPU has no register bank.";
                return;
            }
            if (!TryParseNumericLiteral(args.Value, out uint parsed))
            {
                resp.Success = false;
                resp.Message = "Unparseable value: " + args.Value;
                return;
            }
            // RegistersBase doesn't expose a write-by-name API — we reflect over the concrete type
            // for a property matching the DAP-level variable name, by the name the register is shown
            // under first (the ND-100 shows its property A_Current as A). Adapters that need richer write
            // semantics override this handler in a subclass.
            System.Reflection.PropertyInfo? prop = regs.FindRegisterProperty(args.Name) ?? regs.GetType().GetProperty(args.Name,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase);
            if (prop == null || !prop.CanWrite)
            {
                resp.Success = false;
                resp.Message = "Register '" + args.Name + "' not writable.";
                return;
            }
            try
            {
                object converted = Convert.ChangeType(parsed, prop.PropertyType, System.Globalization.CultureInfo.InvariantCulture);
                prop.SetValue(regs, converted);
            }
            catch (Exception ex)
            {
                resp.Success = false;
                resp.Message = ex.Message;
                return;
            }
            resp.Success = true;
            resp.Body = new Protocol.Responses.SetVariableResponseBody
            {
                Value = NumberText.Format(parsed, BaseFor(args.Format)),
                VariablesReference = 0,
            };

            // Spec (DAP §invalidated): when client-visible state changes
            // outside of a step/stopped flow, the server SHOULD emit an
            // `invalidated` event so the client refreshes its caches.
            // Editing a register (especially PC) invalidates:
            //   - variables (the register pane itself)
            //   - stacks    (call stack is frame-PC-derived; PC change moves frame 0)
            // The disassembly view follows PC via stackTrace + memoryReference
            // so refreshing stacks indirectly refreshes the disassembly cursor.
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Invalidated,
                Body = new Protocol.Events.InvalidatedEventBody
                {
                    Areas = new List<Protocol.Enums.DapInvalidatedArea>
                    {
                        Protocol.Enums.DapInvalidatedArea.Variables,
                        Protocol.Enums.DapInvalidatedArea.Stacks,
                    },
                    ThreadId = _threadId,
                }
            });
        }

        private bool TryParseNumericLiteral(string? s, out uint value)
        {
            // Delegate to the 64-bit parser (TryParseNumericLiteralU64, defined in the
            // register-watch partial) so there is one literal-parsing implementation. Reject
            // values that don't fit 32 bits — same contract the old uint.TryParse path had.
            value = 0;
            if (!TryParseNumericLiteralU64(s, out ulong parsed) || parsed > uint.MaxValue) return false;
            value = (uint)parsed;
            return true;
        }

        private void HandleEvaluate(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.EvaluateRequest? args = DeserialiseArgs<Protocol.Requests.EvaluateRequest>(req.Arguments);
            if (args == null || string.IsNullOrEmpty(args.Expression))
            {
                resp.Success = false;
                resp.Message = "Missing expression.";
                return;
            }
            if (TryRadixConsoleCommand(args, resp)) return;
            NumberBase shown = BaseFor(args.Format);
            // Minimal evaluator: register names and numeric literals only. Adapters that want a
            // real expression evaluator override the handler.
            RegistersBase? regs = DebugCpu?.CpuRegisters;
            if (regs != null)
            {
                RegisterInfo info = regs.GetRegisterInfo();
                RegisterDetail? detail = info.GetRegisterByName(args.Expression);
                if (detail != null)
                {
                    resp.Success = true;
                    resp.Body = new Protocol.Responses.EvaluateResponseBody
                    {
                        Result = detail.IsStringValue ? detail.registerStringValue : NumberText.Format(detail.registerValue, shown, detail.registerBits),
                        // See HandleVariables for why this uses registerBits, not registerSize.
                        Type = detail.IsStringValue ? "string" : (detail.registerBits + "-bit"),
                        VariablesReference = 0,
                    };
                    return;
                }
            }
            if (TryParseNumericLiteral(args.Expression, out uint literal))
            {
                resp.Success = true;
                resp.Body = new Protocol.Responses.EvaluateResponseBody
                {
                    Result = NumberText.Format(literal, shown),
                    VariablesReference = 0,
                };
                return;
            }
            // Anything more than one name or one number is worked out in the language of break
            // point conditions: registers, numbers, [address] for memory, arithmetic,
            // comparisons. So "[0xE780]" shows a memory cell and "A + 1" a sum.
            if (DebugCpu != null && DapConditionExpression.TryParse(args.Expression, this, out DapConditionExpression? expression, out string parseError))
            {
                if (expression!.TryEvaluate(this, out long value, out string problem))
                {
                    resp.Success = true;
                    resp.Body = new Protocol.Responses.EvaluateResponseBody
                    {
                        Result = ShowSigned(value, shown),
                        VariablesReference = 0,
                    };
                    return;
                }
                resp.Success = false;
                resp.Message = "Cannot evaluate: " + args.Expression + " (" + problem + ")";
                return;
            }
            resp.Success = false;
            resp.Message = "Cannot evaluate: " + args.Expression;
        }

        /// <summary>
        /// Decode a memoryReference and refuse it if this machine cannot honour its address-space
        /// prefix or @PIL suffix. Centralising this means readMemory / writeMemory / disassemble
        /// all reject malformed references the same way, and - more importantly - that a
        /// prefixed / PIL-qualified request against a flat machine fails loudly instead of quietly
        /// reading the wrong memory.
        /// </summary>
        /// <param name="memoryReference">The raw reference string from the request.</param>
        /// <param name="requestPil">
        /// The program level given in the request's own <c>pil</c> field, -1 when not given. It
        /// wins over an <c>@N</c> in the reference text.
        /// </param>
        /// <param name="resp">Receives the failure text when decoding fails.</param>
        /// <param name="reference">Receives the decoded reference.</param>
        /// <param name="physicalRead">
        /// The request is a read, so physical memory (<c>phys:</c>) is allowed on a machine without
        /// address spaces when its processor's debugger can show it.
        /// </param>
        /// <returns>True if the reference decoded and this machine can service it.</returns>
        private bool TryDecodeMemoryReference(string? memoryReference, sbyte requestPil, DapResponse resp, out DebugMemoryReference reference, bool physicalRead = false)
        {
            reference = default;
            reference.Pil = -1;
            string? processor = BreakpointReference.TakeProcessor(memoryReference, out string rest);
            if (!IsThisProcessor(processor, null, out string processorProblem))
            {
                resp.Success = false;
                resp.Message = processorProblem;
                return false;
            }
            if (!TryParseMemoryReference(rest, out uint address, out Protocol.Enums.DapDataAddressSpace space, out sbyte pil))
            {
                resp.Success = false;
                resp.Message = "Unparseable memoryReference: " + memoryReference + ". Expected [phys:|ispace:|dspace:]ADDRESS[@PIL]";
                return false;
            }

            // The two lists of address spaces have the same four values in the same order.
            reference.Space = (DebugAddressSpace)(int)space;
            reference.Pil = requestPil != -1 ? requestPil : pil;
            reference.Address = address;

            if (physicalRead && _machine is not IMachineDebugMemory
                && reference.Space == DebugAddressSpace.Physical && reference.Pil < 0
                && DebugCpu!.TryReadPhysicalByteForDebugger(0, out _))
            {
                return true;
            }

            if (_machine is not IMachineDebugMemory
                && (reference.Space != DebugAddressSpace.Virtual || reference.Pil >= 0))
            {
                resp.Success = false;
                resp.Message = "This machine does not support address spaces or PIL-qualified addresses";
                if (physicalRead && reference.Space == DebugAddressSpace.Physical && reference.Pil < 0)
                {
                    resp.Message += ", and its processor's debugger cannot show physical memory (phys:)";
                }
                return false;
            }
            return true;
        }

        private void HandleReadMemory(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.ReadMemoryRequest? args = DeserialiseArgs<Protocol.Requests.ReadMemoryRequest>(req.Arguments);
            MachineBase? m = _machine;
            if (args == null || m == null)
            {
                resp.Success = false;
                resp.Message = "No machine or missing arguments.";
                return;
            }
            if (!TryDecodeMemoryReference(args.MemoryReference, args.Pil, resp, out DebugMemoryReference reference, physicalRead: true))
            {
                return;
            }
            uint baseAddr = reference.Address;
            // A machine with address spaces reads its own memory below; for any other machine the
            // processor's debugger shows physical memory (phys:).
            bool physical = reference.Space == DebugAddressSpace.Physical;
            int offset = args.Offset ?? 0;
            uint start = (uint)((long)baseAddr + offset);
            int count = Math.Max(0, args.Count);

            // A machine with address spaces and paging per program level reads its own memory.
            if (m is IMachineDebugMemory spaceReader)
            {
                reference.Address = start;
                byte[] spaceData = spaceReader.ReadDebugMemory(reference, count, out int unreadable);
                resp.Success = true;
                resp.Body = new Protocol.Responses.ReadMemoryResponseBody
                {
                    // Echo the reference back in its canonical form (prefix and @PIL kept) so
                    // the client can feed the address straight back in.
                    Address = reference.ToString(),
                    Data = Convert.ToBase64String(spaceData),
                    UnreadableBytes = unreadable,
                    BytesPerAddress = spaceReader.BytesPerAddress == 1 ? null : spaceReader.BytesPerAddress,
                    BigEndian = DebugCpu!.Endian == Endian.BigEndian,
                };
                return;
            }

            byte[] data = new byte[count];
            for (int i = 0; i < count; i++)
            {
                if (physical)
                {
                    DebugCpu!.TryReadPhysicalByteForDebugger(start + (uint)i, out data[i]);
                    continue;
                }
                // Cold debugger read: honours the CPU's active address translator so
                // memory living in a physical space (MMU/translator machines) is visible
                // instead of reading 0xFF off the empty flat bus.
                data[i] = DebugCpu!.ReadByteForDebugger(start + (uint)i);
            }
            resp.Success = true;
            resp.Body = new Protocol.Responses.ReadMemoryResponseBody
            {
                Address = "0x" + start.ToString("X"),
                Data = Convert.ToBase64String(data),
                BigEndian = DebugCpu!.Endian == Endian.BigEndian,
            };
        }

        private void HandleWriteMemory(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.WriteMemoryRequest? args = DeserialiseArgs<Protocol.Requests.WriteMemoryRequest>(req.Arguments);
            MachineBase? m = _machine;
            if (args == null || m == null)
            {
                resp.Success = false;
                resp.Message = "No machine or missing arguments.";
                return;
            }
            if (!TryDecodeMemoryReference(args.MemoryReference, args.Pil, resp, out DebugMemoryReference reference))
            {
                return;
            }
            uint baseAddr = reference.Address;
            int offset = args.Offset ?? 0;
            uint start = (uint)((long)baseAddr + offset);
            byte[] data;
            try
            {
                data = Convert.FromBase64String(args.Data ?? "");
            }
            catch (FormatException)
            {
                resp.Success = false;
                resp.Message = "Invalid base64 payload.";
                return;
            }
            int written = data.Length;
            IMachineDebugMemory? spaceWriter = m as IMachineDebugMemory;
            if (spaceWriter != null)
            {
                // A machine with address spaces and paging per program level writes its own memory.
                reference.Address = start;
                spaceWriter.WriteDebugMemory(reference, data, out written);
            }

            for (int i = 0; spaceWriter == null && i < data.Length; i++)
            {
                // Cold debugger write: translate through the CPU's active translator so the
                // byte lands in the physical space (MMU/translator machines), symmetric with
                // ReadByteForDebugger.
                DebugCpu!.WriteByteForDebugger(start + (uint)i, data[i]);
            }
            resp.Success = true;
            resp.Body = new Protocol.Responses.WriteMemoryResponseBody
            {
                Offset = 0,
                BytesWritten = written,
            };

            // Spec (DAP §writeMemory): adapter SHOULD emit a `memory` event so
            // clients watching the changed region refresh their views. Without
            // this, IDE memory panels stay stale until the user manually
            // re-fetches.
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Memory,
                Body = new Protocol.Events.MemoryEventBody
                {
                    MemoryReference = args.MemoryReference,
                    Offset = offset,
                    Count = written,
                }
            });
        }

        /// <summary>The wire word for how sure a disassembly line is (RetroCore extension field <c>origin</c>).</summary>
        /// <param name="kind">The line kind.</param>
        /// <returns><c>current</c>, <c>executed</c>, <c>decoded</c> or <c>unsure</c>.</returns>
        private static string OriginName(CPU.Base.DisassemblyLineKind kind) => kind switch
        {
            CPU.Base.DisassemblyLineKind.Current => "current",
            CPU.Base.DisassemblyLineKind.Executed => "executed",
            CPU.Base.DisassemblyLineKind.Decoded => "decoded",
            _ => "unsure",
        };

        private void HandleDisassemble(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.DisassembleRequest? args = DeserialiseArgs<Protocol.Requests.DisassembleRequest>(req.Arguments);
            if (args == null)
            {
                resp.Success = false;
                resp.Message = "Missing or unparseable memoryReference.";
                return;
            }
            if (!TryDecodeMemoryReference(args.MemoryReference, args.Pil, resp, out DebugMemoryReference reference))
            {
                resp.Message = "Missing or unparseable memoryReference. " + resp.Message;
                return;
            }
            uint baseAddr = reference.Address;
            int offset = args.Offset ?? 0;
            uint start = (uint)((long)baseAddr + offset);
            int count = Math.Max(0, args.InstructionCount);
            List<Protocol.Types.DisassembledInstruction> list = new List<Protocol.Types.DisassembledInstruction>();

            if (_machine is IMachineDebugMemory spaceDisassembler)
            {
                // Machine decodes through the requested page table / PIL. Instructions always live
                // in I-space, so a bare "virtual" reference resolves to I-space, not to whatever
                // the machine's status currently says.
                reference.Address = start;
                Dictionary<uint, string> disasm;
                try
                {
                    disasm = spaceDisassembler.DisassembleDebugMemory(reference, count);
                }
                catch (Exception ex)
                {
                    resp.Success = false;
                    resp.Message = "Disassemble failed: " + ex.Message;
                    return;
                }

                // The machine hands the lines over in the order it decoded them.
                foreach (KeyValuePair<uint, string> line in disasm)
                {
                    list.Add(new Protocol.Types.DisassembledInstruction
                    {
                        Address = "0x" + line.Key.ToString("X"),
                        Instruction = line.Value,
                        InstructionBytes = "" // Could be populated if available
                    });
                }
                resp.Success = true;
                resp.Body = new Protocol.Responses.DisassembleResponseBody { Instructions = list };
                return;
            }

            // Prefer the CPU's own disassembler when exposed. Concrete CPUs
            // override DebuggerDisassembler to return their typed instance;
            // CPUs without one fall back to the byte-record stub below.
            //
            // We use the range-disassemble API (DisassembleSingleInstruction
            // returns mnemonic only — not instruction length, so iterating
            // single-step would advance one byte and break multi-byte opcodes).
            // Disassemble(start, end) returns a dict keyed by instruction
            // START addresses; adjacent keys give the per-instruction byte
            // length without the CPU exposing a separate length API. That
            // sum is done ONCE, in the shared window builder, which hands
            // each line over with its length (DisassemblyLine.Length).
            CPU.Base.DisassemblerBase? dis = DebugCpu?.DebuggerDisassembler;
            if (dis != null && _machine != null)
            {
                // The shared window builder (CPU.Base DisassemblyWindow) gives the lines BEFORE
                // the reference too, for a negative instructionOffset (DAP: "Offset (in
                // instructions) to be applied after the byte offset (if any) before
                // disassembling. Can be negative."). It decodes backwards from instructions
                // that really ran, so the same rules the app's disassembly view uses.
                int instrOffset = args.InstructionOffset ?? 0;
                int before = instrOffset < 0 ? -instrOffset : 0;
                int after = count + (instrOffset > 0 ? instrOffset : 0) - before;
                if (after < 0) after = 0;
                List<CPU.Base.DisassemblyLine> lines;
                try
                {
                    lines = CPU.Base.DisassemblyWindow.Build(DebugCpu!, start, before, after, DebugCpu!.BreakpointAddress);
                }
                catch (Exception ex)
                {
                    resp.Success = false;
                    resp.Message = "Disassemble failed: " + ex.Message;
                    return;
                }

                // Drop the lines a positive instructionOffset skips.
                int first = instrOffset > 0 ? instrOffset : 0;
                for (int i = first; i < lines.Count && list.Count < count; i++)
                {
                    uint a = lines[i].Address;
                    // The shared builder gives every line its length, the last line included.
                    // This code used to work it out again from the next line's address and gave
                    // the last line of every listing one byte (JMP came back as "4C").
                    int len = lines[i].Length;

                    System.Text.StringBuilder bytesText = new System.Text.StringBuilder(len * 3);
                    for (int k = 0; k < len; k++)
                    {
                        byte b = DebugCpu!.ReadCodeByteForDebugger((uint)(a + k));
                        if (k > 0) bytesText.Append(' ');
                        bytesText.Append(b.ToString("X2"));
                    }

                    // Symbol annotation: nearest-preceding lookup so rows whose
                    // address is past a symbol render as 'NAME' (exact hit) or
                    // 'NAME+0xN' (offset). Null when no symbol precedes.
                    string? symText = null;
                    if (DebugCpu?.SymbolProvider is Debugger.Abstractions.Symbols.ISymbolProvider sp
                        && sp.TryResolveAddress(a, out Debugger.Abstractions.Symbols.SymbolEntry sym))
                    {
                        uint symOff = a - sym.Address;
                        symText = symOff == 0 ? AllNamesAt(sp, sym) : (sym.Name + "+0x" + symOff.ToString("X"));
                    }

                    list.Add(new Protocol.Types.DisassembledInstruction
                    {
                        Address = "0x" + a.ToString("X4"),
                        InstructionBytes = bytesText.ToString(),
                        Instruction = lines[i].Text,
                        Symbol = symText,
                        Origin = OriginName(lines[i].Kind),
                    });
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    uint a = start + (uint)i;
                    byte b = _machine != null ? DebugCpu!.ReadCodeByteForDebugger(a) : (byte)0;
                    string? symText = null;
                    if (DebugCpu?.SymbolProvider is Debugger.Abstractions.Symbols.ISymbolProvider sp
                        && sp.TryResolveAddress(a, out Debugger.Abstractions.Symbols.SymbolEntry sym))
                    {
                        uint symOff = a - sym.Address;
                        symText = symOff == 0 ? AllNamesAt(sp, sym) : (sym.Name + "+0x" + symOff.ToString("X"));
                    }
                    list.Add(new Protocol.Types.DisassembledInstruction
                    {
                        Address = "0x" + a.ToString("X4"),
                        InstructionBytes = b.ToString("X2"),
                        Instruction = ".db 0x" + b.ToString("X2"),
                        Symbol = symText,
                    });
                }
            }
            resp.Success = true;
            resp.Body = new Protocol.Responses.DisassembleResponseBody { Instructions = list };
        }

        private void HandleModules(DapResponse resp)
        {
            // Deferred to Phase D (ISymbolProvider). When per-machine
            // symbol providers can enumerate loaded ROMs / programs the
            // module list comes from them; until then keep the empty stub
            // so existing tests pin the contract.
            resp.Success = true;
            resp.Body = new Protocol.Responses.ModulesResponseBody();
        }

        private void HandleExceptionInfo(DapResponse resp)
        {
            MachineBase? m = _machine;
            resp.Success = true;
            resp.Body = new Protocol.Responses.ExceptionInfoResponseBody
            {
                ExceptionId = "cpu",
                Description = DebugCpu?.LastStopReason ?? "",
                BreakMode = Protocol.Enums.ExceptionBreakMode.Always,
            };
        }

        // What the machine's console prints, kept for a client that has no screen.
        private readonly ConsoleIo.ConsoleCapture _consoleCapture = new ConsoleIo.ConsoleCapture();

        /// <summary>
        /// The console a debugger client reads and types at: the machine's primary console port
        /// (<see cref="RetroCore.Abstractions.Machines.Console.IConsoleHost.PrimaryConsole"/>).
        /// </summary>
        /// <remarks>
        /// The <c>terminal</c> number of the request is not used to pick a console: the clients
        /// send different things in it (the MCP debugger client sends a Norsk Data device
        /// address), and the code this was moved from used the active console whatever it said.
        /// </remarks>
        /// <returns>The console, or null for a machine without console ports.</returns>
        private RetroCore.Abstractions.Machines.Console.IMachineConsole? DebugConsole()
        {
            return _machine is RetroCore.Abstractions.Machines.Console.IConsoleHost host ? host.PrimaryConsole : null;
        }

        // consoleEnable: start or stop keeping what the console prints.
        private void HandleConsoleEnable(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.ConsoleEnableRequest? args = DeserialiseArgs<Protocol.Requests.ConsoleEnableRequest>(req.Arguments);
            // A request that does not say (no arguments, or no "enable" among them) means
            // "enable", as before.
            bool enable = args == null || args.Enable
                || (req.Arguments is JsonElement json
                    && (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("enable", out _)));

            if (!enable)
            {
                _consoleCapture.Disable();
                resp.Success = true;
                resp.Body = new Protocol.Responses.ConsoleEnableResponseBody { Enabled = false };
                return;
            }

            RetroCore.Abstractions.Machines.Console.IMachineConsole? console = DebugConsole();
            if (console == null)
            {
                resp.Success = false;
                resp.Message = "This machine has no console port to read";
                return;
            }

            // Attach the machine's own output source. Without this the ring buffer is
            // never written and every read comes back empty.
            _consoleCapture.Enable(console);
            resp.Success = true;
            resp.Body = new Protocol.Responses.ConsoleEnableResponseBody { Enabled = true };
        }

        // consoleRead: what the console printed since the last read.
        private void HandleConsoleRead(DapResponse resp)
        {
            resp.Success = true;
            resp.Body = new Protocol.Responses.ConsoleReadResponseBody { Output = _consoleCapture.Read() };
        }

        // consoleWrite: type at the console.
        private void HandleConsoleWrite(DapRequest req, DapResponse resp)
        {
            Protocol.Requests.ConsoleWriteRequest? args = DeserialiseArgs<Protocol.Requests.ConsoleWriteRequest>(req.Arguments);
            RetroCore.Abstractions.Machines.Console.IMachineConsole? console = DebugConsole();
            if (console == null)
            {
                resp.Success = false;
                resp.Message = "Console input not supported on this machine";
                return;
            }

            List<byte> bytes = new List<byte>();
            ConsoleIo.ConsoleInputDecoder.Decode(args?.Input, args != null && args.Hex, bytes);

            // One byte at a time, so the count says how many the console took when its input
            // queue fills up part of the way through.
            int sent = 0;
            for (int i = 0; i < bytes.Count; i++)
            {
                if (!console.TryWriteByte(bytes[i])) break;
                sent++;
            }

            if (sent < bytes.Count)
            {
                resp.Success = false;
                resp.Message = "The console took " + sent + " of " + bytes.Count + " bytes: its input queue is full";
                resp.Body = new Protocol.Responses.ConsoleWriteResponseBody { Sent = sent };
                return;
            }
            resp.Success = true;
            resp.Body = new Protocol.Responses.ConsoleWriteResponseBody { Sent = sent };
        }

        private void HandleSymbolList(DapResponse resp)
        {
            MachineBase? m = _machine;
            ISymbolProvider? sp = DebugCpu?.SymbolProvider;

            Protocol.Responses.SymbolListResponseBody body = new Protocol.Responses.SymbolListResponseBody();
            if (sp != null && sp.HasSymbols)
            {
                IReadOnlyList<SymbolEntry> all = sp.EnumerateSymbols();
                for (int i = 0; i < all.Count; i++)
                {
                    SymbolEntry e = all[i];
                    body.Symbols.Add(new Protocol.Responses.DapSymbol
                    {
                        Name = e.Name,
                        Address = "0x" + e.Address.ToString("X"),
                        Type = SymbolKindToDapType(e.Kind),
                        SourcePath = e.SourcePath,
                        Line = e.Line > 0 ? e.Line : (int?)null,
                    });
                }
            }
            resp.Success = true;
            resp.Body = body;
        }

        /// <summary>Map a <see cref="SymbolKind"/> to the libdap <c>type</c> string convention.</summary>
        private static string SymbolKindToDapType(SymbolKind kind)
        {
            switch (kind)
            {
                case SymbolKind.Function: return "function";
                case SymbolKind.GlobalVariable:
                case SymbolKind.StaticVariable:
                case SymbolKind.LocalVariable:
                case SymbolKind.Parameter:
                case SymbolKind.Register: return "variable";
                case SymbolKind.Constant: return "constant";
                case SymbolKind.Label:
                default: return "label";
            }
        }

        // ── RetroCore custom extensions ────────────────────────────────────

        private void HandleListInstructionBreakpoints(DapResponse resp)
        {
            resp.Success = true;
            resp.Body = new Protocol.Responses.ListInstructionBreakpointsResponseBody { Breakpoints = OwnInstructionBreakpoints() };
        }

        /// <summary>
        /// Lists the instruction break points of every processor of this connection, as
        /// <c>listInstructionBreakpoints</c> answers them: for a window in the same program, which looks often.
        /// </summary>
        /// <returns>
        /// The break points, those of the processor this session is bound to first.
        /// </returns>
        public IReadOnlyList<Protocol.Types.Breakpoint> DescribeInstructionBreakpoints()
        {
            List<Protocol.Types.Breakpoint> list = OwnInstructionBreakpoints();
            DapDebugSession[] behind = _behind;
            for (int i = 0; i < behind.Length; i++) list.AddRange(behind[i].OwnInstructionBreakpoints());
            return list;
        }

        private List<Protocol.Types.Breakpoint> OwnInstructionBreakpoints()
        {
            List<Protocol.Types.Breakpoint> list = new List<Protocol.Types.Breakpoint>();
            IReadOnlyList<DapBreakpointTable.BreakpointEntry> snapshot = _breakpoints.Snapshot();
            for (int i = 0; i < snapshot.Count; i++)
            {
                DapBreakpointTable.BreakpointEntry entry = snapshot[i];
                Protocol.Types.Breakpoint line = new Protocol.Types.Breakpoint { Id = entry.Id, Verified = true };
                DescribePlace(line, entry.Place);
                // Set on a line of this file by an editor.
                line.Source = SourceOfBreakpoint(entry.Place);
                if (line.Source != null && TryGetSourceLine(entry.Place.Address, out SourceLocation at)) line.Line = at.Line;
                // On or off, count and last time - for a client's break point, not for the
                // one-time stop of a step.
                if (!entry.IsOneShot)
                {
                    FillBreakpointUse(line, _breakpoints.FindUse(entry.Place));
                    line.InstructionBreakpoint = new Protocol.Types.InstructionBreakpoint
                    {
                        InstructionReference = line.InstructionReference!,
                        Offset = 0,
                        Condition = entry.Condition,
                        HitCondition = entry.HitCondition,
                        LogMessage = entry.LogMessage,
                    };
                }
                list.Add(line);
            }
            return list;
        }

        private void HandleListDataBreakpoints(DapResponse resp)
        {
            List<Protocol.Types.Breakpoint> list = new List<Protocol.Types.Breakpoint>();
            AddIoBreakpointsToList(list);
            // By number, which is the order they were set in: a dictionary gives a freed place to the next
            // entry, so its own order changes.
            int[] ids = new int[_watchpoints.Count];
            _watchpoints.Keys.CopyTo(ids, 0);
            Array.Sort(ids);
            for (int i = 0; i < ids.Length; i++)
            {
                WatchpointEntry wp = _watchpoints[ids[i]];
                string access =
                    ((wp.AccessType & MemoryAccessType.Read) != 0 && (wp.AccessType & MemoryAccessType.Write) != 0) ? "Read+Write"
                    : (wp.AccessType & MemoryAccessType.Read) != 0 ? "Read"
                    : (wp.AccessType & MemoryAccessType.Write) != 0 ? "Write"
                    : "None";
                string space = wp.IsVirtual ? "virtual" : "physical";
                string range = wp.StartAddress == wp.EndAddress
                    ? ("0x" + wp.StartAddress.ToString("X"))
                    : ("0x" + wp.StartAddress.ToString("X") + "..0x" + wp.EndAddress.ToString("X"));
                list.Add(new Protocol.Types.Breakpoint
                {
                    Id = ids[i],
                    Verified = true,
                    InstructionReference = range,
                    Message = access + " " + space,
                });
                _watchpointUses.TryGetValue(ids[i], out DapBreakpointUse? use);
                FillBreakpointUse(list[list.Count - 1], use);
                list[list.Count - 1].DataBreakpoint = DataBreakpointAsSent(ids[i]) ?? new Protocol.Types.DataBreakpoint
                {
                    // Set through the interface, not by a client: written as a client would send it.
                    DataId = range,
                    AccessType = MapAccessType(wp.AccessType),
                    AddressSpace = MapAddressSpace(in wp),
                };
                DescribeDataPlace(list[list.Count - 1], list[list.Count - 1].DataBreakpoint);
            }
            AddLevelBreakpointsToList(list);
            // Armed CPU register watches live outside the memory-watchpoint table — append them.
            AppendArmedRegisterWatches(list);
            resp.Success = true;
            resp.Body = new Protocol.Responses.ListDataBreakpointsResponseBody { Breakpoints = list };
        }

        // The opposite of what HandleSetDataBreakpoints does with the address space of a request.
        private static Protocol.Enums.DapDataAddressSpace MapAddressSpace(in WatchpointEntry wp)
        {
            if (!wp.IsVirtual) return Protocol.Enums.DapDataAddressSpace.Physical;
            return wp.Space == (int)Protocol.Enums.DapDataAddressSpace.DSpace
                ? Protocol.Enums.DapDataAddressSpace.DSpace
                : Protocol.Enums.DapDataAddressSpace.Virtual;
        }

        private void HandleSetCpuTracing(DapRequest req, DapResponse resp)
        {
            MachineBase? m = _machine;
            if (m == null)
            {
                resp.Success = false;
                resp.Message = "No machine attached.";
                return;
            }
            Protocol.Requests.SetCpuTracingRequest? args = DeserialiseArgs<Protocol.Requests.SetCpuTracingRequest>(req.Arguments);

            if (args != null)
            {
                if (args.Enabled.HasValue)
                {
                    DebugCpu!.TracingEnabled = args.Enabled.Value;
                    if (args.Enabled.Value)
                    {
                        // The ring is only a sink — nothing records until a tracer is bound.
                        // Build the CPU's production tracer on enable and wire the symbol
                        // resolvers (when a provider is attached) so ring lines carry
                        // function + source-line decoration.
                        if (DebugCpu!.Tracer == null)
                        {
                            RetroCore.CPU.Base.DisassemblyTracer? tracer = DebugCpu!.CreateDisassemblyTracer();
                            if (tracer != null)
                            {
                                if (DebugCpu!.SymbolProvider != null)
                                {
                                    tracer.AddressNameLookup = DebugCpu!.SymbolProvider.TryResolveAddressName;
                                    tracer.SourceLineLookup = DebugCpu!.SymbolProvider.TryGetSourceLine;
                                }
                                DebugCpu!.Tracer = tracer;
                            }
                        }
                    }
                    else
                    {
                        // Clear the tracer on disable so the CPU hot path collapses back to a
                        // single null check (TraceActive == false) with zero formatting cost.
                        DebugCpu!.Tracer = null;
                    }
                }
                if (args.RingCapacity.HasValue)
                {
                    int cap = args.RingCapacity.Value;
                    if (cap <= 0) DebugCpu!.DisableTraceRingBuffer();
                    else DebugCpu!.EnableTraceRingBuffer(cap);
                }
                // PcFilter: apply the requested single-PC filter to the CPU. When
                // present and non-null, only the instruction fetched at that PC is
                // traced (across all sinks); when the field is omitted/null the
                // filter is cleared so every instruction is traced again.
                DebugCpu!.TracePcFilter = args.PcFilter;
            }

            resp.Success = true;
            resp.Body = new Protocol.Responses.SetCpuTracingResponseBody
            {
                Enabled = DebugCpu!.TracingEnabled,
                RingEnabled = DebugCpu!.TraceRingBufferEnabled,
                RingCapacity = DebugCpu!.TraceRingBufferCapacity,
                PcFilter = DebugCpu!.TracePcFilter,
            };
        }

        private void HandleGetCpuTraceRing(DapRequest req, DapResponse resp)
        {
            MachineBase? m = _machine;
            if (m == null)
            {
                resp.Success = false;
                resp.Message = "No machine attached.";
                return;
            }
            Protocol.Requests.GetCpuTraceRingRequest? args = DeserialiseArgs<Protocol.Requests.GetCpuTraceRingRequest>(req.Arguments);
            int maxEntries = args?.MaxEntries ?? 0;

            IReadOnlyList<RetroCore.CPU.Base.ExecutionTrace> snapshot = DebugCpu!.GetTraceRingSnapshot(maxEntries);
            List<Protocol.Types.TraceRingEntry> entries = new List<Protocol.Types.TraceRingEntry>(snapshot.Count);
            for (int i = 0; i < snapshot.Count; i++)
            {
                RetroCore.CPU.Base.ExecutionTrace e = snapshot[i];
                entries.Add(new Protocol.Types.TraceRingEntry
                {
                    Pc = e.Pc,
                    OpCode = e.OpCode,
                    OpCodeName = e.OpCodeName,
                    Text = e.Text,
                });
            }
            resp.Success = true;
            resp.Body = new Protocol.Responses.GetCpuTraceRingResponseBody
            {
                Header = DebugCpu!.TraceHeader,
                RingCapacity = DebugCpu!.TraceRingBufferCapacity,
                TotalInstructionsExecuted = (ulong)DebugCpu!.TotalInstructionsExecuted,
                Entries = entries,
            };
        }

        /// <summary>
        /// Handle <c>setCpuTraceFile</c> (RetroCore-custom): open or close the file the CPU
        /// writes every trace line to, or only tell whether one is open. This is the older
        /// debugger's <c>trace file &lt;name&gt; [append]</c> / <c>trace file off</c>.
        /// </summary>
        private void HandleSetCpuTraceFile(DapRequest req, DapResponse resp)
        {
            MachineBase? m = _machine;
            if (m == null)
            {
                resp.Success = false;
                resp.Message = "No machine attached.";
                return;
            }
            Protocol.Requests.SetCpuTraceFileRequest? args = DeserialiseArgs<Protocol.Requests.SetCpuTraceFileRequest>(req.Arguments);
            bool close = args?.Close == true;
            string? path = args?.Path;
            bool open = !string.IsNullOrEmpty(path);

            if (open && close)
            {
                resp.Success = false;
                resp.Message = "setCpuTraceFile: give a path or close, not both";
                return;
            }

            if (close)
            {
                DebugCpu!.DisableTraceFile();
            }
            else if (open)
            {
                try
                {
                    DebugCpu!.EnableTraceFile(path!, args!.Append == true);
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException
                    || ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException)
                {
                    // The file could not be opened: the client is told why, with the path.
                    // EnableTraceFile closes an open file before it opens the new one, so
                    // none is open now.
                    resp.Success = false;
                    resp.Message = "setCpuTraceFile: cannot open '" + path + "': " + ex.Message;
                    return;
                }
            }

            resp.Success = true;
            resp.Body = new Protocol.Responses.SetCpuTraceFileResponseBody
            {
                Enabled = DebugCpu!.TraceFileEnabled,
                Path = DebugCpu!.TraceFilePath,
            };
        }

        // ── Per-command handlers for the eight commands previously routed   ──
        // ── through HandleUnsupportedStub. Each has explicit intent so the  ──
        // ── IDE gets a specific response (or a specific honest "not         ──
        // ── supported" message) instead of a generic refusal.               ──

        /// <summary>
        /// Handle <c>goto</c>: move the current thread's PC to a previously-
        /// returned <c>gotoTarget</c>. For emulator adapters that don't carry
        /// source-line info, we treat the target id as a raw 32-bit PC and
        /// document the convention — this is an extension over the DAP spec's
        /// "use gotoTargets first" pattern, but it keeps the command useful.
        /// </summary>
        private void HandleGoto(DapRequest req, DapResponse resp)
        {
            MachineBase? m = _machine;
            if (m == null)
            {
                resp.Success = false;
                resp.Message = "goto: no machine attached";
                return;
            }
            Protocol.Requests.GotoRequest? args = DeserialiseArgs<Protocol.Requests.GotoRequest>(req.Arguments);
            if (args == null)
            {
                resp.Success = false;
                resp.Message = "goto: missing arguments";
                return;
            }
            // Extension: the IDE-supplied targetId is interpreted as the raw PC.
            uint target = (uint)args.TargetId;
            // The target is in the debugger's address space (what frame 0 and breakpoints show);
            // the CPU turns it into its own program counter (x86: an EIP in the current CS).
            if (!DebugCpu!.TryGotoAddress(target, out string? gotoError))
            {
                resp.Success = false;
                resp.Message = gotoError;
                return;
            }
            resp.Success = true;
            // Spec says no body — empty success response is canonical.

            // Spec (DAP §goto): MUST emit `stopped` with reason: "goto" after
            // the PC has moved. Without this the IDE doesn't refresh its UI.
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Stopped,
                Body = new StoppedEventBody
                {
                    Reason = DapStopReason.Goto,
                    ThreadId = _threadId,
                    AllThreadsStopped = true,
                }
            });
        }

        /// <summary>
        /// Handle <c>restartFrame</c>: restart execution from a specific
        /// stack frame. Emulator adapters cannot truthfully rewind state
        /// without full instruction-replay (a feature we don't have);
        /// returning a specific "not supported" message lets the IDE fall
        /// back to <c>restart</c> on the whole session.
        /// </summary>
        private void HandleRestartFrame(DapResponse resp)
        {
            resp.Success = false;
            resp.Message = "restartFrame: emulator adapter cannot rewind frame state without instruction replay; use the full 'restart' command instead";
        }

        /// <summary>
        /// Handle <c>setExpression</c>: edit an expression's runtime value.
        /// Register edits go through <c>setVariable</c>; memory pokes go
        /// through <c>writeMemory</c>. Return a specific hint so the IDE can
        /// guide the user.
        /// </summary>
        private void HandleSetExpression(DapResponse resp)
        {
            resp.Success = false;
            resp.Message = "setExpression: not supported — use 'setVariable' to edit registers or 'writeMemory' to poke RAM";
        }

        /// <summary>
        /// Handle <c>stepInTargets</c>: enumerate possible call targets for
        /// a single source line. Native code on every retro CPU has exactly
        /// one CALL/JSR target per instruction (no virtual dispatch), so
        /// there is nothing useful to return. Empty list + success is the
        /// DAP-spec way to say "no choices, just use stepIn".
        /// </summary>
        private void HandleStepInTargets(DapResponse resp)
        {
            resp.Success = true;
            resp.Body = new Protocol.Responses.StepInTargetsResponseBody
            {
                Targets = new List<Protocol.Responses.StepInTarget>(),
            };
        }

        /// <summary>
        /// Handle <c>gotoTargets</c>: enumerate valid <c>goto</c> destinations
        /// for a source line. Emulator adapters don't have source-line maps
        /// in v1, so we return an empty list (DAP-compliant "no targets" —
        /// the IDE will grey out the "set next statement" command). When a
        /// future enhancement exposes line→PC mapping through the symbol
        /// provider, this method enumerates real targets.
        /// </summary>
        private void HandleGotoTargets(DapRequest req, DapResponse resp)
        {
            resp.Success = true;
            resp.Body = new Protocol.Responses.GotoTargetsResponseBody
            {
                Targets = new List<Protocol.Responses.GotoTarget>(),
            };
        }

        /// <summary>
        /// Handle <c>completions</c>: autocomplete for the IDE's
        /// <c>evaluate</c> expression box. Empty list + success is
        /// DAP-compliant for "this adapter doesn't offer completions". A
        /// future enhancement could surface every symbol from the attached
        /// <c>ISymbolProvider</c> here.
        /// </summary>
        private void HandleCompletions(DapResponse resp)
        {
            resp.Success = true;
            resp.Body = new Protocol.Responses.CompletionsResponseBody
            {
                Targets = new List<Protocol.Responses.CompletionItem>(),
            };
        }

        /// <summary>
        /// Handle <c>terminateThreads</c>: kill specific threads. Our
        /// single-threaded model means any thread-kill is equivalent to
        /// terminating the session — forward to <c>Terminate</c>.
        /// </summary>
        private void HandleTerminateThreads(DapResponse resp)
        {
            // Mirrors the inline-success path for Terminate. We don't tear down
            // the machine here — the host run loop's stop semantics handle that
            // when the session detaches.
            resp.Success = true;
        }

        /// <summary>
        /// Fallback for any DAP command this adapter does not implement —
        /// returns <c>success=false</c> with a generic "not implemented"
        /// message. Every command listed in <see cref="DapCommands"/> should
        /// have a dedicated handler above; this is only reached if the IDE
        /// invents a non-spec command or a newer DAP spec version adds one
        /// we haven't caught up to.
        /// </summary>
        private void HandleUnsupportedStub(DapRequest req, DapResponse resp)
        {
            resp.Success = false;
            resp.Message = req.Command + ": not implemented by this adapter";
        }

        private static T? DeserialiseArgs<T>(object? args)
        {
            if (args is null) return default;
            if (args is T direct) return direct;
            if (args is JsonElement json) return json.Deserialize<T>(DapJsonOptions.Default);
            byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(args, DapJsonOptions.Default);
            return JsonSerializer.Deserialize<T>(utf8, DapJsonOptions.Default);
        }

        private static bool TryParseInstructionReference(string? s, out uint addr)
        {
            return TryParseAddress(s.AsSpan(), out addr);
        }

        /// <summary>Reads an address in any of the forms of <see cref="NumberText"/>; one that needs more than 32 bits is refused.</summary>
        private static bool TryParseAddress(ReadOnlySpan<char> text, out uint addr)
        {
            addr = 0;
            if (!NumberText.TryParse(text, out ulong value) || value > uint.MaxValue) return false;
            addr = (uint)value;
            return true;
        }

        /// <summary>
        /// Parse a libdap-extended memory reference of the form
        /// <c>[prefix:]address[@PIL]</c>. Compatible with libdap's
        /// <c>parse_memory_reference</c> at <c>dap_server_cmds.c:213-247</c>.
        ///
        /// <para>Accepted prefixes: <c>phys:</c> / <c>P:</c> (physical),
        /// <c>ispace:</c> / <c>I:</c> (instruction space), <c>dspace:</c> /
        /// <c>D:</c> (data space), <c>virt:</c> / <c>V:</c> or no prefix
        /// (virtual — default). Optional <c>@N</c> suffix sets PIL to
        /// <c>N</c> in 0..15; absent suffix means -1 ("current PIL").</para>
        ///
        /// <para>Used by setDataBreakpoints, readMemory, writeMemory, and
        /// disassemble handlers for libdap-aligned space + PIL routing.</para>
        /// </summary>
        internal static bool TryParseMemoryReference(
            string? s,
            out uint addr,
            out Protocol.Enums.DapDataAddressSpace space,
            out sbyte pil)
        {
            addr = 0;
            space = Protocol.Enums.DapDataAddressSpace.Virtual;
            pil = -1;
            if (string.IsNullOrEmpty(s)) return false;

            ReadOnlySpan<char> rest = s.AsSpan();
            if (rest.StartsWith("phys:", StringComparison.Ordinal)) { rest = rest.Slice(5); space = Protocol.Enums.DapDataAddressSpace.Physical; }
            else if (rest.StartsWith("P:", StringComparison.Ordinal)) { rest = rest.Slice(2); space = Protocol.Enums.DapDataAddressSpace.Physical; }
            else if (rest.StartsWith("ispace:", StringComparison.Ordinal)) { rest = rest.Slice(7); space = Protocol.Enums.DapDataAddressSpace.ISpace; }
            else if (rest.StartsWith("I:", StringComparison.Ordinal)) { rest = rest.Slice(2); space = Protocol.Enums.DapDataAddressSpace.ISpace; }
            else if (rest.StartsWith("dspace:", StringComparison.Ordinal)) { rest = rest.Slice(7); space = Protocol.Enums.DapDataAddressSpace.DSpace; }
            else if (rest.StartsWith("D:", StringComparison.Ordinal)) { rest = rest.Slice(2); space = Protocol.Enums.DapDataAddressSpace.DSpace; }
            else if (rest.StartsWith("virt:", StringComparison.Ordinal)) { rest = rest.Slice(5); }
            else if (rest.StartsWith("V:", StringComparison.Ordinal)) { rest = rest.Slice(2); }

            int at = rest.IndexOf('@');
            ReadOnlySpan<char> addrSpan = at < 0 ? rest : rest.Slice(0, at);

            if (!TryParseAddress(addrSpan, out addr)) return false;

            if (at >= 0)
            {
                ReadOnlySpan<char> pilSpan = rest.Slice(at + 1);
                if (!byte.TryParse(pilSpan, out byte p) || p > 15) return false;
                pil = (sbyte)p;
            }
            return true;
        }

        /// <summary>
        /// Parses the data id of a data breakpoint: a memory reference, or a range <c>first..last</c> with the
        /// last address in it, as in <c>phys:0x2000..0x20FF</c>.
        /// </summary>
        /// <param name="s">
        /// The data id.
        /// </param>
        /// <param name="first">
        /// The first address.
        /// </param>
        /// <param name="last">
        /// The last address: the first one again when it is no range.
        /// </param>
        /// <param name="space">
        /// The address space the prefix names.
        /// </param>
        /// <param name="pil">
        /// The interrupt level after <c>@</c>, or -1.
        /// </param>
        /// <returns>
        /// True when it is an address or a range that does not go backwards.
        /// </returns>
        internal static bool TryParseDataRange(
            string? s,
            out uint first,
            out uint last,
            out Protocol.Enums.DapDataAddressSpace space,
            out sbyte pil)
        {
            int dots = s == null ? -1 : s.IndexOf("..", StringComparison.Ordinal);
            if (dots < 0)
            {
                bool ok = TryParseMemoryReference(s, out first, out space, out pil);
                last = first;
                return ok;
            }

            last = 0;
            return TryParseMemoryReference(s!.Substring(0, dots), out first, out space, out pil)
                && pil == -1   // the level stands at the end of the range
                && TryParseMemoryReference(s.Substring(dots + 2), out last, out Protocol.Enums.DapDataAddressSpace second, out pil)
                && second == Protocol.Enums.DapDataAddressSpace.Virtual   // the prefix stands in front of the range only
                && last >= first;
        }

        private static Protocol.Types.Breakpoint RefusedBreakpoint(string why) => new Protocol.Types.Breakpoint { Verified = false, Message = why };

        // The place of a break point on a function or a source line: the address comes from the symbols.
        private bool TryReadPlaceOfCode(uint address, string? processor, string? program, out BreakpointPlace place, out string problem)
        {
            place = address;
            if (!IsThisProcessor(processor, null, out problem)) return false;
            if (!TryReadProgramAndLevel(-1, -1, null, program, out int level, out int kind, out ulong value, out problem)) return false;
            place = new BreakpointPlace(address, Protocol.Enums.DapDataAddressSpace.Virtual, level, kind, value);
            return true;
        }

        // ── CPU event plumbing ────────────────────────────────────────────

        private void OnCpuStopModeChanged(StopMode oldMode, StopMode newMode, string reason)
        {
            if (newMode == StopMode.NONE)
            {
                ReleaseHeldProcessors();
                return;
            }
            if (reason == AnotherProcessorStoppedReason)
            {
                // The processor that stopped tells it. A step that was under way here is over.
                EndStep();
                return;
            }
            // Only a stop of the debugger holds the others: a processor that waits in its own halt
            // instruction does so while the rest of the machine works.
            if ((newMode & StopMode.PAUSED) != 0) HoldOtherProcessors();
            // Data-BP stops are owned by MatchAndFire — it calls EnterStopMode
            // with reason "data breakpoint" THEN emits its own stopped event
            // with Reason=DataBreakpoint and the hit-id list. Without this
            // skip we'd fire a duplicate stopped event here (Reason=Pause)
            // BEFORE the real one and the IDE would see both, racing on the
            // wire and confusing event-driven tests.
            if (reason == "data breakpoint")
            {
                // The step over or step out that was under way ends here too.
                EndStep();
                return;
            }

            // Held before the clients are told: one that answers "stopped" at once finds it standing.
            // Only a debugger's stop holds the machine; a halted CPU may be waiting for an interrupt.
            if ((newMode & StopMode.PAUSED) != 0) HoldMachine();
            if (reason == HeldForConfigurationReason) return;
            bool stepDone = _stepDone;
            _stepDone = false;

            // Register-watch stops fire from inside the CPU run loop (CpuBase.EvaluateRegisterWatches
            // → EnterStopMode("register watch") → this handler). There is no MatchAndFire equivalent
            // for register watches, so we emit the stopped event right here with the wire hit ids,
            // then close the host auto-tick exactly like the memory-watchpoint path does.
            if (reason == "register watch")
            {
                List<int>? regHits = BuildRegisterWatchHitIds();
                TellStopped(new StoppedEventBody
                {
                    Reason = DapStopReason.DataBreakpoint,
                    Description = reason,
                    ThreadId = _threadId,
                    AllThreadsStopped = true,
                    HitBreakpointIds = regHits,
                });
                EndStep();
                return;
            }

            // The step has got where it was going. The stop it waited at is the session's own, no
            // break point the client knows.
            if (stepDone)
            {
                bool atProgramStart = _programStart == DebugCpu!.BreakpointAddress;
                EndStep();
                if (atProgramStart) TellStepDone(DapStopReason.Entry, StopAtEntryReason);
                else TellStepDone(DapStopReason.Step, null);
                return;
            }

            int? bpId = null;
            List<int>? hitIds = null;
            MachineBase? m = _machine;
            if (m != null && DebugCpu!.CpuRegisters != null)
            {
                // Two legitimate sources for a BP-hit PC:
                //   (a) BP-during-Run: machine.Run() saw the BP BEFORE the
                //       instruction executed; current PC = BP address.
                //   (b) Fault stop: the CPU set LastFaultingPC during the
                //       instruction itself (illegal opcode, bus error, etc).
                //       Current PC may have advanced — LastFaultingPC is
                //       authoritative.
                // We check current PC first (the common case from the GUI's
                // continue → BP-hit path), then fall back to LastFaultingPC
                // for fault-style stops.
                // BreakpointAddress, not PC: breakpoints are kept by the address the CPU
                // checks them against (CpuBase.CheckBreakpointAndHaltIfHit), which on a
                // segmented CPU (the x86) is the linear address of CS:IP, not the IP.
                uint currentPc = DebugCpu!.BreakpointAddress;
                hitIds = TakeBoundHits(currentPc);
                int id = hitIds == null && _breakpoints.IsUserBreakpoint(currentPc) ? _breakpoints.GetId(currentPc) : 0;
                if (id <= 0 && hitIds == null)
                {
                    uint faultPc = (uint)DebugCpu!.LastFaultingPC;
                    if (faultPc != currentPc && _breakpoints.IsUserBreakpoint(faultPc)) id = _breakpoints.GetId(faultPc);
                }
                if (id > 0)
                {
                    bpId = id;
                    hitIds = new List<int> { id };
                }
                else if (hitIds != null)
                {
                    bpId = hitIds[0];
                }
            }

            DapStopReason dapReason = bpId.HasValue
                ? DapStopReason.Breakpoint
                : StopReasonMapper.Map(newMode);
            // A stop a client asked for with "stop at entry" is told as that.
            if (reason == StopAtEntryReason) dapReason = DapStopReason.Entry;

            // Taken once: the next stop starts with no problem to report.
            string conditionProblem = _conditionProblem;
            _conditionProblem = "";

            // Respect the exception-filter toggle: if the IDE turned off
            // the "cpu" filter, swallow CRASHED / HALT stop events so the
            // user can choose to let bad-opcode behaviour run through. The
            // CPU itself is still stopped — only the user-visible event is
            // suppressed.
            if (dapReason == DapStopReason.Exception && !Front._activeExceptionFilters.Contains("cpu"))
            {
                // The CPU is stopped all the same: a step that was under way is over.
                EndStep();
                return;
            }

            TellStopped(new StoppedEventBody
            {
                Reason = dapReason,
                Description = reason,
                // Says so when the stop is a break point whose condition could not be
                // worked out (memory that cannot be read, a division by zero).
                Text = (bpId.HasValue && conditionProblem.Length > 0) ? conditionProblem : null,
                ThreadId = _threadId,
                AllThreadsStopped = true,
                HitBreakpointIds = hitIds,
            });

            // Consume one-shot breakpoints — stepOut and step-over install
            // these transient BPs that vanish on first hit. The Contains
            // check inside ShouldBreak doesn't distinguish one-shot from
            // sticky BPs, so we sweep here after emitting the stopped event.
            // Every one-time stop goes, not only one at the address of this stop: a step over
            // or step out ends at the first stop, wherever it is. (Before 2026-12-28 this took
            // away only a one-time stop at CpuBase.LastFaultingPC, which a break point stop
            // never sets, so the one-time stop stayed as a break point nobody could see.)
            if (m != null)
            {
                EndStep();
            }
        }

        // ── IDebuggerHost ─────────────────────────────────────────────────

        /// <inheritdoc/>
        public bool ShouldBreak(uint pc)
        {
            _stepDone = false;
            bool stop = PlainBreakpointStops(pc);
            BoundBreakpoint[] bound = _breakpoints.Bound;
            if (bound.Length == 0) return stop;
            _plainHitToo = stop && !_stepDone;
            if (!BoundBreakpointStops(bound, pc)) return stop;
            // A client's break point at the end of a step is told as the break point.
            _stepDone = false;
            return true;
        }

        private bool PlainBreakpointStops(uint pc)
        {
            bool stepEnds = _lineStep && LineStepEndsAt(pc);
            if (!_breakpoints.Contains(pc))
            {
                _stepDone = stepEnds;
                return stepEnds;
            }
            // The one-time stop of a step counts only in the step's own frame: a subroutine that calls
            // itself comes past the same address on its way back.
            if (_breakpoints.HasOneShot(pc) && IsBackIn(_stepFrame, pc)) stepEnds = true;
            if (!_breakpoints.IsUserBreakpoint(pc))
            {
                _stepDone = stepEnds;
                return stepEnds;
            }
            // A client's break point is counted each time the machine comes to it. One that is
            // switched off is not counted and does not stop; a step that waits here still does.
            DapBreakpointUse use = _breakpoints.UseAt(pc);
            if (!use.Enabled)
            {
                _stepDone = stepEnds;
                return stepEnds;
            }
            use.NoteReached(DebugCpu!.TotalInstructionsExecuted);
            // Most break points stop every time. One with a condition or a hit count is asked.
            if (!_breakpoints.TryGetCheck(pc, out DapBreakpointCheck? check))
            {
                return true;
            }
            // A step over or step out that waits here stops whatever the condition says.
            if (stepEnds)
            {
                _stepDone = true;
                return true;
            }
            return CheckStops(check!);
        }

        /// <inheritdoc/>
        public bool HasBreakpoints => _breakpoints.HasAny || _lineStep;

        /// <inheritdoc/>
        public bool WantsRecentAddresses => HasClient;

        /// <inheritdoc/>
        public void OnInstructionExecuted(uint pc, InstructionFlags flags)
        {
            // No-op in v0.1 — call-stack tracking is driven by the CPU's CALL/RET handlers via ICallStackTracker.
        }

        // ── Trace-line forwarding ──────────────────────────────────────────

        /// <summary>
        /// Forward one formatted CPU trace line to the client as an <c>output</c>
        /// event.
        /// </summary>
        /// <remarks>
        /// Subscribed to <see cref="CpuBase.OnTraceLine"/> in <see cref="Attach"/>.
        /// The session is no longer the CPU's tracer; the shared
        /// <see cref="GenericDisassemblyTracer"/> formats each line and the unified
        /// streaming event delivers it here. Fires only while tracing is enabled, so
        /// there is no cost when tracing is off.
        /// </remarks>
        /// <param name="line">
        /// The formatted trace line for one retired instruction.
        /// </param>
        private void EmitTraceOutput(string line)
        {
            EmitEvent(new DapEvent
            {
                Event = DapEventNames.Output,
                Body = new OutputEventBody
                {
                    Category = DapOutputCategory.Stdout,
                    Output = line + "\n",
                }
            });
        }

        // ── ICallStackTracker ─────────────────────────────────────────────

        /// <inheritdoc/>
        public int Depth => _callStack.Depth;

        /// <inheritdoc/>
        public void OnCall(uint callerPc, uint targetPc, uint returnPc) => _callStack.OnCall(callerPc, targetPc, returnPc);

        /// <inheritdoc/>
        public void OnReturn(uint toPc) => _callStack.OnReturn(toPc);

        /// <inheritdoc/>
        public void OnCallOnStack(uint callerPc, uint targetPc, uint returnPc, uint returnSlot) => _callStack.OnCallOnStack(callerPc, targetPc, returnPc, returnSlot);

        /// <inheritdoc/>
        public void OnReturnFromStack(uint toPc, uint stackPointer) => _callStack.OnReturnFromStack(toPc, stackPointer);

        /// <inheritdoc/>
        public void Clear() => _callStack.Clear();

        /// <inheritdoc/>
        public IReadOnlyList<uint> GetFrames() => _callStack.GetFrames();

        /// <inheritdoc/>
        public uint? GetStepOutTarget() => _callStack.GetStepOutTarget();

        // ── IWatchpointManager ────────────────────────────────────────────

        /// <inheritdoc/>
        public int AddPhysical(uint physicalAddress, MemoryAccessType accessType)
            => AddPhysical(physicalAddress, WatchpointSpace.Any, accessType);

        /// <inheritdoc/>
        public int AddPhysical(uint physicalAddress, int space, MemoryAccessType accessType)
        {
            int id = _nextWatchpointId++;
            _watchpoints[id] = new WatchpointEntry(physicalAddress, physicalAddress, accessType, isVirtual: false, space);
            RefreshBusWatch();
            return id;
        }

        /// <inheritdoc/>
        public int AddPhysicalRange(uint startAddress, uint endAddress, MemoryAccessType accessType)
            => AddPhysicalRange(startAddress, endAddress, WatchpointSpace.Any, accessType);

        /// <inheritdoc/>
        public int AddPhysicalRange(uint startAddress, uint endAddress, int space, MemoryAccessType accessType)
        {
            int id = _nextWatchpointId++;
            _watchpoints[id] = new WatchpointEntry(startAddress, endAddress, accessType, isVirtual: false, space);
            RefreshBusWatch();
            return id;
        }

        /// <inheritdoc/>
        public int AddVirtual(uint virtualAddress, MemoryAccessType accessType)
            => AddVirtual(virtualAddress, WatchpointSpace.Any, accessType);

        /// <inheritdoc/>
        public int AddVirtual(uint virtualAddress, int space, MemoryAccessType accessType)
        {
            int id = _nextWatchpointId++;
            _watchpoints[id] = new WatchpointEntry(virtualAddress, virtualAddress, accessType, isVirtual: true, space);
            RefreshLogicalWatch();
            return id;
        }

        /// <inheritdoc/>
        public int AddVirtualRange(uint startAddress, uint endAddress, MemoryAccessType accessType)
            => AddVirtualRange(startAddress, endAddress, WatchpointSpace.Any, accessType);

        /// <inheritdoc/>
        public int AddVirtualRange(uint startAddress, uint endAddress, int space, MemoryAccessType accessType)
        {
            int id = _nextWatchpointId++;
            _watchpoints[id] = new WatchpointEntry(startAddress, endAddress, accessType, isVirtual: true, space);
            RefreshLogicalWatch();
            return id;
        }

        /// <inheritdoc/>
        public void OnPhysicalMemoryAccessed(uint physicalAddress, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
        {
            MatchAndFire(physicalAddress, space, value, 8, isWrite, accessType, isVirtualHit: false);
        }

        /// <inheritdoc/>
        public void OnVirtualMemoryAccessed(uint virtualAddress, int space, byte value, bool isWrite, MemoryAccessType accessType)
        {
            MatchAndFire(virtualAddress, space, value, 8, isWrite, accessType, isVirtualHit: true);
        }

        // Common watchpoint matcher. Walks _watchpoints (no LINQ — hot-path
        // rule), gathers every entry that matches the access on (address ∈
        // [start,end], access-type bit overlap, space filter Any|exact, and
        // virtual/physical tier). If at least one matches we put the CPU
        // into PAUSED state and emit a stopped/data breakpoint event listing
        // every hit id. Multiple matches in the same access are reported
        // together so the IDE can attribute correctly when the user has
        // overlapping watchpoints.
        //
        // level: the program level the CPU is on when the caller knows it; NoLevelGiven asks the
        // machine, and only when a watchpoint is bound to a level. hasValue is false when the
        // access is reported before it happens (IVirtualAccessCheck), so there is no value to show.
        private const int NoLevelGiven = int.MinValue;

        private bool MatchAndFire(uint addr, int space, ulong value, int valueBits, bool isWrite, MemoryAccessType accessType, bool isVirtualHit, int level = NoLevelGiven, bool hasValue = true)
        {
            if (_machine == null) return false;
            // Skip debugger-initiated reads — those happen when the IDE itself
            // is inspecting memory (readMemory, disassemble) and must not
            // re-trigger watchpoints.
            if ((accessType & MemoryAccessType.Debug) != 0) return false;

            int chip = (accessType & MemoryAccessType.DMA) != 0 && _watchedBus != null ? _watchedBus.AccessingChip : 0;
            List<int>? hits = null;
            string conditionProblem = "";
            foreach (KeyValuePair<int, WatchpointEntry> kv in _watchpoints)
            {
                WatchpointEntry w = kv.Value;
                if (w.IsVirtual != isVirtualHit) continue;
                if (addr < w.StartAddress || addr > w.EndAddress) continue;
                if ((w.AccessType & accessType) == 0) continue;
                if (w.Space != WatchpointSpace.Any && w.Space != space) continue;
                if (w.Pil >= 0)
                {
                    if (level == NoLevelGiven)
                    {
                        level = _machine is IMachineDataBreakpoints levelSource ? levelSource.CurrentDebugLevel : -1;
                    }
                    if (level != w.Pil) continue;
                }
                if (w.Chip != chip && w.Chip != AnyoneOnTheBus) continue;
                if (w.OwnAccessOnly && !HasTheBus()) continue;
                if (w.ProgramKind >= 0 && !ProgramRunsNow(w.ProgramKind, w.Program)) continue;
                // Switched off: not counted, not asked. Otherwise the arrival is counted.
                if (!NoteDataBreakpointReached(kv.Key)) continue;
                // A break point with a condition or a hit count is asked; the others stop.
                if (_watchpointChecks.Count != 0 && _watchpointChecks.TryGetValue(kv.Key, out DapBreakpointCheck? check))
                {
                    // While the condition is worked out it can name the access itself.
                    _accessActive = true;
                    _accessAddress = addr;
                    _accessValue = value;
                    _accessHasValue = hasValue;
                    bool stop = check.ShouldStop(this, DebugCpu!.TotalInstructionsExecuted);
                    if (stop && check.LogMessage != null && check.LastProblem.Length == 0)
                    {
                        // A line instead of a stop, once per instruction.
                        if (!check.LastAnswerWasRepeated) EmitBreakpointLog(check.LogMessage);
                        stop = false;
                    }
                    _accessActive = false;
                    if (!stop) continue;
                    if (check.LastProblem.Length != 0) conditionProblem = check.LastProblem;
                }
                if (hits == null) hits = new List<int>();
                hits.Add(kv.Key);
            }
            if (hits == null) return false;

            // One stop is told once. A 16-bit access comes from the bus as two byte accesses, and a
            // watchpoint that covers both bytes (every watchpoint on a word machine does) would
            // otherwise send two stopped events for the one stop.
            if (DebugCpu!.StopMode == StopMode.PAUSED && DebugCpu.LastStopReason == "data breakpoint") return true;

            DebugCpu!.EnterStopMode(StopMode.PAUSED, "data breakpoint");
            // Also close the host's auto-tick so the next frame doesn't slip
            // an instruction through after the stop event.
            HoldMachine();
            TellStopped(new StoppedEventBody
            {
                Reason = DapStopReason.DataBreakpoint,
                ThreadId = _threadId,
                AllThreadsStopped = true,
                HitBreakpointIds = hits,
                // The access that hit, so a client can tell one write from the next (a guest loop that
                // writes the same address again stops there again, correctly).
                Description = "Watchpoint at 0x" + addr.ToString("X") + (isWrite ? ": write" : ": read") + (hasValue ? " 0x" + value.ToString(valueBits > 8 ? "X4" : "X2") : "")
                    + (chip > 0 ? " by " + _watchedBus!.ChipsOnBus[chip - 1] : ""),
                // Says so when the stop is there because a condition could not be worked out.
                Text = conditionProblem.Length != 0 ? conditionProblem : null,
            });
            return true;
        }

        /// <inheritdoc/>
        public bool CheckVirtualAccess(uint virtualAddress, int space, int level, bool isWrite)
        {
            if (_watchpoints.Count == 0) return false;
            return MatchAndFire(virtualAddress, space, 0, 0, isWrite, isWrite ? MemoryAccessType.Write : MemoryAccessType.Read, isVirtualHit: true, level, hasValue: false);
        }

        /// <inheritdoc/>
        public bool CheckVirtualAccess(uint virtualAddress, int space, int level, bool isWrite, ulong value, int valueBits)
        {
            if (_watchpoints.Count == 0) return false;
            return MatchAndFire(virtualAddress, space, value, valueBits, isWrite, isWrite ? MemoryAccessType.Write : MemoryAccessType.Read, isVirtualHit: true, level, hasValue: true);
        }

        /// <inheritdoc/>
        bool IWatchpointManager.Remove(int watchpointId)
        {
            bool removed = _watchpoints.Remove(watchpointId);
            // A break point on an I/O port has its number from the same counter.
            if (_ioBreakpoints.Remove(watchpointId)) removed = true;
            _watchpointChecks.Remove(watchpointId);
            _watchpointUses.Remove(watchpointId);
            _dataBreakpointsAsSent.Remove(watchpointId);
            RefreshBusWatch();
            RefreshLogicalWatch();
            return removed;
        }

        /// <inheritdoc/>
        void IWatchpointManager.Clear()
        {
            _watchpoints.Clear();
            _watchpointChecks.Clear();
            // The checks of the I/O break points are in the same list, so those go too.
            _ioBreakpoints.Clear();
            _watchpointUses.Clear();
            _dataBreakpointsAsSent.Clear();
            RefreshBusWatch();
            RefreshLogicalWatch();
        }

        /// <inheritdoc/>
        public bool WatchesTheBusItself => true;

        /// <summary>
        /// The bus the session is subscribed to for physical watchpoints, or null while it holds
        /// none.
        /// </summary>
        public ISystemBus? WatchedBus => _watchedBus;

        // Subscribes to the debugged CPU's bus while at least one physical watchpoint exists, and
        // unsubscribes when the last one goes. A bus with a subscriber reports every byte of every
        // access and closes the CPU's direct RAM window, so subscribing with nothing to watch slowed
        // every machine the app runs (see IWatchpointManager.WatchesTheBusItself). A primary session
        // watches the machine's bus, as MachineBase.AttachDebugger did; a secondary one its CPU's own.
        private void RefreshBusWatch()
        {
            // The same for the I/O side of the bus.
            RefreshIoWatch();
            ISystemBus? target = null;
            if (_machine != null && _debugCpu != null && HasWatchpoint(isVirtual: false))
            {
                target = _secondaryCpu ? _debugCpu.Bus : _machine.Bus;
            }
            if (ReferenceEquals(target, _watchedBus)) return;
            StopWatchingBusMemory();
            if (target == null) return;
            MemoryAccessedHandler handler = ((IWatchpointManager)this).OnPhysicalMemoryAccessed;
            target.MemoryAccessed += handler;
            _watchedBus = target;
            _busHandler = handler;
            // What the CPU's cache answers does not pass over the bus.
            _cacheWatchedCpu = _debugCpu;
            _cacheWatchedCpu!.WatchCachedAccesses(handler);
        }

        // Removes the bus subscriptions, for memory and for I/O, if there are any.
        private void StopWatchingBus()
        {
            StopWatchingBusMemory();
            StopWatchingIo();
        }

        // Removes the bus subscription for memory, if there is one.
        private void StopWatchingBusMemory()
        {
            if (_watchedBus != null && _busHandler != null)
            {
                _watchedBus.MemoryAccessed -= _busHandler;
            }
            _watchedBus = null;
            _busHandler = null;
            _cacheWatchedCpu?.WatchCachedAccesses(null);
            _cacheWatchedCpu = null;
        }

        // Has the debugged CPU report the program's data accesses while at least one logical watchpoint
        // exists, for the same reason as RefreshBusWatch. False when there is one and the CPU cannot report
        // them: the watchpoint would never stop, so HandleSetDataBreakpoints refuses it.
        private bool RefreshLogicalWatch()
        {
            if (_debugCpu == null) return true;
            if (HasWatchpoint(isVirtual: true)) return _debugCpu.WatchLogicalAccesses(OnLogicalDataAccess);
            _debugCpu.WatchLogicalAccesses(null);
            return true;
        }

        // Only data accesses come here, so the space is the data space ("dspace:" in a data id).
        private void OnLogicalDataAccess(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
            => OnVirtualMemoryAccessed(address, (int)Protocol.Enums.DapDataAddressSpace.DSpace, value, isWrite, accessType);

        // Whether the table holds a watchpoint of that kind: logical, or physical (on the bus). Runs only
        // when a watchpoint is added or removed, never per access.
        private bool HasWatchpoint(bool isVirtual)
        {
            foreach (KeyValuePair<int, WatchpointEntry> kv in _watchpoints)
            {
                if (kv.Value.IsVirtual == isVirtual) return true;
            }
            return false;
        }

        // ── IMemoryHookProvider ───────────────────────────────────────────

        /// <inheritdoc/>
        public bool HasHooks => false;

        /// <inheritdoc/>
        public MemoryHookInfo RunHook(uint programCounter) => MemoryHookInfo.NoHookFound;

        // ── IDisposable ───────────────────────────────────────────────────

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopTransports();
            Detach();
        }

        private readonly struct WatchpointEntry
        {
            public uint StartAddress { get; }
            public uint EndAddress { get; }
            public MemoryAccessType AccessType { get; }
            public bool IsVirtual { get; }
            public int Space { get; }

            /// <summary>The program level the break point is bound to, -1 for any level.</summary>
            public int Pil { get; }

            /// <summary>Which way of telling programs apart the break point is bound to, -1 for any program.</summary>
            public int ProgramKind { get; }

            /// <summary>The value of that kind.</summary>
            public ulong Program { get; }

            /// <summary>Whether an access of another processor on the same bus does not count.</summary>
            public bool OwnAccessOnly { get; }

            /// <summary>Whose accesses count: 0 the processor, the number of a chip, or <see cref="AnyoneOnTheBus"/>.</summary>
            public int Chip { get; }

            public WatchpointEntry(uint start, uint end, MemoryAccessType accessType, bool isVirtual, int space, int pil = -1, int programKind = -1, ulong program = 0, bool ownAccessOnly = false, int chip = 0)
            {
                Chip = chip;
                OwnAccessOnly = ownAccessOnly;
                ProgramKind = programKind;
                Program = program;
                Pil = pil;
                StartAddress = start;
                EndAddress = end;
                AccessType = accessType;
                IsVirtual = isVirtual;
                Space = space;
            }

            public WatchpointEntry BoundTo(in DataPlace place)
            {
                return new WatchpointEntry(StartAddress, EndAddress, AccessType, IsVirtual, Space, Pil, place.Kind, place.Program, place.NamesProcessor, place.Chip);
            }
        }
    }
}
