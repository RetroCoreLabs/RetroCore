//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Iec;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Catalogue;
using RetroCore.Hosting.Machines.Display;
using RetroCore.Hosting.Machines.Services;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Commands.Scripting.Interpreter;

namespace RetroCore.Hosting.Machines.Bootstrap
{
    /// <summary>
    /// Options supplied to <see cref="CliIntegrationBootstrap.Create"/>. Everything
    /// runner-specific (output sink, prompter, display surface, log bridge, exit
    /// callback, machine-path list) flows through here; the bootstrap handles
    /// every runner-agnostic step after that.
    /// </summary>
    public sealed class CliBootstrapOptions
    {
        /// <summary>Paths passed via <c>--machines-path</c>, in order. May be <see langword="null"/> or empty.</summary>
        public IReadOnlyList<string>? MachinesPaths { get; init; }

        /// <summary>
        /// Optional pre-built machine session to share with the runner. When supplied, the CLI drives the
        /// SAME session the host UI uses (so <c>machine.start</c> et al. act on the host's live engine);
        /// when <see langword="null"/>, the bootstrap creates its own default session. The browser host
        /// injects its WASM-safe session here so the embedded CLI and the GUI share one machine.
        /// </summary>
        public IMachineSession? Session { get; init; }

        /// <summary>
        /// Optional pre-built (already-scanned) machine catalogue to share with the runner. When
        /// <see langword="null"/>, the bootstrap creates and scans its own. The browser host injects its
        /// loaded-assembly catalogue here (the file-system scan does not work in the sandbox).
        /// </summary>
        public IMachineCatalogue? Catalogue { get; init; }

        /// <summary>Host-specific output sink — required.</summary>
        public ICommandOutputSink OutputSink { get; init; } = null!;

        /// <summary>Host-specific prompter — required.</summary>
        public ICommandPrompter Prompter { get; init; } = null!;

        /// <summary>Optional interactive-help browser. When supplied, <c>help</c> can open a rich picker.</summary>
        public IInteractiveHelp? InteractiveHelp { get; init; }

        /// <summary>Optional display surface. When <see langword="null"/>, <see cref="NullDisplaySurface"/> is used.</summary>
        public IDisplaySurface? DisplaySurface { get; init; }

        /// <summary>Optional log-bridge service. Registered in the service collection if supplied.</summary>
        public ILogBridge? LogBridge { get; init; }

        /// <summary>Optional callback fired by the built-in <c>exit</c> command.</summary>
        public CoreCommandModule.ExitRequestedHandler? ExitRequested { get; init; }

        /// <summary>
        /// Host-scoped services the runner wants visible to reflection-discovered
        /// command modules. Each entry is registered in the service container
        /// before the reflection scan, so a <c>[CommandModule]</c> with a
        /// constructor parameter of the matching type resolves automatically.
        /// Typical use: runner-owned state objects (input-mode toggle, window
        /// geometry, paste-queue reference) that one or more host-side command
        /// modules need to manipulate.
        /// </summary>
        public IReadOnlyList<object>? ExtraServices { get; init; }

        /// <summary>
        /// Optional: tells whether the calling thread is the machine thread now. A host whose
        /// machine runs on its own thread (the window app) supplies it together with
        /// <see cref="RunOnMachineThread"/>; then a command that needs the machine thread and is
        /// typed on another thread (the window app's console runs on the UI thread) is moved
        /// there. When null, every caller counts as the machine thread (retrocore-cli runs commands
        /// on the loop that also runs the CPU).
        /// </summary>
        public MachineThreadProbe? IsOnMachineThread { get; init; }

        /// <summary>
        /// Optional: runs an action on the machine thread (or under the machine lock) and returns
        /// when it has run. Used only when <see cref="IsOnMachineThread"/> says the caller is not
        /// on it; when null the action runs inline.
        /// </summary>
        public MachineThreadMarshaller? RunOnMachineThread { get; init; }
    }

    /// <summary>
    /// Tells whether the calling thread is the host's machine thread (or holds the machine lock).
    /// </summary>
    /// <returns>True on the machine thread.</returns>
    public delegate bool MachineThreadProbe();

    /// <summary>
    /// Runs an action on the host's machine thread (or under its machine lock) and returns when it
    /// has run.
    /// </summary>
    /// <param name="action">The work.</param>
    public delegate void MachineThreadMarshaller(MachineThreadAction action);

