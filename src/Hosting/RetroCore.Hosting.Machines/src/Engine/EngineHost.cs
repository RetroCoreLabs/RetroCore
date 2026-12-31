//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Commands.Mcp;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Hosting;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Engine
{
    /// <summary>
    /// The part of a RetroCore program that runs the machine on its own thread and ties the
    /// command line, MCP and the debugger to it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The machine runs on the engine's thread (<see cref="EmulationEngine"/>), never on the
    /// thread that draws the window or reads the keyboard. Before this class, retrocore-cli ran
    /// the machine inside its window loop, so a slow slice of the machine (the speed limiter
    /// sleeping, a busy timer chip) stopped the window answering and Windows greyed it out
    /// (Ronny, 2026-12-09). The desktop app already ran the machine on the engine's thread;
    /// this class is that wiring, shared by both programs so they cannot drift apart.
    /// </para>
    /// <para>
    /// What it does:
    ///  - starts the engine and its watchdog, with one debug session shared by the engine and the
    ///    dap.* commands;
    ///  - builds the command stack, telling it how to reach the machine thread, so a command typed
    ///    on the window thread that needs the machine runs under the engine lock;
    ///  - attaches every machine the session attaches (any route: --machine, machine.create, MCP)
    ///    to the engine, with the console stand-in for a machine without a picture;
    ///  - on detach saves battery-backed memory and lets printer and controller ports go, under the
    ///    engine lock;
    ///  - runs MCP commands under the engine lock.
    /// </para>
    /// <para>
    /// What stays in each program: the window or text console, sound output, the game pad reader,
    /// and anything only that program shows. They hook <see cref="OnMachineAttached"/> and
    /// <see cref="OnMachineDetached"/> for that.
    /// </para>
    /// </remarks>
    public sealed class EngineHost : IDisposable
    {
        /// <summary>The engine whose thread runs the machine.</summary>
        private readonly EmulationEngine _engine;

        /// <summary>The run and speed switch the machine.* commands use.</summary>
        private readonly EngineRunControl _runControl;

        /// <summary>The console auto-attach rule shared by every host.</summary>
        private readonly ConsoleAutoAttach _consoleAttach;

        /// <summary>The saved settings and setups the machine start path uses; may be null.</summary>
        private readonly Config.MachineStartSettings? _startSettings;

        /// <summary>The emulated terminal on the machine's console, when one is asked for.</summary>
        private readonly EmulatedConsoleTerminal _terminal;
        private readonly ConsoleCommandLineServer _commandLine;

        /// <summary>Where the host's own messages go: the program's output.</summary>
        private readonly RetroCore.Commands.Abstractions.ICommandOutputSink _sink;

        /// <summary>The console.log line run for each machine that is attached, or null without --console-log.</summary>
        private readonly string? _consoleLogLine;

        /// <summary>The command stack built for this host.</summary>
        private readonly CliBootstrapResult _boot;

        /// <summary>True once <see cref="Dispose"/> has run.</summary>
        private bool _disposed;

        /// <summary>
        /// Called after a machine is attached to the engine, for what only one program does.
        /// </summary>
        /// <param name="machine">
        /// The machine now attached.
        /// </param>
        /// <param name="entry">
        /// Its catalogue entry, or null when it was not started from the catalogue.
        /// </param>
        public delegate void MachineAttachedToEngine(MachineBase machine, MachineCatalogueEntry? entry);

        /// <summary>
        /// Called after a machine has left the engine, for what only one program does.
        /// </summary>
        /// <param name="machine">
        /// The machine that left.
        /// </param>
        public delegate void MachineDetachedFromEngine(object machine);

        /// <summary>
        /// Raised after a machine is attached to the engine, on the thread that attached it.
        /// </summary>
        public event MachineAttachedToEngine? OnMachineAttached;

        /// <summary>
        /// Raised after a machine has left the engine, on the thread that detached it.
        /// </summary>
        public event MachineDetachedFromEngine? OnMachineDetached;

        /// <summary>
        /// Initializes the host: builds the command stack around an engine. The engine thread is not
        /// started until <see cref="Start"/>.
        /// </summary>
        /// <remarks>
        /// The program makes the engine, because some of its own services are built on the engine's
        /// parts before the command stack exists (the virtual game pads write into
        /// <see cref="EmulationEngine.Gamepads"/>). Make it with the same debug session passed here.
        /// </remarks>
        /// <param name="engine">
        /// The engine that will run the machine; this host owns it from now on and disposes it.
        /// </param>
        /// <param name="options">
        /// What the program supplies: output, prompter, display surface, its own services.
        /// </param>
        /// <param name="dapSession">
        /// The debug session shared by the engine's debug gate and the dap.* commands.
        /// </param>
        /// <param name="consoleAttach">
        /// The console auto-attach rule; the program draws its surface.
        /// </param>
        /// <param name="startSettings">
        /// The saved settings and setups, or null when the program keeps none.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="engine"/>, <paramref name="options"/>, <paramref name="dapSession"/>
        /// or <paramref name="consoleAttach"/> is null.
        /// </exception>
        public EngineHost(
            EmulationEngine engine,
            EngineHostOptions options,
            DapDebugSession dapSession,
            ConsoleAutoAttach consoleAttach,
            Config.MachineStartSettings? startSettings)
        {
            if (engine == null) throw new ArgumentNullException(nameof(engine));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (dapSession == null) throw new ArgumentNullException(nameof(dapSession));
            if (consoleAttach == null) throw new ArgumentNullException(nameof(consoleAttach));

            _consoleAttach = consoleAttach;
            _sink = options.OutputSink;
            _startSettings = startSettings;
            if (!string.IsNullOrWhiteSpace(options.ConsoleLogFile))
            {
                _consoleLogLine = "console.log \"" + options.ConsoleLogFile.Trim().Trim('"') + "\"";
            }

            _engine = engine;
            _runControl = new EngineRunControl(_engine, dapSession);
            _engine.TextInputModeSource = options.TextInputModeSource;

            // Work the saved settings do on the machine runs under the engine lock.
            if (startSettings != null && startSettings.RunOnMachine == null)
            {
                startSettings.RunOnMachine = work => _engine.Invoke(() => work());
            }

            // The program's own services first, then what this host adds: the run control, the
            // engine (it knows the surface really on screen, also a console stand-in), its paste
            // queue (kb.queue / kb.load), the debug session and the console rule.
            List<object> services = new List<object>();
            IReadOnlyList<object>? extra = options.ExtraServices;
            if (extra != null)
            {
                for (int i = 0; i < extra.Count; i++)
                {
                    services.Add(extra[i]);
                }
            }

            services.Add(_runControl);
            services.Add(_engine);
            services.Add(_engine.PasteQueue);
            services.Add(dapSession);
            services.Add(consoleAttach);
            _terminal = new EmulatedConsoleTerminal(_engine, consoleAttach, _sink);
            services.Add(_terminal);
            if (startSettings != null)
            {
                services.Add(startSettings);
            }

            _boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = options.OutputSink,
                Prompter = options.Prompter,
                InteractiveHelp = options.Help,
                DisplaySurface = options.DisplaySurface,
                LogBridge = options.LogBridge,
                ExitRequested = options.ExitRequested,
                ExtraServices = services,

                // A command that needs the machine thread and arrives without the engine lock (typed
                // on the window thread) runs inside Engine.Invoke; one that already holds it (an MCP
                // call, the engine thread itself) runs inline.
                IsOnMachineThread = _engine.IsMachineLockHeldByCaller,
                RunOnMachineThread = action => _engine.Invoke(() => action()),
            });

            if (options.Help != null)
            {
                options.Help.Index = new RetroCore.Commands.Help.HelpIndex(_boot.Registry);
                options.Help.History = _boot.Services.Get<RetroCore.Commands.History.TypedCommandHistory>();
            }

            // Wire the DAP session's run-control events to the engine's auto-run
            // flag. Without this, an IDE's "continue" would clear the CPU's
            // StopMode but the engine would still not run the machine, because
            // machine.create (or the WaitForClient pause on attach) left auto-run
            // off. Symmetric for "pause".
            dapSession.MachineHost = new EngineDapHost(_engine);
            dapSession.RunRequested += () => _runControl.SetAutoRun(true);
            dapSession.PauseRequested += () => _runControl.SetAutoRun(false);

            _commandLine = new ConsoleCommandLineServer(
                _engine,
                new Session.DispatcherHostCommandRunner(_boot.Dispatcher, _boot.Context),
                _sink);

            _boot.Session.OnAttached += HandleSessionAttached;
            _boot.Session.OnDetached += HandleSessionDetached;
        }

        /// <summary>
        /// Gets the engine that runs the machine.
        /// </summary>
        /// <value>
        /// The engine; its frames, input queue, game pad inbox and sound pump are what the program
        /// reads and writes.
        /// </value>
        public EmulationEngine Engine
        {
            get { return _engine; }
        }

        /// <summary>
        /// Gets the run and speed switch, the same one machine.run, machine.pause and machine.speed use.
        /// </summary>
        /// <value>
        /// The run control bound to <see cref="Engine"/>.
        /// </value>
        public EngineRunControl RunControl
        {
            get { return _runControl; }
        }

        /// <summary>
        /// Gets the emulated terminal on the machine's console: its engine has the terminal's screen
        /// and keyboard while one is connected.
        /// </summary>
        /// <value>
        /// The holder; it has no terminal until the settings or <c>console.terminal</c> ask for one.
        /// </value>
        public EmulatedConsoleTerminal Terminal
        {
            get { return _terminal; }
        }

        /// <summary>
        /// Gets the command stack: dispatcher, session, script host and context.
        /// </summary>
        /// <value>
        /// The bootstrap result built in the constructor.
        /// </value>
        public CliBootstrapResult Boot
        {
            get { return _boot; }
        }

        /// <summary>
        /// Starts the engine thread and its watchdog. Does nothing when already started.
        /// </summary>
        public void Start()
        {
            _engine.Start();

            // A machine already attached before the hook could see it (none today, but the order
            // must not matter) is attached to the engine now.
            if (_boot.Session.Current is MachineBase machine && !ReferenceEquals(_engine.CurrentMachine, machine))
            {
                HandleSessionAttached(machine, _boot.Session.CurrentEntry);
            }
        }

        /// <summary>
        /// Runs one command line through the shared dispatcher, on the calling thread.
        /// </summary>
        /// <remarks>
        /// A failed or unknown command is written to the output as an error: the dispatcher only
        /// reports it in its result, so without this a typo printed nothing. Afterwards the engine
        /// reads the machine's displays again, because a command (machine.start with options)
        /// can change which screen chip the machine shows.
        /// </remarks>
        /// <param name="commandLine">
        /// The command text, for example <c>machine.start sun3</c>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the command succeeded.
        /// </returns>
        public bool RunCommand(string commandLine)
        {
            RetroCore.Commands.Abstractions.ICommandResult result = _boot.Dispatcher.InvokeText(commandLine, _boot.Context);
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
        /// Puts the cli_run, cli_commands and cli_output tools on an MCP server, running every
        /// command under the engine lock.
        /// </summary>
        /// <param name="server">
        /// The MCP server; started or not.
        /// </param>
        /// <param name="outputReader">
        /// What cli_output reads: the program's recent output lines.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="server"/> or <paramref name="outputReader"/> is null.
        /// </exception>
        public void RegisterMcp(McpServer server, McpOutputReader outputReader)
        {
            if (server == null) throw new ArgumentNullException(nameof(server));
            if (outputReader == null) throw new ArgumentNullException(nameof(outputReader));

            CliMcpBridge.Register(
                server,
                _boot.Dispatcher,
                _boot.Context,
                marshaller: action => _engine.Invoke(() => action()),
                outputReader: outputReader);
        }

        /// <summary>
        /// Saves the machine's battery-backed memory, takes it out of the session and stops the engine.
        /// </summary>
        /// <remarks>
        /// The machine leaves the session as on machine.stop: disposed, its media closed, so a
        /// compressed volume left open can be read at the next start.
        /// </remarks>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            // Only what changed is written: a program that changed nothing must not put its older
            // memory over what another program saved meanwhile.
            MachineBase? machine = _engine.CurrentMachine;
            if (machine != null)
            {
                _engine.Invoke(() => machine.SaveNonVolatileMemory());
            }

            _engine.Stop();
            _boot.Session.Detach();
            _engine.Dispose();
        }

        /// <summary>
        /// Attaches a machine the session attached to the engine, with its console stand-in.
        /// </summary>
        /// <param name="machine">
        /// The machine the session attached.
        /// </param>
        /// <param name="entry">
        /// Its catalogue entry, or null.
        /// </param>
        private void HandleSessionAttached(object machine, MachineCatalogueEntry? entry)
        {
            if (machine is not MachineBase machineBase)
            {
                return;
            }

            // AttachMachine also registers the machine's character devices and activity lights.
            _engine.AttachMachine(machineBase);

            // --console-log <file>: the main console's text goes to the file from here, before the
            // first instruction, so the first line of a boot is in it. The same command a person
            // would type; what it answers, also when the file cannot be opened, is shown. It must
            // come after AttachMachine: only then can the console be watched.
            if (_consoleLogLine != null)
            {
                _boot.Dispatcher.InvokeText(_consoleLogLine, _boot.Context);
            }

            // A machine with console ports but no picture (CP/M, ND-100, a Sun on ttya) gets a
            // terminal renderer on its primary console; the machine names that console itself
            // (IConsoleHost.PrimaryConsole or MachineBase.PrimaryConsolePort).
            _consoleAttach.OnMachineAttached(machineBase);

            // The renderer's surface stands in for the missing picture (the engine ignores it
            // when the machine has its own), and typed keys go to that console port.
            _engine.SetFallbackDisplay(_consoleAttach.CurrentSurface);
            _engine.SetFallbackConsole(_consoleAttach.CurrentConsole);

            // The emulated terminal its settings ask for goes on the console port next to it.
            _terminal.OnMachineAttached(machineBase);
            _commandLine.OnMachineAttached(machineBase);

            // A battery-backed laptop (the Commodore LCD) saves and resumes its whole session.
            if (machineBase is IPersistentSessionMachine persistent)
            {
                bool resumed = false;
                _engine.Invoke(() =>
                {
                    persistent.PersistStateAcrossSessions = true;
                    resumed = persistent.TryResumeSavedState();
                });
                _sink.WriteLine(resumed
                    ? "Resumed the previously-saved session from battery RAM."
                    : "No saved session: cold booting.");
            }

            OnMachineAttached?.Invoke(machineBase, entry);
        }

        /// <summary>
        /// Takes a machine the session detached out of the engine, saving what it must keep first.
        /// </summary>
        /// <param name="machine">
        /// The machine leaving.
        /// </param>
        /// <param name="entry">
        /// Its catalogue entry, or null.
        /// </param>
        private void HandleSessionDetached(object machine, MachineCatalogueEntry? entry)
        {
            if (machine is MachineBase leaving)
            {
                _engine.Invoke(() =>
                {
                    leaving.SaveNonVolatileMemory();

                    // The print job in progress ends (its files are written) and every controller
                    // port lets go, so nothing is held into the next machine.
                    _startSettings?.LetGo();
                });
            }

            // The emulated terminal goes first: its cable is still in the machine's port.
            _terminal.OnMachineDetached();
            _commandLine.OnMachineDetached();

            // Also closes every TCP, null and stdio transport put on the machine's ports, so a
            // machine.stop then machine.start does not leave a listener on the old port.
            int drained = _consoleAttach.OnMachineDetached();
            if (drained > 0)
            {
                _sink.WriteLine("[console] Detached " + drained + " transport(s) on machine stop.");
            }

            _engine.SetFallbackDisplay(null);
            _engine.SetFallbackConsole(null);
            _engine.SetInputConsole(null);
            _engine.DetachMachine();
            OnMachineDetached?.Invoke(machine);
        }
    }
}
