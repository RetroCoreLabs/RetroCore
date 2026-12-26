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
    /// What building the indexes for one machine did, as <see cref="MediaCataloguePack.BuildIndexes(MediaCatalogueRegistry, IReadOnlyList{string})"/> reports it.
    /// </summary>
    public sealed class MediaCataloguePackMachine
    {
        /// <summary>
        /// Creates the report.
        /// </summary>
        /// <param name="machineId">
        /// The machine's id.
        /// </param>
        /// <param name="sites">
        /// The sites it declares.
        /// </param>
        /// <param name="indexedSites">
        /// How many of them keep an index (the others are searched live and have nothing to pack).
        /// </param>
        /// <param name="failures">
        /// The sites that failed, as activity lines.
        /// </param>
        /// <param name="elapsed">
        /// How long it took.
        /// </param>
        public MediaCataloguePackMachine(string machineId, int sites, int indexedSites, List<MediaCatalogueActivity> failures, TimeSpan elapsed)
        {
            MachineId = machineId ?? throw new ArgumentNullException(nameof(machineId));
            Sites = sites;
            IndexedSites = indexedSites;
            Failures = failures ?? new List<MediaCatalogueActivity>();
            Elapsed = elapsed;
        }

        /// <summary>
        /// The machine's id.
        /// </summary>
        public string MachineId { get; }

        /// <summary>
        /// The sites it declares.
        /// </summary>
        public int Sites { get; }

        /// <summary>
        /// How many of them keep an index.
        /// </summary>
        public int IndexedSites { get; }

        /// <summary>
        /// The sites that failed.
        /// </summary>
        public List<MediaCatalogueActivity> Failures { get; }

        /// <summary>
        /// How long it took.
        /// </summary>
        public TimeSpan Elapsed { get; }
    }
}
