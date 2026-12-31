//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The bidirectional parallel port of the NCR89C100 DMA2: the P_CSR DMA register set, the
    /// configuration registers, the four interface registers and the interrupt control register.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// NCR89C100 DMA2 chapter of the SBus I/O Chipset Data Manual (Rev. 1.0), part three of the
    /// SPARCclassic Engine OEM Technical Manual (801-3137-10): "Bidirectional Parallel Port",
    /// pages 3-37 to 3-60, the chip-level address map (Table 2-7) and the pin list (page 2-5).
    /// Page numbers below are from there.
    /// <para><b>Registers (Table 2-7, DMA2 base + 0xC800000)</b></para>
    /// Offsets from this window's base:
    ///  - +0x00 P_CSR, 32 bits.
    ///  - +0x04 P_ADDR, 32 bits (P_NEXT_ADDR on a write while P_EN_NEXT is set).
    ///  - +0x08 P_BCNT, 24 bits (P_NEXT_BCNT on a write while P_EN_NEXT is set).
    ///  - +0x0C P_TST_CSR, 32 bits, test only.
    ///  - +0x10 P_HCR, 16 bits.
    ///  - +0x12 P_OCR, 16 bits.
    ///  - +0x14 P_DR, +0x15 P_TCR, +0x16 P_OR, +0x17 P_IR, 8 bits each.
    ///  - +0x18 P_ICR, 16 bits.
    /// <para><b>Interrupt</b></para>
    /// sb_p_irq_ is open-drain and goes to SBus level 2, not to the 89C105 directly (the
    /// questions and answers at the end of part three); <see cref="OnInterruptChanged"/> gives
    /// its level. It is active when P_INT_EN is set and P_INT_PEND or P_ERR_PEND is (page 3-40).
    /// <para><b>The pins</b></para>
    /// With nothing plugged into the port the chip's own pulls decide what three pins read: the
    /// pin list (page 2-9) gives p_d_strb and p_ack a 25 uA pull-down and p_bsy_ a 25 uA
    /// pull-up, so an open port reads DS = 0, ACK = 0 and BUSY = 1. The manual gives no pull for
    /// err, slct and p_pe_, and the board's own resistors are not described; until
    /// <see cref="SetInputPins"/> has been called, a read of P_IR throws. Pins the chip drives
    /// itself, and every bit in diagnostic mode (EN_DIAG, page 3-54), read without a device.
    /// <para><b>DMA to the device (pages 3-37 to 3-46)</b></para>
    /// With DIR = 0 the transfer state machine runs, one SBus clock per scheduler clock
    /// (<see cref="Clock"/>): it waits while p_bsy_ is active, reads the next byte from memory at
    /// P_ADDR through <see cref="DvmaRead"/> into P_DR (DMA and PIO share the data register, page
    /// 3-56), holds the data DSS clocks, drives p_d_strb for DSW clocks (3 at least), and then
    /// completes the handshake ACK_OP and BUSY_OP select (page 3-44): none, a p_ack pulse, or a
    /// p_bsy_ pulse; three SBus clocks follow before the next byte. Each byte sent moves P_ADDR on
    /// by one and, with P_EN_CNT, counts P_BCNT down; its 1 to 0 step sets P_TC and either loads
    /// the NEXT registers (P_EN_NEXT with P_NA_LOADED) or stops DMA (P_A_LOADED cleared). A
    /// failed memory read sets P_ERR_PEND, which stops DMA (page 3-42). The device on the pins
    /// sees the data lines and the strobe through <see cref="OnOutputsChanged"/> and answers with
    /// <see cref="SetInputPins"/>. IDLE in P_OCR reads 1 while no byte is in progress.
    /// <para><b>Not modelled</b></para>
    /// Not modelled:
    ///  - the P-FIFO: the SBus reads that fill it ahead of the port (bursts of P_BURST_SIZE).
    ///    The state machine reads each byte from memory when it sends it, so P_ADDR names the
    ///    next byte to go out on the pins (page 3-38: it "points to the next byte that will be
    ///    accessed via the Parallel Port"), and P_DRAINING always reads 00 (nothing is ever
    ///    drained: transfers to memory are not modelled).
    ///  - DMA from the device to memory (DIR = 1), the memory clear (MEM_CLR), and DMA in
    ///    diagnostic mode: P_DMA_ON reading 1 in any of them throws.
    ///  - the slave side of the master write protocol (page 3-48): a strobe from the device
    ///    with DS_DSEL and DIR set is not answered; the strobe latch keeps its assumed 0.
    ///  - which of the PIO latch and the state machine drives p_d_strb while DMA runs: the
    ///    manual does not draw the multiplexer. While a byte is in progress the state machine
    ///    drives it; between bytes the DS latch of P_TCR does.
    ///  - P_TST_CSR, which is "identical to the D_TST_CSR" (page 3-39): any access throws, the
    ///    same as the SCSI one, which is not modelled either.
    ///  - a width rule for the port registers P_HCR to P_ICR: the page 3-11 acknowledge table
    ///    names 8- and 16-bit parallel port registers, but its scan is too damaged to say which
    ///    width each takes, so every width reaches them.
    ///  - P_HCR's TEST bit, which "allows the buried counters to be read": a read with TEST set
    ///    throws, because what the read returns then is not given.
    ///  - bytes +0x1A to +0x1F, which the address map covers but no register uses: an access
    ///    throws.
    /// </remarks>
    [Chip(0,
        Name = "DMA2 parallel port",
        Description = "NCR89C100 DMA2 bidirectional parallel port: P_CSR, P_ADDR, P_BCNT, P_HCR, P_OCR, P_DR, P_TCR, P_OR, P_IR, P_ICR",
        Manufacturer = "NCR",
        PartNumber = "NCR89C100",
        Year = 1993)]
    [ChipRegisterMap(typeof(Dma2ParallelPortRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class Dma2ParallelPort : ChipBase, IMemoryDevice, IWrongWidthAccessDevice, IWakeableDevice
    {
        private uint _start;
        private uint _end;
        private ushort _memoryType;

        private uint _csr;
        private uint _address;
        private uint _nextAddress;
        private uint _byteCount;
        private uint _nextByteCount;

        private ushort _hcr;
        private int _hcrWrittenLanes;
        private ushort _ocr;
        private byte _data;
        private byte _strobeLatch;   // data latched by the last data strobe; none modelled, so it stays at its assumed reset value 0
        private byte _tcr;
        private byte _or;
        private ushort _icr;

        // err, slct and p_pe_ have no pull in the pin list, so nothing says what an open port
        // reads on them until a device (SetInputPins) gives the levels.
        // ASSUMPTION: with nothing connected, err, slct and p_pe_ read low. The pin list gives them no pull.
        private bool _inputPinsKnown = true;
        private bool _errPin;
        private bool _selectPin;
        private bool _paperEmptyPin;

        // p_d_strb and p_ack have a pull-down and p_bsy_ a pull-up (page 2-9): the levels of an open port.
        private bool _strobePin;
        private bool _ackPin;
        private bool _busyPin = true;

        // The interrupt sources as last seen, for the edge detection of the P_ICR bits.
        private bool _sourcesKnown;
        private bool _inputSourcesSeen;
        private bool _errSource;
        private bool _selectSource;
        private bool _paperEmptySource;
        private bool _busySource;
        private bool _ackSource;
        private bool _strobeSource;

        private bool _interruptOut;

        // The DMA transfer state machine (pages 3-43 to 3-46): its state, the SBus clocks left in
        // a timed state, and the strobe it drives while a byte is in progress.
        private TransferState _state;
        private int _timer;
        private bool _machineStrobe;

        // The data lines and the strobe as the device last saw them, to report only a change.
        private byte _shownData;
        private bool _shownStrobe;

        private DeviceWake? _wake;

        // True while Run is on the stack: the device's answer to an output change made by Run
        // (SetInputPins from OnOutputsChanged) must not wake the scheduler into a second Run.
        private bool _running;

        // ── P_CSR bits (pages 3-40, 3-41) ─────────────────────────────────

        /// <summary>
        /// P_CSR bit 0: a parallel port interrupt is pending.
        /// </summary>
        public const uint P_INT_PEND = 1u << 0;

        /// <summary>
        /// P_CSR bit 1: an SBus error on a parallel port transfer.
        /// </summary>
        public const uint P_ERR_PEND = 1u << 1;

        /// <summary>
        /// P_CSR bits 3:2: the P-FIFO is draining.
        /// </summary>
        public const uint P_DRAINING = 3u << 2;

        /// <summary>
        /// P_CSR bit 4: lets the interrupt out of the chip.
        /// </summary>
        public const uint P_INT_EN = 1u << 4;

        /// <summary>
        /// P_CSR bit 5: invalidate the P-FIFO; reads as 0.
        /// </summary>
        public const uint P_INVALIDATE = 1u << 5;

        /// <summary>
        /// P_CSR bit 6: slave access size error.
        /// </summary>
        public const uint P_SLAVE_ERR = 1u << 6;

        /// <summary>
        /// P_CSR bit 7: hardware reset of the parallel port.
        /// </summary>
        public const uint P_RESET = 1u << 7;

        /// <summary>
        /// P_CSR bit 8 (read only): DMA direction, 1 = to memory.
        /// </summary>
        public const uint P_WRITE = 1u << 8;

        /// <summary>
        /// P_CSR bit 9: DMA transfers enabled.
        /// </summary>
        public const uint P_EN_DMA = 1u << 9;

        /// <summary>
        /// P_CSR bit 13: the byte counter counts.
        /// </summary>
        public const uint P_EN_CNT = 1u << 13;

        /// <summary>
        /// P_CSR bit 14: terminal count.
        /// </summary>
        public const uint P_TC = 1u << 14;

        /// <summary>
        /// P_CSR bits 19:18: SBus burst size.
        /// </summary>
        public const uint P_BURST_SIZE = 3u << 18;

        /// <summary>
        /// P_CSR bit 20: no drain and no reset of the P-FIFO on a P_ADDR load.
        /// </summary>
        public const uint P_DIAG = 1u << 20;

        /// <summary>
        /// P_CSR bit 23: P_TC does not interrupt.
        /// </summary>
        public const uint P_TCI_DIS = 1u << 23;

        /// <summary>
        /// P_CSR bit 24: DMA chaining through the NEXT registers.
        /// </summary>
        public const uint P_EN_NEXT = 1u << 24;

        /// <summary>
        /// P_CSR bit 25 (read only): DMA is able to answer parallel port requests.
        /// </summary>
        public const uint P_DMA_ON = 1u << 25;

        /// <summary>
        /// P_CSR bit 26 (read only): the address and byte count are valid.
        /// </summary>
        public const uint P_A_LOADED = 1u << 26;

        /// <summary>
        /// P_CSR bit 27 (read only): the NEXT address and byte count are written but not yet used.
        /// </summary>
        public const uint P_NA_LOADED = 1u << 27;

        /// <summary>
        /// P_CSR bits 31:28: the device id, hard-wired to 1010.
        /// </summary>
        public const uint P_DEV_ID = 0xAu << 28;

        // The bits a write stores (page 3-40). P_RESET is among them: it stays set until
        // written to zero (page 3-41).
        private const uint CsrStoredBits = P_INT_EN | P_RESET | P_EN_DMA | P_EN_CNT | P_BURST_SIZE
            | P_DIAG | P_TCI_DIS | P_EN_NEXT;

        // ── P_OCR bits (pages 3-53, 3-54) ─────────────────────────────────

        /// <summary>
        /// P_OCR bit 3 (read only): the data transfer state machines are idle.
        /// </summary>
        public const ushort OCR_IDLE = 1 << 3;

        /// <summary>
        /// P_OCR bit 7: the transfer state machines and timers are held in reset.
        /// </summary>
        public const ushort OCR_SRST = 1 << 7;

        /// <summary>
        /// P_OCR bit 10: diagnostic mode.
        /// </summary>
        public const ushort OCR_EN_DIAG = 1 << 10;

        /// <summary>
        /// P_OCR bit 11: p_ack is bidirectional.
        /// </summary>
        public const ushort OCR_ACK_DSEL = 1 << 11;

        /// <summary>
        /// P_OCR bit 12: p_bsy_ is bidirectional.
        /// </summary>
        public const ushort OCR_BUSY_DSEL = 1 << 12;

        /// <summary>
        /// P_OCR bit 13: p_d_strb is bidirectional.
        /// </summary>
        public const ushort OCR_DS_DSEL = 1 << 13;

        /// <summary>
        /// P_OCR bit 15: memory clear.
        /// </summary>
        public const ushort OCR_MEM_CLR = 1 << 15;

        // Bit 1 "always reads as 1"; bits 2, 4, 5 and 6 are unused and read 0; IDLE is read only.
        private const ushort OcrReadsOne = 1 << 1;
        private const ushort OcrStoredBits = 0xFF81;

        /// <summary>
        /// P_OCR bit 8: the transfer completes with a p_ack pulse.
        /// </summary>
        public const ushort OCR_ACK_OP = 1 << 8;

        /// <summary>
        /// P_OCR bit 9: the transfer completes with a p_bsy_ pulse.
        /// </summary>
        public const ushort OCR_BUSY_OP = 1 << 9;

        // P_OCR after reset: all 0 but DS_DSEL and IDLE, and bit 1 (page 3-53).
        private const ushort OcrResetValue = OCR_DS_DSEL;

        // ── P_TCR bits (page 3-56) ────────────────────────────────────────

        /// <summary>
        /// P_TCR bit 0: data strobe.
        /// </summary>
        public const byte TCR_DS = 1 << 0;

        /// <summary>
        /// P_TCR bit 1: acknowledge.
        /// </summary>
        public const byte TCR_ACK = 1 << 1;

        /// <summary>
        /// P_TCR bit 2: busy (the p_bsy_ pin, active low).
        /// </summary>
        public const byte TCR_BUSY = 1 << 2;

        /// <summary>
        /// P_TCR bit 3: direction, 0 = write to the device, 1 = read from it.
        /// </summary>
        public const byte TCR_DIR = 1 << 3;

        // ── P_ICR bits (pages 3-58, 3-59) ─────────────────────────────────

        /// <summary>
        /// P_ICR bits 15:10: the six interrupt pending bits, each cleared by writing a 1.
        /// </summary>
        public const ushort ICR_PENDING = 0xFC00;

        private const ushort IcrErrEnable = 1 << 0;
        private const ushort IcrErrRising = 1 << 1;
        private const ushort IcrSelectEnable = 1 << 2;
        private const ushort IcrSelectRising = 1 << 3;
        private const ushort IcrPaperEmptyEnable = 1 << 4;
        private const ushort IcrPaperEmptyRising = 1 << 5;
        private const ushort IcrBusyEnable = 1 << 6;
        private const ushort IcrBusyRising = 1 << 7;
        private const ushort IcrAckEnable = 1 << 8;
        private const ushort IcrStrobeEnable = 1 << 9;
        private const ushort IcrErrPending = 1 << 10;
        private const ushort IcrSelectPending = 1 << 11;
        private const ushort IcrPaperEmptyPending = 1 << 12;
        private const ushort IcrBusyPending = 1 << 13;
        private const ushort IcrAckPending = 1 << 14;
        private const ushort IcrStrobePending = 1 << 15;

        private const uint ByteCountMask = 0x00FF_FFFF;
        private const uint WindowBytes = 0x20;

        // The shortest data strobe, and the gap from the end of a handshake to the next byte's
        // data on the pins, in SBus clocks (pages 3-44 to 3-46).
        private const int MinimumStrobeClocks = 3;
        private const int NextByteClocks = 3;

        /// <summary>
        /// The level of an output pin changed.
        /// </summary>
        /// <param name="asserted">
        /// True when the pin is active.
        /// </param>
        public delegate void PinChangedHandler(bool asserted);

        /// <summary>
        /// Raised when sb_p_irq_ changes: P_INT_EN and (P_INT_PEND or P_ERR_PEND).
        /// </summary>
        public event PinChangedHandler? OnInterruptChanged;

        /// <summary>
        /// The data lines or the data strobe the port drives changed.
        /// </summary>
        /// <param name="data">
        /// The levels on p_data(7:0), a 1 bit a high line.
        /// </param>
        /// <param name="strobe">
        /// True while p_d_strb is high at the pin (the strobe active; the cable's -STROBE is the
        /// inverse, page 3-45 note 6).
        /// </param>
        public delegate void OutputsChangedHandler(byte data, bool strobe);

        /// <summary>
        /// Raised when the data lines or the data strobe change while the port drives them (DIR =
        /// 0): the device on the port watches this.
        /// </summary>
        public event OutputsChangedHandler? OnOutputsChanged;

        /// <summary>
        /// Build the port's register window.
        /// </summary>
        /// <param name="baseAddress">
        /// The address of P_CSR (DMA2 base + 0xC800000).
        /// </param>
        public Dma2ParallelPort(uint baseAddress)
        {
            Name = "DMA2 parallel port";
            _start = baseAddress;
            _end = baseAddress + WindowBytes - 1;
            Reset();
        }

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _end;

        /// <inheritdoc/>
        public uint Size => _end - _start + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// P_CSR as a read returns it.
        /// </summary>
        public uint ControlStatus => ReadCsr();

        /// <summary>
        /// P_ICR as a read returns it.
        /// </summary>
        public ushort InterruptControl => _icr;

        /// <summary>
        /// The sb_p_irq_ output.
        /// </summary>
        public bool InterruptAsserted => _interruptOut;

        /// <summary>
        /// The SBus read the DMA uses for the bytes it sends; null until the machine connects it.
        /// </summary>
        public Dma2EthernetChannel.DvmaByteReader? DvmaRead { get; set; }

        /// <summary>
        /// The levels on p_data(7:0) while the port drives them.
        /// </summary>
        public byte DataLines => _data;

        /// <summary>
        /// True while p_d_strb is driven high (the strobe active).
        /// </summary>
        public bool StrobeOutput => StrobeDriven() && StrobePinLevel();

        /// <summary>
        /// True while the transfer state machine is sending a byte (P_OCR IDLE reads 0).
        /// </summary>
        public bool TransferInProgress => _state != TransferState.Idle;

        /// <summary>
        /// An SBus reset (sb_reset_): the reset states on pages 3-41 and 3-52 to 3-58.
        /// </summary>
        /// <remarks>
        /// P_CSR, P_OCR (but DS_DSEL), P_OR and P_ICR to 0, DIR in P_TCR to 1 and its output
        /// latches to 0. P_HCR and P_DR are undefined after a reset (pages 3-52 and 3-56). ASSUMPTION,
        /// not a documented value: this model resets both to 0, so the SunOS kernel's probe reads
        /// a value that is not 0xFFFF (BUGS.md, Sun-4m parallel port row). P_ADDR and P_BCNT are not given a reset value; they are left as they
        /// were, and P_A_LOADED and P_NA_LOADED say they are not valid.
        /// </remarks>
        public override void Reset()
        {
            _csr = 0;
            _hcr = 0;
            _hcrWrittenLanes = 3;   // ASSUMPTION: reset value of P_HCR is undefined in the manual; 0 here.
            _ocr = OcrResetValue;
            _strobeLatch = 0;
            _data = 0;              // ASSUMPTION: reset value of P_DR is undefined in the manual; 0 here.
            _tcr = TCR_DIR;
            _or = 0;
            _icr = 0;
            StopTransfer();
            _sourcesKnown = false;
            _inputSourcesSeen = false;
            RefreshSources();
            RefreshInterrupt();
            ShowOutputs();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _start && address <= _end;

        /// <summary>
        /// Move the register window.
        /// </summary>
        /// <param name="startAddress">
        /// First address (inclusive).
        /// </param>
        /// <param name="endAddress">
        /// Last address (inclusive).
        /// </param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _start = startAddress;
            _end = endAddress;
            OnAddressesChanged();
        }

        /// <summary>
        /// Give the levels of the pins the device on the port drives.
        /// </summary>
        /// <remarks>
        /// Each is the level of the pin: true is high. err, slct and p_pe_ are inputs; p_d_strb,
        /// p_ack and p_bsy_ only count while P_OCR and DIR make them inputs (page 3-55). A change
        /// is an edge for the P_ICR interrupts.
        /// </remarks>
        /// <param name="error">
        /// The err pin.
        /// </param>
        /// <param name="select">
        /// The slct pin.
        /// </param>
        /// <param name="paperEmpty">
        /// The p_pe_ pin.
        /// </param>
        /// <param name="strobe">
        /// The p_d_strb pin.
        /// </param>
        /// <param name="acknowledge">
        /// The p_ack pin.
        /// </param>
        /// <param name="busy">
        /// The p_bsy_ pin.
        /// </param>
        public void SetInputPins(bool error, bool select, bool paperEmpty, bool strobe, bool acknowledge, bool busy)
        {
            Wake();
            bool ackBefore = AckPinLevel();
            bool busyBefore = BusyPinLevel();
            _inputPinsKnown = true;
            _errPin = error;
            _selectPin = select;
            _paperEmptyPin = paperEmpty;
            _strobePin = strobe;
            _ackPin = acknowledge;
            _busyPin = busy;
            RefreshSources();
            OnHandshakePins(ackBefore, busyBefore);
            RefreshInterrupt();
        }

        /// <summary>
        /// A CPU byte read of a register.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The register byte (big-endian lanes).
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// A register or bit whose value the manual does not give in this state.
        /// </exception>
        public byte ReadByte(uint address)
        {
            Wake();
            return PeekByte(address);
        }

        /// <summary>
        /// The bus refused a CPU access for its width: set P_SLAVE_ERR (page 3-40).
        /// </summary>
        /// <remarks>
        /// P_CSR, P_ADDR, P_BCNT and P_TST_CSR are on-chip registers, and "a byte or half-word
        /// access to an on-chip register" gets an SBus error acknowledge (page 3-11); the register
        /// enum declares that. P_SLAVE_ERR is "Set on slave access size error to a PP register",
        /// and reset by P_RESET, P_INVALIDATE or a write of 1. The access moved no data.
        /// </remarks>
        /// <param name="address">
        /// The bus address of the access.
        /// </param>
        /// <param name="widthBytes">
        /// Its width.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        public void OnWrongWidthAccess(uint address, int widthBytes, bool isWrite)
        {
            _csr |= P_SLAVE_ERR;
        }

        /// <summary>
        /// A debugger read. No register read has a side effect, so it is the same as a CPU read.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The register byte.
        /// </returns>
        public byte PeekByte(uint address)
        {
            uint offset = address - _start;
            int wordShift = (3 - (int)(offset & 3)) * 8;
            int halfShift = (1 - (int)(offset & 1)) * 8;
            switch (offset)
            {
                case 0x00: case 0x01: case 0x02: case 0x03:
                    return (byte)(ReadCsr() >> wordShift);
                case 0x04: case 0x05: case 0x06: case 0x07:
                    return (byte)(_address >> wordShift);
                case 0x08: case 0x09: case 0x0A: case 0x0B:
                    return (byte)((_byteCount & ByteCountMask) >> wordShift);
                case 0x0C: case 0x0D: case 0x0E: case 0x0F:
                    throw TestCsrNotModelled();
                case 0x10: case 0x11:
                    return (byte)(ReadHcr(offset) >> halfShift);
                case 0x12: case 0x13:
                    return (byte)(ReadOcr() >> halfShift);
                case 0x14:
                    return ReadData();
                case 0x15:
                    return ReadTcr();
                case 0x16:
                    return _or;
                case 0x17:
                    return ReadInputRegister();
                case 0x18: case 0x19:
                    return (byte)(_icr >> halfShift);
                default:
                    throw UndescribedByte(offset);
            }
        }

        /// <summary>
        /// A CPU byte write of a register; each byte lane acts on its own bits.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// The write starts DMA, touches P_TST_CSR, or reaches a byte no register uses.
        /// </exception>
        public void WriteByte(uint address, byte value)
        {
            Wake();
            uint offset = address - _start;
            int wordShift = (3 - (int)(offset & 3)) * 8;
            int halfShift = (1 - (int)(offset & 1)) * 8;
            uint wordLane = 0xFFu << wordShift;
            uint wordBits = (uint)value << wordShift;
            switch (offset)
            {
                case 0x00: case 0x01: case 0x02: case 0x03:
                    WriteCsrLane(wordLane, wordBits);
                    break;
                case 0x04: case 0x05: case 0x06: case 0x07:
                    WriteAddressLane(wordLane, wordBits);
                    break;
                case 0x08: case 0x09: case 0x0A: case 0x0B:
                    WriteByteCountLane(wordLane, wordBits);
                    break;
                case 0x0C: case 0x0D: case 0x0E: case 0x0F:
                    throw TestCsrNotModelled();
                case 0x10: case 0x11:
                    _hcr = (ushort)((_hcr & ~(0xFF << halfShift)) | (value << halfShift));
                    _hcrWrittenLanes |= 1 << (int)(offset & 1);
                    break;
                case 0x12: case 0x13:
                    _ocr = (ushort)((_ocr & ~(0xFF << halfShift)) | ((value << halfShift) & OcrStoredBits & (0xFF << halfShift)));
                    if ((_ocr & OCR_SRST) != 0)
                    {
                        StopTransfer();
                    }
                    RefreshSources();
                    CheckDma();
                    break;
                case 0x14:
                    // "The data port is not accessible via slave write cycles during DMA
                    // (P_DMA_ON=1). Any write cycles during DMA will not generate errors, the
                    // data will simply not be written" (pages 3-55, 3-56).
                    if (!DmaOn())
                    {
                        _data = value;
                    }
                    break;
                case 0x15:
                    _tcr = (byte)(value & (TCR_DS | TCR_ACK | TCR_BUSY | TCR_DIR));
                    RefreshSources();
                    CheckDma();
                    break;
                case 0x16:
                    // Bits 0 to 5 are read/write, 6 and 7 read 0 (page 3-57).
                    _or = (byte)(value & 0x3F);
                    RefreshSources();
                    break;
                case 0x17:
                    // P_IR: every bit is read only (page 3-57).
                    break;
                case 0x18: case 0x19:
                    WriteIcrLane(halfShift, value);
                    break;
                default:
                    throw UndescribedByte(offset, value);
            }
            RefreshInterrupt();
            ShowOutputs();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The SBus clocks before the transfer state machine next has work.
        /// </summary>
        /// <returns>
        /// The clocks to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> while it waits
        /// for a register write or a pin (a register access and <see cref="SetInputPins"/> wake
        /// it).
        /// </returns>
        public long ClocksUntilWork()
        {
            switch (_state)
            {
                case TransferState.Idle:
                    return CanStartByte() ? 0 : IWakeableDevice.NoWorkUntilWoken;
                case TransferState.Setup:
                case TransferState.Strobe:
                case TransferState.Gap:
                    return _timer > 0 ? _timer - 1 : 0;
                default:
                    return IWakeableDevice.NoWorkUntilWoken;
            }
        }

        /// <summary>
        /// One SBus clock of the transfer state machine.
        /// </summary>
        public override void Tick() => Run(1);

        /// <summary>
        /// The SBus clocks the scheduler's tick stands for.
        /// </summary>
        /// <param name="tick">
        /// The scheduler's tick; <see cref="SchedulerTick.Clocks"/> is the number of SBus clocks.
        /// </param>
        public override void Clock(in SchedulerTick tick) => Run(tick.Clocks);

        /// <summary>
        /// Runs the transfer state machine for a number of SBus clocks.
        /// </summary>
        /// <param name="clocks">
        /// The SBus clocks.
        /// </param>
        public void Run(long clocks)
        {
            _running = true;
            try
            {
                RunClocks(clocks);
            }
            finally
            {
                _running = false;
            }
        }

        private void RunClocks(long clocks)
        {
            // A byte starts on the clock the previous one's gap ends: starting costs no clock.
            while (true)
            {
                switch (_state)
                {
                    case TransferState.Idle:
                        if (!CanStartByte())
                        {
                            return;
                        }
                        StartByte();
                        RefreshInterrupt();
                        ShowOutputs();
                        continue;
                    case TransferState.Setup:
                    case TransferState.Strobe:
                    case TransferState.Gap:
                        if (clocks <= 0)
                        {
                            return;
                        }
                        if (_timer > clocks)
                        {
                            _timer -= (int)clocks;
                            return;
                        }
                        clocks -= _timer;
                        _timer = 0;
                        TimerDone();
                        break;
                    default:
                        // Waiting for p_ack or p_bsy_: only SetInputPins moves it on.
                        return;
                }
                RefreshInterrupt();
                ShowOutputs();
            }
        }

        private uint ReadCsr()
        {
            uint value = (_csr & ~(P_INT_PEND | P_WRITE | P_DMA_ON)) | P_DEV_ID;
            if (InterruptPending())
            {
                value |= P_INT_PEND;
            }
            // P_WRITE is DIR OR MEM_CLR (page 3-42).
            if ((_tcr & TCR_DIR) != 0 || (_ocr & OCR_MEM_CLR) != 0)
            {
                value |= P_WRITE;
            }
            if (DmaOn())
            {
                value |= P_DMA_ON;
            }
            return value;
        }

        private void WriteCsrLane(uint laneMask, uint bits)
        {
            _csr = (_csr & ~(CsrStoredBits & laneMask)) | (bits & CsrStoredBits & laneMask);
            if ((bits & laneMask & P_RESET) != 0)
            {
                StopTransfer();
                // Page 3-41: invalidates the P-FIFO (empty here: no DMA), and P_TC, P_ERR_PEND
                // and P_SLAVE_ERR are reset by it.
                _csr &= ~(P_TC | P_ERR_PEND | P_SLAVE_ERR);
            }
            if ((bits & laneMask & P_INVALIDATE) != 0)
            {
                // Page 3-41: resets P_ERR_PEND and P_TC; with P_EN_NEXT, P_A_LOADED and
                // P_NA_LOADED too. P_SLAVE_ERR is reset by it (page 3-40).
                _csr &= ~(P_TC | P_ERR_PEND | P_SLAVE_ERR);
                if ((_csr & P_EN_NEXT) != 0)
                {
                    _csr &= ~(P_A_LOADED | P_NA_LOADED);
                }
            }
            if ((bits & laneMask & P_SLAVE_ERR) != 0)
            {
                _csr &= ~P_SLAVE_ERR;
            }
            if ((bits & laneMask & P_TC) != 0 && (_csr & P_EN_NEXT) != 0)
            {
                _csr &= ~P_TC;
            }
            CheckDma();
        }

        private void WriteAddressLane(uint laneMask, uint bits)
        {
            if ((_csr & P_EN_NEXT) != 0)
            {
                _nextAddress = (_nextAddress & ~laneMask) | bits;
                _csr |= P_NA_LOADED;
            }
            else
            {
                // A P_ADDR write also invalidates the P-FIFO (page 3-39), empty here.
                _address = (_address & ~laneMask) | bits;
                _csr |= P_A_LOADED;
            }
            CheckDma();
        }

        private void WriteByteCountLane(uint laneMask, uint bits)
        {
            // A 24-bit down counter; bits 31:24 read 0 (page 3-39).
            uint counterLanes = laneMask & ByteCountMask;
            if ((_csr & P_EN_NEXT) != 0)
            {
                _nextByteCount = (_nextByteCount & ~counterLanes) | (bits & counterLanes);
            }
            else
            {
                _byteCount = (_byteCount & ~counterLanes) | (bits & counterLanes);
            }
        }

        private ushort ReadHcr(uint offset)
        {
            if ((_hcrWrittenLanes & (1 << (int)(offset & 1))) == 0)
            {
                throw new NotSupportedException(
                    $"DMA2 PP: read of P_HCR byte +0x{offset:X2} before it was written; its reset value is unknown (page 3-52)");
            }
            if ((_hcr & 0x8000) != 0)
            {
                throw new NotSupportedException(
                    "DMA2 PP: read of P_HCR with TEST set; the manual says the buried counters can then be read, not what the read returns (page 3-52)");
            }
            // Bit 7 is unused and reads 0.
            return (ushort)(_hcr & 0xFF7F);
        }

        private ushort ReadOcr() => (ushort)(_ocr | OcrReadsOne | (_state == TransferState.Idle ? OCR_IDLE : 0));

        private byte ReadData()
        {
            // With DIR = 1 a read gives the data latched by the last data strobe (page 3-55); no
            // strobe is modelled, so the latch keeps its assumed reset value 0. With DIR = 0 it
            // gives the data previously written.
            return (_tcr & TCR_DIR) != 0 ? _strobeLatch : _data;
        }

        private byte ReadTcr()
        {
            int value = _tcr & TCR_DIR;
            if ((_ocr & OCR_EN_DIAG) != 0)
            {
                // Diagnostic mode: DS, ACK and BUSY read from the internal latches (page 3-54).
                return (byte)(value | (_tcr & (TCR_DS | TCR_ACK | TCR_BUSY)));
            }
            if (StrobePinLevel())
            {
                value |= TCR_DS;
            }
            if (AckPinLevel())
            {
                value |= TCR_ACK;
            }
            if (BusyPinLevel())
            {
                value |= TCR_BUSY;
            }
            return (byte)value;
        }

        private byte ReadInputRegister()
        {
            if ((_ocr & OCR_EN_DIAG) != 0)
            {
                // Diagnostic mode: bits 0 to 2 come from P_OR bits 0 to 2 (page 3-54).
                return (byte)(_or & 0x07);
            }
            RequireInputPins("P_IR (err, slct, p_pe_)");
            int value = 0;
            if (_errPin)
            {
                value |= 1 << 0;
            }
            if (_selectPin)
            {
                value |= 1 << 1;
            }
            if (_paperEmptyPin)
            {
                value |= 1 << 2;
            }
            return (byte)value;
        }

        private void WriteIcrLane(int halfShift, byte value)
        {
            ushort lane = (ushort)(0xFF << halfShift);
            ushort bits = (ushort)(value << halfShift);
            ushort enables = (ushort)(~ICR_PENDING & 0xFFFF);
            // Bits 9:0 are read/write; each pending bit is cleared by writing a 1 to it, and a 0
            // leaves it (page 3-59).
            _icr = (ushort)((_icr & ~(enables & lane)) | (bits & enables & lane));
            _icr = (ushort)(_icr & ~(bits & ICR_PENDING & lane));
        }

        // The pins the chip drives itself read back what it drives; the rest need the device.
        private bool StrobePinLevel()
        {
            // p_d_strb is an output when DS_DSEL = 0, or with DS_DSEL = 1 and DIR = 0 (page 3-55).
            if (StrobeDriven())
            {
                return _state != TransferState.Idle ? _machineStrobe : (_tcr & TCR_DS) != 0;
            }
            return _strobePin;
        }

        // p_d_strb is an output when DS_DSEL = 0, or with DS_DSEL = 1 and DIR = 0 (page 3-55).
        private bool StrobeDriven() => (_ocr & OCR_DS_DSEL) == 0 || (_tcr & TCR_DIR) == 0;

        private bool AckPinLevel()
        {
            // p_ack is an output only with ACK_DSEL = 1 and DIR = 1 (page 3-55).
            if ((_ocr & OCR_ACK_DSEL) != 0 && (_tcr & TCR_DIR) != 0)
            {
                return (_tcr & TCR_ACK) != 0;
            }
            return _ackPin;
        }

        private bool BusyPinLevel()
        {
            // p_bsy_ is an output only with BUSY_DSEL = 1 and DIR = 1 (page 3-57).
            if ((_ocr & OCR_BUSY_DSEL) != 0 && (_tcr & TCR_DIR) != 0)
            {
                return (_tcr & TCR_BUSY) != 0;
            }
            return _busyPin;
        }

        private void RequireInputPins(string what)
        {
            if (!_inputPinsKnown)
            {
                throw new NotSupportedException(
                    $"DMA2 PP: read of {what}, which reflects pins with no pull in the pin list (page 2-9); nothing is connected and the manual does not say what an open port reads");
            }
        }

        // Page 3-40: P_INT_PEND is the OR of the enabled sources, (P_TC AND NOT P_TCI_DIS) and
        // the six P_ICR pending bits.
        private bool InterruptPending()
        {
            if ((_csr & P_TC) != 0 && (_csr & P_TCI_DIS) == 0)
            {
                return true;
            }
            return (Pending(IcrErrPending, IcrErrEnable)
                | Pending(IcrSelectPending, IcrSelectEnable)
                | Pending(IcrPaperEmptyPending, IcrPaperEmptyEnable)
                | Pending(IcrBusyPending, IcrBusyEnable)
                | Pending(IcrAckPending, IcrAckEnable)
                | Pending(IcrStrobePending, IcrStrobeEnable));
        }

        private bool Pending(ushort pending, ushort enable) => (_icr & pending) != 0 && (_icr & enable) != 0;

        private bool DmaOn()
        {
            // Page 3-42: (P_A_LOADED or P_NA_LOADED) and P_EN_DMA and not P_ERR_PEND.
            return (_csr & (P_A_LOADED | P_NA_LOADED)) != 0 && (_csr & P_EN_DMA) != 0 && (_csr & P_ERR_PEND) == 0;
        }

        private void CheckDma()
        {
            if (!DmaOn())
            {
                return;
            }
            if ((_tcr & TCR_DIR) != 0 || (_ocr & OCR_MEM_CLR) != 0)
            {
                throw new NotSupportedException(
                    $"DMA2 PP: P_CSR 0x{ReadCsr():X8} turns parallel port DMA on with DIR or MEM_CLR set (pages 3-37 to 3-48); DMA to memory and the memory clear are not modelled");
            }
            if ((_ocr & OCR_EN_DIAG) != 0)
            {
                throw new NotSupportedException(
                    $"DMA2 PP: P_CSR 0x{ReadCsr():X8} turns parallel port DMA on in diagnostic mode; what the transfer state machine does then is not given (page 3-54)");
            }
            if ((_ocr & (OCR_ACK_OP | OCR_BUSY_OP)) == (OCR_ACK_OP | OCR_BUSY_OP))
            {
                throw new NotSupportedException(
                    "DMA2 PP: DMA with ACK_OP and BUSY_OP both set, which page 3-44 calls invalid for transfers to the device");
            }
        }

        // The state machine may start a byte: DMA on (page 3-42), and neither P_RESET nor SRST
        // holding the port (pages 3-41, 3-54).
        private bool CanStartByte()
        {
            if ((_csr & P_RESET) != 0 || (_ocr & OCR_SRST) != 0)
            {
                return false;
            }
            if ((_csr & P_EN_DMA) == 0 || (_csr & P_ERR_PEND) != 0)
            {
                return false;
            }
            if ((_csr & P_A_LOADED) == 0 && !((_csr & P_EN_NEXT) != 0 && (_csr & P_NA_LOADED) != 0))
            {
                return false;
            }
            // "For all protocol selections, if p_bsy_ is active, further data transfers will not
            // occur until p_bsy_ is negated" (page 3-44): p_bsy_ low is busy.
            return BusyPinLevel();
        }

        // The next byte: from memory at P_ADDR onto the data lines, then DSS clocks of setup.
        private void StartByte()
        {
            CheckDma();
            if ((_csr & P_A_LOADED) == 0)
            {
                // Chained, the byte counter expired earlier with no NEXT pair; it has been written
                // now, and is copied in before DMA begins (page 3-39).
                LoadNext();
            }
            if (DvmaRead == null)
            {
                throw new InvalidOperationException("DMA2 PP: no SBus read path (DvmaRead) is connected");
            }
            if (!DvmaRead(_address, out byte value))
            {
                // An SBus error acknowledge: P_ERR_PEND, which stops DMA (page 3-42).
                _csr |= P_ERR_PEND;
                return;
            }
            _data = value;
            _state = TransferState.Setup;
            _timer = _hcr & 0x7F;
            if (_timer == 0)
            {
                TimerDone();
            }
        }

        private void TimerDone()
        {
            switch (_state)
            {
                case TransferState.Setup:
                    _state = TransferState.Strobe;
                    int width = (_hcr >> 8) & 0x7F;
                    _timer = width < MinimumStrobeClocks ? MinimumStrobeClocks : width;
                    _machineStrobe = true;
                    RefreshSources();
                    ShowOutputs();
                    break;
                case TransferState.Strobe:
                    // The strobe ends: the byte has gone. The handshake state is set before the
                    // device sees the trailing edge, so an answer it gives at once is caught.
                    ByteSent();
                    if ((_ocr & OCR_ACK_OP) != 0)
                    {
                        _state = TransferState.WaitAck;
                    }
                    else if ((_ocr & OCR_BUSY_OP) != 0)
                    {
                        _state = BusyPinLevel() ? TransferState.WaitBusy : TransferState.WaitBusyEnd;
                    }
                    else
                    {
                        _state = TransferState.Gap;
                        _timer = NextByteClocks;
                    }
                    _machineStrobe = false;
                    RefreshSources();
                    ShowOutputs();
                    break;
                case TransferState.Gap:
                    _state = TransferState.Idle;
                    break;
            }
        }

        // A handshake pin changed while the state machine waits for it.
        private void OnHandshakePins(bool ackBefore, bool busyBefore)
        {
            bool ack = AckPinLevel();
            bool busy = BusyPinLevel();
            if (_state == TransferState.WaitAck && ack && !ackBefore)
            {
                _state = TransferState.WaitAckEnd;
            }
            if (_state == TransferState.WaitAckEnd && !ack)
            {
                // The trailing edge of p_ack; three SBus clocks to the next byte (page 3-46).
                _state = TransferState.Gap;
                _timer = NextByteClocks;
            }
            if (_state == TransferState.WaitBusy && !busy && busyBefore)
            {
                _state = TransferState.WaitBusyEnd;
            }
            if (_state == TransferState.WaitBusyEnd && busy)
            {
                // The trailing edge of p_bsy_; three SBus clocks to the next byte (page 3-46).
                _state = TransferState.Gap;
                _timer = NextByteClocks;
            }
        }

        // One byte went out: P_ADDR moves on, and with P_EN_CNT the byte counter counts down;
        // its expiry sets P_TC and chains or stops (pages 3-37 to 3-39).
        private void ByteSent()
        {
            _address++;
            if ((_csr & P_EN_CNT) == 0)
            {
                return;
            }
            uint before = _byteCount & ByteCountMask;
            _byteCount = (before - 1) & ByteCountMask;
            if (before != 1)
            {
                return;
            }
            _csr |= P_TC;
            if ((_csr & P_EN_NEXT) != 0 && (_csr & P_NA_LOADED) != 0)
            {
                LoadNext();
                return;
            }
            // Unchained, or chained with no NEXT pair: DMA halts until an address is written.
            _csr &= ~P_A_LOADED;
        }

        // P_NEXT_ADDR and P_NEXT_BCNT into P_ADDR and P_BCNT (page 3-39).
        private void LoadNext()
        {
            _address = _nextAddress;
            _byteCount = _nextByteCount & ByteCountMask;
            _csr = (_csr & ~P_NA_LOADED) | P_A_LOADED;
        }

        // P_RESET, SRST or a reset puts the state machine back to idle (pages 3-41, 3-54).
        private void StopTransfer()
        {
            _state = TransferState.Idle;
            _timer = 0;
            _machineStrobe = false;
        }

        // Tell the device of a change of the data lines or the strobe it sees.
        private void ShowOutputs()
        {
            if ((_tcr & TCR_DIR) != 0)
            {
                return;
            }
            bool strobe = StrobeOutput;
            if (strobe == _shownStrobe && _data == _shownData)
            {
                return;
            }
            _shownStrobe = strobe;
            _shownData = _data;
            OnOutputsChanged?.Invoke(_data, strobe);
        }

        private void Wake()
        {
            if (!_running)
            {
                _wake?.Invoke();
            }
        }

        // Find the interrupt sources (page 3-58), and set a pending bit on each edge its
        // polarity selects.
        private void RefreshSources()
        {
            bool diag = (_ocr & OCR_EN_DIAG) != 0;
            bool inputsKnown = diag || _inputPinsKnown;
            bool err = diag ? (_or & 0x01) != 0 : _errPin;
            bool select = diag ? (_or & 0x02) != 0 : _selectPin;
            bool paperEmpty = diag ? (_or & 0x04) != 0 : _paperEmptyPin;
            // In diagnostic mode the DS, ACK and BUSY latches drive the interrupt logic (page
            // 3-54). Outside it they come from the pins as P_TCR reads them.
            bool busy = diag ? (_tcr & TCR_BUSY) != 0 : BusyPinLevel();
            bool ack = diag ? (_tcr & TCR_ACK) != 0 : AckPinLevel();
            bool strobe = diag ? (_tcr & TCR_DS) != 0 : StrobePinLevel();

            if (_sourcesKnown)
            {
                if (inputsKnown && _inputSourcesSeen)
                {
                    Edge(_errSource, err, IcrErrEnable, IcrErrRising, IcrErrPending, "ERR");
                    Edge(_selectSource, select, IcrSelectEnable, IcrSelectRising, IcrSelectPending, "SLCT");
                    Edge(_paperEmptySource, paperEmpty, IcrPaperEmptyEnable, IcrPaperEmptyRising, IcrPaperEmptyPending, "PE");
                }
                Edge(_busySource, busy, IcrBusyEnable, IcrBusyRising, IcrBusyPending, "BUSY");
                // ACK and DS interrupt on the rising edge only (page 3-58).
                Edge(_ackSource, ack, IcrAckEnable, 0xFFFF, IcrAckPending, "ACK");
                Edge(_strobeSource, strobe, IcrStrobeEnable, 0xFFFF, IcrStrobePending, "DS");
            }
            _sourcesKnown = true;
            if (inputsKnown)
            {
                _inputSourcesSeen = true;
                _errSource = err;
                _selectSource = select;
                _paperEmptySource = paperEmpty;
            }
            _busySource = busy;
            _ackSource = ack;
            _strobeSource = strobe;
        }

        private void Edge(bool before, bool after, ushort enable, ushort risingBit, ushort pending, string name)
        {
            if (before == after)
            {
                return;
            }
            bool risingSelected = risingBit == 0xFFFF || (_icr & risingBit) != 0;
            if (after != risingSelected)
            {
                return;
            }
            // The pending bit is set on the edge whatever its enable; the enable gates it into
            // P_INT_PEND, "the logical OR of the following enabled PP interrupt sources" (page
            // 3-40). This is a reading of the manual, which does not say it outright (BUGS.md,
            // Sun-4m parallel port row).
            _icr |= pending;
        }

        private void RefreshInterrupt()
        {
            bool asserted = (_csr & P_INT_EN) != 0 && (InterruptPending() || (_csr & P_ERR_PEND) != 0);
            if (asserted != _interruptOut)
            {
                _interruptOut = asserted;
                OnInterruptChanged?.Invoke(asserted);
            }
        }

        private static NotSupportedException TestCsrNotModelled() =>
            new NotSupportedException("DMA2 PP: P_TST_CSR (page 3-39) is not modelled");

        private static NotSupportedException UndescribedByte(uint offset) =>
            new NotSupportedException($"DMA2 PP: read of byte +0x{offset:X2}, which no parallel port register uses (Table 2-7)");

        private static NotSupportedException UndescribedByte(uint offset, byte value) =>
            new NotSupportedException($"DMA2 PP: write of 0x{value:X2} to byte +0x{offset:X2}, which no parallel port register uses (Table 2-7)");

        // The states of the transfer state machine for transfers to the device (pages 3-44 to
        // 3-46).
        private enum TransferState
        {
            Idle,
            Setup,
            Strobe,
            WaitAck,
            WaitAckEnd,
            WaitBusy,
            WaitBusyEnd,
            Gap,
        }
    }

    /// <summary>
    /// The parallel port registers, by offset from P_CSR (Table 2-7).
    /// </summary>
    public enum Dma2ParallelRegister
    {
        /// <summary>
        /// P_CSR.
        /// </summary>
        [System.ComponentModel.Description("P_CSR - parallel port DMA control/status")]
        [ChipRegisterBits(typeof(Dma2ParallelCsrBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        ControlStatus = 0x00,

        /// <summary>
        /// P_ADDR.
        /// </summary>
        [System.ComponentModel.Description("P_ADDR - DMA address (P_NEXT_ADDR on a write with P_EN_NEXT)")]
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        Address = 0x04,

        /// <summary>
        /// P_BCNT.
        /// </summary>
        [System.ComponentModel.Description("P_BCNT - 24-bit DMA byte count (P_NEXT_BCNT on a write with P_EN_NEXT)")]
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        ByteCount = 0x08,

        /// <summary>
        /// P_TST_CSR.
        /// </summary>
        [System.ComponentModel.Description("P_TST_CSR - P-FIFO test control/status (not modelled)")]
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        TestControlStatus = 0x0C,

        /// <summary>
        /// P_HCR.
        /// </summary>
        [System.ComponentModel.Description("P_HCR - 16-bit hardware configuration: DSS, DSW, TEST")]
        HardwareConfiguration = 0x10,

        /// <summary>
        /// P_OCR.
        /// </summary>
        [System.ComponentModel.Description("P_OCR - 16-bit operation configuration")]
        OperationConfiguration = 0x12,

        /// <summary>
        /// P_DR, P_TCR, P_OR and P_IR, one byte each.
        /// </summary>
        [System.ComponentModel.Description("P_DR, P_TCR, P_OR, P_IR - data, transfer control, output, input (8 bits each)")]
        Interface = 0x14,

        /// <summary>
        /// P_ICR.
        /// </summary>
        [System.ComponentModel.Description("P_ICR - 16-bit interrupt control, at +0x18")]
        InterruptControl = 0x18,
    }

    /// <summary>
    /// P_CSR bits (pages 3-40, 3-41).
    /// </summary>
    [Flags]
    public enum Dma2ParallelCsrBits : uint
    {
        /// <summary>
        /// Bit 0.
        /// </summary>
        [System.ComponentModel.Description("The port asks for an interrupt (read only)")]
        IntPend = 1u << 0,

        /// <summary>
        /// Bit 1.
        /// </summary>
        [System.ComponentModel.Description("A transfer met a memory error (read only)")]
        ErrPend = 1u << 1,

        /// <summary>
        /// Bit 4.
        /// </summary>
        [System.ComponentModel.Description("The two causes above give an interrupt")]
        IntEn = 1u << 4,

        /// <summary>
        /// Bit 6.
        /// </summary>
        [System.ComponentModel.Description("A register was reached with the wrong size")]
        SlaveErr = 1u << 6,

        /// <summary>
        /// Bit 7.
        /// </summary>
        [System.ComponentModel.Description("The port is held in reset")]
        Reset = 1u << 7,

        /// <summary>
        /// Bit 8.
        /// </summary>
        [System.ComponentModel.Description("Direction: 1 = into memory (read only)")]
        Write = 1u << 8,

        /// <summary>
        /// Bit 9.
        /// </summary>
        [System.ComponentModel.Description("The port may transfer to and from memory")]
        EnDma = 1u << 9,

        /// <summary>
        /// Bit 13.
        /// </summary>
        [System.ComponentModel.Description("The byte counter counts")]
        EnCnt = 1u << 13,

        /// <summary>
        /// Bit 14.
        /// </summary>
        [System.ComponentModel.Description("The byte counter reached zero")]
        TerminalCount = 1u << 14,

        /// <summary>
        /// Bit 20.
        /// </summary>
        [System.ComponentModel.Description("Loading the address leaves the buffer alone")]
        Diag = 1u << 20,

        /// <summary>
        /// Bit 23.
        /// </summary>
        [System.ComponentModel.Description("The end of the count gives no interrupt")]
        TciDis = 1u << 23,

        /// <summary>
        /// Bit 24.
        /// </summary>
        [System.ComponentModel.Description("A second address and count may wait their turn")]
        EnNext = 1u << 24,

        /// <summary>
        /// Bit 25.
        /// </summary>
        [System.ComponentModel.Description("The port can answer transfer requests (read only)")]
        DmaOn = 1u << 25,

        /// <summary>
        /// Bit 26.
        /// </summary>
        [System.ComponentModel.Description("Address and count are valid (read only)")]
        ALoaded = 1u << 26,

        /// <summary>
        /// Bit 27.
        /// </summary>
        [System.ComponentModel.Description("The second address and count are waiting (read only)")]
        NaLoaded = 1u << 27,

        /// <summary>
        /// The buffer is being written to memory (read only).
        /// </summary>
        [System.ComponentModel.Description("The buffer is being written to memory (read only)")]
        Draining = 0x0000000Cu,

        /// <summary>
        /// Writing 1 empties the buffer; reads 0.
        /// </summary>
        [System.ComponentModel.Description("Writing 1 empties the buffer; reads 0")]
        Invalidate = 1u << 5,

        /// <summary>
        /// Burst length on the SBus.
        /// </summary>
        [System.ComponentModel.Description("Burst length on the SBus")]
        BurstSize = 0x000C0000u,

        /// <summary>
        /// Number of this chip (read only).
        /// </summary>
        [System.ComponentModel.Description("Number of this chip (read only)")]
        DevId = 0xF0000000u,
    }
}