    /// <summary>
    /// Fully-wired Cli stack returned by <see cref="CliIntegrationBootstrap.Create"/>.
    /// The runner takes these references, runs optional startup work (machine
    /// selection, script), then enters its UI loop.
    /// </summary>
    public sealed class CliBootstrapResult
    {
        /// <summary>Runner-owned service container. Add more services before dispatching any command.</summary>
        public IRunnerServiceCollection Services { get; init; } = null!;

        /// <summary>Machine catalogue (already scanned once).</summary>
        public IMachineCatalogue Catalogue { get; init; } = null!;

        /// <summary>Shared machine session.</summary>
        public IMachineSession Session { get; init; } = null!;

        /// <summary>Command registry with every <c>[CommandModule]</c> discovered.</summary>
        public CommandRegistry Registry { get; init; } = null!;

        /// <summary>Dispatcher wired to the registry.</summary>
        public ICommandDispatcher Dispatcher { get; init; } = null!;

        /// <summary>Script host wired to the dispatcher + prompter.</summary>
        public ScriptHost ScriptHost { get; init; } = null!;

        /// <summary>Context bound to the registry. Its <see cref="ICommandContext.HostChanged"/> fires when the session attaches or detaches.</summary>
        public ICommandContext Context { get; init; } = null!;
    }

