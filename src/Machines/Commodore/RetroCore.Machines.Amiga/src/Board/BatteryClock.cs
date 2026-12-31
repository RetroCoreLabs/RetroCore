//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Amiga.Board
{
    // The place of a battery clock at $DC0000: address lines A2 to A5 pick the register, and its four data lines are the low half
    // of the odd byte (A500/A2000 Technical Reference Manual, "Clock/Calendar Information"). Even bytes do not reach the
    // chip; there the bus looks further, as if no clock were fitted. The upper half of an odd byte reads 0 (not in
    // the Commodore manuals, which say to mask it off).
    internal abstract class BatteryClock : IMemoryDevice, IChipHost
    {
        private const int RegisterShift = 2;

        protected BatteryClock(uint end)
        {
            EndAddress = end;
        }

        public string Name => "Battery clock";

        public string ChipType => nameof(BatteryClock);

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress => 0xDC0000;

        public uint EndAddress { get; }

        public uint Size => EndAddress - StartAddress + 1;

        public ushort MemoryType { get; set; }

        public bool IsMappedAddress(uint address) =>
            (address & 1) != 0 && address >= StartAddress && address <= EndAddress;

        // The RESET line does not go to the clock: it keeps its time.
        public void Reset()
        {
        }

        public byte ReadByte(uint address) => Read((int)(address >> RegisterShift));

        public byte PeekByte(uint address) => Peek((int)(address >> RegisterShift));

        public void WriteByte(uint address, byte value) => Write((int)(address >> RegisterShift), value);

        // The clock chip.
        public abstract IReadOnlyList<object> ChipsOnBoard { get; }

        protected abstract byte Read(int register);

        // What Read would give, without a change to the chip.
        protected abstract byte Peek(int register);

        protected abstract void Write(int register, byte value);
    }
}
