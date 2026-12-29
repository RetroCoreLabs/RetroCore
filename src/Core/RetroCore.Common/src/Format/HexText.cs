//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Common.Format
{
    // What the text formats have in common: lines, and bytes written as two hexadecimal digits.
    internal static class HexText
    {
        // The next line without the blanks around it. "rest" becomes what follows it.
        public static ReadOnlySpan<byte> NextLine(ref ReadOnlySpan<byte> rest)
        {
            int end = rest.IndexOf((byte)'\n');
            ReadOnlySpan<byte> line = end < 0 ? rest : rest.Slice(0, end);
            rest = end < 0 ? default : rest.Slice(end + 1);
            return line.Trim(" \t\r"u8);
        }

        // Two hexadecimal digits at "offset". False when they are not there or not digits.
        public static bool TryByte(ReadOnlySpan<byte> text, int offset, out byte value)
        {
            value = 0;
            if (offset + 1 >= text.Length) return false;
            int high = Digit(text[offset]);
            int low = Digit(text[offset + 1]);
            if (high < 0 || low < 0) return false;
            value = (byte)((high << 4) | low);
            return true;
        }

        private static int Digit(byte c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            return -1;
        }
    }
}
