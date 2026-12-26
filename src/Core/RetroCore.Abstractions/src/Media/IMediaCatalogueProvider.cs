//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Media
{
    /// <summary>
    /// Reports progress of a slow catalogue operation: an index walk, a search, a download.
    /// </summary>
    /// <param name="stage">A short line for the user, such as "Listing Dragon Data Ltd".</param>
    /// <param name="done">How much is done, in the unit of <paramref name="total"/>.</param>
    /// <param name="total">The whole amount, or 0 when it is not known yet.</param>
    public delegate void MediaCatalogueProgress(string stage, long done, long total);

    /// <summary>
    /// Hands over the releases an index build knows so far, after every folder it lists, so a
    /// host can show the list growing instead of waiting for the whole walk.
    /// </summary>
    /// <param name="itemsSoFar">Every release found up to now; a fresh array each time.</param>
    public delegate void MediaCatalogueItemsAvailable(MediaCatalogueItem[] itemsSoFar);

    /// <summary>
    /// One web archive that lists software for emulated machines. One implementation per site
    /// shape: a folder tree with a JSON listing endpoint, a search API with item metadata, a flat
    /// text index.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every method is synchronous and blocks the caller while it talks to the site, following the
    /// project rule against async. A host that must not block runs the call on its own worker
    /// thread and reports through <see cref="MediaCatalogueProgress"/>.
    /// </para>
    /// <para>
    /// The <c>root</c> arguments are the roots the online sources give a machine on this site
    /// (the catalogue package's shipped list and the user's file); only this provider knows how
    /// to read them.
    /// </para>
    /// <para>
    /// These sites are run by volunteers. A provider fetches one folder per request, never walks
    /// a tree in parallel, and caches what it has seen so a second search costs nothing.
    /// </para>
    /// </remarks>
    public interface IMediaCatalogueProvider
    {
        /// <summary>
        /// The stable id the online sources name as a source's <c>site</c>.
        /// </summary>
        string SiteId { get; }

        /// <summary>
        /// The name shown to the user, for example "World of Dragon".
        /// </summary>
        string DisplayName { get; }

        /// <summary>
        /// The site's home page, for the user to open in a browser.
        /// </summary>
        string HomePage { get; }

        /// <summary>
        /// What this site can do.
        /// </summary>
        MediaCatalogueCapabilities Capabilities { get; }

        /// <summary>
        /// Hands the site the extra values declared for a root, before that root is used.
        /// </summary>
        /// <remarks>
        /// Most shapes take none and refuse any they are given, so a mistyped sources file is
        /// reported instead of ignored. A shape that takes some (a folder index with a text index
        /// of the site) keeps them by root.
        /// </remarks>
        /// <param name="root">The machine's declared root on this site.</param>
        /// <param name="parameters">The declared values, by name; empty when there are none.</param>
        /// <exception cref="ArgumentException">
        /// A value this shape does not take, named in the message.
        /// </exception>
        void UseParameters(string root, IReadOnlyDictionary<string, string> parameters);

        /// <summary>
        /// Lists one folder of a directory-style site.
        /// </summary>
        /// <param name="root">The machine's declared root on this site.</param>
        /// <param name="path">
        /// The site-relative folder to list; empty or equal to <paramref name="root"/> lists the root itself.
        /// </param>
        /// <returns>The folders and files in it.</returns>
        MediaCatalogueFolder Browse(string root, string path);

        /// <summary>
        /// Finds releases under a root whose title or publisher contains every word of the query.
        /// </summary>
        /// <param name="root">The machine's declared root on this site.</param>
        /// <param name="query">The words to match and the result bound.</param>
        /// <param name="progress">Where to report progress, or null.</param>
        /// <returns>The matching releases.</returns>
        MediaCatalogueItem[] Search(string root, MediaCatalogueQuery query, MediaCatalogueProgress? progress);

        /// <summary>
        /// Lists the files of a release.
        /// </summary>
        /// <param name="item">A release returned by <see cref="Search"/> or <see cref="Browse"/>.</param>
        /// <returns>Its media files and pictures.</returns>
        MediaCatalogueRelease ResolveFiles(MediaCatalogueItem item);

        /// <summary>
        /// Downloads one file to a local path, replacing any file already there.
        /// </summary>
        /// <param name="file">The file to fetch.</param>
        /// <param name="destinationPath">Where to write it; the folder is created when missing.</param>
        /// <param name="progress">Where to report progress, or null.</param>
        void Download(MediaCatalogueFile file, string destinationPath, MediaCatalogueProgress? progress);

        /// <summary>
        /// Loads the cached index for a root, or builds it from the site when there is none,
        /// handing over the releases found so far after every listing. A site that keeps no
        /// index does nothing.
        /// </summary>
        /// <param name="root">The machine's declared root on this site.</param>
        /// <param name="progress">Where to report progress, or null.</param>
        /// <param name="partial">Receives the releases known so far after each listing, or null.</param>
        void BuildIndex(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial);

        /// <summary>
        /// Forgets any cached index so the next search walks the site again.
        /// </summary>
        /// <param name="root">The root whose index to drop.</param>
        void InvalidateIndex(string root);

        /// <summary>
        /// The releases in the cached index whose media file types are not known yet, so a host
        /// can fill them in one by one in the background with <see cref="ResolveFiles"/> and
        /// <see cref="RecordExtensions"/>.
        /// </summary>
        /// <param name="root">The machine's declared root on this site.</param>
        /// <returns>
        /// The untyped releases, or empty when the site keeps no index or types every release in
        /// its search reply.
        /// </returns>
        MediaCatalogueItem[] UntypedItems(string root);

        /// <summary>
        /// Writes the media file types of a release into the cached index, so every later search
        /// returns it typed.
        /// </summary>
        /// <param name="item">The release.</param>
        /// <param name="extensions">The lowercase extensions, without the dot, of its media files.</param>
        void RecordExtensions(MediaCatalogueItem item, string[] extensions);

        /// <summary>
        /// Compares the cached index with the site and re-lists only what changed. A release whose
        /// folder changed loses its recorded types, so the background typing looks at it again.
        /// </summary>
        /// <param name="root">The machine's declared root on this site.</param>
        /// <param name="deep">
        /// True to also re-list every folder under the root so a changed file inside a release is
        /// seen; false to compare only the root listing, which is one request and sees added,
        /// removed and renamed folders directly under it.
        /// </param>
        /// <param name="progress">Where to report progress, or null.</param>
        /// <returns>How many releases were added, removed or changed; 0 when the site keeps no index.</returns>
        int CheckForUpdates(string root, bool deep, MediaCatalogueProgress? progress);

        /// <summary>
        /// When the cached index for a root was last fetched or checked against the site, or null
        /// when there is no index.
        /// </summary>
        /// <param name="root">The machine's declared root on this site.</param>
        /// <returns>The time in UTC, or null.</returns>
        DateTime? IndexCheckedAtUtc(string root);
    }
}
