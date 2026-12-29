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
    /// cylinders, heads and sectors per track of the disk the guest will see, or only its number of
    /// sectors for a drive that has no other measure.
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
            SectorCount = (long)cylinders * heads * sectorsPerTrack;
            FileExtension = null;
        }

        /// <summary>
        /// Creates an entry for a drive that knows its disk only as a row of sectors (the CMD HD).
        /// </summary>
        /// <param name="id">
        /// The stable id a command names.
        /// </param>
        /// <param name="displayName">
        /// What a picker shows.
        /// </param>
        /// <param name="sectorCount">
        /// Sectors on the disk.
        /// </param>
        /// <param name="fileExtension">
        /// The only file name ending the drive takes, with its dot.
        /// </param>
        public StorageImageSize(string id, string displayName, long sectorCount, string fileExtension)
        {
            Id = id;
            DisplayName = displayName;
            Cylinders = 0;
            Heads = 0;
            SectorsPerTrack = 0;
            SectorCount = sectorCount;
            FileExtension = fileExtension;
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
        /// Gets whether the disk has cylinders, heads and sectors per track. Without them the three are 0.
        /// </summary>
        public bool HasGeometry => Cylinders > 0;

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
        /// Gets the number of sectors on the disk.
        /// </summary>
        public long SectorCount { get; }

        /// <summary>
        /// Gets the ending the name of the file must have, or null when the drive takes any.
        /// </summary>
        public string? FileExtension { get; }

        /// <summary>
        /// Gets the size of the disk in bytes.
        /// </summary>
        public long Bytes => SectorCount * SectorBytes;
    }
}
