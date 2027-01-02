//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Atari.ACSI;
using RetroCore.Chips.Base;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Chips.Atari.DMA
{
    /// <summary>
    /// Raised when the ACSI bus interrupt line changes. On the Atari ST this line
    /// is wired to MFP GPIP5 (active low) — the host machine maps
    /// <paramref name="asserted"/> = true onto a LOW GPIP5.
    /// </summary>
    /// <param name="asserted">True when the ACSI controller is requesting attention.</param>
    public delegate void AtariSTDMAAcsiIrq(bool asserted);

    /// <summary>
    /// Reads one byte from system RAM at the given address — supplied by the
    /// host machine so this chip stays bus-agnostic.
    /// </summary>
    /// <param name="address">24-bit physical address.</param>
    /// <returns>Byte at that address.</returns>
    public delegate byte AtariSTDMARamRead(uint address);

    /// <summary>
    /// Writes one byte to system RAM at the given address.
    /// </summary>
    /// <param name="address">24-bit physical address.</param>
    /// <param name="value">Byte to write.</param>
    public delegate void AtariSTDMARamWrite(uint address, byte value);

    /// <summary>
    /// Atari ST DMA controller registers. Values are the BYTE offset from the
    /// chip base ($FF8604). The data and status registers are 16-bit and span
    /// two consecutive byte addresses (high byte first); only the even base
    /// offset is enumerated here. The DMA buffer address is a 24-bit value
    /// written through three byte registers at odd offsets.
    /// </summary>
    public enum AtariSTDMARegister
    {
        /// <summary>DMA data port — routes to the selected FDC register or the sector-count register.</summary>
        [System.ComponentModel.Description("The register of the floppy or hard disk controller that the mode register points at. Reading may change that chip")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        [ChipRegisterWidth(2)]
        DataPort = 0,

        /// <summary>DMA status (read) / DMA mode (write) at $FF8606/07.</summary>
        [System.ComponentModel.Description("Read: DMA status. Write: mode (see the written registers)")]
        [ChipRegisterBits(typeof(AtariSTDmaStatusBits), Access = RegisterAccess.ReadOnly)]
        [ChipRegisterWidth(2)]
        StatusMode = 2,

        /// <summary>DMA buffer address, high byte (bits 23-16) at $FF8609.</summary>
        [System.ComponentModel.Description("Memory address, bits 23 to 16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AddressHigh = 5,

        /// <summary>DMA buffer address, mid byte (bits 15-8) at $FF860B.</summary>
        [System.ComponentModel.Description("Memory address, bits 15 to 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AddressMid = 7,

        /// <summary>DMA buffer address, low byte (bits 7-0, word-aligned) at $FF860D.</summary>
        [System.ComponentModel.Description("Memory address, bits 7 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AddressLow = 9,
    }

    /// <summary>
    /// Atari ST custom DMA controller mediating transfers between the WD1772
    /// floppy controller and main RAM.
    /// </summary>
    /// <remarks>
    /// Memory-mapped at $FF8600-$FF860D on real hardware. This emulation
    /// covers $FF8604-$FF860D (the 10-byte register window the OS actually
    /// touches):
    ///
    /// - $FF8604 (R/W) — DMA data port (16-bit). Routes to the FDC register
    ///   selected by the mode bits, or to the sector-count register.
    /// - $FF8606 (R)   — DMA status register.
    /// - $FF8606 (W)   — DMA mode register.
    /// - $FF8609       — DMA address high byte.
    /// - $FF860B       — DMA address mid byte.
    /// - $FF860D       — DMA address low byte (always word-aligned, low bit forced to 0).
    ///
    /// DMA mode register bits:
    /// - bit 0    unused
    /// - bit 1-2  FDC register select (A0, A1)
    /// - bit 3    Sector-count register access (1 = sector count, 0 = FDC register)
    /// - bit 4    FDC/HDC select (0 = FDC, 1 = HDC)
    /// - bit 5    unused
    /// - bit 6    DMA direction (0 = read from disk, 1 = write to disk)
    /// - bit 7    FDC/HDC DRQ enable
    /// - bit 8    unused
    ///
    /// DMA status register bits (The Concise Atari ST 68000 Programmer's Reference Guide, appendix B,
    /// page B.3, where a name with a line before it says what the bit means when it is 0: "_Error",
    /// "_Sector count zero", "_Data request inactive"; Atari ST Internals, Abacus, page 58, has the
    /// same for bit 1, "0 = sector count = null", and calls bit 2 the condition of the controller's
    /// data request signal):
    /// - bit 0    DMA error (0 = error, 1 = no error)
    /// - bit 1    Sector count (0 = zero, 1 = sectors are still to be moved)
    /// - bit 2    Data request of the controller (0 = it asks for nothing, 1 = it asks for a byte)
    ///
    /// RAM access is brokered via two delegates supplied by the host
    /// (<see cref="AtariSTDMARamRead"/> / <see cref="AtariSTDMARamWrite"/>) so
    /// this chip stays bus-agnostic and never holds a reference to the system
    /// bus directly.
    /// </remarks>
    [Chip(8_000_000,
        Name = "Atari ST DMA",
        Description = "Custom DMA controller bridging the WD1772 floppy/HDC and main RAM",
        Manufacturer = "Atari",
        PartNumber = "ST-DMA",
        Year = 1985)]
    [ChipRegisterMap(typeof(AtariSTDMARegister), ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipIndirectRegisterMap(typeof(AtariSTDmaWrittenRegister), RegisterWidthBytes = 2, RegionName = "Written")]
    public sealed class AtariSTDMA : ChipBase, IMemoryDevice, IIndirectRegisterFile
    {
        // The floppy controller the DMA currently mediates for, addressed through the
        // generic IIODevice register surface (PeekPort/ReadPort/WritePort) so the DMA does
        // not depend on a concrete controller type. The ST multiplexes its two drives over
        // the single DMA/FDC register window via the PSG drive-select line; the machine
        // swaps this to the selected drive's controller (SetActiveFdc) so all register
        // access + the DRQ drain target the active drive. This is what lets a drive present
        // EITHER the standard WD17XX sector-image controller OR the STX (PASTI) controller
        // for a copy-protected disk, with NO change to the shared WD core. Not readonly: it
        // follows drive-select. (Single-drive callers just never call SetActiveFdc.)
        private IIODevice _fdc;

        // DMA registers
        private ushort _modeRegister;
        private ushort _sectorCount;
        private uint _dmaAddress;

        // 16-byte internal FIFO
        private readonly byte[] _fifo = new byte[16];
        private int _fifoCount;

        // Guards HandleDRQ against re-entrancy while the instant-mode drain loop runs.
        private bool _draining;

        /// <summary>ST logical sector size — the DMA counts sectors in 512-byte units.</summary>
        private const int SectorSizeBytes = 512;

        // Status
        private bool _dmaError;
        private bool _sectorCountZero = true;

        // The data request line of the floppy controller as the machine last reported it
        // (SetDataRequest). The hard disk moves its bytes in one step here and has no such line.
        private bool _dataRequest;

        // Memory access (host-supplied; null until SetMemoryAccessors is called).
        private AtariSTDMARamRead? _ramRead;
        private AtariSTDMARamWrite? _ramWrite;

        // Byte-pair accumulators for 16-bit register writes coming through the
        // 8-bit IMemoryDevice ReadByte/WriteByte pipeline. The 68000 issues a
        // word access as two consecutive byte accesses (high byte at the even
        // address, low byte at the odd address) — we accumulate the high byte
        // and commit on the low-byte write.
        private byte _dataHigh;
        private byte _modeHigh;
        private byte _dataReadHigh;
        private byte _statusReadHigh;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        // ── ACSI hard-disk support ───────────────────────────────────────────
        // DMA mode-register bits (EmuTOS bios/dma.h). NOTE the ACSI gate is 0x08
        // and the sector-count register is 0x10 — distinct bits, so the floppy
        // (FDC register access + 0x10 sector count) and ACSI (0x08) never collide.
        private const ushort DmaNotNewCdb = 0x0002; // ACSI: not the first CDB byte
        private const ushort DmaCsAcsi = 0x0008;    // gate _CS: 1 ⇒ ACSI, 0 ⇒ floppy
        private const ushort DmaScReg = 0x0010;     // access the sector-count register
        private const ushort DmaWrBit = 0x0100;     // 1 ⇒ write (RAM → device)

        private AtariSTAcsiController? _acsi;        // null until AttachAcsi() is called
        private AtariSTDMAAcsiIrq? _onAcsiIrq;       // wired to MFP GPIP5 by the machine

        private readonly byte[] _cdb = new byte[16]; // command descriptor block being shifted in
        private int _cdbIndex;                       // bytes collected so far
        private int _cdbExpected;                    // total CDB length (0 until known)
        private bool _acsiActive;                    // collecting a CDB
        private bool _acsiDataPending;               // a data byte was latched since the last strobe
        private byte _acsiLatchedByte;               // the latched ACSI command/data byte
        private byte _acsiStatus;                    // status byte from the last completed command

        /// <summary>
        /// Construct the DMA controller bound to a WD1772 FDC.
        /// </summary>
        /// <param name="fdc">Floppy controller this DMA mediates for.</param>
        /// <param name="startAddress">First byte of the DMA register window (typically <c>0xFF8604</c> on Atari ST).</param>
        /// <param name="length">Length of the DMA window — typically 10 ($FF8604-$FF860D).</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public AtariSTDMA(IIODevice fdc, uint startAddress = 0xFF8604, uint length = 10, string name = "AtariST-DMA")
        {
            Name = name;
            _fdc = fdc;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;
        }

        /// <summary>
        /// Select which floppy drive's WD1772 the DMA mediates for. The Atari ST has two
        /// drive mechanisms multiplexed over one DMA/FDC register window by the PSG
        /// drive-select line; the machine calls this from the decoded select line so
        /// every subsequent FDC register access and DRQ drain targets the chosen drive.
        /// </summary>
        /// <param name="fdc">
        /// The selected drive's floppy controller — a <c>WD17XXFDC</c> for a standard
        /// sector-image disk, or an <c>StxFloppyController</c> for a PASTI (<c>.stx</c>)
        /// copy-protected disk. Addressed only through its <see cref="IIODevice"/> surface.
        /// </param>
        public void SetActiveFdc(IIODevice fdc)
        {
            _fdc = fdc;
        }

        /// <summary>
        /// Wire the DMA's RAM read / write callbacks. The host machine supplies
        /// these — typically forwarding to the system bus — so the DMA stays
        /// bus-agnostic.
        /// </summary>
        /// <param name="read">Callback invoked when DMA reads a byte from RAM.</param>
        /// <param name="write">Callback invoked when DMA writes a byte to RAM.</param>
        public void SetMemoryAccessors(AtariSTDMARamRead read, AtariSTDMARamWrite write)
        {
            _ramRead = read;
            _ramWrite = write;
        }

        /// <summary>
        /// Attach the ACSI hard-disk controller the DMA routes to when the host
        /// selects the ACSI gate (mode bit <see cref="DmaCsAcsi"/>). Without an
        /// attached controller the DMA behaves exactly as a floppy-only DMA.
        /// </summary>
        /// <param name="acsi">The ACSI target controller (block-backed).</param>
        public void AttachAcsi(AtariSTAcsiController acsi) => _acsi = acsi;

        /// <summary>
        /// Wire the ACSI interrupt line (→ MFP GPIP5). The DMA calls this with
        /// <c>true</c> when the ACSI controller acknowledges a command byte / data
        /// phase, and <c>false</c> when the line is released.
        /// </summary>
        /// <param name="callback">Interrupt-line callback supplied by the machine.</param>
        public void SetAcsiIrqCallback(AtariSTDMAAcsiIrq callback) => _onAcsiIrq = callback;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public override void Reset()
        {
            _modeRegister = 0;
            _sectorCount = 0;
            _dmaAddress = 0;
            _fifoCount = 0;
            _dmaError = false;
            _sectorCountZero = true;
            _dataRequest = false;
            _dataHigh = _modeHigh = 0;
            _dataReadHigh = _statusReadHigh = 0;
            _cdbIndex = 0;
            _cdbExpected = 0;
            _acsiActive = false;
            _acsiDataPending = false;
            _acsiLatchedByte = 0;
            _acsiStatus = 0;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadByte(address, peek: false);

        /// <summary>
        /// Debug-safe read used by the Cli chip browser. Identical to
        /// <see cref="ReadByte(uint)"/> except the data-port read does not
        /// advance the underlying FDC (it forwards to the FDC's PeekPort).
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Register byte, side-effect free.</returns>
        public override byte PeekByte(uint address) => ReadByte(address, peek: true);

        /// <inheritdoc/>
        /// <remarks>
        /// The low byte of the 16-bit register; <see cref="PeekIndirectRegister16"/> gives all of it.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// The mode, which a program can write and not read, and the sector count.
        /// </remarks>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            switch ((AtariSTDmaWrittenRegister)registerIndex)
            {
                case AtariSTDmaWrittenRegister.Mode: return _modeRegister;
                case AtariSTDmaWrittenRegister.SectorCount: return _sectorCount;
                default: return 0;
            }
        }

        /// <summary>
        /// Reads a word in one bus cycle.
        /// </summary>
        /// <remarks>
        /// The 68000 reads $FF8604 and $FF8606 as words. Reading the word as two bytes would read the
        /// chosen register of the controller twice, and a register of a floppy controller can change
        /// when it is read (its status register takes the interrupt away, its data register the
        /// data request). So the register is read once and both bytes come from that one value.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the byte at <paramref name="address"/> is the high byte, as on the 68000.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        public ushort Read16(uint address, bool bigEndian)
        {
            ushort word;
            switch (address)
            {
                case 0xFF8604:
                    word = ReadDataPort(peek: false);
                    _dataReadHigh = (byte)(word >> 8);
                    break;
                case 0xFF8606:
                    word = ReadStatus();
                    _statusReadHigh = (byte)(word >> 8);
                    break;
                default:
                    word = (ushort)((ReadByte(address) << 8) | ReadByte(address + 1));
                    break;
            }

            return bigEndian ? word : (ushort)((word << 8) | (word >> 8));
        }

        /// <summary>
        /// Core read shared by <see cref="ReadByte(uint)"/> and
        /// <see cref="PeekByte"/>. When <paramref name="peek"/> is true the data
        /// port forwards to the FDC's peek path so the transfer is not advanced.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <param name="peek">True for a side-effect-free debug read.</param>
        /// <returns>Register byte.</returns>
        private byte ReadByte(uint address, bool peek)
        {
            // DMA window is byte-addressable but the chip is word-oriented:
            // $FF8604/$FF8605  data port (high / low byte)
            // $FF8606/$FF8607  status   (high / low byte)
            // $FF8609          DMA address high
            // $FF860B          DMA address mid
            // $FF860D          DMA address low
            switch (address)
            {
                case 0xFF8604:
                    {
                        ushort data = ReadDataPort(peek);
                        if (!peek)
                            _dataReadHigh = (byte)(data >> 8);
                        return (byte)(data >> 8);
                    }
                case 0xFF8605:
                    {
                        // The high byte was just latched on the matching $FF8604 read; return the low byte
                        // of the same 16-bit value. (FDC registers are 8-bit so the low byte carries the data.)
                        ushort data = ReadDataPort(peek);
                        return (byte)(data & 0xFF);
                    }
                case 0xFF8606:
                    {
                        ushort status = ReadStatus();
                        if (!peek)
                            _statusReadHigh = (byte)(status >> 8);
                        return (byte)(status >> 8);
                    }
                case 0xFF8607:
                    {
                        ushort status = ReadStatus();
                        return (byte)(status & 0xFF);
                    }
                case 0xFF8609: return GetAddressHigh();
                case 0xFF860B: return GetAddressMid();
                case 0xFF860D: return GetAddressLow();
                default: return 0xFF;
            }
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            switch (address)
            {
                case 0xFF8604: _dataHigh = value; break;
                case 0xFF8605: WriteDataPort((ushort)((_dataHigh << 8) | value)); break;
                case 0xFF8606: _modeHigh = value; break;
                case 0xFF8607: WriteModeRegister((ushort)((_modeHigh << 8) | value)); break;
                case 0xFF8609: SetAddressHigh(value); break;
                case 0xFF860B: SetAddressMid(value); break;
                case 0xFF860D: SetAddressLow(value); break;
            }
        }

        // ── Word-level register helpers (used internally + exposed for tests) ─────

        /// <summary>
        /// Read from DMA data port (0xFF8604).
        /// Routes to FDC register or sector count register based on mode bits.
        /// Returns 16-bit word (high byte is significant for FDC).
        /// </summary>
        public ushort ReadDataPort() => ReadDataPort(peek: false);

        /// <summary>
        /// Read from DMA data port, optionally side-effect-free. When
        /// <paramref name="peek"/> is true the FDC register is read through the
        /// FDC's PeekPort so its data register / INTRQ are not disturbed.
        /// </summary>
        /// <param name="peek">True for a debug-safe read.</param>
        /// <returns>16-bit word from the routed register.</returns>
        public ushort ReadDataPort(bool peek)
        {
            // Sector-count register (DMA_SCREG = 0x10).
            if ((_modeRegister & DmaScReg) != 0)
                return _sectorCount;

            // ACSI gate selected (DMA_CS_ACSI = 0x08): the data port returns the
            // status byte from the last completed command. Reading it releases the
            // ACSI interrupt line.
            if (_acsi != null && (_modeRegister & DmaCsAcsi) != 0)
            {
                if (!peek) DeassertAcsiIrq();
                return _acsiStatus;
            }

            // Otherwise route to the selected FDC register (floppy).
            byte fdcReg = (byte)((_modeRegister >> 1) & 0x03);
            byte data = peek ? _fdc.PeekPort(fdcReg) : _fdc.ReadPort(fdcReg);
            return data;
        }

        /// <summary>
        /// Write to DMA data port (0xFF8604). Routes to the sector-count register
        /// (DMA_SCREG), the ACSI command/data latch (DMA_CS_ACSI), or the selected
        /// FDC register, per the mode bits.
        /// </summary>
        public void WriteDataPort(ushort value)
        {
            // Sector-count register (DMA_SCREG = 0x10).
            if ((_modeRegister & DmaScReg) != 0)
            {
                _sectorCount = value;
                _sectorCountZero = (_sectorCount == 0);
                return;
            }

            // ACSI command/data byte (DMA_CS_ACSI = 0x08): latch it; the matching
            // mode-register strobe commits it into the CDB shift register.
            if (_acsi != null && (_modeRegister & DmaCsAcsi) != 0)
            {
                _acsiLatchedByte = (byte)(value & 0xFF);
                _acsiDataPending = true;
                return;
            }

            // Otherwise route to the selected FDC register (floppy).
            byte fdcReg = (byte)((_modeRegister >> 1) & 0x03);
            _fdc.WritePort(fdcReg, (byte)(value & 0xFF));
        }

        /// <summary>
        /// Read DMA status register (0xFF8606).
        /// </summary>
        public ushort ReadStatus()
        {
            ushort status = 0;

            // Bit 0 is 0 after an error and 1 without one ("_Error", Concise Reference Guide, page B.3).
            // The register table of Atari ST Internals, page 58, has it the other way round ("0 = no
            // error, 1 = DMA error"), but the ROM listing in the same book settles it: after a sector read
            // the floppy code does "move.w (A6),D0 / btst #0,D0 / beq $66CA" at $6698, and $66CA is the
            // path that counts an attempt and tries again (page 324). A 0 in bit 0 is the error.
            if (!_dmaError)
                status |= 0x01;

            // Bit 1 is 0 when the sector count is zero and 1 while sectors are still to be moved
            // ("_Sector count zero" in the Concise Reference Guide, page B.3; Atari ST Internals,
            // page 58: "0 = sector count = null").
            if (!_sectorCountZero)
                status |= (ushort)AtariSTDmaStatusBits.SectorCountNotZero;

            // Bit 2 is the data request line of the controller: 1 while it asks for a byte
            // ("_Data request inactive", same page). Neither book says which line it is when the
            // hard disk is chosen; this is the floppy controller's.
            if (_dataRequest)
                status |= (ushort)AtariSTDmaStatusBits.DataRequest;

            return status;
        }

        /// <summary>
        /// Write DMA mode register (0xFF8606). Besides latching the mode, this is
        /// the ACSI command-byte strobe: when the ACSI gate is selected each write
        /// commits the latched data byte into the CDB shift register (see
        /// <see cref="WriteDataPort"/>), and a fresh-CDB strobe (gate set,
        /// DMA_NOT_NEWCDB clear) starts a new command.
        /// </summary>
        /// <param name="value">The 16-bit mode/control word the host wrote.</param>
        public void WriteModeRegister(ushort value)
        {
            _modeRegister = value;

            if (_acsi == null)
                return;

            bool csAcsi = (value & DmaCsAcsi) != 0;
            bool notNewCdb = (value & DmaNotNewCdb) != 0;

            // Fresh-CDB strobe: the host asserted the ACSI command/select signal
            // for the START of a command. Reset the shift state and release IRQ.
            if (csAcsi && !notNewCdb)
            {
                _acsiActive = true;
                _cdbIndex = 0;
                _cdbExpected = 0;
                _acsiDataPending = false;
                DeassertAcsiIrq();
                return;
            }

            // Any other strobe while a CDB is in progress commits the latched byte.
            if (_acsiActive && _acsiDataPending)
            {
                _acsiDataPending = false;
                if (_cdbIndex < _cdb.Length)
                    _cdb[_cdbIndex++] = _acsiLatchedByte;

                if (_cdbExpected == 0)
                    _cdbExpected = CdbLength(_cdbIndex);

                if (_cdbExpected > 0 && _cdbIndex >= _cdbExpected)
                {
                    ExecuteAcsiCommand();
                    _acsiActive = false;
                }
                else if (_acsi.IsPresent(_cdb[0] >> 5))
                {
                    // Acknowledge the byte so the host shifts the next one. An
                    // ABSENT target gets NO acknowledgement, so the host's GPIP
                    // wait times out — exactly how the OS discovers which ACSI IDs
                    // have a drive attached.
                    AssertAcsiIrq();
                }
            }
        }

        /// <summary>
        /// Determine the total CDB length from the bytes collected so far. Returns
        /// 0 while the length is not yet decidable (ICD prefix needs the real
        /// opcode in the next byte).
        /// </summary>
        /// <param name="count">Bytes collected so far.</param>
        /// <returns>Total CDB length in bytes, or 0 if not yet known.</returns>
        private int CdbLength(int count)
        {
            // ICD extended-command prefix: real opcode follows, group selects 6/10.
            if ((_cdb[0] & 0x1F) == 0x1F)
            {
                if (count < 2) return 0;
                return 1 + (_cdb[1] < 0x20 ? 6 : 10);
            }
            return 6; // group-0 6-byte CDB
        }

        /// <summary>
        /// Run the fully-shifted CDB against the ACSI controller: pull host write
        /// data from RAM (write commands), execute, push the device response into
        /// RAM (read commands), latch the status, and acknowledge via IRQ. An
        /// absent target leaves the IRQ released so the host times out.
        /// </summary>
        private void ExecuteAcsiCommand()
        {
            if (_acsi == null) return;

            int dev = _cdb[0] >> 5;
            if (!_acsi.IsPresent(dev))
                return; // no drive at this ID → host's GPIP wait times out

            // Write command: the host set up the DMA to push RAM → device, so pull
            // the sectors out of RAM into the controller's buffer before executing.
            if ((_modeRegister & DmaWrBit) != 0 && _ramRead != null)
            {
                int writeBytes = _sectorCount * AtariSTAcsiController.SectorSize;
                if (writeBytes > 0)
                {
                    byte[] staging = new byte[writeBytes];
                    uint a = _dmaAddress;
                    for (int i = 0; i < writeBytes; i++)
                        staging[i] = _ramRead(a++);
                    _acsi.LoadHostWriteData(staging);
                }
            }

            _acsiStatus = _acsi.Execute(_cdb.AsSpan(0, _cdbIndex), _cdbIndex);

            // Read command: copy the device-to-host response into RAM at the DMA
            // address (the data phase).
            ReadOnlySpan<byte> resp = _acsi.ResponseData;
            if (_ramWrite != null && resp.Length > 0)
            {
                uint addr = _dmaAddress;
                for (int i = 0; i < resp.Length; i++)
                    _ramWrite(addr++, resp[i]);
                _dmaAddress = addr;
            }

            _sectorCount = 0;
            _sectorCountZero = true;
            AssertAcsiIrq();
        }

        /// <summary>Assert the ACSI interrupt line (→ MFP GPIP5 low).</summary>
        private void AssertAcsiIrq() => _onAcsiIrq?.Invoke(true);

        /// <summary>Release the ACSI interrupt line (→ MFP GPIP5 high).</summary>
        private void DeassertAcsiIrq() => _onAcsiIrq?.Invoke(false);

        /// <summary>Set the high byte of the 24-bit DMA address.</summary>
        public void SetAddressHigh(byte value)
        {
            _dmaAddress = (_dmaAddress & 0x00FFFF) | ((uint)value << 16);
        }

        /// <summary>Set the mid byte of the 24-bit DMA address.</summary>
        public void SetAddressMid(byte value)
        {
            _dmaAddress = (_dmaAddress & 0xFF00FF) | ((uint)value << 8);
        }

        /// <summary>Set the low byte of the 24-bit DMA address (low bit forced to 0 — word-aligned).</summary>
        public void SetAddressLow(byte value)
        {
            // Low bit is always 0 (word-aligned)
            _dmaAddress = (_dmaAddress & 0xFFFF00) | (uint)(value & 0xFE);
        }

        /// <summary>Read the high byte of the 24-bit DMA address.</summary>
        public byte GetAddressHigh() => (byte)((_dmaAddress >> 16) & 0xFF);
        /// <summary>Read the mid byte of the 24-bit DMA address.</summary>
        public byte GetAddressMid() => (byte)((_dmaAddress >> 8) & 0xFF);
        /// <summary>Read the low byte of the 24-bit DMA address.</summary>
        public byte GetAddressLow() => (byte)(_dmaAddress & 0xFF);

        /// <summary>Current 24-bit DMA buffer address — useful for tests.</summary>
        public uint DmaAddress => _dmaAddress;

        /// <summary>Sector count remaining in the current transfer — useful for tests.</summary>
        public ushort SectorCount => _sectorCount;

        /// <summary>True when a DMA buffer overflow / out-of-range write was detected.</summary>
        public bool HasError => _dmaError;

        /// <summary>
        /// Tells the chip that the data request line of the controller has changed.
        /// </summary>
        /// <param name="active">
        /// True when the controller asks for a byte.
        /// </param>
        public void SetDataRequest(bool active)
        {
            _dataRequest = active;
            if (active) HandleDRQ();
        }

        /// <summary>
        /// Called when the FDC asserts DRQ (data request).
        /// In read mode (disk to RAM), reads a byte from the FDC data register into the FIFO.
        /// When the FIFO is full (16 bytes), transfers it to RAM via the registered RAM accessors.
        /// </summary>
        public void HandleDRQ()
        {
            if (_ramRead == null || _ramWrite == null) return;

            // Non-re-entrant: the drain loop below polls the FDC's /DRQ status and
            // pulls the whole (possibly multi-sector) transfer in one go. The FDC
            // re-pulses /DRQ as it advances between sectors, which re-fires this
            // callback — those re-entrant calls must be ignored so the already-
            // running loop owns the transfer (otherwise the nested calls fight over
            // the FIFO / DMA address and corrupt the data).
            if (_draining) return;
            _draining = true;
            try
            {
                HandleDrqInner();
            }
            finally
            {
                _draining = false;
            }
        }

        private void HandleDrqInner()
        {
            // Transfer direction is mode-register bit 8 (DmaWrBit = 0x100): 0 = read
            // (disk → RAM), 0x100 = write (RAM → disk) — the same bit the ACSI path uses,
            // and what EmuTOS toggles to set up a floppy read vs write (Write/_Read, the last
            // bit of the DMA mode control register in the Atari ST Engineering Hardware
            // Specification, page 28). Bit 6 is another bit: using it for the direction sends
            // every floppy WRITE down the read path and corrupts it.
            bool writeMode = (_modeRegister & DmaWrBit) != 0;

            if (!writeMode)
            {
                // Read from disk to RAM. The FDC asserts /DRQ once and — in instant
                // timing — holds it for the whole sector with no per-byte edge, so a
                // single DRQ must DRAIN every byte the FDC currently has ready;
                // servicing only one byte per call would transfer one byte per sector.
                // We keep reading the data register while the FDC's /DRQ status bit is
                // set, which also lets the controller stream to the end of a
                // multi-sector ("Read Sector, multiple") run and raise its completion
                // /INTRQ naturally. Only the programmed number of sectors is stored;
                // the surplus from a multi-sector run is read-and-discarded so the FDC
                // still completes (its /INTRQ is what the OS waits on).
                //
                // The byte budget + stored count are LOCALS, immune to the re-entrant
                // HandleINTRQ that fires (and flushes the FIFO) inside the last
                // ReadPort — sharing a field there double-counted the sectors.
                const byte StatusDrq = 0x02;
                long maxBytes = (long)_sectorCount * SectorSizeBytes;
                long stored = 0;
                int guard = 0;

                while ((_fdc.PeekPort((byte)Registers.StatusCommandRegister) & StatusDrq) != 0
                       && guard++ < 0x20000)
                {
                    byte data = _fdc.ReadPort((byte)Registers.DataRegister);
                    if (stored < maxBytes)
                    {
                        _fifo[_fifoCount++] = data;
                        if (_fifoCount >= 16) FlushFifoToRam();
                        stored++;
                    }
                    // else: requested sectors already in RAM — discard the surplus.
                }

                // Flush any tail bytes (a re-entrant INTRQ during the last byte may
                // have left a partial group, or the run ended mid-FIFO).
                if (_fifoCount > 0) FlushFifoToRam();

                // Count off the sectors actually transferred.
                int sectorsDone = (int)(stored / SectorSizeBytes);
                if (sectorsDone > _sectorCount) sectorsDone = _sectorCount;
                _sectorCount = (ushort)(_sectorCount - sectorsDone);
                _sectorCountZero = (_sectorCount == 0);
            }
            else
            {
                // Write from RAM to disk, as the read above: a byte for each request of the FDC until it
                // asks no more. The requests it makes while a byte is written do not come through
                // HandleDRQ, so they are looked for here.
                const byte StatusDrq = 0x02;
                long maxBytes = (long)_sectorCount * SectorSizeBytes;
                long sent = 0;
                while (sent < maxBytes
                       && (_fdc.PeekPort((byte)Registers.StatusCommandRegister) & StatusDrq) != 0)
                {
                    byte data = 0;
                    try
                    {
                        data = _ramRead!(_dmaAddress); // HandleDRQ does nothing without it
                    }
                    catch
                    {
                        _dmaError = true;
                    }
                    _dmaAddress++;
                    sent++;
                    _fdc.WritePort((byte)Registers.DataRegister, data);
                }

                _sectorCount = (ushort)(_sectorCount - sent / SectorSizeBytes);
                _sectorCountZero = _sectorCount == 0;
            }
        }

        /// <summary>
        /// Called when the FDC asserts INTRQ (command complete).
        /// Flushes any remaining FIFO data to RAM and decrements the sector count.
        /// </summary>
        public void HandleINTRQ()
        {
            // Flush remaining FIFO bytes to RAM (the write path, or a read tail).
            if (_fifoCount > 0)
            {
                FlushFifoToRam();
            }

            // NOTE: the read DRAIN loop in HandleDRQ now owns the per-sector count
            // decrement (one per 512 bytes actually transferred). Decrementing here
            // as well double-counted and, for multi-sector reads, left the count
            // wrong — so it is intentionally not done here.
        }

        private void FlushFifoToRam()
        {
            for (int i = 0; i < _fifoCount; i++)
            {
                if (_ramWrite != null)
                {
                    try
                    {
                        _ramWrite(_dmaAddress, _fifo[i]);
                        _dmaAddress++;
                    }
                    catch
                    {
                        _dmaError = true;
                    }
                }
            }
            _fifoCount = 0;
        }
    }
}
