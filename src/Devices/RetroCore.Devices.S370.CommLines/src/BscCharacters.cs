//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// The data-link control characters of binary synchronous communication in EBCDIC. Sources:
    /// General Information - Binary Synchronous Communications GA27-3004-2 Figure 2 (EBCDIC
    /// character assignments) and Figure 6 (character conversion chart); IBM 2780 Component
    /// Description GA27-3005-3 Figures 21 and 22 (the second characters of ACK 0, ACK 1 and RVI).
    /// </summary>
    public static class BscCharacters
    {
        /// <summary>SOH, start of heading.</summary>
        public const byte Soh = 0x01;

        /// <summary>STX, start of text.</summary>
        public const byte Stx = 0x02;

        /// <summary>ETX, end of text.</summary>
        public const byte Etx = 0x03;

        /// <summary>DLE, data-link escape.</summary>
        public const byte Dle = 0x10;

        /// <summary>EM, end of media (GA27-3004-2 Figure 2; the 2780 ends a short card record with it, GA27-3005-3 page 32).</summary>
        public const byte Em = 0x19;

        /// <summary>IRS, interchange record separator (GA27-3004-2 Figure 2).</summary>
        public const byte Irs = 0x1E;

        /// <summary>ITB, end of intermediate transmission block: IUS in the EBCDIC chart (GA27-3004-2 page 12).</summary>
        public const byte Itb = 0x1F;

        /// <summary>ETB, end of transmission block (EOB in the EBCDIC chart).</summary>
        public const byte Etb = 0x26;

        /// <summary>ESC, escape (the 2780's component selection, GA27-3005-3 page 31).</summary>
        public const byte Esc = 0x27;

        /// <summary>ENQ, enquiry.</summary>
        public const byte Enq = 0x2D;

        /// <summary>SYN, synchronous idle.</summary>
        public const byte Syn = 0x32;

        /// <summary>EOT, end of transmission.</summary>
        public const byte Eot = 0x37;

        /// <summary>NAK, negative acknowledgment.</summary>
        public const byte Nak = 0x3D;

        /// <summary>The second character of ACK 0 (DLE X'70'), the even positive reply.</summary>
        public const byte Ack0Second = 0x70;

        /// <summary>The second character of ACK 1 (DLE X'61'), the odd positive reply.</summary>
        public const byte Ack1Second = 0x61;

        /// <summary>The second character of WACK (DLE X'6B', "DLE ,").</summary>
        public const byte WackSecond = 0x6B;

        /// <summary>The second character of RVI (DLE X'7C', "DLE @").</summary>
        public const byte RviSecond = 0x7C;

        /// <summary>The pad: all one bits (GA27-2703-2 page 49).</summary>
        public const byte Pad = 0xFF;

        /// <summary>
        /// Whether a character is a valid trailing pad: the receiver checks only the first four
        /// bits that arrive (GA27-2703-2 page 49 note, "xxxx 1111"; GA27-3004-2 page 10). Bit 7 of
        /// the byte arrives first, so these are bits 4-7, the low-order four bits.
        /// </summary>
        /// <param name="character">The character received.</param>
        /// <returns>True for a valid pad.</returns>
        public static bool IsValidPad(byte character) => (character & 0x0F) == 0x0F;

        /// <summary>Whether a character after DLE makes a DLE-stick reply: ACK 0, ACK 1, WACK or RVI (GA27-2703-2 page 49.1).</summary>
        /// <param name="second">The character after DLE.</param>
        /// <returns>True for a reply sequence.</returns>
        public static bool IsStick(byte second) => second == Ack0Second || second == Ack1Second || second == WackSecond || second == RviSecond;
    }
}
