//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.Motorola.Video.MC6847;

namespace RetroCore.Chips.Motorola.Tests.Video
{
    /// <summary>
    /// The characters of the MC6847 and the MC6847T1 as they come out in the picture, and the mode pins of the
    /// MC6847T1.
    /// </summary>
    /// <remarks>
    /// Sources: Motorola MC6847 data sheet, 1984; Motorola MC6847T1 data sheet, ADI-1048, 1985; for the dots of the
    /// MC6847 the photograph of the chip "MC6847 Base Layer" by Sean Riddle, CC BY 3.0.
    /// </remarks>
    [TestFixture]
    [Category("VDG")]
    public class MC6847CharacterTests
    {
        private const uint Rgb = 0x00FFFFFF;
        private const uint Black = 0x000000;
        private const uint Green = 0x1BFF00;
        private const uint Buff = 0xFFFFFF;
        private const uint Orange = 0xFF8300;

        private const byte Css = 0x01;
        private const byte Gm0 = 0x02;
        private const byte Gm1 = 0x04;
        private const byte Gm2 = 0x08;
        private const byte Graphics = 0x10;

        // Codes 00 to 3F of the MC6847: 7 lines each, the five dots of a line as a number, the left dot 10 (hex).
        // They stand two columns to the right and three lines down in the cell of 8 by 12 (data sheet, page 18).
        private static readonly string[] s_first =
        {
            "0E11010D15150E", "040A11111F1111", "1E09090E09091E", "0E11101010110E",
            "1E09090909091E", "1F10101E10101F", "1F10101E101010", "0F10101311110F",
            "1111111F111111", "0E04040404040E", "0101010111110E", "11121418141211",
            "1010101010101F", "111B1515111111", "11191513111111", "1F11111111111F",
            "1E11111E101010", "0E11111115120D", "1E11111E141211", "0E11080402110E",
            "1F040404040404", "1111111111110E", "1111110A0A0404", "11111115151B11",
            "11110A040A1111", "11110A04040404", "1F01020408101F", "1C10101010101C",
            "10100804020101", "07010101010107", "040E1504040404", "0004081F080400",
            "00000000000000", "04040404040004", "0A0A0A00000000", "0A0A1B001B0A0A",
            "040F100E011E04", "19190204081313", "0814140815120D", "0C0C0C00000000",
            "04081010100804", "04020101010204", "00040E1F0E0400", "0004041F040400",
            "00000018180810", "0000001F000000", "00000000001818", "01010204081010",
            "0C12121212120C", "040C040404040E", "0E11010E10101F", "0E11010601110E",
            "02060A1F020202", "1F101E0101110E", "0E10101E11110E", "1F010204081010",
            "0E11110E11110E", "0E11110F01010E", "000C0C000C0C00", "0C0C000C0C0408",
            "02040810080402", "00001F001F0000", "08040201020408", "0C120204040004",
        };

        // The MC6847T1, figure 24: codes 00 to 3F, then the 32 of the small letters; 9 lines each. They stand two
        // columns to the right and one line down (pages 13 and 19).
        private static readonly string[] s_t1 =
        {
            "0E11010D13110E0000", "040A11111F11110000", "1E09090E09091E0000", "0E11101010110E0000",
            "1E09090909091E0000", "1F10101C10101F0000", "1F10101C1010100000", "0F10101311110F0000",
            "1111111F1111110000", "0E04040404040E0000", "0101010111110E0000", "111214181412110000",
            "1010101010101F0000", "111B15151111110000", "111119151311110000", "0E11111111110E0000",
            "1E11111E1010100000", "0E11111115120D0000", "1E11111E1412110000", "0E11100E01110E0000",
            "1F0404040404040000", "1111111111110E0000", "1111110A0A04040000", "11111111151B110000",
            "11110A040A11110000", "11110A040404040000", "1F01020408101F0000", "0E08080808080E0000",
            "001008040201000000", "0E02020202020E0000", "040E15040404040000", "0004081F0804000000",
            "000000000000000000", "040404040400040000", "0A0A0A000000000000", "0A0A1F001F0A0A0000",
            "040F100E011E040000", "181902040813030000", "0814140815120D0000", "0C0C08100000000000",
            "020408080804020000", "080402020204080000", "0004150E0E15040000", "0004041F0404000000",
            "00000000000C0C0810", "0000001F0000000000", "00000000000C0C0000", "000102040810000000",
            "0E11131519110E0000", "040C040404040E0000", "0E11010E10101F0000", "0E11010601110E0000",
            "02060A121F02020000", "1F101E0101110E0000", "0608101E11110E0000", "1F0102040810100000",
            "0E11110E11110E0000", "0E11110F01020C0000", "00000C0C000C0C0000", "00000C0C000C0C0810",
            "020408100804020000", "00001F001F00000000", "080402010204080000", "0E1101020400040000",
            "040A11000000000000", "00000E010F110F0000", "101016191119160000", "00000E1110110E0000",
            "01010D1311130D0000", "00000E111F100E0000", "0205040E0404040000", "00000D13130D01110E",
            "101016191111110000", "04000C0404040E0000", "00010001010101110E", "101012141814120000",
            "0C04040404040E0000", "00001A151515150000", "000016191111110000", "00000E1111110E0000",
            "000016191119161010", "00000D1311130D0101", "000016191010100000", "00000F100E011E0000",
            "04041F040405020000", "0000111111130D0000", "00001111110A040000", "0000111115150A0000",
            "0000110A040A110000", "00001111110F01110E", "00001F0204081F0000", "020404080404020000",
            "040404000404040000", "080404020404080000", "081502000000000000", "0000000000001F0000",
        };