    /// <summary>Shared wiring helper for Cli host runners (console, SDL3, Avalonia).</summary>
    /// <remarks>
    /// Performs steps 2–7 of the startup flow documented in
    /// <c>DOCS/RetroCore.Hosting.Machines.Architecture.md</c>: builds the service container, catalogue,
    /// session, registry (with reflection discovery), dispatcher, script host, and built-in command
    /// modules; returns the fully-wired stack. Each runner calls this once at startup, then layers
    /// its UI loop on top.
    /// </remarks>
    public static class CliIntegrationBootstrap
    {
        /// <summary>Bootstrap the Cli stack.</summary>
        /// <param name="opts">Host-specific wiring options.</param>
        /// <returns>Fully-wired stack.</returns>
        public static CliBootstrapResult Create(CliBootstrapOptions opts)
        {
            if (opts == null) throw new ArgumentNullException(nameof(opts));
            if (opts.OutputSink == null) throw new ArgumentException("OutputSink is required", nameof(opts));
            if (opts.Prompter == null) throw new ArgumentException("Prompter is required", nameof(opts));

            IDisplaySurface displaySurface = opts.DisplaySurface ?? new NullDisplaySurface();

            // 1. Service container with host-specific sinks.
            RunnerServiceCollection services = new RunnerServiceCollection();
            services.Add(opts.OutputSink);
            services.Add(opts.Prompter);
            services.Add(displaySurface);
            if (opts.InteractiveHelp != null) services.Add(opts.InteractiveHelp);
            if (opts.LogBridge != null) services.Add(opts.LogBridge);
            // Runner-supplied extras — registered BEFORE the reflection scan so
            // command modules with matching constructor parameters resolve.
            // AddByRuntimeType keys each entry under its concrete type rather
            // than object; otherwise the generic Add<TService> (with TService
            // inferred as object here) would put everything under typeof(object)
            // and later lookups by the ctor's declared parameter type would
            // miss.
            if (opts.ExtraServices != null)
            {
                for (int i = 0; i < opts.ExtraServices.Count; i++)
                {
                    object svc = opts.ExtraServices[i];
                    if (svc != null) services.AddByRuntimeType(svc);
                }
            }

            // 2. Pre-load every DLL sitting next to the exe. Without this,
            //    .NET's lazy assembly loader skips referenced packages until
            //    a type is touched — so reflection discovery (step 7) and the
            //    catalogue scan (step 3) miss ProjectReference'd machines and
            //    command modules. With the pre-load, any DLL alongside the
            //    runner exe becomes visible to both passes.
            PreloadReferencedAssemblies();

            // 2b. Load every assembly the exe NAMES as bundled. In a single-file publish
            //     there are no DLL files beside the exe, so step 2 finds nothing and the
            //     machine gallery would be empty. See LoadBundledAssemblies.
            LoadBundledAssemblies(Assembly.GetEntryAssembly());

            // 3. Catalogue — use the runner-injected one (already scanned; e.g. the browser host's
            //    loaded-assembly catalogue) or create + scan a default. Rescan is idempotent.
            IMachineCatalogue catalogue = opts.Catalogue ?? MachineCatalogue.CreateDefault(opts.MachinesPaths);
            catalogue.Rescan();
            services.Add<IMachineCatalogue>(catalogue);

            // 3. Session — share the runner-injected session (so the CLI and the host UI drive the SAME
            //    engine) or create a default. Not attached yet; driven later via machine.start / Attach.
            IMachineSession session = opts.Session ?? new MachineSession();
            services.Add<IMachineSession>(session);

            // 3a. Per-attach machine-attachment-info service. The bootstrap
            //     owns a single mutable instance; it gets refreshed on every
            //     attach / detach so command handlers can ask "what's attached
            //     right now?" via ctx.Services.GetService(IMachineAttachmentInfo).
            //     Registered BEFORE the reflection scan so modules with a
            //     constructor parameter of this type resolve.
            MachineAttachmentInfo attachInfo = new MachineAttachmentInfo();
            services.Add<IMachineAttachmentInfo>(attachInfo);

            // 3b. ISoundMixer accessor — registered as a Func<> so command
            //     modules get the CURRENT mixer on every call. Returns
            //     attachInfo.SoundMixer, which is refreshed via reflection
            //     over the attached machine's properties / fields on every
            //     OnAttached. Cli.Abstractions is zero-dep, so we can't add
            //     a SoundMixer property to IMachineAttachmentInfo directly;
            //     the Func<> sidesteps that constraint cleanly.
            Func<ISoundMixer?> mixerAccessor = () => attachInfo.SoundMixer;
            services.AddByRuntimeType(mixerAccessor);

            // 4. Registry + context. BootstrapContext refreshes attachInfo
            //    and publishes capability tokens INTO its own State on every
            //    OnAttached/OnDetached BEFORE firing HostChanged — so the
            //    registry re-evaluates RequireCapabilities gates against the
            //    fresh state on the first attach (event handler ordering
            //    matters: a later-subscribed token publisher would race the
            //    HostChanged fire and lose).
            CommandRegistry registry = new CommandRegistry();
            BootstrapContext ctx = new BootstrapContext(opts.OutputSink, services, session, attachInfo, opts.IsOnMachineThread, opts.RunOnMachineThread);
            registry.BindContext(ctx);

            // 5. Dispatcher + scripting.
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            ScriptHost scriptHost = new ScriptHost(dispatcher, opts.Prompter);

            // 6. Built-ins — register canonical instances BEFORE reflection
            //    discovery so the discoverer skips them when it scans
            //    Cli.BuiltInCommands.dll. The runner's wiring (ExitRequested,
            //    InteractiveHelp, injected session / catalogue / surface) is the
            //    one that lives in the registry.
            registry.AddModule(new CoreCommandModule(
                registry,
                // 'exit' ends a running script at that line in every host (Ronny, 2026-12-11); what
                // else it does is the host's (retrocore-cli ends, the desktop app stays open).
                exitRequested: () =>
                {
                    scriptHost.StopRunningScripts();
                    opts.ExitRequested?.Invoke();
                },
                interactiveHelp: opts.InteractiveHelp));
            // console.terminal - only for a program that can run a terminal beside the machine. It also
            // knows which of the two pictures the user sees, so display.save asks it first.
            Console.EmulatedConsoleTerminal? emulatedTerminal = services.Get<Console.EmulatedConsoleTerminal>();
            if (emulatedTerminal != null)
            {
                emulatedTerminal.Catalogue = catalogue;
                registry.AddModule(new Console.ConsoleTerminalCommandModule(emulatedTerminal));
            }

            // display.* — pass BOTH optional host services. This is pre-registered, so the
            // reflection discoverer never sees the module and its longer constructors could not be
            // selected: the 2-arg form used here meant the active-display selector (which
            // multi-display head is blitted) and the rendered-display provider were both silently
            // dropped, and display.save refused a console-only machine whose screen was visible.
            registry.AddModule(new DisplayCommandModule(
                displaySurface,
                session,
                services.Get<IActiveDisplayProvider>(),
                (RetroCore.Abstractions.Chips.IRenderedDisplayProvider?)emulatedTerminal
                    ?? services.Get<RetroCore.Abstractions.Chips.IRenderedDisplayProvider>()));
            // MachineCommandModule: pre-register with the run-control gate when
            // the runner exposes one. Without this, the reflection discoverer
            // picks the 2-arg ctor (no gate) and `machine.create` cannot
            // actually pause the CPU — defeating the whole reason
            // machine.create exists (mount media before boot). Runners that
            // don't register IMachineRunControl still get a working module
            // via the 2-arg ctor — they just can't pre-mount before tick.
            IMachineRunControl? runControl = services.Get<IMachineRunControl>();
            // The host's saved settings and setups (the desktop app and retrocore-cli register a
            // Config.MachineStartSettings): every machine the machine.* commands attach then gets
            // its setup in use before its CPU runs, the same way in every program.
            IMachineSavedSettings? savedSettings = services.Get<IMachineSavedSettings>();
            registry.AddModule(new MachineCommandModule(session, catalogue, runControl, savedSettings));
            registry.AddModule(new FreeRomCommandModule(session,
                new RetroCore.Media.Catalogue.FreeRomDownloader(RetroCore.Media.Catalogue.HttpMediaCatalogueTransport.CreateObeyingRobotsTxt())));
            registry.AddModule(new ScriptCommandModule(scriptHost));
            // machine.setup.* - only for a host that keeps saved settings; never built by the scan,
            // which could not supply its settings.
            Config.MachineStartSettings? startSettings = services.Get<Config.MachineStartSettings>();
            if (startSettings != null)
            {
                registry.AddModule(new Config.MachineSetupCommandModule(session, startSettings, dispatcher));
            }
            registry.AddModule(new DiagnosticsCommandModule(registry));

            // DebugCommandModule is optional — only register when the runner
            // has supplied an IDapRequestSink (typically a DapDebugSession
            // passed via ExtraServices). Without a sink, we additionally
            // tell the reflection scan to skip the module's name so it
            // doesn't try to activate the unresolvable ctor and throw.
            // With a sink, pre-registering adds the name to the registry's
            // already-registered set and the reflection pass skips it the
            // same way.
            RetroCore.Debugger.Dap.Protocol.Transport.IDapRequestSink? dapSink =
                services.Get<RetroCore.Debugger.Dap.Protocol.Transport.IDapRequestSink>();
            System.Collections.Generic.HashSet<string> scanSkip =
                new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            scanSkip.Add("setup");
            scanSkip.Add(Console.ConsoleTerminalCommandModule.ModuleName);
            if (dapSink != null)
            {
                registry.AddModule(new DebugCommandModule(dapSink));
            }
            else
            {
                scanSkip.Add("debug");
            }

            // Same pre-registration pattern for the keyboard / background /
            // input modules. Each declares both a parameterless degraded-mode
            // ctor AND a service-injecting ctor; reflection's
            // ActivateModuleInstance prefers parameterless when present, so
            // without this block every kb.* / bg.* / input.* command lands
            // in degraded "Host did not register..." mode regardless of what
            // the runner put in ExtraServices. Pre-register the rich ctor
            // when its dependencies resolve, and skip the reflection-scan
            // duplicate by name. When dependencies are absent, fall through
            // to the reflection scan's parameterless build — so non-Sdl3
            // runners (plain console, headless tests) still get a working
            // degraded module instead of a hard failure.
            RetroCore.Machines.Base.PasteQueue? pasteQueue =
                services.Get<RetroCore.Machines.Base.PasteQueue>();
            IClipboardSource? clipboard = services.Get<IClipboardSource>();
            if (pasteQueue != null && clipboard != null)
            {
                registry.AddModule(new KeyboardCommandModule(session, pasteQueue, clipboard));
                scanSkip.Add("kb");
            }

            // mouse.* — scriptable pointer input (mouse.move / mouse.down / mouse.up / mouse.click). Needs
            // only the session; works against any IPointerInputMachine (Mac ADB, Atari ST IKBD, …) and reports
            // "no pointer input" otherwise. Registered explicitly so it gets the session (the reflection scan
            // would otherwise pick the degraded parameterless ctor).
            registry.AddModule(new MouseCommandModule(session));
            scanSkip.Add("mouse");

            // media.* — find software on the web archives the online sources give the attached
            // machine, download it and mount it. Needs the session to know which machine
            // is attached; registered explicitly so the reflection scan does not build it without one.
            // The catalogue goes in too, so media.pack can build every machine's indexes.
            registry.AddModule(new MediaCommandModule(session, RetroCore.Media.Catalogue.MediaCatalogueRegistry.CreateDefault(), catalogue, savedSettings));
            scanSkip.Add("media");

            // tape.* — the keys of the attached machine's cassette deck (play, stop, record, rewind, wind to the
            // end, move, status): what the tape row of the storage window does. Needs the session to find the
            // machine; registered explicitly so the reflection scan does not build it without one.
            registry.AddModule(new TapeCommandModule(session));
            scanSkip.Add("tape");

            // net.* — attach the machine's NIC to a host backend (pcap). Registered explicitly so it
            // gets the session (the reflection scan would otherwise pick the degraded parameterless ctor).
            registry.AddModule(new NetworkCommandModule(session));
            scanSkip.Add("net");

            // bus.* — the machine's bus traces (list, on/off, filter, dump, clear). Needs the session
            // to find the attached machine's buses; registered explicitly for the same reason as net.*.
            registry.AddModule(new BusCommandModule(session));
            scanSkip.Add("bus");

            // isa.* — the attached machine's ISA cards (slots, jumpers, serial ports, clashes) and the
            // cards it can build. Needs the session for the same reason as bus.*.
            registry.AddModule(new IsaCommandModule(session));
            scanSkip.Add("isa");

            // machine.scsi.* — the ready-made SCSI drives and the settings of a drive on the bus. Needs
            // the session for the same reason as isa.*.
            registry.AddModule(new ScsiCommandModule(session));
            scanSkip.Add("scsi");

            // history — the lines typed in this program. The programs add them where a typed line starts
            // (TypedHelp.RunTyped, the web page's RunCliCommand).
            RetroCore.Commands.History.TypedCommandHistory? typedLines = services.Get<RetroCore.Commands.History.TypedCommandHistory>();
            if (typedLines == null)
            {
                typedLines = new RetroCore.Commands.History.TypedCommandHistory();
                services.Add(typedLines);
            }
            registry.AddModule(new HistoryCommandModule(typedLines));
            scanSkip.Add("history");

            // disk.* — files on disk image files (floppy images and FAT partitions of hard-disk
            // images). Works without a machine; with one attached it refuses to change a disk the
            // machine has mounted, so it needs the session for the same reason as isa.*.
            registry.AddModule(new DiskFilesCommandModule(session));
            scanSkip.Add("disk");

            // console.auto-reply — type a reply into a machine console when it prints a text
            // (unattended boots and logins). The rules live on the attached machine, so it needs
            // the session; registered here so the desktop app and retrocore-cli both get it.
            registry.AddModule(new Console.ConsoleAutoReplyCommandModule(session));
            scanSkip.Add(Console.ConsoleAutoReplyCommandModule.ModuleName);

            // console.wait, console.tail, console.log — what a machine console printed, as text. The
            // console is the attached machine's, so the module needs the session.
            registry.AddModule(new Console.ConsoleTextCommandModule(session));
            scanSkip.Add(Console.ConsoleTextCommandModule.ModuleName);

            // controller.* — the game pads the program sees and the virtual pads scripts, tests and
            // MCP drive. The virtual pads write into the program's own pad inbox, so the host puts
            // its VirtualGamepads in ExtraServices; without one the module says it has no inbox.
            // Registered explicitly for the same reason as net.* (the scan would pick the
            // parameterless ctor).
            registry.AddModule(new ControllerCommandModule(
                services.Get<RetroCore.Abstractions.Controllers.VirtualGamepads>()));
            scanSkip.Add("controller");

            BackgroundVisibilityState? bgState = services.Get<BackgroundVisibilityState>();
            if (bgState != null)
            {
                registry.AddModule(new BackgroundCommandModule(bgState));
                scanSkip.Add("bg");
            }

            InputModeState? inputState = services.Get<InputModeState>();
            if (inputState != null)
            {
                registry.AddModule(new InputCommandModule(inputState));
                scanSkip.Add("input");
            }

            // host.* — key injection / overlay / window capture. Same pre-register pattern and for
            // the same reason: ActivateModuleInstance prefers a parameterless ctor unconditionally,
            // so without this the reflection scan would build the DEGRADED HostDebugCommandModule
            // even on a host that supplies all three services, and every host.* command would
            // report "not supported" on a host where it works perfectly well.
            Abstractions.IHostKeyInjector? hostKeys = services.Get<Abstractions.IHostKeyInjector>();
            Abstractions.IHostOverlay? hostOverlay = services.Get<Abstractions.IHostOverlay>();
            Abstractions.IHostScreenshot? hostShot = services.Get<Abstractions.IHostScreenshot>();
            if (hostKeys != null && hostOverlay != null && hostShot != null)
            {
                registry.AddModule(new HostControl.HostDebugCommandModule(hostKeys, hostOverlay, hostShot));
                scanSkip.Add("host");
            }

            // audio.* — the host sound devices behind the machine's MIDI port and sound input.
            // Shared by both hosts: MIDI out goes through the Windows MIDI service unless the host
            // (or a test) puts its own IHostMidiOutputs in ExtraServices; recording devices come
            // from the host's IHostAudioInputs (none: the host cannot record). Nothing is opened
            // until audio.midi.out or audio.input chooses a device. Subscribed after the
            // BootstrapContext, so the chip snapshot is fresh when the ports are looked up.
            Audio.HostAudioPorts hostAudio = new Audio.HostAudioPorts(
                services.Get<IHostMidiOutputs>() ?? new Audio.WinMmMidiOutputs(),
                services.Get<IHostAudioInputs>());
            services.Add(hostAudio);
            session.OnAttached += (machine, _) =>
            {
                hostAudio.Attach(machine, attachInfo.AllChips, out string? audioProblem);
                if (audioProblem != null) opts.OutputSink.WriteError("[audio] " + audioProblem);
            };
            session.OnDetached += (_, _) => hostAudio.Detach();
            // The guest switching its machine off (IGuestPowerOff): one watcher for both hosts,
            // which take its request on their own thread and power the machine off.
            services.Add(new Session.GuestPowerOffWatcher(session));
            // The memory limit: one check for both hosts. Not running until the host starts it, so
            // a test host is never paused by it. A MemoryLimitMonitor in ExtraServices (a test's,
            // with a made-up reading) is used instead of the real one.
            Session.MemoryLimitGuard memoryGuard = new Session.MemoryLimitGuard(
                services.Get<RetroCore.Common.Memory.MemoryLimitMonitor>()
                    ?? new RetroCore.Common.Memory.MemoryLimitMonitor(),
                session,
                runControl,
                opts.OutputSink);
            services.Add(memoryGuard);
            registry.AddModule(new Session.MemoryLimitCommandModule(memoryGuard.Monitor));
            scanSkip.Add(Session.MemoryLimitCommandModule.ModuleName);
            // storage / storage.move / storage.home: where RetroCore keeps its files and moving the
            // home. One module for both hosts and MCP; the same work as Settings > Storage (RetroCoreHome).
            registry.AddModule(new Config.StorageCommandModule());
            scanSkip.Add(Config.StorageCommandModule.ModuleName);
            // machine.export / machine.import: one machine folder as one file and back. One module
            // for both hosts and MCP; the same work as File > Export / Import machine (MachineArchive).
            registry.AddModule(new Config.MachineArchiveCommandModule());
            scanSkip.Add(Config.MachineArchiveCommandModule.ModuleName);
            // Mouse capture (TODO item 16): one object for both hosts and the mouse.capture
            // command; each host plugs in how it holds its pointer.
            Input.PointerCapture pointerCapture = new Input.PointerCapture();
            services.Add(pointerCapture);
            session.OnAttached += (_, entry) => pointerCapture.MachineChanged(entry?.Id);
            session.OnDetached += (_, _) => pointerCapture.MachineChanged(null);
            registry.AddModule(new Input.MouseCaptureCommandModule(pointerCapture));
            scanSkip.Add("mouse.capture");
            // panel.* - the attached machine's operator panel keys and lamps (IOperatorPanelMachine).
            // One module for both hosts; the window app's Operator panel strip runs panel.press too.
            registry.AddModule(new Panel.OperatorPanelCommandModule());
            scanSkip.Add("panel");
            // ui.* - the window's side panel, machine list, settings and theme. A host with a window
            // puts a ShellWindowSource in ExtraServices; without one the commands say so.
            registry.AddModule(new Shell.UiCommandModule(catalogue));
            scanSkip.Add("ui");
            registry.AddModule(new Audio.AudioCommandModule(hostAudio));
            scanSkip.Add("audio");
            // A guest that asks the host to run one of these commands (IHostCommandMachine: the
            // S/370's DIAGNOSE 8). One runner for both hosts, on this dispatcher and context, given
            // to each such machine when it is attached and taken away when it is detached.
            Session.DispatcherHostCommandRunner.Connect(session, dispatcher, ctx);

            // 7. Reflection scan of every loaded assembly — machine DLLs and user
            //    packages contribute their command modules here. DiscoverFromAssembly
            //    skips names that are already registered, so the built-ins we just
            //    added aren't duplicated.
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                registry.DiscoverFromAssembly(loaded[i], services, scanSkip);
            }

