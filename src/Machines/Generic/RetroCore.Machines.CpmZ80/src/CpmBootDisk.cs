//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.CpmZ80.Rom;

namespace RetroCore.Machines.CpmZ80
{
    /// <summary>
    /// Produces a bootable cpuville CP/M Disk0 image from the embedded ROM
    /// byte arrays. Replicates the on-disk layout that running the physical
    /// <c>putsys</c> + <c>cpm_loader</c> tools produces on a real cpuville
    /// board — so the monitor's <c>cpm</c> command loads CP/M 2.2 straight
    /// from the synthesised disk and drops the user at the <c>A></c> prompt.
    ///
    /// <para>Disk layout (78 tracks × 27 sectors × 256 bytes = 540 KB):</para>
    /// <list type="bullet">
    ///   <item><description>Sector 0 of track 0 (offset 0) — first 128 bytes hold <see cref="CpmTools.cpm_loader"/>. The cpuville monitor reads this sector into <c>0x0900</c>, copies the first 128 bytes to <c>0x0800</c>, and jumps there.</description></item>
    ///   <item><description>Track 0 sectors 2..26, then Track 1 sectors 1..25 — 50 sectors, 128 bytes of CP/M system per sector. The loader at <c>0x0800</c> walks the same sector sequence reading 128 bytes per sector into memory starting at <c>0xE400</c>, then jumps to <c>0xFA00</c> (CBIOS entry) which lands CP/M at the <c>A></c> prompt.</description></item>
    ///   <item><description>Upper 128 bytes of each 256-byte physical sector are unused — matches the cpuville ROM's 128-byte-per-read convention. Deblocking is the CBIOS's problem later when CP/M writes files.</description></item>
    /// </list>
    /// </summary>
    public static class CpmBootDisk
    {
        /// <summary>Total bytes in a cpuville disk image — 78 tracks × 27 sectors × 256 bytes.</summary>
        public const int DiskSize = 78 * 27 * 256;

        /// <summary>Physical sector size on the cpuville disk.</summary>
        public const int PhysicalSectorSize = 256;

        /// <summary>Logical record size CP/M + the cpuville ROM use when walking sectors.</summary>
        public const int LogicalRecordSize = 128;

        /// <summary>Sectors per track.</summary>
        public const int SectorsPerTrack = 27;

        /// <summary>
        /// Produce a complete bootable Disk0 image (540 KB). The caller
        /// typically writes this to a .dsk file when the file doesn't exist
        /// yet, or hands it to <see cref="CpmZ80Machine.MountDisk"/> wrapped in
        /// a <see cref="System.IO.MemoryStream"/> for a volatile session.
        /// </summary>
        public static byte[] BuildDisk0()
        {
            byte[] disk = new byte[DiskSize];

            // Sector 0 (track 0, sector 0) — boot loader in the first 128 bytes.
            int loaderLen = Math.Min(CpmTools.cpm_loader.Length, LogicalRecordSize);
            Array.Copy(CpmTools.cpm_loader, 0, disk, 0, loaderLen);

            // CP/M system: 25 sectors on track 0 (2..26) + 25 sectors on track 1 (1..25).
            int src = 0;
            int remaining = CpmOS.cpm22sys.Length;

            for (int sector = 2; sector <= 26 && remaining > 0; sector++)
            {
                int offset = SectorOffset(track: 0, sector: sector);
                int copy = Math.Min(LogicalRecordSize, remaining);
                Array.Copy(CpmOS.cpm22sys, src, disk, offset, copy);
                src += copy;
                remaining -= copy;
            }

            for (int sector = 1; sector <= 25 && remaining > 0; sector++)
            {
                int offset = SectorOffset(track: 1, sector: sector);
                int copy = Math.Min(LogicalRecordSize, remaining);
                Array.Copy(CpmOS.cpm22sys, src, disk, offset, copy);
                src += copy;
                remaining -= copy;
            }

            if (remaining > 0)
            {
                // Source array bigger than the 50-sector system area. Shouldn't happen with the real cpm22.sys (6200 bytes) — log a warning-worthy condition by truncating.
                Common.Logger.Log($"[CpmBootDisk] WARNING: cpm22sys ({CpmOS.cpm22sys.Length} bytes) exceeds the 50-sector system area — truncated {remaining} bytes.", Common.Logger.LogLevel.Warning);
            }

            return disk;
        }

        /// <summary>True when the supplied disk data is uninitialised (all zero bytes) — useful for deciding whether a freshly-created disk file needs the boot image written into it.</summary>
        public static bool IsBlank(byte[] disk)
        {
            if (disk == null || disk.Length == 0) return true;
            for (int i = 0; i < disk.Length; i++)
            {
                if (disk[i] != 0) return false;
            }
            return true;
        }

        /// <summary>Byte offset into a cpuville disk image for the given track and sector.</summary>
        public static int SectorOffset(int track, int sector) => (track * SectorsPerTrack + sector) * PhysicalSectorSize;
    }
}
