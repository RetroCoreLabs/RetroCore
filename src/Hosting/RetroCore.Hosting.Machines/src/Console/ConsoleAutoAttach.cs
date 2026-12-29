//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Terminal.Renderers;
using RetroCore.Machines.Base;
using RetroCore.Transports.Tcp;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Auto-attaches a console renderer (Vt100) to any machine that
    /// implements <see cref="IConsoleHost"/> but not <c>IGraphicsMachine</c>.
    /// The renderer's <see cref="IConsoleRenderer.Surface"/> becomes the
    /// host window's display surface, and host keystrokes are routed into
    /// <see cref="IMachineConsole.TryWriteByte"/>.
    /// </summary>
    /// <remarks>
    /// <para>For <b>dual-surface machines</b> (IGraphicsMachine + IConsoleHost
    /// — e.g. Sun-3, Sun-4m, Mac SE/30) auto-attach defaults to the native
    /// framebuffer. The user can flip to the console renderer at runtime
    /// via the <c>console.show</c> Cli command (which calls
    /// <see cref="ShowConsole"/>) or back to the framebuffer via
    /// <c>console.hide</c> (<see cref="HideConsole"/>).</para>
    /// </remarks>
    public sealed class ConsoleAutoAttach
    {
        // Drip-feed paste queue — drains up to 4 bytes per frame into the
        // console's RX FIFO, honouring TryWriteByte's back-pressure. Shared
        // PasteQueue mechanism (Machines.Base) — same drip-feed code path
        // the keyboard paste uses, configured with a different cadence.
        private const int PasteBytesPerFrame = 4;

        private Vt100Renderer? _renderer;
        private IMachineConsole? _console;
        private object? _currentMachine;
        private string? _armedPortName;
        private bool _armed;
        private readonly RetroCore.Machines.Base.PasteQueue _pasteQueue =
            new RetroCore.Machines.Base.PasteQueue(framesBetweenBatches: 0, charsPerBatch: PasteBytesPerFrame);

        // Builds the transport a machine setting names for one of its ports (tty0=tcp-server:2323):
        // handed to the machine's character-device manager on attach, which lives below the
        // transport packages and cannot build one itself. Stateless.
        private readonly ConsoleTransportRegistry _transportFactory = new ConsoleTransportRegistry();

        /// <summary>Current renderer's framebuffer surface — null when nothing is auto-attached.</summary>
        public IDisplayChip? CurrentSurface => _renderer?.Surface;

        /// <summary>Told that <see cref="ShowConsole"/> put the text screen on a port.</summary>
        public delegate void ConsoleShown();

        /// <summary>Raised when the text screen is asked for, also when it was on that port already.</summary>
        public event ConsoleShown? OnConsoleShown;

        /// <summary>Finds a console port of the attached machine, the one that remembers its output when there is one.</summary>
        /// <param name="portName">The port's name, or null or empty for the machine's first console.</param>
        /// <returns>The port, or null when there is no machine or no such port.</returns>
        public IMachineConsole? FindPort(string? portName)
        {
            return _currentMachine is IConsoleHost host ? ResolvePort(host, portName) : null;
        }

        /// <summary>Current console port — null when nothing is auto-attached.</summary>
        public IMachineConsole? CurrentConsole => _console;

        /// <summary>
        /// Gets or sets a value indicating whether this host shows a machine's drawn operator panel
        /// as its main display when the machine says the panel is its main display
        /// (<see cref="RetroCore.Abstractions.Machines.OperatorPanel.OperatorPanels.IsMainDisplay"/>,
        /// the S/360 and S/370).
        /// </summary>
        /// <remarks>
        /// <para>False (the default) for a text host such as retrocore-cli, which cannot draw a panel:
        /// the primary console stays its main display, as for any console-only machine.</para>
        /// <para>True for the window app: such a machine then gets no console renderer at attach,
        /// the same as a machine with a screen of its own, so <see cref="CurrentConsole"/> stays
        /// null and every console port (the 3215 at 009 too) gets its own terminal tab from
        /// <see cref="ConsoleTerminals"/>. A <c>console.show</c> given before the machine starts
        /// still puts the console in the main display.</para>
        /// </remarks>
        public bool PanelTakesMainDisplay { get; set; }

        /// <summary>
        /// The current machine's character-device manager (serial ports + the tape's
        /// tape-byte stream + the host transports bridged to them), or null when no
        /// machine is attached. Backs <c>console.attach</c> / <c>console.detach</c> /
        /// <c>console.transports</c>.
        /// </summary>
        public RetroCore.Machines.Base.Console.CharacterDeviceManager? CharacterDevices
            => (_currentMachine as MachineBase)?.CharacterDevices;

        // The machine's shared serial server (design serial-port-shared-server-design.md): one
        // telnet port and/or one SSH port for every serial port set to "shared". Both run the same
        // menu and share one list of who holds which port.
        private TelnetPortSelectorServer? _mux;
        private SshPortSelectorServer? _sshMux;
        private SharedPortTable _muxTable = new SharedPortTable();

        /// <summary>The file name of a machine's SSH host key, in the machine's own folder beside its startup script.</summary>
        public const string SshHostKeyFileName = "ssh-host-key.pem";

        /// <summary>True while a side of the shared serial server (telnet or ssh) is listening.</summary>
        public bool MuxRunning => _mux != null || _sshMux != null;

        /// <summary>The telnet side's port, or 0 when not running.</summary>
        public int MuxPort => _mux?.Port ?? 0;

        /// <summary>The attached machine's class, or null; its startup script is where <c>console.mux.save</c> writes.</summary>
        public System.Type? MachineType => _currentMachine?.GetType();

        /// <summary>
        /// Gets the shared serial server's settings: who may connect, the menu key, the menu's top
        /// line and the SSH login. Kept for the life of the host, so the lines of a machine's startup
        /// script that set them (<c>console.mux.key</c>, <c>console.mux.banner</c>,
        /// <c>console.mux.ssh.user</c>, <c>console.mux PORT telnet all</c>, ...) hold for every server
        /// started after them.
        /// </summary>
        public SharedSerialServerOptions MuxOptions { get; } = new SharedSerialServerOptions();

        /// <summary>
        /// Gets the running telnet side of the shared serial server, or null; its
        /// <see cref="TelnetPortSelectorServer.SnapshotPorts"/> says which shared ports are taken
        /// and from which address.
        /// </summary>
        public TelnetPortSelectorServer? TelnetMux => _mux;

        /// <summary>Gets the running SSH side of the shared serial server, or null.</summary>
        public SshPortSelectorServer? SshMux => _sshMux;

        /// <summary>
        /// Start the telnet side of the machine's shared serial server (replacing a running telnet
        /// side): a client sees the machine's serial ports set to <c>shared</c>, free or busy, and
        /// picks one. Runs with <see cref="MuxOptions"/>.
        /// </summary>
        /// <param name="port">TCP port to listen on (0 = pick an ephemeral port).</param>
        /// <returns><c>"started:&lt;port&gt;"</c> on success, <c>"no-machine"</c> when none is attached, or <c>"bind-failed"</c>.</returns>
        /// <remarks>When it returns <c>"bind-failed"</c>, <see cref="LastMuxProblem"/> says why.</remarks>
        public string StartMux(int port)
        {
            RetroCore.Machines.Base.Console.CharacterDeviceManager? manager = CharacterDevices;
            if (manager == null) return "no-machine";
            if (_mux != null) { _mux.Stop(); _mux = null; }
            if (_sshMux == null) _muxTable = new SharedPortTable();
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(manager, port, MuxOptions, _muxTable);
            if (!server.Start())
            {
                LastMuxProblem = server.StartProblem;
                return "bind-failed";
            }
            LastMuxProblem = string.Empty;
            _mux = server;
            return "started:" + server.Port;
        }

        /// <summary>
        /// Gets why the last <see cref="StartMux"/> did not start the telnet side (a listen setting
        /// it could not read, or a port it could not bind), in plain words; empty after a start.
        /// </summary>
        public string LastMuxProblem { get; private set; } = string.Empty;

        /// <summary>
        /// Start the SSH side of the machine's shared serial server (replacing a running SSH side):
        /// the same list and menu as the telnet side, behind the login set in <see cref="MuxOptions"/>.
        /// The host key is kept in <see cref="SshHostKeyFileName"/> in the machine's own folder
        /// unless <see cref="SharedSerialServerOptions.SshHostKeyFile"/> names another file.
        /// </summary>
        /// <param name="port">TCP port to listen on for SSH (0 = pick a free port).</param>
        /// <param name="problem">Why it did not start, in plain words, when it did not.</param>
        /// <returns><c>"started:&lt;port&gt;"</c> on success, <c>"no-machine"</c> when none is attached, or <c>"failed"</c> with <paramref name="problem"/> set.</returns>
        public string StartSshMux(int port, out string? problem)
        {
            problem = null;
            RetroCore.Machines.Base.Console.CharacterDeviceManager? manager = CharacterDevices;
            if (manager == null || _currentMachine == null) return "no-machine";
            if (_sshMux != null) { _sshMux.Stop(); _sshMux = null; }
            if (_mux == null) _muxTable = new SharedPortTable();
            if (string.IsNullOrWhiteSpace(MuxOptions.SshHostKeyFile))
            {
                MuxOptions.SshHostKeyFile = System.IO.Path.Combine(
                    RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(_currentMachine.GetType()), SshHostKeyFileName);
            }
            SshPortSelectorServer server = new SshPortSelectorServer(manager, port, MuxOptions, _muxTable);
            if (!server.Start(out problem)) return "failed";
            _sshMux = server;
            return "started:" + server.Port;
        }

        /// <summary>Stop both sides of the shared serial server (telnet + ssh), freeing every port they bridged. Idempotent.</summary>
        /// <returns><c>true</c> when a running side was stopped.</returns>
        public bool StopMux()
        {
            bool any = false;
            if (_mux != null) { _mux.Stop(); _mux = null; any = true; }
            if (_sshMux != null) { _sshMux.Stop(); _sshMux = null; any = true; }
            return any;
        }

        /// <summary>True when a console surface is currently bound; the retrocore-cli render loop checks this to know whether to paint the renderer over the framebuffer.</summary>
        public bool HasConsole => _renderer != null;

        #region Scrollback

        /// <summary>Number of scrolled-off lines currently retained; 0 when no console is bound.</summary>
        public int ScrollbackAvailable => _renderer != null ? _renderer.Display.ScrollbackAvailable : 0;

        /// <summary>Current scrollback view offset in lines. 0 = live view (or no console bound).</summary>
        public int ScrollbackOffset => _renderer != null ? _renderer.Display.ScrollbackOffset : 0;

        /// <summary>
        /// Scroll the console view back into history by <paramref name="lines"/>.
        /// No-op when no console is bound.
        /// </summary>
        /// <param name="lines">Lines to move back.</param>
        public void ScrollUp(int lines)
        {
            if (_renderer != null) _renderer.Display.ScrollUp(lines);
        }

        /// <summary>
        /// Scroll the console view forward towards live by <paramref name="lines"/>.
        /// No-op when no console is bound.
        /// </summary>
        /// <param name="lines">Lines to move forward.</param>
        public void ScrollDown(int lines)
        {
            if (_renderer != null) _renderer.Display.ScrollDown(lines);
        }

        /// <summary>Scroll the console view back one page. No-op when no console is bound.</summary>
        public void ScrollPageUp()
        {
            if (_renderer != null) _renderer.Display.ScrollPageUp();
        }

        /// <summary>Scroll the console view forward one page. No-op when no console is bound.</summary>
        public void ScrollPageDown()
        {
            if (_renderer != null) _renderer.Display.ScrollPageDown();
        }

        /// <summary>Pin the console view back to live. No-op when no console is bound.</summary>
        public void ScrollToLive()
        {
            if (_renderer != null) _renderer.Display.ScrollToLive();
        }

        #endregion Scrollback

        /// <summary>Hook into a machine attach event. Console-only IConsoleHost machines get the renderer immediately; dual-surface (IGraphicsMachine + IConsoleHost) machines defer to <see cref="ShowConsole"/>.</summary>
        /// <param name="machine">Machine that just attached.</param>
        public void OnMachineAttached(object machine)
        {
            _currentMachine = machine;
            _currentMachineLabel = BuildMachineLabel(machine);

            // Let the machine's own port settings (a PC/AT "tty0=tcp-server:2323") make their
            // connections: set now, a connection the machine was already set to is made at once.
            if (machine is MachineBase withDevices)
            {
                RetroCore.Machines.Base.Console.CharacterDeviceManager devices = withDevices.CharacterDevices;
                // Built for this machine, so a "modem" console gets the machine's phone book.
                devices.TransportBuilder = spec => _transportFactory.Build(spec, devices);
            }

            if (machine is not IConsoleHost host) return;

            // Armed preference from a pre-attach `console.show` wins:
            // attach to the requested port (or PrimaryConsole) even when
            // the machine is also an IGraphicsMachine. Consume the arm so
            // a subsequent `machine.stop` + `machine.start` falls back to
            // the default policy.
            if (_armed)
            {
                IMachineConsole? armed = ResolvePort(host, _armedPortName);
                _armed = false;
                _armedPortName = null;
                if (armed != null)
                {
                    AttachRenderer(armed);
                    return;
                }
            }

            // Default policy: console-only machines auto-attach (so the
            // user sees output from frame 1); dual-surface machines stay
            // on their native framebuffer until `console.show`.
            if (machine is IGraphicsMachine) return;

            // A machine whose drawn operator panel is its main display, in a host that draws it:
            // the panel takes the main display and the consoles get terminal tabs instead.
            if (PanelTakesMainDisplay && RetroCore.Abstractions.Machines.OperatorPanel.OperatorPanels.IsMainDisplay(machine)) return;

            // ResolvePort(null) yields MachineBase's history-buffered primary port
            // when there is one — never attach to the raw port, it retains nothing.
            IMachineConsole? primary = ResolvePort(host, null);
            if (primary != null) AttachRenderer(primary);
        }

        /// <summary>
        /// Hook into the matching detach event — releases the renderer, tears down any
        /// host transports bridged to the outgoing machine's character devices, and
        /// clears state.
        /// </summary>
        /// <returns>The number of console transports that were detached.</returns>
        public int OnMachineDetached()
        {
            DetachRenderer();
            StopMux();   // the outgoing machine's ports are gone — tear down the shared serial server too
            // Its settings were the outgoing machine's (its startup script set them, and the SSH host
            // key file is in its folder): the next machine starts from the defaults.
            MuxOptions.ResetToDefaults();
            // Tear down any host transports (TCP listeners, modem, etc.) bridged to the
            // outgoing machine's character devices, so a fresh machine start doesn't leak
            // stale sockets. The manager lives on the machine, so do this before clearing it.
            int detached = (_currentMachine as MachineBase)?.CharacterDevices.Detach(null) ?? 0;
            // And no new connection may be made for a machine that is gone.
            if (_currentMachine is MachineBase leaving)
            {
                leaving.CharacterDevices.TransportBuilder = null;
            }
            _pasteQueue.Clear();
            _currentMachine = null;
            return detached;
        }

        /// <summary>
        /// Force the console renderer to attach to the current machine even
        /// when it is also an <c>IGraphicsMachine</c>. Called by
        /// <c>console.show</c>; idempotent.
        /// </summary>
        /// <param name="portName">Specific console port to show, or <c>null</c> for the primary.</param>
        /// <returns>The console name that was shown, or <c>null</c> when no eligible machine / port is attached.</returns>
        public string? ShowConsole(string? portName)
        {
            // No machine attached yet — arm the preference so the next
            // `machine.start` attaches the console renderer from frame 1.
            // Returns a synthetic "armed:<portname>" tag so the Cli can
            // confirm to the user that the preference was recorded.
            if (_currentMachine == null)
            {
                _armed = true;
                _armedPortName = string.IsNullOrWhiteSpace(portName) ? null : portName;
                return "armed:" + (_armedPortName ?? "primary");
            }

            if (_currentMachine is not IConsoleHost host) return null;

            IMachineConsole? target = ResolvePort(host, portName);
            if (target == null) return null;

            OnConsoleShown?.Invoke();

            // Already showing this exact port — no-op.
            if (_console != null && object.ReferenceEquals(_console, target)) return target.Name;

            DetachRenderer();
            AttachRenderer(target);
            return target.Name;
        }

        /// <summary>
        /// The name of the attached machine's primary console: the port the machine names itself
        /// (<c>IConsoleHost.PrimaryConsole</c>, or the framework's buffered primary), never a list kept in
        /// the host.
        /// </summary>
        /// <returns>
        /// The port name, or null when no machine is attached or it names no console.
        /// </returns>
        public string? PrimaryPortName()
        {
            if (_currentMachine is not IConsoleHost host) return null;
            return ResolvePort(host, null)?.Name;
        }

        /// <summary>Tear down the console renderer so the host falls back to the machine's native display (framebuffer for IGraphicsMachine, blank for console-only).</summary>
        public void HideConsole()
        {
            DetachRenderer();
        }

        /// <summary>
        /// Enqueue text for drip-feed into the active console. Normalises
        /// CRLF / lone LF to CR (matches BDOS / Forth / Sun PROM line-end
        /// expectations) and queues each byte. The host's per-frame
        /// <see cref="TickPaste"/> drains a small batch each tick so the
        /// chip's RX FIFO never overflows.
        /// </summary>
        /// <param name="text">Text to paste. Non-printable / 8-bit chars above 0x7F are filtered out — most retro guests are 7-bit ASCII.</param>
        /// <returns>Number of bytes queued.</returns>
        public int EnqueuePaste(string text)
        {
            if (string.IsNullOrEmpty(text) || _console == null) return 0;
            // CRLF / lone LF → single CR. Most retro line terminators are CR-only;
            // sending LF after CR doubles up. Filter to printable ASCII + the
            // four control bytes (TAB / BS / ESC / CR) that retro guests expect.
            System.Text.StringBuilder norm = new System.Text.StringBuilder(text.Length);
            int queued = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r')
                {
                    norm.Append('\r');
                    queued++;
                    if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                }
                else if (ch == '\n')
                {
                    norm.Append('\r');
                    queued++;
                }
                else if (ch < 0x80 && (ch >= 0x20 || ch == 0x09 || ch == 0x08 || ch == 0x1B))
                {
                    norm.Append(ch);
                    queued++;
                }
            }
            _pasteQueue.Enqueue(norm.ToString());
            return queued;
        }

        /// <summary>Drain up to <see cref="PasteBytesPerFrame"/> queued bytes into the console's RX FIFO. Called from the SDL host's per-frame tick. Bytes the FIFO rejects (back-pressure) stay queued for the next tick.</summary>
        public void TickPaste()
        {
            if (_console == null) return;
            _pasteQueue.Tick(_console);
        }

        /// <summary>Number of bytes still waiting in the drip-feed queue. Diagnostic; surfaced by <c>console.stats</c>.</summary>
        public int PendingPasteBytes => _pasteQueue.PendingCount;

        /// <summary>Clear any pending paste bytes. Called automatically on machine detach.</summary>
        public void ClearPaste() => _pasteQueue.Clear();

        /// <summary>List all consoles the current machine exposes, in catalogue order. Empty when no IConsoleHost machine is attached.</summary>
        public IReadOnlyList<IMachineConsole> ListConsoles()
        {
            if (_currentMachine is not IConsoleHost host) return System.Array.Empty<IMachineConsole>();
            return PortsOf(host);
        }

        /// <summary>
        /// The port list to attach to: MachineBase's history-buffered view when
        /// available, else the machine's own raw list.
        /// </summary>
        /// <remarks>
        /// MachineBase.WireConsoleActivity wraps every raw port in a TX-history ring
        /// and publishes the result as <c>ConsolePorts</c>. Attaching to the RAW port
        /// instead would silently bypass that ring, so a late `console.show` would
        /// open on a blank screen. The fallback covers an IConsoleHost that does not
        /// derive from MachineBase, and the window before InitializeActivity runs.
        /// </remarks>
        /// <param name="host">The attached console host.</param>
        /// <returns>The ports to expose to the user.</returns>
        private IReadOnlyList<IMachineConsole> PortsOf(IConsoleHost host)
        {
            if (_currentMachine is MachineBase mb && mb.ConsolePorts.Count > 0) return mb.ConsolePorts;
            return host.Consoles;
        }

        /// <summary>
        /// Resolve a port by name, or the primary port when no name is given.
        /// </summary>
        /// <param name="host">The attached console host.</param>
        /// <param name="portName">Port name, or null/empty for the primary console.</param>
        /// <returns>The matching port, or null when the name doesn't resolve.</returns>
        private IMachineConsole? ResolvePort(IConsoleHost host, string? portName)
        {
            IReadOnlyList<IMachineConsole> consoles = PortsOf(host);

            if (string.IsNullOrEmpty(portName))
            {
                // Prefer the framework's buffered primary; fall back to the machine's.
                if (_currentMachine is MachineBase mb && mb.PrimaryConsolePort != null) return mb.PrimaryConsolePort;
                return host.PrimaryConsole;
            }

            for (int i = 0; i < consoles.Count; i++)
            {
                if (string.Equals(consoles[i].Name, portName, System.StringComparison.OrdinalIgnoreCase))
                    return consoles[i];
            }
            return null;
        }

        private void AttachRenderer(IMachineConsole port)
        {
            _renderer = new Vt100Renderer(80, 24);
            _console = port;
            _renderer.Attach(port);

            // Name the machine on the console the moment it is stood up, so a console-only
            // machine that has not printed anything yet still shows SOMETHING.
            //
            // For "machine cpm 2.2 doesnt show anything in the display. its black" (2026-09-04).
            // Nothing was broken: CP/M 2.2 here is a harness with no CCP, so with no .COM loaded
            // it prints nothing and the console surface was correctly, entirely empty. Measured
            // through the real host: a frame IS published, 215040 px, 0 lit. Correct, but a blank
            // window reads as a crash.
            //
            // Written into the RENDERER's terminal, never through the machine's console port.
            // Emitting it as machine output was tried first and was wrong: it injected bytes into
            // the guest's own output stream, which broke PrimaryConsole_EmitsEveryByteEmitted and
            // would equally have corrupted any transport or script capturing a diagnostic run.
            // The host may annotate its own window; it may not put words in the machine's mouth.
            WriteHostLine(_currentMachineLabel);
        }

        /// <summary>
        /// Write a host-generated line into the console terminal without touching the machine's
        /// output stream.
        /// </summary>
        /// <param name="text">
        /// The line to show; ignored when empty.
        /// </param>
        private void WriteHostLine(string? text)
        {
            if (_renderer != null) WriteHostLine(_renderer.Display, text);
        }

        /// <summary>
        /// Write a host-generated line into one terminal without touching the machine's output stream.
        /// </summary>
        /// <param name="display">The terminal to write into.</param>
        /// <param name="text">The line to show; ignored when empty.</param>
        internal static void WriteHostLine(RetroCore.Chips.Terminal.TerminalDisplay display, string? text)
        {
            if (string.IsNullOrEmpty(text)) return;

            byte[] bytes = ToTerminalBytes(text!);
            for (int i = 0; i < bytes.Length; i++)
            {
                display.WriteByte(bytes[i]);
            }

            display.WriteByte(13);
            display.WriteByte(10);
        }

        /// <summary>
        /// The bytes the console terminal is given for a line of host text.
        /// </summary>
        /// <param name="text">
        /// The text to show.
        /// </param>
        /// <returns>
        /// One byte per character: the character itself when it is ASCII, otherwise <c>?</c>.
        /// </returns>
        /// <remarks>
        /// The terminal takes one byte per character, so a character above 0x7F cannot reach it
        /// as itself. Cutting one down to its low byte gave a wrong character: the dash U+2014 in a
        /// machine label became 0x14 and showed as a stray letter. The notice screen uses the same
        /// rule.
        /// </remarks>
        public static byte[] ToTerminalBytes(string text)
        {
            byte[] bytes = new byte[text.Length];
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bytes[i] = c < 0x80 ? (byte)c : (byte)'?';
            }
            return bytes;
        }

        /// <summary>Label shown when a console-only machine is stood up; set by the attach hook.</summary>
        private string? _currentMachineLabel;

        /// <summary>
        /// Build the one-line "this is what you are looking at" label from the machine's own
        /// <c>[Machine]</c> metadata.
        /// </summary>
        /// <param name="machine">
        /// The machine being attached.
        /// </param>
        /// <returns>
        /// The label, or <see langword="null"/> when the machine carries no usable metadata.
        /// </returns>
        internal static string? BuildMachineLabel(object machine)
        {
            if (machine is not RetroCore.Machines.Base.MachineBase machineBase)
            {
                return null;
            }

            RetroCore.Abstractions.Machines.MachineAttribute? meta =
                machineBase.GetDescription();
            if (meta == null)
            {
                return null;
            }

            string name = !string.IsNullOrEmpty(meta.DisplayName) ? meta.DisplayName : meta.Id;
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            // The description says what the machine is for, which is exactly what a user staring
            // at an empty console needs — for CP/M 2.2 it names the .COM-harness purpose, which
            // is why there is nothing on screen yet. An ASCII dash: the terminal shows ASCII only.
            return string.IsNullOrEmpty(meta.Description)
                ? "[" + name + "]"
                : "[" + name + " - " + meta.Description + "]";
        }

        private void DetachRenderer()
        {
            if (_renderer != null)
            {
                _renderer.Detach();
                _renderer = null;
            }
            _console = null;
        }
    }
}