            // 8. Runtime completion providers for parameters whose valid values are
            //    only known at runtime (the attached machine, the live catalogue, the
            //    active command set) — a compile-time [Arg] attribute cannot express
            //    these. Every catalogue-driven host inherits them through the bootstrap.
            RegisterBuiltInCompletions(dispatcher, registry, catalogue);

            return new CliBootstrapResult
            {
                Services = services,
                Catalogue = catalogue,
                Session = session,
                Registry = registry,
                Dispatcher = dispatcher,
                ScriptHost = scriptHost,
                Context = ctx,
            };
        }

        /// <summary>
        /// Register the built-in runtime completion providers on <paramref name="dispatcher"/>:
        /// the <c>help</c> argument (active command paths), the <c>machine.iec.attach</c>
        /// kind (the attached machine's IEC device catalogue), and the machine-id
        /// argument of <c>machine.start</c> / <c>machine.create</c> / <c>machine.switch</c>
        /// (the live machine catalogue).
        /// </summary>
        /// <param name="dispatcher">The dispatcher to register providers on.</param>
        /// <param name="registry">The command registry (source of active command paths).</param>
        /// <param name="catalogue">The machine catalogue (source of machine ids).</param>
        private static void RegisterBuiltInCompletions(
            CommandDispatcher dispatcher, CommandRegistry registry, IMachineCatalogue catalogue)
        {
            // help <command> — complete against every ACTIVE command path by prefix.
            dispatcher.RegisterCompletion("help", "command",
                (c, partial) => registry.SuggestCommandNamesByPrefix(partial ?? string.Empty, 50));

            // machine.iec.attach <device> <kind> — complete <kind> from the attached
            // machine's own catalogue (C64 excludes lle1571, C128 includes it, etc.),
            // so the offered kinds always match what the live bus will accept.
            dispatcher.RegisterCompletion("machine.iec.attach", "kind", (c, partial) =>
            {
                List<string> result = new List<string>();
                if (c.Host is IIecBusMachine iec)
                {
                    IReadOnlyList<IecDeviceKindInfo> kinds = iec.AvailableIecKinds;
                    for (int i = 0; i < kinds.Count; i++)
                    {
                        string id = kinds[i].KindId;
                        if (string.IsNullOrEmpty(partial) || id.StartsWith(partial, StringComparison.OrdinalIgnoreCase))
                        {
                            result.Add(id);
                        }
                    }
                }
                return result;
            });

            // machine.start / machine.create / machine.switch <id> — complete the
            // catalogue id by prefix. One shared provider for all three commands.
            CompletionProvider idProvider = (c, partial) =>
            {
                List<string> ids = new List<string>();
                IReadOnlyList<MachineCatalogueEntry> entries = catalogue.Entries;
                for (int i = 0; i < entries.Count; i++)
                {
                    string id = entries[i].Id;
                    if (string.IsNullOrEmpty(partial) || id.StartsWith(partial, StringComparison.OrdinalIgnoreCase))
                    {
                        ids.Add(id);
                    }
                }
                return ids;
            };
            dispatcher.RegisterCompletion("machine.start", "id", idProvider);
            dispatcher.RegisterCompletion("machine.create", "id", idProvider);
            dispatcher.RegisterCompletion("machine.switch", "id", idProvider);
        }

