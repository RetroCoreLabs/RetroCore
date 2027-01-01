//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    // The screen as text, for tests, tools and the command line.
    public abstract partial class Vic2Base
    {
        private const int TextRows = 25;
        private const int TextColumns = 40;

        // The screen codes 0 to 63 in the first character set of the C64.
        private const string ScreenCodes = "@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\u00A3]\u2191\u2190 !\"#$%&'()*+,-./0123456789:;<=>?";

        // CB11 in $D018. It chooses the second character set, with small letters, if the chip sees the ROM.
        private const int SecondCharacterSet = 0x02;

        /// <summary>
        /// Gives the characters on the screen as text. Nothing in the chip changes.
        /// </summary>
        /// <returns>
        /// 25 lines of 40 characters, with "?" for graphics characters; no lines in the bitmap modes.
        /// </returns>
        public string[] ReadTextScreen()
        {
            if ((Mode & Vic2GraphicsMode.Bmm) != 0)
            {
                return [];
            }
            bool smallLetters = (_registers[Vic2Register.VMCSB_mem_ptrs] & SecondCharacterSet) != 0;
            string[] lines = new string[TextRows];
            char[] line = new char[TextColumns];
            for (int row = 0; row < TextRows; row++)
            {
                for (int column = 0; column < TextColumns; column++)
                {
                    int address = _addresses.CharacterPointer((row * TextColumns) + column);
                    line[column] = CharacterOf(_lookInSecondHalf((ushort)address), smallLetters);
                }
                lines[row] = new string(line);
            }
            return lines;
        }

        // Bit 7 of a screen code only turns the colours round.
        private static char CharacterOf(int data, bool smallLetters)
        {
            const int Letters = 26;
            const int CapitalsOfSecondSet = 64;
            int code = data & 0x7F;
            bool isLetter = (code & 0x3F) is >= 1 and <= Letters;
            if (code >= CapitalsOfSecondSet)
            {
                return smallLetters && isLetter ? ScreenCodes[code - CapitalsOfSecondSet] : '?';
            }
            char character = ScreenCodes[code];
            return smallLetters && isLetter ? char.ToLowerInvariant(character) : character;
        }
    }
}
