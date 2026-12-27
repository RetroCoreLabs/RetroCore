//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Commodore.Agnus
{
    // Chip memory as Agnus sees it: big-endian words at even addresses.
    internal sealed class ChipMemory
    {
        private readonly byte[] _ram;
        private readonly uint _mask;

        public ChipMemory(byte[] ram, uint addressMask)
        {
            if (ram == null) throw new ArgumentNullException(nameof(ram));
            if (ram.Length == 0 || (ram.Length & (ram.Length - 1)) != 0) throw new ArgumentException("Chip memory must be a power of two in size.", nameof(ram));
            _ram = ram;
            AddressMask = addressMask & ~1u;
            _mask = (uint)(ram.Length - 1) & ~1u;
        }

        // The address bits the pointer registers have.
        public uint AddressMask { get; }

        public ushort Read(uint address)
        {
            uint a = address & _mask;
            return (ushort)((_ram[a] << 8) | _ram[a + 1]);
        }

        public void Write(uint address, ushort value)
        {
            uint a = address & _mask;
            _ram[a] = (byte)(value >> 8);
            _ram[a + 1] = (byte)value;
        }

        // A pointer is two registers; writing one leaves the other half as it is.
        public uint WithHigh(uint pointer, ushort value) => (((uint)value << 16) | (pointer & 0xFFFF)) & AddressMask;

        public uint WithLow(uint pointer, ushort value) => ((pointer & 0xFFFF0000) | value) & AddressMask;

        public uint Add(uint pointer, int bytes) => (pointer + (uint)bytes) & AddressMask;
    }
}
