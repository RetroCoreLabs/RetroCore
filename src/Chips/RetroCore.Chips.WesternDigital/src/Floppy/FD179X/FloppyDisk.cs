//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.WesternDigital.Floppy.FD179X.FloppyFormats;

namespace RetroCore.Chips.WesternDigital.Floppy.FD179X
{
    /// <summary>
    /// A disk in a drive: the image file with its sectors, and the geometry that says where each one stands in it.
    /// </summary>
    /// <remarks>
    /// An image has the data of the sectors only, in the order track 0 side 0, track 0 side 1, track 1 side 0 and so on.
    /// What the file does not say itself comes from its name and its length (<see cref="AutoidentifyConfig"/>).
    /// </remarks>
    public class FloppyDisk
    {
        // The storage the image is on, and which unit of which controller it is there.
        internal BlockReadDelegate? read = null;
        internal BlockWriteDelegate? write = null;
        internal string controllerId = "";
        internal int unit = 0;

        /// <summary>
        /// The name of the image file.
        /// </summary>
        public string fileName = "";

        /// <summary>
        /// The file name extension with its dot, in capitals.
        /// </summary>
        public string extensionName = "";

        /// <summary>
        /// The length of the image file in bytes.
        /// </summary>
        public long fileSize = 0;

        /// <summary>
        /// Bytes in the file before the first sector.
        /// </summary>
        public int headerSize = 0;

        /// <summary>
        /// The number of the first sector of a track, 0 or 1 as a rule.
        /// </summary>
        public byte firstSectorId = 1;

        /// <summary>
        /// Whether the disk may not be written.
        /// </summary>
        public bool floppyWriteProtected = false;

        /// <summary>
        /// Whether the disk can be read and written. Without it the drive is not ready.
        /// </summary>
        public bool floppyReady = true;

        /// <summary>
        /// Tracks on a side.
        /// </summary>
        public byte actualTracks = 0;

        /// <summary>
        /// Sectors in a track.
        /// </summary>
        public byte actualSectors = 0;

        /// <summary>
        /// The number of the last side: 0 for a disk with one side, 1 for a disk with two.
        /// </summary>
        public byte actualSides = 0;

        /// <summary>
        /// Data bytes in a sector.
        /// </summary>
        public int actualSectorSize = 0;

        // Images that only their length tells apart. The sectors are numbered from 1.
        // The first four are disks of the TIKI-100. Its handbook ("Teknisk haandbok", section 3.6) has one side and 40
        // tracks, single or double density, and sectors of 128 or 512 bytes. No document found gives the sectors in a
        // track or the disks with two sides: those numbers are what the disks in use have.
        // 819200 bytes is the disk of the Commodore 1581 too, as its ROM lays it out: 80 tracks, 2 sides, 10 sectors of 512
        // bytes.
        private static readonly (int Length, byte Tracks, byte Sides, byte Sectors, int SectorSize)[] s_lengths =
        {
            (92160, 40, 1, 18, 128),
            (204800, 40, 1, 10, 512),
            (409600, 40, 2, 10, 512),
            (819200, 80, 2, 10, 512),
        };

        // Sectors in a track of the BBC Micro's two disk systems, both of 256 bytes and numbered from 0: 10 in the Disc
        // Filing System (BeebWiki, "Acorn DFS disc format", "Physical format"), 16 in the Advanced Disc Filing System
        // (Acorn, "Advanced Disc Filing System User Guide", page 16).
        private const int DfsSectors = 10;
        private const int AdfsSectors = 16;
        private const int BbcSectorSize = 256;

        // The disks of the Dragon and the Color Computer have 18 sectors of 256 bytes in a track.
        private const int DragonSectors = 18;
        private const int DragonSectorSize = 256;

        /// <summary>
        /// Reads from the image file. What lies behind its end reads as zeros.
        /// </summary>
        /// <param name="offset">
        /// Where to begin.
        /// </param>
        /// <param name="count">
        /// How many bytes to read.
        /// </param>
        /// <returns>
        /// Exactly that many bytes.
        /// </returns>
        internal byte[] ReadAt(long offset, int count)
        {
            byte[] bytes = read is null ? new byte[count] : read(controllerId, unit, offset, count);
            if (bytes.Length != count) Array.Resize(ref bytes, count);
            return bytes;
        }

        /// <summary>
        /// Writes to the image file.
        /// </summary>
        /// <param name="offset">
        /// Where to begin.
        /// </param>
        /// <param name="data">
        /// The bytes to write.
        /// </param>
        internal void WriteAt(long offset, byte[] data)
        {
            write?.Invoke(controllerId, unit, offset, data);
        }

