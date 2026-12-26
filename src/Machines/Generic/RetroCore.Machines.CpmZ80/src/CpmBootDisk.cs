//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.CpmZ80
{
    /// <summary>
    /// Produces a bootable cpuville CP/M Disk0 image from the CP/M system
    /// image and the boot loader, which are files in the machine's ROMs
    /// folder (the <see cref="CpmZ80Machine.CpmSystemSlot"/> and
    /// <see cref="CpmZ80Machine.CpmLoaderSlot"/> ROM slots); there are no
    /// bytes of either in the code. Replicates the on-disk layout that running the physical
    /// <c>putsys</c> + <c>cpm_loader</c> tools produces on a real cpuville
    /// board — so the monitor's <c>cpm</c> command loads CP/M 2.2 straight
    /// from the synthesised disk and drops the user at the <c>A></c> prompt.
    ///
    /// <para>Disk layout (78 tracks × 27 sectors × 256 bytes = 540 KB):</para>
    /// <list type="bullet">
    ///   <item><description>Sector 0 of track 0 (offset 0) — first 128 bytes hold the boot loader (<c>cpm_loader.bin</c>). The cpuville monitor reads this sector into <c>0x0900</c>, copies the first 128 bytes to <c>0x0800</c>, and jumps there.</description></item>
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
        /// <remarks>
        /// The boot loader and the CP/M system are looked up through the ROM
        /// lookup (<see cref="RomManager"/>) in the machine's ROMs folder:
        /// <c>cpm_loader.bin</c> and <c>cpm22.sys</c>. Nothing is built when
        /// one of them is missing or wrong.
        /// </remarks>
        /// <returns>The disk image, <see cref="DiskSize"/> bytes.</returns>
        /// <exception cref="FileNotFoundException">
        /// Thrown when the boot loader or the CP/M system file is not in the
        /// ROMs folder (or is the wrong size or content). The message names
        /// the file wanted and the folders searched.
        /// </exception>
        public static byte[] BuildDisk0()
        {
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(CpmZ80Machine));
            byte[] loader = RequiredBytes(report, CpmZ80Machine.CpmLoaderSlot);
            byte[] system = RequiredBytes(report, CpmZ80Machine.CpmSystemSlot);
            return BuildDisk0(loader, system);
        }

        /// <summary>
        /// Lay a boot loader and a CP/M system image out as a complete Disk0
        /// image (540 KB), the way the cpuville <c>putsys</c> and
        /// <c>cpm_loader</c> tools leave them on a real disk.
        /// </summary>
        /// <param name="cpmLoader">The boot loader; its first 128 bytes go into sector 0 of track 0.</param>
        /// <param name="cpmSystem">The CP/M system image; 128 bytes per sector from track 0 sector 2 on.</param>
        /// <returns>The disk image, <see cref="DiskSize"/> bytes.</returns>
        /// <exception cref="ArgumentNullException">Thrown when either array is null.</exception>
        public static byte[] BuildDisk0(byte[] cpmLoader, byte[] cpmSystem)
        {
            if (cpmLoader == null) throw new ArgumentNullException(nameof(cpmLoader));
            if (cpmSystem == null) throw new ArgumentNullException(nameof(cpmSystem));

            byte[] disk = new byte[DiskSize];

            // Sector 0 (track 0, sector 0) — boot loader in the first 128 bytes.
            int loaderLen = Math.Min(cpmLoader.Length, LogicalRecordSize);
            Array.Copy(cpmLoader, 0, disk, 0, loaderLen);

            // CP/M system: 25 sectors on track 0 (2..26) + 25 sectors on track 1 (1..25).
            int src = 0;
            int remaining = cpmSystem.Length;

            for (int sector = 2; sector <= 26 && remaining > 0; sector++)
            {
                int offset = SectorOffset(track: 0, sector: sector);
                int copy = Math.Min(LogicalRecordSize, remaining);
                Array.Copy(cpmSystem, src, disk, offset, copy);
                src += copy;
                remaining -= copy;
            }

            for (int sector = 1; sector <= 25 && remaining > 0; sector++)
            {
                int offset = SectorOffset(track: 1, sector: sector);
                int copy = Math.Min(LogicalRecordSize, remaining);
                Array.Copy(cpmSystem, src, disk, offset, copy);
                src += copy;
                remaining -= copy;
            }

            if (remaining > 0)
            {
                // Source array bigger than the 50-sector system area (6400 bytes). Shouldn't happen with the real cpm22.sys (5683 bytes) — log a warning-worthy condition by truncating.
                Common.Logger.Log($"[CpmBootDisk] WARNING: cpm22sys ({cpmSystem.Length} bytes) exceeds the 50-sector system area — truncated {remaining} bytes.", Common.Logger.LogLevel.Warning);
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

        /// <summary>
        /// Gives the bytes of one ROM slot the disk cannot be built without, or throws with the
        /// lookup's own message (it names the files wanted and the folders searched).
        /// </summary>
        /// <param name="report">The ROM lookup's result for the machine.</param>
        /// <param name="slot">The slot name.</param>
        /// <returns>The file's bytes.</returns>
        /// <exception cref="FileNotFoundException">Thrown when the slot has no good file.</exception>
        private static byte[] RequiredBytes(IReadOnlyList<RomSlotResult> report, string slot)
        {
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult result = report[i];
                if (!string.Equals(result.Slot, slot, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (result.IsSatisfied)
                {
                    return result.Data;
                }
                throw new FileNotFoundException(
                    "Cannot build the CP/M boot disk: " + result.Description + " " + result.Message);
            }
            throw new InvalidOperationException("CpmZ80Machine declares no ROM slot named '" + slot + "'.");
        }
    }
}
