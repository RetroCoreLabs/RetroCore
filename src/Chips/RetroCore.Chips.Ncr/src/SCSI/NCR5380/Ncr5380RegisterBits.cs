//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380 SCSI Interface Chip Design Manual, sections 6.1 to 6.9
//   NCR 53C80 data sheet for the last-byte-sent bit, which only that version of the chip has
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// Bits of the initiator command register.
    /// </summary>
    [Flags]
    public enum Ncr5380InitiatorCommandBits : byte
    {
        /// <summary>
        /// The output byte is put on the data lines.
        /// </summary>
        [Description("The output byte is put on the data lines")]
        AssertDataBus = 1 << 0,

        /// <summary>
        /// Attention line is driven.
        /// </summary>
        [Description("Attention line is driven")]
        AssertAtn = 1 << 1,

        /// <summary>
        /// Select line is driven.
        /// </summary>
        [Description("Select line is driven")]
        AssertSel = 1 << 2,

        /// <summary>
        /// Busy line is driven.
        /// </summary>
        [Description("Busy line is driven")]
        AssertBsy = 1 << 3,

        /// <summary>
        /// Acknowledge line is driven.
        /// </summary>
        [Description("Acknowledge line is driven")]
        AssertAck = 1 << 4,

        /// <summary>
        /// Another device won the bus (read).
        /// </summary>
        [Description("Another device won the bus (read)")]
        LostArbitration = 1 << 5,

        /// <summary>
        /// Read: the contest for the bus is on. Write: test mode, all outputs off.
        /// </summary>
        [Description("Read: the contest for the bus is on. Write: test mode, all outputs off")]
        ArbitrationOrTest = 1 << 6,

        /// <summary>
        /// Reset line is driven.
        /// </summary>
        [Description("Reset line is driven")]
        AssertRst = 1 << 7,
    }

    /// <summary>
    /// Bits of the mode register.
    /// </summary>
    [Flags]
    public enum Ncr5380ModeBits : byte
    {
        /// <summary>
        /// Take part in the contest for the bus.
        /// </summary>
        [Description("Take part in the contest for the bus")]
        Arbitrate = 1 << 0,

        /// <summary>
        /// Data is moved with DMA.
        /// </summary>
        [Description("Data is moved with DMA")]
        DmaMode = 1 << 1,

        /// <summary>
        /// A lost busy line interrupts.
        /// </summary>
        [Description("A lost busy line interrupts")]
        MonitorBusy = 1 << 2,

        /// <summary>
        /// The end of a DMA transfer interrupts.
        /// </summary>
        [Description("The end of a DMA transfer interrupts")]
        EopInterrupt = 1 << 3,

        /// <summary>
        /// A parity error interrupts.
        /// </summary>
        [Description("A parity error interrupts")]
        ParityInterrupt = 1 << 4,

        /// <summary>
        /// Parity of received bytes is checked.
        /// </summary>
        [Description("Parity of received bytes is checked")]
        CheckParity = 1 << 5,

        /// <summary>
        /// Role on the bus: 1 = target, 0 = initiator.
        /// </summary>
        [Description("Role on the bus: 1 = target, 0 = initiator")]
        Target = 1 << 6,

        /// <summary>
        /// DMA request stays on for a whole block.
        /// </summary>
        [Description("DMA request stays on for a whole block")]
        BlockModeDma = 1 << 7,
    }

    /// <summary>
    /// Bits of the target command register.
    /// </summary>
    [Flags]
    public enum Ncr5380TargetCommandBits : byte
    {
        /// <summary>
        /// Input/output line.
        /// </summary>
        [Description("Input/output line")]
        AssertIo = 1 << 0,

        /// <summary>
        /// Control/data line.
        /// </summary>
        [Description("Control/data line")]
        AssertCd = 1 << 1,

        /// <summary>
        /// Message line.
        /// </summary>
        [Description("Message line")]
        AssertMsg = 1 << 2,

        /// <summary>
        /// Request line, only as target.
        /// </summary>
        [Description("Request line, only as target")]
        AssertReq = 1 << 3,

        /// <summary>
        /// The last DMA byte has left the chip (53C80 only, read only).
        /// </summary>
        [Description("The last DMA byte has left the chip (53C80 only, read only)")]
        LastByteSent = 1 << 7,
    }

    /// <summary>
    /// Bits of the current bus status register.
    /// </summary>
    [Flags]
    public enum Ncr5380BusStatusBits : byte
    {
        /// <summary>
        /// Parity line.
        /// </summary>
        [Description("Parity line")]
        Parity = 1 << 0,

        /// <summary>
        /// Select line.
        /// </summary>
        [Description("Select line")]
        Select = 1 << 1,

        /// <summary>
        /// Input/output line.
        /// </summary>
        [Description("Input/output line")]
        InputOutput = 1 << 2,

        /// <summary>
        /// Control/data line.
        /// </summary>
        [Description("Control/data line")]
        ControlData = 1 << 3,

        /// <summary>
        /// Message line.
        /// </summary>
        [Description("Message line")]
        Message = 1 << 4,

        /// <summary>
        /// Request line.
        /// </summary>
        [Description("Request line")]
        Request = 1 << 5,

        /// <summary>
        /// Busy line.
        /// </summary>
        [Description("Busy line")]
        Busy = 1 << 6,

        /// <summary>
        /// Reset line.
        /// </summary>
        [Description("Reset line")]
        Reset = 1 << 7,
    }

    /// <summary>
    /// Bits of the bus and status register.
    /// </summary>
    [Flags]
    public enum Ncr5380BusAndStatusBits : byte
    {
        /// <summary>
        /// Acknowledge line.
        /// </summary>
        [Description("Acknowledge line")]
        Acknowledge = 1 << 0,

        /// <summary>
        /// Attention line.
        /// </summary>
        [Description("Attention line")]
        Attention = 1 << 1,

        /// <summary>
        /// The busy line was lost.
        /// </summary>
        [Description("The busy line was lost")]
        BusyError = 1 << 2,

        /// <summary>
        /// The bus is in the phase the target command register names.
        /// </summary>
        [Description("The bus is in the phase the target command register names")]
        PhaseMatch = 1 << 3,

        /// <summary>
        /// The chip asks for an interrupt.
        /// </summary>
        [Description("The chip asks for an interrupt")]
        InterruptRequest = 1 << 4,

        /// <summary>
        /// A byte came with wrong parity.
        /// </summary>
        [Description("A byte came with wrong parity")]
        ParityError = 1 << 5,

        /// <summary>
        /// The chip wants a DMA transfer.
        /// </summary>
        [Description("The chip wants a DMA transfer")]
        DmaRequest = 1 << 6,

        /// <summary>
        /// The DMA transfer has ended.
        /// </summary>
        [Description("The DMA transfer has ended")]
        EndOfDma = 1 << 7,
    }
}