        /// <summary>
        /// Whether the geometry is one that a controller can read.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when there are tracks and sectors, one or two sides, and sectors of 128, 256, 512 or 1024
        /// bytes (FD179X-02 data sheet, page 11, "Sector Length Table").
        /// </returns>
        public bool IsValid()
        {
            return actualTracks > 0
                && actualSectors > 0
                && actualSides <= 1
                && (actualSectorSize == 128 || actualSectorSize == 256 || actualSectorSize == 512 || actualSectorSize == 1024)
                && headerSize < fileSize;
        }

        /// <summary>
        /// Finds the geometry from the file name extension, the length of the file and what is in it.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when the geometry is known, <see langword="false"/> for a file that is no disk.
        /// </returns>
        public bool AutoidentifyConfig()
        {
            if (fileSize <= 0) return false;

            switch (extensionName)
            {
                case ".SSD":
                    return SetBbcRawConfig(DfsSectors, doubleSided: false);
                case ".DSD":
                    return SetBbcRawConfig(DfsSectors, doubleSided: true);
                case ".ADL":
                    return SetBbcRawConfig(AdfsSectors, doubleSided: true);
                case ".ADF":
                case ".ADM":
                    // One side has 40 or 80 tracks (the same guide, page 100, AFORM). More than that is a disk with two.
                    return SetBbcRawConfig(AdfsSectors, fileSize > MostTracks * AdfsSectors * BbcSectorSize);
                case ".ST":
                case ".MSA": // the Atari ST machine unpacks the file: these are plain sectors too
                    return SetAtariStConfig();
            }

            if (extensionName == ".VDK" && HasVdkMark()) return SetDragonDiskConfig();

            for (int i = 0; i < s_lengths.Length; i++)
            {
                if (s_lengths[i].Length != fileSize) continue;
                setConfig(s_lengths[i].Tracks, (byte)(s_lengths[i].Sides - 1), s_lengths[i].Sectors, s_lengths[i].SectorSize);
                return true;
            }

            switch (extensionName)
            {
                case ".DSK":
                case ".JVC":
                    return SetDragonDiskConfig();
                case ".IMG":
                    // A raw disk of a PC or an Atari ST: see SetAtariStConfig.
                    return SetAtariStConfig();
                default:
                    return false;
            }
        }

        // A file of a BBC Micro disk may stop before the end of the disk. CHOICE: a track it has a part of counts, and
        // the controller does not find the sectors that are missing. Less than one sector is no disk.
        private bool SetBbcRawConfig(int sectorsPerTrack, bool doubleSided)
        {
            int sides = doubleSided ? 2 : 1;
            long tracks = TracksIn(fileSize, sides * sectorsPerTrack * BbcSectorSize);
            if (fileSize < BbcSectorSize || tracks > MostTracks) return false;

            setConfig((byte)tracks, (byte)(sides - 1), (byte)sectorsPerTrack, BbcSectorSize);
            firstSectorId = 0;
            return true;
        }

        // Tracks a length reaches into.
        private static long TracksIn(long length, int trackLength) => (length + trackLength - 1) / trackLength;

