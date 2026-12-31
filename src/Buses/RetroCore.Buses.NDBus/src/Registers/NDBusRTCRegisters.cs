//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-06.015.02 ND-100 Functional Description, section 6.9.2 The Real-Time Clock (the clock on the ND-100 CPU board, device 10-13 octal)
//   ND-06.019.01 ND-10 device programming instructions, PDF pages 240-241 (clock and parity 1210), 245-249 (real time clock 1024), 250-251 (programmable clock 1166)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of the real time clock, as word registers from the device number.
    /// </summary>
    public enum NDBusRtcRegister
    {
        /// <summary>
        /// Read clock, IOX base+0.
        /// </summary>
        [Description("Read clock, IOX base+0: the ND-100 clock and the NORD-10 clock 1210 return 0, the NORD-10 clocks 1024 and 1166 return the value of the counter")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadClock = 0,

        /// <summary>
        /// Clear real time clock counter, IOX base+1.
        /// </summary>
        [Description("Clear real time clock counter, IOX base+1: on the ND-100 the next clock pulse comes 20 ms later, on the 1024 and 1166 the word is the number of clock periods between interrupts")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteDivisor = 1,

        /// <summary>
        /// Read real time clock status, IOX base+2.
        /// </summary>
        [Description("Read real time clock status, IOX base+2")]
        [ChipRegisterBits(typeof(NDBusRtcStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadStatus = 2,

        /// <summary>
        /// Set real time clock status, IOX base+3.
        /// </summary>
        [Description("Set real time clock status, IOX base+3: write the control word")]
        [ChipRegisterBits(typeof(NDBusRtcControlBits), Access = RegisterAccess.WriteOnly)]
        WriteControl = 3,
    }

    /// <summary>
    /// Status word of the real time clock (IOX base+2).
    /// </summary>
    [Flags]
    public enum NDBusRtcStatusBits : ushort
    {
        /// <summary>
        /// Interrupt enabled, bit 0.
        /// </summary>
        [Description("Interrupt enabled, bit 0: the clock gives an interrupt on level 13 at the next clock pulse; cleared by a serviced IDENT")]
        InterruptEnabled = 1 << 0,

        /// <summary>
        /// External hold pulse has occurred, bit 2.
        /// </summary>
        [Description("External hold pulse has occurred, bit 2 (1024 and 1166 only)")]
        ExternalHoldOccurred = 1 << 2,

        /// <summary>
        /// Ready for transfer, bit 3.
        /// </summary>
        [Description("Ready for transfer, bit 3: a clock pulse has occurred")]
        ReadyForTransfer = 1 << 3,
    }

    /// <summary>
    /// Control word of the real time clock (IOX base+3).
    /// </summary>
    [Flags]
    public enum NDBusRtcControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt on ready for transfer, bit 0.
        /// </summary>
        [Description("Enable interrupt on ready for transfer, bit 0")]
        InterruptEnable = 1 << 0,

        /// <summary>
        /// Select frequency, bits 10-11.
        /// </summary>
        [Description("Select frequency, bits 10-11: 0 stop, 1 is 100 microseconds, 2 is 10 microseconds, 3 is 1 microsecond (1024 and 1166 only)")]
        SelectFrequency = 3 << 10,

        /// <summary>
        /// Enable external hold signal, bit 12.
        /// </summary>
        [Description("Enable external hold signal, bit 12 (1024 and 1166 only)")]
        ExternalHoldEnable = 1 << 12,

        /// <summary>
        /// Clear ready for transfer, bit 13.
        /// </summary>
        [Description("Clear ready for transfer, bit 13")]
        ClearReadyForTransfer = 1 << 13,

        /// <summary>
        /// Clear external hold occurred, bit 14.
        /// </summary>
        [Description("Clear external hold occurred, bit 14 (1024 and 1166 only)")]
        ClearExternalHold = 1 << 14,

        /// <summary>
        /// Start the clock, bit 15.
        /// </summary>
        [Description("Start the clock, bit 15: the counter is loaded again (1024 and 1166 only)")]
        RestartClock = 1 << 15,
    }
}
