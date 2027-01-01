//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Dock.Model.Controls;
using Dock.Model.Core;

using RetroCore.Desktop.Docking;
using RetroCore.Desktop.Hosting;

namespace RetroCore.Desktop.ViewModels
{
    /// <summary>
    /// View model for the shell window: owns the dock layout + panel view models, exposes the
    /// data-bound chrome state (status / metrics / paste / DAP header), and surfaces the menu and
    /// toolbar as <c>[RelayCommand]</c>s.
    /// </summary>
    /// <remarks>
    /// <para><b>Gating pattern (set up here on purpose).</b></para>
    /// Command enablement is modelled with <c>[RelayCommand(CanExecute = ...)]</c> bound to observable
    /// flags (here <see cref="IsMachineAttached"/>); menu / toolbar items bind <c>IsEnabled</c> /
    /// <c>IsVisible</c> to view-model properties. This is exactly the shape the later DAP capability
    /// gating will reuse — flags like <c>SupportsStepBack</c> / <c>SupportsDataBreakpoints</c> become
    /// new observable properties and new <c>CanExecute</c> predicates, nothing structural changes.
    ///
    /// <para><b>Chrome bridge.</b></para>
    /// The commands call through <see cref="IShellInteraction"/> for operations that still need the
    /// <c>MainWindow</c> (dialogs, not-yet-converted tool windows). The shell view model holds shell
    /// state; the window implements the interaction methods by reusing its existing logic.
    /// </remarks>
    public partial class MainWindowViewModel : ViewModelBase
    {
        /// <summary>The shell view (window) that performs window-owned operations for the commands.</summary>
        private readonly IShellInteraction _shell;

        /// <summary>The host, whose engine the speed menu sets.</summary>
        private readonly RetroCoreHost _host;

        /// <summary>The dock factory that owns the layout and the show / hide-console operation.</summary>
        private readonly DockFactory _factory;

        /// <summary>Left status-bar message.</summary>
        [ObservableProperty]
        private string _statusText = "Ready";

        /// <summary>The MCP server's port, or that it is off, in the bottom row.</summary>
        [ObservableProperty]
        private string _mcpText = string.Empty;

        /// <summary>Whether the MCP server runs (the light beside its text).</summary>
        [ObservableProperty]
        private bool _isMcpOn;

        /// <summary>Effective CPU speed | measured FPS readout, in the status bar.</summary>
        [ObservableProperty]
        private string _metricsText = string.Empty;

        /// <summary>
        /// The attached machine's name, shown as plain text at the right end of the panel tab row
        /// above the screen; empty when no machine is attached.
        /// </summary>
        [ObservableProperty]
        private string _machineNameText = string.Empty;

        /// <summary>
        /// The line shown in the middle of the screen area while no machine is running (the app
        /// starts nothing at launch); empty while a machine is attached.
        /// </summary>
        [ObservableProperty]
        private string _noMachineText = string.Empty;

        /// <summary>
        /// Whether the selected machine is powered off: Power On shows in place of Power Off.
        /// </summary>
        [ObservableProperty]
        private bool _isPoweredOff;

        /// <summary>
        /// Whether the machine runs as fast as the host can rather than at its rated clock.
        /// </summary>
        [ObservableProperty]
        private bool _isFullSpeed;

        /// <summary>
        /// The speed that is set, in percent of the rated clock. It counts while <see cref="IsFullSpeed"/> is false.
        /// </summary>
        [ObservableProperty]
        private int _speedPercent = RetroCore.Machines.Base.MachineBase.DefaultSpeedPercent;

        /// <summary>
        /// The speed that is set, in words, on the speed button of the bottom row.
        /// </summary>
        [ObservableProperty]
        private string _speedText = string.Empty;

        /// <summary>
        /// Whether the drawn keyboard shows each key's name and PC keys on hover - the tick on
        /// Keyboard > Show key names on hover. Ticking it saves the choice.
        /// </summary>
        [ObservableProperty]
        private bool _isKeyNamesOnHover = Themes.ThemeManager.Instance.KeyNamesOnHover;

