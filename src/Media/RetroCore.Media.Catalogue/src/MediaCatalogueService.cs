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

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Common;
using RetroCore.Machines.Base;
using RetroCore.Media.Catalogue.Ratings;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The one object a host talks to for a machine: search every site the machine declared,
    /// list a release's files, download into the machine's folder, unpack zips, and mount.
    /// </summary>
    /// <remarks>
    /// <para><b>Where downloads go</b></para>
    /// <para>
    /// The machine home, then <c>Downloads</c>, then the site id, then the path the file has on
    /// the site. The machine home comes from <see cref="RetroCorePaths.GetMachineHome(Type)"/>. The
    /// site-relative path keeps the archive's own folder structure so two releases with the same
    /// file name never collide. A zip is unpacked beside itself into a folder of its own name.
    /// </para>
    /// <para><b>Writable disks</b></para>
    /// <para>
    /// A disk image mounted writable is first copied into the machine's
    /// declared <see cref="MachineMediaType.Disks"/> (or hard-disk) folder and that copy is
    /// mounted, so the downloaded original stays as it came from the archive. Read-only mounts and
    /// tapes and cartridges use the download in place.
    /// </para>
    /// <para><b>Threads</b></para>
    /// <para>
    /// Everything here blocks. Mounting touches live hardware, so the caller passes
    /// an <c>invoke</c> delegate that runs the mount on the emulation thread (the engine's
    /// serializer); a null delegate runs it inline, which is right for tests and for a stopped machine.
    /// </para>
    /// </remarks>
    public sealed class MediaCatalogueService
    {
        private const string DownloadsFolderName = "Downloads";

        private const string RecentFileName = "RecentMedia.json";

        /// <summary>
        /// How many recently mounted files the recent list keeps.
        /// </summary>
        private const int MaxRecent = 20;

        /// <summary>
        /// The most local files one listing returns, so a huge media folder cannot stall the picker.
        /// </summary>
        private const int MaxLocalFiles = 2000;

        /// <summary>
        /// How old a site index may get before the picker checks the site for changes on its own.
        /// </summary>
        public const int IndexCheckIntervalDays = 7;

        private readonly MediaCatalogueRegistry _registry;

        private readonly Type _machineType;

        private readonly string _machineHome;

        private MediaCatalogueSource[] _sources;

        private readonly List<string> _unknownSiteIds = new List<string>();

        private MediaMetadata? _metadata;

        private MediaRatingIndex? _ratings;

        private bool _ratingsLooked;

        /// <summary>
        /// Counts how often <see cref="_ratings"/> was replaced or dropped, so a thread that was
        /// reading the file meanwhile knows its answer is old.
        /// </summary>
        private int _ratingsVersion;

        /// <summary>
        /// Held while the three ratings fields are read or written, never while the file is read:
        /// a search, the background typing, the ratings import and the screen each have a thread.
        /// </summary>
        private readonly object _ratingsLock = new object();

        /// <summary>
        /// Held while a ratings database is fetched, for the whole process: two pickers opened at
        /// once must not both pull the same 109 MB file into the same side file.
        /// </summary>
        private static readonly object s_ratingsFetchLock = new object();

        /// <summary>
        /// How many bytes of a ratings download pass between two progress lines in the activity log.
        /// </summary>
        private const long RatingsProgressStepBytes = 10L * 1024 * 1024;

        /// <summary>
        /// Runs an action on the thread that owns the machine.
        /// </summary>
        /// <param name="action">
        /// The action.
        /// </param>
        public delegate void MachineInvoke(Action action);

        /// <summary>
        /// Creates the service for a machine type, with downloads under the machine's standard home folder.
        /// </summary>
        /// <param name="registry">
        /// The site providers.
        /// </param>
        /// <param name="machineType">
        /// The concrete machine type whose attributes name the sites.
        /// </param>
        public MediaCatalogueService(MediaCatalogueRegistry registry, Type machineType)
            : this(registry, machineType, RetroCorePaths.GetMachineHome(machineType))
        {
        }

        /// <summary>
        /// Creates the service for a machine type with an explicit home folder (tests point this at a temp folder).
        /// </summary>
        /// <param name="registry">
        /// The site providers.
        /// </param>
        /// <param name="machineType">
        /// The concrete machine type whose attributes name the sites.
        /// </param>
        /// <param name="machineHome">
        /// The folder that gets the <c>Downloads</c> subfolder.
        /// </param>
        public MediaCatalogueService(MediaCatalogueRegistry registry, Type machineType, string machineHome)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _machineType = machineType ?? throw new ArgumentNullException(nameof(machineType));
            _machineHome = machineHome ?? throw new ArgumentNullException(nameof(machineHome));
            _sources = registry.GetSourcesFor(machineType, _unknownSiteIds);
        }

        /// <summary>
        /// The sites the machine declared that have a provider, in declaration order.
        /// </summary>
        public IReadOnlyList<MediaCatalogueSource> Sources => _sources;

        /// <summary>
        /// Site ids the machine declared that no provider is registered for. Shown to the user so a
        /// typo in an attribute is not a silent nothing.
        /// </summary>
        public IReadOnlyList<string> UnknownSiteIds => _unknownSiteIds;

        /// <summary>
        /// The folder downloads for this machine land in.
        /// </summary>
        public string DownloadsRoot => Path.Combine(_machineHome, DownloadsFolderName);

        /// <summary>
        /// The machine class the service serves; its <c>[Machine]</c> id picks its sites in the shipped
        /// <c>online-sources.json</c>, and what it declares names the media folders
        /// (<see cref="RetroCorePaths.GetDeclaredMediaPath(Type, MachineMediaType, string)"/>).
        /// </summary>
        public Type MachineType => _machineType;

        /// <summary>
        /// The registry of site providers and the user's sources file this service reads, so a
        /// host can offer the list of sites and let the user add or switch off links.
        /// </summary>
        public MediaCatalogueRegistry Registry => _registry;

        /// <summary>
        /// The shared media metadata the releases are filled in from: the shipped file with the
        /// user's <c>Media/media-metadata.json</c> laid over it, read on first use.
        /// </summary>
        /// <remarks>
        /// A user file that is not valid JSON is an error line in <see cref="Activity"/> saying which
        /// file and why, and the shipped metadata is used until it is fixed: the picker still works,
        /// and the Activity tab says the user's changes are not in effect. A test or host sets its own.
        /// </remarks>
        public MediaMetadata Metadata
        {
            get
            {
                if (_metadata == null)
                {
                    try
                    {
                        _metadata = MediaMetadata.LoadDefault();
                    }
                    catch (InvalidDataException ex)
                    {
                        Activity.AddError(string.Empty, string.Empty, "The media metadata file was not used; the shipped metadata is in effect", ex);
                        _metadata = MediaMetadata.LoadShipped();
                    }
                }
                return _metadata;
            }
            set => _metadata = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>
        /// The machine's CPU as the metadata names it (<c>68000</c> for the Mac Classic), or empty
        /// when the metadata does not list the machine.
        /// </summary>
        public string MachineCpu => Metadata.CpuOf(MediaCatalogueRegistry.MachineIdOf(_machineType));

        /// <summary>
        /// The ratings of this machine's platform, read on first use from the registry's cache
        /// folder; null when the metadata names no ratings platform for the machine, the registry
        /// has no cache folder, or no ratings file has been built yet.
        /// </summary>
        /// <remarks>
        /// The platform's name in the ratings database comes from <see cref="Metadata"/>
        /// (<c>ratings.launchbox</c>); the file is the one <see cref="LaunchBoxRatingsImporter"/>
        /// writes. A file that cannot be read is an error line in <see cref="Activity"/>, and the
        /// releases are listed without ratings.
        /// </remarks>
        public MediaRatingIndex? Ratings
        {
            get
            {
                while (true)
                {
                    int version;
                    lock (_ratingsLock)
                    {
                        if (_ratingsLooked)
                        {
                            return _ratings;
                        }
                        version = _ratingsVersion;
                    }

                    // Two threads may both read the file; neither is told "none" while the other reads.
                    MediaRatingIndex? loaded = LoadRatings();
                    lock (_ratingsLock)
                    {
                        if (version == _ratingsVersion && !_ratingsLooked)
                        {
                            _ratings = loaded;
                            _ratingsLooked = true;
                        }
                    }
                }
            }
            set
            {
                lock (_ratingsLock)
                {
                    _ratingsVersion++;
                    _ratingsLooked = true;
                    _ratings = value;
                }
            }
        }

        /// <summary>
        /// Where this service writes what it does and what failed: the registry's log.
        /// </summary>
        public MediaCatalogueActivityLog Activity => _registry.Activity;

        /// <summary>
        /// The registry's cache folder, where the site indexes, the ratings files and the ratings
        /// fetch state live; null for a registry built by hand.
        /// </summary>
        public string? CacheDirectory => _registry.CacheDirectory;

        /// <summary>
        /// The file that holds the machine's recently mounted media.
        /// </summary>
        public string RecentFilePath => Path.Combine(_machineHome, RecentFileName);

        /// <summary>
        /// Searches every source (or one) and merges the hits in source order.
        /// </summary>
        /// <param name="query">
        /// The words and the bound.
        /// </param>
        /// <param name="onlySource">
        /// Limit to this source, or null for all.
        /// </param>
        /// <param name="progress">
        /// Where to report progress, or null.
        /// </param>
        /// <returns>
        /// The releases found.
        /// </returns>
        public MediaCatalogueItem[] Search(MediaCatalogueQuery query, MediaCatalogueSource? onlySource, MediaCatalogueProgress? progress)
        {
            return Search(query, onlySource, progress, null);
        }

        /// <summary>
        /// Searches every source (or one) and merges the hits in source order. A site that fails
        /// is written to <see cref="Activity"/> and to <paramref name="failures"/>, and the other
        /// sites are still searched: one site down never empties the whole list.
        /// </summary>
        /// <param name="query">
        /// The words and the bound.
        /// </param>
        /// <param name="onlySource">
        /// Limit to this source, or null for all.
        /// </param>
        /// <param name="progress">
        /// Where to report progress, or null.
        /// </param>
        /// <param name="failures">
        /// Receives the error line of each site that failed, or null.
        /// </param>
        /// <returns>
        /// The releases found on the sites that answered.
        /// </returns>
        public MediaCatalogueItem[] Search(MediaCatalogueQuery query, MediaCatalogueSource? onlySource, MediaCatalogueProgress? progress, List<MediaCatalogueActivity>? failures)
        {
            List<MediaCatalogueItem> merged = new List<MediaCatalogueItem>();
            for (int i = 0; i < _sources.Length; i++)
            {
                MediaCatalogueSource source = _sources[i];
                if (onlySource != null && !ReferenceEquals(source, onlySource))
                {
                    continue;
                }
                if ((source.Provider.Capabilities & MediaCatalogueCapabilities.Search) == 0)
                {
                    continue;
                }
                long started = Environment.TickCount64;
                MediaCatalogueItem[] hits;
                try
                {
                    hits = source.Provider.Search(source.Root, query, Logged(source, progress));
                }
                catch (Exception ex)
                {
                    // Recorded and shown (Activity tab, status line), then the next site is asked.
                    MediaCatalogueActivity line = Activity.AddError(source.SiteId, source.Root, "Search for \"" + query.Text + "\" failed", ex);
                    failures?.Add(line);
                    continue;
                }
                Activity.Add(MediaCatalogueActivityLevel.Info, source.SiteId, source.Root,
                    "Search for \"" + query.Text + "\": " + hits.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " release(s) in " + Elapsed(started));
                for (int j = 0; j < hits.Length; j++)
                {
                    merged.Add(hits[j]);
                }
            }
            return Enrich(merged.ToArray());
        }

        /// <summary>
        /// Fills in each release's machine model and CPU from the emulator name its site gave (through
        /// <see cref="Metadata"/>), and its rating and genres from <see cref="Ratings"/>.
        /// </summary>
        /// <param name="items">
        /// The releases as the sites listed them.
        /// </param>
        /// <returns>
        /// The releases with their details; the same array when none changed, so a long list of
        /// releases with no emulator name costs one pass and no copies.
        /// </returns>
        public MediaCatalogueItem[] Enrich(MediaCatalogueItem[] items)
        {
            return Enrich(items, null);
        }

        /// <summary>
        /// Whether a release's CPU runs on this machine's, as far as the metadata can say.
        /// </summary>
        /// <param name="item">
        /// A release, after <see cref="Enrich(MediaCatalogueItem[])"/>.
        /// </param>
        /// <returns>
        /// The answer; <see cref="MediaCpuFit.Unknown"/> when the release or the machine has no CPU listed.
        /// </returns>
        public MediaCpuFit CpuFit(MediaCatalogueItem item)
        {
            if (item == null)
            {
                throw new ArgumentNullException(nameof(item));
            }
            return Metadata.Fit(item.Details.Cpu, MachineCpu);
        }

        /// <summary>
        /// Lists one folder of a browsable source.
        /// </summary>
        /// <param name="source">
        /// The source to browse.
        /// </param>
        /// <param name="path">
        /// The folder, or empty for the root.
        /// </param>
        /// <returns>
        /// The folder.
        /// </returns>
        public MediaCatalogueFolder Browse(MediaCatalogueSource source, string path)
        {
            return source.Provider.Browse(source.Root, path);
        }

        /// <summary>
        /// Builds the index of every indexed site the machine declares, so the first search is
        /// answered from disk. A site whose index is already on disk costs nothing.
        /// </summary>
        /// <remarks>
        /// A host calls this on a worker thread when the picker opens, which is the decision of
        /// 2026-10-31: the index is downloaded and cached without the user asking, and the first
        /// search does not pay for it.
        /// </remarks>
        /// <param name="progress">Where to report progress, or null.</param>
        public void BuildIndexes(MediaCatalogueProgress? progress)
        {
            BuildIndexes(progress, null);
        }

        /// <summary>
        /// Builds the index of every indexed site the machine declares, handing over the releases
        /// known so far after every listing, so a host shows the list growing while the download
        /// runs (Ronny, 2026-10-31: "update the list with what we have and continue to add more").
        /// </summary>
        /// <param name="progress">Where to report progress, or null.</param>
        /// <param name="partial">Receives every release known so far across the sites, after each listing; or null.</param>
        public void BuildIndexes(MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            BuildIndexes(progress, partial, null);
        }

        /// <summary>
        /// Builds the index of every indexed site, as <see cref="BuildIndexes(MediaCatalogueProgress?, MediaCatalogueItemsAvailable?)"/>;
        /// a site that fails is written to <see cref="Activity"/> and to <paramref name="failures"/>,
        /// and the sites after it are still built.
        /// </summary>
        /// <param name="progress">Where to report progress, or null.</param>
        /// <param name="partial">Receives every release known so far across the sites, after each listing; or null.</param>
        /// <param name="failures">Receives the error line of each site that failed, or null.</param>
        public void BuildIndexes(MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial, List<MediaCatalogueActivity>? failures)
        {
            MediaCatalogueItem[][] perSource = new MediaCatalogueItem[_sources.Length][];
            Dictionary<MediaCatalogueItem, MediaCatalogueItem> done = new Dictionary<MediaCatalogueItem, MediaCatalogueItem>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < _sources.Length; i++)
            {
                MediaCatalogueSource source = _sources[i];
                perSource[i] = Array.Empty<MediaCatalogueItem>();
                if ((source.Provider.Capabilities & MediaCatalogueCapabilities.Indexed) == 0)
                {
                    continue;
                }
                int at = i;
                long started = Environment.TickCount64;
                try
                {
                    source.Provider.BuildIndex(source.Root, Logged(source, progress), soFar =>
                    {
                        perSource[at] = Enrich(soFar, done);
                        partial?.Invoke(Merge(perSource));
                    });
                }
                catch (Exception ex)
                {
                    // Recorded and shown, then the next site's index is built.
                    MediaCatalogueActivity line = Activity.AddError(source.SiteId, source.Root, "Building the index failed", ex);
                    failures?.Add(line);
                    continue;
                }
                Activity.Add(MediaCatalogueActivityLevel.Info, source.SiteId, source.Root,
                    "Index ready: " + perSource[at].Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " release(s), " + Elapsed(started));
            }
        }

        /// <summary>
        /// Fetches the LaunchBox ratings database when it is due, imports it and deletes the
        /// download. Blocks for as long as the download takes: run it on a worker.
        /// </summary>
        /// <remarks>
        /// Ronny, 2026-10-31: "either autodownload or skip". The ratings are never shipped; the
        /// metadata's <c>ratingsDatabases</c> entry says where to fetch from, whether the picker may
        /// do it by itself, and how often (<see cref="MediaRatingsDatabase"/>). A failure is a line in
        /// <see cref="Activity"/> and in the state file, and releases are then listed without ratings.
        /// </remarks>
        /// <param name="force">
        /// True to fetch now even when the copy is new enough or fetching by itself is switched off
        /// (the user pressed "Download now").
        /// </param>
        /// <param name="progress">
        /// Told about the bytes fetched; may be null.
        /// </param>
        /// <returns>
        /// What was done.
        /// </returns>
        public MediaRatingsFetchResult EnsureRatings(bool force, MediaCatalogueProgress? progress)
        {
            return EnsureRatings(force, DateTime.UtcNow, progress);
        }

        /// <summary>
        /// Fetches the LaunchBox ratings database when it is due at the given time.
        /// </summary>
        /// <param name="force">
        /// True to fetch even when it is not due or fetching by itself is switched off.
        /// </param>
        /// <param name="nowUtc">
        /// The time to judge "due" by; tests pass a fixed one.
        /// </param>
        /// <param name="progress">
        /// Told about the bytes fetched; may be null.
        /// </param>
        /// <returns>
        /// What was done.
        /// </returns>
        public MediaRatingsFetchResult EnsureRatings(bool force, DateTime nowUtc, MediaCatalogueProgress? progress)
        {
            const string Site = LaunchBoxRatingsImporter.DatabaseId;
            string? cache = _registry.CacheDirectory;
            IMediaCatalogueTransport? transport = _registry.Transport;
            if (!Metadata.TryGetRatingsDatabase(Site, out MediaRatingsDatabase? database) || database == null
                || database.DownloadUrl.Length == 0 || string.IsNullOrEmpty(cache) || transport == null)
            {
                return MediaRatingsFetchResult.Off;
            }
            if (!force && !database.AutoDownload)
            {
                return MediaRatingsFetchResult.Off;
            }
            MediaRatingsFetchState state = MediaRatingsFetchState.Load(cache, Site);
            if (!force && !state.IsDue(database, nowUtc))
            {
                return MediaRatingsFetchResult.NotDue;
            }
            if (!System.Threading.Monitor.TryEnter(s_ratingsFetchLock))
            {
                return MediaRatingsFetchResult.Busy;
            }
            try
            {
                return FetchRatings(database, cache, transport, state, nowUtc, progress);
            }
            finally
            {
                System.Threading.Monitor.Exit(s_ratingsFetchLock);
            }
        }

        /// <summary>
        /// Imports the LaunchBox ratings of every platform the metadata names, writes them under the
        /// registry's cache folder and reads this machine's ratings again. Blocks: run it on a worker.
        /// </summary>
        /// <remarks>
        /// Each platform written, each name LaunchBox does not have, and a failure are lines in
        /// <see cref="Activity"/>, so the Activity tab shows the import as it shows a refresh.
        /// </remarks>
        /// <param name="zipPath">
        /// The downloaded <c>Metadata.zip</c>.
        /// </param>
        /// <returns>
        /// What was written.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// When the registry has no cache folder.
        /// </exception>
        public MediaRatingsImport ImportLaunchBoxRatings(string zipPath)
        {
            string? cache = _registry.CacheDirectory;
            if (string.IsNullOrEmpty(cache))
            {
                throw new InvalidOperationException("This catalogue has no cache folder to write ratings into.");
            }
            const string Site = LaunchBoxRatingsImporter.DatabaseId;
            Activity.Add(MediaCatalogueActivityLevel.Progress, Site, string.Empty, "Importing ratings from " + Path.GetFileName(zipPath));
            MediaRatingsImport result;
            try
            {
                result = LaunchBoxRatingsImporter.ImportForMetadata(zipPath, Metadata, cache);
            }
            catch (Exception ex)
            {
                Activity.AddError(Site, string.Empty, "Importing ratings failed", ex);
                throw;
            }
            for (int i = 0; i < result.Platforms.Count; i++)
            {
                MediaRatingsImport.Platform platform = result.Platforms[i];
                Activity.Add(MediaCatalogueActivityLevel.Info, Site, platform.Name,
                    platform.Rated.ToString(System.Globalization.CultureInfo.InvariantCulture) + " of " + platform.Titles.ToString(System.Globalization.CultureInfo.InvariantCulture) + " title(s) rated");
            }
            for (int i = 0; i < result.Missing.Count; i++)
            {
                Activity.Add(MediaCatalogueActivityLevel.Warning, Site, result.Missing[i], "LaunchBox has no platform of this name; check it in the media metadata");
            }
            Activity.Add(MediaCatalogueActivityLevel.Info, Site, string.Empty,
                "Ratings imported: " + result.Platforms.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " platform file(s) in " + (result.ElapsedMilliseconds / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s");
            ReloadRatings();
            return result;
        }

        /// <summary>
        /// Forgets the metadata and ratings read so far, so the next list is filled in from the
        /// files as they are now: after the user saves <c>Media/media-metadata.json</c> or imports
        /// a ratings file.
        /// </summary>
        public void ReloadMetadata()
        {
            _metadata = null;
            ReloadRatings();
        }

        /// <summary>
        /// Forgets the ratings read so far, so the next list reads the machine's ratings file as it is now.
        /// </summary>
        public void ReloadRatings()
        {
            lock (_ratingsLock)
            {
                _ratingsVersion++;
                _ratings = null;
                _ratingsLooked = false;
            }
        }

        /// <summary>
        /// Reads the user's sources file again and recomputes which sites this machine has, so a
        /// change saved in the Sites window shows at once. Does nothing when the registry has no
        /// user file.
        /// </summary>
        public void ReloadSources()
        {
            _registry.UserSources?.Load();
            _unknownSiteIds.Clear();
            _sources = _registry.GetSourcesFor(_machineType, _unknownSiteIds);
        }

        /// <summary>
        /// Makes an imported archive a source of this machine, and of every machine the metadata
        /// puts on the same platform, in the user's sources file; saves the file and reloads.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Call it on the thread that owns the service, after <see cref="MediaArchiveImport.Import"/>
        /// has run (on a worker, it takes a while). The archive is unpacked once and shared, so one
        /// import serves the BBC Model B, the B+ and the Master alike: the metadata's platform
        /// names them all. A machine on no platform gets the entry for itself only.
        /// </para>
        /// <para>
        /// Importing a newer zip of the same name again replaces the entries and the list shown,
        /// with no restart.
        /// </para>
        /// </remarks>
        /// <param name="result">
        /// What the import did.
        /// </param>
        /// <param name="zipName">
        /// The zip's file name, for the description.
        /// </param>
        /// <returns>
        /// The machine ids the archive was added for.
        /// </returns>
        public string[] AddImportedArchive(MediaArchiveImportResult result, string zipName)
        {
            if (result == null)
            {
                throw new ArgumentNullException(nameof(result));
            }
            OnlineSourcesFile? file = _registry.UserSources;
            if (file == null)
            {
                file = OnlineSourcesFile.LoadDefault();
                _registry.UseUserSources(file);
            }
            string id = MediaCatalogueRegistry.MachineIdOf(_machineType);
            MediaPlatform? platform = Metadata.PlatformOf(id);
            string[] machines = platform != null && platform.Machines.Length > 0 ? platform.Machines : new[] { id };
            string description = "Downloaded archive " + (string.IsNullOrEmpty(zipName) ? result.Root : zipName);
            for (int i = 0; i < machines.Length; i++)
            {
                file.Put(new OnlineSourcesFile.Entry(machines[i], Providers.ArchiveFolderProvider.Id, result.Root, description, true));
            }
            file.Save();
            _registry.Find(Providers.ArchiveFolderProvider.Id)?.InvalidateIndex(result.Root);
            ReloadSources();
            Activity.Add(MediaCatalogueActivityLevel.Info, Providers.ArchiveFolderProvider.Id, result.Root, result.Explanation);
            return machines;
        }

        /// <summary>
        /// The progress delegate that also writes each new stage of one site to the activity log,
        /// so the Activity tab shows every page a refresh reads.
        /// </summary>
        /// <param name="source">
        /// The site the progress is about.
        /// </param>
        /// <param name="inner">
        /// The host's own progress delegate, or null.
        /// </param>
        /// <returns>
        /// The delegate to hand the provider.
        /// </returns>
        private MediaCatalogueProgress Logged(MediaCatalogueSource source, MediaCatalogueProgress? inner)
        {
            MediaCatalogueActivityLog log = Activity;
            string last = string.Empty;
            return (stage, done, total) =>
            {
                // A download reports the same stage many times as bytes arrive; only a new stage is a line.
                if (!string.Equals(stage, last, StringComparison.Ordinal))
                {
                    last = stage;
                    log.Add(MediaCatalogueActivityLevel.Progress, source.SiteId, source.Root, stage);
                }
                inner?.Invoke(stage, done, total);
            };
        }

        /// <summary>
        /// Fills in each release's model and CPU from <see cref="Metadata"/> and its rating and
        /// genres from <see cref="Ratings"/>.
        /// </summary>
        /// <param name="items">
        /// The releases as the sites listed them.
        /// </param>
        /// <param name="done">
        /// Releases already filled in during this index build, by the listed instance; a site that
        /// reports its index page by page hands the same releases again each time, and each is
        /// looked up once. Null outside an index build.
        /// </param>
        /// <returns>
        /// The releases with their details; the same array when none changed.
        /// </returns>
        private MediaCatalogueItem[] Enrich(MediaCatalogueItem[] items, Dictionary<MediaCatalogueItem, MediaCatalogueItem>? done)
        {
            if (items == null)
            {
                throw new ArgumentNullException(nameof(items));
            }
            MediaMetadata metadata = Metadata;
            MediaRatingIndex? ratings = Ratings;
            MediaCatalogueItem[]? copy = null;
            for (int i = 0; i < items.Length; i++)
            {
                MediaCatalogueItem item = items[i];
                MediaCatalogueItem filled;
                if (done == null || !done.TryGetValue(item, out MediaCatalogueItem? known))
                {
                    filled = Fill(item, metadata, ratings);
                    done?.Add(item, filled);
                }
                else
                {
                    filled = known;
                }
                if (ReferenceEquals(filled, item))
                {
                    continue;
                }
                if (copy == null)
                {
                    copy = new MediaCatalogueItem[items.Length];
                    Array.Copy(items, copy, items.Length);
                }
                copy[i] = filled;
            }
            return copy ?? items;
        }

        private static MediaCatalogueItem Fill(MediaCatalogueItem item, MediaMetadata metadata, MediaRatingIndex? ratings)
        {
            MediaReleaseDetails d = item.Details;
            MediaReleaseDetails start = d;
            if (d.Emulator.Length > 0 && d.Cpu.Length == 0 && metadata.TryGetEmulator(d.Emulator, out string model, out string cpu))
            {
                d = d.WithMachine(model, cpu);
            }
            if (ratings != null && d.Rating == null && d.Genres.Length == 0 && ratings.TryFind(item.Title, item.Year, out MediaRatingEntry? entry) && entry != null)
            {
                d = d.WithRating(entry.Rating, entry.Genres);
            }
            return ReferenceEquals(d, start) ? item : item.WithDetails(d);
        }

        private MediaRatingsFetchResult FetchRatings(MediaRatingsDatabase database, string cache, IMediaCatalogueTransport transport,
            MediaRatingsFetchState state, DateTime nowUtc, MediaCatalogueProgress? progress)
        {
            string folder = MediaRatingsFetchState.DirectoryFor(cache, database.Id);
            Directory.CreateDirectory(folder);
            string zip = Path.Combine(folder, "Metadata.zip");
            string part = zip + ".part";
            long started = Environment.TickCount64;
            // The attempt is written first, so a crash or a killed program half-way still counts as
            // a try and the next start waits its retry hours instead of fetching at once again.
            new MediaRatingsFetchState(state.LastSuccessUtc, nowUtc, "started, not finished").Save(cache, database.Id);
            Activity.Add(MediaCatalogueActivityLevel.Progress, database.Id, string.Empty, "Downloading " + database.Name + " from " + database.DownloadUrl);
            long nextLine = RatingsProgressStepBytes;
            MediaCatalogueProgress logged = (stage, done, total) =>
            {
                if (done >= nextLine)
                {
                    nextLine = done + RatingsProgressStepBytes;
                    Activity.Add(MediaCatalogueActivityLevel.Progress, database.Id, string.Empty,
                        "Downloaded " + (done / (1024 * 1024)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " MB"
                        + (total > 0 ? " of " + (total / (1024 * 1024)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " MB" : string.Empty));
                }
                progress?.Invoke(stage, done, total);
            };
            try
            {
                long bytes;
                using (FileStream output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    bytes = transport.GetToStream(database.DownloadUrl, output, logged);
                }
                File.Move(part, zip, true);
                Activity.Add(MediaCatalogueActivityLevel.Info, database.Id, string.Empty,
                    "Downloaded " + (bytes / 1024).ToString(System.Globalization.CultureInfo.InvariantCulture) + " KiB in " + Elapsed(started));
                ImportLaunchBoxRatings(zip);
            }
            catch (Exception ex) when (ex is IOException || ex is System.Net.Http.HttpRequestException || ex is System.Threading.Tasks.TaskCanceledException
                || ex is InvalidDataException || ex is System.Xml.XmlException || ex is UnauthorizedAccessException)
            {
                // ImportLaunchBoxRatings already logged its own failure; a download failure is logged here.
                if (!(ex is InvalidDataException || ex is System.Xml.XmlException))
                {
                    Activity.AddError(database.Id, string.Empty, "Downloading " + database.Name + " failed; releases are listed without new ratings", ex);
                }
                new MediaRatingsFetchState(state.LastSuccessUtc, nowUtc, ex.Message).Save(cache, database.Id);
                return MediaRatingsFetchResult.Failed;
            }
            finally
            {
                // The download is only needed for the import; 109 MB is not kept on the user's disk.
                DeleteIfThere(part);
                DeleteIfThere(zip);
            }
            new MediaRatingsFetchState(nowUtc, nowUtc, string.Empty).Save(cache, database.Id);
            return MediaRatingsFetchResult.Imported;
        }

        private static void DeleteIfThere(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private MediaRatingIndex? LoadRatings()
        {
            string? cache = _registry.CacheDirectory;
            MediaPlatform? platform = Metadata.PlatformOf(MediaCatalogueRegistry.MachineIdOf(_machineType));
            string? name = platform?.RatingsName(LaunchBoxRatingsImporter.DatabaseId);
            if (cache == null || name == null)
            {
                return null;
            }
            string path = MediaRatingIndex.PathFor(cache, LaunchBoxRatingsImporter.DatabaseId, name);
            if (!File.Exists(path))
            {
                Activity.Add(MediaCatalogueActivityLevel.Info, LaunchBoxRatingsImporter.DatabaseId, name, "No ratings file yet (" + path + "); releases are listed without ratings");
                return null;
            }
            try
            {
                MediaRatingIndex index = MediaRatingIndex.Load(path);
                Activity.Add(MediaCatalogueActivityLevel.Info, LaunchBoxRatingsImporter.DatabaseId, name,
                    "Ratings: " + index.Entries.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " title(s) read from " + path);
                return index;
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is JsonException || ex is IOException || ex is KeyNotFoundException)
            {
                Activity.AddError(LaunchBoxRatingsImporter.DatabaseId, name, "The ratings file " + path + " could not be read; releases are listed without ratings", ex);
                return null;
            }
        }

        private static string Elapsed(long startedTicks)
        {
            long ms = Environment.TickCount64 - startedTicks;
            return ms < 1000
                ? ms.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ms"
                : (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";
        }

        private static MediaCatalogueItem[] Merge(MediaCatalogueItem[][] perSource)
        {
            int total = 0;
            for (int i = 0; i < perSource.Length; i++)
            {
                total += perSource[i].Length;
            }
            MediaCatalogueItem[] all = new MediaCatalogueItem[total];
            int at = 0;
            for (int i = 0; i < perSource.Length; i++)
            {
                Array.Copy(perSource[i], 0, all, at, perSource[i].Length);
                at += perSource[i].Length;
            }
            return all;
        }

        /// <summary>
        /// True when some indexed site has an index older than <see cref="IndexCheckIntervalDays"/>,
        /// so the host should run <see cref="CheckForUpdates(bool, MediaCatalogueProgress?)"/> in the background.
        /// </summary>
        /// <returns>True when a check is due; false when every index is fresh or not built yet.</returns>
        public bool IsUpdateCheckDue()
        {
            for (int i = 0; i < _sources.Length; i++)
            {
                MediaCatalogueSource source = _sources[i];
                if ((source.Provider.Capabilities & MediaCatalogueCapabilities.Indexed) == 0)
                {
                    continue;
                }
                DateTime? checkedAt = source.Provider.IndexCheckedAtUtc(source.Root);
                if (checkedAt != null && (DateTime.UtcNow - checkedAt.Value).TotalDays > IndexCheckIntervalDays)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Compares every indexed site with its cached index and re-lists only what changed.
        /// </summary>
        /// <param name="deep">
        /// True to re-list every folder under each root (one request per folder, about 253 for
        /// the Dragon section of World of Dragon); false to compare only the root listings (one
        /// request per site section).
        /// </param>
        /// <param name="progress">Where to report progress, or null.</param>
        /// <returns>How many releases were added, removed or changed across all sites.</returns>
        public int CheckForUpdates(bool deep, MediaCatalogueProgress? progress)
        {
            return CheckForUpdates(deep, progress, null);
        }

        /// <summary>
        /// Compares every indexed site with its cached index, as <see cref="CheckForUpdates(bool, MediaCatalogueProgress?)"/>;
        /// a site that fails is written to <see cref="Activity"/> and to <paramref name="failures"/>,
        /// and the other sites are still checked.
        /// </summary>
        /// <param name="deep">True to re-list every folder; false to compare the root listings only.</param>
        /// <param name="progress">Where to report progress, or null.</param>
        /// <param name="failures">Receives the error line of each site that failed, or null.</param>
        /// <returns>How many releases were added, removed or changed across the sites that answered.</returns>
        public int CheckForUpdates(bool deep, MediaCatalogueProgress? progress, List<MediaCatalogueActivity>? failures)
        {
            int changes = 0;
            for (int i = 0; i < _sources.Length; i++)
            {
                MediaCatalogueSource source = _sources[i];
                if ((source.Provider.Capabilities & MediaCatalogueCapabilities.Indexed) == 0)
                {
                    continue;
                }
                int found;
                try
                {
                    found = source.Provider.CheckForUpdates(source.Root, deep, Logged(source, progress));
                }
                catch (Exception ex)
                {
                    MediaCatalogueActivity line = Activity.AddError(source.SiteId, source.Root, deep ? "The full check for changes failed" : "The quick check for changes failed", ex);
                    failures?.Add(line);
                    continue;
                }
                Activity.Add(MediaCatalogueActivityLevel.Info, source.SiteId, source.Root,
                    (deep ? "Full check: " : "Quick check: ") + found.ToString(System.Globalization.CultureInfo.InvariantCulture) + " change(s)");
                changes += found;
            }
            return changes;
        }

        /// <summary>
        /// Every indexed release, across the machine's sites, whose media file types are not known
        /// yet. A host types them one at a time in the background with <see cref="TypeRelease"/>.
        /// </summary>
        /// <returns>
        /// The untyped releases, with their details filled in (<see cref="Enrich(MediaCatalogueItem[])"/>);
        /// empty when every site types its releases itself.
        /// </returns>
        public MediaCatalogueItem[] UntypedBacklog()
        {
            List<MediaCatalogueItem> all = new List<MediaCatalogueItem>();
            for (int i = 0; i < _sources.Length; i++)
            {
                MediaCatalogueSource source = _sources[i];
                if ((source.Provider.Capabilities & MediaCatalogueCapabilities.Indexed) == 0)
                {
                    continue;
                }
                MediaCatalogueItem[] items = source.Provider.UntypedItems(source.Root);
                for (int j = 0; j < items.Length; j++)
                {
                    all.Add(items[j]);
                }
            }
            // Filled in like every list the service hands out: the typed copy a host makes from one
            // of these replaces the release on screen, and must not lose its rating and CPU.
            return Enrich(all.ToArray());
        }

        /// <summary>
        /// Lists a release's files once and records their extensions as its media types, in the
        /// site's index when it keeps one. One request on every site seen so far.
        /// </summary>
        /// <param name="item">The release.</param>
        /// <returns>The same release with <see cref="MediaCatalogueItem.KnownExtensions"/> filled in.</returns>
        public MediaCatalogueItem TypeRelease(MediaCatalogueItem item)
        {
            if (item == null)
            {
                throw new ArgumentNullException(nameof(item));
            }
            MediaCatalogueRelease release = ResolveFiles(item);
            string[] known = ExtensionsOf(release);
            ProviderFor(item.SiteId).RecordExtensions(item, known);
            return item.WithExtensions(known);
        }

        /// <summary>
        /// The distinct extensions of a release's media files, pictures left out, in listing order.
        /// </summary>
        private static string[] ExtensionsOf(MediaCatalogueRelease release)
        {
            List<string> extensions = new List<string>(release.Files.Length);
            for (int i = 0; i < release.Files.Length; i++)
            {
                string e = release.Files[i].Extension;
                if (e.Length > 0 && !extensions.Contains(e))
                {
                    extensions.Add(e);
                }
            }
            return extensions.ToArray();
        }

        /// <summary>
        /// Lists a release's files and pictures, and records the files' extensions as its media
        /// types in the site index, so the click that showed a release also typed it.
        /// </summary>
        /// <param name="item">The release.</param>
        /// <returns>The release, whose <see cref="MediaCatalogueRelease.Item"/> now carries its known extensions.</returns>
        public MediaCatalogueRelease ResolveFilesAndRecordTypes(MediaCatalogueItem item)
        {
            if (item == null)
            {
                throw new ArgumentNullException(nameof(item));
            }
            MediaCatalogueRelease release = ResolveFiles(item);
            string[] known = ExtensionsOf(release);
            ProviderFor(item.SiteId).RecordExtensions(item, known);
            return new MediaCatalogueRelease(item.WithExtensions(known), release.Files, release.Pictures);
        }

        /// <summary>
        /// Lists a release's files and pictures.
        /// </summary>
        /// <param name="item">
        /// The release.
        /// </param>
        /// <returns>
        /// The release with its files.
        /// </returns>
        public MediaCatalogueRelease ResolveFiles(MediaCatalogueItem item)
        {
            try
            {
                return ProviderFor(item.SiteId).ResolveFiles(item);
            }
            catch (Exception ex)
            {
                // One release asked for by the user: the caller shows the failure, the log keeps it.
                Activity.AddError(item.SiteId, item.Root, "Listing the files of \"" + item.Title + "\" failed", ex);
                throw;
            }
        }

        /// <summary>
        /// Drops every cached index so the next search walks the sites again.
        /// </summary>
        public void RefreshIndexes()
        {
            for (int i = 0; i < _sources.Length; i++)
            {
                _sources[i].Provider.InvalidateIndex(_sources[i].Root);
            }
        }

        /// <summary>
        /// The local path a file lands at when downloaded.
        /// </summary>
        /// <param name="file">
        /// The file.
        /// </param>
        /// <returns>
        /// The absolute local path.
        /// </returns>
        public string LocalPathFor(MediaCatalogueFile file)
        {
            string relative = file.Path.Replace('/', Path.DirectorySeparatorChar);
            // Keep the path inside the Downloads folder whatever the site sent.
            relative = relative.Replace("..", "_");
            return Path.Combine(DownloadsRoot, file.SiteId, relative);
        }

        /// <summary>
        /// True when the file is already on disk with the right size (the size is unknown for some
        /// sites, then presence is enough).
        /// </summary>
        /// <param name="file">
        /// The file.
        /// </param>
        /// <returns>
        /// True when a download can be skipped.
        /// </returns>
        public bool IsDownloaded(MediaCatalogueFile file)
        {
            FileInfo info = new FileInfo(LocalPathFor(file));
            if (!info.Exists)
            {
                return false;
            }
            return file.SizeBytes < 0 || info.Length == file.SizeBytes;
        }

        /// <summary>
        /// Downloads a file unless it is already present, and returns its local path.
        /// </summary>
        /// <param name="file">
        /// The file.
        /// </param>
        /// <param name="progress">
        /// Where to report progress, or null.
        /// </param>
        /// <returns>
        /// The absolute local path.
        /// </returns>
        public string Download(MediaCatalogueFile file, MediaCatalogueProgress? progress)
        {
            string local = LocalPathFor(file);
            if (IsDownloaded(file))
            {
                progress?.Invoke("Already downloaded", file.SizeBytes, file.SizeBytes);
                return local;
            }
            long started = Environment.TickCount64;
            try
            {
                ProviderFor(file.SiteId).Download(file, local, progress);
            }
            catch (Exception ex)
            {
                Activity.AddError(file.SiteId, string.Empty, "Downloading " + file.FileName + " failed", ex);
                throw;
            }
            Activity.Add(MediaCatalogueActivityLevel.Info, file.SiteId, string.Empty, "Downloaded " + file.FileName + " in " + Elapsed(started));
            return local;
        }

        /// <summary>
        /// The mountable files a download offers: the file itself when the machine accepts its
        /// extension, or the members of a zip or gzip the machine accepts, unpacked beside it.
        /// </summary>
        /// <param name="machine">
        /// The running machine.
        /// </param>
        /// <param name="localPath">
        /// The downloaded file.
        /// </param>
        /// <returns>
        /// Local paths the machine can mount, possibly empty.
        /// </returns>
        public string[] MountableCandidates(object machine, string localPath)
        {
            string ext = MediaCatalogueFile.ExtensionOf(localPath);
            if (MediaArchiveExtractor.IsArchive(localPath))
            {
                return MediaArchiveExtractor.Extract(localPath, MediaSlotMatcher.AcceptedExtensions(machine));
            }
            return MediaSlotMatcher.Accepts(machine, ext) ? new[] { localPath } : Array.Empty<string>();
        }

        /// <summary>
        /// Where a local file can be mounted on the machine.
        /// </summary>
        /// <param name="machine">
        /// The running machine.
        /// </param>
        /// <param name="localPath">
        /// The file.
        /// </param>
        /// <returns>
        /// The targets, possibly empty.
        /// </returns>
        public MediaMountTarget[] TargetsFor(object machine, string localPath)
        {
            return MediaSlotMatcher.FindTargets(machine, MediaCatalogueFile.ExtensionOf(localPath));
        }

        /// <summary>
        /// Mounts a local file at a target. A writable disk is copied into the machine's media folder first.
        /// </summary>
        /// <param name="machine">
        /// The running machine.
        /// </param>
        /// <param name="localPath">
        /// The file to mount.
        /// </param>
        /// <param name="target">
        /// Where, from <see cref="TargetsFor"/>.
        /// </param>
        /// <param name="readOnly">
        /// True to mount read-only; ignored for cartridges and programs.
        /// </param>
        /// <param name="invoke">
        /// Runs the mount on the machine's thread, or null to run inline.
        /// </param>
        /// <param name="mountedPath">
        /// Receives the path that was mounted (the copy, for a writable disk).
        /// </param>
        /// <returns>
        /// True when the machine accepted it.
        /// </returns>
        public bool Mount(object machine, string localPath, MediaMountTarget target, bool readOnly, MachineInvoke? invoke, out string mountedPath)
        {
            mountedPath = localPath;
            bool ok = false;
            switch (target.Kind)
            {
                case MediaMountKind.Cartridge:
                    if (machine is not ICartridgeMachine cart)
                    {
                        return false;
                    }
                    Run(invoke, () => ok = cart.InsertCartridgeFromFile(localPath));
                    return ok;

                case MediaMountKind.Program:
                    if (machine is not IProgramLoadable loadable)
                    {
                        return false;
                    }
                    Run(invoke, () => ok = loadable.LoadProgramFile(localPath, true));
                    return ok;

                default:
                    if (machine is not IStorageMountable mountable)
                    {
                        return false;
                    }
                    string pathToMount = PrepareForMount(localPath, target.MediaCategory, readOnly);
                    mountedPath = pathToMount;
                    string slotId = target.SlotId;
                    int unit = target.Unit;
                    Run(invoke, () => ok = mountable.MountFile(slotId, unit, pathToMount, readOnly));
                    return ok;
            }
        }

        /// <summary>
        /// The path to actually mount for a file: a downloaded disk mounted writable is copied into the
        /// machine's media folder first and the copy is returned; anything else is returned as it is.
        /// </summary>
        /// <remarks>
        /// Only files under <see cref="DownloadsRoot"/> are copied. A download is kept exactly as it
        /// came from the archive, so the next mount starts from the original; a file the user keeps
        /// in their own folders is theirs to write to, as it always was. A copy made earlier is the
        /// user's working disk and is never overwritten.
        /// </remarks>
        /// <param name="localPath">
        /// The file chosen.
        /// </param>
        /// <param name="category">
        /// The media category of the target.
        /// </param>
        /// <param name="readOnly">
        /// True when it will be mounted read-only.
        /// </param>
        /// <returns>
        /// The path to mount.
        /// </returns>
        public string PrepareForMount(string localPath, MachineMediaType category, bool readOnly)
        {
            if (readOnly || (category != MachineMediaType.Disks && category != MachineMediaType.HardDisks))
            {
                return localPath;
            }
            return IsUnder(localPath, DownloadsRoot) ? WritableCopy(localPath, category) : localPath;
        }

        /// <summary>
        /// Copies a file into the folder the machine declares for this kind of media (its
        /// <c>[MediaDirectory]</c> for Disks, Tapes, Cartridges and so on) and returns the copy's path.
        /// </summary>
        /// <remarks>
        /// This is "keep it": a download stays in <see cref="DownloadsRoot"/> exactly as the site sent
        /// it, and the saved copy sits with the user's own media, where the This-computer list and the
        /// machine's own file dialogs look. A file of the same name that is byte for byte the same is
        /// already saved, so its path is returned and nothing is copied. A different file of that name
        /// is never overwritten: the copy gets " (2)", " (3)" and so on before the extension.
        /// </remarks>
        /// <param name="localPath">
        /// The file to keep.
        /// </param>
        /// <param name="category">
        /// The media kind, which picks the folder.
        /// </param>
        /// <returns>
        /// The saved file's path.
        /// </returns>
        public string SaveToMediaFolder(string localPath, MachineMediaType category)
        {
            if (string.IsNullOrEmpty(localPath) || !File.Exists(localPath))
            {
                throw new FileNotFoundException("The file to save does not exist.", localPath);
            }
            string folder = RetroCorePaths.GetDeclaredMediaPath(_machineType, category);
            Directory.CreateDirectory(folder);
            string name = Path.GetFileNameWithoutExtension(localPath);
            string ext = Path.GetExtension(localPath);
            string destination = Path.Combine(folder, name + ext);
            for (int n = 2; File.Exists(destination); n++)
            {
                if (SameBytes(localPath, destination))
                {
                    return destination;
                }
                destination = Path.Combine(folder, name + " (" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")" + ext);
            }
            File.Copy(localPath, destination);
            return destination;
        }

        /// <summary>
        /// The files in a download that the picked target takes: the file itself when it does, or
        /// the matching members of a zip, unpacked beside it.
        /// </summary>
        /// <param name="localPath">
        /// The downloaded file.
        /// </param>
        /// <param name="request">
        /// The target being picked for.
        /// </param>
        /// <returns>
        /// Local paths, possibly empty.
        /// </returns>
        public string[] MountableCandidates(string localPath, MediaPickRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }
            if (request.AcceptsFile(localPath))
            {
                return new[] { localPath };
            }
            // An empty extension list would make the extractor unpack every member; a target that
            // names no extension takes nothing.
            if (MediaArchiveExtractor.IsArchive(localPath) && request.Extensions.Length > 0)
            {
                return MediaArchiveExtractor.Extract(localPath, request.Extensions);
            }
            return Array.Empty<string>();
        }

        /// <summary>
        /// The files on this computer the picked target can take: recently mounted ones first, then
        /// the machine's media folder for each category the target takes, then everything under <c>Downloads</c>
        /// (unpacked zips included). Each file appears once, at its first place.
        /// </summary>
        /// <param name="request">
        /// The target being picked for.
        /// </param>
        /// <returns>
        /// The files, at most 2000.
        /// </returns>
        public LocalMediaFile[] ListLocalFiles(MediaPickRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }
            List<LocalMediaFile> found = new List<LocalMediaFile>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string[] recent = ReadRecent();
            for (int i = 0; i < recent.Length; i++)
            {
                AddLocal(found, seen, recent[i], LocalMediaPlace.Recent, request);
            }
            for (int i = 0; i < request.Categories.Length; i++)
            {
                AddFolder(found, seen, RetroCorePaths.GetDeclaredMediaPath(_machineType, request.Categories[i]), LocalMediaPlace.MediaFolder, request);
            }
            AddFolder(found, seen, DownloadsRoot, LocalMediaPlace.Downloads, request);
            return found.ToArray();
        }

        /// <summary>
        /// Puts a file at the top of the machine's recent-media list (at most 20 are kept).
        /// </summary>
        /// <param name="path">
        /// The file that was mounted.
        /// </param>
        public void RememberMounted(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            string full = Path.GetFullPath(path);
            string[] old = ReadRecent();
            List<string> list = new List<string>(MaxRecent);
            list.Add(full);
            for (int i = 0; i < old.Length && list.Count < MaxRecent; i++)
            {
                if (!string.Equals(old[i], full, StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(old[i]);
                }
            }

            Directory.CreateDirectory(_machineHome);
            using MemoryStream bytes = new MemoryStream();
            using (Utf8JsonWriter w = new Utf8JsonWriter(bytes, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteStartArray("recent");
                for (int i = 0; i < list.Count; i++)
                {
                    w.WriteStringValue(list[i]);
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }

            // The list is written again at every mount, and a virus scanner holds a file for a
            // moment after it was written: opening the same file once more straight away failed
            // with "used by another process". WholeFile writes a new file beside it, puts it in
            // place and waits a short while for whoever holds the old one; after that the error
            // goes to the caller unchanged.
            WholeFile.Write(RecentFilePath, bytes.ToArray());
        }

        private string[] ReadRecent()
        {
            string path = RecentFilePath;
            if (!File.Exists(path))
            {
                return Array.Empty<string>();
            }
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path));
                if (!doc.RootElement.TryGetProperty("recent", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
                {
                    return Array.Empty<string>();
                }
                List<string> list = new List<string>(arr.GetArrayLength());
                JsonElement.ArrayEnumerator e = arr.EnumerateArray();
                while (e.MoveNext())
                {
                    if (e.Current.ValueKind == JsonValueKind.String)
                    {
                        string? item = e.Current.GetString();
                        if (!string.IsNullOrEmpty(item))
                        {
                            list.Add(item);
                        }
                    }
                }
                return list.ToArray();
            }
            catch (JsonException)
            {
                // A damaged list is started again by the next mount; the files themselves are untouched.
                return Array.Empty<string>();
            }
        }

        private static void AddFolder(List<LocalMediaFile> found, HashSet<string> seen, string folder, LocalMediaPlace place, MediaPickRequest request)
        {
            if (found.Count >= MaxLocalFiles || !Directory.Exists(folder))
            {
                return;
            }
            string[] files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length && found.Count < MaxLocalFiles; i++)
            {
                AddLocal(found, seen, files[i], place, request);
            }
        }

        private static void AddLocal(List<LocalMediaFile> found, HashSet<string> seen, string path, LocalMediaPlace place, MediaPickRequest request)
        {
            // A ".part" file is an unfinished download; its extension is "part", so the filter drops it.
            if (!request.AcceptsFile(path))
            {
                return;
            }
            FileInfo info = new FileInfo(path);
            if (!info.Exists || !seen.Add(info.FullName))
            {
                return;
            }
            found.Add(new LocalMediaFile(info.FullName, place, info.Length, info.LastWriteTimeUtc));
        }

        // True when two files hold the same bytes. Compared in blocks, so a large disk image is not
        // read into memory whole; a size difference answers at once.
        private static bool SameBytes(string a, string b)
        {
            FileInfo ia = new FileInfo(a);
            FileInfo ib = new FileInfo(b);
            if (ia.Length != ib.Length)
            {
                return false;
            }
            const int BlockBytes = 64 * 1024;
            byte[] bufA = System.Buffers.ArrayPool<byte>.Shared.Rent(BlockBytes);
            byte[] bufB = System.Buffers.ArrayPool<byte>.Shared.Rent(BlockBytes);
            try
            {
                using FileStream sa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using FileStream sb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                while (true)
                {
                    int na = sa.ReadAtLeast(bufA.AsSpan(0, BlockBytes), BlockBytes, throwOnEndOfStream: false);
                    int nb = sb.ReadAtLeast(bufB.AsSpan(0, BlockBytes), BlockBytes, throwOnEndOfStream: false);
                    if (na != nb || !bufA.AsSpan(0, na).SequenceEqual(bufB.AsSpan(0, nb)))
                    {
                        return false;
                    }
                    if (na == 0)
                    {
                        return true;
                    }
                }
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(bufA);
                System.Buffers.ArrayPool<byte>.Shared.Return(bufB);
            }
        }

        private static bool IsUnder(string path, string folder)
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetFullPath(folder);
            if (!root.EndsWith(Path.DirectorySeparatorChar))
            {
                root += Path.DirectorySeparatorChar;
            }
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        private string WritableCopy(string localPath, MachineMediaType category)
        {
            string folder = RetroCorePaths.GetDeclaredMediaPath(_machineType, category);
            Directory.CreateDirectory(folder);
            string destination = Path.Combine(folder, Path.GetFileName(localPath));
            // A copy made earlier is the user's working disk now; do not reset it.
            if (!File.Exists(destination))
            {
                File.Copy(localPath, destination);
            }
            return destination;
        }

        private IMediaCatalogueProvider ProviderFor(string siteId)
        {
            IMediaCatalogueProvider? provider = _registry.Find(siteId);
            if (provider == null)
            {
                throw new InvalidOperationException("No provider is registered for site '" + siteId + "'.");
            }
            return provider;
        }

        private static void Run(MachineInvoke? invoke, Action action)
        {
            if (invoke == null)
            {
                action();
            }
            else
            {
                invoke(action);
            }
        }
    }
}
