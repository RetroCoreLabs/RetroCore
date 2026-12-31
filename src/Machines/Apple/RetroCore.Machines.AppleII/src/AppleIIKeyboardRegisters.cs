//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Apple IIe Technical Reference Manual, chapter 2, table 2-2 and Reading the Keyboard
//   Apple II Reference Manual (1979), tables 1 (keyboard special locations) and 22 (built-in I/O locations)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Registers of the Apple II keyboard, as offsets from $C000.
    /// </summary>
    public enum AppleIIKeyboardRegister
    {
        /// <summary>
        /// Character of the last key and its strobe, $C000.
        /// </summary>
        [Description("Character of the last key and its strobe, $C000; on a IIe a write turns 80STORE off")]
        [ChipRegisterBits(typeof(AppleIIKeyboardDataBits), Access = RegisterAccess.ReadWrite)]
        KeyboardData = 0x00,

        /// <summary>
        /// Any access clears the strobe, $C010.
        /// </summary>
        [Description("Any access clears the strobe, $C010; on a IIe bit 7 says whether a key is down")]
        [ChipRegisterBits(typeof(AppleIIKeyDownBits), Access = RegisterAccess.ReadHasSideEffects)]
        ClearStrobe = 0x10,
    }

    /// <summary>
    /// Keyboard data ($C000).
    /// </summary>
    [Flags]
    public enum AppleIIKeyboardDataBits : byte
    {
        /// <summary>
        /// ASCII code of the key, bits 0-6.
        /// </summary>
        [Description("ASCII code of the key, bits 0-6")]
        Character = 127 << 0,

        /// <summary>
        /// A key was pressed since the strobe was cleared, bit 7.
        /// </summary>
        [Description("A key was pressed since the strobe was cleared, bit 7")]
        Strobe = 1 << 7,
    }

    /// <summary>
    /// Clear strobe address ($C010) of a IIe.
    /// </summary>
    [Flags]
    public enum AppleIIKeyDownBits : byte
    {
        /// <summary>
        /// ASCII code of the key, bits 0-6.
        /// </summary>
        [Description("ASCII code of the key, bits 0-6")]
        Character = 127 << 0,

        /// <summary>
        /// A key is held down, bit 7.
        /// </summary>
        [Description("A key is held down, bit 7")]
        AnyKeyDown = 1 << 7,
    }
}