        /// <summary>Paste-progress message (shown only while a paste is in flight).</summary>
        [ObservableProperty]
        private string _pasteText = string.Empty;

        /// <summary>Whether the paste-progress indicator is visible.</summary>
        [ObservableProperty]
        private bool _isPasteVisible;

        /// <summary>The DAP-server menu-item header (reflects listener state).</summary>
        [ObservableProperty]
        private string _dapMenuHeader = "Enable DAP _Server (TCP)";

        /// <summary>
        /// Whether a machine is attached — gates the machine-specific commands. The template for the
        /// later DAP capability flags.
        /// </summary>
        [ObservableProperty]
        private bool _isMachineAttached;

        /// <summary>
        /// Whether the attached machine exposes storage slots (floppy / HDD / tape) — gates the
        /// Storage window. False for a machine with no drives even though every machine implements
        /// the storage interface.
        /// </summary>
        [ObservableProperty]
        private bool _hasStorage;

        /// <summary>
        /// Whether the attached machine is stopped or paused, so Continue means something. Shows
        /// the Continue button and menu item only then; while the machine runs they are hidden.
        /// </summary>
        [ObservableProperty]
        private bool _isMachineStopped;

        /// <summary>Whether the attached machine is a cartridge machine — gates the Cartridge window.</summary>
        [ObservableProperty]
        private bool _hasCartridge;

        /// <summary>Whether the attached machine defines a virtual keyboard — gates the on-screen keyboard.</summary>
        [ObservableProperty]
        private bool _hasVirtualKeyboard;

        /// <summary>
        /// Whether the attached machine has a joystick, paddle or other controller port — shows
        /// the keyboard joystick toolbar button.
        /// </summary>
        [ObservableProperty]
        private bool _hasControllerPorts;

        /// <summary>
        /// The status bar text of the keyboard joystick: what it is while on, empty while off.
        /// </summary>
        [ObservableProperty]
        private string _keyboardJoystickText = string.Empty;

        /// <summary>
        /// Backs <c>MouseText</c>: how to give the machine the mouse, while it has one and the mouse
        /// is free; else empty.
        /// </summary>
        [ObservableProperty]
        private string _mouseText = string.Empty;

        /// <summary>Whether the attached machine produces audio — gates the Audio (mixer) window.</summary>
        [ObservableProperty]
        private bool _hasAudio;

        /// <summary>
        /// Whether the attached machine exposes external ROM slots — gates the ROM-config window.
        /// False for a machine whose ROMs are embedded (nothing to configure).
        /// </summary>
        [ObservableProperty]
        private bool _hasRoms;

        /// <summary>
        /// Whether the attached machine declares at least one <c>[MachineOption]</c> — gates the
        /// generic per-machine Config window. False for a machine with no declared knobs.
        /// </summary>
        [ObservableProperty]
        private bool _hasConfigurableOptions;

        /// <summary>
        /// Gets or sets a value indicating whether the attached machine has an Econet interface
        /// (gates the Econet menu item).
        /// </summary>
        [ObservableProperty]
        private bool _hasEconet;

        /// <summary>Whether the attached machine exposes an IEC serial bus — gates the IEC Devices window.</summary>
        [ObservableProperty]
        private bool _hasIecBus;