        /// <summary>Eagerly loads every <c>*.dll</c> in <see cref="AppContext.BaseDirectory"/> that is not already in the AppDomain.</summary>
        /// <remarks>
        /// Closes the .NET lazy-load hole: a <c>ProjectReference</c> in a runner's csproj produces a
        /// copied DLL next to the exe, but nothing loads it into the AppDomain until a referenced type
        /// is touched. The Cli reflection scan runs at bootstrap and would miss those packages without
        /// this pre-load step.
        /// </remarks>
        private static void PreloadReferencedAssemblies()
        {
            string? baseDir = System.AppContext.BaseDirectory;
            if (string.IsNullOrEmpty(baseDir) || !System.IO.Directory.Exists(baseDir)) return;

            // Track what's already loaded so we don't re-`LoadFrom` the same file
            // (harmless but noisy).
            System.Collections.Generic.HashSet<string> loadedPaths =
                new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Assembly[] already = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < already.Length; i++)
            {
                string loc;
                try { loc = already[i].Location; } catch { continue; }
                if (!string.IsNullOrEmpty(loc)) loadedPaths.Add(loc);
            }

            string[] dlls;
            try { dlls = System.IO.Directory.GetFiles(baseDir!, "*.dll", System.IO.SearchOption.TopDirectoryOnly); }
            catch { return; }

