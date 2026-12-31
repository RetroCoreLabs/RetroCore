//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Amiga.Expansion
{
    // The bytes a Zorro II card shows in the configuration area, offsets $00 to $3F. Each register is
    // two half-bytes on the top four data lines, at nn and nn + 2; all but register 00 are stored
    // inverted. Amiga Hardware Reference Manual, 3rd edition, appendix K, "Register Bit Assignments".
    // The lines no card drives read 0 here.
    internal static class AutoconfigIdentity
    {
        // Register 00, bits: 7-6 = Zorro II, 5 = add to the free memory, 4 = ROM vector valid,
        // 3 = the next card is on the same board, 2-0 = size.
        public const byte ZorroII = 0xC0;
        public const byte FreeMemory = 0x20;
        public const byte RomVector = 0x10;
        public const byte NextOnSameBoard = 0x08;

        // The maker number of Commodore, West Chester: 514 (libraries/configregs and the cards' pages).
        public const ushort Commodore = 0x0202;

        public const int Bytes = 0x40;

        public static byte[] Build(byte type, byte product, ushort maker, ushort romVector, uint serial = 0)
        {
            byte[] shown = new byte[Bytes];
            for (int register = 0; register < Bytes; register += 4) Store(shown, register, 0xFF);
            Store(shown, 0x00, type);
            Store(shown, 0x04, (byte)~product);
            Store(shown, 0x10, (byte)~(maker >> 8));
            Store(shown, 0x14, (byte)~maker);
            Store(shown, 0x18, (byte)~(serial >> 24));
            Store(shown, 0x1C, (byte)~(serial >> 16));
            Store(shown, 0x20, (byte)~(serial >> 8));
            Store(shown, 0x24, (byte)~serial);
            Store(shown, 0x28, (byte)~(romVector >> 8));
            Store(shown, 0x2C, (byte)~romVector);
            return shown;
        }

        // 64 KB is 1, 128 KB is 2 and so on; 8 MB is 0.
        public static byte SizeCode(int bytes)
        {
            for (int code = 0; code < 8; code++)
            {
                if (WindowBytes((byte)code) == bytes) return (byte)code;
            }
            throw new ArgumentOutOfRangeException(nameof(bytes), bytes, "A Zorro II card is 64 KB to 8 MB, a power of two.");
        }

        public static uint WindowBytes(byte type)
        {
            int code = type & 7;
            return code == 0 ? 0x800000u : 0x8000u << code;
        }

        // Register 00 back from its two half-bytes.
        public static byte TypeOf(byte[] shown) => (byte)(shown[0] | shown[2] >> 4);

        private static void Store(byte[] shown, int register, byte value)
        {
            shown[register] = (byte)(value & 0xF0);
            shown[register + 2] = (byte)(value << 4);
        }
    }
}
