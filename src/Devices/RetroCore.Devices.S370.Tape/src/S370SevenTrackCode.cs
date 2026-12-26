//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.Tape
{
    /// <summary>
    /// The seven-track translator, the data converter and the parity rule of the seven-track
    /// feature.
    /// </summary>
    /// <remarks>
    /// <para>
    /// GA32-0021-1 page 16 says the 3803 Model 2 seven-track feature "contains both the data
    /// translator and data converter for seven-track operations. Their operation is similar to
    /// that of the 3803 Model 1 with the seven-track feature", and gives no table of its own.
    /// The tables here are therefore taken from the 2400/2803/2804 component description
    /// A22-6866-4: Figure 18 page 17 (EBCDIC to collating number), Figure 20 page 19
    /// (collating number to BCD tape code), the notes on page 18 (translator off, substitute
    /// blank) and pages 18-20 with Figure 22 (data converter). Read from the page images.
    /// </para>
    /// <para>
    /// A tape character is kept as one byte: bits 2-7 (0x3F) are B A 8 4 2 1 and bit 1 (0x40)
    /// is the C (parity) bit as recorded. CHOSEN: that is how a seven-track block is held in
    /// the AWS image; the manuals do not describe an image format.
    /// </para>
    /// </remarks>
    public static class S370SevenTrackCode
    {
        /// <summary>The C (check) bit of a tape character as held in the image.</summary>
        public const byte CBit = 0x40;

        /// <summary>The BCD substitute blank, C-A (A22-6866-4 Figure 20 note ***).</summary>
        public const byte SubstituteBlank = 0x10;

        // A22-6866-4 Figure 18: EBCDIC code -> collating number (-1 = not on the chart).
        private static readonly sbyte[] CollatingOfEbcdic = BuildCollating();

        // A22-6866-4 Figure 20: collating number 00-63 -> B A 8 4 2 1.
        private static readonly byte[] BcdOfCollating =
        {
            0x00, 0x3B, 0x3C, 0x3D, 0x3E, 0x3F, 0x30, 0x2B, 0x2C, 0x2D, // 00-09
            0x2E, 0x2F, 0x20, 0x11, 0x1B, 0x1C, 0x1D, 0x1E, 0x1F, 0x10, // 10-19
            0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x3A, 0x31, 0x32, 0x33, 0x34, // 20-29
            0x35, 0x36, 0x37, 0x38, 0x39, 0x2A, 0x21, 0x22, 0x23, 0x24, // 30-39
            0x25, 0x26, 0x27, 0x28, 0x29, 0x1A, 0x12, 0x13, 0x14, 0x15, // 40-49
            0x16, 0x17, 0x18, 0x19, 0x0A, 0x01, 0x02, 0x03, 0x04, 0x05, // 50-59
            0x06, 0x07, 0x08, 0x09,                                     // 60-63
        };

        // Reverse of the two tables: B A 8 4 2 1 -> EBCDIC.
        private static readonly byte[] EbcdicOfBcd = BuildReverse();

        /// <summary>Whether the translator can write <paramref name="ebcdic"/> (it is on Figure 18).</summary>
        /// <param name="ebcdic">The storage byte.</param>
        /// <returns>True when the chart gives a collating number for it.</returns>
        public static bool IsTranslatable(byte ebcdic) => CollatingOfEbcdic[ebcdic] >= 0;

        /// <summary>The six data bits the translator writes for an EBCDIC byte (Figures 18 and 20).</summary>
        /// <param name="ebcdic">A byte for which <see cref="IsTranslatable"/> is true.</param>
        /// <returns>B A 8 4 2 1 in bits 2-7.</returns>
        public static byte ToBcd(byte ebcdic)
        {
            int c = CollatingOfEbcdic[ebcdic];
            if (c < 0) throw new ArgumentOutOfRangeException(nameof(ebcdic), "X'" + ebcdic.ToString("X2") + "' is not on A22-6866-4 Figure 18.");
            return BcdOfCollating[c];
        }

        /// <summary>The EBCDIC byte the translator sends for six data bits read from tape.</summary>
        /// <param name="bcd">B A 8 4 2 1 in bits 2-7.</param>
        /// <param name="evenParity">True in even parity: the substitute blank then reads as collating 00 (Figure 18 note 6).</param>
        /// <returns>The EBCDIC byte.</returns>
        public static byte FromBcd(byte bcd, bool evenParity)
        {
            bcd &= 0x3F;
            if (evenParity && bcd == SubstituteBlank) return 0x40;
            return EbcdicOfBcd[bcd];
        }

        /// <summary>The C bit that makes a character odd or even parity (GA32-0021-1 page 11).</summary>
        /// <param name="data">B A 8 4 2 1 in bits 2-7.</param>
        /// <param name="evenParity">True for even parity.</param>
        /// <returns>The character with its C bit set as recorded.</returns>
        public static byte WithParity(byte data, bool evenParity)
        {
            data &= 0x3F;
            bool odd = (Ones(data) & 1) == 1;
            bool needC = evenParity ? odd : !odd;
            return needC ? (byte)(data | CBit) : data;
        }

        /// <summary>Whether a recorded character has the parity the mode asks for.</summary>
        /// <param name="character">The character as held in the image, C bit in 0x40.</param>
        /// <param name="evenParity">True for even parity.</param>
        /// <returns>True when the parity is right.</returns>
        public static bool ParityGood(byte character, bool evenParity)
        {
            bool odd = (Ones((byte)(character & 0x7F)) & 1) == 1;
            return evenParity ? !odd : odd;
        }

        /// <summary>
        /// Converter write: three storage bytes become four tape characters; a last one byte
        /// becomes two characters (8421 of the second zero), a last two bytes three characters
        /// (bits 2 and 1 of the third zero). A22-6866-4 pages 18-20, Figure 22.
        /// </summary>
        /// <param name="bytes">The storage bytes.</param>
        /// <param name="count">How many to convert.</param>
        /// <returns>The six-bit data of each character, without C bits.</returns>
        public static byte[] ConvertForWrite(byte[] bytes, int count)
        {
            int groups = count / 3;
            int rest = count % 3;
            byte[] chars = new byte[(groups * 4) + (rest == 0 ? 0 : rest + 1)];
            int o = 0;
            int i = 0;
            for (int g = 0; g < groups; g++, i += 3)
            {
                int v = (bytes[i] << 16) | (bytes[i + 1] << 8) | bytes[i + 2];
                chars[o++] = (byte)((v >> 18) & 0x3F);
                chars[o++] = (byte)((v >> 12) & 0x3F);
                chars[o++] = (byte)((v >> 6) & 0x3F);
                chars[o++] = (byte)(v & 0x3F);
            }

            if (rest == 1)
            {
                chars[o++] = (byte)(bytes[i] >> 2);
                chars[o] = (byte)((bytes[i] & 0x03) << 4);
            }
            else if (rest == 2)
            {
                int v = (bytes[i] << 8) | bytes[i + 1];
                chars[o++] = (byte)((v >> 10) & 0x3F);
                chars[o++] = (byte)((v >> 4) & 0x3F);
                chars[o] = (byte)((v & 0x0F) << 2);
            }

            return chars;
        }

        /// <summary>
        /// Converter read: four tape characters become three storage bytes; the last one, two or
        /// three characters follow A22-6866-4 page 20 and GA32-0021-1 page 40 (Data Converter Check).
        /// </summary>
        /// <param name="chars">The characters, C bits ignored.</param>
        /// <param name="check">True when Data Converter Check is set.</param>
        /// <returns>The storage bytes.</returns>
        public static byte[] ConvertForRead(byte[] chars, out bool check)
        {
            int n = chars.Length;
            int groups = n / 4;
            int rest = n % 4;
            check = false;
            byte[] tail = Array.Empty<byte>();
            if (rest == 1)
            {
                // One character -> one byte, bits 6 and 7 zero; unit check and DCC.
                tail = new[] { (byte)((chars[n - 1] & 0x3F) << 2) };
                check = true;
            }
            else if (rest == 2)
            {
                int a = chars[n - 2] & 0x3F;
                int b = chars[n - 1] & 0x3F;
                byte first = (byte)((a << 2) | (b >> 4));
                if ((b & 0x0F) == 0)
                {
                    tail = new[] { first };
                }
                else
                {
                    // Two bytes, bits 4-7 of the second zero; unit check and DCC.
                    tail = new[] { first, (byte)((b & 0x0F) << 4) };
                    check = true;
                }
            }
            else if (rest == 3)
            {
                int a = chars[n - 3] & 0x3F;
                int b = chars[n - 2] & 0x3F;
                int c = chars[n - 1] & 0x3F;
                byte first = (byte)((a << 2) | (b >> 4));
                byte second = (byte)(((b & 0x0F) << 4) | (c >> 2));
                if ((c & 0x03) == 0)
                {
                    tail = new[] { first, second };
                }
                else
                {
                    // Three bytes, bits 2-7 of the third zero; unit check and DCC.
                    tail = new[] { first, second, (byte)((c & 0x03) << 6) };
                    check = true;
                }
            }

            byte[] bytes = new byte[(groups * 3) + tail.Length];
            int o = 0;
            for (int g = 0; g < groups; g++)
            {
                int i = g * 4;
                int v = ((chars[i] & 0x3F) << 18) | ((chars[i + 1] & 0x3F) << 12) | ((chars[i + 2] & 0x3F) << 6) | (chars[i + 3] & 0x3F);
                bytes[o++] = (byte)(v >> 16);
                bytes[o++] = (byte)(v >> 8);
                bytes[o++] = (byte)v;
            }

            Array.Copy(tail, 0, bytes, o, tail.Length);
            return bytes;
        }

        private static int Ones(byte v)
        {
            int n = 0;
            for (int b = v; b != 0; b >>= 1) n += b & 1;
            return n;
        }

        private static sbyte[] BuildCollating()
        {
            sbyte[] t = new sbyte[256];
            for (int i = 0; i < 256; i++) t[i] = -1;

            // Figure 18, columns 4-7.
            t[0x40] = 0; t[0x50] = 6; t[0x60] = 12; t[0x61] = 13; t[0x7A] = 19;
            t[0x4B] = 1; t[0x5B] = 7; t[0x6B] = 14; t[0x7B] = 20;
            t[0x4C] = 2; t[0x5C] = 8; t[0x6C] = 15; t[0x7C] = 21;
            t[0x4D] = 3; t[0x5D] = 9; t[0x6D] = 16; t[0x7D] = 22;
            t[0x4E] = 4; t[0x5E] = 10; t[0x6E] = 17; t[0x7E] = 23;
            t[0x4F] = 5; t[0x5F] = 11; t[0x6F] = 18; t[0x7F] = 24;

            // Figure 18, columns C-F.
            t[0xC0] = 25; t[0xD0] = 35; t[0xE0] = 45; t[0xF0] = 54;
            for (int i = 1; i <= 9; i++)
            {
                t[0xC0 + i] = (sbyte)(25 + i);
                t[0xD0 + i] = (sbyte)(35 + i);
                t[0xF0 + i] = (sbyte)(54 + i);
            }

            for (int i = 2; i <= 9; i++) t[0xE0 + i] = (sbyte)(44 + i);
            return t;
        }

        private static byte[] BuildReverse()
        {
            byte[] bcdToEbcdic = new byte[64];
            bool[] seen = new bool[64];
            for (int e = 0; e < 256; e++)
            {
                int c = CollatingOfEbcdic[e];
                if (c < 0) continue;
                int bcd = BcdOfCollating[c];
                if (seen[bcd]) throw new InvalidOperationException("Seven-track table: two codes give BCD " + bcd.ToString("X2") + ".");
                seen[bcd] = true;
                bcdToEbcdic[bcd] = (byte)e;
            }

            for (int i = 0; i < 64; i++)
            {
                if (!seen[i]) throw new InvalidOperationException("Seven-track table: BCD " + i.ToString("X2") + " has no code.");
            }

            return bcdToEbcdic;
        }
    }
}
