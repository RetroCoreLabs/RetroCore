//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Buses.ATA;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.PCXT
{
    // The visible register surface of an XT-IDE card is the ATA task file, which is owned
    // by the AtaBus this adapter fronts (the adapter is only the 8-bit ISA bridge to that
    // bus), and the two halves of the data word.
    /// <summary>
    /// 8-bit XT-IDE hard-disk host adapter. It bridges the 8-bit PC/XT ISA bus to a
    /// 16-bit <see cref="AtaBus"/> task file by mapping the ATA command-block
    /// registers into a 16-byte x86 I/O window from a configurable base port (the
    /// PC/XT HDD convention is 0x300-0x30F).
    /// </summary>
    /// <remarks>
    /// The PC/XT ISA data bus is only 8 bits wide, but the IDE data register is
    /// 16 bits. A real XT-IDE card solves this with a 74LS373 high-byte latch:
    /// - On a READ of the 16-bit IDE data register the card fetches the full word in
    ///   one bus cycle, returns the low byte to the CPU at the data-low port (offset 0),
    ///   and latches the high byte so the next read of the high-latch port (offset 8)
    ///   delivers it without a second IDE access.
    /// - On a WRITE the card holds the CPU's low byte (offset 0) in the latch and
    ///   commits the full 16-bit word to the IDE data register only when the high byte
    ///   is written (offset 8).
    ///
    /// Port window layout (offsets from the base port):
    /// - offset 0 = IDE data register, low byte (read returns low + latches high; write latches low).
    /// - offset 1-7 = the ATA task file (1 = Error/Features, 2 = SectorCount, 3 = LBA low,
    ///   4 = LBA mid, 5 = LBA high, 6 = Drive/Head, 7 = Status on read / Command on write).
    /// - offset 8 = IDE data register, high byte (read returns the latched high byte;
    ///   write commits the latched low byte + this high byte as one 16-bit word).
    /// - offsets 9-15 = unused mirror space, decoded but inert.
    /// </remarks>
    [Chip(0, Name = "XT-IDE", Description = "8-bit XT-IDE hard-disk host adapter over the ATA bus", Manufacturer = "(generic)", PartNumber = "XT-IDE", Year = 1987)]
    [ChipRegisterMap(typeof(XtIdeRegister))]
    public sealed class XtIdeAdapter : ChipBase, IIODevice
    {
        // The ATA channel this adapter bridges to the 8-bit ISA bus.
        private readonly AtaBus _bus;

        // The command-block base port and the end of the 16-byte decode window.
        private readonly uint _base;
        private readonly uint _end;

        // 74LS373 high-byte latch holding the high half of a 16-bit IDE data transfer.
        // On a data-low READ the high byte of the fetched word is parked here for the
        // next offset-8 read; on a data-low WRITE the CPU's low byte is parked here
        // until the paired offset-8 write commits the full word.
        private byte _dataHighLatch;
        private byte _dataLowLatch;

        /// <summary>
        /// Construct an 8-bit XT-IDE host adapter over the given ATA channel.
        /// </summary>
        /// <param name="bus">The ATA channel this adapter fronts.</param>
        /// <param name="basePort">Command-block base port (0x0300 for the PC/XT primary HDD).</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public XtIdeAdapter(AtaBus bus, uint basePort, string name)
        {
            _bus = bus;
            _base = basePort;
            // A 16-byte decode window: data-low at 0, task file 1-7, data-high at 8.
            _end = basePort + 15;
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
        public byte ReadPort(uint port)
        {
            uint off = port - _base;
            switch (off)
            {
                case 0:
                {
                    // IDE data register: fetch a full 16-bit word in one bus cycle,
                    // return its low byte, latch its high byte for the offset-8 read.
                    ushort w = _bus.ReadData();
                    _dataHighLatch = (byte)(w >> 8);
                    return (byte)(w & 0xFF);
                }
                case 8:
                    // High-byte latch — the parked high half of the last data-low read.
                    return _dataHighLatch;
                default:
                    // Offsets 1-7 are the ATA task file (7 = Status). Anything in the
                    // 9-15 mirror region is inert; forward as a task-file read so the
                    // bus decides (it ignores out-of-range registers).
                    if (off >= 1 && off <= 7)
                        return _bus.ReadRegister((AtaRegister)off);
                    return 0xFF;
            }
        }

        /// <inheritdoc/>
        public override byte PeekPort(uint port)
        {
            uint off = port - _base;
            // Debug-safe reads: never disturb the data FIFO or acknowledge the IRQ.
            if (off == 0) return (byte)(_bus.PeekData() & 0xFF);
            if (off == 8) return _dataHighLatch;
            if (off == 7) return _bus.PeekRegister(AtaRegister.Status);   // status without acknowledging IRQ, and not reported as a bus read
            if (off >= 1 && off <= 6) return _bus.PeekRegister((AtaRegister)off);
            return 0xFF;
        }

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            uint off = port - _base;
            switch (off)
            {
                case 0:
                    // IDE data register low byte: park it in the latch; the paired
                    // high-byte write at offset 8 commits the full 16-bit word.
                    _dataLowLatch = value;
                    break;
                case 8:
                    // High-byte write commits the full 16-bit word to the IDE data register.
                    _bus.WriteData((ushort)(_dataLowLatch | (value << 8)));
                    break;
                default:
                    // Offsets 1-7 are the ATA task file (7 = Command). Ignore writes to
                    // the 9-15 mirror region.
                    if (off >= 1 && off <= 7)
                        _bus.WriteRegister((AtaRegister)off, value);
                    break;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _dataHighLatch = 0;
            _dataLowLatch = 0;
            _bus.Reset();
        }
    }
}
