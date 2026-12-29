//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;

using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// The <c>machine.export-setup</c> / <c>machine.import-setup</c> commands (one named setup as one
    /// file and back) and the <c>machine.export</c> / <c>machine.import</c> commands (a whole machine
    /// folder as one backup file and back), all through <see cref="MachineArchive"/>. The same work
    /// as File &gt; Export setup, Import setup, Export machine (backup) and Import machine (backup)
    /// in the window app, for both programs and MCP clients (house UI guide sections 13 and 17).
    /// </summary>
    /// <remarks>
    /// No .ini line: these are actions, not settings. The folders are the data root's Machines and
    /// Exports (<see cref="MachineArchive.ForThisProcess"/>), so a test run that gave its own folders
    /// (<c>RetroCorePaths.UseFoldersUntilDisposed</c>) works in its own folder.
    /// </remarks>
    [CommandModule(Name = ModuleName, Category = CommandCategories.Machine, Description = "Export one setup of a machine (its settings and the disk images and ROMs it uses) as one .retrocore-setup file and import it as a new setup; and back up a whole machine folder as one .retrocore-machine file.")]
    public sealed class MachineArchiveCommandModule
    {
        /// <summary>The module's name; the bootstrap registers it itself and skips it in the scan.</summary>
        public const string ModuleName = "machine-archive";

        /// <summary>The whole-machine backup export command.</summary>
        public const string ExportCommand = "machine.export";

        /// <summary>The whole-machine backup import command.</summary>
        public const string ImportCommand = "machine.import";

        /// <summary>The setup export command.</summary>
        public const string ExportSetupCommand = "machine.export-setup";

        /// <summary>The setup import command.</summary>
        public const string ImportSetupCommand = "machine.import-setup";

        /// <summary>The word that lets <c>machine.import</c> replace a machine folder that is there: <c>machine.import replace &lt;file&gt;</c>. A plain word, not "--replace": a line with "--replace" never reached this command in a test (2026-12-04). The cause was the shared command dispatcher, which took any word starting with "--" as an option and threw away the ones a command does not have, together with the next word; that is fixed (such a word now reaches the command as typed), and the plain word stays the command's form.</summary>
        public const string ReplaceSwitch = "replace";

        /// <summary>The word for "give it a new name" when the name is taken: <c>machine.import new-name &lt;file&gt;</c>, <c>machine.import-setup &lt;files&gt; new-name</c>.</summary>
        public const string NewNameSwitch = "new-name";

        /// <summary>The word for "overwrite" (the old one is kept as a dated copy) in <c>machine.import-setup</c>; <see cref="ReplaceSwitch"/> means the same there.</summary>
        public const string OverwriteSwitch = "overwrite";

        /// <summary>The word in <c>machine.import-setup</c> that leaves out the names after it.</summary>
        public const string SkipSwitch = "skip";

        /// <summary>The word in <c>machine.export-setup</c> for every setup of every machine.</summary>
        public const string AllSwitch = "all";

        /// <summary>
        /// The version of RetroCore written into an export: the program's own version text.
        /// </summary>
        /// <returns>The version, or "unknown".</returns>
        public static string AppVersion()
        {
            Assembly? program = Assembly.GetEntryAssembly() ?? typeof(MachineArchiveCommandModule).Assembly;
            string? text = program.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (string.IsNullOrWhiteSpace(text)) text = program.GetName().Version?.ToString();
            return string.IsNullOrWhiteSpace(text) ? "unknown" : text;
        }

        /// <summary>
        /// What the manifest says about a machine folder: the catalogue's models kept in it and the
        /// description of the first, from the machine catalogue.
        /// </summary>
        /// <param name="catalogue">The machine catalogue, or null.</param>
        /// <param name="folderName">The machine folder's name.</param>
        /// <returns>The facts for the manifest.</returns>
        public static MachineArchiveInfo InfoFor(IMachineCatalogue? catalogue, string folderName)
        {
            List<string> types = new List<string>();
            string description = string.Empty;
            if (catalogue != null)
            {
                IReadOnlyList<MachineCatalogueEntry> entries = catalogue.Entries;
                for (int i = 0; i < entries.Count; i++)
                {
                    if (!string.Equals(entries[i].FolderName, folderName, StringComparison.OrdinalIgnoreCase)) continue;
                    types.Add(entries[i].Id);
                    if (description.Length == 0) description = entries[i].ShortDescription ?? string.Empty;
                }
            }
            return new MachineArchiveInfo { MachineTypes = types.ToArray(), Description = description, AppVersion = AppVersion() };
        }

        /// <summary>
        /// The machine folder a setup file goes into in THIS program: the catalogue's folder for the
        /// file's machine type. A file of a machine type this program does not have is refused.
        /// </summary>
        /// <param name="catalogue">The machine catalogue, or null (then the file's own folder is used).</param>
        /// <param name="file">The setup file.</param>
        /// <param name="folder">The machine folder, or null for the file's own.</param>
        /// <returns>Null when it can be imported; why not otherwise.</returns>
        public static string? FolderForSetupFile(IMachineCatalogue? catalogue, string file, out string? folder)
        {
            folder = null;
            MachineArchiveManifest? manifest = MachineArchive.ReadManifest(file, out string? problem);
            if (manifest == null) return problem + " Nothing was imported.";
            if (catalogue == null || manifest.Kind != MachineArchive.KindSetup) return null;
            MachineCatalogueEntry? entry = catalogue.FindById(manifest.MachineId);
            if (entry == null)
            {
                return Path.GetFileName(file) + " holds a setup of the machine type '" + manifest.MachineId + "', which this RetroCore does not have ('machine.list'). Nothing was imported.";
            }
            folder = MachineStartSettings.KeyFor(entry).FolderName;
            return null;
        }

        /// <summary>
        /// Every machine type in the catalogue, once each, as the folder-and-board key its setups are
        /// kept under: what an export of all machines goes through.
        /// </summary>
        /// <param name="catalogue">The machine catalogue, or null (then none).</param>
        /// <returns>The keys.</returns>
        public static List<MachineConfigKey> AllMachineKeys(IMachineCatalogue? catalogue)
        {
            List<MachineConfigKey> keys = new List<MachineConfigKey>();
            if (catalogue == null) return keys;
            IReadOnlyList<MachineCatalogueEntry> entries = catalogue.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                MachineConfigKey key = MachineStartSettings.KeyFor(entries[i]);
                if (key.IsValid && !keys.Contains(key)) keys.Add(key);
            }
            return keys;
        }

        /// <summary>
        /// The <see cref="MachineArchive.SetupFolderLookup"/> over this program's catalogue
        /// (<see cref="FolderForSetupFile"/>).
        /// </summary>
        /// <param name="catalogue">The machine catalogue, or null.</param>
        /// <returns>The lookup.</returns>
        public static MachineArchive.SetupFolderLookup FolderLookup(IMachineCatalogue? catalogue)
        {
            return (string file, out string? folder) => FolderForSetupFile(catalogue, file, out folder);
        }

        /// <summary>
        /// The files a typed list names: each file as it is, each folder as every setup and machine
        /// file in it (sorted by name). A name that is not a full path is looked for in the Exports folder.
        /// </summary>
        /// <param name="names">The typed files and folders.</param>
        /// <param name="problem">The first name that is neither a file nor a folder, in words; null when all are.</param>
        /// <returns>The files, full paths.</returns>
        public static List<string> FilesOf(IReadOnlyList<string> names, out string? problem)
        {
            problem = null;
            List<string> files = new List<string>();
            for (int i = 0; i < names.Count; i++)
            {
                string? path = PathOf(names[i]);
                if (path == null) continue;
                if (Directory.Exists(path))
                {
                    List<string> found = new List<string>();
                    string[] setups = Directory.GetFiles(path, "*" + MachineArchive.SetupExtension);
                    string[] machines = Directory.GetFiles(path, "*" + MachineArchive.Extension);
                    for (int k = 0; k < setups.Length; k++) found.Add(setups[k]);
                    for (int k = 0; k < machines.Length; k++) found.Add(machines[k]);
                    found.Sort(StringComparer.OrdinalIgnoreCase);
                    files.AddRange(found);
                }
                else if (File.Exists(path))
                {
                    files.Add(path);
                }
                else if (problem == null)
                {
                    problem = "there is no file or folder " + path + ".";
                }
            }
            return files;
        }

        /// <summary>
        /// Splits a typed line into words; a word in double quotes may hold spaces.
        /// </summary>
        /// <param name="text">The line.</param>
        /// <returns>The words, without their quotes.</returns>
        public static List<string> Words(string? text)
        {
            List<string> words = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return words;
            System.Text.StringBuilder word = new System.Text.StringBuilder();
            bool quoted = false;
            bool any = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"')
                {
                    quoted = !quoted;
                    any = true;
                }
                else if (char.IsWhiteSpace(c) && !quoted)
                {
                    if (any) words.Add(word.ToString());
                    word.Clear();
                    any = false;
                }
                else
                {
                    word.Append(c);
                    any = true;
                }
            }
            if (any) words.Add(word.ToString());
            return words;
        }

        /// <summary>
        /// Exports one named setup of a machine type.
        /// </summary>
        /// <param name="machine">The machine type's catalogue id (see machine.list).</param>
        /// <param name="setup">The setup's name (in quotes when it has spaces).</param>
        /// <param name="file">Where to write, a full path; empty for the Exports folder.</param>
        /// <param name="ctx">Context.</param>
        [Command(ExportSetupCommand, Description = "Export ONE setup of a machine type as one .retrocore-setup file: its settings, its BIOS settings and only the disk images, cartridge and ROMs it uses. 'machine.export-setup pcat486 \"DOS 6.22\"' writes '<machine> <setup> <date> <time>.retrocore-setup' into the home's Exports folder; add a full path to write that file instead (an existing file is never overwritten). 'machine.export-setup all' exports EVERY setup of every machine, one file per setup ('<machine> - <setup>.retrocore-setup'), into a new folder 'Exports\\All machines <date> <time>'; the free space for the whole set is checked first. 'machine.setup.list' lists the setups. File > Export setup does the same.")]
        public void ExportSetup(
            [Arg(Name = "machine", Description = "The machine type's catalogue id, or all for every setup of every machine.", Required = true)] string machine,
            [Arg(Name = "setup", Description = "The setup's name, in quotes when it has spaces; leave out with all.", Required = false)] string? setup,
            [Arg(Name = "file", Description = "The file to write, a full path; leave out for the Exports folder.", Required = false, Rest = true)] string? file,
            ICommandContext ctx)
        {
            IMachineCatalogue? catalogue = ctx.Services?.GetService(typeof(IMachineCatalogue)) as IMachineCatalogue;
            if (string.Equals((machine ?? string.Empty).Trim(), AllSwitch, StringComparison.OrdinalIgnoreCase))
            {
                ExportAll(catalogue, ctx);
                return;
            }
            if (string.IsNullOrWhiteSpace(setup))
            {
                ctx.Output.WriteError(ExportSetupCommand + ": name the setup to export ('machine.setup.list' lists them), or write 'machine.export-setup all'.");
                return;
            }
            MachineCatalogueEntry? entry = catalogue?.FindById((machine ?? string.Empty).Trim());
            if (entry == null)
            {
                ctx.Output.WriteError(ExportSetupCommand + ": there is no machine type '" + machine + "' ('machine.list' shows them).");
                return;
            }
            MachineConfigKey key = MachineStartSettings.KeyFor(entry);
            string setupName = Unquote(setup) ?? string.Empty;

            IMachineSession? session = ctx.Services?.GetService(typeof(IMachineSession)) as IMachineSession;
            MachineCatalogueEntry? running = session?.CurrentEntry;
            if (running != null && string.Equals(running.Id, entry.Id, StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteLine(ExportSetupCommand + ": " + running.DisplayName + " is running; disks it writes during the export may not be a clean copy. Stop it first for a clean copy.");
            }

            MachineArchive archive = MachineArchive.ForThisProcess();
            ctx.Output.WriteLine(ExportSetupCommand + ": exporting the setup '" + setupName + "' of " + entry.Id + "; this can take a while for big disks.");
            MachineArchiveResult result = archive.ExportSetup(key, setupName, InfoFor(catalogue, key.FolderName), Unquote(file), false, Reporter(ctx, ExportSetupCommand), CancellationToken.None);
            Report(ctx, ExportSetupCommand, result);
        }

        /// <summary>
        /// Imports one setup file as a new named setup.
        /// </summary>
        /// <param name="file">The file: a full path, or a file name in the Exports folder.</param>
        /// <param name="ctx">Context.</param>
        [Command(ImportSetupCommand, Description = "Import setup files made by machine.export-setup or File > Export setup as setups of their machine types: 'machine.import-setup D:\\Backup\\dos.retrocore-setup', just the file name for a file in the Exports folder, several files, or a folder (every .retrocore-setup and .retrocore-machine file in it, for example the folder of 'machine.export-setup all'). Every file's size and check sum are checked first; a wrong or damaged file is refused and nothing of it is imported. When a setup's name is taken: 'new-name' (the default) names it '<name> (2)'; 'overwrite' (or 'replace') gives it the name and keeps the old setup as '<name> (old copy <date> <time>)'. A whole-machine file in the list whose machine is there: new-name brings its setups in as new setups of that machine, overwrite replaces the machine and keeps the old folder as a copy. 'skip <names>' at the end leaves out files whose setup, machine or file name is listed (in quotes when it has spaces). A disk image or ROM is never overwritten. Example: 'machine.import-setup \"D:\\Backup\\All machines 2026-12-04 1200\" overwrite skip c64 \"pcat486 - Windows\"'. Load a setup with machine.setup.load or in the Setups tab. File > Import setup does the same.")]
        public void ImportSetup(
            [Arg(Name = "files", Description = "Files or folders (full paths, or names in the Exports folder), then optional new-name or overwrite, then optional skip and names.", Required = true, Rest = true)] string file,
            ICommandContext ctx)
        {
            IMachineCatalogue? catalogue = ctx.Services?.GetService(typeof(IMachineCatalogue)) as IMachineCatalogue;

            // The whole line as one file first (a path with spaces typed without quotes), then words.
            List<string> names = new List<string>();
            MachineArchiveNameChoice choice = MachineArchiveNameChoice.NewName;
            List<string> skip = new List<string>();
            string? whole = PathOf(file);
            if (whole != null && (File.Exists(whole) || Directory.Exists(whole)))
            {
                names.Add(whole);
            }
            else
            {
                List<string> words = Words(file);
                bool skipping = false;
                for (int i = 0; i < words.Count; i++)
                {
                    string w = words[i];
                    if (skipping) skip.Add(w);
                    else if (string.Equals(w, SkipSwitch, StringComparison.OrdinalIgnoreCase)) skipping = true;
                    else if (string.Equals(w, NewNameSwitch, StringComparison.OrdinalIgnoreCase)) choice = MachineArchiveNameChoice.NewName;
                    else if (string.Equals(w, OverwriteSwitch, StringComparison.OrdinalIgnoreCase) || string.Equals(w, ReplaceSwitch, StringComparison.OrdinalIgnoreCase)) choice = MachineArchiveNameChoice.Replace;
                    else names.Add(w);
                }
            }
            if (names.Count == 0)
            {
                ctx.Output.WriteError(ImportSetupCommand + ": name the file or folder to import.");
                return;
            }
            List<string> files = FilesOf(names, out string? missing);
            if (missing != null)
            {
                ctx.Output.WriteError(ImportSetupCommand + ": " + missing + " Nothing was imported.");
                return;
            }
            if (files.Count == 0)
            {
                ctx.Output.WriteError(ImportSetupCommand + ": there is no " + MachineArchive.SetupExtension + " or " + MachineArchive.Extension + " file in " + string.Join(", ", names) + ". Nothing was imported.");
                return;
            }

            MachineArchive archive = MachineArchive.ForThisProcess();
            List<MachineArchiveImportItem> items = archive.Inspect(files, FolderLookup(catalogue));
            for (int i = 0; i < items.Count; i++)
            {
                MachineArchiveImportItem item = items[i];
                item.Choice = choice;
                if (Skipped(item, skip)) item.Include = false;
                string state = item.Problem != null ? "cannot be imported: " + item.Problem
                    : !item.Include ? "skipped"
                    : item.NameTaken ? "name taken: " + (choice == MachineArchiveNameChoice.Replace ? OverwriteSwitch + " (the old one is kept as a dated copy)" : NewNameSwitch)
                    : "new";
                ctx.Output.WriteLine(ImportSetupCommand + ": " + item.Label + " (" + RetroCoreHome.DescribeSize(item.Size) + ", " + Path.GetFileName(item.File) + "): " + state);
            }

            ctx.Output.WriteLine(ImportSetupCommand + ": importing; this can take a while for big disks.");
            MachineArchiveBatchResult result = archive.ImportMany(items, Reporter(ctx, ImportSetupCommand), CancellationToken.None);
            if (result.Ok) ctx.Output.WriteLine(ImportSetupCommand + ": " + result.Message);
            else ctx.Output.WriteError(ImportSetupCommand + ": " + result.Message);
        }

        /// <summary>
        /// Backs up one whole machine folder.
        /// </summary>
        /// <param name="machine">A catalogue id (its machine folder is exported) or a machine folder's name.</param>
        /// <param name="file">Where to write, a full path; empty for the Exports folder.</param>
        /// <param name="ctx">Context.</param>
        [Command(ExportCommand, Description = "Back up a WHOLE machine as one .retrocore-machine file: every setup, ROM and disk and tape image (the whole folder Machines\\<machine> in the home). 'machine.export c64' writes '<machine> <date> <time>.retrocore-machine' into the home's Exports folder; 'machine.export c64 D:\\Backup\\c64.retrocore-machine' writes that file (an existing file is never overwritten). The machine may be a catalogue id (see machine.list) or a folder name in Machines. Stop the machine first for a clean copy of its disks. To share one setup use machine.export-setup. File > Export machine (backup) does the same.")]
        public void Export(
            [Arg(Name = "machine", Description = "A catalogue id or a machine folder name.", Required = true)] string machine,
            [Arg(Name = "file", Description = "The file to write, a full path; leave out for the Exports folder.", Required = false, Rest = true)] string? file,
            ICommandContext ctx)
        {
            IMachineCatalogue? catalogue = ctx.Services?.GetService(typeof(IMachineCatalogue)) as IMachineCatalogue;
            string? folderName = FolderOf(catalogue, machine);
            if (folderName == null)
            {
                ctx.Output.WriteError(ExportCommand + ": there is no machine '" + machine + "': not a catalogue id ('machine.list') and no folder of that name in " + MachineArchive.ForThisProcess().MachinesFolder + ".");
                return;
            }

            IMachineSession? session = ctx.Services?.GetService(typeof(IMachineSession)) as IMachineSession;
            MachineCatalogueEntry? running = session?.CurrentEntry;
            if (running != null && string.Equals(running.FolderName, folderName, StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteLine(ExportCommand + ": " + running.DisplayName + " is running; disks it writes during the export may not be a clean copy. Stop it first for a clean copy.");
            }

            MachineArchive archive = MachineArchive.ForThisProcess();
            ctx.Output.WriteLine(ExportCommand + ": exporting " + folderName + "; this can take a while for big disks.");
            MachineArchiveResult result = archive.Export(folderName, InfoFor(catalogue, folderName), Unquote(file), false, Reporter(ctx, ExportCommand), CancellationToken.None);
            Report(ctx, ExportCommand, result);
        }

        /// <summary>
        /// Restores one whole-machine backup.
        /// </summary>
        /// <param name="file">"replace" or "new-name" (optional), then the file: a full path, or a file name in the Exports folder.</param>
        /// <param name="ctx">Context.</param>
        [Command(ImportCommand, Description = "Restore a whole-machine backup made by machine.export or File > Export machine (backup): 'machine.import D:\\Backup\\c64.retrocore-machine', or just the file name for a file in the Exports folder. Every file's size and check sum are checked first; a wrong or damaged file is refused and nothing is imported. When that machine's folder is there already nothing happens unless you choose: 'machine.import replace <file>' puts the backup in its place and keeps the old folder beside it as '<machine> (old copy <date> <time>)'; 'machine.import new-name <file>' brings every setup in the backup in as a NEW setup of that machine ('<name> (2)' where a name is taken), with the disk images and ROMs it uses, and leaves what is there untouched. To add one setup use machine.import-setup. File > Import machine (backup) does the same.")]
        public void Import(
            [Arg(Name = "file", Description = "Optional replace or new-name, then the file: a full path, or a file name in the Exports folder.", Required = true, Rest = true)] string file,
            ICommandContext ctx)
        {
            string text = (file ?? string.Empty).Trim();
            bool replace = false;
            bool newName = false;
            if (text.StartsWith(ReplaceSwitch + " ", StringComparison.OrdinalIgnoreCase))
            {
                replace = true;
                text = text.Substring(ReplaceSwitch.Length).Trim();
            }
            else if (text.StartsWith(NewNameSwitch + " ", StringComparison.OrdinalIgnoreCase))
            {
                newName = true;
                text = text.Substring(NewNameSwitch.Length).Trim();
            }
            string? path = PathOf(text);
            if (path == null)
            {
                ctx.Output.WriteError(ImportCommand + ": name the file to import.");
                return;
            }

            MachineArchive archive = MachineArchive.ForThisProcess();
            ctx.Output.WriteLine(ImportCommand + ": importing " + path + "; this can take a while for big disks.");
            MachineArchiveNameChoice choice = replace ? MachineArchiveNameChoice.Replace : newName ? MachineArchiveNameChoice.NewName : MachineArchiveNameChoice.Ask;
            MachineArchiveResult result = archive.Import(path, choice, Reporter(ctx, ImportCommand), CancellationToken.None);
            if (result.NeedsReplace)
            {
                ctx.Output.WriteError(ImportCommand + ": " + result.Message + " Here: '" + ImportCommand + " " + ReplaceSwitch + " " + path + "' or '" + ImportCommand + " " + NewNameSwitch + " " + path + "'.");
                return;
            }
            Report(ctx, ImportCommand, result);
        }

        /// <summary>
        /// Whether a list item is named after "skip": its setup's name, "machine - setup", its machine
        /// type or folder, or its file's name (with or without the extension), letter case ignored.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <param name="skip">The names after "skip".</param>
        /// <returns>True when it is to be left out.</returns>
        public static bool Skipped(MachineArchiveImportItem item, List<string> skip)
        {
            string fileName = Path.GetFileName(item.File);
            string stem = Path.GetFileNameWithoutExtension(item.File);
            for (int i = 0; i < skip.Count; i++)
            {
                string n = skip[i].Trim();
                if (n.Length == 0) continue;
                if (string.Equals(n, item.Label, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(n, item.SetupName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(n, item.MachineId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(n, item.MachineName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(n, fileName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(n, stem, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The 'machine.export-setup all' form: every setup of every machine, one file each.</summary>
        private static void ExportAll(IMachineCatalogue? catalogue, ICommandContext ctx)
        {
            IMachineSession? session = ctx.Services?.GetService(typeof(IMachineSession)) as IMachineSession;
            MachineCatalogueEntry? running = session?.CurrentEntry;
            if (running != null)
            {
                ctx.Output.WriteLine(ExportSetupCommand + ": " + running.DisplayName + " is running; disks it writes during the export may not be a clean copy. Stop it first for a clean copy.");
            }
            MachineArchive archive = MachineArchive.ForThisProcess();
            ctx.Output.WriteLine(ExportSetupCommand + ": exporting every setup of every machine, one file each; this can take a while for big disks.");
            MachineArchiveResult result = archive.ExportAll(AllMachineKeys(catalogue), folder => InfoFor(catalogue, folder), Reporter(ctx, ExportSetupCommand), CancellationToken.None);
            Report(ctx, ExportSetupCommand, result);
        }

        /// <summary>
        /// Takes the quotes off a file name typed with them ("D:\My Backups\c64.retrocore-machine"):
        /// the file argument takes the rest of the line as typed, quotes included.
        /// </summary>
        /// <param name="text">What was typed.</param>
        /// <returns>The text without one pair of surrounding quotes; null for nothing.</returns>
        public static string? Unquote(string? text)
        {
            if (text == null) return null;
            string t = text.Trim();
            if (t.Length >= 2 && ((t[0] == '"' && t[t.Length - 1] == '"') || (t[0] == '\'' && t[t.Length - 1] == '\'')))
            {
                t = t.Substring(1, t.Length - 2);
            }
            return t.Length == 0 ? null : t;
        }

        /// <summary>A typed file: without quotes, and in the Exports folder when it is not a full path.</summary>
        private static string? PathOf(string? typed)
        {
            string? path = Unquote(typed);
            if (string.IsNullOrWhiteSpace(path)) return null;
            return Path.IsPathFullyQualified(path) ? path : Path.Combine(MachineArchive.ForThisProcess().ExportsFolder, path);
        }

        /// <summary>The machine folder a typed machine names: a catalogue id's folder, or a folder in Machines.</summary>
        private static string? FolderOf(IMachineCatalogue? catalogue, string machine)
        {
            string typed = (machine ?? string.Empty).Trim();
            if (typed.Length == 0) return null;
            MachineCatalogueEntry? entry = catalogue?.FindById(typed);
            if (entry != null && !string.IsNullOrWhiteSpace(entry.FolderName)) return entry.FolderName;
            if (typed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            return Directory.Exists(Path.Combine(MachineArchive.ForThisProcess().MachinesFolder, typed)) ? typed : null;
        }

        /// <summary>Prints a progress line at every tenth.</summary>
        private static MachineArchive.ProgressReport Reporter(ICommandContext ctx, string command)
        {
            int lastTenth = 0;
            return (done, total, _) =>
            {
                if (total <= 0) return;
                int tenth = (int)(done * 10 / total);
                if (tenth <= lastTenth) return;
                lastTenth = tenth;
                ctx.Output.WriteLine(command + ": " + (tenth * 10).ToString(System.Globalization.CultureInfo.InvariantCulture) + "% (" + RetroCoreHome.DescribeSize(done) + " of " + RetroCoreHome.DescribeSize(total) + ")");
            };
        }

        /// <summary>Writes the result line.</summary>
        private static void Report(ICommandContext ctx, string command, MachineArchiveResult result)
        {
            if (result.Ok) ctx.Output.WriteLine(command + ": " + result.Message);
            else ctx.Output.WriteError(command + ": " + result.Message);
        }
    }
}
