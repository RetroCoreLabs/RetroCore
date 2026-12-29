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

using RetroCore.Hosting.Machines.Config;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Desktop.Hosting.Config
{
    /// <summary>
    /// Loads and saves the RetroCore window program's own settings (one global file), and holds
    /// the shared store of each machine model's settings.
    /// </summary>
    /// <remarks>
    /// <c>config.json</c> (the global layer) lives at the top of the data root, where it always was
    /// (<see cref="RetroCorePaths.GetSettingsRoot"/>, the data root the pointer file names); each
    /// machine's settings live in that machine's folder under
    /// <see cref="RetroCorePaths.GetRoot"/> (the data root), beside its <c>Nvram/</c> and
    /// <c>ROMs/</c>, read and written by <see cref="Machines"/> (<see cref="MachineConfigStore"/>, in
    /// the shared <c>RetroCore.Hosting.Machines</c> library so every host and the tests use the same
    /// code).
    ///
    /// All I/O is best-effort and never throws — a missing or corrupt file degrades to defaults,
    /// because configuration must never block startup. On first use the legacy
    /// <c>%APPDATA%\RetroCore\ui-prefs.json</c> last-machine value is migrated in.
    /// </remarks>
    public sealed class RetroCoreConfigService
    {
        /// <summary>The global config file name under the root.</summary>
        private const string GlobalFileName = "config.json";

        /// <summary>The resolved home the machine settings live under (overridable for tests).</summary>
        private readonly string _root;

        /// <summary>The resolved settings folder config.json lives in (overridable for tests).</summary>
        private readonly string _settingsRoot;

        /// <summary>The loaded global config (never null after construction).</summary>
        private readonly GlobalConfig _global;

        /// <summary>The settings of each machine model, under the same root.</summary>
        private readonly MachineConfigStore _machines;

        /// <summary>
        /// Called after the favourites, the recent list or the grouping changed.
        /// </summary>
        public delegate void MachineListChanged();

        /// <summary>
        /// Raised when what the machine list shows has changed, so the side panel and the Machine menu follow.
        /// </summary>
        public event MachineListChanged? OnMachineListChanged;

        /// <summary>
        /// Creates the service, loading the global config and migrating legacy preferences once.
        /// </summary>
        /// <param name="rootOverride">
        /// Config root to use instead of <see cref="MachineConfigStore.ResolveRoot"/>'s choice (mainly for tests).
        /// </param>
        /// <param name="legacyPrefsPathOverride">
        /// Legacy <c>ui-prefs.json</c> path to migrate from instead of the real per-user location
        /// (mainly for tests). When <c>null</c>, the real application-data location is used.
        /// </param>
        public RetroCoreConfigService(string? rootOverride = null, string? legacyPrefsPathOverride = null)
        {
            // The shared rule: the root given, else the folders given to RetroCorePaths (the program's
            // data root, or a test's own), else the process's root (a test run's temporary folder),
            // else the user's folder, which a test run refuses.
            _root = MachineConfigStore.ResolveRoot(rootOverride);
            // config.json lives at the top of the data root, where it always was (house UI guide
            // section 17, settled 2026-12-04: nothing is moved); the machine settings stay in each
            // machine's folder under it.
            _settingsRoot = MachineConfigStore.ResolveSettingsRoot(rootOverride);
            _machines = new MachineConfigStore(_root);

            // The rule is shared with retrocore-cli (AppSettings.ConfigPathToRead), which reads and
            // writes the same file. The settings folder is the data root itself now, so this is the
            // file at the top of the data root.
            string readFrom = AppSettings.ConfigPathToRead(_settingsRoot, _root);

            bool existed = File.Exists(readFrom);
            _global = MachineConfigStore.LoadOrDefault<GlobalConfig>(readFrom);

            // One-time migration: pull the legacy last-machine value in when there is no global file yet.
            if (!existed)
            {
                MigrateLegacyPrefs(legacyPrefsPathOverride);
            }
        }

        /// <summary>
        /// Gets the loaded global configuration (mutate, then call <see cref="SaveGlobal"/>).
        /// </summary>
        /// <value>
        /// The global config instance.
        /// </value>
        public GlobalConfig Global
        {
            get { return _global; }
        }

        /// <summary>
        /// Gets the settings of each machine model (options, cards, ports, disks and the rest).
        /// </summary>
        /// <value>
        /// The shared machine settings store, over the same root as this service.
        /// </value>
        public MachineConfigStore Machines
        {
            get { return _machines; }
        }

        /// <summary>
        /// Saves the global configuration (best-effort).
        /// </summary>
        public void SaveGlobal()
        {
            MachineConfigStore.Save(GlobalPath(), _global);
        }

        /// <summary>
        /// Records the last-booted machine id and saves (centralised mutate-and-save).
        /// </summary>
        /// <param name="machineId">
        /// The catalogue id of the machine used last (a record only; never started at launch).
        /// </param>
        public void SetLastMachine(string machineId)
        {
            _global.LastMachineId = machineId;
            SaveGlobal();
        }

        /// <summary>
        /// How many recently booted machines are remembered.
        /// </summary>
        /// <remarks>
        /// Long enough to cover a working session's worth of switching, short enough that the
        /// gallery's Recent filter stays a shortlist rather than a second full catalogue.
        /// </remarks>
        private const int MaxRecentMachines = AppSettings.MaxRecentMachines;

        /// <summary>
        /// Gets the machine ids the user has starred.
        /// </summary>
        /// <returns>
        /// The starred ids; empty when none are.
        /// </returns>
        public string[] GetFavouriteMachines()
        {
            return _global.FavouriteMachineIds ?? System.Array.Empty<string>();
        }

        /// <summary>
        /// Is this machine starred?
        /// </summary>
        /// <param name="machineId">
        /// Catalogue id to test.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the machine is a favourite.
        /// </returns>
        public bool IsFavouriteMachine(string machineId)
        {
            string[] all = GetFavouriteMachines();
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i], machineId, System.StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// Stars or unstars a machine and saves.
        /// </summary>
        /// <param name="machineId">
        /// Catalogue id to toggle.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the machine is starred afterwards.
        /// </returns>
        public bool ToggleFavouriteMachine(string machineId)
        {
            if (string.IsNullOrWhiteSpace(machineId)) return false;

            // The rule is shared with retrocore-cli's settings.favourite (AppSettings.ToggleFavourite).
            _global.FavouriteMachineIds = AppSettings.ToggleFavourite(GetFavouriteMachines(), machineId, out bool starred);
            SaveGlobal();
            OnMachineListChanged?.Invoke();
            return starred;
        }

        /// <summary>
        /// Gets how the side panel's machine list is grouped.
        /// </summary>
        /// <returns>
        /// The grouping; by CPU when nothing is saved.
        /// </returns>
        public RetroCore.Hosting.Machines.Shell.MachineListGrouping GetMachineGrouping()
        {
            RetroCore.Hosting.Machines.Shell.MachineList.TryParse(_global.MachineGrouping, out RetroCore.Hosting.Machines.Shell.MachineListGrouping grouping);
            return grouping;
        }

        /// <summary>
        /// Sets how the side panel's machine list is grouped, and saves.
        /// </summary>
        /// <param name="grouping">
        /// The grouping.
        /// </param>
        public void SetMachineGrouping(RetroCore.Hosting.Machines.Shell.MachineListGrouping grouping)
        {
            _global.MachineGrouping = RetroCore.Hosting.Machines.Shell.MachineList.Word(grouping);
            SaveGlobal();
            OnMachineListChanged?.Invoke();
        }

        /// <summary>
        /// Remembers the side panel's state and width, and saves.
        /// </summary>
        /// <param name="state">
        /// "open", "narrow" or "hidden".
        /// </param>
        /// <param name="width">
        /// The open panel's width in DIPs.
        /// </param>
        public void SetSidePanel(string state, double width)
        {
            WindowConfig window = _global.Window ?? new WindowConfig();
            window.SidePanel = state;
            window.SidePanelWidth = width;
            _global.Window = window;
            SaveGlobal();
        }

        /// <summary>
        /// Remembers whether the machine list's description part is folded and how high its details
        /// are, and saves (house UI guide section 3: "both are remembered").
        /// </summary>
        /// <param name="folded">
        /// True when folded to one line.
        /// </param>
        /// <param name="height">
        /// The height the user dragged the details to, or null for as high as the text.
        /// </param>
        public void SetMachineDescription(bool folded, double? height)
        {
            WindowConfig window = _global.Window ?? new WindowConfig();
            window.MachineDescriptionFolded = folded;
            window.MachineDescriptionHeight = height;
            _global.Window = window;
            SaveGlobal();
        }

        /// <summary>
        /// Gets the recently booted machine ids, most recent first.
        /// </summary>
        /// <returns>
        /// The recent ids; empty when nothing has been booted yet.
        /// </returns>
        public string[] GetRecentMachines()
        {
            return _global.RecentMachineIds ?? System.Array.Empty<string>();
        }

        /// <summary>
        /// Moves a machine to the front of the recent list and saves.
        /// </summary>
        /// <param name="machineId">
        /// The catalogue id just booted.
        /// </param>
        /// <remarks>
        /// Re-booting a machine promotes it rather than adding a duplicate, so the list stays a
        /// history of distinct machines.
        /// </remarks>
        public void RecordMachineUsed(string machineId)
        {
            if (string.IsNullOrWhiteSpace(machineId)) return;

            // The rule is shared with retrocore-cli, which records its starts in the same file
            // (AppSettings.PromoteRecent).
            _global.RecentMachineIds = AppSettings.PromoteRecent(GetRecentMachines(), machineId, AppSettings.MaxRecentMachines);
            SaveGlobal();
            OnMachineListChanged?.Invoke();
        }

        /// <summary>
        /// Says whether a machine's help shall open by itself now, and remembers that it did.
        /// </summary>
        /// <param name="machineId">
        /// The catalogue id of the machine that started.
        /// </param>
        /// <returns>
        /// <see langword="true"/> the first time, unless "Do not show again" is ticked.
        /// </returns>
        public bool TakeHelpAtStart(string machineId)
        {
            if (_global.HelpAtStartOff) return false;
            _global.HelpShownMachineIds = MachineHelpAtStart.Add(_global.HelpShownMachineIds, machineId, out bool isFirst);
            if (isFirst) SaveGlobal();
            return isFirst;
        }

        /// <summary>
        /// Remembers the box "Do not show again" of the help window, and saves.
        /// </summary>
        /// <param name="off">
        /// True when no machine's help shall open by itself.
        /// </param>
        public void SetHelpAtStartOff(bool off)
        {
            _global.HelpAtStartOff = off;
            SaveGlobal();
        }

        /// <summary>
        /// Forgets which machines' help has opened by itself, and saves: each opens it again at its next start.
        /// </summary>
        public void ClearHelpShown()
        {
            _global.HelpShownMachineIds = null;
            SaveGlobal();
        }

        /// <summary>
        /// Forgets the machine used last, and saves.
        /// </summary>
        public void ClearLastMachine()
        {
            _global.LastMachineId = null;
            SaveGlobal();
        }

        /// <summary>
        /// Takes one machine off the recent list, and saves.
        /// </summary>
        /// <param name="machineId">
        /// The catalogue id to remove.
        /// </param>
        public void RemoveRecentMachine(string machineId)
        {
            string[] existing = GetRecentMachines();
            List<string> next = new List<string>(existing.Length);
            for (int i = 0; i < existing.Length; i++)
            {
                if (!string.Equals(existing[i], machineId, System.StringComparison.OrdinalIgnoreCase))
                {
                    next.Add(existing[i]);
                }
            }

            _global.RecentMachineIds = next.Count == 0 ? null : next.ToArray();
            SaveGlobal();
            OnMachineListChanged?.Invoke();
        }

        /// <summary>
        /// Empties the recent list, and saves.
        /// </summary>
        public void ClearRecentMachines()
        {
            _global.RecentMachineIds = null;
            SaveGlobal();
            OnMachineListChanged?.Invoke();
        }

        /// <summary>
        /// Stars a machine when it is not starred yet, and saves.
        /// </summary>
        /// <param name="machineId">
        /// The catalogue id to star.
        /// </param>
        public void AddFavouriteMachine(string machineId)
        {
            if (!IsFavouriteMachine(machineId))
            {
                ToggleFavouriteMachine(machineId);
            }
        }

        /// <summary>
        /// Unstars a machine when it is starred, and saves.
        /// </summary>
        /// <param name="machineId">
        /// The catalogue id to unstar.
        /// </param>
        public void RemoveFavouriteMachine(string machineId)
        {
            if (IsFavouriteMachine(machineId))
            {
                ToggleFavouriteMachine(machineId);
            }
        }

        /// <summary>
        /// Forgets the saved window size and position (the next launch uses the default), and saves.
        /// </summary>
        public void ForgetWindow()
        {
            _global.Window = null;
            SaveGlobal();
        }

        /// <summary>
        /// Removes the old program-wide gamepad assignments (read only for a machine with no
        /// controller settings of its own), and saves.
        /// </summary>
        public void ClearGlobalJoysticks()
        {
            _global.Input = null;
            SaveGlobal();
        }

        /// <summary>
        /// Removes the old debugger section (its values were carried over to Preferences, DAP), and
        /// saves.
        /// </summary>
        public void ClearLegacyDebug()
        {
            _global.Debug = null;
            SaveGlobal();
        }

        /// <summary>
        /// Removes one setting this version does not know (written by a newer build), and saves.
        /// </summary>
        /// <param name="key">
        /// The setting's name in config.json.
        /// </param>
        public void RemoveUnknownSetting(string key)
        {
            if (_global.Extra != null && _global.Extra.Remove(key))
            {
                if (_global.Extra.Count == 0)
                {
                    _global.Extra = null;
                }
                SaveGlobal();
            }
        }

        /// <summary>
        /// Records the window geometry and saves.
        /// </summary>
        /// <param name="width">
        /// Window width in DIPs (ignored when <paramref name="maximized"/> is <c>true</c>).
        /// </param>
        /// <param name="height">
        /// Window height in DIPs (ignored when <paramref name="maximized"/> is <c>true</c>).
        /// </param>
        /// <param name="x">
        /// Window left in DIPs (ignored when <paramref name="maximized"/> is <c>true</c>).
        /// </param>
        /// <param name="y">
        /// Window top in DIPs (ignored when <paramref name="maximized"/> is <c>true</c>).
        /// </param>
        /// <param name="maximized">
        /// Whether the window is maximized.
        /// </param>
        public void SetWindow(double width, double height, double x, double y, bool maximized)
        {
            WindowConfig window = _global.Window ?? new WindowConfig();
            window.Maximized = maximized;

            // Only capture the frame in the normal state — a maximized frame's bounds are the whole
            // screen and would wrongly become the restored size.
            if (!maximized)
            {
                window.Width = width;
                window.Height = height;
                window.X = x;
                window.Y = y;
            }

            _global.Window = window;
            SaveGlobal();
        }

        /// <summary>
        /// Records the global display settings and saves.
        /// </summary>
        /// <param name="scaling">
        /// How the picture fills the window.
        /// </param>
        /// <param name="smooth">
        /// <c>true</c> for smooth scaling, <c>false</c> for sharp nearest-neighbour pixels.
        /// </param>
        public void SetDisplay(RetroCore.Desktop.Controls.DisplayScalingMode scaling, bool smooth)
        {
            DisplayConfig display = _global.Display ?? new DisplayConfig();
            display.Scaling = RetroCore.Desktop.Controls.DisplayScaling.ToName(scaling);
            display.Smooth = smooth;
            _global.Display = display;
            SaveGlobal();
        }

        /// <summary>
        /// Gets the saved global scaling mode.
        /// </summary>
        /// <returns>
        /// The saved mode, or keep-aspect-ratio when nothing (or nothing readable) is saved.
        /// </returns>
        public RetroCore.Desktop.Controls.DisplayScalingMode GetDisplayScaling()
        {
            return RetroCore.Desktop.Controls.DisplayScaling.ParseName(_global.Display?.Scaling);
        }

        /// <summary>
        /// Gets whether the picture is smoothed when scaled.
        /// </summary>
        /// <returns>
        /// The saved choice, or <c>false</c> (sharp pixels) when nothing is saved.
        /// </returns>
        public bool GetDisplaySmoothing()
        {
            return _global.Display?.Smooth == true;
        }

        /// <summary>
        /// Records the DAP-over-TCP listener state and saves.
        /// </summary>
        /// <param name="enabled">
        /// Whether the DAP TCP server should auto-start next launch.
        /// </param>
        /// <param name="port">
        /// The bound port to remember, or <c>null</c> to leave the stored port unchanged.
        /// </param>
        public void SetDapTcp(bool enabled, int? port)
        {
            DebugConfig debug = _global.Debug ?? new DebugConfig();
            debug.DapTcpEnabled = enabled;
            if (port.HasValue)
            {
                debug.DapTcpPort = port;
            }

            _global.Debug = debug;
            SaveGlobal();
        }

        /// <summary>
        /// Resolves the effective gamepad assignments for a machine (machine override else global).
        /// </summary>
        /// <param name="machine">
        /// The machine, or an invalid key to consult only the global layer.
        /// </param>
        /// <returns>
        /// The assignments, or an empty array when neither layer specifies any.
        /// </returns>
        public JoystickAssignment[] GetJoystickAssignments(MachineConfigKey machine)
        {
            if (machine.IsValid)
            {
                MachineConfig config = _machines.GetMachine(machine);
                if (config.Input != null && config.Input.Joysticks != null)
                {
                    return config.Input.Joysticks;
                }
            }

            if (_global.Input != null && _global.Input.Joysticks != null)
            {
                return _global.Input.Joysticks;
            }

            return Array.Empty<JoystickAssignment>();
        }

        /// <summary>
        /// Resolves the global config file path under the root.
        /// </summary>
        /// <returns>
        /// The absolute global config path.
        /// </returns>
        private string GlobalPath()
        {
            return Path.Combine(_settingsRoot, GlobalFileName);
        }

        /// <summary>
        /// Imports the last-machine value from the legacy <c>ui-prefs.json</c>, then writes the new file.
        /// </summary>
        /// <param name="legacyPrefsPathOverride">
        /// Explicit legacy path (tests), or <c>null</c> for the real application-data location.
        /// </param>
        private void MigrateLegacyPrefs(string? legacyPrefsPathOverride)
        {
            try
            {
                string legacyPath = legacyPrefsPathOverride ?? LegacyPrefsPath();
                if (!File.Exists(legacyPath))
                {
                    return;
                }

                string json = File.ReadAllText(legacyPath);
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("LastMachineId", out JsonElement idElement)
                    && idElement.ValueKind == JsonValueKind.String)
                {
                    _global.LastMachineId = idElement.GetString();
                    SaveGlobal();
                }
            }
            catch (Exception)
            {
                // Migration is a convenience; failure just means the user re-picks their machine once.
            }
        }

        /// <summary>
        /// Resolves the legacy per-user preferences path used before the unified config root.
        /// </summary>
        /// <returns>
        /// The legacy <c>%APPDATA%\RetroCore\ui-prefs.json</c> path.
        /// </returns>
        private static string LegacyPrefsPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "RetroCore", "ui-prefs.json");
        }
    }
}
