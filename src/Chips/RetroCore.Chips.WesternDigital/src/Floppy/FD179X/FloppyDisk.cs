//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.WesternDigital.Floppy.FD179X.FloppyFormats;
using RetroCore.Common;

namespace RetroCore.Chips.WesternDigital.Floppy.FD179X
{



    /// <summary>
    /// Mounted floppy-image descriptor — holds the image stream, geometry
    /// (tracks / sides / sectors-per-track / sector size), write-protect flag and
    /// detected format. <see cref="AutoidentifyConfig"/> inspects the file header
    /// and extension to pick DragonJVC / DragonVDK / raw layouts.
    /// </summary>
    public class FloppyDisk
    {
        // Block-device access — set when the floppy is inserted on a mounted unit.
        // The disk pulls/pushes sectors through the controller's StorageManager
        // callbacks by (controllerId, unit); it does NOT hold a Stream.
        internal BlockReadDelegate? read;
        internal BlockWriteDelegate? write;
        internal string controllerId = string.Empty;
        internal int unit;

        /// <summary>Read <paramref name="count"/> bytes at <paramref name="offset"/> from the mounted unit via the controller's block-read callback.</summary>
        internal byte[] ReadAt(long offset, int count) => read!(controllerId, unit, offset, count);

        /// <summary>Write <paramref name="data"/> at <paramref name="offset"/> to the mounted unit via the controller's block-write callback.</summary>
        internal void WriteAt(long offset, byte[] data) => write!(controllerId, unit, offset, data);

        /// <summary>
        /// What is the actual name on disk for this file
        /// </summary>
        public string fileName = string.Empty;

        /// <summary>
        /// What is the EXTENSION of the file name. Used to automatic detect floppy type
        /// </summary>
        public string extensionName = string.Empty;

        /// <summary>
        /// What is the file size on disk
        /// </summary>
        public long fileSize;

        /// <summary>
        /// Is there a header on the file that includes information of the disk, and that we must offset when reading disk data ?
        /// </summary>
        public int headerSize = 0;

        /// <summary>
        /// The sector ID of the first sector on a track. Most formats (Dragon, CP/M,
        /// Atari ST) number sectors 1..N; BBC DFS / ADFS number them 0..N-1, so the
        /// BBC format parsers set this to 0.
        /// </summary>
        public byte firstSectorId = 1;

        /// <summary>
        /// Is the floppy write protected
        /// </summary>
        public bool floppyWriteProtected;

        /// <summary>
        /// Is there a floppy inserted ?
        /// Can be set to false, which will make reading/writing fail with NOT_READY error
        /// </summary>
        public bool floppyReady = true;

        /// <summary>
        /// Actual number of tracks on this floppy image
        /// </summary>
        public byte actualTracks;

        /// <summary>
        /// Actual number of sectors on this floppy image
        /// </summary>
        public byte actualSectors;      /* sektorer pr spor */

        /// <summary>
        /// Actual number of sides on this floppy image
        /// 0 = single side, 1 = double sided
        /// </summary>
        public byte actualSides;

        /// <summary>
        /// Actual sector Size on this floppy image (in bytes)
        /// </summary>
        public int actualSectorSize;


        /// <summary>
        /// Validate that the input variables are correct
        /// </summary>
        /// <returns></returns>
        public bool IsValid()
        {
            if (read is null) return false;

            return true;
        }


        /// <summary>
        /// Will try to automatically identify the floppydisk configuration
        /// </summary>
        /// <returns></returns>
        public bool AutoidentifyConfig()
        {
            if (fileSize <= 0) return false;

            // BBC Micro raw sector images are detected by EXTENSION first — their
            // sizes (e.g. an 80-track .ssd = 204800 bytes) can collide with the
            // generic CP/M size table below, so the authoritative extension wins.
            // DFS: 256-byte sectors, 10/track, sector IDs 0..9 (.ssd single-sided,
            // .dsd double-sided track-interleaved). ADFS: 256-byte sectors, 16/track
            // (.adf single, .adl/.adm double).
            if ((extensionName == ".SSD") || (extensionName == ".DSD"))
            {
                return SetBbcRawConfig(sectorsPerTrack: 10, doubleSided: extensionName == ".DSD");
            }
            if ((extensionName == ".ADF") || (extensionName == ".ADL") || (extensionName == ".ADM"))
            {
                return SetBbcRawConfig(sectorsPerTrack: 16, doubleSided: extensionName != ".ADF");
            }

            // Detect default disk sizes (normally CP/M disks)
            switch (fileSize)
            {
                case 40 * 1 * 18 * 128:
                    setConfig(40, 0, 18, 128);
                    return true;
                case 40 * 1 * 10 * 512:
                    setConfig(40, 0, 10, 512);
                    return true;
                case 40 * 2 * 10 * 512:
                    setConfig(40, 1, 10, 512);
                    return true;
                case 80 * 2 * 10 * 512:
                    setConfig(80, 1, 10, 512);
                    return true;
            }


            // Detect special extensions ?
            if ((extensionName == ".DSK") || (extensionName == ".JVC") || (extensionName == ".VDK") || (extensionName == ".DMK"))
            {
                return SetDragonDiskConfig();
            }

            // Atari ST raw sector images (.st / .img): the geometry comes from the boot sector, or from
            // the size of the file (see SetAtariStConfig).
            if ((extensionName == ".ST") || (extensionName == ".IMG"))
            {
                return SetAtariStConfig();
            }

            // An .msa file is packed. The Atari ST machine mounts it unpacked, so the bytes here are the
            // sectors; a file that still starts with the mark of the form (0E0Fh) was mounted as it is.
            if (extensionName == ".MSA")
            {
                if (read is null || fileSize < 2) return false;
                byte[] start = ReadAt(0, 2);
                return (start[0] != 0x0E || start[1] != 0x0F) && SetAtariStConfig();
            }

            return false;
        }

