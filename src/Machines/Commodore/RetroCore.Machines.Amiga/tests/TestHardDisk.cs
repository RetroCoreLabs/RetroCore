//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// Makes hard disk images in memory, with the rigid disk block and the partition block that the
    /// controller's ROM looks for.
    /// </summary>
    /// <remarks>
    /// Offsets from devices/hardblocks.h, release 44.2.
    /// </remarks>
    internal static class TestHardDisk
    {
        public const int BlockBytes = 512;
        public const int PartitionBlock = 1;
        private const int Heads = 2;
        private const int Sectors = 11;
        private const int CylinderBytes = Heads * Sectors * BlockBytes;
        private const uint None = 0xFFFFFFFF;

        /// <summary>
        /// A disk with one partition DH0 that holds the contents of a floppy, from cylinder 2.
        /// </summary>
        /// <remarks>
        /// The partition has the shape of the floppy, so every block number in its file system is right.
        /// </remarks>
        public static byte[] WithFloppy(byte[] floppy)
        {
            int cylinders = floppy.Length / CylinderBytes;
            byte[] disk = new byte[(cylinders + 2) * CylinderBytes];
            floppy.CopyTo(disk, 2 * CylinderBytes);

            Long(disk, 0x00, 0x5244534B);               // RDSK
            Long(disk, 0x04, 64);
            Long(disk, 0x0C, 7);
            Long(disk, 0x10, BlockBytes);
            Long(disk, 0x14, 0x07);                     // the last disk, unit and address
            Long(disk, 0x18, None);
            Long(disk, 0x1C, PartitionBlock);
            for (int at = 0x20; at < 0x40; at += 4) Long(disk, at, None);
            Long(disk, 0x40, (uint)cylinders + 2);
            Long(disk, 0x44, Sectors);
            Long(disk, 0x48, Heads);
            Long(disk, 0x4C, 1);
            Long(disk, 0x84, 2 * Heads * Sectors - 1);  // the area of these blocks ends here
            Long(disk, 0x88, 2);
            Long(disk, 0x8C, (uint)cylinders + 1);
            Long(disk, 0x90, Heads * Sectors);
            Long(disk, 0x98, PartitionBlock);
            SetSum(disk, 0);

            int part = PartitionBlock * BlockBytes;
            Long(disk, part, 0x50415254);               // PART
            Long(disk, part + 0x04, 64);
            Long(disk, part + 0x0C, 7);
            Long(disk, part + 0x10, None);
            Long(disk, part + 0x14, 1);                 // the machine may start from it
            Long(disk, part + 0x24, 0x03444830);        // DH0
            // The first four bytes of the floppy name its file system: DOS and a number.
            uint fileSystem = BinaryPrimitives.ReadUInt32BigEndian(floppy);
            uint[] environment = { 16, 128, 0, Heads, 1, Sectors, 2, 0, 0, 2, (uint)cylinders + 1, 30, 1, 0x00FFFFFF, 0x00FFFFFE, 0, fileSystem };
            for (int i = 0; i < environment.Length; i++) Long(disk, part + 0x80 + (i * 4), environment[i]);
            SetSum(disk, part);
            return disk;
        }

        /// <summary>
        /// The same disk, filled up to whole cylinders of an IDE drive.
        /// </summary>
        /// <remarks>
        /// Kickstart 3.1 reads by cylinder, head and sector, and takes only the whole cylinders the drive tells of: 16
        /// heads of 63 sectors.
        /// </remarks>
        public static byte[] OfWholeCylinders(byte[] floppy)
        {
            const int Cylinder = 16 * 63 * BlockBytes;
            byte[] disk = WithFloppy(floppy);
            Array.Resize(ref disk, (disk.Length + Cylinder - 1) / Cylinder * Cylinder);
            return disk;
        }

        // The 64 longs of a block add up to 0.
        private static void SetSum(byte[] disk, int block)
        {
            uint sum = 0;
            for (int i = block; i < block + 256; i += 4) sum += (uint)((disk[i] << 24) | (disk[i + 1] << 16) | (disk[i + 2] << 8) | disk[i + 3]);
            Long(disk, block + 8, (uint)-(int)sum);
        }

        private static void Long(byte[] disk, int at, uint value)
        {
            for (int i = 0; i < 4; i++) disk[at + i] = (byte)(value >> (24 - (i * 8)));
        }
    }
}
