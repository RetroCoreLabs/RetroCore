//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using System.IO;
using RetroCore.Common;
using RetroCore.Devices.ATA;
using RetroCore.Machines.Base.Storage;

namespace RetroCore.Machines.Amiga.Storage
{
    // Hard disk image files, for every hard disk part of the machine.
    internal static class AmigaHardDiskImage
    {
        private const int SectorBytes = 512;

        // .hdf is the Amiga's usual name for a plain image of a whole disk.
        public static readonly string[] Extensions = { ".hdf", ".img", ".hda", ".hdd", ".dsk", ".vhd" };

        // The bytes of the disk itself, always from the start of the file: the whole file, or for a fixed
        // VHD what stands before its trailer. False, with the reason in the log, when it is no disk.
        public static bool TryGetDiskBytes(Stream image, string name, out long diskBytes)
        {
            diskBytes = image.Length;
            VhdProbeResult vhd = FixedVhd.Probe(image, out FixedVhdFooter footer, out string? problem);
            if (vhd == VhdProbeResult.Fixed) diskBytes = footer.DiskBytes;
            else if (vhd == VhdProbeResult.NotVhd && diskBytes < SectorBytes) problem = "it is smaller than one sector";
            if (problem == null) return true;
            Logger.Log("[Amiga] hard disk '" + name + "' not mounted: " + problem + ".", Logger.LogLevel.Warning);
            return false;
        }

        // Kickstart 3.0 and 3.1 name a block of an IDE disk by cylinder, head and sector, so they reach whole
        // cylinders only (measured: the commands they send). Null when the disk ends with a whole cylinder.
        public static string? UnreadEndNote(long diskBytes, AtaDiskConfig disk)
        {
            long cylinderBytes = (long)disk.Heads * disk.SectorsPerTrack * SectorBytes;
            long unread = diskBytes - (disk.Cylinders * cylinderBytes);
            if (unread == 0) return null;
            CultureInfo numbers = CultureInfo.InvariantCulture;
            if (unread < 0)
            {
                return "This disk is smaller than " + cylinderBytes.ToString("N0", numbers)
                    + " bytes, one cylinder of the drive. Kickstart 3.0 and 3.1 give a read error past its end.";
            }
            return "Kickstart 3.0 and 3.1 cannot read the last " + unread.ToString("N0", numbers)
                + " bytes of this disk: they read whole cylinders of " + cylinderBytes.ToString("N0", numbers)
                + " bytes only. A partition that ends there gives read errors.";
        }
    }
}
