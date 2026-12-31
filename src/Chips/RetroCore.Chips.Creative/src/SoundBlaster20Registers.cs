//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Creative
{
    /// <summary>
    /// The Sound Blaster 2.0's 16 I/O ports, by their offset from the base port.
    /// </summary>
    /// <remarks>
    /// The decoder (SnarkBarker board file, U8, a 74LS138 on A1-A3) ignores A0, so each function
    /// answers at an even port and the odd port after it. Creative's guide (chapter 2, Table 2-1)
    /// names the even ones.
    /// </remarks>
    public enum SoundBlaster20Port
    {
        /// <summary>
        /// C/MS music chips 1-6, data.
        /// </summary>
        [Description("C/MS music chips 1-6, data; the socket is empty from the factory, so nothing answers")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        CmsLowData = 0x0,

        /// <summary>
        /// C/MS music chips 1-6, register select.
        /// </summary>
        [Description("C/MS music chips 1-6, register select; the socket is empty from the factory")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        CmsLowAddress = 0x1,

        /// <summary>
        /// Nothing (decoder output 1 is not connected).
        /// </summary>
        [Description("Nothing on this board, decoder output 1 is not connected; Creative's guide has C/MS chips 7-12 here")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Unused2 = 0x2,

        /// <summary>
        /// Nothing (decoder output 1 is not connected).
        /// </summary>
        [Description("Nothing on this board, decoder output 1 is not connected; Creative's guide has C/MS chips 7-12 here")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Unused3 = 0x3,

        /// <summary>
        /// C/MS music chips 7-12, data.
        /// </summary>
        [Description("C/MS music chips 7-12, data; the socket is empty from the factory")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        CmsHighData = 0x4,

        /// <summary>
        /// C/MS music chips 7-12, register select.
        /// </summary>
        [Description("C/MS music chips 7-12, register select; the socket is empty from the factory")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        CmsHighAddress = 0x5,

        /// <summary>
        /// DSP reset, write only: bit 0 holds the DSP in reset.
        /// </summary>
        [Description("DSP reset")]
        [ChipRegisterBits(typeof(SoundBlaster20ResetBits), Access = RegisterAccess.WriteOnly)]
        DspReset = 0x6,

        /// <summary>
        /// Same as <see cref="DspReset"/> (A0 is not decoded).
        /// </summary>
        [Description("DSP reset again, A0 is not decoded")]
        [ChipRegisterBits(typeof(SoundBlaster20ResetBits), Access = RegisterAccess.WriteOnly)]
        DspResetAlias = 0x7,

        /// <summary>
        /// FM chip: status (read), register select (write).
        /// </summary>
        [Description("YM3812 FM chip, status (read) / register select (write)")]
        [ChipRegisterBits(typeof(SoundBlaster20FmStatusBits), Access = RegisterAccess.ReadWrite)]
        FmAddress = 0x8,

        /// <summary>
        /// FM chip: data (write).
        /// </summary>
        [Description("YM3812 FM chip, data")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        FmData = 0x9,

        /// <summary>
        /// DSP read data: the byte the DSP left for the PC.
        /// </summary>
        [Description("DSP read data, the byte the DSP left for the PC; the read says it is taken")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadData = 0xA,

        /// <summary>
        /// Same as <see cref="ReadData"/>.
        /// </summary>
        [Description("DSP read data again, A0 is not decoded")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadDataAlias = 0xB,

        /// <summary>
        /// DSP command or data (write), write-buffer status (read).
        /// </summary>
        [Description("DSP command or data (write) / Write-buffer status (read), bit 7 = 1 means wait")]
        [ChipRegisterBits(typeof(SoundBlaster20StatusBits), Access = RegisterAccess.ReadWrite)]
        WriteCommand = 0xC,

        /// <summary>
        /// Same as <see cref="WriteCommand"/>.
        /// </summary>
        [Description("DSP command again, A0 is not decoded")]
        [ChipRegisterBits(typeof(SoundBlaster20StatusBits), Access = RegisterAccess.ReadWrite)]
        WriteCommandAlias = 0xD,

        /// <summary>
        /// Read-buffer status in bit 7; the read acknowledges the DSP interrupt.
        /// </summary>
        [Description("Read-buffer status, bit 7 = 1 means a byte waits; the read clears the DSP interrupt")]
        [ChipRegisterBits(typeof(SoundBlaster20StatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        DataAvailable = 0xE,

        /// <summary>
        /// Same as <see cref="DataAvailable"/>.
        /// </summary>
        [Description("Read-buffer status again, A0 is not decoded")]
        [ChipRegisterBits(typeof(SoundBlaster20StatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        DataAvailableAlias = 0xF,
    }

    /// <summary>
    /// The one bit the card drives in its two status ports.
    /// </summary>
    [Flags]
    public enum SoundBlaster20StatusBits : byte
    {
        /// <summary>
        /// No bits.
        /// </summary>
        [Description("No bits")]
        None = 0,

        /// <summary>
        /// At base + Ch: the DSP is busy or has not taken the last byte (DSP_BUSY or DAV_DSP).
        /// At base + Eh: a byte waits for the PC (DAV_PC).
        /// </summary>
        [Description("At base + Ch the DSP is busy or has not taken the last byte, at base + Eh a byte waits for the PC")]
        Bit7 = 0x80,
    }

    /// <summary>
    /// An empty bit enum, for ports that carry a byte but need an access mark.
    /// </summary>
    [Flags]
    public enum SoundBlaster20NoBits : byte
    {
        /// <summary>
        /// No bits.
        /// </summary>
        [Description("No bits")]
        None = 0,
    }
}
