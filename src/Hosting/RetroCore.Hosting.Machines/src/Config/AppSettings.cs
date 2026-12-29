//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using RetroCore.Abstractions.CommandLine;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// The machine-list part of <c>config.json</c>: the machine used last, the favourites and the
    /// recent list. Every other setting in the file is kept as it is (<see cref="Extra"/>), so a
    /// program that only knows these three never loses what the window app wrote.
    /// </summary>
    /// <remarks>
    /// The property names are the window app's (<c>GlobalConfig</c>), so both programs read and
    /// write the same keys.
    /// </remarks>
    public sealed class MachineListSettings
    {
        /// <summary>Gets or sets the id of the machine used last (a record only; never started at launch), or null.</summary>
        public string? LastMachineId { get; set; }

        /// <summary>Gets or sets the starred machine ids, in the order they were starred, or null.</summary>
        public string[]? FavouriteMachineIds { get; set; }

        /// <summary>Gets or sets the recently started machine ids, newest first, or null.</summary>
        public string[]? RecentMachineIds { get; set; }

        /// <summary>Gets or sets the machines for which retrocore-cli has printed its line about the help.</summary>
        public string[]? HelpLineShownMachineIds { get; set; }

        /// <summary>Gets or sets a value indicating whether "Do not show again" is ticked in the help window. It holds for both programs.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool HelpAtStartOff { get; set; }

        /// <summary>Gets or sets every other setting of the file, kept as it was.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Extra { get; set; }
    }

    /// <summary>
    /// The program-wide settings both RetroCore programs share, in the home's <c>Settings</c>
    /// folder: <c>config.json</c> (the machine used last, the favourites, the recent list) and
    /// <c>preferences.txt</c> (the speed choice and the other program-wide choices, one
    /// <c>key=value</c> per line). The window app and retrocore-cli read and write the same files
    /// with the same rules (Ronny, 2026-12-04).
    /// </summary>
    /// <remarks>
    /// Every call reads the file again and a write changes only its own keys, so the two programs
    /// can run one after the other without losing each other's settings. All file work is
    /// best-effort: a missing or broken file reads as no setting and never stops a start.
    /// </remarks>
    public sealed class AppSettings : IAppSettingsStore
    {
        /// <summary>The file with the machine list (and the window app's other settings).</summary>
        public const string ConfigFileName = "config.json";

        /// <summary>The file with the program-wide choices.</summary>
        public const string PreferencesFileName = "preferences.txt";

        /// <summary>How many recently started machines are remembered.</summary>
        /// <remarks>
        /// Long enough to cover a working session's worth of switching, short enough that the
        /// Recent list stays a shortlist rather than a second full catalogue.
        /// </remarks>
        public const int MaxRecentMachines = 12;

        /// <summary>The preferences key of the speed in percent of the rated clock.</summary>
        public const string SpeedPercentKey = "speed-percent";

        /// <summary>The preferences key of the full-speed choice.</summary>
        public const string FullSpeedKey = "full-speed";

        /// <summary>The preferences key of the debugger (DAP) port, as the window app writes it.</summary>
        public const string DapPortKey = "dap-port";

        /// <summary>The preferences key of the command server (MCP) port, as the window app writes it.</summary>
        public const string McpPortKey = "mcp-port";

        /// <summary>The preferences key of where the log goes (<c>console,file</c>, ...).</summary>
        public const string LogToKey = "log-to";

        /// <summary>The preferences key of the log file.</summary>
        public const string LogFileKey = "log-file";

        /// <summary>The preferences key of the NATS server for the log.</summary>
        public const string NatsServerKey = "nats-server";

        /// <summary>The preferences key of the NATS topic for the log.</summary>
        public const string NatsSubjectKey = "nats-subject";

        /// <summary>The home (the machine folders are under it).</summary>
        private readonly string _root;

        /// <summary>The settings folder.</summary>
        private readonly string _settingsRoot;

        /// <summary>The old preferences file read while the new one does not exist yet, or null.</summary>
        private readonly string? _legacyPreferences;

        /// <summary>
        /// Opens the settings of a home.
        /// </summary>
        /// <param name="rootOverride">
        /// The home to use (a test's temporary folder), or null for the program's own: the same rule
        /// as the machine settings (<see cref="MachineConfigStore.ResolveRoot"/>), which a test run
        /// refuses when it is the user's own folder.
        /// </param>
        public AppSettings(string? rootOverride = null)
        {
            _root = MachineConfigStore.ResolveRoot(rootOverride);
            _settingsRoot = MachineConfigStore.ResolveSettingsRoot(rootOverride);
            // The old preferences file (%APPDATA%\RetroCore) is read only for the program's own home,
            // never for a home a test names.
            string? old = rootOverride == null ? RetroCoreHome.Current?.Folders.Old : null;
            _legacyPreferences = old == null ? null : Path.Combine(old, PreferencesFileName);
        }

        /// <summary>Gets the config.json the next write goes to.</summary>
        public string ConfigPath
        {
            get { return Path.Combine(_settingsRoot, ConfigFileName); }
        }

        /// <summary>Gets the preferences.txt the next write goes to.</summary>
        public string PreferencesPath
        {
            get { return Path.Combine(_settingsRoot, PreferencesFileName); }
        }

        /// <summary>
        /// Chooses the config.json to read: the one in the settings folder, else the one in the home
        /// itself, where it was until 2026-12-04 (read there until the first save writes the new one;
        /// nothing is copied).
        /// </summary>
        /// <param name="settingsRoot">The settings folder.</param>
        /// <param name="root">The home.</param>
        /// <returns>The file to read.</returns>
        public static string ConfigPathToRead(string settingsRoot, string root)
        {
            string fresh = Path.Combine(settingsRoot, ConfigFileName);
            string oldPlace = Path.Combine(root, ConfigFileName);
            if (!File.Exists(fresh)
                && !string.Equals(Path.GetFullPath(fresh), Path.GetFullPath(oldPlace), StringComparison.OrdinalIgnoreCase)
                && File.Exists(oldPlace))
            {
                return oldPlace;
            }
            return fresh;
        }

        /// <summary>
        /// Chooses the preferences file to read: the new one when it exists, else the old one when
        /// that exists (the first start after the move; the next save writes the new one), else the
        /// new one.
        /// </summary>
        /// <param name="newPath">The preferences file in the settings folder.</param>
        /// <param name="legacyPath">The old file, or null.</param>
        /// <returns>The file to read.</returns>
        public static string PreferencesPathToRead(string newPath, string? legacyPath)
        {
            if (File.Exists(newPath) || legacyPath == null || !File.Exists(legacyPath)) return newPath;
            return legacyPath;
        }

        /// <summary>
        /// Puts a machine at the front of a recent list: a machine started again moves up instead
        /// of being listed twice, and the list keeps at most <paramref name="max"/> machines.
        /// </summary>
        /// <param name="existing">The list now, newest first.</param>
        /// <param name="machineId">The machine just started.</param>
        /// <param name="max">How many to keep.</param>
        /// <returns>The new list.</returns>
        public static string[] PromoteRecent(string[] existing, string machineId, int max)
        {
            List<string> next = new List<string>(existing.Length + 1);
            next.Add(machineId);
            for (int i = 0; i < existing.Length && next.Count < max; i++)
            {
                if (string.Equals(existing[i], machineId, StringComparison.OrdinalIgnoreCase)) continue;
                next.Add(existing[i]);
            }
            return next.ToArray();
        }

        /// <summary>
        /// Stars or unstars a machine in a favourites list.
        /// </summary>
        /// <param name="existing">The list now.</param>
        /// <param name="machineId">The machine.</param>
        /// <param name="starred">True when the machine is starred afterwards.</param>
        /// <returns>The new list, or null when it is empty.</returns>
        public static string[]? ToggleFavourite(string[] existing, string machineId, out bool starred)
        {
            List<string> next = new List<string>(existing.Length + 1);
            bool removed = false;
            for (int i = 0; i < existing.Length; i++)
            {
                if (string.Equals(existing[i], machineId, StringComparison.OrdinalIgnoreCase))
                {
                    removed = true;
                    continue;
                }
                next.Add(existing[i]);
            }
            if (!removed) next.Add(machineId);
            starred = !removed;
            return next.Count == 0 ? null : next.ToArray();
        }

        /// <summary>
        /// Reads the machine list from config.json.
        /// </summary>
        /// <returns>The machine list (empty when there is no file).</returns>
        public MachineListSettings LoadMachineList()
        {
            return MachineConfigStore.LoadOrDefault<MachineListSettings>(ConfigPathToRead(_settingsRoot, _root));
        }

        /// <summary>
        /// Says whether retrocore-cli shall print its line about the help for a machine, and remembers that it did.
        /// </summary>
        /// <param name="machineId">The catalogue id of the machine that started.</param>
        /// <returns><see langword="true"/> the first time, unless "Do not show again" is ticked.</returns>
        public bool TakeHelpLine(string machineId)
        {
            MachineListSettings list = LoadMachineList();
            if (list.HelpAtStartOff) return false;
            list.HelpLineShownMachineIds = MachineHelpAtStart.Add(list.HelpLineShownMachineIds, machineId, out bool isFirst);
            if (isFirst) MachineConfigStore.Save(ConfigPath, list);
            return isFirst;
        }

        /// <summary>
        /// Records a machine that was just started, as the window app does: it becomes the machine
        /// used last and moves to the front of the recent list. Saves.
        /// </summary>
        /// <param name="machineId">The machine's catalogue id.</param>
        public void RecordMachineStarted(string machineId)
        {
            if (string.IsNullOrWhiteSpace(machineId)) return;
            MachineListSettings list = LoadMachineList();
            list.LastMachineId = machineId;
            list.RecentMachineIds = PromoteRecent(list.RecentMachineIds ?? Array.Empty<string>(), machineId, MaxRecentMachines);
            MachineConfigStore.Save(ConfigPath, list);
        }

        /// <summary>
        /// Stars or unstars a machine, and saves.
        /// </summary>
        /// <param name="machineId">The machine's catalogue id.</param>
        /// <returns>True when the machine is starred afterwards.</returns>
        public bool ToggleFavourite(string machineId)
        {
            if (string.IsNullOrWhiteSpace(machineId)) return false;
            MachineListSettings list = LoadMachineList();
            list.FavouriteMachineIds = ToggleFavourite(list.FavouriteMachineIds ?? Array.Empty<string>(), machineId, out bool starred);
            MachineConfigStore.Save(ConfigPath, list);
            return starred;
        }

        /// <summary>
        /// Reads one line of preferences.txt.
        /// </summary>
        /// <param name="key">The key, for example <c>speed-percent</c>.</param>
        /// <returns>The value, or null when the key is not there.</returns>
        public string? ReadPreference(string key)
        {
            try
            {
                string path = PreferencesPathToRead(PreferencesPath, _legacyPreferences);
                if (!File.Exists(path)) return null;
                string[] lines = File.ReadAllLines(path);
                string? found = null;
                for (int i = 0; i < lines.Length; i++)
                {
                    int eq = lines[i].IndexOf('=');
                    if (eq < 0) continue;
                    if (string.Equals(lines[i].Substring(0, eq).Trim(), key, StringComparison.Ordinal))
                    {
                        found = lines[i].Substring(eq + 1).Trim();   // the last one wins, as in the window app
                    }
                }
                return found;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Writes one line of preferences.txt, keeping every other line as it is.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="value">The value.</param>
        public void WritePreference(string key, string value)
        {
            try
            {
                string readFrom = PreferencesPathToRead(PreferencesPath, _legacyPreferences);
                List<string> lines = new List<string>();
                if (File.Exists(readFrom)) lines.AddRange(File.ReadAllLines(readFrom));
                bool replaced = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    int eq = lines[i].IndexOf('=');
                    if (eq < 0) continue;
                    if (string.Equals(lines[i].Substring(0, eq).Trim(), key, StringComparison.Ordinal))
                    {
                        lines[i] = key + "=" + value;
                        replaced = true;
                    }
                }
                if (!replaced) lines.Add(key + "=" + value);
                Directory.CreateDirectory(_settingsRoot);
                File.WriteAllLines(PreferencesPath, lines);
            }
            catch (IOException)
            {
                // Best-effort: a failed save only means the choice is not kept.
            }
            catch (UnauthorizedAccessException)
            {
                // Same.
            }
        }

        /// <summary>
        /// Gets the saved speed in percent of the rated clock, held to 10-1000, or 0 when none is saved.
        /// </summary>
        /// <returns>The speed, or 0.</returns>
        public int SavedSpeedPercent()
        {
            // The same reader as --speed and settings.speed, so a percentage reads the same everywhere.
            return OptionValues.TryPercent(ReadPreference(SpeedPercentKey), RetroCore.Machines.Base.MachineBase.MinSpeedPercent,
                RetroCore.Machines.Base.MachineBase.MaxSpeedPercent, out int percent, out _) ? percent : 0;
        }

        /// <summary>
        /// Gets whether full speed is the saved choice.
        /// </summary>
        /// <returns>True when it is.</returns>
        public bool SavedFullSpeed()
        {
            return string.Equals(ReadPreference(FullSpeedKey), "True", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gets the saved debugger (DAP) port, read the same way as <c>--dap=&lt;port&gt;</c>.
        /// </summary>
        /// <returns>The port, or null when none is saved or the saved text is not a port.</returns>
        public int? SavedDapPort()
        {
            return SavedPort(DapPortKey);
        }

        /// <summary>
        /// Gets the saved command server (MCP) port, read the same way as <c>--mcp=&lt;port&gt;</c>.
        /// </summary>
        /// <returns>The port, or null when none is saved or the saved text is not a port.</returns>
        public int? SavedMcpPort()
        {
            return SavedPort(McpPortKey);
        }

        /// <summary>
        /// Gets the saved choice of when the machine takes the mouse.
        /// </summary>
        /// <returns>The choice; on a click when none is saved.</returns>
        public Input.MouseTake SavedMouseTake()
        {
            Input.MouseTakes.TryParse(ReadPreference(Input.MouseTakes.PreferenceKey), out Input.MouseTake take);
            return take;
        }

        /// <summary>
        /// Gets a saved text choice (the log keys), or null when it is not saved or is empty.
        /// </summary>
        /// <param name="key">The key, for example <see cref="LogToKey"/>.</param>
        /// <returns>The text, or null.</returns>
        public string? SavedText(string key)
        {
            string? text = ReadPreference(key);
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }

        /// <summary>
        /// Saves the speed choice in the window app's form (<c>full-speed=True|False</c>,
        /// <c>speed-percent=N</c>).
        /// </summary>
        /// <param name="percent">The speed in percent, held to 10-1000.</param>
        /// <param name="fullSpeed">Whether to run as fast as the PC can.</param>
        public void SaveSpeed(int percent, bool fullSpeed)
        {
            WritePreference(FullSpeedKey, fullSpeed ? "True" : "False");
            WritePreference(SpeedPercentKey, RetroCore.Machines.Base.MachineBase.ClampSpeedPercent(percent).ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Reads a saved port with the shared port reader.</summary>
        private int? SavedPort(string key)
        {
            return OptionValues.TryPort(ReadPreference(key), out int port, out _) ? port : null;
        }
    }
}
