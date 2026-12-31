//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Amiga.Board
{
    // The registers of Fat Gary and RAMSEY in $DE0000-$DE7FFF (amiga-internals, chips/fat-gary and chips/ramsey). The
    // two lowest address bits pick the register: 0 to 2 are Fat Gary's, one bit each in bit 7; 3 is RAMSEY's, and there bits 7
    // and 6 tell control from version. The number of Fat Gary, one bit a read at $DE1002, is 0 here: it falls on register 2,
    // which the program has just written to 0.
    // Not here: the time an access to an empty address takes, and what the bits of RAMSEY do to the speed of the memory.
    [Chip(0,
        Name = "Fat Gary and RAMSEY",
        Description = "Registers of the bus control chip and the memory control chip of the Amiga 3000 and 4000",
        Manufacturer = "Commodore",
        PartNumber = "Fat Gary")]
    [ChipRegisterMap(typeof(FatGaryRegister))]
    internal sealed class FatGaryRegisters : IMemoryDevice
    {
        private const uint First = 0xDE0000;
        private const uint Last = 0xDE7FFF;
        private const byte Bit = 0x80;

        // What the version register of RAMSEY reads as: marked -04 in the Amiga 3000, -07 in the Amiga 4000.
        public const byte Ramsey4 = 0x0D;
        public const byte Ramsey7 = 0x0F;

        private readonly byte _ramseyVersion;

        // TIMEOUT, TOENB* and COLDSTART.
        private readonly byte[] _bits = new byte[3];
        private byte _ramseyControl;

        public FatGaryRegisters(byte ramseyVersion)
        {
            _ramseyVersion = ramseyVersion;
            PowerOn();
        }

        public string Name => "Fat Gary and RAMSEY";

        public string ChipType => nameof(FatGaryRegisters);

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress => First;

        public uint EndAddress => Last;

        public uint Size => Last - First + 1;

        public ushort MemoryType { get; set; }

        // An access to an empty address ends in a bus error. The Commodore text gives this to the other bit; the page of Fat Gary
        // tells why it is this one here.
        public bool EmptyIsBusError => _bits[1] != 0;

        public bool IsMappedAddress(uint address) => address >= First && address <= Last;

        // The RESET line changes nothing here.
        public void Reset()
        {
        }

        public void PowerOn()
        {
            _bits[0] = 0;
            _bits[1] = 0;
            _bits[2] = Bit;
            _ramseyControl = 0;
        }

        public byte ReadByte(uint address)
        {
            uint register = address & 3;
            if (register != 3) return (byte)(_bits[register] | 0x7F);
            return (address & 0xC0) switch
            {
                0x00 => _ramseyControl,
                0x40 => _ramseyVersion,
                _ => 0xFF,
            };
        }

        public byte PeekByte(uint address) => ReadByte(address);

        public void WriteByte(uint address, byte value)
        {
            uint register = address & 3;
            if (register != 3) _bits[register] = (byte)(value & Bit);
            else if ((address & 0xC0) == 0) _ramseyControl = value;
        }
    }
}
