//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   TDV 2215 circuit drawing, signal names C0 to DISBRD, ATRW to /DISSEL, RXPR1, MOBAC, /CAR, /CI (as cited in TdvControlPorts.cs)
//   src/docs/tdv2200-9s-hardware-facts.md, attribute values measured on the TDV 2200/9 S firmware
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.TdvFamily
{
    /// <summary>
    /// The last values written to the two write-only control latches.
    /// </summary>
    public enum TdvLatchRegister
    {
        /// <summary>
        /// Last value written to control port 1.
        /// </summary>
        [Description("Last value written to control port 1 (I/O port 0x50)")]
        [ChipRegisterBits(typeof(TdvControlPort1Bits), Access = RegisterAccess.ReadOnly)]
        ControlPort1 = 0,

        /// <summary>
        /// Last value written to control port 2.
        /// </summary>
        [Description("Last value written to control port 2 (I/O port 0x60)")]
        [ChipRegisterBits(typeof(TdvControlPort2Bits), Access = RegisterAccess.ReadOnly)]
        ControlPort2 = 1,
    }

    /// <summary>
    /// Status port (74LS240 U82), a read of I/O port 0x60.
    /// </summary>
    [Flags]
    public enum TdvStatusPortBits : byte
    {
        /// <summary>
        /// RXPR1.
        /// </summary>
        [Description("RXPR1: receive line of the printer interface, 1 = printer busy")]
        PrinterBusy = 1 << 0,

        /// <summary>
        /// MOBAC.
        /// </summary>
        [Description("MOBAC: /RTS and /DTR of channel A are both high")]
        ModemLinesOff = 1 << 1,

        /// <summary>
        /// /CAR.
        /// </summary>
        [Description("/CAR: carrier from the line interface, 0 = carrier present")]
        CarrierN = 1 << 2,

        /// <summary>
        /// /CI.
        /// </summary>
        [Description("/CI: calling indicator from the line interface, 0 = calling")]
        CallingIndicatorN = 1 << 3,
    }

    /// <summary>
    /// Attribute stored beside each character. The TDV 2215 has bits 0 to 3 only.
    /// </summary>
    [Flags]
    public enum TdvAttributeBits : byte
    {
        /// <summary>
        /// Inverse video.
        /// </summary>
        [Description("Inverse video. Values 14 (double width) and 15 (invisible) in bits 0 to 3 are codes of their own")]
        Inverse = 1 << 0,

        /// <summary>
        /// Low intensity.
        /// </summary>
        [Description("Low intensity")]
        LowIntensity = 1 << 1,

        /// <summary>
        /// Underline.
        /// </summary>
        [Description("Underline")]
        Underline = 1 << 2,

        /// <summary>
        /// Blink.
        /// </summary>
        [Description("Blink")]
        Blink = 1 << 3,

        /// <summary>
        /// TDV 2200/9 S.
        /// </summary>
        [Description("TDV 2200/9 S: character set number, low bit")]
        CharacterSetLow = 1 << 6,

        /// <summary>
        /// TDV 2200/9 S.
        /// </summary>
        [Description("TDV 2200/9 S: character set number, high bit")]
        CharacterSetHigh = 1 << 7,
    }
}
