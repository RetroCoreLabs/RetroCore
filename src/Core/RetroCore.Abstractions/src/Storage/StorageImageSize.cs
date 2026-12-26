//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// One size of new, empty disk image a drive offers: an id, a name for a picker, and the exact
    /// cylinders, heads and sectors per track of the disk the guest will see.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A new image file is created at this size and never changes size afterwards. The PC/AT, for
    /// one, offers the drive types of the BIOS it has loaded, so that a new disk is exactly one drive
    /// type and the BIOS sees all of it.
    /// </para>
    /// <para>
    /// Sectors are 512 bytes.
    /// </para>
    /// </remarks>
    public readonly struct StorageImageSize
    {
        /// <summary>
        /// Sector size of every image size, in bytes.
        /// </summary>
        public const int SectorBytes = 512;

        /// <summary>
        /// Creates an image size entry.
        /// </summary>
        /// <param name="id">
        /// The stable id a command names (for the PC/AT, the drive type number).
        /// </param>
        /// <param name="displayName">
        /// What a picker shows.
        /// </param>
        /// <param name="cylinders">
        /// Cylinders.
        /// </param>
        /// <param name="heads">
        /// Heads.
        /// </param>
        /// <param name="sectorsPerTrack">
        /// Sectors per track.
        /// </param>
        public StorageImageSize(string id, string displayName, int cylinders, int heads, int sectorsPerTrack)
        {
            Id = id;
            DisplayName = displayName;
            Cylinders = cylinders;
            Heads = heads;
            SectorsPerTrack = sectorsPerTrack;
        }

        /// <summary>
        /// Gets the stable id a command names.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets what a picker shows.
        /// </summary>
        public string DisplayName { get; }

        /// <summary>
        /// Gets the cylinders.
        /// </summary>
        public int Cylinders { get; }

        /// <summary>
        /// Gets the heads.
        /// </summary>
        public int Heads { get; }

        /// <summary>
        /// Gets the sectors per track.
        /// </summary>
        public int SectorsPerTrack { get; }

        /// <summary>
        /// Gets the size of the disk in bytes: cylinders times heads times sectors per track times 512.
        /// </summary>
        public long Bytes => (long)Cylinders * Heads * SectorsPerTrack * SectorBytes;
    }
}
