//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// The Commodore disk-drive model an <see cref="IECDiskDrive"/> presents.
    /// Selects the supported image geometry and the protocol features the drive
    /// advertises (standard serial, C128 burst, MFM/CP/M).
    /// </summary>
    public enum DriveModel
    {
        /// <summary>1541 — single-sided 5.25", 35 tracks, GCR, standard serial only.</summary>
        Vic1541,

        /// <summary>
        /// 1571 — double-sided 5.25", 70 tracks, GCR + MFM. Adds C128 burst-mode
        /// fast serial and can read MFM (CP/M) disks; required to boot C128 CP/M.
        /// </summary>
        Vic1571,

        /// <summary>1581 — 3.5" 800 KB, MFM, 80 tracks, burst-mode fast serial.</summary>
        Vic1581
    }
}
