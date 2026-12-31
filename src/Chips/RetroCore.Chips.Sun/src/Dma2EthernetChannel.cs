//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Amd;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The Ethernet (ENET) channel of the NCR89C100 DMA2: the E_CSR register set, the
    /// two-line E-cache between the LANCE and the SBus, and the gate on the LANCE interrupt.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// NCR89C100 DMA2 chapter of the SBus I/O Chipset Data Manual (Rev. 1.0), part three of the
    /// SPARCclassic Engine OEM Technical Manual (801-3137-10): "Ethernet Interface", pages
    /// 3-13 to 3-16, and the register pages 3-17 to 3-22. Page numbers below are from there.
    /// <para><b>Registers (Table 3-1, DMA2 base + 0x10)</b></para>
    /// Offsets from this window's base:
    ///  - +0x0 E_CSR, 32 bits.
    ///  - +0x4 E_TST_CSR, 32 bits, test only.
    ///  - +0x8 E_VLD, 32 bits, test only.
    ///  - +0xC E_BASE_ADDR, 8 bits.
    /// <para><b>Address</b></para>
    /// The LANCE puts out 24 address bits; bits 31:24 of the SBus virtual address come from
    /// E_BASE_ADDR, 0xFF after a reset (page 3-13). The machine translates that address
    /// through its IOMMU in <see cref="DvmaRead"/> and <see cref="DvmaWrite"/>.
    /// <para><b>E-cache (pages 3-13 to 3-16)</b></para>
    /// Two lines of 4 or 8 words (E_BURST_SIZE). Each byte has one bit, and each line has a
    /// DIRTY bit that says what the byte bits mean: valid read data, or dirty write data.
    /// The LANCE's writes stay in the cache, so memory does not see them, until one of the
    /// nine drain conditions on page 3-14 happens. Its reads fill the least recently used
    /// line from memory, and a byte handed to the LANCE is no longer valid. Both rule sets
    /// depend on where each LANCE bus hold (e_hold_) starts and ends, so the LANCE side
    /// calls <see cref="BeginEnetHold"/> and <see cref="EndEnetHold"/> around each one.
    /// <para><b>The CPU's accesses to the LANCE (page 3-14, 3-15)</b></para>
    /// They go through DMA2, which drains on a CSR read, and drains and invalidates on a CSR
    /// write, unless E_CSR turns that off. <see cref="WrapEnetRegisters"/> puts that rule in
    /// front of the LANCE register window.
    /// <para><b>Access widths (page 3-11)</b></para>
    /// E_CSR, E_TST_CSR and E_VLD take only a word access: "A byte or half-word access to an
    /// on-chip register" gets an SBus error acknowledge. The register enum declares that
    /// (<see cref="ChipRegisterAccessWidthAttribute"/>), the bus refuses such an access before a
    /// byte of it arrives, and <see cref="OnWrongWidthAccess"/> sets E_SLAVE_ERR ("Set on slave
    /// access size error to an ENET-related register"). The LX PROM's E_CSR test makes a byte
    /// store to E_CSR and expects exactly that.
    /// The LANCE registers seen through DMA2 take only a half-word access: "a byte or word access
    /// to a ENET register" gets an error acknowledge too (page 3-11), and E_SLAVE_ERR is set the
    /// same way (<see cref="Dma2EnetWindowRegister"/>). The LX PROM's "LANCE Address Port Tests"
    /// make a byte store to RAP and to RDP and expect that.
    /// <para><b>A write miss</b></para>
    /// Drain condition 8 says a write miss drains only when both lines hold dirty data, so a
    /// line without dirty data is taken for the new write, even if it holds read data. That
    /// read data is dropped; it was only a copy of memory.
    /// <para><b>Not modelled</b></para>
    /// Not modelled:
    ///  - time. A drain or a line fill finishes in the call that starts it, so E_DRAINING,
    ///    DRAIN1, DRAIN0 and REQOUT always read 0. The manual gives no SBus timing.
    ///  - the sizes of the SBus writes a drain makes (bursts, words, half-words, bytes, page
    ///    3-20). Memory gets the same bytes, written one at a time in rising address order.
    ///    A failing write stops the drain at that byte; on the real bus a whole burst fails.
    ///  - a width rule for E_BASE_ADDR: Table 3-1 lists it as an 8-bit register, while page 3-11
    ///    refuses "a byte or half-word access to an on-chip register", and the LX PROM writes it
    ///    with a word store. Which widths the chip takes there is not settled, so it has no rule.
    ///  - the time the LANCE waits when DMA2 withholds e_rdy after a memory error ("the DMA2
    ///    forces the ENET to time out", page 3-15): <see cref="ReadyWithheld"/> is called at once.
    ///  - E_BURST_SIZE 10 and 11 (reserved): a transfer with either throws.
    ///  - bytes +0xD to +0xF of the E_BASE_ADDR word, which the manual does not describe: a
    ///    word store writes 0 to them and that is taken; a non-zero write or a read throws.
    /// </remarks>
    [Chip(0,
        Name = "DMA2 Ethernet channel",
        Description = "NCR89C100 DMA2 ENET channel: E_CSR, E_TST_CSR, E_VLD, E_BASE_ADDR and the two-line E-cache",
        Manufacturer = "NCR",
        PartNumber = "NCR89C100",
        Year = 1993)]
    [ChipRegisterMap(typeof(Dma2EthernetRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class Dma2EthernetChannel : ChipBase, IMemoryDevice, IWrongWidthAccessDevice
    {
        private readonly uint[] _tag = new uint[2];
        private readonly bool[] _dirtyMode = new bool[2];
        private readonly uint[] _byteBits = new uint[2];
        private readonly byte[] _data = new byte[2 * MaxLineBytes];

        private uint _start;
        private uint _end;
        private ushort _memoryType;

        private uint _csr;
        private bool _resetActive;
        private bool _enetInterrupt;
        private bool _interruptOut;
        private byte _baseAddress;
        private uint _enetAddress;
        private int _mru;

        private bool _inHold;
        private int _holdReads;
        private int _holdWrites;
        private bool _lastAccessValid;
        private bool _lastAccessWasRead;
        private uint _lastAccessAddress;

        // ── E_CSR bits (pages 3-17, 3-18) ─────────────────────────────────

        /// <summary>
        /// E_CSR bit 0: the LANCE's interrupt line is active.
        /// </summary>
        public const uint E_INT_PEND = 1u << 0;

        /// <summary>
        /// E_CSR bit 1: a memory error on an ENET transfer.
        /// </summary>
        public const uint E_ERR_PEND = 1u << 1;

        /// <summary>
        /// E_CSR bits 3:2: the E-cache is draining.
        /// </summary>
        public const uint E_DRAINING = 3u << 2;

        /// <summary>
        /// E_CSR bit 4: lets the interrupt out of the chip.
        /// </summary>
        public const uint E_INT_EN = 1u << 4;

        /// <summary>
        /// E_CSR bit 5: invalidate the E-cache; reads as 0.
        /// </summary>
        public const uint E_INVALIDATE = 1u << 5;

        /// <summary>
        /// E_CSR bit 6: slave access size error.
        /// </summary>
        public const uint E_SLAVE_ERR = 1u << 6;

        /// <summary>
        /// E_CSR bit 7: reset the ENET interface and hold the LANCE in reset.
        /// </summary>
        public const uint E_RESET = 1u << 7;

        /// <summary>
        /// E_CSR bit 10: drain the E-cache; clears itself when done.
        /// </summary>
        public const uint E_DRAIN = 1u << 10;

        /// <summary>
        /// E_CSR bit 11: no drain on a descriptor write.
        /// </summary>
        public const uint E_DSBL_WR_DRN = 1u << 11;

        /// <summary>
        /// E_CSR bit 12: no drain on a CPU read of a LANCE register.
        /// </summary>
        public const uint E_DSBL_RD_DRN = 1u << 12;

        /// <summary>
        /// E_CSR bit 15: the ILACC cycle change.
        /// </summary>
        public const uint E_ILACC = 1u << 15;

        /// <summary>
        /// E_CSR bit 16: no buffer for CPU writes to the LANCE.
        /// </summary>
        public const uint E_DSBL_BUF_WR = 1u << 16;

        /// <summary>
        /// E_CSR bit 17: no drain and no invalidate on a CPU write to a LANCE register.
        /// </summary>
        public const uint E_DSBL_WR_INVAL = 1u << 17;

        /// <summary>
        /// E_CSR bits 19:18: burst and line size.
        /// </summary>
        public const uint E_BURST_SIZE = 3u << 18;

        /// <summary>
        /// E_CSR bit 21: Ethernet loopback (TP_AUI tristated).
        /// </summary>
        public const uint E_LOOP_TEST = 1u << 21;

        /// <summary>
        /// E_CSR bit 22: twisted pair (1) or AUI (0).
        /// </summary>
        public const uint E_TP_AUI = 1u << 22;

        /// <summary>
        /// E_CSR bits 31:28: the device id, hard-wired to 1010.
        /// </summary>
        public const uint E_DEV_ID = 0xAu << 28;

        // The bits a write stores: E_INT_EN, E_DSBL_WR_DRN, E_DSBL_RD_DRN, E_ILACC,
        // E_DSBL_BUF_WR, E_DSBL_WR_INVAL, E_BURST_SIZE, the unused R/W bit 20, E_LOOP_TEST,
        // E_TP_AUI (page 3-18). E_RESET is kept apart because setting it has actions.
        private const uint CsrStoredBits = E_INT_EN | E_DSBL_WR_DRN | E_DSBL_RD_DRN | E_ILACC
            | E_DSBL_BUF_WR | E_DSBL_WR_INVAL | E_BURST_SIZE | (1u << 20) | E_LOOP_TEST | E_TP_AUI;

        // ── E_TST_CSR bits (page 3-21) ────────────────────────────────────

        /// <summary>
        /// E_TST_CSR bit 31 (write): load the LRU line's tag from bits 23:0.
        /// </summary>
        public const uint TST_LD_TAG = 1u << 31;

        /// <summary>
        /// E_TST_CSR bit 30: REQOUT on a read, RD_LINE (fill the LRU line from E_ADDR) on a write.
        /// </summary>
        public const uint TST_RD_LINE = 1u << 30;

        /// <summary>
        /// E_TST_CSR bit 29 (read): E_ADDR hits a valid byte.
        /// </summary>
        public const uint TST_HIT = 1u << 29;

        /// <summary>
        /// E_TST_CSR bit 28: which line is LRU.
        /// </summary>
        public const uint TST_LRU = 1u << 28;

        /// <summary>
        /// E_TST_CSR bit 27: line 1 draining (read), drain line 1 (write).
        /// </summary>
        public const uint TST_DRAIN1 = 1u << 27;

        /// <summary>
        /// E_TST_CSR bit 26: line 0 draining (read), drain line 0 (write).
        /// </summary>
        public const uint TST_DRAIN0 = 1u << 26;

        /// <summary>
        /// E_TST_CSR bit 25: the DIRTY bit of line 1.
        /// </summary>
        public const uint TST_DIRTY1 = 1u << 25;

        /// <summary>
        /// E_TST_CSR bit 24: the DIRTY bit of line 0.
        /// </summary>
        public const uint TST_DIRTY0 = 1u << 24;

        private const uint EnetAddressMask = 0x00FF_FFFF;
        private const int MaxLineBytes = 32;
        private const uint PageMask = 0xFFFF_F000;

        /// <summary>
        /// A byte read on the SBus at a virtual address, translated by the machine.
        /// </summary>
        /// <param name="dvma">
        /// The 32-bit SBus virtual address.
        /// </param>
        /// <param name="value">
        /// The byte read.
        /// </param>
        /// <returns>
        /// False on a memory time-out or protection error.
        /// </returns>
        public delegate bool DvmaByteReader(uint dvma, out byte value);

        /// <summary>
        /// A byte write on the SBus at a virtual address, translated by the machine.
        /// </summary>
        /// <param name="dvma">
        /// The 32-bit SBus virtual address.
        /// </param>
        /// <param name="value">
        /// The byte to write.
        /// </param>
        /// <returns>
        /// False on a memory time-out or protection error.
        /// </returns>
        public delegate bool DvmaByteWriter(uint dvma, byte value);

        /// <summary>
        /// The level of an output pin changed.
        /// </summary>
        /// <param name="asserted">
        /// True when the pin is active.
        /// </param>
        public delegate void PinChangedHandler(bool asserted);

        /// <summary>
        /// Raised when sb_e_irq changes: E_INT_EN and (E_INT_PEND or E_ERR_PEND).
        /// </summary>
        public event PinChangedHandler? OnInterruptChanged;

        /// <summary>
        /// Raised when the e_reset output to the LANCE changes.
        /// </summary>
        public event PinChangedHandler? OnEnetResetChanged;

        /// <summary>
        /// Build the channel's register window.
        /// </summary>
        /// <param name="baseAddress">
        /// The address of E_CSR (DMA2 base + 0x10).
        /// </param>
        public Dma2EthernetChannel(uint baseAddress)
        {
            Name = "DMA2 Ethernet channel";
            _start = baseAddress;
            _end = baseAddress + 0xF;
            Reset();
        }

        /// <summary>
        /// DMA2 does not answer the LANCE's word because of a memory error.
        /// </summary>
        public delegate void ReadyWithheldHandler();

        /// <summary>
        /// Called from inside <see cref="EnetRead16"/> or <see cref="EnetWrite16"/> when e_rdy is withheld, so that the LANCE times out (page 3-15, "Memory Errors").
        /// </summary>
        /// <remarks>
        /// Without it those calls throw.
        /// </remarks>
        public ReadyWithheldHandler? ReadyWithheld { get; set; }

        /// <summary>
        /// The SBus read the E-cache uses to fill a line.
        /// </summary>
        public DvmaByteReader? DvmaRead { get; set; }

        /// <summary>
        /// The SBus write the E-cache uses to drain dirty bytes.
        /// </summary>
        public DvmaByteWriter? DvmaWrite { get; set; }

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _end;

        /// <inheritdoc/>
        public uint Size => _end - _start + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// E_CSR as a read returns it.
        /// </summary>
        public uint ControlStatus => ReadCsr();

        /// <summary>
        /// E_BASE_ADDR: bits 31:24 of every ENET DVMA address.
        /// </summary>
        public byte BaseAddress => _baseAddress;

        /// <summary>
        /// The sb_e_irq output.
        /// </summary>
        public bool InterruptAsserted => _interruptOut;

        /// <summary>
        /// The e_reset output: true while E_RESET holds the LANCE in reset.
        /// </summary>
        public bool EnetResetAsserted => _resetActive;

        /// <summary>
        /// An SBus reset: E_CSR to 0 (E_RESET too), E_BASE_ADDR to 0xFF, the E-cache invalid.
        /// </summary>
        public override void Reset()
        {
            _csr = 0;
            _resetActive = false;
            _baseAddress = 0xFF;
            _enetAddress = 0;
            _mru = 0;
            for (int i = 0; i < 2; i++)
            {
                _tag[i] = 0;
                _dirtyMode[i] = false;
                _byteBits[i] = 0;
            }
            _inHold = false;
            _holdReads = 0;
            _holdWrites = 0;
            _lastAccessValid = false;
            RefreshInterrupt();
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
        /// A CPU byte read of a register.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The register byte (big-endian lanes).
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// A byte of the E_BASE_ADDR word other than +0xC.
        /// </exception>
        public byte ReadByte(uint address) => PeekByte(address);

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
            int shift = (3 - (int)(offset & 3)) * 8;
            switch ((Dma2EthernetRegister)(offset & ~3u))
            {
                case Dma2EthernetRegister.ControlStatus:
                    return (byte)(ReadCsr() >> shift);
                case Dma2EthernetRegister.TestControlStatus:
                    return (byte)(ReadTestCsr() >> shift);
                case Dma2EthernetRegister.CacheValid:
                    return (byte)(_byteBits[Lru] >> shift);
                default:
                    if (offset != (uint)Dma2EthernetRegister.BaseAddress)
                    {
                        throw BaseAddressLane(offset);
                    }
                    return _baseAddress;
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
        /// A non-zero byte to the E_BASE_ADDR word other than at +0xC, or an E_TST_CSR write whose order
        /// of actions the manual does not give.
        /// </exception>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _start;
            int shift = (3 - (int)(offset & 3)) * 8;
            uint laneMask = 0xFFu << shift;
            uint bits = (uint)value << shift;
            switch ((Dma2EthernetRegister)(offset & ~3u))
            {
                case Dma2EthernetRegister.ControlStatus:
                    WriteCsrLane(laneMask, bits);
                    break;
                case Dma2EthernetRegister.TestControlStatus:
                    WriteTestCsrLane(laneMask, bits);
                    break;
                case Dma2EthernetRegister.CacheValid:
                    _byteBits[Lru] = (_byteBits[Lru] & ~laneMask) | bits;
                    break;
                default:
                    if (offset != (uint)Dma2EthernetRegister.BaseAddress)
                    {
                        // The LX PROM sets E_BASE_ADDR with a word store of 0xFF000000
                        // (measured: 0xFF to +0xC), so its zero bytes at +0xD to +0xF are
                        // the rest of a store of the 8-bit register.
                        if (value != 0)
                        {
                            throw BaseAddressLane(offset, value);
                        }
                        break;
                    }
                    _baseAddress = value;
                    break;
            }
        }

        /// <summary>
        /// The LANCE's interrupt line (e_irq_), seen in E_INT_PEND.
        /// </summary>
        /// <param name="asserted">
        /// True while the LANCE requests an interrupt.
        /// </param>
        public void SetEnetInterrupt(bool asserted)
        {
            _enetInterrupt = asserted;
            RefreshInterrupt();
        }

        /// <summary>
        /// The LANCE takes the bus (e_hold_ asserted).
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// A hold is already open, or e_reset holds the LANCE in reset.
        /// </exception>
        public void BeginEnetHold()
        {
            if (_inHold)
            {
                throw new InvalidOperationException("DMA2 ENET: e_hold_ asserted twice without being released");
            }
            if (_resetActive)
            {
                throw new InvalidOperationException("DMA2 ENET: the LANCE took the bus while E_RESET holds it in reset");
            }
            _inHold = true;
            _holdReads = 0;
            _holdWrites = 0;
        }

        /// <summary>
        /// The LANCE lets the bus go (e_hold_ released). A hold that wrote one half-word and
        /// nothing else is a descriptor write, which drains (condition 2, page 3-14).
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// No hold is open.
        /// </exception>
        public void EndEnetHold()
        {
            RequireHold();
            _inHold = false;
            if (_holdWrites == 1 && _holdReads == 0 && (_csr & E_DSBL_WR_DRN) == 0)
            {
                DrainAll();
            }
        }

        /// <summary>
        /// A LANCE half-word read from memory, through the E-cache (page 3-15).
        /// </summary>
        /// <param name="enetAddress">
        /// The LANCE's 24-bit address; even.
        /// </param>
        /// <returns>
        /// The half-word; the byte at the lower address is the high byte (SBus big-endian).
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// No hold is open; or E_ERR_PEND is set or the line fill failed, so DMA2 withholds e_rdy,
        /// and <see cref="ReadyWithheld"/> is not connected.
        /// </exception>
        public ushort EnetRead16(uint enetAddress)
        {
            RequireHold();
            if ((_csr & E_ERR_PEND) != 0)
            {
                WithholdReady("read", enetAddress);
                return 0;
            }
            enetAddress &= EnetAddressMask;
            int lineBytes = LineBytes();
            uint lineMask = (uint)lineBytes - 1;

            // Condition 9: a read after a write drains first.
            if (HasDirtyBytes(0) || HasDirtyBytes(1))
            {
                DrainAll();
            }
            // Polling: the same address again with no DMA access between.
            if (_lastAccessValid && _lastAccessWasRead && _lastAccessAddress == enetAddress)
            {
                _byteBits[0] = 0;
                _byteBits[1] = 0;
            }

            uint lineAddress = enetAddress & ~lineMask;
            int offset = (int)(enetAddress & lineMask);
            int line = FindValid(lineAddress, offset);
            if (line < 0)
            {
                line = Lru;
                if (!FillLine(line, lineAddress, offset, lineBytes))
                {
                    WithholdReady("read", enetAddress);
                    return 0;
                }
            }
            ushort value = (ushort)((_data[line * MaxLineBytes + offset] << 8) | _data[line * MaxLineBytes + offset + 1]);
            _byteBits[line] &= ~(3u << offset);

            // Read-ahead: a byte at line offset 6, and the next line on the same 4K page.
            uint nextLine = lineAddress + (uint)lineBytes;
            if (offset == 6 && (Dvma(nextLine) & PageMask) == (Dvma(lineAddress) & PageMask))
            {
                FillLine(1 - line, nextLine, 0, lineBytes);
            }

            Touch(line, offset + 2 == lineBytes);
            _enetAddress = enetAddress;
            _holdReads++;
            _lastAccessValid = true;
            _lastAccessWasRead = true;
            _lastAccessAddress = enetAddress;
            return value;
        }

        /// <summary>
        /// A LANCE half-word write to memory, into the E-cache (page 3-14).
        /// </summary>
        /// <param name="enetAddress">
        /// The LANCE's 24-bit address; even.
        /// </param>
        /// <param name="value">
        /// The half-word; the high byte goes to the lower address.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// No hold is open; or E_ERR_PEND is set, so DMA2 withholds e_rdy, and
        /// <see cref="ReadyWithheld"/> is not connected.
        /// </exception>
        public void EnetWrite16(uint enetAddress, ushort value)
        {
            RequireHold();
            if ((_csr & E_ERR_PEND) != 0)
            {
                WithholdReady("write", enetAddress);
                return;
            }
            enetAddress &= EnetAddressMask;
            int lineBytes = LineBytes();
            uint lineMask = (uint)lineBytes - 1;
            uint lineAddress = enetAddress & ~lineMask;
            int offset = (int)(enetAddress & lineMask);

            int line = -1;
            for (int i = 0; i < 2; i++)
            {
                if (_dirtyMode[i] && _tag[i] == lineAddress)
                {
                    line = i;
                    break;
                }
            }
            if (line < 0)
            {
                int lru = Lru;
                if (!HasDirtyBytes(lru))
                {
                    line = lru;
                }
                else if (!HasDirtyBytes(1 - lru))
                {
                    line = 1 - lru;
                }
                else
                {
                    // Condition 8: both lines dirty on a write miss.
                    DrainAll();
                    line = lru;
                }
                _tag[line] = lineAddress;
                _dirtyMode[line] = true;
                _byteBits[line] = 0;
            }

            _data[line * MaxLineBytes + offset] = (byte)(value >> 8);
            _data[line * MaxLineBytes + offset + 1] = (byte)value;
            _byteBits[line] |= 3u << offset;
            bool lastByte = offset + 2 == lineBytes;
            Touch(line, lastByte);
            if (lastByte)
            {
                // Condition 1: the LANCE wrote the last byte of the line.
                DrainLine(line);
            }
            _enetAddress = enetAddress;
            _holdWrites++;
            _lastAccessValid = true;
            _lastAccessWasRead = false;
            _lastAccessAddress = enetAddress;
        }

        /// <summary>
        /// The bus refused a CPU access for its width: set E_SLAVE_ERR (page 3-18).
        /// </summary>
        /// <remarks>
        /// The bit is set for a read and for a write: the manual says "slave access size error",
        /// not which direction. A write of 1 to it clears it. The access itself moved no data;
        /// what the CPU sees (the SBus error acknowledge) is the machine's part.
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
            _csr |= E_SLAVE_ERR;
        }

        /// <summary>
        /// Put DMA2's slave-access rules in front of the LANCE register window.
        /// </summary>
        /// <param name="enetRegisters">
        /// The LANCE register window.
        /// </param>
        /// <returns>
        /// A window at the same addresses that the machine maps instead.
        /// </returns>
        public IMemoryDevice WrapEnetRegisters(IMemoryDevice enetRegisters) => new EnetSlaveWindow(this, enetRegisters);

        private int Lru => 1 - _mru;

        private uint ReadCsr()
        {
            uint value = _csr | E_DEV_ID;
            if (_resetActive)
            {
                value |= E_RESET;
            }
            if (_enetInterrupt)
            {
                value |= E_INT_PEND;
            }
            return value;
        }

        private uint ReadTestCsr()
        {
            uint value = _enetAddress;
            int lineBytes = LineBytesOrZero();
            if (lineBytes != 0)
            {
                uint lineMask = (uint)lineBytes - 1;
                if (FindValid(_enetAddress & ~lineMask, (int)(_enetAddress & lineMask)) >= 0)
                {
                    value |= TST_HIT;
                }
            }
            if (Lru == 1)
            {
                value |= TST_LRU;
            }
            if (_dirtyMode[1])
            {
                value |= TST_DIRTY1;
            }
            if (_dirtyMode[0])
            {
                value |= TST_DIRTY0;
            }
            return value;
        }

        private void WriteCsrLane(uint laneMask, uint bits)
        {
            uint stored = (_csr & ~(laneMask & CsrStoredBits)) | (bits & laneMask & CsrStoredBits);
            _csr = stored;
            if ((laneMask & 0xFF) != 0)
            {
                if ((bits & E_SLAVE_ERR) != 0)
                {
                    _csr &= ~E_SLAVE_ERR;
                }
                bool reset = (bits & E_RESET) != 0;
                if (reset && !_resetActive)
                {
                    // Page 3-19: drain unless E_ERR_PEND, invalidate, clear E_ERR_PEND, reset
                    // the interface; every other E_CSR bit goes to its default (page 3-18).
                    InvalidateAll(drainFirst: (_csr & E_ERR_PEND) == 0);
                    _csr = 0;
                    _inHold = false;
                    _lastAccessValid = false;
                    _resetActive = true;
                    OnEnetResetChanged?.Invoke(true);
                }
                else if (!reset && _resetActive)
                {
                    _resetActive = false;
                    OnEnetResetChanged?.Invoke(false);
                }
                if (!reset && (bits & E_INVALIDATE) != 0)
                {
                    // Page 3-19: drain unless E_ERR_PEND (then discard), and clear E_ERR_PEND.
                    InvalidateAll(drainFirst: (_csr & E_ERR_PEND) == 0);
                    _csr &= ~E_ERR_PEND;
                }
            }
            if ((laneMask & 0xFF00) != 0 && (bits & E_DRAIN) != 0)
            {
                // Condition 5; the bit clears itself when draining is done.
                DrainAll();
            }
            RefreshInterrupt();
        }

        private void WriteTestCsrLane(uint laneMask, uint bits)
        {
            if ((laneMask & 0xFF00_0000) != 0)
            {
                uint actions = bits & (TST_LD_TAG | TST_RD_LINE | TST_DRAIN1 | TST_DRAIN0);
                if (actions != 0)
                {
                    throw new NotSupportedException(
                        $"DMA2 ENET: E_TST_CSR write 0x{bits >> 24:X2} in bits 31:24 asks for LD_TAG, RD_LINE or a line drain; the manual (page 3-21) does not say in what order a write applies its fields");
                }
                _dirtyMode[1] = (bits & TST_DIRTY1) != 0;
                _dirtyMode[0] = (bits & TST_DIRTY0) != 0;
                // Writing LRU marks the named line as least recently used.
                _mru = (bits & TST_LRU) != 0 ? 0 : 1;
            }
            _enetAddress = (_enetAddress & ~(laneMask & EnetAddressMask)) | (bits & laneMask & EnetAddressMask);
        }

        private void RequireHold()
        {
            if (!_inHold)
            {
                throw new InvalidOperationException("DMA2 ENET: a LANCE transfer outside a bus hold (BeginEnetHold)");
            }
        }

        // "When E_ERR_PEND is set, the DMA2 forces the ENET to time out by withholding e_rdy"
        // (page 3-15).
        private void WithholdReady(string what, uint enetAddress)
        {
            ReadyWithheldHandler withheld = ReadyWithheld
                ?? throw new InvalidOperationException(
                    $"DMA2 ENET: LANCE DMA {what} at DVMA 0x{Dvma(enetAddress):X8} with E_ERR_PEND set, and no LANCE is connected to time out (ReadyWithheld)");
            withheld();
        }

        private static NotSupportedException BaseAddressLane(uint offset)
        {
            return new NotSupportedException(
                $"DMA2 ENET: access to offset 0x{offset:X} of the E_BASE_ADDR word; the manual gives an 8-bit register and this model decodes only its byte at +0xC");
        }

        private static NotSupportedException BaseAddressLane(uint offset, byte value)
        {
            return new NotSupportedException(
                $"DMA2 ENET: write of 0x{value:X2} to offset 0x{offset:X} of the E_BASE_ADDR word; the manual gives an 8-bit register and this model decodes only its byte at +0xC");
        }

        private int LineBytes()
        {
            int lineBytes = LineBytesOrZero();
            if (lineBytes == 0)
            {
                throw new NotSupportedException(
                    $"DMA2 ENET: E_BURST_SIZE {(_csr & E_BURST_SIZE) >> 18} is reserved (page 3-20)");
            }
            return lineBytes;
        }

        private int LineBytesOrZero()
        {
            switch ((_csr & E_BURST_SIZE) >> 18)
            {
                case 0:
                    return 16;
                case 1:
                    return 32;
                default:
                    return 0;
            }
        }

        private uint Dvma(uint enetAddress) => ((uint)_baseAddress << 24) | (enetAddress & EnetAddressMask);

        private bool HasDirtyBytes(int line) => _dirtyMode[line] && _byteBits[line] != 0;

        private int FindValid(uint lineAddress, int offset)
        {
            uint want = 3u << offset;
            for (int i = 0; i < 2; i++)
            {
                if (!_dirtyMode[i] && _tag[i] == lineAddress && (_byteBits[i] & want) == want)
                {
                    return i;
                }
            }
            return -1;
        }

        private void Touch(int line, bool lastByte)
        {
            // Page 3-15: after the last byte of a line the other line is MRU; otherwise the
            // line just used is.
            _mru = lastByte ? 1 - line : line;
        }

        private bool FillLine(int line, uint lineAddress, int firstOffset, int lineBytes)
        {
            if (DvmaRead == null)
            {
                throw new InvalidOperationException("DMA2 ENET: no SBus read path (DvmaRead) is connected");
            }
            _tag[line] = lineAddress;
            _dirtyMode[line] = false;
            _byteBits[line] = 0;
            // The word holding the requested data comes first (page 3-15); the order of the
            // rest is not given, so they follow in rising order, wrapping in the line.
            int firstWord = firstOffset & ~3;
            for (int i = 0; i < lineBytes; i++)
            {
                int offset = (firstWord + i) & (lineBytes - 1);
                if (!DvmaRead(Dvma(lineAddress + (uint)offset), out byte value))
                {
                    SetMemoryError();
                    return false;
                }
                _data[line * MaxLineBytes + offset] = value;
                _byteBits[line] |= 1u << offset;
            }
            return true;
        }

        private void DrainAll()
        {
            DrainLine(0);
            DrainLine(1);
        }

        private void DrainLine(int line)
        {
            if (!HasDirtyBytes(line) || (_csr & E_ERR_PEND) != 0)
            {
                return;
            }
            if (DvmaWrite == null)
            {
                throw new InvalidOperationException("DMA2 ENET: no SBus write path (DvmaWrite) is connected");
            }
            for (int offset = 0; offset < MaxLineBytes; offset++)
            {
                if ((_byteBits[line] & (1u << offset)) == 0)
                {
                    continue;
                }
                if (!DvmaWrite(Dvma(_tag[line] + (uint)offset), _data[line * MaxLineBytes + offset]))
                {
                    SetMemoryError();
                    return;
                }
                _byteBits[line] &= ~(1u << offset);
            }
        }

        private void InvalidateAll(bool drainFirst)
        {
            if (drainFirst)
            {
                DrainAll();
            }
            _byteBits[0] = 0;
            _byteBits[1] = 0;
        }

        private void SetMemoryError()
        {
            _csr |= E_ERR_PEND;
            RefreshInterrupt();
        }

        private void RefreshInterrupt()
        {
            bool asserted = (_csr & E_INT_EN) != 0 && (_enetInterrupt || (_csr & E_ERR_PEND) != 0);
            if (asserted != _interruptOut)
            {
                _interruptOut = asserted;
                OnInterruptChanged?.Invoke(asserted);
            }
        }

        private void BeforeSlaveRead()
        {
            // Condition 3.
            if ((_csr & E_DSBL_RD_DRN) == 0)
            {
                DrainAll();
            }
        }

        private void BeforeSlaveWrite()
        {
            // Condition 4 and invalidate condition 2; with E_ERR_PEND the dirty data is dropped.
            if ((_csr & E_DSBL_WR_INVAL) == 0)
            {
                InvalidateAll(drainFirst: (_csr & E_ERR_PEND) == 0);
            }
            // The last address stays known: page 3-15 calls it polling when no DMA access came
            // between, and a CPU access is none. With E_DSBL_WR_INVAL set, which SunOS does, only
            // this makes the LANCE see a descriptor filled just before "transmit now".
        }

        /// <summary>
        /// The LANCE register window as the CPU sees it through DMA2.
        /// </summary>
        [Chip(0,
            Name = "LANCE behind DMA2",
            Description = "The two register ports of the Ethernet controller, as the processor reaches them through the DMA2 chip",
            Manufacturer = "NCR",
            PartNumber = "NCR89C100")]
        [ChipRegisterMap(typeof(Dma2EnetWindowRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
        [ChipIndirectRegisterMap(typeof(CSRAddress), RegisterWidthBytes = 2)]
        private sealed class EnetSlaveWindow : IMemoryDevice, IWrongWidthAccessDevice, IIndirectRegisterFile
        {
            private readonly Dma2EthernetChannel _owner;
            private readonly IMemoryDevice _enet;

            public EnetSlaveWindow(Dma2EthernetChannel owner, IMemoryDevice enet)
            {
                _owner = owner;
                _enet = enet;
            }

            public string Name => _enet.Name;

            public string ChipType => _enet.ChipType;

            public bool IsEnabled { get => _enet.IsEnabled; set => _enet.IsEnabled = value; }

            public void Reset()
            {
                // The LANCE behind this view is reset by the machine; a reset through the bus
                // view would reset it twice.
            }

            public uint StartAddress => _enet.StartAddress;

            public uint EndAddress => _enet.EndAddress;

            public uint Size => _enet.Size;

            public ushort MemoryType { get => _enet.MemoryType; set => _enet.MemoryType = value; }

            public bool IsMappedAddress(uint address) => _enet.IsMappedAddress(address);

            public byte ReadByte(uint address)
            {
                if (_owner._resetActive)
                {
                    // Page 3-19: no error, but no data moves; what the read returns is not given.
                    throw new NotSupportedException(
                        $"DMA2 ENET: CPU read of LANCE register 0x{address:X8} while E_RESET holds it in reset; the manual does not say what the read returns");
                }
                _owner.BeforeSlaveRead();
                return _enet.ReadByte(address);
            }

            public byte PeekByte(uint address) => _enet.PeekByte(address);

            public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

            // The control registers of the LANCE behind this window.
            public ushort PeekIndirectRegister16(int channel, int registerIndex)
            {
                if (_enet is IIndirectRegisterFile controller)
                {
                    return controller.PeekIndirectRegister16(channel, registerIndex);
                }
                throw new NotSupportedException($"{_enet.Name} does not show its control registers.");
            }

            // Page 3-18: E_SLAVE_ERR is "set on slave access size error to an ENET-related
            // register", which takes in the LANCE registers.
            public void OnWrongWidthAccess(uint address, int widthBytes, bool isWrite) => _owner.OnWrongWidthAccess(address, widthBytes, isWrite);

            public void WriteByte(uint address, byte value)
            {
                if (_owner._resetActive)
                {
                    // Page 3-19: no error, and no data reaches the LANCE.
                    return;
                }
                _owner.BeforeSlaveWrite();
                _enet.WriteByte(address, value);
            }
        }
    }

    /// <summary>
    /// The LANCE registers as the CPU sees them through DMA2, as offsets from the LANCE window.
    /// </summary>
    /// <remarks>
    /// Page 3-11: "a byte or word access to a ENET register" gets an error acknowledge, so each
    /// takes a half-word access only.
    /// </remarks>
    public enum Dma2EnetWindowRegister
    {
        /// <summary>
        /// RDP, the LANCE register data port.
        /// </summary>
        [ChipRegisterAccessWidth(2, AccessWidths.Bits16)]
        [System.ComponentModel.Description("RDP: the control register that the address port has chosen")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DataPort = 0x0,

        /// <summary>
        /// RAP, the LANCE register address port.
        /// </summary>
        [ChipRegisterAccessWidth(2, AccessWidths.Bits16)]
        [System.ComponentModel.Description("RAP: number of the control register to reach, 0 to 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AddressPort = 0x2,
    }

    /// <summary>
    /// The DMA2 ENET channel registers, as offsets from E_CSR (Table 3-1).
    /// </summary>
    public enum Dma2EthernetRegister
    {
        /// <summary>
        /// E_CSR.
        /// </summary>
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        [System.ComponentModel.Description("E_CSR: state and control of Ethernet transfers")]
        [ChipRegisterBits(typeof(Dma2EthernetControlBits), Access = RegisterAccess.ReadWrite)]
        ControlStatus = 0x0,

        /// <summary>
        /// E_TST_CSR.
        /// </summary>
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        [System.ComponentModel.Description("E_TST_CSR: test access to the Ethernet buffer")]
        [ChipRegisterBits(typeof(Dma2EthernetTestBits), Access = RegisterAccess.ReadWrite)]
        TestControlStatus = 0x4,

        /// <summary>
        /// E_VLD.
        /// </summary>
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        [System.ComponentModel.Description("E_VLD: which bytes of the oldest buffer line are filled, and which of them must go to memory")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CacheValid = 0x8,

        /// <summary>
        /// E_BASE_ADDR.
        /// </summary>
        [System.ComponentModel.Description("E_BASE_ADDR: address bits 31 to 24 of every Ethernet transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        BaseAddress = 0xC,
    }

    /// <summary>
    /// E_CSR bits (pages 3-17, 3-18).
    /// </summary>
    [Flags]
    public enum Dma2EthernetCsrBits : uint
    {
        /// <summary>
        /// Bit 0.
        /// </summary>
        [System.ComponentModel.Description("E_INT_PEND: the LANCE interrupt line is active (read only)")]
        IntPend = 1u << 0,

        /// <summary>
        /// Bit 1.
        /// </summary>
        [System.ComponentModel.Description("E_ERR_PEND: memory error on an ENET transfer (read only)")]
        ErrPend = 1u << 1,

        /// <summary>
        /// Bit 2.
        /// </summary>
        [System.ComponentModel.Description("E_DRAINING (low bit): the E-cache is draining")]
        Draining0 = 1u << 2,

        /// <summary>
        /// Bit 3.
        /// </summary>
        [System.ComponentModel.Description("E_DRAINING (high bit): the E-cache is draining")]
        Draining1 = 1u << 3,

        /// <summary>
        /// Bit 4.
        /// </summary>
        [System.ComponentModel.Description("E_INT_EN: sb_e_irq on E_INT_PEND or E_ERR_PEND")]
        IntEn = 1u << 4,

        /// <summary>
        /// Bit 5.
        /// </summary>
        [System.ComponentModel.Description("E_INVALIDATE: invalidate the E-cache (write only, reads 0)")]
        Invalidate = 1u << 5,

        /// <summary>
        /// Bit 6.
        /// </summary>
        [System.ComponentModel.Description("E_SLAVE_ERR: slave access size error; write 1 to clear")]
        SlaveErr = 1u << 6,

        /// <summary>
        /// Bit 7.
        /// </summary>
        [System.ComponentModel.Description("E_RESET: reset the ENET interface, assert e_reset")]
        Reset = 1u << 7,

        /// <summary>
        /// Bit 10.
        /// </summary>
        [System.ComponentModel.Description("E_DRAIN: drain the E-cache; clears itself")]
        Drain = 1u << 10,

        /// <summary>
        /// Bit 11.
        /// </summary>
        [System.ComponentModel.Description("E_DSBL_WR_DRN: no drain on descriptor writes")]
        DisableWriteDrain = 1u << 11,

        /// <summary>
        /// Bit 12.
        /// </summary>
        [System.ComponentModel.Description("E_DSBL_RD_DRN: no drain on CPU reads of LANCE registers")]
        DisableReadDrain = 1u << 12,

        /// <summary>
        /// Bit 15.
        /// </summary>
        [System.ComponentModel.Description("E_ILACC: ILACC DMA cycle")]
        Ilacc = 1u << 15,

        /// <summary>
        /// Bit 16.
        /// </summary>
        [System.ComponentModel.Description("E_DSBL_BUF_WR: no buffer for CPU writes to the LANCE")]
        DisableWriteBuffer = 1u << 16,

        /// <summary>
        /// Bit 17.
        /// </summary>
        [System.ComponentModel.Description("E_DSBL_WR_INVAL: no drain or invalidate on CPU writes to the LANCE")]
        DisableWriteInvalidate = 1u << 17,

        /// <summary>
        /// Bit 18.
        /// </summary>
        [System.ComponentModel.Description("E_BURST_SIZE (low bit): 00 = 4 words, 01 = 8 words")]
        BurstSize0 = 1u << 18,

        /// <summary>
        /// Bit 19.
        /// </summary>
        [System.ComponentModel.Description("E_BURST_SIZE (high bit): 1x reserved")]
        BurstSize1 = 1u << 19,

        /// <summary>
        /// Bit 21.
        /// </summary>
        [System.ComponentModel.Description("E_LOOP_TEST: Ethernet loopback")]
        LoopTest = 1u << 21,

        /// <summary>
        /// Bit 22.
        /// </summary>
        [System.ComponentModel.Description("E_TP_AUI: 1 = twisted pair, 0 = AUI")]
        TwistedPair = 1u << 22,

        /// <summary>
        /// Bits 31:28 (1010).
        /// </summary>
        [System.ComponentModel.Description("E_DEV_ID: device id 1010 (read only)")]
        DeviceId = 0xAu << 28,
    }
}
