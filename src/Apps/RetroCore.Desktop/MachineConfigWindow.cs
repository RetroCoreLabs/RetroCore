//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Machines;
using RetroCore.Desktop.Controls;

using RetroCore.Buses.Isa;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Generic per-machine settings window: a row of pages (tabs) that show the machine type's
    /// declared <see cref="MachineOptionAttribute"/> knobs, its cards, ports, printers and
    /// controllers, and all of it as an <c>.ini</c> script. On save it validates the chosen values
    /// and hands them back to the host through the callbacks. The host persists them to the
    /// per-machine <c>config.json</c> and reboots the machine so they take effect; a machine grows
    /// its settings purely by adding <c>[MachineOption]</c> declarations.
    /// </summary>
    /// <remarks>
    /// <para>The pages, in this fixed order (decided by Ronny 2026-11-18), listed in one place
    /// (<see cref="PageOrder"/>):</para>
    /// <list type="bullet">
    /// <item><description>General: the options with no page of their own (model, memory, speed,
    /// screen, ROMs);</description></item>
    /// <item><description>Cards: the card list of a machine with ISA slots
    /// (<see cref="IsaCardsPanel"/>);</description></item>
    /// <item><description>Ports: the serial ports of those cards (<see cref="IsaSerialPortsPanel"/>),
    /// the network cards among them (<see cref="IsaNetworkPanel"/>),
    /// the options about connections, and the machine's shared serial server
    /// (<see cref="SharedSerialServerPanel"/>, kept in the startup script), and the Sound section: the
    /// host MIDI device and host recording device behind the machine's MIDI port and sound input
    /// (<see cref="HostAudioPanel"/>, kept in the startup script);</description></item>
    /// <item><description>Printers: <see cref="PrinterPortsPanel"/>;</description></item>
    /// <item><description>Controllers: <see cref="ControllerPortsPanel"/>;</description></item>
    /// <item><description>Media: the options about disks, cartridges and SD cards;</description></item>
    /// <item><description>Setups: the saved setups of the board, to load, save over, save as, rename
    /// and delete (<see cref="MachineSetupsPanel"/>; placed just before .ini, Ronny 2026-11-18);</description></item>
    /// <item><description>.ini: everything above as a startup script (<see cref="MachineIniPanel"/>).</description></item>
    /// </list>
    /// <para>An option lands on the page its <see cref="MachineOptionAttribute.Tab"/> names
    /// (<see cref="MachineOptionsPanel"/>). A page with nothing for the machine is hidden (a Sun has
    /// no Controllers page). Each option is drawn by <see cref="MachineOptionEditors"/>: a value set
    /// renders a dropdown, a boolean a tick box, an integer a number field, a file a text box plus
    /// Browse, and a choice that needs values a dropdown plus one checked field per value. The
    /// chosen values are validated with <see cref="MachineOptionParser.BuildArgs"/> before the
    /// callback fires, so an illegal value keeps the window open with an error.</para>
    /// <para>The machine's older settings the card list replaces
    /// (<see cref="IIsaCardMachine.OptionsCoveredByCards"/>) are not shown.</para>
    /// <para>Control names, for tests and automation: a page is <c>tab-general</c>,
    /// <c>tab-cards</c>, <c>tab-ports</c>, <c>tab-printers</c>, <c>tab-controllers</c>,
    /// <c>tab-media</c>, <c>tab-setups</c> or <c>tab-ini</c>; the row of pages is <c>config-tabs</c>. The panels name
    /// their own controls (see each panel).</para>
    /// </remarks>
    public sealed class MachineConfigWindow : Window
    {
        // ── Fields ──

        /// <summary>
        /// The pages, in the order they are shown. The one place the pages are listed: a new page
        /// is added here and in <see cref="HeaderOf"/>.
        /// </summary>
        private static readonly Page[] PageOrder =
        {
            Page.General,
            Page.Cards,
            Page.Ports,
            Page.Printers,
            Page.Controllers,
            Page.Media,
            Page.Setups,
            Page.Ini,
        };

        /// <summary>The machine type whose options are configured.</summary>
        private readonly Type _machineType;

        /// <summary>Callback fired with the validated values on a successful save.</summary>
        private readonly OptionsSavedHandler? _onSaved;

        /// <summary>Callback fired with the options and the card list on a successful save.</summary>
        private readonly CardsSavedHandler? _onCardsSaved;

        /// <summary>The options shown, on every page, in declaration order.</summary>
        private readonly IReadOnlyList<MachineOptionDescriptor> _options;

        /// <summary>The machine's id, for the .ini text.</summary>
        private readonly string _machineId;

        /// <summary>Status line (errors / hints).</summary>
        private readonly TextBlock _status;

        /// <summary>The row of pages.</summary>
        private readonly TabControl _tabs = new TabControl { Name = "config-tabs" };

        /// <summary>The pages, in <see cref="PageOrder"/>.</summary>
        private readonly List<PageHost> _pages = new List<PageHost>();

        /// <summary>The option panels, one per page that shows options.</summary>
        private readonly List<MachineOptionsPanel> _optionPanels = new List<MachineOptionsPanel>();

        /// <summary>The .ini page.</summary>
        private readonly MachineIniPanel _ini = new MachineIniPanel();

        /// <summary>The card list, or null for a machine without ISA slots.</summary>
        private IsaCardsPanel? _cards;

        /// <summary>The machine whose slots the Cards page shows, or null.</summary>
        private readonly IIsaCardMachine? _cardMachine;

        /// <summary>The option that names what a card's serial port is connected to, or null.</summary>
        private readonly MachineOptionDescriptor? _serialOption;

        /// <summary>The machine whose printer ports the Printers page shows, or null.</summary>
        private RetroCore.Abstractions.Printing.IPrinterPortMachine? _printerMachine;

        /// <summary>The controller ports the Controllers page shows, or null.</summary>
        private RetroCore.Abstractions.Controllers.ControllerPortList? _controllerPorts;

        /// <summary>The host's game pads, for the Controllers page; may be null.</summary>
        private RetroCore.Abstractions.Controllers.GamepadInbox? _pads;

        /// <summary>The disks of the setup shown, on the Media page (when the machine has drives).</summary>
        private readonly TextBlock _disks = new TextBlock { Name = "setup-disks", TextWrapping = TextWrapping.Wrap };

        /// <summary>The title without the setup part.</summary>
        private string _baseTitle = string.Empty;

        /// <summary>The setup the window shows after Load, to put in use on Save; null for the setup in use.</summary>
        private string? _pendingSetup;

        /// <summary>Called on Save, before anything else, when a setup was loaded into the window.</summary>
        private SetupChosenHandler? _onSetupChosen;

        /// <summary>The .ini text when the window was opened: what the running machine was started with.</summary>
        private string? _iniAtOpen;

        /// <summary>The .ini text right after a setup was loaded into the window, or null.</summary>
        private string? _iniAtLoad;

        /// <summary>The Printers page's panel, or null until <see cref="AddPrinters"/> adds it.</summary>
        private PrinterPortsPanel? _printers;

        /// <summary>Callback fired with the printer settings on a successful save.</summary>
        private PrintersSavedHandler? _onPrintersSaved;

        /// <summary>The Controllers page's panel, or null until <see cref="AddControllers"/> adds it.</summary>
        private ControllerPortsPanel? _controllers;

        /// <summary>Callback fired with the controller settings on a successful save.</summary>
        private ControllersSavedHandler? _onControllersSaved;

        /// <summary>The shared serial server section of the Ports page, or null until <see cref="AddSharedServer"/> adds it.</summary>
        private SharedSerialServerPanel? _sharedServer;

        /// <summary>The startup script the shared serial server section writes into.</summary>
        private string _sharedServerScript = string.Empty;

        /// <summary>The machine's name, for the heading of a startup script the section makes new.</summary>
        private string _sharedServerMachineName = string.Empty;

        /// <summary>The Sound section of the Ports page (host MIDI out, host sound input), or null until <see cref="AddHostAudio"/> adds it.</summary>
        private HostAudioPanel? _hostAudio;

        /// <summary>The startup script the Sound section writes into.</summary>
        private string _hostAudioScript = string.Empty;

        /// <summary>The machine's name, for the heading of a startup script the Sound section makes new.</summary>
        private string _hostAudioMachineName = string.Empty;

        // ── Delegates ──

        /// <summary>
        /// Raised when the user saves a valid set of option values. The host is
        /// expected to persist <paramref name="values"/> and reboot the machine.
        /// </summary>
        /// <param name="values">
        /// The chosen values keyed by option name (a repeatable option's values are
        /// joined with <see cref="MachineOptionParser.RepeatableSeparator"/>).
        /// </param>
        public delegate void OptionsSavedHandler(Dictionary<string, string> values);

        /// <summary>
        /// Raised when the user saves a machine with ISA slots. The host is expected to persist
        /// both and reboot the machine.
        /// </summary>
        /// <param name="values">
        /// The chosen option values, as for <see cref="OptionsSavedHandler"/>.
        /// </param>
        /// <param name="cards">
        /// The card list: one entry per fitted slot, with only the jumpers and port connections
        /// that are not at their default setting (<see cref="IsaCardSetup.ToEntries"/>).
        /// </param>
        public delegate void CardsSavedHandler(Dictionary<string, string> values, List<IsaSlotEntry> cards);

        /// <summary>
        /// Raised when the user saves, with the printer port settings the Printers page shows.
        /// The host is expected to persist them; they are applied after the reboot.
        /// </summary>
        /// <param name="printers">
        /// One entry per printer port, in the order shown.
        /// </param>
        public delegate void PrintersSavedHandler(List<RetroCore.Abstractions.Printing.PrinterPortSettings> printers);

        /// <summary>
        /// Raised when the user saves, with the controller port settings the Controllers page
        /// shows. The host is expected to persist them and apply them to the running machine.
        /// </summary>
        /// <param name="controllers">
        /// One entry per controller port, in the order shown.
        /// </param>
        /// <param name="keyboardJoystick">
        /// Whether the keyboard joystick switch is ticked.
        /// </param>
        public delegate void ControllersSavedHandler(List<RetroCore.Abstractions.Controllers.ControllerPortSettings> controllers, bool keyboardJoystick);

        /// <summary>
        /// Called when the window is saved after a setup was loaded into it: makes that setup the
        /// one in use, before the pages' settings are handed over and the machine restarts.
        /// </summary>
        /// <param name="name">The setup's name.</param>
        /// <returns>True when it is in use; false stops the save (the window says why).</returns>
        public delegate bool SetupChosenHandler(string name);

        // ── Constructors ──

        /// <summary>
        /// Builds the settings window for a machine type.
        /// </summary>
        /// <param name="machineType">
        /// The machine class whose <c>[MachineOption]</c> declarations drive the UI.
        /// </param>
        /// <param name="savedValues">
        /// The previously-saved values keyed by option name (empty for a fresh machine);
        /// used to pre-fill the controls. Falls back to each option's declared default.
        /// </param>
        /// <param name="machineDisplayName">
        /// A human-readable machine name shown in the title (e.g. the catalogue display name).
        /// </param>
        /// <param name="onSaved">
        /// Optional callback invoked with the validated values when the user saves.
        /// </param>
        public MachineConfigWindow(
            Type machineType,
            IReadOnlyDictionary<string, string> savedValues,
            string machineDisplayName,
            OptionsSavedHandler? onSaved)
            : this(machineType, savedValues, machineDisplayName, onSaved, "", null, null, null, 0)
        {
        }

        /// <summary>
        /// Builds the settings window for a machine type, naming the machine's id so the
        /// <c>.ini</c> page can write the line that starts it.
        /// </summary>
        /// <param name="machineType">
        /// The machine class whose <c>[MachineOption]</c> declarations drive the UI.
        /// </param>
        /// <param name="savedValues">
        /// The previously-saved values keyed by option name (empty for a fresh machine).
        /// </param>
        /// <param name="machineDisplayName">
        /// A human-readable machine name shown in the title.
        /// </param>
        /// <param name="machineId">
        /// The machine's id, used in the <c>.ini</c> text (<c>machine.start ID ...</c>).
        /// </param>
        /// <param name="onSaved">
        /// Optional callback invoked with the validated values when the user saves.
        /// </param>
        public MachineConfigWindow(
            Type machineType,
            IReadOnlyDictionary<string, string> savedValues,
            string machineDisplayName,
            string machineId,
            OptionsSavedHandler? onSaved)
            : this(machineType, savedValues, machineDisplayName, onSaved, machineId, null, null, null, 0)
        {
        }

        /// <summary>
        /// Builds the settings window for a machine with ISA slots: its options, its cards
        /// and their jumpers, and the serial ports of those cards.
        /// </summary>
        /// <param name="machineType">
        /// The machine class whose <c>[MachineOption]</c> declarations drive the options.
        /// </param>
        /// <param name="savedValues">
        /// The previously-saved option values keyed by option name (empty for a fresh machine).
        /// </param>
        /// <param name="machineDisplayName">
        /// A human-readable machine name shown in the title.
        /// </param>
        /// <param name="machineId">
        /// The machine's id, used in the .ini lines the window shows (<c>machine.start ID ...</c>).
        /// </param>
        /// <param name="cards">
        /// The machine, for its slots, the cards it can build, and the cards it has now.
        /// </param>
        /// <param name="savedCards">
        /// The saved card list, or null when none was saved; the window then starts from the
        /// cards the machine has now.
        /// </param>
        /// <param name="onSaved">
        /// Optional callback invoked with the validated options and the card list when the user saves.
        /// </param>
        /// <param name="savedCardsVersion">
        /// The version the card list was saved in (<see cref="IsaCardSetup.CurrentListVersion"/>),
        /// or 0 for a list saved before 2026-11-18: a list of the current version is shown exactly
        /// as saved; an older one gets back the cards that were on the board when it was written
        /// and that it names none of (version 2: the video card; no version: the disk cards too).
        /// </param>
        public MachineConfigWindow(
            Type machineType,
            IReadOnlyDictionary<string, string> savedValues,
            string machineDisplayName,
            string machineId,
            IIsaCardMachine cards,
            IReadOnlyList<IsaSlotEntry>? savedCards,
            CardsSavedHandler? onSaved,
            int savedCardsVersion = 0)
            : this(machineType, savedValues, machineDisplayName, null, machineId,
                cards ?? throw new ArgumentNullException(nameof(cards)), savedCards, onSaved, savedCardsVersion)
        {
        }

        // The one constructor the public ones lead to.
        private MachineConfigWindow(
            Type machineType,
            IReadOnlyDictionary<string, string> savedValues,
            string machineDisplayName,
            OptionsSavedHandler? onSaved,
            string machineId,
            IIsaCardMachine? cards,
            IReadOnlyList<IsaSlotEntry>? savedCards,
            CardsSavedHandler? onCardsSaved,
            int savedCardsVersion)
        {
            _machineType = machineType;
            _onSaved = onSaved;
            _onCardsSaved = onCardsSaved;
            _machineId = string.IsNullOrEmpty(machineId) ? "ID" : machineId;
            _cardMachine = cards;
            IReadOnlyList<MachineOptionDescriptor> allOptions = MachineOptionParser.GetOptions(machineType);
            IReadOnlyList<MachineOptionDescriptor> options = cards == null ? allOptions : WithoutCoveredOptions(allOptions, cards.OptionsCoveredByCards);
            _options = options;

            _baseTitle = "Configure — " + machineDisplayName;
            Title = _baseTitle;
            Width = 760;
            Height = 720;
            CanResize = true;

            _status = new TextBlock
            {
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };

            for (int i = 0; i < PageOrder.Length; i++)
            {
                _pages.Add(BuildPage(PageOrder[i]));
            }

            // The card list on Cards, the serial ports of its cards first on Ports.
            if (cards != null)
            {
                _serialOption = FindOption(allOptions, cards.SerialConnectionOptionName);
                _cards = new IsaCardsPanel(cards, savedCards, savedCardsVersion, _machineId, _serialOption, allOptions);
                PageFor(Page.Cards).Body.Children.Add(_cards);
                PageFor(Page.Ports).Body.Children.Add(_cards.SerialPorts);
                PageFor(Page.Ports).Body.Children.Add(_cards.Network);
            }

            // Every option on the page it names.
            for (int i = 0; i < PageOrder.Length; i++)
            {
                if (!OptionTabOf(PageOrder[i], out MachineOptionTab tab))
                {
                    continue;
                }
                MachineOptionsPanel panel = new MachineOptionsPanel(options, tab, savedValues);
                if (panel.Count > 0)
                {
                    _optionPanels.Add(panel);
                    PageFor(PageOrder[i]).Body.Children.Add(panel);
                }
            }
            if (options.Count == 0 && cards == null)
            {
                PageFor(Page.General).Body.Children.Add(new TextBlock
                {
                    Text = "This machine declares no configurable options yet.\n\n" +
                           "Options appear here as the machine grows [MachineOption] declarations.",
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                });
            }

            _tabs.SelectionChanged += OnPageChanged;

            Button save = new Button { Content = "Save + reboot" };
            save.Click += OnSaveClicked;

            Button cancel = new Button { Content = "Cancel" };
            cancel.Click += (_, _) => Close();

            StackPanel footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            footer.Children.Add(save);
            footer.Children.Add(cancel);
            footer.Children.Add(_status);

            TextBlock hint = new TextBlock
            {
                Text = "Save + reboot applies the changes to the running machine. They go into a setup only when it is saved on the Setups page.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            };

            Grid root = new Grid
            {
                Margin = new Thickness(12),
                RowDefinitions = new RowDefinitions("Auto,*,Auto"),
                Background = Themes.ThemeBrushes.WindowBackground,
            };
            Grid.SetRow(hint, 0);
            Grid.SetRow(_tabs, 1);
            Grid.SetRow(footer, 2);
            _tabs.Margin = new Thickness(0, 8, 0, 8);
            root.Children.Add(hint);
            root.Children.Add(_tabs);
            root.Children.Add(footer);
            Background = Themes.ThemeBrushes.WindowBackground;
            Content = root;

            UpdatePages();
        }

        // ── Public methods ──

        /// <summary>
        /// Adds the Printers page: for every printer port of the machine, the printer model and
        /// its outputs (raw byte file, PDF folder).
        /// </summary>
        /// <param name="machine">
        /// The running machine, for its printer ports.
        /// </param>
        /// <param name="saved">
        /// The saved printer settings, or null when none were saved.
        /// </param>
        /// <param name="onSaved">
        /// Called with the settings when the user saves, before the machine is rebooted.
        /// </param>
        /// <remarks>
        /// The page shows for every machine that can have a printer, also when it has none now:
        /// the panel then says how to get one (a serial port set to printer, a printer card).
        /// </remarks>
        public void AddPrinters(
            RetroCore.Abstractions.Printing.IPrinterPortMachine machine,
            IReadOnlyList<RetroCore.Abstractions.Printing.PrinterPortSettings>? saved,
            PrintersSavedHandler onSaved)
        {
            _printerMachine = machine;
            _printers = new PrinterPortsPanel(machine, saved, RetroCore.Abstractions.Printing.PrinterModelCatalogue.FromLoadedAssemblies());
            _onPrintersSaved = onSaved;
            PageFor(Page.Printers).Body.Children.Insert(0, _printers);
            UpdatePages();
        }

        /// <summary>
        /// Adds the Controllers page: for every joystick, paddle or other controller port of the
        /// machine, where its input comes from and how a game pad or the keyboard drives it. The
        /// page stays hidden for a machine without such a port.
        /// </summary>
        /// <param name="ports">
        /// The running machine's controller ports.
        /// </param>
        /// <param name="saved">
        /// The saved controller settings, or null when none were saved.
        /// </param>
        /// <param name="keyboardJoystick">
        /// The keyboard joystick switch to show.
        /// </param>
        /// <param name="pads">
        /// The host's game pads, to name the ones plugged in; may be null.
        /// </param>
        /// <param name="onSaved">
        /// Called with the settings when the user saves, before the machine is rebooted.
        /// </param>
        public void AddControllers(
            RetroCore.Abstractions.Controllers.ControllerPortList ports,
            IReadOnlyList<RetroCore.Abstractions.Controllers.ControllerPortSettings>? saved,
            bool keyboardJoystick,
            RetroCore.Abstractions.Controllers.GamepadInbox? pads,
            ControllersSavedHandler onSaved)
        {
            _controllerPorts = ports;
            _pads = pads;
            _controllers = new ControllerPortsPanel(ports, saved, keyboardJoystick, pads);
            _onControllersSaved = onSaved;
            PageFor(Page.Controllers).Body.Children.Insert(0, _controllers);
            UpdatePages();
        }

        /// <summary>
        /// Adds the hard disks of the setup to the Media page, each with a Convert... button
        /// (raw .img/.hdd to fixed VHD and back, into a new file) shown only while the machine is
        /// powered off.
        /// </summary>
        /// <param name="labels">
        /// What to call each hard disk.
        /// </param>
        /// <param name="paths">
        /// The image file of each hard disk, in the same order.
        /// </param>
        /// <param name="machineOff">
        /// True while the machine is powered off.
        /// </param>
        public void AddHardDiskConvert(IReadOnlyList<string> labels, IReadOnlyList<string> paths, bool machineOff)
        {
            if (labels == null) throw new ArgumentNullException(nameof(labels));
            if (paths == null) throw new ArgumentNullException(nameof(paths));
            if (labels.Count == 0)
            {
                return;
            }
            PageFor(Page.Media).Body.Children.Add(new HardDiskConvertPanel(labels, paths, machineOff));
            UpdatePages();
        }

        /// <summary>
        /// Adds the shared serial server section to the Ports page: the telnet and SSH sides, who
        /// may connect, the menu key, the top line and the SSH login, read from the machine's
        /// startup script. Save writes them back into that script (its <c>console.mux</c> lines,
        /// through the shared <see cref="RetroCore.Hosting.Machines.Console.SharedSerialServerScript"/>)
        /// before the machine restarts, so the restart starts the server with them.
        /// </summary>
        /// <param name="scriptPath">
        /// The machine's startup script; it need not exist yet.
        /// </param>
        /// <param name="machineDisplayName">
        /// The machine's name, for the heading of a script made new.
        /// </param>
        public void AddSharedServer(string scriptPath, string machineDisplayName)
        {
            if (scriptPath == null) throw new ArgumentNullException(nameof(scriptPath));
            _sharedServerScript = scriptPath;
            _sharedServerMachineName = machineDisplayName ?? string.Empty;
            _sharedServer = new SharedSerialServerPanel(RetroCore.Hosting.Machines.Console.SharedSerialServerScript.Load(scriptPath));
            PageFor(Page.Ports).Body.Children.Add(_sharedServer);
            UpdatePages();
            if (_iniAtOpen != null)
            {
                _iniAtOpen = _ini.Text;
            }
        }

        /// <summary>
        /// Adds the Sound section to the Ports page: which host MIDI device the machine's MIDI OUT
        /// goes to and which host recording device feeds its sound input, read from the machine's
        /// startup script. Save writes them back into that script (its <c>audio.midi.out</c> and
        /// <c>audio.input</c> lines, through the shared
        /// <see cref="RetroCore.Hosting.Machines.Audio.HostAudioScript"/>) before the machine
        /// restarts.
        /// </summary>
        /// <param name="scriptPath">The machine's startup script; it need not exist yet.</param>
        /// <param name="machineDisplayName">The machine's name, for the heading of a script made new.</param>
        /// <param name="panel">The section, built from the host's devices and the machine's ports.</param>
        public void AddHostAudio(string scriptPath, string machineDisplayName, HostAudioPanel panel)
        {
            if (scriptPath == null) throw new ArgumentNullException(nameof(scriptPath));
            _hostAudioScript = scriptPath;
            _hostAudioMachineName = machineDisplayName ?? string.Empty;
            _hostAudio = panel ?? throw new ArgumentNullException(nameof(panel));
            PageFor(Page.Ports).Body.Children.Add(_hostAudio);
            UpdatePages();
            if (_iniAtOpen != null)
            {
                _iniAtOpen = _ini.Text;
            }
        }

        /// <summary>
        /// Adds the Setups page: the saved setups of the running machine's board, and names the
        /// setup in use in the window title.
        /// </summary>
        /// <param name="setups">
        /// The page's panel.
        /// </param>
        /// <param name="currentSetup">
        /// The name of the setup in use.
        /// </param>
        /// <param name="onSetupChosen">
        /// Called on Save when a setup was loaded into the window, to put it in use first.
        /// </param>
        /// <param name="disks">
        /// The disks of the setup in use, one line each, for the Media page; null for a machine
        /// without drives.
        /// </param>
        public void AddSetups(MachineSetupsPanel setups, string currentSetup, SetupChosenHandler? onSetupChosen = null, IReadOnlyList<string>? disks = null)
        {
            if (setups == null) throw new ArgumentNullException(nameof(setups));
            _onSetupChosen = onSetupChosen;
            PageFor(Page.Setups).Body.Children.Insert(0, setups);
            Title = _baseTitle + " — setup " + currentSetup;
            if (disks != null)
            {
                _disks.Foreground = Themes.ThemeBrushes.PrimaryText;
                PageFor(Page.Media).Body.Children.Insert(0, _disks);
                ShowDisks(currentSetup, disks);
            }
            UpdatePages();
            _iniAtOpen = _ini.Text;
        }

        /// <summary>
        /// Gets a value indicating whether what the pages show differs from what they showed when
        /// the window was opened (compared as the .ini text, so a value at its default counts as
        /// no value). True when the window was not opened with its Setups page.
        /// </summary>
        public bool ChangedSinceOpened
        {
            get
            {
                RefreshIniText();
                return _iniAtOpen == null || !string.Equals(_iniAtOpen, _ini.Text, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// Gets the setup loaded into the window and not put in use yet, or null.
        /// </summary>
        public string? PendingSetup => _pendingSetup;

        /// <summary>
        /// Fills every page with a saved setup's settings (Load on the Setups page). Nothing is
        /// applied: Save + reboot puts the setup in use and restarts the machine with it, Cancel
        /// leaves the running machine and the setup in use as they are.
        /// </summary>
        /// <param name="name">The setup's name.</param>
        /// <param name="options">Its option values.</param>
        /// <param name="cards">Its card list, or null when it has none saved.</param>
        /// <param name="cardsVersion">The version its card list was saved in.</param>
        /// <param name="printers">Its printer settings, or null.</param>
        /// <param name="controllers">Its controller settings, or null.</param>
        /// <param name="keyboardJoystick">Its keyboard joystick switch.</param>
        /// <param name="disks">Its disks, one line each, or null for a machine without drives.</param>
        public void ShowSetup(
            string name,
            IReadOnlyDictionary<string, string> options,
            IReadOnlyList<IsaSlotEntry>? cards,
            int cardsVersion,
            IReadOnlyList<RetroCore.Abstractions.Printing.PrinterPortSettings>? printers,
            IReadOnlyList<RetroCore.Abstractions.Controllers.ControllerPortSettings>? controllers,
            bool keyboardJoystick,
            IReadOnlyList<string>? disks)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (options == null) throw new ArgumentNullException(nameof(options));
            _pendingSetup = name;

            // Every option panel again, in the same place, from the setup's values.
            for (int i = 0; i < _optionPanels.Count; i++)
            {
                MachineOptionsPanel old = _optionPanels[i];
                for (int p = 0; p < _pages.Count; p++)
                {
                    int at = _pages[p].Body.Children.IndexOf(old);
                    if (at < 0 || !OptionTabOf(_pages[p].Kind, out MachineOptionTab tab)) continue;
                    MachineOptionsPanel fresh = new MachineOptionsPanel(_options, tab, options);
                    _pages[p].Body.Children[at] = fresh;
                    _optionPanels[i] = fresh;
                    break;
                }
            }

            if (_cards != null && _cardMachine != null)
            {
                IsaCardsPanel fresh = new IsaCardsPanel(_cardMachine, cards, cardsVersion, _machineId, _serialOption, MachineOptionParser.GetOptions(_machineType));
                ReplaceIn(Page.Cards, _cards, fresh);
                ReplaceIn(Page.Ports, _cards.SerialPorts, fresh.SerialPorts);
                ReplaceIn(Page.Ports, _cards.Network, fresh.Network);
                _cards = fresh;
            }
            if (_printers != null && _printerMachine != null)
            {
                PrinterPortsPanel fresh = new PrinterPortsPanel(_printerMachine, printers, RetroCore.Abstractions.Printing.PrinterModelCatalogue.FromLoadedAssemblies());
                ReplaceIn(Page.Printers, _printers, fresh);
                _printers = fresh;
            }
            if (_controllers != null && _controllerPorts != null)
            {
                ControllerPortsPanel fresh = new ControllerPortsPanel(_controllerPorts, controllers, keyboardJoystick, _pads);
                ReplaceIn(Page.Controllers, _controllers, fresh);
                _controllers = fresh;
            }
            if (disks != null && _disks.Parent != null)
            {
                ShowDisks(name, disks);
            }

            Title = _baseTitle + " — setup " + name + " (loaded, not in use until Save + reboot)";
            _status.Foreground = Themes.ThemeBrushes.SecondaryText;
            _status.Text = "Setup '" + name + "' is shown. Save + reboot starts the machine with it; Cancel keeps the setup in use.";
            UpdatePages();
            _iniAtLoad = _ini.Text;
        }

        /// <summary>
        /// Gets a value indicating whether the pages were changed after a setup was loaded into
        /// the window (compared as the .ini text). False when no setup was loaded.
        /// </summary>
        public bool ChangedSinceLoad
        {
            get
            {
                if (_iniAtLoad == null) return false;
                RefreshIniText();
                return !string.Equals(_iniAtLoad, _ini.Text, StringComparison.Ordinal);
            }
        }

        // ── Private methods ──

        /// <summary>
        /// Puts a new panel where an old one is on a page.
        /// </summary>
        private void ReplaceIn(Page page, Control old, Control fresh)
        {
            global::Avalonia.Controls.Controls body = PageFor(page).Body.Children;
            int at = body.IndexOf(old);
            if (at < 0)
            {
                body.Insert(0, fresh);
            }
            else
            {
                body[at] = fresh;
            }
        }

        /// <summary>
        /// Writes the disks of a setup on the Media page.
        /// </summary>
        private void ShowDisks(string setup, IReadOnlyList<string> disks)
        {
            StringBuilder sb = new StringBuilder("Disks of setup '").Append(setup).Append("':");
            if (disks.Count == 0)
            {
                sb.Append(" none");
            }
            for (int i = 0; i < disks.Count; i++)
            {
                sb.Append('\n').Append(disks[i]);
            }
            _disks.Text = sb.ToString();
        }

        /// <summary>
        /// The text on a page's tab.
        /// </summary>
        private static string HeaderOf(Page page)
        {
            switch (page)
            {
                case Page.General: return "General";
                case Page.Cards: return "Cards";
                case Page.Ports: return "Ports";
                case Page.Printers: return "Printers";
                case Page.Controllers: return "Controllers";
                case Page.Media: return "Media";
                case Page.Setups: return "Setups";
                case Page.Ini: return ".ini";
                default: throw new ArgumentOutOfRangeException(nameof(page), page, "A page with no tab text.");
            }
        }

        /// <summary>
        /// The option page a window page shows, when it shows options.
        /// </summary>
        private static bool OptionTabOf(Page page, out MachineOptionTab tab)
        {
            switch (page)
            {
                case Page.General: tab = MachineOptionTab.General; return true;
                case Page.Cards: tab = MachineOptionTab.Cards; return true;
                case Page.Ports: tab = MachineOptionTab.Ports; return true;
                case Page.Printers: tab = MachineOptionTab.Printers; return true;
                case Page.Controllers: tab = MachineOptionTab.Controllers; return true;
                case Page.Media: tab = MachineOptionTab.Media; return true;
                default: tab = MachineOptionTab.General; return false;
            }
        }

        /// <summary>
        /// Builds one page: a tab with a scrolled body, or for the .ini page the script panel.
        /// </summary>
        private PageHost BuildPage(Page page)
        {
            StackPanel body = new StackPanel { Spacing = 12, Margin = new Thickness(0, 8, 8, 8) };
            Control content = page == Page.Ini
                ? _ini
                : new ScrollViewer
                {
                    Content = body,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                };
            TabItem item = new TabItem
            {
                Name = "tab-" + (page == Page.Ini ? "ini" : HeaderOf(page).ToLowerInvariant()),
                Header = HeaderOf(page),
                Content = content,
            };
            _tabs.Items.Add(item);
            return new PageHost(page, item, body);
        }

        /// <summary>
        /// The host of a page.
        /// </summary>
        private PageHost PageFor(Page page)
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                if (_pages[i].Kind == page)
                {
                    return _pages[i];
                }
            }
            throw new ArgumentOutOfRangeException(nameof(page), page, "The window has no such page.");
        }

        /// <summary>
        /// Whether a page has anything to show for this machine.
        /// </summary>
        private bool HasContent(PageHost page)
        {
            switch (page.Kind)
            {
                case Page.General:
                case Page.Ini:
                    // General holds the "no options" line when there is nothing at all; the
                    // script always has at least the line that starts the machine.
                    return true;
                case Page.Controllers:
                    // A machine without a controller port gets no page; its panel would only say so.
                    return (_controllers != null && _controllers.PortCount > 0) || HasOptionPanel(page);
                default:
                    return page.Body.Children.Count > 0;
            }
        }

        /// <summary>
        /// Whether a page shows options.
        /// </summary>
        private bool HasOptionPanel(PageHost page)
        {
            for (int i = 0; i < _optionPanels.Count; i++)
            {
                if (page.Body.Children.Contains(_optionPanels[i]))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Shows the pages that have something, keeps a shown page selected, and writes the .ini
        /// text again.
        /// </summary>
        private void UpdatePages()
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                _pages[i].Item.IsVisible = HasContent(_pages[i]);
            }
            if (!(_tabs.SelectedItem is TabItem selected) || !selected.IsVisible)
            {
                for (int i = 0; i < _pages.Count; i++)
                {
                    if (_pages[i].Item.IsVisible)
                    {
                        _tabs.SelectedItem = _pages[i].Item;
                        break;
                    }
                }
            }
            RefreshIniText();
        }

        /// <summary>
        /// Writes the .ini text again when its page is opened, so it shows what the other pages
        /// hold now.
        /// </summary>
        private void OnPageChanged(object? sender, SelectionChangedEventArgs e)
        {
            // A dropdown's own selection change bubbles up to here as well; only the tabs count.
            if (!ReferenceEquals(e.Source, _tabs))
            {
                return;
            }
            if (ReferenceEquals(_tabs.SelectedItem, PageFor(Page.Ini).Item))
            {
                RefreshIniText();
            }
        }

        /// <summary>
        /// Builds the .ini text from what every page shows and puts it on the .ini page.
        /// </summary>
        /// <remarks>
        /// <para>The first line starts the machine with every option that is not at its default
        /// (a default needs no line: the machine starts with it) and the card list, written by the
        /// shared <see cref="MachineStartLine"/>. Then the printer lines and the controller lines,
        /// the same text those panels show. An option value that is not valid is left out, as
        /// saving would refuse it.</para>
        /// </remarks>
        private void RefreshIniText()
        {
            Dictionary<string, string> shown = ReadOptionValues();
            IReadOnlyList<MachineOptionDescriptor> declared = MachineOptionParser.GetOptions(_machineType);
            Dictionary<string, string> changed = new Dictionary<string, string>();
            for (int i = 0; i < declared.Count; i++)
            {
                if (shown.TryGetValue(declared[i].Name, out string? value)
                    && value.Trim().Length > 0
                    && !string.Equals(value.Trim(), declared[i].Default ?? "", StringComparison.OrdinalIgnoreCase))
                {
                    changed[declared[i].Name] = value;
                }
            }
            List<string> args = new List<string>(MachineOptionParser.BuildArgs(_machineType, changed, out _));
            if (_cards != null)
            {
                args.AddRange(_cards.ToArgs());
            }

            StringBuilder sb = new StringBuilder(MachineStartLine.Build(_machineId, args));
            if (_printers != null && _printers.PortCount > 0)
            {
                sb.Append('\n').Append(_printers.IniText);
            }
            if (_controllers != null && _controllers.PortCount > 0)
            {
                sb.Append('\n').Append(_controllers.IniText);
            }
            if (_sharedServer != null && _sharedServer.IniText.Length > 0)
            {
                sb.Append('\n').Append(_sharedServer.IniText);
            }
            if (_hostAudio != null && _hostAudio.IniText.Length > 0)
            {
                sb.Append('\n').Append(_hostAudio.IniText);
            }
            _ini.SetText(sb.ToString());
        }

        /// <summary>
        /// The value every option editor shows, keyed by option name.
        /// </summary>
        private Dictionary<string, string> ReadOptionValues()
        {
            Dictionary<string, string> values = new Dictionary<string, string>();
            for (int i = 0; i < _optionPanels.Count; i++)
            {
                _optionPanels[i].ReadInto(values);
            }
            return values;
        }

        /// <summary>
        /// Collects the editor values, validates them through the shared parser, and
        /// on success fires the callbacks and closes. On any validation error the
        /// window stays open and shows the first problem.
        /// </summary>
        private void OnSaveClicked(object? sender, RoutedEventArgs e)
        {
            Dictionary<string, string> values = ReadOptionValues();

            // Validate against the declarations (same path the apply step uses).
            MachineOptionParser.BuildArgs(_machineType, values, out IReadOnlyList<string> errors);
            if (errors.Count > 0)
            {
                _status.Foreground = Themes.ThemeBrushes.Error;
                _status.Text = errors[0];
                return;
            }

            // Every serial port of the card list is checked the same way as the machine's own
            // setting for it, so a telnet server with no port number is not saved.
            if (_cards != null)
            {
                _cards.SerialPorts.Capture();
                string? portError = _cards.SerialPorts.FindError(_machineType) ?? _cards.Network.FindError();
                if (portError != null)
                {
                    _status.Foreground = Themes.ThemeBrushes.Error;
                    _status.Text = portError;
                    return;
                }
            }

            // The shared serial server's lines go into the startup script before anything else is
            // saved and before the callbacks that reboot the machine (the restart runs the script).
            // Save checks the settings first: a problem, or a script that cannot be written, keeps
            // the window open with nothing else saved.
            if (_sharedServer != null && !_sharedServer.Read().Save(_sharedServerScript, _sharedServerMachineName, out string? scriptProblem))
            {
                _status.Foreground = Themes.ThemeBrushes.Error;
                _status.Text = "Shared serial server: " + scriptProblem;
                return;
            }

            // The Sound section's lines go into the same startup script, for the same reason.
            if (_hostAudio != null && !_hostAudio.Read().Save(_hostAudioScript, _hostAudioMachineName, out string? audioProblem))
            {
                _status.Foreground = Themes.ThemeBrushes.Error;
                _status.Text = "Sound: " + audioProblem;
                return;
            }

            // Drop empty entries so we persist only real overrides.
            Dictionary<string, string> trimmed = new Dictionary<string, string>();
            for (int i = 0; i < _options.Count; i++)
            {
                string name = _options[i].Name;
                if (values.TryGetValue(name, out string? v) && !string.IsNullOrWhiteSpace(v)) trimmed[name] = v;
            }

            // A setup loaded into the window goes in use first, so the pages' settings are
            // written into it and the restart builds the machine from it.
            if (_pendingSetup != null && _onSetupChosen != null && !_onSetupChosen(_pendingSetup))
            {
                _status.Foreground = Themes.ThemeBrushes.Error;
                _status.Text = "The setup '" + _pendingSetup + "' could not be put in use.";
                return;
            }

            // The printer settings first: the options and cards callbacks reboot the machine, and
            // the reboot applies the saved printer settings.
            if (_printers != null)
            {
                _onPrintersSaved?.Invoke(_printers.Read());
            }
            if (_controllers != null && _controllers.PortCount > 0)
            {
                _onControllersSaved?.Invoke(_controllers.Read(), _controllers.KeyboardJoystick);
            }

            if (_cards != null)
            {
                _onCardsSaved?.Invoke(trimmed, _cards.ToEntries());
            }
            else
            {
                _onSaved?.Invoke(trimmed);
            }
            Close();
        }

        /// <summary>
        /// The options with the ones the card list replaces left out.
        /// </summary>
        private static IReadOnlyList<MachineOptionDescriptor> WithoutCoveredOptions(
            IReadOnlyList<MachineOptionDescriptor> options, IReadOnlyList<string> covered)
        {
            List<MachineOptionDescriptor> kept = new List<MachineOptionDescriptor>(options.Count);
            for (int i = 0; i < options.Count; i++)
            {
                bool isCovered = false;
                for (int c = 0; c < covered.Count && !isCovered; c++)
                {
                    isCovered = string.Equals(options[i].Name, covered[c], StringComparison.OrdinalIgnoreCase);
                }
                if (!isCovered)
                {
                    kept.Add(options[i]);
                }
            }
            return kept;
        }

        /// <summary>
        /// The option of a name, or null when the machine declares none.
        /// </summary>
        private static MachineOptionDescriptor? FindOption(IReadOnlyList<MachineOptionDescriptor> options, string name)
        {
            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return options[i];
                }
            }
            return null;
        }

        // ── Nested types ──

        /// <summary>
        /// The pages of the window.
        /// </summary>
        private enum Page
        {
            /// <summary>The options with no page of their own.</summary>
            General,

            /// <summary>The card list.</summary>
            Cards,

            /// <summary>Serial ports and other connections.</summary>
            Ports,

            /// <summary>The printers.</summary>
            Printers,

            /// <summary>Joysticks, paddles and the mouse.</summary>
            Controllers,

            /// <summary>Disks, cartridges and SD cards.</summary>
            Media,

            /// <summary>The saved setups of the board.</summary>
            Setups,

            /// <summary>Everything as an .ini script.</summary>
            Ini,
        }

        /// <summary>
        /// One page: which page it is, its tab, and the body the page's panels go in.
        /// </summary>
        private sealed class PageHost
        {
            public PageHost(Page kind, TabItem item, StackPanel body)
            {
                Kind = kind;
                Item = item;
                Body = body;
            }

            /// <summary>Which page it is.</summary>
            public Page Kind { get; }

            /// <summary>The page's tab.</summary>
            public TabItem Item { get; }

            /// <summary>The page's body (unused for the .ini page).</summary>
            public StackPanel Body { get; }
        }
    }
}