        private readonly byte[] _memory = new byte[0x10000];

        [SetUp]
        public void ClearMemory() => System.Array.Clear(_memory);

        // One picture of what is in the memory.
        private uint[] Draw(VdgPart part, byte pins)
        {
            MC6847VDG vdg = new MC6847VDG(part: part);
            vdg.OnReadMemory += Read;
            vdg.UpdateFromPia(pins);
            vdg.Tick(2 * 262 * 57);
            return vdg.DisplayMemory;
        }

        private void Read(ushort address, ref byte value) => value = _memory[address];

        // The dots of a character in its cell.
        private static bool Dot(string[] set, int top, int character, int x, int y)
        {
            string lines = set[character];
            int line = y - top;
            if (x < 2 || x > 6 || line < 0 || line >= lines.Length / 2) return false;
            return (Convert.FromHexString(lines.AsSpan(line * 2, 2))[0] & (0x10 >> (x - 2))) != 0;
        }

        // Puts all 128 codes with bit 7 low on the screen and compares every dot of them.
        private void CheckAllCodes(VdgPart part, byte pins, uint bright)
        {
            for (int c = 0; c < 0x200; c++) _memory[0x400 + c] = (byte)(c & 0x7F);
            uint[] picture = Draw(part, pins);

            bool t1 = part == VdgPart.MC6847T1;
            for (int cell = 0; cell < 0x200; cell++)
            {
                int c = cell & 0x7F;
                int character = c & 0x3F;
                bool inverse = c >= 0x40;
                if (t1 && (pins & Gm0) != 0)
                {
                    // Figure 20, modes 2 and 4.
                    if (c < 0x20) character = 0x40 + c;
                    inverse = c < 0x20 || c >= 0x40;
                }
                if (t1 && (pins & Gm1) != 0) inverse = !inverse;

                for (int y = 0; y < 12; y++)
                {
                    for (int x = 0; x < 8; x++)
                    {
                        bool dot = t1 ? Dot(s_t1, 1, character, x, y) : Dot(s_first, 3, character, x, y);
                        uint expected = dot != inverse ? bright : Black;
                        uint seen = picture[(cell / 32 * 12 + y) * 256 + cell % 32 * 8 + x] & Rgb;
                        if (seen != expected)
                            Assert.Fail($"{part}, pins {pins:X2}, code {c:X2}, line {y}, dot {x}: {seen:X6}, should be {expected:X6}");
                    }
                }
            }
            Assert.That(picture, Has.Length.EqualTo(256 * 192));
        }

        /// <summary>
        /// MC6847: all 64 characters, normal and inverse. GM0 to GM2 change nothing in a text mode (data sheet,
        /// table 1 on page 14), and CSS high makes the characters orange (page 18, table 3 on page 19 and figure 19
        /// on page 20).
        /// </summary>
        /// <param name="pins">
        /// The mode pins: CSS in bit 0, GM0 to GM2 in bits 1 to 3 and A/G in bit 4.
        /// </param>
        [Test]
        public void Mc6847_EveryCharacter([Range(0, 15)] int pins)
        {
            CheckAllCodes(VdgPart.MC6847, (byte)pins, (pins & Css) != 0 ? Orange : Green);
        }

