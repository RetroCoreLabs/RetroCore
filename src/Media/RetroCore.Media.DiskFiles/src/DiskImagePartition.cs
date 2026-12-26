//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Media.DiskFiles
{
    /// <summary>
    /// One used entry of a hard-disk image's MBR partition table.
    /// </summary>
    public readonly struct DiskImagePartition
    {
        /// <summary>
        /// Creates an entry.
        /// </summary>
        /// <param name="number">
        /// The entry's place in the table, 0 to 3.
        /// </param>
        /// <param name="type">
        /// The type byte.
        /// </param>
        /// <param name="typeName">
        /// The type in words.
        /// </param>
        /// <param name="firstSector">
        /// The first 512-byte sector, counted from 0.
        /// </param>
        /// <param name="sectorCount">
        /// The number of 512-byte sectors.
        /// </param>
        /// <param name="bootable">
        /// Whether the boot flag is set.
        /// </param>
        public DiskImagePartition(int number, byte type, string typeName, long firstSector, long sectorCount, bool bootable)
        {
            Number = number;
            Type = type;
            TypeName = typeName;
            FirstSector = firstSector;
            SectorCount = sectorCount;
            Bootable = bootable;
        }

        /// <summary>
        /// Gets the entry's place in the table, 0 to 3; the first entry is 0.
        /// </summary>
        public int Number { get; }

        /// <summary>
        /// Gets the type byte, such as 06h for FAT16.
        /// </summary>
        public byte Type { get; }

        /// <summary>
        /// Gets the type in words.
        /// </summary>
        public string TypeName { get; }

        /// <summary>
        /// Gets the first 512-byte sector of the partition, counted from 0.
        /// </summary>
        public long FirstSector { get; }

        /// <summary>
        /// Gets the number of 512-byte sectors in the partition.
        /// </summary>
        public long SectorCount { get; }

        /// <summary>
        /// Gets a value indicating whether the boot flag (80h) is set.
        /// </summary>
        public bool Bootable { get; }

        /// <summary>
        /// Gets a value indicating whether the type is one this package opens: FAT12 (01h), FAT16
        /// (04h, 06h, 0Eh) or FAT32 (0Bh, 0Ch).
        /// </summary>
        public bool IsFat => IsFatType(Type);

        /// <summary>
        /// Tells whether a partition type byte is a FAT type this package opens.
        /// </summary>
        /// <param name="type">
        /// The type byte.
        /// </param>
        /// <returns>
        /// True for 01h, 04h, 06h, 0Eh, 0Bh and 0Ch.
        /// </returns>
        public static bool IsFatType(byte type)
        {
            return type == 0x01 || type == 0x04 || type == 0x06 || type == 0x0E || type == 0x0B || type == 0x0C;
        }
    }
}
