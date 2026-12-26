//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// One drive a unit of a <see cref="StorageDeviceType"/> can be: the identity the guest sees
    /// (vendor, product, geometry, protocol quirks), as opposed to the media that goes into it.
    /// </summary>
    /// <remarks>
    /// A floppy drive is one fixed thing, but a SCSI target can be any of many drive models, and the
    /// PROM and the OS behave differently depending on which one answers. The id is what a mount
    /// names and what the host persists; the machine maps it to its own configuration (for SCSI, a
    /// preset name).
    /// </remarks>
    public readonly struct StorageDriveModel
    {
        /// <summary>
        /// Creates a drive model entry.
        /// </summary>
        /// <param name="id">
        /// The stable id a mount names and the host persists.
        /// </param>
        /// <param name="displayName">
        /// What a picker shows.
        /// </param>
        /// <param name="description">
        /// A line about the drive for a tooltip, or an empty string.
        /// </param>
        public StorageDriveModel(string id, string displayName, string description)
        {
            Id = id;
            DisplayName = displayName;
            Description = description;
        }

        /// <summary>
        /// Gets the stable id a mount names and the host persists.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets what a picker shows.
        /// </summary>
        public string DisplayName { get; }

        /// <summary>
        /// Gets a line about the drive for a tooltip, or an empty string.
        /// </summary>
        public string Description { get; }
    }
}
