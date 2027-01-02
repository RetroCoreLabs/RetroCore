//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Buses.ATA;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Coco.Cartridge
{
    /// <summary>
    /// Tandy CoCo IDE cartridge — maps an <see cref="AtaBus"/> into the CoCo's I/O
    /// page so HDB-DOS / NitrOS-9 can drive an IDE / CompactFlash disk. The default
    /// layout is the classic <b>Glenside</b> interface at <c>$FF50-$FF58</c>; the
    /// base address is configurable so other profiles (e.g. Disto SuperIDE) can be
    /// added later.
    /// </summary>
    /// <remarks>
    /// <para><b>Register map (Glenside, base <c>$FF50</c>)</b></para>
    /// The 6809 has an 8-bit data bus but the ATA data port is 16-bit, so the
    /// upper byte is moved through a holding latch at <c>$FF58</c>:
    ///  - <c>$FF50</c> — IDE data (low byte). A read returns D0-D7 and latches
    ///    D8-D15 for the following <c>$FF58</c> read; a write supplies D0-D7 and
    ///    commits the 16-bit word using the latched high byte.
    ///  - <c>$FF51</c>-<c>$FF57</c> — the 8-bit task-file registers (Error/Features,
    ///    Sector Count, LBA Low/Mid/High, Device/Head, Status/Command).
    ///  - <c>$FF58</c> — the D8-D15 latch: read it after <c>$FF50</c> to get the
    ///    high byte; write it before <c>$FF50</c> to stage the high byte.
    /// </remarks>
    [Chip(8_000_000,
        Name = "CoCo IDE",
        Description = "Tandy CoCo IDE / CompactFlash cartridge (Glenside) — maps an ATA channel at $FF50-$FF58 with an 8↔16-bit data latch",
        Manufacturer = "Glenside",
        PartNumber = "CoCo-IDE",
        Year = 1995)]
    [ChipRegisterMap(typeof(CocoIdeRegister))]
    public sealed class CocoIdeCartridge : ChipBase, IMemoryDevice
    {
        private const uint DataPort = 0x00;     // base + 0  → $FF50
        private const uint TaskFileFirst = 0x01; // base + 1  → $FF51 (AtaRegister 1)
        private const uint TaskFileLast = 0x07;  // base + 7  → $FF57 (AtaRegister 7)
        private const uint HighLatch = 0x08;     // base + 8  → $FF58

        private readonly AtaBus _bus;
        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        // The Glenside high-byte latches for the 16-bit data port.
        private byte _readLatchHigh;  // D8-D15 captured by the last $FF50 read
        private byte _writeLatchHigh; // D8-D15 staged by a $FF58 write

        /// <summary>Construct a CoCo IDE cartridge mapping <paramref name="bus"/> at <paramref name="baseAddress"/>..+8.</summary>
        /// <param name="bus">The ATA channel to expose.</param>
        /// <param name="baseAddress">Base address of the register window (Glenside default <c>$FF50</c>).</param>
        /// <param name="name">Diagnostic name.</param>
        public CocoIdeCartridge(AtaBus bus, uint baseAddress = 0xFF50, string name = "CoCo-IDE")
        {
            Name = name;
            _bus = bus;
            _startAddress = baseAddress;
            _endAddress = baseAddress + HighLatch; // 9-byte window ($FF50-$FF58)
        }

        /// <summary>The ATA channel exposed by this cartridge (attach drives to it).</summary>
        public AtaBus Bus => _bus;

        // ── IMemoryDevice ───────────────────────────────────────────────────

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
        public byte ReadByte(uint address)
        {
            uint offset = address - _startAddress;

            if (offset == DataPort)
            {
                // Read the full 16-bit word: return the low byte now, latch the
                // high byte for the next $FF58 read.
                ushort word = _bus.ReadData();
                _readLatchHigh = (byte)(word >> 8);
                return (byte)word;
            }

            if (offset >= TaskFileFirst && offset <= TaskFileLast)
                return _bus.ReadRegister((AtaRegister)offset);

            if (offset == HighLatch)
                return _readLatchHigh;

            return 0xFF;
        }

        /// <summary>
        /// Debug-safe read for the chip browser. Returns the same byte
        /// <see cref="ReadByte"/> would, but skips the side effects: reading the
        /// data port does not advance the PIO transfer, and reading the status
        /// register ($FF57) does not acknowledge the IDE interrupt.
        /// </summary>
        /// <param name="address">Absolute address in the $FF50-$FF58 window.</param>
        /// <returns>The register byte without mutating chip state.</returns>
        public override byte PeekByte(uint address)
        {
            uint offset = address - _startAddress;

            // Data port: peek the current word without advancing, and without
            // disturbing the cart's own high-byte latch.
            if (offset == DataPort)
                return (byte)_bus.PeekData();

            if (offset >= TaskFileFirst && offset <= TaskFileLast)
            {
                // Status ($FF57 → AtaRegister.Status): the Alternate Status read
                // returns the same value without clearing the interrupt.
                if (offset == TaskFileLast)
                    return _bus.PeekRegister(AtaRegister.Status);
                // Error / count / LBA / device-head reads are side-effect-free.
                return _bus.ReadRegister((AtaRegister)offset);
            }

            if (offset == HighLatch)
                return _readLatchHigh;

            return 0xFF;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _startAddress;

            if (offset == DataPort)
            {
                // Commit the 16-bit word from the staged high byte + this low byte.
                _bus.WriteData((ushort)((_writeLatchHigh << 8) | value));
                return;
            }

            if (offset >= TaskFileFirst && offset <= TaskFileLast)
            {
                _bus.WriteRegister((AtaRegister)offset, value);
                return;
            }

            if (offset == HighLatch)
                _writeLatchHigh = value;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _bus.Reset();
            _readLatchHigh = 0;
            _writeLatchHigh = 0;
        }
    }

    /// <summary>
    /// Register map for the Glenside CoCo IDE cartridge — offsets from the base
    /// address ($FF50). $FF50-$FF57 are the ATA task file; $FF58 is the Glenside
    /// high-byte latch for the 16-bit data port. Drives the chip-browser
    /// (<c>chip.ports</c> / <c>chip.read</c> / <c>chip.bits</c>) surface.
    /// </summary>
    public enum CocoIdeRegister
    {
        /// <summary>IDE data port (low byte) — read advances the PIO sector buffer.</summary>
        [System.ComponentModel.Description("IDE data (low byte). Read returns D0-D7 and latches D8-D15 for $FF58; write commits the 16-bit word with the staged high byte.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0,

        /// <summary>ATA Error (read) / Features (write).</summary>
        [System.ComponentModel.Description("ATA Error (read) / Features (write)")]
        Error = 1,

        /// <summary>ATA Sector Count.</summary>
        [System.ComponentModel.Description("ATA Sector Count (0 = 256 sectors)")]
        SectorCount = 2,

        /// <summary>ATA LBA[7:0] / Sector Number.</summary>
        [System.ComponentModel.Description("ATA LBA[7:0] / Sector Number")]
        LbaLow = 3,

        /// <summary>ATA LBA[15:8] / Cylinder Low.</summary>
        [System.ComponentModel.Description("ATA LBA[15:8] / Cylinder Low")]
        LbaMid = 4,

        /// <summary>ATA LBA[23:16] / Cylinder High.</summary>
        [System.ComponentModel.Description("ATA LBA[23:16] / Cylinder High")]
        LbaHigh = 5,

        /// <summary>ATA Device/Head — DEV select, LBA mode, LBA[27:24] / head.</summary>
        [System.ComponentModel.Description("ATA Device/Head — DEV select, LBA mode bit, LBA[27:24] / head")]
        [ChipRegisterBits(typeof(CocoIdeDriveBits), Access = RegisterAccess.ReadWrite)]
        DriveHead = 6,

        /// <summary>ATA Status (read, clears interrupt) / Command (write).</summary>
        [System.ComponentModel.Description("ATA Status (read — clears the IDE interrupt) / Command (write)")]
        [ChipRegisterBits(typeof(AtaStatus), Access = RegisterAccess.ReadHasSideEffects)]
        Status = 7,

        /// <summary>Glenside D8-D15 high-byte latch for the 16-bit data port.</summary>
        [System.ComponentModel.Description("Glenside D8-D15 high-byte latch for the 16-bit data port")]
        HighByteLatch = 8,
    }
}
