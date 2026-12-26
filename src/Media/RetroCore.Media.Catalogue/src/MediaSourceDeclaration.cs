//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// One web archive a machine's software is fetched from: the site, the place inside it where
    /// this machine's software lives, and the extra values the site's shape needs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ronny, 2026-10-31: the site links "move into shipped JSON". They were
    /// <c>[OnlineMediaSource]</c> attributes on the machine classes; they are now entries in the
    /// catalogue package's <c>Sources/online-sources.json</c> (<see cref="ShippedOnlineSources"/>)
    /// and the user's <c>Media/online-sources.json</c> (<see cref="OnlineSourcesFile"/>). A machine
    /// package no longer says anything about websites.
    /// </para>
    /// <para>
    /// The <see cref="Root"/> is read by the provider that owns <see cref="SiteId"/>: a folder path
    /// for a directory archive (<c>downloads/Software/Dragon</c>), a query part for a search
    /// archive (<c>collection:softwarelibrary_mac</c>).
    /// </para>
    /// </remarks>
    public sealed class MediaSourceDeclaration
    {
        private static readonly IReadOnlyDictionary<string, string> s_noParameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Creates a declaration without extra values.
        /// </summary>
        /// <param name="siteId">
        /// The site provider's id, such as <c>worldofdragon</c>; compared without regard to case.
        /// </param>
        /// <param name="root">
        /// Where this machine's software lives inside the site.
        /// </param>
        /// <param name="description">
        /// A short note shown next to the site.
        /// </param>
        public MediaSourceDeclaration(string siteId, string root, string description)
            : this(siteId, root, description, null, string.Empty)
        {
        }

        /// <summary>
        /// Creates a declaration.
        /// </summary>
        /// <param name="siteId">
        /// The site provider's id, such as <c>worldofdragon</c>; compared without regard to case.
        /// </param>
        /// <param name="root">
        /// Where this machine's software lives inside the site.
        /// </param>
        /// <param name="description">
        /// A short note shown next to the site.
        /// </param>
        /// <param name="parameters">
        /// The extra values the site's shape needs (a folder index's <c>index</c>, Demozoo's
        /// <c>apikey</c>); null or empty for most sites.
        /// </param>
        /// <param name="about">
        /// Why the source is there and what was measured about it; shown nowhere, kept for the reader.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="siteId"/> or <paramref name="root"/> is empty.
        /// </exception>
        public MediaSourceDeclaration(string siteId, string root, string description, IReadOnlyDictionary<string, string>? parameters, string about)
        {
            if (string.IsNullOrWhiteSpace(siteId))
            {
                throw new ArgumentException("A source needs a site id.", nameof(siteId));
            }
            if (string.IsNullOrWhiteSpace(root))
            {
                throw new ArgumentException("A source needs a root.", nameof(root));
            }
            SiteId = siteId;
            Root = root;
            Description = description ?? string.Empty;
            About = about ?? string.Empty;
            if (parameters == null || parameters.Count == 0)
            {
                Parameters = s_noParameters;
            }
            else
            {
                // Copied, so a caller changing its dictionary later cannot change a declaration.
                Dictionary<string, string> copy = new Dictionary<string, string>(parameters.Count, StringComparer.OrdinalIgnoreCase);
                IEnumerator<KeyValuePair<string, string>> e = parameters.GetEnumerator();
                while (e.MoveNext())
                {
                    copy[e.Current.Key] = e.Current.Value ?? string.Empty;
                }
                Parameters = copy;
            }
        }

        /// <summary>
        /// The site provider's id.
        /// </summary>
        public string SiteId { get; }

        /// <summary>
        /// Where this machine's software lives inside the site.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// A short note shown next to the site in the host's windows.
        /// </summary>
        public string Description { get; }

        /// <summary>
        /// The extra values the site's shape needs, by name, compared without regard to case.
        /// </summary>
        public IReadOnlyDictionary<string, string> Parameters { get; }

        /// <summary>
        /// Why the source is there and what was measured about it, as the JSON's <c>about</c> says.
        /// </summary>
        public string About { get; }

        /// <summary>
        /// The same source with more extra values; a new value replaces one of the same name.
        /// </summary>
        /// <param name="more">
        /// The values to add.
        /// </param>
        /// <returns>
        /// A new declaration, or this one when <paramref name="more"/> is empty.
        /// </returns>
        public MediaSourceDeclaration WithParameters(IReadOnlyDictionary<string, string> more)
        {
            if (more == null || more.Count == 0)
            {
                return this;
            }
            Dictionary<string, string> merged = new Dictionary<string, string>(Parameters.Count + more.Count, StringComparer.OrdinalIgnoreCase);
            IEnumerator<KeyValuePair<string, string>> mine = Parameters.GetEnumerator();
            while (mine.MoveNext())
            {
                merged[mine.Current.Key] = mine.Current.Value;
            }
            IEnumerator<KeyValuePair<string, string>> theirs = more.GetEnumerator();
            while (theirs.MoveNext())
            {
                merged[theirs.Current.Key] = theirs.Current.Value;
            }
            return new MediaSourceDeclaration(SiteId, Root, Description, merged, About);
        }

        /// <summary>
        /// True when this is the same site and root, ignoring case in the site id.
        /// </summary>
        /// <param name="siteId">
        /// The site id.
        /// </param>
        /// <param name="root">
        /// The root.
        /// </param>
        /// <returns>
        /// True on a match.
        /// </returns>
        public bool SameSource(string siteId, string root)
        {
            return string.Equals(SiteId, siteId, StringComparison.OrdinalIgnoreCase) && string.Equals(Root, root, StringComparison.Ordinal);
        }
    }
}
