//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.WesternDigital.Floppy.FD179X.FloppyFormats
{
    /// <summary>
    /// The header of a JVC disk image, the usual <c>.dsk</c> file of the Dragon and the Color Computer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Source: Tim Lindner, "JVC - The Jeff Vavasour Color Computer Disk Image format",
    /// https://tlindner.macmess.org/jvc/ (sections A to G).
    /// </para>
    /// <para>
    /// The header is what the file is longer than a multiple of 256 bytes, so it has 0 to 255 bytes. Each byte gives
    /// one thing, and a header that stops before it leaves the default:
    ///  - byte 0: sectors in a track, 18.
    ///  - byte 1: sides, 1. One or two are possible.
    ///  - byte 2: sector size code, 1. The size is 128 bytes shifted left by it: 128, 256, 512 or 1024.
    ///  - byte 3: number of the first sector, 1.
    ///  - byte 4: sector attribute flag, 0. When it is set every sector has one more byte in front of it.
    /// The sectors come right behind the header.
    /// </para>
    /// </remarks>
    internal class DragonJVC
    {
        private const int HeaderUnit = 256;

        internal byte sectorsPerTrack = 18;
        internal byte sideCount = 1;
        internal byte sectorSizeCode = 1;
        internal byte firstSectorID = 1;
        internal byte sectorAttributeFlag = 0;
        internal int headerSize = 0;

        /// <summary>
        /// Reads the header.
        /// </summary>
        /// <param name="start">
        /// The first bytes of the file: the header at the least. Not looked at when the file has no header.
        /// </param>
        /// <param name="fileSize">
        /// The length of the file in bytes.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the header tells of a disk that can be read. A file with the attribute flag set is
        /// refused: its extra bytes change the length of the file, and the length of the header cannot be told from that
        /// any more.
        /// </returns>
        internal bool Initialize(byte[] start, long fileSize)
        {
            if (fileSize <= 0) return false;

            headerSize = (int)(fileSize % HeaderUnit);
            if (start.Length < headerSize) return false;

            if (headerSize > 0) sectorsPerTrack = start[0];
            if (headerSize > 1) sideCount = start[1];
            if (headerSize > 2) sectorSizeCode = start[2];
            if (headerSize > 3) firstSectorID = start[3];
            if (headerSize > 4) sectorAttributeFlag = start[4];

            return sectorsPerTrack > 0
                && (sideCount == 1 || sideCount == 2)
                && sectorSizeCode <= 3
                && sectorAttributeFlag == 0
                && fileSize > headerSize;
        }
    }
}
