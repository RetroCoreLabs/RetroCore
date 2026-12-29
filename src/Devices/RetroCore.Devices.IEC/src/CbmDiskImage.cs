//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// A CBM-format disk image — a <c>.d64</c> (1541, 35, 40 or 42 tracks) or a
    /// <c>.d71</c> (1571, 70 tracks, double-sided). Both store the directory and
    /// BAM on track 18, so the parsing is shared.
    /// </summary>
    /// <remarks>
    /// Layout per Peter Schepers' D64 documentation: variable sectors-per-track
    /// (21/19/18/17), the directory as a track/sector-linked chain starting from
    /// the pointer in the BAM sector (18/0), and 8 thirty-two-byte entries per
    /// directory sector. The filename is at entry offset 5 (16 bytes, <c>$A0</c>
    /// padded), the type at offset 2, and the block count at offsets 30-31.
    /// </remarks>
    public sealed partial class CbmDiskImage : CbmSectorDiskImage
    {
        private const int DirTrack = 18;        // BAM (18/0) + directory chain (from 18/1)
        private const int SecondBamTrack = 53;  // the 1571's bits for the second side (53/0)

        private readonly int _tracks;

        /// <summary>Parse a CBM disk image from its raw bytes.</summary>
        /// <param name="data">The <c>.d64</c> / <c>.d71</c> image bytes.</param>
        /// <param name="backingPath">
        /// Optional host file the image is read from; a successful <see cref="CbmSectorDiskImage.WriteFile"/>
        /// flushes the mutated image back to it. <c>null</c> keeps the image in memory only.
        /// </param>
        /// <exception cref="ArgumentException">The image size is not a recognised CBM geometry.</exception>
        public CbmDiskImage(byte[] data, string? backingPath = null)
            : base(data, backingPath)
        {
            _tracks = data.Length switch
            {
                174848 or 175531 => 35,   // 1541 35-track (optionally + error info)
                196608 or 197376 => 40,   // 1541 40-track
                205312 or 206114 => 42,   // 1541 42-track, as far as the head can go
                349696 or 351062 => 70,   // 1571 70-track double-sided
                _ => throw new ArgumentException($"Unrecognised CBM image size: {data.Length} bytes", nameof(data))
            };
        }

        /// <summary>True for a 70-track double-sided 1571 image.</summary>
        public bool IsDoubleSided => _tracks == 70;

        /// <summary>The number of tracks in this image (35 / 40 / 42 / 70).</summary>
        public int TrackCount => _tracks;

        /// <summary>
        /// Sectors per track for a CBM GCR disk (the 21/19/18/17 zone map). Public so the GCR
        /// track builder (the LLE drive) can lay out each track's sectors in physical order.
        /// </summary>
        /// <param name="track">1-based track number.</param>
        /// <returns>The number of 256-byte sectors on that track.</returns>
        public static int SectorsOnTrack(int track) => SectorsPerTrack(track);

        /// <summary>
        /// Copy one raw 256-byte sector (the on-disk image of track/sector, INCLUDING the
        /// 2-byte track/sector link in bytes 0-1) into <paramref name="destination"/>. This is
        /// the verbatim sector content the GCR encoder turns into a data block — it is NOT the
        /// de-linked file payload that <see cref="CbmSectorDiskImage.ReadFile"/> returns.
        /// </summary>
        /// <param name="track">1-based track number (1..<see cref="TrackCount"/>).</param>
        /// <param name="sector">0-based sector number on that track.</param>
        /// <param name="destination">Target span; must be at least 256 bytes.</param>
        /// <exception cref="System.ArgumentOutOfRangeException">The track/sector is outside the image geometry.</exception>
        /// <exception cref="System.ArgumentException"><paramref name="destination"/> is shorter than 256 bytes.</exception>
        public void ReadRawSector(int track, int sector, System.Span<byte> destination)
        {
            if (track < 1 || track > _tracks)
            {
                throw new System.ArgumentOutOfRangeException(nameof(track), track, "track outside image geometry");
            }
            if (sector < 0 || sector >= SectorsOnImageTrack(track))
            {
                throw new System.ArgumentOutOfRangeException(nameof(sector), sector, "sector outside track");
            }
            if (destination.Length < 256)
            {
                throw new System.ArgumentException("destination must be at least 256 bytes", nameof(destination));
            }
            int off = Offset(track, sector);
            // Copy verbatim — explicit loop (no LINQ/Array.Copy ceremony for a fixed 256-byte block).
            for (int i = 0; i < 256; i++)
            {
                destination[i] = Data[off + i];
            }
        }

        /// <summary>
        /// The two raw disk-ID bytes (BAM offset $A2/$A3 on track 18/0). The GCR sector header
        /// carries these as <c>id1</c>/<c>id2</c>, so the LLE drive's track builder needs the
        /// raw bytes (not the PETSCII-decoded string <see cref="DiskId"/> exposes).
        /// </summary>
        /// <param name="id1">Receives the first ID byte (BAM $A2).</param>
        /// <param name="id2">Receives the second ID byte (BAM $A3).</param>
        public void GetRawDiskId(out byte id1, out byte id2)
        {
            int bamBase = Offset(18, 0);
            id1 = Data[bamBase + 0xA2];
            id2 = Data[bamBase + 0xA3];
        }

        /// <inheritdoc/>
        public override string DiskName => PetsciiHelper.FromField(Data, Offset(DirTrack, 0) + 0x90, 16);

        /// <inheritdoc/>
        public override string DiskId => PetsciiHelper.FromField(Data, Offset(DirTrack, 0) + 0xA2, 2);

        /// <inheritdoc/>
        public override string DosType => PetsciiHelper.FromField(Data, Offset(DirTrack, 0) + 0xA5, 2);

        /// <inheritdoc/>
        protected override int DirectoryTrack => DirTrack;

        /// <inheritdoc/>
        protected override int FirstDirectorySector => 1;

        /// <inheritdoc/>
        protected override int DirectoryInterleave => 3;

        /// <inheritdoc/>
        protected override int ImageTracks => _tracks;

        /// <summary>
        /// The tracks the BAM covers: 35, or 70 on a disk that says it is two-sided (bit 7 of
        /// byte 3 of 18/0, which the 1571 ROM sets when it formats both sides). The tracks from
        /// 36 on of a 40-track 1541 disk are not in the BAM of the 1541 ROM.
        /// </summary>
        protected override int BamTracks => _tracks == 70 && (Data[Offset(DirTrack, 0) + 3] & 0x80) != 0 ? 70 : 35;

        /// <inheritdoc/>
        protected override int FreeCountOffset(int track)
        {
            // First side: 4 bytes a track from offset 4, the count first. Second side: the
            // counts alone from offset $DD.
            int bam = Offset(DirTrack, 0);
            return track <= 35 ? bam + 4 + (track - 1) * 4 : bam + 0xDD + (track - 36);
        }

        /// <inheritdoc/>
        protected override int BitmapOffset(int track)
        {
            return track <= 35 ? FreeCountOffset(track) + 1 : Offset(SecondBamTrack, 0) + (track - 36) * 3;
        }

        /// <inheritdoc/>
        protected override bool IsFileTrack(int track)
        {
            return track != DirTrack && track != SecondBamTrack;
        }

        /// <inheritdoc/>
        protected override void MarkSystemSectors(bool[] used)
        {
            used[Offset(DirTrack, 0) / SectorSize] = true;
            if (BamTracks == 70)
            {
                // The 1571 ROM keeps the whole of track 53 for itself (measured: count 0, no
                // free bits), though it uses only sector 0.
                for (int sector = 0; sector < SectorsOnImageTrack(SecondBamTrack); sector++)
                {
                    used[Offset(SecondBamTrack, sector) / SectorSize] = true;
                }
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The BAM and the directory sector are byte for byte what the 1541 ROM and the 1571 ROM
        /// in its two-sided mode write (measured 2026-12-28); a <c>.d71</c> image is always made
        /// two-sided. The other sectors are filled with 0, as the 1571 does; the 1541 leaves
        /// another fill there ($4B and $01), which no directory or BAM refers to. Tracks 36 and
        /// up of a 40-track image are left as they are: the ROM does not know them.
        /// </remarks>
        protected override void WriteEmptyDisk(string name, string id, bool wholeDisk)
        {
            bool twoSides = _tracks == 70;
            int tracks = twoSides ? 70 : 35;
            if (wholeDisk)
            {
                Array.Clear(Data, 0, Offset(tracks, SectorsOnImageTrack(tracks) - 1) + SectorSize);
            }

            int bam = Offset(DirTrack, 0);
            int directory = Offset(DirTrack, 1);
            Array.Clear(Data, bam, SectorSize);
            Array.Clear(Data, directory, SectorSize);
            Data[bam] = DirTrack;
            Data[bam + 1] = 1;
            Data[bam + 2] = 0x41;                           // the DOS version letter, A
            Data[bam + 3] = twoSides ? (byte)0x80 : (byte)0;
            for (int i = 0x90; i <= 0xAA; i++)
            {
                Data[bam + i] = PetsciiHelper.ShiftedSpace;
            }
            WriteName(bam + 0x90, name);
            Data[bam + 0xA2] = (byte)id[0];
            Data[bam + 0xA3] = (byte)id[1];
            Data[bam + 0xA5] = (byte)'2';
            Data[bam + 0xA6] = (byte)'A';
            Data[directory + 1] = 0xFF;
            if (twoSides)
            {
                Array.Clear(Data, Offset(SecondBamTrack, 0), SectorSize);
            }

            // An empty directory is there now, so this marks the rest of the disk free.
            RebuildFreeMap(out _, out _);
        }

        /// <inheritdoc/>
        protected override int Offset(int track, int sector)
        {
            int sectorsBefore = 0;
            for (int t = 1; t < track; t++)
            {
                sectorsBefore += SectorsOnImageTrack(t);
            }
            return (sectorsBefore + sector) * SectorSize;
        }

        private static int SectorsPerTrack(int track)
        {
            // Side 1 (tracks 1-35) and the mirrored side 2 (36-70) share the zone map.
            int t = track > 35 ? track - 35 : track;
            if (t <= 17)
            {
                return 21;
            }
            if (t <= 24)
            {
                return 19;
            }
            if (t <= 30)
            {
                return 18;
            }
            return 17;
        }
    }
}
