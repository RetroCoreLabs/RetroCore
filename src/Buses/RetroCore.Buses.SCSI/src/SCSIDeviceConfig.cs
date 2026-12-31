//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs â€” https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// SCSI peripheral device type codes (INQUIRY byte 0, bits 4-0).
    /// </summary>
    public enum SCSIDeviceType : byte
    {
        /// <summary>
        /// Direct-access block device (hard disk).
        /// </summary>
        HardDisk = 0x00,

        /// <summary>
        /// Sequential-access device (tape).
        /// </summary>
        Tape = 0x01,

        /// <summary>
        /// CD-ROM device.
        /// </summary>
        CDROM = 0x05,

        /// <summary>
        /// Optical memory device (optical disk).
        /// </summary>
        OpticalDisk = 0x07
    }

    /// <summary>
    /// Configuration for a SCSI device â€” geometry, identity, protocol level, quirks, and timing.
    /// All parameters that BlueSCSI/ZuluSCSI let users configure are represented here.
    /// Use <see cref="SCSIDevicePresets"/> for named drive profiles.
    /// </summary>
    public sealed class SCSIDeviceConfig
    {
        #region Fields

        // Key names array â€” order matches GetValue/SetValue switch
        private static readonly string[] _configKeys = new string[]
        {
            "DeviceType",
            "Removable",
            "Cylinders",
            "Heads",
            "SectorsPerTrack",
            "SectorBytes",
            "Vendor",
            "Product",
            "Revision",
            "ScsiVersion",
            "ResponseFormat",
            "AppleModePage30",
            "SupportLun",
            "RotationRateRPM",
            "ByteTransferNs",
            "SeekTimeMs",
            "NoInquiry",
            "NonExtendedSense",
            "DensityCode",
            "WriteProtected",
            "FixedBlockOnly",
            "DriveStatusInSense",
            "CapacityFromImage",
            "ShortSenseLength",
            "MicropolisVendorCommands"
        };

        #endregion Fields

        #region Properties

        // --- Device type ---

        /// <summary>
        /// SCSI peripheral device type (INQUIRY byte 0).
        /// </summary>
        public SCSIDeviceType DeviceType { get; set; } = SCSIDeviceType.HardDisk;

        /// <summary>
        /// Removable media bit (INQUIRY byte 1, bit 7).
        /// </summary>
        public bool Removable { get; set; }

        // --- Geometry ---

        /// <summary>
        /// Number of cylinders on the drive.
        /// </summary>
        public ushort Cylinders { get; set; } = 898;

        /// <summary>
        /// Number of heads (surfaces).
        /// </summary>
        public byte Heads { get; set; } = 8;

        /// <summary>
        /// Sectors per track.
        /// </summary>
        public ushort SectorsPerTrack { get; set; } = 36;

        /// <summary>
        /// Bytes per sector (512, 1024, 2048 are common values).
        /// </summary>
        public ushort SectorBytes { get; set; } = 512;

        // --- Identity (INQUIRY response) ---

        /// <summary>
        /// Vendor identification (8 characters max, space-padded).
        /// </summary>
        public string Vendor { get; set; } = "RETROCORE";

        /// <summary>
        /// Product identification (16 characters max, space-padded).
        /// </summary>
        public string Product { get; set; } = "VIRTUAL DISK";

        /// <summary>
        /// Product revision level (4 characters max, space-padded).
        /// </summary>
        public string Revision { get; set; } = "1.00";

        // --- SCSI protocol level ---

        /// <summary>
        /// SCSI version (INQUIRY byte 2). 0x00=SCSI-1, 0x01=CCS, 0x02=SCSI-2, 0x05=SPC-3.
        /// </summary>
        public byte ScsiVersion { get; set; } = 0x02;

        /// <summary>
        /// Response data format (INQUIRY byte 3). 0x01=CCS, 0x02=SCSI-2.
        /// </summary>
        public byte ResponseFormat { get; set; } = 0x02;

        // --- Quirks ---

        /// <summary>
        /// Emit Apple vendor mode page 0x30 ("APPLE COMPUTER, INC") in MODE SENSE.
        /// Required for Apple HD SC Setup compatibility.
        /// </summary>
        public bool AppleModePage30 { get; set; }

        /// <summary>
        /// Allow LUN values greater than 0 for commands beyond INQUIRY and REQUEST SENSE.
        /// </summary>
        public bool SupportLun { get; set; }

        /// <summary>
        /// Medium rotation rate in RPM for mode page 0x04. 0 = non-rotating (SSD/flash).
        /// </summary>
        public ushort RotationRateRPM { get; set; } = 3600;

        // --- Timing ---

        /// <summary>
        /// Data byte transfer period in nanoseconds. 1600 ns = 5 MB/s (async SCSI-1).
        /// </summary>
        public int ByteTransferNs { get; set; } = 1600;

        /// <summary>
        /// Seek time simulation in milliseconds.
        /// </summary>
        public int SeekTimeMs { get; set; } = 1;

        // --- Controller quirks (TME compatibility) ---

        /// <summary>
        /// INQUIRY command is not supported â€” returns CHECK CONDITION.
        /// Required for Adaptec ACB-4000 (SunOS on Sun-2/Sun-3).
        /// </summary>
        public bool NoInquiry { get; set; }

        /// <summary>
        /// Use non-extended (4-byte) sense format instead of extended sense.
        /// Required for Adaptec ACB-4000.
        /// </summary>
        public bool NonExtendedSense { get; set; }

        /// <summary>
        /// Density code for MODE SENSE block descriptor byte 0.
        /// 0x00=default, 0x01=user data 2048B (CD-ROM), 0x05=QIC-24 (Emulex MT-02).
        /// </summary>
        public byte DensityCode { get; set; }

        /// <summary>
        /// Report as write-protected in MODE SENSE byte 2.
        /// Used by Emulex MT-02 and CD-ROM devices.
        /// </summary>
        public bool WriteProtected { get; set; }

        /// <summary>
        /// Force fixed-block I/O only (tape). All READ/WRITE use fixed block size.
        /// Required for Emulex MT-02 (always 512-byte fixed blocks).
        /// </summary>
        public bool FixedBlockOnly { get; set; }

        /// <summary>
        /// The tape drive shows its state in bytes 8 and 9 of the answer to REQUEST SENSE: no cartridge, write
        /// protected, file mark, beginning of the tape.
        /// </summary>
        /// <remarks>
        /// Wangtek 5525ES OEM manual (63156-001), section 4.11.18, figure 4-36. The bits are those of the older QIC-02
        /// tape interface. The Archive Viper has zeros there. Commodore's Amiga Unix opens a tape a second time only
        /// when the bit for the beginning of the tape is set.
        /// </remarks>
        public bool DriveStatusInSense { get; set; }

        /// <summary>
        /// Derive disk capacity from the mounted image file size rather than CHS geometry.
        /// When true, DiskSizeInBlocks is not used for READ CAPACITY â€” the actual
        /// file size / SectorBytes is returned instead. TME uses this approach exclusively.
        /// </summary>
        public bool CapacityFromImage { get; set; }

        /// <summary>
        /// Override REQUEST SENSE allocation length. 0 = use standard (18 bytes).
        /// Micropolis drives return only 4 bytes of sense data.
        /// ACB-4000 returns 4 bytes (non-extended).
        /// </summary>
        public byte ShortSenseLength { get; set; }

        /// <summary>
        /// Enable Micropolis vendor-specific commands:
        ///   0x0C INIT_DRIVE_PARAMS (receive 8 bytes)
        ///   0x0E FORMAT_ALT_TRACK
        ///   0x0F WRITE_SECTOR_BUFFER
        ///   0x10 READ_SECTOR_BUFFER
        /// Used by ND-100 series mini-computers.
        /// </summary>
        public bool MicropolisVendorCommands { get; set; }

        // --- Computed ---

        /// <summary>
        /// Total addressable blocks (sectors) on the device. Returns CHS product minus 1.
        /// </summary>
        public uint DiskSizeInBlocks
        {
            get
            {
                uint total = (uint)Cylinders * Heads * SectorsPerTrack;
                return total > 0 ? total - 1 : 0;
            }
        }

        /// <summary>
        /// Total device capacity in bytes.
        /// </summary>
        public long DiskSizeInBytes => (long)DiskSizeInBlocks * SectorBytes;

        #endregion Properties

        #region Public methods

        /// <summary>
        /// Build the INQUIRY response data buffer from this config.
        /// Returns a 56-byte buffer ready for the SCSI protocol layer.
        /// </summary>
        internal Buffer BuildInquiryData()
        {
            Buffer inq = new Buffer(56);

            // Clear and space-pad the vendor/product/revision area (bytes 8-35)
            inq.fill(0, 56, 0);
            inq.fill(8, 28, 0x20);

            // Byte 0: Peripheral device type
            inq[0] = (byte)DeviceType;

            // Byte 1: Removable media bit
            inq[1] = Removable ? (byte)0x80 : (byte)0x00;

            // Byte 2: SCSI version
            inq[2] = ScsiVersion;

            // Byte 3: Response data format
            inq[3] = ResponseFormat;

            // Byte 4: Additional length (number of bytes following this byte)
            inq[4] = 52; // 56 - 4 - 1 = 51, but we use 52 to match existing code

            // Bytes 8-15: Vendor (8 chars, space-padded)
            WriteInquiryString(inq, 8, 8, Vendor);

            // Bytes 16-31: Product (16 chars, space-padded)
            WriteInquiryString(inq, 16, 16, Product);

            // Bytes 32-35: Revision (4 chars, space-padded)
            WriteInquiryString(inq, 32, 4, Revision);

            return inq;
        }

        /// <summary>
        /// Populate an <see cref="HdInfo"/> instance from this config.
        /// </summary>
        internal void PopulateHdInfo(HdInfo target)
        {
            target.cylinders = Cylinders;
            target.heads = Heads;
            target.sectors = SectorsPerTrack;
            target.sectorbytes = SectorBytes;
        }

        /// <summary>
        /// Create a deep copy of this config.
        /// </summary>
        public SCSIDeviceConfig Clone()
        {
            return new SCSIDeviceConfig
            {
                DeviceType = DeviceType,
                Removable = Removable,
                Cylinders = Cylinders,
                Heads = Heads,
                SectorsPerTrack = SectorsPerTrack,
                SectorBytes = SectorBytes,
                Vendor = Vendor,
                Product = Product,
                Revision = Revision,
                ScsiVersion = ScsiVersion,
                ResponseFormat = ResponseFormat,
                AppleModePage30 = AppleModePage30,
                SupportLun = SupportLun,
                RotationRateRPM = RotationRateRPM,
                ByteTransferNs = ByteTransferNs,
                SeekTimeMs = SeekTimeMs,
                NoInquiry = NoInquiry,
                NonExtendedSense = NonExtendedSense,
                DensityCode = DensityCode,
                WriteProtected = WriteProtected,
                FixedBlockOnly = FixedBlockOnly,
                DriveStatusInSense = DriveStatusInSense,
                CapacityFromImage = CapacityFromImage,
                ShortSenseLength = ShortSenseLength,
                MicropolisVendorCommands = MicropolisVendorCommands
            };
        }

        /// <summary>
        /// Get the list of all configurable property names.
        /// Console commands and Avalonia UI use this for generic introspection.
        /// </summary>
        public string[] GetConfigKeys()
        {
            // Return a copy to prevent external mutation
            string[] copy = new string[_configKeys.Length];
            Array.Copy(_configKeys, copy, _configKeys.Length);
            return copy;
        }

        /// <summary>
        /// Get the current value of a config property by name.
        /// Returns the value as a string, or empty string if the key is unknown.
        /// </summary>
        public string GetValue(string key)
        {
            switch (key)
            {
                case "DeviceType": return DeviceType.ToString();
                case "Removable": return Removable.ToString();
                case "Cylinders": return Cylinders.ToString();
                case "Heads": return Heads.ToString();
                case "SectorsPerTrack": return SectorsPerTrack.ToString();
                case "SectorBytes": return SectorBytes.ToString();
                case "Vendor": return Vendor;
                case "Product": return Product;
                case "Revision": return Revision;
                case "ScsiVersion": return $"0x{ScsiVersion:X2}";
                case "ResponseFormat": return $"0x{ResponseFormat:X2}";
                case "AppleModePage30": return AppleModePage30.ToString();
                case "SupportLun": return SupportLun.ToString();
                case "RotationRateRPM": return RotationRateRPM.ToString();
                case "ByteTransferNs": return ByteTransferNs.ToString();
                case "SeekTimeMs": return SeekTimeMs.ToString();
                case "NoInquiry": return NoInquiry.ToString();
                case "NonExtendedSense": return NonExtendedSense.ToString();
                case "DensityCode": return $"0x{DensityCode:X2}";
                case "WriteProtected": return WriteProtected.ToString();
                case "FixedBlockOnly": return FixedBlockOnly.ToString();
                case "DriveStatusInSense": return DriveStatusInSense.ToString();
                case "CapacityFromImage": return CapacityFromImage.ToString();
                case "ShortSenseLength": return ShortSenseLength.ToString();
                case "MicropolisVendorCommands": return MicropolisVendorCommands.ToString();
                default: return string.Empty;
            }
        }

        /// <summary>
        /// Set a config property by name and string value.
        /// Returns true if the key was recognized and the value was parsed successfully.
        /// </summary>
        public bool SetValue(string key, string value)
        {
            switch (key)
            {
                case "DeviceType":
                    if (Enum.TryParse<SCSIDeviceType>(value, true, out var dt)) { DeviceType = dt; return true; }
                    return false;
                case "Removable":
                    if (bool.TryParse(value, out var rem)) { Removable = rem; return true; }
                    return false;
                case "Cylinders":
                    if (ushort.TryParse(value, out var cyl)) { Cylinders = cyl; return true; }
                    return false;
                case "Heads":
                    if (byte.TryParse(value, out var hd)) { Heads = hd; return true; }
                    return false;
                case "SectorsPerTrack":
                    if (ushort.TryParse(value, out var spt)) { SectorsPerTrack = spt; return true; }
                    return false;
                case "SectorBytes":
                    if (ushort.TryParse(value, out var sb)) { SectorBytes = sb; return true; }
                    return false;
                case "Vendor":
                    Vendor = value; return true;
                case "Product":
                    Product = value; return true;
                case "Revision":
                    Revision = value; return true;
                case "ScsiVersion":
                    if (TryParseHexOrDecByte(value, out var sv)) { ScsiVersion = sv; return true; }
                    return false;
                case "ResponseFormat":
                    if (TryParseHexOrDecByte(value, out var rf)) { ResponseFormat = rf; return true; }
                    return false;
                case "AppleModePage30":
                    if (bool.TryParse(value, out var ap)) { AppleModePage30 = ap; return true; }
                    return false;
                case "SupportLun":
                    if (bool.TryParse(value, out var sl)) { SupportLun = sl; return true; }
                    return false;
                case "RotationRateRPM":
                    if (ushort.TryParse(value, out var rpm)) { RotationRateRPM = rpm; return true; }
                    return false;
                case "ByteTransferNs":
                    if (int.TryParse(value, out var btn)) { ByteTransferNs = btn; return true; }
                    return false;
                case "SeekTimeMs":
                    if (int.TryParse(value, out var stm)) { SeekTimeMs = stm; return true; }
                    return false;
                case "NoInquiry":
                    if (bool.TryParse(value, out var ni)) { NoInquiry = ni; return true; }
                    return false;
                case "NonExtendedSense":
                    if (bool.TryParse(value, out var nes)) { NonExtendedSense = nes; return true; }
                    return false;
                case "DensityCode":
                    if (TryParseHexOrDecByte(value, out var dc)) { DensityCode = dc; return true; }
                    return false;
                case "WriteProtected":
                    if (bool.TryParse(value, out var wp)) { WriteProtected = wp; return true; }
                    return false;
                case "FixedBlockOnly":
                    if (bool.TryParse(value, out var fbo)) { FixedBlockOnly = fbo; return true; }
                    return false;
                case "DriveStatusInSense":
                    if (bool.TryParse(value, out bool isStatusShown)) { DriveStatusInSense = isStatusShown; return true; }
                    return false;
                case "CapacityFromImage":
                    if (bool.TryParse(value, out var cfi)) { CapacityFromImage = cfi; return true; }
                    return false;
                case "ShortSenseLength":
                    if (byte.TryParse(value, out var ssl)) { ShortSenseLength = ssl; return true; }
                    return false;
                case "MicropolisVendorCommands":
                    if (bool.TryParse(value, out var mvc)) { MicropolisVendorCommands = mvc; return true; }
                    return false;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Format a one-line summary: "HardDisk 8H/898C/36S/512B \"MICROPOL 1375\""
        /// </summary>
        public string ToSummaryString()
        {
            if (DeviceType == SCSIDeviceType.Tape)
                return $"{DeviceType} --/--/--/{SectorBytes}B \"{Vendor.TrimEnd()} {Product.TrimEnd()}\"";

            if (DeviceType == SCSIDeviceType.CDROM)
                return $"{DeviceType} --/--/--/{SectorBytes}B \"{Vendor.TrimEnd()} {Product.TrimEnd()}\"";

            return $"{DeviceType}{(Removable ? " (removable)" : "")} {Heads}H/{Cylinders}C/{SectorsPerTrack}S/{SectorBytes}B \"{Vendor.TrimEnd()} {Product.TrimEnd()}\"";
        }

        #endregion Public methods

        #region Private methods

        private static void WriteInquiryString(Buffer buf, int offset, int maxLen, string text)
        {
            int len = text.Length;
            if (len > maxLen) len = maxLen;
            for (int i = 0; i < len; i++)
            {
                buf[offset + i] = (byte)text[i];
            }
            // Remaining bytes are already space-padded from fill()
        }

        private static bool TryParseHexOrDecByte(string value, out byte result)
        {
            if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("0X", StringComparison.OrdinalIgnoreCase))
            {
                if (byte.TryParse(value.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out result))
                    return true;
                return false;
            }
            return byte.TryParse(value, out result);
        }

        #endregion Private methods
    }
}

