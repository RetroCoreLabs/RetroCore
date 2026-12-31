//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-12.018.01 High Level Data Link Control (HDLC) Interface, PDF pages 26-28 (mode registers), 33-35 (receiver status), 40 (DMA commands) and appendix A.5.1, pages 84-93
//   SCN2652/SCN68652 multi-protocol communications controller data sheet, figure 3 (transmitter status and control bits)
//   SINTRAN III source, MP-P2-HDLC-DRIV.NPL (X.21 clear indication in the receiver transfer status, HX21S)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Registers of the HDLC interface, as word registers from the device number.
    /// </summary>
    public enum NDBusHdlcRegister
    {
        /// <summary>
        /// Read receiver data register, IOX base+0.
        /// </summary>
        [Description("Read receiver data register, IOX base+0 (RxDR): the received character; reading resets data available")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadReceiverData = 0,

        /// <summary>
        /// Write parameter control register, IOX base+1.
        /// </summary>
        [Description("Write parameter control register, IOX base+1 (PCR, PCSARH of the chip)")]
        [ChipRegisterBits(typeof(NDBusHdlcParameterBits), Access = RegisterAccess.WriteOnly)]
        WriteParameterControl = 1,

        /// <summary>
        /// Read receiver status register, IOX base+2.
        /// </summary>
        [Description("Read receiver status register, IOX base+2 (RxSR, RDSRH of the chip): reading clears bits 1 to 6")]
        [ChipRegisterBits(typeof(NDBusHdlcReceiverStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        ReadReceiverStatus = 2,

        /// <summary>
        /// Write sync/address register, IOX base+3.
        /// </summary>
        [Description("Write sync/address register, IOX base+3 (SAR): secondary station address or SYNC character")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteSyncAddress = 3,

        /// <summary>
        /// Write character length, IOX base+4.
        /// </summary>
        [Description("Write character length, IOX base+4 (CL)")]
        [ChipRegisterBits(typeof(NDBusHdlcCharacterLengthBits), Access = RegisterAccess.WriteOnly)]
        WriteCharacterLength = 4,

        /// <summary>
        /// Write transmitter data register, IOX base+5.
        /// </summary>
        [Description("Write transmitter data register, IOX base+5 (TxDR)")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteTransmitterData = 5,

        /// <summary>
        /// Read transmitter status register, IOX base+6.
        /// </summary>
        [Description("Read transmitter status register, IOX base+6 (TxSR, TDSRH of the chip)")]
        [ChipRegisterBits(typeof(NDBusHdlcTransmitterStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadTransmitterStatus = 6,

        /// <summary>
        /// Write transmitter control register, IOX base+7.
        /// </summary>
        [Description("Write transmitter control register, IOX base+7 (TxCW): the same byte as IOX base+6")]
        [ChipRegisterBits(typeof(NDBusHdlcTransmitterStatusBits), Access = RegisterAccess.WriteOnly)]
        WriteTransmitterControl = 7,

        /// <summary>
        /// Read receiver transfer status, IOX base+10.
        /// </summary>
        [Description("Read receiver transfer status, IOX base+10: reading clears bits 8-15")]
        [ChipRegisterBits(typeof(NDBusHdlcReceiverTransferStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        ReadReceiverTransferStatus = 8,

        /// <summary>
        /// Write receiver transfer control, IOX base+11.
        /// </summary>
        [Description("Write receiver transfer control, IOX base+11")]
        [ChipRegisterBits(typeof(NDBusHdlcReceiverTransferControlBits), Access = RegisterAccess.WriteOnly)]
        WriteReceiverTransferControl = 9,

        /// <summary>
        /// Read transmitter transfer status, IOX base+12.
        /// </summary>
        [Description("Read transmitter transfer status, IOX base+12: the DMA module request is cleared by the read")]
        [ChipRegisterBits(typeof(NDBusHdlcTransmitterTransferStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        ReadTransmitterTransferStatus = 10,

        /// <summary>
        /// Write transmitter transfer control, IOX base+13.
        /// </summary>
        [Description("Write transmitter transfer control, IOX base+13")]
        [ChipRegisterBits(typeof(NDBusHdlcTransmitterTransferControlBits), Access = RegisterAccess.WriteOnly)]
        WriteTransmitterTransferControl = 11,

        /// <summary>
        /// Read DMA address, IOX base+14.
        /// </summary>
        [Description("Read DMA address, IOX base+14: the last value written by IOX base+15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadDmaAddress = 12,

        /// <summary>
        /// Write DMA address, IOX base+15.
        /// </summary>
        [Description("Write DMA address, IOX base+15: the 16 least significant bits of the list or buffer address")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteDmaAddress = 13,

        /// <summary>
        /// Read DMA command register, IOX base+16.
        /// </summary>
        [Description("Read DMA command register, IOX base+16: zero when a new command can be given")]
        [ChipRegisterBits(typeof(NDBusHdlcDmaCommandBits), Access = RegisterAccess.ReadOnly)]
        ReadDmaCommand = 14,

        /// <summary>
        /// Write DMA command, IOX base+17.
        /// </summary>
        [Description("Write DMA command, IOX base+17")]
        [ChipRegisterBits(typeof(NDBusHdlcDmaCommandBits), Access = RegisterAccess.WriteOnly)]
        WriteDmaCommand = 15,
    }

    /// <summary>
    /// Parameter control register (IOX base+1).
    /// </summary>
    [Flags]
    public enum NDBusHdlcParameterBits : ushort
    {
        /// <summary>
        /// Error control mode, bits 0-2.
        /// </summary>
        [Description("Error control mode, bits 0-2: selects the CRC or parity check")]
        ErrorControl = 7 << 0,

        /// <summary>
        /// Idle mode, bit 3.
        /// </summary>
        [Description("Idle mode, bit 3: what is sent on an underrun, 0 ABORT and 1 FLAG in bit oriented mode")]
        Idle = 1 << 3,

        /// <summary>
        /// Secondary address mode, bit 4.
        /// </summary>
        [Description("Secondary address mode, bit 4: only frames with our own address are received")]
        SecondaryAddressMode = 1 << 4,

        /// <summary>
        /// Strip SYNC or go ahead, bit 5.
        /// </summary>
        [Description("Strip SYNC or go ahead, bit 5")]
        StripSyncGoAhead = 1 << 5,

        /// <summary>
        /// Protocol, bit 6.
        /// </summary>
        [Description("Protocol, bit 6: 0 is bit oriented (HDLC), 1 is byte oriented")]
        ByteProtocol = 1 << 6,

        /// <summary>
        /// All parties address, bit 7.
        /// </summary>
        [Description("All parties address, bit 7: an address of eight ones is also received")]
        AllPartiesAddress = 1 << 7,
    }

    /// <summary>
    /// Receiver status register (IOX base+2).
    /// </summary>
    [Flags]
    public enum NDBusHdlcReceiverStatusBits : ushort
    {
        /// <summary>
        /// Receiver start of message, bit 0.
        /// </summary>
        [Description("Receiver start of message, bit 0 (RSOM)")]
        StartOfMessage = 1 << 0,

        /// <summary>
        /// Receiver end of message, bit 1.
        /// </summary>
        [Description("Receiver end of message, bit 1 (REOM)")]
        EndOfMessage = 1 << 1,

        /// <summary>
        /// Received ABORT or go ahead character, bit 2.
        /// </summary>
        [Description("Received ABORT or go ahead character, bit 2 (RAB/GA)")]
        AbortOrGoAhead = 1 << 2,

        /// <summary>
        /// Receiver overrun, bit 3.
        /// </summary>
        [Description("Receiver overrun, bit 3 (ROR)")]
        Overrun = 1 << 3,

        /// <summary>
        /// Assembled bit count, bits 4-6.
        /// </summary>
        [Description("Assembled bit count, bits 4-6 (ABC): bits in the last character, 0 is a full character")]
        AssembledBitCount = 7 << 4,

        /// <summary>
        /// Receiver error, bit 7.
        /// </summary>
        [Description("Receiver error, bit 7 (RERR)")]
        Error = 1 << 7,
    }

    /// <summary>
    /// Character length register (IOX base+4).
    /// </summary>
    [Flags]
    public enum NDBusHdlcCharacterLengthBits : ushort
    {
        /// <summary>
        /// Receiver character length, bits 0-2.
        /// </summary>
        [Description("Receiver character length, bits 0-2: 0 is 8 bits, otherwise the number of bits")]
        ReceiverLength = 7 << 0,

        /// <summary>
        /// Transmitter character length, bits 5-7.
        /// </summary>
        [Description("Transmitter character length, bits 5-7: 0 is 8 bits, otherwise the number of bits")]
        TransmitterLength = 7 << 5,
    }

    /// <summary>
    /// Transmitter status and control register (IOX base+6 and IOX base+7).
    /// </summary>
    [Flags]
    public enum NDBusHdlcTransmitterStatusBits : ushort
    {
        /// <summary>
        /// Transmit start of message, bit 0.
        /// </summary>
        [Description("Transmit start of message, bit 0 (TSOM)")]
        StartOfMessage = 1 << 0,

        /// <summary>
        /// Transmit end of message, bit 1.
        /// </summary>
        [Description("Transmit end of message, bit 1 (TEOM)")]
        EndOfMessage = 1 << 1,

        /// <summary>
        /// Transmit abort, bit 2.
        /// </summary>
        [Description("Transmit abort, bit 2 (TABORT)")]
        Abort = 1 << 2,

        /// <summary>
        /// Transmit go ahead, bit 3.
        /// </summary>
        [Description("Transmit go ahead, bit 3 (TGA)")]
        GoAhead = 1 << 3,

        /// <summary>
        /// Transmitter error, bit 7.
        /// </summary>
        [Description("Transmitter error, bit 7 (TERR), read only")]
        Error = 1 << 7,
    }

    /// <summary>
    /// Receiver transfer status (IOX base+10).
    /// </summary>
    [Flags]
    public enum NDBusHdlcReceiverTransferStatusBits : ushort
    {
        /// <summary>
        /// Data available, bit 0.
        /// </summary>
        [Description("Data available, bit 0 (RXDA)")]
        DataAvailable = 1 << 0,

        /// <summary>
        /// Status available, bit 1.
        /// </summary>
        [Description("Status available, bit 1 (RXSA)")]
        StatusAvailable = 1 << 1,

        /// <summary>
        /// Receiver active, bit 2.
        /// </summary>
        [Description("Receiver active, bit 2 (RXA)")]
        ReceiverActive = 1 << 2,

        /// <summary>
        /// Sync or flag received, bit 3, since the last reading or clear.
        /// </summary>
        [Description("Sync or flag received, bit 3, since the last reading or clear")]
        SyncFlagReceived = 1 << 3,

        /// <summary>
        /// DMA module request, bit 4.
        /// </summary>
        [Description("DMA module request, bit 4: always read as 0, because it is cleared at the start of the read")]
        DmaModuleRequest = 1 << 4,

        /// <summary>
        /// Signal detector, bit 5.
        /// </summary>
        [Description("Signal detector, bit 5 (SD, circuit 109)")]
        SignalDetector = 1 << 5,

        /// <summary>
        /// Data set ready, bit 6.
        /// </summary>
        [Description("Data set ready, bit 6 (DSR, circuit 107; the I signal in X.21)")]
        DataSetReady = 1 << 6,

        /// <summary>
        /// Ring indicator, bit 7.
        /// </summary>
        [Description("Ring indicator, bit 7 (RI, circuit 125)")]
        RingIndicator = 1 << 7,

        /// <summary>
        /// Block end, bit 8, from the DMA module.
        /// </summary>
        [Description("Block end, bit 8, from the DMA module")]
        BlockEnd = 1 << 8,

        /// <summary>
        /// Frame end, bit 9, from the DMA module.
        /// </summary>
        [Description("Frame end, bit 9, from the DMA module")]
        FrameEnd = 1 << 9,

        /// <summary>
        /// List end, bit 10, from the DMA module.
        /// </summary>
        [Description("List end, bit 10, from the DMA module")]
        ListEnd = 1 << 10,

        /// <summary>
        /// List empty, bit 11, from the DMA module.
        /// </summary>
        [Description("List empty, bit 11, from the DMA module")]
        ListEmpty = 1 << 11,

        /// <summary>
        /// X.21 error, bit 13.
        /// </summary>
        [Description("X.21 error, bit 13 (in the SINTRAN error mask HX21M together with bit 14; not in ND-12.018.01)")]
        X21Error = 1 << 13,

        /// <summary>
        /// X.21 clear indication, bit 14.
        /// </summary>
        [Description("X.21 clear indication, bit 14 (HX21S in SINTRAN; not in ND-12.018.01)")]
        X21Clear = 1 << 14,

        /// <summary>
        /// Receiver overrun, bit 15.
        /// </summary>
        [Description("Receiver overrun, bit 15")]
        ReceiverOverrun = 1 << 15,
    }

    /// <summary>
    /// Receiver transfer control (IOX base+11).
    /// </summary>
    [Flags]
    public enum NDBusHdlcReceiverTransferControlBits : ushort
    {
        /// <summary>
        /// Data available interrupt enable, bit 0.
        /// </summary>
        [Description("Data available interrupt enable, bit 0 (level 13)")]
        DataAvailableInterruptEnable = 1 << 0,

        /// <summary>
        /// Status available interrupt enable, bit 1.
        /// </summary>
        [Description("Status available interrupt enable, bit 1")]
        StatusAvailableInterruptEnable = 1 << 1,

        /// <summary>
        /// Enable receiver, bit 2.
        /// </summary>
        [Description("Enable receiver, bit 2 (RXE)")]
        EnableReceiver = 1 << 2,

        /// <summary>
        /// Enable receiver DMA, bit 3.
        /// </summary>
        [Description("Enable receiver DMA, bit 3")]
        EnableReceiverDma = 1 << 3,

        /// <summary>
        /// DMA module interrupt enable, bit 4.
        /// </summary>
        [Description("DMA module interrupt enable, bit 4")]
        DmaModuleInterruptEnable = 1 << 4,

        /// <summary>
        /// Device clear and select maintenance, bit 5.
        /// </summary>
        [Description("Device clear and select maintenance, bit 5")]
        DeviceClear = 1 << 5,

        /// <summary>
        /// Data terminal ready, bit 6.
        /// </summary>
        [Description("Data terminal ready, bit 6 (DTR, circuit 108; the C signal in X.21)")]
        DataTerminalReady = 1 << 6,

        /// <summary>
        /// Modem status change interrupt enable, bit 7.
        /// </summary>
        [Description("Modem status change interrupt enable, bit 7")]
        ModemChangeInterruptEnable = 1 << 7,

        /// <summary>
        /// Block end interrupt enable, bit 8.
        /// </summary>
        [Description("Block end interrupt enable, bit 8")]
        BlockEndInterruptEnable = 1 << 8,

        /// <summary>
        /// Frame end interrupt enable, bit 9.
        /// </summary>
        [Description("Frame end interrupt enable, bit 9")]
        FrameEndInterruptEnable = 1 << 9,

        /// <summary>
        /// List end interrupt enable, bit 10.
        /// </summary>
        [Description("List end interrupt enable, bit 10")]
        ListEndInterruptEnable = 1 << 10,
    }

    /// <summary>
    /// Transmitter transfer status (IOX base+12).
    /// </summary>
    [Flags]
    public enum NDBusHdlcTransmitterTransferStatusBits : ushort
    {
        /// <summary>
        /// Transmit buffer empty, bit 0.
        /// </summary>
        [Description("Transmit buffer empty, bit 0 (TXBE)")]
        BufferEmpty = 1 << 0,

        /// <summary>
        /// Transmitter underrun, bit 1.
        /// </summary>
        [Description("Transmitter underrun, bit 1 (TXU)")]
        Underrun = 1 << 1,

        /// <summary>
        /// Transmitter active, bit 2.
        /// </summary>
        [Description("Transmitter active, bit 2 (TXA)")]
        TransmitterActive = 1 << 2,

        /// <summary>
        /// DMA module request, bit 4.
        /// </summary>
        [Description("DMA module request, bit 4: always read as 0, because it is cleared at the start of the read")]
        DmaModuleRequest = 1 << 4,

        /// <summary>
        /// Ready for sending, bit 6.
        /// </summary>
        [Description("Ready for sending, bit 6 (RFS, circuit 106)")]
        ReadyForSending = 1 << 6,

        /// <summary>
        /// Block end, bit 8, from the DMA module.
        /// </summary>
        [Description("Block end, bit 8, from the DMA module")]
        BlockEnd = 1 << 8,

        /// <summary>
        /// Frame end, bit 9, from the DMA module.
        /// </summary>
        [Description("Frame end, bit 9, from the DMA module")]
        FrameEnd = 1 << 9,

        /// <summary>
        /// List end, bit 10, from the DMA module.
        /// </summary>
        [Description("List end, bit 10, from the DMA module")]
        ListEnd = 1 << 10,

        /// <summary>
        /// Transmission finished, bit 11, from the DMA module.
        /// </summary>
        [Description("Transmission finished, bit 11, from the DMA module")]
        TransmissionFinished = 1 << 11,

        /// <summary>
        /// Illegal key or illegal format in the transmitter buffer descriptor, bit 15.
        /// </summary>
        [Description("Illegal key or illegal format in the transmitter buffer descriptor, bit 15")]
        IllegalKeyOrFormat = 1 << 15,
    }

    /// <summary>
    /// Transmitter transfer control (IOX base+13).
    /// </summary>
    [Flags]
    public enum NDBusHdlcTransmitterTransferControlBits : ushort
    {
        /// <summary>
        /// Transmit buffer empty interrupt enable, bit 0.
        /// </summary>
        [Description("Transmit buffer empty interrupt enable, bit 0 (level 12)")]
        BufferEmptyInterruptEnable = 1 << 0,

        /// <summary>
        /// Transmitter underrun interrupt enable, bit 1.
        /// </summary>
        [Description("Transmitter underrun interrupt enable, bit 1")]
        UnderrunInterruptEnable = 1 << 1,

        /// <summary>
        /// Transmitter enabled, bit 2.
        /// </summary>
        [Description("Transmitter enabled, bit 2 (TXE)")]
        EnableTransmitter = 1 << 2,

        /// <summary>
        /// Enable transmitter DMA, bit 3.
        /// </summary>
        [Description("Enable transmitter DMA, bit 3")]
        EnableTransmitterDma = 1 << 3,

        /// <summary>
        /// DMA module interrupt enable, bit 4.
        /// </summary>
        [Description("DMA module interrupt enable, bit 4")]
        DmaModuleInterruptEnable = 1 << 4,

        /// <summary>
        /// Half duplex, bit 5.
        /// </summary>
        [Description("Half duplex, bit 5")]
        HalfDuplex = 1 << 5,

        /// <summary>
        /// Request to send, bit 6.
        /// </summary>
        [Description("Request to send, bit 6 (RQTS, circuit 105)")]
        RequestToSend = 1 << 6,

        /// <summary>
        /// Modem status change interrupt enable, bit 7.
        /// </summary>
        [Description("Modem status change interrupt enable, bit 7")]
        ModemChangeInterruptEnable = 1 << 7,

        /// <summary>
        /// Block end interrupt enable, bit 8.
        /// </summary>
        [Description("Block end interrupt enable, bit 8")]
        BlockEndInterruptEnable = 1 << 8,

        /// <summary>
        /// Frame end interrupt enable, bit 9.
        /// </summary>
        [Description("Frame end interrupt enable, bit 9")]
        FrameEndInterruptEnable = 1 << 9,

        /// <summary>
        /// List end interrupt enable, bit 10.
        /// </summary>
        [Description("List end interrupt enable, bit 10")]
        ListEndInterruptEnable = 1 << 10,
    }

    /// <summary>
    /// DMA command word (IOX base+16 and IOX base+17).
    /// </summary>
    [Flags]
    public enum NDBusHdlcDmaCommandBits : ushort
    {
        /// <summary>
        /// Bank bits, bits 0-1.
        /// </summary>
        [Description("Bank bits, bits 0-1: the two most significant bits of the 18 bit memory address (write only)")]
        Bank = 3 << 0,

        /// <summary>
        /// Command, bits 8-10.
        /// </summary>
        [Description("Command, bits 8-10: 0 device clear, 1 initialize, 2 receiver start, 3 receiver continue, 4 transmitter start, 5 dump data module, 6 dump registers, 7 load registers")]
        Command = 7 << 8,
    }
}
