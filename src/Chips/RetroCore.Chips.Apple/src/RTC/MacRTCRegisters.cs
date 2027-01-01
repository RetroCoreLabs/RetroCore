//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/apple/macrtc.cpp
//   license:BSD-3-Clause, copyright-holders:R. Belmont
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//
// References:
//   Inside Macintosh, volume III, The Real-Time Clock, pages III-36 to III-38: the command bytes and the registers
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Apple.RTC
{
    /// <summary>
    /// Registers of the Macintosh clock chip, as bits 2 to 6 of the command byte.
    /// </summary>
    public enum MacRtcRegister
    {
        /// <summary>
        /// Seconds since 1 January 1904, lowest byte.
        /// </summary>
        [Description("Seconds since 1 January 1904, lowest byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Seconds0 = 0,

        /// <summary>
        /// Seconds since 1 January 1904, second byte.
        /// </summary>
        [Description("Seconds since 1 January 1904, second byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Seconds1 = 1,

        /// <summary>
        /// Seconds since 1 January 1904, third byte.
        /// </summary>
        [Description("Seconds since 1 January 1904, third byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Seconds2 = 2,

        /// <summary>
        /// Seconds since 1 January 1904, highest byte.
        /// </summary>
        [Description("Seconds since 1 January 1904, highest byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Seconds3 = 3,

        /// <summary>
        /// Parameter RAM byte 0x10.
        /// </summary>
        [Description("Parameter RAM byte 0x10")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam10 = 8,

        /// <summary>
        /// Parameter RAM byte 0x11.
        /// </summary>
        [Description("Parameter RAM byte 0x11")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam11 = 9,

        /// <summary>
        /// Parameter RAM byte 0x12.
        /// </summary>
        [Description("Parameter RAM byte 0x12")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam12 = 10,

        /// <summary>
        /// Parameter RAM byte 0x13.
        /// </summary>
        [Description("Parameter RAM byte 0x13")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam13 = 11,

        /// <summary>
        /// Test register.
        /// </summary>
        [Description("Test register; bits 6 and 7 must be 0 in normal use")]
        [ChipRegisterBits(typeof(MacRtcTestBits), Access = RegisterAccess.WriteOnly)]
        Test = 12,

        /// <summary>
        /// Write-protect register.
        /// </summary>
        [Description("Write-protect register")]
        [ChipRegisterBits(typeof(MacRtcWriteProtectBits), Access = RegisterAccess.WriteOnly)]
        WriteProtect = 13,

        /// <summary>
        /// Parameter RAM byte 0x00.
        /// </summary>
        [Description("Parameter RAM byte 0x00")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam00 = 16,

        /// <summary>
        /// Parameter RAM byte 0x01.
        /// </summary>
        [Description("Parameter RAM byte 0x01")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam01 = 17,

        /// <summary>
        /// Parameter RAM byte 0x02.
        /// </summary>
        [Description("Parameter RAM byte 0x02")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam02 = 18,

        /// <summary>
        /// Parameter RAM byte 0x03.
        /// </summary>
        [Description("Parameter RAM byte 0x03")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam03 = 19,

        /// <summary>
        /// Parameter RAM byte 0x04.
        /// </summary>
        [Description("Parameter RAM byte 0x04")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam04 = 20,

        /// <summary>
        /// Parameter RAM byte 0x05.
        /// </summary>
        [Description("Parameter RAM byte 0x05")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam05 = 21,

        /// <summary>
        /// Parameter RAM byte 0x06.
        /// </summary>
        [Description("Parameter RAM byte 0x06")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam06 = 22,

        /// <summary>
        /// Parameter RAM byte 0x07.
        /// </summary>
        [Description("Parameter RAM byte 0x07")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam07 = 23,

        /// <summary>
        /// Parameter RAM byte 0x08.
        /// </summary>
        [Description("Parameter RAM byte 0x08")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam08 = 24,

        /// <summary>
        /// Parameter RAM byte 0x09.
        /// </summary>
        [Description("Parameter RAM byte 0x09")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam09 = 25,

        /// <summary>
        /// Parameter RAM byte 0x0A.
        /// </summary>
        [Description("Parameter RAM byte 0x0A")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam0A = 26,

        /// <summary>
        /// Parameter RAM byte 0x0B.
        /// </summary>
        [Description("Parameter RAM byte 0x0B")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam0B = 27,

        /// <summary>
        /// Parameter RAM byte 0x0C.
        /// </summary>
        [Description("Parameter RAM byte 0x0C")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam0C = 28,

        /// <summary>
        /// Parameter RAM byte 0x0D.
        /// </summary>
        [Description("Parameter RAM byte 0x0D")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam0D = 29,

        /// <summary>
        /// Parameter RAM byte 0x0E.
        /// </summary>
        [Description("Parameter RAM byte 0x0E")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam0E = 30,

        /// <summary>
        /// Parameter RAM byte 0x0F.
        /// </summary>
        [Description("Parameter RAM byte 0x0F")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ParameterRam0F = 31,
    }

    /// <summary>
    /// Test register.
    /// </summary>
    [Flags]
    public enum MacRtcTestBits : byte
    {
        /// <summary>
        /// Device control, bits 6-7.
        /// </summary>
        [Description("Device control, bits 6-7: for tests of the chip")]
        DeviceControl = 3 << 6,
    }

    /// <summary>
    /// Write-protect register.
    /// </summary>
    [Flags]
    public enum MacRtcWriteProtectBits : byte
    {
        /// <summary>
        /// Write protect, bit 7.
        /// </summary>
        [Description("Write protect, bit 7: no other register can be written")]
        WriteProtect = 1 << 7,
    }
}
