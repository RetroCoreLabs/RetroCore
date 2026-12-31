//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// Loads and saves the settings of each machine model: options, cards, ports, printers,
    /// controllers, mounted disks, cartridge, Econet and the machine's own saved state.
    /// </summary>
    /// <remarks>
    /// <para>This is the machine half of the settings code. It used to live inside the Avalonia
    /// program (<c>RetroCoreConfigService</c>), where the command-line program and the unit tests
    /// could not reach it; it was moved here on 2026-11-18, unchanged, so machine setups can be
    /// used by every host (see <c>src/docs/architecture/machine-setups-design.md</c>).
    /// The window program's own settings (window size, theme, favourites) stay in that program.</para>
    /// <para>All file work is best-effort and never throws: a missing or broken file reads as
    /// default settings, because settings must never stop a machine from starting.</para>
    /// </remarks>
    public sealed class MachineConfigStore
    {
        /// <summary>JSON options: indented, ignore nulls so files stay small.</summary>
        internal static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };

        /// <summary>The settings root; the machine folders sit under its Machines sub-folder.</summary>
        private readonly string _root;

        /// <summary>
        /// The running settings of each model, keyed by <see cref="MachineConfigKey.CacheKey"/>: the
        /// setup in use as loaded, with every change made since. Written to the setup only by
        /// <see cref="SaveSetup"/>, <see cref="SaveSetupOver"/> or <see cref="SaveSetupAs"/>.
        /// </summary>
        private readonly Dictionary<string, MachineConfig> _machineCache = new Dictionary<string, MachineConfig>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The models whose running settings were changed and not saved, by cache key.</summary>
        private readonly HashSet<string> _changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The saved setups of each model, on disk.</summary>
        private readonly MachineSetupStore _setups;

        /// <summary>
        /// Creates the store over a settings root.
        /// </summary>
        /// <param name="root">
        /// The settings root (<see cref="RetroCorePaths.GetRoot"/> in the programs, a temporary
        /// folder in tests).
        /// </param>
        public MachineConfigStore(string root)
        {
            if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("A settings root is required.", nameof(root));
            RefuseIfUserFolder(root);
            _root = root;
            _setups = new MachineSetupStore(root);
        }

        /// <summary>
        /// Gets or sets the settings root for this process when nothing names one (no root given
        /// and no folders given to <see cref="RetroCorePaths.UseFolders"/>), or null for the user's own folder. A test run sets it to
        /// a temporary folder, so a test that builds the program's main window or settings
        /// service without a root of its own never writes the user's settings.
        /// </summary>
        public static string? RootForThisProcess { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether settings in the user's own folder
        /// (<see cref="RetroCorePaths.GetPlatformRoot"/>) are refused: a store or a settings root
        /// for that folder then throws instead. A test run sets it, so a test that would read or
        /// write the user's settings fails loudly.
        /// </summary>
        public static bool RefuseUserSettingsFolder { get; set; }

        /// <summary>
        /// Resolves the root of the machine settings (they sit in each machine's folder under
        /// <c>Machines</c>, beside its data): the one given, else the data root given to
        /// <see cref="RetroCorePaths.UseFolders"/> (the program's own, or a test's temporary one),
        /// else <see cref="RootForThisProcess"/>, else <see cref="RetroCorePaths.GetRoot"/>.
        /// </summary>
        /// <param name="rootOverride">The root to use, or null.</param>
        /// <returns>The root.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the root is the user's own folder and <see cref="RefuseUserSettingsFolder"/> is set.
        /// </exception>
        public static string ResolveRoot(string? rootOverride)
        {
            string root;
            if (!string.IsNullOrWhiteSpace(rootOverride))
            {
                root = rootOverride!;
            }
            else if (RetroCorePaths.HasGivenFolders)
            {
                // The program's data root (RetroCoreHome), or a test's own folders: they took the
                // place of the RETROCORE_ROOT environment variable on 2026-12-04.
                root = RetroCorePaths.GetRoot();
            }
            else
            {
                root = RootForThisProcess ?? RetroCorePaths.GetRoot();
            }
            RefuseIfUserFolder(root);
            return root;
        }

        /// <summary>
        /// Resolves the folder of the program-wide settings (config.json, preferences.txt): the root
        /// <see cref="ResolveRoot"/> chooses itself, as <see cref="RetroCorePaths.GetSettingsRoot"/>.
        /// </summary>
        /// <remarks>
        /// RetroCore keeps its own layout in the data root, with config.json at the top where it
        /// always was (Ronny, 2026-12-04: nothing is moved); the machine settings stay in each
        /// machine's folder. The same rule for every root, so a test that gives a root reads what the
        /// window wrote under it.
        /// </remarks>
        /// <param name="rootOverride">The root to use, or null.</param>
        /// <returns>The settings folder.</returns>
        public static string ResolveSettingsRoot(string? rootOverride)
        {
            return ResolveRoot(rootOverride);
        }

        /// <summary>
        /// Throws when settings would be read or written in the user's own folders while that is
        /// refused (<see cref="RefuseUserSettingsFolder"/>): the Documents folder
        /// (<see cref="RetroCorePaths.GetPlatformRoot"/>), the fixed folder and the data root as
        /// RetroFrame's <c>AppFolders</c> gives them (the data root is where the pointer file says),
        /// and the user's data root by the one rule of
        /// <see cref="RetroCorePaths.ResolveUserDataRoot()"/> (the folder the environment variable
        /// <c>RETROCORE_HOME</c> names, when it is set).
        /// </summary>
        /// <param name="root">The settings root about to be used.</param>
        public static void RefuseIfUserFolder(string root)
        {
            if (!RefuseUserSettingsFolder) return;
            string asked = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            // AppFolders.For reads the user's pointer file and makes nothing on disk. (Its one write is
            // moving a pointer left by a build of the morning of 2026-12-04 out of the hidden folder,
            // home.json, into the fixed folder; that build never ran on a PC with a real data root.)
            RetroFrame.Storage.AppFolders real = RetroFrame.Storage.AppFolders.For(RetroCoreHome.AppName);
            string[] users =
            {
                RetroCorePaths.GetPlatformRoot(),
                real.DefaultHome,
                real.Home,
                // The folder RETROCORE_HOME names is the user's data folder too (2026-12-26); without
                // the variable this is the same folder as real.Home or real.DefaultHome.
                RetroCorePaths.ResolveUserDataRoot(),
            };
            for (int i = 0; i < users.Length; i++)
            {
                string user = Path.GetFullPath(users[i]).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(user, asked, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "Settings in the user's own RetroCore folder (" + user + ") are refused in this process (a test run). "
                        + "Give the test a temporary root (TempRetroCoreRoot, or a root passed to the settings service).");
                }
            }
        }

        /// <summary>
        /// Gets the settings root this store reads and writes under.
        /// </summary>
        /// <value>
        /// The root folder; the machine folders sit under its Machines sub-folder.
        /// </value>
        public string Root
        {
            get { return _root; }
        }

        /// <summary>
        /// Gets the cached settings of one model, loading them on first request.
        /// </summary>
        /// <param name="machine">
        /// The model whose settings are wanted.
        /// </param>
        /// <returns>
        /// The settings (never <c>null</c>; fresh defaults when no file exists).
        /// </returns>
        public MachineConfig GetMachine(MachineConfigKey machine)
        {
            if (!machine.IsValid)
            {
                return new MachineConfig();
            }

            if (_machineCache.TryGetValue(machine.CacheKey, out MachineConfig? cached))
            {
                return cached;
            }

            // The settings of the setup in use; the first time, the model's older settings file
            // becomes the setup "Default" (MachineSetupStore.EnsureSetups).
            MachineConfig loaded = _setups.ReadSetup(machine, _setups.GetCurrentName(machine)) ?? new MachineConfig();
            _machineCache[machine.CacheKey] = loaded;
            return loaded;
        }

        /// <summary>
        /// Records that a model's running settings were changed (after changing the object
        /// <see cref="GetMachine"/> returned). The change is kept while the program runs and
        /// written to the setup only when the user saves it (Ronny's decision 2, 2026-11-18).
        /// </summary>
        /// <param name="machine">
        /// The model whose settings changed.
        /// </param>
        public void MarkChanged(MachineConfigKey machine)
        {
            if (!machine.IsValid)
            {
                return;
            }
            GetMachine(machine);
            _changed.Add(machine.CacheKey);
        }

        /// <summary>
        /// Takes back the mark <see cref="MarkChanged"/> left, keeping the running settings: for a
        /// host that wrote a setup's own settings back in another form (a settings window that
        /// writes default values the setup's file leaves out), which is nothing to save.
        /// </summary>
        /// <param name="machine">The model.</param>
        public void ForgetChangedMark(MachineConfigKey machine)
        {
            if (machine.IsValid) _changed.Remove(machine.CacheKey);
        }

        /// <summary>
        /// Gets the saved setups of each model, on disk.
        /// </summary>
        /// <value>
        /// The setups store, over the same root.
        /// </value>
        public MachineSetupStore Setups
        {
            get { return _setups; }
        }

        /// <summary>
        /// Whether a model has changes that are not saved into its setup: settings, cards, disks
        /// and so on changed since the setup was loaded or saved.
        /// </summary>
        /// <remarks>
        /// Battery-backed memory (BIOS settings, a clock's settings) never counts: it is saved into
        /// the setup by itself, as a real battery keeps it (Ronny, 2026-12-28).
        /// </remarks>
        /// <param name="machine">The model.</param>
        /// <returns>True when something would be lost by not saving.</returns>
        public bool HasUnsavedChanges(MachineConfigKey machine)
        {
            if (!machine.IsValid) return false;
            if (!_changed.Contains(machine.CacheKey)) return false;
            // Marked changed, but a window that saves every page sets values that may be the same
            // as the setup's: then nothing would be lost.
            MachineConfig? saved = _setups.ReadSetup(machine, _setups.GetCurrentName(machine));
            if (saved != null && string.Equals(Comparable(saved), Comparable(GetMachine(machine)), StringComparison.Ordinal))
            {
                _changed.Remove(machine.CacheKey);
                return false;
            }
            return true;
        }

        /// <summary>
        /// Gets the running settings of a model and its ROM choice, as text that is equal for two
        /// moments exactly when nothing a restart would pick up changed between them (the
        /// setup's name and description are left out).
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="withoutWindowPages">
        /// True to leave out what a settings window shows on its pages (options, cards,
        /// printers, controllers), for a caller that compares those another way.
        /// </param>
        /// <returns>The settings as JSON text.</returns>
        public string Snapshot(MachineConfigKey machine, bool withoutWindowPages = false)
        {
            MachineConfig copy = JsonSerializer.Deserialize<MachineConfig>(
                JsonSerializer.Serialize(GetMachine(machine), JsonOptions), JsonOptions) ?? new MachineConfig();
            if (withoutWindowPages)
            {
                copy.Options = null;
                copy.IsaSlots = null;
                copy.IsaSlotsVersion = null;
                copy.Printers = null;
                copy.Controllers = null;
                copy.KeyboardJoystick = null;
            }
            copy.Roms = _setups.CurrentRomChoice(machine);
            copy.Name = null;
            copy.Model = null;
            copy.Description = null;
            return Normalised(JsonSerializer.Serialize(copy, JsonOptions));
        }

        /// <summary>
        /// Gets the name of the setup in use for a model.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <returns>The name ("Default" for the first setup).</returns>
        public string CurrentSetupName(MachineConfigKey machine)
        {
            return _setups.GetCurrentName(machine);
        }

        /// <summary>
        /// Saves the running settings and battery-backed memory over the setup in use.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="problem">What went wrong, or null.</param>
        /// <returns>True when saved.</returns>
        public bool SaveSetup(MachineConfigKey machine, out string? problem)
        {
            return SaveSetupOver(machine, _setups.GetCurrentName(machine), out problem);
        }

        /// <summary>
        /// Saves the running settings and battery-backed memory over an existing setup, which
        /// becomes the setup in use.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="name">The setup to save over.</param>
        /// <param name="problem">What went wrong, or null.</param>
        /// <returns>True when saved.</returns>
        public bool SaveSetupOver(MachineConfigKey machine, string name, out string? problem)
        {
            if (!_setups.SaveOver(machine, name, GetMachine(machine), out problem)) return false;
            _changed.Remove(machine.CacheKey);
            return true;
        }

        /// <summary>
        /// Saves the running settings and battery-backed memory as a new setup, which becomes the
        /// setup in use. The network card address is kept (Ronny's decision 4).
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="name">The new setup's name.</param>
        /// <param name="problem">What went wrong, or null.</param>
        /// <returns>True when saved.</returns>
        public bool SaveSetupAs(MachineConfigKey machine, string name, out string? problem)
        {
            if (!_setups.SaveAs(machine, name, GetMachine(machine), out problem)) return false;
            _changed.Remove(machine.CacheKey);
            return true;
        }

        /// <summary>
        /// Makes a setup the one in use, dropping the running settings (the caller asks "save
        /// changes?" first and builds the machine again afterwards).
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="name">The setup to load.</param>
        /// <param name="problem">What went wrong, or null.</param>
        /// <param name="nvramWhenNextMachineIsBuilt">
        /// True to put the setup's battery-backed memory in place only when the next machine is
        /// built (<see cref="MachineSetupStore.Load"/>), for a program whose old machine still runs.
        /// </param>
        /// <returns>True when loaded.</returns>
        public bool LoadSetup(MachineConfigKey machine, string name, out string? problem, bool nvramWhenNextMachineIsBuilt = false)
        {
            if (!_setups.Load(machine, name, out problem, nvramWhenNextMachineIsBuilt)) return false;
            _machineCache.Remove(machine.CacheKey);
            _changed.Remove(machine.CacheKey);
            return true;
        }

        /// <summary>
        /// Throws the unsaved changes of a model away: its settings go back to what the setup in
        /// use holds. Battery-backed memory is always saved and stays as it is.
        /// </summary>
        /// <param name="machine">The model.</param>
        public void ThrowAwayChanges(MachineConfigKey machine)
        {
            if (!machine.IsValid) return;
            _machineCache.Remove(machine.CacheKey);
            _changed.Remove(machine.CacheKey);
        }

        /// <summary>
        /// Records the per-machine mounted-disk set (kept until the setup is saved).
        /// </summary>
        /// <param name="machine">
        /// The model whose settings to change.
        /// </param>
        /// <param name="disks">
        /// The full set of mounted images to keep, or an empty array when no disk is mounted.
        /// </param>
        public void SetMachineStorage(MachineConfigKey machine, MountedImage[] disks)
        {
            if (!machine.IsValid)
            {
                return;
            }

            MachineConfig config = GetMachine(machine);
            // Store null (not an empty array) when nothing is mounted, so the WhenWritingNull
            // policy drops the section from the file entirely.
            config.Storage = disks != null && disks.Length > 0
                ? new StorageConfig { Disks = disks }
                : null;
            MarkChanged(machine);
        }

        /// <summary>
        /// Records (or, when <paramref name="path"/> is null/empty, removes) one mounted image
        /// for a machine (kept until the setup is saved).
        /// </summary>
        /// <remarks>
        /// This is the "remembered until ejected" entry point: mounting a disk adds (or
        /// replaces) its slot+unit entry; ejecting (a null path) drops it. The host calls this
        /// whenever a drive's media changes, so the per-machine settings always say exactly
        /// what is currently mounted.
        /// </remarks>
        /// <param name="machine">
        /// The model whose settings to change.
        /// </param>
        /// <param name="slotId">The storage slot / controller id.</param>
        /// <param name="unit">The unit within the slot.</param>
        /// <param name="path">The mounted image/folder path, or <c>null</c> when ejected.</param>
        /// <param name="readOnly">Whether the image was mounted read-only.</param>
        /// <param name="deviceType">The device type the unit holds on a slot with device types (a SCSI target), else <c>null</c>.</param>
        /// <param name="driveModel">The drive model the unit is on a slot whose device types have drive models, else <c>null</c>.</param>
        public void RecordMount(MachineConfigKey machine, string slotId, int unit, string? path, bool readOnly, string? deviceType = null, string? driveModel = null)
        {
            if (!machine.IsValid)
            {
                return;
            }

            MountedImage[]? existing = GetMachine(machine).Storage?.Disks;
            SetMachineStorage(machine, UpsertMount(existing, slotId, unit, path, readOnly, deviceType, driveModel));
        }

        /// <summary>
        /// Pure upsert/remove over a mounted-image set: drops any prior entry for the same
        /// slot+unit, then re-adds it when <paramref name="path"/> is non-empty (a mount or
        /// remount) or leaves it removed when null/empty (an eject). The order of the other
        /// entries is preserved.
        /// </summary>
        /// <param name="existing">The current set (may be <c>null</c>).</param>
        /// <param name="slotId">The slot / controller id of the changed drive.</param>
        /// <param name="unit">The unit within the slot.</param>
        /// <param name="path">The new image path, or <c>null</c> / empty on eject.</param>
        /// <param name="readOnly">Whether the image is read-only.</param>
        /// <param name="deviceType">The device type the unit holds on a slot with device types, else <c>null</c>.</param>
        /// <param name="driveModel">The drive model the unit is on a slot whose device types have drive models, else <c>null</c>.</param>
        /// <returns>The updated set.</returns>
        public static MountedImage[] UpsertMount(MountedImage[]? existing, string slotId, int unit, string? path, bool readOnly, string? deviceType = null, string? driveModel = null)
        {
            List<MountedImage> next = new List<MountedImage>();
            if (existing != null)
            {
                for (int i = 0; i < existing.Length; i++)
                {
                    MountedImage m = existing[i];
                    if (!(string.Equals(m.SlotId, slotId, StringComparison.OrdinalIgnoreCase) && m.Unit == unit))
                    {
                        next.Add(m);
                    }
                }
            }

            if (!string.IsNullOrEmpty(path))
            {
                next.Add(new MountedImage { SlotId = slotId, Unit = unit, Path = path!, ReadOnly = readOnly, DeviceType = deviceType, DriveModel = driveModel });
            }

            return next.ToArray();
        }

        /// <summary>
        /// Records the per-machine inserted-cartridge path (kept until the setup is saved).
        /// </summary>
        /// <param name="machine">
        /// The model whose settings to change.
        /// </param>
        /// <param name="path">
        /// The inserted cartridge image path, or <c>null</c> when the slot is empty.
        /// </param>
        public void SetMachineCartridge(MachineConfigKey machine, string? path)
        {
            if (!machine.IsValid)
            {
                return;
            }

            MachineConfig config = GetMachine(machine);
            config.Cartridge = string.IsNullOrEmpty(path) ? null : path;
            MarkChanged(machine);
        }

        /// <summary>
        /// Returns the saved <c>[MachineOption]</c> choices for a machine, or an
        /// empty dictionary when none were saved.
        /// </summary>
        /// <param name="machine">
        /// The model whose settings are wanted.
        /// </param>
        /// <returns>
        /// The per-option chosen values (a live reference into the cached settings —
        /// treat as read-only).
        /// </returns>
        public Dictionary<string, string> GetMachineOptions(MachineConfigKey machine)
        {
            if (!machine.IsValid)
            {
                return new Dictionary<string, string>();
            }

            MachineConfig config = GetMachine(machine);
            if (config.Options == null)
            {
                return new Dictionary<string, string>();
            }
            return config.Options;
        }

        /// <summary>
        /// What each of the machine's console ports is connected to.
        /// </summary>
        /// <param name="machine">
        /// The model whose settings are wanted.
        /// </param>
        /// <returns>
        /// The per-port bindings, keyed by port name. A live reference into the cached settings, so
        /// treat it as read-only.
        /// </returns>
        public Dictionary<string, RetroCore.Hosting.Machines.Console.PortBinding> GetMachinePorts(MachineConfigKey machine)
        {
            if (!machine.IsValid)
            {
                return new Dictionary<string, RetroCore.Hosting.Machines.Console.PortBinding>();
            }

            MachineConfig config = GetMachine(machine);
            if (config.Ports == null)
            {
                return new Dictionary<string, RetroCore.Hosting.Machines.Console.PortBinding>();
            }
            return config.Ports;
        }

        /// <summary>
        /// Records what each console port is connected to (kept until the setup is saved).
        /// </summary>
        /// <param name="machine">
        /// The model whose settings to change.
        /// </param>
        /// <param name="ports">
        /// The bindings keyed by port name, or <c>null</c>/empty to clear them.
        /// </param>
        public void SetMachinePorts(MachineConfigKey machine, Dictionary<string, RetroCore.Hosting.Machines.Console.PortBinding>? ports)
        {
            if (!machine.IsValid)
            {
                return;
            }

            MachineConfig config = GetMachine(machine);
            config.Ports = (ports == null || ports.Count == 0) ? null : ports;
            MarkChanged(machine);
        }

        /// <summary>
        /// Gets the machine's saved ISA card list.
        /// </summary>
        /// <param name="machine">
        /// The model whose settings are wanted.
        /// </param>
        /// <returns>
        /// The saved slots (a live reference into the cached settings, so treat it as read-only),
        /// or null when the card list was never saved.
        /// </returns>
        public List<global::RetroCore.Buses.Isa.IsaSlotEntry>? GetMachineIsaSlots(MachineConfigKey machine)
        {
            if (!machine.IsValid)
            {
                return null;
            }
            return GetMachine(machine).IsaSlots;
        }

        /// <summary>
        /// Records the machine's ISA card list (kept until the setup is saved).
        /// </summary>
        /// <param name="machine">
        /// The model whose settings to change.
        /// </param>
        /// <param name="slots">
        /// The fitted slots (an empty list saves every slot empty), or null to forget the list so
        /// the machine has its default cards again.
        /// </param>
        public void SetMachineIsaSlots(MachineConfigKey machine, List<global::RetroCore.Buses.Isa.IsaSlotEntry>? slots)
        {
            if (!machine.IsValid)
            {
                return;
            }

            MachineConfig config = GetMachine(machine);
            config.IsaSlots = slots;
            // A list saved now is a whole list of the form written now: kept exactly as saved.
            config.IsaSlotsVersion = slots == null ? null : global::RetroCore.Buses.Isa.IsaCardSetup.CurrentListVersion;
            MarkChanged(machine);
        }

        /// <summary>
        /// Turns a machine's older saved settings that put ISA cards in or out (for the PC/AT
        /// <c>serial-ports</c>, <c>adlib</c>, <c>ne2000</c>, <c>ne2000-io</c>, <c>ne2000-irq</c> and
        /// <c>tty0</c> to <c>tty3</c>) into its saved card list, once, and saves both.
        /// </summary>
        /// <remarks>
        /// Since 2026-11-18 (Ronny's decision) the slots are the only place that says which cards
        /// are fitted, so these settings are read only from settings saved before then and never
        /// written again: they are taken out of the saved options, and when no card list was
        /// saved, the machine's default list with them applied is saved as its card list
        /// (<see cref="global::RetroCore.Buses.Isa.IsaCardSetup.TakeOldSettings"/>). When a card list
        /// was saved, it already says what is fitted and the older settings are only dropped.
        /// </remarks>
        /// <param name="machine">
        /// The model whose settings to change.
        /// </param>
        /// <param name="cards">
        /// The running machine, for the names of its older settings and how they become cards.
        /// </param>
        /// <param name="left">
        /// Gets, in plain words, each older setting that did not fit and was left out.
        /// </param>
        /// <returns>
        /// True when older settings were found and the settings were changed.
        /// </returns>
        public bool TakeOldCardSettings(MachineConfigKey machine, global::RetroCore.Buses.Isa.IIsaCardMachine cards, List<string> left)
        {
            if (cards == null) throw new ArgumentNullException(nameof(cards));
            if (left == null) throw new ArgumentNullException(nameof(left));
            if (!machine.IsValid)
            {
                return false;
            }
            Dictionary<string, string> saved = GetMachineOptions(machine);
            if (!global::RetroCore.Buses.Isa.IsaCardSetup.HasOldSettings(cards, saved))
            {
                return false;
            }
            Dictionary<string, string> kept = new Dictionary<string, string>(saved, StringComparer.OrdinalIgnoreCase);
            global::RetroCore.Buses.Isa.IsaCardSetup? converted = global::RetroCore.Buses.Isa.IsaCardSetup.TakeOldSettings(cards, kept, GetMachineIsaSlots(machine), left);
            MachineConfig config = GetMachine(machine);
            config.Options = kept.Count == 0 ? null : kept;
            if (converted != null)
            {
                config.IsaSlots = converted.ToEntries(cards.CardCatalogue);
                config.IsaSlotsVersion = global::RetroCore.Buses.Isa.IsaCardSetup.CurrentListVersion;
            }
            // A change of form, not a change the user made: written into the setup in use at once
            // when nothing else is waiting to be saved, so it does not show as an unsaved change.
            if (_changed.Contains(machine.CacheKey) || !SaveSetup(machine, out _))
            {
                MarkChanged(machine);
            }
            return true;
        }

        /// <summary>
        /// Gets the version of the card list form the machine's ISA card list was saved in.
        /// </summary>
        /// <param name="machine">
        /// The model whose settings are wanted.
        /// </param>
        /// <returns>
        /// The version (<c>IsaCardSetup.CurrentListVersion</c> for a list saved since 2026-11-18),
        /// or 0 for a list saved before then or none saved.
        /// </returns>
        public int GetMachineIsaSlotsVersion(MachineConfigKey machine)
        {
            if (!machine.IsValid)
            {
                return 0;
            }
            return GetMachine(machine).IsaSlotsVersion ?? 0;
        }

        /// <summary>
        /// Gets the machine's saved printer port settings.
        /// </summary>
        /// <param name="machine">
        /// The model whose settings are wanted.
        /// </param>
        /// <returns>
        /// The saved settings (a live reference into the cached settings, so treat it as read-only),
        /// or null when they were never saved.
        /// </returns>
        public List<RetroCore.Abstractions.Printing.PrinterPortSettings>? GetMachinePrinters(MachineConfigKey machine)
        {
            if (!machine.IsValid)
            {
                return null;
            }
            return GetMachine(machine).Printers;
        }

        /// <summary>
        /// Records the machine's printer port settings (kept until the setup is saved).
        /// </summary>
        /// <param name="machine">
        /// The model whose settings to change.
        /// </param>
        /// <param name="printers">
        /// The settings, one per port, or null to forget them.
        /// </param>
        public void SetMachinePrinters(MachineConfigKey machine, List<RetroCore.Abstractions.Printing.PrinterPortSettings>? printers)
        {
            if (!machine.IsValid)
            {
                return;
            }

            MachineConfig config = GetMachine(machine);
            config.Printers = printers;
            MarkChanged(machine);
        }

        /// <summary>
        /// Gets the machine's saved controller port settings.
        /// </summary>
        /// <param name="machine">
        /// The model whose settings are wanted.
        /// </param>
        /// <returns>
        /// The saved settings (a live reference into the cached settings, so treat it as read-only),
        /// or null when they were never saved.
        /// </returns>
        public List<RetroCore.Abstractions.Controllers.ControllerPortSettings>? GetMachineControllers(MachineConfigKey machine)
        {
            if (!machine.IsValid)
            {
                return null;
            }
            return GetMachine(machine).Controllers;
        }

        /// <summary>
        /// Gets the machine's saved keyboard joystick switch.
        /// </summary>
        /// <param name="machine">
        /// The model whose settings are wanted.
        /// </param>
        /// <returns>
        /// The saved switch, or null when it was never saved.
        /// </returns>
        public bool? GetMachineKeyboardJoystick(MachineConfigKey machine)
        {
            if (!machine.IsValid)
            {
                return null;
            }
            return GetMachine(machine).KeyboardJoystick;
        }

        /// <summary>
        /// Records the machine's controller port settings and keyboard joystick switch, (kept until the setup is saved).
        /// </summary>
        /// <param name="machine">
        /// The model whose settings to change.
        /// </param>
        /// <param name="controllers">
        /// The settings, one per port, or null to forget them.
        /// </param>
        /// <param name="keyboardJoystick">
        /// The keyboard joystick switch, or null to forget it.
        /// </param>
        public void SetMachineControllers(MachineConfigKey machine, List<RetroCore.Abstractions.Controllers.ControllerPortSettings>? controllers, bool? keyboardJoystick)
        {
            if (!machine.IsValid)
            {
                return;
            }

            MachineConfig config = GetMachine(machine);
            config.Controllers = controllers;
            config.KeyboardJoystick = keyboardJoystick;
            MarkChanged(machine);
        }

        /// <summary>
        /// Records the per-machine <c>[MachineOption]</c> choices (kept until the setup is saved).
        /// </summary>
        /// <param name="machine">
        /// The model whose settings to change.
        /// </param>
        /// <param name="options">
        /// The chosen values keyed by option name, or <c>null</c>/empty to clear them.
        /// </param>
        public void SetMachineOptions(MachineConfigKey machine, Dictionary<string, string>? options)
        {
            if (!machine.IsValid)
            {
                return;
            }

            MachineConfig config = GetMachine(machine);
            config.Options = (options == null || options.Count == 0) ? null : options;
            MarkChanged(machine);
        }

        /// <summary>
        /// Reads and deserialises a settings file, returning a fresh default on any failure.
        /// </summary>
        /// <typeparam name="T">
        /// The settings type to load.
        /// </typeparam>
        /// <param name="path">
        /// The file to read.
        /// </param>
        /// <returns>
        /// The loaded settings, or a new default instance when missing or unreadable.
        /// </returns>
        public static T LoadOrDefault<T>(string path) where T : class, new()
        {
            try
            {
                if (File.Exists(path))
                {
                    T? value = JsonSerializer.Deserialize<T>(ReadText(path), JsonOptions);
                    if (value != null)
                    {
                        return value;
                    }
                }
            }
            catch (Exception)
            {
                // Best-effort — a bad file must never block startup.
            }

            return new T();
        }

        /// <summary>
        /// Reads a settings file, waiting a short while for a program that holds it.
        /// </summary>
        /// <remarks>
        /// The virus scanner often holds a file for a moment after it was written. Without the wait,
        /// settings read just then would come back as the defaults.
        /// </remarks>
        /// <param name="path">
        /// The file to read.
        /// </param>
        /// <returns>
        /// The text of the file.
        /// </returns>
        /// <exception cref="IOException">
        /// The file could not be read, or was still held after two seconds.
        /// </exception>
        internal static string ReadText(string path)
        {
            const int RetryMilliseconds = 20;
            const int GiveUpMilliseconds = 2000;
            long start = Environment.TickCount64;
            while (true)
            {
                try
                {
                    return File.ReadAllText(path);
                }
                catch (IOException ex) when (HeldFile.IsHeldByAnother(ex) && Environment.TickCount64 - start < GiveUpMilliseconds)
                {
                    Thread.Sleep(RetryMilliseconds);
                }
            }
        }

        /// <summary>
        /// Serialises a settings object to a file, creating the directory and swallowing I/O errors.
        /// </summary>
        /// <remarks>
        /// The file is always whole, and a program that holds the old one for a moment is waited for
        /// (<see cref="RetroCore.Common.WholeFile"/>).
        /// </remarks>
        /// <param name="path">
        /// The file to write.
        /// </param>
        /// <param name="value">
        /// The settings object to serialise.
        /// </param>
        public static void Save(string path, object value)
        {
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                RetroCore.Common.WholeFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(value, value.GetType(), JsonOptions));
            }
            catch (Exception)
            {
                // Best-effort — a failed save just means the setting is forgotten.
            }
        }

        /// <summary>
        /// Settings as JSON text without the setup's name, model and description and without the
        /// ROM choice, to compare the running settings with a setup's.
        /// </summary>
        private static string Comparable(MachineConfig settings)
        {
            MachineConfig copy = JsonSerializer.Deserialize<MachineConfig>(
                JsonSerializer.Serialize(settings, JsonOptions), JsonOptions) ?? new MachineConfig();
            copy.Name = null;
            copy.Model = null;
            copy.Description = null;
            copy.Roms = null;
            return Normalised(JsonSerializer.Serialize(copy, JsonOptions));
        }

        /// <summary>
        /// JSON text in one form for equal settings: no null values and the names of every section
        /// in order (a dictionary written in another order holds the same values). An empty list
        /// stays: for some settings it means something (an empty card list is a board with no cards,
        /// no list is the board's own cards).
        /// </summary>
        private static string Normalised(string json)
        {
            JsonNode? node = JsonNode.Parse(json);
            Prune(node);
            return node == null ? string.Empty : node.ToJsonString();
        }

        /// <summary>
        /// Drops the null values of a JSON value and puts each object's names in order.
        /// </summary>
        /// <returns>True when the value is null.</returns>
        private static bool Prune(JsonNode? node)
        {
            if (node == null) return true;
            if (node is JsonArray array)
            {
                for (int i = 0; i < array.Count; i++)
                {
                    Prune(array[i]);
                }
                return false;
            }
            if (node is JsonObject obj)
            {
                List<string> names = new List<string>(obj.Count);
                IEnumerator<KeyValuePair<string, JsonNode?>> e = obj.GetEnumerator();
                while (e.MoveNext())
                {
                    names.Add(e.Current.Key);
                }
                names.Sort(StringComparer.Ordinal);
                List<JsonNode?> kept = new List<JsonNode?>(names.Count);
                for (int i = 0; i < names.Count; i++)
                {
                    JsonNode? child = obj[names[i]];
                    obj.Remove(names[i]);
                    kept.Add(Prune(child) ? null : child);
                }
                for (int i = 0; i < names.Count; i++)
                {
                    if (kept[i] != null) obj.Add(names[i], kept[i]);
                }
                return false;
            }
            return false;
        }
    }
}
