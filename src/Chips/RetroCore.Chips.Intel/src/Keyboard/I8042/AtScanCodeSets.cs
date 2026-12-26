//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Intel.Keyboard.I8042
{
    /// <summary>
    /// The AT keyboard's three scan code sets and the 8042's set 2 to set 1 translation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A key reaches the keyboard model as the set 1 code of that key (with its E0 prefix
    /// where set 1 has one): that is the shared key path every PC machine already uses
    /// (PcScanCodeSet1). The keyboard turns it into the bytes of the set it is in.
    /// </para>
    /// <para>
    /// Sources. The translation table is the IBM AT keyboard controller ROM 1503033, table at
    /// $0300 (128 entries), with the two remaps before it at ROM 0187-0195 (83 to 02, 84 to
    /// 7F) and the F0 break-prefix handling at ROM 01B4-01BA (A. Tarpai's commented
    /// disassembly, pcjs.org machines/pcx86/ibm/keyboard/8042_1503033.TXT). Set 2 is the
    /// inverse of that table, which is what makes "set 2 through the translation" equal set
    /// 1. Set 3 and its default key types are the IBM PC AT Technical Reference 6183355
    /// (March 1986), "Scan Code Tables (Set 3)", pages 4-58 to 4-60, matched to set 1
    /// through the key numbers of "Scan Code Tables (Set 1)", pages 4-49 to 4-52.
    /// </para>
    /// </remarks>
    internal static class AtScanCodeSets
    {
        /// <summary>The set 2 and set 3 break-code prefix.</summary>
        public const byte BreakPrefix = 0xF0;

        /// <summary>Set 3 key type: typematic only, no break code (6183355, page 4-43).</summary>
        public const byte TypeTypematic = 0;

        /// <summary>Set 3 key type: make and break, not typematic.</summary>
        public const byte TypeMakeBreak = 1;

        /// <summary>Set 3 key type: make only.</summary>
        public const byte TypeMake = 2;

        /// <summary>Set 3 key type: typematic, make and break.</summary>
        public const byte TypeTypematicMakeBreak = 3;

        // ROM 1503033 $0300: the set 1 code for each set 2 code 00-7F.
        private static readonly byte[] Set2ToSet1 =
        {
            0xFF, 0x43, 0x41, 0x3F, 0x3D, 0x3B, 0x3C, 0x58, 0x64, 0x44, 0x42, 0x40, 0x3E, 0x0F, 0x29, 0x59,
            0x65, 0x38, 0x2A, 0x70, 0x1D, 0x10, 0x02, 0x5A, 0x66, 0x71, 0x2C, 0x1F, 0x1E, 0x11, 0x03, 0x5B,
            0x67, 0x2E, 0x2D, 0x20, 0x12, 0x05, 0x04, 0x5C, 0x68, 0x39, 0x2F, 0x21, 0x14, 0x13, 0x06, 0x5D,
            0x69, 0x31, 0x30, 0x23, 0x22, 0x15, 0x07, 0x5E, 0x6A, 0x72, 0x32, 0x24, 0x16, 0x08, 0x09, 0x5F,
            0x6B, 0x33, 0x25, 0x17, 0x18, 0x0B, 0x0A, 0x60, 0x6C, 0x34, 0x35, 0x26, 0x27, 0x19, 0x0C, 0x61,
            0x6D, 0x73, 0x28, 0x74, 0x1A, 0x0D, 0x62, 0x6E, 0x3A, 0x36, 0x1C, 0x1B, 0x75, 0x2B, 0x63, 0x76,
            0x55, 0x56, 0x77, 0x78, 0x79, 0x7A, 0x0E, 0x7B, 0x7C, 0x4F, 0x7D, 0x4B, 0x47, 0x7E, 0x7F, 0x6F,
            0x52, 0x53, 0x50, 0x4C, 0x4D, 0x48, 0x01, 0x45, 0x57, 0x4E, 0x51, 0x4A, 0x37, 0x49, 0x46, 0x54,
        };

        // Set 1 code (00-7F) -> set 2 code, the inverse of Set2ToSet1. Built once.
        private static readonly byte[] Set1ToSet2 = BuildSet1ToSet2();

        // Set 1 code (no E0) -> set 3 code; 0 = no such key. 6183355 pages 4-49 to 4-60.
        private static readonly byte[] Set1ToSet3 = BuildSet1ToSet3(false);

        // Set 1 code after E0 -> set 3 code; 0 = no such key.
        private static readonly byte[] Set1E0ToSet3 = BuildSet1ToSet3(true);

        /// <summary>
        /// The 8042's translation of one byte from the keyboard (ROM 0187-01BA).
        /// </summary>
        /// <param name="value">The byte the keyboard sent.</param>
        /// <param name="breakPending">The controller's "F0 seen" flag (RAM 2D); updated.</param>
        /// <param name="output">The byte for the host.</param>
        /// <returns><see langword="false"/> when nothing goes to the host (the F0 prefix).</returns>
        public static bool Translate(byte value, ref bool breakPending, out byte output)
        {
            // ROM 0187-0195: 83 (the F7 key) becomes 02 and 84 (SysRq) becomes 7F before the
            // table, so both fall into the 7-bit table.
            if (value == 0x83) value = 0x02;
            else if (value == 0x84) value = 0x7F;
            if ((value & 0x80) != 0)
            {
                // ROM 01B4-01BA: F0 sets the break flag and sends nothing; any other byte at
                // or above 80 (ACK, BAT, E0, E1, Resend, the ID byte AB) goes out as it is.
                if (value == BreakPrefix)
                {
                    breakPending = true;
                    output = 0;
                    return false;
                }
                output = value;
                return true;
            }
            // ROM 01A9-01B1: the table, OR the break bit, clear the flag.
            output = (byte)(Set2ToSet1[value] | (breakPending ? 0x80 : 0x00));
            breakPending = false;
            return true;
        }

        /// <summary>The default set 3 key type of every set 3 code (6183355, pages 4-58 to 4-60).</summary>
        /// <param name="types">256 entries, indexed by set 3 code.</param>
        public static void SetDefaultTypes(Span<byte> types)
        {
            for (int i = 0; i < types.Length; i++) types[i] = TypeTypematic;
            // Make/Break: Caps Lock, both Shifts, left Ctrl, left Alt (keys 30, 44, 57, 58, 60).
            ReadOnlySpan<byte> makeBreak = stackalloc byte[] { 0x14, 0x12, 0x59, 0x11, 0x19 };
            for (int i = 0; i < makeBreak.Length; i++) types[makeBreak[i]] = TypeMakeBreak;
            // Make only: right Alt, right Ctrl, Insert, Home, End, Page Up, Page Down, Num
            // Lock, the keypad but '+', keypad Enter, Esc, F1-F12, Print Screen, Scroll Lock
            // and Pause (keys 62, 64, 75, 80, 81, 85, 86, 90-105, 108, 110, 112-126).
            ReadOnlySpan<byte> makeOnly = stackalloc byte[]
            {
                0x39, 0x58, 0x67, 0x6E, 0x65, 0x6F, 0x6D, 0x76, 0x6C, 0x6B, 0x69, 0x77, 0x75, 0x73,
                0x72, 0x70, 0x7E, 0x7D, 0x74, 0x7A, 0x71, 0x84, 0x79, 0x08, 0x07, 0x0F, 0x17, 0x1F,
                0x27, 0x2F, 0x37, 0x3F, 0x47, 0x4F, 0x56, 0x5E, 0x57, 0x5F, 0x62,
            };
            for (int i = 0; i < makeOnly.Length; i++) types[makeOnly[i]] = TypeMake;
        }

        /// <summary>
        /// Turn one keystroke given as set 1 bytes into the bytes the keyboard sends in
        /// <paramref name="scanSet"/>.
        /// </summary>
        /// <param name="set1">The keystroke as set 1 bytes (E0 / E1 prefixes included).</param>
        /// <param name="scanSet">1, 2 or 3.</param>
        /// <param name="types">The set 3 key types, indexed by set 3 code.</param>
        /// <param name="output">Room for the bytes; 3 bytes per input byte is enough.</param>
        /// <returns>The number of bytes written.</returns>
        public static int Convert(ReadOnlySpan<byte> set1, int scanSet, ReadOnlySpan<byte> types, Span<byte> output)
        {
            int n = 0;
            if (scanSet == 1)
            {
                for (int i = 0; i < set1.Length; i++) output[n++] = set1[i];
                return n;
            }
            if (scanSet == 2)
            {
                // Set 2: the prefixes stay, each code is the set 2 code and a break is F0
                // followed by the make code (6183355, page 4-54).
                for (int i = 0; i < set1.Length; i++)
                {
                    byte b = set1[i];
                    if (b == 0xE0 || b == 0xE1)
                    {
                        output[n++] = b;
                        continue;
                    }
                    if ((b & 0x80) != 0) output[n++] = BreakPrefix;
                    output[n++] = Set1ToSet2[b & 0x7F];
                }
                return n;
            }

            // Set 3: one code per key, no prefixes, no artificial Shift codes; the break is
            // F0 + make and is sent only for a key whose type has a break (page 4-58).
            bool extended = false;
            for (int i = 0; i < set1.Length; i++)
            {
                byte b = set1[i];
                if (b == 0xE1)
                {
                    // Pause: E1 1D 45 is the press, E1 9D C5 the release (page 4-52).
                    bool release = i + 1 < set1.Length && (set1[i + 1] & 0x80) != 0;
                    i += 2;
                    n = EmitSet3(0x62, release, types, output, n);
                    continue;
                }
                if (b == 0xE0)
                {
                    extended = true;
                    continue;
                }
                int code = b & 0x7F;
                bool isBreak = (b & 0x80) != 0;
                if (extended && (code == 0x2A || code == 0x36))
                {
                    // The artificial Shift codes set 1 puts round the gray keys.
                    extended = false;
                    continue;
                }
                byte s3 = extended ? Set1E0ToSet3[code] : Set1ToSet3[code];
                extended = false;
                if (s3 == 0) continue;
                n = EmitSet3(s3, isBreak, types, output, n);
            }
            return n;
        }

        // The overrun code: FF in set 1, 00 in sets 2 and 3 (page 4-48).
        public static byte OverrunCode(int scanSet) => scanSet == 1 ? (byte)0xFF : (byte)0x00;

        private static int EmitSet3(byte s3, bool isBreak, ReadOnlySpan<byte> types, Span<byte> output, int n)
        {
            if (!isBreak)
            {
                output[n++] = s3;
                return n;
            }
            byte type = types[s3];
            if (type == TypeMakeBreak || type == TypeTypematicMakeBreak)
            {
                output[n++] = BreakPrefix;
                output[n++] = s3;
            }
            return n;
        }

        private static byte[] BuildSet1ToSet2()
        {
            byte[] map = new byte[128];
            for (int i = 0; i < Set2ToSet1.Length; i++)
            {
                byte s1 = Set2ToSet1[i];
                if (s1 < 0x80) map[s1] = (byte)i;
            }
            // ROM 0187-0195 again: the set 2 code of F7 is 83 and of SysRq 84; the ROM moves
            // them to table slots 02 and 7F, so the inverse of those slots is 83 and 84.
            map[0x41] = 0x83;
            map[0x54] = 0x84;
            return map;
        }

        // Set 1 code -> set 3 code, through the key numbers of pages 4-49 to 4-60.
        private static byte[] BuildSet1ToSet3(bool extended)
        {
            byte[] map = new byte[128];
            if (extended)
            {
                map[0x1C] = 0x79;   // key 108, keypad Enter
                map[0x1D] = 0x58;   // key 64, right Ctrl
                map[0x35] = 0x77;   // key 95, keypad /
                map[0x37] = 0x57;   // key 124, Print Screen
                map[0x38] = 0x39;   // key 62, right Alt
                map[0x47] = 0x6E;   // key 80, Home
                map[0x48] = 0x63;   // key 83, Up
                map[0x49] = 0x6F;   // key 85, Page Up
                map[0x4B] = 0x61;   // key 79, Left
                map[0x4D] = 0x6A;   // key 89, Right
                map[0x4F] = 0x65;   // key 81, End
                map[0x50] = 0x60;   // key 84, Down
                map[0x51] = 0x6D;   // key 86, Page Down
                map[0x52] = 0x67;   // key 75, Insert
                map[0x53] = 0x64;   // key 76, Delete
                return map;
            }
            map[0x01] = 0x08;   // key 110, Esc
            // Keys 2-13: 1 2 3 4 5 6 7 8 9 0 - =
            ReadOnlySpan<byte> row1 = stackalloc byte[] { 0x16, 0x1E, 0x26, 0x25, 0x2E, 0x36, 0x3D, 0x3E, 0x46, 0x45, 0x4E, 0x55 };
            for (int i = 0; i < row1.Length; i++) map[0x02 + i] = row1[i];
            map[0x0E] = 0x66;   // key 15, Backspace
            map[0x0F] = 0x0D;   // key 16, Tab
            // Keys 17-28: Q W E R T Y U I O P [ ]
            ReadOnlySpan<byte> row2 = stackalloc byte[] { 0x15, 0x1D, 0x24, 0x2D, 0x2C, 0x35, 0x3C, 0x43, 0x44, 0x4D, 0x54, 0x5B };
            for (int i = 0; i < row2.Length; i++) map[0x10 + i] = row2[i];
            map[0x1C] = 0x5A;   // key 43, Enter
            map[0x1D] = 0x11;   // key 58, left Ctrl
            // Keys 31-41: A S D F G H J K L ; '
            ReadOnlySpan<byte> row3 = stackalloc byte[] { 0x1C, 0x1B, 0x23, 0x2B, 0x34, 0x33, 0x3B, 0x42, 0x4B, 0x4C, 0x52 };
            for (int i = 0; i < row3.Length; i++) map[0x1E + i] = row3[i];
            map[0x29] = 0x0E;   // key 1, `
            map[0x2A] = 0x12;   // key 44, left Shift
            map[0x2B] = 0x5C;   // key 29, \ (101-key)
            // Keys 46-55: Z X C V B N M , . /
            ReadOnlySpan<byte> row4 = stackalloc byte[] { 0x1A, 0x22, 0x21, 0x2A, 0x32, 0x31, 0x3A, 0x41, 0x49, 0x4A };
            for (int i = 0; i < row4.Length; i++) map[0x2C + i] = row4[i];
            map[0x36] = 0x59;   // key 57, right Shift
            map[0x37] = 0x7E;   // key 100, keypad *
            map[0x38] = 0x19;   // key 60, left Alt
            map[0x39] = 0x29;   // key 61, Space
            map[0x3A] = 0x14;   // key 30, Caps Lock
            // Keys 112-121: F1-F10
            ReadOnlySpan<byte> fkeys = stackalloc byte[] { 0x07, 0x0F, 0x17, 0x1F, 0x27, 0x2F, 0x37, 0x3F, 0x47, 0x4F };
            for (int i = 0; i < fkeys.Length; i++) map[0x3B + i] = fkeys[i];
            map[0x45] = 0x76;   // key 90, Num Lock
            map[0x46] = 0x5F;   // key 125, Scroll Lock
            map[0x47] = 0x6C;   // key 91, keypad 7
            map[0x48] = 0x75;   // key 96, keypad 8
            // Key 101, keypad 9: 7D. The scan of page 4-60 reads "70", which is keypad 0's
            // code (key 99), so that scan is damaged there. Second source: Vetra Systems'
            // "PS/2 PC Keyboard Scan Sets Translation Table" (vetra.com/scancodes.html) lists
            // key 101 "49/C9 7D/F0 7D 7D/F0 7D Keypad 9" (set 1, set 2, set 3). Its set 2
            // code agrees with the 8042 ROM table, whose entry 7D is 49.
            map[0x49] = 0x7D;
            map[0x4A] = 0x84;   // key 105, keypad -
            map[0x4B] = 0x6B;   // key 92, keypad 4
            map[0x4C] = 0x73;   // key 97, keypad 5
            map[0x4D] = 0x74;   // key 102, keypad 6
            map[0x4E] = 0x7C;   // key 106, keypad +
            map[0x4F] = 0x69;   // key 93, keypad 1
            map[0x50] = 0x72;   // key 98, keypad 2
            map[0x51] = 0x7A;   // key 103, keypad 3
            map[0x52] = 0x70;   // key 99, keypad 0
            map[0x53] = 0x71;   // key 104, keypad .
            map[0x56] = 0x13;   // key 45, the 102-key keyboard's extra key
            map[0x57] = 0x56;   // key 122, F11
            map[0x58] = 0x5E;   // key 123, F12
            return map;
        }
    }
}
