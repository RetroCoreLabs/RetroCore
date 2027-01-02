//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The register and status bit names, and whole frames at the serial side, are from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/mc6854.cpp
//   license:BSD-3-Clause, copyright-holders:Antoine Mine
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Motorola.ADLC.MC6854
{
    /// <summary>
    /// Raised when the transmitter has been given a whole frame.
    /// </summary>
    /// <param name="frame">The bytes between the flags, without the frame check sequence. Valid only during the call.</param>
    public delegate void AdlcFrameTransmitted(ReadOnlySpan<byte> frame);

    /// <summary>
    /// Raised when the IRQ output changes.
    /// </summary>
    /// <param name="asserted">True when the chip now asks for an interrupt (the pin itself is active low).</param>
    public delegate void AdlcInterruptHandler(bool asserted);

    /// <summary>
    /// Raised after every register access by the processor.
    /// </summary>
    /// <param name="write">True for a write.</param>
    /// <param name="offset">Register select lines RS1 and RS0, 0 to 3.</param>
    /// <param name="value">The byte read or written.</param>
    /// <param name="sr1">Status register 1 after the access.</param>
    /// <param name="sr2">Status register 2 after the access.</param>
    public delegate void AdlcRegisterAccessHandler(bool write, int offset, byte value, byte sr1, byte sr2);

    /// <summary>
    /// The four register addresses (data sheet table 2). What a write reaches also depends on the
    /// address control bit, bit 0 of control register 1.
    /// </summary>
    public enum MC6854Register
    {
        /// <summary>Status register 1 (read), control register 1 (write).</summary>
        [System.ComponentModel.Description("Read: status 1. Write: control 1")]
        [ChipRegisterBits(typeof(MC6854Status1Bits), Access = RegisterAccess.ReadHasSideEffects)]
        Status1OrControl1 = 0,

        /// <summary>Status register 2 (read), control register 2 or 3 (write).</summary>
        [System.ComponentModel.Description("Read: status 2, and the chip notes which bits were seen. Write: control 2, or control 3 when AC is set")]
        [ChipRegisterBits(typeof(MC6854Status2Bits), Access = RegisterAccess.ReadHasSideEffects)]
        Status2OrControl23 = 1,

        /// <summary>Receive FIFO (read), transmit FIFO "frame continue" (write).</summary>
        [System.ComponentModel.Description("Read: takes the next byte received. Write: a byte to send")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        FifoContinue = 2,

        /// <summary>Receive FIFO (read), transmit FIFO "frame terminate" or control register 4 (write).</summary>
        [System.ComponentModel.Description("Read: takes the next byte received. Write: the last byte of a frame, or control 4 when AC is set")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        FifoLastOrControl4 = 3,
    }

    /// <summary>
    /// Bits of status register 1 (data sheet page 4-170).
    /// </summary>
    [Flags]
    public enum MC6854Status1Bits : byte
    {
        /// <summary>Receiver data available.</summary>
        [System.ComponentModel.Description("RDA — Receiver Data Available")]
        RDA = 1 << 0,

        /// <summary>Status register 2 read request.</summary>
        [System.ComponentModel.Description("S2RQ — Status Register 2 Read Request")]
        S2RQ = 1 << 1,

        /// <summary>
        /// The chip is on the loop. Only loop mode sets it, which is not modelled, so it reads 0.
        /// </summary>
        [System.ComponentModel.Description("LOOP — Loop Status")]
        Loop = 1 << 2,

        /// <summary>
        /// Flag detected: bit 3 (data sheet page 4-170; US patent 4,346,440, Status Register #1 b3).
        /// </summary>
        [System.ComponentModel.Description("FD — Flag Detected")]
        FD = 1 << 3,

        /// <summary>State of the clear-to-send input: 1 = not clear to send.</summary>
        [System.ComponentModel.Description("CTS — Clear To Send")]
        CTS = 1 << 4,

        /// <summary>Transmitter underrun.</summary>
        [System.ComponentModel.Description("TxU — Transmitter Underrun")]
        TxU = 1 << 5,

        /// <summary>Transmitter data register available, or frame complete.</summary>
        [System.ComponentModel.Description("TDRA — Transmitter Data Register Available")]
        TDRA = 1 << 6,

        /// <summary>The IRQ output is active.</summary>
        [System.ComponentModel.Description("IRQ — Interrupt Request asserted")]
        IRQ = 1 << 7,
    }

    /// <summary>
    /// Bits of status register 2 (data sheet page 4-171).
    /// </summary>
    [Flags]
    public enum MC6854Status2Bits : byte
    {
        /// <summary>Address present.</summary>
        [System.ComponentModel.Description("AP — Address Present")]
        AP = 1 << 0,

        /// <summary>Frame valid.</summary>
        [System.ComponentModel.Description("FV — Frame Valid (end of frame)")]
        FV = 1 << 1,

        /// <summary>Inactive idle received.</summary>
        [System.ComponentModel.Description("RxIdle — Receiver Idle")]
        RxIdle = 1 << 2,

        /// <summary>Abort received.</summary>
        [System.ComponentModel.Description("RxAbort — Receiver Abort")]
        RxAbort = 1 << 3,

        /// <summary>Frame check sequence or invalid frame error.</summary>
        [System.ComponentModel.Description("Err — CRC / frame error")]
        Err = 1 << 4,

        /// <summary>State of the data carrier detect input: 1 = no carrier.</summary>
        [System.ComponentModel.Description("DCD — Data Carrier Detect")]
        DCD = 1 << 5,

        /// <summary>Receiver overrun.</summary>
        [System.ComponentModel.Description("Ovrn — Receiver Overrun")]
        Ovrn = 1 << 6,

        /// <summary>Receiver data available.</summary>
        [System.ComponentModel.Description("RDA — Receiver Data Available (copy)")]
        RDA = 1 << 7,
    }

    /// <summary>
    /// Bits of control register 1 (data sheet page 4-166).
    /// </summary>
    [Flags]
    public enum MC6854Control1Bits : byte
    {
        /// <summary>Address control: selects control registers 3 and 4.</summary>
        [System.ComponentModel.Description("AC — Address Control")]
        Ac = 1 << 0,

        /// <summary>Receiver interrupt enable.</summary>
        [System.ComponentModel.Description("RIE — Receiver Interrupt Enable")]
        Rie = 1 << 1,

        /// <summary>Transmitter interrupt enable.</summary>
        [System.ComponentModel.Description("TIE — Transmitter Interrupt Enable")]
        Tie = 1 << 2,

        /// <summary>Received data is taken by DMA: RDA makes no interrupt.</summary>
        [System.ComponentModel.Description("RDSR — Rx DMA request mode")]
        Rdsr = 1 << 3,

        /// <summary>Transmit data is given by DMA: TDRA makes no interrupt.</summary>
        [System.ComponentModel.Description("TDSR — Tx DMA request mode")]
        Tdsr = 1 << 4,

        /// <summary>Discontinue: throw away the rest of the frame being received.</summary>
        [System.ComponentModel.Description("DISC — Receiver Frame Discontinue")]
        Disc = 1 << 5,

        /// <summary>Holds the receiver in reset.</summary>
        [System.ComponentModel.Description("RxRS — Receiver Reset")]
        RxReset = 1 << 6,

        /// <summary>Holds the transmitter in reset.</summary>
        [System.ComponentModel.Description("TxRS — Transmitter Reset")]
        TxReset = 1 << 7,
    }

    /// <summary>
    /// Bits of control register 2 (data sheet page 4-167).
    /// </summary>
    [Flags]
    public enum MC6854Control2Bits : byte
    {
        /// <summary>Prioritized status enable.</summary>
        [System.ComponentModel.Description("PSE — Prioritized Status Enable")]
        Pse = 1 << 0,

        /// <summary>RDA and TDRA stand for two bytes instead of one.</summary>
        [System.ComponentModel.Description("2-byte — Two-byte transfer mode")]
        TwoByteTransfer = 1 << 1,

        /// <summary>1 = flags between frames, 0 = marks.</summary>
        [System.ComponentModel.Description("F/M IDLE — Flag/Mark idle select")]
        FlagMarkIdle = 1 << 2,

        /// <summary>1 = status register 1 bit 6 shows frame complete, 0 = TDRA.</summary>
        [System.ComponentModel.Description("TDRA/FC — SR1 b6 select")]
        TdraSelect = 1 << 3,

        /// <summary>The byte written last is the last of the frame.</summary>
        [System.ComponentModel.Description("TxLast — Transmit Last Data")]
        TxLast = 1 << 4,

        /// <summary>Clears receiver status that has been read.</summary>
        [System.ComponentModel.Description("CLR RxST — Clear Receiver Status")]
        ClearRxStatus = 1 << 5,

        /// <summary>Clears transmitter status that has been read.</summary>
        [System.ComponentModel.Description("CLR TxST — Clear Transmitter Status")]
        ClearTxStatus = 1 << 6,

        /// <summary>Request to send.</summary>
        [System.ComponentModel.Description("RTS — Request To Send")]
        Rts = 1 << 7,
    }

    /// <summary>
    /// Motorola MC6854 Advanced Data Link Controller, as the Acorn Econet uses it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written from the Motorola MC6854 data sheet (pages 4-151 to 4-172 of the data book; the page
    /// numbers in the comments are those).
    /// </para>
    /// <para><b>What the serial side looks like here.</b> Bits are not modelled. A finished frame leaves
    /// through <see cref="OnFrameTransmitted"/> and a received one comes in through
    /// <see cref="InjectFrame"/>, both whole. The machine calls <see cref="PollLine"/> once for each
    /// byte time of the line, and that call is the only clock: it moves the transmitter on by one
    /// byte, brings one received byte into the receive FIFO, and looks whether the line is idle.
    /// Because of that:</para>
    /// <list type="bullet">
    ///   <item><description>A transmitted frame is handed over when its last byte is written, before its
    ///   byte times have passed. The transmitter then still needs those byte times for its own
    ///   status (TDRA, frame complete, underrun, RTS).</description></item>
    ///   <item><description>An answer can therefore arrive while the transmitter is still at work on the
    ///   question. When the receiver is in reset at that point, as it is in a program that sends
    ///   half duplex, the answer waits until the transmitter is done, which is when it would have
    ///   been on the line.</description></item>
    ///   <item><description>The first three bytes of a frame that arrives at a listening receiver are in the
    ///   FIFO at once, and a program that reads faster than the line gets the next byte at once.
    ///   The bytes that follow come later by the same time.</description></item>
    ///   <item><description>More than three bytes can wait in the transmit FIFO. TDRA tells the program not to
    ///   do that; the data sheet does not say what happens to a program that does.</description></item>
    ///   <item><description>One byte time of marks counts as idle. The data sheet wants 15 marks (page 4-171),
    ///   and nothing here is finer than a byte time.</description></item>
    /// </list>
    /// <para><b>The Econet around it.</b> The API has no CTS and DCD inputs, so they are given the levels the
    /// Econet interface has when the network clock runs and nobody else sends: CTS is high while the
    /// RTS output is off and low while it is on, and DCD is low. After a frame of its own the line
    /// is held in flag fill, by this station or the one that answers, for up to
    /// 625 byte times; when nobody has answered by then it goes idle.</para>
    /// <para><b>Not modelled:</b> loop mode, the self test connection of TxD to RxD, NRZI, words shorter than 8
    /// bits (every byte passes as 8 bits), the DMA request pins, and bad frame check sequences. No
    /// abort can be received, so RxABT, ERR and DCD in status register 2 stay 0.</para>
    /// </remarks>
    [Chip(1_000_000,
        Name = "MC6854 ADLC",
        Description = "Advanced Data Link Controller — HDLC frame controller (Acorn Econet)",
        Manufacturer = "Motorola",
        PartNumber = "MC6854",
        Year = 1977)]
    [ChipRegisterMap(typeof(MC6854Register))]
    [ChipIndirectRegisterMap(typeof(MC6854WrittenRegister), RegionName = "Written")]
    public class MC6854ADLC : ChipBase, IMemoryDevice, IIndirectRegisterFile
    {
        // Status register 1 as the data sheet has it (page 4-170). FD is bit 3.
        private const byte Sr1Rda = 0x01;
        private const byte Sr1S2rq = 0x02;
        private const byte Sr1Fd = 0x08;
        private const byte Sr1Cts = 0x10;
        private const byte Sr1TxU = 0x20;
        private const byte Sr1Tdra = 0x40;
        private const byte Sr1Irq = 0x80;

        // Status register 2 (page 4-171).
        private const byte Sr2Ap = (byte)MC6854Status2Bits.AP;
        private const byte Sr2Fv = (byte)MC6854Status2Bits.FV;
        private const byte Sr2RxIdle = (byte)MC6854Status2Bits.RxIdle;
        private const byte Sr2Ovrn = (byte)MC6854Status2Bits.Ovrn;
        private const byte Sr2Rda = (byte)MC6854Status2Bits.RDA;

        // Control register 3 (page 4-168) and 4 (page 4-169); only the bits that are used.
        private const byte Cr3AddressExtend = 0x04;
        private const byte Cr3FlagDetectEnable = 0x10;
        private const byte Cr4SeparateFlags = 0x01;
        private const byte Cr4Abort = 0x20;
        private const byte Cr4AbortExtend = 0x40;

        // Both FIFOs have three registers (page 4-164).
        private const int FifoSize = 3;

        // Pointer bits kept beside each byte in the receive FIFO (page 4-164).
        private const byte MarkAddress = 1;
        private const byte MarkLast = 2;

        // The frame check sequence is 16 bits (page 4-157).
        private const int FrameCheckBytes = 2;

        // A frame with less than 32 bits between the flags has no complete address and control
        // field and frame check sequence (page 4-157). Two bytes and the sequence are 32 bits.
        private const int ShortestFrame = 2;

        // Byte times from the end of our own frame until the first byte of a waiting answer is in
        // the FIFO: an opening flag and the three bytes the receiver holds back before it passes
        // the first on ("more than 24 bits of data", figure 8b), and as much again for the other
        // station to look at our frame. The second half is an assumption.
        private const int AnswerDelayPolls = 8;

        // How long the line stays in flag fill after our own frame when no answer comes. The data
        // sheet knows nothing of this, it is the Econet around the chip; the length is an assumption.
        // At the 64 microseconds the BBC machine gives a byte it is 40 ms, two rounds of a network
        // link that a machine looks at 50 times a second.
        private const int ReplyWaitPolls = 625;

        private enum TxPhase
        {
            Idle,          // between frames: marks, or flags when F/M idle is set
            OpeningFlag,
            Data,          // a byte is in the shift register
            FrameCheck,
            ClosingFlag,
            Abort,
        }

        private readonly uint _startAddress;
        private readonly uint _size;
        private ushort _memoryType;

        private byte _cr1;
        private byte _cr2;
        private byte _cr3;
        private byte _cr4;

        // ── Transmitter ──
        private TxPhase _txPhase;
        private int _txPhaseLeft;                      // byte times left of a phase that takes more than one
        private byte[] _txFrame = new byte[256];       // the frame being written by the program
        private int _txFrameLength;
        private bool _txFrameOpen;                     // bytes written, last byte not yet known
        private bool[] _txQueue = new bool[16];        // one entry per byte not yet sent: true = last of its frame
        private int _txQueueHead;
        private int _txQueueCount;
        private bool _txShiftingLast;                  // the byte in the shift register ends its frame
        private bool _txUnderrun;
        private bool _frameComplete;
        private bool _ctsLevel;                        // the CTS input: true = high = not clear to send
        private bool _ctsStored;                       // it has gone high since the status was cleared

        // ── Receiver ──
        private readonly byte[] _rxFifo = new byte[FifoSize];
        private readonly byte[] _rxFifoMarks = new byte[FifoSize];
        private int _rxFifoCount;                      // entry 0 is the one the program reads
        private byte[] _rxLine = new byte[256];        // the frame on the line
        private int _rxLineLength;
        private int _rxLinePosition;
        private int _rxLineDelay;                      // byte times until its next byte is there
        private bool _rxLineWaiting;                   // it has not started yet: our transmitter is not done
        private bool _rxInAddressField;
        private bool _rxFifoStopped;                   // the last byte of a frame was read with FV still set
        private bool _frameValid;
        private bool _overrun;
        private bool _flagDetected;
        private bool _idleNow;                         // the idle detector
        private bool _idleStored;                      // idle seen since the status was cleared

        // Polls left of the flag fill after our own frame.
        private int _replyWait;
        private bool _answerCameEarly;                 // it came to a listening receiver before our own frame was out

        // The bits the last read of each status register showed. Only those can be cleared by the
        // two clear bits of control register 2 (page 4-167).
        private byte _sr1Shown;
        private byte _sr2Shown;

        private bool _irq;

        /// <summary>
        /// Raised when the transmitter has a whole frame, from within the write that ended it.
        /// </summary>
        public event AdlcFrameTransmitted? OnFrameTransmitted;

        /// <summary>
        /// Raised when the IRQ output changes.
        /// </summary>
        public event AdlcInterruptHandler? OnIRQ;

        /// <summary>
        /// Raised after every register access, for tracing.
        /// </summary>
        public event AdlcRegisterAccessHandler? OnRegisterAccess;

        /// <summary>
        /// For tracing: bytes of received frames the program has not read, in the FIFO and still on the line.
        /// </summary>
        public int DebugRxRemaining => _rxFifoCount + _rxLineLength - _rxLinePosition;

        /// <summary>
        /// For tracing: frame valid is set, whatever the prioritized status mode shows.
        /// </summary>
        public bool DebugFvLatch => _frameValid;

        /// <summary>
        /// Creates an ADLC in the state after a hardware reset.
        /// </summary>
        /// <param name="startAddress">First address of the chip.</param>
        /// <param name="length">Number of addresses; the four registers repeat through them.</param>
        /// <param name="name">Name shown in logs and chip lists.</param>
        public MC6854ADLC(uint startAddress, uint length, string name = "MC6854ADLC")
        {
            Name = name;
            _startAddress = startAddress;
            _size = length;
            ResetState();
        }

        // ── IMemoryDevice ────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _size - 1;

        /// <inheritdoc/>
        public uint Size => _size;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        // ── Status registers ─────────────────────────────────────────────────

        /// <summary>
        /// Status register 1 as a read would show it now, without the effect of a read.
        /// </summary>
        public byte StatusRegister1
        {
            get
            {
                bool prioritized = InControl2(MC6854Control2Bits.Pse);
                int status = 0;

                // Receiver side. S2RQ stands for the stored conditions of status register 2 except
                // RDA (page 4-170). Priority: FD, S2RQ, RDA (figure 10).
                bool request2 = ReceiverConditionStored;
                if (_flagDetected) status |= Sr1Fd;
                if (request2 && !(prioritized && _flagDetected)) status |= Sr1S2rq;
                if ((StatusRegister2 & Sr2Rda) != 0 && !(prioritized && (_flagDetected || request2))) status |= Sr1Rda;

                // Transmitter side. Priority: CTS, TxU, TDRA/FC (figure 10).
                bool cts = CtsStatus;
                if (cts) status |= Sr1Cts;
                if (_txUnderrun && !(prioritized && cts)) status |= Sr1TxU;
                if (TransmitterBit6 && !(prioritized && _txUnderrun)) status |= Sr1Tdra;

                if (_irq) status |= Sr1Irq;
                return (byte)status;
            }
        }

        /// <summary>
        /// Status register 2 as a read would show it now, without the effect of a read.
        /// </summary>
        public byte StatusRegister2
        {
            get
            {
                // Highest priority first (figure 10). With PSE set, a bit hides all below it.
                bool prioritized = InControl2(MC6854Control2Bits.Pse);
                int status = 0;
                if (_frameValid) status |= Sr2Fv;
                if (_overrun) status |= Sr2Ovrn;
                if (prioritized && status != 0) return (byte)status;

                // "The Status bit is the Logical OR of the receiver idling detector (which continues
                // to reflect idling until a "0" is received) and the stored inactive idle condition"
                // (page 4-171).
                if (_idleNow || _idleStored) status |= Sr2RxIdle;
                if (prioritized && status != 0) return (byte)status;

                if (AddressPresent) status |= Sr2Ap;
                if (prioritized && status != 0) return (byte)status;

                if (ReceiverDataAvailable) status |= Sr2Rda;
                return (byte)status;
            }
        }

        /// <summary>
        /// True while the chip asks for an interrupt.
        /// </summary>
        public bool IrqAsserted => _irq;

        /// <summary>True when the byte the program reads next belongs to the address field.</summary>
        private bool AddressPresent => _rxFifoCount > 0 && !_rxFifoStopped && (_rxFifoMarks[0] & MarkAddress) != 0;

        /// <summary>One byte is there, or two in the 2-byte mode (page 4-171, RDA).</summary>
        private bool ReceiverDataAvailable =>
            !_rxFifoStopped && _rxFifoCount >= (InControl2(MC6854Control2Bits.TwoByteTransfer) ? 2 : 1);

        /// <summary>A condition of status register 2 other than RDA is stored.</summary>
        private bool ReceiverConditionStored => _frameValid || _overrun || _idleStored || AddressPresent;

        /// <summary>The CTS status bit: the stored rise of the input, or else its level (page 4-170).</summary>
        private bool CtsStatus => _ctsStored || _ctsLevel;

        /// <summary>
        /// Bit 6 of status register 1: TDRA or frame complete, as control register 2 selects.
        /// </summary>
        /// <remarks>
        /// TDRA needs the first FIFO register empty, or the first two in the 2-byte mode. The bytes
        /// move to the far end of the FIFO by themselves, so that is a matter of how many wait.
        /// CTS suppresses TDRA with or without PSE (pages 4-167 and 4-170); on the frame complete
        /// status it works as any other priority does.
        /// </remarks>
        private bool TransmitterBit6
        {
            get
            {
                if (InControl2(MC6854Control2Bits.TdraSelect))
                    return _frameComplete && !(InControl2(MC6854Control2Bits.Pse) && CtsStatus);

                if (InControl1(MC6854Control1Bits.TxReset) || CtsStatus) return false;
                return _txQueueCount <= (InControl2(MC6854Control2Bits.TwoByteTransfer) ? FifoSize - 2 : FifoSize - 1);
            }
        }

        // ── Register access ──────────────────────────────────────────────────

        /// <inheritdoc/>
        /// <remarks>
        /// The control registers, which a program can write and not read. Bits that are commands are not kept.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            switch ((MC6854WrittenRegister)registerIndex)
            {
                case MC6854WrittenRegister.Control1: return _cr1;
                case MC6854WrittenRegister.Control2: return _cr2;
                case MC6854WrittenRegister.Control3: return _cr3;
                case MC6854WrittenRegister.Control4: return _cr4;
                default: return 0;
            }
        }

        /// <summary>
        /// Shows what a read would give, and changes nothing.
        /// </summary>
        /// <param name="address">Address in the chip; bits 0-1 select the register.</param>
        /// <returns>The register contents.</returns>
        public override byte PeekByte(uint address)
        {
            switch (RegisterSelect(address))
            {
                case 0: return StatusRegister1;
                case 1: return StatusRegister2;
                default:
                    if (_rxFifoCount == 0 && LineByteReady) return _rxLine[_rxLinePosition];
                    return _rxFifo[0];
            }
        }

        /// <summary>
        /// Reads a status register, or takes the next byte out of the receive FIFO.
        /// </summary>
        /// <param name="address">Address in the chip; bits 0-1 select the register.</param>
        /// <returns>The register contents.</returns>
        public byte ReadByte(uint address)
        {
            int offset = RegisterSelect(address);
            byte value;
            switch (offset)
            {
                case 0:
                    value = StatusRegister1;
                    _sr1Shown = value;
                    break;
                case 1:
                    value = StatusRegister2;
                    _sr2Shown = value;
                    break;
                default:
                    value = ReadReceiveFifo();
                    UpdateInterrupt();
                    break;
            }

            OnRegisterAccess?.Invoke(false, offset, value, StatusRegister1, StatusRegister2);
            return value;
        }

        /// <summary>
        /// Writes a control register or the transmit FIFO.
        /// </summary>
        /// <param name="address">Address in the chip; bits 0-1 select the register, with the address control bit (table 2).</param>
        /// <param name="value">The byte.</param>
        public void WriteByte(uint address, byte value)
        {
            int offset = RegisterSelect(address);
            bool addressControl = InControl1(MC6854Control1Bits.Ac);
            bool frameEnded = false;

            switch (offset)
            {
                case 0:
                    WriteControl1(value);
                    break;
                case 1:
                    if (addressControl) _cr3 = value;
                    else frameEnded = WriteControl2(value);
                    break;
                case 2:
                    WriteTransmitFifo(value);
                    break;
                default:
                    if (addressControl) WriteControl4(value);
                    else if (WriteTransmitFifo(value)) frameEnded = MarkLastTransmitByte();
                    break;
            }

            UpdateClearToSend();
            UpdateInterrupt();
            OnRegisterAccess?.Invoke(true, offset, value, StatusRegister1, StatusRegister2);

            // Last, because the answer may come back through InjectFrame before the event returns.
            if (frameEnded) SendFrame();
        }

        private static int RegisterSelect(uint address) => (int)(address & 3);

        private bool InControl1(MC6854Control1Bits bits) => (_cr1 & (byte)bits) != 0;

        private bool InControl2(MC6854Control2Bits bits) => (_cr2 & (byte)bits) != 0;

        /// <summary>
        /// Control register 1 (page 4-166).
        /// </summary>
        private void WriteControl1(byte value)
        {
            // DISCONTINUE goes back to 0 when the frame has been thrown away, which is at once here.
            _cr1 = (byte)(value & ~(byte)MC6854Control1Bits.Disc);

            if ((value & (byte)MC6854Control1Bits.RxReset) != 0) ResetReceiver();
            else if ((value & (byte)MC6854Control1Bits.Disc) != 0) DiscontinueFrame();

            if ((value & (byte)MC6854Control1Bits.TxReset) != 0) ResetTransmitter();
        }

        /// <summary>
        /// Control register 2 (page 4-167).
        /// </summary>
        /// <returns>True when the write ended a frame.</returns>
        private bool WriteControl2(byte value)
        {
            // Tx Last, CLR Rx ST and CLR Tx ST "automatically return to the 0 state".
            const byte Commands = (byte)(MC6854Control2Bits.TxLast | MC6854Control2Bits.ClearRxStatus | MC6854Control2Bits.ClearTxStatus);
            _cr2 = (byte)(value & ~Commands);

            // Frame complete stays until its select bit is written as 0 (page 4-170).
            if (!InControl2(MC6854Control2Bits.TdraSelect)) _frameComplete = false;

            if ((value & (byte)MC6854Control2Bits.ClearRxStatus) != 0) ClearReceiverStatus();
            if ((value & (byte)MC6854Control2Bits.ClearTxStatus) != 0) ClearTransmitterStatus();

            return (value & (byte)MC6854Control2Bits.TxLast) != 0 && MarkLastTransmitByte();
        }

        /// <summary>
        /// Control register 4 (page 4-169). The abort bit goes back to 0 when the abort has begun.
        /// </summary>
        private void WriteControl4(byte value)
        {
            _cr4 = (byte)(value & ~Cr4Abort);
            if ((value & Cr4Abort) != 0 && !InControl1(MC6854Control1Bits.TxReset)) BeginAbort();
        }

        /// <summary>
        /// CLR Rx ST: clears the receiver bits the last status reads showed, except AP and RDA.
        /// </summary>
        /// <remarks>
        /// "The reset signal is enabled only for the bits which have been present during the last
        /// read status operation" (page 4-167), so that a condition is never cleared unseen (page
        /// 4-172, note 3). Of idle only the stored half goes; the detector still shows the line
        /// (page 4-172, note 2).
        /// </remarks>
        private void ClearReceiverStatus()
        {
            if ((_sr1Shown & Sr1Fd) != 0) _flagDetected = false;
            if ((_sr2Shown & Sr2RxIdle) != 0) _idleStored = false;
            if ((_sr2Shown & Sr2Ovrn) != 0) _overrun = false;
            if ((_sr2Shown & Sr2Fv) != 0)
            {
                _frameValid = false;
                if (_rxFifoStopped)
                {
                    // Now the next frame may move to the end of the FIFO (page 4-171, FV).
                    _rxFifoStopped = false;
                    ByteReachedFifoEnd();
                }
            }

            _sr1Shown &= unchecked((byte)~Sr1Fd);
            _sr2Shown = 0;
        }

        /// <summary>
        /// CLR Tx ST: clears underrun and the stored half of CTS when the last read showed them.
        /// </summary>
        private void ClearTransmitterStatus()
        {
            if ((_sr1Shown & Sr1TxU) != 0) _txUnderrun = false;
            if ((_sr1Shown & Sr1Cts) != 0) _ctsStored = false;
            _sr1Shown &= unchecked((byte)~(Sr1TxU | Sr1Cts));
        }

        // ── Transmitter ──────────────────────────────────────────────────────

        /// <summary>
        /// Puts a byte into the transmit FIFO. The first byte after a frame opens the next.
        /// </summary>
        /// <returns>False when the FIFO cannot be loaded: in reset, or with CTS high (page 4-164).</returns>
        private bool WriteTransmitFifo(byte value)
        {
            if (InControl1(MC6854Control1Bits.TxReset) || _ctsLevel) return false;

            if (_txFrameLength == _txFrame.Length) Array.Resize(ref _txFrame, _txFrame.Length * 2);
            _txFrame[_txFrameLength++] = value;
            _txFrameOpen = true;

            if (_txQueueCount == _txQueue.Length) GrowTransmitQueue();
            _txQueue[(_txQueueHead + _txQueueCount) % _txQueue.Length] = false;
            _txQueueCount++;
            return true;
        }

        private void GrowTransmitQueue()
        {
            bool[] larger = new bool[_txQueue.Length * 2];
            for (int i = 0; i < _txQueueCount; i++) larger[i] = _txQueue[(_txQueueHead + i) % _txQueue.Length];
            _txQueue = larger;
            _txQueueHead = 0;
        }

        private bool TakeFromTransmitQueue()
        {
            bool last = _txQueue[_txQueueHead];
            _txQueueHead = (_txQueueHead + 1) % _txQueue.Length;
            _txQueueCount--;
            return last;
        }

        /// <summary>
        /// Makes the byte written last the end of its frame. It has to be in the FIFO still: Tx Last
        /// must come "before the Tx FIFO empties" (page 4-167).
        /// </summary>
        /// <returns>True when that ended a frame.</returns>
        private bool MarkLastTransmitByte()
        {
            if (!_txFrameOpen || _txQueueCount == 0) return false;
            _txQueue[(_txQueueHead + _txQueueCount - 1) % _txQueue.Length] = true;
            _txFrameOpen = false;
            return true;
        }

        /// <summary>
        /// Hands the finished frame to the line.
        /// </summary>
        private void SendFrame()
        {
            int length = _txFrameLength;
            _txFrameLength = 0;
            OnFrameTransmitted?.Invoke(new ReadOnlySpan<byte>(_txFrame, 0, length));
        }

        /// <summary>
        /// One byte time of the transmitter (figure 8a, the transmitter state diagram).
        /// </summary>
        private void ClockTransmitter()
        {
            switch (_txPhase)
            {
                case TxPhase.Idle:
                    if (_txQueueCount > 0)
                    {
                        _txPhase = TxPhase.OpeningFlag;
                        _replyWait = 0;
                    }
                    else if (SendsFlagFill)
                    {
                        FlagSentWithEmptyFifo();
                    }
                    break;

                case TxPhase.OpeningFlag:
                    _txShiftingLast = TakeFromTransmitQueue();
                    _txPhase = TxPhase.Data;
                    break;

                case TxPhase.Data:
                    if (_txShiftingLast)
                    {
                        _txPhase = TxPhase.FrameCheck;
                        _txPhaseLeft = FrameCheckBytes;
                    }
                    else if (_txQueueCount > 0)
                    {
                        _txShiftingLast = TakeFromTransmitQueue();
                    }
                    else
                    {
                        // Out of data in the middle of a frame: "an underrun occurs and the frame is
                        // automatically terminated by transmitting an Abort" (page 4-170).
                        _txUnderrun = true;
                        BeginAbort();
                    }
                    break;

                case TxPhase.FrameCheck:
                    if (--_txPhaseLeft == 0) _txPhase = TxPhase.ClosingFlag;
                    break;

                case TxPhase.ClosingFlag:
                    if (_txQueueCount == 0)
                    {
                        FlagSentWithEmptyFifo();
                        _txPhase = TxPhase.Idle;
                        _replyWait = _answerCameEarly ? 0 : ReplyWaitPolls;
                        _answerCameEarly = false;
                    }
                    else if ((_cr4 & Cr4SeparateFlags) != 0)
                    {
                        _txPhase = TxPhase.OpeningFlag;
                    }
                    else
                    {
                        // The closing flag is the opening flag of the next frame (page 4-169, b0).
                        _txShiftingLast = TakeFromTransmitQueue();
                        _txPhase = TxPhase.Data;
                    }
                    break;

                case TxPhase.Abort:
                    if (--_txPhaseLeft > 0) break;
                    if (InControl2(MC6854Control2Bits.TdraSelect)) _frameComplete = true;
                    _txPhase = TxPhase.Idle;
                    break;
            }
        }

        /// <summary>
        /// Frame complete goes high "when an abort is transmitted or when a flag is transmitted with
        /// no data in the Tx FIFO", if that mode is selected (page 4-170).
        /// </summary>
        private void FlagSentWithEmptyFifo()
        {
            if (InControl2(MC6854Control2Bits.TdraSelect)) _frameComplete = true;
        }

        /// <summary>
        /// Drops the frame and sends an abort: 8 marks, or 16 with abort extend (page 4-169).
        /// </summary>
        private void BeginAbort()
        {
            ClearTransmitFifo();
            _txPhase = TxPhase.Abort;
            _txPhaseLeft = (_cr4 & Cr4AbortExtend) != 0 ? 2 : 1;
        }

        private void ClearTransmitFifo()
        {
            _txQueueHead = 0;
            _txQueueCount = 0;
            _txFrameLength = 0;
            _txFrameOpen = false;
            _txShiftingLast = false;
        }

        /// <summary>
        /// Tx RS: clears the FIFO and the transmitter status; the transmitter sends marks (page 4-166).
        /// </summary>
        private void ResetTransmitter()
        {
            ClearTransmitFifo();
            _txPhase = TxPhase.Idle;
            _txUnderrun = false;
            _frameComplete = false;
            _ctsStored = false;
        }

        /// <summary>True while a frame or an abort is being sent, or waits to be.</summary>
        private bool TransmitterBusy => _txPhase != TxPhase.Idle || _txQueueCount > 0;

        /// <summary>
        /// The RTS output is on. After the control bit goes to 0 it stays on until the frame is
        /// complete and the FIFO is empty (page 4-167).
        /// </summary>
        private bool RequestToSend => InControl2(MC6854Control2Bits.Rts) || TransmitterBusy;

        /// <summary>This station puts flags on the line between frames.</summary>
        private bool SendsFlagFill =>
            InControl2(MC6854Control2Bits.FlagMarkIdle) && RequestToSend && !InControl1(MC6854Control1Bits.TxReset);

        /// <summary>
        /// Works out the CTS input from the RTS output, and stores a rise of it (page 4-170).
        /// </summary>
        private void UpdateClearToSend()
        {
            bool level = !RequestToSend;
            if (level && !_ctsLevel && !InControl1(MC6854Control1Bits.TxReset)) _ctsStored = true;
            _ctsLevel = level;
        }

        // ── Receiver ─────────────────────────────────────────────────────────

        /// <summary>
        /// Puts a frame from another station on the line.
        /// </summary>
        /// <param name="frame">The bytes between the flags, without the frame check sequence.</param>
        /// <returns>
        /// True when the receiver gets the frame. False when it cannot: the frame is shorter than an
        /// address and a control byte, another frame is still on the line, or the receiver is in
        /// reset with no transmission of this chip going on.
        /// </returns>
        public bool InjectFrame(ReadOnlySpan<byte> frame)
        {
            if (frame.Length < ShortestFrame) return false;
            if (_rxLinePosition < _rxLineLength) return false;

            bool receiverInReset = InControl1(MC6854Control1Bits.RxReset);
            if (receiverInReset && !TransmitterBusy) return false;

            if (_rxLine.Length < frame.Length) _rxLine = new byte[Math.Max(frame.Length, _rxLine.Length * 2)];
            frame.CopyTo(_rxLine);
            _rxLineLength = frame.Length;
            _rxLinePosition = 0;

            if (receiverInReset)
            {
                _rxLineWaiting = true;
                _rxLineDelay = AnswerDelayPolls;
                return true;
            }

            BeginReception();
            int atOnce = Math.Min(FifoSize - _rxFifoCount, frame.Length);
            for (int i = 0; i < atOnce; i++) ReceiveByteFromLine();
            _rxLineDelay = atOnce;
            UpdateInterrupt();
            return true;
        }

        /// <summary>True when the frame on the line has started and has bytes left.</summary>
        private bool LineByteReady => !_rxLineWaiting && _rxLinePosition < _rxLineLength;

        /// <summary>
        /// The opening flag has gone by: the line is no longer idle and the address field comes next.
        /// </summary>
        private void BeginReception()
        {
            _rxLineWaiting = false;
            _rxLineDelay = 0;
            _rxInAddressField = true;
            _idleNow = false;
            _replyWait = 0;
            _answerCameEarly = TransmitterBusy;
            FlagReceived();
        }

        /// <summary>FD is stored for each flag, when it is enabled (page 4-168, FDSE).</summary>
        private void FlagReceived()
        {
            if ((_cr3 & Cr3FlagDetectEnable) != 0) _flagDetected = true;
        }

        /// <summary>
        /// Moves the next byte of the frame from the line to the receive FIFO.
        /// </summary>
        private void ReceiveByteFromLine()
        {
            byte value = _rxLine[_rxLinePosition];
            bool first = _rxLinePosition == 0;
            _rxLinePosition++;

            byte marks = 0;
            if (_rxInAddressField)
            {
                marks |= MarkAddress;

                // With address extend on, bit 0 = 0 means another address byte follows, but not when
                // the first one is the null address (pages 4-156 and 4-168).
                bool extended = (_cr3 & Cr3AddressExtend) != 0 && (value & 1) == 0 && !(first && value == 0);
                if (!extended) _rxInAddressField = false;
            }
            if (_rxLinePosition == _rxLineLength)
            {
                marks |= MarkLast;
                FlagReceived();   // the closing flag
            }

            int entry = _rxFifoCount;
            if (entry == FifoSize)
            {
                // "Continued overrunning only destroys data in the first FIFO Register" (page
                // 4-171), the one filled last.
                _overrun = true;
                entry = FifoSize - 1;
            }
            else
            {
                _rxFifoCount++;
            }

            _rxFifo[entry] = value;
            _rxFifoMarks[entry] = marks;
            if (entry == 0 && !_rxFifoStopped) ByteReachedFifoEnd();
        }

        /// <summary>
        /// FV is set when the last byte of a frame gets to the place the program reads (page 4-171).
        /// </summary>
        private void ByteReachedFifoEnd()
        {
            if (_rxFifoCount > 0 && (_rxFifoMarks[0] & MarkLast) != 0) _frameValid = true;
        }

        /// <summary>
        /// Takes the next byte out of the receive FIFO.
        /// </summary>
        private byte ReadReceiveFifo()
        {
            if (_rxFifoCount == 0 && LineByteReady)
            {
                // The program is ahead of the line: it gets the byte now, and the next one keeps
                // its place in time.
                ReceiveByteFromLine();
                _rxLineDelay++;
            }

            byte value = _rxFifo[0];
            if (_rxFifoCount == 0 || _rxFifoStopped) return value;   // nothing new: the old contents

            bool last = (_rxFifoMarks[0] & MarkLast) != 0;
            RemoveOldestReceived();

            // While FV is set nothing follows into the last register, so that two frames are never
            // mixed (page 4-171, FV).
            if (last && _frameValid) _rxFifoStopped = true;
            else ByteReachedFifoEnd();
            return value;
        }

        private void RemoveOldestReceived()
        {
            _rxFifoCount--;
            for (int i = 0; i < _rxFifoCount; i++)
            {
                _rxFifo[i] = _rxFifo[i + 1];
                _rxFifoMarks[i] = _rxFifoMarks[i + 1];
            }
        }

        /// <summary>
        /// DISCONTINUE: throws away the frame being received, but not an earlier one whose end is
        /// already in the FIFO (page 4-166, b5).
        /// </summary>
        private void DiscontinueFrame()
        {
            if (LineByteReady)
            {
                _rxLinePosition = _rxLineLength;
                while (_rxFifoCount > 0 && (_rxFifoMarks[_rxFifoCount - 1] & MarkLast) == 0) _rxFifoCount--;
                return;
            }

            // The whole frame has come in: the one the program is reading is the current one.
            if (_rxFifoStopped) return;
            bool last = false;
            while (_rxFifoCount > 0 && !last)
            {
                last = (_rxFifoMarks[0] & MarkLast) != 0;
                RemoveOldestReceived();
            }
            if (last && _frameValid) _rxFifoStopped = true;
            else ByteReachedFifoEnd();
        }

        /// <summary>
        /// Rx RS: clears the FIFO, the receiver status in both registers, and the synchronization,
        /// so that a frame going by is lost (page 4-166, b6).
        /// </summary>
        private void ResetReceiver()
        {
            _rxFifoCount = 0;
            _rxFifoStopped = false;
            _frameValid = false;
            _overrun = false;
            _flagDetected = false;
            _idleNow = false;
            _idleStored = false;
            if (!_rxLineWaiting) _rxLinePosition = _rxLineLength;
        }

        // ── The line ─────────────────────────────────────────────────────────

        /// <summary>
        /// One byte time of the serial line.
        /// </summary>
        public void PollLine()
        {
            ClockTransmitter();
            ClockReceiver();
            UpdateClearToSend();
            UpdateInterrupt();
        }

        /// <summary>
        /// Brings in the next received byte, or looks at what is on the line between frames.
        /// </summary>
        private void ClockReceiver()
        {
            bool listening = !InControl1(MC6854Control1Bits.RxReset);

            if (_rxLineWaiting)
            {
                // The answer to our own frame. It starts when our transmitter is done, and until
                // then the line carries our frame and the flags around it.
                if (TransmitterBusy) return;
                if (_rxLineDelay > 0)
                {
                    _rxLineDelay--;
                    if (listening) FlagReceived();
                    return;
                }

                if (!listening)
                {
                    // The program never switched its receiver on: the frame passes unheard.
                    _rxLineWaiting = false;
                    _rxLinePosition = _rxLineLength;
                    return;
                }
                BeginReception();
            }

            if (_rxLinePosition < _rxLineLength)
            {
                if (_rxLineDelay > 0) _rxLineDelay--;
                else ReceiveByteFromLine();
                return;
            }

            if (_txPhase != TxPhase.Idle)
            {
                _idleNow = false;
                return;
            }

            bool flags = SendsFlagFill || _replyWait > 0;
            if (_replyWait > 0) _replyWait--;
            if (!listening) return;

            if (flags)
            {
                _idleNow = false;
                FlagReceived();
            }
            else if (!_idleNow)
            {
                // The change to idle is stored and makes the interrupt; an idle line that stays
                // idle does not make another (page 4-171, Rx Idle).
                _idleNow = true;
                _idleStored = true;
            }
        }

        // ── Interrupt ────────────────────────────────────────────────────────

        /// <summary>
        /// Works out the IRQ output: the status that can interrupt, behind RIE and TIE (pages 4-166
        /// and 4-170).
        /// </summary>
        /// <remarks>
        /// Idle and CTS interrupt by their stored half only (page 4-172, note 2). The DMA mode bits
        /// take RDA and TDRA out; frame complete is not TDRA and still interrupts.
        /// </remarks>
        private void UpdateInterrupt()
        {
            bool receiver = _flagDetected || ReceiverConditionStored
                || (ReceiverDataAvailable && !InControl1(MC6854Control1Bits.Rdsr));

            bool byDma = InControl1(MC6854Control1Bits.Tdsr) && !InControl2(MC6854Control2Bits.TdraSelect);
            bool transmitter = _ctsStored || _txUnderrun || (TransmitterBit6 && !byDma);

            bool irq = (receiver && InControl1(MC6854Control1Bits.Rie))
                || (transmitter && InControl1(MC6854Control1Bits.Tie));
            if (irq == _irq) return;

            _irq = irq;
            OnIRQ?.Invoke(irq);
        }

        // ── Reset ────────────────────────────────────────────────────────────

        /// <summary>
        /// The RESET input: both halves go into reset, and RTS, loop mode, DTR and transmit abort
        /// are cleared (page 4-163). The other control bits are cleared too, which the data sheet
        /// leaves open.
        /// </summary>
        public override void Reset()
        {
            ResetState();
            UpdateInterrupt();
        }

        private void ResetState()
        {
            _cr1 = (byte)(MC6854Control1Bits.RxReset | MC6854Control1Bits.TxReset);
            _cr2 = 0;
            _cr3 = 0;
            _cr4 = 0;
            ResetTransmitter();
            _rxLineWaiting = false;
            ResetReceiver();
            _replyWait = 0;
            _answerCameEarly = false;
            _sr1Shown = 0;
            _sr2Shown = 0;
            _ctsLevel = true;
        }
    }
}
