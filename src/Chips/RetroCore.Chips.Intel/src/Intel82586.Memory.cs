//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   DS = Intel 82586 IEEE 802.3 Ethernet LAN Coprocessor, data sheet, order number 231246-007
//   RM = Intel 82586 Reference Manual, Advance Information, order number 210891-002
//

namespace RetroCore.Chips.Intel
{
    // The accesses to memory. A word has its low byte at the even address (RM 2.2).
    public sealed partial class Intel82586
    {
        private const uint AddressMask = 0x00FF_FFFF;

        private bool _byteBus;

        // Every descriptor is an offset from the base of the SCB (RM 2.2).
        private uint Address(ushort offset) => (_base + offset) & AddressMask;

        private ushort ReadWord(uint address)
        {
            // Without bus cycles nothing comes in; the chip stops before it uses the value.
            if (BusInhibited) return 0;
            // On a 16-bit bus every table starts at an even address (RM 3.1.2).
            if (!_byteBus || (address & 1) == 0) return DmaRead!(address & AddressMask & ~1u);
            return (ushort)(ReadByteFromMemory(address) | (ReadByteFromMemory(address + 1) << 8));
        }

        private void WriteWord(uint address, ushort value)
        {
            if (BusInhibited) return;
            if (!_byteBus || (address & 1) == 0)
            {
                DmaWrite!(address & AddressMask & ~1u, value);
                return;
            }

            WriteByteToMemory(address, (byte)value);
            WriteByteToMemory(address + 1, (byte)(value >> 8));
        }

        private uint ReadAddress(uint address) => ReadWord(address) | ((uint)(ReadWord(address + 2) & 0xFF) << 16);

        private byte ReadByteFromMemory(uint address)
        {
            if (BusInhibited) return 0;
            ushort word = DmaRead!(address & AddressMask & ~1u);
            return (byte)((address & 1) == 0 ? word : word >> 8);
        }

        // The bus here has whole words only, so the other half is read and put back.
        private void WriteByteToMemory(uint address, byte value)
        {
            if (BusInhibited) return;
            uint even = address & AddressMask & ~1u;
            ushort word = DmaRead!(even);
            word = (address & 1) == 0 ? (ushort)((word & 0xFF00) | value) : (ushort)((word & 0x00FF) | (value << 8));
            if (!BusInhibited) DmaWrite!(even, word);
        }

        private void ReadBytes(uint address, Span<byte> bytes)
        {
            if (!_byteBus) address &= ~1u;
            int i = 0;
            if ((address & 1) == 0)
            {
                for (; i + 1 < bytes.Length; i += 2)
                {
                    ushort word = ReadWord(address + (uint)i);
                    bytes[i] = (byte)word;
                    bytes[i + 1] = (byte)(word >> 8);
                }
            }

            for (; i < bytes.Length; i++) bytes[i] = ReadByteFromMemory(address + (uint)i);
        }

        private void WriteBytes(uint address, ReadOnlySpan<byte> bytes)
        {
            if (!_byteBus) address &= ~1u;
            int i = 0;
            if ((address & 1) == 0)
            {
                for (; i + 1 < bytes.Length; i += 2)
                {
                    WriteWord(address + (uint)i, (ushort)(bytes[i] | (bytes[i + 1] << 8)));
                }
            }

            for (; i < bytes.Length; i++)
            {
                // On a 16-bit bus an odd last byte goes out as a word; Intel calls the other half garbage
                // (RM 2.5.3), here it is 0.
                if (_byteBus) WriteByteToMemory(address + (uint)i, bytes[i]);
                else WriteWord(address + (uint)i, bytes[i]);
            }
        }
    }
}
