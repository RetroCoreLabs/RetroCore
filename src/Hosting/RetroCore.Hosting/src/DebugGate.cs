//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Requests the emulation loop to run or pause.
    /// </summary>
    /// <remarks>
    /// Wired by the engine so the DAP session's continue/pause requests reach the run loop
    /// without the gate holding a reference to the engine itself.
    /// </remarks>
    /// <param name="run">
    /// <c>true</c> to resume the CPU loop; <c>false</c> to park it for inspection.
    /// </param>
    public delegate void DebugRunStateRequested(bool run);

    /// <summary>
    /// Attaches a DAP debug session to the running machine only while debugging is actually in
    /// use, so the CPU hot loop pays nothing when no debugger is open.
    /// </summary>
    /// <remarks>
    /// <para><b>Why a gate</b></para>
    /// Attaching a <see cref="DapDebugSession"/> wires breakpoint checks, tracing, watchpoints,
    /// and call-stack tracking into the CPU. That cost is unwanted when the user is just playing
    /// a game. The gate keeps the session detached until either a debugger panel opens
    /// (<see cref="EnableForPanel"/>) or an external client is invited over TCP
    /// (<see cref="EnableTcp"/>), and detaches again once the last consumer goes away.
    ///
    /// <para><b>Reference counting</b></para>
    /// Multiple debugger panels can be open at once; each takes a reference. TCP exposure is a
    /// separate, independent reason to stay attached. The session is detached only when the panel
    /// count reaches zero and TCP is off.
    ///
    /// All methods are intended to be called from the UI thread; the DAP run/pause callbacks may
    /// fire from a transport thread and simply forward to the engine's thread-safe run flag.
    /// </remarks>
    public sealed class DebugGate
    {
        /// <summary>Forwarded to the engine to resume/park the CPU loop on DAP continue/pause.</summary>
        private readonly DebugRunStateRequested _runStateRequested;

        /// <summary>
        /// Externally-owned session shared with the CLI <c>dap.*</c> commands, or <c>null</c> when
        /// the gate creates and owns its own session.
        /// </summary>
        private readonly DapDebugSession? _externalSession;

        /// <summary>Lets the session's requests take turns with the running machine; null without one.</summary>
        private readonly Debugger.Dap.Server.Hosting.IDapMachineHost? _host;

        /// <summary>The live DAP session while attached, or <c>null</c> when fully detached.</summary>
        private DapDebugSession? _session;

        /// <summary><c>true</c> when the gate created the current session and must dispose it.</summary>
        private bool _ownsSession;

        /// <summary>The machine the session is currently attached to, or <c>null</c>.</summary>
        private MachineBase? _attachedMachine;

        /// <summary>
        /// <c>true</c> when THIS gate performed the session's <c>Attach</c> (and therefore must be the
        /// one to <c>Detach</c> it). A shared/injected session may already be attached by its owner
        /// (the CLI <c>dap.*</c> integration); the gate must not double-attach or steal the detach.
        /// </summary>
        private bool _gateAttached;

        /// <summary>The machine to attach when debugging turns on; tracks the engine's current machine.</summary>
        private MachineBase? _machine;

        /// <summary>Number of open debugger panels holding the session alive.</summary>
        private int _panelRefCount;

        /// <summary><c>true</c> while a TCP listener has been requested.</summary>
        private bool _tcpEnabled;

        /// <summary>
        /// Initializes a new <see cref="DebugGate"/>.
        /// </summary>
        /// <remarks>
        /// When <paramref name="externalSession"/> is supplied the gate attaches and detaches that
        /// shared session (the same one the CLI <c>dap.*</c> commands resolve) but never disposes
        /// it. With no external session the gate lazily creates and owns its own.
        /// </remarks>
        /// <param name="runStateRequested">
        /// Callback the gate invokes (via DAP continue/pause) to resume or park the CPU loop.
        /// </param>
        /// <param name="externalSession">
        /// A session owned elsewhere to share, or <c>null</c> to let the gate own one.
        /// </param>
        /// <param name="host">
        /// What runs the machine, or <c>null</c> when nothing runs it during a debugger's request.
        /// </param>
        public DebugGate(DebugRunStateRequested runStateRequested, DapDebugSession? externalSession = null, Debugger.Dap.Server.Hosting.IDapMachineHost? host = null)
        {
            _host = host;
            // The owner may attach a shared session itself, before any panel opens.
            if (externalSession != null && host != null) externalSession.MachineHost = host;
            _runStateRequested = runStateRequested;
            _externalSession = externalSession;
        }

        /// <summary>
        /// Gets a value indicating whether a DAP session is currently attached.
        /// </summary>
        /// <value>
        /// <c>true</c> when debugging is engaged; <c>false</c> when the CPU runs ungated.
        /// </value>
        public bool IsEnabled
        {
            get { return _session != null; }
        }

        /// <summary>
        /// Gets the live DAP session, or <c>null</c> when no debugger is engaged.
        /// </summary>
        /// <remarks>
        /// Debugger panels use this to read registers, memory, breakpoints, and the call stack
        /// in-process. It is non-null exactly when <see cref="IsEnabled"/> is <c>true</c>.
        /// </remarks>
        /// <value>
        /// The attached <see cref="DapDebugSession"/>, or <c>null</c>.
        /// </value>
        public DapDebugSession? Session
        {
            get { return _session; }
        }

        /// <summary>
        /// Gets the bound TCP port, or zero when TCP exposure is off.
        /// </summary>
        /// <value>
        /// The actual listening port once <see cref="EnableTcp"/> has bound one; otherwise zero.
        /// </value>
        public int TcpPort
        {
            get { return _session?.TcpPort ?? 0; }
        }

        /// <summary>
        /// Tells the gate which machine to debug.
        /// </summary>
        /// <remarks>
        /// Called by the engine whenever the attached machine changes. If debugging is currently
        /// engaged, the session is moved from the old machine to <paramref name="machine"/>.
        /// </remarks>
        /// <param name="machine">
        /// The machine now running, or <c>null</c> when none is attached.
        /// </param>
        public void SetMachine(MachineBase? machine)
        {
            _machine = machine;
            if (_session != null && !ReferenceEquals(_attachedMachine, machine))
            {
                // Re-home the session onto the new machine — but only detach what the gate attached.
                if (_attachedMachine != null && _gateAttached)
                {
                    _session.Detach();
                    _gateAttached = false;
                }

                _attachedMachine = null;
                EnsureAttachedToMachine();
            }
        }

        /// <summary>
        /// Registers an open debugger panel, engaging the session if it was idle.
        /// </summary>
        public void EnableForPanel()
        {
            _panelRefCount++;
            EnsureSession();
        }

        /// <summary>
        /// Unregisters a closed debugger panel, detaching the session if nothing else needs it.
        /// </summary>
        public void DisableForPanel()
        {
            if (_panelRefCount > 0)
            {
                _panelRefCount--;
            }

            MaybeDetach();
        }

        /// <summary>
        /// Exposes the in-process session to external DAP clients over TCP.
        /// </summary>
        /// <remarks>
        /// Lets an external IDE (for example VS Code) attach to the very same session the in-app
        /// panels use, so both see a single, consistent debug view.
        /// </remarks>
        /// <param name="port">
        /// TCP port to listen on. Defaults to the protocol's well-known port.
        /// </param>
        public void EnableTcp(int port = Debugger.Dap.Protocol.Constants.DapProtocolVersion.DefaultTcpPort)
        {
            _tcpEnabled = true;
            EnsureSession();
            _session?.StartTcp(port);
        }

        /// <summary>
        /// Stops the external TCP listener, detaching the session if no panel still needs it.
        /// </summary>
        public void DisableTcp()
        {
            _tcpEnabled = false;
            _session?.StopTransports();
            MaybeDetach();
        }

        /// <summary>
        /// Ensures a session exists and is attached to the current machine.
        /// </summary>
        private void EnsureSession()
        {
            if (_session == null)
            {
                // Reuse the shared session when one was injected; otherwise own a fresh one.
                _session = _externalSession ?? new DapDebugSession();
                _ownsSession = _externalSession == null;
                if (_host != null) _session.MachineHost = _host;
                _session.RunRequested += OnRunRequested;
                _session.PauseRequested += OnPauseRequested;
            }

            EnsureAttachedToMachine();
        }

        /// <summary>
        /// Attaches the session to <see cref="_machine"/> if a machine is present and not yet attached.
        /// </summary>
        private void EnsureAttachedToMachine()
        {
            if (_session == null || _machine == null)
            {
                return;
            }

            if (!ReferenceEquals(_attachedMachine, _machine))
            {
                // A shared/injected session may already be attached by its owner (CLI dap.*) — don't
                // double-attach (that throws). Only attach (and remember to detach) when it is free.
                if (!_session.IsAttached)
                {
                    _session.Attach(_machine);
                    _gateAttached = true;
                }

                _attachedMachine = _machine;
            }
        }

        /// <summary>
        /// Tears the session down once no panel and no TCP client need it.
        /// </summary>
        private void MaybeDetach()
        {
            if (_session == null)
            {
                return;
            }

            if (_panelRefCount > 0 || _tcpEnabled)
            {
                return;
            }

            _session.RunRequested -= OnRunRequested;
            _session.PauseRequested -= OnPauseRequested;

            // Only detach if the gate was the one that attached — a shared session that its owner
            // (CLI dap.*) attached must stay attached for them.
            if (_gateAttached)
            {
                _session.Detach();
                _gateAttached = false;
            }

            // Only dispose a session the gate created; a shared/injected one outlives the gate.
            if (_ownsSession)
            {
                _session.Dispose();
            }

            _session = null;
            _ownsSession = false;
            _attachedMachine = null;
        }

        /// <summary>
        /// Handles a DAP continue request by resuming the CPU loop.
        /// </summary>
        private void OnRunRequested()
        {
            _runStateRequested(true);
        }

        /// <summary>
        /// Handles a DAP pause request by parking the CPU loop.
        /// </summary>
        private void OnPauseRequested()
        {
            _runStateRequested(false);
        }
    }
}
