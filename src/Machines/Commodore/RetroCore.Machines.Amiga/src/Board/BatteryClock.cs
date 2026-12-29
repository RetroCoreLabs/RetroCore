//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Memory;
using RetroCore.Chips.MOS.Rtc.RTC72421;

namespace RetroCore.Machines.Amiga.Board
{
    // The battery clock of the A501 memory card, at $DC0000-$DCFFFF: an OKI MSM6242B, whose registers are
    // those of the RTC-72421. Address lines A2 to A5 pick the register and its four data lines are the low
    // half of the odd byte (A500/A2000 Technical Reference Manual, "Clock/Calendar Information"). Even
    // bytes do not reach the chip; there the bus looks further, as if no clock were fitted. The upper half
    // of an odd byte reads 0, and the year counts from 1900, so that its tens digit goes past 9 (not in the
    // Commodore manuals, which say to mask the upper half off).
    internal sealed class BatteryClock : IMemoryDevice
    {
        private const int RegisterShift = 2;

        public RTC72421 Chip { get; } = new RTC72421(null, "Battery clock") { YearFrom1900 = true };

        public string Name => "Battery clock";

        public string ChipType => nameof(BatteryClock);

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress => 0xDC0000;

        public uint EndAddress => 0xDCFFFF;

        public uint Size => EndAddress - StartAddress + 1;

        public ushort MemoryType { get; set; }

        public bool IsMappedAddress(uint address) =>
            (address & 1) != 0 && address >= StartAddress && address <= EndAddress;

        // The RESET line does not go to the clock: it keeps its time.
        public void Reset()
        {
        }

        public byte ReadByte(uint address) => Chip.Read((int)(address >> RegisterShift));

        public byte PeekByte(uint address) => ReadByte(address);

        public void WriteByte(uint address, byte value) => Chip.Write((int)(address >> RegisterShift), value);
    }
}
