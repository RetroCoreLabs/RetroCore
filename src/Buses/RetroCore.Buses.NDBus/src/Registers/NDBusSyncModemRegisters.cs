//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-06.019.01 ND-10 device programming instructions, PDF pages 16-23 (NORD-10 synchronous modem programming specification)
//   Drawing 2A50 of the NORD-10 synchronous modem buffer 1050
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of the synchronous modem buffer, as word registers from the device number.
    /// </summary>
    public enum NDBusSyncModemRegister
    {
        /// <summary>
        /// Read data register, IOX base+0.
        /// </summary>
        [Description("Read data register, IOX base+0: the received character, right justified; reading resets ready for transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadData = 0,

        /// <summary>
        /// Write input and output SYN-character register, IOX base+1.
        /// </summary>
        [Description("Write input and output SYN-character register, IOX base+1")]
        [ChipRegisterBits(typeof(NDBusSyncModemSyncBits), Access = RegisterAccess.WriteOnly)]
        WriteSyncCharacter = 1,

        /// <summary>
        /// Read input status register, IOX base+2.
        /// </summary>
        [Description("Read input status register, IOX base+2")]
        [ChipRegisterBits(typeof(NDBusSyncModemInputStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadInputStatus = 2,

        /// <summary>
        /// Write input control register, IOX base+3.
        /// </summary>
        [Description("Write input control register, IOX base+3")]
        [ChipRegisterBits(typeof(NDBusSyncModemInputControlBits), Access = RegisterAccess.WriteOnly)]
        WriteInputControl = 3,

        /// <summary>
        /// Write data register, IOX base+5.
        /// </summary>
        [Description("Write data register, IOX base+5: the character to send; resets ready for transfer")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteData = 5,

        /// <summary>
        /// Read output status register, IOX base+6.
        /// </summary>
        [Description("Read output status register, IOX base+6")]
        [ChipRegisterBits(typeof(NDBusSyncModemOutputStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadOutputStatus = 6,

        /// <summary>
        /// Write output control register, IOX base+7.
        /// </summary>
        [Description("Write output control register, IOX base+7")]
        [ChipRegisterBits(typeof(NDBusSyncModemOutputControlBits), Access = RegisterAccess.WriteOnly)]
        WriteOutputControl = 7,
    }

    /// <summary>
    /// SYN-character word (IOX base+1).
    /// </summary>
    [Flags]
    public enum NDBusSyncModemSyncBits : ushort
    {
        /// <summary>
        /// SYN-character, bits 0-7.
        /// </summary>
        [Description("SYN-character, bits 0-7")]
        Character = 255 << 0,

        /// <summary>
        /// Do not write the input SYN-character register, bit 8.
        /// </summary>
        [Description("Do not write the input SYN-character register, bit 8")]
        KeepInput = 1 << 8,

        /// <summary>
        /// Do not write the output SYN-character register, bit 9.
        /// </summary>
        [Description("Do not write the output SYN-character register, bit 9")]
        KeepOutput = 1 << 9,
    }

    /// <summary>
    /// Input status word (IOX base+2).
    /// </summary>
    [Flags]
    public enum NDBusSyncModemInputStatusBits : ushort
    {
        /// <summary>
        /// Ready for transfer interrupt enabled, bit 0.
        /// </summary>
        [Description("Ready for transfer interrupt enabled, bit 0")]
        ReadyInterruptEnabled = 1 << 0,

        /// <summary>
        /// Error interrupt enabled, bit 1.
        /// </summary>
        [Description("Error interrupt enabled, bit 1")]
        ErrorInterruptEnabled = 1 << 1,

        /// <summary>
        /// Device active, bit 2.
        /// </summary>
        [Description("Device active, bit 2")]
        Active = 1 << 2,

        /// <summary>
        /// Device ready for transfer, bit 3.
        /// </summary>
        [Description("Device ready for transfer, bit 3")]
        ReadyForTransfer = 1 << 3,

        /// <summary>
        /// Inclusive OR of errors, bit 4.
        /// </summary>
        [Description("Inclusive OR of errors, bit 4: any of bits 5 to 8")]
        Error = 1 << 4,

        /// <summary>
        /// SYN-character received, bit 5, when enabled by control bit 8.
        /// </summary>
        [Description("SYN-character received, bit 5, when enabled by control bit 8")]
        SyncReceived = 1 << 5,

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
        /// Carrier error, bit 8.
        /// </summary>
        [Description("Carrier error, bit 8: carrier missing while bit 9 is on")]
        CarrierError = 1 << 8,

        /// <summary>
        /// Carrier error enabled, bit 9.
        /// </summary>
        [Description("Carrier error enabled, bit 9")]
        CarrierErrorEnabled = 1 << 9,

        /// <summary>
        /// Request to Send missing, bit 10.
        /// </summary>
        [Description("Request to Send missing, bit 10")]
        RequestToSendMissing = 1 << 10,

        /// <summary>
        /// Carrier missing, bit 11.
        /// </summary>
        [Description("Carrier missing, bit 11")]
        CarrierMissing = 1 << 11,

        /// <summary>
        /// Connect missing, bit 12.
        /// </summary>
        [Description("Connect missing, bit 12: Connect Data Set to Line is off")]
        ConnectMissing = 1 << 12,

        /// <summary>
        /// Data Set Ready missing, bit 13.
        /// </summary>
        [Description("Data Set Ready missing, bit 13")]
        DataSetReadyMissing = 1 << 13,

        /// <summary>
        /// Ready for Sending missing, bit 14.
        /// </summary>
        [Description("Ready for Sending missing, bit 14")]
        ReadyForSendingMissing = 1 << 14,

        /// <summary>
        /// Half duplex, bit 15.
        /// </summary>
        [Description("Half duplex, bit 15")]
        HalfDuplex = 1 << 15,
    }

    /// <summary>
    /// Input control word (IOX base+3).
    /// </summary>
    [Flags]
    public enum NDBusSyncModemInputControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt on device ready for transfer, bit 0.
        /// </summary>
        [Description("Enable interrupt on device ready for transfer, bit 0")]
        ReadyInterruptEnable = 1 << 0,

        /// <summary>
        /// Enable interrupt on errors, bit 1.
        /// </summary>
        [Description("Enable interrupt on errors, bit 1")]
        ErrorInterruptEnable = 1 << 1,

        /// <summary>
        /// Activate device, bit 2.
        /// </summary>
        [Description("Activate device, bit 2: Connect Data Set to Line")]
        Activate = 1 << 2,

        /// <summary>
        /// Test mode, bit 3.
        /// </summary>
        [Description("Test mode, bit 3: transmitted data is looped back to received data")]
        TestMode = 1 << 3,

        /// <summary>
        /// Device clear, bit 4.
        /// </summary>
        [Description("Device clear, bit 4")]
        DeviceClear = 1 << 4,

        /// <summary>
        /// 6 second timeout disable, bit 7.
        /// </summary>
        [Description("6 second timeout disable, bit 7")]
        TimeOutDisable = 1 << 7,

        /// <summary>
        /// SYN-character error enable, bit 8.
        /// </summary>
        [Description("SYN-character error enable, bit 8")]
        SyncErrorEnable = 1 << 8,

        /// <summary>
        /// Carrier error enable, bit 9.
        /// </summary>
        [Description("Carrier error enable, bit 9")]
        CarrierErrorEnable = 1 << 9,

        /// <summary>
        /// Receiver reset, bit 10.
        /// </summary>
        [Description("Receiver reset, bit 10: search for the SYN-character again")]
        ReceiverReset = 1 << 10,

        /// <summary>
        /// Character length, bits 11-12.
        /// </summary>
        [Description("Character length, bits 11-12: 0 is 8 bits, 1 is 7, 2 is 6, 3 is 5")]
        CharacterLength = 3 << 11,

        /// <summary>
        /// Odd/even parity, bit 13.
        /// </summary>
        [Description("Odd/even parity, bit 13: 1 is even")]
        EvenParity = 1 << 13,

        /// <summary>
        /// Parity generation and checking, bit 14.
        /// </summary>
        [Description("Parity generation and checking, bit 14")]
        ParityEnable = 1 << 14,

        /// <summary>
        /// Half duplex, bit 15.
        /// </summary>
        [Description("Half duplex, bit 15")]
        HalfDuplex = 1 << 15,
    }

    /// <summary>
    /// Output status word (IOX base+6).
    /// </summary>
    [Flags]
    public enum NDBusSyncModemOutputStatusBits : ushort
    {
        /// <summary>
        /// Ready for transfer interrupt enabled, bit 0.
        /// </summary>
        [Description("Ready for transfer interrupt enabled, bit 0")]
        ReadyInterruptEnabled = 1 << 0,

        /// <summary>
        /// Error interrupt enabled, bit 1.
        /// </summary>
        [Description("Error interrupt enabled, bit 1")]
        ErrorInterruptEnabled = 1 << 1,

        /// <summary>
        /// Device active, bit 2.
        /// </summary>
        [Description("Device active, bit 2: the modem is ready to send characters")]
        Active = 1 << 2,

        /// <summary>
        /// Device ready for transfer, bit 3.
        /// </summary>
        [Description("Device ready for transfer, bit 3")]
        ReadyForTransfer = 1 << 3,

        /// <summary>
        /// Inclusive OR of errors, bit 4.
        /// </summary>
        [Description("Inclusive OR of errors, bit 4: the same as bit 5")]
        Error = 1 << 4,

        /// <summary>
        /// SYN-character transmitted, bit 5.
        /// </summary>
        [Description("SYN-character transmitted, bit 5: the buffer was empty and the SYN-character was sent")]
        SyncTransmitted = 1 << 5,

        /// <summary>
        /// Request to Send missing, bit 10.
        /// </summary>
        [Description("Request to Send missing, bit 10")]
        RequestToSendMissing = 1 << 10,

        /// <summary>
        /// Carrier missing, bit 11.
        /// </summary>
        [Description("Carrier missing, bit 11")]
        CarrierMissing = 1 << 11,

        /// <summary>
        /// Connect missing, bit 12.
        /// </summary>
        [Description("Connect missing, bit 12")]
        ConnectMissing = 1 << 12,

        /// <summary>
        /// Data Set Ready missing, bit 13.
        /// </summary>
        [Description("Data Set Ready missing, bit 13")]
        DataSetReadyMissing = 1 << 13,

        /// <summary>
        /// Ready for Sending missing, bit 14.
        /// </summary>
        [Description("Ready for Sending missing, bit 14")]
        ReadyForSendingMissing = 1 << 14,

        /// <summary>
        /// Half duplex, bit 15.
        /// </summary>
        [Description("Half duplex, bit 15")]
        HalfDuplex = 1 << 15,
    }

    /// <summary>
    /// Output control word (IOX base+7).
    /// </summary>
    [Flags]
    public enum NDBusSyncModemOutputControlBits : ushort
    {
        /// <summary>
        /// Enable interrupt on device ready for transfer, bit 0.
        /// </summary>
        [Description("Enable interrupt on device ready for transfer, bit 0")]
        ReadyInterruptEnable = 1 << 0,

        /// <summary>
        /// Enable interrupt on errors, bit 1.
        /// </summary>
        [Description("Enable interrupt on errors, bit 1")]
        ErrorInterruptEnable = 1 << 1,

        /// <summary>
        /// Activate device, bit 2.
        /// </summary>
        [Description("Activate device, bit 2: Request to Send")]
        RequestToSend = 1 << 2,
    }
}
