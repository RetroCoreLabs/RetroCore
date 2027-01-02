//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// How the SCSI drives of a SPARCstation differ from the general drive models.
    /// </summary>
    public static class SunScsiDrives
    {
        /// <summary>
        /// The block size of the CD-ROM drives Sun shipped.
        /// </summary>
        private const int CdromBlockBytes = 512;

        /// <summary>
        /// The target a SPARCstation has its CD-ROM drive on (the boot PROM's <c>cdrom</c>).
        /// </summary>
        private const int CdromTarget = 6;

        // The drive the "format" program of SunOS 4.1.4 calls SUN2.1G. It shows 2733 cylinders and 2
        // more it keeps for itself ("cyl 2733 alt 2 hd 19 sec 80").
        private static readonly StorageImageSize[] s_newDisks =
        {
            new StorageImageSize("SUN2.1G", "SUN2.1G", 2735, 19, 80),
        };

        /// <summary>
        /// The sizes of a new, empty disk for a SCSI target. For
        /// <c>StorageSlotRegistry.SetImageSizes</c>.
        /// </summary>
        /// <param name="target">
        /// The SCSI target.
        /// </param>
        /// <returns>
        /// The disk types SunOS knows by name that a new disk can be; none for the CD-ROM's target.
        /// </returns>
        public static IReadOnlyList<StorageImageSize> NewDiskSizes(int target)
        {
            return target == CdromTarget ? Array.Empty<StorageImageSize>() : s_newDisks;
        }

        /// <summary>
        /// Tunes a drive model before the target is made from it: the capacity follows the image, and
        /// a CD-ROM reads 512-byte blocks. For <see cref="ScsiStorageSlot"/>'s <c>adjust</c>.
        /// </summary>
        /// <param name="deviceType">
        /// The device type the model is for.
        /// </param>
        /// <param name="config">
        /// The model, changed in place.
        /// </param>
        /// <remarks>
        /// A drive strapped for 512-byte blocks at power-on, as the CD-ROM drives Sun shipped were:
        /// the Toshiba XM-3301/3401 FAQ ("Using a Toshiba 3401 CD-ROM Drive on a SPARCstation") says
        /// Sun uses 512-byte blocks, that the SunOS sr driver does not handle 2048-byte sectors, and
        /// that drives shipped to Sun carry the Sun jumper-pad setting. The SunOS CD's own label also
        /// counts 512-byte blocks ("cyl 2048 alt 0 hd 1 sec 640").
        /// </remarks>
        public static void Adjust(string deviceType, SCSIDeviceConfig config)
        {
            // READ CAPACITY reports the real image size; a CD has no geometry to take it from.
            config.CapacityFromImage = true;
            if (deviceType == ScsiStorageSlot.CdromType)
            {
                config.SectorBytes = CdromBlockBytes;
            }
        }
    }
}
