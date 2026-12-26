//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Buses.SCSI;

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// Wires the <see cref="SCSICDROM"/> creator into
    /// <see cref="SCSIDeviceFactory"/> at module load.
    /// </summary>
    public static class SCSICDROMRegistration
    {
        /// <summary>
        /// Idempotent factory hook registration.
        /// </summary>
        public static void Register()
        {
            SCSIDeviceFactory.CDROMFactory ??= CreateCDROM;
        }

#pragma warning disable CA2255
        [ModuleInitializer]
        internal static void Init() => Register();
#pragma warning restore CA2255

        private static SCSIFullDevice CreateCDROM(SCSIBus bus, byte scsiId, int clockSpeed, SCSIDeviceConfig config)
        {
            return new SCSICDROM(bus, scsiId, clockSpeed, config);
        }
    }
}
