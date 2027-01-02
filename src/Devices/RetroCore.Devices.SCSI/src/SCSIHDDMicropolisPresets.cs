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
    [Obsolete("Use SCSIDevicePresets.Micropolis1375 / Micropolis1375NorskData / Micropolis1355 directly")]
    public static class SCSIHDDMicropolisPresets
    {
        /// <summary>
        /// Migration helper: convert old MicropolisType enum to a
        /// <see cref="SCSIDeviceConfig"/>.
        /// </summary>
        /// <param name="type">
        /// The drive model of the older class.
        /// </param>
        /// <returns>
        /// The preset for that model; the plain Micropolis 1375 for a model that is not known.
        /// </returns>
        public static SCSIDeviceConfig FromMicropolisType(SCSIHDDMicropolis.MicropolisType type)
        {
            switch (type)
            {
                case SCSIHDDMicropolis.MicropolisType.Micropolis1375:
                    return SCSIDevicePresets.Micropolis1375;
                case SCSIHDDMicropolis.MicropolisType.Micropolis1375NorskData:
                    return SCSIDevicePresets.Micropolis1375NorskData;
                case SCSIHDDMicropolis.MicropolisType.Micropolis1355:
                    return SCSIDevicePresets.Micropolis1355;
                default:
                    return SCSIDevicePresets.Micropolis1375;
            }
        }

        /// <summary>
        /// Migration helper: create a configurable HDD from the old
        /// <see cref="SCSIHDDMicropolis.MicropolisType"/> enum.
        /// </summary>
        /// <param name="bus">
        /// The bus the drive is put on.
        /// </param>
        /// <param name="scsiId">
        /// The SCSI ID of the drive.
        /// </param>
        /// <param name="clockSpeed">
        /// The speed of the bus clock in clocks a second, or 0 when it is not known.
        /// </param>
        /// <param name="type">
        /// The drive model of the older class.
        /// </param>
        /// <returns>
        /// The drive, on the bus.
        /// </returns>
        public static SCSIFullDevice CreateFromMicropolisType(
            SCSIBus bus, byte scsiId, int clockSpeed,
            SCSIHDDMicropolis.MicropolisType type)
        {
            SCSIDeviceConfig config = FromMicropolisType(type);
            return SCSIDeviceFactory.Create(bus, scsiId, clockSpeed, config);
        }
    }
}
