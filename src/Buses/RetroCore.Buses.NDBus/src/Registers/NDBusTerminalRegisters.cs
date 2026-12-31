//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-06.016.01 NORD-100 Input/Output System, appendix B.1 (terminal 1 on the CPU board), B.2.1 (current loop), B.2.2 (V24 modem)
//   ND-06.015.02 ND-100 Functional Description, appendix B.1, pages 279-283 (4 terminal interface)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of one terminal line, as word registers from the device number.
    /// </summary>
    public enum NDBusTerminalRegister
    {
        /// <summary>
        /// Read input data, IOX base+0.
        /// </summary>
        [Description("Read input data, IOX base+0: the last received character, right justified; reading resets data available")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadInputData = 0,

        /// <summary>
        /// Data rate selection, IOX base+1.
        /// </summary>
        [Description("Data rate selection, IOX base+1: bits 0-3 input rate, bits 4-7 output rate on the 4 and 8 line cards; no operation on the CPU board line")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteDataRate = 1,

        /// <summary>
        /// Read input status, IOX base+2.
        /// </summary>
        [Description("Read input status, IOX base+2")]
        [ChipRegisterBits(typeof(NDBusTerminalInputStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadInputStatus = 2,

        /// <summary>
        /// Set input control, IOX base+3.
        /// </summary>
        [Description("Set input control, IOX base+3: character format, test mode and the input interrupt")]
        [ChipRegisterBits(typeof(NDBusTerminalInputControlBits), Access = RegisterAccess.WriteOnly)]
        WriteInputControl = 3,

        /// <summary>
        /// Not used, IOX base+4.
        /// </summary>
        [Description("Not used, IOX base+4: returns 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadUnused = 4,

        /// <summary>
        /// Write output data, IOX base+5.
        /// </summary>
        [Description("Write output data, IOX base+5: the character to send, as many bits as the input control word gives")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteOutputData = 5,

        /// <summary>
        /// Read output status, IOX base+6.
        /// </summary>
        [Description("Read output status, IOX base+6")]
        [ChipRegisterBits(typeof(NDBusTerminalOutputStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadOutputStatus = 6,

        /// <summary>
        /// Set output control, IOX base+7.
        /// </summary>
        [Description("Set output control, IOX base+7")]
        [ChipRegisterBits(typeof(NDBusTerminalOutputControlBits), Access = RegisterAccess.WriteOnly)]
        WriteOutputControl = 7,
    }

    /// <summary>
    /// Input status word of a terminal line (IOX base+2).
    /// </summary>
    [Flags]
    public enum NDBusTerminalInputStatusBits : ushort
    {
        /// <summary>
        /// Ready for transfer interrupt enabled, bit 0.
        /// </summary>
        [Description("Ready for transfer interrupt enabled, bit 0 (level 12)")]
        InterruptEnabled = 1 << 0,

        /// <summary>
        /// Error interrupt enabled, bit 1.
        /// </summary>
        [Description("Error interrupt enabled, bit 1 (ND-06.015.02 only)")]
        ErrorInterruptEnabled = 1 << 1,

        /// <summary>
        /// Device active, bit 2.
        /// </summary>
        [Description("Device active, bit 2 (ND-06.015.02 only)")]
        Active = 1 << 2,

        /// <summary>
        /// Device ready for transfer, bit 3.
        /// </summary>
        [Description("Device ready for transfer, bit 3: a character has been received")]
        ReadyForTransfer = 1 << 3,

        /// <summary>
        /// Inclusive OR of errors, bit 4.
        /// </summary>
        [Description("Inclusive OR of errors, bit 4: any of bits 5 to 7")]
        Error = 1 << 4,

        /// <summary>
        /// Framing error, bit 5.
        /// </summary>
        [Description("Framing error, bit 5: the stop bit is missing")]
        FramingError = 1 << 5,

        /// <summary>
        /// Parity error, bit 6.
        /// </summary>
        [Description("Parity error, bit 6")]
        ParityError = 1 << 6,

        /// <summary>
        /// Overrun, bit 7.
        /// </summary>
        [Description("Overrun, bit 7: at least one character was overwritten")]
        Overrun = 1 << 7,

        /// <summary>
        /// Carrier missing, bit 11.
        /// </summary>
        [Description("Carrier missing, bit 11 (V24 modem lines)")]
        CarrierMissing = 1 << 11,

        /// <summary>
        /// Motor stopped, bit 15.
        /// </summary>
        [Description("Motor stopped, bit 15 (automatic stop of a teletype motor, ND-06.015.02 only)")]
        MotorStopped = 1 << 15,
    }

    /// <summary>
    /// Input control word of a terminal line (IOX base+3).
    /// </summary>
    [Flags]
    public enum NDBusTerminalInputControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt on device ready for transfer, bit 0.
        /// </summary>
        [Description("Enable interrupt on device ready for transfer, bit 0")]
        InterruptEnable = 1 << 0,

        /// <summary>
        /// Enable interrupt on errors, bit 1.
        /// </summary>
        [Description("Enable interrupt on errors, bit 1 (ND-06.015.02 only)")]
        ErrorInterruptEnable = 1 << 1,

        /// <summary>
        /// Activate device, bit 2.
        /// </summary>
        [Description("Activate device, bit 2 (ND-06.015.02 only)")]
        Activate = 1 << 2,

        /// <summary>
        /// Test mode, bit 3.
        /// </summary>
        [Description("Test mode, bit 3: transmitted data is looped back to received data")]
        TestMode = 1 << 3,

        /// <summary>
        /// Device clear, bit 4.
        /// </summary>
        [Description("Device clear, bit 4 (ND-06.015.02); on the V24 modem line this bit starts the time-out that breaks the connection")]
        DeviceClear = 1 << 4,

        /// <summary>
        /// Character length, bits 11-12.
        /// </summary>
        [Description("Character length, bits 11-12: 0 is 8 bits, 1 is 7, 2 is 6, 3 is 5")]
        CharacterLength = 3 << 11,

        /// <summary>
        /// Number of stop bits, bit 13.
        /// </summary>
        [Description("Number of stop bits, bit 13: 1 is one stop bit, 0 is two (1.5 for 5 bit characters)")]
        OneStopBit = 1 << 13,

        /// <summary>
        /// Parity generation and checking, bit 14.
        /// </summary>
        [Description("Parity generation and checking, bit 14: an even parity bit is added")]
        ParityEnable = 1 << 14,

        /// <summary>
        /// Motor autostop, bit 15.
        /// </summary>
        [Description("Motor autostop, bit 15 (ND-06.015.02 only)")]
        MotorAutostop = 1 << 15,
    }

    /// <summary>
    /// Output status word of a terminal line (IOX base+6).
    /// </summary>
    [Flags]
    public enum NDBusTerminalOutputStatusBits : ushort
    {
        /// <summary>
        /// Ready for transfer interrupt enabled, bit 0.
        /// </summary>
        [Description("Ready for transfer interrupt enabled, bit 0 (level 10)")]
        InterruptEnabled = 1 << 0,

        /// <summary>
        /// Error interrupt enabled, bit 1.
        /// </summary>
        [Description("Error interrupt enabled, bit 1 (ND-06.015.02 only)")]
        ErrorInterruptEnabled = 1 << 1,

        /// <summary>
        /// Device active, bit 2.
        /// </summary>
        [Description("Device active, bit 2: busy sending characters (ND-06.015.02 only)")]
        Active = 1 << 2,

        /// <summary>
        /// Device ready for transfer, bit 3.
        /// </summary>
        [Description("Device ready for transfer, bit 3: the output buffer can take a character")]
        ReadyForTransfer = 1 << 3,

        /// <summary>
        /// Inclusive OR of errors, bit 4.
        /// </summary>
        [Description("Inclusive OR of errors, bit 4 (ND-06.015.02 only)")]
        Error = 1 << 4,

        /// <summary>
        /// Framing error, bit 5.
        /// </summary>
        [Description("Framing error, bit 5: the current loop is broken (ND-06.015.02 only)")]
        LoopBroken = 1 << 5,

        /// <summary>
        /// Carrier missing, bit 11.
        /// </summary>
        [Description("Carrier missing, bit 11 (V24 modem lines)")]
        CarrierMissing = 1 << 11,

        /// <summary>
        /// Motor stopped, bit 15.
        /// </summary>
        [Description("Motor stopped, bit 15 (ND-06.015.02 only)")]
        MotorStopped = 1 << 15,
    }

    /// <summary>
    /// Output control word of a terminal line (IOX base+7).
    /// </summary>
    [Flags]
    public enum NDBusTerminalOutputControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt on device ready for transfer, bit 0.
        /// </summary>
        [Description("Enable interrupt on device ready for transfer, bit 0")]
        InterruptEnable = 1 << 0,

        /// <summary>
        /// Enable interrupt on errors, bit 1.
        /// </summary>
        [Description("Enable interrupt on errors, bit 1 (ND-06.015.02 only)")]
        ErrorInterruptEnable = 1 << 1,

        /// <summary>
        /// Activate device, bit 2.
        /// </summary>
        [Description("Activate device, bit 2 (ND-06.015.02 only)")]
        Activate = 1 << 2,
    }
}
