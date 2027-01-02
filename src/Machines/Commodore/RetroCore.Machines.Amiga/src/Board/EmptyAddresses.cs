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
    // Addresses with nothing fitted: no maker, part number or year is stated. No document gives what a read finds there: the
    // text rests on the code.
    [Chip(0,
        Name = "Empty addresses",
        Description = "The addresses where nothing answers: a read gives the word the processor fetched last, and a write does nothing.")]
    internal sealed class EmptyAddresses : IMemoryDevice
    {
        private const uint RomStart = 0xF80000;
        private const uint SlowRamStart = 0xC00000;
        private const uint SlowRamEnd = 0xD80000;
        private const uint CardArea = 0xE80000;
        private const uint CardAreaEnd = 0xE90000;

        private SystemBus.SystemBus? _bus;
        private MC68KCpu? _cpu;
        private ushort _word;
        private bool _looking;

        public string Name => "Nothing";

        public string ChipType => nameof(EmptyAddresses);

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress => 0x200000;

        // A processor with all 32 address lines sees nothing above the ROM either.
        public uint EndAddress => Gary == null ? RomStart - 1 : uint.MaxValue;

        public uint Size => EndAddress - StartAddress + 1;

        public ushort MemoryType { get; set; }

        public bool RomAtZero { get; set; }

        // With Fat Gary the lines hold nothing: a read gives 0, or the access ends in a bus error.
        public FatGaryRegisters? Gary { get; init; }

        // The Commodore documents do not tell these apart (amiga-internals, chips/fat-gary): a write ends in a bus error
        // only when the processor has an MMU.
        public bool WritesCanFail { get; set; }

        // The first address after the chip memory and its repeats.
        public uint ChipRamEnd { get; set; } = 0x200000;

        // Called once, when the processor next looks for a card and none is there; then forgotten.
        public CardAreaRead? NextCardAreaRead { get; set; }

        public delegate void CardAreaRead();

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
            if (NextCardAreaRead != null && address >= CardArea && address < CardAreaEnd)
            {
                CardAreaRead read = NextCardAreaRead;
                NextCardAreaRead = null;
                read();
            }
            if (Gary != null && CanFail(address)) throw new BusErrorException(address, true);
            return PeekByte(address);
        }

        public byte PeekByte(uint address)
        {
            if (Gary != null) return 0;
            ushort word = LastFetched();
            return (byte)((address & 1) == 0 ? word >> 8 : word);
        }

        public void WriteByte(uint address, byte value)
        {
            if (Gary != null && WritesCanFail && CanFail(address)) throw new BusErrorException(address, false);
        }

        // The places that never do: below the CIAs, beside the clock's bytes, the end of the chip registers, and the slots.
        private bool CanFail(uint address) => Gary!.EmptyIsBusError && address >= 0xB80000
            && !(address >= 0xDC0000 && address < 0xDC8000) && !(address >= 0xDF8000 && address < 0xE00000)
            && !(address >= CardArea && address < RomStart);

        // The same word for a register nobody answers for, when it came over the chips' data lines: the
        // program runs in chip memory or slow memory.
        public bool FetchedFromChipBus(out ushort word)
        {
            uint at = _cpu == null ? RomStart : FetchAddress(_cpu);
            bool chipBus = (at < ChipRamEnd && !(RomAtZero && at < StartAddress)) || (at >= SlowRamStart && at < SlowRamEnd);
            word = chipBus ? LastFetched() : (ushort)0;
            return chipBus;
        }

        // A processor card has memory above the addresses of the board: that is not on the board's data lines either.
        private static uint FetchAddress(MC68KCpu cpu) => cpu.State.PC & cpu.State.AddressMask & ~1u;

        private ushort LastFetched()
        {
            // A program that runs where nothing answers fetches the same word again and again.
            if (_looking || _cpu == null) return _word;
            uint at = FetchAddress(_cpu);
            if (at >= RomStart || (RomAtZero && at < StartAddress)) return _word = 0;
            _looking = true;
            _word = _bus!.ReadMemory16(at, ReadFlags.Debugger);
            _looking = false;
            return _word;
        }
    }
}
