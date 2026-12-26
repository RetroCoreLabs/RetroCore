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

using RetroCore.Media.Catalogue;
using RetroCore.Media.Catalogue.Providers;

namespace RetroCore.Tools.MediaPackBuilder
{
    /// <summary>
    /// Builds the catalogue pack: every machine's site indexes into a cache folder, then the zip.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ronny, 2026-10-31: the pack is built "by a small MediaPackBuilder tool" before a release,
    /// rather than by hand in the app's console. It needs no machine package: the machines and
    /// their sites come from the catalogue's shipped <c>online-sources.json</c>
    /// (<see cref="ShippedOnlineSources"/>), and <see cref="MediaCataloguePack.BuildIndexes(MediaCatalogueRegistry, IReadOnlyList{string})"/>
    /// builds by machine id.
    /// </para>
    /// <para>
    /// The registry is made with <see cref="MediaCatalogueRegistry.CreateDefault(IMediaCatalogueTransport, string)"/>,
    /// which never reads the user's own <c>online-sources.json</c>, so a pack holds the shipped
    /// sources only. The ratings are never packed (<see cref="MediaCataloguePack.Build"/> leaves
    /// that folder out).
    /// </para>
    /// </remarks>
    public sealed class PackBuilder
    {
        private readonly TextWriter _output;

        private readonly TextWriter _errors;

        /// <summary>
        /// Creates a builder that writes its report to the given writers.
        /// </summary>
        /// <param name="output">
        /// Where progress and the report go.
        /// </param>
        /// <param name="errors">
        /// Where failures go.
        /// </param>
        public PackBuilder(TextWriter output, TextWriter errors)
        {
            _output = output ?? throw new ArgumentNullException(nameof(output));
            _errors = errors ?? throw new ArgumentNullException(nameof(errors));
        }

        /// <summary>
        /// Builds the indexes (unless asked not to) and writes the pack.
        /// </summary>
        /// <param name="options">
        /// What to do.
        /// </param>
        /// <param name="transport">
        /// The HTTP seam; a test passes its own.
        /// </param>
        /// <param name="currentFolder">
        /// The folder the default output and cache paths are under.
        /// </param>
        /// <returns>
        /// 0 when every site was built, 1 when the pack was written but some sites failed, 2 when
        /// no pack was written.
        /// </returns>
        public int Run(PackBuilderOptions options, IMediaCatalogueTransport transport, string currentFolder)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }
            if (transport == null)
            {
                throw new ArgumentNullException(nameof(transport));
            }
            string cache = Path.GetFullPath(options.Cache ?? Path.Combine(currentFolder, PackBuilderOptions.DefaultCacheFolder), currentFolder);
            string packPath = Path.GetFullPath(options.Out ?? Path.Combine(currentFolder, MediaCataloguePack.PackFileName), currentFolder);
            int failed = 0;
            if (!options.NoIndex)
            {
                Directory.CreateDirectory(cache);
                MediaCatalogueRegistry registry = MediaCatalogueRegistry.CreateDefault(transport, cache);
                registry.UseSiteParameter(DemozooProvider.Id, DemozooProvider.ApiKeyParameter, options.DemozooKey);
                IReadOnlyList<string> ids = options.Machines != null ? options.Machines : registry.ShippedSources.MachineIds;
                for (int i = 0; i < ids.Count; i++)
                {
                    if (!registry.ShippedSources.Names(ids[i]))
                    {
                        _errors.WriteLine("Machine " + ids[i] + " has no sources in the shipped online-sources.json.");
                        return 2;
                    }
                }
                _output.WriteLine("Building the indexes of " + ids.Count.ToString(CultureInfo.InvariantCulture) + " machine(s) into " + cache);
                registry.Activity.OnActivityAdded += WriteActivity;
                List<MediaCataloguePackMachine> reports;
                try
                {
                    reports = MediaCataloguePack.BuildIndexes(registry, ids);
                }
                finally
                {
                    registry.Activity.OnActivityAdded -= WriteActivity;
                }
                for (int i = 0; i < reports.Count; i++)
                {
                    MediaCataloguePackMachine r = reports[i];
                    failed += r.Failures.Count;
                    // A search site (the Internet Archive, bbcmicro.co.uk) is asked on every search
                    // and keeps no index, so the pack has nothing of it; say so, or a machine whose
                    // sites are all searches reads as "0 indexed, 0 failed" with no reason given.
                    _output.WriteLine(r.MachineId + ": " + r.Sites.ToString(CultureInfo.InvariantCulture) + " site(s), "
                        + r.IndexedSites.ToString(CultureInfo.InvariantCulture) + " with an index, "
                        + (r.Sites - r.IndexedSites).ToString(CultureInfo.InvariantCulture) + " searched on the web (nothing to pack), "
                        + r.Failures.Count.ToString(CultureInfo.InvariantCulture) + " failed, "
                        + r.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s");
                    for (int f = 0; f < r.Failures.Count; f++)
                    {
                        _errors.WriteLine(r.MachineId + ": " + r.Failures[f].ToDisplayString());
                    }
                }
            }
            int files;
            long bytes;
            try
            {
                files = MediaCataloguePack.Build(cache, packPath, out bytes);
            }
            catch (IOException ex)
            {
                _errors.WriteLine("Writing the pack failed: " + ex.Message);
                return 2;
            }
            catch (UnauthorizedAccessException ex)
            {
                _errors.WriteLine("Writing the pack failed: " + ex.Message);
                return 2;
            }
            _output.WriteLine("Pack: " + packPath + ", " + files.ToString(CultureInfo.InvariantCulture) + " file(s), "
                + (bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KiB.");
            if (failed > 0)
            {
                _errors.WriteLine(failed.ToString(CultureInfo.InvariantCulture) + " site build(s) failed; the pack lacks their indexes (listed above).");
                return 1;
            }
            return 0;
        }

        private void WriteActivity(MediaCatalogueActivity entry)
        {
            if (entry.Level == MediaCatalogueActivityLevel.Progress)
            {
                return;
            }
            _output.WriteLine("  " + entry.ToDisplayString());
        }
    }
}
