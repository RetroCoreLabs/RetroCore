//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Guide to the Macintosh Family Hardware, 2nd edition, chapter 8: tables 8-4 (mouse register 0), 8-7 and 8-10 (keyboard register 0), 8-8 and 8-11 (keyboard register 2), 8-15 (register 3)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Apple.ADB
{
    /// <summary>
    /// Registers of the keyboard and the mouse on the Apple Desktop Bus.
    /// </summary>
    public enum AdbDeviceRegister
    {
        /// <summary>
        /// Keyboard register 0.
        /// </summary>
        [Description("Keyboard register 0: the next two key changes; a real read takes them away")]
        [ChipRegisterBits(typeof(AdbKeyboardKeysBits), Access = RegisterAccess.ReadHasSideEffects)]
        KeyboardKeys = 0,

        /// <summary>
        /// Keyboard register 2.
        /// </summary>
        [Description("Keyboard register 2: modifier keys and lamps, 0 is down or on")]
        [ChipRegisterBits(typeof(AdbKeyboardModifierBits), Access = RegisterAccess.ReadOnly)]
        KeyboardModifiers = 2,

        /// <summary>
        /// Keyboard register 3.
        /// </summary>
        [Description("Keyboard register 3: bus address and handler")]
        [ChipRegisterBits(typeof(AdbIdentityBits), Access = RegisterAccess.ReadWrite)]
        KeyboardIdentity = 3,

        /// <summary>
        /// Mouse register 0.
        /// </summary>
        [Description("Mouse register 0: button and movement; a real read takes the movement away")]
        [ChipRegisterBits(typeof(AdbMouseBits), Access = RegisterAccess.ReadHasSideEffects)]
        MouseMovement = 4,

        /// <summary>
        /// Mouse register 3.
        /// </summary>
        [Description("Mouse register 3: bus address and handler")]
        [ChipRegisterBits(typeof(AdbIdentityBits), Access = RegisterAccess.ReadWrite)]
        MouseIdentity = 7,
    }

    /// <summary>
    /// Keyboard register 0.
    /// </summary>
    [Flags]
    public enum AdbKeyboardKeysBits : ushort
    {
        /// <summary>
        /// Code of the second key, bits 0-6.
        /// </summary>
        [Description("Code of the second key, bits 0-6")]
        SecondKey = 127 << 0,

        /// <summary>
        /// The second key went up, bit 7.
        /// </summary>
        [Description("The second key went up, bit 7; 0 is down")]
        SecondKeyUp = 1 << 7,

        /// <summary>
        /// Code of the first key, bits 8-14.
        /// </summary>
        [Description("Code of the first key, bits 8-14")]
        FirstKey = 127 << 8,

        /// <summary>
        /// The first key went up, bit 15.
        /// </summary>
        [Description("The first key went up, bit 15; 0 is down")]
        FirstKeyUp = 1 << 15,
    }

    /// <summary>
    /// Keyboard register 2, where 0 is down or on. Bits 0 to 7 are of the extended keyboard only.
    /// </summary>
    [Flags]
    public enum AdbKeyboardModifierBits : ushort
    {
        /// <summary>
        /// Num Lock lamp, bit 0.
        /// </summary>
        [Description("Num Lock lamp, bit 0")]
        NumLockLamp = 1 << 0,

        /// <summary>
        /// Caps Lock lamp, bit 1.
        /// </summary>
        [Description("Caps Lock lamp, bit 1")]
        CapsLockLamp = 1 << 1,

        /// <summary>
        /// Scroll Lock lamp, bit 2.
        /// </summary>
        [Description("Scroll Lock lamp, bit 2")]
        ScrollLockLamp = 1 << 2,

        /// <summary>
        /// Scroll Lock key, bit 6.
        /// </summary>
        [Description("Scroll Lock key, bit 6")]
        ScrollLock = 1 << 6,

        /// <summary>
        /// Num Lock key, bit 7.
        /// </summary>
        [Description("Num Lock key, bit 7")]
        NumLock = 1 << 7,

        /// <summary>
        /// Command key, bit 8.
        /// </summary>
        [Description("Command key, bit 8")]
        Command = 1 << 8,

        /// <summary>
        /// Option key, bit 9.
        /// </summary>
        [Description("Option key, bit 9")]
        Option = 1 << 9,

        /// <summary>
        /// Shift key, bit 10.
        /// </summary>
        [Description("Shift key, bit 10")]
        Shift = 1 << 10,

        /// <summary>
        /// Control key, bit 11.
        /// </summary>
        [Description("Control key, bit 11")]
        Control = 1 << 11,

        /// <summary>
        /// Reset key, bit 12.
        /// </summary>
        [Description("Reset key, bit 12")]
        Reset = 1 << 12,

        /// <summary>
        /// Caps Lock key, bit 13.
        /// </summary>
        [Description("Caps Lock key, bit 13")]
        CapsLock = 1 << 13,

        /// <summary>
        /// Delete key, bit 14.
        /// </summary>
        [Description("Delete key, bit 14")]
        Delete = 1 << 14,
    }

    /// <summary>
    /// Mouse register 0.
    /// </summary>
    [Flags]
    public enum AdbMouseBits : ushort
    {
        /// <summary>
        /// Movement across, bits 0-6, two's complement.
        /// </summary>
        [Description("Movement across, bits 0-6, two's complement: negative is left")]
        MoveX = 127 << 0,

        /// <summary>
        /// Second button, bit 7.
        /// </summary>
        [Description("Second button, bit 7: 0 is down; always 1 on the mouse with one button")]
        SecondButtonUp = 1 << 7,

        /// <summary>
        /// Movement up and down, bits 8-14, two's complement.
        /// </summary>
        [Description("Movement up and down, bits 8-14, two's complement: negative is up")]
        MoveY = 127 << 8,

        /// <summary>
        /// Button, bit 15.
        /// </summary>
        [Description("Button, bit 15: 0 is down")]
        ButtonUp = 1 << 15,
    }

    /// <summary>
    /// Register 3 of every device.
    /// </summary>
    [Flags]
    public enum AdbIdentityBits : ushort
    {
        /// <summary>
        /// Device handler ID, bits 0-7.
        /// </summary>
        [Description("Device handler ID, bits 0-7")]
        Handler = 255 << 0,

        /// <summary>
        /// Bus address, bits 8-11.
        /// </summary>
        [Description("Bus address, bits 8-11")]
        Address = 15 << 8,

        /// <summary>
        /// The device may ask for service, bit 13.
        /// </summary>
        [Description("The device may ask for service, bit 13")]
        ServiceRequestEnable = 1 << 13,

        /// <summary>
        /// Exceptional event, bit 14.
        /// </summary>
        [Description("Exceptional event, bit 14: 1 when the device does not use it")]
        ExceptionalEvent = 1 << 14,
    }
}
