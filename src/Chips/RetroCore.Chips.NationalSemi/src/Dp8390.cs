//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.NationalSemi
{
    /// <summary>
    /// The National Semiconductor DP8390 Network Interface Controller (NIC): the Ethernet chip
    /// of the Novell NE1000 and NE2000 cards.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> National Semiconductor, "DP8390D/NS32490D NIC Network Interface
    /// Controller", July 1995 (literature number SNLS377A). Page numbers in this file are that
    /// document's.</para>
    /// <para><b>What the card sees.</b> Sixteen register addresses (RA0-RA3) whose meaning the
    /// page select bits of the command register choose (pages 16-18); a remote DMA data port
    /// (<see cref="ReadRemoteDma"/>, <see cref="WriteRemoteDma"/>) that the card wires to its
    /// I/O port; the RESET pin (<see cref="SetResetPin"/>); and the INT pin
    /// (<see cref="InterruptChanged"/>). The chip's local bus reaches the card's buffer RAM and
    /// station address PROM through <see cref="LocalRead"/> and <see cref="LocalWrite"/>; the card
    /// owns that memory.</para>
    /// <para><b>The wire.</b> The chip is clocked once per byte time of 10 Mbit/s Ethernet
    /// (<see cref="ByteClockHz"/>, 0.8 microseconds). A packet on the wire takes 8 byte times of
    /// preamble and start-of-frame delimiter (page 3: 62 bits of preamble and a 2-bit synch),
    /// then its bytes, then the 4-byte frame check sequence; after it the wire stays quiet for
    /// the 9.6 microsecond interframe gap (12 byte times; page 12 names the gap timer). Frames
    /// from the host network (<see cref="ReceiveFrame"/>) carry no frame check sequence, so the
    /// chip's receiver computes it as it would arrive. There is no other station on the emulated
    /// wire, so there are no collisions and transmissions never defer except to a frame being
    /// received.</para>
    /// <para><b>Receive.</b> Bytes after the start-of-frame delimiter enter the FIFO; the address
    /// filter looks at the first six (page 2); the local DMA moves the FIFO to buffer memory in
    /// bursts of the DCR threshold (page 22), the first one not before 8 bytes have arrived
    /// (page 3). Packets go into the receive ring of 256-byte pages from PSTART to PSTOP, starting
    /// 4 bytes into page CURR; before the DMA enters a new page it wraps PSTOP to PSTART and
    /// aborts the packet if the page is BNRY (pages 7-9). A packet that is kept gets its 4-byte
    /// header (receive status, next page, byte count) at the start of its first page and CURR
    /// moves past it (pages 10-11).</para>
    /// <para><b>Things not built</b> throw <see cref="NotSupportedException"/> so they are noticed:
    /// the page 2 address counter, reserved register addresses (all but the page 0 reads of 0Ah and 0Bh,
    /// which return 00h; no document gives a value), page 3, word transfers in the
    /// 68000 byte order, loopback with word transfers, and a transmit command while the chip is
    /// stopped.</para>
    /// </remarks>
    // Frequency: the 10 MHz transmit clock of 10 Mbit/s Ethernet (TXC, page 6). Year 0: the year
    // the DP8390 came out was not found in a National document.
    [Chip(10_000_000,
        Name = "DP8390",
        Description = "Network Interface Controller: Ethernet MAC with a receive buffer ring, remote DMA and address filter",
        Manufacturer = "National Semiconductor",
        PartNumber = "DP8390D",
        Year = 0)]
    [ChipIndirectRegisterMap(typeof(Dp8390Register))]
    public sealed class Dp8390 : ChipBase, IWakeableDevice, IIndirectRegisterFile
    {
        // ── Fields ──

        // Registers (page 17-18 names).
        private byte _cr;
        private byte _pstart;
        private byte _pstop;
        private byte _bnry;
        private byte _tpsr;
        private ushort _tbcr;
        private byte _isr;
        private byte _imr;
        private byte _dcr;
        private byte _tcr;
        private byte _rcr;
        private byte _rsr;
        private byte _tsr;
        private byte _ncr;
        private byte _curr;
        private readonly byte[] _par = new byte[6];
        private readonly byte[] _mar = new byte[8];
        private byte _cntr0;
        private byte _cntr1;
        private byte _cntr2;

        // The remote DMA address and byte count. The data sheet's write registers RSAR and RBCR
        // are the counters themselves: the remote write procedure on page 14, step 6, sets them
        // "one less" and "plus one" because the dummy remote read "will now increment" them, and
        // the CRDA registers read the same address back (page 28).
        private ushort _rsar;
        private ushort _rbcr;

        // The current local DMA address (CLDA, page 28), the page 2 next packet pointers.
        private ushort _clda;
        private byte _remoteNext;
        private byte _localNext;

        // The state the STA and STP bits stand for: started (the chip is online), a stop asked
        // while a packet is on the wire (page 19: it "will continue to completion before entering
        // the reset state"), the reset state itself (ISR RST), the RESET pin, and the ring
        // overflow half of RST (page 20: "also set when a Receive Buffer Ring overflow occurs and
        // is cleared when one or more packets have been removed").
        private bool _started;
        private bool _stopPending;
        private bool _resetState;
        private bool _resetPin;
        private bool _overflowRst;
        private bool _interrupt;

        // Remote DMA: the running command, and the latch between the chip and the data port. A
        // remote read fetches one transfer ahead into the latch (PWR, page 6; the dummy remote
        // read on pages 13-14 works because CRDA moves as soon as the read command is given).
        private RemoteCommand _remote;
        private bool _remoteSendPacket;
        private ushort _latch;
        private bool _latchFull;

        // The wire: what it carries now, and the byte times left of a preamble or a gap.
        private WireState _wire;
        private int _wireCountdown;
        private readonly Queue<byte[]> _hostFrames = new Queue<byte[]>();

        // Transmit: a TXP waiting for the wire, and the packet being sent.
        private bool _txRequested;
        private int _txIndex;
        private int _txLength;
        private int _txTotal;
        private bool _txAppendCrc;
        private int _txLoopback;
        private uint _txFcs;
        private byte[] _txBuffer = new byte[1536];
        private bool _atdDisabled;

        // Receive: where the bytes of the packet on the wire go, the bytes counted so far (the
        // receive byte count of the header), the destination address, the filter's verdict, the
        // FIFO and the local DMA address.
        private RxTarget _rxTarget;
        private byte[] _rxFrame = new byte[1536];
        private int _rxLength;
        private int _rxIndex;
        private int _rxCount;
        private readonly byte[] _rxAddress = new byte[6];
        private bool _rxRecognized;
        private bool _rxRejected;
        private bool _rxAborted;
        private bool _rxMulticast;
        private ushort _rxDmaAddress;
        private ushort _rxLastWritten;
        private bool _rxWrittenAny;
        private readonly byte[] _fifo = new byte[FifoBytes];
        private int _fifoHead;
        private int _fifoCount;

        // Loopback: the receive half of the FIFO (page 30: "Only the last 8 bytes of the loopback
        // packet are retained") and its read pointer.
        private readonly byte[] _loopFifo = new byte[8];
        private int _loopWrite;
        private int _loopRead;

        private DeviceWake? _wake;

        // ── Constants ──

        /// <summary>
        /// The chip's clock in the scheduler: one call per byte time of 10 Mbit/s Ethernet.
        /// </summary>
        public const double ByteClockHz = 1_250_000.0;

        /// <summary>
        /// The most frames the host network may queue for the wire before newer ones are dropped.
        /// </summary>
        /// <remarks>
        /// This is the host side, not the chip: a real wire carries one frame at a time, but the
        /// host hands over everything it captured since the last poll at once.
        /// </remarks>
        public const int HostQueueLimit = 256;

        // Byte times of preamble and synch (64 bits) and of the interframe gap (9.6 us).
        private const int PreambleBytes = 8;
        private const int InterframeGapBytes = 12;

        // The FIFO (page 2: "16-byte FIFO"), the receive header (page 11), the shortest packet
        // that is not a runt and the shortest runt that can be kept (page 25, AR).
        private const int FifoBytes = 16;
        private const int HeaderBytes = 4;
        private const int MinimumPacketBytes = 64;
        private const int MinimumRuntBytes = 8;

        // The tally counters stop at 192 (page 29) and set CNT when their top bit is set.
        private const byte CounterLimit = 0xC0;

        // CR bits.
        private const byte CrStop = 0x01;
        private const byte CrStart = 0x02;
        private const byte CrTransmit = 0x04;
        private const byte CrRemoteMask = 0x38;
        private const byte CrAbort = 0x20;
        private const byte CrRemoteRead = 0x08;
        private const byte CrRemoteWrite = 0x10;
        private const byte CrSendPacket = 0x18;

        // ISR bits.
        private const byte IsrPrx = 0x01;
        private const byte IsrPtx = 0x02;
        private const byte IsrRxe = 0x04;
        private const byte IsrOvw = 0x10;
        private const byte IsrCnt = 0x20;
        private const byte IsrRdc = 0x40;
        private const byte IsrRst = 0x80;

        // DCR bits.
        private const byte DcrWts = 0x01;
        private const byte DcrBos = 0x02;
        private const byte DcrLas = 0x04;
        private const byte DcrLs = 0x08;
        private const byte DcrAr = 0x10;

        // TCR bits.
        private const byte TcrCrc = 0x01;
        private const byte TcrLoopbackMask = 0x06;
        private const byte TcrAtd = 0x08;

        // RCR bits.
        private const byte RcrAr = 0x02;
        private const byte RcrAb = 0x04;
        private const byte RcrAm = 0x08;
        private const byte RcrPro = 0x10;
        private const byte RcrMon = 0x20;

        // RSR bits.
        private const byte RsrPrx = 0x01;
        private const byte RsrCrc = 0x02;
        private const byte RsrMpa = 0x10;
        private const byte RsrPhy = 0x20;
        private const byte RsrDis = 0x40;
        private const byte RsrDfr = 0x80;

        // ── Events ──

        /// <summary>
        /// Raised when the INT pin changes.
        /// </summary>
        public event Dp8390InterruptChanged? InterruptChanged;

        /// <summary>
        /// Raised when a frame has gone out on the wire (normal operation, or loopback mode 3,
        /// which sends to the coax as well).
        /// </summary>
        public event Dp8390FrameTransmitted? FrameTransmitted;

        // ── Constructors ──

        /// <summary>
        /// Builds the chip in its power-on reset state.
        /// </summary>
        /// <param name="name">
        /// The chip's name in tools.
        /// </param>
        public Dp8390(string name)
        {
            Name = string.IsNullOrEmpty(name) ? "DP8390" : name;
            Reset();
        }

        // ── Properties ──

        /// <summary>
        /// Gets or sets the local bus read cycle: the card's buffer RAM and PROM.
        /// </summary>
        public Dp8390LocalRead? LocalRead { get; set; }

        /// <summary>
        /// Gets or sets the local bus write cycle into the card's buffer RAM.
        /// </summary>
        public Dp8390LocalWrite? LocalWrite { get; set; }

        /// <summary>
        /// Gets whether the INT pin is active: an interrupt status bit is set whose mask bit is
        /// set (page 20).
        /// </summary>
        public bool InterruptAsserted => _interrupt;

        /// <summary>
        /// Gets whether DCR selects word-wide DMA transfers (WTS, page 22). A card with a 16-bit
        /// data port moves a word per data port access while this is set.
        /// </summary>
        public bool WordTransfers => (_dcr & DcrWts) != 0;

        /// <summary>
        /// Gets whether the chip is online (started and not in the reset state).
        /// </summary>
        public bool Started => _started;

        /// <summary>
        /// Gets the number of host frames waiting for the wire.
        /// </summary>
        public int HostFramesQueued => _hostFrames.Count;

        /// <summary>
        /// Gets the number of host frames dropped because <see cref="HostQueueLimit"/> were already
        /// waiting.
        /// </summary>
        public long HostFramesDropped { get; private set; }

        // ── Public methods ──

        /// <summary>
        /// Power-on reset. The data sheet gives the chip an indeterminate state at power-up (page
        /// 33); here every register starts at 0 and then the RESET pin's settings apply.
        /// </summary>
        public override void Reset()
        {
            _cr = 0;
            _pstart = 0;
            _pstop = 0;
            _bnry = 0;
            _tpsr = 0;
            _tbcr = 0;
            _isr = 0;
            _imr = 0;
            _dcr = 0;
            _tcr = 0;
            _rcr = 0;
            _rsr = 0;
            _tsr = 0;
            _ncr = 0;
            _curr = 0;
            Array.Clear(_par);
            Array.Clear(_mar);
            _cntr0 = 0;
            _cntr1 = 0;
            _cntr2 = 0;
            _rsar = 0;
            _rbcr = 0;
            _clda = 0;
            _remoteNext = 0;
            _localNext = 0;
            _overflowRst = false;
            _latch = 0;
            _atdDisabled = false;
            _hostFrames.Clear();
            _wire = WireState.Idle;
            _wireCountdown = 0;
            _rxTarget = RxTarget.None;
            Array.Clear(_loopFifo);
            _loopWrite = 0;
            _loopRead = 0;
            ApplyResetPinState();
            _resetPin = false;
            UpdateInterrupt();
        }

        /// <summary>
        /// Drives the RESET pin. While it is active the chip is held in the reset state; when it
        /// is let go the chip stays there until a start command (page 5, RESET).
        /// </summary>
        /// <remarks>
        /// The pin clears TXP and STA and sets RD2 and STP in CR, sets RST in ISR, clears IMR,
        /// sets LAS in DCR and clears LB1 and LB0 in TCR (page 29, the reset table); other
        /// registers keep their values. A packet being sent stops at once; one being received is
        /// let go and passes by on the wire. Register accesses while the pin is held are carried
        /// out as at any other time (NOT VERIFIED: the data sheet does not say).
        /// </remarks>
        /// <param name="active">
        /// True while RESET is active.
        /// </param>
        public void SetResetPin(bool active)
        {
            _wake?.Invoke();
            if (active)
            {
                ApplyResetPinState();
            }
            _resetPin = active;
            UpdateInterrupt();
        }

        /// <summary>
        /// Reads a register through RA0-RA3 on the page CR selects, as the CPU does.
        /// </summary>
        /// <param name="offset">
        /// The register address, 0 to 15.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// Thrown for a register that is not built (see the class remarks).
        /// </exception>
        public byte ReadRegister(int offset)
        {
            _wake?.Invoke();
            byte value = ReadRegisterOnPage(_cr >> 6, offset & 0x0F, peek: false);
            UpdateInterrupt();
            return value;
        }

        /// <summary>
        /// Reads a register on the page CR selects without any side effect: counters are not
        /// cleared and the FIFO does not move. A register that is not built reads 0.
        /// </summary>
        /// <param name="offset">
        /// The register address, 0 to 15.
        /// </param>
        /// <returns>
        /// The value a read would return.
        /// </returns>
        public byte PeekRegister(int offset)
        {
            return ReadRegisterOnPage(_cr >> 6, offset & 0x0F, peek: true);
        }

        /// <summary>
        /// Writes a register through RA0-RA3 on the page CR selects.
        /// </summary>
        /// <param name="offset">
        /// The register address, 0 to 15.
        /// </param>
        /// <param name="value">
        /// The value written.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// Thrown for a register or a command that is not built (see the class remarks).
        /// </exception>
        public void WriteRegister(int offset, byte value)
        {
            _wake?.Invoke();
            offset &= 0x0F;
            if (offset == 0)
            {
                WriteCommand(value);
            }
            else
            {
                switch (_cr >> 6)
                {
                    case 0:
                        WritePage0(offset, value);
                        break;
                    case 1:
                        WritePage1(offset, value);
                        break;
                    case 2:
                        WritePage2(offset, value);
                        break;
                    default:
                        // Page 18: "Page 3 should never be modified".
                        throw new NotSupportedException("DP8390: register page 3 (CR PS1 PS0 = 11) is reserved and is not built; write of " +
                            value.ToString("X2") + "h to address " + offset.ToString("X2") + "h.");
                }
            }
            UpdateInterrupt();
        }

        /// <summary>
        /// The card's data port read: takes the remote DMA transfer waiting in the latch.
        /// </summary>
        /// <remarks>
        /// During a remote read the chip has already fetched the transfer from buffer memory into
        /// the latch; taking it (RACK, page 6) makes the chip fetch the next one, and taking the
        /// last one completes the DMA (RDC). With no remote read running the latch keeps its last
        /// value and nothing happens.
        /// </remarks>
        /// <returns>
        /// A byte in bits 7-0 in byte mode; a word (the lower address in bits 7-0) in word mode.
        /// </returns>
        public ushort ReadRemoteDma()
        {
            _wake?.Invoke();
            ushort value = _latch;
            if (_remote == RemoteCommand.Read && _started && _latchFull)
            {
                _latchFull = false;
                if (_rbcr == 0)
                {
                    CompleteRemoteDma();
                }
                else
                {
                    FetchRemoteRead();
                }
                UpdateInterrupt();
            }
            return value;
        }

        /// <summary>
        /// The value <see cref="ReadRemoteDma"/> would return, with no side effect.
        /// </summary>
        /// <returns>
        /// The latch.
        /// </returns>
        public ushort PeekRemoteDma() => _latch;

        /// <summary>
        /// The card's data port write: one remote DMA write transfer.
        /// </summary>
        /// <remarks>
        /// During a remote write the chip writes the latch to buffer memory at the remote address
        /// (WACK, page 5), moves the address on and counts the transfer; the last one completes
        /// the DMA (RDC). With no remote write running only the latch takes the value.
        /// </remarks>
        /// <param name="value">
        /// A byte in bits 7-0 in byte mode; a word (the lower address in bits 7-0) in word mode.
        /// </param>
        public void WriteRemoteDma(ushort value)
        {
            _wake?.Invoke();
            _latch = value;
            if (_remote != RemoteCommand.Write || !_started)
            {
                return;
            }
            if (WordTransfers)
            {
                RequireIntelByteOrder();
                ushort address = (ushort)(_rsar & 0xFFFE);
                Write(address, (byte)value);
                Write((ushort)(address + 1), (byte)(value >> 8));
            }
            else
            {
                Write(_rsar, (byte)value);
            }
            AdvanceRemote();
            if (_rbcr == 0)
            {
                CompleteRemoteDma();
            }
            UpdateInterrupt();
        }

        /// <summary>
        /// Copies the station address the guest loaded (the PAR0-PAR5 registers, page 1). All zeros until the guest has
        /// loaded one. Used by the machine's Ethernet manager to tell a backend that filters by
        /// card address which unicast frames are this card's before the card has sent anything.
        /// </summary>
        /// <param name="address">Receives the 6-byte address.</param>
        /// <returns><c>true</c> when the address is not all zeros.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="address"/> is shorter than 6 bytes.</exception>
        public bool CopyPhysicalAddress(Span<byte> address)
        {
            if (address.Length < 6)
            {
                throw new ArgumentException("A station address is 6 bytes.", nameof(address));
            }
            _par.AsSpan().CopyTo(address);
            for (int i = 0; i < 6; i++)
            {
                if (address[i] != 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// A frame from the host network arrives at the wire. It is sent to the chip after the
        /// frame before it and the interframe gap.
        /// </summary>
        /// <param name="frame">
        /// The buffer; the frame runs from the destination address to the end of the data, with
        /// no frame check sequence. It is copied.
        /// </param>
        /// <param name="offset">
        /// The index of the frame's first byte.
        /// </param>
        /// <param name="length">
        /// The number of frame bytes.
        /// </param>
        public void ReceiveFrame(byte[] frame, int offset, int length)
        {
            if (frame == null || length <= 0)
            {
                return;
            }
            _wake?.Invoke();
            if (_hostFrames.Count >= HostQueueLimit)
            {
                HostFramesDropped++;
                return;
            }
            byte[] copy = new byte[length];
            Array.Copy(frame, offset, copy, 0, length);
            _hostFrames.Enqueue(copy);
        }

        /// <summary>
        /// Runs the wire for the byte times the call stands for.
        /// </summary>
        /// <param name="tick">
        /// The scheduler's tick; <see cref="SchedulerTick.Clocks"/> byte times have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks < 1 ? 1 : tick.Clocks;
            for (long i = 0; i < clocks; i++)
            {
                StepByteTime();
            }
            UpdateInterrupt();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The byte times before the next one with work: none while anything is on the wire or
        /// waiting for it, otherwise until a register access or a frame wakes the chip.
        /// </summary>
        /// <returns>
        /// 0, or <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (_wire != WireState.Idle || _txRequested || _hostFrames.Count != 0)
            {
                return 0;
            }
            return IWakeableDevice.NoWorkUntilWoken;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The register index is the page times 16 plus the register address
        /// (<see cref="Dp8390Register"/>); the read has no side effect.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex < 0 || registerIndex > 0x2F)
            {
                return 0;
            }
            return ReadRegisterOnPage(registerIndex >> 4, registerIndex & 0x0F, peek: true);
        }

        // ── Private methods ──

        // The settings of the RESET pin (page 29) and what it stops.
        private void ApplyResetPinState()
        {
            _cr = (byte)((_cr & ~(CrTransmit | CrStart)) | CrAbort | CrStop);
            _imr = 0;
            _dcr |= DcrLas;
            _tcr = (byte)(_tcr & ~TcrLoopbackMask);
            _started = false;
            _stopPending = false;
            _resetState = true;
            _remote = RemoteCommand.None;
            _remoteSendPacket = false;
            _latchFull = false;
            _txRequested = false;
            if (_wire == WireState.TransmitPreamble || _wire == WireState.TransmitData)
            {
                // The packet stops where it is; the wire goes quiet for a gap.
                _wire = WireState.Gap;
                _wireCountdown = InterframeGapBytes;
            }
            if (_wire == WireState.ReceivePreamble || _wire == WireState.ReceiveData)
            {
                // The rest of the frame passes by; the chip no longer listens.
                _rxTarget = RxTarget.None;
            }
        }

        // A register read on a page; peek leaves every side effect out and reads 0 where a real
        // read would throw.
        private byte ReadRegisterOnPage(int page, int offset, bool peek)
        {
            if (offset == 0)
            {
                return _cr;
            }
            switch (page)
            {
                case 0:
                    return ReadPage0(offset, peek);
                case 1:
                    return ReadPage1(offset);
                case 2:
                    return ReadPage2(offset, peek);
                default:
                    if (peek)
                    {
                        return 0;
                    }
                    throw new NotSupportedException("DP8390: register page 3 (CR PS1 PS0 = 11) is reserved and is not built; read of address " +
                        offset.ToString("X2") + "h.");
            }
        }

        // Page 0 reads (page 17).
        private byte ReadPage0(int offset, bool peek)
        {
            switch (offset)
            {
                case 0x01:
                    return (byte)_clda;
                case 0x02:
                    return (byte)(_clda >> 8);
                case 0x03:
                    return _bnry;
                case 0x04:
                    return _tsr;
                case 0x05:
                    return _ncr;
                case 0x06:
                    return ReadFifo(peek);
                case 0x07:
                    return IsrValue();
                case 0x08:
                    return (byte)_rsar;
                case 0x09:
                    return (byte)(_rsar >> 8);
                case 0x0A:
                case 0x0B:
                    // Reserved for reads (page 17). No document found for the value: no National document
                    // gives one and it is not measured on a real chip. 00h is a choice. It matters to the
                    // Linux 2.0.30 WD80x3 probe (drivers/net/wd.c lines 119-120), which reads both at 300h
                    // while it sums 308h-30Fh.
                    return 0x00;
                case 0x0C:
                    return RsrValue();
                case 0x0D:
                    return TakeCounter(ref _cntr0, peek);
                case 0x0E:
                    return TakeCounter(ref _cntr1, peek);
                case 0x0F:
                    return TakeCounter(ref _cntr2, peek);
                default:
                    if (peek)
                    {
                        return 0;
                    }
                    throw new NotSupportedException("DP8390: page 0 address " + offset.ToString("X2") +
                        "h is reserved for reads and what it returns is not known; not built.");
            }
        }

        // Page 1 reads: the station address, CURR and the multicast filter (page 17).
        private byte ReadPage1(int offset)
        {
            if (offset <= 0x06)
            {
                return _par[offset - 1];
            }
            if (offset == 0x07)
            {
                return _curr;
            }
            return _mar[offset - 0x08];
        }

        // Page 2 reads (page 18; "for diagnostic purposes").
        private byte ReadPage2(int offset, bool peek)
        {
            switch (offset)
            {
                case 0x01:
                    return _pstart;
                case 0x02:
                    return _pstop;
                case 0x03:
                    return _remoteNext;
                case 0x04:
                    return _tpsr;
                case 0x05:
                    return _localNext;
                case 0x0C:
                    return _rcr;
                case 0x0D:
                    return _tcr;
                case 0x0E:
                    return _dcr;
                case 0x0F:
                    return _imr;
                default:
                    if (peek)
                    {
                        return 0;
                    }
                    throw new NotSupportedException("DP8390: page 2 address " + offset.ToString("X2") +
                        (offset == 0x06 || offset == 0x07
                            ? "h is the address counter, which the data sheet does not describe; not built."
                            : "h is reserved; not built."));
            }
        }

        // The FIFO port: the loopback receive half, one byte per read (page 30).
        private byte ReadFifo(bool peek)
        {
            if (peek)
            {
                return _loopFifo[_loopRead & 7];
            }
            if ((_tcr & TcrLoopbackMask) == 0)
            {
                // Page 30: "Reading the FIFO at any other time will cause the NIC to malfunction".
                throw new NotSupportedException("DP8390: the FIFO register was read outside loopback; the data sheet says the chip then malfunctions, which is not built.");
            }
            byte value = _loopFifo[_loopRead & 7];
            _loopRead++;
            return value;
        }

        // ISR as read: the stored bits plus RST from either of its two causes.
        private byte IsrValue()
        {
            byte value = (byte)(_isr & 0x7F);
            if (_resetState || _overflowRst)
            {
                value |= IsrRst;
            }
            return value;
        }

        // RSR as read: DIS follows monitor mode and DFR the carrier (page 26).
        private byte RsrValue()
        {
            byte value = (byte)(_rsr & ~(RsrDis | RsrDfr));
            if ((_rcr & RcrMon) != 0)
            {
                value |= RsrDis;
            }
            if (_wire != WireState.Idle && _wire != WireState.Gap)
            {
                value |= RsrDfr;
            }
            return value;
        }

        // A tally counter read clears it (page 29).
        private static byte TakeCounter(ref byte counter, bool peek)
        {
            byte value = counter;
            if (!peek)
            {
                counter = 0;
            }
            return value;
        }

        // The command register (page 19).
        //
        // RD2 RD1 RD0 = 000 is marked "Not Allowed" on page 19, and the DP83902A data sheet says
        // the same. No National document defines what the chip does then. The MINIX 2.0.4 and
        // ELKS 0.9.2 driver authors treat RD = 000 as "no operation":
        //   MINIX 2.0.4 dp8390.h:  #define CR_DM_NOP 0x00 /* DMA: No Operation */
        //   ELKS 0.9.2 elks/arch/i86/drivers/net/ne2k-asm.S line 827, before it writes CR:
        //     xor %ax,%ax // Switch back to page 0, don't touch the other bits
        // and the drivers ran on real NE2000 boards. Not measured on
        // a real chip. So: the value is stored as written (CR reads the RD field back as 000),
        // the other bits of the same write (STP, STA, TXP, page select) act as in any other
        // write, and a remote DMA that is already running is left as it is - no new command,
        // no abort, no completion. None of the remote DMA branches below matches 000, which is
        // what gives that. A remote read that was waiting for START is still served when STA
        // is in the same write, because that is the START bit's own effect (page 10, step 7).
        private void WriteCommand(byte value)
        {
            int remote = value & CrRemoteMask;

            // Page select, STA and STP. A STP written while started leaves STA set as well
            // (page 19 note).
            byte cr = (byte)((_cr & (CrStop | CrStart | CrTransmit)) | (value & 0xC0) | remote);
            if ((value & CrStop) != 0)
            {
                cr |= CrStop;
                if ((value & CrStart) != 0)
                {
                    cr |= CrStart;
                }
                _cr = cr;
                RequestStop();
            }
            else if ((value & CrStart) != 0)
            {
                _cr = (byte)((cr & ~CrStop) | CrStart);
                StartChip();
            }
            else
            {
                _cr = cr;
            }

            // The remote DMA command (page 19). The same command again while it runs changes
            // nothing (rule 1 on page 19 keeps the RD bits when TXP is set).
            if ((remote & CrAbort) != 0)
            {
                _remote = RemoteCommand.None;
                _remoteSendPacket = false;
                _latchFull = false;
            }
            else if (remote == CrRemoteRead)
            {
                if (_remote != RemoteCommand.Read || _remoteSendPacket)
                {
                    _remote = RemoteCommand.Read;
                    _remoteSendPacket = false;
                    _latchFull = false;
                }
            }
            else if (remote == CrRemoteWrite)
            {
                if (_remote != RemoteCommand.Write)
                {
                    _remote = RemoteCommand.Write;
                    _remoteSendPacket = false;
                    _latchFull = false;
                    if (_started && _rbcr == 0)
                    {
                        CompleteRemoteDma();
                    }
                }
            }
            else if (remote == CrSendPacket)
            {
                if ((_dcr & DcrAr) != 0 && !(_remote == RemoteCommand.Read && _remoteSendPacket))
                {
                    BeginSendPacket();
                }
            }
            ServiceRemoteRead();

            // Transmit (page 19: "Before the transmit command is given the STA bit must be set
            // and the STP bit reset").
            if ((value & CrTransmit) != 0 && !_txRequested && _wire != WireState.TransmitPreamble && _wire != WireState.TransmitData)
            {
                if (!_started || _stopPending)
                {
                    throw new NotSupportedException("DP8390: TXP set while the chip is stopped; what the chip does then is not in the data sheet and is not built.");
                }
                _tsr = 0;
                _ncr = 0;
                _txRequested = true;
                _cr |= CrTransmit;
            }
        }

        // Page 0 writes (page 17).
        private void WritePage0(int offset, byte value)
        {
            switch (offset)
            {
                case 0x01:
                    _pstart = value;
                    break;
                case 0x02:
                    _pstop = value;
                    break;
                case 0x03:
                    if (value != _bnry)
                    {
                        // The host moved the boundary: packets were removed from the ring.
                        _overflowRst = false;
                    }
                    _bnry = value;
                    break;
                case 0x04:
                    _tpsr = value;
                    break;
                case 0x05:
                    _tbcr = (ushort)((_tbcr & 0xFF00) | value);
                    break;
                case 0x06:
                    _tbcr = (ushort)((_tbcr & 0x00FF) | (value << 8));
                    break;
                case 0x07:
                    // A 1 clears a bit; RST cannot be written (page 20).
                    _isr = (byte)(_isr & ~(value & 0x7F));
                    break;
                case 0x08:
                    _rsar = (ushort)((_rsar & 0xFF00) | value);
                    break;
                case 0x09:
                    _rsar = (ushort)((_rsar & 0x00FF) | (value << 8));
                    break;
                case 0x0A:
                    _rbcr = (ushort)((_rbcr & 0xFF00) | value);
                    break;
                case 0x0B:
                    _rbcr = (ushort)((_rbcr & 0x00FF) | (value << 8));
                    break;
                case 0x0C:
                    // Bits 6-7 reserved (page 25); kept as 0 (NOT VERIFIED what they read back).
                    _rcr = (byte)(value & 0x3F);
                    break;
                case 0x0D:
                    // Bits 5-7 reserved (page 23).
                    _tcr = (byte)(value & 0x1F);
                    break;
                case 0x0E:
                    // Bit 7 reserved (page 22).
                    _dcr = (byte)(value & 0x7F);
                    break;
                case 0x0F:
                    // Bit 7 reserved (page 21).
                    _imr = (byte)(value & 0x7F);
                    break;
            }
        }

        // Page 1 writes (page 17).
        private void WritePage1(int offset, byte value)
        {
            if (offset <= 0x06)
            {
                _par[offset - 1] = value;
            }
            else if (offset == 0x07)
            {
                _curr = value;
            }
            else
            {
                _mar[offset - 0x08] = value;
            }
        }

        // Page 2 writes (page 18).
        private void WritePage2(int offset, byte value)
        {
            switch (offset)
            {
                case 0x01:
                    _clda = (ushort)((_clda & 0xFF00) | value);
                    break;
                case 0x02:
                    _clda = (ushort)((_clda & 0x00FF) | (value << 8));
                    break;
                case 0x03:
                    _remoteNext = value;
                    break;
                case 0x05:
                    _localNext = value;
                    break;
                default:
                    throw new NotSupportedException("DP8390: page 2 address " + offset.ToString("X2") +
                        (offset == 0x06 || offset == 0x07
                            ? "h is the address counter, which the data sheet does not describe; not built."
                            : "h is reserved for writes; not built."));
            }
        }

        // STA: the chip leaves the reset state (RST clears, page 20). The RESET pin holds it.
        private void StartChip()
        {
            if (_resetPin)
            {
                return;
            }
            _stopPending = false;
            _resetState = false;
            _started = true;
        }

        // STP: offline once the wire is free of the chip's own packet (page 19).
        private void RequestStop()
        {
            if (!_started)
            {
                _resetState = true;
                return;
            }
            bool busy = _txRequested
                || _wire == WireState.TransmitPreamble || _wire == WireState.TransmitData
                || ((_wire == WireState.ReceivePreamble || _wire == WireState.ReceiveData) && _rxTarget != RxTarget.None);
            if (busy)
            {
                _stopPending = true;
            }
            else
            {
                EnterStopped();
            }
        }

        // The reset state (RST set).
        private void EnterStopped()
        {
            _started = false;
            _stopPending = false;
            _resetState = true;
        }

        // A stop asked for while a packet was on the wire takes effect now.
        private void FinishPendingStop()
        {
            if (_stopPending && !_txRequested)
            {
                EnterStopped();
            }
        }

        // The send packet command (page 15): the DMA starts at the packet BNRY points at, with
        // the byte count from its header, and moves BNRY to the header's next page pointer when
        // it is done. The header bytes are read by the chip's own local DMA.
        private void BeginSendPacket()
        {
            if ((_rbcr >> 8) != 0x0F)
            {
                // Page 15, note 1: "In order for the NIC to correctly execute the Send Packet
                // Command the upper Remote Byte Count Register (RBCR1) must first be loaded with
                // 0FH". What it does otherwise is not described.
                throw new NotSupportedException("DP8390: send packet command with RBCR1 = " + (_rbcr >> 8).ToString("X2") +
                    "h; the data sheet asks for 0Fh first and what happens otherwise is not built.");
            }
            _remote = RemoteCommand.Read;
            _remoteSendPacket = true;
            _latchFull = false;
            _rsar = (ushort)(_bnry << 8);
            _remoteNext = Read((ushort)(_rsar + 1));
            _rbcr = (ushort)(Read((ushort)(_rsar + 2)) | (Read((ushort)(_rsar + 3)) << 8));
        }

        // A running remote read with an empty latch fetches into it: at once when the command is
        // given, and when the chip starts (page 10, step 7: START is "necessary to activate the
        // NIC's Remote DMA channel").
        private void ServiceRemoteRead()
        {
            if (_remote != RemoteCommand.Read || !_started || _latchFull)
            {
                return;
            }
            if (_rbcr == 0)
            {
                CompleteRemoteDma();
                return;
            }
            FetchRemoteRead();
        }

        // One remote read transfer from buffer memory into the latch.
        private void FetchRemoteRead()
        {
            if (WordTransfers)
            {
                RequireIntelByteOrder();
                // Page 22: in word mode "A0 remains low".
                ushort address = (ushort)(_rsar & 0xFFFE);
                _latch = (ushort)(Read(address) | (Read((ushort)(address + 1)) << 8));
            }
            else
            {
                _latch = Read(_rsar);
            }
            _latchFull = true;
            AdvanceRemote();
            // Page 13, section 9.0, "Remote Read": "The DMA Address will be incremented and the
            // Byte Counter will be decremented after each transfer. The DMA is terminated when the
            // Remote Byte Count Register reaches zero." The transfer is this fetch, so the DMA is
            // complete (RDC) once the last one is in the latch, before the host takes it; the
            // host can still read that last transfer from the port. Measured need: the OS/2 NDIS
            // driver NE2000.OS2 reads 15 of the 16 PROM words in word mode (it stops at the 57h
            // signature) and then waits for RDC; it printed "DMA failed in reading PROM" while
            // RDC waited for the 16th read.
            if (_rbcr == 0)
            {
                CompleteRemoteDma();
            }
        }

        // The remote address moves by a transfer and the count drops by one (page 28: "incremented
        // by two for word transfers and by one for byte transfers"). The address wraps from PSTOP
        // to PSTART: page 15 says so for the send packet command. No National document found that
        // says it for a plain remote read; the Linux 2.0.30 driver ne.c counts on it (it reads a ring
        // packet that wraps in one remote read).
        private void AdvanceRemote()
        {
            int step = WordTransfers ? 2 : 1;
            ushort next = (ushort)(_rsar + step);
            if (next == (ushort)(_pstop << 8))
            {
                next = (ushort)(_pstart << 8);
            }
            _rsar = next;
            _rbcr = _rbcr <= step ? (ushort)0 : (ushort)(_rbcr - step);
        }

        // The remote DMA is done (RDC). A send packet moves BNRY on, which frees ring pages.
        private void CompleteRemoteDma()
        {
            _isr |= IsrRdc;
            if (_remoteSendPacket)
            {
                if (_bnry != _remoteNext)
                {
                    _overflowRst = false;
                }
                _bnry = _remoteNext;
            }
            _remote = RemoteCommand.None;
            _remoteSendPacket = false;
            _latchFull = false;
        }

        // Word transfers in the 68000 byte order (BOS = 1) are not built.
        private void RequireIntelByteOrder()
        {
            if ((_dcr & DcrBos) != 0)
            {
                throw new NotSupportedException("DP8390: word transfers with DCR BOS = 1 (68000 byte order) are not built.");
            }
        }

        // One local bus read.
        private byte Read(ushort address)
        {
            Dp8390LocalRead? read = LocalRead;
            if (read == null)
            {
                throw new InvalidOperationException("DP8390 '" + Name + "' has no local bus: the card did not set LocalRead.");
            }
            return read(address);
        }

        // One local bus write.
        private void Write(ushort address, byte value)
        {
            Dp8390LocalWrite? write = LocalWrite;
            if (write == null)
            {
                throw new InvalidOperationException("DP8390 '" + Name + "' has no local bus: the card did not set LocalWrite.");
            }
            write(address, value);
        }

        // The INT pin: an unmasked ISR bit (page 20). RST never interrupts.
        private void UpdateInterrupt()
        {
            bool asserted = (_isr & _imr & 0x7F) != 0;
            if (asserted == _interrupt)
            {
                return;
            }
            _interrupt = asserted;
            InterruptChanged?.Invoke(asserted);
        }

        // One byte time on the wire.
        private void StepByteTime()
        {
            switch (_wire)
            {
                case WireState.Idle:
                    StartWireActivity();
                    break;
                case WireState.Gap:
                    _wireCountdown--;
                    if (_wireCountdown <= 0)
                    {
                        _wire = WireState.Idle;
                        StartWireActivity();
                    }
                    break;
                case WireState.TransmitPreamble:
                    _wireCountdown--;
                    if (_wireCountdown <= 0)
                    {
                        _wire = WireState.TransmitData;
                    }
                    break;
                case WireState.TransmitData:
                    TransmitByte();
                    break;
                case WireState.ReceivePreamble:
                    _wireCountdown--;
                    if (_wireCountdown <= 0)
                    {
                        _wire = WireState.ReceiveData;
                    }
                    break;
                case WireState.ReceiveData:
                    ReceiveWireByte();
                    break;
            }
        }

        // A quiet wire: the chip's own packet first, then the next frame from the host. The
        // preamble starts on this byte time.
        private void StartWireActivity()
        {
            if (_txRequested && _started && !_atdDisabled)
            {
                StartTransmit();
                return;
            }
            if (_txRequested && !_started)
            {
                // A reset took the chip offline after TXP.
                _txRequested = false;
            }
            FinishPendingStop();
            if (_hostFrames.Count != 0)
            {
                StartReceive(_hostFrames.Dequeue());
            }
        }

        // TXP reaches the wire: the packet is TBCR bytes from page TPSR (page 12).
        private void StartTransmit()
        {
            _txRequested = false;
            int length = _tbcr;
            if (length == 0)
            {
                throw new NotSupportedException("DP8390: transmit with TBCR = 0; what the chip sends then is not in the data sheet and is not built.");
            }
            _txLoopback = (_tcr & TcrLoopbackMask) >> 1;
            if (_txLoopback != 0)
            {
                if ((_dcr & DcrLs) != 0)
                {
                    // Page 23: "D3 of the DCR must be set to zero for loopback operation".
                    throw new NotSupportedException("DP8390: transmit in loopback mode " + _txLoopback +
                        " with DCR LS = 1 (normal operation); the data sheet says LS must be 0 for loopback, and what happens otherwise is not built.");
                }
                if (WordTransfers)
                {
                    // Page 30: "The loopback only operates with byte wide transfers".
                    throw new NotSupportedException("DP8390: loopback with word transfers (DCR WTS = 1) is not built; the data sheet needs a special packet layout (page 30).");
                }
                StartLoopbackReceive();
            }
            _txAppendCrc = (_tcr & TcrCrc) == 0;
            _txLength = length;
            _txTotal = length + (_txAppendCrc ? 4 : 0);
            _txIndex = 0;
            if (_txBuffer.Length < length)
            {
                _txBuffer = new byte[length];
            }
            _wire = WireState.TransmitPreamble;
            _wireCountdown = PreambleBytes;
        }

        // One transmitted byte: data from buffer memory through the local DMA, then the CRC.
        private void TransmitByte()
        {
            byte b;
            if (_txIndex < _txLength)
            {
                ushort address = (ushort)((_tpsr << 8) + _txIndex);
                b = Read(address);
                _clda = (ushort)(address + 1);
                _txBuffer[_txIndex] = b;
            }
            else
            {
                int crcByte = _txIndex - _txLength;
                if (crcByte == 0)
                {
                    _txFcs = Dp8390Crc.FrameCheck(new ReadOnlySpan<byte>(_txBuffer, 0, _txLength));
                }
                b = (byte)(_txFcs >> (crcByte * 8));
            }
            if (_txLoopback != 0)
            {
                LoopbackReceiveByte(b);
            }
            _txIndex++;
            if (_txIndex >= _txTotal)
            {
                EndTransmit();
            }
        }

        // The packet is out (page 12; status from the result tables on pages 31-32: 53h for
        // internal loopback, 43h through the SNI, 03h on the coax, which is also the normal path).
        private void EndTransmit()
        {
            _cr = (byte)(_cr & ~CrTransmit);
            switch (_txLoopback)
            {
                case 1:
                    _tsr = 0x53;
                    break;
                case 2:
                    _tsr = 0x43;
                    break;
                default:
                    _tsr = 0x03;
                    break;
            }
            _isr |= IsrPtx;
            if (_txLoopback == 0 || _txLoopback == 3)
            {
                // The host network carries frames without the frame check sequence. With CRC
                // inhibited the packet's last four bytes are the software's own check sequence.
                int length = _txAppendCrc || _txLength < 4 ? _txLength : _txLength - 4;
                FrameTransmitted?.Invoke(_txBuffer, length);
            }
            if (_txLoopback != 0)
            {
                EndLoopbackReceive(ownTransmitter: true, new ReadOnlySpan<byte>(_txBuffer, 0, _txLength));
            }
            _wire = WireState.Gap;
            _wireCountdown = InterframeGapBytes;
            FinishPendingStop();
        }

        // A frame from the host starts on the wire. Where it goes is decided now: into memory
        // when the chip is started and not in loopback; into the loopback FIFO in loopback mode
        // 3, which is open to the network (page 32, note 3); only counted when the chip is
        // offline; nowhere in loopback modes 1 and 2, whose receiver is not on the wire.
        private void StartReceive(byte[] frame)
        {
            int length = frame.Length + 4;
            if (_rxFrame.Length < length)
            {
                _rxFrame = new byte[length];
            }
            Array.Copy(frame, _rxFrame, frame.Length);
            uint fcs = Dp8390Crc.FrameCheck(new ReadOnlySpan<byte>(frame));
            _rxFrame[frame.Length] = (byte)fcs;
            _rxFrame[frame.Length + 1] = (byte)(fcs >> 8);
            _rxFrame[frame.Length + 2] = (byte)(fcs >> 16);
            _rxFrame[frame.Length + 3] = (byte)(fcs >> 24);
            _rxLength = length;
            _rxIndex = 0;

            int loopback = (_tcr & TcrLoopbackMask) >> 1;
            if (!_started)
            {
                _rxTarget = RxTarget.Offline;
            }
            else if (loopback == 0)
            {
                _rxTarget = RxTarget.Memory;
            }
            else if (loopback == 3)
            {
                _rxTarget = RxTarget.Loopback;
                StartLoopbackReceive();
            }
            else
            {
                _rxTarget = RxTarget.None;
            }
            _rxCount = 0;
            _rxRecognized = false;
            _rxRejected = false;
            _rxAborted = false;
            _rxMulticast = false;
            _rxWrittenAny = false;
            _fifoHead = 0;
            _fifoCount = 0;
            _rxDmaAddress = (ushort)((_curr << 8) + HeaderBytes);
            _wire = WireState.ReceivePreamble;
            _wireCountdown = PreambleBytes;
        }

        // One byte of a host frame reaches the receiver.
        private void ReceiveWireByte()
        {
            byte b = _rxFrame[_rxIndex];
            _rxIndex++;
            switch (_rxTarget)
            {
                case RxTarget.Memory:
                    MemoryReceiveByte(b);
                    break;
                case RxTarget.Loopback:
                    LoopbackReceiveByte(b);
                    break;
                case RxTarget.Offline:
                    OfflineReceiveByte(b);
                    break;
            }
            if (_rxIndex >= _rxLength)
            {
                EndWireReceive();
            }
        }

        // The end of a host frame on the wire.
        private void EndWireReceive()
        {
            switch (_rxTarget)
            {
                case RxTarget.Memory:
                    EndMemoryReceive();
                    break;
                case RxTarget.Loopback:
                    EndLoopbackReceive(ownTransmitter: false, new ReadOnlySpan<byte>(_rxFrame, 0, _rxLength));
                    break;
            }
            _rxTarget = RxTarget.None;
            _wire = WireState.Gap;
            _wireCountdown = InterframeGapBytes;
            FinishPendingStop();
        }

        // An offline chip only counts the packets meant for it (page 32: the frames lost tally
        // counts packets missed "due to buffer overflow or being offline").
        private void OfflineReceiveByte(byte b)
        {
            if (_rxCount < 6)
            {
                _rxAddress[_rxCount] = b;
            }
            _rxCount++;
            if (_rxCount == 6 && AddressMatches(out _))
            {
                CountUp(ref _cntr2);
            }
        }

        // A byte for buffer memory: into the FIFO, through the address filter, out by the local
        // DMA in bursts.
        private void MemoryReceiveByte(byte b)
        {
            if (_rxCount < 6)
            {
                _rxAddress[_rxCount] = b;
            }
            _rxCount++;
            if (_rxRejected || _rxAborted)
            {
                return;
            }
            PushFifo(b);
            if (_rxCount == 6)
            {
                RecognizeAddress();
                if (_rxRejected)
                {
                    // Page 2: "If the Address Recognition Logic does not recognize the packet the
                    // FIFO is cleared".
                    _fifoCount = 0;
                    return;
                }
            }
            if (!_rxRecognized || (_rcr & RcrMon) != 0)
            {
                // Monitor mode checks the packet but buffers nothing (page 25).
                if (_rxRecognized)
                {
                    _fifoCount = 0;
                }
                return;
            }
            // The first burst waits for the address field (page 3: "the first local DMA transfer
            // does not occur until 8 bytes have accumulated"); then each burst starts when the
            // threshold is passed (byte mode: n + 1 bytes; word mode: n + 2 bytes, page 3) and
            // moves exactly the threshold (page 35, "FIFO BURST CONTROL").
            int threshold = FifoThreshold();
            int trigger = threshold + (WordTransfers ? 2 : 1);
            if (_rxCount >= 8 && _fifoCount >= trigger)
            {
                DrainFifo(threshold);
            }
        }

        // The address filter on the destination address (page 3, pages 25 and 28), and the auto
        // transmit disable multicasts (page 23).
        private void RecognizeAddress()
        {
            bool match = AddressMatches(out bool multicast);
            _rxMulticast = multicast;
            _rxRecognized = match;
            _rxRejected = !match;
            if (match && (_rcr & RcrMon) == 0)
            {
                _rxDmaAddress = (ushort)((_curr << 8) + HeaderBytes);
                _clda = _rxDmaAddress;
            }
        }

        // Whether the destination address passes the filter; multicast is set for a multicast or
        // broadcast destination.
        private bool AddressMatches(out bool multicast)
        {
            multicast = (_rxAddress[0] & 0x01) != 0;
            if (multicast)
            {
                if ((_tcr & TcrAtd) != 0)
                {
                    int hash = Dp8390Crc.MulticastHash(_rxAddress);
                    if (hash == 62)
                    {
                        _atdDisabled = true;
                    }
                    else if (hash == 63)
                    {
                        _atdDisabled = false;
                    }
                }
                bool broadcast = true;
                for (int i = 0; i < 6; i++)
                {
                    if (_rxAddress[i] != 0xFF)
                    {
                        broadcast = false;
                        break;
                    }
                }
                if (broadcast)
                {
                    // RCR AB (page 25): "0 Packets with broadcast destination address rejected".
                    return (_rcr & RcrAb) != 0;
                }
                if ((_rcr & RcrAm) == 0)
                {
                    return false;
                }
                int bit = Dp8390Crc.MulticastHash(_rxAddress);
                return (_mar[bit >> 3] & (1 << (bit & 7))) != 0;
            }
            if ((_rcr & RcrPro) != 0)
            {
                return true;
            }
            for (int i = 0; i < 6; i++)
            {
                if (_rxAddress[i] != _par[i])
                {
                    return false;
                }
            }
            return true;
        }

        // The DCR FIFO threshold in bytes (page 22): 2, 4, 8 or 12 (1, 2, 4 or 6 words).
        private int FifoThreshold()
        {
            switch ((_dcr >> 5) & 3)
            {
                case 0:
                    return 2;
                case 1:
                    return 4;
                case 2:
                    return 8;
                default:
                    return 12;
            }
        }

        // One byte into the FIFO.
        private void PushFifo(byte b)
        {
            _fifo[(_fifoHead + _fifoCount) % FifoBytes] = b;
            if (_fifoCount < FifoBytes)
            {
                _fifoCount++;
            }
            else
            {
                _fifoHead = (_fifoHead + 1) % FifoBytes;
            }
        }

        // The local DMA moves bytes from the FIFO to buffer memory.
        private void DrainFifo(int count)
        {
            if (WordTransfers)
            {
                RequireIntelByteOrder();
            }
            for (int i = 0; i < count && _fifoCount > 0 && !_rxAborted; i++)
            {
                byte b = _fifo[_fifoHead];
                _fifoHead = (_fifoHead + 1) % FifoBytes;
                _fifoCount--;
                StoreReceivedByte(b);
            }
        }

        // One byte into the receive ring. Before the DMA enters a new page it checks the page
        // against PSTOP (wrap to PSTART) and against BNRY (abort: the ring is full), pages 8-9.
        private void StoreReceivedByte(byte b)
        {
            ushort address = _rxDmaAddress;
            if (_rxWrittenAny && (address & 0xFF) == 0)
            {
                byte page = (byte)(address >> 8);
                if (page == _pstop)
                {
                    page = _pstart;
                    address = (ushort)(page << 8);
                }
                if (page == _bnry)
                {
                    RingOverflow();
                    return;
                }
            }
            Write(address, b);
            _rxLastWritten = address;
            _rxWrittenAny = true;
            _rxDmaAddress = (ushort)(address + 1);
            _clda = _rxDmaAddress;
        }

        // The local DMA reached BNRY: the packet is lost and the ring keeps what it had (page 9).
        // OVW is set and RST with it (page 20); the packet is a missed packet (MPA, CNTR2,
        // and RXE, which lists missed packets, page 20).
        private void RingOverflow()
        {
            _rxAborted = true;
            _fifoCount = 0;
            _isr |= IsrOvw | IsrRxe;
            _overflowRst = true;
            _rsr = (byte)(RsrMpa | (_rxMulticast ? RsrPhy : 0));
            CountUp(ref _cntr2);
            // Page 10: the DMA is restored to the first page of the packet, CURR.
            _rxDmaAddress = (ushort)((_curr << 8) + HeaderBytes);
            _clda = _rxDmaAddress;
        }

        // The end of a packet meant for buffer memory (pages 10-11).
        private void EndMemoryReceive()
        {
            if (!_rxRecognized || _rxAborted)
            {
                return;
            }
            if ((_rcr & RcrMon) != 0)
            {
                // Monitor mode: checked, counted as missed, not stored (pages 25-26).
                _rsr = (byte)(RsrMpa | (_rxMulticast ? RsrPhy : 0));
                CountUp(ref _cntr2);
                _isr |= IsrRxe;
                return;
            }
            DrainFifo(_fifoCount);
            if (_rxAborted)
            {
                return;
            }
            bool runt = _rxCount < MinimumPacketBytes;
            if (runt && ((_rcr & RcrAr) == 0 || _rxCount < MinimumRuntBytes))
            {
                // Rejected: the buffers go back and CURR stays (page 10, "BUFFER RECOVERY").
                _rxDmaAddress = (ushort)((_curr << 8) + HeaderBytes);
                _clda = _rxDmaAddress;
                return;
            }
            // The frame check sequence of a host frame is the chip's own (see StartReceive), so
            // it is always good and a kept packet has no CRC or alignment error.
            int next = (_rxLastWritten >> 8) + 1;
            if ((byte)next == _pstop)
            {
                next = _pstart;
            }
            byte status = (byte)(RsrPrx | (_rxMulticast ? RsrPhy : 0));
            // The header: status, next page, byte count low and high; the count is the bytes
            // received after the start-of-frame delimiter, the check sequence included. (That it
            // does not include the header is read from page 11's StarLAN routine, whose
            // "lower byte count > 0FCh" test only fits a count without the 4 header bytes.)
            ushort header = (ushort)(_curr << 8);
            Write(header, status);
            Write((ushort)(header + 1), (byte)next);
            Write((ushort)(header + 2), (byte)_rxCount);
            Write((ushort)(header + 3), (byte)(_rxCount >> 8));
            _rsr = status;
            _curr = (byte)next;
            _localNext = (byte)next;
            _isr |= IsrPrx;
        }

        // The loopback receiver starts on a new packet: the FIFO's receive half fills from
        // location 0 (page 31).
        private void StartLoopbackReceive()
        {
            _loopWrite = 0;
            _rxCount = 0;
        }

        // One byte into the loopback FIFO, which wraps over its 8 locations (page 31).
        private void LoopbackReceiveByte(byte b)
        {
            if (_rxCount < 6)
            {
                _rxAddress[_rxCount] = b;
            }
            _loopFifo[_loopWrite & 7] = b;
            _loopWrite++;
            _rxCount++;
        }

        // The end of a loopback packet (pages 30-32): the byte count goes into the next three
        // FIFO locations (lower, upper, upper again), the read pointer starts at location 0, and
        // RSR takes the result of the address and CRC checks. ISR gets no PRX in loopback (page
        // 31, note 3). With the CRC appended by the transmitter the receiver always reports a CRC
        // error (note 2 and the result tables); with the CRC inhibited it checks the software's
        // CRC (the address recognition tests on page 32). A packet that does not pass the address
        // filter shows only PRX (test C).
        private void EndLoopbackReceive(bool ownTransmitter, ReadOnlySpan<byte> sent)
        {
            _loopFifo[_loopWrite & 7] = (byte)_rxCount;
            _loopFifo[(_loopWrite + 1) & 7] = (byte)(_rxCount >> 8);
            _loopFifo[(_loopWrite + 2) & 7] = (byte)(_rxCount >> 8);
            _loopRead = 0;
            if (_rxCount < 6)
            {
                _rsr = RsrPrx;
                return;
            }
            bool match = AddressMatches(out bool multicast);
            if (!match)
            {
                _rsr = RsrPrx;
                return;
            }
            bool crcError;
            if (ownTransmitter && _txAppendCrc)
            {
                crcError = true;
            }
            else if (ownTransmitter)
            {
                crcError = !CheckSequenceGood(sent);
            }
            else
            {
                // A host frame carries the check sequence the receiver computed for it.
                crcError = false;
            }
            _rsr = (byte)((crcError ? RsrCrc : RsrPrx) | (multicast ? RsrPhy : 0));
            if (crcError)
            {
                CountUp(ref _cntr1);
            }
        }

        // Whether the last four bytes of a packet are the check sequence of the bytes before.
        private static bool CheckSequenceGood(ReadOnlySpan<byte> packet)
        {
            if (packet.Length < 4)
            {
                return false;
            }
            uint fcs = Dp8390Crc.FrameCheck(packet.Slice(0, packet.Length - 4));
            int n = packet.Length - 4;
            uint got = (uint)(packet[n] | (packet[n + 1] << 8) | (packet[n + 2] << 16) | (packet[n + 3] << 24));
            return fcs == got;
        }

        // A tally counter counts one, stopping at 192, and sets CNT once its top bit is set
        // (pages 29 and 32).
        private void CountUp(ref byte counter)
        {
            if (counter < CounterLimit)
            {
                counter++;
            }
            if ((counter & 0x80) != 0)
            {
                _isr |= IsrCnt;
            }
        }

        // ── Nested types ──

        // The remote DMA command running.
        private enum RemoteCommand
        {
            None,
            Read,
            Write,
        }

        // What the wire carries.
        private enum WireState
        {
            Idle,
            Gap,
            TransmitPreamble,
            TransmitData,
            ReceivePreamble,
            ReceiveData,
        }

        // Where the bytes of a host frame go.
        private enum RxTarget
        {
            None,
            Memory,
            Loopback,
            Offline,
        }
    }
}
