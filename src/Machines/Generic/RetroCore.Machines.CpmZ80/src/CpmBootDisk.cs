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
    ///   <item><description>Track 0 sector 0: the boot loader (<c>cpm_loader.bin</c>, 136 bytes). The monitor's <c>cpm</c> command reads the whole 256-byte sector to <c>0x0800</c> and jumps there (monitor-v8-rom.bin at <c>0x05CA</c>). The loader's last routine goes past byte 128.</description></item>
    ///   <item><description>Track 0 sectors 2..26, then track 1 sectors 1..25: 50 sectors with 128 bytes each of what must lie in memory from <c>0xE400</c>. That is CP/M (<c>cpm22.sys</c>) and, from <c>0xFA00</c>, the BIOS (<c>z80_cbios.bin</c>). In <c>cpm22.sys</c> there is only a jump table of zeros where the BIOS belongs; on the board <c>putsys</c> writes these sectors from memory, where the BIOS has been loaded. The loader reads them back and jumps to <c>0xFA00</c>.</description></item>
    ///   <item><description>Tracks 2..77: 128 bytes of <c>0xE5</c> in every sector, as the board's <c>format</c> program writes them. CP/M takes a directory entry that starts with <c>0xE5</c> as free; zeros would be 64 used entries.</description></item>
    ///   <item><description>The upper 128 bytes of each sector are not used, except in the boot sector: the BIOS reads and writes one 128-byte record in each 256-byte sector.</description></item>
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

        // What the loader reads back from the system tracks: 50 sectors from 0xE400 on, with the BIOS at 0xFA00.
        private const int SystemAreaSize = 50 * LogicalRecordSize;
        private const int BiosOffset = 0xFA00 - 0xE400;

        private const int FirstDataTrack = 2;
        private const int Tracks = 78;
        private const byte FreeEntry = 0xE5;

        /// <summary>Sectors per track.</summary>
        public const int SectorsPerTrack = 27;

        /// <summary>
        /// Produce a complete bootable Disk0 image (540 KB). The caller
        /// typically writes this to a .dsk file when the file doesn't exist
        /// yet, or hands it to <see cref="CpmZ80Machine.MountDisk"/> wrapped in
        /// a <see cref="System.IO.MemoryStream"/> for a volatile session.
        /// </summary>
        /// <remarks>
        /// The boot loader, the CP/M system and the BIOS are looked up through the
        /// ROM lookup (<see cref="RomManager"/>) in the machine's ROMs folder:
        /// <c>cpm_loader.bin</c>, <c>cpm22.sys</c> and <c>z80_cbios.bin</c>. Nothing
        /// is built when one of them is missing or wrong.
        /// </remarks>
        /// <returns>The disk image, <see cref="DiskSize"/> bytes.</returns>
        /// <exception cref="FileNotFoundException">
        /// Thrown when the boot loader, the CP/M system or the BIOS file is not in the
        /// ROMs folder (or is the wrong size or content). The message names
        /// the file wanted and the folders searched.
        /// </exception>
        public static byte[] BuildDisk0()
        {
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(CpmZ80Machine));
            byte[] loader = RequiredBytes(report, CpmZ80Machine.CpmLoaderSlot);
            byte[] system = RequiredBytes(report, CpmZ80Machine.CpmSystemSlot);
            byte[] bios = RequiredBytes(report, CpmZ80Machine.BiosSlot);
            return BuildDisk0(loader, system, bios);
        }

        /// <summary>
        /// Lay a boot loader, a CP/M system image and a BIOS out as a complete Disk0
        /// image (540 KB) with an empty directory, the way the cpuville <c>format</c>,
        /// <c>putsys</c> and <c>cpm_loader</c> tools leave them on a real disk.
        /// </summary>
        /// <param name="cpmLoader">The boot loader; it goes into sector 0 of track 0.</param>
        /// <param name="cpmSystem">The CP/M system image, loaded at <c>0xE400</c>. Bytes from <c>0xFA00</c> on give way to the BIOS.</param>
        /// <param name="bios">The BIOS, loaded at <c>0xFA00</c>. Only the first 768 bytes fit in the system tracks; the board's BIOS has its work area after that.</param>
        /// <returns>The disk image, <see cref="DiskSize"/> bytes.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an array is null.</exception>
        public static byte[] BuildDisk0(byte[] cpmLoader, byte[] cpmSystem, byte[] bios)
        {
            ArgumentNullException.ThrowIfNull(cpmLoader);
            ArgumentNullException.ThrowIfNull(cpmSystem);
            ArgumentNullException.ThrowIfNull(bios);

            byte[] disk = new byte[DiskSize];
            Array.Copy(cpmLoader, 0, disk, 0, Math.Min(cpmLoader.Length, PhysicalSectorSize));

            byte[] memory = new byte[SystemAreaSize];
            Array.Copy(cpmSystem, 0, memory, 0, Math.Min(cpmSystem.Length, BiosOffset));
            Array.Copy(bios, 0, memory, BiosOffset, Math.Min(bios.Length, SystemAreaSize - BiosOffset));

            int source = 0;
            for (int sector = 2; sector <= 26; sector++)
            {
                Array.Copy(memory, source, disk, SectorOffset(track: 0, sector), LogicalRecordSize);
                source += LogicalRecordSize;
            }

            for (int sector = 1; sector <= 25; sector++)
            {
                Array.Copy(memory, source, disk, SectorOffset(track: 1, sector), LogicalRecordSize);
                source += LogicalRecordSize;
            }

            for (int track = FirstDataTrack; track < Tracks; track++)
            {
                for (int sector = 0; sector < SectorsPerTrack; sector++)
                {
                    Array.Fill(disk, FreeEntry, SectorOffset(track, sector), LogicalRecordSize);
                }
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
