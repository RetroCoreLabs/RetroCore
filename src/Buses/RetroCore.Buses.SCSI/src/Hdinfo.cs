//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Hard-disk geometry record (cylinders, heads, sectors, sector size)
    /// used by the SCSI command handlers to answer capacity/geometry queries.
    /// </summary>
    /// <remarks>
    /// New code uses the richer <see cref="SCSIDeviceConfig"/>, which fills an
    /// <see cref="HdInfo"/> through <c>PopulateHdInfo</c>.
    /// </remarks>
    public class HdInfo
    {
        /// <summary>
        /// Number of cylinders in the emulated disk geometry.
        /// </summary>
        internal ushort Cylinders { get; set; }

        /// <summary>
        /// Number of heads (recording surfaces) in the emulated disk geometry.
        /// </summary>
        internal byte Heads { get; set; }

        /// <summary>
        /// Number of sectors per track in the emulated disk geometry.
        /// </summary>
        internal ushort SectorsPerTrack { get; set; }

        /// <summary>
        /// Initialises a new <see cref="HdInfo"/> with sensible default geometry.
        /// </summary>
        public HdInfo()
        {
            // Set some default values to avoid crash
            Heads = 8;
            Cylinders = 898;
            SectorsPerTrack = 18; /*36*/
            SectorBytes = 1024;
        }

        /// <summary>
        /// Gets the bytes-per-sector size. ND machines need 1024-byte sectors.
        /// </summary>
        /// <value>
        /// The sector size in bytes (defaults to <c>1024</c>).
        /// </value>
        public ushort SectorBytes { get; internal set; }

        /// <summary>
        /// Gets the total disk size in bytes (blocks multiplied by sector size).
        /// </summary>
        /// <value>
        /// The total addressable capacity of the emulated disk in bytes.
        /// </value>
        public long DiskSizeInBytes
        {
            get
            {
                return DiskSizeInBlocks * SectorBytes;
            }
        }

        /// <summary>
        /// Gets the total disk size in blocks (sectors).
        /// </summary>
        /// <value>
        /// The total number of addressable blocks (cylinders * heads * sectors - 1).
        /// </value>
        public uint DiskSizeInBlocks
        {
            get
            {
                return (uint)(Cylinders * Heads * SectorsPerTrack - 1);
            }
        }
    }
}
