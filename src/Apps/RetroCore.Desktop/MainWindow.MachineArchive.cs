//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Platform.Storage;
using Avalonia.Threading;

using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Abstractions.Paths;

using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// File &gt; Export setup and Import setup (one named setup with the disk images and ROMs it uses,
    /// as one <c>.retrocore-setup</c> file), and File &gt; Export machine (backup) and Import machine
    /// (backup) (a whole machine folder as one <c>.retrocore-machine</c> file); house UI guide
    /// section 17, Ronny 2026-12-03 and 2026-12-04. All through the shared <see cref="MachineArchive"/>
    /// that the <c>machine.export-setup</c>, <c>machine.import-setup</c>, <c>machine.export</c> and
    /// <c>machine.import</c> commands use too. Export setup also offers "All machines" (every setup
    /// of every machine, one file each, in a dated folder in Exports); Import setup takes several
    /// files at once through a list window; an import whose name is taken asks Replace (the old one
    /// is kept as a dated copy), New name, or Cancel (Ronny, 2026-12-04).
    /// </summary>
    /// <remarks>
    /// The work runs on a worker thread with a progress window and Cancel
    /// (<see cref="MachineArchiveProgressWindow"/>); the window thread only shows it. One export
    /// or import at a time.
    /// </remarks>
    public partial class MainWindow
    {
        /// <summary>The button that lets an import replace the setup or machine that is there (the old one is kept as a dated copy).</summary>
        public const string ReplaceMachineWords = "Replace";

        /// <summary>The button that gives an import a new name when the name is taken.</summary>
        public const string NewNameWords = "New name";

        /// <summary>The button in File &gt; Export setup for every setup of every machine, one file each.</summary>
        public const string AllMachinesWords = MachineArchive.AllMachinesName;

        /// <summary>The file type of the setup pickers.</summary>
        private static readonly FilePickerFileType SetupFileType = new FilePickerFileType("RetroCore setup")
        {
            Patterns = new[] { "*" + MachineArchive.SetupExtension },
        };

        /// <summary>The file type of the whole-machine backup pickers.</summary>
        private static readonly FilePickerFileType MachineFileType = new FilePickerFileType("RetroCore machine backup")
        {
            Patterns = new[] { "*" + MachineArchive.Extension },
        };

        /// <summary>The file types of the import picker: both kinds, then each.</summary>
        private static readonly FilePickerFileType AnyArchiveFileType = new FilePickerFileType("RetroCore setup or machine backup")
        {
            Patterns = new[] { "*" + MachineArchive.SetupExtension, "*" + MachineArchive.Extension },
        };

        /// <summary>The progress window of the export or import going on, or null.</summary>
        private MachineArchiveProgressWindow? _archiveWindow;

        /// <summary>The list window of an import of several files, while it is open, or null.</summary>
        private MachineArchiveImportListWindow? _importListWindow;

        /// <summary>The work an export or import does on the worker thread, telling the progress window how far it has come.</summary>
        private delegate MachineArchiveResult ArchiveWork(MachineArchive.ProgressReport progress, CancellationToken cancel);

        /// <summary>The work of an import of several files on the worker thread.</summary>
        private delegate MachineArchiveBatchResult ArchiveBatchWork(MachineArchive.ProgressReport progress, CancellationToken cancel);

        /// <summary>Gets the progress window of the export or import going on, or null (for tests).</summary>
        public MachineArchiveProgressWindow? ArchiveWindowForTests
        {
            get { return _archiveWindow; }
        }

        /// <summary>Gets the list window of an import of several files while it is open, or null (for tests).</summary>
        public MachineArchiveImportListWindow? ImportListWindowForTests
        {
            get { return _importListWindow; }
        }

        /// <summary>
        /// File &gt; Export setup: one setup of the machine chosen in the machine list (or the one
        /// running) is written to a file the user picks, in the home's Exports folder to start with.
        /// It asks which setup, offering "All machines" too: every setup of every machine, one file
        /// each, into a new dated folder in Exports (<see cref="ExportAllAsync"/>).
        /// </summary>
        public async void ExportSetup()
        {
            // Which setup, or all of them: one button per setup of the chosen machine, and
            // "All machines" (every setup of every machine, one file each; Ronny, 2026-12-04).
            MachineCatalogueEntry? entry = MachineToExport();
            List<string> buttons = new List<string>();
            string heading;
            string text;
            if (entry != null)
            {
                MachineConfigKey key = MachineStartSettings.KeyFor(entry);
                MachineSetupStore store = new MachineSetupStore(RetroCorePaths.GetRoot());
                List<MachineSetupInfo> setups = Directory.Exists(store.ModelFolder(key)) ? store.List(key) : new List<MachineSetupInfo>();
                for (int i = 0; i < setups.Count; i++) buttons.Add(setups[i].Name);
                heading = setups.Count == 0 ? entry.DisplayName + " has no setups yet." : "Which setup of " + entry.DisplayName + " do you want to export?";
                text = (setups.Count == 0 ? "Start it once, or save a setup in its settings, to export it on its own. " : "The file holds that setup's settings and only the disk images and ROMs it uses. ")
                    + AllMachinesWords + ": every setup of every machine, one file each, into a new dated folder in Exports.";
            }
            else
            {
                heading = "Export all machines?";
                text = "No machine is chosen in the machine list. " + AllMachinesWords + " writes every setup of every machine, one file each, into a new dated folder in Exports. To export one setup, click a machine first.";
            }
            buttons.Add(AllMachinesWords);

            string? picked = await Dialogs.AskAsync(this, new DialogRequest
            {
                AppName = "RetroCore",
                Kind = DialogKind.Question,
                Heading = heading,
                Text = text,
                Buttons = buttons.ToArray(),
                Cancel = "Cancel",
            });
            if (picked == null) return;
            // The last button is "All machines"; a setup that happens to have that name comes first.
            if (picked == AllMachinesWords && buttons.IndexOf(picked) == buttons.Count - 1)
            {
                await ExportAllAsync();
                return;
            }
            string setupName = picked;

            string exports = MachineArchive.ForThisProcess().ExportsFolder;
            Directory.CreateDirectory(exports);
            IStorageFolder? start = await StorageProvider.TryGetFolderFromPathAsync(new Uri(exports));
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export setup",
                SuggestedFileName = MachineArchive.DefaultSetupFileName(MachineStartSettings.KeyFor(entry!).FolderName, setupName, DateTime.Now),
                DefaultExtension = MachineArchive.SetupExtension.TrimStart('.'),
                FileTypeChoices = new[] { SetupFileType },
                SuggestedStartLocation = start,
                ShowOverwritePrompt = true,
            });
            string? path = file?.TryGetLocalPath();
            if (path == null) return;

            // The save picker asked about a file that is there already, so it may be replaced.
            await ExportSetupToAsync(entry!.Id, setupName, path);
        }

        /// <summary>
        /// File &gt; Import setup: the <c>.retrocore-setup</c> (or <c>.retrocore-machine</c>) files the
        /// user picks, from the home's Exports folder to start with. One file is imported at once
        /// (asking when its name is taken); several go through the list window (<see cref="ImportManyAsync"/>).
        /// </summary>
        public async void ImportSetup()
        {
            List<string> files = await PickFilesAsync("Import setup", true, AnyArchiveFileType, SetupFileType, MachineFileType);
            if (files.Count == 0) return;
            if (files.Count > 1)
            {
                await ImportManyAsync(files);
                return;
            }
            MachineArchiveManifest? manifest = MachineArchive.ReadManifest(files[0], out _);
            if (manifest != null && manifest.Kind == MachineArchive.KindMachine) await ImportMachineFromAsync(files[0]);
            else await ImportSetupFromAsync(files[0]);
        }

        /// <summary>
        /// File &gt; Export machine (backup): the whole folder of the machine chosen in the machine
        /// list (or the one running) is written to a file the user picks.
        /// </summary>
        public async void ExportMachine()
        {
            MachineCatalogueEntry? entry = MachineToExport();
            if (entry == null)
            {
                await Dialogs.ShowErrorAsync(this, "RetroCore", "Choose a machine to back up first.", "Click a machine in the machine list, then use File > Export machine (backup) again.");
                return;
            }

            string exports = MachineArchive.ForThisProcess().ExportsFolder;
            Directory.CreateDirectory(exports);
            IStorageFolder? start = await StorageProvider.TryGetFolderFromPathAsync(new Uri(exports));
            IStorageFile? picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export machine (backup)",
                SuggestedFileName = MachineArchive.DefaultFileName(entry.FolderName, DateTime.Now),
                DefaultExtension = MachineArchive.Extension.TrimStart('.'),
                FileTypeChoices = new[] { MachineFileType },
                SuggestedStartLocation = start,
                ShowOverwritePrompt = true,
            });
            string? path = picked?.TryGetLocalPath();
            if (path == null) return;

            // The save picker asked about a file that is there already, so it may be replaced.
            await ExportMachineToAsync(entry.Id, path);
        }

        /// <summary>
        /// File &gt; Import machine (backup): a <c>.retrocore-machine</c> file the user picks becomes
        /// the machine folder it names; when that folder is there the user is asked to replace it
        /// (the old folder is kept as a copy) or cancel.
        /// </summary>
        public async void ImportMachine()
        {
            List<string> files = await PickFilesAsync("Import machine (backup)", false, MachineFileType);
            if (files.Count == 0) return;
            await ImportMachineFromAsync(files[0]);
        }

        /// <summary>
        /// Exports one setup to a file, with the progress window; what the menu item does after the
        /// save picker. Public for tests, which skip the picker.
        /// </summary>
        /// <param name="machineId">The machine type's catalogue id.</param>
        /// <param name="setupName">The setup's name.</param>
        /// <param name="path">The file, a full path. A file there already is replaced (the picker asked).</param>
        /// <returns>What happened; it is also shown in the status line, or as an error.</returns>
        public async Task<MachineArchiveResult?> ExportSetupToAsync(string machineId, string setupName, string path)
        {
            MachineCatalogueEntry? entry = _host.Catalogue.FindById(machineId);
            if (entry == null) return null;
            MachineConfigKey key = MachineStartSettings.KeyFor(entry);
            MachineArchiveInfo info = MachineArchiveCommandModule.InfoFor(_host.Catalogue, key.FolderName);
            MachineArchive archive = MachineArchive.ForThisProcess();
            MachineCatalogueEntry? running = _host.Session.CurrentEntry;
            string? note = running != null && string.Equals(running.Id, entry.Id, StringComparison.OrdinalIgnoreCase)
                ? running.DisplayName + " is running; disks it writes during the export may not be a clean copy."
                : null;
            return await RunArchiveAsync("Exporting the setup " + setupName, note, "Export failed.", (progress, cancel) => archive.ExportSetup(key, setupName, info, path, true, progress, cancel));
        }

        /// <summary>
        /// Exports every setup of every machine, one file each, into a new dated folder in Exports,
        /// with the progress window; what File &gt; Export setup does when "All machines" is chosen.
        /// Public for tests.
        /// </summary>
        /// <returns>What happened; it is also shown in the status line, or as an error.</returns>
        public async Task<MachineArchiveResult?> ExportAllAsync()
        {
            List<MachineConfigKey> keys = MachineArchiveCommandModule.AllMachineKeys(_host.Catalogue);
            MachineArchive archive = MachineArchive.ForThisProcess();
            MachineCatalogueEntry? running = _host.Session.CurrentEntry;
            string? note = running != null ? running.DisplayName + " is running; disks it writes during the export may not be a clean copy." : null;
            return await RunArchiveAsync("Exporting all machines", note, "Export failed.",
                (progress, cancel) => archive.ExportAll(keys, folder => MachineArchiveCommandModule.InfoFor(_host.Catalogue, folder), progress, cancel));
        }

        /// <summary>
        /// Imports a setup file, with the progress window; what the menu item does after the open
        /// picker. When the setup's name is taken the user is asked: Replace (the old one is kept as a
        /// dated copy), New name ("Name (2)"), or Cancel. Public for tests, which skip the picker.
        /// </summary>
        /// <param name="path">The file, a full path.</param>
        /// <returns>What happened; it is also shown in the status line, or as an error.</returns>
        public async Task<MachineArchiveResult?> ImportSetupFromAsync(string path)
        {
            string? refused = MachineArchiveCommandModule.FolderForSetupFile(_host.Catalogue, path, out string? folder);
            if (refused != null)
            {
                SetStatus("Import failed.");
                await Dialogs.ShowErrorAsync(this, "RetroCore", "Import failed.", refused);
                return null;
            }
            MachineArchive archive = MachineArchive.ForThisProcess();
            string heading = "Importing " + Path.GetFileName(path);
            MachineArchiveResult? result = await RunArchiveAsync(heading, null, "Import failed.", (progress, cancel) => archive.ImportSetup(path, folder, MachineArchiveNameChoice.Ask, progress, cancel), quietWhenReplaceIsNeeded: true);
            if (result == null || !result.NeedsReplace) return result;

            MachineArchiveNameChoice? choice = await AskNameTakenAsync("A setup with this name is there already", result.Message);
            if (choice == null) return result;
            return await RunArchiveAsync(heading, null, "Import failed.", (progress, cancel) => archive.ImportSetup(path, folder, choice.Value, progress, cancel));
        }

        /// <summary>
        /// Imports several setup and machine files at once: the list window first (a check box per
        /// file, a New name / Overwrite dropdown where a name is taken), then the import with the
        /// progress window. What File &gt; Import setup does when more than one file is picked.
        /// Public for tests, which skip the picker.
        /// </summary>
        /// <param name="files">The files, full paths.</param>
        /// <returns>What happened, or null when the list was cancelled or another import was going on.</returns>
        public async Task<MachineArchiveBatchResult?> ImportManyAsync(IReadOnlyList<string> files)
        {
            if (_archiveWindow != null || _importListWindow != null)
            {
                SetStatus("An export or import is going on; wait for it to finish.");
                return null;
            }
            MachineArchive archive = MachineArchive.ForThisProcess();
            List<MachineArchiveImportItem> items = archive.Inspect(files, MachineArchiveCommandModule.FolderLookup(_host.Catalogue));
            MachineArchiveImportListWindow list = new MachineArchiveImportListWindow(items);
            _importListWindow = list;
            bool go;
            try
            {
                go = await list.ShowDialog<bool>(this);
            }
            finally
            {
                _importListWindow = null;
            }
            if (!go)
            {
                SetStatus("Import cancelled; nothing was imported.");
                return null;
            }

            MachineArchiveBatchResult? result = await RunWithProgressAsync("Importing " + files.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " files", null,
                (progress, cancel) => archive.ImportMany(items, progress, cancel));
            if (result == null) return null;
            string first = result.Message;
            int end = first.IndexOf(Environment.NewLine, StringComparison.Ordinal);
            if (end >= 0) first = first.Substring(0, end);
            SetStatus(first);
            if (!result.Ok && !result.Cancelled)
            {
                await Dialogs.ShowErrorAsync(this, "RetroCore", "Some files could not be imported.", result.Message);
            }
            return result;
        }

        /// <summary>
        /// Exports a machine's whole folder to a backup file, with the progress window; what the menu
        /// item does after the save picker. Public for tests, which skip the picker.
        /// </summary>
        /// <param name="machineId">The catalogue id; its machine folder is exported.</param>
        /// <param name="path">The file, a full path. A file there already is replaced (the picker asked).</param>
        /// <returns>What happened; it is also shown in the status line, or as an error.</returns>
        public async Task<MachineArchiveResult?> ExportMachineToAsync(string machineId, string path)
        {
            MachineCatalogueEntry? entry = _host.Catalogue.FindById(machineId);
            if (entry == null || string.IsNullOrWhiteSpace(entry.FolderName)) return null;
            string folder = entry.FolderName;
            MachineArchiveInfo info = MachineArchiveCommandModule.InfoFor(_host.Catalogue, folder);
            MachineArchive archive = MachineArchive.ForThisProcess();
            MachineCatalogueEntry? running = _host.Session.CurrentEntry;
            string? note = running != null && string.Equals(running.FolderName, folder, StringComparison.OrdinalIgnoreCase)
                ? running.DisplayName + " is running; disks it writes during the export may not be a clean copy."
                : null;
            return await RunArchiveAsync("Exporting " + folder, note, "Export failed.", (progress, cancel) => archive.Export(folder, info, path, true, progress, cancel));
        }

        /// <summary>
        /// Imports a whole-machine backup, with the progress window; what the menu item does after
        /// the open picker. When the machine folder is there the user is asked: Replace (the old
        /// folder is kept as a copy) or Cancel. Public for tests, which skip the picker.
        /// </summary>
        /// <param name="path">The file, a full path.</param>
        /// <returns>What happened; it is also shown in the status line, or as an error.</returns>
        public async Task<MachineArchiveResult?> ImportMachineFromAsync(string path)
        {
            MachineArchive archive = MachineArchive.ForThisProcess();
            string heading = "Importing " + Path.GetFileName(path);
            MachineArchiveResult? result = await RunArchiveAsync(heading, null, "Import failed.", (progress, cancel) => archive.Import(path, false, progress, cancel), quietWhenReplaceIsNeeded: true);
            if (result == null || !result.NeedsReplace) return result;

            MachineArchiveNameChoice? choice = await AskNameTakenAsync("Replace the machine that is there?", result.Message);
            if (choice == null) return result;
            return await RunArchiveAsync(heading, null, "Import failed.", (progress, cancel) => archive.Import(path, choice.Value, progress, cancel));
        }

        /// <summary>
        /// The question when an import's name is taken (Ronny, 2026-12-04): Replace (the old one is
        /// kept as a dated copy), New name, or Cancel, in the shared question window.
        /// </summary>
        /// <param name="heading">The question.</param>
        /// <param name="text">What each answer does, from the import.</param>
        /// <returns>The choice, or null for Cancel (then the status line says nothing was changed).</returns>
        private async Task<MachineArchiveNameChoice?> AskNameTakenAsync(string heading, string text)
        {
            string? answer = await Dialogs.AskAsync(this, new DialogRequest
            {
                AppName = "RetroCore",
                Kind = DialogKind.Question,
                Heading = heading,
                Text = text,
                Buttons = new[] { ReplaceMachineWords, NewNameWords },
                Cancel = "Cancel",
            });
            if (answer == ReplaceMachineWords) return MachineArchiveNameChoice.Replace;
            if (answer == NewNameWords) return MachineArchiveNameChoice.NewName;
            SetStatus("Import cancelled; nothing was changed.");
            return null;
        }

        /// <summary>The machine an export uses: the one chosen in the list, else the one running.</summary>
        private MachineCatalogueEntry? MachineToExport()
        {
            string? id = _chosenMachineId ?? _host.Session.CurrentEntry?.Id;
            return id == null ? null : _host.Catalogue.FindById(id);
        }

        /// <summary>The open picker over the home's Exports folder.</summary>
        /// <param name="title">The picker's title.</param>
        /// <param name="many">True to let the user pick several files.</param>
        /// <param name="types">The file types offered, the first chosen to start with.</param>
        /// <returns>The picked files; empty when none.</returns>
        private async Task<List<string>> PickFilesAsync(string title, bool many, params FilePickerFileType[] types)
        {
            string exports = MachineArchive.ForThisProcess().ExportsFolder;
            Directory.CreateDirectory(exports);
            IStorageFolder? start = await StorageProvider.TryGetFolderFromPathAsync(new Uri(exports));
            IReadOnlyList<IStorageFile> picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = many,
                FileTypeFilter = types,
                SuggestedStartLocation = start,
            });
            List<string> files = new List<string>(picked.Count);
            for (int i = 0; i < picked.Count; i++)
            {
                string? path = picked[i].TryGetLocalPath();
                if (path != null) files.Add(path);
            }
            return files;
        }

        /// <summary>
        /// Runs an export or import on a worker thread with the progress window, then says how it went.
        /// </summary>
        /// <param name="heading">The progress window's heading.</param>
        /// <param name="note">One more line under it, or null.</param>
        /// <param name="failed">The error dialog's heading when it fails.</param>
        /// <param name="work">The work.</param>
        /// <param name="quietWhenReplaceIsNeeded">True when the caller asks its own question for a result that waits for "replace".</param>
        /// <returns>What happened, or null when another one was going on.</returns>
        private async Task<MachineArchiveResult?> RunArchiveAsync(string heading, string? note, string failed, ArchiveWork work, bool quietWhenReplaceIsNeeded = false)
        {
            if (_archiveWindow != null)
            {
                SetStatus("An export or import is going on; wait for it to finish.");
                return null;
            }

            using CancellationTokenSource cancel = new CancellationTokenSource();
            MachineArchiveProgressWindow window = new MachineArchiveProgressWindow(heading, note, cancel);
            _archiveWindow = window;
            window.Show(this);

            // The worker tells the window at most once per whole percent (ProgressTo).
            MachineArchive.ProgressReport progress = ProgressTo(window);

            MachineArchiveResult result;
            try
            {
                result = await Task.Run(() => work(progress, cancel.Token));
            }
            finally
            {
                window.End();
                _archiveWindow = null;
            }

            if (result.NeedsReplace && quietWhenReplaceIsNeeded)
            {
                return result;
            }
            if (result.Ok || result.Cancelled)
            {
                SetStatus(result.Message);
            }
            else
            {
                SetStatus(failed);
                await Dialogs.ShowErrorAsync(this, "RetroCore", failed, result.Message);
            }
            return result;
        }

        /// <summary>
        /// Runs an import of several files on a worker thread with the progress window (the same
        /// window and Cancel as <see cref="RunArchiveAsync"/>); the caller says how it went.
        /// </summary>
        /// <param name="heading">The progress window's heading.</param>
        /// <param name="note">One more line under it, or null.</param>
        /// <param name="work">The work.</param>
        /// <returns>What happened, or null when another one was going on.</returns>
        private async Task<MachineArchiveBatchResult?> RunWithProgressAsync(string heading, string? note, ArchiveBatchWork work)
        {
            if (_archiveWindow != null)
            {
                SetStatus("An export or import is going on; wait for it to finish.");
                return null;
            }

            using CancellationTokenSource cancel = new CancellationTokenSource();
            MachineArchiveProgressWindow window = new MachineArchiveProgressWindow(heading, note, cancel);
            _archiveWindow = window;
            window.Show(this);
            MachineArchive.ProgressReport progress = ProgressTo(window);
            try
            {
                return await Task.Run(() => work(progress, cancel.Token));
            }
            finally
            {
                window.End();
                _archiveWindow = null;
            }
        }

        /// <summary>
        /// The progress report that shows on a progress window: at most once per whole percent, so
        /// the window thread is not flooded by a big disk read 1 MB at a time.
        /// </summary>
        private static MachineArchive.ProgressReport ProgressTo(MachineArchiveProgressWindow window)
        {
            int lastPercent = -1;
            return (done, total, file) =>
            {
                int percent = total <= 0 ? 0 : (int)(done * 100 / total);
                if (percent == Volatile.Read(ref lastPercent)) return;
                Volatile.Write(ref lastPercent, percent);
                Dispatcher.UIThread.Post(() => window.ShowProgress(done, total, file));
            };
        }
    }
}
