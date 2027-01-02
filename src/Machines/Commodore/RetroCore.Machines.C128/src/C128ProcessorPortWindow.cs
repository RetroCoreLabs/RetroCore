//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.MOS.MMU.MOS6510;
using RetroCore.Chips.MOS.MMU.MOS8722;
using RetroCore.SystemBus.Paging;

namespace RetroCore.Machines.C128
{
    /// <summary>
    /// The two bytes <c>$0000-$0001</c>: the 8502's own port while the 8502 runs, plain RAM while the
    /// Z80 runs.
    /// </summary>
    /// <remarks>
    /// Commodore 128 Programmer's Reference Guide, p. 569: "the 8502 also features a zero page port".
    /// The port is a part of the 8502 chip. That the Z80 finds RAM at these addresses follows from
    /// that, and from CP/M, which keeps the jump to its warm start at $0000; the guide does not say it
    /// in so many words, and it is not measured on a real C128. When the port answered the Z80, the low byte of
    /// that jump came back changed, and every CP/M program that ended with a jump to $0000 left the
    /// command processor with a wrong stack.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // "the 8502 also features a zero page port used in memory management and cassette implementation": Commodore 128
    // Programmer's Reference Guide, page 569. That the two bytes are RAM while the Z80 runs rests on the code and the remarks.
    [Chip(0,
        Name = "Processor port $0000-$0001",
        Description = "Two bytes that are the port of the 8502 while the 8502 runs and plain RAM while the Z80 runs.")]
    internal sealed class C128ProcessorPortWindow : IMemoryDevice
    {
        private const uint FirstAddress = 0x0000;
        private const uint LastAddress = 0x0001;

        // The first byte of page zero that is not the port. The MMU moves whole pages, so where this
        // byte goes tells where the two bytes below it go.
        private const uint FirstPlainAddress = 0x0002;

        private readonly Mos6510CpuPort _port;
        private readonly MOS8722 _mmu;
        private PagedMemoryMapper? _ram;

        /// <summary>Creates the window.</summary>
        /// <param name="port">The 8502's port.</param>
        /// <param name="mmu">The MMU, which chooses the RAM block and the place of page zero.</param>
        public C128ProcessorPortWindow(Mos6510CpuPort port, MOS8722 mmu)
        {
            _port = port ?? throw new ArgumentNullException(nameof(port));
            _mmu = mmu ?? throw new ArgumentNullException(nameof(mmu));
        }

        /// <summary>True while the Z80 is the processor that runs. The machine sets it at each change.</summary>
        public bool Z80Runs { get; set; }

        /// <summary>Gives the window the machine's RAM, once the memory map is built.</summary>
        /// <param name="ram">The paged memory that holds the 128 KB.</param>
        public void AttachRam(PagedMemoryMapper ram)
            => _ram = ram ?? throw new ArgumentNullException(nameof(ram));

        /// <inheritdoc/>
        public string Name => "C128-Processor-Port-Window";

        /// <inheritdoc/>
        public string ChipType => "C128ProcessorPortWindow";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public uint StartAddress => FirstAddress;

        /// <inheritdoc/>
        public uint EndAddress => LastAddress;

        /// <inheritdoc/>
        public uint Size => LastAddress - FirstAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address <= LastAddress;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
            => Z80Runs && _ram != null ? _ram.ReadVideoByte(RamAddress(address)) : _port.ReadByte(address);

        /// <inheritdoc/>
        public byte PeekByte(uint address)
            => Z80Runs && _ram != null ? _ram.ReadVideoByte(RamAddress(address)) : _port.PeekByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (Z80Runs && _ram != null)
            {
                _ram.WriteDmaByte(RamAddress(address), value);
                return;
            }

            _port.WriteByte(address, value);
        }

        /// <inheritdoc/>
        public void Reset()
        {
            // The window holds nothing of its own; the machine resets the port and says which processor runs.
        }

        // The MMU itself never moves $0000/$0001 (MOS8722.TryTranslatePage), because for the 8502 they are
        // the port. For the Z80 they are the first two bytes of page zero like the others.
        private uint RamAddress(uint address)
        {
            return _mmu.TryTranslatePage(MOS8722.RegionPage0, FirstPlainAddress, out uint moved)
                ? moved - FirstPlainAddress + address
                : _mmu.MapRamAddress(address);
        }
    }
}
