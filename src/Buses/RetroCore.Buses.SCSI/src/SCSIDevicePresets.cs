//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Named SCSI device presets — equivalent to BlueSCSI/ZuluSCSI drive profiles.
    /// Provides ready-made configurations for common drives used by retro machines.
    /// </summary>
    public static class SCSIDevicePresets
    {
        private static readonly Dictionary<string, SCSIDeviceConfig> s_presets;
        private static readonly string[] s_presetNames;

        static SCSIDevicePresets()
        {
            s_presets = new Dictionary<string, SCSIDeviceConfig>(StringComparer.OrdinalIgnoreCase);

            // --- Hard Disks ---

            // Micropolis 1375 — 145.9 MB SCSI disk
            // Spec: 1024 cylinders, 36 sectors — actual firmware reports 898 cylinders
            // https://www.micropolis.com/support/hard-drives/1375
            // http://www.bitsavers.org/pdf/micropolis/101689d_1370.pdf
            // Sense: standard 18-byte extended (0x70 format)
            // Transfer rate: 5 MB/s (1600 ns/byte)
            s_presets["Micropolis1375"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 898,    // Spec says 1024, firmware reports 898
                Heads = 8,
                SectorsPerTrack = 36,
                SectorBytes = 512,
                Vendor = "MICROPOL",
                Product = "1375",
                Revision = "B0C",
                ScsiVersion = 0x00, // SCSI-1
                ResponseFormat = 0x01, // CCS
                MicropolisVendorCommands = true, // 0x0C/0x0E/0x0F/0x10 — from SCSIHDDMicropolis code (all variants)
                RotationRateRPM = 3600,
                ByteTransferNs = 1600, // 5 MB/s
                SeekTimeMs = 1
            };

            // Micropolis 1375 ND variant — 132 MB, 1024-byte sectors
            // Used in ND-100/ND-110 series mini-computers (Norsk Data)
            // https://www.ndwiki.org/wiki/ND-110_Satellite_9883.21238
            // Vendor-specific commands: 0x0C INIT_DRIVE_PARAMS (8 bytes),
            //   0x0E FORMAT_ALT_TRACK, 0x0F WRITE_SECTOR_BUFFER, 0x10 READ_SECTOR_BUFFER
            // Drive params: {0, 153, 4, 0, 128, 0, 64, 11}
            // Capacity: 129,312 sectors × 1024 bytes = 132,415,488 bytes (~126 MB)
            //   Verified: READ CAPACITY returns last LBA 129,311 (898×8×18−1), block size 1024
            // Sense: standard 18-byte extended (0x70 format, ASC 0x29 = UNIT ATTENTION on power-on)
            // INQUIRY: 36 bytes (alloc_len=0x24), ANSI revision 0x00
            s_presets["Micropolis1375_ND"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 898,
                Heads = 8,
                SectorsPerTrack = 18, // 18×1024 = 36×512 = 18,432 bytes/track (same physical capacity)
                SectorBytes = 1024,   // ND machines use 1024-byte sectors. Verified: image = 132,415,488 bytes
                Vendor = "NDMICROP",  // ND-specific vendor string
                Product = "1375",
                Revision = "B0C",
                ScsiVersion = 0x00,
                ResponseFormat = 0x01,
                MicropolisVendorCommands = true, // 0x0C/0x0E/0x0F/0x10 — from SCSIHDDMicropolis code (all variants)
                RotationRateRPM = 3600,
                ByteTransferNs = 1600,
                SeekTimeMs = 1
            };

            // Micropolis 1355 — 150.8 MB SCSI disk
            // Used in Sun-2 workstations
            // https://www.micropolis.com/support/hard-drives/1355
            // Spec: 1024 cylinders, 36 sectors — Sun-2 disk uses 1018 cylinders, 34 sectors
            // No revision string in INQUIRY response (just vendor + product)
            s_presets["Micropolis1355"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 1018,   // Spec says 1024, Sun-2 disk uses 1018
                Heads = 8,
                SectorsPerTrack = 34,  // Spec says 36, Sun-2 disk says 34
                SectorBytes = 512,
                Vendor = "MICROPOL",
                Product = "1355",
                Revision = "",      // No revision string
                ScsiVersion = 0x00,
                ResponseFormat = 0x01,
                MicropolisVendorCommands = true, // 0x0C/0x0E/0x0F/0x10 — from SCSIHDDMicropolis code (all variants)
                RotationRateRPM = 3600,
                ByteTransferNs = 1600,
                SeekTimeMs = 1
            };

            s_presets["SeagateST225N"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 615,
                Heads = 4,
                SectorsPerTrack = 17,
                SectorBytes = 512,
                Vendor = " SEAGATE",
                Product = "          ST225N",
                Revision = "1.00",
                ScsiVersion = 0x05,
                ResponseFormat = 0x01,
                AppleModePage30 = true,
                RotationRateRPM = 3600,
                ByteTransferNs = 1600,
                SeekTimeMs = 1
            };

            // Sun-3 default disk: geometry derived from mounted image file size.
            // CapacityFromImage=true means READ CAPACITY returns actual file size / sector bytes.
            // CHS geometry is a fallback maximum (4GB) — the actual limit comes from the image.
            s_presets["Sun3Disk"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 4096,
                Heads = 16,
                SectorsPerTrack = 63,
                SectorBytes = 512,
                CapacityFromImage = true,
                Vendor = "RETROCORE",
                Product = "Virtual Disk    ",
                Revision = "1.0 ",
                ScsiVersion = 0x01,
                ResponseFormat = 0x01,
                RotationRateRPM = 7200,
                ByteTransferNs = 100,
                SeekTimeMs = 0
            };

            // The same plain disk under a name that is right on every machine. Sun3Disk stays: saved
            // settings and the Sun machines use it.
            s_presets["GenericDisk"] = s_presets["Sun3Disk"].Clone();

            // --- CD-ROM ---

            s_presets["GenericCDROM"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.CDROM,
                Removable = true,
                Cylinders = 0,
                Heads = 0,
                SectorsPerTrack = 0,
                SectorBytes = 2048,
                Vendor = "RETROCORE",
                Product = "VIRTUAL CD",
                Revision = "1.00",
                ScsiVersion = 0x02,
                ResponseFormat = 0x02,
                RotationRateRPM = 0,
                ByteTransferNs = 6666, // ~150 KB/s (1x CD)
                SeekTimeMs = 100
            };

            s_presets["AppleCDSC"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.CDROM,
                Removable = true,
                Cylinders = 0,
                Heads = 0,
                SectorsPerTrack = 0,
                SectorBytes = 2048,
                Vendor = "APPLE",
                Product = "CD SC",
                Revision = "1.00",
                ScsiVersion = 0x02,
                ResponseFormat = 0x02,
                AppleModePage30 = true,
                RotationRateRPM = 0,
                ByteTransferNs = 6666,
                SeekTimeMs = 100
            };

            // --- Floppy ---

            s_presets["GenericSCSIFloppy"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk, // SCSI floppies use device type 0x00
                Removable = true,
                Cylinders = 80,
                Heads = 2,
                SectorsPerTrack = 18,
                SectorBytes = 512,
                Vendor = "RETROCORE",
                Product = "VIRTUAL FD",
                Revision = "1.00",
                ScsiVersion = 0x02,
                ResponseFormat = 0x02,
                RotationRateRPM = 300,
                ByteTransferNs = 20000, // ~50 KB/s
                SeekTimeMs = 6
            };

            // --- ACB-4000 (Adaptec — required for SunOS on Sun-2/Sun-3) ---

            s_presets["AdaptecACB4000"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 0,
                Heads = 0,
                SectorsPerTrack = 0,
                SectorBytes = 512,
                Vendor = "",
                Product = "",
                Revision = "",
                ScsiVersion = 0x00,
                ResponseFormat = 0x00,
                NoInquiry = true,
                NonExtendedSense = true,

                // No unit attention: the kernel of SunOS 2.0 on the Sun-2 does not start when
                // its first TEST UNIT READY after its own bus reset is refused. Measured with
                // this preset; no document at hand says what the real board does.
                UnitAttention = false,
                CapacityFromImage = true,
                RotationRateRPM = 3600,
                ByteTransferNs = 1600,
                SeekTimeMs = 1
            };

            // --- Emulex MT-02 QIC tape (required for Sun-2/Sun-3 PROMs) ---

            s_presets["EmulexMT02"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.Tape,
                Removable = true,
                UnitAttention = false,
                ChecksLogicalUnit = false,
                SectorBytes = 512,
                Vendor = "",
                Product = "",
                Revision = "",
                ScsiVersion = 0x01,    // SCSI-1 (ANSI X3.131-1986) — real MT-02 is a 1984 SCSI-1 device
                ResponseFormat = 0x01, // SCSI-1 / CCS standard INQUIRY format
                DensityCode = 0x05, // QIC-24
                WriteProtected = true,
                FixedBlockOnly = true,
                RotationRateRPM = 0,
                ByteTransferNs = 6666,
                SeekTimeMs = 0
            };

            // Emulex MT-02 with vendor ID (needed for NetBSD quirk matching)
            s_presets["EmulexMT02_NetBSD"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.Tape,
                Removable = true,
                UnitAttention = false,
                ChecksLogicalUnit = false,
                SectorBytes = 512,
                Vendor = "EMULEX",
                Product = "MT-02 QIC",
                Revision = "0000",
                ScsiVersion = 0x01,
                ResponseFormat = 0x01,
                DensityCode = 0x05,
                WriteProtected = true,
                FixedBlockOnly = true,
                RotationRateRPM = 0,
                ByteTransferNs = 6666,
                SeekTimeMs = 0
            };

            // --- TME-style generic devices (no geometry, capacity from image) ---

            s_presets["TME_Disk"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 0,
                Heads = 0,
                SectorsPerTrack = 0,
                SectorBytes = 512,
                Vendor = "TME",
                Product = "DISK",
                Revision = "0000",
                ScsiVersion = 0x01,
                ResponseFormat = 0x01,
                CapacityFromImage = true,
                RotationRateRPM = 3600,
                ByteTransferNs = 1600,
                SeekTimeMs = 1
            };

            s_presets["TME_CDROM"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.CDROM,
                Removable = true,
                SectorBytes = 2048,
                Vendor = "TME",
                Product = "CDROM",
                Revision = "0000",
                ScsiVersion = 0x01,
                ResponseFormat = 0x01,
                DensityCode = 0x01, // User data 2048B/sector
                CapacityFromImage = true,
                RotationRateRPM = 0,
                ByteTransferNs = 6666,
                SeekTimeMs = 100
            };

            s_presets["TME_Tape"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.Tape,
                Removable = true,
                UnitAttention = false,
                ChecksLogicalUnit = false,
                SectorBytes = 512,
                Vendor = "TME",
                Product = "TAPE",
                Revision = "0000",
                ScsiVersion = 0x01,
                ResponseFormat = 0x01,
                RotationRateRPM = 0,
                ByteTransferNs = 6666,
                SeekTimeMs = 0
            };

            // --- Tape ---

            s_presets["GenericTape"] = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.Tape,
                Removable = true,
                UnitAttention = false,
                ChecksLogicalUnit = false,
                Cylinders = 0,
                Heads = 0,
                SectorsPerTrack = 0,
                SectorBytes = 512,
                Vendor = "RETROCORE",
                Product = "VIRTUAL TAPE",
                Revision = "1.00",
                ScsiVersion = 0x02,
                ResponseFormat = 0x02,
                RotationRateRPM = 0,
                ByteTransferNs = 6666,
                SeekTimeMs = 0
            };

            // --- QIC-150 tape drive that shows its state in the sense data (required for Amiga Unix) ---

            SCSIDeviceConfig qic150 = s_presets["GenericTape"].Clone();
            qic150.DensityCode = 0x10; // QIC-150, SCSI-2 density codes
            qic150.WriteProtected = true;
            qic150.DriveStatusInSense = true;
            s_presets["QIC150Tape"] = qic150;

            // Build sorted name array
            Dictionary<string, SCSIDeviceConfig>.KeyCollection keys = s_presets.Keys;
            s_presetNames = new string[keys.Count];
            keys.CopyTo(s_presetNames, 0);
            Array.Sort(s_presetNames, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Micropolis 1375 — 145.9 MB, 512-byte sectors (generic SCSI).
        /// </summary>
        public static SCSIDeviceConfig Micropolis1375 => s_presets["Micropolis1375"].Clone();

        /// <summary>
        /// Micropolis 1375 ND variant — 132 MB, 1024-byte sectors (Norsk Data).
        /// </summary>
        public static SCSIDeviceConfig Micropolis1375NorskData => s_presets["Micropolis1375_ND"].Clone();

        /// <summary>
        /// Micropolis 1355 — 150.8 MB, 512-byte sectors (Sun-2).
        /// </summary>
        public static SCSIDeviceConfig Micropolis1355 => s_presets["Micropolis1355"].Clone();

        /// <summary>
        /// Seagate ST225N — 20 MB, default Macintosh drive.
        /// </summary>
        public static SCSIDeviceConfig SeagateST225N => s_presets["SeagateST225N"].Clone();

        /// <summary>
        /// Sun-3 disk — 512-byte sectors, minimal PROM requirements.
        /// </summary>
        public static SCSIDeviceConfig Sun3Disk => s_presets["Sun3Disk"].Clone();

        /// <summary>
        /// Generic CD-ROM — 2048-byte sectors, read-only, removable.
        /// </summary>
        public static SCSIDeviceConfig GenericCDROM => s_presets["GenericCDROM"].Clone();

        /// <summary>
        /// Apple CD SC — CD-ROM with Apple mode page 0x30.
        /// </summary>
        public static SCSIDeviceConfig AppleCDSC => s_presets["AppleCDSC"].Clone();

        /// <summary>
        /// Generic SCSI floppy — 1.44 MB, removable.
        /// </summary>
        public static SCSIDeviceConfig GenericSCSIFloppy => s_presets["GenericSCSIFloppy"].Clone();

        /// <summary>
        /// Generic tape — 512-byte default block, sequential access.
        /// </summary>
        public static SCSIDeviceConfig GenericTape => s_presets["GenericTape"].Clone();

        /// <summary>
        /// Cartridge drive for 150 MB tapes that shows its state in the sense data. For Amiga Unix.
        /// </summary>
        public static SCSIDeviceConfig QIC150Tape => s_presets["QIC150Tape"].Clone();

        /// <summary>
        /// Adaptec ACB-4000 — no INQUIRY, non-extended sense. Required for SunOS on Sun-2/Sun-3.
        /// </summary>
        public static SCSIDeviceConfig AdaptecACB4000 => s_presets["AdaptecACB4000"].Clone();

        /// <summary>
        /// Emulex MT-02 QIC tape — fixed 512B blocks, QIC-24 density. For SunOS.
        /// </summary>
        public static SCSIDeviceConfig EmulexMT02 => s_presets["EmulexMT02"].Clone();

        /// <summary>
        /// Emulex MT-02 with EMULEX vendor ID — needed for NetBSD quirk matching.
        /// </summary>
        public static SCSIDeviceConfig EmulexMT02NetBsd => s_presets["EmulexMT02_NetBSD"].Clone();

        /// <summary>
        /// TME-style generic disk — no geometry, capacity from image file.
        /// </summary>
        public static SCSIDeviceConfig TmeDisk => s_presets["TME_Disk"].Clone();

        /// <summary>
        /// TME-style CD-ROM — density 0x01, capacity from image.
        /// </summary>
        public static SCSIDeviceConfig TmeCdRom => s_presets["TME_CDROM"].Clone();

        /// <summary>
        /// TME-style tape — variable block size 512-65536.
        /// </summary>
        public static SCSIDeviceConfig TmeTape => s_presets["TME_Tape"].Clone();

        /// <summary>
        /// Finds a preset by its name.
        /// </summary>
        /// <param name="name">
        /// The name, in upper or lower case letters; one of <see cref="GetPresetNames"/>.
        /// </param>
        /// <returns>
        /// A copy the caller may change, or null when no preset has the name.
        /// </returns>
        public static SCSIDeviceConfig? GetPreset(string name)
        {
            if (s_presets.TryGetValue(name, out SCSIDeviceConfig? config))
                return config.Clone();
            return null;
        }

        /// <summary>
        /// Gets the names of all presets.
        /// </summary>
        /// <returns>
        /// A new array with the names in the order of the alphabet.
        /// </returns>
        public static string[] GetPresetNames()
        {
            string[] copy = new string[s_presetNames.Length];
            Array.Copy(s_presetNames, copy, s_presetNames.Length);
            return copy;
        }

        // Phase 2: requires SCSIHDDMicropolis.MicropolisType — port returns when SCSIHDDMicropolis lands in Devices.SCSI
        // The signature references the MicropolisType enum which lives on
        // SCSIHDDMicropolis (Devices.SCSI). The whole method is commented out
        // so the public surface does not advertise an API that cannot compile.
        // Restore verbatim alongside SCSIHDDMicropolis in Phase 2.
        //
        // /// <summary>
        // /// Migration helper: convert old MicropolisType enum to a SCSIDeviceConfig.
        // /// </summary>
        // public static SCSIDeviceConfig FromMicropolisType(SCSIHDDMicropolis.MicropolisType type)
        // {
        //     switch (type)
        //     {
        //         case SCSIHDDMicropolis.MicropolisType.Micropolis1375:
        //             return Micropolis1375;
        //         case SCSIHDDMicropolis.MicropolisType.Micropolis1375NorskData:
        //             return Micropolis1375NorskData;
        //         case SCSIHDDMicropolis.MicropolisType.Micropolis1355:
        //             return Micropolis1355;
        //         default:
        //             return Micropolis1375;
        //     }
        // }

    }
}