        /// <summary>
        /// MC6847T1: all 96 characters, normal and inverse, with every setting of CSS and GM0 to GM2 (data sheet,
        /// figure 20 on page 17 and figure 24 on page 23).
        /// </summary>
        /// <param name="pins">
        /// The mode pins: CSS in bit 0, GM0 to GM2 in bits 1 to 3 and A/G in bit 4.
        /// </param>
        [Test]
        public void Mc6847T1_EveryCharacter([Range(0, 15)] int pins)
        {
            CheckAllCodes(VdgPart.MC6847T1, (byte)pins, (pins & Css) != 0 ? Orange : Green);
        }

        /// <summary>
        /// MC6847 data sheet, figure 19 on page 20: the letter B, dot by dot.
        /// </summary>
        [Test]
        public void Mc6847_LetterB_AsInTheDataSheet()
        {
            string[] cell =
            {
                "........", "........", "........", "..####..", "...#..#.", "...#..#.",
                "...###..", "...#..#.", "...#..#.", "..####..", "........", "........",
            };
            CheckCell(VdgPart.MC6847, 0, 0x02, cell);
        }

        /// <summary>
        /// MC6847T1 data sheet, figures 23 and 24: a capital and a small letter with a tail.
        /// </summary>
        [Test]
        public void Mc6847T1_LettersBAndG_AsInTheDataSheet()
        {
            CheckCell(VdgPart.MC6847T1, 0, 0x02, new[]
            {
                "........", "..####..", "...#..#.", "...#..#.", "...###..", "...#..#.",
                "...#..#.", "..####..", "........", "........", "........", "........",
            });
            // With GM0 and GM1 high a small letter is bright on black.
            CheckCell(VdgPart.MC6847T1, Gm0 | Gm1, 0x07, new[]
            {
                "........", "........", "........", "...##.#.", "..#..##.", "..#..##.",
                "...##.#.", "......#.", "..#...#.", "...###..", "........", "........",
            });
        }

        private void CheckCell(VdgPart part, byte pins, byte code, string[] cell)
        {
            _memory[0x400] = code;
            uint[] picture = Draw(part, pins);
            for (int y = 0; y < 12; y++)
            {
                char[] line = new char[8];
                for (int x = 0; x < 8; x++) line[x] = (picture[y * 256 + x] & Rgb) != Black ? '#' : '.';
                Assert.That(new string(line), Is.EqualTo(cell[y]), $"line {y}");
            }
        }

        /// <summary>
        /// Semigraphics 4 is the same on both chips (MC6847 data sheet, figure 21; MC6847T1, table 1 on page 15:
        /// whatever GM0 is). With GM0 high the MC6847, whose INT/EXT pin is joined to it, shows semigraphics 6.
        /// </summary>
        /// <param name="part">
        /// Which of the two chips.
        /// </param>
        /// <param name="pins">
        /// The mode pins: CSS in bit 0, GM0 to GM2 in bits 1 to 3 and A/G in bit 4.
        /// </param>
        [Test]
        public void Semigraphics([Values] VdgPart part, [Values(0, Gm0, Gm1, Gm2, Gm0 | Gm1 | Gm2)] int pins)
        {
            uint[] colours = { Green, 0xFFFF1F, 0x3C12FF, 0xB9003C, Buff, 0x1BD999, 0xFF2FFF, Orange };
            for (int c = 0; c < 0x200; c++) _memory[0x400 + c] = (byte)(0x80 | c);
            uint[] picture = Draw(part, (byte)pins);
            bool six = part == VdgPart.MC6847 && (pins & Gm0) != 0;

            for (int cell = 0; cell < 0x200; cell++)
            {
                int c = 0x80 | (cell & 0x7F);
                uint colour = six ? colours[c >> 6] : colours[(c >> 4) & 7];
                for (int y = 0; y < 12; y++)
                {
                    for (int x = 0; x < 8; x++)
                    {
                        // The element on the top left is the highest bit, the one on the bottom right bit 0.
                        int element = six ? 5 - (y / 4 * 2 + x / 4) : 3 - (y / 6 * 2 + x / 4);
                        uint expected = (c >> element & 1) != 0 ? colour : Black;
                        uint seen = picture[(cell / 32 * 12 + y) * 256 + cell % 32 * 8 + x] & Rgb;
                        if (seen != expected)
                            Assert.Fail($"{part}, pins {pins:X2}, code {c:X2}, line {y}, dot {x}: {seen:X6}, should be {expected:X6}");
                    }
                }
            }
            Assert.That(picture, Has.Length.EqualTo(256 * 192));
        }

