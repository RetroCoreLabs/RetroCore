//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr53c90.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/* NCR 53C90 / 53C90A (ESP100/ESP100A) SCSI Controller
 *
 * Ported from MAME src/devices/machine/ncr53c90.cpp
 * https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr53c90.cpp
 *
 * license:BSD-3-Clause
 * copyright-holders:Olivier Galibert
 */

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{

    #region SCSI Registers

    /// <summary>
    /// Register file offsets of the NCR 53C90 / 53C9x (ESP) SCSI controller, <c>0x00</c>-<c>0x0F</c>.
    /// Most offsets expose one function on read and a different one on write (e.g. Status vs
    /// Destination Bus ID), so the names are combined; the higher offsets (<c>0x0B</c>+) only
    /// exist on later parts in the family. Per-bit meanings are in the linked flag enums.
    /// </summary>
    public enum RegisterAddress : byte
    {
        /// <summary>
        /// Transfer Counter LSB (Read) / Transfer Count LSB (Write)
        /// </summary>
        [System.ComponentModel.Description("Transfer Count low byte (read: current counter / write: reload value).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TransferCountLSB = 0,

        /// <summary>
        /// Transfer Counter MSB (Read) / Transfer Count MSB (Write)
        /// </summary>
        [System.ComponentModel.Description("Transfer Count high byte (read: current counter / write: reload value).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TransferCountMSB = 1,

        /// <summary>
        /// FIFO (Read/Write)
        /// </summary>
        [System.ComponentModel.Description("FIFO data port. Reading pops a byte (advances the FIFO); writing pushes a byte.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        FIFO = 2,

        /// <summary>
        /// Command Register (Read/Write)
        /// </summary>
        [System.ComponentModel.Description("Command register — write to issue a command; read returns the last command.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Command = 3,

        /// <summary>
        /// Status (Read) / Destination Bus ID (Write)
        /// </summary>
        [System.ComponentModel.Description("Status (read) / Destination Bus ID (write).")]
        [ChipRegisterBits(typeof(StatusFlags), Access = RegisterAccess.ReadWrite)]
        Status_DestBusID = 4,

        /// <summary>
        /// Interrupt Status (Read) / Select/Reselect Timeout (Write)
        /// </summary>
        [System.ComponentModel.Description("Interrupt Status (read — CLEARS pending IRQ/status) / Select-Reselect Timeout (write).")]
        [ChipRegisterBits(typeof(InterruptFlags), Access = RegisterAccess.ReadHasSideEffects)]
        Interrupt_Timeout = 5,

        /// <summary>
        /// Sequence Step (Read) / Sync Period (Write)
        /// </summary>
        [System.ComponentModel.Description("Sequence Step (read) / Synchronous Transfer Period (write).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequenceStep_SyncPeriod = 6,

        /// <summary>
        /// FIFO Flags (Read) / Sync Offset (Write)
        /// </summary>
        [System.ComponentModel.Description("FIFO Flags / byte count (read) / Synchronous Transfer Offset (write).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FIFOFlags_SyncOffset = 7,

        /// <summary>
        /// Configuration 1 (Read/Write)
        /// </summary>
        [System.ComponentModel.Description("Configuration register 1 — host bus ID, chip features.")]
        [ChipRegisterBits(typeof(Config1Flags), Access = RegisterAccess.ReadWrite)]
        Configuration1 = 8,

        /// <summary>
        /// Clock Conversion Factor (Write only)
        /// </summary>
        [System.ComponentModel.Description("Clock Conversion Factor (write only) — scales the chip clock for timing.")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ClockConversionFactor = 9,

        /// <summary>
        /// Test Mode (Write only)
        /// </summary>
        [System.ComponentModel.Description("Test Mode (write only) — manufacturing test; not used in normal operation.")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        TestMode = 0x0A,

        /// <summary>
        /// Configuration 2 (Read/Write) — 53C90A and later
        /// </summary>
        [System.ComponentModel.Description("Configuration register 2 (53C90A and later).")]
        [ChipRegisterBits(typeof(Config2Flags), Access = RegisterAccess.ReadWrite)]
        Configuration2 = 0x0B,

        /// <summary>
        /// Configuration 3 (Read/Write) — 53C94 and later
        /// </summary>
        [System.ComponentModel.Description("Configuration register 3 (53C94 and later).")]
        [ChipRegisterBits(typeof(Config3Flags), Access = RegisterAccess.ReadWrite)]
        Configuration3 = 0x0C,

        /// <summary>
        /// Configuration 4 — 53CF94 only
        /// </summary>
        [System.ComponentModel.Description("Configuration register 4 (53CF94 only).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Configuration4 = 0x0D,

        /// <summary>
        /// Transfer Count High — 53CF94 only
        /// </summary>
        [System.ComponentModel.Description("Transfer Count highest byte (53CF94 only).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TransferCountHigh = 0x0E,

        /// <summary>
        /// FIFO Align — 53C94 (Write only)
        /// </summary>
        [System.ComponentModel.Description("FIFO Align (53C94, write only).")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        FIFOAlign = 0x0F
    }

    #endregion SCSI Registers

    #region Command Codes

    /// <summary>
    /// Command codes written to the NCR 53C90 Command register (offset <c>0x03</c>),
    /// occupying bits 0-6. Writing a code starts that command; the controller drives
    /// the corresponding SCSI sequence through its internal state machine and raises
    /// an interrupt (function-complete, bus-service, disconnect, illegal-command, etc.)
    /// when the step finishes.
    /// </summary>
    /// <remarks>
    /// Each command is only valid in a particular chip mode; issuing one in the wrong
    /// mode latches the illegal-command interrupt. Grouped by required chip mode:
    ///  - <c>0x00</c>-<c>0x04</c>: miscellaneous, accepted in any mode.
    ///  - <c>0x40</c>-<c>0x46</c>: disconnected-state commands (arbitrate / select / reselect).
    ///  - <c>0x10</c>-<c>0x1B</c>: initiator-state commands (transfer info, message handling, ATN).
    ///  - <c>0x20</c>-<c>0x2B</c>: target-state commands (send/receive data, status, message).
    /// Bit 7 (the DMA bit, see <see cref="CommandFlags"/>) selects DMA transfer mode when set.
    /// </remarks>
    public enum CommandCode : byte
    {
        #region Miscellaneous Commands (0x00-0x03)

        /// <summary>
        /// NOP — No operation
        /// </summary>
        NOP = 0x00,

        /// <summary>
        /// Flush FIFO — Clears the FIFO
        /// </summary>
        FlushFIFO = 0x01,

        /// <summary>
        /// Reset Chip — Resets the chip to power-on state
        /// </summary>
        ResetChip = 0x02,

        /// <summary>
        /// Reset SCSI Bus — Asserts RST on the SCSI bus
        /// </summary>
        ResetSCSIBus = 0x03,

        /// <summary>
        /// Target Abort DMA (53C90A) — Miscellaneous but target-mode only
        /// </summary>
        TargetAbortDMA = 0x04,

        #endregion Miscellaneous Commands

        #region Initiator State Commands (0x10-0x1B)

        /// <summary>
        /// Transfer Information
        /// </summary>
        TransferInfo = 0x10,

        /// <summary>
        /// Initiator Command Complete — Complete the command sequence
        /// </summary>
        InitiatorCommandComplete = 0x11,

        /// <summary>
        /// Message Accepted — Deassert ACK after message-in
        /// </summary>
        MessageAccepted = 0x12,

        /// <summary>
        /// Transfer Pad — Transfer pad bytes
        /// </summary>
        TransferPad = 0x18,

        /// <summary>
        /// Set ATN — Assert ATN signal
        /// </summary>
        SetATN = 0x1A,

        /// <summary>
        /// Reset ATN — Deassert ATN signal (53C90A)
        /// </summary>
        ResetATN = 0x1B,

        #endregion Initiator State Commands

        #region Target State Commands (0x20-0x2B)

        /// <summary>
        /// Send Message
        /// </summary>
        SendMessage = 0x20,

        /// <summary>
        /// Send Status
        /// </summary>
        SendStatus = 0x21,

        /// <summary>
        /// Send Data
        /// </summary>
        SendData = 0x22,

        /// <summary>
        /// Disconnect Sequence
        /// </summary>
        DisconnectSequence = 0x23,

        /// <summary>
        /// Terminate Sequence
        /// </summary>
        TerminateSequence = 0x24,

        /// <summary>
        /// Target Command Complete
        /// </summary>
        TargetCommandComplete = 0x25,

        /// <summary>
        /// Disconnect
        /// </summary>
        Disconnect = 0x27,

        /// <summary>
        /// Receive Message
        /// </summary>
        ReceiveMessage = 0x28,

        /// <summary>
        /// Receive Command
        /// </summary>
        ReceiveCommand = 0x29,

        /// <summary>
        /// Receive Data
        /// </summary>
        ReceiveData = 0x2A,

        /// <summary>
        /// Receive Command Sequence
        /// </summary>
        ReceiveCommandSequence = 0x2B,

        #endregion Target State Commands

        #region Disconnected State Commands (0x40-0x46)

        /// <summary>
        /// Reselect sequence
        /// </summary>
        Reselect = 0x40,

        /// <summary>
        /// Select without ATN
        /// </summary>
        SelectWithoutATN = 0x41,

        /// <summary>
        /// Select with ATN
        /// </summary>
        SelectWithATN = 0x42,

        /// <summary>
        /// Select with ATN and Stop — Stops after sending one message byte
        /// </summary>
        SelectWithATNAndStop = 0x43,

        /// <summary>
        /// Enable Selection/Reselection
        /// </summary>
        EnableSelectionReselection = 0x44,

        /// <summary>
        /// Disable Selection/Reselection
        /// </summary>
        DisableSelectionReselection = 0x45,

        /// <summary>
        /// Select with ATN3 — Select with ATN and send 3 message bytes (53C90A)
        /// </summary>
        SelectWithATN3 = 0x46,

        #endregion Disconnected State Commands
    }

    #endregion Command Codes

    #region Status Register

    /// <summary>
    /// Status Register flags (Register 4, read).
    /// </summary>
    /// <remarks>
    /// Bits 0-2 reflect the SCSI bus phase lines (I/O, C/D, MSG).
    /// These are latched from the SCSI bus and combined with internal flags.
    /// </remarks>
    [Flags]
    public enum StatusFlags : byte
    {
        /// <summary>
        /// SCSI I/O signal (bit 0)
        /// </summary>
        IO = 1 << 0,

        /// <summary>
        /// SCSI C/D signal (bit 1)
        /// </summary>
        CD = 1 << 1,

        /// <summary>
        /// SCSI MSG signal (bit 2)
        /// </summary>
        MSG = 1 << 2,

        /// <summary>
        /// Phase mask (bits 0-2)
        /// </summary>
        PHASE_MASK = IO | CD | MSG,

        /// <summary>
        /// Transfer complete — transfer count zero AND FIFO empty (S_TCC = 0x08, bit 3)
        /// </summary>
        TransferComplete = 1 << 3,

        /// <summary>
        /// Transfer count zero — transfer count register has decremented to zero (S_TC0 = 0x10, bit 4)
        /// </summary>
        TransferCountZero = 1 << 4,

        /// <summary>
        /// Parity error (S_PARITY)
        /// </summary>
        ParityError = 1 << 5,

        /// <summary>
        /// Gross error — command issued in wrong state, FIFO overflow, etc. (S_GROSS_ERROR)
        /// </summary>
        GrossError = 1 << 6,

        /// <summary>
        /// Interrupt pending — 53C90A uses this bit; 53C90 does not (S_INTERRUPT)
        /// </summary>
        InterruptPending = 1 << 7
    }

    #endregion Status Register

    #region Interrupt Register

    /// <summary>
    /// Interrupt Status Register flags (Register 5, read).
    /// </summary>
    /// <remarks>
    /// Reading this register clears the interrupt condition.
    /// On read: status gross error, parity, and transfer complete bits are also cleared.
    /// Multiple bits can be set simultaneously.
    /// </remarks>
    [Flags]
    public enum InterruptFlags : byte
    {
        /// <summary>
        /// Selected — the chip has been selected as a target (I_SELECTED)
        /// </summary>
        Selected = 1 << 0,

        /// <summary>
        /// Selected with ATN — selected and ATN is asserted (I_SELECT_ATN)
        /// </summary>
        SelectedWithATN = 1 << 1,

        /// <summary>
        /// Reselected — the chip has been reselected (I_RESELECTED)
        /// </summary>
        Reselected = 1 << 2,

        /// <summary>
        /// Function Complete — command completed successfully (I_FUNCTION)
        /// </summary>
        FunctionComplete = 1 << 3,

        /// <summary>
        /// Bus Service — target requesting bus service / phase change (I_BUS)
        /// </summary>
        BusService = 1 << 4,

        /// <summary>
        /// Disconnect — target disconnected from the bus (I_DISCONNECT)
        /// </summary>
        Disconnect = 1 << 5,

        /// <summary>
        /// Illegal Command — invalid command was loaded (I_ILLEGAL)
        /// </summary>
        IllegalCommand = 1 << 6,

        /// <summary>
        /// SCSI Reset — bus reset condition detected (I_SCSI_RESET)
        /// </summary>
        SCSIReset = 1 << 7
    }

    #endregion Interrupt Register

    #region Configuration 1 Register

    /// <summary>
    /// Configuration 1 Register flags (offset <c>0x08</c>, read/write) for the NCR 53C90.
    /// Holds the chip's own SCSI bus ID plus parity, reset-interrupt and cable-mode options.
    /// </summary>
    [Flags]
    public enum Config1Flags : byte
    {
        /// <summary>
        /// Bus ID mask (bits 0-2) — the chip's own SCSI bus ID
        /// </summary>
        BUS_ID_MASK = 0x07,

        /// <summary>
        /// Chip test mode enable (bit 3)
        /// </summary>
        ChipTestEnable = 1 << 3,

        /// <summary>
        /// Parity enable — enable parity checking (bit 4)
        /// </summary>
        ParityEnable = 1 << 4,

        /// <summary>
        /// Parity test mode — force bad parity (bit 5)
        /// </summary>
        ParityTestMode = 1 << 5,

        /// <summary>
        /// SCSI Reset interrupt disable — don't interrupt on bus reset (bit 6)
        /// </summary>
        ResetInterruptDisable = 1 << 6,

        /// <summary>
        /// Slow cable mode — for longer SCSI cables (bit 7)
        /// </summary>
        SlowCableMode = 1 << 7
    }

    #endregion Configuration 1 Register

    #region Configuration 2 Register

    /// <summary>
    /// Configuration 2 Register flags (offset <c>0x0B</c>, read/write) — NCR 53C90A and later.
    /// Controls parity pass-through/generation, SCSI-2 feature enable, DMA-request tri-state,
    /// byte ordering, SCSI-phase latching and data alignment.
    /// </summary>
    [Flags]
    public enum Config2Flags : byte
    {
        /// <summary>
        /// Pass through/generate data parity (PGDP)
        /// </summary>
        DataParity = 1 << 0,

        /// <summary>
        /// Pass through/generate register parity (PGRP)
        /// </summary>
        RegisterParity = 1 << 1,

        /// <summary>
        /// Abort on command/data parity error (ACDPE)
        /// </summary>
        AbortOnParityError = 1 << 2,

        /// <summary>
        /// SCSI-2 features enable (S2FE)
        /// </summary>
        SCSI2FeaturesEnable = 1 << 3,

        /// <summary>
        /// Tri-state DMA request (TSDR)
        /// </summary>
        TriStateDMARequest = 1 << 4,

        /// <summary>
        /// Select byte order (SBO)
        /// </summary>
        SelectByteOrder = 1 << 5,

        /// <summary>
        /// Latch SCSI phase (LSP)
        /// </summary>
        LatchSCSIPhase = 1 << 6,

        /// <summary>
        /// Data alignment enable (DAE)
        /// </summary>
        DataAlignmentEnable = 1 << 7
    }

    #endregion Configuration 2 Register

    #region Configuration 3 Register

    /// <summary>
    /// Configuration 3 Register flags (offset <c>0x0C</c>, read/write) — NCR 53C94 and later.
    /// Selects DMA burst sizing and last-byte transfer behaviour for SCSI-2 transfers.
    /// </summary>
    [Flags]
    public enum Config3Flags : byte
    {
        /// <summary>
        /// Burst size 8 (BS8)
        /// </summary>
        BurstSize8 = 1 << 0,

        /// <summary>
        /// Modify DMA mode (MDM)
        /// </summary>
        ModifyDMAMode = 1 << 1,

        /// <summary>
        /// Last byte transfer mode (LBTM)
        /// </summary>
        LastByteTransferMode = 1 << 2
    }

    #endregion Configuration 3 Register

    #region Chip Mode

    /// <summary>
    /// Current SCSI role of the NCR 53C90, selected when an arbitration/selection sequence
    /// completes. <see cref="Disconnected"/> is the idle role; a successful select switches
    /// to <see cref="Initiator"/> and a successful reselect to <see cref="Target"/>. Loss of
    /// BSY while in <see cref="Initiator"/> drops the chip back to disconnected.
    /// </summary>
    public enum ChipMode
    {
        /// <summary>
        /// Disconnected — not connected to bus (MODE_D)
        /// </summary>
        Disconnected = 0,

        /// <summary>
        /// Target — connected as SCSI target (MODE_T)
        /// </summary>
        Target = 1,

        /// <summary>
        /// Initiator — connected as SCSI initiator (MODE_I)
        /// </summary>
        Initiator = 2
    }

    #endregion Chip Mode

    #region State Machine

    /// <summary>
    /// Top-level states of the NCR 53C90 sequencer (the lower 8 bits of the combined
    /// state word; the upper bits hold a <see cref="SubState"/>). Each value names the
    /// stage of the SCSI transaction the controller is driving — bus reset, arbitration
    /// and selection while disconnected, the command sequence, and the per-byte transfer
    /// loops in initiator and target roles. The sequencer advances on a timer expiry or a
    /// SCSI bus-line change and raises an interrupt when a stage completes.
    /// </summary>
    /// <remarks>
    /// Maps directly to MAME's state machine.
    /// </remarks>
    public enum MainState
    {
        /// <summary>
        /// Idle — no command in progress.
        /// </summary>
        IDLE = 0,

        // Bus-initiated sequences

        /// <summary>
        /// Bus-initiated: waiting for the bus settle delay.
        /// </summary>
        BUSINIT_SETTLE_DELAY = 1,

        /// <summary>
        /// Bus-initiated: asserting the bus for selection.
        /// </summary>
        BUSINIT_ASSERT_BUS_SEL,

        /// <summary>
        /// Bus-initiated: message-out phase.
        /// </summary>
        BUSINIT_MSG_OUT,

        /// <summary>
        /// Bus-initiated: receiving a byte.
        /// </summary>
        BUSINIT_RECV_BYTE,

        /// <summary>
        /// Bus-initiated: asserting the bus for reselection.
        /// </summary>
        BUSINIT_ASSERT_BUS_RESEL,

        /// <summary>
        /// Bus-initiated: waiting for REQ.
        /// </summary>
        BUSINIT_WAIT_REQ,

        /// <summary>
        /// Bus-initiated: receiving a byte without acknowledging (no ACK).
        /// </summary>
        BUSINIT_RECV_BYTE_NACK,

        // Bus SCSI Reset

        /// <summary>
        /// Bus reset: waiting for the interrupt to be serviced.
        /// </summary>
        BUSRESET_WAIT_INT,

        /// <summary>
        /// Bus reset: resetting the board / internal state.
        /// </summary>
        BUSRESET_RESET_BOARD,

        // Disconnected state commands

        /// <summary>
        /// Disconnected select: initialising arbitration.
        /// </summary>
        DISC_SEL_ARBITRATION_INIT,

        /// <summary>
        /// Disconnected select: arbitrating for the bus.
        /// </summary>
        DISC_SEL_ARBITRATION,

        /// <summary>
        /// Disconnected select-with-ATN: waiting for REQ.
        /// </summary>
        DISC_SEL_ATN_WAIT_REQ,

        /// <summary>
        /// Disconnected select-with-ATN: sending a byte.
        /// </summary>
        DISC_SEL_ATN_SEND_BYTE,

        /// <summary>
        /// Disconnected select: waiting for REQ.
        /// </summary>
        DISC_SEL_WAIT_REQ,

        /// <summary>
        /// Disconnected select: sending a byte.
        /// </summary>
        DISC_SEL_SEND_BYTE,

        /// <summary>
        /// Disconnected reselect: arbitrating for the bus.
        /// </summary>
        DISC_REC_ARBITRATION,

        /// <summary>
        /// Disconnected reselect: message-in phase.
        /// </summary>
        DISC_REC_MSG_IN,

        /// <summary>
        /// Disconnected reselect: sending a byte.
        /// </summary>
        DISC_REC_SEND_BYTE,

        /// <summary>
        /// Disconnected: SCSI bus reset handling.
        /// </summary>
        DISC_RESET,

        // Command sequence

        /// <summary>
        /// Command sequence: command phase.
        /// </summary>
        CMDSEQ_CMD_PHASE,

        /// <summary>
        /// Command sequence: receiving a byte.
        /// </summary>
        CMDSEQ_RECV_BYTE,

        // Target commands

        /// <summary>
        /// Target: sending a byte.
        /// </summary>
        TARGET_SEND_BYTE,

        /// <summary>
        /// Target: receiving a command byte.
        /// </summary>
        TARGET_CMD_RECV_BYTE,

        /// <summary>
        /// Target: receiving a message byte.
        /// </summary>
        TARGET_MSG_RECV_BYTE,

        /// <summary>
        /// Target: receiving message pad bytes.
        /// </summary>
        TARGET_MSG_RECV_PAD,

        /// <summary>
        /// Target disconnect: sending a byte.
        /// </summary>
        TARGET_DISC_SEND_BYTE,

        /// <summary>
        /// Target disconnect: message-in phase.
        /// </summary>
        TARGET_DISC_MSG_IN,

        /// <summary>
        /// Target disconnect: sending the second byte.
        /// </summary>
        TARGET_DISC_SEND_BYTE_2,

        // Initiator commands

        /// <summary>
        /// Initiator: waiting for REQ during message phase.
        /// </summary>
        INIT_MSG_WAIT_REQ,

        /// <summary>
        /// Initiator: transfer-information sequence.
        /// </summary>
        INIT_XFR,

        /// <summary>
        /// Initiator transfer: sending a byte.
        /// </summary>
        INIT_XFR_SEND_BYTE,

        /// <summary>
        /// Initiator transfer: waiting for REQ before sending a pad byte.
        /// </summary>
        INIT_XFR_SEND_PAD_WAIT_REQ,

        /// <summary>
        /// Initiator transfer: sending a pad byte.
        /// </summary>
        INIT_XFR_SEND_PAD,

        /// <summary>
        /// Initiator transfer: waiting for REQ before receiving a pad byte.
        /// </summary>
        INIT_XFR_RECV_PAD_WAIT_REQ,

        /// <summary>
        /// Initiator transfer: receiving a pad byte.
        /// </summary>
        INIT_XFR_RECV_PAD,

        /// <summary>
        /// Initiator transfer: receiving a byte and acknowledging (ACK).
        /// </summary>
        INIT_XFR_RECV_BYTE_ACK,

        /// <summary>
        /// Initiator transfer: receiving a byte without acknowledging (no ACK).
        /// </summary>
        INIT_XFR_RECV_BYTE_NACK,

        /// <summary>
        /// Initiator transfer: function-complete handling.
        /// </summary>
        INIT_XFR_FUNCTION_COMPLETE,

        /// <summary>
        /// Initiator transfer: bus-complete handling.
        /// </summary>
        INIT_XFR_BUS_COMPLETE,

        /// <summary>
        /// Initiator transfer: waiting for REQ.
        /// </summary>
        INIT_XFR_WAIT_REQ,

        /// <summary>
        /// Initiator command-complete: receiving a byte and acknowledging (ACK).
        /// </summary>
        INIT_CPT_RECV_BYTE_ACK,

        /// <summary>
        /// Initiator command-complete: waiting for REQ.
        /// </summary>
        INIT_CPT_RECV_WAIT_REQ,

        /// <summary>
        /// Initiator command-complete: receiving a byte without acknowledging (no ACK).
        /// </summary>
        INIT_CPT_RECV_BYTE_NACK
    }

    /// <summary>
    /// Low-level sub-sequences nested inside a <see cref="MainState"/> on the NCR 53C90
    /// (stored in the upper 8 bits of the state word, shifted by SUB_SHIFT). These step
    /// through the timed handshakes that a main state cannot do in one move: the
    /// arbitration/selection phases (wait-bus-free, assert SEL, drive destination ID,
    /// release BSY, selection timeout, deskew) and the REQ/ACK settle handshake for
    /// sending or receiving one byte. <see cref="NONE"/> means no sub-sequence is active.
    /// </summary>
    /// <remarks>
    /// Used for low-level arbitration and byte transfer sequences.
    /// </remarks>
    public enum SubState
    {
        /// <summary>
        /// No sub-state active.
        /// </summary>
        NONE = 0,

        // Arbitration

        /// <summary>
        /// Arbitration: waiting for the bus to become free.
        /// </summary>
        ARB_WAIT_BUS_FREE = 1,

        /// <summary>
        /// Arbitration: arbitration complete.
        /// </summary>
        ARB_COMPLETE,

        /// <summary>
        /// Arbitration: asserting SEL.
        /// </summary>
        ARB_ASSERT_SEL,

        /// <summary>
        /// Arbitration: driving the destination ID onto the data bus.
        /// </summary>
        ARB_SET_DEST,

        /// <summary>
        /// Arbitration: releasing BSY.
        /// </summary>
        ARB_RELEASE_BUSY,

        /// <summary>
        /// Arbitration: selection timeout while BSY remained asserted.
        /// </summary>
        ARB_TIMEOUT_BUSY,

        /// <summary>
        /// Arbitration: aborting after a selection timeout.
        /// </summary>
        ARB_TIMEOUT_ABORT,

        /// <summary>
        /// Arbitration: waiting out the bus deskew delay.
        /// </summary>
        ARB_DESKEW_WAIT,

        // Send/receive byte

        /// <summary>
        /// Send byte: waiting for the data lines to settle.
        /// </summary>
        SEND_WAIT_SETTLE,

        /// <summary>
        /// Send byte: waiting for REQ to deassert (REQ = 0).
        /// </summary>
        SEND_WAIT_REQ_0,

        /// <summary>
        /// Receive byte: waiting for REQ to assert (REQ = 1).
        /// </summary>
        RECV_WAIT_REQ_1,

        /// <summary>
        /// Receive byte: waiting for the data lines to settle.
        /// </summary>
        RECV_WAIT_SETTLE,

        /// <summary>
        /// Receive byte: waiting for REQ to deassert (REQ = 0).
        /// </summary>
        RECV_WAIT_REQ_0
    }

    /// <summary>
    /// Direction of the NCR 53C90 DMA transfer currently armed. Set when a transfer
    /// command starts (from the SCSI phase) and cleared back to <see cref="None"/> when
    /// the command completes; drives the DRQ handshake direction.
    /// </summary>
    public enum DmaDirection
    {
        /// <summary>
        /// No DMA transfer in progress.
        /// </summary>
        None = 0,

        /// <summary>
        /// DMA input — data flows from the SCSI bus into the host.
        /// </summary>
        In = 1,

        /// <summary>
        /// DMA output — data flows from the host onto the SCSI bus.
        /// </summary>
        Out = 2
    }

    /// <summary>
    /// Tracks how the NCR 53C90 currently views the BSY line when deciding whether the
    /// SCSI bus is free. <see cref="FreeWait"/> is the intermediate bus-free settle delay
    /// that must elapse (BSY and SEL deasserted) before arbitration may begin.
    /// </summary>
    public enum BusState
    {
        /// <summary>
        /// The SCSI bus is busy (BSY asserted).
        /// </summary>
        Busy = 0,

        /// <summary>
        /// Waiting out the bus-free delay before declaring the bus free.
        /// </summary>
        FreeWait = 1,

        /// <summary>
        /// The SCSI bus is free.
        /// </summary>
        Free = 2
    }

    #endregion State Machine

    #region Command Register

    /// <summary>
    /// Bit layout of the NCR 53C90 Command register (offset <c>0x03</c>): the command
    /// opcode in the low seven bits and the DMA-mode selector in the top bit.
    /// </summary>
    [Flags]
    public enum CommandFlags : byte
    {
        /// <summary>
        /// Bits 0-6 — mask isolating the command opcode (see <see cref="CommandCode"/>).
        /// </summary>
        COMMAND_MASK = 0x7F,

        /// <summary>
        /// Bit 7 — DMA mode. When set, the command transfers data via DMA (the transfer
        /// counter is reloaded on command start); when clear, data moves through the FIFO.
        /// </summary>
        DMA = 1 << 7
    }

    #endregion Command Register
}
