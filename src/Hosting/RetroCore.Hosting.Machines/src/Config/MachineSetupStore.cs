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

using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// The saved setups of each machine model, on disk: a setup is a saved, named version of one
    /// model (board and BIOS ROM, memory, cards, ports, printers, controllers, which disk images
    /// go in which drive, its own BIOS settings and its own network card address).
    /// </summary>
    /// <remarks>
    /// <para>Design: <c>src/docs/architecture/machine-setups-design.md</c>, with
    /// Ronny's decisions of 2026-11-18. The files, under the machine's home
    /// (<c>ROOT/Machines/&lt;folder&gt;/</c>):</para>
    /// <list type="bullet">
    /// <item><description><c>Setups/&lt;model&gt;/&lt;name&gt;/setup.json</c>: the settings, the same
    /// shape as the old <c>config-&lt;model&gt;.json</c> (<see cref="MachineConfig"/>) with
    /// <see cref="MachineConfig.Name"/>, <see cref="MachineConfig.Model"/> and
    /// <see cref="MachineConfig.Roms"/>. One folder level per model, because one machine folder
    /// holds several boards and a setup of one board cannot run on another (decision 1).</description></item>
    /// <item><description><c>Setups/&lt;model&gt;/&lt;name&gt;/Nvram/</c>: the setup's BIOS settings and
    /// network card address files.</description></item>
    /// <item><description><c>Setups/&lt;model&gt;/.in-use/Nvram/</c>: the battery-backed memory of the
    /// running machine. The machine reads and writes here (through
    /// <c>MachineBase.NvramDirectoryForProgram</c>); "Save over" copies it into the setup and
    /// loading a setup copies the setup's files here. So a change made in BIOS setup reaches the
    /// setup only when the user saves, like every other change (decision 2).</description></item>
    /// <item><description><c>setups-&lt;model&gt;.json</c>: which setup is in use,
    /// <c>{ "Current": "Default" }</c>.</description></item>
    /// </list>
    /// <para>Disk images are only NAMED by a setup, never copied (decision on images): a path
    /// inside the machine's <c>Media</c> folder is written relative to it, so a setup works on
    /// another computer; anything else is kept as a full path. Reading accepts both.</para>
    /// <para>Every method that changes files says what went wrong in plain words through a
    /// <c>problem</c> string and changes nothing when it fails.</para>
    /// </remarks>
    public sealed class MachineSetupStore
    {
        /// <summary>The folder, in the machine home, that holds the setups.</summary>
        public const string SetupsFolderName = "Setups";

        /// <summary>The settings file of one setup.</summary>
        public const string SetupFileName = "setup.json";

        /// <summary>The folder, in a setup, that holds its battery-backed memory files.</summary>
        public const string NvramFolderName = "Nvram";

        /// <summary>The folder, beside the setups of a model, that holds the running machine's battery-backed memory.</summary>
        public const string InUseFolderName = ".in-use";

        /// <summary>The name of the first setup made from a model's older settings (decision 5).</summary>
        public const string DefaultSetupName = "Default";

        /// <summary>Added to an older settings file's name once it became a setup; the file is kept.</summary>
        public const string ConvertedSuffix = ".converted";

        /// <summary>The settings root; the machine folders sit under its Machines sub-folder.</summary>
        private readonly string _root;

        /// <summary>
        /// The models whose setup in use was changed by a load whose battery-backed memory goes
        /// into the running folder only when the next machine is built (see <see cref="Load"/>).
        /// </summary>
        private readonly HashSet<string> _nvramPending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Per model: how to clear the clock bits of its battery-backed memory files, from the
        /// machine that runs it (<see cref="SetClockBits"/>).
        /// </summary>
        private readonly Dictionary<string, NvramClockBitsHandler> _clockBits = new Dictionary<string, NvramClockBitsHandler>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Creates the store over a settings root.
        /// </summary>
        /// <param name="root">
        /// The settings root (<see cref="RetroCorePaths.GetRoot"/> in the programs, a temporary
        /// folder in tests).
        /// </param>
        public MachineSetupStore(string root)
        {
            if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("A settings root is required.", nameof(root));
            _root = root;
        }

        /// <summary>
        /// Gets the machine's home folder: <c>ROOT/Machines/&lt;folder&gt;</c>.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <returns>The folder.</returns>
        public string MachineHome(MachineConfigKey machine)
        {
            return Path.Combine(_root, RetroCorePaths.MachinesSubfolder, machine.FolderName);
        }

        /// <summary>
        /// Gets the folder that holds one model's setups: <c>Setups/&lt;model&gt;</c> in the machine home.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <returns>The folder.</returns>
        public string ModelFolder(MachineConfigKey machine)
        {
            return Path.Combine(MachineHome(machine), SetupsFolderName, machine.MachineId);
        }

        /// <summary>
        /// Gets the folder the running machine keeps its battery-backed memory files in, filled
        /// from the setup in use the first time it is asked for.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <returns>The folder (created).</returns>
        public string InUseNvramFolder(MachineConfigKey machine)
        {
            EnsureSetups(machine);
            string folder = InUseNvramPath(machine);
            if (!Directory.Exists(folder))
            {
                FillInUseNvram(machine);
            }
            return folder;
        }

        /// <summary>
        /// Gets the folder name a setup name is kept under: the characters a folder name cannot
        /// hold (<c>/ \ : * ? " &lt; &gt; |</c>) become <c>-</c>.
        /// </summary>
        /// <param name="name">The setup's name as typed.</param>
        /// <param name="problem">Why the name cannot be used, or null.</param>
        /// <returns>The folder name, or null when the name cannot be used.</returns>
        public static string? FolderNameFor(string? name, out string? problem)
        {
            string trimmed = (name ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                problem = "A setup needs a name.";
                return null;
            }
            char[] chars = trimmed.ToCharArray();
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                bool bad = c == '/' || c == '\\' || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|';
                for (int k = 0; k < invalid.Length && !bad; k++)
                {
                    bad = c == invalid[k];
                }
                if (bad)
                {
                    chars[i] = '-';
                }
            }
            string folder = new string(chars).TrimEnd('.', ' ');
            if (folder.Length == 0 || folder[0] == '.')
            {
                problem = "A setup name cannot start with a dot.";
                return null;
            }
            problem = null;
            return folder;
        }

        /// <summary>
        /// Makes sure a model has setups: the first time, its older settings file
        /// (<c>config-&lt;model&gt;.json</c>), its battery-backed memory files and its ROM choice become
        /// a setup called "Default", which is then the setup in use.
        /// </summary>
        /// <remarks>
        /// <para>Runs once per model; afterwards <c>setups-&lt;model&gt;.json</c> exists and nothing is
        /// done. A model with no older file gets an empty "Default". When setups are already on
        /// disk but nothing says which is in use (copied in by hand), "Default" is used when there
        /// is one, else the first by name.</para>
        /// <para>The older file is renamed to <c>config-&lt;model&gt;.json.converted</c>, never deleted;
        /// the older <c>Nvram</c> files are copied and left where they are.</para>
        /// </remarks>
        /// <param name="machine">The model.</param>
        /// <returns>True when a setup was made or chosen now.</returns>
        public bool EnsureSetups(MachineConfigKey machine)
        {
            if (!machine.IsValid) return false;
            if (File.Exists(PointerPath(machine))) return false;

            try
            {
                List<string> existing = SetupFolders(machine);
                string current;
                if (existing.Count > 0)
                {
                    current = DefaultSetupName;
                    if (FindFolder(machine, DefaultSetupName) == null)
                    {
                        current = ReadNameOf(machine, existing[0]);
                    }
                }
                else
                {
                    ConvertOldSettings(machine);
                    current = DefaultSetupName;
                }
                WritePointer(machine, current);
                FillInUseNvram(machine);
                return true;
            }
            catch (IOException ex)
            {
                RetroCore.Common.Logger.Log("[Setups] could not make the first setup of " + machine + ": " + ex.Message,
                    RetroCore.Common.Logger.LogLevel.Warning);
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                RetroCore.Common.Logger.Log("[Setups] no permission to make the first setup of " + machine + ": " + ex.Message,
                    RetroCore.Common.Logger.LogLevel.Warning);
                return false;
            }
        }

        /// <summary>
        /// Gets the name of the setup in use for a model, making the first setup when there is none.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <returns>The name.</returns>
        public string GetCurrentName(MachineConfigKey machine)
        {
            EnsureSetups(machine);
            try
            {
                string path = PointerPath(machine);
                if (File.Exists(path))
                {
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                    if (doc.RootElement.ValueKind == JsonValueKind.Object
                        && doc.RootElement.TryGetProperty("Current", out JsonElement cur)
                        && cur.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(cur.GetString()))
                    {
                        return cur.GetString()!;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                RetroCore.Common.Logger.Log("[Setups] could not read which setup is in use for " + machine + ": " + ex.Message,
                    RetroCore.Common.Logger.LogLevel.Warning);
            }
            return DefaultSetupName;
        }

        /// <summary>
        /// Lists a model's setups, by name, marking the one in use and any that names an image
        /// that is not on disk.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <returns>The setups, sorted by name.</returns>
        public List<MachineSetupInfo> List(MachineConfigKey machine)
        {
            List<MachineSetupInfo> list = new List<MachineSetupInfo>();
            if (!machine.IsValid) return list;
            string current = GetCurrentName(machine);
            List<string> folders = SetupFolders(machine);
            for (int i = 0; i < folders.Count; i++)
            {
                string name = ReadNameOf(machine, folders[i]);
                MachineConfig? config = ReadSetup(machine, name);
                List<string> missing = config == null ? new List<string>() : MissingImagesOf(config);
                list.Add(new MachineSetupInfo(name, folders[i], string.Equals(name, current, StringComparison.OrdinalIgnoreCase), missing));
            }
            list.Sort(CompareByName);
            return list;
        }

        /// <summary>
        /// Reads one setup's settings, with every image path made full again.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="name">The setup's name.</param>
        /// <returns>The settings, or null when there is no such setup or it belongs to another model.</returns>
        public MachineConfig? ReadSetup(MachineConfigKey machine, string name)
        {
            string? folder = FindFolder(machine, name);
            if (folder == null) return null;
            string file = Path.Combine(ModelFolder(machine), folder, SetupFileName);
            if (!File.Exists(file)) return null;
            MachineConfig config = MachineConfigStore.LoadOrDefault<MachineConfig>(file);
            if (config.Model != null && !string.Equals(config.Model, machine.MachineId, StringComparison.OrdinalIgnoreCase))
            {
                // A setup of another board: its BIOS settings and cards are not this board's.
                return null;
            }
            MakeImagePathsFull(machine, config);
            return config;
        }

        /// <summary>
        /// Gets the images a setup's settings name that are not on disk.
        /// </summary>
        /// <param name="config">The settings, with full paths (as <see cref="ReadSetup"/> gives them).</param>
        /// <returns>The missing images, as full paths.</returns>
        public static List<string> MissingImagesOf(MachineConfig config)
        {
            List<string> missing = new List<string>();
            MountedImage[]? disks = config.Storage?.Disks;
            if (disks != null)
            {
                for (int i = 0; i < disks.Length; i++)
                {
                    string p = disks[i].Path;
                    if (!string.IsNullOrEmpty(p) && !File.Exists(p) && !Directory.Exists(p))
                    {
                        missing.Add(p);
                    }
                }
            }
            if (!string.IsNullOrEmpty(config.Cartridge) && !File.Exists(config.Cartridge))
            {
                missing.Add(config.Cartridge!);
            }
            return missing;
        }

        /// <summary>
        /// Saves settings over an existing setup, with the running machine's battery-backed memory
        /// and the model's ROM choice, and makes it the setup in use.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="name">The setup to save over.</param>
        /// <param name="settings">The settings to save (the running machine's settings).</param>
        /// <param name="problem">What went wrong, or null.</param>
        /// <returns>True when saved.</returns>
        public bool SaveOver(MachineConfigKey machine, string name, MachineConfig settings, out string? problem)
        {
            string? folder = FindFolder(machine, name);
            if (folder == null)
            {
                problem = "There is no setup called '" + name + "'.";
                return false;
            }
            return Write(machine, folder, ReadNameOf(machine, folder), settings, out problem);
        }

        /// <summary>
        /// Saves settings as a new setup, with a copy of the running machine's battery-backed
        /// memory (so the same network card address, decision 4) and the model's ROM choice, and
        /// makes it the setup in use.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="name">The new setup's name.</param>
        /// <param name="settings">The settings to save (the running machine's settings).</param>
        /// <param name="problem">What went wrong, or null.</param>
        /// <returns>True when saved.</returns>
        public bool SaveAs(MachineConfigKey machine, string name, MachineConfig settings, out string? problem)
        {
            string? folder = FolderNameFor(name, out problem);
            if (folder == null) return false;
            EnsureSetups(machine);
            if (Directory.Exists(Path.Combine(ModelFolder(machine), folder)) || FindFolder(machine, name) != null)
            {
                problem = "A setup called '" + name.Trim() + "' (folder '" + folder + "') is already there.";
                return false;
            }
            return Write(machine, folder, name.Trim(), settings, out problem);
        }

        /// <summary>
        /// Makes a setup the one in use: its battery-backed memory files are copied to the running
        /// machine's folder and its ROM choice is written for the model. The caller then builds
        /// the machine again (a running machine cannot change board, BIOS or cards).
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="name">The setup to load.</param>
        /// <param name="problem">What went wrong, or null.</param>
        /// <param name="nvramWhenNextMachineIsBuilt">
        /// True to copy the setup's battery-backed memory files only when the next machine is
        /// built (<see cref="TakePendingNvram"/>), not now. A program that loads a setup while the
        /// old machine still runs needs this: the old machine writes its own memory into the
        /// running folder when it stops, which would otherwise overwrite the loaded setup's.
        /// </param>
        /// <returns>True when loaded.</returns>
        public bool Load(MachineConfigKey machine, string name, out string? problem, bool nvramWhenNextMachineIsBuilt = false)
        {
            string? folder = FindFolder(machine, name);
            if (folder == null)
            {
                problem = "There is no setup called '" + name + "' for " + machine.MachineId + ".";
                return false;
            }
            MachineConfig? config = ReadSetup(machine, name);
            if (config == null)
            {
                problem = "The setup '" + name + "' belongs to another machine, or its settings file cannot be read.";
                return false;
            }
            try
            {
                WritePointer(machine, ReadNameOf(machine, folder));
                if (nvramWhenNextMachineIsBuilt)
                {
                    _nvramPending.Add(machine.CacheKey);
                }
                else
                {
                    _nvramPending.Remove(machine.CacheKey);
                    FillInUseNvram(machine);
                }
                ApplyRoms(machine, config);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                problem = "Could not load the setup '" + name + "': " + ex.Message;
                return false;
            }
            problem = null;
            return true;
        }

        /// <summary>
        /// Puts the running machine's battery-backed memory back to what the setup in use holds
        /// (the answer "throw them away" to "save changes?").
        /// </summary>
        /// <param name="machine">The model.</param>
        public void RevertNvram(MachineConfigKey machine)
        {
            EnsureSetups(machine);
            FillInUseNvram(machine);
        }

        /// <summary>
        /// Copies the battery-backed memory of the setup in use into the running folder when a
        /// load left it for the next machine (<see cref="Load"/>); called as that machine is built,
        /// after the old one has stopped and written its own.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <returns>True when files were waiting and are now in place.</returns>
        public bool TakePendingNvram(MachineConfigKey machine)
        {
            if (!machine.IsValid || !_nvramPending.Remove(machine.CacheKey)) return false;
            FillInUseNvram(machine);
            return true;
        }

        /// <summary>
        /// Drops a wait left by <see cref="Load"/> without copying: the running folder already holds
        /// the same files (no new machine is built).
        /// </summary>
        /// <param name="machine">The model.</param>
        public void ForgetPendingNvram(MachineConfigKey machine)
        {
            if (machine.IsValid) _nvramPending.Remove(machine.CacheKey);
        }

        /// <summary>
        /// Whether the running machine's battery-backed memory files are the same as a setup's.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="name">The setup.</param>
        /// <returns>True when every file is there in both and holds the same bytes.</returns>
        public bool NvramMatches(MachineConfigKey machine, string name)
        {
            string? folder = FindFolder(machine, name);
            string saved = folder == null ? string.Empty : Path.Combine(ModelFolder(machine), folder, NvramFolderName);
            return SameFiles(saved, InUseNvramFolder(machine), ClockBitsFor(machine));
        }

        /// <summary>
        /// Gets a model's ROM choice now (from <c>roms.override.json</c>), files in its ROMs folder
        /// by file name, as a setup keeps it.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <returns>Slot to file, or null when the model uses its normal ROMs.</returns>
        public Dictionary<string, string>? CurrentRomChoice(MachineConfigKey machine)
        {
            return CurrentRoms(machine);
        }

        /// <summary>
        /// Renames a setup (its folder and the name inside it).
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="oldName">The setup's name now.</param>
        /// <param name="newName">The new name.</param>
        /// <param name="problem">What went wrong, or null.</param>
        /// <returns>True when renamed.</returns>
        public bool Rename(MachineConfigKey machine, string oldName, string newName, out string? problem)
        {
            string? from = FindFolder(machine, oldName);
            if (from == null)
            {
                problem = "There is no setup called '" + oldName + "'.";
                return false;
            }
            string? to = FolderNameFor(newName, out problem);
            if (to == null) return false;
            string trimmed = newName.Trim();
            string? taken = FindFolder(machine, trimmed);
            bool sameFolder = string.Equals(from, to, StringComparison.OrdinalIgnoreCase);
            if ((taken != null && !string.Equals(taken, from, StringComparison.OrdinalIgnoreCase))
                || (!sameFolder && Directory.Exists(Path.Combine(ModelFolder(machine), to))))
            {
                problem = "A setup called '" + trimmed + "' (folder '" + to + "') is already there.";
                return false;
            }
            bool wasCurrent = string.Equals(GetCurrentName(machine), ReadNameOf(machine, from), StringComparison.OrdinalIgnoreCase);
            try
            {
                string fromPath = Path.Combine(ModelFolder(machine), from);
                string toPath = Path.Combine(ModelFolder(machine), to);
                if (!string.Equals(from, to, StringComparison.Ordinal))
                {
                    if (sameFolder)
                    {
                        // Only the case of the letters changes: go through another name, as some
                        // file systems treat the two names as one.
                        string step = fromPath + ".renaming";
                        Directory.Move(fromPath, step);
                        Directory.Move(step, toPath);
                    }
                    else
                    {
                        Directory.Move(fromPath, toPath);
                    }
                }
                string file = Path.Combine(toPath, SetupFileName);
                MachineConfig config = MachineConfigStore.LoadOrDefault<MachineConfig>(file);
                config.Name = trimmed;
                MachineConfigStore.Save(file, config);
                if (wasCurrent)
                {
                    WritePointer(machine, trimmed);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                problem = "Could not rename the setup '" + oldName + "': " + ex.Message;
                return false;
            }
            problem = null;
            return true;
        }

        /// <summary>
        /// Deletes a setup's folder (its settings and its battery-backed memory files). The disk
        /// images it names are not in the folder and are never touched. The setup in use cannot
        /// be deleted.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="name">The setup to delete.</param>
        /// <param name="problem">What went wrong, or null.</param>
        /// <returns>True when deleted.</returns>
        public bool Delete(MachineConfigKey machine, string name, out string? problem)
        {
            string? folder = FindFolder(machine, name);
            if (folder == null)
            {
                problem = "There is no setup called '" + name + "'.";
                return false;
            }
            if (string.Equals(GetCurrentName(machine), ReadNameOf(machine, folder), StringComparison.OrdinalIgnoreCase))
            {
                problem = "'" + name + "' is the setup in use; load another setup before deleting it.";
                return false;
            }
            try
            {
                Directory.Delete(Path.Combine(ModelFolder(machine), folder), true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                problem = "Could not delete the setup '" + name + "': " + ex.Message;
                return false;
            }
            problem = null;
            return true;
        }

        /// <summary>
        /// Clears the bits of a battery-backed memory image that its chip changes by itself (a
        /// clock's time and status), leaving the settings.
        /// </summary>
        /// <param name="fileName">The file the image was read from (no folder).</param>
        /// <param name="image">The image, changed in place.</param>
        public delegate void NvramClockBitsHandler(string fileName, Span<byte> image);

        /// <summary>
        /// Tells the store how the running machine of a model clears the clock bits of its
        /// battery-backed memory files, so <see cref="NvramChanged"/> and <see cref="NvramMatches"/>
        /// compare settings and not the time of day. The host sets it when it starts the machine.
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="clockBits">The running machine's handler, or null to compare whole files.</param>
        public void SetClockBits(MachineConfigKey machine, NvramClockBitsHandler? clockBits)
        {
            if (!machine.IsValid) return;
            if (clockBits == null) _clockBits.Remove(machine.CacheKey);
            else _clockBits[machine.CacheKey] = clockBits;
        }

        /// <summary>The clock-bits handler of a model, or null.</summary>
        private NvramClockBitsHandler? ClockBitsFor(MachineConfigKey machine)
        {
            return machine.IsValid && _clockBits.TryGetValue(machine.CacheKey, out NvramClockBitsHandler? h) ? h : null;
        }

        /// <summary>
        /// Whether the running machine's battery-backed memory differs from what the setup in
        /// use holds (a change in BIOS setup that was not saved).
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <returns>True when a file differs, is new, or is gone.</returns>
        public bool NvramChanged(MachineConfigKey machine)
        {
            if (!machine.IsValid) return false;
            // A load waiting for the next machine: the running folder still holds the old
            // machine's memory, which is not a change to the loaded setup.
            if (_nvramPending.Contains(machine.CacheKey)) return false;
            string? folder = FindFolder(machine, GetCurrentName(machine));
            string saved = folder == null ? string.Empty : Path.Combine(ModelFolder(machine), folder, NvramFolderName);
            string inUse = InUseNvramPath(machine);
            if (!Directory.Exists(inUse)) return false;
            return !SameFiles(saved, inUse, ClockBitsFor(machine));
        }

        /// <summary>
        /// Copies the setups kept somewhere else (for example in the repository, for the OS
        /// documents and tests) into a model's setups, each one only when the model has no setup
        /// of that folder name; nothing is overwritten (decision 7).
        /// </summary>
        /// <param name="machine">The model.</param>
        /// <param name="sourceModelFolder">A folder holding one folder per setup, as <see cref="ModelFolder"/> does.</param>
        /// <returns>How many setups were copied.</returns>
        public int CopyMissingSetups(MachineConfigKey machine, string sourceModelFolder)
        {
            if (!machine.IsValid || !Directory.Exists(sourceModelFolder)) return 0;
            EnsureSetups(machine);
            int copied = 0;
            string[] dirs = Directory.GetDirectories(sourceModelFolder);
            for (int i = 0; i < dirs.Length; i++)
            {
                string folder = Path.GetFileName(dirs[i]);
                if (folder.Length == 0 || folder[0] == '.' || !File.Exists(Path.Combine(dirs[i], SetupFileName))) continue;
                string target = Path.Combine(ModelFolder(machine), folder);
                if (Directory.Exists(target)) continue;
                CopyFolder(dirs[i], target);
                copied++;
            }
            return copied;
        }

        /// <summary>
        /// Writes settings into a setup folder (made when new), copies the running machine's
        /// battery-backed memory into it, records the ROM choice, and makes it the setup in use.
        /// </summary>
        private bool Write(MachineConfigKey machine, string folder, string name, MachineConfig settings, out string? problem)
        {
            try
            {
                MachineConfig copy = Copy(settings);
                copy.Name = name;
                copy.Model = machine.MachineId;
                copy.Roms = CurrentRoms(machine);
                MakeImagePathsRelative(machine, copy);

                string dir = Path.Combine(ModelFolder(machine), folder);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, SetupFileName), JsonSerializer.Serialize(copy, MachineConfigStore.JsonOptions));

                // The running machine's BIOS settings and network address become the setup's.
                string inUse = InUseNvramPath(machine);
                string nvram = Path.Combine(dir, NvramFolderName);
                if (Directory.Exists(inUse))
                {
                    ReplaceFiles(inUse, nvram);
                }
                WritePointer(machine, name);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                problem = "Could not save the setup '" + name + "': " + ex.Message;
                return false;
            }
            problem = null;
            return true;
        }

        /// <summary>
        /// Makes "Default" from the model's older settings file, its older battery-backed memory
        /// files and its ROM choice.
        /// </summary>
        private void ConvertOldSettings(MachineConfigKey machine)
        {
            string home = MachineHome(machine);
            string oldFile = Path.Combine(home, machine.FileName);
            MachineConfig config = File.Exists(oldFile)
                ? MachineConfigStore.LoadOrDefault<MachineConfig>(oldFile)
                : new MachineConfig();
            config.Name = DefaultSetupName;
            config.Model = machine.MachineId;
            config.Roms = CurrentRoms(machine);
            MakeImagePathsRelative(machine, config);

            string dir = Path.Combine(ModelFolder(machine), DefaultSetupName);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, SetupFileName), JsonSerializer.Serialize(config, MachineConfigStore.JsonOptions));

            // The model's files in the older shared Nvram folder, copied, not moved: its own
            // (cmos-<model>.bin, ne2000-mac-<model>.bin) and the ones every model in the folder
            // shares (a Macintosh's pram.bin), but not the files named after another model of the
            // folder (cmos-pcat286.bin on the 486 board). A file copied that the machine does not
            // use only sits in the setup's folder.
            string oldNvram = Path.Combine(home, NvramFolderName);
            if (Directory.Exists(oldNvram))
            {
                List<string> others = OtherModelsOf(machine);
                string own = "-" + machine.MachineId + ".bin";
                string[] files = Directory.GetFiles(oldNvram, "*.bin");
                string nvram = Path.Combine(dir, NvramFolderName);
                for (int i = 0; i < files.Length; i++)
                {
                    string fileName = Path.GetFileName(files[i]);
                    bool mine = fileName.EndsWith(own, StringComparison.OrdinalIgnoreCase);
                    bool another = false;
                    for (int k = 0; k < others.Count && !mine && !another; k++)
                    {
                        another = fileName.EndsWith("-" + others[k] + ".bin", StringComparison.OrdinalIgnoreCase);
                    }
                    if (another) continue;
                    Directory.CreateDirectory(nvram);
                    File.Copy(files[i], Path.Combine(nvram, fileName), false);
                }
            }

            if (File.Exists(oldFile))
            {
                string kept = oldFile + ConvertedSuffix;
                if (!File.Exists(kept))
                {
                    File.Move(oldFile, kept);
                }
            }
            RetroCore.Common.Logger.Log("[Setups] " + machine + ": the older settings became the setup '" + DefaultSetupName + "'.",
                RetroCore.Common.Logger.LogLevel.Information);
        }

        /// <summary>
        /// The other models known in the machine's folder: from their settings files
        /// (<c>config-&lt;model&gt;.json</c>, also once converted), their setup pointers and their
        /// setup folders.
        /// </summary>
        private List<string> OtherModelsOf(MachineConfigKey machine)
        {
            List<string> ids = new List<string>();
            string home = MachineHome(machine);
            if (Directory.Exists(home))
            {
                string[] files = Directory.GetFiles(home);
                for (int i = 0; i < files.Length; i++)
                {
                    string n = Path.GetFileName(files[i]);
                    string? id = null;
                    if (n.StartsWith("config-", StringComparison.OrdinalIgnoreCase))
                    {
                        int end = n.IndexOf(".json", StringComparison.OrdinalIgnoreCase);
                        if (end > 7) id = n.Substring(7, end - 7);
                    }
                    else if (n.StartsWith("setups-", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        id = n.Substring(7, n.Length - 7 - 5);
                    }
                    AddOther(ids, id, machine.MachineId);
                }
            }
            string setups = Path.Combine(home, SetupsFolderName);
            if (Directory.Exists(setups))
            {
                string[] dirs = Directory.GetDirectories(setups);
                for (int i = 0; i < dirs.Length; i++)
                {
                    AddOther(ids, Path.GetFileName(dirs[i]), machine.MachineId);
                }
            }
            return ids;
        }

        /// <summary>
        /// Adds a model id to a list when it is another model's and not there yet.
        /// </summary>
        private static void AddOther(List<string> ids, string? id, string own)
        {
            if (string.IsNullOrWhiteSpace(id) || string.Equals(id, own, StringComparison.OrdinalIgnoreCase)) return;
            for (int i = 0; i < ids.Count; i++)
            {
                if (string.Equals(ids[i], id, StringComparison.OrdinalIgnoreCase)) return;
            }
            ids.Add(id!);
        }

        /// <summary>
        /// The model's ROM choice now (from <c>roms.override.json</c>), with files in the
        /// machine's ROMs folder named by file name only; null when there is none.
        /// </summary>
        private Dictionary<string, string>? CurrentRoms(MachineConfigKey machine)
        {
            Dictionary<string, string> pins = RomManager.LoadOverrides(machine.MachineId, MachineHome(machine));
            if (pins.Count == 0) return null;
            string roms = Path.Combine(MachineHome(machine), RetroCorePaths.RomsSubfolder);
            Dictionary<string, string> named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string>.Enumerator e = pins.GetEnumerator();
            while (e.MoveNext())
            {
                named[e.Current.Key] = RelativeIfInside(roms, e.Current.Value);
            }
            return named;
        }

        /// <summary>
        /// Writes a setup's ROM choice as the model's section of <c>roms.override.json</c>, where
        /// the ROM manager reads it when the machine is built. A setup that names no ROM gets the
        /// normal search for every slot.
        /// </summary>
        private void ApplyRoms(MachineConfigKey machine, MachineConfig config)
        {
            string home = MachineHome(machine);
            string roms = Path.Combine(home, RetroCorePaths.RomsSubfolder);
            Dictionary<string, string> full = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (config.Roms != null)
            {
                Dictionary<string, string>.Enumerator e = config.Roms.GetEnumerator();
                while (e.MoveNext())
                {
                    if (string.IsNullOrWhiteSpace(e.Current.Value)) continue;
                    full[e.Current.Key] = Path.IsPathRooted(e.Current.Value)
                        ? e.Current.Value
                        : Path.GetFullPath(Path.Combine(roms, e.Current.Value));
                }
            }
            Dictionary<string, string> now = RomManager.LoadOverrides(machine.MachineId, home);
            if (now.Count == 0 && full.Count == 0) return;
            RomManager.SaveModelOverrides(machine.MachineId, home, full);
        }

        /// <summary>
        /// Puts the setup in use's battery-backed memory files in the running machine's folder,
        /// replacing what is there.
        /// </summary>
        private void FillInUseNvram(MachineConfigKey machine)
        {
            string inUse = InUseNvramPath(machine);
            string? folder = FindFolder(machine, GetCurrentNameRaw(machine));
            string saved = folder == null ? string.Empty : Path.Combine(ModelFolder(machine), folder, NvramFolderName);
            ReplaceFiles(saved, inUse);
        }

        /// <summary>
        /// The setup in use as the pointer file names it, without making the first setup
        /// (for use while it is being made).
        /// </summary>
        private string GetCurrentNameRaw(MachineConfigKey machine)
        {
            try
            {
                string path = PointerPath(machine);
                if (File.Exists(path))
                {
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                    if (doc.RootElement.TryGetProperty("Current", out JsonElement cur) && cur.ValueKind == JsonValueKind.String)
                    {
                        return cur.GetString() ?? DefaultSetupName;
                    }
                }
            }
            catch (JsonException)
            {
                // A broken pointer file reads as "Default".
            }
            return DefaultSetupName;
        }

        /// <summary>
        /// Makes the files of <paramref name="target"/> exactly those of <paramref name="source"/>
        /// (target created; a source that does not exist leaves the target empty).
        /// </summary>
        private static void ReplaceFiles(string source, string target)
        {
            Directory.CreateDirectory(target);
            string[] old = Directory.GetFiles(target);
            for (int i = 0; i < old.Length; i++)
            {
                File.Delete(old[i]);
            }
            if (source.Length == 0 || !Directory.Exists(source)) return;
            string[] files = Directory.GetFiles(source);
            for (int i = 0; i < files.Length; i++)
            {
                File.Copy(files[i], Path.Combine(target, Path.GetFileName(files[i])), true);
            }
        }

        /// <summary>
        /// Whether two folders hold the same files with the same bytes (a missing folder holds none).
        /// </summary>
        private static bool SameFiles(string a, string b, NvramClockBitsHandler? clockBits)
        {
            string[] fa = a.Length > 0 && Directory.Exists(a) ? Directory.GetFiles(a) : Array.Empty<string>();
            string[] fb = b.Length > 0 && Directory.Exists(b) ? Directory.GetFiles(b) : Array.Empty<string>();
            if (fa.Length != fb.Length) return false;
            for (int i = 0; i < fa.Length; i++)
            {
                string other = Path.Combine(b, Path.GetFileName(fa[i]));
                if (!File.Exists(other)) return false;
                byte[] x = File.ReadAllBytes(fa[i]);
                byte[] y = File.ReadAllBytes(other);
                if (clockBits != null)
                {
                    // A battery-backed clock writes its time into its own memory every second;
                    // that is not a change of settings (IBatteryBackedMemory.ClearClockBits).
                    string fileName = Path.GetFileName(fa[i]);
                    clockBits(fileName, x);
                    clockBits(fileName, y);
                }
                if (!new ReadOnlySpan<byte>(x).SequenceEqual(y)) return false;
            }
            return true;
        }

        /// <summary>
        /// Copies a folder and everything in it.
        /// </summary>
        private static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            string[] files = Directory.GetFiles(from);
            for (int i = 0; i < files.Length; i++)
            {
                File.Copy(files[i], Path.Combine(to, Path.GetFileName(files[i])), false);
            }
            string[] dirs = Directory.GetDirectories(from);
            for (int i = 0; i < dirs.Length; i++)
            {
                CopyFolder(dirs[i], Path.Combine(to, Path.GetFileName(dirs[i])));
            }
        }

        /// <summary>
        /// A separate copy of settings (through the same JSON form the file has).
        /// </summary>
        private static MachineConfig Copy(MachineConfig settings)
        {
            string json = JsonSerializer.Serialize(settings ?? new MachineConfig(), MachineConfigStore.JsonOptions);
            return JsonSerializer.Deserialize<MachineConfig>(json, MachineConfigStore.JsonOptions) ?? new MachineConfig();
        }

        /// <summary>
        /// Writes image paths inside the machine's Media folder relative to it.
        /// </summary>
        private void MakeImagePathsRelative(MachineConfigKey machine, MachineConfig config)
        {
            string media = Path.Combine(MachineHome(machine), RetroCorePaths.MediaSubfolder);
            MountedImage[]? disks = config.Storage?.Disks;
            if (disks != null)
            {
                for (int i = 0; i < disks.Length; i++)
                {
                    disks[i].Path = RelativeIfInside(media, disks[i].Path);
                }
            }
            if (!string.IsNullOrEmpty(config.Cartridge))
            {
                config.Cartridge = RelativeIfInside(media, config.Cartridge!);
            }
        }

        /// <summary>
        /// Makes relative image paths full again, against the machine's Media folder.
        /// </summary>
        private void MakeImagePathsFull(MachineConfigKey machine, MachineConfig config)
        {
            string media = Path.Combine(MachineHome(machine), RetroCorePaths.MediaSubfolder);
            MountedImage[]? disks = config.Storage?.Disks;
            if (disks != null)
            {
                for (int i = 0; i < disks.Length; i++)
                {
                    if (!string.IsNullOrEmpty(disks[i].Path) && !Path.IsPathRooted(disks[i].Path))
                    {
                        disks[i].Path = Path.GetFullPath(Path.Combine(media, disks[i].Path));
                    }
                }
            }
            if (!string.IsNullOrEmpty(config.Cartridge) && !Path.IsPathRooted(config.Cartridge))
            {
                config.Cartridge = Path.GetFullPath(Path.Combine(media, config.Cartridge!));
            }
        }

        /// <summary>
        /// A path relative to a folder (with forward slashes) when it is inside it, else the path as it is.
        /// </summary>
        private static string RelativeIfInside(string folder, string path)
        {
            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) return path;
            string full = Path.GetFullPath(path);
            string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return path;
            return full.Substring(root.Length).Replace('\\', '/');
        }

        /// <summary>
        /// The setup folders of a model (folders holding a <c>setup.json</c>, not starting with a dot), sorted.
        /// </summary>
        private List<string> SetupFolders(MachineConfigKey machine)
        {
            List<string> result = new List<string>();
            string dir = ModelFolder(machine);
            if (!Directory.Exists(dir)) return result;
            string[] dirs = Directory.GetDirectories(dir);
            for (int i = 0; i < dirs.Length; i++)
            {
                string name = Path.GetFileName(dirs[i]);
                if (name.Length == 0 || name[0] == '.') continue;
                if (!File.Exists(Path.Combine(dirs[i], SetupFileName))) continue;
                result.Add(name);
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        /// <summary>
        /// The folder of the setup with a name (the name inside setup.json, else the folder name), or null.
        /// </summary>
        private string? FindFolder(MachineConfigKey machine, string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string wanted = name!.Trim();
            List<string> folders = SetupFolders(machine);
            for (int i = 0; i < folders.Count; i++)
            {
                if (string.Equals(ReadNameOf(machine, folders[i]), wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return folders[i];
                }
            }
            return null;
        }

        /// <summary>
        /// The name a setup folder holds in its setup.json, else the folder name.
        /// </summary>
        private string ReadNameOf(MachineConfigKey machine, string folder)
        {
            string file = Path.Combine(ModelFolder(machine), folder, SetupFileName);
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("Name", out JsonElement n)
                    && n.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(n.GetString()))
                {
                    return n.GetString()!;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                // A setup whose file cannot be read is listed by its folder name.
            }
            return folder;
        }

        /// <summary>
        /// Records which setup is in use.
        /// </summary>
        private void WritePointer(MachineConfigKey machine, string name)
        {
            string path = PointerPath(machine);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Dictionary<string, string> pointer = new Dictionary<string, string> { { "Current", name } };
            File.WriteAllText(path, JsonSerializer.Serialize(pointer, MachineConfigStore.JsonOptions));
        }

        /// <summary>
        /// The file that says which setup is in use: <c>setups-&lt;model&gt;.json</c> in the machine home.
        /// </summary>
        private string PointerPath(MachineConfigKey machine)
        {
            return Path.Combine(MachineHome(machine), "setups-" + machine.MachineId + ".json");
        }

        /// <summary>
        /// The running machine's battery-backed memory folder (not created).
        /// </summary>
        private string InUseNvramPath(MachineConfigKey machine)
        {
            return Path.Combine(ModelFolder(machine), InUseFolderName, NvramFolderName);
        }

        /// <summary>
        /// Orders setups by name, without case.
        /// </summary>
        private static int CompareByName(MachineSetupInfo a, MachineSetupInfo b)
        {
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        }
    }
}