        /// <summary>
        /// Configure a BBC raw sector image (DFS / ADFS): fixed 256-byte sectors,
        /// 0-based sector IDs, track count inferred from the file size.
        /// </summary>
        /// <param name="sectorsPerTrack">10 for DFS, 16 for ADFS.</param>
        /// <param name="doubleSided">True for a double-sided image (.dsd / .adl).</param>
        private bool SetBbcRawConfig(int sectorsPerTrack, bool doubleSided)
        {
            const int sectorSize = 256;
            int sidesCount = doubleSided ? 2 : 1;
            long perTrack = (long)sectorsPerTrack * sectorSize * sidesCount;
            if (perTrack <= 0) return false;

            long tracks = fileSize / perTrack;
            if (tracks <= 0 || tracks > 90) return false;

            firstSectorId = 0;   // BBC sectors are numbered from 0
            setConfig((byte)tracks, (byte)(sidesCount - 1), (byte)sectorsPerTrack, sectorSize);
            return true;
        }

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


        internal bool SetDragonDiskConfig()
        {

            // Default values				
            byte sectorsPerTrack = 18; // Sectors pr Track => Default 18										   
            byte trackCount = 35; // Tracks pr floppy => default =35
            int sectorSize = 128; // bytes pr sector => default = 128 

            try
            {
                // Read the on-disk header region via the block-read callback into a
                // transient buffer; the format parsers consume it as a stream.
                if (read is null) return false;
                int hdrLen = (int)Math.Min(fileSize, 4096);
                byte[] hdrBuf = ReadAt(0, hdrLen);

                if ((extensionName == ".DSK") || (extensionName == ".JVC"))
                {

                    DragonJVC hdr = new();

                    // The header length comes from the size of the whole file (see DragonJVC.Initialize). It used to be
                    // worked out from the 4 KB buffer, which is always a multiple of 256 long, so a header was never seen.
                    if (hdr.Initialize(hdrBuf, fileSize))
                    {
                        headerSize = hdr.headerSize;
                        sectorsPerTrack = hdr.sectorsPerTrack;
                        firstSectorId = hdr.firstSectorID;
                        sectorSize = 128 << hdr.sectorSizeCode;
                        if (sectorsPerTrack == 0 || hdr.sideCount == 0 || hdr.sideCount > 2) return false;

                        // A headerless image (file size a whole number of 256-byte
                        // sectors) says nothing about sides, so the JVC default of one
                        // side applies. An OS-9 disk records its own geometry in its
                        // identification sector, so when LSN 0 is one, use it: a
                        // double-sided 40-track NitrOS-9 boot floppy otherwise reads as
                        // 80 tracks on one side, and track 34 side 0 (where Disk BASIC's
                        // DOS command looks for the kernel) lands on the wrong bytes.
                        // DragonJVC.Initialize does this check (DD.TOT, DD.TKS, DD.FMT,
                        // DD.SPT) and hands back the sides and sectors per track in
                        // hdr.sideCount and hdr.sectorsPerTrack, so it is the one place
                        // that reads OS-9 geometry for both the Dragon and the CoCo.

                        // If the sector attribute flag is zero then the track count is determined by the formula:
                        if (hdr.sectorAttributeFlag == 0)
                        {
                            trackCount = (byte)((fileSize - headerSize) / (sectorsPerTrack * sectorSize) / hdr.sideCount);
                        }
                        else
                        {
                            // If the sector attribute flag is non zero then the track count is determined by the more complex formula:
                            trackCount = (byte)((fileSize - headerSize) / (sectorsPerTrack * (sectorSize + 1)) / hdr.sideCount);

                            if (hdr.sectorAttributeFlag != 0)
                                sectorSize += 1;
                        }

                        setConfig(trackCount, (byte)(hdr.sideCount - 1), sectorsPerTrack, sectorSize);
                        return true;
                    }
                }

                if (extensionName == ".VDK")
                {
                    // Data is in track, then side, then sector number order.

                    DragonVDK hdr = new();

                    if (hdr.Initialize(new MemoryStream(hdrBuf)))
                    {
                        // The first sector is after the header, which says itself how long it is.
                        headerSize = hdr.Header_size;
                        setConfig(hdr.Number_of_tracks, (byte)(hdr.Number_of_sides - 1), sectorsPerTrack, sectorSize << 1);

                        // If disk image says write protected, force the write protect to be true
                        if (hdr.WriteProtected)
                            floppyWriteProtected = true;

                        return true;
                    }

                    return false;
                }

                if (extensionName == ".DMK")
                {

                    return false;
                }

            }
            catch (Exception ex)
            {

                Logger.Log($"Exception during reading of floppy headers {ex.ToString()}", Logger.LogLevel.Error);
            }
            return false;

        }


        private void setConfig(byte tracks, byte sides, byte sectors, int sectorsize)
        {
            actualTracks = tracks;
            actualSides = sides;
            actualSectors = sectors;
            actualSectorSize = sectorsize;

            floppyReady = true; //default true
        }

    }

}
