//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// A 1581 disk image (<c>.d81</c>) — an 800 KB double-sided 3.5" image.
    /// </summary>
    /// <remarks>
    /// Layout per Peter Schepers' D81 documentation (the 1581 counterpart of the
    /// D64 spec cited by <see cref="CbmDiskImage"/>):
    ///  - 80 tracks, a constant 40 sectors/track, 256 bytes/sector = 819,200 bytes.
    ///    An optional 3200-byte error-info map may follow (822,400 bytes total).
    ///  - The header, BAM and directory all live on track 40, sectors 0..n.
    ///  - The header sector (40/0) holds the first-directory-sector link at bytes
    ///    0-1, the 16-byte disk name at <c>$04</c>, the disk ID at <c>$16</c> and
    ///    the DOS type ("3D") at <c>$19</c>.
    ///  - The BAM spans two sectors: 40/1 covers tracks 1-40 and 40/2 covers
    ///    tracks 41-80. Each track entry is 6 bytes starting at offset <c>$10</c>,
    ///    the first byte being the free-sector count for that track.
    ///  - The directory is a track/sector-linked chain (normally from 40/3) of
    ///    8 thirty-two-byte entries per sector — byte-for-byte identical to the
    ///    1541 directory entry, so the entry parsing is shared in spirit with
    ///    <see cref="CbmDiskImage"/> (filename at offset 5, type at offset 2,
    ///    block count at offsets 30-31).
    /// </remarks>
    public sealed class D81DiskImage : CbmSectorDiskImage
    {
        // 1581 geometry: 80 tracks, constant 40 sectors/track, 256-byte sectors.
        private const int Tracks = 80;
        private const int SectorsPerTrack = 40;
        private const int ImageBytes = Tracks * SectorsPerTrack * SectorSize; // 819,200
        private const int DirTrack = 40;   // header / BAM / directory all live here

        /// <summary>Parse a 1581 disk image from its raw bytes.</summary>
        /// <param name="data">
        /// The <c>.d81</c> image bytes (819,200, or 822,400 with the trailing error map).
        /// </param>
        /// <param name="backingPath">
        /// Optional host file the image is read from; a successful <see cref="CbmSectorDiskImage.WriteFile"/>
        /// flushes the mutated image back to it. <c>null</c> keeps the image in memory only.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="data"/> is not a recognised 1581 image size.
        /// </exception>
        public D81DiskImage(byte[] data, string? backingPath = null)
            : base(data, backingPath)
        {
            if (data.Length != ImageBytes && data.Length != ImageBytes + Tracks * SectorsPerTrack)
            {
                throw new ArgumentException($"Unrecognised 1581 (.d81) image size: {data.Length} bytes", nameof(data));
            }
        }

        /// <summary>True for an image carrying the trailing error-info map.</summary>
        public bool HasErrorInfo => Data.Length == ImageBytes + Tracks * SectorsPerTrack;

        /// <inheritdoc/>
        public override string DiskName => PetsciiHelper.FromField(Data, Offset(DirTrack, 0) + 0x04, 16);

        /// <inheritdoc/>
        public override string DiskId => PetsciiHelper.FromField(Data, Offset(DirTrack, 0) + 0x16, 2);

        /// <inheritdoc/>
        public override string DosType => PetsciiHelper.FromField(Data, Offset(DirTrack, 0) + 0x19, 2);

        /// <summary>
        /// True when the image comes from a file that is marked read-only on the host: a drive
        /// must treat the disk as write protected, as a write could not reach the file.
        /// </summary>
        public override bool IsReadOnly => HostImageFile.IsMarkedReadOnly(BackingPath);

        /// <inheritdoc/>
        protected override int DirectoryTrack => DirTrack;

        /// <inheritdoc/>
        protected override int FirstDirectorySector => 3;

        /// <inheritdoc/>
        protected override int DirectoryInterleave => 1;

        /// <inheritdoc/>
        protected override int ImageTracks => Tracks;

        /// <inheritdoc/>
        protected override int BamTracks => Tracks;

        /// <inheritdoc/>
        public override int SectorsOnImageTrack(int track) => SectorsPerTrack;

        /// <inheritdoc/>
        protected override int FreeCountOffset(int track)
        {
            // 40/1 holds tracks 1-40 and 40/2 tracks 41-80: 6 bytes a track from offset $10,
            // the count first and then 5 bytes with the bits.
            return track <= 40
                ? Offset(DirTrack, 1) + 0x10 + (track - 1) * 6
                : Offset(DirTrack, 2) + 0x10 + (track - 41) * 6;
        }

        /// <inheritdoc/>
        protected override int BitmapOffset(int track) => FreeCountOffset(track) + 1;

        /// <inheritdoc/>
        protected override bool IsFileTrack(int track) => track != DirTrack;

        /// <inheritdoc/>
        protected override void MarkSystemSectors(bool[] used)
        {
            // The header and the two BAM sectors.
            for (int sector = 0; sector < 3; sector++)
            {
                used[Offset(DirTrack, sector) / SectorSize] = true;
            }
        }

        /// <inheritdoc/>
        protected override void WriteEmptyDisk(string name, string id, bool wholeDisk)
        {
            // The one place that knows what the 1581 ROM writes (compared with it byte by byte).
            byte[] empty = Lle.D81PhysicalDisk.NewFormattedImage(name, id);
            if (wholeDisk)
            {
                Array.Copy(empty, Data, ImageBytes);
                return;
            }
            // Without an ID only the header, the BAM and the first directory sector are new.
            int start = Offset(DirTrack, 0);
            Array.Copy(empty, start, Data, start, 4 * SectorSize);
        }

        /// <inheritdoc/>
        protected override int Offset(int track, int sector)
        {
            return ((track - 1) * SectorsPerTrack + sector) * SectorSize;
        }
    }
}
