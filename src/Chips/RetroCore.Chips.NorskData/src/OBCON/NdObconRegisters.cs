//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-05.020.1 EN, ND-5000 Hardware Description, "Octobus Controller (OCTC)", PDF pages 106 to 108
//   ND-14001-1-EN, DOMINO Standard Hardware Description, chapter 4, frame format, PDF pages 125 to 128
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.NorskData.OBCON
{
    /// <summary>
    /// Registers of the octobus controller.
    /// </summary>
    public enum NdObconRegister
    {
        /// <summary>
        /// RSTS.
        /// </summary>
        [Description("RSTS (register 2, read): input ready and the number of this station")]
        [ChipRegisterBits(typeof(NdObconReceiverStatusBits), Access = RegisterAccess.ReadOnly)]
        ReceiverStatus = 0,

        /// <summary>
        /// TDATA.
        /// </summary>
        [Description("TDATA (register 4, write only): last frame sent")]
        [ChipRegisterBits(typeof(ObconFrameBits), Access = RegisterAccess.ReadOnly)]
        TransmitData = 1,

        /// <summary>
        /// TSTS.
        /// </summary>
        [Description("TSTS (register 6, read): transmitter ready and error bits")]
        [ChipRegisterBits(typeof(NdObconTransmitterStatusBits), Access = RegisterAccess.ReadOnly)]
        TransmitterStatus = 2,

        /// <summary>
        /// Receive FIFO.
        /// </summary>
        [Description("Receive FIFO: the frame a read would take next, 0 when the FIFO is empty")]
        [ChipRegisterBits(typeof(ObconFrameBits), Access = RegisterAccess.ReadOnly)]
        ReceiveData = 3,

        /// <summary>
        /// Frames waiting in the receive FIFO, 0 to 16.
        /// </summary>
        [Description("Frames waiting in the receive FIFO, 0 to 16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReceiveCount = 4,
    }

    /// <summary>
    /// Receiver status (RSTS).
    /// </summary>
    [Flags]
    public enum NdObconReceiverStatusBits : ushort
    {
        /// <summary>
        /// IR: input ready.
        /// </summary>
        [Description("IR: input ready")]
        InputReady = 1 << 2,

        /// <summary>
        /// ID: ident number of this station.
        /// </summary>
        [Description("ID: ident number of this station")]
        StationNumber = 0x3F00,
    }

    /// <summary>
    /// Transmitter status (TSTS).
    /// </summary>
    [Flags]
    public enum NdObconTransmitterStatusBits : ushort
    {
        /// <summary>
        /// RQ: request on, transmitting.
        /// </summary>
        [Description("RQ: request on, transmitting")]
        RequestOn = 1 << 2,

        /// <summary>
        /// RT: ready for transfer.
        /// </summary>
        [Description("RT: ready for transfer")]
        ReadyForTransfer = 1 << 3,

        /// <summary>
        /// ER: error, including the OR of bits 5 to 8.
        /// </summary>
        [Description("ER: error, including the OR of bits 5 to 8")]
        Error = 1 << 4,

        /// <summary>
        /// RE: retry counter zero.
        /// </summary>
        [Description("RE: retry counter zero")]
        RetryCounterZero = 1 << 5,

        /// <summary>
        /// NP: not present, no answer.
        /// </summary>
        [Description("NP: not present, no answer")]
        NotPresent = 1 << 6,

        /// <summary>
        /// BU: busy, FIFO full.
        /// </summary>
        [Description("BU: busy, FIFO full")]
        Busy = 1 << 7,

        /// <summary>
        /// PA: parity error.
        /// </summary>
        [Description("PA: parity error")]
        ParityError = 1 << 8,

        /// <summary>
        /// M: master.
        /// </summary>
        [Description("M: master")]
        Master = 1 << 15,
    }
}
