//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Media.Catalogue.Ratings
{
    /// <summary>
    /// What one call to fetch a ratings database did.
    /// </summary>
    public enum MediaRatingsFetchResult
    {
        /// <summary>
        /// Fetched and imported.
        /// </summary>
        Imported,

        /// <summary>
        /// Not fetched: the copy is new enough, or the last failure is too recent to try again.
        /// </summary>
        NotDue,

        /// <summary>
        /// Not fetched: the metadata names no such database, gives it no download link, switches
        /// its fetching off, or the catalogue has no cache folder or transport.
        /// </summary>
        Off,

        /// <summary>
        /// Not fetched: another fetch of the same database is running.
        /// </summary>
        Busy,

        /// <summary>
        /// Tried and failed; the reason is in the activity log and the state file.
        /// </summary>
        Failed,
    }
}
