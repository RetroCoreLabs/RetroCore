//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Western Digital, WD33C93A SCSI Bus Interface Controller data sheet, 12-12-90, section 6.2 (p.29-7 to 29-16): 6.2.1 Auxiliary Status, 6.2.3 Own ID, 6.2.4 Control, 6.2.5 to 6.2.12 command block, 6.2.13 Target LUN, 6.2.15 Synchronous Transfer, 6.2.16 Transfer Count, 6.2.17 Destination ID, 6.2.18 Source ID, 6.2.19 SCSI Status, 6.2.20 Command
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.WesternDigital.SCSI.WD33C93
{
    /// <summary>
    /// The own ID register as Reset takes it.
    /// </summary>
    [Flags]
    public enum WD33C93OwnIdBits : byte
    {
        /// <summary>
        /// ID2-ID0.
        /// </summary>
        [Description("ID2-ID0: the chip's own SCSI address")]
        Id = 7 << 0,

        /// <summary>
        /// EAF.
        /// </summary>
        [Description("EAF: advanced features on")]
        EnableAdvancedFeatures = 1 << 3,

        /// <summary>
        /// EHP.
        /// </summary>
        [Description("EHP: check the parity of bytes from the computer")]
        EnableHostParity = 1 << 4,

        /// <summary>
        /// FS1-FS0.
        /// </summary>
        [Description("FS1-FS0: input clock divider, 0 = by 2 (8-10 MHz), 1 = by 3 (12-15 MHz), 2 = by 4 (16 MHz)")]
        FrequencySelect = 3 << 6,
    }

    /// <summary>
    /// The control register.
    /// </summary>
    [Flags]
    public enum WD33C93ControlBits : byte
    {
        /// <summary>
        /// HSP.
        /// </summary>
        [Description("HSP: stop the command on a parity error from the SCSI bus")]
        HaltOnScsiParityError = 1 << 0,

        /// <summary>
        /// HA: as a target, stop when the initiator raises ATN.
        /// </summary>
        [Description("HA: as a target, stop when the initiator raises ATN")]
        HaltOnAttention = 1 << 1,

        /// <summary>
        /// IDI.
        /// </summary>
        [Description("IDI: interrupt when the target disconnects in the middle of a command")]
        IntermediateDisconnectInterrupt = 1 << 2,

        /// <summary>
        /// EDI.
        /// </summary>
        [Description("EDI: hold the end interrupt until the target has left the bus")]
        EndingDisconnectInterrupt = 1 << 3,

        /// <summary>
        /// HHP.
        /// </summary>
        [Description("HHP: stop the command on a parity error from the computer")]
        HaltOnHostParityError = 1 << 4,

        /// <summary>
        /// DM2-DM0.
        /// </summary>
        [Description("DM2-DM0: 0 = polled, 1 = burst, 2 = WD bus, 4 = DMA one byte at a time")]
        DmaMode = 7 << 5,
    }

    /// <summary>
    /// The target LUN register while it holds an Identify message; a target status byte uses all eight bits.
    /// </summary>
    [Flags]
    public enum WD33C93TargetLunBits : byte
    {
        /// <summary>
        /// TL2-TL0.
        /// </summary>
        [Description("TL2-TL0: the logical unit")]
        LogicalUnit = 7 << 0,

        /// <summary>
        /// DOK.
        /// </summary>
        [Description("DOK: the initiator allows disconnecting")]
        DisconnectOk = 1 << 6,

        /// <summary>
        /// TLV.
        /// </summary>
        [Description("TLV: an Identify message was received")]
        LunValid = 1 << 7,
    }

    /// <summary>
    /// The synchronous transfer register.
    /// </summary>
    [Flags]
    public enum WD33C93SynchronousBits : byte
    {
        /// <summary>
        /// OF3-OF0.
        /// </summary>
        [Description("OF3-OF0: bytes sent ahead of the acknowledge, 0 = asynchronous")]
        Offset = 15 << 0,

        /// <summary>
        /// TP2-TP0.
        /// </summary>
        [Description("TP2-TP0: transfer period in clock cycles, 0 and 1 = 8 cycles, 2 to 7 = that many")]
        TransferPeriod = 7 << 4,
    }

    /// <summary>
    /// The destination ID register.
    /// </summary>
    [Flags]
    public enum WD33C93DestinationIdBits : byte
    {
        /// <summary>
        /// DI2-DI0.
        /// </summary>
        [Description("DI2-DI0: the SCSI address to select")]
        Id = 7 << 0,

        /// <summary>
        /// DPD.
        /// </summary>
        [Description("DPD: with advanced features, 1 = the data phase is expected to go in to this chip")]
        DataPhaseDirection = 1 << 6,

        /// <summary>
        /// SCC.
        /// </summary>
        [Description("SCC: what follows a Reselect-and-Transfer, 0 = send status, 1 = send a disconnect message")]
        SelectCommandChain = 1 << 7,
    }

    /// <summary>
    /// The source ID register.
    /// </summary>
    [Flags]
    public enum WD33C93SourceIdBits : byte
    {
        /// <summary>
        /// SI2-SI0.
        /// </summary>
        [Description("SI2-SI0: the SCSI address of the device that selected this chip")]
        Id = 7 << 0,

        /// <summary>
        /// SIV.
        /// </summary>
        [Description("SIV: the device told its address")]
        IdValid = 1 << 3,

        /// <summary>
        /// DSP.
        /// </summary>
        [Description("DSP: answer to selection even with a parity error")]
        DisableSelectParity = 1 << 5,

        /// <summary>
        /// ES: answer when selected.
        /// </summary>
        [Description("ES: answer when selected")]
        EnableSelection = 1 << 6,

        /// <summary>
        /// ER: answer when reselected.
        /// </summary>
        [Description("ER: answer when reselected")]
        EnableReselection = 1 << 7,
    }

    /// <summary>
    /// The SCSI status: upper half the kind of interrupt, lower half the detail.
    /// </summary>
    [Flags]
    public enum WD33C93StatusBits : byte
    {
        /// <summary>
        /// Detail of the interrupt.
        /// </summary>
        [Description("Detail of the interrupt; with bit 3 set, bits 2-0 are the bus lines MSG, C/D and I/O")]
        Detail = 15 << 0,

        /// <summary>
        /// A command ended well.
        /// </summary>
        [Description("A command ended well")]
        Completed = 1 << 4,

        /// <summary>
        /// A command paused, or was stopped by Abort.
        /// </summary>
        [Description("A command paused, or was stopped by Abort")]
        PausedOrAborted = 1 << 5,

        /// <summary>
        /// A command ended early on an error or something unexpected.
        /// </summary>
        [Description("A command ended early on an error or something unexpected")]
        Terminated = 1 << 6,

        /// <summary>
        /// Something on the SCSI bus wants attention.
        /// </summary>
        [Description("Something on the SCSI bus wants attention")]
        ServiceRequired = 1 << 7,
    }

    /// <summary>
    /// The command register.
    /// </summary>
    [Flags]
    public enum WD33C93CommandBits : byte
    {
        /// <summary>
        /// The command code.
        /// </summary>
        [Description("The command code")]
        Code = 127 << 0,

        /// <summary>
        /// SBT.
        /// </summary>
        [Description("SBT: move one byte only, whatever the transfer count says")]
        SingleByteTransfer = 1 << 7,
    }
}
