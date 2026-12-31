//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Hosting.Machines.Display;
using RetroCore.Hosting.Machines.Engine;
using RetroCore.Hosting.Machines.Mcp;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Commands.Mcp;
using RetroCore.Abstractions.Input;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting;
using RetroCore.Hosting.VirtualKeyboard;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Hosting
{
    /// <summary>
    /// Owns the emulation engine and the CLI command stack, wiring them together for the shell.
    /// </summary>
    /// <remarks>
    /// This is the single composition root the UI talks to. It boots the same
    /// <see cref="CliIntegrationBootstrap"/> the SDL2 host uses — so every existing command works
    /// unchanged — and bridges it to the background <see cref="EmulationEngine"/>:
    ///  - the engine attaches/detaches automatically as the session attaches/detaches a machine.
    ///  - <c>machine.run</c> / <c>machine.pause</c> drive the engine through <see cref="EngineRunControl"/>.
    ///  - one DAP session is shared between the CLI <c>dap.*</c> commands and the gated debugger.
    ///  - the Avalonia display surface satisfies the <c>display.*</c> commands.
    ///
    /// The engine thread starts immediately and idles until a machine is attached.
    /// </remarks>
    public sealed class RetroCoreHost
    {
        /// <summary>The background emulation engine running the attached machine.</summary>
        private readonly EmulationEngine _engine;

        /// <summary>Output sink turning command output into UI lines.</summary>
        private readonly RetroCoreOutputSink _sink;

        /// <summary>Avalonia host graphics surface for the <c>display.*</c> commands.</summary>
        private readonly AvaloniaDisplaySurface _surface;

        /// <summary>The one DAP session shared by the CLI and the gated debugger.</summary>
        private readonly DapDebugSession _dapSession;

        /// <summary>Host text-input mode, toggled by the <c>input.mode</c> command, read by the display control.</summary>
        private readonly InputModeState _inputMode;

        /// <summary>Sends on-screen virtual keyboard presses to the machine input queue.</summary>
        private readonly VirtualKeyboardController _virtualKeyboard;

        /// <summary>Synchronous clipboard cache backing the <c>kb.paste</c> command.</summary>
        private readonly CachedClipboardSource _clipboard = new CachedClipboardSource();

        /// <summary>
        /// Machine-console surface: auto-attaches a VT100 renderer to any attached machine that
        /// exposes console ports but no framebuffer, and backs the <c>console.*</c> commands.
        /// </summary>
        /// <remarks>
        /// This lived inside the SDL2 demo app until it moved to <c>Cli.Hosts</c>, which is why the
        /// Avalonia UI had no <c>console.*</c> commands at all and showed nothing for serial-only
        /// machines (ACCP, CP/M, ND-100) — there was no framebuffer to blit and no fallback.
        /// <para>This app draws operator panels, so a machine whose drawn panel is its main
        /// display (the S/360 and S/370) gets the panel in the Display tab and its consoles in
        /// terminal tabs (<see cref="ConsoleAutoAttach.PanelTakesMainDisplay"/>).</para>
        /// </remarks>
        private readonly ConsoleAutoAttach _consoleAttach = new ConsoleAutoAttach { PanelTakesMainDisplay = true };

        /// <summary>
        /// One VT100 terminal per serial port of the attached machine, shown as the
        /// "Terminal 1", "Terminal 2" ... tabs beside the display.
        /// </summary>
        private readonly ConsoleTerminals _terminals = new ConsoleTerminals();

        /// <summary>Transport registry backing <c>console.attach</c> / <c>console.detach</c>.</summary>
        private readonly ConsoleTransportRegistry _consoleTransports = new ConsoleTransportRegistry();

        /// <summary>
        /// Owner of the per-CPU DAP sessions, backing <c>dap.cpu.*</c> and <c>cpu.list</c> /
        /// <c>cpu.info</c> / <c>cpu.switch</c> for multi-CPU machines (the C128's Z80, an attached
        /// 1571 drive's 6502).
        /// </summary>
        /// <remarks>
        /// Without this in <c>ExtraServices</c> the whole <c>dapcpu</c> module cannot be built, so
        /// those six commands were silently absent from this host.
        /// </remarks>
        private readonly MultiCpuDapCoordinator _dapCpuCoordinator = new MultiCpuDapCoordinator();

        /// <summary>Default TCP port <c>mcp.start</c> binds when given no port argument.</summary>
        private const int DefaultMcpPort = 46000;

        /// <summary>
        /// Suppresses background services that reach outside the process — currently the MCP TCP
        /// listener — for hosts constructed by a test run.
        /// </summary>
        /// <remarks>
        /// A test that builds a <see cref="RetroCoreHost"/> must not bind a real port: it would
        /// depend on the developer's saved preferences, fight a second test process for the port,
        /// and leave a listener behind. Set once by the headless test application before any host
        /// is constructed.
        /// </remarks>
        public static bool SuppressBackgroundServices { get; set; }

        /// <summary>How many emitted output lines to retain for MCP's <c>cli_output</c>.</summary>
        private const int OutputScrollbackLimit = 500;

        /// <summary>Which of a multi-display machine's screens is currently shown; backs <c>display.list/next/show</c>.</summary>
        private readonly DisplaySelectionState _displaySelection = new DisplaySelectionState();

        /// <summary>Gets which screen the <c>display.*</c> commands work on.</summary>
        public DisplaySelectionState DisplaySelection => _displaySelection;

        /// <summary>Avalonia implementation of the host-control services behind <c>host.*</c>.</summary>
        private readonly AvaloniaHostControl _hostControl;

        /// <summary>Rolling capture of emitted output lines so MCP's <c>cli_output</c> can read recent scrollback.</summary>
        private readonly List<string> _outputScrollback = new List<string>(512);

        /// <summary>Lines emitted so far (never trimmed), for <see cref="LastLineSince"/>.</summary>
        private long _outputLineCount;

        /// <summary>MCP server control, backing <c>mcp.start</c> / <c>mcp.stop</c> / <c>mcp.status</c>.</summary>
        private readonly McpServerControl _mcpControl;

        /// <summary>The MCP server itself (its tools are the CLI's commands); listening or not.</summary>
        private readonly McpServer _mcpServer;

        /// <summary>
        /// The virtual game pads behind the <c>controller.virtual.*</c> commands. They write into
        /// the engine's pad inbox (<see cref="EmulationEngine.Gamepads"/>), the one the SDL3 pad
        /// thread writes, so a virtual pad reaches the machine like a real one.
        /// </summary>
        private readonly RetroCore.Abstractions.Controllers.VirtualGamepads _virtualPads;

        /// <summary>
        /// Whether sound goes through PortAudio (<c>RETROCORE_SOUND=portaudio</c>) and not SDL3. Here
        /// until both have been compared on Windows, Linux and macOS.
        /// </summary>
        private static readonly bool s_usePortAudio = Environment.GetEnvironmentVariable("RETROCORE_SOUND") == "portaudio";

        /// <summary>
        /// The sound output. Started lazily the first time an audio-capable machine
        /// attaches, then left running across machine switches (the pump emits silence when the
        /// current machine has no sound).
        /// </summary>
        private readonly IAudioOutput _audio =
            s_usePortAudio ? new Audio.PortAudioOutput() : new RetroCore.UI.Sdl2.Sdl2AudioOutput();

        /// <summary>The wired-up command stack (catalogue, session, dispatcher, context).</summary>
        private readonly CliBootstrapResult _boot;

        /// <summary>The shared machine-thread host (the same as retrocore-cli's).</summary>
        private readonly EngineHost _engineHost;

        /// <summary>
        /// Log stream + history for the log window. Built (and subscribed) here rather than when
        /// the window opens, so the ring is already collecting during machine construction — which
        /// is exactly when the messages worth reading are produced.
        /// </summary>
        private readonly RetroCore.Hosting.Machines.Logging.LoggerLogBridge _logBridge = new RetroCore.Hosting.Machines.Logging.LoggerLogBridge();

        /// <summary>
        /// Keeps the running machine's printer ports set up from its saved printer settings, also
        /// for ports that come after the boot (the shared code; the shared start path, MachineStartSettings, attaches it).
        /// </summary>
        private readonly RetroCore.Abstractions.Printing.PrinterSettingsKeeper _printerKeeper =
            new RetroCore.Abstractions.Printing.PrinterSettingsKeeper();

        /// <summary>
        /// Keeps the running machine's controller ports set up from its saved controller settings,
        /// also for ports that come after the boot (the shared code; the shared start path, MachineStartSettings, attaches it).
        /// </summary>
        private readonly RetroCore.Abstractions.Controllers.ControllerSettingsKeeper _controllerKeeper =
            new RetroCore.Abstractions.Controllers.ControllerSettingsKeeper();

        /// <summary>
        /// The shared start path (the same one retrocore-cli uses): every machine the machine.*
        /// commands attach gets its board's setup in use - options, cards, printers, controllers,
        /// port connections, cartridge and disks - before its CPU runs. The window gives it the
        /// settings store (<see cref="MachineStartSettings.Store"/>).
        /// </summary>
        private readonly RetroCore.Hosting.Machines.Config.MachineStartSettings _startSettings;

        /// <summary>
        /// The background thread that reads the host's game pads through SDL3 into the engine's
        /// pad inbox (<see cref="EmulationEngine.Gamepads"/>). It only writes the inbox, which is
        /// safe from any thread; the engine maps the pads onto the machine on its own thread.
        /// </summary>
        private readonly global::RetroCore.Hosting.Gamepads.GamepadPollThread _gamepadThread;

        /// <summary>
        /// Called when a machine has been attached or detached, by any route.
        /// </summary>
        public delegate void MachineChanged();

        /// <summary>
        /// Raised after a machine is attached or detached, whichever way it happened: the window's
        /// own Machine menu, Power Off, or a console or MCP command such as machine.create.
        /// </summary>
        /// <remarks>
        /// Raised on the thread that did the attach, which is not always the UI thread. The window
        /// uses it to re-check what the machine offers (the Disks button and the rest); before it
        /// existed, a machine attached by command kept the toolbar of the machine before it, and
        /// the 486 board showed no Disks button (11 November 2026).
        /// </remarks>
        public event MachineChanged? OnMachineChanged;

        /// <summary>
        /// Shows the window with the help of the commands.
        /// </summary>
        /// <param name="menu">The menu, on the page it shall start with.</param>
        public delegate void CommandHelpShower(RetroCore.Commands.Help.HelpMenu menu);

        /// <summary>
        /// Gets or sets what shows the help of the commands; the main window sets it.
        /// </summary>
        public CommandHelpShower? CommandHelpHandler { get; set; }

        /// <summary>
        /// Gets the help of the commands: a window for a <c>help</c> typed in the console, text for any other.
        /// </summary>
        public RetroCore.Hosting.Machines.Console.TypedHelp Help { get; }

        /// <summary>
        /// Gets or sets what <c>panel.window</c> runs to open the drawn operator panel; the main
        /// window sets it. Null (no window yet) makes the command say it could not open one.
        /// </summary>
        public RetroCore.Hosting.Machines.Panel.OperatorPanelWindowOpen? PanelWindowHandler { get; set; }

        /// <summary>
        /// Gets where the main window puts itself for the <c>ui.*</c> commands.
        /// </summary>
        public RetroCore.Hosting.Machines.Shell.ShellWindowSource ShellWindow { get; } = new RetroCore.Hosting.Machines.Shell.ShellWindowSource();

        /// <summary>
        /// Gets what the bottom row says about the MCP server: its port, or that it is off.
        /// </summary>
        public string McpText
        {
            get
            {
                return _mcpControl.IsRunning
                    ? "MCP " + _mcpControl.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "MCP off";
            }
        }

        /// <summary>
        /// Initializes the host: builds the command stack and starts the engine thread.
        /// </summary>
        public RetroCoreHost()
        {
            // Start collecting log messages before anything else runs. Warnings raised while the
            // command stack and the first machine are built are the ones a user most needs, and
            // they are gone by the time a log window could subscribe for itself.
            _logBridge.Subscribe(RetroCore.Hosting.Abstractions.LogLevel.Debug);

            _sink = new RetroCoreOutputSink();
            // A saved printer setting that a port coming after the boot cannot take is said on the
            // output, as a command's error would be.
            _printerKeeper.Problem += problem => _sink.WriteError("Printer settings: " + problem);
            _controllerKeeper.Problem += problem => _sink.WriteError("Controller settings: " + problem);
            _surface = new AvaloniaDisplaySurface();
            _dapSession = new DapDebugSession();
            _inputMode = new InputModeState();

            // Share the DAP session with the engine's debug gate so the in-app debugger and the
            // CLI dap.* commands act on a single, consistent session.
            _engine = new EmulationEngine(_dapSession);

            // Tell the engine which input mode the window is in, so it can tell the machine. In
            // text mode a machine drops the physical Shift key (it makes its own per character);
            // without this a held Shift reached the machine too, and Shift+0 on a Norwegian
            // keyboard typed + instead of = into MINIX on the PC/AT.
            // (Set through EngineHostOptions.TextInputModeSource below.)

            // The virtual keyboard writes into the same input queue as the physical keyboard.
            _virtualKeyboard = new VirtualKeyboardController(_engine.Input);


            // MCP server — same command surface the SDL2 host exposes, so an LLM can drive this UI
            // too. Built before the bootstrap so McpCommandModule can resolve its control object.
            // host.* services: key injection, the console-panel overlay, and window capture. Built
            // before the bootstrap so the shared HostDebugCommandModule resolves the rich form
            // instead of its degraded one.
            _hostControl = new AvaloniaHostControl(_engine);

            McpServer mcpServer = new McpServer(new McpServerOptions
            {
                ServerName = "retrocore-ui",
                ServerVersion = "1.0.0",
                Instructions = "Drive the RetroCore UI CLI. Use cli_commands to discover commands, "
                    + "cli_run to execute one (e.g. 'machine.list', 'machine.start dragon32', 'cpu.pc'), "
                    + "and cli_output to read recent screen/scrollback output.",
            });
            // The saved preference is the port, unless --mcp=<port> names one for this run (the
            // start options are the same in both programs since 2026-12-04; retrocore-cli had
            // --mcp=<port> first). Nothing is saved from the command line.
            int mcpPort = Program.StartupLog.McpPort ?? Themes.ThemeManager.Instance.McpPort;
            if (mcpPort < 1 || mcpPort > 65535) mcpPort = DefaultMcpPort;
            _mcpControl = new McpServerControl(mcpServer, mcpPort);
            _mcpServer = mcpServer;
            _virtualPads = new RetroCore.Abstractions.Controllers.VirtualGamepads(_engine.Gamepads);

            // Work on the machine runs under the engine lock, so it never races the CPU thread;
            // options go through ConfigureCurrentMachine, which also re-reads the displays.
            _startSettings = new RetroCore.Hosting.Machines.Config.MachineStartSettings(_printerKeeper, _controllerKeeper)
            {
                RunOnMachine = work => _engine.Invoke(() => work()),
                ApplyOptions = ApplyStartOptions,
            };

            Help = new RetroCore.Hosting.Machines.Console.TypedHelp(menu =>
            {
                CommandHelpHandler?.Invoke(menu);
                return null;
            }, alsoForOneCommand: true);

            // The machine thread, the command stack and the MCP tie-in are the shared EngineHost
            // (Cli.Hosts), the same class retrocore-cli runs on, so the two programs cannot drift
            // apart (it was made from this wiring, 2026-12-09). It adds the run control, the DAP
            // session, the paste queue the engine drains (kb.queue / kb.load), the engine itself
            // (an IRenderedDisplayProvider: it knows the surface actually on screen, including the
            // console stand-in a serial-only machine is drawn on), the console rule and the saved
            // settings (machine.start / create / switch / poweroff, machine.setup.*). A command that
            // needs the machine thread and arrives without the lock (typed in the console on the
            // UI thread) runs inside Engine.Invoke; one that already holds it (a panel click, an
            // MCP call, the emulation thread) runs inline. On attach and detach it does the shared
            // work and then calls this app's own steps (OnEngineMachineAttached / Detached).
            _engineHost = new EngineHost(
                _engine,
                new EngineHostOptions
                {
                    OutputSink = _sink,
                    Prompter = new NullPrompter(),
                    Help = Help,
                    DisplaySurface = _surface,
                    LogBridge = _logBridge,
                    ConsoleLogFile = Program.StartupLog.Options.ConsoleLog,
                    TextInputModeSource = IsTextInputMode,
                    // This app's own services for the command modules: input mode, the clipboard
                    // cache (kb.paste), console transports, the DAP-CPU coordinator, display
                    // selection, MCP control, host control, the virtual pads.
                    ExtraServices = new object[] { _inputMode, _clipboard, _consoleTransports, _dapCpuCoordinator, _displaySelection, _mcpControl, _hostControl, _virtualPads,
                        // panel.window: opens the drawn operator panel through the main window.
                        new RetroCore.Hosting.Machines.Panel.OperatorPanelWindowOpener(OpenPanelWindow),
                        // ui.*: the main window puts itself in here when it is built.
                        ShellWindow,
                        // The computer's recording devices, for the shared audio.input command and
                        // the settings window's Sound section (nothing is opened until one is chosen).
                        s_usePortAudio ? new Audio.PortAudioInputs() : new RetroCore.UI.Sdl2.Sdl2AudioInputs() },
                },
                _dapSession,
                _consoleAttach,
                _startSettings);
            _engineHost.OnMachineAttached += OnEngineMachineAttached;
            _engineHost.OnMachineDetached += OnEngineMachineDetached;
            _boot = _engineHost.Boot;

            // Keep the engine's attached machine in lock-step with the session: any attach path —
            // a gallery click or a machine.start command — flows through here.
            // Keep a rolling copy of emitted lines for MCP's cli_output reader.
            _sink.LineEmitted += (line, isError) =>
            {
                lock (_outputScrollback)
                {
                    if (_outputScrollback.Count >= OutputScrollbackLimit) _outputScrollback.RemoveAt(0);
                    _outputScrollback.Add(line);
                    _outputLineCount++;
                }
            };

            // Marshal every MCP-invoked command through the engine so it runs under the same lock
            // as the machine tick — the SDL2 host achieves this with a per-frame drain queue.
            _engineHost.RegisterMcp(mcpServer, ReadRecentOutput);

            // Run speed: the saved Machine > Full speed choice, or --full-speed for this run only.
            // Not under the headless tests, whose timings must not depend on the preferences file
            // of whoever runs them.
            // The game pads. Not under the headless tests, which feed the pad inbox themselves and
            // must not depend on a pad plugged into the machine that runs them.
            _gamepadThread = new global::RetroCore.Hosting.Gamepads.GamepadPollThread(_engine.Gamepads);
            _gamepadThread.Log += message => _sink.WriteLine("[gamepad] " + message);
            if (!SuppressBackgroundServices)
            {
                _gamepadThread.Start();
            }

            if (!SuppressBackgroundServices)
            {
                _engine.FullSpeed = Themes.ThemeManager.Instance.FullSpeed || Program.FullSpeedRequested;
                _engine.MachineMayStartAtFullSpeed = Program.SpeedPercentRequested <= 0; // --speed holds every machine
                _engine.SpeedPercent = Program.SpeedPercentRequested > 0
                    ? Program.SpeedPercentRequested
                    : Themes.ThemeManager.Instance.SpeedPercent;

                // The Demozoo key: --demozoo-key for this run, else the demozoo-key line of
                // preferences.txt. Every media catalogue the app makes from here on sends it with
                // its Demozoo requests. Not under the headless tests, for the same reason as above,
                // and so a test never sends a real key.
                string demozooKey = Program.DemozooKeyRequested ?? Themes.ThemeManager.Instance.DemozooApiKey;
                RetroCore.Media.Catalogue.MediaCatalogueRegistry.SetHostSiteParameter(
                    RetroCore.Media.Catalogue.Providers.DemozooProvider.Id,
                    RetroCore.Media.Catalogue.Providers.DemozooProvider.ApiKeyParameter,
                    demozooKey);

                // Where the log goes besides the log window: --log-to and friends for this run,
                // else the log-to, log-file, nats-server and nats-subject lines of preferences.txt.
                Themes.ThemeManager prefs = Themes.ThemeManager.Instance;
                StartupArguments log = Program.StartupLog;
                if (RetroCore.Common.Logger.TryParseDestinations(log.LogTo ?? prefs.LogTo, out RetroCore.Common.Logger.LogDestination outputs))
                {
                    global::RetroCore.Logging.Nats.LogOutputs.Apply(
                        outputs,
                        log.LogFile ?? prefs.LogFile,
                        log.NatsServer ?? prefs.NatsServer,
                        log.NatsSubject ?? prefs.NatsSubject);
                }
            }

            // The memory limit: the shared guard of both hosts. It pauses through the engine's run
            // flag (the machine stops at the end of its slice, on its own thread) and shows why on
            // the screen. Delivered on the check's own thread, so a busy window cannot hold it
            // back. Not started under the headless tests, which have their own limit.
            MemoryLimitGuard? memoryGuard = _boot.Services.Get<MemoryLimitGuard>();
            if (memoryGuard != null)
            {
                memoryGuard.Pause = _engine.PauseWithNotice;
                memoryGuard.OnDue += () => memoryGuard.DeliverIfDue();
                if (!SuppressBackgroundServices)
                {
                    memoryGuard.Monitor.LimitMegabytes = Program.StartupLog.MemoryLimitMegabytes > 0
                        ? Program.StartupLog.MemoryLimitMegabytes
                        : Themes.ThemeManager.Instance.MemoryLimitMegabytes;
                    memoryGuard.Start();
                }
            }

            // Start the MCP server when the user has enabled it in Preferences, or for this run
            // with --mcp. Failure is reported and non-fatal: a busy port must not stop the
            // emulator launching.
            if ((Themes.ThemeManager.Instance.McpEnabled || Program.StartupLog.Mcp) && !SuppressBackgroundServices)
            {
                try
                {
                    int bound = _mcpControl.Start(mcpPort);
                    _sink.WriteLine("MCP listening on localhost:" + bound.ToString(
                        System.Globalization.CultureInfo.InvariantCulture)
                        + "  (cli_run / cli_commands / cli_output).");
                }
                catch (System.Exception ex)
                {
                    _sink.WriteError("MCP server could not start on port "
                        + mcpPort.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ": " + ex.Message);
                }
            }

            // Starts the engine thread (EngineHost.Start; a machine already attached is attached to
            // the engine too).
            _engineHost.Start();
        }

        /// <summary>Gets the host-control services, so the main window can bind its console panel.</summary>
        /// <value>The Avalonia <c>host.*</c> implementation.</value>
        public AvaloniaHostControl HostControl
        {
            get { return _hostControl; }
        }

        /// <summary>
        /// Gets the machine-console surface: the VT100 stand-in display, the port typed keys reach,
        /// and the scrollback / paste controls the UI drives from the wheel and keyboard.
        /// </summary>
        /// <value>The shared <see cref="ConsoleAutoAttach"/> for the attached machine.</value>
        public ConsoleAutoAttach Console
        {
            get { return _consoleAttach; }
        }

        /// <summary>
        /// Gets the serial-port terminals of the attached machine.
        /// </summary>
        /// <value>
        /// The shared <see cref="ConsoleTerminals"/>; terminal <c>i</c> is published by the engine
        /// as <see cref="EmulationEngine.TerminalFrames"/> <c>i</c>.
        /// </value>
        public ConsoleTerminals Terminals
        {
            get { return _terminals; }
        }

        /// <summary>
        /// Gets the emulated terminal on the machine's console, such as a TDV 2200.
        /// </summary>
        /// <value>
        /// The shared holder; its engine has the terminal's screen and keyboard while one is connected.
        /// </value>
        public EmulatedConsoleTerminal EmulatedTerminal
        {
            get { return _engineHost.Terminal; }
        }

        /// <summary>
        /// Gets the emulation engine driving the attached machine.
        /// </summary>
        /// <value>
        /// The background <see cref="EmulationEngine"/>.
        /// </value>
        public EmulationEngine Engine
        {
            get { return _engine; }
        }

        /// <summary>
        /// Gets the shared watcher of "the guest switched the machine off" (IGuestPowerOff), or
        /// null before the bootstrap made it.
        /// </summary>
        public RetroCore.Hosting.Machines.Session.GuestPowerOffWatcher? GuestPowerOff
        {
            get { return _boot?.Services.Get<RetroCore.Hosting.Machines.Session.GuestPowerOffWatcher>(); }
        }

        /// <summary>
        /// Gets the shared memory limit guard, or null before the bootstrap made it.
        /// </summary>
        public MemoryLimitGuard? MemoryGuard
        {
            get { return _boot?.Services.Get<MemoryLimitGuard>(); }
        }

        /// <summary>
        /// Gets the shared mouse capture (TODO item 16), which the <c>mouse.capture</c> command
        /// sets, or null before the bootstrap made it.
        /// </summary>
        public RetroCore.Hosting.Machines.Input.PointerCapture? PointerCapture
        {
            get { return _boot?.Services.Get<RetroCore.Hosting.Machines.Input.PointerCapture>(); }
        }

        /// <summary>
        /// Gets the command output sink the console panel subscribes to.
        /// </summary>
        /// <value>
        /// The <see cref="RetroCoreOutputSink"/>.
        /// </value>
        public RetroCoreOutputSink Output
        {
            get { return _sink; }
        }

        /// <summary>
        /// Gets the host text-input mode the display control reads to suppress double-typing.
        /// </summary>
        /// <value>
        /// The shared <see cref="InputModeState"/>.
        /// </value>
        public InputModeState InputMode
        {
            get { return _inputMode; }
        }

        /// <summary>
        /// Gets the controller the on-screen virtual keyboard sends presses to.
        /// </summary>
        /// <value>
        /// The <see cref="VirtualKeyboardController"/> writing into the machine input queue.
        /// </value>
        public VirtualKeyboardController VirtualKeyboard
        {
            get { return _virtualKeyboard; }
        }

        /// <summary>
        /// Gets the clipboard cache the shell refreshes from the OS clipboard for <c>kb.paste</c>.
        /// </summary>
        /// <value>
        /// The <see cref="CachedClipboardSource"/>.
        /// </value>
        public CachedClipboardSource Clipboard
        {
            get { return _clipboard; }
        }

        /// <summary>
        /// Gets the discovered machine catalogue.
        /// </summary>
        /// <value>
        /// The <see cref="IMachineCatalogue"/> of available machines.
        /// </value>
        public IMachineCatalogue Catalogue
        {
            get { return _boot.Catalogue; }
        }

        /// <summary>
        /// Gets the active machine session.
        /// </summary>
        /// <value>
        /// The <see cref="IMachineSession"/>.
        /// </value>
        public IMachineSession Session
        {
            get { return _boot.Session; }
        }

        /// <summary>
        /// Gets the shared connector between the running machine's MIDI port / sound input and
        /// this computer's devices (the one the <c>audio.*</c> commands drive), for the settings
        /// window's Sound section.
        /// </summary>
        public RetroCore.Hosting.Machines.Audio.HostAudioPorts HostAudio
        {
            get { return _boot.Services.Get<RetroCore.Hosting.Machines.Audio.HostAudioPorts>()!; }
        }

        /// <summary>
        /// Gets the MCP server, whether or not it listens on its port. A test sends it the same
        /// JSON messages an MCP client sends (<see cref="McpServer.HandleMessage"/>), so the test
        /// drives the program exactly the way MCP does, without a socket.
        /// </summary>
        /// <value>
        /// The <see cref="McpServer"/> whose tools run the CLI's commands.
        /// </value>
        public McpServer Mcp
        {
            get { return _mcpServer; }
        }

        /// <summary>
        /// Gets the virtual game pads behind the <c>controller.virtual.*</c> commands.
        /// </summary>
        /// <value>
        /// The virtual pads, writing into the engine's pad inbox.
        /// </value>
        public RetroCore.Abstractions.Controllers.VirtualGamepads VirtualPads
        {
            get { return _virtualPads; }
        }

        /// <summary>
        /// Adds a command module that needs something only the window has (the <c>settings</c>
        /// commands over the window's in-memory settings), so its commands work in the console,
        /// in scripts and over MCP like the others.
        /// </summary>
        /// <typeparam name="T">The module's type.</typeparam>
        /// <param name="module">The module.</param>
        public void AddCommandModule<T>(T module)
            where T : class
        {
            _boot.Registry.AddModule(module);
        }

        /// <summary>
        /// Runs a command and gives back what it printed, for a window whose buttons are commands and
        /// which shows the answer itself.
        /// </summary>
        /// <param name="commandLine">
        /// The command line.
        /// </param>
        /// <param name="answer">
        /// What the command printed, or why it failed.
        /// </param>
        /// <returns>
        /// False when it failed or printed an error.
        /// </returns>
        public bool TryRunCommand(string commandLine, out string answer)
        {
            return new DispatcherHostCommandRunner(_boot.Dispatcher, _boot.Context).TryRun(commandLine, out answer);
        }

        /// <summary>
        /// Runs a CLI command line through the same dispatcher the menus and console use.
        /// </summary>
        /// <param name="commandLine">
        /// The command text, for example <c>machine.start appleiiplus</c>.
        /// </param>
        /// <returns>
        /// <c>true</c> when the command succeeded; <c>false</c> when it reported an error.
        /// </returns>
        public bool RunCommand(string commandLine)
        {
            // The dispatcher reports an unknown / failed command through its result, NOT through the
            // output sink — so surface that as a sink error, otherwise a typo prints nothing.
            RetroCore.Commands.Abstractions.ICommandResult result = _boot.Dispatcher.InvokeText(commandLine, _boot.Context);

            // A command can change WHICH screen chip the machine shows: machine.start with --args
            // applies them after the engine attached the machine (a PC/AT with --isa5=empty has no
            // video card and shows a notice in place of the VGA). The engine read the display at
            // attach, so ask it to read it again; it does nothing when the chip is the same.
            _engine.RefreshMachineDisplays();
            if (result != null && !result.Success)
            {
                string? message = result.ErrorMessage;
                if (string.IsNullOrEmpty(message))
                {
                    message = result.Exception?.Message ?? ("Command failed: " + commandLine);
                }

                _sink.WriteError(message);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Returns Tab-completion candidates for a command line, via the shared dispatcher.
        /// </summary>
        /// <param name="line">
        /// The current input text.
        /// </param>
        /// <param name="caret">
        /// The caret position within <paramref name="line"/>.
        /// </param>
        /// <returns>
        /// The full-token completion labels.
        /// </returns>
        public System.Collections.Generic.IReadOnlyList<string> GetCompletions(string line, int caret)
        {
            System.Collections.Generic.IReadOnlyList<RetroCore.Commands.Abstractions.CompletionItem> items =
                _boot.Dispatcher.GetCompletions(line, caret, _boot.Context);
            System.Collections.Generic.List<string> labels = new System.Collections.Generic.List<string>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                labels.Add(items[i].Label);
            }

            return labels;
        }

        /// <summary>
        /// Boots a machine by its catalogue id (equivalent to typing <c>machine.start &lt;id&gt;</c>).
        /// </summary>
        /// <param name="machineId">
        /// The <c>[Machine]</c> id, for example <c>appleiiplus</c> or <c>dragon</c>.
        /// </param>
        /// <returns>
        /// <c>true</c> when the machine attached/switched successfully; otherwise <c>false</c>.
        /// </returns>
        public bool BootMachine(string machineId)
        {
            // machine.start ignores the id when a machine is already attached (it just resumes the
            // current one), so use machine.switch to actually swap machines once one is running.
            if (_boot.Session.IsAttached)
            {
                return RunCommand("machine.switch " + machineId);
            }

            return RunCommand("machine.start " + machineId);
        }

        /// <summary>
        /// Attaches a machine by its catalogue id but does not run it (equivalent to typing
        /// <c>machine.create &lt;id&gt;</c>): the CPU has not run an instruction when this returns.
        /// </summary>
        /// <remarks>
        /// What <c>--dap</c> with <c>--machine</c> uses, as the SDL host does, so a startup script
        /// can load a program and a debugger can set breakpoints before the first instruction.
        /// <c>cpu.continue</c> (or a debugger's continue) runs it.
        /// </remarks>
        /// <param name="machineId">
        /// The <c>[Machine]</c> id, for example <c>riscv32-bare</c>.
        /// </param>
        /// <returns>
        /// <c>true</c> when the machine attached; otherwise <c>false</c>.
        /// </returns>
        public bool CreateMachine(string machineId)
        {
            return RunCommand("machine.create " + machineId) && _boot.Session.IsAttached;
        }

        /// <summary>
        /// Makes the machine the command line names (<c>--machine</c>, with its <c>--setup</c>),
        /// paused, with the same command text as retrocore-cli (<see cref="RetroCore.Hosting.Machines.Config.StartOptions.MachineCreateCommand"/>).
        /// </summary>
        /// <param name="options">The start options.</param>
        /// <returns><c>true</c> when the machine attached; otherwise <c>false</c>.</returns>
        public bool PrepareStartupMachine(RetroCore.Hosting.Machines.Config.StartOptions options)
        {
            string? command = options.MachineCreateCommand();
            if (command == null) return false;
            if (_boot.Session.IsAttached)
            {
                // Not at launch: the ordinary way, without the setup.
                return PrepareMachine(options.MachineId!);
            }
            // The command can succeed as a command and still attach nothing: it writes an error line
            // for a setup that is not there.
            return RunCommand(command) && _boot.Session.IsAttached;
        }

        /// <summary>
        /// Gives the machine made from the command line what the command line asks of it, before it
        /// runs, as retrocore-cli does: the Mac IIci options (<c>--mac-model</c>, <c>--mac-monitor</c>,
        /// <c>--force-diagnostic</c>), the machine's own switches (<c>--machine-args</c> and the
        /// arguments that are not start options), and a debugger listener for each <c>--dap-cpu</c>.
        /// </summary>
        /// <param name="options">The start options.</param>
        /// <returns>What was done and what was refused, one line each, for the status line and the console.</returns>
        public System.Collections.Generic.List<string> ApplyCommandLineToMachine(RetroCore.Hosting.Machines.Config.StartOptions options)
        {
            System.Collections.Generic.List<string> notes = new System.Collections.Generic.List<string>();
            object? machine = _boot.Session.Current;
            if (machine == null) return notes;

            bool macAsked = RetroCore.Machines.MacIIci.MacIIciStartOptions.AnyGiven(options.Result);
            if (machine is RetroCore.Machines.MacIIci.MacIIciMachine mac)
            {
                if (macAsked)
                {
                    System.Collections.Generic.List<string> macNotes = new System.Collections.Generic.List<string>();
                    _engine.Invoke(() => macNotes.AddRange(RetroCore.Machines.MacIIci.MacIIciStartOptions.Apply(
                        mac, options.Result)));
                    notes.AddRange(macNotes);
                }
            }
            else if (macAsked)
            {
                notes.Add("--force-diagnostic, --mac-model and --mac-monitor are for the Mac IIci (--machine macIIci); not applied.");
            }

            // With no switches the machine is not called, so it keeps the options saved for it.
            string[] switches = options.MachineSwitches();
            if (switches.Length > 0 && machine is RetroCore.Machines.Base.IConfigurableMachine)
            {
                _startSettings.RememberGivenArguments(machine, switches);
                if (!ConfigureCurrentMachine(switches) && LastOptionError != null)
                {
                    notes.Add(LastOptionError);
                }
            }

            if (options.DapCpuSpecs.Count > 0 && machine is RetroCore.Machines.Base.MachineBase withCpus)
            {
                for (int i = 0; i < options.DapCpuSpecs.Count; i++)
                {
                    string spec = options.DapCpuSpecs[i];
                    RetroCore.Hosting.Machines.Config.StartOptions.SplitDapCpu(spec, out string cpuName, out int cpuPort);
                    try
                    {
                        int actual = _dapCpuCoordinator.EnableCpu(withCpus, cpuName, cpuPort);
                        notes.Add("DAP (CPU '" + cpuName + "') listening on localhost:" + actual.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
                    }
                    catch (System.Exception ex)
                    {
                        notes.Add("--dap-cpu '" + spec + "' failed: " + ex.Message);
                    }
                }
            }
            return notes;
        }

        /// <summary>
        /// Attaches a machine by its catalogue id, replacing the attached one if there is one, and
        /// leaves it powered but not yet running: its CPU has not run an instruction when this
        /// returns.
        /// </summary>
        /// <remarks>
        /// The desktop app starts every machine this way so the saved disks, cartridges and options
        /// can be put in place first, the way a real disk is in the drive before the power switch is
        /// pressed. A PC/AT BIOS that checks its drives at power-on found them empty when the disks
        /// went in after the machine had started ("DRIVE NOT READY ERROR"). Follow with
        /// <see cref="RunPreparedMachine"/>.
        /// </remarks>
        /// <param name="machineId">
        /// The <c>[Machine]</c> id, for example <c>appleiiplus</c>.
        /// </param>
        /// <returns>
        /// <c>true</c> when the machine attached; otherwise <c>false</c>.
        /// </returns>
        public bool PrepareMachine(string machineId)
        {
            // The same machine again (Power Off, or a restart for new settings): the shared
            // machine.poweroff command, which every host has, builds it again switched off.
            if (_boot.Session.IsAttached
                && string.Equals(_boot.Session.CurrentEntry?.Id, machineId, System.StringComparison.Ordinal))
            {
                return RunCommand("machine.poweroff");
            }

            if (_boot.Session.IsAttached)
            {
                // Stop the run first: machine.switch keeps whatever run state the old machine had,
                // and the new one must not run an instruction before its disks are in.
                _engine.SetAutoRun(false);
                return RunCommand("machine.switch " + machineId);
            }

            return CreateMachine(machineId);
        }

        /// <summary>
        /// Runs the machine attached by <see cref="PrepareMachine"/> (equivalent to typing
        /// <c>machine.run</c>). The ROM check of that command still applies: a machine that is
        /// missing a required ROM is not run.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the command ran without an error; otherwise <c>false</c>.
        /// </returns>
        public bool RunPreparedMachine()
        {
            return RunCommand("machine.run");
        }

        /// <summary>
        /// Runs a CLI command script file through the same dispatcher the console uses.
        /// </summary>
        /// <remarks>
        /// The script can mount media, switch machines, set breakpoints, etc. — every command the
        /// console accepts. Errors surface through the output sink.
        /// </remarks>
        /// <param name="path">
        /// Path to the script file.
        /// </param>
        /// <returns>
        /// <c>true</c> when the script ran to completion; <c>false</c> on a command error.
        /// </returns>
        public bool RunScript(string path)
        {
            return _boot.ScriptHost.ExecuteFile(path, _boot.Context);
        }

        /// <summary>
        /// Gets the attached machine's startup script path, whether or not the file exists, or
        /// <c>null</c> when no machine is attached.
        /// </summary>
        /// <value>
        /// The path from <see cref="MachineStartupScript.PathFor(System.Type)"/>.
        /// </value>
        public string? MachineStartupScriptPath
        {
            get
            {
                object? machine = _boot.Session.Current;
                return machine == null ? null : MachineStartupScript.PathFor(machine.GetType());
            }
        }

        /// <summary>
        /// Runs the attached machine's own startup script when it has one, through the same script
        /// host as <see cref="RunScript"/>.
        /// </summary>
        /// <param name="path">
        /// The script that ran, or <c>null</c> when the machine has none.
        /// </param>
        /// <returns>
        /// <c>false</c> only when a script ran and a command in it failed.
        /// </returns>
        public bool RunMachineStartupScript(out string? path)
        {
            path = null;
            object? machine = _boot.Session.Current;
            if (machine == null)
            {
                return true;
            }
            path = MachineStartupScript.Resolve(machine.GetType());
            if (path == null)
            {
                return true;
            }
            return _boot.ScriptHost.ExecuteFile(path, _boot.Context);
        }

        /// <summary>
        /// Soft (warm) reset of the attached machine — RESET button, RAM preserved.
        /// </summary>
        /// <remarks>
        /// Runs serialized with the emulation tick so it cannot race the background CPU thread.
        /// </remarks>
        public void SoftReset()
        {
            MachineBase? machine = _engine.CurrentMachine;
            if (machine != null)
            {
                // Reset the machine FIRST, then clear the host-side fault, so auto-run resumes
                // against a machine that is already back in a known state rather than one that is
                // still mid-fault.
                //
                // Clearing the fault is the half that was missing. A machine the watchdog stopped
                // has auto-run parked and a notice on screen, and nothing here touched either:
                // the machine reset correctly and then sat there, never run, behind a notice that
                // would not go away. Reported 11 September 2026 as "cannot restart with Reset or
                // Power cycle". Invoke works while auto-run is parked - it only needs the state
                // lock - so the reset itself was always getting through.
                _engine.Invoke(machine.Reset);
                _engine.ClearFault();
            }
        }

        /// <summary>
        /// Carries on running the attached machine from where it stopped.
        /// </summary>
        /// <remarks>
        /// After the engine stopped a machine (it stopped responding, a CPU slice overran, or the
        /// guest faulted) this is the way back that keeps everything the machine was doing: the
        /// stop is cleared, the notice goes away so the machine's own screen shows again, and
        /// the machine runs on with its memory and disks as they were. Reset and Power Cycle
        /// were the only ways out before, and both throw the running session away; Ronny lost
        /// an OS/2 Warp 3 install that way on 10 November 2026. On a machine that was merely
        /// paused it simply runs it.
        /// </remarks>
        public void Continue()
        {
            if (_engine.CurrentMachine != null)
            {
                _engine.SetAutoRun(true);
            }
        }

        /// <summary>
        /// Hard (cold) reset of the attached machine — a full power-cycle that clears RAM.
        /// </summary>
        /// <remarks>
        /// Needed when firmware behaves differently on a cold start (cartridge autostart / DOS probe).
        /// Runs serialized with the emulation tick.
        /// </remarks>
        public void HardReset()
        {
            MachineBase? machine = _engine.CurrentMachine;
            if (machine != null)
            {
                // Same as SoftReset, same order: cold-start the machine, then clear the
                // host-side fault. Without the clear the machine cold-starts and is then never
                // run, which is indistinguishable from the power cycle doing nothing at all.
                _engine.Invoke(machine.ColdReset);
                _engine.ClearFault();
            }
        }

        /// <summary>
        /// Gets the message of the last option the machine refused in <see cref="ConfigureCurrentMachine"/>,
        /// or <c>null</c> when the last call applied cleanly.
        /// </summary>
        /// <value>
        /// The machine's own words for why it refused, for the status bar.
        /// </value>
        public string? LastOptionError { get; private set; }

        /// <summary>
        /// Gets the shared start path: the window sets its settings store and reads the notes of
        /// the last start (an image not on disk, a refused option) for the status line.
        /// </summary>
        /// <value>The start settings.</value>
        public RetroCore.Hosting.Machines.Config.MachineStartSettings StartSettings
        {
            get { return _startSettings; }
        }

        /// <summary>
        /// Takes controller settings the user just changed while the machine runs: each port it
        /// has now is set up again at once, and a port that comes later gets them when it comes.
        /// </summary>
        /// <param name="controllers">
        /// The settings, which may also name ports the machine does not have now.
        /// </param>
        /// <param name="keyboardJoystick">
        /// The keyboard joystick switch.
        /// </param>
        /// <returns>
        /// What could not be applied; empty when everything applied.
        /// </returns>
        public List<string> UpdateControllerSettings(
            IReadOnlyList<RetroCore.Abstractions.Controllers.ControllerPortSettings> controllers,
            bool keyboardJoystick)
        {
            List<string> problems = new List<string>();
            _engine.Invoke(() => _controllerKeeper.Update(controllers, keyboardJoystick, problems));
            return problems;
        }

        /// <summary>
        /// Applies pre-validated <c>[MachineOption]</c> arguments to the attached machine:
        /// the host display options (<c>display-scaling</c>, <c>screens</c>), then the machine's own
        /// <see cref="IConfigurableMachine.ConfigureFromArgs"/> when it has one.
        /// </summary>
        /// <remarks>
        /// The same apply path the SDL2 CLI host uses, but the validated token array is
        /// handed straight to the machine (no whitespace re-split) so an option value
        /// containing spaces survives intact. Runs serialized with the emulation tick.
        /// Each option's effect (ROM reload, app boot, …) is owned by the machine's
        /// <c>ConfigureFromArgs</c>; the host does not issue an extra reset.
        /// </remarks>
        /// <param name="args">The validated <c>--name=value</c> tokens (from <c>MachineOptionParser.BuildArgs</c>).</param>
        /// <returns><c>true</c> when a machine was present and the args were applied.</returns>
        public bool ConfigureCurrentMachine(string[] args)
        {
            LastOptionError = null;
            if (args == null || args.Length == 0)
            {
                return false;
            }

            MachineBase? machine = _engine.CurrentMachine;
            if (machine == null)
            {
                return false;
            }

            // display-scaling (declared on MachineBase) and screens (declared on
            // IMultiDisplayMachine) are read by the host, not by the machine's own option code,
            // so they are applied here for every machine, including one with no options of its own.
            _engine.Invoke(() => machine.ApplyHostDisplayOptions(args));

            if (machine is IConfigurableMachine configurable)
            {
                // A machine may REFUSE an option (the Macintosh 512K refuses floppy=patched-rom:
                // its 64 KB ROM has no driver the patch knows). That is the machine's answer, not
                // a fault in the app: log it, hand it to the caller, keep running.
                try
                {
                    _engine.Invoke(() => configurable.ConfigureFromArgs(args));
                }
                catch (ArgumentException ex)
                {
                    LastOptionError = ex.Message;
                    RetroCore.Common.Logger.Log("[RetroCoreHost] option refused: " + ex.Message, RetroCore.Common.Logger.LogLevel.Error);
                    return false;
                }
                catch (InvalidOperationException ex)
                {
                    LastOptionError = ex.Message;
                    RetroCore.Common.Logger.Log("[RetroCoreHost] option refused: " + ex.Message, RetroCore.Common.Logger.LogLevel.Error);
                    return false;
                }
                LastOptionError = null;

                // An option can change WHICH framebuffer chip the machine shows (Sun-3
                // display=color puts a CG4 in place of the bwtwo). The engine read the display
                // once at attach, so ask it to read it again.
                _engine.RefreshMachineDisplays();

                // An option can also change WHICH serial ports the machine has (a PC/AT's
                // card list with a serial card or a FourPort), and the terminals were made from the ports at attach. Make them
                // again from the ports the machine has now; MainWindow builds the tabs from these
                // after the options (RefreshScreens).
                _terminals.Attach(machine, _consoleAttach.CurrentConsole);
                PublishTerminals();
                return true;
            }
            return true;
        }

        /// <summary>
        /// Returns the virtual keyboard layout for the attached machine, or <c>null</c> when the
        /// machine does not define one.
        /// </summary>
        /// <remarks>
        /// Only a machine that describes its own keyboard (via <see cref="IVirtualKeyboardMachine"/>)
        /// yields a layout. There is deliberately no generic fallback: showing a made-up keyboard
        /// that does not match the real machine is worse than showing none.
        /// </remarks>
        /// <returns>
        /// The machine's layout, or <c>null</c> when the machine provides none.
        /// </returns>
        public KeyboardLayout? GetVirtualKeyboardLayout()
        {
            if (_engine.CurrentMachine is IVirtualKeyboardMachine machine)
            {
                return machine.GetKeyboardLayout();
            }

            return null;
        }

        /// <summary>
        /// Resolves a host key to the matrix cell of the on-screen key that backs it,
        /// so the shell can highlight that key while its physical counterpart is held.
        /// </summary>
        /// <param name="key">The host key whose on-screen cell is wanted.</param>
        /// <param name="matrixColumn">On success, the key's matrix column.</param>
        /// <param name="matrixRow">On success, the key's matrix row.</param>
        /// <returns><see langword="true"/> when the current machine maps the key to a cell.</returns>
        public bool TryGetVirtualKeyCell(HostKey key, out int matrixColumn, out int matrixRow)
        {
            if (_engine.CurrentMachine is IVirtualKeyboardMachine machine)
            {
                return machine.TryGetKeyCell(key, out matrixColumn, out matrixRow);
            }

            matrixColumn = -1;
            matrixRow = -1;
            return false;
        }

        /// <summary>
        /// Reports the live on/off state of a keyboard indicator lamp (caps-lock, shift-lock,
        /// cassette motor) on the attached machine, so the shell can light the on-screen LED.
        /// </summary>
        /// <param name="id">The indicator id (from the layout's indicators).</param>
        /// <param name="on">On success, <see langword="true"/> when the lamp is lit.</param>
        /// <returns><see langword="true"/> when the current machine has a lamp with that id.</returns>
        public bool TryGetIndicatorState(string id, out bool on)
        {
            if (_engine.CurrentMachine is IVirtualKeyboardMachine machine)
            {
                return machine.TryGetIndicatorState(id, out on);
            }

            on = false;
            return false;
        }

        /// <summary>
        /// Attaches the newly-attached machine to the engine.
        /// </summary>
        /// <param name="machine">
        /// The attached machine (runtime type <see cref="MachineBase"/>).
        /// </param>
        /// <param name="entry">
        /// The catalogue entry, or <c>null</c> for a direct-DLL attach.
        /// </param>
        /// <summary>
        /// Opens the drawn operator panel through <see cref="PanelWindowHandler"/>.
        /// </summary>
        /// <returns>
        /// The answer line, or null when there is no window to open it in.
        /// </returns>
        private string? OpenPanelWindow()
        {
            RetroCore.Hosting.Machines.Panel.OperatorPanelWindowOpen? h = PanelWindowHandler;
            return h == null ? null : h();
        }

        /// <summary>
        /// Gets the number of output lines emitted so far; pass it to <see cref="LastLineSince"/>
        /// after running a command to get that command's last answer line.
        /// </summary>
        public long ScrollbackCount
        {
            get { lock (_outputScrollback) { return _outputLineCount; } }
        }

        /// <summary>
        /// The last output line emitted after a count read from <see cref="ScrollbackCount"/>.
        /// </summary>
        /// <param name="before">The count before the command ran.</param>
        /// <returns>The last line, or null when nothing was emitted since.</returns>
        public string? LastLineSince(long before)
        {
            lock (_outputScrollback)
            {
                if (_outputLineCount <= before || _outputScrollback.Count == 0) return null;
                return _outputScrollback[_outputScrollback.Count - 1];
            }
        }

        /// <summary>
        /// Return the most recent emitted output lines, newest last — the reader MCP's
        /// <c>cli_output</c> tool calls.
        /// </summary>
        /// <param name="maxLines">Maximum number of trailing lines to return.</param>
        /// <returns>The joined trailing lines, or an empty string when nothing has been emitted.</returns>
        public string ReadRecentOutput(int maxLines)
        {
            lock (_outputScrollback)
            {
                int count = _outputScrollback.Count;
                if (count == 0 || maxLines <= 0) return string.Empty;
                int take = maxLines < count ? maxLines : count;
                int start = count - take;
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = start; i < count; i++)
                {
                    if (i > start) sb.Append('\n');
                    sb.Append(_outputScrollback[i]);
                }
                return sb.ToString();
            }
        }

        /// <summary>
        /// Paint the attached console surface in the colours chosen in Preferences → Terminal.
        /// </summary>
        /// <remarks>
        /// Safe to call when no console is attached (a machine with its own framebuffer): the
        /// surface is then null and this does nothing. Public so a Save in the Settings tab can apply a
        /// change to the machine already running instead of making the user restart it.
        /// </remarks>
        public void ApplyTerminalColours()
        {
            // The serial-port terminal tabs take the same colours as the main console.
            for (int i = 0; i < _terminals.Count; i++)
            {
                ApplyTerminalColours(_terminals.Display(i));
            }

            if (_consoleAttach.CurrentSurface is RetroCore.Chips.Terminal.TerminalDisplay display)
            {
                ApplyTerminalColours(display);
            }
        }

        /// <summary>
        /// Paints one terminal in the colours chosen in Preferences → Terminal.
        /// </summary>
        /// <param name="display">
        /// The terminal to paint.
        /// </param>
        private static void ApplyTerminalColours(RetroCore.Chips.Terminal.TerminalDisplay display)
        {
            Themes.ThemeManager tm = Themes.ThemeManager.Instance;
            Themes.TerminalColourChoice choice = Themes.TerminalColourChoice.ById(tm.TerminalColourId);

            if (string.Equals(choice.Id, Themes.TerminalColourChoice.CustomId,
                    System.StringComparison.OrdinalIgnoreCase))
            {
                display.SetCustomColor(tm.TerminalCustomForeground, tm.TerminalCustomBackground);
            }
            else
            {
                display.SetColorStyle(choice.Style);
            }
        }

        // This app's own steps when a machine attaches. EngineHost has already attached it to the
        // engine, run the console rule (for a machine with console ports but NO framebuffer - ACCP,
        // CP/M, ND-100 - a VT100 renderer whose surface stands in for the missing display), handed
        // the engine the stand-in display and the console port typed keys go to, and resumed a
        // persistent-session machine's saved session (battery-backed laptops like the Commodore
        // LCD) under the engine lock.
        private void OnEngineMachineAttached(MachineBase machineBase, RetroCore.Hosting.Abstractions.MachineCatalogueEntry? entry)
        {
            _surface.Open(machineBase);

            // One terminal tab per serial port, apart from the port the console surface already
            // puts in the main window. The engine publishes each terminal next to the machine's
            // own screens; MainWindow builds the tabs from TerminalFrames.
            _terminals.Attach(machineBase, _consoleAttach.CurrentConsole);
            PublishTerminals();

            // Apply the user's saved console colours. Done here rather than inside the shared
            // ConsoleAutoAttach because the preference lives in this app's ThemeManager and the
            // Cli.Hosts package must not depend on a particular front end's settings store.
            ApplyTerminalColours();

            // Open the audio device the first time a sound-capable machine boots. The engine has
            // already pointed the pump at this machine's mixer (AttachMachine), so the output
            // starts pulling real samples immediately. Kept running afterwards.
            if (machineBase is IAudioMachine && !_audio.IsRunning)
            {
                _audio.Start(_engine.Audio);
                if (!_audio.IsRunning && _audio.LastError != null)
                {
                    // Audio is optional — report why it is silent rather than failing the boot.
                    _sink.WriteError(_audio.LastError);
                }
            }

            OnMachineChanged?.Invoke();
        }

        /// <summary>
        /// Stops audio and the engine thread. Call once on application shutdown.
        /// </summary>
        public void Shutdown()
        {
            // Flush battery-backed memory before the engine stops, so the last change survives the next
            // launch (the periodic autosave only covers what happened more than one interval ago).
            //
            // This used to run only for IPersistentSessionMachine. That left every ordinary machine with
            // a registered non-volatile region — the TDV-2215's ER3400 setup memory, a Mac's PRAM, a BBC
            // Master's CMOS — with NO flush at all on the way out: EmulationEngine.Stop() only stops its
            // own thread and never calls MachineBase.Stop(), so closing the window within one autosave
            // interval of a settings change threw that change away. Save for every machine; the call is
            // a no-op (and writes no file) when the machine registered nothing or nothing changed.
            //
            // Only what changed is written, so a machine that was only looked at writes no file.
            _engine.Invoke(() => _engine.CurrentMachine?.SaveNonVolatileMemory());

            MemoryGuard?.Monitor.Dispose();
            _audio.Stop();
            _gamepadThread.Stop();
            _engine.Stop();

            // The machine leaves the session as on machine.stop: it is disposed and its media are
            // closed. Without this a compressed S/370 volume kept the stale header it had while
            // open and the next start could not read it, and every closed window kept its machine,
            // listeners and files (2026-12-02). After the engine thread has ended, so nothing runs
            // the machine, and after the memory above was saved.
            _boot.Session.Detach();

            // Release the MCP listener too. Without this a server started with mcp.start keeps its
            // TCP port bound after the window closes, and the next launch cannot rebind it.
            _mcpControl.Stop();

            // The DAP server as well: its accept thread kept a closed window and its machine (a heap
            // dump, 2026-12-02).
            _engine.Debug.DisableTcp();

            // Hand the static logger back its original destination and level. Without this a test
            // host — or a second host in the same process — would find logging still routed to a
            // bridge that nobody is reading any more.
            _logBridge.Dispose();
        }

        /// <summary>
        /// Gets the log stream and history the log window renders.
        /// </summary>
        /// <value>The shared <see cref="Cli.Hosts.Logging.LoggerLogBridge"/>.</value>
        public RetroCore.Hosting.Machines.Logging.LoggerLogBridge LogBridge
        {
            get { return _logBridge; }
        }

        /// <summary>
        /// Gives a machine being started its saved options, the shared start path's way into
        /// this host (<see cref="ConfigureCurrentMachine"/>: under the engine lock, then the
        /// displays are read again).
        /// </summary>
        /// <param name="machine">The machine just attached (the engine's current one).</param>
        /// <param name="args">The <c>--name=value</c> arguments.</param>
        /// <param name="refused">Gets the machine's own words when it refused an option, else null.</param>
        private void ApplyStartOptions(MachineBase machine, string[] args, out string? refused)
        {
            ConfigureCurrentMachine(args);
            refused = LastOptionError;
        }

        /// <summary>
        /// This app's own steps when the session detaches a machine (after EngineHost's).
        /// </summary>
        /// <param name="machine">
        /// The detached machine.
        /// </param>
        private void OnEngineMachineDetached(object machine)
        {
            // EngineHost has already saved the machine's battery-backed memory (every machine, not
            // only persistent-session ones: the TDV-2215's ER3400 setup memory lost what changed
            // since the last autosave when it was gated), ended the print jobs and let the
            // controller ports go under the engine lock, run the console rule's detach, cleared the
            // stand-in display and console, and let the engine drop the machine, so nothing more
            // is drawn into the tabs or the surface closed here.
            _terminals.Detach();
            PublishTerminals();
            _surface.Close();
            OnMachineChanged?.Invoke();
        }

        /// <summary>
        /// Answers the engine's question whether the window is in text-input mode.
        /// </summary>
        /// <returns>
        /// True in text-input mode (the input.mode text setting).
        /// </returns>
        private bool IsTextInputMode()
        {
            return _inputMode.TextInputEnabled;
        }

        /// <summary>
        /// Makes the terminals again when the attached machine's ports changed after it attached (a
        /// console added with <c>machine.start --args</c> or <c>machine.switch --args</c>).
        /// </summary>
        /// <returns>True when they were made again.</returns>
        public bool RefreshTerminalsIfStale()
        {
            bool changed = false;
            _engine.Invoke(() =>
            {
                MachineBase? machine = _engine.CurrentMachine;
                if (machine == null || _terminals.Matches(machine, _consoleAttach.CurrentConsole)) return;
                _terminals.Attach(machine, _consoleAttach.CurrentConsole);
                PublishTerminals();
                changed = true;
            });
            if (changed) ApplyTerminalColours();
            return changed;
        }

        /// <summary>
        /// Hands the engine the current set of terminal surfaces to publish.
        /// </summary>
        private void PublishTerminals()
        {
            RetroCore.Abstractions.Chips.IDisplayChip[] surfaces =
                new RetroCore.Abstractions.Chips.IDisplayChip[_terminals.Count];
            for (int i = 0; i < surfaces.Length; i++)
            {
                surfaces[i] = _terminals.Surface(i);
            }

            _engine.SetTerminalDisplays(surfaces);
        }
    }
}
