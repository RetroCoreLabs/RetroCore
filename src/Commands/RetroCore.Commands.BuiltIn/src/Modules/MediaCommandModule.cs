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

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Storage;
using RetroCore.Media.Catalogue;
using RetroCore.Media.Catalogue.Ratings;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// <c>media.*</c>: find software for the attached machine on the web archives the online
    /// sources give it (shipped list and the user's file), download it and mount it. The same catalogue the Avalonia window
    /// uses, so everything the window does can be scripted and tested here.
    /// </summary>
    /// <remarks>
    /// The commands keep three numbered lists between calls: the releases of the last
    /// <c>media.search</c> or <c>media.browse</c>, the files of the last <c>media.files</c>, and the
    /// mountable files of the last <c>media.get</c>. Each later command takes a number from the
    /// list before it.
    /// </remarks>
    [CommandModule(Name = "media", Category = CommandCategories.Media, Description = "Online media catalogue — search web archives for tapes, disks and cartridges, download and mount them.")]
    public sealed class MediaCommandModule
    {
        private const int DefaultMaxResults = 50;

        private readonly IMachineSession _session;

        private readonly MediaCatalogueRegistry _registry;

        /// <summary>
        /// Every machine the host knows, for <c>media.pack</c>; null when the host gave none.
        /// </summary>
        private readonly IMachineCatalogue? _catalogue;

        // The setup in use is told what media.mount put in; null in a host without saved settings.
        private readonly IMachineSavedSettings? _savedSettings;

        private MediaCatalogueService? _service;

        private Type? _serviceMachineType;

        private MediaCatalogueItem[] _lastItems = Array.Empty<MediaCatalogueItem>();

        private MediaCatalogueFile[] _lastFiles = Array.Empty<MediaCatalogueFile>();

        private string[] _lastCandidates = Array.Empty<string>();

        /// <summary>
        /// Creates the module on the real registry (HTTP, default cache folder).
        /// </summary>
        /// <param name="session">The machine session; the attached machine's type names the sites.</param>
        public MediaCommandModule(IMachineSession session)
            : this(session, MediaCatalogueRegistry.CreateDefault())
        {
        }

        /// <summary>
        /// Creates the module on a given registry (tests pass one with a fake transport).
        /// </summary>
        /// <param name="session">The machine session.</param>
        /// <param name="registry">The site providers.</param>
        public MediaCommandModule(IMachineSession session, MediaCatalogueRegistry registry)
            : this(session, registry, null)
        {
        }

        /// <summary>
        /// Creates the module with the host's machine catalogue, which <c>media.pack</c> walks.
        /// </summary>
        /// <param name="session">The machine session.</param>
        /// <param name="registry">The site providers.</param>
        /// <param name="catalogue">Every machine the host knows; null leaves <c>media.pack</c> without machines.</param>
        /// <param name="savedSettings">The host's saved settings, or null when it keeps none.</param>
        public MediaCommandModule(IMachineSession session, MediaCatalogueRegistry registry, IMachineCatalogue? catalogue, IMachineSavedSettings? savedSettings = null)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _catalogue = catalogue;
            _savedSettings = savedSettings;
        }

        /// <summary>Lists the archives the attached machine declares.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("media.sites", Description = "List the web archives the attached machine can fetch software from.")]
        public void Sites(ICommandContext ctx)
        {
            MediaCatalogueService? service = GetService(ctx);
            if (service == null)
            {
                return;
            }

            TableModel table = new TableModel("#", "Site", "Root", "Can", "Home page");
            for (int i = 0; i < service.Sources.Count; i++)
            {
                MediaCatalogueSource s = service.Sources[i];
                table.AddRow((i + 1).ToString(CultureInfo.InvariantCulture), s.ToDisplayString(), s.Root, s.Provider.Capabilities.ToString(), s.Provider.HomePage);
            }
            ctx.Output.WriteTable(table);
            for (int i = 0; i < service.UnknownSiteIds.Count; i++)
            {
                ctx.Output.WriteError("The machine names site '" + service.UnknownSiteIds[i] + "' but no provider is registered for it.");
            }
            ctx.Output.WriteLine("Downloads land in " + service.DownloadsRoot);
        }

        /// <summary>Searches every declared archive for releases matching the words.</summary>
        /// <param name="text">Words that must all appear in the title or publisher; empty lists everything up to --max.</param>
        /// <param name="site">Limit to one site id (see media.sites).</param>
        /// <param name="max">Most releases to show (default 50; 0 = all).</param>
        /// <param name="sort">The order: listed, title, year, rating, category (then rating) or publisher.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("media.search", Description = "Search the attached machine's web archives for software. Numbers the hits for media.files.")]
        public void Search(
            [Arg(Name = "text", Description = "Words to match in the title or publisher. Omit to list everything.", Required = false)] string text,
            [Opt(Name = "site", Description = "Only this site id (see media.sites).")] string site,
            [Opt(Name = "max", Description = "Most releases to show (default 50; 0 = no limit).")] string max,
            [Opt(Name = "sort", Description = "listed (default), title, year, rating, category (then rating) or publisher.")] string sort,
            ICommandContext ctx)
        {
            MediaReleaseSort order = MediaReleaseSort.AsListed;
            if (!string.IsNullOrWhiteSpace(sort) && !TryParseSort(sort, out order))
            {
                ctx.Output.WriteError("--sort takes listed, title, year, rating, category or publisher. Got '" + sort + "'.");
                return;
            }
            MediaCatalogueService? service = GetService(ctx);
            if (service == null)
            {
                return;
            }
            MediaCatalogueSource? only = null;
            if (!string.IsNullOrWhiteSpace(site) && !TryFindSource(service, site, ctx, out only))
            {
                return;
            }
            int bound = DefaultMaxResults;
            if (!string.IsNullOrWhiteSpace(max) && !int.TryParse(max, NumberStyles.Integer, CultureInfo.InvariantCulture, out bound))
            {
                ctx.Output.WriteError("--max must be an integer. Got '" + max + "'.");
                return;
            }

            try
            {
                _lastItems = service.Search(new MediaCatalogueQuery(text ?? string.Empty, bound), only,
                    (stage, done, total) => { if (total > 0 && done == total) ctx.Output.WriteLine(stage); });
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Search failed: " + ex.Message);
                return;
            }
            _lastItems = MediaReleaseOrder.Sort(_lastItems, order);
            PrintItems(ctx, _lastItems, service);
        }

        /// <summary>Says which ratings the attached machine's releases are given, and from which file.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("media.ratings", Description = "Show the ratings file the attached machine's releases are rated from, and how many titles it has.")]
        public void Ratings(ICommandContext ctx)
        {
            MediaCatalogueService? service = GetService(ctx);
            if (service == null)
            {
                return;
            }
            string machineId = MediaCatalogueRegistry.MachineIdOf(service.MachineType);
            MediaPlatform? platform = service.Metadata.PlatformOf(machineId);
            string? name = platform?.RatingsName(LaunchBoxRatingsImporter.DatabaseId);
            TableModel table = new TableModel("Field", "Value");
            table.AddRow("Machine", machineId);
            table.AddRow("CPU", service.MachineCpu.Length > 0 ? service.MachineCpu : "(not in the metadata)");
            table.AddRow("Platform", platform != null ? platform.Name : "(not in the metadata)");
            table.AddRow("LaunchBox name", name ?? "(none)");
            if (name != null && _registry.CacheDirectory != null)
            {
                string path = MediaRatingIndex.PathFor(_registry.CacheDirectory, LaunchBoxRatingsImporter.DatabaseId, name);
                table.AddRow("File", path);
                MediaRatingIndex? index = service.Ratings;
                table.AddRow("Titles", index != null ? index.Entries.Count.ToString(CultureInfo.InvariantCulture) : "(no file yet; run media.ratings.import)");
                if (index != null)
                {
                    table.AddRow("Built", index.BuiltUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC");
                }
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Reads a LaunchBox Metadata.zip into a ratings file per platform the metadata names.</summary>
        /// <param name="zip">The downloaded Metadata.zip.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("media.ratings.import", Description = "Read a downloaded LaunchBox Metadata.zip into the ratings files of every platform the media metadata names.")]
        public void RatingsImport(
            [Arg(Name = "zip", Description = "Path of the LaunchBox Metadata.zip.")] string zip,
            ICommandContext ctx)
        {
            if (_registry.CacheDirectory == null)
            {
                ctx.Output.WriteError("This catalogue has no cache folder to write ratings into.");
                return;
            }
            if (string.IsNullOrWhiteSpace(zip) || !File.Exists(zip))
            {
                ctx.Output.WriteError("No such file: '" + zip + "'.");
                return;
            }
            MediaMetadata metadata = LoadMetadata(ctx);
            MediaRatingsImport result;
            try
            {
                result = LaunchBoxRatingsImporter.ImportForMetadata(zip, metadata, _registry.CacheDirectory);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Import failed: " + ex.Message);
                return;
            }
            TableModel table = new TableModel("LaunchBox platform", "Titles", "Rated", "File", "Size");
            for (int i = 0; i < result.Platforms.Count; i++)
            {
                MediaRatingsImport.Platform p = result.Platforms[i];
                table.AddRow(p.Name, p.Titles.ToString(CultureInfo.InvariantCulture), p.Rated.ToString(CultureInfo.InvariantCulture),
                    p.Path, (p.Bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KiB");
            }
            ctx.Output.WriteTable(table);
            for (int i = 0; i < result.Missing.Count; i++)
            {
                ctx.Output.WriteError("LaunchBox has no platform named '" + result.Missing[i] + "'; check its name in the media metadata.");
            }
            ctx.Output.WriteLine("Done in " + (result.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s.");
            _service = null;
        }

        /// <summary>Fetches the LaunchBox ratings database the media metadata names, imports it and deletes the download.</summary>
        /// <param name="force">true: fetch now even when the copy is new enough or fetching by itself is switched off.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("media.ratings.download", Description = "Download the LaunchBox ratings database (about 109 MB) the media metadata names, import it for every platform and delete the download. Needs an attached machine.")]
        public void RatingsDownload(
            [Opt(Name = "force", Description = "true: download now even when the copy is new enough or fetching by itself is switched off.")] string force,
            ICommandContext ctx)
        {
            MediaCatalogueService? service = GetService(ctx);
            if (service == null)
            {
                return;
            }
            bool now = string.Equals(force, "true", StringComparison.OrdinalIgnoreCase);
            // Print what the fetch writes to the activity log while it runs, so the command shows
            // the same lines the picker's Activity tab does. The log is a ring, so counting lines
            // before and after would lose them once it is full; listening does not.
            MediaCatalogueActivityLog.ActivityAdded print = entry =>
            {
                if (entry.Level == MediaCatalogueActivityLevel.Error)
                {
                    ctx.Output.WriteError(entry.Message + (entry.Detail.Length > 0 ? ": " + entry.Detail : string.Empty));
                }
                else
                {
                    ctx.Output.WriteLine(entry.Message);
                }
            };
            MediaRatingsFetchResult result;
            service.Activity.OnActivityAdded += print;
            try
            {
                result = service.EnsureRatings(now, null);
            }
            finally
            {
                service.Activity.OnActivityAdded -= print;
            }
            switch (result)
            {
                case MediaRatingsFetchResult.Imported:
                    _service = null;
                    ctx.Output.WriteLine("Ratings downloaded and imported.");
                    break;
                case MediaRatingsFetchResult.NotDue:
                    MediaRatingsFetchState state = MediaRatingsFetchState.Load(_registry.CacheDirectory ?? string.Empty, LaunchBoxRatingsImporter.DatabaseId);
                    ctx.Output.WriteLine("Not due: last fetched " + (state.LastSuccessUtc.HasValue ? state.LastSuccessUtc.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC" : "never")
                        + (state.LastError.Length > 0 ? ", last try failed: " + state.LastError : string.Empty) + ". Use --force true to fetch now.");
                    break;
                case MediaRatingsFetchResult.Off:
                    ctx.Output.WriteError("No ratings download: the media metadata gives no LaunchBox download link or switches fetching off (use --force true), or the catalogue has no cache folder.");
                    break;
                case MediaRatingsFetchResult.Busy:
                    ctx.Output.WriteError("Another download of the ratings database is running.");
                    break;
                default:
                    ctx.Output.WriteError("The ratings download failed; releases are listed without new ratings.");
                    break;
            }
        }

        /// <summary>Builds every machine's site indexes and writes the catalogue pack that ships beside the program.</summary>
        /// <param name="output">Where to write the pack.</param>
        /// <param name="noIndex">Pack the cache as it is, without building the indexes first.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("media.pack", Description = "Build the site indexes of every machine and write the catalogue pack (media-catalogue-pack.zip) that ships beside the program.")]
        public void Pack(
            [Opt(Name = "out", Description = "Where to write the pack (default: media-catalogue-pack.zip in the current folder).")] string output,
            [Opt(Name = "noindex", Description = "true: pack the cache as it is, without building the indexes first.")] string noIndex,
            ICommandContext ctx)
        {
            if (_registry.CacheDirectory == null)
            {
                ctx.Output.WriteError("This catalogue has no cache folder to pack.");
                return;
            }
            string packPath = string.IsNullOrWhiteSpace(output) ? Path.GetFullPath(MediaCataloguePack.PackFileName) : Path.GetFullPath(output);
            bool build = !string.Equals(noIndex, "true", StringComparison.OrdinalIgnoreCase);
            int failed = 0;
            if (build)
            {
                if (_catalogue == null)
                {
                    ctx.Output.WriteError("No machine catalogue in this host; use --noindex true to pack the cache as it is.");
                    return;
                }
                IReadOnlyList<MachineCatalogueEntry> entries = _catalogue.Entries;
                List<Type> types = new List<Type>(entries.Count);
                for (int i = 0; i < entries.Count; i++)
                {
                    Type? type = MachineTypes.Find(entries[i]);
                    if (type == null)
                    {
                        ctx.Output.WriteError("Machine '" + entries[i].Id + "': its type " + entries[i].MachineTypeFullName + " is not loaded; skipped.");
                        failed++;
                        continue;
                    }
                    types.Add(type);
                }
                List<MediaCataloguePackMachine> reports = MediaCataloguePack.BuildIndexes(_registry, types);
                TableModel table = new TableModel("Machine", "Sites", "Indexed", "Failed", "Time");
                for (int i = 0; i < reports.Count; i++)
                {
                    MediaCataloguePackMachine r = reports[i];
                    failed += r.Failures.Count;
                    table.AddRow(r.MachineId, r.Sites.ToString(CultureInfo.InvariantCulture), r.IndexedSites.ToString(CultureInfo.InvariantCulture),
                        r.Failures.Count.ToString(CultureInfo.InvariantCulture), r.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s");
                    for (int f = 0; f < r.Failures.Count; f++)
                    {
                        ctx.Output.WriteError(r.MachineId + ": " + r.Failures[f].ToDisplayString());
                    }
                }
                ctx.Output.WriteTable(table);
            }
            try
            {
                int files = MediaCataloguePack.Build(_registry.CacheDirectory, packPath, out long bytes);
                ctx.Output.WriteLine("Pack: " + packPath + ", " + files.ToString(CultureInfo.InvariantCulture) + " file(s), "
                    + (bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KiB.");
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Writing the pack failed: " + ex.Message);
                return;
            }
            if (failed > 0)
            {
                ctx.Output.WriteError(failed.ToString(CultureInfo.InvariantCulture) + " site build(s) failed; the pack lacks their indexes (see the lines above).");
            }
        }

        /// <summary>Lists one folder of a browsable archive.</summary>
        /// <param name="path">The folder, or empty for the root.</param>
        /// <param name="site">The site id when the machine declares more than one.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("media.browse", Description = "List a folder of a browsable archive. Folders are numbered for media.files; files for media.get.")]
        public void Browse(
            [Arg(Name = "path", Description = "Folder path inside the site, or omit for the machine's root.", Required = false)] string path,
            [Opt(Name = "site", Description = "Site id when the machine declares more than one (see media.sites).")] string site,
            ICommandContext ctx)
        {
            MediaCatalogueService? service = GetService(ctx);
            if (service == null)
            {
                return;
            }
            MediaCatalogueSource? source;
            if (!string.IsNullOrWhiteSpace(site))
            {
                if (!TryFindSource(service, site, ctx, out source))
                {
                    return;
                }
            }
            else
            {
                source = FirstBrowsable(service);
                if (source == null)
                {
                    ctx.Output.WriteError("None of the machine's sites can be browsed as folders.");
                    return;
                }
            }

            MediaCatalogueFolder folder;
            try
            {
                folder = service.Browse(source!, path ?? string.Empty);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Browse failed: " + ex.Message);
                return;
            }

            _lastItems = folder.Folders;
            _lastFiles = folder.Files;
            _lastCandidates = Array.Empty<string>();
            ctx.Output.WriteLine(folder.Path);
            PrintItems(ctx, folder.Folders, null);
            PrintFiles(ctx, folder.Files);
        }

        /// <summary>Lists the files of a release from the last search or browse.</summary>
        /// <param name="number">The release number.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("media.files", Description = "List the files of release <n> from the last media.search / media.browse. Numbers them for media.get and media.mount.")]
        public void Files(
            [Arg(Name = "n", Description = "Release number from the last list.")] string number,
            ICommandContext ctx)
        {
            MediaCatalogueService? service = GetService(ctx);
            if (service == null || !TryPick(number, _lastItems.Length, "release", ctx, out int index))
            {
                return;
            }

            MediaCatalogueRelease release;
            try
            {
                release = service.ResolveFiles(_lastItems[index]);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Could not list files: " + ex.Message);
                return;
            }

            _lastFiles = release.Files;
            _lastCandidates = Array.Empty<string>();
            ctx.Output.WriteLine(release.Item.ToDisplayString());
            PrintFiles(ctx, release.Files);
            if (release.Pictures.Length > 0)
            {
                ctx.Output.WriteLine(release.Pictures.Length.ToString(CultureInfo.InvariantCulture) + " picture(s): "
                    + JoinNames(release.Pictures));
            }
        }

        /// <summary>Downloads a file from the last file list.</summary>
        /// <param name="number">The file number.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("media.get", Description = "Download file <n> from the last media.files / media.browse into the machine's Downloads folder. Numbers the mountable files for media.mount.")]
        public void Get(
            [Arg(Name = "n", Description = "File number from the last list.")] string number,
            ICommandContext ctx)
        {
            MediaCatalogueService? service = GetService(ctx);
            if (service == null || !TryPick(number, _lastFiles.Length, "file", ctx, out int index))
            {
                return;
            }
            DownloadAndListCandidates(service, _lastFiles[index], ctx);
        }

        /// <summary>Mounts a file from the last file list, downloading it first when needed.</summary>
        /// <param name="number">The file number.</param>
        /// <param name="target">Where to put it; defaults to the first place that takes the extension.</param>
        /// <param name="readOnly">Mount read-only.</param>
        /// <param name="member">For a zip: which unpacked member to mount (default 1).</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("media.mount", Description = "Download (if needed) and mount file <n> from the last media.files / media.browse.")]
        public void Mount(
            [Arg(Name = "n", Description = "File number from the last list.")] string number,
            [Opt(Name = "target", Description = "slot:unit, 'cartridge' or 'program'. Default: the first target that takes the file.")] string target,
            [Opt(Name = "readonly", Description = "Mount read-only (default false). A writable disk is copied to the machine's Media folder first.")] string readOnly,
            [Opt(Name = "member", Description = "For a zip: the number of the unpacked member to mount (default 1).")] string member,
            ICommandContext ctx)
        {
            MediaCatalogueService? service = GetService(ctx);
            if (service == null || !TryPick(number, _lastFiles.Length, "file", ctx, out int index))
            {
                return;
            }
            object machine = _session.Current!;

            string[] candidates = DownloadAndListCandidates(service, _lastFiles[index], ctx);
            if (candidates.Length == 0)
            {
                return;
            }
            int memberIndex = 0;
            if (!string.IsNullOrWhiteSpace(member) && !TryPick(member, candidates.Length, "member", ctx, out memberIndex))
            {
                return;
            }
            string localPath = candidates[memberIndex];

            MediaMountTarget[] targets = service.TargetsFor(machine, localPath);
            if (targets.Length == 0)
            {
                ctx.Output.WriteError("The machine has no slot that takes ." + MediaCatalogueFile.ExtensionOf(localPath) + " files.");
                return;
            }
            MediaMountTarget chosen = targets[0];
            if (!string.IsNullOrWhiteSpace(target))
            {
                bool found = false;
                for (int i = 0; i < targets.Length; i++)
                {
                    if (string.Equals(targets[i].ToDisplayString(), target.Trim(), StringComparison.OrdinalIgnoreCase)
                        || string.Equals(targets[i].SlotId, target.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = targets[i];
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    ctx.Output.WriteError("No target '" + target + "' takes this file. Targets: " + JoinTargets(targets));
                    return;
                }
            }

            bool ro = !string.IsNullOrWhiteSpace(readOnly)
                && (readOnly.Equals("true", StringComparison.OrdinalIgnoreCase) || readOnly == "1" || readOnly.Equals("yes", StringComparison.OrdinalIgnoreCase));
            try
            {
                // Only the change to the machine runs on its thread. The command itself does not: the
                // machine would stand still while the file is downloaded.
                bool ok = service.Mount(machine, localPath, chosen, ro, action => ctx.InvokeOnMachineThread(() => action()), out string mountedPath);
                if (ok)
                {
                    ctx.Output.WriteLine("Mounted " + Path.GetFileName(mountedPath) + " at " + chosen.ToDisplayString() + (ro ? " (read-only)." : "."));
                    if (!string.Equals(mountedPath, localPath, StringComparison.Ordinal))
                    {
                        ctx.Output.WriteLine("Writable copy: " + mountedPath);
                    }
                    if (chosen.Kind == MediaMountKind.StorageSlot) RecordMount(machine, chosen, mountedPath, ro, ctx);
                    else if (chosen.Kind == MediaMountKind.Cartridge) _savedSettings?.RecordCartridge(machine, _session.CurrentEntry, mountedPath);
                }
                else
                {
                    ctx.Output.WriteError("The machine refused the file at " + chosen.ToDisplayString() + ".");
                }
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Mount failed: " + ex.Message);
            }
        }

        private void RecordMount(object machine, MediaMountTarget target, string path, bool readOnly, ICommandContext ctx)
        {
            if (machine is not IStorageMountable mountable) return;
            string? note = null;
            MountedMediaInfo? mounted = null;
            ctx.InvokeOnMachineThread(() =>
            {
                note = mountable.MountNote(target.SlotId, target.Unit);
                mounted = mountable.GetMountInfo(target.SlotId, target.Unit);
            });
            if (note != null) ctx.Output.WriteLine("Note: " + note);
            _savedSettings?.KeepDisk(machine, _session.CurrentEntry, target.SlotId, target.Unit, path, readOnly, mounted?.DeviceType, mounted?.DriveModel);
        }

        /// <summary>Drops the cached indexes so the next search walks the sites again.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("media.refresh", Description = "Forget the cached site indexes; the next media.search walks the archives again.")]
        public void Refresh(ICommandContext ctx)
        {
            MediaCatalogueService? service = GetService(ctx);
            if (service == null)
            {
                return;
            }
            service.RefreshIndexes();
            ctx.Output.WriteLine("Indexes dropped for " + service.Sources.Count.ToString(CultureInfo.InvariantCulture) + " site(s).");
        }

        private string[] DownloadAndListCandidates(MediaCatalogueService service, MediaCatalogueFile file, ICommandContext ctx)
        {
            string local;
            try
            {
                bool had = service.IsDownloaded(file);
                local = service.Download(file, null);
                ctx.Output.WriteLine((had ? "Already here: " : "Downloaded: ") + local);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Download failed: " + ex.Message);
                return Array.Empty<string>();
            }

            string[] candidates;
            try
            {
                candidates = service.MountableCandidates(_session.Current!, local);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Could not read the download: " + ex.Message);
                return Array.Empty<string>();
            }
            _lastCandidates = candidates;
            if (candidates.Length == 0)
            {
                ctx.Output.WriteError("Nothing in it that this machine can mount (." + file.Extension + ").");
                return candidates;
            }

            TableModel table = new TableModel("#", "Mountable file", "Targets");
            for (int i = 0; i < candidates.Length; i++)
            {
                table.AddRow((i + 1).ToString(CultureInfo.InvariantCulture), Path.GetFileName(candidates[i]),
                    JoinTargets(service.TargetsFor(_session.Current!, candidates[i])));
            }
            ctx.Output.WriteTable(table);
            return candidates;
        }

        private MediaCatalogueService? GetService(ICommandContext ctx)
        {
            object? machine = _session.Current;
            if (!_session.IsAttached || machine == null)
            {
                ctx.Output.WriteError("No machine attached.");
                return null;
            }
            Type type = machine.GetType();
            if (_service == null || _serviceMachineType != type)
            {
                _service = new MediaCatalogueService(_registry, type);
                _serviceMachineType = type;
                _lastItems = Array.Empty<MediaCatalogueItem>();
                _lastFiles = Array.Empty<MediaCatalogueFile>();
                _lastCandidates = Array.Empty<string>();
            }
            if (_service.Sources.Count == 0)
            {
                ctx.Output.WriteError("This machine declares no online media sources: none in the shipped online-sources.json, none in Media/online-sources.json."
                    + (_service.UnknownSiteIds.Count > 0 ? " It names '" + string.Join("', '", _service.UnknownSiteIds) + "' but no provider exists for that." : string.Empty));
                return null;
            }
            return _service;
        }

        private static bool TryFindSource(MediaCatalogueService service, string siteId, ICommandContext ctx, out MediaCatalogueSource? source)
        {
            for (int i = 0; i < service.Sources.Count; i++)
            {
                if (string.Equals(service.Sources[i].Provider.SiteId, siteId.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    source = service.Sources[i];
                    return true;
                }
            }
            ctx.Output.WriteError("The machine declares no site '" + siteId + "'. Run media.sites.");
            source = null;
            return false;
        }

        private static MediaCatalogueSource? FirstBrowsable(MediaCatalogueService service)
        {
            for (int i = 0; i < service.Sources.Count; i++)
            {
                if ((service.Sources[i].Provider.Capabilities & MediaCatalogueCapabilities.Browse) != 0)
                {
                    return service.Sources[i];
                }
            }
            return null;
        }

        private static bool TryPick(string number, int count, string what, ICommandContext ctx, out int index)
        {
            index = -1;
            if (count == 0)
            {
                ctx.Output.WriteError("There is no " + what + " list yet. Run media.search, media.browse or media.files first.");
                return false;
            }
            if (!int.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 1 || n > count)
            {
                ctx.Output.WriteError("Pick a " + what + " number from 1 to " + count.ToString(CultureInfo.InvariantCulture) + ".");
                return false;
            }
            index = n - 1;
            return true;
        }

        private static void PrintItems(ICommandContext ctx, MediaCatalogueItem[] items, MediaCatalogueService? service)
        {
            if (items.Length == 0)
            {
                ctx.Output.WriteLine("No releases.");
                return;
            }
            TableModel table = new TableModel("#", "Title", "Year", "Publisher", "Flags", "Site", "Kind", "Rating", "CPU");
            for (int i = 0; i < items.Length; i++)
            {
                MediaCatalogueItem it = items[i];
                table.AddRow((i + 1).ToString(CultureInfo.InvariantCulture), it.Title,
                    it.Year > 0 ? it.Year.ToString(CultureInfo.InvariantCulture) : string.Empty,
                    it.Publisher, it.Flags, it.SiteId,
                    it.SingleFile != null ? "." + it.SingleFile.Extension : "folder",
                    RatingText(it.Details.Rating), CpuText(it, service));
            }
            ctx.Output.WriteTable(table);
        }

        private static string RatingText(MediaRating? rating)
        {
            // Stars out of 5 and the number of votes: "4.3 (31)".
            return rating == null ? string.Empty
                : rating.Stars.ToString("0.0", CultureInfo.InvariantCulture) + " (" + rating.Votes.ToString(CultureInfo.InvariantCulture) + ")";
        }

        private static string CpuText(MediaCatalogueItem item, MediaCatalogueService? service)
        {
            string cpu = item.Details.Cpu;
            if (cpu.Length == 0 || service == null)
            {
                return cpu;
            }
            switch (service.CpuFit(item))
            {
                case MediaCpuFit.NeedsLaterCpu: return cpu + " (needs a later CPU)";
                case MediaCpuFit.OtherFamily: return cpu + " (other CPU family)";
                default: return cpu;
            }
        }

        private static bool TryParseSort(string text, out MediaReleaseSort sort)
        {
            switch (text.Trim().ToLowerInvariant())
            {
                case "listed": sort = MediaReleaseSort.AsListed; return true;
                case "title": sort = MediaReleaseSort.Title; return true;
                case "year": sort = MediaReleaseSort.Year; return true;
                case "rating": sort = MediaReleaseSort.Rating; return true;
                case "category": sort = MediaReleaseSort.CategoryThenRating; return true;
                case "publisher": sort = MediaReleaseSort.Publisher; return true;
                default: sort = MediaReleaseSort.AsListed; return false;
            }
        }

        private MediaMetadata LoadMetadata(ICommandContext ctx)
        {
            try
            {
                return MediaMetadata.LoadDefault();
            }
            catch (InvalidDataException ex)
            {
                ctx.Output.WriteError(ex.Message + " The shipped metadata is used.");
                return MediaMetadata.LoadShipped();
            }
        }

        private static void PrintFiles(ICommandContext ctx, MediaCatalogueFile[] files)
        {
            if (files.Length == 0)
            {
                return;
            }
            TableModel table = new TableModel("#", "File", "Size");
            for (int i = 0; i < files.Length; i++)
            {
                MediaCatalogueFile f = files[i];
                table.AddRow((i + 1).ToString(CultureInfo.InvariantCulture), f.FileName,
                    f.SizeBytes >= 0 ? f.SizeBytes.ToString(CultureInfo.InvariantCulture) : "?");
            }
            ctx.Output.WriteTable(table);
        }

        private static string JoinTargets(MediaMountTarget[] targets)
        {
            if (targets.Length == 0)
            {
                return "(none)";
            }
            string s = targets[0].ToDisplayString();
            for (int i = 1; i < targets.Length; i++)
            {
                s += ", " + targets[i].ToDisplayString();
            }
            return s;
        }

        private static string JoinNames(MediaCatalogueFile[] files)
        {
            string s = files[0].FileName;
            for (int i = 1; i < files.Length; i++)
            {
                s += ", " + files[i].FileName;
            }
            return s;
        }
    }
}
