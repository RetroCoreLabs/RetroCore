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

namespace RetroCore.Chips.WesternDigital.Floppy.FD179X.FloppyFormats
{
    internal class DragonJVC
    {   // A disk format created by Jeff Vavasour for his Tandy emulator series, this is the simplest disk image format.
        // It consists of an optional header followed by the DATA portion of each disk sector in order of track, then side, then sector number

        // File format reference
        // https://archive.worldofdragon.org/index.php?title=Tape%5CDisk_Preservation
        // http://tlindner.macmess.org/?page_id=86


        #region Header values
        internal byte sectorsPerTrack = 18;

        /// This is the number of sides in the disk image. Values of 1 or 2 are acceptable.
        /// If there are two sides then the tracks are interleaved.
        /// The first track in the image file is track zero side 1, the second track in the image file is track zero side 2.					
        internal byte sideCount = 1; // Default 1. Values of 1 and 2 are valid

        // The is the same value that is stored in the wd179x ID field to determine sector size (se below for mapping)
        internal byte sectorSizeCode = 1; // Default 1

        // This determines the first sector ID for each track.
        // Each successive sector adds one to the previous ID.
        // If the first sector ID is 1, then the second sector has an ID of 2, and the third has an ID of 3.
        internal byte firstSectorID = 1; // Default 1

        // If this byte is non zero, then each sector contains an additional byte prepended to the sector data.
        //
        // If the attribute flag is zero then there are no extra bytes in front of the sector data.
        //
        // If the "sector attribute flag" is *non - zero, it indicates that each sector is preceded by an attribute byte,
        // *containing the following information in its bitfields:
        //
        // * Bit 3        Set on CRC error
        // * Bit 4        Set if sector not found
        // * Bit 5        0 = Data Mark, 1 = Deleted Data Mark
        internal byte sectorAttributeFlag = 0; // Default 0

        #endregion Header values


        /// <summary>
        /// Number of header bytes in front of the sector data: the remainder of the file size divided by 256.
        /// </summary>
        internal int headerSize;

        /// <summary>
        /// Reads the JVC header, if the image has one.
        /// </summary>
        /// <remarks>
        /// The header length is the file size modulo 256, so it must be worked out from the size of the whole image file,
        /// not from the size of the buffer holding its first bytes. A header shorter than 5 bytes leaves the fields it does
        /// not cover at their defaults.
        ///
        /// A headerless image has no side count, so a 368640-byte image could be 40 tracks on two sides or 80 tracks on one.
        /// When sector 0 holds an OS-9 identification sector, it settles that: DD.TOT (bytes 0-2, the total sector count),
        /// DD.TKS (byte 3, sectors per track), DD.FMT (byte $10, bit 0 set for double sided) and DD.SPT (bytes $11-$12,
        /// sectors per track) - NitrOS-9 defs/rbf.d. The fields are trusted only when DD.TOT covers the whole image and
        /// DD.TKS equals DD.SPT, so a sector 0 that only happens to hold other data is not taken for an OS-9 one.
        /// </remarks>
        /// <param name="start">
        /// The first bytes of the image file (at least the header and one 256-byte sector when the file is that long).
        /// </param>
        /// <param name="fileSize">
        /// The size of the whole image file.
        /// </param>
        /// <returns>
        /// Always true.
        /// </returns>
        internal bool Initialize(byte[] start, long fileSize)
        {
            headerSize = (int)(fileSize % 256);

            // Read header info
            if (headerSize > 0)
            {
                if (headerSize >= 1 && start.Length >= 1) sectorsPerTrack = start[0];
                if (headerSize >= 2 && start.Length >= 2) sideCount = start[1];
                if (headerSize >= 3 && start.Length >= 3) sectorSizeCode = start[2];
                if (headerSize >= 4 && start.Length >= 4) firstSectorID = start[3];
                if (headerSize >= 5 && start.Length >= 5) sectorAttributeFlag = start[4];
                return true;
            }

            if (start.Length >= 256)
            {
                long ddTot = ((long)start[0] << 16) | ((long)start[1] << 8) | start[2];
                int ddTks = start[3];
                int ddFmt = start[0x10];
                int ddSpt = (start[0x11] << 8) | start[0x12];
                if (ddTks != 0 && ddTks == ddSpt && ddTot * 256 >= fileSize)
                {
                    sectorsPerTrack = (byte)ddTks;
                    sideCount = (byte)((ddFmt & 0x01) != 0 ? 2 : 1);
                }
            }

            return true;
        }

    }
}
