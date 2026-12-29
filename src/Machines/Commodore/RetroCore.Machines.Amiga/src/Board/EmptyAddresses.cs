//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.MC68K;

namespace RetroCore.Machines.Amiga.Board
{
    // The addresses where nothing answers. The last on the bus, so that everything else comes first. The
    // data lines still hold what the 68000 fetched last, the word after its instruction, and a read gives
    // that; a program in the ROM reads 0, as the ROM is not on the same lines. A write does nothing. (Not
    // in the Commodore manuals.)
    internal sealed class EmptyAddresses : IMemoryDevice
    {
        private const uint RomStart = 0xF80000;
        private const uint SlowRamStart = 0xC00000;
        private const uint SlowRamEnd = 0xD80000;

        private SystemBus.SystemBus? _bus;
        private MC68KCpu? _cpu;
        private ushort _word;
        private bool _looking;

        public string Name => "Nothing";

        public string ChipType => nameof(EmptyAddresses);

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress => 0x200000;

        public uint EndAddress => RomStart - 1;

        public uint Size => EndAddress - StartAddress + 1;

        public ushort MemoryType { get; set; }

        public bool RomAtZero { get; set; }

        public void Connect(SystemBus.SystemBus bus, MC68KCpu cpu)
        {
            _bus = bus;
            _cpu = cpu;
        }

        public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

        public void Reset()
        {
        }

        public byte ReadByte(uint address)
        {
            ushort word = LastFetched();
            return (byte)((address & 1) == 0 ? word >> 8 : word);
        }

        public byte PeekByte(uint address) => ReadByte(address);

        public void WriteByte(uint address, byte value)
        {
        }

        // The same word for a register nobody answers for, when it came over the chips' data lines: the
        // program runs in chip memory or slow memory.
        public bool FetchedFromChipBus(out ushort word)
        {
            uint at = _cpu == null ? RomStart : _cpu.State.PC & 0xFFFFFE;
            bool chipBus = (at < StartAddress && !RomAtZero) || (at >= SlowRamStart && at < SlowRamEnd);
            word = chipBus ? LastFetched() : (ushort)0;
            return chipBus;
        }

        private ushort LastFetched()
        {
            // A program that runs where nothing answers fetches the same word again and again.
            if (_looking || _cpu == null) return _word;
            uint at = _cpu.State.PC & 0xFFFFFE;
            if (at >= RomStart || (RomAtZero && at < StartAddress)) return _word = 0;
            _looking = true;
            _word = _bus!.ReadMemory16(at, ReadFlags.Debugger);
            _looking = false;
            return _word;
        }
    }
}
