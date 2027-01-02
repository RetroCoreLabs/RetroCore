//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Delegate signature for the device-creation callbacks supplied by
    /// the <c>RetroCore.Devices.SCSI</c> package.
    /// </summary>
    /// <param name="bus">
    /// SCSI bus the new device attaches to.
    /// </param>
    /// <param name="scsiId">
    /// Target ID for the new device on the bus.
    /// </param>
    /// <param name="clockSpeed">
    /// Host CPU clock speed (Hz) used for timing-delay calculations,
    /// or <c>0</c> when delays are disabled.
    /// </param>
    /// <param name="config">
    /// Geometry / identity / quirk descriptor for the new device.
    /// </param>
    /// <returns>
    /// A constructed <see cref="SCSIFullDevice"/> already attached to
    /// <paramref name="bus"/>.
    /// </returns>
    public delegate SCSIFullDevice SCSIDeviceCreator(
        SCSIBus bus, byte scsiId, int clockSpeed, SCSIDeviceConfig config);

    /// <summary>
    /// Factory for creating SCSI devices from a <see cref="SCSIDeviceConfig"/>.
    /// Dispatches to the correct device class based on <see cref="SCSIDeviceType"/>.
    /// </summary>
    /// <remarks>
    /// The factory lives in <c>Buses.SCSI</c> but the device classes live
    /// in the sibling <c>RetroCore.Devices.SCSI</c>
    /// package. To avoid a circular package reference the device-creator
    /// branches are exposed as registration hooks
    /// (<see cref="HardDiskFactory"/> and friends). The Devices.SCSI
    /// package wires them up in a <c>ModuleInitializer</c> so consumers
    /// only need to reference Devices.SCSI for the factory to start
    /// returning real devices.
    /// </remarks>
    public static class SCSIDeviceFactory
    {
        /// <summary>
        /// Creator hook for <see cref="SCSIDeviceType.HardDisk"/> devices.
        /// Registered by <c>Devices.SCSI</c> at module load.
        /// </summary>
        public static SCSIDeviceCreator? HardDiskFactory { get; set; }

        /// <summary>
        /// Creator hook for removable <see cref="SCSIDeviceType.HardDisk"/>
        /// devices (SCSI floppies). Registered by <c>Devices.SCSI</c> at
        /// module load.
        /// </summary>
        public static SCSIDeviceCreator? FloppyFactory { get; set; }

        /// <summary>
        /// Creator hook for <see cref="SCSIDeviceType.CDROM"/> devices. Registered by <c>Devices.SCSI</c>
        /// at module load.
        /// </summary>
        /// <remarks>
        /// Also services <see cref="SCSIDeviceType.OpticalDisk"/> via the HDD factory (optical disks are
        /// treated as removable HDDs with larger sectors, matching the legacy dispatch).
        /// </remarks>
        public static SCSIDeviceCreator? CDROMFactory { get; set; }

        /// <summary>
        /// Creator hook for <see cref="SCSIDeviceType.Tape"/> devices.
        /// Registered by <c>Devices.SCSI</c> at module load.
        /// </summary>
        public static SCSIDeviceCreator? TapeFactory { get; set; }


        /// <summary>
        /// Create a SCSI device on the given bus from the provided configuration.
        /// </summary>
        /// <param name="bus">
        /// The SCSI bus to attach to.
        /// </param>
        /// <param name="scsiId">
        /// SCSI target ID (0-7 typically).
        /// </param>
        /// <param name="clockSpeed">
        /// CPU clock speed for timing calculations.
        /// </param>
        /// <param name="config">
        /// Device configuration (geometry, identity, quirks).
        /// </param>
        /// <returns>
        /// A fully constructed SCSI device attached to the bus.
        /// </returns>
        public static SCSIFullDevice Create(SCSIBus bus, byte scsiId, int clockSpeed, SCSIDeviceConfig config)
        {
            SCSIFullDevice device = CreateOfType(bus, scsiId, clockSpeed, config);
            device.UnitAttention = config.UnitAttention;
            device.ChecksLogicalUnit = config.ChecksLogicalUnit;
            return device;
        }

        // Makes the device of the configured type through the hook registered for it.
        private static SCSIFullDevice CreateOfType(SCSIBus bus, byte scsiId, int clockSpeed, SCSIDeviceConfig config)
        {
            switch (config.DeviceType)
            {
                case SCSIDeviceType.HardDisk:
                    // Phase 2 step 2 (Devices.SCSI) — SCSIFloppy landed.
                    // Removable HardDisk now dispatches to the floppy
                    // factory hook; fixed HardDisks fall through to the
                    // configurable HDD factory.
                    if (config.Removable && FloppyFactory != null)
                        return FloppyFactory(bus, scsiId, clockSpeed, config);
                    if (HardDiskFactory == null)
                        throw new System.InvalidOperationException(
                            "No HardDisk factory registered. Reference RetroCore.Devices.SCSI and call SCSIConfigurableHDDRegistration.Register().");
                    return HardDiskFactory(bus, scsiId, clockSpeed, config);

                case SCSIDeviceType.Tape:
                    if (TapeFactory == null)
                        throw new System.InvalidOperationException(
                            "No Tape factory registered. Reference RetroCore.Devices.SCSI and call SCSITapeRegistration.Register().");
                    return TapeFactory(bus, scsiId, clockSpeed, config);

                case SCSIDeviceType.CDROM:
                    if (CDROMFactory == null)
                        throw new System.InvalidOperationException(
                            "No CDROM factory registered. Reference RetroCore.Devices.SCSI and call SCSICDROMRegistration.Register().");
                    return CDROMFactory(bus, scsiId, clockSpeed, config);

                case SCSIDeviceType.OpticalDisk:
                    // Optical disks are essentially removable HDDs with larger sectors
                    config.Removable = true;
                    if (HardDiskFactory == null)
                        throw new System.InvalidOperationException(
                            "No HardDisk factory registered. Reference RetroCore.Devices.SCSI and call SCSIConfigurableHDDRegistration.Register().");
                    return HardDiskFactory(bus, scsiId, clockSpeed, config);

                default:
                    // Phase 2 step 1 (Devices.SCSI) — unknown / default
                    // falls through to the configurable HDD just like the
                    // legacy factory did, when registered.
                    if (HardDiskFactory == null)
                        throw new System.NotImplementedException("Devices.SCSI not yet ported");
                    return HardDiskFactory(bus, scsiId, clockSpeed, config);
            }
        }

        // Phase 2 (Devices.SCSI) — uncomment when devices land
        // The signature references SCSIHDDMicropolis.MicropolisType which lands
        // alongside SCSIHDDMicropolis in Devices.SCSI. Method is fully commented
        // so the public surface does not advertise a non-compiling API.
        //
        // /// <summary>
        // /// Migration helper: create a device from the old MicropolisType enum.
        // /// </summary>
        // public static SCSIFullDevice CreateFromMicropolisType(
        //     SCSIBus bus, byte scsiId, int clockSpeed,
        //     SCSIHDDMicropolis.MicropolisType type)
        // {
        //     SCSIDeviceConfig config = SCSIDevicePresets.FromMicropolisType(type);
        //     return Create(bus, scsiId, clockSpeed, config);
        // }
    }
}

