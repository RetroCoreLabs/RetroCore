//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.SCSI;

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// Migration helpers bridging the legacy
    /// <see cref="SCSIHDDMicropolis.MicropolisType"/> enum to the
    /// data-driven <see cref="SCSIDevicePresets"/> table.
    /// </summary>
    /// <remarks>
    /// Lives in Devices.SCSI because the <c>MicropolisType</c> enum
    /// lives on the legacy <see cref="SCSIHDDMicropolis"/> class; the
    /// preset table itself lives one tier down in Buses.SCSI and cannot
    /// reference upward. Preserves the legacy
    /// <c>SCSIDevicePresets.FromMicropolisType()</c> and
    /// <c>SCSIDeviceFactory.CreateFromMicropolisType()</c> public
    /// surfaces.
    /// </remarks>
    [Obsolete("Use SCSIDevicePresets.Micropolis1375 / Micropolis1375_ND / Micropolis1355 directly")]
    public static class SCSIHDDMicropolisPresets
    {
        /// <summary>
        /// Migration helper: convert old MicropolisType enum to a
        /// <see cref="SCSIDeviceConfig"/>.
        /// </summary>
        public static SCSIDeviceConfig FromMicropolisType(SCSIHDDMicropolis.MicropolisType type)
        {
            switch (type)
            {
                case SCSIHDDMicropolis.MicropolisType.MICORPOL_1375:
                    return SCSIDevicePresets.Micropolis1375;
                case SCSIHDDMicropolis.MicropolisType.MICORPOL_1375_ND:
                    return SCSIDevicePresets.Micropolis1375_ND;
                case SCSIHDDMicropolis.MicropolisType.MICORPOL_1355:
                    return SCSIDevicePresets.Micropolis1355;
                default:
                    return SCSIDevicePresets.Micropolis1375;
            }
        }

        /// <summary>
        /// Migration helper: create a configurable HDD from the old
        /// <see cref="SCSIHDDMicropolis.MicropolisType"/> enum.
        /// </summary>
        public static SCSIFullDevice CreateFromMicropolisType(
            SCSIBus bus, byte scsiId, int clockSpeed,
            SCSIHDDMicropolis.MicropolisType type)
        {
            SCSIDeviceConfig config = FromMicropolisType(type);
            return SCSIDeviceFactory.Create(bus, scsiId, clockSpeed, config);
        }
    }
}
