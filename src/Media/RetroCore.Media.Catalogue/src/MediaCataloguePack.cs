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
using System.IO.Compression;
using System.Text;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The catalogue pack: the site indexes of the cache folder in one zip, built
    /// before a release and shipped beside the program, so a new user's first search is answered at
    /// once instead of after a walk of every site.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ronny, 2026-10-31: "a complete reindexed catalog across all machines ready with the
    /// deployment of the binary so it's quick for new users to have something, and then do a sync
    /// themselves when needed." The pack is made by <see cref="Build"/> (the Cli command
    /// <c>media.pack</c> runs every machine's index build first) and read by <see cref="Seed"/>.
    /// </para>
    /// <para>
    /// Seeding only fills gaps: a file the user's cache already has is never replaced, so a newer
    /// index the user refreshed is kept. An index from the pack carries the date it was checked, so
    /// the picker's own update check (every <see cref="MediaCatalogueService.IndexCheckIntervalDays"/>
    /// days) brings an old pack up to date by itself. That is the "sync themselves".
    /// </para>
    /// <para>
    /// The zip holds the cache's JSON files at their paths inside the cache folder, plus
    /// <c>pack.json</c>, which says when the pack was built and how many files it holds.
    /// </para>
    /// <para>
    /// The <c>ratings</c> folder is never packed. Ronny, 2026-10-31, on shipping the LaunchBox
    /// ratings: "either autodownload or skip". Each copy fetches them itself
    /// (<see cref="MediaCatalogueService.EnsureRatings(bool, MediaCatalogueProgress)"/>), so no
    /// LaunchBox data goes out with the program.
    /// </para>
    /// </remarks>
    public static class MediaCataloguePack
    {
        /// <summary>
        /// The pack's file name beside the program.
        /// </summary>
        public const string PackFileName = "media-catalogue-pack.zip";

        private const string ManifestName = "pack.json";

        /// <summary>
        /// Where a shipped pack lives: beside the program.
        /// </summary>
        /// <returns>
        /// The path, whether or not the file exists.
        /// </returns>
        public static string DefaultPackPath()
        {
            return Path.Combine(AppContext.BaseDirectory, PackFileName);
        }

        /// <summary>
        /// Builds the site indexes of each machine type that declares sources, into the registry's
        /// cache folder; a site that fails is reported and the next one is built.
        /// </summary>
        /// <param name="registry">
        /// The site providers and the cache folder.
        /// </param>
        /// <param name="machineTypes">
        /// The machine classes; one that declares no sources is passed over.
        /// </param>
        /// <returns>
        /// One report per machine that declares sources, in the given order.
        /// </returns>
        /// <remarks>
        /// Machines that share a site and root (the seven Apple II models) share its index file, so
        /// only the first one walks the site; the others find the index on disk.
        /// </remarks>
        public static List<MediaCataloguePackMachine> BuildIndexes(MediaCatalogueRegistry registry, IReadOnlyList<Type> machineTypes)
        {
            if (registry == null)
            {
                throw new ArgumentNullException(nameof(registry));
            }
            if (machineTypes == null)
            {
                throw new ArgumentNullException(nameof(machineTypes));
            }
            string[] ids = new string[machineTypes.Count];
            for (int i = 0; i < ids.Length; i++)
            {
                ids[i] = MediaCatalogueRegistry.MachineIdOf(machineTypes[i]);
            }
            return BuildIndexes(registry, ids);
        }

        /// <summary>
        /// Builds the site indexes of each machine id that has sources, into the registry's cache
        /// folder; a site that fails is reported and the next one is built.
        /// </summary>
        /// <param name="registry">
        /// The site providers, the shipped list, the cache folder and the activity log.
        /// </param>
        /// <param name="machineIds">
        /// The machines by <c>[Machine]</c> id; one without sources is passed over.
        /// </param>
        /// <returns>
        /// One report per machine that has sources, in the given order.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Needs no machine package: since the sources moved into the shipped JSON (2026-11-01) the
        /// id is all a pack build needs, so the MediaPackBuilder tool walks
        /// <see cref="ShippedOnlineSources.MachineIds"/> without loading any machine.
        /// </para>
        /// <para>
        /// A site id with no provider is a failure in the report, not a silent gap in the pack.
        /// Machines that share a site and root (the seven Apple II models) share its index file;
        /// the provider finds it on disk for the second one.
        /// </para>
        /// </remarks>
        public static List<MediaCataloguePackMachine> BuildIndexes(MediaCatalogueRegistry registry, IReadOnlyList<string> machineIds)
        {
            if (registry == null)
            {
                throw new ArgumentNullException(nameof(registry));
            }
            if (machineIds == null)
            {
                throw new ArgumentNullException(nameof(machineIds));
            }
            List<MediaCataloguePackMachine> reports = new List<MediaCataloguePackMachine>(machineIds.Count);
            for (int i = 0; i < machineIds.Count; i++)
            {
                string id = machineIds[i];
                List<string> unknown = new List<string>();
                MediaCatalogueSource[] sources = registry.GetSourcesFor(id, unknown);
                if (sources.Length == 0 && unknown.Count == 0)
                {
                    continue;
                }
                List<MediaCatalogueActivity> failures = new List<MediaCatalogueActivity>();
                for (int u = 0; u < unknown.Count; u++)
                {
                    failures.Add(registry.Activity.Add(MediaCatalogueActivityLevel.Error, unknown[u], string.Empty,
                        "Machine " + id + ": no site provider for this entry, so it has no index in the pack"));
                }
                int indexed = 0;
                long started = Environment.TickCount64;
                for (int s = 0; s < sources.Length; s++)
                {
                    MediaCatalogueSource source = sources[s];
                    if ((source.Provider.Capabilities & MediaCatalogueCapabilities.Indexed) == 0)
                    {
                        continue;
                    }
                    indexed++;
                    long siteStarted = Environment.TickCount64;
                    try
                    {
                        source.Provider.BuildIndex(source.Root, null, null);
                    }
                    catch (Exception ex)
                    {
                        // Recorded and reported, then the next site's index is built: one site
                        // that is down must not leave every other machine out of the pack.
                        failures.Add(registry.Activity.AddError(source.SiteId, source.Root, "Building the index for the pack failed", ex));
                        continue;
                    }
                    registry.Activity.Add(MediaCatalogueActivityLevel.Info, source.SiteId, source.Root,
                        "Index ready for the pack, " + ((Environment.TickCount64 - siteStarted) / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s");
                }
                reports.Add(new MediaCataloguePackMachine(id, sources.Length, indexed, failures, TimeSpan.FromMilliseconds(Environment.TickCount64 - started)));
            }
            return reports;
        }

        /// <summary>
        /// Writes every JSON file of the cache folder into a pack, except the <c>ratings</c> folder.
        /// </summary>
        /// <param name="cacheDirectory">
        /// The catalogue cache folder.
        /// </param>
        /// <param name="packPath">
        /// The zip to write; replaced when it exists, through a temporary file.
        /// </param>
        /// <param name="bytes">
        /// The size of the written pack.
        /// </param>
        /// <returns>
        /// The number of files packed, not counting <c>pack.json</c>.
        /// </returns>
        /// <exception cref="DirectoryNotFoundException">
        /// When the cache folder does not exist: there is nothing to pack, which is a mistake to report.
        /// </exception>
        public static int Build(string cacheDirectory, string packPath, out long bytes)
        {
            if (!Directory.Exists(cacheDirectory))
            {
                throw new DirectoryNotFoundException("The catalogue cache " + cacheDirectory + " does not exist; build the indexes first.");
            }
            string root = Path.GetFullPath(cacheDirectory);
            string[] files = Directory.GetFiles(root, "*.json", SearchOption.AllDirectories);
            // Ratings stay out of the pack: they are fetched by each copy, never shipped.
            string ratings = Path.GetFullPath(Ratings.MediaRatingIndex.DirectoryIn(root)) + Path.DirectorySeparatorChar;
            Array.Sort(files, StringComparer.Ordinal);
            string? dir = Path.GetDirectoryName(Path.GetFullPath(packPath));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string temp = packPath + ".tmp";
            int packed = 0;
            using (FileStream fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                for (int i = 0; i < files.Length; i++)
                {
                    string relative = Path.GetRelativePath(root, files[i]).Replace('\\', '/');
                    if (string.Equals(relative, ManifestName, StringComparison.OrdinalIgnoreCase)
                        || files[i].StartsWith(ratings, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    zip.CreateEntryFromFile(files[i], relative, CompressionLevel.SmallestSize);
                    packed++;
                }
                ZipArchiveEntry manifest = zip.CreateEntry(ManifestName);
                using Stream m = manifest.Open();
                byte[] text = Encoding.UTF8.GetBytes("{ \"version\": 1, \"builtUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
                    + "\", \"files\": " + packed.ToString(CultureInfo.InvariantCulture) + " }");
                m.Write(text, 0, text.Length);
            }
            File.Move(temp, packPath, overwrite: true);
            bytes = new FileInfo(packPath).Length;
            return packed;
        }

        /// <summary>
        /// Copies the files of a pack the cache does not have yet into the cache folder.
        /// </summary>
        /// <param name="packPath">
        /// The pack.
        /// </param>
        /// <param name="cacheDirectory">
        /// The catalogue cache folder; created when missing.
        /// </param>
        /// <returns>
        /// The files copied; 0 when the cache already had every one.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// When the pack is not a zip, or names a path outside the cache folder.
        /// </exception>
        public static int Seed(string packPath, string cacheDirectory)
        {
            string root = Path.GetFullPath(cacheDirectory);
            string rootWithSlash = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            int copied = 0;
            using ZipArchive zip = ZipFile.OpenRead(packPath);
            List<ZipArchiveEntry> entries = new List<ZipArchiveEntry>(zip.Entries);
            for (int i = 0; i < entries.Count; i++)
            {
                ZipArchiveEntry e = entries[i];
                if (e.FullName.Length == 0 || e.FullName.EndsWith('/') || string.Equals(e.FullName, ManifestName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string target = Path.GetFullPath(Path.Combine(root, e.FullName));
                if (!target.StartsWith(rootWithSlash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("The catalogue pack " + packPath + " names " + e.FullName + ", which is outside the cache folder.");
                }
                if (File.Exists(target))
                {
                    continue;
                }
                string? dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                string temp = target + ".tmp";
                e.ExtractToFile(temp, overwrite: true);
                File.Move(temp, target, overwrite: false);
                copied++;
            }
            return copied;
        }
    }
}
