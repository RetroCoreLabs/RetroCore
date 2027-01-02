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
    // The board tells that a program has written a register of CIA-A.
    internal delegate void CiaWritten();

    // The two 8520s in $A00000-$BFFFFF, or only in $BF0000-$BFFFFF where Gayle selects them. Address line 12 low selects CIA-A, on the low half of the data
    // bus; line 13 low selects CIA-B, on the high half; both low selects both. Lines 11 to 8 give the
    // register. Amiga Hardware Reference Manual, appendix F; the decoding is the board's.
    // Board logic, not a chip with a part number: no maker, part number or year is stated.
    // "CIAA is selected when A12 is low, A13 high; CIAB is selected when A12 is high, A13 low. CIAA communicates on data bits
    // 7-0, CIAB communicates on data bits 15-8", with A11 to A8 for the register: Amiga Hardware Reference Manual, third
    // edition, appendix F, "Hardware Connection Details", page 352.
    [Chip(0,
        Name = "CIA address decoder",
        Description = "Board logic that selects the two 8520 chips: address line 12 low for CIA-A on the low half of the data bus, line 13 low for CIA-B on the high half.")]
    internal sealed class AmigaCiaDecoder : IWordBusDevice
    {
        private readonly MOS6526 _ciaA;
        private readonly MOS6526 _ciaB;

        public AmigaCiaDecoder(MOS6526 ciaA, MOS6526 ciaB, uint start)
        {
            StartAddress = start;
            _ciaA = ciaA;
            _ciaB = ciaB;
            _ciaA.SetAddressRange(0, 15);
            _ciaB.SetAddressRange(0, 15);
        }

        public event CiaWritten? OnCiaAWritten;

        public string Name => "CIA decoder";

        public string ChipType => nameof(AmigaCiaDecoder);

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress { get; }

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
            if (SelectsA(address))
            {
                _ciaA.WriteByte(register, (byte)value);
                OnCiaAWritten?.Invoke();
            }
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
