//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
}
