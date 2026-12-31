//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Network;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// The one way every host starts a machine with its saved settings: the setup in use of its
    /// board gives the options, cards, printers, controllers, port connections, cartridge and
    /// disks, and they are all in place before the machine's CPU runs.
    /// </summary>
    /// <remarks>
    /// <para>Used by the desktop app and by <c>retrocore-cli</c> through the shared machine
    /// commands (<see cref="IMachineSavedSettings"/>), so both programs start a machine the same
    /// way. Until 2026-11-18 this work was done by the desktop app's main window only, and
    /// <c>retrocore-cli</c> started every machine with no saved settings at all.</para>
    /// <para>The host gives the parts that are its own: where the settings live
    /// (<see cref="Store"/>), how work reaches the machine's thread (<see cref="RunOnMachine"/>),
    /// how options reach the machine (<see cref="ApplyOptions"/>), and its printer and controller
    /// keepers. With no <see cref="Store"/> nothing is applied, so a host or a test with no
    /// settings of its own starts machines as they are built.</para>
    /// <para>Design: <c>src/docs/architecture/machine-setups-design.md</c>.</para>
    /// </remarks>
    public sealed class MachineStartSettings : IMachineSavedSettings
    {
        /// <summary>The printer keeper the host owns; it is detached by the host when a machine goes.</summary>
        private readonly PrinterSettingsKeeper _printers;

        /// <summary>The controller keeper the host owns; it is detached by the host when a machine goes.</summary>
        private readonly ControllerSettingsKeeper _controllers;

        /// <summary>The notes of the last <see cref="ApplyToAttached"/>.</summary>
        private readonly List<string> _lastNotes = new List<string>();

        /// <summary>The notes of <see cref="_lastNotes"/> about a disk the machine did not take.</summary>
        private readonly List<string> _lastDiskProblems = new List<string>();

        /// <summary>The machine the last <see cref="ApplyToAttached"/> was for (the one running).</summary>
        private object? _applied;

        /// <summary>The machine that was given arguments beside its saved settings, or null.</summary>
        private object? _givenTo;

        /// <summary>The options among those arguments, by name.</summary>
        private readonly Dictionary<string, string> _givenOptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Those arguments that are no option of the machine, as given.</summary>
        private readonly List<string> _givenOthers = new List<string>();

        /// <summary>
        /// Creates the start settings with the host's printer and controller keepers.
        /// </summary>
        /// <param name="printers">
        /// The keeper that sets up the machine's printer ports, now and for ports that come later.
        /// </param>
        /// <param name="controllers">
        /// The keeper that sets up the machine's controller ports, now and for ports that come later.
        /// </param>
        public MachineStartSettings(PrinterSettingsKeeper printers, ControllerSettingsKeeper controllers)
        {
            _printers = printers ?? throw new ArgumentNullException(nameof(printers));
            _controllers = controllers ?? throw new ArgumentNullException(nameof(controllers));
        }

        /// <summary>
        /// A piece of work on the machine, run where the host's machine thread allows it.
        /// </summary>
        public delegate void MachineWork();

        /// <summary>
        /// Runs a piece of work on the machine, serialized with the machine's own running.
        /// </summary>
        /// <param name="work">The work.</param>
        public delegate void MachineWorkRunner(MachineWork work);

        /// <summary>
        /// Gives a machine its saved option arguments.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="args">The <c>--name=value</c> arguments.</param>
        /// <param name="refused">Gets the machine's own words when it refused an option, else null.</param>
        public delegate void MachineOptionsApplier(MachineBase machine, string[] args, out string? refused);

        /// <summary>
        /// Gives a board's older controller choices as settings, for a board that has none saved.
        /// </summary>
        /// <param name="board">The board.</param>
        /// <param name="ports">The machine's controller ports.</param>
        /// <returns>The settings, or null.</returns>
        public delegate List<ControllerPortSettings>? OlderControllerSettings(MachineConfigKey board, ControllerPortList ports);

        /// <summary>
        /// Gets or sets where the saved settings and setups live, or null when this host keeps none
        /// (nothing is then applied and no setup can be used).
        /// </summary>
        /// <value>The settings store.</value>
        public MachineConfigStore? Store { get; set; }

        /// <summary>
        /// Gets or sets how work reaches the machine's thread; null runs it at once on the calling
        /// thread (a host whose commands and machine share one thread, such as <c>retrocore-cli</c>).
        /// </summary>
        /// <value>The runner.</value>
        public MachineWorkRunner? RunOnMachine { get; set; }

        /// <summary>
        /// Gets or sets how saved options reach the machine; null uses <see cref="ApplyOptionsDirectly"/>
        /// on the machine's thread (<see cref="RunOnMachine"/>). A host's applier is called as it
        /// is and reaches the machine's thread itself.
        /// </summary>
        /// <value>The applier.</value>
        public MachineOptionsApplier? ApplyOptions { get; set; }

        /// <summary>
        /// Gets or sets where a board with no saved controller settings finds older ones (the
        /// desktop app's old Joysticks window choices), or null for none.
        /// </summary>
        /// <value>The source.</value>
        public OlderControllerSettings? OlderControllers { get; set; }

        /// <summary>
        /// Gets the notes the last start gave, in plain words (an image not on disk, a refused option).
        /// </summary>
        /// <value>The lines, oldest first.</value>
        public IReadOnlyList<string> LastNotes
        {
            get { return _lastNotes; }
        }

        /// <summary>
        /// Gets the notes of the last start about disks that did not go into their drive, most often
        /// because another program writes to them. A host with a window keeps them in sight until they
        /// are read: the machine runs with an empty drive.
        /// </summary>
        /// <value>The lines, oldest first; each is in <see cref="LastNotes"/> too.</value>
        public IReadOnlyList<string> LastDiskProblems
        {
            get { return _lastDiskProblems; }
        }

        /// <summary>
        /// Gets the settings key of a machine: its folder and its board id.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="entry">Its board, or null.</param>
        /// <returns>The key; not valid when the machine has no folder or id.</returns>
        public static MachineConfigKey KeyFor(object machine, MachineCatalogueEntry? entry)
        {
            if (machine == null) return default;
            // Folder AND board: several boards share a folder because they share ROMs and disk
            // images (every Macintosh uses "Macintosh"); see MachineConfigKey.
            string folder = RetroCorePaths.GetMachineFolderName(machine.GetType());
            string? id = entry?.Id;
            if (string.IsNullOrEmpty(id))
            {
                MachineAttribute? described = machine is MachineBase mb ? mb.GetDescription() : null;
                id = described != null && !string.IsNullOrEmpty(described.Id) ? described.Id : machine.GetType().Name;
            }
            return new MachineConfigKey(folder, id!);
        }

        /// <summary>
        /// Gets the settings key of a board from its catalogue entry, before its machine is built.
        /// </summary>
        /// <param name="entry">The board.</param>
        /// <returns>The key.</returns>
        public static MachineConfigKey KeyFor(MachineCatalogueEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            string folder = entry.FolderName;
            if (string.IsNullOrWhiteSpace(folder))
            {
                Type? type = FindLoadedType(entry.MachineTypeFullName);
                folder = type != null ? RetroCorePaths.GetMachineFolderName(type) : entry.Id;
            }
            return new MachineConfigKey(folder, entry.Id);
        }

        /// <summary>
        /// Gives the options to a machine the plain way: the host display options, then the
        /// machine's own <see cref="IConfigurableMachine.ConfigureFromArgs"/>.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="args">The <c>--name=value</c> arguments.</param>
        /// <param name="refused">Gets the machine's own words when it refused an option, else null.</param>
        public static void ApplyOptionsDirectly(MachineBase machine, string[] args, out string? refused)
        {
            refused = null;
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            machine.ApplyHostDisplayOptions(args);
            if (machine is IConfigurableMachine configurable)
            {
                // A machine may REFUSE an option (the Macintosh 512K refuses floppy=patched-rom);
                // that is its answer, not a fault in the program.
                try
                {
                    configurable.ConfigureFromArgs(args);
                }
                catch (ArgumentException ex)
                {
                    refused = ex.Message;
                }
                catch (InvalidOperationException ex)
                {
                    refused = ex.Message;
                }
            }
        }

        /// <summary>
        /// Says which folder a machine keeps its battery-backed memory in: that of the setup it was
        /// built with. Give this to <see cref="MachineBase.NvramDirectoryForProgram"/>.
        /// </summary>
        /// <param name="machine">The machine asking, possibly still in its constructor.</param>
        /// <returns>The folder, or null for the machine home's Nvram folder.</returns>
        public string? NvramFolderFor(MachineBase machine)
        {
            MachineConfigStore? store = Store;
            if (store == null || machine == null) return null;
            MachineAttribute? described = machine.GetDescription();
            if (described == null || string.IsNullOrEmpty(described.Id)) return null;
            MachineConfigKey key = new MachineConfigKey(RetroCorePaths.GetMachineFolderName(machine.GetType()), described.Id);
            return store.Setups.NvramFolderOf(key, machine);
        }

        /// <summary>
        /// Lets go of the machine that was started: its printer and controller ports are no longer
        /// looked after. A host calls this when the machine goes (the desktop app does the same
        /// on its engine thread through its own keepers).
        /// </summary>
        public void LetGo()
        {
            _printers.Detach();
            _controllers.Detach();
            _applied = null;
            ForgetGiven(null);
        }

        /// <inheritdoc/>
        public void RememberGivenArguments(object machine, string[] args)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            if (args == null) throw new ArgumentNullException(nameof(args));
            if (!ReferenceEquals(machine, _givenTo)) ForgetGiven(machine);
            Dictionary<string, string> options = MachineOptionParser.ReadArgs(machine.GetType(), args);
            Dictionary<string, string>.Enumerator e = options.GetEnumerator();
            while (e.MoveNext()) _givenOptions[e.Current.Key] = e.Current.Value;
            for (int i = 0; i < args.Length; i++)
            {
                int equals = args[i].IndexOf('=');
                bool isOption = equals > 2 && args[i].StartsWith("--", StringComparison.Ordinal)
                    && options.ContainsKey(args[i].Substring(2, equals - 2));
                if (!isOption && !_givenOthers.Contains(args[i])) _givenOthers.Add(args[i]);
            }
        }

        /// <summary>
        /// Puts the options a machine was given beside its saved settings over the saved ones, so that
        /// they are what the machine runs with.
        /// </summary>
        /// <param name="machine">The machine; one that was given nothing leaves the options alone.</param>
        /// <param name="options">The saved options by name; changed in place.</param>
        /// <returns>The options that changed, one <c>name = value</c> each.</returns>
        public List<string> PutGivenOptionsOver(object machine, Dictionary<string, string> options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            List<string> changed = new List<string>();
            if (!ReferenceEquals(machine, _givenTo)) return changed;
            Dictionary<string, string>.Enumerator e = _givenOptions.GetEnumerator();
            while (e.MoveNext())
            {
                if (options.TryGetValue(e.Current.Key, out string? saved) && saved == e.Current.Value) continue;
                options[e.Current.Key] = e.Current.Value;
                changed.Add(e.Current.Key + " = " + e.Current.Value.Replace(MachineOptionParser.RepeatableSeparator.ToString(), ", "));
            }
            return changed;
        }

        /// <summary>
        /// Gets the options a machine runs with: the saved ones, over them those given at the start, over
        /// them the network, which a <c>net.*</c> command can have changed since.
        /// </summary>
        /// <param name="running">The machine, or null for the saved options only.</param>
        /// <param name="store">The saved settings.</param>
        /// <param name="key">The machine's board.</param>
        /// <param name="changed">Gets the options that differ from the saved ones, one <c>name = value</c> each.</param>
        /// <returns>A new list of the options by name.</returns>
        public Dictionary<string, string> RunningOptions(object? running, MachineConfigStore store, MachineConfigKey key, out List<string> changed)
        {
            Dictionary<string, string> options = new Dictionary<string, string>(store.GetMachineOptions(key), StringComparer.OrdinalIgnoreCase);
            changed = new List<string>();
            if (running is MachineBase machine)
            {
                changed = PutGivenOptionsOver(machine, options);
                List<string> network = HostNetworkOptions.PutRunningOver(machine, options);
                for (int i = 0; i < network.Count; i++)
                {
                    string name = network[i].Substring(0, network[i].IndexOf(" = ", StringComparison.Ordinal) + 3);
                    for (int c = changed.Count - 1; c >= 0; c--)
                    {
                        if (changed[c].StartsWith(name, StringComparison.OrdinalIgnoreCase)) changed.RemoveAt(c);
                    }
                    changed.Add(network[i]);
                }
            }
            return options;
        }

        /// <summary>
        /// Puts what a machine runs with and the settings do not hold into the settings, before a setup is
        /// saved: options given at the start, a network set with a <c>net.*</c> command and printers set up
        /// with <c>machine.print.setup</c>.
        /// </summary>
        /// <param name="running">The machine, or null.</param>
        /// <param name="store">The settings.</param>
        /// <param name="key">The machine's board.</param>
        /// <returns>What changed, one line each, for the user.</returns>
        public List<string> TakeRunning(object? running, MachineConfigStore store, MachineConfigKey key)
        {
            if (running is not MachineBase machine) return new List<string>();
            Dictionary<string, string> options = RunningOptions(machine, store, key, out List<string> changed);
            if (changed.Count > 0) store.SetMachineOptions(key, options);
            List<PrinterPortSettings>? printers = PrinterPortSettings.PutRunningOver(machine, store.GetMachinePrinters(key), out List<string> changedPrinters);
            if (changedPrinters.Count > 0) store.SetMachinePrinters(key, printers);
            changed.AddRange(changedPrinters);
            ForgetGivenOptions();
            return changed;
        }

        /// <summary>
        /// Gets the arguments a machine was given that no setup can hold, because they are no option of it.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <returns>The arguments as given; empty when there are none.</returns>
        public IReadOnlyList<string> GivenWithoutAnOption(object machine)
        {
            return ReferenceEquals(machine, _givenTo) ? _givenOthers : Array.Empty<string>();
        }

        /// <summary>
        /// Gives a running machine arguments, on the machine's own thread, as the start does.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="args">The arguments.</param>
        /// <param name="refused">The machine's own words when it refused one, or null.</param>
        public void Apply(MachineBase machine, string[] args, out string? refused)
        {
            if (ApplyOptions != null)
            {
                // The host's own applier reaches the machine's thread itself (the desktop app's
                // also refreshes its screens, which must not happen inside the engine lock).
                ApplyOptions(machine, args, out refused);
                return;
            }
            string? answer = null;
            Run(() => ApplyOptionsDirectly(machine, args, out answer));
            refused = answer;
        }

        /// <summary>
        /// Forgets the options a machine was given, once they are in the settings: a later change of the
        /// settings must win over them.
        /// </summary>
        public void ForgetGivenOptions()
        {
            _givenOptions.Clear();
        }

        private void ForgetGiven(object? next)
        {
            _givenTo = next;
            _givenOptions.Clear();
            _givenOthers.Clear();
        }

        /// <inheritdoc/>
        public bool UseSetup(MachineCatalogueEntry entry, string setupName, bool discardChanges, out string? problem)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            MachineConfigStore? store = Store;
            if (store == null)
            {
                problem = "This program keeps no saved settings, so it has no setups.";
                return false;
            }
            MachineConfigKey key = KeyFor(entry);
            if (string.IsNullOrWhiteSpace(setupName))
            {
                problem = "Name the setup to use: machine.setup.list shows the setups of " + entry.Id + ".";
                return false;
            }
            if (!HasSetup(store, key, setupName))
            {
                problem = NoSuchSetup(store, key, setupName);
                return false;
            }
            if (!discardChanges && store.HasUnsavedChanges(key)
                && !string.Equals(store.CurrentSetupName(key), setupName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                problem = "The setup '" + store.CurrentSetupName(key) + "' of " + key.MachineId + " has changes that are not saved. "
                    + "Save them with machine.setup.save, or throw them away with machine.setup.load \"" + setupName.Trim() + "\" --discard.";
                return false;
            }
            // The machine running now keeps its own setup's BIOS settings; those of this setup go in
            // when the next machine is built.
            return store.LoadSetup(key, setupName, out problem, nvramWhenNextMachineIsBuilt: true);
        }

        /// <summary>
        /// Writes the battery-backed memory of the machine started last into its setup now, on the
        /// machine's thread. Done before a setup is saved, so a new setup made from the running
        /// machine gets the BIOS settings as they are.
        /// </summary>
        public void FlushRunningNvram()
        {
            if (_applied is MachineBase running)
            {
                Run(() => running.SaveNonVolatileMemory(force: true));
            }
        }

        /// <inheritdoc/>
        public void SaveBatteryMemory()
        {
            // Only what changed: a second program with the same setup may have saved since.
            if (_applied is MachineBase running)
            {
                Run(() => running.SaveNonVolatileMemory());
            }
        }

        /// <inheritdoc/>
        public bool KeepDisk(object machine, MachineCatalogueEntry? entry, string slotId, int unit, string? path, bool readOnly, string? deviceType, string? driveModel)
        {
            MachineConfigKey key = KeyFor(machine, entry);
            if (Store == null || !key.IsValid) return false;
            Store.RecordMount(key, slotId, unit, path, readOnly, deviceType, driveModel);
            return true;
        }

        /// <inheritdoc/>
        public void ApplyToAttached(object machine, MachineCatalogueEntry? entry, List<string> notes)
        {
            if (notes == null) throw new ArgumentNullException(nameof(notes));
            _lastNotes.Clear();
            _lastDiskProblems.Clear();
            _applied = machine;
            MachineConfigStore? store = Store;
            if (store == null || machine is not MachineBase running) return;
            MachineConfigKey key = KeyFor(machine, entry);
            if (!key.IsValid) return;
            // The setups compare battery-backed settings without this machine's clock ticking in
            // them (both hosts start machines through here).
            store.Setups.SetClockBits(key, running.ClearNvramClockBits);

            // In this order, as the desktop app always did: the options fit the cards, the cards
            // decide which printer ports and game ports there are, and the disks go in last, into
            // the drives the cards made.
            ApplyOptionsAndCards(store, key, running, _lastNotes);
            if (running.Cpu?.GeneratedCodeProblem is string slower) _lastNotes.Add(slower);
            ApplyPrinters(store, key, running, _lastNotes);
            ApplyControllers(store, key, running, _lastNotes);
            ApplyPortConnections(store, key, running);
            PutMediaIn(store, key, running, _lastNotes);
            notes.AddRange(_lastNotes);
        }

        /// <inheritdoc/>
        public void RecordCartridge(object machine, MachineCatalogueEntry? entry, string? path)
        {
            Store?.SetMachineCartridge(KeyFor(machine, entry), path);
        }

        /// <summary>
        /// Gives the machine its saved options and, for a board with ISA slots, its saved card list
        /// (older card settings are turned into cards once and saved as the card list).
        /// </summary>
        private void ApplyOptionsAndCards(MachineConfigStore store, MachineConfigKey key, MachineBase machine, List<string> notes)
        {
            Dictionary<string, string> saved = store.GetMachineOptions(key);
            global::RetroCore.Buses.Isa.IIsaCardMachine? cardMachine = machine as global::RetroCore.Buses.Isa.IIsaCardMachine;
            List<global::RetroCore.Buses.Isa.IsaSlotEntry>? savedCards = cardMachine != null ? store.GetMachineIsaSlots(key) : null;
            if (cardMachine != null)
            {
                // The slots are the only place that says which cards are fitted (2026-11-18).
                List<string> left = new List<string>();
                if (store.TakeOldCardSettings(key, cardMachine, left))
                {
                    saved = store.GetMachineOptions(key);
                    savedCards = store.GetMachineIsaSlots(key);
                }
                if (left.Count > 0)
                {
                    notes.Add("The older card settings became cards in slots, but not all fitted: " + string.Join(" ", left));
                }
            }
            if (saved.Count == 0 && savedCards == null) return;

            IReadOnlyList<string> unknown = MachineOptionParser.UnknownNames(machine.GetType(), saved);
            for (int i = 0; i < unknown.Count; i++)
            {
                RetroCore.Common.Logger.Log($"[{key.MachineId}] the saved setting {unknown[i]}={saved[unknown[i]]} is left out: this machine has no such option",
                    RetroCore.Common.Logger.LogLevel.Warning);
            }
            string[] args = MachineOptionParser.BuildArgs(machine.GetType(), saved, out IReadOnlyList<string> _);
            if (savedCards != null && cardMachine != null)
            {
                List<string> problems = new List<string>();
                // With the version the list was saved in: since 2026-11-18 a saved list is kept
                // exactly as saved, with any number of disk cards.
                string[] cardArgs = global::RetroCore.Buses.Isa.IsaCardSetup.ArgsForSaved(cardMachine, savedCards,
                    store.GetMachineIsaSlotsVersion(key), problems);
                string[] all = new string[args.Length + cardArgs.Length];
                Array.Copy(args, all, args.Length);
                Array.Copy(cardArgs, 0, all, args.Length, cardArgs.Length);
                args = all;
                if (problems.Count > 0)
                {
                    notes.Add("Part of the saved card list could not be read: " + problems[0]);
                }
            }
            if (args.Length == 0) return;

            Apply(machine, args, out string? refused);
            if (refused != null)
            {
                notes.Add("The machine refused a saved option: " + refused);
                RetroCore.Common.Logger.Log("[" + machine.GetType().Name + "] refused a saved option: " + refused,
                    RetroCore.Common.Logger.LogLevel.Error);
            }
            if (machine.Ethernet.HostNetworkProblem != null)
            {
                notes.Add(machine.Ethernet.HostNetworkProblem);
            }
        }

        /// <summary>
        /// Sets up the machine's printer ports from the saved printer settings, now and for ports
        /// that come later. A machine with none saved is still looked after, so its print jobs end
        /// when it stops.
        /// </summary>
        private void ApplyPrinters(MachineConfigStore store, MachineConfigKey key, MachineBase machine, List<string> notes)
        {
            List<PrinterPortSettings>? saved = store.GetMachinePrinters(key);
            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            List<string> problems = new List<string>();
            Run(() => _printers.Attach(machine, saved, catalogue, problems));
            if (problems.Count > 0)
            {
                notes.Add("Printer settings: " + problems[0]);
            }
        }

        /// <summary>
        /// Sets up the machine's controller ports from the saved controller settings (or the older
        /// choices, see <see cref="OlderControllers"/>), now and for ports that come later.
        /// </summary>
        private void ApplyControllers(MachineConfigStore store, MachineConfigKey key, MachineBase machine, List<string> notes)
        {
            List<ControllerPortSettings>? saved = store.GetMachineControllers(key);
            if (saved == null && OlderControllers != null)
            {
                saved = OlderControllers(key, machine.ControllerPorts);
            }
            bool? keyboard = store.GetMachineKeyboardJoystick(key);
            List<string> problems = new List<string>();
            Run(() => _controllers.Attach(machine, saved, keyboard, problems));
            if (problems.Count > 0)
            {
                notes.Add("Controller settings: " + problems[0]);
            }
        }

        /// <summary>
        /// Connects each console port to what it was saved as, for the connections marked to
        /// connect on start.
        /// </summary>
        private static void ApplyPortConnections(MachineConfigStore store, MachineConfigKey key, MachineBase machine)
        {
            Dictionary<string, Console.PortBinding> saved = store.GetMachinePorts(key);
            if (saved.Count == 0) return;
            Console.ConsoleTransportRegistry registry = new Console.ConsoleTransportRegistry();
            Dictionary<string, Console.PortBinding>.Enumerator e = saved.GetEnumerator();
            while (e.MoveNext())
            {
                Console.PortBinding binding = e.Current.Value;
                if (binding == null || !binding.AutoAttach || !binding.IsConnected) continue;
                if (!binding.Validate(out string? error))
                {
                    RetroCore.Common.Logger.Log("[Ports] " + e.Current.Key + ": " + error, RetroCore.Common.Logger.LogLevel.Warning);
                    continue;
                }
                try
                {
                    string spec = binding.ToSpec();
                    machine.CharacterDevices.Attach(e.Current.Key, registry.Build(spec, machine.CharacterDevices), spec);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is IOException || ex is System.Net.Sockets.SocketException || ex is UnauthorizedAccessException)
                {
                    RetroCore.Common.Logger.Log("[Ports] " + e.Current.Key + ": " + ex.Message, RetroCore.Common.Logger.LogLevel.Warning);
                }
            }
        }

        /// <summary>
        /// Puts back the cartridge, the machine's own saved state and the disks of the setup in
        /// use. An image that is not on disk leaves its drive empty, keeps its name in the setup,
        /// and is named in a note.
        /// </summary>
        private void PutMediaIn(MachineConfigStore store, MachineConfigKey key, MachineBase machine, List<string> notes)
        {
            MachineConfig config = store.GetMachine(key);

            // Cartridge first: inserting one cold-resets the machine, which would undo a disk's
            // loader state.
            if (machine is ICartridgeMachine cart && !string.IsNullOrEmpty(config.Cartridge) && File.Exists(config.Cartridge))
            {
                string cartPath = config.Cartridge!;
                Run(() => cart.InsertCartridgeFromFile(cartPath));
            }

            // The machine's own saved state (the IEC device map) BEFORE the disks: a declared
            // device (a 1571 at device 8) must exist before an image goes into it. Any later change
            // is kept in the running settings.
            DictionaryMachineState reader = new DictionaryMachineState(config.State);
            try
            {
                Run(() => machine.LoadPersistentState(reader));
            }
            catch (FileNotFoundException ex)
            {
                // A saved device that needs a ROM which is not installed (the genuine-ROM 1571
                // disk drive). The machine has put every other saved device back and left that
                // address as it was; the message names the device, the folder and the file names.
                // Said in a note, so the user knows why the drive of the setup is not there.
                notes.Add("Setup '" + store.CurrentSetupName(key) + "': " + ex.Message);
            }
            MachineConfigKey persistKey = key;
            machine.PersistentStateDirty += () => KeepMachineState(store, persistKey, machine);

            List<string> missing = MachineSetupStore.MissingImagesOf(config);
            if (missing.Count > 0)
            {
                notes.Add("Setup '" + store.CurrentSetupName(key) + "': " + Path.GetFileName(missing[0])
                    + " was not found in " + Path.GetDirectoryName(missing[0]) + ". The drive is empty."
                    + (missing.Count > 1 ? " (" + missing.Count + " images are missing.)" : string.Empty));
            }

            if (machine is IStorageMountable mountable && config.Storage?.Disks != null)
            {
                MountedImage[] disks = config.Storage.Disks;
                for (int i = 0; i < disks.Length; i++)
                {
                    MountedImage m = disks[i];
                    // A folder-as-disk mount points at a directory; MountFile takes both.
                    if (string.IsNullOrEmpty(m.Path) || !(File.Exists(m.Path) || Directory.Exists(m.Path))) continue;
                    MountedImage capture = m;
                    bool mounted = false;
                    string? problem = null;
                    // Both hosts' runners wait for the work (EngineHost and the desktop app use the engine's
                    // Invoke, which runs it on the calling thread), so the answer is ready after Run.
                    Run(() =>
                    {
                        mounted = mountable.MountFile(capture.SlotId, capture.Unit, capture.Path, capture.ReadOnly, capture.DeviceType, capture.DriveModel);
                        if (!mounted) problem = mountable.MediaProblem(capture.SlotId, capture.Unit, capture.Path);
                    });
                    if (!mounted)
                    {
                        // Said, not only logged: a machine started with no window otherwise boots with an empty
                        // drive and no reason (2026-12-10, a second Sun-3 on a disk another one was writing).
                        string text = "Setup '" + store.CurrentSetupName(key) + "': " + Path.GetFileName(capture.Path)
                            + " was not mounted in " + capture.SlotId + " unit " + capture.Unit.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + ". " + (problem ?? "The machine refused it; machine.slots shows the slot.") + " The drive is empty.";
                        notes.Add(text);
                        _lastDiskProblems.Add(text);
                        RetroCore.Common.Logger.Log("[" + machine.GetType().Name + "] " + text, RetroCore.Common.Logger.LogLevel.Error);
                    }
                }
            }
        }

        /// <summary>
        /// Copies a machine's own saved state into the running settings when it changes.
        /// </summary>
        private static void KeepMachineState(MachineConfigStore store, MachineConfigKey key, MachineBase machine)
        {
            DictionaryMachineState writer = new DictionaryMachineState();
            machine.SavePersistentState(writer);
            MachineConfig config = store.GetMachine(key);
            if (writer.HasValues)
            {
                Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                IEnumerator<KeyValuePair<string, string>> e = writer.Values.GetEnumerator();
                while (e.MoveNext())
                {
                    map[e.Current.Key] = e.Current.Value;
                }
                config.State = map;
            }
            else
            {
                config.State = null;
            }
            store.MarkChanged(key);
        }

        /// <summary>
        /// Whether a board has a setup of a name.
        /// </summary>
        private static bool HasSetup(MachineConfigStore store, MachineConfigKey key, string name)
        {
            List<MachineSetupInfo> setups = store.Setups.List(key);
            for (int i = 0; i < setups.Count; i++)
            {
                if (string.Equals(setups[i].Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// The message for a setup name a board does not have, naming the board and its setups.
        /// </summary>
        /// <param name="store">The settings.</param>
        /// <param name="key">The board searched.</param>
        /// <param name="name">The name asked for.</param>
        /// <returns>The message.</returns>
        internal static string NoSuchSetup(MachineConfigStore store, MachineConfigKey key, string name)
        {
            List<MachineSetupInfo> setups = store.Setups.List(key);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("The board ").Append(key.MachineId).Append(" has no setup called '").Append(name.Trim()).Append("'.");
            if (setups.Count > 0)
            {
                sb.Append(" Its setups: ");
                for (int i = 0; i < setups.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append('\'').Append(setups[i].Name).Append('\'');
                }
                sb.Append('.');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Finds a loaded type by its full name.
        /// </summary>
        private static Type? FindLoadedType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            System.Reflection.Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                Type? t = loaded[i].GetType(fullName, throwOnError: false);
                if (t != null) return t;
            }
            return null;
        }

        /// <summary>
        /// Runs work on the machine's thread (or at once when the host gave no runner).
        /// </summary>
        private void Run(MachineWork work)
        {
            MachineWorkRunner? runner = RunOnMachine;
            if (runner != null)
            {
                runner(work);
            }
            else
            {
                work();
            }
        }
    }
}
