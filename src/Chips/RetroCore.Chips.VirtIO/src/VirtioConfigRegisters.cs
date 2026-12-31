//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   OASIS Virtual I/O Device (VIRTIO) Version 1.2, sections 4.2.2 (register layout), 5.1.4, 5.2.4, 5.7.4 and 5.8.4 (configuration of net, block, GPU and input)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.VirtIO
{
    /// <summary>
    /// Configuration of the network card.
    /// </summary>
    public enum VirtioNetConfigRegister
    {
        /// <summary>
        /// Address of the card, first byte.
        /// </summary>
        [Description("Address of the card, first byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Mac0 = 0,

        /// <summary>
        /// Address of the card, second byte.
        /// </summary>
        [Description("Address of the card, second byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Mac1 = 1,

        /// <summary>
        /// Address of the card, third byte.
        /// </summary>
        [Description("Address of the card, third byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Mac2 = 2,

        /// <summary>
        /// Address of the card, fourth byte.
        /// </summary>
        [Description("Address of the card, fourth byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Mac3 = 3,

        /// <summary>
        /// Address of the card, fifth byte.
        /// </summary>
        [Description("Address of the card, fifth byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Mac4 = 4,

        /// <summary>
        /// Address of the card, last byte.
        /// </summary>
        [Description("Address of the card, last byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Mac5 = 5,

        /// <summary>
        /// State of the network line, low byte.
        /// </summary>
        [Description("State of the network line, low byte")]
        [ChipRegisterBits(typeof(VirtioNetStatusBits), Access = RegisterAccess.ReadOnly)]
        StatusLow = 6,
    }

    /// <summary>
    /// Configuration of the disc.
    /// </summary>
    public enum VirtioBlkConfigRegister
    {
        /// <summary>
        /// Size of the disc in sectors of 512 bytes, low half.
        /// </summary>
        [Description("Size of the disc in sectors of 512 bytes, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        CapacityLow = 0,

        /// <summary>
        /// Size of the disc in sectors, high half.
        /// </summary>
        [Description("Size of the disc in sectors, high half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        CapacityHigh = 4,
    }

    /// <summary>
    /// Configuration of the display.
    /// </summary>
    public enum VirtioGpuConfigRegister
    {
        /// <summary>
        /// What happened that the driver has not seen.
        /// </summary>
        [Description("What happened that the driver has not seen")]
        [ChipRegisterBits(typeof(VirtioGpuEventBits), Access = RegisterAccess.ReadOnly)]
        EventsRead = 0,

        /// <summary>
        /// Write a 1 to clear an event.
        /// </summary>
        [Description("Write a 1 to clear an event")]
        [ChipRegisterBits(typeof(VirtioGpuEventBits), Access = RegisterAccess.WriteOnly)]
        EventsClear = 4,

        /// <summary>
        /// Number of screens.
        /// </summary>
        [Description("Number of screens")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ScreenCount = 8,

        /// <summary>
        /// Number of 3D command sets; 0 here.
        /// </summary>
        [Description("Number of 3D command sets; 0 here")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        CapabilitySets = 12,
    }

    /// <summary>
    /// Configuration of the keyboard or mouse.
    /// </summary>
    public enum VirtioInputConfigRegister
    {
        /// <summary>
        /// What to ask: 1 name, 2 serial, 3 IDs, 10 properties, 11 events, 12 range (hex).
        /// </summary>
        [Description("What to ask: 1 name, 2 serial, 3 IDs, 10 properties, 11 events, 12 range (hex)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Select = 0,

        /// <summary>
        /// Which event type or axis the question is about.
        /// </summary>
        [Description("Which event type or axis the question is about")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SubSelect = 1,

        /// <summary>
        /// Length of the answer in bytes; 0 = no answer.
        /// </summary>
        [Description("Length of the answer in bytes; 0 = no answer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Size = 2,
    }

    /// <summary>
    /// Bits of the network state.
    /// </summary>
    [Flags]
    public enum VirtioNetStatusBits : byte
    {
        /// <summary>
        /// The line is connected.
        /// </summary>
        [Description("The line is connected")]
        LinkUp = 1 << 0,

        /// <summary>
        /// The driver should tell the network where it is.
        /// </summary>
        [Description("The driver should tell the network where it is")]
        Announce = 1 << 1,
    }

    /// <summary>
    /// Bits of the display events.
    /// </summary>
    [Flags]
    public enum VirtioGpuEventBits : uint
    {
        /// <summary>
        /// The size or number of screens changed.
        /// </summary>
        [Description("The size or number of screens changed")]
        Display = 1u << 0,
    }
}
