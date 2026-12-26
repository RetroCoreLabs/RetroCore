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
    /// Originally a lower-case <c>hdinfo</c> record carried over verbatim from
    /// the legacy port; renamed to PascalCase. New code should prefer the
    /// richer <see cref="SCSIDeviceConfig"/> which populates an
    /// <see cref="HdInfo"/> through <c>PopulateHdInfo</c>.
    /// </remarks>
    public class HdInfo
    {
        /// <summary>
        /// Number of cylinders in the emulated disk geometry.
        /// </summary>
        internal ushort cylinders;

        /// <summary>
        /// Number of heads (recording surfaces) in the emulated disk geometry.
        /// </summary>
        internal byte heads;

        /// <summary>
        /// Number of sectors per track in the emulated disk geometry.
        /// </summary>
        internal ushort sectors;


        /// <summary>
        /// Gets the bytes-per-sector size. ND machines need 1024-byte sectors.
        /// </summary>
        /// <value>
        /// The sector size in bytes (defaults to <c>1024</c>).
        /// </value>
        public ushort sectorbytes { get; internal set; }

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
                return DiskSizeInBlocks * sectorbytes;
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
                return (uint)(cylinders * heads * sectors - 1);
            }
        }

        /// <summary>
        /// Initialises a new <see cref="HdInfo"/> with sensible default geometry.
        /// </summary>
        public HdInfo()
        {
            // Set some default values to avoid crash
            heads = 8;
            cylinders = 898;
            sectors = 18; /*36*/
            sectorbytes = 1024;
        }
    }
}