        /// <summary>
        /// The graphics modes of the two chips are the same (MC6847T1 data sheet, table 5 on page 22).
        /// </summary>
        /// <param name="pins">
        /// The mode pins: CSS in bit 0, GM0 to GM2 in bits 1 to 3 and A/G in bit 4.
        /// </param>
        [Test]
        public void GraphicsModes_AreTheSameOnBothChips([Range(0x10, 0x1F)] int pins)
        {
            for (int i = 0; i < 0x2000; i++) _memory[0x400 + i] = (byte)(i * 37 + (i >> 5));
            Assert.That(Draw(VdgPart.MC6847T1, (byte)pins), Is.EqualTo(Draw(VdgPart.MC6847, (byte)pins)));
        }

        /// <summary>
        /// The border: MC6847 data sheet, page 18 and figure 22; MC6847T1, table 3 on page 16 and table 5 on page 22.
        /// </summary>
        /// <param name="part">
        /// Which of the two chips.
        /// </param>
        /// <param name="pins">
        /// The mode pins: CSS in bit 0, GM0 to GM2 in bits 1 to 3 and A/G in bit 4.
        /// </param>
        [Test]
        public void BorderColor_FollowsTheModePins([Values] VdgPart part, [Range(0, 31)] int pins)
        {
            bool css = (pins & Css) != 0;
            uint expected = Black;
            if ((pins & Graphics) != 0) expected = css ? Buff : Green;
            else if (part == VdgPart.MC6847T1 && (pins & Gm2) != 0 && (pins & Gm1) == 0) expected = css ? Orange : Green;

            MC6847VDG vdg = new MC6847VDG(part: part);
            vdg.UpdateFromPia((byte)pins);
            Assert.That(vdg.BorderColor, Is.EqualTo(0xFF000000 | expected));
        }

        /// <summary>
        /// The chip is an MC6847 when nothing is said, and the other one can be put in its place.
        /// </summary>
        [Test]
        public void Part_IsAnMc6847WhenNothingIsSaid()
        {
            MC6847VDG vdg = new MC6847VDG();
            Assert.That(vdg.Part, Is.EqualTo(VdgPart.MC6847));
            Assert.That(vdg.Capabilities.DisplayName, Is.EqualTo("MC6847 VDG"));
            vdg.Part = VdgPart.MC6847T1;
            Assert.That(vdg.Capabilities.DisplayName, Is.EqualTo("MC6847T1 VDG"));
            vdg.Reset();
            Assert.That(vdg.Part, Is.EqualTo(VdgPart.MC6847T1), "a reset does not change the chip");
        }

        /// <summary>
        /// The screen as text: figure 20 of the MC6847T1 data sheet, and the capitals of the MC6847.
        /// </summary>
        [Test]
        public void ReadTextScreen_GivesSmallLettersOfTheT1Only()
        {
            for (int c = 0; c < 0x20; c++) _memory[0x400 + c] = (byte)c;
            for (int c = 0; c < 0x20; c++) _memory[0x420 + c] = (byte)(0x40 + c);
            Assert.That(TextOf(VdgPart.MC6847, Gm0, 0), Is.EqualTo("@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^?"));
            Assert.That(TextOf(VdgPart.MC6847T1, 0, 0), Is.EqualTo("@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^?"));
            Assert.That(TextOf(VdgPart.MC6847T1, Gm0, 0), Is.EqualTo("^abcdefghijklmnopqrstuvwxyz{|}~_"));
            Assert.That(TextOf(VdgPart.MC6847T1, Gm0, 1), Is.EqualTo("@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^?"));
        }

        private string TextOf(VdgPart part, byte pins, int row)
        {
            MC6847VDG vdg = new MC6847VDG(part: part);
            vdg.OnReadMemory += Read;
            vdg.UpdateFromPia(pins);
            return vdg.ReadTextScreen()[row];
        }

        /// <summary>
        /// Drawing takes no memory from the heap.
        /// </summary>
        /// <param name="part">
        /// Which of the two chips.
        /// </param>
        [Test]
        public void Drawing_AllocatesNothing([Values] VdgPart part)
        {
            for (int c = 0; c < 0x200; c++) _memory[0x400 + c] = (byte)c;
            MC6847VDG vdg = new MC6847VDG(part: part);
            vdg.OnReadMemory += Read;
            vdg.UpdateFromPia(Gm0);
            vdg.Tick(2 * 262 * 57);
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            vdg.Tick(2 * 262 * 57);
            Assert.That(System.GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }
    }
}
