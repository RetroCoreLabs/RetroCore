//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using RetroCore.Abstractions.Paths;
using RetroCore.Buses.Econet;
using RetroCore.Buses.Econet.Aun;
using RetroCore.Hosting;
using RetroCore.Hosting.Drop;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.Hosting.Config;
using RetroCore.Desktop.ViewModels;
using AbsHostKey = RetroCore.Abstractions.Input.HostKey;
// Alias so the (singular) emulation KeyModifier is usable without importing the whole namespace,
// which would clash with Avalonia.Input.KeyModifiers used by the key handlers.
using AbsKeyModifier = RetroCore.Abstractions.Input.KeyModifier;
// The new MVVM + Dock DAP debugger window (replaces the legacy code-behind DebuggerWindow). Aliased to
// disambiguate from the legacy RetroCore.Desktop.DebuggerWindow still present during cutover.
using DapDebuggerWindow = RetroCore.Desktop.Debugger.Views.DebuggerWindow;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The application's main window: menu, machine display surface, and status bar.
    /// </summary>
    /// <remarks>
    /// The window opens with no machine running (only <c>--machine &lt;id&gt;</c> starts one at
    /// launch); the user picks one from the Machine menu or the Machine Gallery.
    /// </remarks>
    public partial class MainWindow : Window, IShellInteraction
    {
        // True while the terminal tabs are being made again.
        private bool _buildingTerminalTabs;

        /// <summary>
        /// The catalogue id of the machine that is powered off (selected, built, not run), or
        /// <c>null</c> while it runs or when no machine is selected.
        /// </summary>
        private string? _poweredOffMachineId;

        /// <summary>The line shown in the screen area and status bar while no machine is running.</summary>
        public const string NoMachineText = "No machine running - choose one from the Machine menu or the Machine Gallery.";

        /// <summary>The end of the screen line while the selected machine is powered off, after its name.</summary>
        public const string PoweredOffSuffix = " is powered off - Power On starts it.";

        /// <summary>The composition root owning the engine and command stack.</summary>
        private readonly RetroCoreHost _host;

        /// <summary>Layered, cross-platform persisted configuration (global + per-machine).</summary>
        private readonly RetroCoreConfigService _config = new RetroCoreConfigService();

        /// <summary>
        /// The folder rule for battery-backed memory this window put in place (the shared start
        /// path's, <see cref="RetroCore.Hosting.Machines.Config.MachineStartSettings.NvramFolderFor"/>),
        /// so it is taken away again only by this window.
        /// </summary>
        private readonly MachineBase.NvramDirectoryResolver _nvramFolders;

        /// <summary>The active Econet UDP link for the current machine, or <c>null</c> when not joined.</summary>
        private EconetUdpLink? _econetLink;

        /// <summary>The shell view model: owns the dock layout + panel view models and the bound chrome state.</summary>
        private readonly MainWindowViewModel _vm;

        /// <summary>
        /// The main display tab's title when the machine has one screen; the same text the display
        /// panel is created with.
        /// </summary>
        private const string MainScreenTitle = "Display";

        /// <summary>
        /// The machine display control, owned by <see cref="MainWindowViewModel.DisplayPanel"/>.
        /// Exposed as a passthrough so the window-level keyboard / focus handlers keep routing to it
        /// unchanged — the render path lives entirely inside the control.
        /// </summary>
        private EmulatorDisplayControl _display
        {
            get { return _vm.DisplayPanel.Display; }
        }

        /// <summary>
        /// The display control, for tests that need to ask about pointer state.
        /// </summary>
        /// <value>
        /// The same control the private accessor returns.
        /// </value>
        /// <remarks>
        /// Exposed rather than making the accessor public, so production code keeps going through
        /// the window and only the tests reach in.
        /// </remarks>
        /// <summary>
        /// The emulation engine, for tests that need to ask what machine is attached.
        /// </summary>
        /// <value>
        /// The window's own engine.
        /// </value>
        /// <remarks>
        /// Exposed so an end-to-end test can watch the real machine while driving the real UI,
        /// rather than reaching around the window and building its own host.
        /// </remarks>
        public RetroCore.Hosting.EmulationEngine EngineForTests
        {
            get { return _host.Engine; }
        }

        /// <summary>
        /// Sends another window's keys through this window's key handler, for tests that host
        /// the display control in a window of their own.
        /// </summary>
        /// <param name="other">The other window.</param>
        public void RouteKeysFromForTests(Window other)
        {
            RouteKeysFrom(other);
        }

        /// <summary>
        /// Gets the display control, for tests.
        /// </summary>
        public EmulatorDisplayControl DisplayForTests
        {
            get { return _display; }
        }

        /// <summary>
        /// The window's host, for tests that drive it with console commands.
        /// </summary>
        /// <value>
        /// The window's own host.
        /// </value>
        /// <remarks>
        /// A machine attached by command (machine.create, as the console and MCP do) is a
        /// different route from the window's own Machine menu; tests use this to take that route.
        /// </remarks>
        public Hosting.RetroCoreHost HostForTests
        {
            get { return _host; }
        }

        /// <summary>Does what the status timer does; the timer never fires under the tests' headless clock.</summary>
        public void StatusTickForTests() => OnStatusTick(null, EventArgs.Empty);

        /// <summary>
        /// Gets a value indicating whether the keys typed in this window go to an emulated terminal, for the tests.
        /// </summary>
        public bool TerminalTakesKeysForTests => _display.TerminalInFront;

        /// <summary>The on-screen virtual keyboard window while open, or <c>null</c> when closed.</summary>
        private VirtualKeyboardWindow? _virtualKeyboardWindow;

        /// <summary>The machine About page, when open.</summary>
        private MachineHelpWindow? _machineHelpWindow;
        private CommandHelpWindow? _commandHelpWindow;
        private LicencesWindow? _licencesWindow;

        /// <summary>The log-message window while open, or <c>null</c> when closed.</summary>
        private LogWindow? _logWindow;
        private SpeedWindow? _speedWindow;

        /// <summary>
        /// The chip inspector window while open, or <c>null</c> when closed (single instance).
        /// </summary>
        private ChipInspectorWindow? _chipInspectorWindow;

        /// <summary>
        /// The memory map window while open, or <c>null</c> when closed (single instance).
        /// </summary>
        private MemoryMapWindow? _memoryMapWindow;

        /// <summary>
        /// The bus activity window while open, or <c>null</c> when closed (single instance).
        /// </summary>
        private BusActivityWindow? _busActivityWindow;

        /// <summary>
        /// The window with the transfers of the IEC bus while open, or <c>null</c> when closed (single instance).
        /// </summary>
        private IecBusWindow? _iecBusWindow;

        /// <summary>The IEC devices window while open, or <c>null</c> when closed (single instance).</summary>
        private IecDevicesWindow? _iecDevicesWindow;

        /// <summary>
        /// The MMU inspector window while open, or <c>null</c> when closed (single instance).
        /// </summary>
        private MmuInspectorWindow? _mmuInspectorWindow;

        /// <summary>Indicator-lamp ids of the open virtual keyboard, polled each status tick.</summary>
        private string[] _indicatorIds = System.Array.Empty<string>();

        /// <summary>Open secondary-display windows for the current multi-display machine (C128 VDC etc.).</summary>
        private readonly System.Collections.Generic.List<SecondaryDisplayWindow> _secondaryWindows = new System.Collections.Generic.List<SecondaryDisplayWindow>();

        /// <summary>The pictures of the extra screens now shown, to see when they are another machine's.</summary>
        private readonly System.Collections.Generic.List<RetroCore.Hosting.FrameBufferExchange> _extraScreens = new System.Collections.Generic.List<RetroCore.Hosting.FrameBufferExchange>();

        /// <summary>Whether the extra screens now shown are tabs; else windows.</summary>
        private bool _extraScreensAreTabs;

        /// <summary>Status-bar device-activity LEDs (drives + serial), fed by the machine's hub on the status timer.</summary>
        private readonly Controls.DeviceActivityLedBar _deviceLeds = new Controls.DeviceActivityLedBar();

        /// <summary>The Operator panel strip in the toolbar: keys and lamps of the attached machine.</summary>
        private readonly Controls.OperatorPanelStrip _operatorPanel = new Controls.OperatorPanelStrip();

        /// <summary>The drawn operator panel window while it is open.</summary>
        private OperatorPanelWindow? _operatorPanelWindow;

        /// <summary>
        /// Set when panel.window ran before this window was shown (a --script runs while the window
        /// is being built): the panel opens once this window has opened.
        /// </summary>
        private bool _operatorPanelWindowWanted;

        /// <summary>The new MVVM+Dock DAP debugger window while open, or <c>null</c> when closed (single instance).</summary>
        private DapDebuggerWindow? _debuggerWindow;

        /// <summary>The embedded command console, owned by <see cref="MainWindowViewModel.ConsolePanel"/>.</summary>
        private ConsoleControl _console
        {
            get { return _vm.ConsolePanel.Console; }
        }

        /// <summary>The Joysticks window (game pads plugged in, controller port settings) while open, or <c>null</c>.</summary>
        private JoystickWindow? _joystickWindow;

        /// <summary>The audio (volume/mute) window while open, or <c>null</c>.</summary>
        private AudioWindow? _audioWindow;

        /// <summary>The per-machine ROM-slot configuration window while open, or <c>null</c>.</summary>
        private RomConfigWindow? _romConfigWindow;

        /// <summary>The generic per-machine config window while open, or <c>null</c>.</summary>
        private MachineConfigWindow? _machineConfigWindow;

        /// <summary>The Econet config window while open, or <c>null</c>.</summary>
        private EconetConfigWindow? _econetConfigWindow;

        /// <summary>Slow UI timer for status indicators (paste progress, later disk LEDs).</summary>
        private readonly DispatcherTimer _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };

        /// <summary>True once "save changes?" was answered on closing, so the second close goes through.</summary>
        private bool _closeAnswered;

        /// <summary>True when the user chose File > Exit, a close from code that still asks "save changes?".</summary>
        private bool _exitRequested;

        /// <summary>The setup the settings window is putting in use in the save under way, or null.</summary>
        private string? _setupSwitchName;

        /// <summary>Whether putting that setup in use changes anything a restart picks up.</summary>
        private bool _setupSwitchNeedsRestart;

        /// <summary>Why the last machine asked for did not start, or null when it did.</summary>
        private string? _startRefusal;

        /// <summary>Whether the settings window's pages were edited after that setup was loaded into it.</summary>
        private bool _setupSwitchEdited;

        /// <summary>
        /// The machine gallery's filters, kept while the program runs so the gallery opens again the
        /// way it was left; in memory only, never saved to a file.
        /// </summary>
        private readonly GalleryFilters _galleryFilters = new GalleryFilters();

        /// <summary>
        /// Initializes the window and wires the engine to the display. No machine is started unless
        /// one was named with <c>--machine</c> on the command line.
        /// </summary>
        public MainWindow()
            : this(Program.StartupMachineId, Program.StartupScript, Program.StartupLog.Options)
        {
        }

        /// <summary>
        /// Initializes the window and wires the engine to the display, starting the named machine
        /// (what <c>--machine &lt;id&gt;</c> does) or none, and running no start-up script.
        /// </summary>
        /// <param name="startupMachineId">
        /// The machine to start, or <c>null</c> to open the window with no machine running.
        /// </param>
        public MainWindow(string? startupMachineId)
            : this(startupMachineId, null, null)
        {
        }

        /// <summary>
        /// Initializes the window and wires the engine to the display, starting the named machine
        /// (what <c>--machine &lt;id&gt;</c> does) or none.
        /// </summary>
        /// <param name="startupMachineId">
        /// The machine to start, or <c>null</c> to open the window with no machine running.
        /// </param>
        /// <param name="startupScript">
        /// The CLI script to run once start-up is done (what <c>--script &lt;path&gt;</c> does), or
        /// <c>null</c> for none.
        /// </param>
        public MainWindow(string? startupMachineId, string? startupScript)
            : this(startupMachineId, startupScript, null)
        {
        }

        /// <summary>
        /// Initializes the window and wires the engine to the display, starting the named machine
        /// with everything the command line asks of it, or none.
        /// </summary>
        /// <param name="startupMachineId">
        /// The machine to start, or <c>null</c> to open the window with no machine running.
        /// </param>
        /// <param name="startupScript">
        /// The CLI script to run once start-up is done, or <c>null</c> for none.
        /// </param>
        /// <param name="startupOptions">
        /// What the command line asks of that machine (<c>--setup</c>, <c>--machine-args</c>, the
        /// Mac IIci options, <c>--dap-cpu</c>), or <c>null</c> for nothing.
        /// </param>
        public MainWindow(string? startupMachineId, string? startupScript, RetroCore.Hosting.Machines.Config.StartOptions? startupOptions)
        {
            InitializeComponent();

            // Restore the saved window size/position before the window is shown.
            ApplyWindowGeometry();
            ApplySidePanel();

            // Composition root, then the shell view model. The window itself is the
            // IShellInteraction the view-model commands drive (dialogs / not-yet-converted tool
            // windows / focus). The menu, toolbar and status bar bind to _vm — there is no
            // FindControl + Click wiring for the chrome any more.
            _host = new RetroCoreHost();
            _vm = new MainWindowViewModel(_host, this);

            // The settings commands (settings, settings.favourite, settings.speed), as in
            // retrocore-cli, but over this window's in-memory settings so its next save keeps
            // what they change.
            _host.AddCommandModule(new RetroCore.Hosting.Machines.Config.AppSettingsCommandModule(
                new Hosting.Config.WindowAppSettingsStore(_config, Themes.ThemeManager.Instance)));

            // Each machine setup has its own BIOS settings and network card address: a machine
            // reads and writes its battery-backed memory in the folder of the setup in use
            // (machine-setups-design.md). Set before the first machine is built, because a
            // machine restores that memory in its constructor. The shared start path (the same as
            // retrocore-cli's) works on this window's settings: every machine the machine.*
            // commands start gets its setup in use before its CPU runs.
            _host.StartSettings.Store = _config.Machines;
            _host.StartSettings.OlderControllers = OlderControllerSettings;
            _nvramFolders = _host.StartSettings.NvramFolderFor;
            MachineBase.NvramDirectoryForProgram = _nvramFolders;
            DataContext = _vm;

            // The console dock panel is this host's equivalent of the SDL overlay: while it is
            // shown, typing edits the CLI instead of reaching the machine. Bind it now that the
            // view model exists, so the host.overlay.* commands drive something real.
            _host.HostControl.BindOverlay(
                () => _vm.IsConsoleDockVisible,
                visible => _vm.SetConsoleDockVisible(visible));

            // Surface command output (especially errors) in the status bar — otherwise a failed
            // machine.switch / boot would fail silently.
            _host.Output.LineEmitted += OnHostOutput;

            // A machine attached or detached by any route (including console and MCP commands
            // such as machine.create) re-checks the toolbar: Disks, Cartridge, Keyboard and the
            // rest, and the disk activity lights. Posted, because the attach can happen on a
            // command thread.
            // The guest switched its machine off (IGuestPowerOff): told on the machine's thread,
            // carried out here on the UI thread, the same as the Power Off button.
            RetroCore.Hosting.Machines.Session.GuestPowerOffWatcher? guestPowerOff = _host.GuestPowerOff;
            if (guestPowerOff != null)
            {
                guestPowerOff.OnPowerOffDue += () => Dispatcher.UIThread.Post(OnGuestPowerOffDue);
            }
            _host.EmulatedTerminal.OnChanged += () => Dispatcher.UIThread.Post(() =>
            {
                RefreshTerminalTabsIfStale();
                ShowTerminalInFront();
            });
            _host.OnMachineChanged += () => Dispatcher.UIThread.Post(() =>
            {
                RefreshTerminalTabsIfStale();
                RefreshExtraScreensIfStale();
                RefreshMachineCapabilities();
                RefreshStorageLeds();
                ShowRunningMachine();
                _vm.ConsolePanel.ShowMachine(_host.Session);
                RefreshIecDevicesWindow();
            });
            _vm.ConsolePanel.ShowMachine(_host.Session);

            // Continue shows only while the machine is stopped or paused. The engine says when
            // that changes (pause, debugger, watchdog, fault), so the button follows at once.
            _host.Engine.OnRunStateChanged += running => Dispatcher.UIThread.Post(UpdatePoweredOffState);

            // Host the disk-activity LED bar in the status bar. This is a chrome rendering control
            // (imperative, like the display) so it stays code-hosted rather than data-bound.
            Border? ledHost = this.FindControl<Border>("LedHost");
            if (ledHost != null) { ledHost.Child = _deviceLeds; }

            // The Operator panel strip in the toolbar. A click runs the shared panel.press command,
            // the same command retrocore-cli, scripts and MCP use (house UI style guide: every UI
            // action is a command).
            Border? panelHost = this.FindControl<Border>("OperatorPanelHost");
            if (panelHost != null) { panelHost.Child = _operatorPanel; }
            _operatorPanel.KeyClicked += OnOperatorKeyClicked;
            _operatorPanel.PanelWindowRequested += OpenOperatorPanelWindow;

            // panel.window (typed, in a script, over MCP) does the same as View, Operator Panel and the PANEL button.
            _host.PanelWindowHandler = OpenPanelWindowCommand;

            // help typed in the console opens a window.
            _host.CommandHelpHandler = ShowCommandHelp;

            // Fill the Machine menu with one entry per discovered machine (catalogue-driven). The
            // generated items route through SwitchMachine (the IShellInteraction operation).
            PopulateMachineMenu();

            // The machine list in the side panel, and the window's own ui.* commands.
            BuildFrame();

            // The console control is owned by the console panel view-model and hosted by the dock;
            // the shell still wires it to the shared command dispatcher (it owns the dispatcher).
            _console.CommandEntered += OnConsoleCommand;
            // Tab completion via the shared command dispatcher (same source as the SDL host).
            _console.Completer = _host.GetCompletions;

            _statusTimer.Tick += OnStatusTick;
            _statusTimer.Start();

            // The game pads are read by the host's SDL3 pad thread into the engine's pad inbox
            // (RetroCoreHost), which is not the input ring: the ring keeps this UI thread as its
            // only producer.

            // Capture keyboard at the window level (tunnelling) so machine input works no matter
            // which child currently holds focus — a bare display Control does not reliably receive
            // keyboard events on its own. Pointer input stays on the control (it targets the
            // control under the cursor). When a text box (e.g. the future console) has focus we
            // leave its keys alone.
            AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
            AddHandler(KeyUpEvent, OnWindowKeyUp, RoutingStrategies.Tunnel);

            // While a serial-port terminal tab is in front, those same keys go to its port.
            _vm.Docking.OnFrontTerminalChanged += OnFrontTerminalChanged;

            // Say on screen when the machine has taken the pointer, and how to get it back.
            _display.PointerGrabChanged += OnPointerGrabChanged;
            // The shared mouse capture (TODO item 16): when the machine takes the mouse is the saved
            // choice, and Settings changes it at once.
            RetroCore.Hosting.Machines.Input.PointerCapture? pointerCapture = _host.PointerCapture;
            if (pointerCapture != null)
            {
                _display.UsePointerCapture(pointerCapture);
                _display.AttachedToVisualTree += OnScreenShown;
                pointerCapture.Take = Themes.ThemeManager.Instance.MouseTake;
                Themes.ThemeManager.Instance.MouseTakeChanged += OnMouseTakeChanged;
                Closed += (_, _) => Themes.ThemeManager.Instance.MouseTakeChanged -= OnMouseTakeChanged;
            }
            // TextInput carries the layout-correct character (Nordic, AltGr, dead keys) — the
            // machine keyboard relies on this, not on US-synthesized characters.
            AddHandler(TextInputEvent, OnWindowTextInput, RoutingStrategies.Tunnel);

            // Drag-and-drop: a file dropped onto the window auto-mounts/loads on the running machine
            // (disk/tape/cartridge by the machine's declared extensions; .txt is typed in).
            DragDrop.SetAllowDrop(this, true);
            AddHandler(DragDrop.DragOverEvent, OnDragOver);
            AddHandler(DragDrop.DropEvent, OnFileDrop);

            // Give the display keyboard focus once the window is shown.
            Opened += OnWindowOpened;

            // Keyboard handlers are window-level, so they only fire while THIS window is focused.
            // After using a tool window (Cartridge / Storage / Gallery / Virtual Keyboard), returning
            // to the main window must hand keyboard focus back to the machine display — otherwise
            // typing silently goes nowhere.
            Activated += OnWindowActivated;

            // Losing focus with a key held (Alt in Alt+Tab, most often) sends the key's release to
            // the other window, so the machine would hold the key for ever. Let go of every held
            // key when focus leaves.
            Deactivated += OnWindowDeactivated;

            // Boot a default machine so the pipeline is visible. Errors surface in the status bar
            // rather than being swallowed.
            try
            {
                // Move any settings written before configuration was split per model onto their
                // model, BEFORE anything reads them (the machine built below reads its setup, and
                // its first setup is made from these). Runs once; a later launch finds nothing to do.
                MigrateLegacyMachineConfigs();

                // Start NOTHING at launch (Ronny's decision, 2026-11-18): no machine and no window
                // opens by itself. Only --machine <id> on the command line starts a machine; the
                // last machine used is remembered for the Recent list but never booted from here.
                string? requested = startupMachineId;
                bool startupScriptRan = false;
                if (string.IsNullOrEmpty(requested))
                {
                    // First, so the line is there even if a later start-up step fails.
                    SetStatus(NoMachineText);
                    UpdateNoMachineText();
                    ApplyDapFromConfig();
                }
                else
                {
                    // --dap with --machine: the machine is left before its first instruction, so
                    // the startup script can load a program and a debugger can set breakpoints
                    // (the SDL host does the same). cpu.continue runs it.
                    bool holdForDebugger = Program.StartupDebugger != null;
                    // With what the command line asks of the machine (--setup, --machine-args, the
                    // Mac IIci options, --dap-cpu), as retrocore-cli does.
                    // --script runs inside, while the machine is still paused (as in retrocore-cli).
                    bool started = StartMachine(requested!, holdForDebugger, startupOptions, startupScript);
                    startupScriptRan = true;
                    if (started)
                    {
                        // A machine started with --machine goes on the Recent list like one picked
                        // in the gallery (Ronny, 2026-12-04).
                        _config.SetLastMachine(requested!);
                        _config.RecordMachineUsed(requested!);
                        RefreshMachineMenu();

                        // This runs before the window is on screen, and the help window needs its owner there.
                        Opened += (sender, e) => ShowHelpAtFirstStart(requested!);
                    }

                    // After the machine is attached: --dap with --machine tells its debug session
                    // to wait for a client.
                    ApplyDapFromConfig();
                }

                // Enable the machine-gated chrome commands, and compute the per-capability flags
                // that gate the cartridge/keyboard/audio/storage chrome. This drives the
                // [RelayCommand] CanExecute gating — the template the DAP capability flags reuse.
                RefreshMachineCapabilities();
                UpdateNoMachineText();

                // --script <path> without --machine: run it once start-up is done (it may start or
                // switch machines, mount media, set breakpoints, etc.). With --machine it ran while
                // the machine was paused, before it started.
                if (!startupScriptRan && !string.IsNullOrEmpty(startupScript))
                {
                    bool ok = _host.RunScript(startupScript);
                    RefreshScreens();
                    SetStatus(ok ? "Ran startup script." : "Startup script reported errors — see console.");
                }

                // The first-start note (the old Documents folder taken over as the data root, nothing copied) and
                // user theme files that could not be read: both said once, on the status line.
                string? homeNote = RetroCore.Hosting.Machines.Config.RetroCoreHome.Current?.StartNote;
                if (homeNote != null)
                {
                    SetStatus(homeNote);
                }
                IReadOnlyList<string> themeProblems = Themes.ThemeManager.Instance.UserThemeProblems;
                if (themeProblems.Count > 0)
                {
                    SetStatus("Some user themes could not be read and were skipped: " + string.Join("; ", themeProblems));
                }

                // Why the machine of the command line did not start (a --setup the board does not
                // have). Posted, because error lines reach the status line the same way (OnHostOutput):
                // the debugger's "port in use" would otherwise be written over it a moment later.
                if (_startRefusal != null)
                {
                    string refusal = _startRefusal;
                    Dispatcher.UIThread.Post(() => SetStatus("⚠ " + refusal));
                }

                // Last, so the later status lines above do not hide it.
                if (Program.StartupProblem != null)
                {
                    SetStatus(Program.StartupProblem);
                }
            }
            catch (Exception ex)
            {
                SetStatus("Start-up failed: " + ex.Message);
            }
        }

        /// <summary>
        /// Stops audio and the background emulation thread when the window closes.
        /// </summary>
        /// <param name="e">
        /// Close event data.
        /// </param>
        protected override void OnClosed(EventArgs e)
        {
            // Extra-screen windows, and screen tabs that may have been dragged out into windows.
            ClearScreens();

            // Persist the window geometry on the way out (audio / DAP / joysticks save on change).
            // The service owns the mutate-and-save; we only hand it the current frame.
            _config.SetWindow(Width, Height, Position.X, Position.Y, WindowState == WindowState.Maximized);
            CloseFrame();

            _host.Shutdown();

            // A running timer keeps the whole closed window, its host and its machine.
            _statusTimer.Stop();
            _mouseHintTimer?.Stop();
            _vm.DisplayPanel.StopRendering();
            _vm.Docking.ClearTerminalTabs();

            // The machines of this window kept their battery-backed memory in the setups of this
            // window's settings root; a machine built after it (another window in a test run) must
            // not write there.
            if (MachineBase.NvramDirectoryForProgram == _nvramFolders)
            {
                MachineBase.NvramDirectoryForProgram = null;
            }
            base.OnClosed(e);
        }

        /// <summary>
        /// Asks "save changes?" when the running machine's setup has changes that are not saved
        /// (Ronny's decision 2, 2026-11-18): settings changed or mounted disks since the setup was
        /// loaded. BIOS settings are saved by themselves and never asked about (Ronny, 2026-12-28);
        /// the last change is written when the machine stops. Before that, changes not saved in the Settings tab are
        /// asked about with "Save changes before closing?" (Ronny, 2026-12-03), and after it a running
        /// machine is asked about with "Stop ... and close?".
        /// </summary>
        /// <param name="e">
        /// Close event data; the close is held back while the question is open.
        /// </param>
        protected override void OnClosing(WindowClosingEventArgs e)
        {
            // Asked only when the user closes the program (the window's close button, or File >
            // Exit). A close from code (a test, or the close after the answer) goes through.
            if (!_closeAnswered && (!e.IsProgrammatic || _exitRequested))
            {
                // The Settings tab's changes not saved are asked about first, one question per
                // thing (Ronny, 2026-12-03); the answer closes again and the questions below follow.
                if (_settingsTab != null && _settingsTab.HasChanges)
                {
                    e.Cancel = true;
                    AskSettingsBeforeClosing();
                    return;
                }

                RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
                if (folder.IsValid && _config.Machines.HasUnsavedChanges(folder))
                {
                    e.Cancel = true;
                    string setup = _config.Machines.CurrentSetupName(folder);
                    QuestionWindow question = new QuestionWindow(
                        "Save changes?",
                        "The setup '" + setup + "' of " + folder.MachineId + " has changes that are not saved."
                            + (IsMachineRunning ? " " + RunningMachineName + " is running and stops when RetroCore closes." : string.Empty),
                        new[] { "Save them", "Throw them away", "Cancel" },
                        answer => OnCloseQuestionAnswered(folder, answer));
                    question.ShowDialog(this);
                    return;
                }

                // Closing while a machine runs always asks (house UI style guide, section 7; Ronny,
                // 2026-12-03), with RetroFrame's question: [Stop and close] [Cancel].
                if (IsMachineRunning)
                {
                    e.Cancel = true;
                    AskStopBeforeClosing();
                    return;
                }
            }
            base.OnClosing(e);
        }

        /// <summary>
        /// Acts on the answer to "save changes?" when the program closes.
        /// </summary>
        /// <param name="folder">The model whose setup has changes.</param>
        /// <param name="answer">0 = save them, 1 = throw them away, 2 = cancel.</param>
        private void OnCloseQuestionAnswered(RetroCore.Hosting.Machines.Config.MachineConfigKey folder, int answer)
        {
            if (answer == 0)
            {
                if (!_config.Machines.SaveSetup(folder, out string? problem))
                {
                    SetStatus(problem ?? "The setup could not be saved.");
                    return;
                }
            }
            else if (answer == 1)
            {
                _config.Machines.ThrowAwayChanges(folder);
            }
            else
            {
                _exitRequested = false;
                return;
            }
            _closeAnswered = true;
            Close();
        }

        /// <summary>
        /// Asks "Stop the machine and close?" and closes on Stop and close. Cancel, Esc or the
        /// question's X close nothing.
        /// </summary>
        private async void AskStopBeforeClosing()
        {
            bool stop = await RetroFrame.Avalonia.Controls.Dialogs.AskStopBeforeClosingAsync(this, "RetroCore", RunningMachineName);
            if (!stop)
            {
                _exitRequested = false;
                return;
            }
            _closeAnswered = true;
            Close();
        }

        /// <summary>
        /// Has the running machine write its battery-backed memory (BIOS settings) now, so a new
        /// setup made from it, or a comparison with another setup, has the last change.
        /// </summary>
        private void FlushRunningMachineNvram()
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            if (machine != null)
            {
                _host.Engine.Invoke(() => machine.SaveNonVolatileMemory(force: true));
            }
        }

        /// <summary>
        /// Resolves the current machine's config folder name, or <c>null</c> when no machine is booted.
        /// </summary>
        /// <returns>
        /// The machine folder name used for per-machine config, or <c>null</c>.
        /// </returns>

        /// <summary>
        /// Moves settings written before configuration was split per model onto their model.
        /// </summary>
        /// <remarks>
        /// Runs once, from the catalogue this host has already scanned, so no assembly is loaded
        /// to read a machine attribute again. See <see cref="MachineConfigMigration"/> for what
        /// happens to a folder shared by several models, where nothing records whose settings the
        /// old file holds.
        /// </remarks>
        private void MigrateLegacyMachineConfigs()
        {
            System.Collections.Generic.IReadOnlyList<RetroCore.Hosting.Abstractions.MachineCatalogueEntry> entries
                = _host.Catalogue.Entries;

            System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> byFolder =
                new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>(
                    System.StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < entries.Count; i++)
            {
                string folder = entries[i].FolderName;
                if (string.IsNullOrWhiteSpace(folder)) continue;
                if (!byFolder.TryGetValue(folder, out System.Collections.Generic.List<string>? ids))
                {
                    ids = new System.Collections.Generic.List<string>();
                    byFolder[folder] = ids;
                }
                ids.Add(entries[i].Id);
            }

            System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>> map =
                new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>(
                    System.StringComparer.OrdinalIgnoreCase);
            System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>.Enumerator e =
                byFolder.GetEnumerator();
            while (e.MoveNext()) map[e.Current.Key] = e.Current.Value;

            // The settings root of this window's settings, never the user's folder by another way:
            // a test run gives the window a temporary root, and this renames files in it.
            RetroCore.Hosting.Machines.Config.MachineConfigMigration.Run(_config.Machines.Root, map);
        }

        private RetroCore.Hosting.Machines.Config.MachineConfigKey CurrentMachineFolder()
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            if (machine == null) return default;

            // Folder AND model. Several machines share a folder because they share ROMs and disk
            // images — every Macintosh uses "Macintosh" — so the folder alone would give them one
            // settings file between them. See MachineConfigKey for what that cost.
            string folder = RetroCorePaths.GetMachineFolderName(machine.GetType());
            string id = _host.Session.CurrentEntry?.Id ?? machine.GetType().Name;
            return new RetroCore.Hosting.Machines.Config.MachineConfigKey(folder, id);
        }

        /// <summary>
        /// Applies the persisted, layered per-machine settings (audio + joystick) to the running machine.
        /// </summary>
        private void ApplyMachineSettings()
        {
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();

            // Audio is intentionally NOT restored — it always starts at the engine default (max).
            // The options, cards, printers, controller ports, port connections and disks are set
            // up by the shared start path (MachineStartSettings) when the machine is attached.
        }

        /// <summary>
        /// Brings the current machine's Econet UDP link up (or down) from its saved
        /// <see cref="EconetConfig"/>. Tears down any previous machine's link first, then — when the
        /// machine has an Econet interface and the config is enabled — binds the local UDP port, maps
        /// the configured peers, and registers a per-frame poll on the engine.
        /// </summary>
        private void ApplyEconetConfig()
        {
            // Tear down the previous machine's link. RemoveFrameServiceHook takes the engine state
            // lock, so it waits out any in-flight tick before we dispose the socket. The dispose
            // runs under the same lock: it takes the station off the link's bus, and the machine
            // that owns the station then drops the bus from its debug list itself.
            if (_econetLink != null)
            {
                EconetUdpLink old = _econetLink;
                _host.Engine.RemoveFrameServiceHook(old.Poll);
                _host.Engine.Invoke(() => old.Dispose());
                _econetLink = null;
            }

            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            if (!folder.IsValid)
            {
                return;
            }

            EconetConfig? cfg = _config.Machines.GetMachine(folder).Econet;
            if (cfg == null || !cfg.Enabled)
            {
                return;
            }

            if (!(_host.Engine.CurrentMachine is IEconetMachine machine))
            {
                return;
            }

            EconetWireFormat format = string.Equals(cfg.WireFormat, "BeebEmRaw", StringComparison.OrdinalIgnoreCase)
                ? EconetWireFormat.BeebEmRaw
                : EconetWireFormat.Aun;
            int listenPort = cfg.ListenPort > 0 ? cfg.ListenPort : AunEndpoint.DefaultPort;
            int subnetPort = cfg.SubnetPort > 0 ? cfg.SubnetPort : AunEndpoint.AunStandardPort;
            int station = cfg.Station;

            EconetUdpLink? link = null;
            try
            {
                // Build the link + station mutation on the emulation thread so it can't race the CPU.
                _host.Engine.Invoke(() =>
                {
                    machine.EconetStation.StationNumber = station;
                    EconetUdpLink built = new EconetUdpLink(machine.EconetStation, listenPort, format);
                    if (!string.IsNullOrWhiteSpace(cfg.Subnet))
                    {
                        built.SetSubnet(cfg.Subnet, subnetPort);
                    }
                    EconetPeerConfig[]? peers = cfg.Peers;
                    if (peers != null)
                    {
                        for (int i = 0; i < peers.Length; i++)
                        {
                            built.MapStation(peers[i].Station, new AunEndpoint(peers[i].Host, peers[i].Port));
                        }
                    }
                    link = built;
                });
            }
            catch (Exception ex)
            {
                SetStatus("Econet: could not start — " + ex.Message);
                return;
            }

            if (link == null)
            {
                return;
            }

            _econetLink = link;
            _host.Engine.AddFrameServiceHook(link.Poll);
            // The bus is discoverable by the bus-debug UI / tools (OnFrameRouted + EconetBusSniffer)
            // without anything here: the machine lists the bus its station joined.
            string via = string.IsNullOrWhiteSpace(cfg.Subnet) ? "" : " (subnet " + cfg.Subnet + ")";
            SetStatus("Econet: station " + station + " on UDP " + link.LocalPort + " (" + format + ")" + via + ".");
        }

        /// <summary>
        /// Starts the DAP TCP server at launch when the saved config asks for it.
        /// </summary>
        private void ApplyDapFromConfig()
        {
            Themes.ThemeManager settings = Themes.ThemeManager.Instance;

            // ONE-TIME MIGRATION. The DAP server used to be a View-menu toggle whose state lived in
            // the global config's Debug section, and whose port was whatever the listener happened
            // to bind. It now sits in Preferences beside the MCP server, so an existing choice is
            // carried across once and the old keys are left alone rather than read again.
            DebugConfig? legacy = _config.Global.Debug;
            if (legacy != null && legacy.DapTcpEnabled.HasValue)
            {
                settings.DapEnabled = legacy.DapTcpEnabled.Value;
                if (legacy.DapTcpPort.HasValue && legacy.DapTcpPort.Value > 0)
                {
                    settings.DapPort = legacy.DapTcpPort.Value;
                }

                _config.SetDapTcp(legacy.DapTcpEnabled.Value, null);   // keep the file consistent
                settings.SavePreferences();
            }

            // --dap / --dap=<port>: the listener is on for this run whatever Preferences says, and
            // with --machine the session waits for a client the way the SDL host's --dap does.
            // Nothing is saved: Preferences -> DAP stays the setting for later runs.
            StartupArguments? requested = Program.StartupDebugger;
            if (requested != null)
            {
                if (!EnableDapTcp(requested.DapPort ?? settings.DapPort) && _host.Engine.Debug.TcpPort == 0)
                {
                    // The port is in use: EnableDapTcp said so; nothing is held for a debugger.
                    return;
                }

                bool held = !string.IsNullOrEmpty(Program.StartupMachineId);
                if (_host.Engine.Debug.Session != null)
                {
                    _host.Engine.Debug.Session.WaitForClient = held;
                }
                SetStatus("DAP server listening on TCP " + _host.Engine.Debug.TcpPort
                    + (held ? " - the machine is held before its first instruction; cpu.continue runs it." : "."));
                return;
            }

            // Default ON: a debugger listener nobody attaches to costs nothing, and attaching one
            // is the ordinary way to work on a machine here.
            if (!settings.DapEnabled)
            {
                return;
            }

            if (EnableDapTcp(settings.DapPort))
            {
                SetStatus("DAP server listening on TCP " + _host.Engine.Debug.TcpPort
                    + " - change it in Settings -> DAP.");
            }
        }

        /// <summary>
        /// Enables the DAP TCP server (if not already on) and updates the menu header.
        /// </summary>
        /// <param name="port">
        /// The TCP port to bind, or <c>null</c>/non-positive to let the gate choose.
        /// </param>
        /// <returns>
        /// <c>true</c> when the server was started by this call; <c>false</c> when it was already running.
        /// </returns>
        private bool EnableDapTcp(int? port)
        {
            DebugGate gate = _host.Engine.Debug;
            if (gate.TcpPort != 0)
            {
                return false;
            }

            // A port another program holds (most often a second RetroCore) is said plainly and the
            // debugger stays off; it must not stop the start-up. Before, the exception ended the
            // start-up early: a --script never ran and the window said "No machine running" (TK5,
            // 2026-12-02, with a first RetroCore still holding 4712).
            try
            {
                if (port.HasValue && port.Value > 0)
                {
                    gate.EnableTcp(port.Value);
                }
                else
                {
                    gate.EnableTcp();
                }
            }
            catch (System.Net.Sockets.SocketException ex)
            {
                string where = port.HasValue && port.Value > 0 ? "TCP " + port.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "a TCP port";
                _host.Output.WriteError("The debugger (DAP) server is off: " + where + " is in use by another program (" + ex.Message
                    + "). Close the other program, or choose another port in Settings -> DAP.");
                SetStatus("Debugger server off: " + where + " is in use by another program.");
                return false;
            }

            SetDapMenuHeader(true, gate.TcpPort);
            return true;
        }

        /// <summary>
        /// Sets the DAP-server menu item header to reflect the listener state.
        /// </summary>
        /// <param name="enabled">
        /// Whether the server is currently listening.
        /// </param>
        /// <param name="port">
        /// The bound port (used only when <paramref name="enabled"/> is <c>true</c>).
        /// </param>
        private void SetDapMenuHeader(bool enabled, int port)
        {
            _vm.DapMenuHeader = enabled
                ? "Disable DAP _Server (TCP :" + port + ")"
                : "Enable DAP _Server (TCP)";
        }

        /// <summary>
        /// Applies the saved window geometry before the window is shown.
        /// </summary>
        private void ApplyWindowGeometry()
        {
            WindowConfig? w = _config.Global.Window;
            if (w == null)
            {
                return;
            }

            if (w.Width.HasValue && w.Width.Value > 100)
            {
                Width = w.Width.Value;
            }

            if (w.Height.HasValue && w.Height.Value > 100)
            {
                Height = w.Height.Value;
            }

            if (w.X.HasValue && w.Y.HasValue)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = new PixelPoint((int)w.X.Value, (int)w.Y.Value);
            }

            if (w.Maximized == true)
            {
                WindowState = WindowState.Maximized;
            }
        }


        /// <summary>
        /// Focuses the display when the window opens so keyboard input flows to the machine.
        /// </summary>
        /// <param name="sender">
        /// The window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnWindowOpened(object? sender, EventArgs e)
        {
            // panel.window from a start-up script: asked for before this window could own it.
            if (_operatorPanelWindowWanted)
            {
                _operatorPanelWindowWanted = false;
                OpenOperatorPanelWindow();
            }

            // Defer to after the first layout pass so the dock has realized the display view (the
            // control is in the visual tree) before the render loop starts, then take focus. The
            // render path itself lives inside the control and is unchanged.
            Dispatcher.UIThread.Post(
                () =>
                {
                    _vm.DisplayPanel.StartRendering();
                    _display.Focus();
                },
                DispatcherPriority.Input);

            // A crash log from a previous run is only mentioned in the status bar. It used to open
            // a question window by itself at launch; nothing may open by itself at start-up
            // (Ronny's decision, 2026-11-18).
            Dispatcher.UIThread.Post(NoteCrashLog, DispatcherPriority.Background);
        }

        /// <summary>
        /// Says in the status bar, without opening anything, that a previous run left a crash log
        /// and where it is.
        /// </summary>
        private void NoteCrashLog()
        {
            string path = CrashLog.FilePath;
            if (System.IO.File.Exists(path))
            {
                SetStatus("The last run left a crash log: " + path);
            }
        }

        /// <summary>
        /// Returns keyboard focus to the machine display when the main window is reactivated.
        /// </summary>
        /// <remarks>
        /// Skips refocusing while a text editor (the console) holds focus, so reactivating the window
        /// mid-edit does not yank the caret away.
        /// </remarks>
        /// <param name="sender">
        /// The window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnWindowActivated(object? sender, EventArgs e)
        {
            if (IsTextEditorFocused(sender))
            {
                return;
            }

            Dispatcher.UIThread.Post(() => _display.Focus(), DispatcherPriority.Input);
        }

        /// <summary>
        /// Lets go of every key the machine holds when the window loses focus.
        /// </summary>
        /// <remarks>
        /// 11 November 2026: during the OS/2 Warp install the BIOS showed left Alt held down, so
        /// every Enter was stored as Alt+Enter and the installer ignored it.
        /// </remarks>
        /// <param name="sender">
        /// The window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnWindowDeactivated(object? sender, EventArgs e)
        {
            _display.ReleaseAllHeldKeys();
            // Another window came forward: the mouse is given back (TODO item 16). Only for the window
            // the mouse is held in: a click in a screen in its own window sends this window to the back,
            // and that click must still take the mouse.
            RetroCore.Hosting.Machines.Input.PointerCapture? capture = _host.PointerCapture;
            if (capture?.HostLock is Visual screen && TopLevel.GetTopLevel(screen) is Window holder && !ReferenceEquals(holder, sender)) return;
            capture?.FocusLost();
        }

        // The windows beside this one that hold a screen of the machine: extra screens of the "windows"
        // layout, and tabs the user dragged out.
        private readonly System.Collections.Generic.List<Window> _screenWindows = new System.Collections.Generic.List<Window>();

        // Gives a screen the machine's one mouse, shared with the main screen.
        private void UseMouseOn(MachineScreenControl screen)
        {
            screen.SetMouseEngine(_host.Engine);
            if (_host.PointerCapture != null) screen.UsePointerCapture(_host.PointerCapture);
            screen.AttachedToVisualTree += OnScreenShown;
        }

        // A screen came into a window. One of its own sends its keys here, or the release key would be
        // lost there while the machine has the mouse.
        private void OnScreenShown(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (sender is Visual screen && TopLevel.GetTopLevel(screen) is Window window && !ReferenceEquals(window, this)) RouteKeysFrom(window);
        }

        // The same as the on-screen keyboard window: its keys go through this window's handler (host keys
        // first, then the machine).
        private void RouteKeysFrom(Window other)
        {
            if (_screenWindows.Contains(other)) return;
            _screenWindows.Add(other);
            other.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
            other.AddHandler(KeyUpEvent, OnWindowKeyUp, RoutingStrategies.Tunnel);
            other.AddHandler(TextInputEvent, OnWindowTextInput, RoutingStrategies.Tunnel);
            other.Deactivated += OnWindowDeactivated;
            other.Closed += (_, _) => _screenWindows.Remove(other);
        }

        /// <summary>
        /// Routes a window-level key press to the machine unless a text editor holds focus.
        /// </summary>
        /// <param name="sender">
        /// The window.
        /// </param>
        /// <param name="e">
        /// Key event data.
        /// </param>
        #region Full screen

        /// <summary>Window state to return to when full screen is left.</summary>
        private WindowState _windowStateBeforeFullScreen = WindowState.Normal;

        /// <summary>Client size to restore when full screen is left.</summary>
        private Size _clientSizeBeforeFullScreen;

        /// <summary>
        /// Puts the pointer-grab state where the user can see it.
        /// </summary>
        /// <param name="grabbed">
        /// <see langword="true"/> when the machine has just taken the pointer.
        /// </param>
        /// <remarks>
        /// Both the title bar and the status line, on purpose. In full screen there is no title
        /// bar to read, and a captured pointer with no explanation is exactly the situation this
        /// whole change exists to avoid.
        /// </remarks>
        private void OnPointerGrabChanged(bool grabbed)
        {
            OnPointerGrabChangedCore(grabbed);
        }

        /// <summary>The screen in a window of its own that shows the release hint now, or null.</summary>
        private MachineScreenControl? _hintScreen;

        /// <summary>The timer that hides the release hint again, or null.</summary>
        private DispatcherTimer? _mouseHintTimer;

        /// <summary>
        /// Shows "Ctrl+Alt+G releases the mouse" on the picture for three seconds when the mouse
        /// is captured, and hides it on release (TODO item 16: the user must see how to get out).
        /// </summary>
        /// <param name="captured">True when the mouse was just captured.</param>
        private void ShowMouseHint(bool captured)
        {
            Border? hint = this.FindControl<Border>("MouseHint");
            TextBlock? text = this.FindControl<TextBlock>("MouseHintText");
            if (hint == null || text == null) return;
            _mouseHintTimer?.Stop();
            text.Text = RetroCore.Hosting.Machines.Input.PointerCapture.ReleaseHint;
            hint.IsVisible = captured;
            if (_hintScreen != null) _hintScreen.Hint = null;
            // This window's line is not seen from a screen in a window of its own.
            _hintScreen = captured && _host.PointerCapture?.HostLock is MachineScreenControl screen
                && !ReferenceEquals(TopLevel.GetTopLevel(screen), this) ? screen : null;
            if (_hintScreen != null) _hintScreen.Hint = text.Text;
            if (!captured) return;
            _mouseHintTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _mouseHintTimer.Tick += (_, _) =>
            {
                _mouseHintTimer?.Stop();
                hint.IsVisible = false;
                if (_hintScreen != null) _hintScreen.Hint = null;
            };
            _mouseHintTimer.Start();
        }

        // Whether the machine has the mouse now; the window title says so (UpdateWindowTitle).
        private bool _mouseGrabbedForTitle;

        /// <summary>
        /// Sets the window title: "RetroCore", the running machine's name and its own first key
        /// hint (MachineTitle, the same text retrocore-cli shows), and the mouse-capture note
        /// while the machine has the mouse. Called when the machine changes and when the mouse is
        /// captured or released.
        /// </summary>
        private void UpdateWindowTitle()
        {
            string title = RetroCore.Hosting.Machines.Session.MachineTitle.Build("RetroCore", null, _host.Engine.CurrentMachine);
            if (_mouseGrabbedForTitle)
            {
                title += "  —  mouse captured, " + RetroCore.Hosting.Machines.Input.PointerCapture.ReleaseHint;
            }

            Title = title;
        }

        // Settings changed when the machine takes the mouse.
        private void OnMouseTakeChanged(RetroCore.Hosting.Machines.Input.MouseTake take)
        {
            RetroCore.Hosting.Machines.Input.PointerCapture? capture = _host.PointerCapture;
            if (capture == null) return;
            capture.Take = take;
            UpdateMouseText();
        }

        // The bottom row's line on how to give the machine the mouse.
        private void UpdateMouseText()
        {
            RetroCore.Hosting.Machines.Input.PointerCapture? capture = _host.PointerCapture;
            _vm.MouseText = capture != null && capture.WaitsForClick(_host.Engine.CurrentMachine)
                ? RetroCore.Hosting.Machines.Input.PointerCapture.ClickHint
                : string.Empty;
        }

        /// <summary>Says the grab or capture state in the title and the status line.</summary>
        /// <param name="grabbed">True when the machine has the mouse.</param>
        private void OnPointerGrabChangedCore(bool grabbed)
        {
            _mouseGrabbedForTitle = grabbed;
            UpdateWindowTitle();
            SetStatus(grabbed
                ? "Mouse captured by the machine. " + RetroCore.Hosting.Machines.Input.PointerCapture.ReleaseHint + "."
                : _host.PointerCapture?.ReleasedText() ?? "Mouse released.");
            UpdateMouseText();
            ShowMouseHint(grabbed);
        }

        /// <summary>
        /// Handles the keys that belong to the window rather than to the emulated machine.
        /// </summary>
        /// <param name="e">
        /// The key event.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the key was a host command and must not reach the guest.
        /// </returns>
        /// <remarks>
        /// F11 and Ctrl+Alt+Enter both toggle full screen, matching the legacy Avalonia front end
        /// this is ported from. Escape is deliberately NOT used: it is an ordinary key on every
        /// machine here, and stealing it would break software inside the guest.
        /// A machine that names F11 in its metadata ([Machine] ClaimedHostKeys; the Sun machines,
        /// where F11 is the L1/Stop key and F11+A the abort) gets F11 itself; full screen is then
        /// on Ctrl+Alt+Enter only. Before 2026-12-10 the window kept F11 always, so a Sun here
        /// had no abort key.
        /// </remarks>
        private bool TryHandleHostChromeKeyDown(KeyEventArgs e)
        {
            bool ctrlAltEnter = e.Key == Key.Enter
                                && e.KeyModifiers.HasFlag(KeyModifiers.Control)
                                && e.KeyModifiers.HasFlag(KeyModifiers.Alt);

            bool f11ForWindow = e.Key == Key.F11
                                && !RetroCore.Hosting.Machines.Session.MachineTitle.ClaimsHostKey(
                                    _host.Engine.CurrentMachine, RetroCore.Abstractions.Input.HostKey.F11);

            if (f11ForWindow || ctrlAltEnter)
            {
                ToggleFullScreenInternal();
                e.Handled = true;
                return true;
            }

            // Ctrl+Alt+J turns the keyboard joystick on or off. A host key: it never reaches the
            // machine. The same chord as retrocore-cli.
            bool ctrlAltJ = e.Key == Key.J
                            && e.KeyModifiers.HasFlag(KeyModifiers.Control)
                            && e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            if (ctrlAltJ)
            {
                ToggleKeyboardJoystick();
                e.Handled = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Enters full screen, or leaves it when already there.
        /// </summary>
        private void ToggleFullScreenInternal()
        {
            if (WindowState == WindowState.FullScreen)
            {
                ExitFullScreen();
            }
            else
            {
                EnterFullScreen();
            }
        }

        /// <summary>
        /// Goes full screen, remembering how to get back.
        /// </summary>
        /// <remarks>
        /// Maximized is stepped through Normal on the way in. Going straight from Maximized to
        /// FullScreen misbehaves on Win32 (Avalonia issue 7202), and the legacy front end already
        /// carried this workaround.
        /// </remarks>
        private void EnterFullScreen()
        {
            _windowStateBeforeFullScreen = WindowState;
            _clientSizeBeforeFullScreen = ClientSize;

            if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
            }

            WindowState = WindowState.FullScreen;
            // F11 leaves full screen only when the machine has not claimed that key (a Sun has).
            bool f11Leaves = !RetroCore.Hosting.Machines.Session.MachineTitle.ClaimsHostKey(
                _host.Engine.CurrentMachine, RetroCore.Abstractions.Input.HostKey.F11);
            SetStatus(f11Leaves
                ? "full screen — press F11 or Ctrl+Alt+Enter to leave"
                : "full screen — press Ctrl+Alt+Enter to leave (F11 goes to the machine)");
        }

        /// <summary>
        /// Restores the window to whatever it was before full screen.
        /// </summary>
        private void ExitFullScreen()
        {
            if (WindowState != WindowState.FullScreen)
            {
                return;
            }

            // A window that was somehow already full screen when we entered has nothing sensible
            // to go back to, so it returns to Normal rather than straight back to full screen.
            WindowState restoreState = _windowStateBeforeFullScreen == WindowState.FullScreen
                ? WindowState.Normal
                : _windowStateBeforeFullScreen;
            Size restoreSize = _clientSizeBeforeFullScreen;

            WindowState = WindowState.Normal;
            if (restoreSize.Width >= 64 && restoreSize.Height >= 64)
            {
                ClientSize = restoreSize;
            }

            WindowState = restoreState;
            SetStatus("left full screen");
        }

        /// <summary>
        /// Menu handler for the full-screen toggle.
        /// </summary>
        public void ToggleFullScreen()
        {
            ToggleFullScreenInternal();
        }

        #endregion Full screen

        private void OnWindowKeyDown(object? sender, KeyEventArgs e)
        {
            // The release key (Ctrl+Alt+G) gives the mouse back. Before everything else: the machine
            // would eat it, and so would a text box that still has the keyboard when the mouse is
            // moved into the picture.
            if (_display.TryReleaseMouseWithKey(e.Key, e.PhysicalKey, e.KeyModifiers))
            {
                e.Handled = true;
                return;
            }

            if (IsTextEditorFocused(sender))
            {
                return;
            }

            // Host chrome first. These belong to the WINDOW, not to the guest, so they have to be
            // taken before the machine keyboard gets a chance to swallow them — otherwise the
            // emulated Mac eats F11 and there is no way back out of full screen except the mouse.
            if (TryHandleHostChromeKeyDown(e))
            {
                return;
            }

            // Ctrl+B moves the side panel on while no machine is there to have the key.
            if (TryHandleSidePanelKey(e))
            {
                return;
            }

            // Light the matching on-screen key while the physical key is held (even
            // for char-producing keys that are suppressed below and arrive via TextInput).
            HighlightPhysicalKey(e.Key, active: true);

            bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            bool ctrlOrAlt = IsRealCtrlOrAlt(e.KeyModifiers);
            // Mark handled ONLY when a physical key was enqueued. For a suppressed char-producing
            // key the router returns false on purpose, so the platform still raises the companion
            // TextInput event that carries the layout-correct character.
            bool consumed = _display.SubmitKeyDown(e.Key, shift, ctrlOrAlt, e.PhysicalKey);
            SetStatus("key: " + e.Key + (consumed ? " (sent)" : " (-> text)"));
            if (consumed)
            {
                e.Handled = true;
            }
        }

        /// <summary>
        /// Routes a window-level key release to the machine unless a text editor holds focus.
        /// </summary>
        /// <param name="sender">
        /// The window.
        /// </param>
        /// <param name="e">
        /// Key event data.
        /// </param>
        private void OnWindowKeyUp(object? sender, KeyEventArgs e)
        {
            if (IsTextEditorFocused(sender))
            {
                // The text box gets the key, but a key the machine holds (pressed before focus
                // moved here) must still be let go in the machine.
                _display.ReleaseKeyIfHeld(e.Key, e.PhysicalKey);
                return;
            }

            HighlightPhysicalKey(e.Key, active: false);

            bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            bool ctrlOrAlt = IsRealCtrlOrAlt(e.KeyModifiers);
            if (_display.SubmitKeyUp(e.Key, shift, ctrlOrAlt, e.PhysicalKey))
            {
                e.Handled = true;
            }

            // Releasing a physical modifier clears any matching latch held on the on-screen
            // keyboard, so a virtual Shift / Ctrl does not stay stuck after physical use.
            ReleasePhysicalModifier(e.Key);
        }

        /// <summary>
        /// Reports whether the modifiers represent a real Ctrl/Alt combo the machine
        /// should receive — as opposed to <b>AltGr</b>, which Windows reports as
        /// Control + Alt together and which only selects a layout character (so the
        /// physical key must be suppressed and the companion TextInput delivers the
        /// character, e.g. Nordic AltGr+4 = <c>$</c>).
        /// </summary>
        /// <param name="modifiers">The Avalonia key modifiers on the event.</param>
        /// <returns><see langword="true"/> for a genuine Ctrl/Alt combo; <see langword="false"/> for AltGr or no modifier.</returns>
        private static bool IsRealCtrlOrAlt(KeyModifiers modifiers)
        {
            bool ctrl = modifiers.HasFlag(KeyModifiers.Control);
            bool alt = modifiers.HasFlag(KeyModifiers.Alt);
            if (ctrl && alt)
            {
                return false;   // AltGr (Ctrl+Alt) — a layout modifier, not a real combo
            }
            return ctrl || alt;
        }

        /// <summary>
        /// Lights (or clears) the on-screen virtual key that corresponds to a physical
        /// key, so the open virtual keyboard mirrors the PC keyboard like RetroTerm.
        /// </summary>
        /// <param name="key">The physical Avalonia key.</param>
        /// <param name="active"><see langword="true"/> on key-down, <see langword="false"/> on key-up.</param>
        private void HighlightPhysicalKey(Key key, bool active)
        {
            if (_virtualKeyboardWindow == null)
            {
                return;
            }

            AbsHostKey hostKey = Input.AvaloniaKeyMap.Translate(key);
            if (hostKey == AbsHostKey.None)
            {
                return;
            }

            if (_host.TryGetVirtualKeyCell(hostKey, out int column, out int row))
            {
                _virtualKeyboardWindow.SetKeyActive(row, column, active);
            }
            else
            {
                // Non-matrix keys (RESTORE = PageUp) have no cell — highlight by host key.
                _virtualKeyboardWindow.SetKeyActiveByHostKey(hostKey, active);
            }
        }

        /// <summary>
        /// Clears the on-screen keyboard's latched modifier when its physical key is released.
        /// </summary>
        /// <param name="key">
        /// The released Avalonia key.
        /// </param>
        private void ReleasePhysicalModifier(Key key)
        {
            AbsKeyModifier modifier;
            switch (key)
            {
                case Key.LeftShift:
                case Key.RightShift:
                    modifier = AbsKeyModifier.Shift;
                    break;
                case Key.LeftCtrl:
                case Key.RightCtrl:
                    modifier = AbsKeyModifier.Ctrl;
                    break;
                case Key.LeftAlt:
                case Key.RightAlt:
                    modifier = AbsKeyModifier.Alt;
                    break;
                default:
                    return;
            }

            if (_host.VirtualKeyboard.ReleaseModifier(modifier))
            {
                _virtualKeyboardWindow?.RefreshModifierHighlights();
            }
        }

        /// <summary>
        /// Routes window-level layout-correct text to the machine unless a text editor holds focus.
        /// </summary>
        /// <param name="sender">
        /// The window.
        /// </param>
        /// <param name="e">
        /// Text input event data.
        /// </param>
        private void OnWindowTextInput(object? sender, TextInputEventArgs e)
        {
            if (IsTextEditorFocused(sender))
            {
                return;
            }

            _display.SubmitText(e.Text);
            SetStatus("char: " + (string.IsNullOrEmpty(e.Text) ? "(none)" : e.Text));
            e.Handled = true;
        }

        /// <summary>
        /// Reports whether a text-editing control currently holds focus.
        /// </summary>
        /// <remarks>
        /// When the embedded console (a later phase) is focused, its keystrokes must edit the
        /// command line rather than reach the machine.
        /// </remarks>
        /// <param name="sender">
        /// The window the key or text came to.
        /// </param>
        /// <returns>
        /// <c>true</c> when a <see cref="TextBox"/> has focus; otherwise <c>false</c>.
        /// </returns>
        private bool IsTextEditorFocused(object? sender)
        {
            // A screen in a window of its own: the text box this window had the keyboard in is not meant.
            if (sender is Window other && _screenWindows.Contains(other)) return other.FocusManager?.GetFocusedElement() is TextBox;
            return FocusManager?.GetFocusedElement() is TextBox || IsAppPartFocused();
        }

        /// <summary>
        /// Gets the Operator panel strip, for tests.
        /// </summary>
        /// <value>The strip in the toolbar.</value>
        public Controls.OperatorPanelStrip OperatorPanelForTests
        {
            get { return _operatorPanel; }
        }

        /// <summary>
        /// Puts the drawn operator panel or the machine's screen in the Display tab. The screen wins
        /// while the engine has something to show there: a notice (a fault, a missing ROM) or a
        /// console that was asked for before the machine attached; the panel must never hide either.
        /// </summary>
        private void UpdateMainDisplay()
        {
            _vm.DisplayPanel.ShowOperatorPanel(_host.Engine.ActiveDisplay == null
                && RetroCore.Abstractions.Machines.OperatorPanel.OperatorPanels.IsMainDisplay(_host.Engine.CurrentMachine));
        }

        /// <summary>
        /// Runs one tick of each of this window's timers now: the screen's frame poll, the terminal
        /// tabs' frame polls, the status tick (Operator panel strip lamps, status line), the drawn
        /// panel in the Display tab and the drawn panel window (for headless tests). Avalonia's
        /// headless clock never fires a DispatcherTimer (MacFinderScreenshotTests), so without this a
        /// test sees the first picture and lamp state for ever. Same code the timers run.
        /// </summary>
        public void TickTimersForTests()
        {
            DisplayForTests.PollFrameForTests();
            System.Collections.Generic.IReadOnlyList<RetroCore.Desktop.ViewModels.TerminalTabViewModel> terminals = _vm.Docking.TerminalTabs;
            for (int i = 0; i < terminals.Count; i++) terminals[i].Surface.PollFrameForTests();
            OnStatusTick(null, EventArgs.Empty);
            if (_vm.DisplayPanel.IsShowingPanel) _vm.DisplayPanel.Panel.TickForTests();
            _operatorPanelWindow?.TickForTests();
        }

        /// <summary>
        /// Gets the open drawn operator panel window, or null (for tests).
        /// </summary>
        /// <value>The window.</value>
        public OperatorPanelWindow? OperatorPanelWindowForTests
        {
            get { return _operatorPanelWindow; }
        }

        /// <summary>
        /// What <c>panel.window</c> runs: shows the drawn panel on the UI thread (see
        /// <see cref="OpenOperatorPanelWindow"/>).
        /// </summary>
        /// <returns>
        /// The answer line.
        /// </returns>
        private string? OpenPanelWindowCommand()
        {
            if (Dispatcher.UIThread.CheckAccess()) OpenOperatorPanelWindow();
            else Dispatcher.UIThread.Post(OpenOperatorPanelWindow);
            if (RetroCore.Abstractions.Machines.OperatorPanel.OperatorPanels.IsMainDisplay(_host.Engine.CurrentMachine))
            {
                return IsVisible
                    ? "panel: the operator panel is in front, in the Display tab."
                    : "panel: the operator panel is in the Display tab when the main window shows.";
            }

            return IsVisible
                ? "panel: the operator panel window is open."
                : "panel: the operator panel window opens when the main window shows.";
        }

        /// <summary>
        /// Shows the drawn operator panel of the attached machine: brings the Display tab that holds
        /// it to the front (docked or floated) when the panel is the machine's main display;
        /// otherwise opens the panel's own window, or brings the open one forward.
        /// </summary>
        public void OpenOperatorPanelWindow()
        {
            if (_operatorPanelWindow != null)
            {
                _operatorPanelWindow.Activate();
                return;
            }

            // A window can only be owned by a shown window. A --script runs while this window is
            // still being built, so its panel.window waits for OnWindowOpened (before, Show threw
            // and the command still said the panel was open: TK5, 2026-12-02).
            if (!IsVisible)
            {
                _operatorPanelWindowWanted = true;
                return;
            }

            // The panel already has a tab, which the user can float and dock back: no second copy.
            if (RetroCore.Abstractions.Machines.OperatorPanel.OperatorPanels.IsMainDisplay(_host.Engine.CurrentMachine))
            {
                _vm.Docking.BringDisplayToFront();
                return;
            }

            _operatorPanelWindow = new OperatorPanelWindow(_host);
            _operatorPanelWindow.Closed += (_, _) => _operatorPanelWindow = null;
            _operatorPanelWindow.Show(this);
        }

        /// <summary>
        /// Runs a click on an Operator panel key as the shared <c>panel.press</c> command, inside the
        /// engine's machine lock so the key never meets a running CPU slice (a machine is one thread).
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="argument">The typed argument, or null.</param>
        private void OnOperatorKeyClicked(RetroCore.Abstractions.Machines.OperatorPanel.OperatorKey key, string? argument)
        {
            string line = "panel.press " + key.Name;
            if (!string.IsNullOrWhiteSpace(argument)) line += " " + argument.Trim();
            _host.Engine.Invoke(() => _host.RunCommand(line));
            _operatorPanel.RefreshLamps();
        }

        /// <summary>
        /// Updates the paste-progress indicator from the pending paste-queue length.
        /// </summary>
        /// <param name="sender">
        /// The status timer.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnStatusTick(object? sender, EventArgs e)
        {
            // Fade + repaint the disk-activity LEDs from the engine's storage hub.
            _deviceLeds.Update(_host.Engine.DeviceActivity);

            // The operator panel lamps (the S/370 LOAD lamp) follow the machine.
            _operatorPanel.RefreshLamps();

            // A console added or replaced after the machine attached gets its tab.
            if (_host.RefreshTerminalsIfStale()) RefreshTerminalTabsIfStale();

            // A machine made by a typed command gets its saved options after it attached: the screens
            // option is followed here.
            RefreshExtraScreensIfStale();
            FollowDisplayCommands();

            // So do the console keys under the terminal tabs.
            System.Collections.Generic.IReadOnlyList<RetroCore.Desktop.ViewModels.TerminalTabViewModel> terminalTabs = _vm.Docking.TerminalTabs;
            for (int i = 0; i < terminalTabs.Count; i++) terminalTabs[i].KeyBar.Refresh();

            // A notice takes the Display tab from the panel, and gives it back.
            UpdateMainDisplay();

            // The machine, its mouse option and mouse.capture can all change from the console.
            UpdateMouseText();

            // The keyboard joystick switch can also change from the console
            // (machine.controller.keyboard), so the status text follows it here.
            UpdateKeyboardJoystickStatus();

            // Refresh the on-screen keyboard's indicator lamps (caps/shift lock, cassette
            // motor) from live machine state while the keyboard window is open.
            UpdateIndicatorLamps();

            // Refresh the machine / CPU-speed / FPS readout from the engine's live metrics.
            UpdateMetricsReadout();

            // The MCP server can be started and stopped by a command at any time.
            UpdateMcpText();

            int pending = _host.Engine.PasteQueue.PendingCount;
            if (pending > 0)
            {
                _vm.PasteText = "Pasting… " + pending + " left";
                _vm.IsPasteVisible = true;
            }
            else
            {
                _vm.IsPasteVisible = false;
            }
        }

        /// <summary>
        /// Cancels an in-progress paste by clearing the paste queue.
        /// </summary>
        /// <param name="sender">
        /// The cancel button.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnPasteCancelClicked(object? sender, RoutedEventArgs e)
        {
            _host.Engine.PasteQueue.Clear();
            SetStatus("Paste cancelled.");
        }

        /// <summary>
        /// Pastes the current OS clipboard into the attached machine via the shared <c>kb.paste</c> command.
        /// </summary>
        /// <remarks>
        /// Refreshes the cached clipboard snapshot first (so <c>kb.paste</c> sees the live OS clipboard,
        /// not a stale one) and then runs the command through the same dispatcher the embedded console
        /// uses. The actual drip-feed into the keyboard plus its status-bar progress / cancel indicator
        /// are handled by the existing paste queue. async void is intentional — this is a UI event handler.
        /// </remarks>
        /// <param name="sender">
        /// The Edit / Paste menu item.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private async void OnPasteFromClipboardClicked(object? sender, RoutedEventArgs e)
        {
            // Make the cached clipboard reflect the current OS clipboard before either paste reads it.
            await RefreshClipboardAsync();

            // A machine with console ports but no keyboard (ACCP, CP/M, ND-100) must receive the
            // paste as BYTES on its console port. kb.paste targets the machine's keyboard, which
            // such a machine does not have, so the paste would silently go nowhere.
            _host.RunCommand(_host.Console.CurrentConsole != null ? "console.paste" : "kb.paste");

            // Return focus to the display so the freshly pasted keystrokes land in the machine.
            _display.Focus();
        }

        /// <summary>
        /// Shows command output in the status bar, highlighting errors.
        /// </summary>
        /// <param name="line">
        /// The output line.
        /// </param>
        /// <param name="isError">
        /// Whether the line is an error.
        /// </param>
        private void OnHostOutput(string line, bool isError)
        {
            // The sink may fire from a non-UI thread (e.g. the MCP server); marshal to the UI thread.
            // Command output belongs in the console; only flash errors in the status bar so it does
            // not just echo everything the console already shows.
            Dispatcher.UIThread.Post(() =>
            {
                _console.AppendLine(line, isError);
                if (isError)
                {
                    SetStatus("⚠ " + line);
                }
            });
        }

        /// <summary>
        /// Runs a command typed in the console through the shared dispatcher.
        /// </summary>
        /// <remarks>
        /// Refreshes the clipboard cache first (asynchronously, no UI-thread block) so a command
        /// such as <c>kb.paste</c> always sees the current OS clipboard, not a stale snapshot.
        /// </remarks>
        /// <param name="commandLine">
        /// The command text.
        /// </param>
        private async void OnConsoleCommand(string commandLine)
        {
            await RefreshClipboardAsync();
            _host.Help.RunTyped(commandLine, line => _host.RunCommand(line));
        }

        #region IShellInteraction

        // The shell view model raises these through IShellInteraction; the window performs the
        // operation. Most reuse the existing window-owned handler bodies verbatim by passing a dummy
        // RoutedEventArgs (those handlers ignore sender/args) — a transitional bridge until each tool
        // window is itself converted to a dockable VM+view. SwitchMachine is implemented directly by
        // the public SwitchMachine(string) method above.

        /// <summary>Runs a CLI script chosen from a file picker.</summary>
        public void RunScript()
        {
            OnRunScriptClicked(this, new RoutedEventArgs());
        }

        /// <summary>Pastes the OS clipboard into the attached machine.</summary>
        public void PasteFromClipboard()
        {
            OnPasteFromClipboardClicked(this, new RoutedEventArgs());
        }

        /// <summary>Cancels an in-progress paste.</summary>
        public void CancelPaste()
        {
            OnPasteCancelClicked(this, new RoutedEventArgs());
        }

        /// <summary>Closes the application.</summary>
        public void ExitApplication()
        {
            OnExitClicked(this, new RoutedEventArgs());
        }

        /// <summary>Opens the visual machine gallery.</summary>
        public void OpenGallery()
        {
            OnGalleryClicked(this, new RoutedEventArgs());
        }

        /// <summary>Opens the storage / disk window.</summary>
        public void OpenStorage()
        {
            OnStorageClicked(this, new RoutedEventArgs());
        }

        /// <summary>Opens the cartridge window.</summary>
        public void OpenCartridge()
        {
            OnCartridgeClicked(this, new RoutedEventArgs());
        }

        /// <summary>Opens the ROM-slot configuration window.</summary>
        public void OpenRoms()
        {
            OnRomsClicked(this, new RoutedEventArgs());
        }

        /// <summary>
        /// Gets the machine settings window while it is open, else null (tests drive it).
        /// </summary>
        public MachineConfigWindow? MachineConfigWindowForTests
        {
            get { return _machineConfigWindow; }
        }

        /// <summary>
        /// Gets the settings of every machine this window keeps (tests read the setup state).
        /// </summary>
        public RetroCoreConfigService ConfigForTests
        {
            get { return _config; }
        }

        /// <summary>Opens the generic per-machine configuration window.</summary>
        public void OpenMachineConfig()
        {
            OnMachineConfigClicked(this, new RoutedEventArgs());
        }

        /// <summary>Opens the Econet networking configuration window (IShellInteraction).</summary>
        public void OpenEconet()
        {
            OnEconetClicked(this, new RoutedEventArgs());
        }

        /// <summary>Opens the IEC device-slots window (IShellInteraction).</summary>
        public void OpenIecDevices()
        {
            OnIecDevicesClicked(this, new RoutedEventArgs());
        }

        /// <summary>Opens the serial and network ports window (IShellInteraction).</summary>
        public void OpenSerialPorts()
        {
            OnSerialPortsClicked(this, new RoutedEventArgs());
        }

        /// <summary>
        /// Opens the live byte trace of the console ports (IShellInteraction).
        /// </summary>
        public void OpenSerialTrace()
        {
            OnSerialTraceClicked(this, new RoutedEventArgs());
        }

        /// <summary>
        /// Opens the editor for the attached machine's startup script (IShellInteraction).
        /// </summary>
        public void EditStartupScript()
        {
            OnEditStartupScriptClicked(this, new RoutedEventArgs());
        }

        /// <summary>Opens the System/370 Printer ports window (IShellInteraction).</summary>
        public void OpenPrinterPorts()
        {
            new PrinterPortsWindow(_host.Engine.CurrentMachine).Show(this);
        }

        /// <summary>Opens the printer window (IShellInteraction).</summary>
        public void OpenPrinter()
        {
            OnPrinterClicked(this, new RoutedEventArgs());
        }

        /// <summary>
        /// Carries on running the attached machine from where it stopped.
        /// </summary>
        public void Continue()
        {
            _host.Continue();
            SetStatus("Continued: the machine runs on from where it stopped.");
        }

        /// <summary>Soft-resets the attached machine.</summary>
        public void SoftReset()
        {
            OnResetClicked(this, new RoutedEventArgs());
        }

        /// <summary>Hard-resets the attached machine.</summary>
        public void HardReset()
        {
            OnHardResetClicked(this, new RoutedEventArgs());
        }

        /// <summary>
        /// Powers the machine off. The machine stays selected, with its setup in use, its disks
        /// and its settings: it is built again switched off (never run), the screen is blank and
        /// Power On starts it.
        /// </summary>
        /// <remarks>
        /// A powered-off machine is not "no machine" (Ronny, 2026-11-18): at launch there is no
        /// machine; after Power Off there is one, switched off. Its settings window works while it
        /// is off, and a change saved there takes effect at Power On. Power Off used to detach the
        /// machine, so it was forgotten and had to be chosen again.
        /// </remarks>
        public void PowerOff()
        {
            PowerOff(null);
        }

        /// <summary>
        /// The guest switched its machine off (IGuestPowerOff, taken from the shared
        /// GuestPowerOffWatcher): powered off as with the Power Off button, still selected;
        /// nothing restarts by itself (Nuget/TODO.md item 21).
        /// </summary>
        private void OnGuestPowerOffDue()
        {
            RetroCore.Hosting.Machines.Session.GuestPowerOffWatcher? watcher = _host.GuestPowerOff;
            if (watcher == null || !watcher.TakePending() || IsPoweredOff)
            {
                return;
            }
            PowerOff("switched off by its software (" + watcher.LastReason + ")");
        }

        /// <summary>
        /// Powers the machine off, as <see cref="PowerOff()"/>.
        /// </summary>
        /// <param name="why">What switched it off, for the status line, or null for the button.</param>
        private void PowerOff(string? why)
        {
            // Nothing attached: nothing to power off (the command is gated, but guard defensively).
            string? id = _host.Session.CurrentEntry?.Id;
            if (_host.Engine.CurrentMachine == null || string.IsNullOrEmpty(id))
            {
                return;
            }

            // Close the virtual keyboard so it doesn't linger over a switched-off machine.
            _virtualKeyboardWindow?.Close();

            // Build the machine again, switched off: the same start path as any other start, with
            // its setup, disks and settings in place, but its CPU not run.
            StartMachine(id!, true);
            _poweredOffMachineId = id;

            // Blank the machine | CPU | FPS readout now rather than waiting for the next status tick.
            UpdateMetricsReadout();
            RefreshMachineCapabilities();
            UpdatePoweredOffState();
            SetStatus((_host.Session.CurrentEntry?.DisplayName ?? id) + " is powered off" + (why == null ? string.Empty : ", " + why) + ". Power On starts it.");
            _display.Focus();
        }

        /// <summary>
        /// Powers on the machine that was powered off: its CPU runs its first instruction, with the
        /// settings and disks it has now.
        /// </summary>
        public void PowerOn()
        {
            if (!IsPoweredOff)
            {
                return;
            }

            _poweredOffMachineId = null;
            _host.RunPreparedMachine();
            UpdatePoweredOffState();
            SetStatus("Powered on " + (_host.Session.CurrentEntry?.DisplayName ?? "the machine") + ".");
            _display.Focus();
        }

        /// <summary>
        /// Gets a value indicating whether the selected machine is powered off (attached, built,
        /// not run since Power Off).
        /// </summary>
        /// <value>
        /// <c>true</c> between Power Off and Power On.
        /// </value>
        public bool IsPoweredOff
        {
            get
            {
                return _poweredOffMachineId != null
                    && _host.Engine.CurrentMachine != null
                    && !_host.Engine.AutoRun
                    && string.Equals(_host.Session.CurrentEntry?.Id, _poweredOffMachineId, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// Restarts the selected machine so changed settings take effect; a powered-off machine is
        /// built again with them and stays off until Power On, unless <paramref name="powerOn"/>.
        /// </summary>
        /// <param name="machineId">
        /// The machine's catalogue id.
        /// </param>
        /// <param name="powerOn">
        /// True for the settings window's Save + reboot: a powered-off machine is built again and
        /// powered on, as the button says (TODO item 17, 2026-11-22).
        /// </param>
        private void RestartWithNewSettings(string machineId, bool powerOn = false)
        {
            if (IsPoweredOff)
            {
                if (powerOn)
                {
                    _virtualKeyboardWindow?.Close();
                    _poweredOffMachineId = null;
                    SwitchMachine(machineId);
                    UpdatePoweredOffState();
                    return;
                }
                _virtualKeyboardWindow?.Close();
                StartMachine(machineId, true);
                _poweredOffMachineId = machineId;
                RefreshMachineCapabilities();
                UpdatePoweredOffState();
                SetStatus("Settings saved. They take effect at Power On.");
                return;
            }

            SwitchMachine(machineId);
        }

        /// <summary>
        /// Brings the screen line, the Power On / Power Off buttons and the Continue button in line
        /// with whether the machine is powered off.
        /// </summary>
        private void UpdatePoweredOffState()
        {
            if (_poweredOffMachineId != null && _host.Engine.AutoRun)
            {
                // Run by something else (the console's machine.run, a debugger): it is on now.
                _poweredOffMachineId = null;
            }

            _vm.IsPoweredOff = IsPoweredOff;
            UpdateContinueButton();
            UpdateNoMachineText();
        }

        /// <summary>Opens or focuses the on-screen virtual keyboard.</summary>
        public void ToggleVirtualKeyboard()
        {
            OnVirtualKeyboardClicked(this, new RoutedEventArgs());
        }

        /// <summary>Opens the joystick window.</summary>
        public void OpenJoysticks()
        {
            OnJoystickClicked(this, new RoutedEventArgs());
        }

        /// <summary>
        /// Turns the running machine's keyboard joystick on or off, and says so on the status bar.
        /// </summary>
        public void ToggleKeyboardJoystick()
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            if (machine == null || machine.ControllerPorts.Ports.Count == 0)
            {
                SetStatus(RetroCore.Abstractions.Controllers.ControllerPortSettings.NoPortsHelp);
                return;
            }
            RetroCore.Abstractions.Controllers.ControllerPortList list = machine.ControllerPorts;
            bool on = !list.KeyboardJoystick;
            // The switch is the machine's: set it between two machine slices.
            _host.Engine.Invoke(() => list.KeyboardJoystick = on);
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            if (folder.IsValid)
            {
                _config.Machines.SetMachineControllers(folder, _config.Machines.GetMachineControllers(folder), on);
            }
            UpdateKeyboardJoystickStatus();
            SetStatus("Keyboard joystick " + (on ? "on." : "off."));
        }

        /// <summary>Opens the audio window.</summary>
        public void OpenAudio()
        {
            OnAudioClicked(this, new RoutedEventArgs());
        }

        /// <summary>
        /// Shows or hides the embedded console dockable, then routes focus to whichever surface now
        /// owns the keyboard.
        /// </summary>
        public void ToggleConsole()
        {
            bool visible = _vm.ToggleConsoleDock();
            if (visible)
            {
                _console.FocusInput();
                // Refresh the clipboard cache so kb.paste reflects the current OS clipboard.
                _ = RefreshClipboardAsync();
            }
            else
            {
                _display.Focus();
            }
        }

        /// <summary>Opens the gated in-process debugger window.</summary>
        public void OpenDebugger()
        {
            OnDebuggerClicked(this, new RoutedEventArgs());
        }

        /// <summary>Toggles the DAP TCP server.</summary>
        public void ToggleDapServer()
        {
            OnDapTcpToggleClicked(this, new RoutedEventArgs());
        }

        /// <summary>Opens (or focuses) the single log-message window.</summary>
        public void OpenLog()
        {
            if (_logWindow != null)
            {
                _logWindow.Activate();
                return;
            }

            _logWindow = new LogWindow(_host.LogBridge);
            _logWindow.Closed += OnLogClosed;
            _logWindow.Show(this);
        }

        /// <summary>
        /// Opens (or focuses) the single machine speed window.
        /// </summary>
        public void OpenSpeed()
        {
            if (_speedWindow != null)
            {
                _speedWindow.Activate();
                return;
            }

            _speedWindow = new SpeedWindow(_host.Engine);
            _speedWindow.Closed += OnSpeedClosed;
            _speedWindow.Show(this);
        }

        /// <summary>Forgets the speed window once the user closes it.</summary>
        /// <param name="sender">The closing window.</param>
        /// <param name="e">Event data.</param>
        private void OnSpeedClosed(object? sender, EventArgs e)
        {
            _speedWindow = null;
        }

        /// <summary>Forgets the log window once the user closes it.</summary>
        /// <param name="sender">The closing window.</param>
        /// <param name="e">Event data.</param>
        private void OnLogClosed(object? sender, EventArgs e)
        {
            _logWindow = null;
        }

        /// <summary>
        /// Opens (or focuses) the single chip inspector window.
        /// </summary>
        public void OpenChipInspector()
        {
            if (_chipInspectorWindow != null)
            {
                _chipInspectorWindow.Activate();
                return;
            }

            _chipInspectorWindow = new ChipInspectorWindow(_host.Engine);
            _chipInspectorWindow.Closed += OnChipInspectorClosed;
            _chipInspectorWindow.Show(this);
        }

        /// <summary>
        /// Forgets the chip inspector once the user closes it, and hands focus back to the display.
        /// </summary>
        /// <param name="sender">
        /// The closing window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnChipInspectorClosed(object? sender, EventArgs e)
        {
            _chipInspectorWindow = null;
            _display.Focus();
        }

        /// <summary>
        /// Opens (or focuses) the single memory map window.
        /// </summary>
        public void OpenMemoryMap()
        {
            if (_memoryMapWindow != null)
            {
                _memoryMapWindow.Activate();
                return;
            }

            _memoryMapWindow = new MemoryMapWindow(_host.Engine);
            _memoryMapWindow.Closed += OnMemoryMapClosed;
            _memoryMapWindow.Show(this);
        }

        /// <summary>
        /// Forgets the memory map window once the user closes it, and hands focus back to the display.
        /// </summary>
        /// <param name="sender">
        /// The closing window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnMemoryMapClosed(object? sender, EventArgs e)
        {
            _memoryMapWindow = null;
            _display.Focus();
        }

        /// <summary>
        /// Opens (or focuses) the single bus activity window.
        /// </summary>
        public void OpenBusActivity()
        {
            if (_busActivityWindow != null)
            {
                _busActivityWindow.Activate();
                return;
            }

            _busActivityWindow = new BusActivityWindow(_host.Engine);
            _busActivityWindow.Closed += OnBusActivityClosed;
            _busActivityWindow.TransfersWanted += OpenIecBus;
            _busActivityWindow.Show(this);
        }

        /// <summary>
        /// Opens (or focuses) the single window with the transfers of the IEC bus.
        /// </summary>
        public void OpenIecBus()
        {
            if (_iecBusWindow != null)
            {
                _iecBusWindow.Activate();
                return;
            }

            _iecBusWindow = new IecBusWindow(_host.Engine, _host.TryRunCommand);
            _iecBusWindow.Closed += OnIecBusClosed;
            _iecBusWindow.Show(this);
        }

        /// <summary>
        /// Forgets the IEC bus window once the user closes it, and hands focus back to the display.
        /// </summary>
        /// <param name="sender">
        /// The closing window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnIecBusClosed(object? sender, EventArgs e)
        {
            _iecBusWindow = null;
            _display.Focus();
        }

        /// <summary>
        /// Forgets the bus activity window once the user closes it, and hands focus back to the display.
        /// </summary>
        /// <param name="sender">
        /// The closing window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnBusActivityClosed(object? sender, EventArgs e)
        {
            _busActivityWindow = null;
            _display.Focus();
        }

        /// <summary>
        /// Opens (or focuses) the single MMU inspector window.
        /// </summary>
        public void OpenMmuInspector()
        {
            if (_mmuInspectorWindow != null)
            {
                _mmuInspectorWindow.Activate();
                return;
            }

            _mmuInspectorWindow = new MmuInspectorWindow(_host.Engine);
            _mmuInspectorWindow.Closed += OnMmuInspectorClosed;
            _mmuInspectorWindow.Show(this);
        }

        /// <summary>
        /// Forgets the MMU inspector once the user closes it, and hands focus back to the display.
        /// </summary>
        /// <param name="sender">
        /// The closing window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnMmuInspectorClosed(object? sender, EventArgs e)
        {
            _mmuInspectorWindow = null;
            _display.Focus();
        }

        #endregion

        /// <summary>
        /// Reads the OS clipboard asynchronously and caches it for the synchronous kb.paste command.
        /// </summary>
        /// <returns>
        /// A task that completes when the clipboard has been read and cached.
        /// </returns>
        private async System.Threading.Tasks.Task RefreshClipboardAsync()
        {
            TopLevel? top = TopLevel.GetTopLevel(this);
            if (top?.Clipboard == null)
            {
                return;
            }

            // TryGetTextAsync is the non-obsolete replacement for IClipboard.GetTextAsync; it
            // returns null when the clipboard holds no text payload.
            string? text = await top.Clipboard.TryGetTextAsync();
            if (text != null)
            {
                _host.Clipboard.SetText(text);
            }
        }

        /// <summary>
        /// Refreshes the status-bar readout: machine name | effective CPU speed | measured FPS.
        /// </summary>
        /// <remarks>
        /// Pulls the engine's live metrics — <see cref="RetroCore.Hosting.EmulationEngine.MeasuredClockHz"/>,
        /// <see cref="RetroCore.Hosting.EmulationEngine.RatedClockHz"/>, and
        /// <see cref="RetroCore.Hosting.EmulationEngine.MeasuredFps"/> (the latter reused
        /// from the display chip's own frame-rate tracker) — and the catalogue display name. The CPU
        /// cell shows the effective clock plus its percentage of the machine's rated clock, so a host
        /// that cannot keep up reads below 100 %. Called on the slow status timer, never the CPU thread.
        /// </remarks>
        private void UpdateMetricsReadout()
        {
            // Keep the Machine > Full speed tick true to the engine, which machine.speed can change.
            _vm.SyncFullSpeedFromEngine();

            // Continue: kept true here as well, in case a change was posted before a machine swap.
            UpdateContinueButton();

            // No machine attached → leave the readout blank rather than showing "0 MHz | 0 fps".
            if (_host.Engine.CurrentMachine == null)
            {
                _vm.MetricsText = string.Empty;
                _vm.MachineNameText = string.Empty;
                _vm.NoMachineText = TextWithoutMachine();
                return;
            }

            System.Globalization.CultureInfo ic = System.Globalization.CultureInfo.InvariantCulture;
            string name = _host.Session.CurrentEntry?.DisplayName ?? "Machine";

            double ratedHz = _host.Engine.RatedClockHz;
            double measuredHz = _host.Engine.MeasuredClockHz;
            // Show the ACHIEVED clock against the machine's RATED clock, not the achieved one
            // alone. A Mac IIci reading "10.75 MHz" looks simply wrong to anyone who knows it is a
            // 25 MHz machine, because nothing on screen says what it is being compared with.
            // "10.75 / 25.00 MHz (43%)" says the emulation is keeping up 43% of the way, which is
            // the actual message.
            string cpu = FormatClock(measuredHz);
            // A machine that runs as fast as the host can has no rated clock to be compared with:
            // its CpuClockHz only counts machine time (the S/370 showed "1.00 MHz" at full speed).
            bool hostSpeed = _host.Engine.CurrentMachine.RunsAtHostSpeed;

            // Its instructions per real second mostly say how long the guest waits, so it is shown
            // how fast the CPU goes while it goes, and how much of the time that is.
            if (hostSpeed) cpu = _host.Engine.CurrentMachine.HostSpeedMeter.Describe();
            if (ratedHz > 0.0 && !hostSpeed)
            {
                cpu += " / " + FormatClock(ratedHz);
                if (measuredHz > 0.0)
                {
                    int percent = (int)System.Math.Round(measuredHz / ratedHz * 100.0);
                    cpu += " (" + percent.ToString(ic) + "%)";
                }
            }

            // Say so at full speed or at a speed setting other than 100 %, so a reading above or
            // below 100 % is not taken for a fault.
            if (_host.Engine.FullSpeed || hostSpeed)
            {
                cpu += " full speed";
            }
            else if (_host.Engine.SpeedPercent != RetroCore.Machines.Base.MachineBase.DefaultSpeedPercent)
            {
                cpu += " set to " + _host.Engine.SpeedPercent.ToString(ic) + "%";
            }

            double shownFps = _vm.DisplayPanel.IsShowingPanel ? _vm.DisplayPanel.Panel.CurrentFps : _host.Engine.MeasuredFps;
            string fps = shownFps.ToString("0.0", ic) + " fps";

            _vm.MetricsText = cpu + "  |  " + fps;
            _vm.MachineNameText = name;
            UpdateNoMachineText();
        }

        /// <summary>
        /// Formats a CPU clock in hertz as a compact MHz / kHz / Hz string.
        /// </summary>
        /// <param name="hz">
        /// The clock in hertz (0 when unknown).
        /// </param>
        /// <returns>
        /// A readable clock string such as <c>"1.02 MHz"</c>, or <c>"— MHz"</c> when not yet measured.
        /// </returns>
        private static string FormatClock(double hz)
        {
            System.Globalization.CultureInfo ic = System.Globalization.CultureInfo.InvariantCulture;
            if (hz <= 0.0)
            {
                return "— MHz";
            }

            if (hz >= 1_000_000.0)
            {
                return (hz / 1_000_000.0).ToString("0.00", ic) + " MHz";
            }

            if (hz >= 1_000.0)
            {
                return (hz / 1_000.0).ToString("0.0", ic) + " kHz";
            }

            return hz.ToString("0", ic) + " Hz";
        }

        /// <summary>
        /// Hands the device-activity LED bar the current machine's storage surface for the
        /// mounted/empty label cue + tooltip.
        /// </summary>
        /// <remarks>
        /// The LED set itself comes from the machine's <c>DeviceActivityHub</c> (registered at attach and
        /// read each status tick); this only supplies the <see cref="RetroCore.Abstractions.Storage.IStorageMountable"/>
        /// surface (or <c>null</c>) used to dim empty bays and fill drive tooltips. Call after every boot / switch.
        /// </remarks>
        private void RefreshStorageLeds()
        {
            RetroCore.Abstractions.Storage.IStorageMountable? mountable =
                _host.Engine.CurrentMachine as RetroCore.Abstractions.Storage.IStorageMountable;
            _deviceLeds.SetMachine(mountable);
        }

        /// <summary>
        /// Shows Continue only while there is a machine and it is not running: stopped by the
        /// engine, or paused by a command or the debugger.
        /// </summary>
        private void UpdateContinueButton()
        {
            // Not while powered off: Power On is the way back then, not Continue.
            _vm.IsMachineStopped = _host.Engine.CurrentMachine != null && !_host.Engine.AutoRun && !IsPoweredOff;
        }

        /// <summary>
        /// Recomputes the attach + per-capability flags on the shell view model from the current
        /// machine, driving the menu / toolbar gating. Call after every boot / switch / power-off.
        /// </summary>
        /// <remarks>
        /// Capabilities are read by casting the concrete machine to the opt-in interfaces — the same
        /// idiom the rest of the window uses (cartridge / virtual keyboard / audio). Storage is the
        /// exception: every machine implements <see cref="RetroCore.Abstractions.Storage.IStorageMountable"/>,
        /// so the real test is whether it actually exposes any storage slots. A null machine clears
        /// every flag, which collapses the chrome back to the empty no-machine state.
        /// </remarks>
        private void RefreshMachineCapabilities()
        {
            UpdateContinueButton();
            // The title names the machine and its own key hint.
            UpdateWindowTitle();

            RetroCore.Machines.Base.MachineBase? machine = _host.Engine.CurrentMachine;

            _vm.IsMachineAttached = machine != null;
            _vm.HasCartridge = machine is RetroCore.Machines.Base.ICartridgeMachine;
            _vm.HasVirtualKeyboard = machine is RetroCore.Machines.Base.IVirtualKeyboardMachine;
            _vm.HasAudio = machine is RetroCore.Machines.Base.IAudioMachine;
            _vm.HasStorage = machine != null && machine.GetStorageSlots().Count > 0;
            _vm.HasRoms = machine != null && machine.RomReport.Count > 0;
            // Every machine has at least the display-scaling option (declared on MachineBase),
            // so Configure is offered whether or not the machine takes options of its own.
            _vm.HasConfigurableOptions = machine != null
                && RetroCore.Abstractions.Machines.MachineOptionParser.HasOptions(machine.GetType());
            _vm.HasEconet = machine is IEconetMachine;
            _vm.HasIecBus = machine is RetroCore.Abstractions.Iec.IIecBusMachine;
            _vm.HasPrinterPorts = machine is global::RetroCore.Machines.S370.S370MachineBase;
            _vm.HasSerialPorts = machine != null && machine.CharacterDevices.Devices.Count > 0;
            _vm.HasPrinter = machine is RetroCore.Abstractions.Printing.IPrinterMachine;
            _vm.HasControllerPorts = machine != null && machine.ControllerPorts.Ports.Count > 0;
            ShowOperatorPanelStrip();
            _vm.HasDrawnPanel = machine is RetroCore.Abstractions.Machines.OperatorPanel.IOperatorPanelLiveMachine { PanelLayout: not null };

            // A machine whose drawn operator panel is its main display (S/360, S/370) shows the
            // live panel in the Display tab; its consoles are in terminal tabs (ConsoleTerminals).
            UpdateMainDisplay();
            UpdateKeyboardJoystickStatus();
            // The MMU can be the CPU (RISC-V) or a chip on the bus (CoCo 3 GIME): the shared
            // discovery looks in both places, so this is a scan, not a cast.
            _vm.HasMmu = machine != null
                && RetroCore.Abstractions.Cpu.MmuInspection.HasAny(machine.Cpu, machine.Bus);
        }

        /// <summary>
        /// Updates the status-bar text.
        /// </summary>
        /// <param name="text">
        /// The status message.
        /// </param>
        private void SetStatus(string text)
        {
            _vm.StatusText = text;
        }

        /// <summary>
        /// Opens (or brings to front) the on-screen virtual keyboard window.
        /// </summary>
        /// <param name="sender">
        /// The menu item raising the event.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnVirtualKeyboardClicked(object? sender, RoutedEventArgs e)
        {
            if (_virtualKeyboardWindow != null)
            {
                _virtualKeyboardWindow.Activate();
                return;
            }

            // Only open a virtual keyboard the attached machine actually defines. We do NOT show a
            // generic stand-in — a keyboard that doesn't match the real machine is misleading.
            RetroCore.Abstractions.Input.KeyboardLayout? layout = _host.GetVirtualKeyboardLayout();
            if (layout == null)
            {
                SetStatus("No virtual keyboard is defined for this machine yet.");
                return;
            }

            _virtualKeyboardWindow = new VirtualKeyboardWindow(_host.VirtualKeyboard, layout);
            _virtualKeyboardWindow.KeyPressed += OnVirtualKeyPressed;

            // Capture the indicator-lamp ids so the status tick can poll their live state,
            // and seed them once now so the lamps show their current state immediately.
            _indicatorIds = new string[layout.Indicators.Count];
            for (int i = 0; i < layout.Indicators.Count; i++)
            {
                _indicatorIds[i] = layout.Indicators[i].Id;
            }
            UpdateIndicatorLamps();

            // Route physical keys typed while the keyboard window is focused through
            // the same path the main window uses — KeyDown/KeyUp for the matrix keys
            // and modifiers (so a held physical modifier + an on-screen click combine
            // and pressed keys highlight) AND TextInput, otherwise the layout-correct
            // character for a suppressed char key would be lost (nothing typed).
            _virtualKeyboardWindow.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
            _virtualKeyboardWindow.AddHandler(KeyUpEvent, OnWindowKeyUp, RoutingStrategies.Tunnel);
            _virtualKeyboardWindow.AddHandler(TextInputEvent, OnWindowTextInput, RoutingStrategies.Tunnel);

            // Forget the reference when it closes so the next click opens a fresh window.
            _virtualKeyboardWindow.Closed += OnVirtualKeyboardClosed;
            _virtualKeyboardWindow.Show(this);
        }

        /// <summary>
        /// Shows the last virtual key pressed in the status bar.
        /// </summary>
        /// <param name="label">
        /// The label of the pressed key.
        /// </param>
        private void OnVirtualKeyPressed(string label)
        {
            SetStatus("virtual key: " + label);
        }

        /// <summary>
        /// Resets (reboots) the attached machine.
        /// </summary>
        /// <param name="sender">
        /// The control raising the event.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnResetClicked(object? sender, RoutedEventArgs e)
        {
            _host.SoftReset();
            SetStatus("Soft reset (RAM preserved).");
        }

        /// <summary>
        /// Hard-resets (power-cycles) the attached machine — clears RAM, forcing a cold boot.
        /// </summary>
        /// <param name="sender">
        /// The control raising the event.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnHardResetClicked(object? sender, RoutedEventArgs e)
        {
            _host.HardReset();
            SetStatus("Hard reset (power cycle — RAM cleared).");
        }

        /// <summary>
        /// Appends one clickable item per discovered machine to the Machine menu, sorted by name.
        /// </summary>
        /// <remarks>
        /// The list comes straight from the catalogue's <c>[Machine]</c> metadata, so a new machine
        /// package appears automatically. Machines whose required files are missing are disabled.
        /// </remarks>
        private void RefreshMachineMenu()
        {
            MenuItem? machineMenu = this.FindControl<MenuItem>("MachineMenu");
            if (machineMenu == null)
            {
                return;
            }

            // ONLY the machine entries, which live AFTER MachineListSeparator. An earlier version
            // called Items.Clear() here and destroyed the twelve static items the XAML defines
            // above that separator — Gallery, Storage, IEC Devices, Serial Ports, Printer,
            // Cartridge, ROMs, Configure, Econet, both resets and Power Off. They vanished the
            // first time a machine was booted, because that is when the refresh runs.
            int separator = -1;
            for (int i = 0; i < machineMenu.Items.Count; i++)
            {
                if (machineMenu.Items[i] is Separator s && s.Name == "MachineListSeparator")
                {
                    separator = i;
                    break;
                }
            }

            if (separator < 0)
            {
                // No separator means the menu is not laid out the way this code expects. Leaving
                // it alone loses the favourites refresh; clearing it would lose the user's menu.
                return;
            }

            while (machineMenu.Items.Count > separator + 1)
            {
                machineMenu.Items.RemoveAt(machineMenu.Items.Count - 1);
            }

            PopulateMachineMenu();
        }

        /// <summary>
        /// Fills the Machine menu from the catalogue.
        /// </summary>
        /// <remarks>
        /// The list comes straight from the catalogue's <c>[Machine]</c> metadata, so a new machine
        /// package appears automatically. Machines whose required files are missing are disabled.
        /// </remarks>
        private void PopulateMachineMenu()
        {
            MenuItem? machineMenu = this.FindControl<MenuItem>("MachineMenu");
            if (machineMenu == null)
            {
                return;
            }

            System.Collections.Generic.IReadOnlyList<RetroCore.Hosting.Abstractions.MachineCatalogueEntry> entries = _host.Catalogue.Entries;

            // Copy to a list and sort by display name (no LINQ).
            System.Collections.Generic.List<RetroCore.Hosting.Abstractions.MachineCatalogueEntry> sorted =
                new System.Collections.Generic.List<RetroCore.Hosting.Abstractions.MachineCatalogueEntry>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                sorted.Add(entries[i]);
            }

            sorted.Sort(CompareByDisplayName);

            // GROUPED, not one flat list. Every discovered machine used to be appended straight
            // to this menu, and the collection has grown past what a normal screen can show — the
            // list ran off the bottom and the entries at the end were unreachable. A menu cannot
            // be scrolled comfortably or searched at all, so the fix is to keep every level short.
            // Only divide the shortcuts from the groups when there ARE shortcuts. On a fresh
            // install there are neither favourites nor recents, and this used to draw a second
            // separator directly under the XAML one.
            if (AddFavouritesAndRecent(machineMenu, sorted))
            {
                machineMenu.Items.Add(new Separator());
            }
            machineMenu.Items.Add(BuildGroupedMenu("By CPU", sorted, true));
            machineMenu.Items.Add(BuildGroupedMenu("By brand", sorted, false));
            machineMenu.Items.Add(BuildAllMachinesMenu(sorted));
        }

        /// <summary>
        /// Adds the starred and recently booted machines to the top of the Machine menu.
        /// </summary>
        /// <param name="machineMenu">
        /// The Machine menu being populated.
        /// </param>
        /// <param name="sorted">
        /// Every catalogue entry, already sorted by display name.
        /// </param>
        /// <remarks>
        /// These sit ABOVE the grouped submenus and outside them. The point of the whole change is
        /// to reach the two or three machines actually in use without opening anything at all.
        /// </remarks>
        /// <returns>
        /// <c>true</c> when at least one shortcut was added.
        /// </returns>
        private bool AddFavouritesAndRecent(
            MenuItem machineMenu,
            System.Collections.Generic.List<RetroCore.Hosting.Abstractions.MachineCatalogueEntry> sorted)
        {
            int shortcuts = 0;
            string[] favourites = _config.GetFavouriteMachines();
            for (int i = 0; i < favourites.Length; i++)
            {
                RetroCore.Hosting.Abstractions.MachineCatalogueEntry? entry = FindEntry(sorted, favourites[i]);
                if (entry != null)
                {
                    machineMenu.Items.Add(BuildMachineItem(entry, "★ "));
                    shortcuts++;
                }
            }

            string[] recent = _config.GetRecentMachines();
            int added = 0;
            for (int i = 0; i < recent.Length && added < 5; i++)
            {
                // A favourite is already listed above; repeating it just wastes a line.
                if (_config.IsFavouriteMachine(recent[i])) continue;

                RetroCore.Hosting.Abstractions.MachineCatalogueEntry? entry = FindEntry(sorted, recent[i]);
                if (entry == null) continue;

                if (added == 0 && shortcuts > 0) machineMenu.Items.Add(new Separator());
                machineMenu.Items.Add(BuildMachineItem(entry, string.Empty));
                added++;
                shortcuts++;
            }

            return shortcuts > 0;
        }

        /// <summary>
        /// Builds a submenu grouping machines by CPU family or by vendor.
        /// </summary>
        /// <param name="header">
        /// The submenu caption.
        /// </param>
        /// <param name="sorted">
        /// Every catalogue entry, already sorted by display name.
        /// </param>
        /// <param name="byCpu">
        /// <c>true</c> to group by CPU family, <c>false</c> to group by vendor.
        /// </param>
        /// <returns>
        /// The populated submenu.
        /// </returns>
        private MenuItem BuildGroupedMenu(
            string header,
            System.Collections.Generic.List<RetroCore.Hosting.Abstractions.MachineCatalogueEntry> sorted,
            bool byCpu)
        {
            MenuItem root = new MenuItem { Header = header };

            System.Collections.Generic.List<string> keys = new System.Collections.Generic.List<string>();
            for (int i = 0; i < sorted.Count; i++)
            {
                string key = byCpu ? sorted[i].Family : sorted[i].Vendor;
                if (string.IsNullOrWhiteSpace(key)) key = "Other";

                bool seen = false;
                for (int k = 0; k < keys.Count; k++)
                {
                    if (string.Equals(keys[k], key, System.StringComparison.OrdinalIgnoreCase)) { seen = true; break; }
                }
                if (!seen) keys.Add(key);
            }

            keys.Sort(delegate (string a, string b)
            {
                return string.Compare(a, b, System.StringComparison.OrdinalIgnoreCase);
            });

            for (int k = 0; k < keys.Count; k++)
            {
                MenuItem group = new MenuItem { Header = keys[k] };
                for (int i = 0; i < sorted.Count; i++)
                {
                    string key = byCpu ? sorted[i].Family : sorted[i].Vendor;
                    if (string.IsNullOrWhiteSpace(key)) key = "Other";
                    if (!string.Equals(key, keys[k], System.StringComparison.OrdinalIgnoreCase)) continue;

                    group.Items.Add(BuildMachineItem(sorted[i], string.Empty));
                }
                root.Items.Add(group);
            }

            return root;
        }

        /// <summary>
        /// Builds the "All machines" submenu, split into alphabetical ranges.
        /// </summary>
        /// <param name="sorted">
        /// Every catalogue entry, already sorted by display name.
        /// </param>
        /// <returns>
        /// The populated submenu.
        /// </returns>
        /// <remarks>
        /// Kept because the groupings only help when you already know the CPU or the maker. Split
        /// into ranges for the same reason the top level was split: one list of everything is
        /// exactly what did not fit on screen.
        /// </remarks>
        private MenuItem BuildAllMachinesMenu(
            System.Collections.Generic.List<RetroCore.Hosting.Abstractions.MachineCatalogueEntry> sorted)
        {
            MenuItem root = new MenuItem { Header = "All machines" };

            const int PerGroup = 12;
            int index = 0;
            while (index < sorted.Count)
            {
                int last = index + PerGroup - 1;
                if (last >= sorted.Count) last = sorted.Count - 1;

                MenuItem group = new MenuItem
                {
                    Header = FirstLetters(sorted[index].DisplayName) + " - " + FirstLetters(sorted[last].DisplayName),
                };

                for (int i = index; i <= last; i++)
                {
                    group.Items.Add(BuildMachineItem(sorted[i], string.Empty));
                }

                root.Items.Add(group);
                index = last + 1;
            }

            return root;
        }

        /// <summary>
        /// Takes the leading characters of a name, for an alphabetical range caption.
        /// </summary>
        /// <param name="name">
        /// The machine's display name.
        /// </param>
        /// <returns>
        /// Up to three leading characters.
        /// </returns>
        private static string FirstLetters(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            return name.Length <= 3 ? name : name.Substring(0, 3);
        }

        /// <summary>
        /// Builds one clickable machine entry.
        /// </summary>
        /// <param name="entry">
        /// The catalogue entry.
        /// </param>
        /// <param name="prefix">
        /// Text placed before the name, such as a star for a favourite.
        /// </param>
        /// <returns>
        /// The menu item.
        /// </returns>
        private MenuItem BuildMachineItem(
            RetroCore.Hosting.Abstractions.MachineCatalogueEntry entry,
            string prefix)
        {
            MenuItem item = new MenuItem
            {
                Header = prefix + entry.DisplayName,
                IsEnabled = entry.FilesPresent,
                Tag = entry.Id,
            };
            item.Click += OnMachineMenuItemClicked;
            return item;
        }

        /// <summary>
        /// Finds a catalogue entry by id.
        /// </summary>
        /// <param name="sorted">
        /// The entries to search.
        /// </param>
        /// <param name="id">
        /// The catalogue id.
        /// </param>
        /// <returns>
        /// The entry, or <c>null</c> when that machine is no longer installed.
        /// </returns>
        private static RetroCore.Hosting.Abstractions.MachineCatalogueEntry? FindEntry(
            System.Collections.Generic.List<RetroCore.Hosting.Abstractions.MachineCatalogueEntry> sorted,
            string id)
        {
            for (int i = 0; i < sorted.Count; i++)
            {
                if (string.Equals(sorted[i].Id, id, System.StringComparison.OrdinalIgnoreCase)) return sorted[i];
            }
            return null;
        }

        /// <summary>
        /// Orders two catalogue entries by display name (case-insensitive).
        /// </summary>
        /// <param name="a">
        /// First entry.
        /// </param>
        /// <param name="b">
        /// Second entry.
        /// </param>
        /// <returns>
        /// A signed ordering value for <see cref="System.Collections.Generic.List{T}.Sort(System.Comparison{T})"/>.
        /// </returns>
        private static int CompareByDisplayName(
            RetroCore.Hosting.Abstractions.MachineCatalogueEntry a,
            RetroCore.Hosting.Abstractions.MachineCatalogueEntry b)
        {
            return string.Compare(a.DisplayName, b.DisplayName, System.StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Boots the machine whose menu item was clicked.
        /// </summary>
        /// <param name="sender">
        /// The clicked <see cref="MenuItem"/> (its <c>Tag</c> carries the machine id).
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnMachineMenuItemClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.Tag is string id)
            {
                SwitchMachine(id);
            }
        }

        /// <summary>
        /// Opens the visual machine gallery and boots whatever the user picks.
        /// </summary>
        /// <param name="sender">
        /// The control raising the event.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnGalleryClicked(object? sender, RoutedEventArgs e)
        {
            MachineGalleryWindow window = new MachineGalleryWindow(_host.Catalogue, _config, _galleryFilters);
            window.MachineChosen += SwitchMachine;

            // Starring in the gallery changes the shortcuts at the top of the Machine menu, and
            // nothing else would refresh them until the next successful boot.
            window.FavouritesChanged += RefreshMachineMenu;
            window.Show(this);
        }

        /// <summary>
        /// Opens the storage window for the current machine so media can be mounted or ejected.
        /// </summary>
        /// <param name="sender">
        /// The control raising the event.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnStorageClicked(object? sender, RoutedEventArgs e)
        {
            // The window degrades gracefully when the current machine has no mountable storage.
            RetroCore.Abstractions.Storage.IStorageMountable? mountable =
                _host.Engine.CurrentMachine as RetroCore.Abstractions.Storage.IStorageMountable;

            // Pass the engine serializer so mounts/ejects run exclusively with the emulation
            // tick (they mutate live hardware — ATA channel, RTC/CMOS, block store — and
            // must not race the CPU thread), mirroring the config-restore mount path.
            StorageWindow window = new StorageWindow(mountable, _host.Engine.Invoke);
            // Persist each mount/eject so the disk comes back on the next launch, with the
            // device type the unit holds on a slot that has device types (a SCSI target).
            window.MediaChanged += RecordTypedDiskMount;
            window.MediaChanged += OnStorageMediaChanged;
            window.Show(this);
        }

        /// <summary>
        /// After a mount or eject in the Storage window: the machine's warning about its media,
        /// if any, goes on the status line (<see cref="ShowMountNotes"/>).
        /// </summary>
        /// <param name="slotId">The storage slot id.</param>
        /// <param name="unit">The unit within the slot.</param>
        /// <param name="path">The mounted image path, or <c>null</c> when ejected.</param>
        /// <param name="readOnly">Whether the image was mounted read-only.</param>
        /// <param name="deviceType">The device type on a slot with device types, else <c>null</c>.</param>
        /// <param name="driveModel">The drive model on a slot with drive models, else <c>null</c>.</param>
        private void OnStorageMediaChanged(string slotId, int unit, string? path, bool readOnly, string? deviceType, string? driveModel)
        {
            ShowMountNotes();
        }

        /// <summary>
        /// Opens the IEC devices window so the user can choose/attach IEC device kinds
        /// per bus address and mount disk images into attached drives.
        /// </summary>
        /// <param name="sender">The control raising the event.</param>
        /// <param name="e">Routed event data.</param>
        private void OnIecDevicesClicked(object? sender, RoutedEventArgs e)
        {
            if (_iecDevicesWindow != null)
            {
                RefreshIecDevicesWindow();
                _iecDevicesWindow.Activate();
                return;
            }

            // The window degrades gracefully when the machine has no IEC bus.
            IecDevicesWindow window = new IecDevicesWindow(_host.Engine.CurrentMachine, _host.Engine.Invoke);
            // Disk mounts done here persist through the same path as the Storage window.
            window.MediaChanged += RecordDiskMount;
            window.Closed += OnIecDevicesClosed;
            _iecDevicesWindow = window;
            window.Show(this);
        }

        // An open IEC devices window goes on with the machine that is attached now.
        private void RefreshIecDevicesWindow()
        {
            object? machine = _host.Engine.CurrentMachine;
            if (_iecDevicesWindow != null && !ReferenceEquals(_iecDevicesWindow.ShownMachine, machine))
            {
                _iecDevicesWindow.ShowMachine(machine);
            }
        }

        /// <summary>Forgets the IEC devices window once it is closed, and hands focus back to the display.</summary>
        /// <param name="sender">The closing window.</param>
        /// <param name="e">Event data.</param>
        private void OnIecDevicesClosed(object? sender, EventArgs e)
        {
            _iecDevicesWindow = null;
            _display.Focus();
        }

        /// <summary>
        /// Opens the printer window showing the attached machine's captured printer
        /// output (works across machines via <c>IPrinterMachine</c>).
        /// </summary>
        /// <param name="sender">The control raising the event.</param>
        /// <param name="e">Routed event data.</param>
        private void OnPrinterClicked(object? sender, RoutedEventArgs e)
        {
            RetroCore.Abstractions.Printing.IPrinterMachine? printer =
                _host.Engine.CurrentMachine as RetroCore.Abstractions.Printing.IPrinterMachine;

            PrinterWindow window = new PrinterWindow(printer);
            window.Show(this);
        }

        /// <summary>
        /// Opens the cartridge window so the user can insert a built-in or file cartridge, or eject.
        /// </summary>
        /// <param name="sender">
        /// The control raising the event.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        /// <summary>
        /// Opens (or re-focuses) the per-machine ROM-slot configuration window.
        /// </summary>
        /// <param name="sender">
        /// The menu item.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnRomsClicked(object? sender, RoutedEventArgs e)
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            if (machine == null)
            {
                SetStatus("No machine is running.");
                return;
            }

            if (_romConfigWindow != null)
            {
                _romConfigWindow.Activate();
                return;
            }

            _romConfigWindow = new RomConfigWindow(machine, OnRomsSaved);
            _romConfigWindow.Closed += OnRomConfigClosed;
            _romConfigWindow.Show(this);
        }

        /// <summary>
        /// Re-boots the current machine after ROM overrides change, so the new ROMs take effect.
        /// </summary>
        private void OnRomsSaved()
        {
            string? id = _host.Session.CurrentEntry?.Id;
            if (!string.IsNullOrEmpty(id))
            {
                RestartWithNewSettings(id!);
            }
        }

        /// <summary>
        /// Clears the cached ROM-config window when it closes.
        /// </summary>
        /// <param name="sender">
        /// The closing window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnRomConfigClosed(object? sender, EventArgs e)
        {
            _romConfigWindow = null;
            _display.Focus();
        }

        /// <summary>
        /// Opens (or re-focuses) the generic per-machine configuration window, pre-filled
        /// with the machine's saved <c>[MachineOption]</c> choices.
        /// </summary>
        /// <param name="sender">The menu item / toolbar button.</param>
        /// <param name="e">Event data.</param>
        private void OnMachineConfigClicked(object? sender, RoutedEventArgs e)
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            if (machine == null)
            {
                SetStatus("No machine is running.");
                return;
            }

            if (_machineConfigWindow != null)
            {
                _machineConfigWindow.Activate();
                return;
            }

            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            Dictionary<string, string> saved = !folder.IsValid
                ? new Dictionary<string, string>()
                : new Dictionary<string, string>(_config.Machines.GetMachineOptions(folder), StringComparer.OrdinalIgnoreCase);
            _host.StartSettings.PutGivenOptionsOver(machine, saved);
            RetroCore.Machines.Base.Network.HostNetworkOptions.PutRunningOver(machine, saved);

            string displayName = _host.Session.CurrentEntry?.DisplayName ?? _host.Session.CurrentEntry?.Id ?? machine.GetType().Name;

            // A machine with ISA slots also gets its card list and the serial ports of its cards
            // (ISA design, phase 2); the window starts from the saved list, or from the cards the
            // machine has now when none was saved.
            if (machine is global::RetroCore.Buses.Isa.IIsaCardMachine cards)
            {
                List<global::RetroCore.Buses.Isa.IsaSlotEntry>? savedCards = !folder.IsValid ? null : _config.Machines.GetMachineIsaSlots(folder);
                string machineId = _host.Session.CurrentEntry?.Id ?? "";
                int savedCardsVersion = !folder.IsValid ? 0 : _config.Machines.GetMachineIsaSlotsVersion(folder);
                _machineConfigWindow = new MachineConfigWindow(machine.GetType(), saved, displayName, machineId, cards, savedCards, OnMachineCardsSaved, savedCardsVersion);
            }
            else
            {
                _machineConfigWindow = new MachineConfigWindow(machine.GetType(), saved, displayName, _host.Session.CurrentEntry?.Id ?? "", OnMachineOptionsSaved);
            }
            // A machine with printer ports also gets its Printers section: model and outputs per port.
            if (machine is RetroCore.Abstractions.Printing.IPrinterPortMachine printerPorts)
            {
                List<RetroCore.Abstractions.Printing.PrinterPortSettings>? savedPrinters = RetroCore.Abstractions.Printing.PrinterPortSettings.PutRunningOver(machine,
                    !folder.IsValid ? null : _config.Machines.GetMachinePrinters(folder), out _);
                _machineConfigWindow.AddPrinters(printerPorts, savedPrinters, OnMachinePrintersSaved);
            }
            // A machine with serial ports gets the shared serial server section on its Ports
            // page; it reads and writes the console.mux lines of the machine's startup script.
            if (machine is RetroCore.Abstractions.Machines.Console.IConsoleHost)
            {
                _machineConfigWindow.AddSharedServer(RetroCore.Hosting.Machines.Session.MachineStartupScript.PathFor(machine.GetType()), displayName);
            }
            // A machine with a MIDI port or a sound input gets the Sound section on its Ports page:
            // the host MIDI device and recording device behind them, kept as the audio.midi.out and
            // audio.input lines of the machine's startup script.
            RetroCore.Hosting.Machines.Audio.HostAudioPorts hostAudio = _host.HostAudio;
            if (hostAudio.MidiPorts.Count > 0 || hostAudio.InputPorts.Count > 0)
            {
                string audioScript = RetroCore.Hosting.Machines.Session.MachineStartupScript.PathFor(machine.GetType());
                RetroCore.Hosting.Abstractions.IHostAudioInputs? inputs = hostAudio.AudioInputs;
                _machineConfigWindow.AddHostAudio(audioScript, displayName, new Controls.HostAudioPanel(
                    RetroCore.Hosting.Machines.Audio.HostAudioScript.Load(audioScript),
                    hostAudio.MidiOutputs.DeviceNames(), hostAudio.MidiOutputs.Unavailable,
                    inputs != null ? inputs.DeviceNames() : System.Array.Empty<string>(),
                    inputs != null ? inputs.Unavailable : "This program cannot record sound.",
                    hostAudio.MidiPorts.Count > 0 ? hostAudio.MidiPorts[0].MidiPortName : null,
                    hostAudio.InputPorts.Count > 0 ? hostAudio.InputPorts[0].AudioInputName : null));
            }
            // Every machine gets the Controllers section; one without a controller port gets a
            // line that says so.
            _machineConfigWindow.AddControllers(machine.ControllerPorts, SavedControllerSettings(machine.ControllerPorts),
                machine.ControllerPorts.KeyboardJoystick, _host.Engine.Gamepads, OnControllerSettingsChanged);
            // Every machine gets the Setups page: its board's saved setups.
            if (folder.IsValid)
            {
                RetroCore.Desktop.Controls.MachineSetupsPanel setups = new RetroCore.Desktop.Controls.MachineSetupsPanel(
                    _config.Machines, folder, displayName, FlushRunningMachineNvram, OnSetupPicked);
                setups.BeforeSave = () => _host.StartSettings.TakeRunning(_host.Engine.CurrentMachine, _config.Machines, folder);
                _machineConfigWindow.AddSetups(setups, _config.Machines.CurrentSetupName(folder), OnSetupChosen,
                    DiskLines(machine, _config.Machines.GetMachine(folder)));
                // The hard disks of the setup get a Convert... button (raw <-> fixed VHD), shown
                // only while the machine is powered off.
                List<string> hdLabels = new List<string>();
                List<string> hdPaths = new List<string>();
                HardDisks(machine, _config.Machines.GetMachine(folder), hdLabels, hdPaths);
                _machineConfigWindow.AddHardDiskConvert(hdLabels, hdPaths, IsPoweredOff);
            }
            _machineConfigWindow.Closed += OnMachineConfigClosed;
            _machineConfigWindow.Show(this);
        }

        /// <summary>
        /// Persists the chosen printer port settings for the current machine. The options or cards
        /// callback that follows reboots the machine, and the boot applies them.
        /// </summary>
        /// <remarks>
        /// The window shows only the ports the machine has now, so the saved settings of a port it
        /// does not show (ttyb set to a terminal for a while, an IEC printer detached) are kept,
        /// through the shared <see cref="RetroCore.Abstractions.Printing.PrinterPortSettings.Merge"/>.
        /// </remarks>
        /// <param name="printers">
        /// One entry per printer port shown.
        /// </param>
        private void OnMachinePrintersSaved(List<RetroCore.Abstractions.Printing.PrinterPortSettings> printers)
        {
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            if (folder.IsValid)
            {
                _config.Machines.SetMachinePrinters(folder,
                    RetroCore.Abstractions.Printing.PrinterPortSettings.Merge(_config.Machines.GetMachinePrinters(folder), printers));
            }
        }

        /// <summary>
        /// Persists the chosen options for the current machine, then reboots it so they take effect.
        /// </summary>
        /// <param name="values">The validated option values keyed by option name.</param>
        private void OnMachineOptionsSaved(Dictionary<string, string> values)
        {
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            if (folder.IsValid)
            {
                _config.Machines.SetMachineOptions(folder, values);
            }

            // A setup put in use by this save: restart only when something a restart picks up
            // (settings, cards, disks, ROM choice, BIOS settings) differs from what runs.
            string? switched = _setupSwitchName;
            if (switched != null)
            {
                bool same = !_setupSwitchNeedsRestart && folder.IsValid;
                _setupSwitchName = null;
                // Nothing was edited after the setup was loaded: the pages wrote the setup's own
                // settings back (some of them as default values the file leaves out), which is no
                // change to save.
                if (!_setupSwitchEdited && folder.IsValid)
                {
                    _config.Machines.ForgetChangedMark(folder);
                }
                if (same)
                {
                    _config.Machines.Setups.ForgetPendingNvram(folder);
                    SetStatus("Setup '" + switched + "' is in use. It holds what the machine runs now, so the machine was not restarted.");
                    return;
                }
            }

            // Reboot via the same full-reconstruct path ROM overrides use; the boot flow
            // re-applies the saved options through ConfigureFromArgs. Save + reboot powers a
            // powered-off machine on too.
            string? id = _host.Session.CurrentEntry?.Id;
            if (!string.IsNullOrEmpty(id))
            {
                RestartWithNewSettings(id!, powerOn: true);
            }
        }

        /// <summary>
        /// Persists the chosen options and the card list of a machine with ISA slots, then
        /// reboots it so they take effect.
        /// </summary>
        /// <param name="values">
        /// The validated option values keyed by option name.
        /// </param>
        /// <param name="cards">
        /// The card list, one entry per fitted slot.
        /// </param>
        private void OnMachineCardsSaved(Dictionary<string, string> values, List<global::RetroCore.Buses.Isa.IsaSlotEntry> cards)
        {
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            if (folder.IsValid)
            {
                _config.Machines.SetMachineIsaSlots(folder, cards);
            }
            OnMachineOptionsSaved(values);
        }

        /// <summary>
        /// Load on the Setups page: fills every page of the settings window with the setup's
        /// settings. Nothing is applied and nothing restarts; the window's Save + reboot does that
        /// (<see cref="OnSetupChosen"/>), Cancel leaves everything as it was.
        /// </summary>
        /// <param name="name">The setup's name.</param>
        private void OnSetupPicked(string name)
        {
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            MachineBase? machine = _host.Engine.CurrentMachine;
            if (_machineConfigWindow == null || machine == null || !folder.IsValid)
            {
                return;
            }
            RetroCore.Hosting.Machines.Config.MachineConfig? setup = _config.Machines.Setups.ReadSetup(folder, name);
            if (setup == null)
            {
                SetStatus("The setup '" + name + "' cannot be read.");
                return;
            }
            _machineConfigWindow.ShowSetup(
                name,
                setup.Options ?? new Dictionary<string, string>(),
                setup.IsaSlots,
                setup.IsaSlotsVersion ?? 0,
                setup.Printers,
                setup.Controllers,
                setup.KeyboardJoystick ?? false,
                DiskLines(machine, setup));
        }

        /// <summary>
        /// Save + reboot after a setup was loaded into the settings window: puts that setup in
        /// use (its ROM choice now, its BIOS settings when the next machine is built). The window
        /// then hands over its pages' settings and <see cref="OnMachineOptionsSaved"/> restarts
        /// the machine, or not when nothing a restart picks up differs from what runs.
        /// </summary>
        /// <param name="name">The setup's name.</param>
        /// <returns>True when the setup is in use.</returns>
        private bool OnSetupChosen(string name)
        {
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            if (!folder.IsValid)
            {
                return false;
            }
            // What a restart picks up, compared before and after: the settings the window's pages
            // show (compared as the window's .ini text, which leaves values at their default out,
            // so a page that writes a default does not count), the rest of the settings (disks,
            // ports and so on) and the ROM choice, and the BIOS settings.
            bool pagesChanged = _machineConfigWindow == null || _machineConfigWindow.ChangedSinceOpened;
            _setupSwitchEdited = _machineConfigWindow == null || _machineConfigWindow.ChangedSinceLoad;
            FlushRunningMachineNvram();
            string before = _config.Machines.Snapshot(folder, withoutWindowPages: true);
            bool sameNvram = _config.Machines.Setups.NvramMatches(folder, name);
            if (!_config.Machines.LoadSetup(folder, name, out string? problem, nvramWhenNextMachineIsBuilt: true))
            {
                SetStatus(problem ?? "The setup could not be put in use.");
                return false;
            }
            string after = _config.Machines.Snapshot(folder, withoutWindowPages: true);
            _setupSwitchName = name;
            _setupSwitchNeedsRestart = pagesChanged || !sameNvram || !string.Equals(before, after, StringComparison.Ordinal);
            return true;
        }

        /// <summary>
        /// The disks a setup names, one line each, for the settings window's Media page; null
        /// for a machine without drives.
        /// </summary>
        /// <param name="machine">The running machine.</param>
        /// <param name="setup">The setup's settings.</param>
        /// <returns>The lines, or null.</returns>
        private static List<string>? DiskLines(MachineBase machine, RetroCore.Hosting.Machines.Config.MachineConfig setup)
        {
            if (!(machine is RetroCore.Abstractions.Storage.IStorageMountable))
            {
                return null;
            }
            List<string> lines = new List<string>();
            RetroCore.Hosting.Machines.Config.MountedImage[]? disks = setup.Storage?.Disks;
            for (int i = 0; disks != null && i < disks.Length; i++)
            {
                string path = disks[i].Path;
                bool there = System.IO.File.Exists(path) || System.IO.Directory.Exists(path);
                lines.Add(disks[i].SlotId + " " + disks[i].Unit + ": " + System.IO.Path.GetFileName(path)
                    + (there ? string.Empty : "   (not found in " + System.IO.Path.GetDirectoryName(path) + ")"));
            }
            return lines;
        }

        /// <summary>
        /// The hard disks a setup names (disks in a slot whose media are hard disks) that exist as
        /// files, for the Convert... buttons on the settings window's Media page.
        /// </summary>
        /// <param name="machine">The running machine.</param>
        /// <param name="setup">The setup's settings.</param>
        /// <param name="labels">Receives "slot unit: file name" per disk.</param>
        /// <param name="paths">Receives the image file per disk.</param>
        private static void HardDisks(MachineBase machine, RetroCore.Hosting.Machines.Config.MachineConfig setup, List<string> labels, List<string> paths)
        {
            if (!(machine is RetroCore.Abstractions.Storage.IStorageMountable mountable))
            {
                return;
            }
            IReadOnlyList<RetroCore.Abstractions.Storage.StorageSlotDescriptor> slots = mountable.GetStorageSlots();
            RetroCore.Hosting.Machines.Config.MountedImage[]? disks = setup.Storage?.Disks;
            for (int i = 0; disks != null && i < disks.Length; i++)
            {
                bool hardDisk = false;
                for (int s = 0; s < slots.Count; s++)
                {
                    if (string.Equals(slots[s].SlotId, disks[i].SlotId, StringComparison.OrdinalIgnoreCase)
                        && slots[s].MediaCategory == RetroCore.Abstractions.Machines.MachineMediaType.HardDisks)
                    {
                        hardDisk = true;
                    }
                }
                if (hardDisk && System.IO.File.Exists(disks[i].Path))
                {
                    labels.Add(disks[i].SlotId + " " + disks[i].Unit + ": " + System.IO.Path.GetFileName(disks[i].Path));
                    paths.Add(disks[i].Path);
                }
            }
        }

        /// <summary>Clears the cached config window when it closes and returns focus to the display.</summary>
        /// <param name="sender">The closing window.</param>
        /// <param name="e">Event data.</param>
        private void OnMachineConfigClosed(object? sender, EventArgs e)
        {
            _machineConfigWindow = null;
            _display.Focus();
        }

        /// <summary>Opens the Econet networking configuration window for the attached machine.</summary>
        /// <param name="sender">The control raising the event.</param>
        /// <param name="e">Routed event data.</param>
        private void OnEconetClicked(object? sender, RoutedEventArgs e)
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            if (machine == null)
            {
                SetStatus("No machine is running.");
                return;
            }
            if (!(machine is IEconetMachine))
            {
                SetStatus("This machine has no Econet interface.");
                return;
            }
            if (_econetConfigWindow != null)
            {
                _econetConfigWindow.Activate();
                return;
            }

            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            EconetConfig? saved = !folder.IsValid ? null : _config.Machines.GetMachine(folder).Econet;
            string displayName = _host.Session.CurrentEntry?.DisplayName ?? _host.Session.CurrentEntry?.Id ?? machine.GetType().Name;

            _econetConfigWindow = new EconetConfigWindow(saved, displayName, OnEconetConfigSaved);
            _econetConfigWindow.Closed += OnEconetConfigClosed;
            _econetConfigWindow.Show(this);
        }

        /// <summary>Persists the edited Econet config for the current machine and re-applies the link live.</summary>
        /// <param name="config">The edited configuration.</param>
        private void OnEconetConfigSaved(EconetConfig config)
        {
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            if (folder.IsValid)
            {
                _config.Machines.GetMachine(folder).Econet = config;
                _config.Machines.MarkChanged(folder);
            }

            // Re-apply the link immediately — no reboot needed.
            ApplyEconetConfig();
            SetStatus(config.Enabled ? "Econet configuration saved + applied." : "Econet disabled.");
        }

        /// <summary>Clears the cached Econet window when it closes and returns focus to the display.</summary>
        /// <param name="sender">The closing window.</param>
        /// <param name="e">Event data.</param>
        private void OnEconetConfigClosed(object? sender, EventArgs e)
        {
            _econetConfigWindow = null;
            _display.Focus();
        }

        /// <summary>Shows the attached machine's operator panel on the toolbar, as its toolbar-panel option says.</summary>
        private void ShowOperatorPanelStrip()
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            _operatorPanel.ShowMachine(machine, machine?.ToolbarPanelName
                ?? RetroCore.Abstractions.Machines.OperatorPanel.ToolbarPanelOption.Auto);
        }

        /// <summary>
        /// Applies the attached machine's display-scaling choice to the surface.
        /// </summary>
        /// <remarks>
        /// Read AFTER the machine's options have been applied, because that is what sets it. The
        /// machine answers with a name rather than the host's enum so it needs no reference to
        /// the UI. A machine whose own display-scaling option is left at "default" is drawn the
        /// way the global Display setting in Preferences says; smoothing always comes from that
        /// setting.
        ///
        /// <para>Called on the startup boot, on every machine switch, and when Preferences
        /// changes the setting. It used to run on the startup boot only, so a machine switched to
        /// later kept the previous machine's mode.</para>
        /// </remarks>
        private void ApplyDisplayScaling()
        {
            MachineBase? machine = _host.Engine.CurrentMachine;

            RetroCore.Desktop.Controls.DisplayScalingMode mode = RetroCore.Desktop.Controls.DisplayScaling.Resolve(
                machine?.DisplayScalingModeName, _config.GetDisplayScaling());
            bool smooth = _config.GetDisplaySmoothing();

            _display.ScalingMode = mode;
            _display.Smoothing = smooth;
            _display.InvalidateVisual();

            // Every screen of the machine is drawn the same way, tab or window.
            IReadOnlyList<RetroCore.Desktop.ViewModels.ScreenTabViewModel> tabs = _vm.Docking.ScreenTabs;
            for (int i = 0; i < tabs.Count; i++)
            {
                tabs[i].Surface.ScalingMode = mode;
                tabs[i].Surface.Smoothing = smooth;
                tabs[i].Surface.InvalidateVisual();
            }
            for (int i = 0; i < _secondaryWindows.Count; i++)
            {
                _secondaryWindows[i].ApplyScaling(mode, smooth);
            }
        }

        /// <summary>
        /// Opens the window that says what each console port is connected to, and applies and
        /// remembers what the user chooses.
        /// </summary>
        private void OnSerialPortsClicked(object? sender, RoutedEventArgs e)
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            string name = _host.Session.CurrentEntry?.DisplayName ?? "Machine";
            Dictionary<string, RetroCore.Hosting.Machines.Console.PortBinding> saved = !folder.IsValid
                ? new Dictionary<string, RetroCore.Hosting.Machines.Console.PortBinding>()
                : _config.Machines.GetMachinePorts(folder);

            SerialPortsWindow window = new SerialPortsWindow(
                machine?.CharacterDevices,
                saved,
                name,
                bindings =>
                {
                    if (folder.IsValid)
                    {
                        _config.Machines.SetMachinePorts(folder, bindings);
                    }
                });
            window.Show(this);
        }

        /// <summary>
        /// Opens the live byte trace of the machine's console ports. The window explains it when no
        /// machine is attached or the machine has no ports.
        /// </summary>
        /// <param name="sender">
        /// The menu item.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnSerialTraceClicked(object? sender, RoutedEventArgs e)
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            string name = _host.Session.CurrentEntry?.DisplayName ?? "Machine";
            SerialTraceWindow window = new SerialTraceWindow(machine?.CharacterDevices, name);
            window.Show(this);
        }

        /// <summary>
        /// Opens the editor for the attached machine's startup script. "Save and run" runs it through
        /// the same script host as the File menu's Run Script.
        /// </summary>
        /// <param name="sender">
        /// The menu item.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnEditStartupScriptClicked(object? sender, RoutedEventArgs e)
        {
            string? path = _host.MachineStartupScriptPath;
            if (path == null)
            {
                SetStatus("No machine is attached.");
                return;
            }
            string name = _host.Session.CurrentEntry?.DisplayName ?? "this machine";
            ScriptEditorWindow window = new ScriptEditorWindow(
                path,
                RetroCore.Hosting.Machines.Session.MachineStartupScript.Template(name),
                name,
                RunStartupScriptFromEditor);
            window.Show(this);
        }

        /// <summary>
        /// Runs a script the editor just saved and refreshes the screens it may have changed.
        /// </summary>
        /// <param name="path">
        /// The saved script.
        /// </param>
        /// <returns>
        /// <c>true</c> when every command succeeded.
        /// </returns>
        private bool RunStartupScriptFromEditor(string path)
        {
            bool ok = _host.RunScript(path);
            RefreshScreens();
            SetStatus(ok ? "Ran startup script." : "Startup script reported errors — see console.");
            return ok;
        }

        /// <summary>
        /// Runs the machine's own startup script, when it has one, and reports in the status bar. Called
        /// after the saved options, ports and media are applied, on first boot and on every switch.
        /// </summary>
        private void RunMachineStartupScript()
        {
            bool ok = _host.RunMachineStartupScript(out string? path);
            if (path == null)
            {
                return;
            }
            RefreshScreens();
            SetStatus(ok
                ? "Ran " + System.IO.Path.GetFileName(path) + "."
                : System.IO.Path.GetFileName(path) + " reported errors — see console.");
        }

        private void OnCartridgeClicked(object? sender, RoutedEventArgs e)
        {
            // The window explains it when there is no machine or the machine has no cartridge slot.
            // Reads and mutations (insert/eject reboot the machine) run serialized with the emulation tick.
            CartridgeWindow window = new CartridgeWindow(_host.Engine.CurrentMachine, _host.Engine.Invoke);
            // Persist insert/eject so the cartridge comes back on the next launch.
            window.MediaChanged += RecordCartridge;
            window.Show(this);
        }

        /// <summary>
        /// Opens the gated debugger window (single instance), enabling the debug gate while it is open.
        /// </summary>
        /// <param name="sender">
        /// The control raising the event.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        /// <summary>
        /// Opens (or re-focuses) the joystick diagnostic / port-assignment window.
        /// </summary>
        /// <param name="sender">
        /// The menu item.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnJoystickClicked(object? sender, RoutedEventArgs e)
        {
            // Single instance.
            if (_joystickWindow != null)
            {
                _joystickWindow.Activate();
                return;
            }

            MachineBase? machine = _host.Engine.CurrentMachine;
            RetroCore.Abstractions.Controllers.ControllerPortList ports = machine != null
                ? machine.ControllerPorts
                : new RetroCore.Abstractions.Controllers.ControllerPortList();
            _joystickWindow = new JoystickWindow(_host.Engine.Gamepads, ports, SavedControllerSettings(ports));
            _joystickWindow.SettingsChanged += OnControllerSettingsChanged;
            _joystickWindow.Closed += OnJoystickClosed;
            _joystickWindow.Show(this);
        }

        /// <summary>
        /// Allows the copy effect while a file payload is dragged over the window.
        /// </summary>
        /// <param name="sender">
        /// The window.
        /// </param>
        /// <param name="e">
        /// Drag event data.
        /// </param>
        private void OnDragOver(object? sender, DragEventArgs e)
        {
            // DataTransfer / DataFormat.File are the non-obsolete replacements for Data / DataFormats.Files.
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        /// <summary>
        /// Routes each dropped file to the running machine (mount / insert / load / type).
        /// </summary>
        /// <param name="sender">
        /// The window.
        /// </param>
        /// <param name="e">
        /// Drop event data carrying the file payload.
        /// </param>
        private void OnFileDrop(object? sender, DragEventArgs e)
        {
            // TryGetFiles is the non-obsolete replacement for Data.GetFiles; it returns an array
            // (null when the drop carries no file payload).
            IStorageItem[]? files = e.DataTransfer.TryGetFiles();
            if (files == null)
            {
                return;
            }

            // Index-based loop (no foreach) — route each dropped file in turn.
            for (int i = 0; i < files.Length; i++)
            {
                string? path = files[i].TryGetLocalPath();
                if (!string.IsNullOrEmpty(path))
                {
                    RouteDroppedFile(path!);
                }
            }

            _display.Focus();
        }

        /// <summary>
        /// Classifies and applies a single dropped file, surfacing the result in the status bar.
        /// </summary>
        /// <param name="path">
        /// The absolute path of the dropped file.
        /// </param>
        private void RouteDroppedFile(string path)
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            DropAction action = DropClassifier.Classify(machine, path);

            if (machine == null || action.Kind == DropActionKind.Unhandled)
            {
                SetStatus(action.Message);
                return;
            }

            (bool ok, string message) = DropRouter.Apply(action, machine, _host.Engine);
            SetStatus(message);
            if (ok)
            {
                ShowMountNotes();
            }
            else if (action.Kind is DropActionKind.MountDisk or DropActionKind.MountTape or DropActionKind.MountHardDisk)
            {
                // It stays in sight, like a disk the start could not put in.
                _frame.ErrorMessage = message;
            }

            // Persist media changes so they come back on the next launch. A dropped
            // disk mounts read-only=false (see DropRouter.ApplyMount); a program load is
            // transient runtime state and is deliberately not persisted.
            if (ok)
            {
                switch (action.Kind)
                {
                    case DropActionKind.MountDisk:
                    case DropActionKind.MountTape:
                    case DropActionKind.MountHardDisk:
                        RecordDiskMount(action.SlotId, action.Unit, action.Path, false);
                        break;
                    case DropActionKind.Cartridge:
                        RecordCartridge(action.Path);
                        break;
                }
            }
        }

        /// <summary>
        /// Persists a disk mount/eject for the current machine: updates the saved mount set
        /// (replacing or removing the entry for the same slot+unit) so it is re-attached next launch.
        /// </summary>
        /// <param name="slotId">
        /// The storage slot id.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <param name="path">
        /// The mounted image/folder path, or <c>null</c> when ejected.
        /// </param>
        /// <param name="readOnly">
        /// Whether the image was mounted read-only.
        /// </param>
        private void RecordDiskMount(string slotId, int unit, string? path, bool readOnly)
        {
            RecordTypedDiskMount(slotId, unit, path, readOnly, null, null);
        }

        /// <summary>
        /// Persists the mount state of one drive, with the device type the unit holds.
        /// </summary>
        /// <param name="slotId">
        /// The storage slot id.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <param name="path">
        /// The mounted image/folder path, or <c>null</c> when ejected.
        /// </param>
        /// <param name="readOnly">
        /// Whether the image was mounted read-only.
        /// </param>
        /// <param name="deviceType">
        /// The device type on a slot with device types (a SCSI target), else <c>null</c>.
        /// </param>
        /// <param name="driveModel">
        /// The drive model the unit is on a slot whose device types have drive models, else <c>null</c>.
        /// </param>
        private void RecordTypedDiskMount(string slotId, int unit, string? path, bool readOnly, string? deviceType, string? driveModel)
        {
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            if (!folder.IsValid)
            {
                return;
            }

            // The upsert/remove + save lives in the config service (the "standard logic"):
            // a mount adds/replaces this slot+unit entry; an eject (null path) drops it, so the
            // machine remembers each disk until it is explicitly ejected.
            _config.Machines.RecordMount(folder, slotId, unit, path, readOnly, deviceType, driveModel);
        }

        /// <summary>
        /// Persists the inserted-cartridge path (or <c>null</c> on eject) for the current machine.
        /// </summary>
        /// <param name="insertedFilePath">
        /// The cartridge image path, or <c>null</c> when the slot is now empty.
        /// </param>
        private void RecordCartridge(string? insertedFilePath)
        {
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            if (folder.IsValid)
            {
                _config.Machines.SetMachineCartridge(folder, insertedFilePath);
            }
        }

        /// <summary>
        /// Puts the machine's warning about the media in its drives on the status line, when it
        /// has one: on the PC/AT, saved BIOS settings that name another hard disk type or floppy
        /// size than the disk in the drive, with how to fix it in the BIOS setup.
        /// </summary>
        /// <remarks>
        /// Called after the saved disks are put back, after a mount or eject in the Storage
        /// window and after a dropped disk. The settings are never changed for the user (decided
        /// by Ronny 2026-11-18); the note only tells.
        /// </remarks>
        private void ShowMountNotes()
        {
            if (_host.Engine.CurrentMachine is not RetroCore.Abstractions.Storage.IStorageMountable mountable)
            {
                return;
            }
            string? note = null;
            _host.Engine.Invoke(() => note = RetroCore.Hosting.MountNotes.First(mountable));
            if (note != null)
            {
                SetStatus("⚠ " + note);
            }
        }

        /// <summary>
        /// Shows in the red strip what the machine started without and what to do about it: a disk another
        /// program writes to, its network (a TAP card that does not exist, a port in use). Takes the strip
        /// away when nothing is wrong.
        /// </summary>
        /// <remarks>
        /// The strip and not the status line: the text holds commands to copy, and the next status
        /// message would replace it.
        /// </remarks>
        private void ShowStartProblems()
        {
            List<string> problems = new List<string>(_host.StartSettings.LastDiskProblems);
            string? network = _host.Engine.CurrentMachine?.Ethernet.HostNetworkProblem;
            if (network != null)
            {
                problems.Add(network);
            }
            _frame.ErrorMessage = problems.Count == 0 ? null : string.Join("\n", problems);
        }

        /// <summary>
        /// Opens (or re-focuses) the audio volume/mute window.
        /// </summary>
        /// <param name="sender">
        /// The menu item.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnAudioClicked(object? sender, RoutedEventArgs e)
        {
            if (_audioWindow != null)
            {
                _audioWindow.Activate();
                return;
            }

            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();

            // Hand the window the current machine's mixer (if it has audio) for per-chip controls
            // + live statistics; null when the machine is silent.
            RetroCore.Chips.Base.SoundMixer? mixer = null;
            if (_host.Engine.CurrentMachine is RetroCore.Machines.Base.IAudioMachine audioMachine
                && audioMachine.Mixer is RetroCore.Chips.Base.SoundMixer concreteMixer)
            {
                mixer = concreteMixer;
            }

            // Seed from the engine's current live state (audio always starts at max each launch —
            // volume/mute are deliberately NOT persisted).
            _audioWindow = new AudioWindow(_host.Engine.Audio.Volume, _host.Engine.Audio.Muted, OnAudioChanged, mixer);
            _audioWindow.Closed += OnAudioWindowClosed;
            _audioWindow.Show(this);
        }

        /// <summary>
        /// Applies a master audio change from the audio window (live only — not persisted).
        /// </summary>
        /// <param name="volume">
        /// The master volume in the range 0..1.
        /// </param>
        /// <param name="muted">
        /// Whether output is muted.
        /// </param>
        private void OnAudioChanged(double volume, bool muted)
        {
            _host.Engine.Audio.Volume = (float)volume;
            _host.Engine.Audio.Muted = muted;
        }

        /// <summary>
        /// Clears the cached audio window when it closes.
        /// </summary>
        /// <param name="sender">
        /// The closing window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnAudioWindowClosed(object? sender, EventArgs e)
        {
            _audioWindow = null;
            _display.Focus();
        }

        /// <summary>
        /// Saves controller settings the user changed (in the Joysticks window or the machine
        /// configuration window) and applies them to the running machine at once.
        /// </summary>
        /// <remarks>
        /// A window shows only the ports the machine has now, so the saved settings of a port it
        /// does not show (a game port card taken out for a while) are kept, through the shared
        /// <see cref="RetroCore.Abstractions.Controllers.ControllerPortSettings.Merge"/>.
        /// </remarks>
        /// <param name="controllers">
        /// One entry per controller port shown.
        /// </param>
        /// <param name="keyboardJoystick">
        /// Whether the keyboard joystick is ticked.
        /// </param>
        private void OnControllerSettingsChanged(List<RetroCore.Abstractions.Controllers.ControllerPortSettings> controllers, bool keyboardJoystick)
        {
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            List<RetroCore.Abstractions.Controllers.ControllerPortSettings>? saved =
                folder.IsValid ? _config.Machines.GetMachineControllers(folder) : null;
            // Settings saved before a port was renamed (the BBC Micro's joystick0 and joystick1)
            // are merged, and so written back, under the port's new id.
            MachineBase? running = _host.Engine.CurrentMachine;
            if (running != null)
            {
                saved = running.ControllerPorts.WithCurrentIds(saved);
            }
            List<RetroCore.Abstractions.Controllers.ControllerPortSettings> merged =
                RetroCore.Abstractions.Controllers.ControllerPortSettings.Merge(saved, controllers);
            if (folder.IsValid)
            {
                _config.Machines.SetMachineControllers(folder, merged, keyboardJoystick);
            }
            List<string> problems = _host.UpdateControllerSettings(merged, keyboardJoystick);
            if (problems.Count > 0)
            {
                SetStatus("Controller settings: " + problems[0]);
            }
            UpdateKeyboardJoystickStatus();
        }

        /// <summary>
        /// The running machine's saved controller settings, or the old Joysticks window's pad
        /// choices turned into settings, or null when neither was saved.
        /// </summary>
        /// <param name="ports">
        /// The machine's controller ports, which the old choices are turned for.
        /// </param>
        /// <returns>
        /// The settings, or null.
        /// </returns>
        private List<RetroCore.Abstractions.Controllers.ControllerPortSettings>? SavedControllerSettings(
            RetroCore.Abstractions.Controllers.ControllerPortList ports)
        {
            RetroCore.Hosting.Machines.Config.MachineConfigKey folder = CurrentMachineFolder();
            List<RetroCore.Abstractions.Controllers.ControllerPortSettings>? saved =
                folder.IsValid ? _config.Machines.GetMachineControllers(folder) : null;
            if (saved != null)
            {
                return saved;
            }
            return OlderControllerSettings(folder, ports);
        }

        /// <summary>
        /// The pad choices the old Joysticks window saved for a board, turned into controller
        /// settings, for a board with no controller settings saved (used by the shared start path).
        /// </summary>
        /// <param name="board">The board.</param>
        /// <param name="ports">The machine's controller ports, which the old choices are turned for.</param>
        /// <returns>The settings, or null when nothing was saved.</returns>
        private List<RetroCore.Abstractions.Controllers.ControllerPortSettings>? OlderControllerSettings(
            RetroCore.Hosting.Machines.Config.MachineConfigKey board,
            RetroCore.Abstractions.Controllers.ControllerPortList ports)
        {
            return LegacyJoystickSettings.Convert(_config.GetJoystickAssignments(board), ports);
        }

        /// <summary>
        /// Shows on the status bar which keys drive the joystick while the keyboard joystick is
        /// on; nothing while it is off.
        /// </summary>
        private void UpdateKeyboardJoystickStatus()
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            string text = string.Empty;
            if (machine != null && machine.ControllerPorts.KeyboardJoystick)
            {
                IReadOnlyList<RetroCore.Abstractions.Controllers.ControllerPort> ports = machine.ControllerPorts.Ports;
                System.Text.StringBuilder sb = new System.Text.StringBuilder("Keyboard joystick on");
                bool any = false;
                for (int i = 0; i < ports.Count; i++)
                {
                    if (ports[i].Settings.Source == RetroCore.Abstractions.Controllers.ControllerSource.Keyboard)
                    {
                        sb.Append(any ? ", " : ": ");
                        sb.Append(ports[i].Info.Name).Append(" = ")
                          .Append(RetroCore.Abstractions.Controllers.KeyboardJoystickKeys.IniName(ports[i].Settings.Keys));
                        any = true;
                    }
                }
                if (!any)
                {
                    sb.Append(" (no port is set to the keyboard)");
                }
                text = sb.ToString();
            }
            if (_vm.KeyboardJoystickText != text)
            {
                _vm.KeyboardJoystickText = text;
            }
        }

        /// <summary>
        /// Clears the cached joystick window when it closes.
        /// </summary>
        /// <param name="sender">
        /// The closing window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnJoystickClosed(object? sender, EventArgs e)
        {
            _joystickWindow = null;
            _display.Focus();
        }

        private void OnDebuggerClicked(object? sender, RoutedEventArgs e)
        {
            // Single instance keeps the gate's enable/disable balanced.
            if (_debuggerWindow != null)
            {
                _debuggerWindow.Activate();
                return;
            }

            _debuggerWindow = new DapDebuggerWindow(_host.Engine);
            _debuggerWindow.Closed += OnDebuggerClosed;
            _debuggerWindow.Show(this);
        }

        /// <summary>
        /// Clears the cached debugger window when it closes.
        /// </summary>
        /// <param name="sender">
        /// The closing window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnDebuggerClosed(object? sender, EventArgs e)
        {
            _debuggerWindow = null;
            _display.Focus();
        }

        /// <summary>
        /// Toggles the DAP debug server over TCP so an external IDE (VS Code) can attach to the same
        /// in-process session the in-app debugger uses.
        /// </summary>
        /// <remarks>
        /// Enabling attaches the shared <c>DapDebugSession</c> (same as opening a debugger panel) and
        /// starts a TCP listener; an external client and the in-app panels then share one debug view
        /// (same breakpoints, same stop state). Disabling stops the listener; the session detaches
        /// when nothing else needs it, returning the CPU loop to full speed.
        /// </remarks>
        /// <param name="sender">
        /// The menu item raising the event.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnDapTcpToggleClicked(object? sender, RoutedEventArgs e)
        {
            DebugGate gate = _host.Engine.Debug;

            if (gate.TcpPort == 0)
            {
                EnableDapTcp(null);   // starts the listener + updates the menu header
                int port = gate.TcpPort;

                // Persist so the server auto-starts on the same port next launch. Preferences ->
                // DAP is the real home for these now; this keeps a programmatic toggle in step.
                Themes.ThemeManager.Instance.DapEnabled = true;
                Themes.ThemeManager.Instance.DapPort = port;
                Themes.ThemeManager.Instance.SavePreferences();
                SetStatus("DAP server listening on TCP " + port + " — attach VS Code to localhost:" + port + ".");
            }
            else
            {
                gate.DisableTcp();
                SetDapMenuHeader(false, 0);
                Themes.ThemeManager.Instance.DapEnabled = false;
                Themes.ThemeManager.Instance.SavePreferences();
                SetStatus("DAP server stopped.");
            }
        }

        /// <summary>
        /// Boots a machine by id and closes any open virtual keyboard so it rebuilds for the new machine.
        /// </summary>
        /// <param name="machineId">
        /// The catalogue id to boot.
        /// </param>
        public void SwitchMachine(string machineId)
        {
            // Close the virtual keyboard so the next open reflects the new machine's matrix.
            _virtualKeyboardWindow?.Close();

            _poweredOffMachineId = null;
            bool ok = StartMachine(machineId, false);
            if (ok)
            {
                // Remember this machine for the Recent list (the Machine menu's shortcuts and the
                // gallery's Recent filter). LastMachineId is kept as data only: a launch never
                // boots it (Ronny's decision, 2026-11-18).
                _config.SetLastMachine(machineId);
                _config.RecordMachineUsed(machineId);
                RefreshMachineMenu();
            }

            RefreshMachineCapabilities();
            UpdatePoweredOffState();
            _display.Focus();
            if (ok) ShowHelpAtFirstStart(machineId);
        }

        /// <summary>
        /// Starts a machine the way a real one is started: it is attached powered but stopped,
        /// everything saved for it (options, cards, port bindings, disks, cartridges, its own
        /// startup script) is put in place, and only then does its CPU run its first instruction.
        /// </summary>
        /// <remarks>
        /// The one start path for the launch (<c>--machine</c>) and for every machine change. The
        /// disks used to go in after the machine had started, so a PC/AT BIOS that checks its
        /// drives at power-on reported "DRIVE NOT READY ERROR" for a disk that was mounted a
        /// moment later.
        /// </remarks>
        /// <param name="machineId">
        /// The catalogue id to start.
        /// </param>
        /// <param name="holdForDebugger">
        /// <c>true</c> to leave the machine before its first instruction for a debugger
        /// (<c>--dap</c> with <c>--machine</c>); <c>cpu.continue</c> runs it.
        /// </param>
        /// <returns>
        /// <c>true</c> when the machine attached; otherwise <c>false</c>.
        /// </returns>
        private bool StartMachine(string machineId, bool holdForDebugger)
        {
            return StartMachine(machineId, holdForDebugger, null, null);
        }

        /// <summary>
        /// Starts a machine as <see cref="StartMachine(string, bool)"/> does, and when it is the
        /// command line's machine, gives it what the command line asks of it before it runs.
        /// </summary>
        /// <param name="machineId">The catalogue id.</param>
        /// <param name="holdForDebugger">Leave it before its first instruction.</param>
        /// <param name="fromCommandLine">The start options when this is the <c>--machine</c> machine, else null.</param>
        /// <param name="startupScript">
        /// The <c>--script</c> file, or null: run after the machine's own startup script, while the
        /// machine is still paused, so media it mounts is in before the boot (as in retrocore-cli).
        /// </param>
        /// <returns><c>true</c> when the machine started.</returns>
        private bool StartMachine(string machineId, bool holdForDebugger, RetroCore.Hosting.Machines.Config.StartOptions? fromCommandLine, string? startupScript)
        {
            // Wipe the previous machine's image so a machine that draws nothing (e.g. missing ROMs)
            // doesn't leave the old screen up. BEFORE the new machine attaches: wiping after it
            // drained the new machine's first picture too - the S/370 console banner, painted once,
            // so the window stayed black until the machine printed something (2026-12-02).
            _display.ClearSurface();

            // The command says what went wrong as an error line; the last one is kept, so it can be
            // shown where a machine that did not start leaves the user: the empty screen area.
            _startRefusal = null;
            string? lastError = null;
            OutputLineEmitted listen = (line, isError) => { if (isError) lastError = line; };
            _host.Output.LineEmitted += listen;
            bool ok;
            try
            {
                ok = fromCommandLine != null ? _host.PrepareStartupMachine(fromCommandLine) : _host.PrepareMachine(machineId);
            }
            finally
            {
                _host.Output.LineEmitted -= listen;
            }

            // The old machine's extra screens go now; the new machine's are built once its saved
            // options are applied (below), because the screens option picks tabs or windows.
            ClearScreens();
            RefreshStorageLeds();
            if (ok)
            {
                // Re-apply per-machine settings (audio + joystick) for the new machine.
                ApplyMachineSettings();

                // The saved options, cards, printers, controllers, port connections, cartridge
                // and disks are already in place: the machine.create / switch / poweroff command
                // put them there through the shared start path, before the CPU ran (the same path
                // retrocore-cli uses). What is left here is the window's own part.
                ApplyDisplayScaling();
                RefreshScreens();
                UpdateKeyboardJoystickStatus();
                RefreshStorageLeds();

                SetStatus("Booted " + machineId + ".");
                // A setup image not on disk, a refused option: said after "Booted" so it stays shown.
                IReadOnlyList<string> notes = _host.StartSettings.LastNotes;
                if (notes.Count > 0)
                {
                    SetStatus(notes[notes.Count - 1]);
                }
                // After "Booted", so a warning about the saved BIOS settings is what stays shown.
                ShowMountNotes();
                WarnIfRomsMissing(machineId);

                // What the command line asks of its machine, after the saved settings so it wins.
                if (fromCommandLine != null)
                {
                    IReadOnlyList<string> commandLineNotes = _host.ApplyCommandLineToMachine(fromCommandLine);
                    for (int i = 0; i < commandLineNotes.Count; i++)
                    {
                        SetStatus(commandLineNotes[i]);
                    }
                }
                ShowStartProblems();

                // The machine's own startup.cli, after everything saved for it is back in place.
                RunMachineStartupScript();

                // --script, after the machine's own script and still before the first instruction.
                if (!string.IsNullOrEmpty(startupScript))
                {
                    bool scriptOk = _host.RunScript(startupScript);
                    RefreshScreens();
                    SetStatus(scriptOk ? "Ran startup script." : "Startup script reported errors — see console.");
                }

                // Power on: the first instruction runs now, with every drive already filled.
                if (!holdForDebugger)
                {
                    _host.RunPreparedMachine();
                }
            }
            else
            {
                _startRefusal = "Could not start " + machineId + ": " + (lastError ?? "see the console.");
                SetStatus(_startRefusal);
                UpdateNoMachineText();
            }

            // Tear down the previous machine's Econet link and join the new one if configured. Runs
            // unconditionally so a failed switch still releases the old machine's UDP socket + hook.
            ApplyEconetConfig();
            return ok;
        }

        /// <summary>
        /// The text of the screen area while no machine is attached: why the last start failed, when
        /// it did, and how to pick a machine.
        /// </summary>
        /// <returns>The text.</returns>
        private string TextWithoutMachine()
        {
            return _startRefusal == null ? NoMachineText : _startRefusal + "\n\n" + NoMachineText;
        }

        /// <summary>
        /// Shows the "no machine running" line in the screen area while no machine is attached,
        /// and hides it once one is.
        /// </summary>
        private void UpdateNoMachineText()
        {
            if (_host.Engine.CurrentMachine == null)
            {
                _vm.NoMachineText = TextWithoutMachine();
            }
            else if (IsPoweredOff)
            {
                _vm.NoMachineText = (_host.Session.CurrentEntry?.DisplayName ?? "The machine") + PoweredOffSuffix;
            }
            else
            {
                _vm.NoMachineText = string.Empty;
            }
        }

        /// <summary>
        /// Warns (status bar + console) when the attached machine is missing required ROMs.
        /// </summary>
        /// <remarks>
        /// Reads <see cref="RetroCore.Machines.Base.MachineBase.HasMissingRequiredRoms"/>
        /// — so a machine running on placeholder/zeroed ROMs (which produces a black or garbage
        /// screen) tells the user why instead of failing silently.
        /// </remarks>
        /// <param name="machineId">
        /// The machine id, for the message.
        /// </param>
        private void WarnIfRomsMissing(string machineId)
        {
            RetroCore.Machines.Base.MachineBase? machine = _host.Engine.CurrentMachine;
            if (machine == null || !machine.HasMissingRequiredRoms)
            {
                return;
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("⚠ ").Append(machineId).Append(": missing required ROM(s) — running on placeholders. Supply:");
            System.Collections.Generic.IReadOnlyList<RetroCore.Machines.Base.RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].IsCritical)
                {
                    sb.Append("\n  • ").Append(report[i].Slot).Append(" — ").Append(report[i].Description);
                }
            }

            string message = sb.ToString();
            _host.Output.WriteError(message);
            SetStatus("⚠ " + machineId + " — missing required ROMs (see console).");
        }

        /// <summary>
        /// Takes down every extra-screen tab and window of the previous machine.
        /// </summary>
        private void ClearScreens()
        {
            ClearExtraScreens();
            _vm.Docking.ClearTerminalTabs();
        }

        /// <summary>
        /// Takes down the machine's extra screens, tabs or windows.
        /// </summary>
        private void ClearExtraScreens()
        {
            _extraScreens.Clear();
            // A screen that goes away cannot hold the mouse.
            RetroCore.Hosting.Machines.Input.PointerCapture? capture = _host.PointerCapture;
            if (capture != null && !ReferenceEquals(capture.HostLock, _display)) capture.HostLock = _display;
            for (int i = 0; i < _secondaryWindows.Count; i++)
            {
                _secondaryWindows[i].Close();
            }

            _secondaryWindows.Clear();
            _vm.Docking.ClearScreenTabs();
            _vm.DisplayPanel.Title = MainScreenTitle;
        }

        /// <summary>
        /// Puts one "Terminal N (port)" tab beside the display for each serial-port terminal the
        /// host made for the current machine.
        /// </summary>
        /// <remarks>
        /// The terminals themselves are made by the shared <c>ConsoleTerminals</c> when the machine
        /// attaches, and the engine publishes each into <c>TerminalFrames</c>; this only builds the
        /// tabs. Always tabs, whatever the machine's <c>screens</c> option says: that option is
        /// about the machine's own screens, and a tab can still be dragged out into a window.
        /// </remarks>
        private void RefreshTerminalTabs()
        {
            // A graphics card without its ROM draws nothing: open on the text instead of a black screen.
            // Without the boot ROM there is no text either, and the notice on the display says so.
            MachineBase? machine = _host.Engine.CurrentMachine;
            string? missingScreenRom = machine == null || machine.HasMissingRequiredRoms ? null : machine.MissingScreenRom;
            // Taking the old tabs out puts the display in front for a moment; that is not the user's choice.
            _buildingTerminalTabs = true;
            try
            {
                _vm.Docking.SetTerminalTabs(RetroCore.Desktop.ViewModels.TerminalTabViewModel.ForHost(_host), missingScreenRom != null);
            }
            finally
            {
                _buildingTerminalTabs = false;
            }
            ShowTerminalInFront();
            _host.Terminals.SayOnce(missingScreenRom);
        }

        /// <summary>
        /// Brings the emulated terminal's tab in front, or the display when the text screen was asked for
        /// (<c>console.terminal</c>, <c>console.show</c>).
        /// </summary>
        private void ShowTerminalInFront()
        {
            System.Collections.Generic.IReadOnlyList<RetroCore.Desktop.ViewModels.TerminalTabViewModel> tabs = _vm.Docking.TerminalTabs;
            RetroCore.Desktop.ViewModels.TerminalTabViewModel? tab = tabs.Count == 0 ? null : tabs[tabs.Count - 1];
            if (tab?.TerminalEngine == null) return;

            bool inFront = _display.TerminalInFront;
            if (_host.EmulatedTerminal.InFront && !inFront) _vm.Docking.SetActiveDockable(tab);
            else if (!_host.EmulatedTerminal.InFront && inFront) _vm.Docking.SetActiveDockable(_vm.DisplayPanel);
        }

        /// <summary>
        /// Builds the terminal tabs again when they are not those of the machine now attached.
        /// </summary>
        /// <remarks>
        /// The menu and <c>--machine</c> build the tabs after a switch (<see cref="RefreshScreens"/>);
        /// a <c>machine.start</c> typed, in a script or over MCP does not pass there, and left the
        /// new machine's consoles without a tab (TK5, 2026-12-02: no console anywhere, since the
        /// System/370's Display tab is its operator panel). Tabs already right stay as the user
        /// placed them.
        /// </remarks>
        private void RefreshTerminalTabsIfStale()
        {
            System.Collections.Generic.IReadOnlyList<RetroCore.Desktop.ViewModels.TerminalTabViewModel> tabs = _vm.Docking.TerminalTabs;
            RetroCore.Hosting.EmulationEngine? terminalEngine = _host.EmulatedTerminal.Engine;
            int textTerminals = _host.Terminals.Count;
            bool same = tabs.Count == textTerminals + (terminalEngine == null ? 0 : 1);
            for (int i = 0; same && i < textTerminals; i++) same = ReferenceEquals(tabs[i].Port, _host.Terminals.Port(i));
            if (same && terminalEngine != null) same = ReferenceEquals(tabs[textTerminals].TerminalEngine, terminalEngine);
            if (!same) RefreshTerminalTabs();
        }

        /// <summary>
        /// Sends typed keys to the port of the terminal tab now in front, or back to the machine
        /// when the tab in front is not a terminal.
        /// </summary>
        /// <param name="terminal">
        /// The terminal tab in front, or <c>null</c>.
        /// </param>
        private void OnFrontTerminalChanged(RetroCore.Desktop.ViewModels.TerminalTabViewModel? terminal)
        {
            RetroCore.Hosting.EmulationEngine? terminalEngine = terminal?.TerminalEngine;
            _host.Engine.SetInputConsole(terminalEngine == null ? terminal?.Port : null);
            _display.SetTerminalInFront(terminalEngine);
            if (!_buildingTerminalTabs) _host.EmulatedTerminal.InFront = terminalEngine != null;
        }

        /// <summary>
        /// Shows the extra screens of the current machine, as tabs or as windows depending on the
        /// machine's <c>screens</c> option, after taking down the previous machine's.
        /// </summary>
        /// <remarks>
        /// <para>A single-screen machine just clears. A machine with more than one screen
        /// (<see cref="RetroCore.Machines.Base.IMultiDisplayMachine"/>, such as the
        /// C128) gets its extra screens either as tabs beside the main display
        /// (<c>tabs</c>, the default; a tab can be dragged out into a window and back) or in a
        /// <see cref="SecondaryDisplayWindow"/> each (<c>windows</c>). The main display stays where
        /// it is in both layouts. The mouse works on every screen (<see cref="UseMouseOn"/>).</para>
        /// <para>Must run AFTER the saved machine options are applied, because that is what sets the
        /// layout. A change to the option in Configure reboots the machine through
        /// <see cref="SwitchMachine"/>, so the screens are rebuilt in the new layout at once.</para>
        /// </remarks>
        private void RefreshScreens()
        {
            ClearScreens();

            // Every path that changes a machine's options ends here, so toolbar-panel is read here.
            ShowOperatorPanelStrip();

            // Serial-port terminals go in for every machine with console ports, single-screen or not.
            RefreshTerminalTabs();

            ShowExtraScreens();

            // Keyboard focus belongs to the primary surface, not the secondary windows.
            _display.Focus();
        }

        /// <summary>
        /// Shows the extra screens again when they are not those of the machine now attached, or not
        /// in the layout its <c>screens</c> option asks for.
        /// </summary>
        /// <remarks>
        /// A machine started with a typed command, in a script or over MCP does not pass
        /// <see cref="RefreshScreens"/>: the C128 then had only its 40-column screen. Screens already
        /// right stay where the user put them, and the keyboard stays where it is.
        /// </remarks>
        private void RefreshExtraScreensIfStale()
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            int count = machine == null ? 0 : _host.Engine.SecondaryDisplayCount;
            bool same = count == _extraScreens.Count && (count == 0 || _extraScreensAreTabs == WantsScreenTabs(machine!));
            for (int i = 0; same && i < count; i++) same = ReferenceEquals(_extraScreens[i], _host.Engine.SecondaryFrames(i));
            if (same) return;
            ClearExtraScreens();
            ShowExtraScreens();
        }

        private static bool WantsScreenTabs(MachineBase machine)
        {
            return string.Equals(machine.ScreenLayoutName,
                RetroCore.Machines.Base.ScreenLayoutOption.Tabs, StringComparison.OrdinalIgnoreCase);
        }

        // Puts up a tab or a window for each extra screen of the machine; the old ones are gone already.
        private void ShowExtraScreens()
        {
            MachineBase? machine = _host.Engine.CurrentMachine;
            int count = _host.Engine.SecondaryDisplayCount;
            if (machine == null || count == 0)
            {
                return;
            }

            bool tabs = WantsScreenTabs(machine);
            _extraScreensAreTabs = tabs;
            string machineName = _host.Session.CurrentEntry?.DisplayName ?? "Machine";

            System.Collections.Generic.List<RetroCore.Desktop.ViewModels.ScreenTabViewModel> tabList =
                new System.Collections.Generic.List<RetroCore.Desktop.ViewModels.ScreenTabViewModel>(count);
            for (int i = 0; i < count; i++)
            {
                RetroCore.Hosting.FrameBufferExchange? frames = _host.Engine.SecondaryFrames(i);
                RetroCore.Abstractions.Chips.IDisplayChip? chip = _host.Engine.SecondaryDisplay(i);
                if (frames == null || chip == null)
                {
                    continue;
                }
                _extraScreens.Add(frames);

                RetroCore.Abstractions.Chips.DisplayCapabilities caps = chip.Capabilities;
                string screenName = ScreenName(machine, chip, i + 2);

                if (tabs)
                {
                    RetroCore.Desktop.ViewModels.ScreenTabViewModel tab = new RetroCore.Desktop.ViewModels.ScreenTabViewModel(
                        "Screen" + (i + 2), screenName, frames);
                    UseMouseOn(tab.Surface);
                    tabList.Add(tab);
                }
                else
                {
                    SecondaryDisplayWindow window = new SecondaryDisplayWindow(
                        machineName + " — " + screenName, frames, caps.Width, caps.Height);
                    UseMouseOn(window.Surface);
                    _secondaryWindows.Add(window);
                    window.Show(this);
                }
            }

            if (tabs)
            {
                // With tabs side by side, "Display" no longer says which screen the main tab is.
                RetroCore.Machines.Base.IGraphicsMachine? graphics =
                    machine as RetroCore.Machines.Base.IGraphicsMachine;
                if (graphics != null)
                {
                    _vm.DisplayPanel.Title = ScreenName(machine, graphics.Display, 1);
                }
                _vm.Docking.SetScreenTabs(tabList);
            }

            // The new surfaces take the same scaling and smoothing as the main display.
            ApplyDisplayScaling();
        }

        /// <summary>
        /// The name a screen is shown under: the machine's own name for it, else the display chip's,
        /// else its number.
        /// </summary>
        /// <param name="machine">
        /// The machine the screen belongs to.
        /// </param>
        /// <param name="chip">
        /// The chip that draws the screen.
        /// </param>
        /// <param name="number">
        /// The screen's number, counting the main display as 1.
        /// </param>
        /// <returns>
        /// The tab or window title for the screen.
        /// </returns>
        private static string ScreenName(MachineBase machine, RetroCore.Abstractions.Chips.IDisplayChip chip, int number)
        {
            if (machine is RetroCore.Machines.Base.IMultiDisplayMachine multi)
            {
                for (int i = 0; i < multi.Displays.Count; i++)
                {
                    if (!ReferenceEquals(multi.Displays[i], chip)) continue;
                    string? name = multi.ScreenName(i);
                    if (name != null) return name;
                }
            }
            string? chipName = chip.Capabilities.DisplayName;
            return string.IsNullOrWhiteSpace(chipName) ? "Screen " + number : chipName;
        }

        /// <summary>
        /// Clears the cached virtual keyboard window when it closes.
        /// </summary>
        /// <param name="sender">
        /// The closing window.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnVirtualKeyboardClosed(object? sender, EventArgs e)
        {
            _virtualKeyboardWindow = null;
            _indicatorIds = System.Array.Empty<string>();
        }

        /// <summary>
        /// Polls each indicator lamp's live state from the machine and pushes it to the open
        /// virtual keyboard so caps-lock / shift-lock / cassette lamps light from hardware state.
        /// </summary>
        private void UpdateIndicatorLamps()
        {
            VirtualKeyboardWindow? window = _virtualKeyboardWindow;
            if (window == null || _indicatorIds.Length == 0)
            {
                return;
            }

            for (int i = 0; i < _indicatorIds.Length; i++)
            {
                string id = _indicatorIds[i];
                if (_host.TryGetIndicatorState(id, out bool on))
                {
                    window.SetIndicatorState(id, on);
                }
            }
        }

        /// <summary>
        /// Closes the window in response to File / Exit.
        /// </summary>
        /// <param name="sender">
        /// The menu item raising the event.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnExitClicked(object? sender, RoutedEventArgs e)
        {
            // A close the user asked for: "save changes?" is asked (OnClosing).
            _exitRequested = true;
            Close();
        }

        /// <summary>
        /// Prompts for a CLI script file and runs it through the shared dispatcher.
        /// </summary>
        /// <param name="sender">
        /// The menu item raising the event.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private async void OnRunScriptClicked(object? sender, RoutedEventArgs e)
        {
            System.Collections.Generic.IReadOnlyList<Avalonia.Platform.Storage.IStorageFile> picked =
                await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = "Run CLI script",
                    AllowMultiple = false,
                    FileTypeFilter = new System.Collections.Generic.List<Avalonia.Platform.Storage.FilePickerFileType>
                    {
                        new Avalonia.Platform.Storage.FilePickerFileType("CLI scripts") { Patterns = new[] { "*.cli", "*.ini", "*.txt" } },
                        new Avalonia.Platform.Storage.FilePickerFileType("All files") { Patterns = new[] { "*" } },
                    },
                });

            if (picked.Count == 0)
            {
                return;
            }

            string? path = picked[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            bool ok = _host.RunScript(path);
            RefreshScreens();
            SetStatus(ok ? "Ran script." : "Script reported errors — see console.");
            _display.Focus();
        }
    }
}
