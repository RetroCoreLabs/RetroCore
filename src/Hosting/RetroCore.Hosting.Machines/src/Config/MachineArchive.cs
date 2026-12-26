//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

using RetroCore.Abstractions.Paths;

using RetroFrame.Storage;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// Export and import of machines as ONE checked file (house UI guide section 17, "Backup of
    /// machines"; Ronny, 2026-12-03 and 2026-12-04). Two kinds of file, the same code for the
    /// window app's File menu, the <c>machine.*</c> commands of both programs and MCP:
    /// </summary>
    /// <remarks>
    /// <para><b>A setup file</b> (<see cref="SetupExtension"/>, the everyday kind) holds ONE named
    /// setup of one machine type (<see cref="MachineSetupStore"/>): its own folder (settings and
    /// battery-backed memory) and only the disk images, cartridge and ROMs that setup names.
    /// Importing it adds a named setup to that machine type. When the name is taken the caller
    /// chooses (<see cref="MachineArchiveNameChoice"/>): a new name ("Name (2)", "Name (3)"), or
    /// replace (the old setup is kept as "Name (old copy &lt;date&gt;)"); other setups are never
    /// touched; a disk image or ROM is never
    /// overwritten (the same file, by SHA-256, is used as it is; a different file of the same name
    /// gets a new name and the setup points to it). The setup can be loaded at once.</para>
    /// <para><b>A machine file</b> (<see cref="Extension"/>, the backup kind) holds the WHOLE machine
    /// folder, <c>Machines\&lt;machine&gt;</c> in the home: every setup, ROM and disk. Importing it
    /// when that folder is there already needs an explicit choice: "replace" (the old folder is
    /// kept, renamed, as a backup copy) or "new name" (every setup in it comes in as a new setup of
    /// that machine, with the disk images and ROMs it uses); otherwise nothing happens. It never
    /// makes a "(2)" machine folder, which no machine type would use.</para>
    /// <para><b>All machines at once</b> (<see cref="ExportAll"/>): one setup file per setup per
    /// machine, never one large file, in a dated folder in Exports. <b>Several files at once</b>
    /// (<see cref="Inspect"/>, <see cref="ImportMany"/>): a list with a choice per row for a taken
    /// name; cancel takes back everything the list did.</para>
    /// <para><b>The file</b> is a zip. The manifest <see cref="ManifestName"/> (written last, read
    /// first) says which kind it is (<see cref="MachineArchiveManifest.Kind"/>), names the machine,
    /// the RetroCore version, the date and every file with its size and SHA-256.</para>
    /// <para><b>Import</b> checks the manifest and every file against it before anything is in place:
    /// the files are unpacked into a hidden folder beside the machine folders, each one's size and
    /// SHA-256 checked, and only then moved into place. A wrong or damaged file is refused with a
    /// plain message and leaves nothing behind. The free space is checked first.</para>
    /// <para><b>Threading.</b> Every call does all its work on the calling thread and can take long
    /// for big disks: the window app calls them on a worker thread and shows the progress; a command
    /// runs them where commands run, like <c>storage.move</c>.</para>
    /// </remarks>
    public sealed class MachineArchive
    {
        /// <summary>The file extension of a whole-machine backup.</summary>
        public const string Extension = ".retrocore-machine";

        /// <summary>The file extension of one exported setup.</summary>
        public const string SetupExtension = ".retrocore-setup";

        /// <summary>The manifest's name inside the file.</summary>
        public const string ManifestName = "retrocore-machine.json";

        /// <summary><see cref="MachineArchiveManifest.Kind"/> of a whole-machine backup.</summary>
        public const string KindMachine = "machine";

        /// <summary><see cref="MachineArchiveManifest.Kind"/> of one setup.</summary>
        public const string KindSetup = "setup";

        /// <summary>The folder inside a machine file that holds the machine folder's files.</summary>
        public const string FilesFolder = "machine/";

        /// <summary>The folder inside a setup file that holds the setup's own folder.</summary>
        public const string SetupFolder = "setup/";

        /// <summary>The folder inside a setup file that holds the disk images and cartridges it names.</summary>
        public const string MediaFolder = "media/";

        /// <summary>The folder inside a setup file that holds the ROM files it names.</summary>
        public const string RomsFolder = "roms/";

        /// <summary><see cref="MachineArchiveMedia.Use"/> of a disk or tape image in a drive.</summary>
        public const string UseDisk = "disk";

        /// <summary><see cref="MachineArchiveMedia.Use"/> of the inserted cartridge.</summary>
        public const string UseCartridge = "cartridge";

        /// <summary><see cref="MachineArchiveMedia.Use"/> of a ROM file chosen for a ROM slot.</summary>
        public const string UseRom = "rom";

        /// <summary>What the export of all machines is called, in messages, menus and the command (<c>machine.export-setup all</c>).</summary>
        public const string AllMachinesName = "All machines";

        /// <summary>The start of the dated folder an export of all machines writes into, in the Exports folder.</summary>
        public const string AllMachinesFolderPrefix = AllMachinesName + " ";

        /// <summary>The manifest format this code writes and the newest it reads.</summary>
        public const int FormatVersion = 1;

        /// <summary>How much is read or written at a time: 1 MB.</summary>
        private const int ChunkSize = 1024 * 1024;

        /// <summary>What a file name may not hold, besides the operating system's own list.</summary>
        private static readonly char[] PathSeparators = { '/', '\\' };

        /// <summary>The JSON options of the manifest: indented, so a person can read it.</summary>
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { WriteIndented = true };

        /// <summary>The home's Machines folder.</summary>
        private readonly string _machines;

        /// <summary>The home's Exports folder.</summary>
        private readonly string _exports;

        /// <summary>Tells the free space of a folder's drive.</summary>
        private readonly AppFolders.FreeSpaceReader _freeSpace;

        /// <summary>
        /// Initializes a new instance of the <see cref="MachineArchive"/> class.
        /// </summary>
        /// <param name="machinesFolder">
        /// The data root's Machines folder (<c>AppFolders.Machines</c>; a test's own folder in tests). It is
        /// the <see cref="RetroCorePaths.MachinesSubfolder"/> folder of a settings root, which the
        /// setups (<see cref="MachineSetupStore"/>) are read from.
        /// </param>
        /// <param name="exportsFolder">The data root's Exports folder (<c>AppFolders.Exports</c>), where an export goes when no file is named.</param>
        /// <param name="freeSpace">Tells the free space of a folder's drive; null for the real drive. Tests give their own.</param>
        public MachineArchive(string machinesFolder, string exportsFolder, AppFolders.FreeSpaceReader? freeSpace = null)
        {
            if (string.IsNullOrWhiteSpace(machinesFolder)) throw new ArgumentException("The Machines folder is required.", nameof(machinesFolder));
            if (string.IsNullOrWhiteSpace(exportsFolder)) throw new ArgumentException("The Exports folder is required.", nameof(exportsFolder));
            _machines = Path.GetFullPath(machinesFolder);
            _exports = Path.GetFullPath(exportsFolder);
            _freeSpace = freeSpace ?? RealFreeSpace;
        }

        /// <summary>
        /// Tells how far an export or import has come.
        /// </summary>
        /// <param name="done">Bytes done so far.</param>
        /// <param name="total">Bytes in all.</param>
        /// <param name="file">The file being worked on, its path inside the file.</param>
        public delegate void ProgressReport(long done, long total, string file);

        /// <summary>
        /// Gives what the manifest says about a machine folder (models, description, version), for
        /// an export of all machines.
        /// </summary>
        /// <param name="machineFolder">The machine folder's name.</param>
        /// <returns>The facts for the manifest.</returns>
        public delegate MachineArchiveInfo InfoLookup(string machineFolder);

        /// <summary>
        /// Gives the machine folder a setup file goes into in this program (from its catalogue), or
        /// why it cannot be imported here (a machine type this program does not have).
        /// </summary>
        /// <param name="file">The setup file.</param>
        /// <param name="folder">The machine folder, or null for the folder the file names.</param>
        /// <returns>Null when it can be imported; why not otherwise.</returns>
        public delegate string? SetupFolderLookup(string file, out string? folder);

        /// <summary>
        /// The archive over this process's folders: the ONE place that says where machine folders
        /// and the Exports folder are for export and import. With a home in use
        /// (<see cref="RetroCoreHome.Current"/>) they are RetroFrame's <c>AppFolders.Machines</c> and
        /// <c>AppFolders.Exports</c> in the data root the pointer file names (house UI guide section 17).
        /// A machine's folder is the one its class's <c>[Machine] FolderName</c> names under Machines
        /// (the same machine-folder code every NuGet machine uses, <c>RetroCorePaths.GetMachineHome</c>).
        /// Without a home (a test that gave its own folders) they are
        /// <see cref="RetroCorePaths.GetMachinesRoot"/> and <see cref="RetroCorePaths.GetExportsRoot"/>.
        /// </summary>
        /// <returns>The archive.</returns>
        public static MachineArchive ForThisProcess()
        {
            RetroCoreHome? home = RetroCoreHome.Current;
            if (home != null && !home.IsMissing)
            {
                return new MachineArchive(home.Folders.Machines, home.Folders.Exports);
            }
            return new MachineArchive(RetroCorePaths.GetMachinesRoot(), RetroCorePaths.GetExportsRoot());
        }

        /// <summary>Gets the home's Machines folder.</summary>
        public string MachinesFolder
        {
            get { return _machines; }
        }

        /// <summary>Gets the home's Exports folder.</summary>
        public string ExportsFolder
        {
            get { return _exports; }
        }

        /// <summary>
        /// The file name a whole-machine backup gets when none is named: "&lt;machine&gt; yyyy-MM-dd HHmm.retrocore-machine".
        /// </summary>
        /// <param name="machineName">The machine folder's name.</param>
        /// <param name="when">The time of the export.</param>
        /// <returns>The file name, without a folder.</returns>
        public static string DefaultFileName(string machineName, DateTime when)
        {
            return machineName + " " + when.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + Extension;
        }

        /// <summary>
        /// The file name a setup export gets when none is named: "&lt;machine&gt; &lt;setup&gt; yyyy-MM-dd HHmm.retrocore-setup".
        /// </summary>
        /// <param name="machineName">The machine folder's name.</param>
        /// <param name="setupName">The setup's name (characters a file name cannot hold become '-').</param>
        /// <param name="when">The time of the export.</param>
        /// <returns>The file name, without a folder.</returns>
        public static string DefaultSetupFileName(string machineName, string setupName, DateTime when)
        {
            string safe = MachineSetupStore.FolderNameFor(setupName, out _) ?? "setup";
            return machineName + " " + safe + " " + when.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + SetupExtension;
        }

        /// <summary>
        /// Reads the manifest of a machine or setup file without unpacking anything.
        /// </summary>
        /// <param name="file">The file.</param>
        /// <param name="problem">Why it could not be read, in words for the screen; null when it could.</param>
        /// <returns>The manifest, or null.</returns>
        public static MachineArchiveManifest? ReadManifest(string file, out string? problem)
        {
            problem = null;
            try
            {
                using ZipArchive zip = ZipFile.OpenRead(file);
                return ReadManifest(zip, Path.GetFileName(file), out problem);
            }
            catch (FileNotFoundException)
            {
                problem = "There is no file " + file + ".";
            }
            catch (DirectoryNotFoundException)
            {
                problem = "There is no file " + file + ".";
            }
            catch (InvalidDataException)
            {
                problem = Path.GetFileName(file) + " is not a RetroCore machine or setup file, or it is damaged: it cannot be opened as one.";
            }
            catch (IOException e)
            {
                problem = Path.GetFileName(file) + " cannot be read: " + e.Message;
            }
            catch (UnauthorizedAccessException e)
            {
                problem = Path.GetFileName(file) + " cannot be read: " + e.Message;
            }
            return null;
        }

        /// <summary>
        /// The name a setup imported into a machine type gets: its own when no setup of that type has
        /// it (and its folder is free), else "&lt;name&gt; (2)", "&lt;name&gt; (3)" and so on.
        /// </summary>
        /// <param name="machine">The machine type.</param>
        /// <param name="name">The setup's name in the file.</param>
        /// <returns>A free setup name.</returns>
        public string FreeSetupName(MachineConfigKey machine, string name)
        {
            MachineSetupStore store = Store();
            List<string> taken = new List<string>();
            if (Directory.Exists(store.ModelFolder(machine)))
            {
                List<MachineSetupInfo> setups = store.List(machine);
                for (int i = 0; i < setups.Count; i++) taken.Add(setups[i].Name);
            }

            string trimmed = name.Trim();
            int n = 1;
            while (true)
            {
                string candidate = n == 1 ? trimmed : trimmed + " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
                n++;
                bool used = false;
                for (int i = 0; i < taken.Count && !used; i++)
                {
                    used = string.Equals(taken[i], candidate, StringComparison.OrdinalIgnoreCase);
                }
                string? folder = MachineSetupStore.FolderNameFor(candidate, out _);
                if (folder == null || used || Directory.Exists(Path.Combine(store.ModelFolder(machine), folder))) continue;
                return candidate;
            }
        }

        /// <summary>
        /// Writes one named setup of a machine type into one file: its own folder and the disk images,
        /// cartridge and ROM files it names, nothing else.
        /// </summary>
        /// <param name="machine">The machine type (machine folder and board).</param>
        /// <param name="setupName">The setup's name.</param>
        /// <param name="info">What the manifest says besides the files (models, description, version).</param>
        /// <param name="file">
        /// Where to write, a full path; null for <see cref="DefaultSetupFileName"/> in the Exports
        /// folder (made unique with " (2)" and so on when such a file is there).
        /// </param>
        /// <param name="replace">
        /// True to replace a file that is there already (the window app's save picker has asked the
        /// user); false refuses it, so a command never overwrites.
        /// </param>
        /// <param name="progress">Told how far it has come; may be null.</param>
        /// <param name="cancel">Stops it; the half-written file is deleted.</param>
        /// <returns>What happened; <see cref="MachineArchiveResult.Name"/> is the setup's name.</returns>
        public MachineArchiveResult ExportSetup(MachineConfigKey machine, string setupName, MachineArchiveInfo info, string? file, bool replace, ProgressReport? progress, CancellationToken cancel)
        {
            string? problem = PrepareSetup(machine, setupName, info, out PreparedSetup? prepared);
            if (problem != null) return MachineArchiveResult.Fail(problem);

            string target;
            string? targetProblem = TargetFile(file, replace, DefaultSetupFileName(machine.FolderName, prepared!.Name, DateTime.Now), SetupExtension, out target);
            if (targetProblem != null) return MachineArchiveResult.Fail(targetProblem);

            MachineArchiveResult written = WriteFile(target, replace, prepared.Manifest, prepared.Items, prepared.What, progress, cancel);
            return written.Ok
                ? MachineArchiveResult.Done(written.Message, target, prepared.Name)
                : written;
        }

        /// <summary>
        /// The file name a setup gets in an export of all machines: "&lt;machine type&gt; - &lt;setup&gt;.retrocore-setup".
        /// </summary>
        /// <param name="machine">The machine type.</param>
        /// <param name="setupName">The setup's name (characters a file name cannot hold become '-').</param>
        /// <returns>The file name, without a folder.</returns>
        public static string AllMachinesFileName(MachineConfigKey machine, string setupName)
        {
            string safe = MachineSetupStore.FolderNameFor(setupName, out _) ?? "setup";
            return machine.MachineId + " - " + safe + SetupExtension;
        }

        /// <summary>
        /// Exports EVERY named setup of every machine type given, each as its own
        /// <c>.retrocore-setup</c> file (the same work as <see cref="ExportSetup"/>, one file per setup,
        /// never one large file; Ronny, 2026-12-04), into a new dated folder in the Exports folder:
        /// <c>Exports\All machines yyyy-MM-dd HHmm\&lt;machine type&gt; - &lt;setup&gt;.retrocore-setup</c>.
        /// </summary>
        /// <remarks>
        /// The free space for the whole set is checked before the first file is written. A setup that
        /// cannot be exported (it names a disk image that is not on disk) is left out and named in the
        /// message; the others are still written. Cancel removes the whole folder, so nothing is left.
        /// </remarks>
        /// <param name="machines">The machine types; one with no setups folder yet is passed over.</param>
        /// <param name="info">What the manifest says about each machine folder.</param>
        /// <param name="progress">Told how far it has come, over the whole set; may be null.</param>
        /// <param name="cancel">Stops it; the folder and every file in it are deleted.</param>
        /// <returns>What happened; <see cref="MachineArchiveResult.Path"/> is the folder written.</returns>
        public MachineArchiveResult ExportAll(IReadOnlyList<MachineConfigKey> machines, InfoLookup info, ProgressReport? progress, CancellationToken cancel)
        {
            if (machines == null) throw new ArgumentNullException(nameof(machines));
            if (info == null) throw new ArgumentNullException(nameof(info));

            // Every setup of every machine type, ready to write, before anything is written.
            MachineSetupStore store = Store();
            List<PreparedSetup> ready = new List<PreparedSetup>();
            List<string> left = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            for (int m = 0; m < machines.Count; m++)
            {
                MachineConfigKey machine = machines[m];
                if (!machine.IsValid || !seen.Add(machine.FolderName + "|" + machine.MachineId)) continue;
                if (CheckName(machine.FolderName) != null || !Directory.Exists(store.ModelFolder(machine))) continue;
                List<MachineSetupInfo> setups = store.List(machine);
                MachineArchiveInfo machineInfo = info(machine.FolderName);
                for (int s = 0; s < setups.Count; s++)
                {
                    if (cancel.IsCancellationRequested) return MachineArchiveResult.Fail("The export of all machines was cancelled; no file was written.", cancelled: true);
                    string? problem = PrepareSetup(machine, setups[s].Name, machineInfo, out PreparedSetup? prepared);
                    if (problem != null)
                    {
                        left.Add(problem);
                        continue;
                    }
                    ready.Add(prepared!);
                    total += prepared!.Total;
                }
            }
            if (ready.Count == 0)
            {
                string why = left.Count == 0 ? "No machine has a saved setup yet." : "No setup could be exported: " + string.Join(" ", left);
                return MachineArchiveResult.Fail(why + " No file was written.");
            }

            // Room for the whole set on the drive of the Exports folder, before anything is written.
            Directory.CreateDirectory(_exports);
            long free = _freeSpace(_exports);
            if (free < total)
            {
                return MachineArchiveResult.Fail(
                    "Not enough free space to export all machines (" + ready.Count.ToString(CultureInfo.InvariantCulture) + " setups): it needs up to "
                    + RetroCoreHome.DescribeSize(total) + " and " + RetroCoreHome.DescribeSize(free) + " is free on the drive of " + _exports + ". No file was written.");
            }

            string folder = UniqueFolder(Path.Combine(_exports, AllMachinesFolderPrefix + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture)));
            bool finished = false;
            try
            {
                Directory.CreateDirectory(folder);
                long before = 0;
                for (int i = 0; i < ready.Count; i++)
                {
                    PreparedSetup one = ready[i];
                    string target = UniqueFile(Path.Combine(folder, AllMachinesFileName(one.Machine, one.Name)), SetupExtension);
                    long offset = before;
                    ProgressReport? overall = progress == null ? null : (done, _, file) => progress(offset + done, total, file);
                    MachineArchiveResult written = WriteFile(target, false, one.Manifest, one.Items, one.What, overall, cancel);
                    if (written.Cancelled) return MachineArchiveResult.Fail("The export of all machines was cancelled; no file was kept.", cancelled: true);
                    if (!written.Ok) return MachineArchiveResult.Fail(written.Message + " The export of all machines stopped; no file was kept.");
                    before += one.Total;
                }
                finished = true;
                string message = "Exported " + ready.Count.ToString(CultureInfo.InvariantCulture) + " setups, one file each ("
                    + RetroCoreHome.DescribeSize(total) + "), to " + folder + ".";
                if (left.Count > 0) message += " Left out: " + string.Join(" ", left);
                return MachineArchiveResult.Done(message, folder, AllMachinesName);
            }
            catch (OperationCanceledException)
            {
                return MachineArchiveResult.Fail("The export of all machines was cancelled; no file was kept.", cancelled: true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return MachineArchiveResult.Fail("The export of all machines failed: " + e.Message + " No file was kept.");
            }
            finally
            {
                if (!finished) DeleteFolderQuietly(folder);
            }
        }

        /// <summary>
        /// Gathers what one setup's file holds: its own folder and the disk images, cartridge and
        /// ROMs it names, with the manifest to go with them. Nothing is written.
        /// </summary>
        /// <returns>Null when ready; why not otherwise (the whole message).</returns>
        private string? PrepareSetup(MachineConfigKey machine, string setupName, MachineArchiveInfo info, out PreparedSetup? prepared)
        {
            prepared = null;
            if (!machine.IsValid || CheckName(machine.FolderName) != null)
            {
                return "'" + machine + "' is not a machine type that can be exported.";
            }
            MachineSetupStore store = Store();
            string home = store.MachineHome(machine);
            if (!Directory.Exists(store.ModelFolder(machine)))
            {
                return "The machine type " + machine.MachineId + " has no setups in " + home + " yet; start it once, or save a setup, then export.";
            }

            // The setup's folder, by the name the user knows it by.
            MachineSetupInfo? found = null;
            List<MachineSetupInfo> setups = store.List(machine);
            for (int i = 0; i < setups.Count && found == null; i++)
            {
                if (string.Equals(setups[i].Name, (setupName ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)) found = setups[i];
            }
            if (found == null)
            {
                return "The machine type " + machine.MachineId + " has no setup called '" + setupName + "'." + SetupNamesText(setups);
            }
            MachineConfig? config = store.ReadSetup(machine, found.Name);
            if (config == null)
            {
                return "The setup '" + found.Name + "' belongs to another machine type, or its settings file cannot be read.";
            }

            // The setup's own folder: settings and battery-backed memory files.
            List<ZipItem> items = new List<ZipItem>();
            List<string> emptyFolders = new List<string>();
            string setupDir = Path.Combine(store.ModelFolder(machine), found.FolderName);
            AddFolder(setupDir, SetupFolder.TrimEnd('/'), items, emptyFolders);

            // The media it names, each source once: two drives with the same image share one copy.
            string mediaRoot = Path.Combine(home, RetroCorePaths.MediaSubfolder);
            string romsRoot = Path.Combine(home, RetroCorePaths.RomsSubfolder);
            List<MachineArchiveMedia> media = new List<MachineArchiveMedia>();
            Dictionary<string, string> bySource = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> usedInside = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? problem = null;
            MountedImage[]? disks = config.Storage?.Disks;
            if (disks != null)
            {
                for (int i = 0; i < disks.Length && problem == null; i++)
                {
                    if (string.IsNullOrEmpty(disks[i].Path)) continue;
                    problem = AddMedia(UseDisk, i.ToString(CultureInfo.InvariantCulture), disks[i].Path, mediaRoot, MediaFolder, media, bySource, usedInside, items, emptyFolders);
                }
            }
            if (problem == null && !string.IsNullOrEmpty(config.Cartridge))
            {
                problem = AddMedia(UseCartridge, string.Empty, config.Cartridge!, mediaRoot, MediaFolder, media, bySource, usedInside, items, emptyFolders);
            }
            if (problem == null && config.Roms != null)
            {
                Dictionary<string, string>.Enumerator e = config.Roms.GetEnumerator();
                while (problem == null && e.MoveNext())
                {
                    if (string.IsNullOrWhiteSpace(e.Current.Value)) continue;
                    string rom = Path.IsPathRooted(e.Current.Value) ? e.Current.Value : Path.GetFullPath(Path.Combine(romsRoot, e.Current.Value));
                    problem = AddMedia(UseRom, e.Current.Key, rom, romsRoot, RomsFolder, media, bySource, usedInside, items, emptyFolders);
                }
            }
            if (problem != null)
            {
                return "The setup '" + found.Name + "' of " + machine.MachineId + " cannot be exported: " + problem + " No file was written.";
            }

            MachineArchiveManifest manifest = NewManifest(KindSetup, machine.FolderName, info, emptyFolders, items.Count);
            manifest.MachineId = machine.MachineId;
            manifest.SetupName = found.Name;
            manifest.Media = media.ToArray();
            if (!string.IsNullOrWhiteSpace(config.Description)) manifest.Description = config.Description!;

            long total = 0;
            for (int i = 0; i < items.Count; i++) total += new FileInfo(items[i].Source).Length;
            prepared = new PreparedSetup(machine, found.Name, "the setup '" + found.Name + "' of " + machine.MachineId, manifest, items, total);
            return null;
        }

        /// <summary>
        /// Reads a setup file back as a NEW named setup of its machine type, with the disk images and
        /// ROMs it names put in that machine's folders. Nothing that is there is ever overwritten.
        /// </summary>
        /// <param name="file">The file, a full path.</param>
        /// <param name="machineFolder">
        /// The machine folder to add it to, from this program's catalogue for the file's machine type;
        /// null for the folder the file names.
        /// </param>
        /// <param name="progress">Told how far it has come; may be null.</param>
        /// <param name="cancel">Stops it; nothing is left behind.</param>
        /// <returns>What happened; <see cref="MachineArchiveResult.Name"/> is the name the setup got.</returns>
        public MachineArchiveResult ImportSetup(string file, string? machineFolder, ProgressReport? progress, CancellationToken cancel)
        {
            return ImportSetup(file, machineFolder, MachineArchiveNameChoice.NewName, progress, cancel);
        }

        /// <summary>
        /// Reads a setup file back as a setup of its machine type, with the disk images and ROMs it
        /// names put in that machine's folders, and says what to do when its name is taken
        /// (Ronny, 2026-12-04: Replace, New name or Cancel). A disk image or ROM that is there is
        /// never overwritten.
        /// </summary>
        /// <param name="file">The file, a full path.</param>
        /// <param name="machineFolder">
        /// The machine folder to add it to, from this program's catalogue for the file's machine type;
        /// null for the folder the file names.
        /// </param>
        /// <param name="choice">
        /// What to do when the machine type has a setup of that name:
        /// <see cref="MachineArchiveNameChoice.Ask"/> stops before anything is unpacked, with
        /// <see cref="MachineArchiveResult.NeedsReplace"/> set, so the caller can ask the user;
        /// <see cref="MachineArchiveNameChoice.NewName"/> names it "Name (2)";
        /// <see cref="MachineArchiveNameChoice.Replace"/> gives it the name and keeps the old setup as
        /// "Name (old copy yyyy-MM-dd HHmm)".
        /// </param>
        /// <param name="progress">Told how far it has come; may be null.</param>
        /// <param name="cancel">Stops it; nothing is left behind and an old setup keeps its name.</param>
        /// <returns>What happened; <see cref="MachineArchiveResult.Name"/> is the name the setup got.</returns>
        public MachineArchiveResult ImportSetup(string file, string? machineFolder, MachineArchiveNameChoice choice, ProgressReport? progress, CancellationToken cancel)
        {
            return ImportSetup(file, machineFolder, choice, null, progress, cancel);
        }

        /// <summary>
        /// The setup import itself. With a <paramref name="journal"/>, what a finished import did is
        /// written into it, so a list import that is cancelled later can take it back.
        /// </summary>
        private MachineArchiveResult ImportSetup(string file, string? machineFolder, MachineArchiveNameChoice choice, ImportJournal? journal, ProgressReport? progress, CancellationToken cancel)
        {
            Opened? opened = Open(file, KindSetup, out MachineArchiveResult? refused);
            if (opened == null) return refused!;

            string shortName = opened.ShortName;
            MachineArchiveManifest manifest = opened.Manifest;
            string? staging = null;
            bool finished = false;
            List<string> placed = new List<string>();
            MachineSetupStore store = Store();
            MachineConfigKey machine = default;
            string? oldName = null;
            string? oldCopyName = null;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
            try
            {
                string folderName = string.IsNullOrWhiteSpace(machineFolder) ? manifest.MachineName : machineFolder!;
                string? nameProblem = CheckName(folderName);
                if (nameProblem != null) return MachineArchiveResult.Fail(nameProblem + " Nothing was imported.");
                machine = new MachineConfigKey(folderName, manifest.MachineId);

                // The machine type's setups as they are now: a home that is there gets its first
                // setup made from older settings first, so they are not lost. Then: is the name taken?
                if (Directory.Exists(store.MachineHome(machine))) store.EnsureSetups(machine);
                MachineSetupInfo? taken = FindSetup(machine, manifest.SetupName);
                if (taken != null && choice == MachineArchiveNameChoice.Ask)
                {
                    return MachineArchiveResult.NeedsReplacing(
                        "The machine type " + machine.MachineId + " has a setup called '" + taken.Name + "' already. Replace: the imported setup takes the name and the old one is kept as '"
                        + taken.Name + " (old copy <date> <time>)'. New name: the imported setup is called '" + FreeSetupName(machine, manifest.SetupName)
                        + "'. Cancel: nothing is imported.");
                }

                string? spaceProblem = CheckSpace(opened.Total, manifest.SetupName);
                if (spaceProblem != null) return MachineArchiveResult.Fail(spaceProblem);

                staging = Path.Combine(_machines, ".import-" + Guid.NewGuid().ToString("N"));
                MachineArchiveResult? bad = Unpack(opened, string.Empty, staging, buffer, progress, cancel);
                if (bad != null) return bad;

                // Every file checked. Replace: the old setup steps aside under a dated name first
                // (its folder, settings and the pointer to the setup in use follow it), so its name
                // and folder are free; it is renamed back if the import does not finish.
                bool wasInUse = false;
                if (taken != null && choice == MachineArchiveNameChoice.Replace)
                {
                    string copyName = FreeSetupName(machine, taken.Name + " (old copy " + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + ")");
                    if (!store.Rename(machine, taken.Name, copyName, out string? renameProblem))
                    {
                        return MachineArchiveResult.Fail("The setup '" + taken.Name + "' that is there cannot be kept as a copy: " + renameProblem + " Nothing was imported.");
                    }
                    oldName = taken.Name;
                    oldCopyName = copyName;
                    wasInUse = taken.IsCurrent;
                }
                string name = FreeSetupName(machine, manifest.SetupName);
                string setupFolder = MachineSetupStore.FolderNameFor(name, out _)!;

                // The media: each one where it was (inside Media or ROMs), or under a new name when
                // a different file is there; the same file is used as it is.
                Dictionary<string, string> sha = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i < manifest.Files.Length; i++) sha[manifest.Files[i].Path] = manifest.Files[i].Sha256;
                string home = store.MachineHome(machine);
                Dictionary<string, string> finalOf = new Dictionary<string, string>(StringComparer.Ordinal);
                int reused = 0;
                int renamed = 0;
                for (int i = 0; i < manifest.Media.Length; i++)
                {
                    MachineArchiveMedia m = manifest.Media[i];
                    if (finalOf.ContainsKey(m.Path)) continue;
                    bool rom = m.Path.StartsWith(RomsFolder, StringComparison.Ordinal);
                    string root = Path.Combine(home, rom ? RetroCorePaths.RomsSubfolder : RetroCorePaths.MediaSubfolder);
                    string inside = m.Path.Substring(rom ? RomsFolder.Length : MediaFolder.Length);
                    string final = PlaceUnit(Path.Combine(staging, ToLocal(m.Path)), m.Path, root, inside, m.IsFolder, sha, placed, out bool wasReused);
                    if (wasReused) reused++;
                    else if (!string.Equals(final, inside, StringComparison.Ordinal)) renamed++;
                    finalOf[m.Path] = final;
                }

                // The setup's own folder, then its settings pointed at the media where they are now.
                string modelFolder = store.ModelFolder(machine);
                Directory.CreateDirectory(modelFolder);
                string setupDir = Path.Combine(modelFolder, setupFolder);
                FolderMove.Move(Path.Combine(staging, SetupFolder.TrimEnd('/')), setupDir);
                placed.Add(setupDir);
                string settingsFile = Path.Combine(setupDir, MachineSetupStore.SetupFileName);
                MachineConfig config = MachineConfigStore.LoadOrDefault<MachineConfig>(settingsFile);
                config.Name = name;
                config.Model = machine.MachineId;
                PointAtMedia(config, manifest.Media, finalOf);
                MachineConfigStore.Save(settingsFile, config);

                finished = true;
                if (journal != null)
                {
                    // Taken back in the opposite order: the new files go first, then the old setup
                    // gets its name back.
                    if (oldCopyName != null)
                    {
                        string back = oldName!;
                        string copy = oldCopyName;
                        MachineConfigKey key = machine;
                        journal.Add(() => store.Rename(key, copy, back, out _));
                    }
                    string[] mine = placed.ToArray();
                    journal.Add(() => DeletePlaced(mine));
                }
                string message = "Imported the setup '" + name + "' for " + machine.MachineId + " into " + setupDir + " ("
                    + manifest.Media.Length.ToString(CultureInfo.InvariantCulture) + " disk image and ROM uses, "
                    + RetroCoreHome.DescribeSize(opened.Total) + ").";
                if (oldCopyName != null)
                {
                    message += " The setup that had the name is kept as '" + oldCopyName + "'.";
                    if (wasInUse) message += " It was the setup in use and stays in use under that name; load '" + name + "' to use the imported one.";
                }
                else if (!string.Equals(name, manifest.SetupName.Trim(), StringComparison.Ordinal))
                {
                    message += " A setup named '" + manifest.SetupName + "' is there already, so this one is named '" + name + "'.";
                }
                if (reused > 0) message += " " + reused.ToString(CultureInfo.InvariantCulture) + " file(s) were there already, the same bytes, and are used as they are.";
                if (renamed > 0) message += " " + renamed.ToString(CultureInfo.InvariantCulture) + " file(s) had the name of a different file that is there, so they got a new name; the setup points to it.";
                message += " Load it in the machine's Setups to use it.";
                return MachineArchiveResult.Done(message, setupDir, name);
            }
            catch (OperationCanceledException)
            {
                return MachineArchiveResult.Fail("The import of " + shortName + " was cancelled; nothing was imported.", cancelled: true);
            }
            catch (InvalidDataException e)
            {
                return MachineArchiveResult.Fail(Damaged(shortName, e.Message));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException)
            {
                return MachineArchiveResult.Fail("The import of " + shortName + " failed: " + e.Message + " Nothing was imported.");
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
                opened.Zip.Dispose();
                if (!finished)
                {
                    // Only what this import put in place: new files and folders, never one that was
                    // there. Then the old setup gets its name back.
                    DeletePlaced(placed.ToArray());
                    if (oldCopyName != null) store.Rename(machine, oldCopyName, oldName!, out _);
                }
                if (staging != null) DeleteFolderQuietly(staging);
            }
        }

        /// <summary>Deletes what an import put in place, last first: new files and folders only.</summary>
        private static void DeletePlaced(string[] placed)
        {
            for (int i = placed.Length - 1; i >= 0; i--)
            {
                if (Directory.Exists(placed[i])) DeleteFolderQuietly(placed[i]);
                else DeleteQuietly(placed[i]);
            }
        }

        /// <summary>The setup of a machine type with this name (letter case ignored), or null.</summary>
        private MachineSetupInfo? FindSetup(MachineConfigKey machine, string name)
        {
            MachineSetupStore store = Store();
            if (!Directory.Exists(store.ModelFolder(machine))) return null;
            List<MachineSetupInfo> setups = store.List(machine);
            string trimmed = (name ?? string.Empty).Trim();
            for (int i = 0; i < setups.Count; i++)
            {
                if (string.Equals(setups[i].Name, trimmed, StringComparison.OrdinalIgnoreCase)) return setups[i];
            }
            return null;
        }

        /// <summary>
        /// Writes one whole machine folder (every setup, ROM and disk) into one backup file.
        /// </summary>
        /// <param name="machineName">The machine folder's name inside the Machines folder.</param>
        /// <param name="info">What the manifest says about the machine besides its files.</param>
        /// <param name="file">
        /// Where to write, a full path; null for <see cref="DefaultFileName"/> in the Exports folder
        /// (made unique with " (2)" and so on when such a file is there).
        /// </param>
        /// <param name="replace">
        /// True to replace a file that is there already (the window app's save picker has asked the
        /// user); false refuses it, so a command never overwrites.
        /// </param>
        /// <param name="progress">Told how far it has come; may be null.</param>
        /// <param name="cancel">Stops it; the half-written file is deleted.</param>
        /// <returns>What happened.</returns>
        public MachineArchiveResult Export(string machineName, MachineArchiveInfo info, string? file, bool replace, ProgressReport? progress, CancellationToken cancel)
        {
            string? nameProblem = CheckName(machineName);
            if (nameProblem != null) return MachineArchiveResult.Fail(nameProblem);
            string folder = Path.Combine(_machines, machineName);
            if (!Directory.Exists(folder))
            {
                return MachineArchiveResult.Fail("There is no machine folder " + folder + ".");
            }

            string target;
            string? targetProblem = TargetFile(file, replace, DefaultFileName(machineName, DateTime.Now), Extension, out target);
            if (targetProblem != null) return MachineArchiveResult.Fail(targetProblem);

            // Every file and every empty folder of the machine, with paths inside the folder.
            List<ZipItem> items = new List<ZipItem>();
            List<string> emptyFolders = new List<string>();
            AddFolder(folder, string.Empty, items, emptyFolders);
            for (int i = 0; i < items.Count; i++)
            {
                // A machine file keeps paths inside the machine folder; the zip puts them under machine/.
                items[i] = new ZipItem(items[i].Inside, items[i].Source, FilesFolder + items[i].Inside);
            }

            MachineArchiveManifest manifest = NewManifest(KindMachine, machineName, info, emptyFolders, items.Count);
            MachineArchiveResult written = WriteFile(target, replace, manifest, items, machineName, progress, cancel);
            return written.Ok
                ? MachineArchiveResult.Done(written.Message, target, machineName)
                : written;
        }

        /// <summary>
        /// Reads a whole-machine backup back as the machine folder it names. When that folder is
        /// there already nothing happens unless <paramref name="replace"/> is true: then the backup
        /// takes its place and the old folder is kept beside it as "&lt;name&gt; (old copy &lt;date&gt;)".
        /// </summary>
        /// <param name="file">The file, a full path.</param>
        /// <param name="replace">True when the user said "replace" for a machine folder that is there.</param>
        /// <param name="progress">Told how far it has come; may be null.</param>
        /// <param name="cancel">Stops it; nothing is left behind and the old folder is untouched.</param>
        /// <returns>
        /// What happened. When the folder is there and <paramref name="replace"/> is false it fails with
        /// <see cref="MachineArchiveResult.NeedsReplace"/> set, before anything is unpacked.
        /// </returns>
        public MachineArchiveResult Import(string file, bool replace, ProgressReport? progress, CancellationToken cancel)
        {
            return Import(file, replace ? MachineArchiveNameChoice.Replace : MachineArchiveNameChoice.Ask, null, progress, cancel);
        }

        /// <summary>
        /// Reads a whole-machine backup back, and says what to do when that machine's folder is there
        /// already (Ronny, 2026-12-04): <see cref="MachineArchiveNameChoice.Replace"/> puts the backup in
        /// its place and keeps the old folder beside it as "&lt;name&gt; (old copy &lt;date&gt;)";
        /// <see cref="MachineArchiveNameChoice.NewName"/> brings every setup in the backup in as a NEW
        /// setup of that machine ("Name (2)" where a name is taken), with the disk images and ROMs they
        /// use, so the copy can be used beside what is there (files in the backup that no setup uses
        /// are not brought in); <see cref="MachineArchiveNameChoice.Ask"/> stops with
        /// <see cref="MachineArchiveResult.NeedsReplace"/> set before anything is unpacked.
        /// </summary>
        /// <param name="file">The file, a full path.</param>
        /// <param name="choice">What to do when the machine folder is there.</param>
        /// <param name="progress">Told how far it has come; may be null.</param>
        /// <param name="cancel">Stops it; nothing is left behind and the old folder is untouched.</param>
        /// <returns>What happened.</returns>
        public MachineArchiveResult Import(string file, MachineArchiveNameChoice choice, ProgressReport? progress, CancellationToken cancel)
        {
            return Import(file, choice, null, progress, cancel);
        }

        /// <summary>
        /// The whole-machine import itself. With a <paramref name="journal"/>, what a finished import
        /// did is written into it, so a list import that is cancelled later can take it back.
        /// </summary>
        private MachineArchiveResult Import(string file, MachineArchiveNameChoice choice, ImportJournal? journal, ProgressReport? progress, CancellationToken cancel)
        {
            bool replace = choice == MachineArchiveNameChoice.Replace;
            Opened? opened = Open(file, KindMachine, out MachineArchiveResult? refused);
            if (opened == null) return refused!;
            if (choice == MachineArchiveNameChoice.NewName && Directory.Exists(Path.Combine(_machines, opened.Manifest.MachineName)))
            {
                return ImportAsNewSetups(opened, journal, progress, cancel);
            }

            string shortName = opened.ShortName;
            MachineArchiveManifest manifest = opened.Manifest;
            string name = manifest.MachineName;
            string final = Path.Combine(_machines, name);
            string? staging = null;
            bool finished = false;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
            try
            {
                bool there = Directory.Exists(final);
                if (File.Exists(final))
                {
                    return MachineArchiveResult.Fail("There is a file " + final + " where the machine folder goes; move it away first. Nothing was imported.");
                }
                if (there && !replace)
                {
                    return MachineArchiveResult.NeedsReplacing(
                        "The machine " + name + " is there already (" + final + "). Replace: the backup takes its place and the old folder is kept as a copy beside it. New name: every setup in the backup comes in as a NEW setup of " + name
                        + " (\"Name (2)\" where a name is taken), with the disk images and ROMs it uses, so you can use the copy beside what is there. Cancel: leave it as it is. Nothing was imported.");
                }

                string? spaceProblem = CheckSpace(opened.Total, name);
                if (spaceProblem != null) return MachineArchiveResult.Fail(spaceProblem);

                staging = Path.Combine(_machines, ".import-" + Guid.NewGuid().ToString("N"));
                MachineArchiveResult? bad = Unpack(opened, FilesFolder, staging, buffer, progress, cancel);
                if (bad != null) return bad;

                // Every file checked: now it takes its place. The old folder is moved aside first
                // (same drive, so a rename), and moved back when the new one cannot go in.
                string? oldCopy = null;
                if (there)
                {
                    oldCopy = UniqueFolder(final + " (old copy " + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + ")");
                    FolderMove.Move(final, oldCopy);
                }
                try
                {
                    FolderMove.Move(staging, final);
                }
                catch (IOException)
                {
                    if (oldCopy != null && !Directory.Exists(final)) FolderMove.Move(oldCopy, final);
                    throw;
                }
                finished = true;
                if (journal != null)
                {
                    // Taken back: the imported folder goes, the old one (if any) gets its place back.
                    string keptCopy = oldCopy ?? string.Empty;
                    journal.Add(() =>
                    {
                        DeleteFolderQuietly(final);
                        if (keptCopy.Length > 0 && Directory.Exists(keptCopy) && !Directory.Exists(final)) Directory.Move(keptCopy, final);
                    });
                }
                string message = "Imported " + name + " (" + manifest.Files.Length.ToString(CultureInfo.InvariantCulture) + " files, "
                    + RetroCoreHome.DescribeSize(opened.Total) + ") into " + final + ".";
                if (oldCopy != null) message += " The machine folder that was there is kept as " + oldCopy + ".";
                return MachineArchiveResult.Done(message, final, name);
            }
            catch (OperationCanceledException)
            {
                return MachineArchiveResult.Fail("The import of " + shortName + " was cancelled; nothing was imported.", cancelled: true);
            }
            catch (InvalidDataException e)
            {
                return MachineArchiveResult.Fail(Damaged(shortName, e.Message));
            }
            catch (IOException e)
            {
                return MachineArchiveResult.Fail("The import of " + shortName + " failed: " + e.Message + " Nothing was imported.");
            }
            catch (UnauthorizedAccessException e)
            {
                return MachineArchiveResult.Fail("The import of " + shortName + " failed: " + e.Message + " Nothing was imported.");
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
                opened.Zip.Dispose();
                if (!finished && staging != null) DeleteFolderQuietly(staging);
            }
        }

        /// <summary>
        /// Looks at files to import before anything is imported: for each one its kind, machine,
        /// setup, size, whether its name is taken, and why it cannot be imported (if so). The list
        /// window (and <c>machine.import-setup</c> with several files) shows this, one row per file.
        /// </summary>
        /// <param name="files">The files, full paths.</param>
        /// <param name="folderOf">
        /// Gives the machine folder a setup file goes into in this program (null when it cannot be
        /// imported, with the reason); null to use the folder each file names.
        /// </param>
        /// <returns>One item per file, in the same order; each is checked and set to "New name".</returns>
        public List<MachineArchiveImportItem> Inspect(IReadOnlyList<string> files, SetupFolderLookup? folderOf)
        {
            if (files == null) throw new ArgumentNullException(nameof(files));
            List<MachineArchiveImportItem> items = new List<MachineArchiveImportItem>(files.Count);
            for (int i = 0; i < files.Count; i++)
            {
                MachineArchiveImportItem item = new MachineArchiveImportItem { File = files[i] };
                items.Add(item);
                MachineArchiveManifest? manifest = ReadManifest(files[i], out string? problem);
                if (manifest == null)
                {
                    item.Problem = problem;
                    item.Include = false;
                    continue;
                }
                item.Kind = manifest.Kind;
                item.MachineName = manifest.MachineName;
                item.MachineId = manifest.MachineId;
                item.SetupName = manifest.SetupName;
                long size = 0;
                for (int f = 0; f < manifest.Files.Length; f++) size += manifest.Files[f]?.Size ?? 0;
                item.Size = size;

                if (manifest.Kind == KindSetup)
                {
                    string? folder = manifest.MachineName;
                    if (folderOf != null)
                    {
                        string? refused = folderOf(files[i], out string? found);
                        if (refused != null)
                        {
                            item.Problem = refused;
                            item.Include = false;
                            continue;
                        }
                        if (!string.IsNullOrWhiteSpace(found)) folder = found;
                    }
                    item.MachineFolder = folder;
                    item.NameTaken = CheckName(folder) == null && FindSetup(new MachineConfigKey(folder!, manifest.MachineId), manifest.SetupName) != null;
                }
                else
                {
                    item.MachineFolder = manifest.MachineName;
                    item.NameTaken = Directory.Exists(Path.Combine(_machines, manifest.MachineName));
                }
            }
            return items;
        }

        /// <summary>
        /// Imports the checked items of a list (<see cref="Inspect"/>), each with the choice on its row
        /// for a name that is taken ("New name" or "Overwrite", where overwrite keeps the old one as a
        /// dated copy). An item that is refused (a damaged file) is named in the message and the others
        /// still go in. Cancel takes back EVERY item this list had already imported, so nothing is left.
        /// </summary>
        /// <param name="items">The items; only those with <see cref="MachineArchiveImportItem.Include"/> set are imported.</param>
        /// <param name="progress">Told how far it has come, over the whole list; may be null.</param>
        /// <param name="cancel">Stops it and takes back what the list did.</param>
        /// <returns>What happened, one line per item.</returns>
        public MachineArchiveBatchResult ImportMany(IReadOnlyList<MachineArchiveImportItem> items, ProgressReport? progress, CancellationToken cancel)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            long total = 0;
            int chosen = 0;
            for (int i = 0; i < items.Count; i++)
            {
                if (!items[i].Include || items[i].Problem != null) continue;
                total += items[i].Size;
                chosen++;
            }
            if (chosen == 0) return new MachineArchiveBatchResult(false, false, "No file was chosen; nothing was imported.", 0, 0);

            ImportJournal journal = new ImportJournal();
            List<string> lines = new List<string>();
            int done = 0;
            int failed = 0;
            long before = 0;
            for (int i = 0; i < items.Count; i++)
            {
                MachineArchiveImportItem item = items[i];
                if (!item.Include || item.Problem != null) continue;
                if (cancel.IsCancellationRequested) return Cancelled(journal);

                long offset = before;
                ProgressReport? overall = progress == null ? null : (d, _, f) => progress(offset + d, total, f);
                MachineArchiveNameChoice choice = item.Choice == MachineArchiveNameChoice.Replace ? MachineArchiveNameChoice.Replace : MachineArchiveNameChoice.NewName;
                MachineArchiveResult result = item.Kind == KindMachine
                    ? Import(item.File, choice, journal, overall, cancel)
                    : ImportSetup(item.File, item.MachineFolder, choice, journal, overall, cancel);
                item.Result = result;
                if (result.Cancelled) return Cancelled(journal);
                if (result.Ok) done++;
                else failed++;
                lines.Add(result.Message);
                before += item.Size;
            }

            string head = "Imported " + done.ToString(CultureInfo.InvariantCulture) + " of " + chosen.ToString(CultureInfo.InvariantCulture) + " file(s)"
                + (failed > 0 ? "; " + failed.ToString(CultureInfo.InvariantCulture) + " could not be imported." : ".");
            lines.Insert(0, head);
            return new MachineArchiveBatchResult(failed == 0, false, string.Join(Environment.NewLine, lines), done, failed);
        }

        /// <summary>Takes back a list import and says so.</summary>
        private static MachineArchiveBatchResult Cancelled(ImportJournal journal)
        {
            journal.UndoAll();
            return new MachineArchiveBatchResult(false, true, "The import was cancelled; everything this list had imported was taken back, so nothing was imported.", 0, 0);
        }

        /// <summary>
        /// "New name" for a whole-machine backup whose machine folder is there: the backup is unpacked
        /// and checked in a hidden folder, and every setup in it is then exported and imported as a new
        /// setup of that machine through the same code as <see cref="ExportSetup"/> and
        /// <see cref="ImportSetup(string, string?, ProgressReport?, CancellationToken)"/> (no second copy
        /// of that logic). Nothing that is there is overwritten. A setup that cannot be brought in is
        /// named; when none can, nothing is imported. Cancel or a failure takes back the setups already
        /// brought in.
        /// </summary>
        private MachineArchiveResult ImportAsNewSetups(Opened opened, ImportJournal? journal, ProgressReport? progress, CancellationToken cancel)
        {
            string shortName = opened.ShortName;
            MachineArchiveManifest manifest = opened.Manifest;
            string name = manifest.MachineName;
            string staging = Path.Combine(_machines, ".import-" + Guid.NewGuid().ToString("N"));
            ImportJournal mine = new ImportJournal();
            bool finished = false;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
            try
            {
                // Room for the unpacked backup, each setup's file made from it, and that file
                // unpacked again: up to three times the backup's size, all on the drive of Machines.
                string? spaceProblem = CheckSpace(opened.Total * 3, name + " as new setups");
                if (spaceProblem != null) return MachineArchiveResult.Fail(spaceProblem);

                string stagingMachines = Path.Combine(staging, RetroCorePaths.MachinesSubfolder);
                MachineArchiveResult? bad = Unpack(opened, FilesFolder, Path.Combine(stagingMachines, name), buffer, null, cancel);
                if (bad != null) return bad;
                opened.Zip.Dispose();

                // The setups in the backup: Setups\<model>\<setup> in the machine folder.
                MachineArchive inside = new MachineArchive(stagingMachines, Path.Combine(staging, RetroCorePaths.ExportsSubfolder), _ => long.MaxValue);
                MachineSetupStore insideStore = new MachineSetupStore(staging);
                string setupsRoot = Path.Combine(stagingMachines, name, MachineSetupStore.SetupsFolderName);
                List<MachineConfigKey> keys = new List<MachineConfigKey>();
                List<string> setupNames = new List<string>();
                if (Directory.Exists(setupsRoot))
                {
                    string[] models = Directory.GetDirectories(setupsRoot);
                    Array.Sort(models, StringComparer.Ordinal);
                    for (int m = 0; m < models.Length; m++)
                    {
                        MachineConfigKey key = new MachineConfigKey(name, Path.GetFileName(models[m]));
                        if (!key.IsValid) continue;
                        List<MachineSetupInfo> setups = insideStore.List(key);
                        for (int s = 0; s < setups.Count; s++)
                        {
                            keys.Add(key);
                            setupNames.Add(setups[s].Name);
                        }
                    }
                }
                if (keys.Count == 0)
                {
                    return MachineArchiveResult.Fail(shortName + " holds no setups, so there is nothing to bring in as new setups of " + name + ". Nothing was imported.");
                }

                MachineArchiveInfo info = new MachineArchiveInfo { MachineTypes = manifest.MachineTypes, Description = manifest.Description, AppVersion = manifest.AppVersion };
                List<string> brought = new List<string>();
                List<string> left = new List<string>();
                for (int i = 0; i < keys.Count; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    progress?.Invoke(i, keys.Count, keys[i].MachineId + " - " + setupNames[i]);
                    MachineArchiveResult exported = inside.ExportSetup(keys[i], setupNames[i], info, null, false, null, cancel);
                    if (exported.Cancelled) throw new OperationCanceledException();
                    if (!exported.Ok)
                    {
                        left.Add(exported.Message);
                        continue;
                    }
                    MachineArchiveResult imported = ImportSetup(exported.Path!, name, MachineArchiveNameChoice.NewName, mine, null, cancel);
                    DeleteQuietly(exported.Path!);
                    if (imported.Cancelled) throw new OperationCanceledException();
                    if (imported.Ok) brought.Add(keys[i].MachineId + " '" + imported.Name + "'");
                    else left.Add(imported.Message);
                }
                progress?.Invoke(keys.Count, keys.Count, string.Empty);
                if (brought.Count == 0)
                {
                    mine.UndoAll();
                    return MachineArchiveResult.Fail("No setup in " + shortName + " could be brought in: " + string.Join(" ", left) + " Nothing was imported.");
                }

                finished = true;
                journal?.Add(mine.UndoAll);
                string message = "Imported " + brought.Count.ToString(CultureInfo.InvariantCulture) + " setup(s) from " + shortName + " as new setups of " + name + ": "
                    + string.Join(", ", brought) + ". The setups that were there are untouched; load one in the machine's Setups to use it.";
                if (left.Count > 0) message += " Left out: " + string.Join(" ", left);
                return MachineArchiveResult.Done(message, Path.Combine(_machines, name), name);
            }
            catch (OperationCanceledException)
            {
                return MachineArchiveResult.Fail("The import of " + shortName + " was cancelled; nothing was imported.", cancelled: true);
            }
            catch (InvalidDataException e)
            {
                return MachineArchiveResult.Fail(Damaged(shortName, e.Message));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException)
            {
                return MachineArchiveResult.Fail("The import of " + shortName + " failed: " + e.Message + " Nothing was imported.");
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
                opened.Zip.Dispose();
                if (!finished) mine.UndoAll();
                DeleteFolderQuietly(staging);
            }
        }

        /// <summary>Reads and checks the manifest of an open file.</summary>
        /// <param name="zip">The open file.</param>
        /// <param name="shortName">The file's name, for the message.</param>
        /// <param name="problem">Why it is refused; null when it is fine.</param>
        /// <returns>The manifest, or null.</returns>
        private static MachineArchiveManifest? ReadManifest(ZipArchive zip, string shortName, out string? problem)
        {
            problem = null;
            ZipArchiveEntry? entry = zip.GetEntry(ManifestName);
            if (entry == null)
            {
                problem = shortName + " is not a RetroCore machine or setup file: it has no " + ManifestName + " inside.";
                return null;
            }

            MachineArchiveManifest? manifest;
            try
            {
                using Stream stream = entry.Open();
                manifest = JsonSerializer.Deserialize<MachineArchiveManifest>(stream, JsonOptions);
            }
            catch (JsonException)
            {
                manifest = null;
            }
            catch (InvalidDataException)
            {
                manifest = null;
            }

            if (manifest == null || manifest.Files == null || manifest.Folders == null || manifest.Media == null)
            {
                problem = Damaged(shortName, "its list of files cannot be read.");
                return null;
            }
            if (manifest.Format > FormatVersion)
            {
                problem = shortName + " was made by a newer RetroCore (format " + manifest.Format.ToString(CultureInfo.InvariantCulture)
                    + "); this one reads format " + FormatVersion.ToString(CultureInfo.InvariantCulture) + ". Update RetroCore to import it.";
                return null;
            }
            bool setup = string.Equals(manifest.Kind, KindSetup, StringComparison.Ordinal);
            if (!setup && !string.Equals(manifest.Kind, KindMachine, StringComparison.Ordinal))
            {
                problem = Damaged(shortName, "it does not say whether it holds a setup or a whole machine.");
                return null;
            }
            string? nameProblem = CheckName(manifest.MachineName);
            if (nameProblem != null)
            {
                problem = Damaged(shortName, "the machine's name in it cannot be used: " + nameProblem);
                return null;
            }

            bool hasSettings = false;
            for (int i = 0; i < manifest.Files.Length; i++)
            {
                MachineArchiveFile? f = manifest.Files[i];
                if (f == null || !SafeInside(f.Path) || f.Size < 0 || string.IsNullOrEmpty(f.Sha256) || (setup && !SetupPart(f.Path)))
                {
                    problem = Damaged(shortName, "it names a file that cannot be put inside a machine folder.");
                    return null;
                }
                if (setup && f.Path == SetupFolder + MachineSetupStore.SetupFileName) hasSettings = true;
            }
            for (int i = 0; i < manifest.Folders.Length; i++)
            {
                if (!SafeInside(manifest.Folders[i]) || (setup && !SetupPart(manifest.Folders[i] + "/")))
                {
                    problem = Damaged(shortName, "it names a folder that cannot be put inside a machine folder.");
                    return null;
                }
            }

            if (setup)
            {
                if (string.IsNullOrWhiteSpace(manifest.MachineId) || CheckName(manifest.MachineId) != null
                    || MachineSetupStore.FolderNameFor(manifest.SetupName, out _) == null)
                {
                    problem = Damaged(shortName, "it does not name the machine type and the setup.");
                    return null;
                }
                if (!hasSettings)
                {
                    problem = Damaged(shortName, "it holds no " + MachineSetupStore.SetupFileName + " for the setup.");
                    return null;
                }
                for (int i = 0; i < manifest.Media.Length; i++)
                {
                    MachineArchiveMedia? m = manifest.Media[i];
                    if (m == null || !SafeInside(m.Path) || !(m.Path.StartsWith(MediaFolder, StringComparison.Ordinal) || m.Path.StartsWith(RomsFolder, StringComparison.Ordinal))
                        || !MediaInFile(manifest, m))
                    {
                        problem = Damaged(shortName, "it names a disk image or ROM that is not in it.");
                        return null;
                    }
                }
            }
            else if (manifest.Media.Length != 0)
            {
                problem = Damaged(shortName, "a whole-machine file names disk images on their own.");
                return null;
            }
            return manifest;
        }

        /// <summary>Whether a setup file's path is in one of its three folders.</summary>
        private static bool SetupPart(string path)
        {
            return path.StartsWith(SetupFolder, StringComparison.Ordinal)
                || path.StartsWith(MediaFolder, StringComparison.Ordinal)
                || path.StartsWith(RomsFolder, StringComparison.Ordinal);
        }

        /// <summary>Whether a setup file holds what one of its media uses names: the file, or a folder's files.</summary>
        private static bool MediaInFile(MachineArchiveManifest manifest, MachineArchiveMedia m)
        {
            string folderPrefix = m.Path + "/";
            for (int i = 0; i < manifest.Files.Length; i++)
            {
                string p = manifest.Files[i].Path;
                if (!m.IsFolder && p == m.Path) return true;
                if (m.IsFolder && p.StartsWith(folderPrefix, StringComparison.Ordinal)) return true;
            }
            if (!m.IsFolder) return false;
            for (int i = 0; i < manifest.Folders.Length; i++)
            {
                if (manifest.Folders[i] == m.Path) return true;
            }
            return false;
        }

        /// <summary>The message for a damaged file.</summary>
        private static string Damaged(string shortName, string why)
        {
            return shortName + " is damaged: " + why + " Nothing was imported.";
        }

        /// <summary>Checks a machine name can be a folder of its own in the Machines folder.</summary>
        /// <returns>Null when it can; why not otherwise.</returns>
        private static string? CheckName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name) || name == "." || name == ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny(PathSeparators) >= 0)
            {
                return "'" + name + "' is not a machine name that can be a folder name.";
            }
            return null;
        }

        /// <summary>
        /// Whether a path from a file stays inside its folder: relative, '/' between parts, no empty
        /// part, no "." or "..", no character a file name may not hold. A file that tries to write
        /// outside the folder ("../../Windows/...") is refused here.
        /// </summary>
        private static bool SafeInside(string? path)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf('\\') >= 0 || path.IndexOf(':') >= 0) return false;
            string[] parts = path.Split('/');
            char[] bad = Path.GetInvalidFileNameChars();
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.Length == 0 || part == "." || part == ".." || part.IndexOfAny(bad) >= 0) return false;
            }
            return true;
        }

        /// <summary>A path inside the file ('/' between parts) as a path on this computer.</summary>
        private static string ToLocal(string inside)
        {
            return inside.Replace('/', Path.DirectorySeparatorChar);
        }

        /// <summary>
        /// Adds every file and every empty folder under a folder, with paths "&lt;prefix&gt;/&lt;path inside&gt;"
        /// ('/' between parts; no prefix when it is empty).
        /// </summary>
        private static void AddFolder(string root, string prefix, List<ZipItem> items, List<string> emptyFolders)
        {
            List<string> files = new List<string>();
            List<string> empty = new List<string>();
            Collect(root, string.Empty, files, empty);
            for (int i = 0; i < files.Count; i++)
            {
                string inside = Join(prefix, files[i]);
                items.Add(new ZipItem(inside, Path.Combine(root, ToLocal(files[i])), inside));
            }
            for (int i = 0; i < empty.Count; i++) emptyFolders.Add(Join(prefix, empty[i]));
        }

        /// <summary>Lists every file and every empty folder under a folder, paths with '/' between parts.</summary>
        private static void Collect(string root, string inside, List<string> files, List<string> emptyFolders)
        {
            string here = inside.Length == 0 ? root : Path.Combine(root, ToLocal(inside));
            string[] found = Directory.GetFiles(here);
            Array.Sort(found, StringComparer.Ordinal);
            for (int i = 0; i < found.Length; i++)
            {
                files.Add(Join(inside, Path.GetFileName(found[i])));
            }
            string[] folders = Directory.GetDirectories(here);
            Array.Sort(folders, StringComparer.Ordinal);
            for (int i = 0; i < folders.Length; i++)
            {
                string child = Join(inside, Path.GetFileName(folders[i]));
                if (Directory.GetFileSystemEntries(folders[i]).Length == 0) emptyFolders.Add(child);
                else Collect(root, child, files, emptyFolders);
            }
        }

        /// <summary>
        /// Adds one disk image, cartridge or ROM a setup names. A file inside the machine's Media (or
        /// ROMs) folder keeps its path inside it; one from elsewhere goes in by its file name, with
        /// " (2)" when another file already took that name in the export.
        /// </summary>
        /// <returns>Null when added; why not otherwise.</returns>
        private static string? AddMedia(string use, string slot, string path, string root, string prefix, List<MachineArchiveMedia> media,
            Dictionary<string, string> bySource, HashSet<string> usedInside, List<ZipItem> items, List<string> emptyFolders)
        {
            string full = Path.GetFullPath(path);
            bool isFolder = Directory.Exists(full);
            if (!isFolder && !File.Exists(full))
            {
                return "it names " + full + ", which is not on disk.";
            }

            if (!bySource.TryGetValue(full, out string? inside))
            {
                string rootSlash = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string rel = full.StartsWith(rootSlash, StringComparison.OrdinalIgnoreCase)
                    ? full.Substring(rootSlash.Length).Replace('\\', '/')
                    : Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                inside = prefix + rel;
                int n = 2;
                while (usedInside.Contains(inside) || UnderAny(usedInside, inside))
                {
                    inside = prefix + WithNumber(rel, n, isFolder);
                    n++;
                }
                usedInside.Add(inside);
                bySource[full] = inside;
                if (isFolder) AddFolder(full, inside, items, emptyFolders);
                else items.Add(new ZipItem(inside, full, inside));
            }
            media.Add(new MachineArchiveMedia { Use = use, Slot = slot, Path = inside, IsFolder = isFolder });
            return null;
        }

        /// <summary>Whether a path lies inside, or holds, one already taken (a folder and a file in it).</summary>
        private static bool UnderAny(HashSet<string> taken, string inside)
        {
            HashSet<string>.Enumerator e = taken.GetEnumerator();
            while (e.MoveNext())
            {
                if (inside.StartsWith(e.Current + "/", StringComparison.OrdinalIgnoreCase) || e.Current.StartsWith(inside + "/", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>"Sub/disk 1.img" with a number: "Sub/disk 1 (2).img"; a folder "Games" becomes "Games (2)".</summary>
        private static string WithNumber(string rel, int n, bool isFolder)
        {
            int slash = rel.LastIndexOf('/');
            string folder = slash < 0 ? string.Empty : rel.Substring(0, slash + 1);
            string name = slash < 0 ? rel : rel.Substring(slash + 1);
            string ext = isFolder ? string.Empty : Path.GetExtension(name);
            string stem = name.Substring(0, name.Length - ext.Length);
            return folder + stem + " (" + n.ToString(CultureInfo.InvariantCulture) + ")" + ext;
        }

        /// <summary>
        /// Puts one unpacked disk image, cartridge, ROM or folder of them in a machine's Media or ROMs
        /// folder: at its own path when nothing is there; not at all when the same bytes are there
        /// (that one is used); else under the first free numbered name. Never overwrites.
        /// </summary>
        /// <returns>Where it is now, inside the Media or ROMs folder, '/' between parts.</returns>
        private static string PlaceUnit(string staged, string zipPath, string root, string inside, bool isFolder, Dictionary<string, string> sha, List<string> placed, out bool reused)
        {
            int n = 1;
            while (true)
            {
                string candidate = n == 1 ? inside : WithNumber(inside, n, isFolder);
                n++;
                string full = Path.Combine(root, ToLocal(candidate));
                if (!Directory.Exists(full) && !File.Exists(full))
                {
                    string? parent = Path.GetDirectoryName(full);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    if (isFolder)
                    {
                        if (Directory.Exists(staged)) FolderMove.Move(staged, full);
                        else Directory.CreateDirectory(full);
                    }
                    else
                    {
                        File.Move(staged, full);
                    }
                    placed.Add(full);
                    reused = false;
                    return candidate;
                }
                bool same = isFolder
                    ? Directory.Exists(full) && SameFolder(full, zipPath, sha)
                    : File.Exists(full) && sha.TryGetValue(zipPath, out string? want) && string.Equals(HashOf(full), want, StringComparison.OrdinalIgnoreCase);
                if (same)
                {
                    reused = true;
                    return candidate;
                }
            }
        }

        /// <summary>Whether a folder on disk holds exactly the files a setup file lists under a folder, with the same bytes.</summary>
        private static bool SameFolder(string folder, string zipPath, Dictionary<string, string> sha)
        {
            List<string> files = new List<string>();
            List<string> empty = new List<string>();
            Collect(folder, string.Empty, files, empty);
            string prefix = zipPath + "/";
            int listed = 0;
            Dictionary<string, string>.Enumerator e = sha.GetEnumerator();
            while (e.MoveNext())
            {
                if (e.Current.Key.StartsWith(prefix, StringComparison.Ordinal)) listed++;
            }
            if (files.Count != listed) return false;
            for (int i = 0; i < files.Count; i++)
            {
                if (!sha.TryGetValue(prefix + files[i], out string? want)) return false;
                if (!string.Equals(HashOf(Path.Combine(folder, ToLocal(files[i]))), want, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        /// <summary>
        /// Points an imported setup's settings at its media where the import put them: every disk,
        /// the cartridge and every ROM slot the file names, as a path inside Media or ROMs.
        /// </summary>
        private static void PointAtMedia(MachineConfig config, MachineArchiveMedia[] media, Dictionary<string, string> finalOf)
        {
            for (int i = 0; i < media.Length; i++)
            {
                MachineArchiveMedia m = media[i];
                string final = finalOf[m.Path];
                if (m.Use == UseDisk)
                {
                    MountedImage[]? disks = config.Storage?.Disks;
                    if (disks != null && int.TryParse(m.Slot, NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index < disks.Length)
                    {
                        disks[index].Path = final;
                    }
                }
                else if (m.Use == UseCartridge)
                {
                    config.Cartridge = final;
                }
                else if (m.Use == UseRom)
                {
                    config.Roms ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    config.Roms[m.Slot] = final;
                }
            }
        }

        /// <summary>The setup names a machine type has, for a message.</summary>
        private static string SetupNamesText(List<MachineSetupInfo> setups)
        {
            if (setups.Count == 0) return string.Empty;
            string text = " Its setups are: ";
            for (int i = 0; i < setups.Count; i++)
            {
                text += (i == 0 ? "'" : ", '") + setups[i].Name + "'";
            }
            return text + ".";
        }

        /// <summary>Joins two parts of a path inside the file.</summary>
        private static string Join(string inside, string name)
        {
            return inside.Length == 0 ? name : inside + "/" + name;
        }

        /// <summary>The file, or "name (2).ext", "name (3).ext" when it is there already.</summary>
        private static string UniqueFile(string path, string extension)
        {
            if (!File.Exists(path)) return path;
            string folder = Path.GetDirectoryName(path) ?? string.Empty;
            string stem = Path.GetFileName(path);
            stem = stem.Substring(0, stem.Length - extension.Length);
            int n = 2;
            while (true)
            {
                string candidate = Path.Combine(folder, stem + " (" + n.ToString(CultureInfo.InvariantCulture) + ")" + extension);
                if (!File.Exists(candidate)) return candidate;
                n++;
            }
        }

        /// <summary>The folder, or "name (2)", "name (3)" when it is there already.</summary>
        private static string UniqueFolder(string path)
        {
            if (!Directory.Exists(path) && !File.Exists(path)) return path;
            int n = 2;
            while (true)
            {
                string candidate = path + " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
                if (!Directory.Exists(candidate) && !File.Exists(candidate)) return candidate;
                n++;
            }
        }

        /// <summary>The SHA-256 of a file, in hexadecimal.</summary>
        private static string HashOf(string file)
        {
            using FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using SHA256 sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(stream));
        }

        /// <summary>The free space on the real drive of a folder.</summary>
        private static long RealFreeSpace(string folder)
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(folder));
            return new DriveInfo(string.IsNullOrEmpty(root) ? folder : root).AvailableFreeSpace;
        }

        /// <summary>Deletes a file this code made, if it is there.</summary>
        private static void DeleteQuietly(string file)
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch (IOException)
            {
                // Left for the next try; the export or import already reported its own failure.
            }
            catch (UnauthorizedAccessException)
            {
                // As above.
            }
        }

        /// <summary>Deletes a folder this code made, if it is there.</summary>
        private static void DeleteFolderQuietly(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            catch (IOException)
            {
                // Left for the next try; the import already reported its own failure.
            }
            catch (UnauthorizedAccessException)
            {
                // As above.
            }
        }

        /// <summary>A new manifest with what every kind holds.</summary>
        private static MachineArchiveManifest NewManifest(string kind, string machineName, MachineArchiveInfo info, List<string> emptyFolders, int fileCount)
        {
            return new MachineArchiveManifest
            {
                Format = FormatVersion,
                Kind = kind,
                MachineName = machineName,
                MachineTypes = info.MachineTypes ?? Array.Empty<string>(),
                Description = info.Description ?? string.Empty,
                AppVersion = info.AppVersion ?? string.Empty,
                Created = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                Folders = emptyFolders.ToArray(),
                Files = new MachineArchiveFile[fileCount],
            };
        }

        /// <summary>The setups of this archive's settings root (the folder that holds the Machines folder).</summary>
        private MachineSetupStore Store()
        {
            return new MachineSetupStore(Path.GetDirectoryName(_machines) ?? _machines);
        }

        /// <summary>
        /// Works out the file an export writes: the named one (a full path; refused when it is there
        /// and the user did not agree), or a free default name in the Exports folder.
        /// </summary>
        /// <returns>Null when fine; why not otherwise.</returns>
        private string? TargetFile(string? file, bool replace, string defaultName, string extension, out string target)
        {
            if (string.IsNullOrWhiteSpace(file))
            {
                Directory.CreateDirectory(_exports);
                target = UniqueFile(Path.Combine(_exports, defaultName), extension);
                return null;
            }
            target = file;
            if (!Path.IsPathFullyQualified(file))
            {
                return "The export file must be a full path, such as D:\\Backup\\" + defaultName + ".";
            }
            if (File.Exists(target) && !replace)
            {
                return "There is a file " + target + " already; it is not overwritten. Name another file.";
            }
            string? parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            return null;
        }

        /// <summary>
        /// Writes the zip: every item, then the manifest with the sizes and hashes found while
        /// writing. The free space is checked first; a cancelled or failed write leaves no file.
        /// </summary>
        private MachineArchiveResult WriteFile(string target, bool replace, MachineArchiveManifest manifest, List<ZipItem> items, string what, ProgressReport? progress, CancellationToken cancel)
        {
            long total = 0;
            for (int i = 0; i < items.Count; i++) total += new FileInfo(items[i].Source).Length;

            // Room on the target drive before anything is written. The zip is usually smaller than
            // the files (disk images pack well), but how much smaller is not known until it is
            // written, so the full size is asked for: a half-written backup is worth nothing.
            string targetFolder = Path.GetDirectoryName(Path.GetFullPath(target)) ?? _exports;
            long freeThere = _freeSpace(targetFolder);
            if (freeThere < total)
            {
                return MachineArchiveResult.Fail(
                    "Not enough free space to export " + what + ": it needs up to " + RetroCoreHome.DescribeSize(total)
                    + " and " + RetroCoreHome.DescribeSize(freeThere) + " is free on the drive of " + targetFolder + ". No file was written.");
            }

            string partial = target + ".partial";
            byte[] buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
            bool finished = false;
            try
            {
                long done = 0;
                using (FileStream output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                using (ZipArchive zip = new ZipArchive(output, ZipArchiveMode.Create))
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        ZipItem item = items[i];
                        progress?.Invoke(done, total, item.Inside);
                        ZipArchiveEntry entry = zip.CreateEntry(item.Entry, CompressionLevel.Fastest);
                        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        long length = 0;

                        // FileShare.ReadWrite: a running machine may hold its disk image open.
                        using (FileStream input = new FileStream(item.Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (Stream into = entry.Open())
                        {
                            int read;
                            while ((read = input.Read(buffer, 0, ChunkSize)) > 0)
                            {
                                cancel.ThrowIfCancellationRequested();
                                hash.AppendData(buffer, 0, read);
                                into.Write(buffer, 0, read);
                                length += read;
                                done += read;
                                progress?.Invoke(done, total, item.Inside);
                            }
                        }

                        manifest.Files[i] = new MachineArchiveFile { Path = item.Inside, Size = length, Sha256 = Convert.ToHexString(hash.GetHashAndReset()) };
                    }

                    // The manifest last: it holds the hashes worked out while the files were written.
                    ZipArchiveEntry manifestEntry = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
                    using Stream manifestStream = manifestEntry.Open();
                    JsonSerializer.Serialize(manifestStream, manifest, JsonOptions);
                }

                File.Move(partial, target, replace);
                finished = true;
                return MachineArchiveResult.Done(
                    "Exported " + what + " (" + items.Count.ToString(CultureInfo.InvariantCulture) + " files, "
                    + RetroCoreHome.DescribeSize(total) + ") to " + target + ".",
                    target,
                    what);
            }
            catch (OperationCanceledException)
            {
                return MachineArchiveResult.Fail("The export of " + what + " was cancelled; no file was written.", cancelled: true);
            }
            catch (IOException e)
            {
                return MachineArchiveResult.Fail("The export of " + what + " failed: " + e.Message);
            }
            catch (UnauthorizedAccessException e)
            {
                return MachineArchiveResult.Fail("The export of " + what + " failed: " + e.Message);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
                if (!finished) DeleteQuietly(partial);
            }
        }

        /// <summary>
        /// Opens a file, reads its manifest, checks it is of the kind wanted and that it holds exactly
        /// the files its list names.
        /// </summary>
        /// <returns>The open file, or null with <paramref name="refused"/> saying why.</returns>
        private Opened? Open(string file, string kind, out MachineArchiveResult? refused)
        {
            refused = null;
            if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
            {
                refused = MachineArchiveResult.Fail("There is no file " + file + ".");
                return null;
            }

            string shortName = Path.GetFileName(file);
            ZipArchive zip;
            try
            {
                zip = ZipFile.OpenRead(file);
            }
            catch (InvalidDataException)
            {
                refused = MachineArchiveResult.Fail(shortName + " is not a RetroCore machine or setup file, or it is damaged: it cannot be opened as one. Nothing was imported.");
                return null;
            }
            catch (IOException e)
            {
                refused = MachineArchiveResult.Fail(shortName + " cannot be read: " + e.Message);
                return null;
            }
            catch (UnauthorizedAccessException e)
            {
                refused = MachineArchiveResult.Fail(shortName + " cannot be read: " + e.Message);
                return null;
            }

            bool keep = false;
            try
            {
                MachineArchiveManifest? manifest = ReadManifest(zip, shortName, out string? problem);
                if (manifest == null)
                {
                    refused = MachineArchiveResult.Fail(problem + " Nothing was imported.");
                    return null;
                }
                if (!string.Equals(manifest.Kind, kind, StringComparison.Ordinal))
                {
                    refused = MachineArchiveResult.Fail(kind == KindSetup
                        ? shortName + " is a backup of a whole machine, not one setup: use Import machine (backup), or machine.import. Nothing was imported."
                        : shortName + " holds one setup, not a whole machine: use Import setup, or machine.import-setup. Nothing was imported.");
                    return null;
                }

                // Every file the manifest names is in the file, and nothing else is.
                string prefix = kind == KindMachine ? FilesFolder : string.Empty;
                Dictionary<string, ZipArchiveEntry> entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
                for (int i = 0; i < zip.Entries.Count; i++)
                {
                    ZipArchiveEntry entry = zip.Entries[i];
                    if (entry.FullName == ManifestName) continue;
                    if (!entry.FullName.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        refused = MachineArchiveResult.Fail(Damaged(shortName, "it holds " + entry.FullName + ", which is not part of a machine."));
                        return null;
                    }
                    entries[entry.FullName.Substring(prefix.Length)] = entry;
                }

                long total = 0;
                for (int i = 0; i < manifest.Files.Length; i++)
                {
                    MachineArchiveFile f = manifest.Files[i];
                    if (!entries.ContainsKey(f.Path))
                    {
                        refused = MachineArchiveResult.Fail(Damaged(shortName, "the file " + f.Path + " named in it is missing."));
                        return null;
                    }
                    total += f.Size;
                }
                if (entries.Count != manifest.Files.Length)
                {
                    refused = MachineArchiveResult.Fail(Damaged(shortName, "it holds files its list does not name."));
                    return null;
                }

                keep = true;
                return new Opened(zip, shortName, manifest, entries, total);
            }
            catch (InvalidDataException e)
            {
                refused = MachineArchiveResult.Fail(Damaged(shortName, e.Message));
                return null;
            }
            finally
            {
                if (!keep) zip.Dispose();
            }
        }

        /// <summary>Refuses an import the drive of the Machines folder has no room for.</summary>
        /// <returns>Null when there is room; the message otherwise.</returns>
        private string? CheckSpace(long total, string what)
        {
            Directory.CreateDirectory(_machines);
            long free = _freeSpace(_machines);
            if (free >= total) return null;
            return "Not enough free space to import " + what + ": it needs " + RetroCoreHome.DescribeSize(total)
                + " and " + RetroCoreHome.DescribeSize(free) + " is free on the drive of " + _machines + ". Nothing was imported.";
        }

        /// <summary>
        /// Unpacks every file of an opened file into a hidden folder, checking each one's size and
        /// SHA-256 against the list.
        /// </summary>
        /// <returns>Null when every file is right; the refusal otherwise.</returns>
        private static MachineArchiveResult? Unpack(Opened opened, string prefix, string staging, byte[] buffer, ProgressReport? progress, CancellationToken cancel)
        {
            MachineArchiveManifest manifest = opened.Manifest;
            Directory.CreateDirectory(staging);
            for (int i = 0; i < manifest.Folders.Length; i++)
            {
                Directory.CreateDirectory(Path.Combine(staging, ToLocal(manifest.Folders[i])));
            }

            long done = 0;
            for (int i = 0; i < manifest.Files.Length; i++)
            {
                cancel.ThrowIfCancellationRequested();
                MachineArchiveFile f = manifest.Files[i];
                progress?.Invoke(done, opened.Total, f.Path);
                string target = Path.Combine(staging, ToLocal(f.Path));
                string? parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long length = 0;
                using (Stream from = opened.Entries[f.Path].Open())
                using (FileStream into = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    int read;
                    while ((read = from.Read(buffer, 0, ChunkSize)) > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        length += read;
                        if (length > f.Size)
                        {
                            return MachineArchiveResult.Fail(Damaged(opened.ShortName, "the file " + f.Path + " is bigger than its list says."));
                        }
                        hash.AppendData(buffer, 0, read);
                        into.Write(buffer, 0, read);
                        done += read;
                        progress?.Invoke(done, opened.Total, f.Path);
                    }
                }

                if (length != f.Size || !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), f.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return MachineArchiveResult.Fail(Damaged(opened.ShortName, "the file " + f.Path + " does not match its size and check sum."));
                }
            }
            return null;
        }

        /// <summary>One file to write into the zip.</summary>
        private readonly struct ZipItem
        {
            /// <summary>Initializes a new instance of the <see cref="ZipItem"/> struct.</summary>
            public ZipItem(string inside, string source, string entry)
            {
                Inside = inside;
                Source = source;
                Entry = entry;
            }

            /// <summary>Gets the path the manifest lists it by.</summary>
            public string Inside { get; }

            /// <summary>Gets the file on disk.</summary>
            public string Source { get; }

            /// <summary>Gets the zip entry's full name.</summary>
            public string Entry { get; }
        }

        /// <summary>
        /// What finished imports did, as steps that take them back, for a list import that is
        /// cancelled after some items are in. Steps run last first, each once.
        /// </summary>
        private sealed class ImportJournal
        {
            /// <summary>The steps, in the order the work was done.</summary>
            private readonly List<UndoStep> _steps = new List<UndoStep>();

            /// <summary>One step that takes back part of an import.</summary>
            public delegate void UndoStep();

            /// <summary>Adds a step.</summary>
            public void Add(UndoStep step)
            {
                _steps.Add(step);
            }

            /// <summary>Runs every step, last first, then forgets them. A step that fails does not stop the others.</summary>
            public void UndoAll()
            {
                for (int i = _steps.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        _steps[i]();
                    }
                    catch (IOException e)
                    {
                        RetroCore.Common.Logger.Log("[Import] could not take back part of an import: " + e.Message, RetroCore.Common.Logger.LogLevel.Warning);
                    }
                    catch (UnauthorizedAccessException e)
                    {
                        RetroCore.Common.Logger.Log("[Import] could not take back part of an import: " + e.Message, RetroCore.Common.Logger.LogLevel.Warning);
                    }
                }
                _steps.Clear();
            }
        }

        /// <summary>One setup gathered for export: what goes in its file, before anything is written.</summary>
        private sealed class PreparedSetup
        {
            /// <summary>Initializes a new instance of the <see cref="PreparedSetup"/> class.</summary>
            public PreparedSetup(MachineConfigKey machine, string name, string what, MachineArchiveManifest manifest, List<ZipItem> items, long total)
            {
                Machine = machine;
                Name = name;
                What = what;
                Manifest = manifest;
                Items = items;
                Total = total;
            }

            /// <summary>Gets the machine type.</summary>
            public MachineConfigKey Machine { get; }

            /// <summary>Gets the setup's name as it is kept.</summary>
            public string Name { get; }

            /// <summary>Gets "the setup 'X' of Y", for messages.</summary>
            public string What { get; }

            /// <summary>Gets the manifest, its file list filled in while writing.</summary>
            public MachineArchiveManifest Manifest { get; }

            /// <summary>Gets the files to write.</summary>
            public List<ZipItem> Items { get; }

            /// <summary>Gets the bytes of all the files.</summary>
            public long Total { get; }
        }

        /// <summary>An opened, listed and checked file, before unpacking.</summary>
        private sealed class Opened
        {
            /// <summary>Initializes a new instance of the <see cref="Opened"/> class.</summary>
            public Opened(ZipArchive zip, string shortName, MachineArchiveManifest manifest, Dictionary<string, ZipArchiveEntry> entries, long total)
            {
                Zip = zip;
                ShortName = shortName;
                Manifest = manifest;
                Entries = entries;
                Total = total;
            }

            /// <summary>Gets the open zip; the caller disposes it.</summary>
            public ZipArchive Zip { get; }

            /// <summary>Gets the file's name, for messages.</summary>
            public string ShortName { get; }

            /// <summary>Gets the checked manifest.</summary>
            public MachineArchiveManifest Manifest { get; }

            /// <summary>Gets the zip entries by their listed path.</summary>
            public Dictionary<string, ZipArchiveEntry> Entries { get; }

            /// <summary>Gets the bytes of all listed files.</summary>
            public long Total { get; }
        }
    }

    /// <summary>
    /// What an import does when the name is taken (Ronny, 2026-12-04).
    /// </summary>
    public enum MachineArchiveNameChoice
    {
        /// <summary>Stop before anything is unpacked, so the user can be asked.</summary>
        Ask,

        /// <summary>
        /// Give it a new name: a setup becomes "Name (2)"; a whole-machine backup brings its setups in
        /// as new setups of that machine.
        /// </summary>
        NewName,

        /// <summary>Put it in the old one's place; the old one is kept as a dated copy ("Overwrite" in a list).</summary>
        Replace,
    }

    /// <summary>
    /// One file in a list import (<see cref="MachineArchive.Inspect"/>, <see cref="MachineArchive.ImportMany"/>):
    /// what it holds, whether its name is taken, and what the user chose for it.
    /// </summary>
    public sealed class MachineArchiveImportItem
    {
        /// <summary>Gets or sets the file, a full path.</summary>
        public string File { get; set; } = string.Empty;

        /// <summary>Gets or sets the kind: <see cref="MachineArchive.KindSetup"/> or <see cref="MachineArchive.KindMachine"/>; empty when it cannot be read.</summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>Gets or sets the machine folder's name the file names.</summary>
        public string MachineName { get; set; } = string.Empty;

        /// <summary>Gets or sets the machine folder it goes into in this program.</summary>
        public string? MachineFolder { get; set; }

        /// <summary>Gets or sets the machine type of a setup file; empty for a whole machine.</summary>
        public string MachineId { get; set; } = string.Empty;

        /// <summary>Gets or sets the setup's name of a setup file; empty for a whole machine.</summary>
        public string SetupName { get; set; } = string.Empty;

        /// <summary>Gets or sets the bytes of all the files in it.</summary>
        public long Size { get; set; }

        /// <summary>Gets or sets a value indicating whether the setup's name (or the whole machine's folder) is taken.</summary>
        public bool NameTaken { get; set; }

        /// <summary>Gets or sets why it cannot be imported, or null when it can.</summary>
        public string? Problem { get; set; }

        /// <summary>Gets or sets a value indicating whether it is to be imported (the row's check box; on by default).</summary>
        public bool Include { get; set; } = true;

        /// <summary>Gets or sets what to do when the name is taken: <see cref="MachineArchiveNameChoice.NewName"/> (the default) or <see cref="MachineArchiveNameChoice.Replace"/> ("Overwrite").</summary>
        public MachineArchiveNameChoice Choice { get; set; } = MachineArchiveNameChoice.NewName;

        /// <summary>Gets or sets what its import did, after <see cref="MachineArchive.ImportMany"/>; null before.</summary>
        public MachineArchiveResult? Result { get; set; }

        /// <summary>Gets what the row says: "pcat486 - DOS 6.22", "C64 (whole machine)", or the file's name when it cannot be read.</summary>
        public string Label
        {
            get
            {
                if (Kind == MachineArchive.KindSetup) return MachineId + " - " + SetupName;
                if (Kind == MachineArchive.KindMachine) return MachineName + " (whole machine)";
                return System.IO.Path.GetFileName(File);
            }
        }
    }

    /// <summary>
    /// What a list import did (<see cref="MachineArchive.ImportMany"/>).
    /// </summary>
    public sealed class MachineArchiveBatchResult
    {
        /// <summary>Initializes a new instance of the <see cref="MachineArchiveBatchResult"/> class.</summary>
        /// <param name="ok">Whether every chosen item went in.</param>
        /// <param name="cancelled">Whether the user stopped it (then nothing was imported).</param>
        /// <param name="message">What happened, one line per item after a heading line.</param>
        /// <param name="imported">How many items went in.</param>
        /// <param name="failed">How many could not be imported.</param>
        public MachineArchiveBatchResult(bool ok, bool cancelled, string message, int imported, int failed)
        {
            Ok = ok;
            Cancelled = cancelled;
            Message = message;
            Imported = imported;
            Failed = failed;
        }

        /// <summary>Gets a value indicating whether every chosen item went in.</summary>
        public bool Ok { get; }

        /// <summary>Gets a value indicating whether the user stopped it; then everything was taken back.</summary>
        public bool Cancelled { get; }

        /// <summary>Gets what happened, in words for the screen.</summary>
        public string Message { get; }

        /// <summary>Gets how many items went in.</summary>
        public int Imported { get; }

        /// <summary>Gets how many items could not be imported.</summary>
        public int Failed { get; }
    }

    /// <summary>
    /// What the manifest of an export says about the machine besides its files.
    /// </summary>
    public sealed class MachineArchiveInfo
    {
        /// <summary>Gets or sets the models kept in the machine folder (catalogue ids, for example "maciici").</summary>
        public string[]? MachineTypes { get; set; }

        /// <summary>Gets or sets the machine's description, as the machine list shows it.</summary>
        public string? Description { get; set; }

        /// <summary>Gets or sets the version of RetroCore that made the export.</summary>
        public string? AppVersion { get; set; }
    }

    /// <summary>
    /// The manifest inside a machine or setup file (<see cref="MachineArchive.ManifestName"/>).
    /// </summary>
    public sealed class MachineArchiveManifest
    {
        /// <summary>Gets or sets the format of this manifest (<see cref="MachineArchive.FormatVersion"/>).</summary>
        public int Format { get; set; }

        /// <summary>
        /// Gets or sets which kind of file it is: <see cref="MachineArchive.KindSetup"/> (one setup) or
        /// <see cref="MachineArchive.KindMachine"/> (a whole-machine backup).
        /// </summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>Gets or sets the machine folder's name.</summary>
        public string MachineName { get; set; } = string.Empty;

        /// <summary>Gets or sets the machine type (board, catalogue id) of a setup file; empty in a machine file.</summary>
        public string MachineId { get; set; } = string.Empty;

        /// <summary>Gets or sets the setup's name in a setup file; empty in a machine file.</summary>
        public string SetupName { get; set; } = string.Empty;

        /// <summary>Gets or sets the models kept in the machine folder (catalogue ids).</summary>
        public string[] MachineTypes { get; set; } = Array.Empty<string>();

        /// <summary>Gets or sets the machine's (or the setup's) description.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>Gets or sets the version of RetroCore that made the file.</summary>
        public string AppVersion { get; set; } = string.Empty;

        /// <summary>Gets or sets when the file was made, UTC, "yyyy-MM-ddTHH:mm:ssZ".</summary>
        public string Created { get; set; } = string.Empty;

        /// <summary>Gets or sets the empty folders, paths with '/' between parts.</summary>
        public string[] Folders { get; set; } = Array.Empty<string>();

        /// <summary>Gets or sets every file.</summary>
        public MachineArchiveFile[] Files { get; set; } = Array.Empty<MachineArchiveFile>();

        /// <summary>Gets or sets what a setup file's setup names: every disk, cartridge and ROM use; empty in a machine file.</summary>
        public MachineArchiveMedia[] Media { get; set; } = Array.Empty<MachineArchiveMedia>();
    }

    /// <summary>
    /// One file in a machine or setup file's manifest.
    /// </summary>
    public sealed class MachineArchiveFile
    {
        /// <summary>
        /// Gets or sets the path, '/' between parts: inside the machine folder for a machine file;
        /// the full name in the zip (<c>setup/</c>, <c>media/</c> or <c>roms/</c>) for a setup file.
        /// </summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>Gets or sets the size in bytes.</summary>
        public long Size { get; set; }

        /// <summary>Gets or sets the SHA-256 of the file, in hexadecimal.</summary>
        public string Sha256 { get; set; } = string.Empty;
    }

    /// <summary>
    /// One disk image, cartridge or ROM a setup names, in a setup file's manifest.
    /// </summary>
    public sealed class MachineArchiveMedia
    {
        /// <summary>Gets or sets what it is used as: <see cref="MachineArchive.UseDisk"/>, <see cref="MachineArchive.UseCartridge"/> or <see cref="MachineArchive.UseRom"/>.</summary>
        public string Use { get; set; } = string.Empty;

        /// <summary>Gets or sets where: the drive's place in the setup's disk list ("0", "1"), the ROM slot, or empty for the cartridge.</summary>
        public string Slot { get; set; } = string.Empty;

        /// <summary>Gets or sets its path in the file (<c>media/...</c> or <c>roms/...</c>); two uses of the same file share one path.</summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>Gets or sets a value indicating whether it is a folder (a drive that shows a host folder) rather than one file.</summary>
        public bool IsFolder { get; set; }
    }

    /// <summary>
    /// What an export or import did.
    /// </summary>
    public sealed class MachineArchiveResult
    {
        /// <summary>Initializes a new instance of the <see cref="MachineArchiveResult"/> class.</summary>
        private MachineArchiveResult(bool ok, bool cancelled, bool needsReplace, string message, string? path, string? name)
        {
            Ok = ok;
            Cancelled = cancelled;
            NeedsReplace = needsReplace;
            Message = message;
            Path = path;
            Name = name;
        }

        /// <summary>Gets a value indicating whether it worked.</summary>
        public bool Ok { get; }

        /// <summary>Gets a value indicating whether the user stopped it.</summary>
        public bool Cancelled { get; }

        /// <summary>
        /// Gets a value indicating whether an import stopped, before anything was unpacked, because the
        /// name is taken (the setup's name, or the whole machine's folder): the user must choose
        /// Replace (the old one is kept as a dated copy), New name, or Cancel.
        /// </summary>
        public bool NeedsReplace { get; }

        /// <summary>Gets what happened, in words for the screen.</summary>
        public string Message { get; }

        /// <summary>Gets the file written (export), or the machine or setup folder made (import); null when it failed.</summary>
        public string? Path { get; }

        /// <summary>Gets the machine's or setup's name: the one exported, or the one the import gave it; null when it failed.</summary>
        public string? Name { get; }

        /// <summary>A result that worked.</summary>
        internal static MachineArchiveResult Done(string message, string path, string name)
        {
            return new MachineArchiveResult(true, false, false, message, path, name);
        }

        /// <summary>A result that failed.</summary>
        internal static MachineArchiveResult Fail(string message, bool cancelled = false)
        {
            return new MachineArchiveResult(false, cancelled, false, message, null, null);
        }

        /// <summary>A whole-machine import that waits for "replace" or cancel.</summary>
        internal static MachineArchiveResult NeedsReplacing(string message)
        {
            return new MachineArchiveResult(false, false, true, message, null, null);
        }
    }
}
