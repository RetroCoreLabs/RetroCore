//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Tests.Fakes
{
    /// <summary>
    /// A site that answers what the test tells it to: a fixed list of releases, or a failure.
    /// </summary>
    public sealed class ScriptedProvider : IMediaCatalogueProvider
    {
        private readonly string _id;

        /// <summary>
        /// Creates the site.
        /// </summary>
        /// <param name="id">
        /// Its site id.
        /// </param>
        public ScriptedProvider(string id)
        {
            _id = id;
        }

        /// <summary>
        /// When set, every search, index build and update check throws this.
        /// </summary>
        public Exception? Failure { get; set; }

        /// <summary>
        /// The releases a search or an index build gives.
        /// </summary>
        public MediaCatalogueItem[] Items { get; set; } = Array.Empty<MediaCatalogueItem>();

        /// <summary>
        /// How many times a search, an index build or an update check was asked for.
        /// </summary>
        public int Calls { get; private set; }

        /// <inheritdoc />
        public string SiteId => _id;

        /// <inheritdoc />
        public string DisplayName => "Scripted " + _id;

        /// <inheritdoc />
        public string HomePage => string.Empty;

        /// <inheritdoc />
        public MediaCatalogueCapabilities Capabilities => MediaCatalogueCapabilities.Search | MediaCatalogueCapabilities.Indexed;

        /// <inheritdoc />
        public void UseParameters(string root, IReadOnlyDictionary<string, string> parameters)
        {
        }

        /// <inheritdoc />
        public MediaCatalogueFolder Browse(string root, string path)
        {
            throw new NotSupportedException();
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] Search(string root, MediaCatalogueQuery query, MediaCatalogueProgress? progress)
        {
            Calls++;
            progress?.Invoke("Searching " + _id, 0, 1);
            if (Failure != null)
            {
                throw Failure;
            }
            return Items;
        }

        /// <inheritdoc />
        public MediaCatalogueRelease ResolveFiles(MediaCatalogueItem item)
        {
            if (Failure != null)
            {
                throw Failure;
            }
            return new MediaCatalogueRelease(item, Array.Empty<MediaCatalogueFile>(), Array.Empty<MediaCatalogueFile>());
        }

        /// <inheritdoc />
        public void Download(MediaCatalogueFile file, string destinationPath, MediaCatalogueProgress? progress)
        {
            throw new NotSupportedException();
        }

        /// <inheritdoc />
        public void BuildIndex(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            Calls++;
            progress?.Invoke("Listing " + _id + " page 1", 1, 2);
            progress?.Invoke("Listing " + _id + " page 1", 1, 2);
            progress?.Invoke("Listing " + _id + " page 2", 2, 2);
            if (Failure != null)
            {
                throw Failure;
            }
            partial?.Invoke(Items);
        }

        /// <inheritdoc />
        public void InvalidateIndex(string root)
        {
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] UntypedItems(string root)
        {
            return Array.Empty<MediaCatalogueItem>();
        }

        /// <inheritdoc />
        public void RecordExtensions(MediaCatalogueItem item, string[] extensions)
        {
        }

        /// <inheritdoc />
        public int CheckForUpdates(string root, bool deep, MediaCatalogueProgress? progress)
        {
            Calls++;
            if (Failure != null)
            {
                throw Failure;
            }
            return Items.Length;
        }

        /// <inheritdoc />
        public DateTime? IndexCheckedAtUtc(string root)
        {
            return null;
        }
    }
}
