//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Configuration for a SCSI device — geometry, identity, protocol level, quirks, and timing.
    /// </summary>
    /// <remarks>
    /// All parameters that BlueSCSI/ZuluSCSI let users configure are represented here. Use
    /// <see cref="SCSIDevicePresets"/> for named drive profiles.
    /// </remarks>
    public sealed class SCSIDeviceConfig
    {
        // The names of the settings, in the order they are shown.
        private static readonly string[] s_configKeys = new string[]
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
            "MicropolisVendorCommands",
            "UnitAttention",
            "ChecksLogicalUnit"
        };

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
        /// INQUIRY command is not supported — returns CHECK CONDITION.
        /// Required for Adaptec ACB-4000 (SunOS on Sun-2/Sun-3).
        /// </summary>
        public bool NoInquiry { get; set; }

        /// <summary>
        /// Use non-extended (4-byte) sense format instead of extended sense.
        /// Required for Adaptec ACB-4000.
        /// </summary>
        public bool NonExtendedSense { get; set; }

        /// <summary>
        /// The drive holds unit attention conditions: after power-on, after a reset and when its
        /// unit needs attention, the next command of each initiator that is not INQUIRY or
        /// REQUEST SENSE ends with CHECK CONDITION (ANSI X3.131-1994 7.9, page 83). False for a
        /// drive that must never stop a command for unit attention.
        /// </summary>
        public bool UnitAttention { get; set; } = true;

        /// <summary>
        /// The drive answers a command for a logical unit it has not with CHECK CONDITION,
        /// ILLEGAL REQUEST, logical unit not supported (ANSI X3.131-1994 7.5.3, page 75). False
        /// for a drive that carries out every command whatever unit it names.
        /// </summary>
        public bool ChecksLogicalUnit { get; set; } = true;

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
        /// </summary>
        /// <remarks>
        /// Required for Emulex MT-02 (always 512-byte fixed blocks).
        /// </remarks>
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
        /// </summary>
        /// <remarks>
        /// When true, DiskSizeInBlocks is not used for READ CAPACITY — the actual file size / SectorBytes
        /// is returned instead. TME uses this approach exclusively.
        /// </remarks>
        public bool CapacityFromImage { get; set; }

        /// <summary>
        /// Override REQUEST SENSE allocation length.
        /// </summary>
        /// <remarks>
        /// 0 = use standard (18 bytes). Micropolis drives return only 4 bytes of sense data. ACB-4000
        /// returns 4 bytes (non-extended).
        /// </remarks>
        public byte ShortSenseLength { get; set; }

        /// <summary>
        /// Takes the commands only the Micropolis drives have. The ND-100 series mini-computers use them.
        /// </summary>
        /// <remarks>
        /// - 0x0C INIT_DRIVE_PARAMS (receives 8 bytes)
        /// - 0x0E FORMAT_ALT_TRACK
        /// - 0x0F WRITE_SECTOR_BUFFER
        /// - 0x10 READ_SECTOR_BUFFER
        /// </remarks>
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

        /// <summary>
        /// Makes a copy that can be changed without changing this one.
        /// </summary>
        /// <returns>
        /// The copy, with every setting the same.
        /// </returns>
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
                MicropolisVendorCommands = MicropolisVendorCommands,
                UnitAttention = UnitAttention,
                ChecksLogicalUnit = ChecksLogicalUnit
            };
        }

        /// <summary>
        /// Gets the names of all settings. Console commands and the user interface list them from here.
        /// </summary>
        /// <returns>
        /// A new array with the names <see cref="GetValue"/> and <see cref="SetValue"/> take.
        /// </returns>
        public string[] GetConfigKeys()
        {
            // Return a copy to prevent external mutation
            string[] copy = new string[s_configKeys.Length];
            Array.Copy(s_configKeys, copy, s_configKeys.Length);
            return copy;
        }

        /// <summary>
        /// Gets the value of a setting as text.
        /// </summary>
        /// <param name="key">
        /// The name of the setting, one of <see cref="GetConfigKeys"/>.
        /// </param>
        /// <returns>
        /// The value, or an empty text when no setting has the name.
        /// </returns>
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
                case "UnitAttention": return UnitAttention.ToString();
                case "ChecksLogicalUnit": return ChecksLogicalUnit.ToString();
                default: return string.Empty;
            }
        }

        /// <summary>
        /// Sets a setting from text.
        /// </summary>
        /// <remarks>
        /// A number may be written in any way <see cref="NumberText"/> reads: a plain number is ten-based,
        /// <c>0x</c> in front makes it sixteen-based, a leading zero eight-based.
        /// </remarks>
        /// <param name="key">
        /// The name of the setting, one of <see cref="GetConfigKeys"/>.
        /// </param>
        /// <param name="value">
        /// The new value: a number, <c>true</c> or <c>false</c>, a name of <see cref="SCSIDeviceType"/>, or the
        /// text itself for the vendor, product and revision.
        /// </param>
        /// <returns>
        /// <c>true</c> when the setting was changed; <c>false</c> when no setting has the name or the value cannot be
        /// read, and then nothing has changed.
        /// </returns>
        public bool SetValue(string key, string value)
        {
            switch (key)
            {
                case "DeviceType":
                    if (Enum.TryParse<SCSIDeviceType>(value, true, out SCSIDeviceType dt)) { DeviceType = dt; return true; }
                    return false;
                case "Removable":
                    if (bool.TryParse(value, out bool rem)) { Removable = rem; return true; }
                    return false;
                case "Cylinders":
                    if (TryReadNumber(value, ushort.MaxValue, out uint cyl)) { Cylinders = (ushort)cyl; return true; }
                    return false;
                case "Heads":
                    if (TryReadNumber(value, byte.MaxValue, out uint hd)) { Heads = (byte)hd; return true; }
                    return false;
                case "SectorsPerTrack":
                    if (TryReadNumber(value, ushort.MaxValue, out uint spt)) { SectorsPerTrack = (ushort)spt; return true; }
                    return false;
                case "SectorBytes":
                    if (TryReadNumber(value, ushort.MaxValue, out uint sb)) { SectorBytes = (ushort)sb; return true; }
                    return false;
                case "Vendor":
                    Vendor = value; return true;
                case "Product":
                    Product = value; return true;
                case "Revision":
                    Revision = value; return true;
                case "ScsiVersion":
                    if (TryReadNumber(value, byte.MaxValue, out uint sv)) { ScsiVersion = (byte)sv; return true; }
                    return false;
                case "ResponseFormat":
                    if (TryReadNumber(value, byte.MaxValue, out uint rf)) { ResponseFormat = (byte)rf; return true; }
                    return false;
                case "AppleModePage30":
                    if (bool.TryParse(value, out bool ap)) { AppleModePage30 = ap; return true; }
                    return false;
                case "SupportLun":
                    if (bool.TryParse(value, out bool sl)) { SupportLun = sl; return true; }
                    return false;
                case "RotationRateRPM":
                    if (TryReadNumber(value, ushort.MaxValue, out uint rpm)) { RotationRateRPM = (ushort)rpm; return true; }
                    return false;
                case "ByteTransferNs":
                    if (TryReadNumber(value, int.MaxValue, out uint btn)) { ByteTransferNs = (int)btn; return true; }
                    return false;
                case "SeekTimeMs":
                    if (TryReadNumber(value, int.MaxValue, out uint stm)) { SeekTimeMs = (int)stm; return true; }
                    return false;
                case "NoInquiry":
                    if (bool.TryParse(value, out bool ni)) { NoInquiry = ni; return true; }
                    return false;
                case "NonExtendedSense":
                    if (bool.TryParse(value, out bool nes)) { NonExtendedSense = nes; return true; }
                    return false;
                case "DensityCode":
                    if (TryReadNumber(value, byte.MaxValue, out uint dc)) { DensityCode = (byte)dc; return true; }
                    return false;
                case "WriteProtected":
                    if (bool.TryParse(value, out bool wp)) { WriteProtected = wp; return true; }
                    return false;
                case "FixedBlockOnly":
                    if (bool.TryParse(value, out bool fbo)) { FixedBlockOnly = fbo; return true; }
                    return false;
                case "DriveStatusInSense":
                    if (bool.TryParse(value, out bool isStatusShown)) { DriveStatusInSense = isStatusShown; return true; }
                    return false;
                case "CapacityFromImage":
                    if (bool.TryParse(value, out bool cfi)) { CapacityFromImage = cfi; return true; }
                    return false;
                case "ShortSenseLength":
                    if (TryReadNumber(value, byte.MaxValue, out uint ssl)) { ShortSenseLength = (byte)ssl; return true; }
                    return false;
                case "UnitAttention":
                    if (bool.TryParse(value, out bool holdsUnitAttention)) { UnitAttention = holdsUnitAttention; return true; }
                    return false;
                case "ChecksLogicalUnit":
                    if (bool.TryParse(value, out bool checksLogicalUnit)) { ChecksLogicalUnit = checksLogicalUnit; return true; }
                    return false;
                case "MicropolisVendorCommands":
                    if (bool.TryParse(value, out bool mvc)) { MicropolisVendorCommands = mvc; return true; }
                    return false;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Describes the drive on one line, such as <c>HardDisk 8H/898C/36S/512B "MICROPOL 1375"</c>.
        /// </summary>
        /// <returns>
        /// The line.
        /// </returns>
        public string ToSummaryString()
        {
            if (DeviceType == SCSIDeviceType.Tape)
                return $"{DeviceType} --/--/--/{SectorBytes}B \"{Vendor.TrimEnd()} {Product.TrimEnd()}\"";

            if (DeviceType == SCSIDeviceType.CDROM)
                return $"{DeviceType} --/--/--/{SectorBytes}B \"{Vendor.TrimEnd()} {Product.TrimEnd()}\"";

            return $"{DeviceType}{(Removable ? " (removable)" : "")} {Heads}H/{Cylinders}C/{SectorsPerTrack}S/{SectorBytes}B \"{Vendor.TrimEnd()} {Product.TrimEnd()}\"";
        }

        /// <summary>
        /// Builds the answer to INQUIRY from this configuration.
        /// </summary>
        /// <returns>
        /// The 56 bytes of the answer.
        /// </returns>
        internal ByteStore BuildInquiryData()
        {
            ByteStore inq = new ByteStore(56);

            // Clear and space-pad the vendor/product/revision area (bytes 8-35)
            inq.Fill(0, 56, 0);
            inq.Fill(8, 28, 0x20);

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
        /// Writes the geometry of this configuration into an <see cref="HdInfo"/>.
        /// </summary>
        /// <param name="target">
        /// Gets the cylinders, heads, sectors per track and bytes per sector.
        /// </param>
        internal void PopulateHdInfo(HdInfo target)
        {
            target.Cylinders = Cylinders;
            target.Heads = Heads;
            target.SectorsPerTrack = SectorsPerTrack;
            target.SectorBytes = SectorBytes;
        }

        private static void WriteInquiryString(ByteStore buf, int offset, int maxLen, string text)
        {
            int len = text.Length;
            if (len > maxLen) len = maxLen;
            for (int i = 0; i < len; i++)
            {
                buf[offset + i] = (byte)text[i];
            }
            // Remaining bytes are already space-padded from fill()
        }

        // Reads a number that fits the setting it is for.
        private static bool TryReadNumber(string text, uint highest, out uint number)
        {
            number = 0;
            if (!NumberText.TryParse(text.AsSpan().Trim(), out ulong read) || read > highest) return false;
            number = (uint)read;
            return true;
        }
    }
}
