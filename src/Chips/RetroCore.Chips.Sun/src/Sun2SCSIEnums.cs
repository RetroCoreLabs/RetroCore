//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.SCSI
{
    /// <summary>
    /// Register Addresses for the Sun-2 SCSI Host controller (Multibus / single-board).
    /// </summary>
    /// <remarks>
    /// Ported verbatim from the legacy <c>Emulated.HW.Sun.SCSI.Sun2.Register</c> enum.
    /// The Multibus host adapter (P/N 501-1006) decodes 16 byte offsets; the VME
    /// variant additionally exposes an interrupt-vector register pair at 0x10/0x11.
    /// </remarks>
    internal enum Sun2SCSIRegister
    {
        // Data is read-write
        DATA_HI = 0x00,
        DATA_LO = 0x01,

        // Command is write, Status is read
        COMMAND_STATUS_HI = 0x02,
        COMMAND_STATUS_LO = 0x03,

        // Interface Control is read-write
        INTERFACE_CONTROL_HI = 0x04,
        INTERFACE_CONTROL_LO = 0x05,

        // Reserved
        RESERVED_HI = 0x6,
        RESERVED_LO = 0x7,

        DMA_ADDRESS_HI_WORD_HI = 0x8,
        DMA_ADDRESS_HI_WORD_LO = 0x9,

        DMA_ADDRESS_LO_WORD_HI = 0xA,
        DMA_ADDRESS_LO_WORD_LO = 0xB,

        DMA_COUNT_WORD_HI = 0xC,
        DMA_COUNT_WORD_LO = 0xD,

        // Reserved
        RESERVED_2_HI = 0xE,
        RESERVED_2_LO = 0xF,

        // (interrupt vector for VME version)
        INTVECTOR_HI = 0x10,
        INTVECTOR_LO = 0x11,
    }


    /// <summary>
    /// Register map of the Sun-2 SCSI host adapter for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// Byte offsets from the board's base address, as decoded by
    /// <see cref="Sun2SCSIBoard"/> (<see cref="Sun2SCSIRegister"/>). The board
    /// is big-endian: the HIGH byte of each 16-bit register is at the even
    /// offset. Reserved offsets 0x6, 0x7, 0xE and 0xF have no row, and the
    /// VME-only interrupt vector pair at 0x10/0x11 is outside the 16-byte
    /// Multibus window the Sun-2/120 installs.
    /// </remarks>
    public enum Sun2SCSIBoardRegisterMap
    {
        /// <summary>
        /// Data register, high byte.
        /// </summary>
        [System.ComponentModel.Description("Data, high byte -- the last byte latched from the SCSI bus; a live read is the host's ACK of the request")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DataHigh = 0x0,

        /// <summary>
        /// Data register, low byte.
        /// </summary>
        [System.ComponentModel.Description("Data, low byte -- the second byte of word mode, which only DMA uses here: reads 0, writes are ignored")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DataLow = 0x1,

        /// <summary>
        /// Command (write) / status (read) register, high byte.
        /// </summary>
        [System.ComponentModel.Description("Command/status, high byte -- reads the STATUS byte the target sent; a live read is the host's ACK")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        CommandStatusHigh = 0x2,

        /// <summary>
        /// Command/status register, low byte.
        /// </summary>
        [System.ComponentModel.Description("Command/status, low byte -- not used: reads 0, writes are ignored")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandStatusLow = 0x3,

        /// <summary>
        /// Interface Control Register, high byte (ICR bits 8-15).
        /// </summary>
        [System.ComponentModel.Description("Interface control, high byte -- SCSI phase lines, REQ, interrupt request and error bits; a live read refreshes them from the bus and kicks the controller")]
        [ChipRegisterBits(typeof(Sun2SCSIIcrHighBits), Access = RegisterAccess.ReadHasSideEffects)]
        InterfaceControlHigh = 0x4,

        /// <summary>
        /// Interface Control Register, low byte (ICR bits 0-7).
        /// </summary>
        [System.ComponentModel.Description("Interface control, low byte -- enables, RST, SEL, BSY, PAR; a live read clears a pending interrupt")]
        [ChipRegisterBits(typeof(Sun2SCSIIcrLowBits), Access = RegisterAccess.ReadHasSideEffects)]
        InterfaceControlLow = 0x5,

        /// <summary>
        /// DMA address, bits 31-24.
        /// </summary>
        [System.ComponentModel.Description("DMA address, bits 31-24")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress3 = 0x8,

        /// <summary>
        /// DMA address, bits 23-16.
        /// </summary>
        [System.ComponentModel.Description("DMA address, bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress2 = 0x9,

        /// <summary>
        /// DMA address, bits 15-8.
        /// </summary>
        [System.ComponentModel.Description("DMA address, bits 15-8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress1 = 0xA,

        /// <summary>
        /// DMA address, bits 7-0.
        /// </summary>
        [System.ComponentModel.Description("DMA address, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress0 = 0xB,

        /// <summary>
        /// DMA count, high byte.
        /// </summary>
        [System.ComponentModel.Description("DMA count, high byte (counts up; 0xFFFF after a complete transfer)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaCountHigh = 0xC,

        /// <summary>
        /// DMA count, low byte.
        /// </summary>
        [System.ComponentModel.Description("DMA count, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaCountLow = 0xD,
    }

    /// <summary>
    /// Bits of the Interface Control Register low byte (ICR bits 0-7), as
    /// named by <see cref="Sun2SCSICommandStatus"/>.
    /// </summary>
    [Flags]
    public enum Sun2SCSIIcrLowBits : byte
    {
        /// <summary>
        /// ICR bit 0 -- interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("IntEnable: host interrupts enabled")]
        IntEnable = 1 << 0,

        /// <summary>
        /// ICR bit 1 -- DMA enable.
        /// </summary>
        [System.ComponentModel.Description("DmaEnable: DMA requests enabled in the data phase")]
        DmaEnable = 1 << 1,

        /// <summary>
        /// ICR bit 2 -- word mode.
        /// </summary>
        [System.ComponentModel.Description("WordMode: both data bytes are sent per request (byte packing)")]
        WordMode = 1 << 2,

        /// <summary>
        /// ICR bit 3 -- parity enable.
        /// </summary>
        [System.ComponentModel.Description("ParityEnable: SCSI bus parity generated and checked")]
        ParityEnable = 1 << 3,

        /// <summary>
        /// ICR bit 4 -- SCSI RST line.
        /// </summary>
        [System.ComponentModel.Description("RST: SCSI reset line asserted")]
        Rst = 1 << 4,

        /// <summary>
        /// ICR bit 5 -- SCSI SEL line.
        /// </summary>
        [System.ComponentModel.Description("SEL: SCSI select line asserted")]
        Sel = 1 << 5,

        /// <summary>
        /// ICR bit 6 -- SCSI BSY line.
        /// </summary>
        [System.ComponentModel.Description("BSY (read only): a target holds the SCSI busy line")]
        Bsy = 1 << 6,

        /// <summary>
        /// ICR bit 7 -- SCSI parity line.
        /// </summary>
        [System.ComponentModel.Description("PAR (read only): state of the SCSI parity line; not driven by this model")]
        Par = 1 << 7,
    }

    /// <summary>
    /// Bits of the Interface Control Register high byte (ICR bits 8-15), as
    /// named by <see cref="Sun2SCSICommandStatus"/>, shifted down by 8.
    /// </summary>
    [Flags]
    public enum Sun2SCSIIcrHighBits : byte
    {
        /// <summary>
        /// ICR bit 8 -- SCSI I/O line.
        /// </summary>
        [System.ComponentModel.Description("I/O (read only): 1 = input, target to host")]
        InputOutput = 1 << 0,

        /// <summary>
        /// ICR bit 9 -- SCSI C/D line.
        /// </summary>
        [System.ComponentModel.Description("C/D (read only): 1 = command, 0 = data")]
        CommandData = 1 << 1,

        /// <summary>
        /// ICR bit 10 -- SCSI MSG line.
        /// </summary>
        [System.ComponentModel.Description("MSG (read only): the transfer is a message")]
        Msg = 1 << 2,

        /// <summary>
        /// ICR bit 11 -- new unacknowledged request.
        /// </summary>
        [System.ComponentModel.Description("REQ (read only): a new request the host has not yet acknowledged")]
        Req = 1 << 3,

        /// <summary>
        /// ICR bit 12 -- interrupt request.
        /// </summary>
        [System.ComponentModel.Description("IntRequest (read only): the board is requesting a host interrupt")]
        IntRequest = 1 << 4,

        /// <summary>
        /// ICR bit 13 -- odd length.
        /// </summary>
        [System.ComponentModel.Description("OddLength: a byte was left over in word mode")]
        OddLength = 1 << 5,

        /// <summary>
        /// ICR bit 14 -- bus error.
        /// </summary>
        [System.ComponentModel.Description("BusError (read only): a DMA transfer failed or overran")]
        BusError = 1 << 6,

        /// <summary>
        /// ICR bit 15 -- parity error.
        /// </summary>
        [System.ComponentModel.Description("ParityError (read only): a parity error occurred in the last transaction")]
        ParityError = 1 << 7,
    }

    /// <summary>
    /// Flags for the Sun-2 SCSI Interface Control Register (ICR / Command/Status register).
    /// </summary>
    /// <remarks>
    /// Details from "Multibus_SCSI_Programming_Jul83.pdf". Ported verbatim from the
    /// legacy <c>Emulated.HW.Sun.SCSI.Sun2.CommandStatus</c> enum.
    /// </remarks>
    [Flags]
    public enum Sun2SCSICommandStatus : ushort
    {
        /// <summary>
        /// Interrupt Enable
        /// (read/write)  1=Enable, 0=Disable
        ///
        /// This bit enables and disables the generation of host interrupts.
        /// Clearing this bit causes any pending interrupts to be immediately cleared, as
        /// well as preventing any further interrupts. When this bit is set, the SCSI interface
        /// will interrupt the host when the TARGET sends back status(usually upon completion of a transfer),
        /// and when the TARGET sends a message(usually right after status is sent).
        /// A Bus Error(DMA timeout or overrun) will cause an interrupt if this bit is set.
        /// The Bus Error bit may be used to distinguish a Bus Error interrupt from a status or message interrupt.
        /// </summary>
        IntEnable = 1 << 0,

        /// <summary>
        /// DMA Enable
        /// (read/write)  1=Enable, 0=Disable
        ///
        /// Enables or disables the generation of DMA requests. DMA will only occur during
        /// the Data Transfer phase of a transaction. Commands and Status are transferred using programmed IO.
        /// </summary>
        DmaEnable = 1 << 1,


        /// <summary>
        /// Word mode. (read/write)
        /// Enables or disables Word Mode (byte packing).
        ///
        /// When the interface is in Word Mode, both bytes from the Data Register will be sent over the SCSI bus in response
        /// to data REQuests from the target. When Word Mode is disabled, only the high byte will be sent.
        /// Word Mode is only effective during the data transfer phase of the SCSI transaction,
        /// since it only affects the data register. Commands, status, and messages are always sent one byte at a
        /// time (the state of the Word Mode bit does not matter during the Command phase of the transaction).
        ///
        /// Before a transaction is started, it is necesary to momentarily clear this bit in order to reset the byte packing hardware.
        /// This is necessary because the previous transfer may have involved an odd numberof bytes.
        /// Do this before the selection phase starts, so that the proper ID will be asserted on the SCSI bus.
        /// </summary>
        WordMode = 1 << 2,

        /// <summary>
        /// Parity Enable
        /// (read/write) 1=asserted
        ///
        /// Enables or disables the generation and checking of SCSI data bus parity.
        /// The SCSI spec requires that either all of the devices on the SCSI bus have parity enabled, or
        /// none of them do. In practice, it may be possible and useful to connect two devices
        /// to the SCSI bus, one of which supports parity, and one of which does not.
        /// The host adapter is capable of generating and checking parity for the device which supports it,
        /// and ignoring parity for the device which does not.
        /// </summary>
        ParityEnable = 1 << 3,

        /// <summary>
        /// RST (Reset)
        /// (read/write) 1=asserted
        ///
        /// Control or sense the state of the SCSI RST (Reset) line. Once this signal is asserted,
        /// the software should wait at least 25 microseconds before deasserting it.
        /// The hardware does not enforce this timing. Setting this bit also clears the bus error bit.
        /// </summary>
        RST = 1 << 4,


        /// <summary>
        /// SEL
        /// (read/write) 1=asserted
        ///
        /// Control or sense the state of the SCSI SELect line. This is used to start a transaction.
        /// Here’s how: First clear the Wordmode bit to make sure the byte packing starts out on the right foot.
        /// Write the ID bit of the desired TARGET and the Host Adapter’s own ID bit
        /// (bit 7 unless you can think of a reason to use some other bit)
        /// to the high byte of the SCSI Data register. When the SCSI bus isn’t Busy (as indicatedby the BSY line),
        /// assert SEL by writing a 1 to this bit. When the TARGET recognizes that it is being Selected,
        /// it will assert BSY, after which the host should negate SEL.
        ///
        /// *** Note: The SCSI specification calls for the TARGET device to wait until SEL is negated before
        /// proceeding to REQuest the command from the Host Adapter.
        ///
        /// In practice, the Xebec Disk controller does not do this, but goes ahead and REQuests the command
        /// before SEL is negated. It only requires that SEL be negated before the transaction is finished.
        /// For future compatibility and for good form, negate SEL as soon as possible after the TARGET asserts BSY .
        ///
        /// *** *** Note: Some SCSI target devices do not require that the Host Adapter’s ID bit be asserted concurrently
        /// with the target’s ID bit. The ADES controller does require it, and the SCSI standard requires it,
        /// so both IDs should be asserted.
        ///
        /// I recommend bit 7 for the Host Adapter, since most controllers are shipped configured fox bit 0 as the Target ID ***
        /// </summary>
        SEL = 1 << 5,

        /// <summary>
        /// BSY
        /// (read only) 1=asserted
        ///
        /// Sense that state of the BSY (Busy) line. A TARGET device asserts this line to indicate that it thinks it
        /// is servicing a transaction. The host should not try to Select a TARGET until this line is negated.
        /// It is okay to assert RST while BSY is asserted, but this is an asynchronous hard reset of everything on the SCSI bus,
        /// and will abort whatever is happening.
        /// </summary>
        BSY = 1 << 6,

        /// <summary>
        /// Parity
        /// (read only) 1=asserted
        ///
        /// Sense that state of the BSY (Busy) line. A TARGET device asserts this line to indicate
        /// that it thinks it is servicing a transaction. The host should not try to Select a
        /// TARGET until this line is negated. It is okay to assert RST while BSY is asserted,
        /// but this is an asynchronous hard reset of everything on the SCSI bus, and will abort
        /// whatever is happening.
        /// </summary>
        PAR = 1 << 7,

        /// <summary>
        /// I/O
        /// (read only)  1 = Input (initiator should read), 0 = Output.
        ///
        /// Sense the state of the SCSI I/O line. Used with MSG and C/D to specify the direction and type of transfer that is currently REQuested.
        /// Input means that the direction of transfer is from the TARGET to the Host
        /// </summary>
        InputOutput = 1 << 8,

        /// <summary>
        /// C/D
        /// (read only) 1 = Command, 0 = Data.
        ///
        /// Sense the state of the SCSI C/D line. Used with MSG and I/O to specify the direction
        /// and type of transfer that is currently REQuest ed.
        /// </summary>
        CommandData = 1 << 9,

        /// <summary>
        /// MSG/Message
        /// (read only) 1=asserted
        ///
        /// Sense the state of the MSG (Message) line. In conjunction with C/D and I/O, MSG
        /// indicates what kind of transfer is being requested by the TARGET. When MSG is
        /// asserted (1), the transfer is a message, and the J/O line indicates whether the TARGET
        /// wants to send a message byte or receive a message byte. The only message
        /// that is absolutely required is Command Complete. This one is sent from the TARGET
        /// to the INITIATOR (that’s us, remember?) and tells us that the transaction is
        /// over.
        /// </summary>
        MSG = 1 << 10,

        /// <summary>
        /// REQ/Request
        /// (read only) 1=asserted
        ///
        /// Sense the state of the REQuest line. A target uses this line to control the transfer of
        /// a byte over the SCSI bus. When doing programmed IO transfers on the SCSI bus,
        /// this bit may be used to indicate when it’s time to transfer the next operand (word or
        /// byte) to or from the Data Register.
        ///
        /// This bit does not exactly mirror the state of the SCSI REQ line. When the SCSI
        /// REQ line is first asserted, and the request type is Command, Status, or Message,
        /// then Bit 11 will read as 1. When the request is acknowledged by the CPU accessing
        /// the Command /Status register, Bit 11 will go to 0. It will remain at 0 until the SCSI
        /// REQ line is deasserted and then reasserted. This provides a positive handshake with
        /// the SCSI Target device. When Bit 11 is asserted, the CPU may be certain that it
        /// refers to a new request, rather than the one that was just handled.If the request
        /// type is Data, Bit 11 will only be asserted if DMA is not enabled. This makes it possible
        /// to do programmed I/O during the data phase by polling Bit 11 with DMA disabled.
        /// With DMA disabled, a Data request will only cause Bit 11 to be asserted if
        /// the CPU needs to do something in order to satisfy the request.In other words, if
        /// Wordmode is enabled and the byte-packing hardware either already has the next outgoing
        /// byte or has room for the next incoming byte, then Bit 11 won't be asserted.
        /// The upshot of this is that the CPU may poll the Control register looking for Bit 11
        /// to go to 1. When it does, the CPU has to do something.If DMA is enabled, then
        /// Bit 11 may also be safely polled while waiting for a Status request, because the Data
        /// requests which will be satisfied by DMA will not cause Bit 11 to be asserted.
        /// </summary>
        REQ = 1 << 11,

        /// <summary>
        /// Interrupt request
        /// (read only)
        ///
        /// This bit will read as 1 if the SCSI host adapter is requesting a host interrupt.
        /// If interrupts are disabled, this bit may still read as 1, but no interrupt will actually occur.
        /// An interrupt request will occur as a result of a REQuest from the TARGET for Status or Message.
        ///
        /// REQuests for Data result in a DMA request if DMA is enabled, and an interrupt request if DMA is not enabled.
        /// A Command request never causes an interrupt request.
        ///
        /// The reason is that after the TARGET has been selected:
        ///		* It will very quickly issue the series of Command requests,
        ///		* There is no need for the CPU to go away and wait for an interrupt.
        /// </summary>
        IntRequest = 1 << 12,

        /// <summary>
        /// Odd length
        /// (read/write) 1=asserted
        ///
        /// This bit reflects the state of the even/odd byte counter which is part of the byte
        /// packing/unpacking circuit. At the end of the data transfer when the status is
        /// returned, the host should sense this bit. If it is set, it means that there is a left-over
        /// byte in the data register which did not get DMA’ed into memory. This byte may be
        /// read from the data register with programmed IO. This applies to data that is coming
        /// in from the TARGET to the host, and then only when Wordmode is on.
        ///
        ///
        /// If data is
        /// going out and there is an odd length transfer, then one more byte than necessary
        /// will have been read from host memory (assuming Wordmode is on).
        ///
        /// This byte will
        /// be left in the data register, but it doesn’t matter, since the TARGET will only
        /// request as many bytes as it actually wants. If Odd Length is set at the end of an
        /// outgoing transfer, it means that the value in the DMA Count register is one more
        /// than the number of bytes actually sent to the target. The DMA Count register accurately
        /// reflects the number of bytes that were read from the memory, unless there is
        /// a DMA overrun as described earlier.
        /// </summary>
        OddLength = 1 << 13,


        /// <summary>
        /// Bus error
        /// (read only)
        ///
        /// If a DMA request resulted in the host bus being arbited for and won, but the data
        /// transfer does not successfully complete, then a bus error will be signalled. For the
        /// Multibus board, this means that transfer acknowledge was not returned within 13
        /// microseconds of the start of the transfer.
        ///
        /// For the single board system, any 68000
        /// bus error that occurs during an SCSI DMA transfer will cause this to happen. The
        /// bus error disables further DMA requests, so that the bus will not be loaded down
        /// with repeated requests that can’t be satisfied.
        ///
        /// An interrupt request is raised, which
        /// will cause an interrupt if interrupts are enabled. In order to clear this condition, the
        /// entire SCSI subsystem must be reset by writing to bit 4.
        ///
        /// A DMA overrrun will also cause a Bus Error indication. The reason for this is that
        /// the Bus Error circuit is used to lock out further DMA requests after the first overrun
        /// attempt, again to prevent bus loading from repeated requests. The DMA count
        /// register may be used to distinguish a true Bus Error from a DMA overrun. Refer to
        /// the DMA Count Register description.
        /// </summary>
        BusError = 1 << 14,

        /// <summary>
        /// Parity error
        /// (read only)
        ///
        /// This bit will read as 1 if a parity error occurred during any byte of the previous transaction.
        /// This is latched when a parity error occurs, so that the host can read it at the
        /// end of the transaction. A parity error does not cause an interrupt request. At the
        /// end of a transaction, at the time that status is returned, the Parity Error bit may be
        /// checked.
        ///
        /// If a parity error occurred, the operation may be retried. To clear the Parity
        /// Error indication, momentarily clear the Parity Enable bit. Note that this parity
        /// check only applies to the SCSI bus itself. It does not check the parity of the
        /// memory that is involved in SCSI DMA operations.
        /// </summary>
        ParityError = 1 << 15,


        /// <summary>Mask of writable bits in the low byte of the ICR.</summary>
        MASK_WRITE_ALLOWED_LO = IntEnable | DmaEnable | WordMode | ParityEnable | RST | SEL,

        /// <summary>Mask of writable bits in the high byte of the ICR.</summary>
        MASK_WRITE_ALLOWED_HI = OddLength,

        /// <summary>Combined mask of all writable bits in the 16-bit ICR.</summary>
        MASK_WRITE_ALLOWED = MASK_WRITE_ALLOWED_LO | MASK_WRITE_ALLOWED_HI,
    }


    /// <summary>
    /// Internal Sun-2 SCSI host-adapter state-machine phases.
    /// </summary>
    /// <remarks>
    /// Ported verbatim from the legacy <c>Emulated.HW.Sun.SCSI.Sun2.State</c> enum.
    /// Used by <see cref="Sun2SCSIController"/> to drive the initiator-side
    /// SELECTION / COMMAND / DATA / STATUS / MESSAGE handshake.
    /// </remarks>
    internal enum Sun2SCSIState
    {
        IDLE,
        SELECTION,
        RESELECTION,
        DETECT_PHASE,

        DATA_OUT,
        DATA_OUT_WRITE_BYTE,
        DATA_OUT_WAIT_NO_REQ,

        DATA_IN,
        DATA_IN_READ_BYTE,
        DATA_IN_WAIT_NO_REQ,
        COMMAND,
        COMMAND_SEND_WAIT_REQ,
        COMMAND_SEND_DATA_PHASE,
        COMMAND_SEND_WAIT_NO_REQ,

        STATUS,
        STATUS_READ_BYTE,
        STATUS_WAIT_NO_REQ,
        MESSAGE_OUT,
        MESSAGE_IN,
        MESSAGE_IN_READ_BYTE,
        MESSAGE_IN_WAIT_NO_REQ,
    }


    /// <summary>
    /// DMA transfer size used by <see cref="Sun2SCSIBoard"/> DMA callbacks.
    /// </summary>
    /// <remarks>
    /// Mirrors the legacy <c>IOMemoryBase.DMA_SIZE</c> enum. The Sun-2 host
    /// adapter only ever issues BYTE-sized transfers from the controller's
    /// data-request callback; WORD/LONG are preserved verbatim for API
    /// compatibility with callers that wire host DMA via the delegate.
    /// </remarks>
    public enum Sun2SCSIDmaSize
    {
        /// <summary>8-bit DMA transfer.</summary>
        Byte,
        /// <summary>16-bit DMA transfer.</summary>
        Word,
        /// <summary>32-bit DMA transfer.</summary>
        Long,
    }
}
