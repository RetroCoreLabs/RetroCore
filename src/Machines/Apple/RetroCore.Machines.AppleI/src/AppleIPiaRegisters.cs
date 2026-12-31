//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Apple-1 Operation Manual (1976), Software Considerations, PIA Internal Registers
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleI
{
    /// <summary>
    /// Registers of the Apple-1 keyboard and display interface, as address bits 0 and 1.
    /// </summary>
    public enum AppleIPiaRegister
    {
        /// <summary>
        /// Keyboard data, $D010.
        /// </summary>
        [Description("Keyboard data, $D010; reading it clears key ready")]
        [ChipRegisterBits(typeof(AppleIKeyboardDataBits), Access = RegisterAccess.ReadHasSideEffects)]
        KeyboardData = 0,

        /// <summary>
        /// Keyboard control, $D011.
        /// </summary>
        [Description("Keyboard control, $D011; a write is not kept here")]
        [ChipRegisterBits(typeof(AppleIKeyboardControlBits), Access = RegisterAccess.ReadWrite)]
        KeyboardControl = 1,

        /// <summary>
        /// Display data, $D012.
        /// </summary>
        [Description("Display data, $D012; a write shows a character")]
        [ChipRegisterBits(typeof(AppleIDisplayDataBits), Access = RegisterAccess.ReadWrite)]
        DisplayData = 2,

        /// <summary>
        /// Display control, $D013.
        /// </summary>
        [Description("Display control, $D013; reads 0 and a write is not kept here")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DisplayControl = 3,
    }

    /// <summary>
    /// Keyboard data ($D010).
    /// </summary>
    [Flags]
    public enum AppleIKeyboardDataBits : byte
    {
        /// <summary>
        /// ASCII code of the key, bits 0-6.
        /// </summary>
        [Description("ASCII code of the key, bits 0-6")]
        Character = 127 << 0,

        /// <summary>
        /// Always 1 after a key, bit 7.
        /// </summary>
        [Description("Always 1 after a key, bit 7")]
        AlwaysOne = 1 << 7,
    }

    /// <summary>
    /// Keyboard control ($D011).
    /// </summary>
    [Flags]
    public enum AppleIKeyboardControlBits : byte
    {
        /// <summary>
        /// Key ready, bit 7.
        /// </summary>
        [Description("Key ready, bit 7")]
        KeyReady = 1 << 7,
    }

    /// <summary>
    /// Display data ($D012).
    /// </summary>
    [Flags]
    public enum AppleIDisplayDataBits : byte
    {
        /// <summary>
        /// ASCII code to show, bits 0-6.
        /// </summary>
        [Description("ASCII code to show, bits 0-6")]
        Character = 127 << 0,

        /// <summary>
        /// Input from the display, bit 7.
        /// </summary>
        [Description("Display busy, bit 7: 1 = busy, 0 = ready; always 0 here")]
        DisplayStatus = 1 << 7,
    }
}
