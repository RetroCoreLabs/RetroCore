//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    // Chip memory as Agnus sees it: big-endian words at even addresses.
    internal sealed class ChipMemory
    {
        private readonly AmigaDataLines _lines;
        private readonly uint _pointerMask;
        private byte[] _ram = Array.Empty<byte>();
        private uint _mask;

        public ChipMemory(byte[] ram, uint addressMask, AmigaDataLines lines)
        {
            _lines = lines ?? throw new ArgumentNullException(nameof(lines));
            _pointerMask = addressMask & ~1u;
            Fit(ram);
        }

        // The address bits the pointer registers have. More memory than the real chip reaches gives them the
        // bits for it.
        public uint AddressMask { get; private set; }

        public void Fit(byte[] ram)
        {
            if (ram == null) throw new ArgumentNullException(nameof(ram));
            if (ram.Length == 0 || (ram.Length & (ram.Length - 1)) != 0) throw new ArgumentException("Chip memory must be a power of two in size.", nameof(ram));
            _ram = ram;
            _mask = (uint)(ram.Length - 1) & ~1u;
            AddressMask = _pointerMask | _mask;
        }

        public ushort Read(uint address)
        {
            uint a = address & _mask;
            ushort value = (ushort)((_ram[a] << 8) | _ram[a + 1]);
            _lines.Word = value;
            _lines.ChipHasSlot = true;
            return value;
        }

        // A fetch of 4 or 8 bytes, the first bit in bit 63. The memory gives whole longs: at an address in
        // the middle of one, its second word comes twice, and at the second long of a pair that long comes
        // twice. Without fullLong (FMODE value 2, two column addresses on 16 data lines) the first word
        // comes twice. (Not in the Commodore documents, which only ask for aligned data.)
        public ulong ReadWide(uint address, int bytes, bool fullLong)
        {
            uint first = Long(address, fullLong);
            uint second = bytes == 8 ? Long(address | 4, fullLong) : 0;
            _lines.Word = (ushort)(bytes == 8 ? second : first);
            _lines.ChipHasSlot = true;
            return ((ulong)first << 32) | second;
        }

        private uint Long(uint address, bool fullLong)
        {
            uint a = address & _mask & ~3u;
            if ((address & 2) != 0) return (uint)((_ram[a + 2] << 8) | _ram[a + 3]) * 0x10001;
            uint high = (uint)((_ram[a] << 8) | _ram[a + 1]);
            return fullLong ? (high << 16) | (uint)((_ram[a + 2] << 8) | _ram[a + 3]) : high * 0x10001;
        }

        public void Write(uint address, ushort value)
        {
            uint a = address & _mask;
            _ram[a] = (byte)(value >> 8);
            _ram[a + 1] = (byte)value;
            _lines.Word = value;
            _lines.ChipHasSlot = true;
        }

        // A pointer is two registers; writing one leaves the other half as it is.
        public uint WithHigh(uint pointer, ushort value) => (((uint)value << 16) | (pointer & 0xFFFF)) & AddressMask;

        public uint WithLow(uint pointer, ushort value) => ((pointer & 0xFFFF0000) | value) & AddressMask;

        public uint Add(uint pointer, int bytes) => (pointer + (uint)bytes) & AddressMask;

        // The step of a pointer after a fetch of 2, 4 or 8 bytes. In a wide fetch the address bits below its
        // width have an adder of their own that carries nothing upwards (not in the Commodore documents).
        public uint Step(uint pointer, int bytes, int modulo)
        {
            uint low = (uint)bytes - 1;
            uint high = (pointer & ~low) + (uint)bytes + ((uint)modulo & ~low);
            return (high | ((pointer + (uint)modulo) & low)) & AddressMask;
        }
    }
}
