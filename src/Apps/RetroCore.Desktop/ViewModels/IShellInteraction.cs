//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Desktop.ViewModels
{
    /// <summary>
    /// Operations the shell view model triggers that still require the <c>MainWindow</c> itself —
    /// owning a dialog, owning a not-yet-converted tool window, or handing keyboard focus back to
    /// the display.
    /// </summary>
    /// <remarks>
    /// This is the deliberate seam between the MVVM chrome and the parts of the app not yet
    /// converted. <c>MainWindowViewModel</c> exposes the menu / toolbar as <c>[RelayCommand]</c>s;
    /// those commands call through this interface, which <c>MainWindow</c> implements by reusing its
    /// existing window-opening logic. As each tool window (Storage, Cartridge, Debugger, …) is later
    /// converted to a dockable VM+view, its entry here collapses into a real command on a panel view
    /// model and the corresponding method is removed. Until then, the window stays owned by the view.
    ///
    /// Named methods (no <c>EventArgs</c>, no bare <c>Action</c> events) per the RetroCore delegate
    /// conventions.
    /// </remarks>
    public interface IShellInteraction
    {
        /// <summary>Opens the file picker and runs the chosen CLI script.</summary>
        void RunScript();

        /// <summary>
        /// Opens the editor for the attached machine's startup script.
        /// </summary>
        void EditStartupScript();

        /// <summary>Pastes the OS clipboard into the attached machine (refresh + kb.paste).</summary>
        void PasteFromClipboard();

        /// <summary>Cancels an in-progress paste by clearing the paste queue.</summary>
        void CancelPaste();

        /// <summary>Opens the Settings tab, at a section when one is named.</summary>
        /// <param name="section">The section's name, or empty for the one shown last.</param>
        void OpenSettingsTab(string section);

        /// <summary>Sets the side panel to "open", "narrow" or "hidden".</summary>
        /// <param name="state">The state.</param>
        void SetSidePanelState(string state);

        /// <summary>Closes the application.</summary>
        void ExitApplication();

        /// <summary>Opens the visual machine gallery.</summary>
        void OpenGallery();

        /// <summary>Opens the storage / disk mount window.</summary>
        void OpenStorage();

        /// <summary>Opens the cartridge window.</summary>
        void OpenCartridge();

        /// <summary>Opens the per-machine ROM-slot configuration window.</summary>
        void OpenRoms();

        /// <summary>Opens the generic per-machine configuration window (driven by <c>[MachineOption]</c>).</summary>
        void OpenMachineConfig();

        /// <summary>Opens the Econet networking configuration window for the attached machine.</summary>
        void OpenEconet();

        /// <summary>Opens the IEC device-slots window (choose/attach IEC devices, mount images).</summary>
        void OpenIecDevices();

        /// <summary>
        /// Opens the window that says what each of the machine's console ports is connected to.
        /// </summary>
        void OpenSerialPorts();

        /// <summary>
        /// Opens the live byte trace of the machine's console ports.
        /// </summary>
        void OpenSerialTrace();

        /// <summary>Opens the printer window (captured printer output; save as text/PDF).</summary>
        void OpenPrinter();

        /// <summary>Opens the System/370 Printer ports window (each printer's TCP port: on/off and status).</summary>
        void OpenPrinterPorts();

        /// <summary>
        /// Carries on running the attached machine from where it stopped, taking any stop notice down.
        /// </summary>
        void Continue();

        /// <summary>Soft-resets (reboots, RAM preserved) the attached machine.</summary>
        void SoftReset();

        /// <summary>Hard-resets (power-cycles, RAM cleared) the attached machine.</summary>
        void HardReset();

        /// <summary>
        /// Powers the machine off. It stays selected, with its setup, disks and settings, and
        /// Power On starts it again.
        /// </summary>
        void PowerOff();

        /// <summary>Powers on the machine that was powered off.</summary>
        void PowerOn();

        /// <summary>Opens or focuses the on-screen virtual keyboard window.</summary>
        void ToggleVirtualKeyboard();

        /// <summary>
        /// Puts the window into full screen, or takes it out again.
        /// </summary>
        /// <remarks>
        /// The same command both ways, so the menu entry that turns it on is the one that turns
        /// it off. F11 and Ctrl+Alt+Enter do the same thing from the keyboard.
        /// </remarks>
        void ToggleFullScreen();

        /// <summary>
        /// Opens the Joysticks window: the game pads plugged in and the machine's controller port
        /// settings.
        /// </summary>
        void OpenJoysticks();

        /// <summary>
        /// Turns the running machine's keyboard joystick on or off (also the host key
        /// Ctrl+Alt+J). While on, the keys of every port set to the keyboard drive that port and
        /// do not reach the machine's keyboard.
        /// </summary>
        void ToggleKeyboardJoystick();

        /// <summary>Opens the audio (volume / mute / mixer) window.</summary>
        void OpenAudio();

        /// <summary>Shows or hides the embedded console dockable.</summary>
        void ToggleConsole();

        /// <summary>Opens the gated in-process debugger window.</summary>
        void OpenDebugger();

        /// <summary>Opens the log-message window (debug / warning / error stream).</summary>
        void OpenLog();

        /// <summary>
        /// Opens the machine speed window: the speed slider and the full-speed switch.
        /// </summary>
        void OpenSpeed();

        /// <summary>
        /// Opens the chip inspector: every chip on the running machine, its registers with live
        /// values, bit decode and an editor.
        /// </summary>
        void OpenChipInspector();

        /// <summary>
        /// Opens the memory map: RAM, ROM, overlays and memory-mapped chips of the running machine,
        /// its I/O ports, scheduled chips and banking.
        /// </summary>
        void OpenMemoryMap();

        /// <summary>
        /// Opens the bus activity window: what goes over every bus the running machine registers (memory, IEC,
        /// SCSI, ATA, Econet, ISA), a page for each and one for all of them in order.
        /// </summary>
        void OpenBusActivity();

        /// <summary>Opens the bus activity window with the page of the IEC bus (transfers, lines and bytes) in front.</summary>
        void OpenIecBus();

        /// <summary>
        /// Brings the attached machine's drawn operator panel to the front (its Display tab, or its
        /// own window when the panel is not the machine's main display).
        /// </summary>
        void OpenOperatorPanelWindow();

        /// <summary>
        /// Opens the MMU inspector: status, mappings and a translate box for any memory-management
        /// unit the running machine has (CPU or bus chip).
        /// </summary>
        void OpenMmuInspector();

        /// <summary>Toggles the DAP TCP server on / off.</summary>
        void ToggleDapServer();

        /// <summary>
        /// Opens the help of the machine that runs, or of the one chosen in the machine list.
        /// </summary>
        void OpenMachineHelp();

        /// <summary>
        /// Opens the window with the help of the commands.
        /// </summary>
        void OpenCommandHelp();

        /// <summary>
        /// Opens the window with the licences of the work of others in the program.
        /// </summary>
        void OpenLicences();

        /// <summary>
        /// File, Export setup: writes one setup of the chosen machine (its settings and only the disk
        /// images and ROMs it uses) to one <c>.retrocore-setup</c> file the user picks.
        /// </summary>
        void ExportSetup();

        /// <summary>
        /// File, Import setup: reads a <c>.retrocore-setup</c> file the user picks as a NEW setup of
        /// its machine type ("Name (2)" when the name is taken; nothing is overwritten).
        /// </summary>
        void ImportSetup();

        /// <summary>
        /// File, Export machine (backup): writes the chosen machine's whole folder (every setup and
        /// all its files) to one <c>.retrocore-machine</c> file the user picks.
        /// </summary>
        void ExportMachine();

        /// <summary>
        /// File, Import machine (backup): reads a <c>.retrocore-machine</c> file the user picks back as
        /// the machine folder it names; when that folder is there the user chooses Replace (the old
        /// folder is kept as a copy) or Cancel.
        /// </summary>
        void ImportMachine();

        /// <summary>Boots the machine with the given catalogue id.</summary>
        /// <param name="machineId">The catalogue machine id to switch to.</param>
        void SwitchMachine(string machineId);
    }
}
