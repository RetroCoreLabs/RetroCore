//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// One place a machine's software can be fetched from: a site provider paired with the root the
    /// shipped list or the user's file gives the machine on it.
    /// </summary>
    public sealed class MediaCatalogueSource
    {
        /// <summary>
        /// Pairs a provider with a declared root.
        /// </summary>
        /// <param name="provider">The site provider.</param>
        /// <param name="declaration">The shipped declaration for this root.</param>
        public MediaCatalogueSource(IMediaCatalogueProvider provider, MediaSourceDeclaration declaration)
            : this(provider, declaration, MediaCatalogueSourceOrigin.BuiltIn)
        {
        }

        /// <summary>
        /// Creates a source and says where it came from.
        /// </summary>
        /// <param name="provider">The site provider.</param>
        /// <param name="declaration">The shipped declaration, or one built from the user's file.</param>
        /// <param name="origin">Shipped with the program, or added in the user's sources file.</param>
        public MediaCatalogueSource(IMediaCatalogueProvider provider, MediaSourceDeclaration declaration, MediaCatalogueSourceOrigin origin)
        {
            Provider = provider ?? throw new ArgumentNullException(nameof(provider));
            Declaration = declaration ?? throw new ArgumentNullException(nameof(declaration));
            Origin = origin;
            Parameters = declaration.Parameters;
        }

        /// <summary>
        /// Shipped with the program (<see cref="ShippedOnlineSources"/>), or added in the user's <c>online-sources.json</c>.
        /// </summary>
        public MediaCatalogueSourceOrigin Origin { get; }

        /// <summary>
        /// The site provider.
        /// </summary>
        public IMediaCatalogueProvider Provider { get; }

        /// <summary>
        /// The declaration for this root.
        /// </summary>
        public MediaSourceDeclaration Declaration { get; }

        /// <summary>
        /// The root inside the site, as declared.
        /// </summary>
        public string Root => Declaration.Root;

        /// <summary>
        /// The extra values the declaration carries for the shape, by name; empty for most sites.
        /// </summary>
        public IReadOnlyDictionary<string, string> Parameters { get; }

        /// <summary>
        /// The site id, as the machine or the user's file named it.
        /// </summary>
        public string SiteId => Declaration.SiteId;

        /// <summary>
        /// A one-line label: the site name and the description when the machine gave one.
        /// </summary>
        /// <returns>The label.</returns>
        public string ToDisplayString()
        {
            return Declaration.Description.Length > 0
                ? Provider.DisplayName + " — " + Declaration.Description
                : Provider.DisplayName;
        }
    }
}
