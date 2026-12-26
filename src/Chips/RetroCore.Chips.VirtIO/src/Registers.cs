//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Virtual I/O Device (VIRTIO) Version 1.2, OASIS Committee Specification 01: section 4.2.2
//   (MMIO device register layout: offsets, names, read or write), 2.1 (device status bits).
//
// The register map the chip browser (chip.ports, chip.read, chip.dump) shows for a virtio-mmio
// window. Each value is the byte offset from the window's base; the chip browser reads one byte
// per register, the lowest byte of the 32-bit register. Registers the spec makes write-only are
// marked so; the device configuration space at 0x100 is the device's own and is not listed.
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.VirtIO
{
    /// <summary>
    /// The virtio-mmio version 2 registers.
    /// </summary>
    public enum VirtioMmioRegister : uint
    {
        /// <summary>
        /// The magic value.
        /// </summary>
        [Description("MagicValue: 0x74726976, \"virt\"")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        MagicValue = 0x000,

        /// <summary>
        /// The transport version.
        /// </summary>
        [Description("Version: 2, the non-legacy interface")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Version = 0x004,

        /// <summary>
        /// The device type.
        /// </summary>
        [Description("DeviceID: 0 = empty slot, 1 net, 2 block, 4 entropy, 16 GPU, 18 input")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DeviceId = 0x008,

        /// <summary>
        /// The vendor.
        /// </summary>
        [Description("VendorID: 0x554D4551, \"QEMU\"")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        VendorId = 0x00C,

        /// <summary>
        /// The device's feature bits, the word chosen by DeviceFeaturesSel.
        /// </summary>
        [Description("DeviceFeatures: 32 of the device's feature bits, the word DeviceFeaturesSel picks")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DeviceFeatures = 0x010,

        /// <summary>
        /// Picks the DeviceFeatures word.
        /// </summary>
        [Description("DeviceFeaturesSel: 0 = bits 0-31, 1 = bits 32-63")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        DeviceFeaturesSel = 0x014,

        /// <summary>
        /// The driver's accepted feature bits, the word chosen by DriverFeaturesSel.
        /// </summary>
        [Description("DriverFeatures: 32 of the feature bits the driver accepts")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        DriverFeatures = 0x020,

        /// <summary>
        /// Picks the DriverFeatures word.
        /// </summary>
        [Description("DriverFeaturesSel: 0 = bits 0-31, 1 = bits 32-63")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        DriverFeaturesSel = 0x024,

        /// <summary>
        /// Picks the queue the queue registers act on.
        /// </summary>
        [Description("QueueSel: the virtqueue the Queue registers act on")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        QueueSel = 0x030,

        /// <summary>
        /// The largest size the selected queue may have.
        /// </summary>
        [Description("QueueNumMax: the most entries the selected queue may have; 0 = no such queue")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        QueueNumMax = 0x034,

        /// <summary>
        /// The size of the selected queue.
        /// </summary>
        [Description("QueueNum: entries in the selected queue (write-only in the spec; this model reads it back)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        QueueNum = 0x038,

        /// <summary>
        /// Whether the selected queue is in use.
        /// </summary>
        [Description("QueueReady: 1 = the selected queue is in use")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        QueueReady = 0x044,

        /// <summary>
        /// Tells the device a queue has new buffers.
        /// </summary>
        [Description("QueueNotify: write a queue index to have the device serve it")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        QueueNotify = 0x050,

        /// <summary>
        /// Why the interrupt is up.
        /// </summary>
        [Description("InterruptStatus: why the interrupt line is up")]
        [ChipRegisterBits(typeof(VirtioInterruptBits), Access = RegisterAccess.ReadOnly)]
        InterruptStatus = 0x060,

        /// <summary>
        /// Clears interrupt reasons.
        /// </summary>
        [Description("InterruptACK: write the InterruptStatus bits that were handled")]
        [ChipRegisterBits(typeof(VirtioInterruptBits), Access = RegisterAccess.WriteOnly)]
        InterruptAck = 0x064,

        /// <summary>
        /// The device status.
        /// </summary>
        [Description("Status: the device status bits; writing 0 resets the device")]
        [ChipRegisterBits(typeof(VirtioStatusBits), Access = RegisterAccess.ReadWrite)]
        Status = 0x070,

        /// <summary>
        /// Low word of the selected queue's descriptor table address.
        /// </summary>
        [Description("QueueDescLow: descriptor table address of the selected queue, low word (write-only in the spec; this model reads it back)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        QueueDescLow = 0x080,

        /// <summary>
        /// High word of the selected queue's descriptor table address.
        /// </summary>
        [Description("QueueDescHigh: descriptor table address, high word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        QueueDescHigh = 0x084,

        /// <summary>
        /// Low word of the selected queue's available ring address.
        /// </summary>
        [Description("QueueDriverLow: available ring address of the selected queue, low word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        QueueDriverLow = 0x090,

        /// <summary>
        /// High word of the selected queue's available ring address.
        /// </summary>
        [Description("QueueDriverHigh: available ring address, high word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        QueueDriverHigh = 0x094,

        /// <summary>
        /// Low word of the selected queue's used ring address.
        /// </summary>
        [Description("QueueDeviceLow: used ring address of the selected queue, low word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        QueueDeviceLow = 0x0A0,

        /// <summary>
        /// High word of the selected queue's used ring address.
        /// </summary>
        [Description("QueueDeviceHigh: used ring address, high word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        QueueDeviceHigh = 0x0A4,

        /// <summary>
        /// Picks the shared memory region.
        /// </summary>
        [Description("SHMSel: the shared memory region SHMLen and SHMBase describe")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ShmSel = 0x0AC,

        /// <summary>
        /// Low word of the selected region's length.
        /// </summary>
        [Description("SHMLenLow: length of the selected region; all ones = no such region (none exist here)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ShmLenLow = 0x0B0,

        /// <summary>
        /// High word of the selected region's length.
        /// </summary>
        [Description("SHMLenHigh: length, high word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ShmLenHigh = 0x0B4,

        /// <summary>
        /// Low word of the selected region's base address.
        /// </summary>
        [Description("SHMBaseLow: base address of the selected region, low word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ShmBaseLow = 0x0B8,

        /// <summary>
        /// High word of the selected region's base address.
        /// </summary>
        [Description("SHMBaseHigh: base address, high word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ShmBaseHigh = 0x0BC,

        /// <summary>
        /// Changes when the configuration space changes.
        /// </summary>
        [Description("ConfigGeneration: changes whenever the configuration space does")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ConfigGeneration = 0x0FC,
    }

    /// <summary>
    /// The device status bits (VIRTIO section 2.1).
    /// </summary>
    [Flags]
    public enum VirtioStatusBits : byte
    {
        /// <summary>
        /// The driver has seen the device.
        /// </summary>
        [Description("ACKNOWLEDGE: the driver has found the device")]
        Acknowledge = 1 << 0,

        /// <summary>
        /// The driver knows how to drive the device.
        /// </summary>
        [Description("DRIVER: the driver knows how to drive it")]
        Driver = 1 << 1,

        /// <summary>
        /// The driver is ready.
        /// </summary>
        [Description("DRIVER_OK: the driver is set up and running")]
        DriverOk = 1 << 2,

        /// <summary>
        /// Feature negotiation is done.
        /// </summary>
        [Description("FEATURES_OK: the driver accepted features the device offers")]
        FeaturesOk = 1 << 3,

        /// <summary>
        /// The device needs a reset.
        /// </summary>
        [Description("DEVICE_NEEDS_RESET: the device hit an error and stopped")]
        NeedsReset = 1 << 6,

        /// <summary>
        /// The driver gave up on the device.
        /// </summary>
        [Description("FAILED: the driver gave up on the device")]
        Failed = 1 << 7,
    }

    /// <summary>
    /// The interrupt reasons of InterruptStatus and InterruptACK.
    /// </summary>
    [Flags]
    public enum VirtioInterruptBits : byte
    {
        /// <summary>
        /// A queue's used ring has new entries.
        /// </summary>
        [Description("Used buffer: a queue's used ring has new entries")]
        UsedBuffer = 1 << 0,

        /// <summary>
        /// The configuration space changed.
        /// </summary>
        [Description("Configuration change: the configuration space changed, or the device needs a reset")]
        ConfigChange = 1 << 1,
    }
}
