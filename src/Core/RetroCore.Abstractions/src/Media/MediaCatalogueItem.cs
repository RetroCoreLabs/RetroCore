//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Media
{
    /// <summary>
    /// One software release listed by a web archive: a title folder on a directory-style site, or
    /// an item on a search-style site. The files that belong to it are fetched separately with
    /// <see cref="IMediaCatalogueProvider.ResolveFiles"/>, because listing them costs one request
    /// per release on every site seen so far.
    /// </summary>
    /// <remarks>
    /// <see cref="Title"/>, <see cref="Publisher"/> and <see cref="Year"/> come from the site when
    /// it has fields for them, otherwise from the TOSEC-style name
    /// <c>Title (1983)(Publisher)[!]</c> that the archives use.
    /// </remarks>
    public sealed class MediaCatalogueItem
    {
        /// <summary>
        /// Creates a release entry.
        /// </summary>
        /// <param name="siteId">
        /// The id of the site provider that listed it.
        /// </param>
        /// <param name="root">
        /// The site root it was found under, as declared on the machine.
        /// </param>
        /// <param name="path">
        /// The site-relative path the provider uses to fetch its files again.
        /// </param>
        /// <param name="title">
        /// The release title.
        /// </param>
        /// <param name="publisher">
        /// The publisher, or empty when unknown.
        /// </param>
        /// <param name="year">
        /// The year of release, or 0 when unknown.
        /// </param>
        /// <param name="flags">
        /// Dump flags from the name such as <c>[!]</c> or <c>[a1]</c>, or empty.
        /// </param>
        /// <param name="singleFile">
        /// The one file this release is, when the site lists a file where a release would be (a
        /// zip at the root of a folder). Null when the release is a folder whose files are
        /// resolved later.
        /// </param>
        public MediaCatalogueItem(string siteId, string root, string path, string title, string publisher, int year, string flags, MediaCatalogueFile? singleFile)
            : this(siteId, root, path, title, publisher, year, flags, singleFile, singleFile != null ? new[] { singleFile.Extension } : null)
        {
        }

        /// <summary>
        /// Creates a release entry whose media file types are already known.
        /// </summary>
        /// <param name="siteId">
        /// The id of the site provider that listed it.
        /// </param>
        /// <param name="root">
        /// The site root it was found under, as declared on the machine.
        /// </param>
        /// <param name="path">
        /// The site-relative path the provider uses to fetch its files again.
        /// </param>
        /// <param name="title">
        /// The release title.
        /// </param>
        /// <param name="publisher">
        /// The publisher, or empty when unknown.
        /// </param>
        /// <param name="year">
        /// The year of release, or 0 when unknown.
        /// </param>
        /// <param name="flags">
        /// Dump flags from the name such as <c>[!]</c> or <c>[a1]</c>, or empty.
        /// </param>
        /// <param name="singleFile">
        /// The one file this release is, or null when the release is a folder whose files are
        /// resolved later.
        /// </param>
        /// <param name="knownExtensions">
        /// The lowercase extensions, without the dot, of the media files this release holds; null
        /// when they are not known yet. See <see cref="KnownExtensions"/>.
        /// </param>
        public MediaCatalogueItem(string siteId, string root, string path, string title, string publisher, int year, string flags, MediaCatalogueFile? singleFile, string[]? knownExtensions)
            : this(siteId, root, path, title, publisher, year, flags, singleFile, knownExtensions, null)
        {
        }

        /// <summary>
        /// Creates a release entry whose media file types and cover picture are already known.
        /// </summary>
        /// <param name="siteId">
        /// The id of the site provider that listed it.
        /// </param>
        /// <param name="root">
        /// The site root it was found under, as declared on the machine.
        /// </param>
        /// <param name="path">
        /// The site-relative path the provider uses to fetch its files again.
        /// </param>
        /// <param name="title">
        /// The release title.
        /// </param>
        /// <param name="publisher">
        /// The publisher, or empty when unknown.
        /// </param>
        /// <param name="year">
        /// The year of release, or 0 when unknown.
        /// </param>
        /// <param name="flags">
        /// Dump flags from the name such as <c>[!]</c> or <c>[a1]</c>, or empty.
        /// </param>
        /// <param name="singleFile">
        /// The one file this release is, or null when its files are resolved later.
        /// </param>
        /// <param name="knownExtensions">
        /// The lowercase extensions of its media files, or null when not known yet.
        /// </param>
        /// <param name="cover">
        /// A screenshot or cover the listing already named, or null.
        /// </param>
        public MediaCatalogueItem(string siteId, string root, string path, string title, string publisher, int year, string flags, MediaCatalogueFile? singleFile, string[]? knownExtensions, MediaCatalogueFile? cover)
            : this(siteId, root, path, title, publisher, year, flags, singleFile, knownExtensions, cover, string.Empty)
        {
        }

        /// <summary>
        /// Creates a release entry with everything a listing can say about it, its category included.
        /// </summary>
        /// <param name="siteId">
        /// The id of the site provider that listed it.
        /// </param>
        /// <param name="root">
        /// The site root it was found under, as declared on the machine.
        /// </param>
        /// <param name="path">
        /// The site-relative path the provider uses to fetch its files again.
        /// </param>
        /// <param name="title">
        /// The release title.
        /// </param>
        /// <param name="publisher">
        /// The publisher, or empty when unknown.
        /// </param>
        /// <param name="year">
        /// The year of release, or 0 when unknown.
        /// </param>
        /// <param name="flags">
        /// Dump flags from the name such as <c>[!]</c> or <c>[a1]</c>, or empty.
        /// </param>
        /// <param name="singleFile">
        /// The one file this release is, or null when its files are resolved later.
        /// </param>
        /// <param name="knownExtensions">
        /// The lowercase extensions of its media files, or null when not known yet.
        /// </param>
        /// <param name="cover">
        /// A screenshot or cover the listing already named, or null.
        /// </param>
        /// <param name="category">
        /// What sort of software the site files it under, such as Games, Demos or Applications;
        /// empty when the site does not say. See <see cref="Category"/>.
        /// </param>
        public MediaCatalogueItem(string siteId, string root, string path, string title, string publisher, int year, string flags, MediaCatalogueFile? singleFile, string[]? knownExtensions, MediaCatalogueFile? cover, string category)
            : this(siteId, root, path, title, publisher, year, flags, singleFile, knownExtensions, cover, category, null)
        {
        }

        /// <summary>
        /// Creates a release entry with its listing and the details added to it afterwards.
        /// </summary>
        /// <param name="siteId">
        /// The id of the site provider that listed it.
        /// </param>
        /// <param name="root">
        /// The site root it was found under, as declared on the machine.
        /// </param>
        /// <param name="path">
        /// The site-relative path the provider uses to fetch its files again.
        /// </param>
        /// <param name="title">
        /// The release title.
        /// </param>
        /// <param name="publisher">
        /// The publisher, or empty when unknown.
        /// </param>
        /// <param name="year">
        /// The year of release, or 0 when unknown.
        /// </param>
        /// <param name="flags">
        /// Dump flags from the name such as <c>[!]</c> or <c>[a1]</c>, or empty.
        /// </param>
        /// <param name="singleFile">
        /// The one file this release is, or null when its files are resolved later.
        /// </param>
        /// <param name="knownExtensions">
        /// The lowercase extensions of its media files, or null when not known yet.
        /// </param>
        /// <param name="cover">
        /// A screenshot or cover the listing already named, or null.
        /// </param>
        /// <param name="category">
        /// What sort of software the site files it under; empty when the site does not say.
        /// </param>
        /// <param name="details">
        /// The model, CPU, rating and genres; null for <see cref="MediaReleaseDetails.None"/>.
        /// </param>
        public MediaCatalogueItem(string siteId, string root, string path, string title, string publisher, int year, string flags, MediaCatalogueFile? singleFile, string[]? knownExtensions, MediaCatalogueFile? cover, string category, MediaReleaseDetails? details)
        {
            SiteId = siteId ?? throw new ArgumentNullException(nameof(siteId));
            Root = root ?? throw new ArgumentNullException(nameof(root));
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Title = title ?? string.Empty;
            Publisher = publisher ?? string.Empty;
            Year = year;
            Flags = flags ?? string.Empty;
            SingleFile = singleFile;
            KnownExtensions = knownExtensions;
            Cover = cover;
            Category = category ?? string.Empty;
            Details = details ?? MediaReleaseDetails.None;
        }

        /// <summary>
        /// The id of the site provider that listed this release.
        /// </summary>
        public string SiteId { get; }

        /// <summary>
        /// The lowercase extensions, without the dot, of the media files this release holds, or
        /// null when nobody has looked yet.
        /// </summary>
        /// <remarks>
        /// This is what tells a host whether a release is a disk, a tape or a cartridge for the
        /// machine in front of it: the machine's own slots say which extensions are which kind.
        /// A search-style site gives the extensions in its search reply, so they are known at
        /// once. A folder-style site only knows them after its folder has been listed, which
        /// <see cref="IMediaCatalogueProvider.RecordExtensions"/> writes back into the index.
        /// An empty array means the folder was listed and holds nothing mountable. A release that
        /// is one zip has <c>zip</c> here; what is inside is known only after the download.
        /// </remarks>
        public string[]? KnownExtensions { get; }

        /// <summary>
        /// True once <see cref="KnownExtensions"/> has been filled in.
        /// </summary>
        public bool HasKnownExtensions => KnownExtensions != null;

        /// <summary>
        /// A screenshot or cover the site named in its listing, so a host can show it without
        /// resolving the release; null when the listing has none.
        /// </summary>
        public MediaCatalogueFile? Cover { get; }

        /// <summary>
        /// What sort of software the site files this release under, such as Games, Demos,
        /// Applications or Educational; empty when the site does not say.
        /// </summary>
        /// <remarks>
        /// Only what the site itself states: the Internet Archive sub-collection the item is in
        /// (<c>softwarelibrary_c64_games</c> gives Games), or a category folder on a folder site
        /// (World of Dragon's <c>CoCo_Disk_Demos</c> gives Disk Demos). Nothing is guessed from
        /// the title.
        /// </remarks>
        public string Category { get; }

        /// <summary>
        /// The machine model, CPU, rating and genres added after the listing; never null.
        /// </summary>
        public MediaReleaseDetails Details { get; }

        /// <summary>
        /// The site root it was found under, exactly as declared on the machine.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// The site-relative path the provider uses to fetch the release's files.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// The release title.
        /// </summary>
        public string Title { get; }

        /// <summary>
        /// The publisher, or empty when the site does not say.
        /// </summary>
        public string Publisher { get; }

        /// <summary>
        /// The year of release, or 0 when the site does not say.
        /// </summary>
        public int Year { get; }

        /// <summary>
        /// Dump flags from the name, such as <c>[!]</c> (verified good) or <c>[a1]</c> (alternate).
        /// </summary>
        public string Flags { get; }

        /// <summary>
        /// The one file this release is, when the site lists a file directly where a release
        /// folder would otherwise be. Null for a folder release.
        /// </summary>
        public MediaCatalogueFile? SingleFile { get; }

        /// <summary>
        /// True when this release is one file and needs no second request to list its files.
        /// </summary>
        public bool IsSingleFile => SingleFile != null;

        /// <summary>
        /// The same release with its media file types filled in.
        /// </summary>
        /// <param name="extensions">
        /// The lowercase extensions, without the dot.
        /// </param>
        /// <returns>
        /// A copy that carries <paramref name="extensions"/>.
        /// </returns>
        public MediaCatalogueItem WithExtensions(string[] extensions)
        {
            return new MediaCatalogueItem(SiteId, Root, Path, Title, Publisher, Year, Flags, SingleFile, extensions ?? Array.Empty<string>(), Cover, Category, Details);
        }

        /// <summary>
        /// The same release with other details.
        /// </summary>
        /// <param name="details">
        /// The model, CPU, rating and genres.
        /// </param>
        /// <returns>
        /// A copy that carries <paramref name="details"/>.
        /// </returns>
        public MediaCatalogueItem WithDetails(MediaReleaseDetails details)
        {
            return new MediaCatalogueItem(SiteId, Root, Path, Title, Publisher, Year, Flags, SingleFile, KnownExtensions, Cover, Category, details);
        }

        /// <summary>
        /// A one-line label for lists: title, year and publisher where known.
        /// </summary>
        /// <returns>
        /// The label.
        /// </returns>
        public string ToDisplayString()
        {
            string label = Title;
            if (Year > 0)
            {
                label += " (" + Year.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
            }
            if (Publisher.Length > 0)
            {
                label += " — " + Publisher;
            }
            return label;
        }
    }
}
