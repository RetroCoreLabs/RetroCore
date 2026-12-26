//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// Unit status, CSW bits 32-39: conditions the device or control unit reports
    /// (GA22-7000-4 "Channel Status Word", page 228; "Unit Status Conditions").
    /// </summary>
    [Flags]
    public enum S370UnitStatus : byte
    {
        /// <summary>No condition.</summary>
        None = 0,

        /// <summary>Bit 32: the device wants attention (an operator key, a 3270 Enter).</summary>
        Attention = 0x80,

        /// <summary>Bit 33: status modifier (a search matched; the channel skips one CCW).</summary>
        StatusModifier = 0x40,

        /// <summary>Bit 34: control unit end.</summary>
        ControlUnitEnd = 0x20,

        /// <summary>Bit 35: busy.</summary>
        Busy = 0x10,

        /// <summary>Bit 36: channel end, the data transfer is over.</summary>
        ChannelEnd = 0x08,

        /// <summary>Bit 37: device end, the device has finished.</summary>
        DeviceEnd = 0x04,

        /// <summary>Bit 38: unit check; the reason is in the sense bytes.</summary>
        UnitCheck = 0x02,

        /// <summary>Bit 39: unit exception, an unusual end (end of file, tape mark).</summary>
        UnitException = 0x01,
    }

    /// <summary>
    /// Channel status, CSW bits 40-47: conditions the channel reports (GA22-7000-4 page 228;
    /// "Channel Status Conditions").
    /// </summary>
    [Flags]
    public enum S370ChannelStatus : byte
    {
        /// <summary>No condition.</summary>
        None = 0,

        /// <summary>Bit 40: program-controlled interruption (the CCW's PCI flag).</summary>
        ProgramControlledInterruption = 0x80,

        /// <summary>Bit 41: incorrect length.</summary>
        IncorrectLength = 0x40,

        /// <summary>Bit 42: program check (bad CAW, CCW or address).</summary>
        ProgramCheck = 0x20,

        /// <summary>Bit 43: protection check (key mismatch on a storage access).</summary>
        ProtectionCheck = 0x10,

        /// <summary>Bit 44: channel data check.</summary>
        ChannelDataCheck = 0x08,

        /// <summary>Bit 45: channel control check.</summary>
        ChannelControlCheck = 0x04,

        /// <summary>Bit 46: interface control check.</summary>
        InterfaceControlCheck = 0x02,

        /// <summary>Bit 47: chaining check.</summary>
        ChainingCheck = 0x01,
    }
}