        /// <summary>
        /// Finds the geometry of a raw Atari ST disk image (<c>.st</c> / <c>.img</c>) and sets it. Such a file is
        /// only the sectors of 512 bytes, in the order track 0 side 0, track 0 side 1, track 1 side 0 and so on.
        /// </summary>
        /// <remarks>
        /// The boot sector names the geometry in the same fields as on an IBM PC, each word with its low byte first
        /// (Atari ST Internals, Abacus 1985, XBIOS call 18 "protobt", pages 178-180; The Concise Atari ST Reference
        /// Guide, pages 2.32-2.33):
        ///  - 0Bh BPS, bytes in a sector: 512 in every format of the ST.
        ///  - 13h SEC, sectors on the whole disk.
        ///  - 18h SPT, sectors in a track.
        ///  - 1Ah SIDE, sides.
        ///
        /// A program that starts from the disk may have its own bytes in these places, so the fields count only
        /// when they agree with each other and with the size of the file:
        ///  - BPS is 512, there are one or two sides, and SEC is a whole number of tracks on those sides.
        ///  - the file is a whole number of such tracks too, as many as SEC says or up to
        ///    <see cref="ExtraTracks"/> more. Some disks are formatted further in than their boot sector says.
        ///
        /// When they do not count, the size decides (<see cref="FindAtariStGeometry"/>). A size that is no disk is
        /// refused.
        /// </remarks>
        /// <returns>
        /// <see langword="true"/> when the geometry is set.
        /// </returns>
        internal bool SetAtariStConfig()
        {
            const int sectorSize = 512;
            const int longestImage = 2 * (80 + ExtraTracks) * ExtraDensitySectors * sectorSize;
            if (fileSize <= 0 || fileSize % sectorSize != 0 || fileSize > longestImage) return false;

            int imageSectors = (int)(fileSize / sectorSize);
            int sides = 0, sectors = 0;
            if (read is not null)
            {
                ReadOnlySpan<byte> boot = ReadAt(0, sectorSize);
                int bytesPerSector = boot[0x0B] | (boot[0x0C] << 8);
                int diskSectors = boot[0x13] | (boot[0x14] << 8);
                int sectorsPerTrack = boot[0x18] | (boot[0x19] << 8);
                int sideCount = boot[0x1A] | (boot[0x1B] << 8);
                int cylinder = sectorsPerTrack * sideCount;
                if (bytesPerSector == sectorSize
                    && (sideCount == 1 || sideCount == 2)
                    && sectorsPerTrack >= 1 && sectorsPerTrack <= ExtraDensitySectors
                    && diskSectors > 0 && diskSectors % cylinder == 0
                    && imageSectors % cylinder == 0)
                {
                    int extra = (imageSectors - diskSectors) / cylinder;
                    if (imageSectors >= diskSectors && extra <= ExtraTracks && imageSectors / cylinder <= 80 + ExtraTracks)
                    {
                        sides = sideCount;
                        sectors = sectorsPerTrack;
                    }
                }
            }

            if (sides == 0 && !FindAtariStGeometry(imageSectors, out sides, out sectors)) return false;

            setConfig((byte)(imageSectors / (sides * sectors)), (byte)(sides - 1), (byte)sectors, sectorSize);
            return true;
        }

        // Tracks a disk may have behind its 40 or 80. No document gives a limit, only drives that can step further
        // in than the format goes; six is the choice here.
        private const int ExtraTracks = 6;

        // Most sectors of 512 bytes in a track. A turn of the disk is 200 ms, which is 6250 bytes at double density
        // (Western Digital WD177X data sheet, 250 kbit/s), 12500 at high and 25000 at extra density. A sector takes
        // 552 bytes when nothing but what the controller needs is left: 12 zeros, 3 sync bytes, the address mark, 4 bytes of
        // address and 2 of check sum; then 12 zeros, 3 sync bytes, the data mark, 512 bytes and 2 of check sum.
        private const int DoubleDensitySectors = 6250 / 552;
        private const int HighDensitySectors = 12500 / 552;
        private const int ExtraDensitySectors = 25000 / 552;

        /// <summary>
        /// Finds the geometry of a disk from its number of sectors alone.
        /// </summary>
        /// <remarks>
        /// Every geometry the size allows is looked at, and the first one in this order is taken:
        ///  - the lowest density: a size that fits on a double density disk, the disk of the ST, is one.
        ///  - 80 tracks or a few more, then 40 or a few more. The sizes of the 80-track disk with one side and the
        ///    40-track disk with two are the same (720 sectors, Atari ST Internals, page 179), and the drives of
        ///    the ST have 80 tracks.
        ///  - the fewest tracks.
        ///  - one side before two.
        /// Fewer than 8 sectors in a track are not looked for: 8 is the smallest number a PC format has.
        /// </remarks>
        /// <param name="imageSectors">
        /// The number of sectors in the file.
        /// </param>
        /// <param name="sides">
        /// The number of sides, 1 or 2, or 0 when no disk has this size.
        /// </param>
        /// <param name="sectors">
        /// The number of sectors in a track, or 0.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when a disk has this size.
        /// </returns>
        private static bool FindAtariStGeometry(int imageSectors, out int sides, out int sectors)
        {
            ReadOnlySpan<int> mostSectors = [DoubleDensitySectors, HighDensitySectors, ExtraDensitySectors];
            ReadOnlySpan<int> formatTracks = [80, 40];
            const int fewestSectors = 8;
            for (int density = 0; density < mostSectors.Length; density++)
            {
                for (int format = 0; format < formatTracks.Length; format++)
                {
                    for (int tracks = formatTracks[format]; tracks <= formatTracks[format] + ExtraTracks; tracks++)
                    {
                        for (sides = 1; sides <= 2; sides++)
                        {
                            sectors = imageSectors / (tracks * sides);
                            if (sectors * tracks * sides == imageSectors
                                && sectors >= fewestSectors && sectors <= mostSectors[density])
                            {
                                return true;
                            }
                        }
                    }
                }
            }

            sides = 0;
            sectors = 0;
            return false;
        }

