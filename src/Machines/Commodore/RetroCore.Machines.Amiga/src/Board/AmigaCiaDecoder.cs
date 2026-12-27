//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Machines.Amiga.Board
{
    // The two 8520s in $A00000-$BFFFFF. Address line 12 low selects CIA-A, on the low half of the data
    // bus; line 13 low selects CIA-B, on the high half; both low selects both. Lines 11 to 8 give the
    // register. Amiga Hardware Reference Manual, appendix F; the decoding is the board's.
    internal sealed class AmigaCiaDecoder : IWordBusDevice
    {
        private readonly MOS6526 _ciaA;
        private readonly MOS6526 _ciaB;

        public AmigaCiaDecoder(MOS6526 ciaA, MOS6526 ciaB)
        {
            _ciaA = ciaA;
            _ciaB = ciaB;
            _ciaA.SetAddressRange(0, 15);
            _ciaB.SetAddressRange(0, 15);
        }

        public string Name => "CIA decoder";

        public string ChipType => nameof(AmigaCiaDecoder);

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress => 0xA00000;

        public uint EndAddress => 0xBFFFFF;

        public uint Size => EndAddress - StartAddress + 1;

        public ushort MemoryType { get; set; }

        public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

        // The machine resets the two chips.
        public void Reset()
        {
        }

        public ushort Read16(uint address, bool bigEndian)
        {
            uint register = Register(address);
            int high = SelectsB(address) ? _ciaB.ReadByte(register) : 0xFF;
            int low = SelectsA(address) ? _ciaA.ReadByte(register) : 0xFF;
            return (ushort)((high << 8) | low);
        }

        public void Write16(uint address, ushort value, bool bigEndian)
        {
            uint register = Register(address);
            if (SelectsA(address)) _ciaA.WriteByte(register, (byte)value);
            if (SelectsB(address)) _ciaB.WriteByte(register, (byte)(value >> 8));
        }

        // The select lines do not look at the byte half: a byte read of the wrong half still reads the
        // chip, and a byte write (on both halves of the bus) reaches it.
        public byte ReadByte(uint address)
        {
            ushort word = Read16(address, true);
            return (byte)((address & 1) == 0 ? word >> 8 : word);
        }

        public void WriteByte(uint address, byte value) => Write16(address, (ushort)((value << 8) | value), true);

        public byte PeekByte(uint address)
        {
            if ((address & 1) == 0) return SelectsB(address) ? _ciaB.PeekByte(Register(address)) : (byte)0xFF;
            return SelectsA(address) ? _ciaA.PeekByte(Register(address)) : (byte)0xFF;
        }

        private static bool SelectsA(uint address) => (address & 0x1000) == 0;

        private static bool SelectsB(uint address) => (address & 0x2000) == 0;

        private static uint Register(uint address) => (address >> 8) & 15;
    }
}
