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
            if ((extensionName == ".DSK") || (extensionName == ".VDK") || (extensionName == ".DMK"))
            {
                return SetDragonDiskConfig();
            }

            // Atari ST raw sector images (.st / .img) — geometry from the boot
            // sector BPB with a file-size fallback (see SetAtariStConfig).
            if ((extensionName == ".ST") || (extensionName == ".IMG"))
            {
                return SetAtariStConfig();
            }

            // .MSA (Magic Shadow Archiver — RLE-compressed) and .DIM/.STX are
            // other Atari ST image containers. They carry a recognisable header
            // (MSA = 0x0E0F magic) but need a decompression / container-parse step
            // before the raw-sector geometry logic applies, so they are not yet
            // consumed here — flagged for a follow-up format parser.
            if ((extensionName == ".MSA") || (extensionName == ".DIM") || (extensionName == ".STX"))
            {
                Logger.Log($"Floppy: {extensionName} Atari image format not yet supported (only raw .st/.img)", Logger.LogLevel.Warning);
                return false;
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
        /// Identify an Atari ST raw sector image (<c>.st</c> / <c>.img</c>) and set
        /// its geometry. These images have no header — they are a linear dump of
        /// 512-byte logical sectors in cylinder-interleaved order
        /// (track 0 side 0, track 0 side 1, track 1 side 0, …), which matches the
        /// driver's sector-offset formula.
        /// </summary>
        /// <remarks>
        /// Mirrors the reference geometry algorithm: read the boot-sector BPB
        /// (sectors-per-track at offset 0x18, sides at 0x1A, total sectors at 0x13,
        /// all little-endian), and when the BPB disagrees with the file size — as
        /// some TOS distribution disks do (BPS/total-sectors fields left
        /// non-standard) — fall back to a size heuristic: 1 side below 500 KB else
        /// 2, then match the sectors-per-track against a standard 80-84 track
        /// layout (9 / 10 / 11 / 12 sectors).
        /// </remarks>
        /// <returns>True when a plausible ST geometry was identified.</returns>
        internal bool SetAtariStConfig()
        {
            if (read is null) return false;
            if (fileSize < 512) return false;

            const int bps = 512;                    // ST logical sectors are always 512 bytes
            long totalSectors = fileSize / bps;

            // Boot-sector BPB (IBM little-endian).
            byte[] boot = ReadAt(0, bps);
            int bpbSpt = boot[0x18] | (boot[0x19] << 8);
            int bpbSides = boot[0x1A] | (boot[0x1B] << 8);
            int bpbSectors = boot[0x13] | (boot[0x14] << 8);

            int spt;
            int sides;

            // Trust the BPB only when it agrees with the actual file size and is sane.
            if (bpbSectors == totalSectors && bpbSides >= 1 && bpbSides <= 2 && bpbSpt >= 1 && bpbSpt <= 48)
            {
                spt = bpbSpt;
                sides = bpbSides;
            }
            else
            {
                // File-size fallback (reference: Floppy_DoubleCheckFormat).
                sides = fileSize < 500 * 1024 ? 1 : 2;
                spt = 0;
                for (int candidateSpt = 9; candidateSpt <= 12 && spt == 0; candidateSpt++)
                {
                    for (int t = 80; t <= 84; t++)
                    {
                        if (totalSectors == (long)t * candidateSpt * sides)
                        {
                            spt = candidateSpt;
                            break;
                        }
                    }
                }

                // Exotic size: accept a sane BPB SPT, else assume an 80-track disk.
                if (spt == 0)
                {
                    spt = (bpbSpt >= 5 && bpbSpt <= 48) ? bpbSpt : (int)(totalSectors / 80 / sides);
                }
            }

            if (spt <= 0 || sides <= 0) return false;
            long tracks = totalSectors / ((long)spt * sides);
            if (tracks <= 0 || tracks > 90) return false;

            // actualSides is 0 for single-sided, 1 for double-sided.
            setConfig((byte)tracks, (byte)(sides - 1), (byte)spt, bps);
            return true;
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
