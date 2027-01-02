//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Buses.ATA;
using RetroCore.Chips.Base;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The eight command-block registers of an AT IDE channel, as offsets from the adapter's
    /// base port (0x1F0 primary, 0x170 secondary).
    /// </summary>
    /// <remarks>
    /// Names, offsets and read/write meanings are the command block of ATA/ATAPI-4 (NCITS
    /// 317-1998). Offsets 1 and 7 have a different register on read and on write, so each is one
    /// entry here with both names. The control block (Device Control / Alternate Status) is a
    /// separate port, see <see cref="AtIdeControlRegister"/>.
    /// </remarks>
    public enum AtIdeRegister
    {
        /// <summary>
        /// Data (offset 0): the 16-bit PIO data port. A read takes the next word of the transfer.
        /// </summary>
        [System.ComponentModel.Description("Data — 16-bit PIO data port (a read takes the next word of the transfer)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0,

        /// <summary>
        /// Error (read) / Features (write), offset 1.
        /// </summary>
        [System.ComponentModel.Description("Error (read) / Features (write); for an ATAPI device bits 7-4 hold the sense key")]
        [ChipRegisterBits(typeof(AtaError), Access = RegisterAccess.ReadWrite)]
        ErrorFeatures = 1,

        /// <summary>
        /// Sector Count (offset 2): sectors for the next command, 0 means 256.
        /// </summary>
        [System.ComponentModel.Description("Sector Count — sectors for the next command (0 = 256); ATAPI: interrupt reason")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SectorCount = 2,

        /// <summary>
        /// Sector Number (offset 3), LBA bits 7-0 in LBA mode.
        /// </summary>
        [System.ComponentModel.Description("Sector Number (CHS) / LBA bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SectorNumber = 3,

        /// <summary>
        /// Cylinder Low (offset 4), LBA bits 15-8 in LBA mode.
        /// </summary>
        [System.ComponentModel.Description("Cylinder Low (CHS) / LBA bits 15-8; ATAPI: byte count low")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CylinderLow = 4,

        /// <summary>
        /// Cylinder High (offset 5), LBA bits 23-16 in LBA mode.
        /// </summary>
        [System.ComponentModel.Description("Cylinder High (CHS) / LBA bits 23-16; ATAPI: byte count high")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CylinderHigh = 5,

        /// <summary>
        /// Device/Head (offset 6): device select, LBA mode, head or LBA bits 27-24.
        /// </summary>
        [System.ComponentModel.Description("Device/Head — DEV select, LBA mode, head / LBA bits 27-24")]
        [ChipRegisterBits(typeof(AtaDeviceHeadBits), Access = RegisterAccess.ReadWrite)]
        DeviceHead = 6,

        /// <summary>
        /// Status (read) / Command (write), offset 7. Reading Status clears a pending interrupt.
        /// </summary>
        [System.ComponentModel.Description("Status (read, clears the pending interrupt) / Command (write)")]
        [ChipRegisterBits(typeof(AtaStatus), Access = RegisterAccess.ReadHasSideEffects)]
        StatusCommand = 7,
    }

    /// <summary>
    /// IBM PC/AT ISA IDE host adapter — maps the ATA command-block registers into the
    /// x86 I/O space at ports 0x1F0-0x1F7 and forwards them to an <see cref="AtaBus"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Command-block registers — the task-file register at offset <c>n</c> is port <c>0x1F0 + n</c>:
    /// </para>
    /// <para>
    ///  - <c>0x1F0</c> Data — 16-bit PIO sector-data port (read and write).<br/>
    ///  - <c>0x1F1</c> Error (read) / Features (write). After a reset the Error register reads 0x01 = "device 0 passed diagnostic".<br/>
    ///  - <c>0x1F2</c> Sector Count — sectors for the next read/write (0 means 256).<br/>
    ///  - <c>0x1F3</c> Sector Number / LBA bits 0-7.<br/>
    ///  - <c>0x1F4</c> Cylinder Low / LBA bits 8-15.<br/>
    ///  - <c>0x1F5</c> Cylinder High / LBA bits 16-23.<br/>
    ///  - <c>0x1F6</c> Drive/Head — bit 4 selects master(0)/slave(1), bit 6 = LBA mode, bits 0-3 = head / LBA bits 24-27.<br/>
    ///  - <c>0x1F7</c> Status (read, clears the pending IRQ) / Command (write).
    /// </para>
    /// <para>
    /// The channel's control block lives at port <c>0x3F6</c> (Device Control on write —
    /// SRST/nIEN — and Alternate Status on read, i.e. Status without clearing the IRQ). The
    /// machine maps 0x3F6 separately (it sits inside the floppy controller's numeric window),
    /// so this adapter only covers the command block 0x1F0-0x1F7.
    /// </para>
    /// <para>
    /// <b>16-bit data port over an 8-bit bus.</b> The CPU transfers sector data with
    /// 16-bit <c>insw</c>/<c>outsw</c>, which the canonical <see cref="RetroCore.SystemBus.SystemBus"/>
    /// decomposes into two byte accesses (port 0x1F0 then 0x1F1). This adapter
    /// reassembles them: a data-port read fetches a full 16-bit word from the channel,
    /// returns its low byte at 0x1F0 and latches the high byte to satisfy the paired
    /// 0x1F1 read; a data-port write latches the low byte at 0x1F0 and commits the full
    /// word when the paired 0x1F1 byte arrives. A standalone 0x1F1 access (no pending
    /// data half) is the error/features register, as normal.
    /// </para>
    /// <para>
    /// <b>Register map.</b> The <see cref="AtIdeRegister"/> map follows ATA/ATAPI-4 (NCITS
    /// 317-1998). The Data and Status reads change the channel (the transfer moves on, the
    /// interrupt is acknowledged), so <see cref="PeekPort"/> reads through the same code with
    /// those changes left out.
    /// </para>
    /// </remarks>
    // Year: 1986, when the first IDE drives came out. ASSUMPTION: taken from general knowledge,
    // not checked against a document. The adapter itself is plain address decode, so it has no
    // part number of its own; the part number names the standard its registers follow.
    [Chip(0,
        Name = "AT IDE",
        Description = "AT IDE (ATA) host adapter — the ATA command block (task file) of one channel on the ISA bus",
        Manufacturer = "Generic (ISA IDE)",
        PartNumber = "ATA/ATAPI-4 command block",
        Year = 1986)]
    [ChipRegisterMap(typeof(AtIdeRegister))]
    public sealed class AtIdeAdapter : ChipBase, IIODevice, IIsaIoChipSelect16
    {
        private readonly AtaBus _bus;
        private readonly uint _base;
        private readonly uint _end;

        // 16-bit data-port byte-pair reassembly state.
        private bool _readHighPending;
        private byte _readHigh;
        private bool _writeLowPending;
        private byte _writeLow;

        /// <summary>
        /// Construct an AT IDE host adapter over the given channel.
        /// </summary>
        /// <param name="bus">The ATA channel this adapter fronts.</param>
        /// <param name="basePort">Command-block base port (0x1F0 for the AT primary channel).</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public AtIdeAdapter(AtaBus bus, uint basePort, string name)
        {
            _bus = bus;
            _base = basePort;
            _end = basePort + 7;
            Name = name;
        }

        /// <summary>The ATA channel this adapter fronts.</summary>
        public AtaBus Channel => _bus;

        /// <inheritdoc/>
        public uint StartPort => _base;

        /// <inheritdoc/>
        public uint EndPort => _end;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _base && port <= _end;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => ReadPortImpl(port, peek: false);

        /// <summary>
        /// The data register (the base port) is a 16-bit port; every other register is 8 bits.
        /// </summary>
        /// <remarks>
        /// IBM Personal Computer AT Technical Reference (1502494, March 1984), Fixed Disk and
        /// Diskette Drive Adapter p.28: the adapter supports "16 bit programmed I/O (PIO), data
        /// transfers to the fixed disk. All other transfers must be 8 bits wide." The second
        /// channel's card (<see cref="SecondIdeChannelCard"/>) is taken to decode its data port
        /// the same way; ASSUMPTION, no document for that generic card is at hand.
        /// </remarks>
        /// <param name="port">
        /// A port of the command block.
        /// </param>
        /// <returns>
        /// True for the data register.
        /// </returns>
        public bool DrivesIoChipSelect16(uint port) => port == _base;

        /// <inheritdoc/>
        /// <remarks>
        /// The same byte <see cref="ReadPort"/> would return, without moving the data transfer
        /// on, without the paired high-byte latch changing, and without acknowledging the
        /// interrupt (ATA/ATAPI-4: reading Status clears a pending interrupt).
        /// </remarks>
        public override byte PeekPort(uint port) => ReadPortImpl(port, peek: true);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            uint off = port - _base;
            switch (off)
            {
                case 0:
                    // Data port: latch the low byte; commit on the paired high byte.
                    _writeLow = value;
                    _writeLowPending = true;
                    break;
                case 1:
                    if (_writeLowPending)
                    {
                        _writeLowPending = false;
                        _bus.WriteData((ushort)(_writeLow | (value << 8)));
                    }
                    else
                    {
                        _bus.WriteRegister(AtaRegister.Features, value);
                    }
                    break;
                default:
                    _writeLowPending = false;
                    _bus.WriteRegister((AtaRegister)off, value);   // 2-6 task file, 7 = Command
                    break;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _readHighPending = false;
            _writeLowPending = false;
            _bus.Reset();
        }

        // One read path for ReadPort and PeekPort. With peek set, the byte is the same but
        // nothing changes: the data word is looked at instead of taken, the high-byte latch is
        // left as it is, and the task-file read neither acknowledges the interrupt nor is
        // reported to the bus monitor.
        private byte ReadPortImpl(uint port, bool peek)
        {
            uint off = port - _base;
            switch (off)
            {
                case 0:
                {
                    // Data port: fetch a 16-bit word, return its low byte, latch the high.
                    if (peek)
                    {
                        return (byte)(_bus.PeekData() & 0xFF);
                    }
                    ushort w = _bus.ReadData();
                    _readHigh = (byte)(w >> 8);
                    _readHighPending = true;
                    return (byte)(w & 0xFF);
                }
                case 1:
                    if (_readHighPending)
                    {
                        if (!peek)
                        {
                            _readHighPending = false;
                        }
                        return _readHigh;   // high byte of the data word
                    }
                    return peek ? _bus.PeekRegister(AtaRegister.Error) : _bus.ReadRegister(AtaRegister.Error);
                default:
                    if (peek)
                    {
                        return _bus.PeekRegister((AtaRegister)off);
                    }
                    _readHighPending = false;
                    return _bus.ReadRegister((AtaRegister)off);   // 2-6 task file, 7 = Status
            }
        }
    }
}