            for (int i = 0; i < dlls.Length; i++)
            {
                string path = dlls[i];
                if (loadedPaths.Contains(path)) continue;
                try { Assembly.LoadFrom(path); }
                catch { /* native libs, analyzers, misc — ignore */ }
            }
        }

        /// <summary>Name of the assembly metadata key that lists one bundled assembly per entry.</summary>
        /// <remarks>Written by the <c>RecordBundledAssemblies</c> target in the RetroCore UI project file.</remarks>
        public const string BundledAssemblyMetadataKey = "RetroCore.BundledAssembly";

        /// <summary>
        /// Loads, by name, every assembly that <paramref name="entry"/> lists under
        /// <see cref="BundledAssemblyMetadataKey"/>, so the catalogue scan and the command-module
        /// scan see machines that live inside a single-file exe.
        /// </summary>
        /// <remarks>
        /// A single-file exe carries its DLLs inside itself: <see cref="PreloadReferencedAssemblies"/>
        /// finds no files, .NET loads a bundled DLL only on first use of one of its types, and the
        /// compiler drops a project reference no code touches from the metadata reference list.
        /// <see cref="Assembly.Load(AssemblyName)"/> by simple name resolves a bundled DLL and a
        /// loose one alike. A name that does not load is logged as an error, not hidden: it means a
        /// machine is missing from the gallery.
        /// </remarks>
        /// <param name="entry">The program's entry assembly, or <see langword="null"/> (then nothing is loaded).</param>
        /// <returns>The number of names that failed to load.</returns>
        public static int LoadBundledAssemblies(Assembly? entry)
        {
            if (entry == null) return 0;

            object[] attributes = entry.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false);
            int failures = 0;
            for (int i = 0; i < attributes.Length; i++)
            {
                AssemblyMetadataAttribute meta = (AssemblyMetadataAttribute)attributes[i];
                if (!string.Equals(meta.Key, BundledAssemblyMetadataKey, StringComparison.Ordinal)) continue;
                if (string.IsNullOrWhiteSpace(meta.Value)) continue;

                try
                {
                    Assembly.Load(new AssemblyName(meta.Value));
                }
                catch (Exception ex)
                {
                    failures++;
                    RetroCore.Common.Logger.Log("[CliIntegrationBootstrap] bundled assembly '"
                        + meta.Value + "' did not load: " + ex.Message,
                        RetroCore.Common.Logger.LogLevel.Error);
                }
            }
            return failures;
        }

        /// <summary>
        /// Context implementation used by <see cref="CliIntegrationBootstrap"/>.
        /// On every <see cref="IMachineSession.OnAttached"/> / <c>OnDetached</c>,
        /// refreshes the per-attach <see cref="IMachineAttachmentInfo"/>
        /// snapshot AND publishes capability tokens into its own
        /// <see cref="State"/> BEFORE firing <see cref="HostChanged"/>. Order
        /// matters: the registry's gate evaluator reads
        /// <c>ctx.State["chip:ISoundChip"]</c> etc. during
        /// <c>HostChanged</c>, so the snapshot must already be current.
        /// </summary>
        private sealed class BootstrapContext : ICommandContext
        {
            private readonly ICommandOutputSink _output;
            private readonly IRunnerServiceCollection _services;
            private readonly IMachineSession _session;
            private readonly Dictionary<string, object?> _state;
            private readonly MachineAttachmentInfo _attachInfo;
            private readonly MachineThreadProbe? _probe;
            private readonly MachineThreadMarshaller? _marshaller;

            public BootstrapContext(
                ICommandOutputSink output,
                IRunnerServiceCollection services,
                IMachineSession session,
                MachineAttachmentInfo attachInfo,
                MachineThreadProbe? probe,
                MachineThreadMarshaller? marshaller)
            {
                _probe = probe;
                _marshaller = marshaller;
                _output = output;
                _services = services;
                _session = session;
                _attachInfo = attachInfo;
                _state = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                session.OnAttached += HandleAttached;
                session.OnDetached += HandleDetached;
            }

            public object? Host => _session.Current;
            public ICommandOutputSink Output => _output;
            public IDictionary<string, object?> State => _state;
            public IServiceProvider Services => _services;
            // Without a probe every caller counts as the machine thread (retrocore-cli runs its
            // commands on the loop that runs the CPU). The window app gives a probe and a
            // marshaller, so a command typed in its console (UI thread) that needs the machine
            // thread runs under the engine's machine lock instead of beside a running CPU slice.
            public bool IsOnMachineThread => _probe == null || _probe();
            public event ContextChanged? HostChanged;

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                if (_marshaller == null)
                {
                    action();
                    return;
                }

                _marshaller(action);
            }

            private void HandleAttached(object machine, MachineCatalogueEntry? entry)
            {
                _attachInfo.Refresh(machine as RetroCore.Machines.Base.MachineBase);
                CapabilityTokens.PublishToState(_state, _attachInfo);

                ContextChanged? h = HostChanged;
                if (h != null) h(this, this);
            }

            private void HandleDetached(object machine, MachineCatalogueEntry? entry)
            {
                _attachInfo.Refresh(null);
                CapabilityTokens.PublishToState(_state, _attachInfo);

                ContextChanged? h = HostChanged;
                if (h != null) h(this, this);
            }
        }
    }
}