        /// <summary>Whether the attached machine is a System/370, whose printers can have TCP ports - gates the Printer ports window.</summary>
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(OpenPrinterPortsCommand))]
        private bool _hasPrinterPorts;

        /// <summary>Whether the attached machine has any console ports — gates the Serial Ports window.</summary>
        [ObservableProperty]
        private bool _hasSerialPorts;

        /// <summary>Whether the attached machine can expose captured printer output — gates the Printer window.</summary>
        [ObservableProperty]
        private bool _hasPrinter;

        /// <summary>
        /// Whether the attached machine has an inspectable memory-management unit (on the CPU or a
        /// bus chip) — gates the MMU Inspector window. The legacy MMU items were always visible and
        /// silently did nothing on the wrong machine; this flag hides them instead.
        /// </summary>
        [ObservableProperty]
        private bool _hasMmu;

        /// <summary>Whether the attached machine has a drawn operator panel: offers View, Operator Panel.</summary>
        [ObservableProperty]
        private bool _hasDrawnPanel;

        /// <summary>
        /// Creates the shell view model: builds the panel view models, the dock factory, and the layout.
        /// </summary>
        /// <param name="host">
        /// The composition root owning the emulation engine.
        /// </param>
        /// <param name="shell">
        /// The window implementing the window-owned interaction operations.
        /// </param>
        public MainWindowViewModel(RetroCoreHost host, IShellInteraction shell)
        {
            _shell = shell;
            _host = host;

            DisplayPanel = new DisplayPanelViewModel(host);
            ConsolePanel = new ConsolePanelViewModel();

            _factory = new DockFactory(DisplayPanel, ConsolePanel);
            IRootDock layout = _factory.CreateLayout();
            _factory.InitLayout(layout);
            Layout = layout;
        }

        /// <summary>Gets the display panel view model (owns the display control + engine wiring).</summary>
        public DisplayPanelViewModel DisplayPanel { get; }

        /// <summary>Gets the console panel view model (owns the console control).</summary>
        public ConsolePanelViewModel ConsolePanel { get; }

        /// <summary>Gets the dock layout bound to the shell's <c>DockControl</c>.</summary>
        public IRootDock? Layout { get; }

        /// <summary>
        /// Gets the dock factory, for the shell to put screen tabs into the layout.
        /// </summary>
        public DockFactory Docking
        {
            get { return _factory; }
        }

        /// <summary>
        /// Gets whether the running machine sets its own speed: it has no rated clock and always runs as fast
        /// as the host can.
        /// </summary>
        public bool MachineDecidesSpeed => _host.Engine.CurrentMachine?.RunsAtHostSpeed == true;

        /// <summary>
        /// Copies the engine's run speed into the speed button and the speed menus without saving it - for a
        /// change made elsewhere (the <c>--full-speed</c> flag, the <c>machine.speed</c> command).
        /// Called on the status timer.
        /// </summary>
        public void SyncSpeedFromEngine()
        {
            IsFullSpeed = _host.Engine.FullSpeed;
            SpeedPercent = _host.Engine.SpeedPercent;
            SpeedText = IsFullSpeed || MachineDecidesSpeed
                ? "Full speed"
                : "Speed " + SpeedPercent.ToString(System.Globalization.CultureInfo.InvariantCulture) + " %";
        }

        /// <summary>
        /// Shows or hides the console dock.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the console is now visible.
        /// </returns>
        public bool ToggleConsoleDock()
        {
            return _factory.ToggleConsole();
        }

        /// <summary>Whether the console dock panel is currently shown.</summary>
        /// <value><see langword="true"/> while the console panel is visible.</value>
        /// <remarks>
        /// Backs the <c>host.overlay.*</c> commands: this panel is where typing edits the CLI
        /// instead of reaching the machine, which is the role the SDL3 host's drop-down overlay
        /// plays there.
        /// </remarks>
        public bool IsConsoleDockVisible => _factory.IsConsoleVisible;

        /// <summary>Show or hide the console dock panel.</summary>
        /// <param name="visible">Desired visibility.</param>
        public void SetConsoleDockVisible(bool visible)
        {
            if (_factory.IsConsoleVisible == visible) return;
            _factory.ToggleConsole();
        }

        /// <summary>
        /// Re-evaluates <c>CanExecute</c> for the machine-gated commands when the attach state flips.
        /// </summary>
        /// <param name="value">
        /// The new attach state.
        /// </param>
        partial void OnIsMachineAttachedChanged(bool value)
        {
            ContinueCommand.NotifyCanExecuteChanged();
            SoftResetCommand.NotifyCanExecuteChanged();
            HardResetCommand.NotifyCanExecuteChanged();
            PowerOffCommand.NotifyCanExecuteChanged();
            PowerOnCommand.NotifyCanExecuteChanged();
            PasteCommand.NotifyCanExecuteChanged();
            OpenStorageCommand.NotifyCanExecuteChanged();
            OpenCartridgeCommand.NotifyCanExecuteChanged();
            OpenRomsCommand.NotifyCanExecuteChanged();
            OpenMachineConfigCommand.NotifyCanExecuteChanged();
            ToggleVirtualKeyboardCommand.NotifyCanExecuteChanged();
            OpenAudioCommand.NotifyCanExecuteChanged();
            OpenDebuggerCommand.NotifyCanExecuteChanged();
            OpenChipInspectorCommand.NotifyCanExecuteChanged();
            OpenMemoryMapCommand.NotifyCanExecuteChanged();
            OpenBusActivityCommand.NotifyCanExecuteChanged();
            OpenMmuInspectorCommand.NotifyCanExecuteChanged();
            OpenEconetCommand.NotifyCanExecuteChanged();
            OpenIecDevicesCommand.NotifyCanExecuteChanged();
            OpenIecBusCommand.NotifyCanExecuteChanged();
            OpenSerialPortsCommand.NotifyCanExecuteChanged();
            OpenSerialTraceCommand.NotifyCanExecuteChanged();
            OpenPrinterCommand.NotifyCanExecuteChanged();
            EditStartupScriptCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Re-evaluates the Econet command when its capability flag flips.</summary>
        /// <param name="value">The new Econet-capability state.</param>
        partial void OnHasEconetChanged(bool value)
        {
            OpenEconetCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Re-evaluates the Storage command when its capability flag flips.</summary>
        /// <param name="value">The new storage-capability state.</param>
        partial void OnHasStorageChanged(bool value)
        {
            OpenStorageCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Re-evaluates the Cartridge command when its capability flag flips.</summary>
        /// <param name="value">The new cartridge-capability state.</param>
        partial void OnHasCartridgeChanged(bool value)
        {
            OpenCartridgeCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Re-evaluates the virtual-keyboard command when its capability flag flips.</summary>
        /// <param name="value">The new virtual-keyboard-capability state.</param>
        partial void OnHasVirtualKeyboardChanged(bool value)
        {
            ToggleVirtualKeyboardCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Re-evaluates the Audio command when its capability flag flips.</summary>
        /// <param name="value">The new audio-capability state.</param>
        partial void OnHasAudioChanged(bool value)
        {
            OpenAudioCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Re-evaluates the MMU Inspector command when its capability flag flips.</summary>
        /// <param name="value">The new MMU-capability state.</param>
        partial void OnHasMmuChanged(bool value)
        {
            OpenMmuInspectorCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Re-evaluates the ROMs command when its capability flag flips.</summary>
        /// <param name="value">The new ROM-slot-capability state.</param>
        partial void OnHasRomsChanged(bool value)
        {
            OpenRomsCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Re-evaluates the Config command when its capability flag flips.</summary>
        /// <param name="value">The new configurable-options-capability state.</param>
        partial void OnHasConfigurableOptionsChanged(bool value)
        {
            OpenMachineConfigCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Predicate for commands that require an attached machine.</summary>
        /// <returns><c>true</c> when a machine is attached.</returns>
        private bool CanUseMachine()
        {
            return IsMachineAttached;
        }

        /// <summary>Predicate for the Storage window: a machine with storage slots.</summary>
        /// <returns><c>true</c> when a machine is attached and exposes storage slots.</returns>
        private bool CanUseStorage()
        {
            return IsMachineAttached && HasStorage;
        }

        /// <summary>Predicate for the Cartridge window: a cartridge machine.</summary>
        /// <returns><c>true</c> when a machine is attached and supports cartridges.</returns>
        private bool CanUseCartridge()
        {
            return IsMachineAttached && HasCartridge;
        }

        /// <summary>Predicate for the virtual keyboard: a machine that defines one.</summary>
        /// <returns><c>true</c> when a machine is attached and defines a virtual keyboard.</returns>
        private bool CanUseVirtualKeyboard()
        {
            return IsMachineAttached && HasVirtualKeyboard;
        }

        /// <summary>Predicate for the Audio window: an audio-producing machine.</summary>
        /// <returns><c>true</c> when a machine is attached and produces audio.</returns>
        private bool CanUseAudio()
        {
            return IsMachineAttached && HasAudio;
        }

        /// <summary>Predicate for the MMU Inspector: a machine with an inspectable MMU.</summary>
        /// <returns><c>true</c> when a machine is attached and has an MMU.</returns>
        private bool CanUseMmu()
        {
            return IsMachineAttached && HasMmu;
        }

        /// <summary>Predicate for the ROM-config window: a machine with external ROM slots.</summary>
        /// <returns><c>true</c> when a machine is attached and exposes ROM slots.</returns>
        private bool CanUseRoms()
        {
            return IsMachineAttached && HasRoms;
        }

        /// <summary>Predicate for the Config window: a machine that declares <c>[MachineOption]</c> knobs.</summary>
        /// <returns><c>true</c> when a machine is attached and declares at least one option.</returns>
        private bool CanUseMachineConfig()
        {
            return IsMachineAttached && HasConfigurableOptions;
        }

        /// <summary>Predicate for the Econet window: a machine with an Econet interface.</summary>
        /// <returns><c>true</c> when a machine is attached and has Econet.</returns>
        private bool CanUseEconet()
        {
            return IsMachineAttached && HasEconet;
        }

        /// <summary>Predicate for the IEC Devices window: a machine with an IEC serial bus.</summary>
        /// <returns><c>true</c> when a machine is attached and exposes an IEC bus.</returns>
        private bool CanUseIecDevices()
        {
            return IsMachineAttached && HasIecBus;
        }

        /// <summary>Predicate for the Printer window: a machine that can expose printer output.</summary>
        /// <returns><c>true</c> when a machine is attached and is printer-capable.</returns>
        private bool CanUsePrinter()
        {
            return IsMachineAttached && HasPrinter;
        }

        /// <summary>Re-evaluates the IEC Devices command when its capability flag flips.</summary>
        /// <param name="value">The new IEC-bus-capability state.</param>
        partial void OnHasIecBusChanged(bool value)
        {
            OpenIecDevicesCommand.NotifyCanExecuteChanged();
            OpenIecBusCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Re-evaluates the Serial Ports command when its capability flag flips.</summary>
        /// <param name="value">The new console-port-capability state.</param>
        partial void OnHasSerialPortsChanged(bool value)
        {
            OpenSerialPortsCommand.NotifyCanExecuteChanged();
            OpenSerialTraceCommand.NotifyCanExecuteChanged();
        }

        /// <summary>Predicate for the Serial Ports window: a machine that has console ports.</summary>
        /// <returns><c>true</c> when a machine is attached and declares at least one port.</returns>
        private bool CanUseSerialPorts()
        {
            return IsMachineAttached && HasSerialPorts;
        }

        /// <summary>Re-evaluates the Printer command when its capability flag flips.</summary>
        /// <param name="value">The new printer-capability state.</param>
        partial void OnHasPrinterChanged(bool value)
        {
            OpenPrinterCommand.NotifyCanExecuteChanged();
        }

        // ── File ──────────────────────────────────────────────────────────────────────

        /// <summary>Runs a CLI script chosen from a file picker.</summary>
        [RelayCommand]
        private void RunScript()
        {
            _shell.RunScript();
        }

        /// <summary>
        /// Opens the editor for the attached machine's startup script.
        /// </summary>
        [RelayCommand(CanExecute = nameof(IsMachineAttached))]
        private void EditStartupScript()
        {
            _shell.EditStartupScript();
        }

        /// <summary>Gets the version shown at the right end of the bottom row.</summary>
        public string VersionText { get; } = "v" + AboutFacts.ResolveVersion();

        /// <summary>Opens the Settings tab, at a section when one is named.</summary>
        /// <param name="section">The section's name, or null.</param>
        [RelayCommand]
        private void OpenSettings(string? section)
        {
            _shell.OpenSettingsTab(section ?? string.Empty);
        }

        /// <summary>Sets the side panel (View, Side Panel).</summary>
        /// <param name="state">"open", "narrow" or "hidden".</param>
        [RelayCommand]
        private void SetSidePanel(string state)
        {
            _shell.SetSidePanelState(state);
        }

        /// <summary>Closes the application.</summary>
        [RelayCommand]
        private void Exit()
        {
            _shell.ExitApplication();
        }

        // ── Edit ──────────────────────────────────────────────────────────────────────

        /// <summary>Pastes the OS clipboard into the attached machine.</summary>
        [RelayCommand(CanExecute = nameof(CanUseMachine))]
        private void Paste()
        {
            _shell.PasteFromClipboard();
        }

        /// <summary>Cancels an in-progress paste.</summary>
        [RelayCommand]
        private void CancelPaste()
        {
            _shell.CancelPaste();
        }

        // ── Machine ───────────────────────────────────────────────────────────────────

        /// <summary>Opens the visual machine gallery.</summary>
        [RelayCommand]
        private void OpenGallery()
        {
            _shell.OpenGallery();
        }

        /// <summary>Opens the storage / disk window.</summary>
        [RelayCommand(CanExecute = nameof(CanUseStorage))]
        private void OpenStorage()
        {
            _shell.OpenStorage();
        }

        /// <summary>Opens the cartridge window.</summary>
        [RelayCommand(CanExecute = nameof(CanUseCartridge))]
        private void OpenCartridge()
        {
            _shell.OpenCartridge();
        }

        /// <summary>Opens the ROM-slot configuration window.</summary>
        [RelayCommand(CanExecute = nameof(CanUseRoms))]
        private void OpenRoms()
        {
            _shell.OpenRoms();
        }

        /// <summary>Opens the generic per-machine configuration window.</summary>
        [RelayCommand(CanExecute = nameof(CanUseMachineConfig))]
        private void OpenMachineConfig()
        {
            _shell.OpenMachineConfig();
        }

        /// <summary>Opens the Econet networking configuration window.</summary>
        [RelayCommand(CanExecute = nameof(CanUseEconet))]
        private void OpenEconet()
        {
            _shell.OpenEconet();
        }

        /// <summary>Opens the System/370 Printer ports window.</summary>
        [RelayCommand(CanExecute = nameof(HasPrinterPorts))]
        private void OpenPrinterPorts()
        {
            _shell.OpenPrinterPorts();
        }

        /// <summary>Opens the IEC device-slots window.</summary>
        [RelayCommand(CanExecute = nameof(CanUseIecDevices))]
        private void OpenIecDevices()
        {
            _shell.OpenIecDevices();
        }

        /// <summary>Opens the bus activity window with the page of the IEC bus (transfers, lines and bytes) in front.</summary>
        [RelayCommand(CanExecute = nameof(CanUseIecDevices))]
        private void OpenIecBus()
        {
            _shell.OpenIecBus();
        }

        /// <summary>Opens the serial and network ports window.</summary>
        [RelayCommand(CanExecute = nameof(CanUseSerialPorts))]
        private void OpenSerialPorts()
        {
            _shell.OpenSerialPorts();
        }

        /// <summary>
        /// Opens the live byte trace of the console ports; gated like the Serial Ports window.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanUseSerialPorts))]
        private void OpenSerialTrace()
        {
            _shell.OpenSerialTrace();
        }

        /// <summary>Opens the printer window.</summary>
        [RelayCommand(CanExecute = nameof(CanUsePrinter))]
        private void OpenPrinter()
        {
            _shell.OpenPrinter();
        }

        /// <summary>Saves the choice whether the drawn keyboard names its keys on hover.</summary>
        /// <param name="value">The new state of the tick.</param>
        partial void OnIsKeyNamesOnHoverChanged(bool value)
        {
            Themes.ThemeManager.Instance.KeyNamesOnHover = value;
            Themes.ThemeManager.Instance.SavePreferences();
        }

        /// <summary>
        /// Carries on running the attached machine from where it stopped, taking any stop notice down.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanUseMachine))]
        private void Continue()
        {
            _shell.Continue();
        }

        /// <summary>Soft-resets (reboots) the attached machine.</summary>
        [RelayCommand(CanExecute = nameof(CanUseMachine))]
        private void SoftReset()
        {
            _shell.SoftReset();
        }

        /// <summary>Hard-resets (power-cycles) the attached machine.</summary>
        [RelayCommand(CanExecute = nameof(CanUseMachine))]
        private void HardReset()
        {
            _shell.HardReset();
        }

        /// <summary>Powers the machine off; it stays selected and Power On starts it again.</summary>
        [RelayCommand(CanExecute = nameof(CanUseMachine))]
        private void PowerOff()
        {
            _shell.PowerOff();
        }

        /// <summary>Powers on the machine that was powered off.</summary>
        [RelayCommand(CanExecute = nameof(CanUseMachine))]
        private void PowerOn()
        {
            _shell.PowerOn();
        }

        // ── View ──────────────────────────────────────────────────────────────────────

        /// <summary>Opens or focuses the on-screen virtual keyboard.</summary>
        [RelayCommand(CanExecute = nameof(CanUseVirtualKeyboard))]
        private void ToggleVirtualKeyboard()
        {
            _shell.ToggleVirtualKeyboard();
        }

        /// <summary>Puts the window into full screen, or takes it out again.</summary>
        [RelayCommand]
        private void ToggleFullScreen()
        {
            _shell.ToggleFullScreen();
        }

        /// <summary>Opens the joystick window.</summary>
        [RelayCommand]
        private void OpenJoysticks()
        {
            _shell.OpenJoysticks();
        }

        /// <summary>Turns the machine's keyboard joystick on or off.</summary>
        [RelayCommand]
        private void ToggleKeyboardJoystick()
        {
            _shell.ToggleKeyboardJoystick();
        }

        /// <summary>Opens the audio (mixer) window.</summary>
        [RelayCommand(CanExecute = nameof(CanUseAudio))]
        private void OpenAudio()
        {
            _shell.OpenAudio();
        }

        /// <summary>Shows or hides the embedded console dockable.</summary>
        [RelayCommand]
        private void ToggleConsole()
        {
            _shell.ToggleConsole();
        }

        /// <summary>Opens the gated in-process debugger window.</summary>
        [RelayCommand(CanExecute = nameof(CanUseMachine))]
        private void OpenDebugger()
        {
            _shell.OpenDebugger();
        }

        /// <summary>Toggles the DAP TCP server.</summary>
        [RelayCommand]
        private void ToggleDapServer()
        {
            _shell.ToggleDapServer();
        }

        /// <summary>Opens the log-message window. Always available — it is how a user finds out
        /// WHY something failed, so it must not depend on a machine having attached.</summary>
        [RelayCommand]
        private void OpenLog()
        {
            _shell.OpenLog();
        }

        /// <summary>
        /// Opens the machine speed window. Always available: the setting also applies to the next
        /// machine started.
        /// </summary>
        [RelayCommand]
        private void OpenSpeed()
        {
            _shell.OpenSpeed();
        }

        /// <summary>
        /// Sets how fast the machine runs and saves the choice.
        /// </summary>
        /// <param name="speed">
        /// A percentage of the rated clock, or the word <c>full</c>.
        /// </param>
        [RelayCommand]
        private void SetSpeed(string speed)
        {
            bool full = speed == SpeedMenu.Full;
            Themes.ThemeManager prefs = Themes.ThemeManager.Instance;
            if (!full)
            {
                _host.Engine.SpeedPercent = int.Parse(speed, System.Globalization.CultureInfo.InvariantCulture);
                prefs.SpeedPercent = _host.Engine.SpeedPercent;
            }

            _host.Engine.FullSpeed = full;
            prefs.FullSpeed = full;
            if (!RetroCoreHost.SuppressBackgroundServices) prefs.SavePreferences();
            SyncSpeedFromEngine();
        }

        /// <summary>Opens the chip inspector. Needs a machine: the chips are read off its bus.</summary>
        [RelayCommand(CanExecute = nameof(CanUseMachine))]
        private void OpenChipInspector()
        {
            _shell.OpenChipInspector();
        }

        /// <summary>Opens the memory map. Needs a machine: the map is read off its bus.</summary>
        [RelayCommand(CanExecute = nameof(CanUseMachine))]
        private void OpenMemoryMap()
        {
            _shell.OpenMemoryMap();
        }

        /// <summary>Opens the bus activity window. Needs a machine: its registered buses are what is watched.</summary>
        [RelayCommand(CanExecute = nameof(CanUseMachine))]
        private void OpenBusActivity()
        {
            _shell.OpenBusActivity();
        }

        /// <summary>Brings the drawn operator panel to the front. The menu item shows only for a machine with one.</summary>
        [RelayCommand]
        private void OpenOperatorPanel()
        {
            _shell.OpenOperatorPanelWindow();
        }

        /// <summary>Opens the MMU inspector. Offered only for a machine with an inspectable MMU.</summary>
        [RelayCommand(CanExecute = nameof(CanUseMmu))]
        private void OpenMmuInspector()
        {
            _shell.OpenMmuInspector();
        }

        // ── File: export and import a setup, and whole-machine backups ─────────────────

        /// <summary>File, Export setup: one setup of the chosen machine as one file (house UI guide section 17).</summary>
        [RelayCommand]
        private void ExportSetup()
        {
            _shell.ExportSetup();
        }

        /// <summary>File, Import setup: one setup file as a new setup of its machine type (house UI guide section 17).</summary>
        [RelayCommand]
        private void ImportSetup()
        {
            _shell.ImportSetup();
        }

        /// <summary>File, Export machine (backup): the chosen machine's whole folder as one file (house UI guide section 17).</summary>
        [RelayCommand]
        private void ExportMachine()
        {
            _shell.ExportMachine();
        }

        /// <summary>File, Import machine (backup): one backup file back as its machine folder (house UI guide section 17).</summary>
        [RelayCommand]
        private void ImportMachine()
        {
            _shell.ImportMachine();
        }

        // ── Help ──────────────────────────────────────────────────────────────────────

        /// <summary>Help, About RetroCore: opens the About section of the Settings tab (the separate About window is gone, 2026-12-03).</summary>
        [RelayCommand]
        private void OpenAbout()
        {
            _shell.OpenSettingsTab(RetroFrame.Avalonia.Controls.SettingsTab.AboutTitle);
        }

        /// <summary>Opens the help of the machine that runs, or of the one chosen in the machine list.</summary>
        /// <remarks>
        /// Always there, like About RetroCore. With no machine running or chosen the status line says what to do.
        /// </remarks>
        [RelayCommand]
        private void OpenMachineHelp()
        {
            _shell.OpenMachineHelp();
        }

        /// <summary>Opens the window with the help of the commands.</summary>
        [RelayCommand]
        private void OpenCommandHelp()
        {
            _shell.OpenCommandHelp();
        }

        /// <summary>Opens the window with the licences of the work of others in the program.</summary>
        [RelayCommand]
        private void OpenLicences()
        {
            _shell.OpenLicences();
        }
    }
}