        /// <summary>
        /// Finds the geometry of a disk image of the Dragon or the Color Computer: a file with a VDK header, one with a
        /// JVC header, or one with no header at all.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when the geometry is set.
        /// </returns>
        internal bool SetDragonDiskConfig()
        {
            if (HasVdkMark() && SetVdkConfig()) return true;

            DragonJVC header = new DragonJVC();
            byte[] start = read is null ? Array.Empty<byte>() : ReadAt(0, (int)Math.Min(fileSize, 256));
            if (!header.Initialize(start, fileSize)) return false;
            if (header.headerSize == 0 && SetOs9Config(start)) return true;

            int sectorSize = 128 << header.sectorSizeCode;
            long tracks = TracksIn(fileSize - header.headerSize, header.sideCount * header.sectorsPerTrack * sectorSize);
            if (tracks > byte.MaxValue) return false;

            setConfig((byte)tracks, (byte)(header.sideCount - 1), header.sectorsPerTrack, sectorSize);
            headerSize = header.headerSize;
            firstSectorId = header.firstSectorID;
            return true;
        }

        private bool HasVdkMark()
        {
            if (read is null || fileSize < 2) return false;
            byte[] mark = ReadAt(0, 2);
            return mark[0] == 'd' && mark[1] == 'k';
        }

        // The VDK header says how long it is and how many tracks and sides follow (the Dragon Archive, "Tape\Disk
        // Preservation", "VDK File Format"). The sectors are those of the Dragon: 18 of 256 bytes, from 1.
        private bool SetVdkConfig()
        {
            using MemoryStream stream = new MemoryStream(ReadAt(0, 256), writable: false);
            DragonVDK header = new DragonVDK();
            if (!header.Initialize(stream)
                || header.Number_of_tracks == 0
                || (header.Number_of_sides != 1 && header.Number_of_sides != 2)
                || header.Header_size >= fileSize)
            {
                return false;
            }

            setConfig(header.Number_of_tracks, (byte)(header.Number_of_sides - 1), DragonSectors, DragonSectorSize);
            headerSize = header.Header_size;
            floppyWriteProtected |= header.WriteProtected;
            return true;
        }

        /// <summary>
        /// Takes the geometry from the identification sector of an OS-9 disk, the first sector of the file.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Microware, "OS-9 System Programmer's Manual", section 6.1.1; the bits of DD.FMT are in Tandy's "OS-9 Technical
        /// Reference", page 5-16. Numbers have their high byte first:
        ///  - DD.TOT, 00h, 3 bytes: sectors on the disk.
        ///  - DD.TKS, 03h, 1 byte: sectors in a track.
        ///  - DD.FMT, 10h, 1 byte: bit 0 is set for two sides.
        ///  - DD.SPT, 11h, 2 bytes: sectors in a track.
        /// </para>
        /// <para>
        /// No document gives a mark by which to know such a sector. CHOICE: it is one when both numbers of sectors in a track
        /// are the same, DD.TOT is a whole number of tracks, and the file is not longer than that.
        /// </para>
        /// </remarks>
        /// <param name="sector">
        /// The first bytes of the file.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when it is an OS-9 disk and the geometry is set.
        /// </returns>
        private bool SetOs9Config(ReadOnlySpan<byte> sector)
        {
            if (sector.Length < 0x13) return false;

            int total = (sector[0] << 16) | (sector[1] << 8) | sector[2];
            int sectors = sector[3];
            int sides = (sector[0x10] & 1) + 1;
            if (sectors == 0 || sectors != ((sector[0x11] << 8) | sector[0x12])) return false;

            int cylinder = sectors * sides;
            if (total == 0 || total % cylinder != 0 || total / cylinder > byte.MaxValue
                || (long)total * DragonSectorSize < fileSize)
            {
                return false;
            }

            setConfig((byte)(total / cylinder), (byte)(sides - 1), (byte)sectors, DragonSectorSize);
            return true;
        }


        // Most tracks a raw disk of a drive with 80 tracks is taken to have.
        private const int MostTracks = 80 + ExtraTracks;

        // Sets a geometry with no header and the sectors numbered from 1. The number of sides is the last one's: 0 or 1.
        private void setConfig(byte tracks, byte sides, byte sectors, int sectorsize)
        {
            actualTracks = tracks;
            actualSides = sides;
            actualSectors = sectors;
            actualSectorSize = sectorsize;
            headerSize = 0;
            firstSectorId = 1;
        }
    }
}
