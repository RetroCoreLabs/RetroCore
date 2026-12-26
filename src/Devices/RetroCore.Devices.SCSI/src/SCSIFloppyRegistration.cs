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
    /// Wires the <see cref="SCSIFloppy"/> creator into
    /// <see cref="SCSIDeviceFactory"/> at module load.
    /// </summary>
    /// <remarks>
    /// Buses.SCSI cannot reference Devices.SCSI, so the factory exposes a
    /// <see cref="SCSIDeviceFactory.FloppyFactory"/> hook and this module
    /// initializer plugs the concrete device in. Any assembly that loads
    /// Devices.SCSI automatically gets a working
    /// <see cref="SCSIDeviceFactory.Create"/> for removable
    /// <c>HardDisk</c> targets.
    /// </remarks>
    public static class SCSIFloppyRegistration
    {
        /// <summary>
        /// Idempotent factory hook registration. Called automatically by
        /// the module initializer on first use of any type in this
        /// assembly; explicit calls are safe and supported for tests
        /// that want deterministic registration order.
        /// </summary>
        public static void Register()
        {
            SCSIDeviceFactory.FloppyFactory ??= CreateFloppy;
        }

        // CA2255 disabled here intentionally: this IS the advanced
        // scenario described by the rule — a library factory hook that
        // must be present before the consumer touches the type. Calling
        // Register() explicitly is also supported and tested.
#pragma warning disable CA2255
        [ModuleInitializer]
        internal static void Init() => Register();
#pragma warning restore CA2255

        private static SCSIFullDevice CreateFloppy(SCSIBus bus, byte scsiId, int clockSpeed, SCSIDeviceConfig config)
        {
            return new SCSIFloppy(bus, scsiId, clockSpeed, config);
        }
    }
}
