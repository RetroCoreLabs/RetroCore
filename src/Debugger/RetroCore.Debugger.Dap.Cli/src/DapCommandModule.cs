//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Cli
{
    /// <summary>
    /// Cli command module that wraps <see cref="DapDebugSession"/>. Constructed
    /// once by reflection discovery (<c>ReflectionDiscoverer</c> pulls
    /// <see cref="IMachineSession"/> out of the service container), holds a
    /// single DAP session whose attach/detach mirrors the host's machine
    /// session.
    ///
    /// <para>
    /// Commands: <c>dap.start [--port N]</c> (default port 4711),
    /// <c>dap.stop</c>, <c>dap.status</c>. The TCP listener persists across
    /// machine <c>machine.switch</c> / <c>machine.stop</c> events so editors
    /// keep their connection — only <c>dap.stop</c> explicitly tears down
    /// the listener.
    /// </para>
    /// </summary>
    [CommandModule(Name = "dap", Description = "DAP debug-adapter server control.")]
    public sealed class DapCommandModule : IDisposable
    {
        /// <summary>Default DAP TCP port (mirrors <c>DapSessionOptions.DefaultTcpPort</c>).</summary>
        public const int DefaultPort = 4711;

        private readonly IMachineSession _session;
        private readonly DapDebugSession _dap;
        private bool _disposed;

        /// <summary>Construct the module. Host's <see cref="IMachineSession"/> is injected via the service container.</summary>
        /// <param name="session">Machine session. DAP auto-attaches/detaches as the session's machine changes.</param>
        public DapCommandModule(IMachineSession session) : this(session, new DapDebugSession())
        {
        }

        /// <summary>
        /// Construct the module with a host-supplied <see cref="DapDebugSession"/>.
        /// The reflection discoverer prefers this ctor when the runner has
        /// registered a session in the service container — useful when
        /// another command module (e.g. <c>DebugCommandModule</c>) needs to
        /// share the same session so CPU state, breakpoints, and transports
        /// are unified. Without this, two independent DAP sessions would try
        /// to attach to the same machine and one attach would throw.
        /// </summary>
        /// <param name="session">Machine session. DAP auto-attaches/detaches as the session's machine changes.</param>
        /// <param name="dap">Runner-provided DAP session. Usually also registered as <c>IDapRequestSink</c>.</param>
        public DapCommandModule(IMachineSession session, DapDebugSession dap)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _dap = dap ?? throw new ArgumentNullException(nameof(dap));
            _session.OnAttached += HandleMachineAttached;
            _session.OnDetached += HandleMachineDetached;

            // If a machine is already attached at module-construction time (e.g.
            // when machine.start ran before DapCommandModule was registered),
            // wire it now.
            if (_session.IsAttached && _session.Current is MachineBase m && !_dap.IsAttached)
            {
                _dap.Attach(m);
            }
        }

        // A parameterless ctor used to live here "for reflection discovery
        // tests." It was removed: the reflection discoverer always prefers
        // the parameterless ctor when present, which meant every real host
        // got a fresh DapDebugSession that wasn't the one the host registered
        // in its service container — so DebugCommandModule and DapCommandModule
        // ended up driving different sessions, and machine.start attached
        // the wrong one. With it gone, the discoverer picks the widest
        // DI-injected ctor: (IMachineSession, DapDebugSession) when both
        // are in services, else (IMachineSession) with a fresh owned session.

        /// <summary>Direct access to the underlying DAP session. Intended for tests; production callers should use the commands.</summary>
        public DapDebugSession Session => _dap;

        /// <summary>Start the DAP TCP listener.</summary>
        /// <param name="port">TCP port. <c>0</c> lets the OS assign one — read <c>dap.status</c> afterwards to see which.</param>
        /// <param name="portWord">The port as a plain word, the way older set-up files write it (<c>DapStart 5566</c>). Wins over <paramref name="port"/> when given.</param>
        /// <param name="ctx">Context.</param>
        [Command("dap.start", Description = "Bind a TCP listener for DAP clients. The port may be given as a plain word: 'dap.start 5566'.", Aliases = new[] { "dapstart" })]
        public void Start(
            [Arg(Name = "port-number", Description = "TCP port as a plain word. 0 = OS-assigned.", Required = false)] string portWord,
            [Opt(Name = "port", Description = "TCP port. 0 = OS-assigned.", DefaultValue = DefaultPort)] int port,
            ICommandContext ctx)
        {
            // "DapStart 5566" of the older set-up files: the port as a plain word. Without this
            // the word was dropped and the usual port opened.
            if (!string.IsNullOrWhiteSpace(portWord))
            {
                if (!int.TryParse(portWord, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int wordPort)
                    || wordPort < 0 || wordPort > 65535)
                {
                    ctx.Output.WriteError("dap.start: the port is a number from 0 to 65535, not '" + portWord + "'");
                    return;
                }
                port = wordPort;
            }

            if (_dap.TcpPort > 0)
            {
                ctx.Output.WriteLine("DAP TCP listener already bound to port " +
                    _dap.TcpPort.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
                return;
            }

            try
            {
                _dap.StartTcp(port);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("dap.start failed: " + ex.Message);
                return;
            }

            ctx.Output.WriteLine("DAP TCP listener started on port " +
                _dap.TcpPort.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
        }

        /// <summary>Stop every DAP transport the session owns.</summary>
        /// <param name="ctx">Context.</param>
        [Command("dap.stop", Description = "Tear down every DAP transport.", Aliases = new[] { "dapstop" })]
        public void Stop(ICommandContext ctx)
        {
            if (_dap.TcpPort == 0)
            {
                ctx.Output.WriteLine("DAP listener is not running.");
                return;
            }

            int port = _dap.TcpPort;
            try
            {
                _dap.StopTransports();
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("dap.stop failed: " + ex.Message);
                return;
            }

            ctx.Output.WriteLine("DAP listener on port " +
                port.ToString(System.Globalization.CultureInfo.InvariantCulture) + " stopped.");
        }

        /// <summary>Report the DAP session's attach and listener state.</summary>
        /// <param name="ctx">Context.</param>
        [Command("dap.status", Description = "Show DAP attach state and listener port.")]
        public void Status(ICommandContext ctx)
        {
            TableModel table = new TableModel("Property", "Value");
            table.AddRow("attached", _dap.IsAttached ? "yes" : "no");
            string machineName = _dap.Machine == null
                ? "(none)"
                : _dap.Machine.GetType().Name;
            table.AddRow("machine", machineName);
            table.AddRow("listening", _dap.TcpPort > 0 ? "yes" : "no");
            table.AddRow("tcp-port",
                _dap.TcpPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
            ctx.Output.WriteTable(table);
        }

        /// <summary>Detach the DAP session from its current machine (if any) and release transports.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_session != null)
            {
                _session.OnAttached -= HandleMachineAttached;
                _session.OnDetached -= HandleMachineDetached;
            }
            try { _dap.Detach(); } catch { /* best-effort */ }
            _dap.Dispose();
        }

        private void HandleMachineAttached(object machine, MachineCatalogueEntry? entry)
        {
            if (_disposed) return;
            // The DAP session may already be attached to a prior machine
            // (machine.switch fires detach first, but be defensive).
            if (_dap.IsAttached) return;
            if (machine is MachineBase m) _dap.Attach(m);
        }

        private void HandleMachineDetached(object machine, MachineCatalogueEntry? entry)
        {
            if (_disposed) return;
            // Keep the TCP listener up — only tear down the machine attachment.
            // Per architecture doc: "terminated event, listener stays open".
            _dap.Detach();
        }
    }
}
