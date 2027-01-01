//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VDC;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// How the VDC draws text: every attribute byte, the reverse screen, blinking, the underline
    /// line, the height of the characters and where the character set lies.
    /// </summary>
    /// <remarks>
    /// Source: Commodore 128 Programmer's Reference Guide, chapter 10, the attribute byte and the
    /// descriptions of R9, R23, R24, R25, R26, R28 and R29; and "Mapping the Commodore 128", the VDC
    /// registers 22 to 29. Colours are told apart by their entry in the palette.
    /// </remarks>
    [TestFixture]
    public class Vdc8563TextAttributeTests
    {
        private const int Size16K = 16384;
        private const int Columns = 32;
        private const int Rows = 8;
        private const int Background = 6;

        /// <summary>
        /// A pattern that differs for each character, set and scan line, never all zeros or ones.
        /// </summary>
        private static int Pattern(int code, int set, int line)
        {
            int value = ((code * 29) + (line * 53) + (set * 101) + 7) & 0xFF;
            return value == 0x00 || value == 0xFF ? 0x5A : value;
        }

        /// <summary>
        /// Loads both character sets at the given address.
        /// </summary>
        private static void LoadCharacters(Vdc8563Bench bench, int address, int bytesEach)
        {
            bench.OpenMemory(address);
            for (int set = 0; set < 2; set++)
            {
                for (int code = 0; code < 256; code++)
                {
                    for (int line = 0; line < bytesEach; line++)
                    {
                        bench.WriteNext(Pattern(code, set, line));
                    }
                }
            }
        }

        /// <summary>
        /// A screen of 32 by 8 characters where cell n has the attribute n and a character of its own.
        /// </summary>
        private static Vdc8563Bench NewAttributeScreen(bool useAttributes, int colours)
        {
            Vdc8563Bench bench = new Vdc8563Bench(Size16K);
            bench.ProgramScreen(Columns, Rows, 8, useAttributes, colours);
            LoadCharacters(bench, Vdc8563Bench.CharacterBase, 16);
            bench.OpenMemory(Vdc8563Bench.ScreenBase);
            for (int i = 0; i < 256; i++)
            {
                bench.WriteNext(CodeOf(i));
            }

            bench.OpenMemory(Vdc8563Bench.AttributeBase);
            for (int i = 0; i < 256; i++)
            {
                bench.WriteNext(i);
            }

            return bench;
        }

        private static int CodeOf(int cell)
        {
            return (cell * 91) & 0xFF;
        }

        /// <summary>
        /// True when the first cell with the blink attribute shows its character. The picture must
        /// have been drawn with <see cref="NewAttributeScreen"/> and foreground not background.
        /// </summary>
        private static bool IsBlinkCellShown(Vdc8563Bench bench, bool isScreenReversed)
        {
            const int cell = Vdc8563Bench.AttributeBlink + 15; // white, blink, nothing else
            int pattern = Vdc8563Bench.Decorate(Pattern(CodeOf(cell), 0, 0), 0, cell, 31, isScreenReversed);
            uint[] colours = bench.CellLine(cell % Columns, cell / Columns, 0);
            for (int i = 0; i < 8; i++)
            {
                if ((colours[i] == VdcPalette.Colors[15]) != ((pattern & (0x80 >> i)) != 0))
                {
                    return false;
                }
            }

            return true;
        }

        private static void RunUntilBlink(Vdc8563Bench bench, bool isShown, bool isScreenReversed)
        {
            for (int i = 0; i < 130; i++)
            {
                bench.RunFrame();
                if (IsBlinkCellShown(bench, isScreenReversed) == isShown)
                {
                    return;
                }
            }

            Assert.Fail("in 130 frames the blinking character was never " + (isShown ? "shown" : "hidden"));
        }

        /// <summary>
        /// All 256 attribute bytes with the character shown: bits 3-0 give the foreground colour, bit
        /// 7 the second character set, bit 5 the underline, bit 6 reverse; the reverse screen bit
        /// reverses once more. The background is the one in register 26 for every character.
        /// </summary>
        [Test]
        public void EveryAttribute_CharacterShown([Values] bool isScreenReversed, [Values(0, 3, 7)] int underlineLine)
        {
            Vdc8563Bench bench = NewAttributeScreen(true, 0xF0 | Background);
            bench.Write(VdcRegister.VSS, isScreenReversed ? 0x60 : 0x20);
            bench.Write(VdcRegister.UL, underlineLine);
            // The look at the blinking cell uses line 0; without the underline bit it is the same.
            RunUntilBlink(bench, true, isScreenReversed);

            for (int attribute = 0; attribute < 256; attribute++)
            {
                int set = (attribute & Vdc8563Bench.AttributeAlternateSet) != 0 ? 1 : 0;
                for (int line = 0; line < 8; line++)
                {
                    int pattern = Vdc8563Bench.Decorate(Pattern(CodeOf(attribute), set, line), line, attribute, underlineLine, isScreenReversed);
                    bench.ExpectCellLine(attribute % Columns, attribute / Columns, line, pattern, attribute & 0x0F, Background,
                        "attribute $" + attribute.ToString("X2"));
                }
            }
        }

        /// <summary>
        /// All 256 attribute bytes with blinking characters hidden: the foreground pixels of a
        /// blinking character take the background colour, so nothing of its shape is left, and a
        /// reversed one is a plain block. Characters without the blink bit do not change.
        /// </summary>
        /// <remarks>
        /// The guide says that "blinking is achieved by repeatedly switching back and forth between
        /// the foreground and background colors". What a hidden character that is also reversed or
        /// underlined looks like is not written there: a full block, and an underline that stays, is
        /// what RetroCore does, and no document was found.
        /// </remarks>
        [Test]
        public void EveryAttribute_BlinkingCharactersHidden([Values] bool isScreenReversed)
        {
            const int underlineLine = 5;
            Vdc8563Bench bench = NewAttributeScreen(true, 0xF0 | Background);
            bench.Write(VdcRegister.VSS, isScreenReversed ? 0x60 : 0x20);
            bench.Write(VdcRegister.UL, underlineLine);
            RunUntilBlink(bench, false, isScreenReversed);

            for (int attribute = 0; attribute < 256; attribute++)
            {
                int set = (attribute & Vdc8563Bench.AttributeAlternateSet) != 0 ? 1 : 0;
                bool isHidden = (attribute & Vdc8563Bench.AttributeBlink) != 0;
                for (int line = 0; line < 8; line++)
                {
                    int shape = isHidden ? 0x00 : Pattern(CodeOf(attribute), set, line);
                    int pattern = Vdc8563Bench.Decorate(shape, line, attribute, underlineLine, isScreenReversed);
                    bench.ExpectCellLine(attribute % Columns, attribute / Columns, line, pattern, attribute & 0x0F, Background,
                        "attribute $" + attribute.ToString("X2"));
                }
            }
        }

        /// <summary>
        /// With register 24 bit 5 set a character blinks once every 32 frames ("once each 32 times
        /// the screen is refreshed", Mapping the Commodore 128, register 24 bit 5).
        /// </summary>
        /// <remarks>
        /// That it is shown as long as it is hidden is what RetroCore does; no document was found.
        /// </remarks>
        [Test]
        public void Blink_SlowRate_IsOnceIn32Frames()
        {
            Vdc8563Bench bench = NewAttributeScreen(true, 0xF0 | Background);
            bench.Write(VdcRegister.VSS, 0x20);
            RunUntilBlink(bench, false, false);
            RunUntilBlink(bench, true, false); // the first frame of a shown part

            for (int frame = 1; frame <= 200; frame++)
            {
                bench.RunFrame();
                Assert.That(IsBlinkCellShown(bench, false), Is.EqualTo(frame % 32 < 16), "frame " + frame + " after the character came back");
            }
        }

        /// <summary>
        /// With register 25 bit 6 clear the attributes are not used: every character has the
        /// foreground colour of register 26, the first character set, no underline, no reverse and no
        /// blinking, whatever lies in the attribute memory. Reverse screen still works.
        /// </summary>
        [Test]
        public void AttributesOff_AttributeMemoryIsNotUsed([Values] bool isScreenReversed, [Values(0x1E, 0xF0, 0x9C)] int colours)
        {
            Vdc8563Bench bench = NewAttributeScreen(false, colours);
            bench.Write(VdcRegister.VSS, isScreenReversed ? 0x60 : 0x20);
            bench.Write(VdcRegister.UL, 7);
            for (int frame = 0; frame < 66; frame++)
            {
                bench.RunFrame();
                for (int cell = 0; cell < 256; cell++)
                {
                    for (int line = 0; line < 8; line++)
                    {
                        int pattern = Vdc8563Bench.Decorate(Pattern(CodeOf(cell), 0, line), line, 0, 7, isScreenReversed);
                        bench.ExpectCellLine(cell % Columns, cell / Columns, line, pattern, colours >> 4, colours & 0x0F, "frame " + frame);
                    }
                }
            }
        }

        /// <summary>
        /// Every underline line for every height of character: the underline is drawn on the scan line
        /// register 29 names, and not at all when the character has no such line.
        /// </summary>
        [Test]
        public void Underline_EveryLine_EveryHeight([Values(1, 2, 7, 8, 9, 15, 16, 17, 31, 32)] int lines)
        {
            for (int underlineLine = 0; underlineLine < 32; underlineLine++)
            {
                Vdc8563Bench bench = new Vdc8563Bench(Size16K);
                bench.ProgramScreen(4, 1, lines, true, 0x00);
                // Characters above 16 lines need 32 bytes each, so the sets lie at $0000 there.
                bench.Write(VdcRegister.CB, 0x00);
                bench.WritePair(VdcRegister.DS_HI, VdcRegister.DS_LO, 0x3F00);
                bench.WritePair(VdcRegister.AA_HI, VdcRegister.AA_LO, 0x3F80);
                bench.Write(VdcRegister.UL, underlineLine);
                bench.Poke(0x3F80, 0x0F | Vdc8563Bench.AttributeUnderline);
                bench.Poke(0x3F81, 0x0F);
                bench.RunFrame();
                for (int line = 0; line < lines; line++)
                {
                    string what = lines + " lines, underline on " + underlineLine;
                    bench.ExpectCellLine(0, 0, line, line == underlineLine ? 0xFF : 0x00, 15, 0, what);
                    bench.ExpectCellLine(1, 0, line, 0x00, 15, 0, what + ", the cell without the attribute");
                }
            }
        }

        /// <summary>
        /// Every height of character, 1 to 32 scan lines: up to 16 lines a character has 16 bytes and
        /// a set is 4096 bytes, above that 32 bytes and 8192. The second set follows the first. Rows
        /// of the picture are R9 plus 1 lines apart.
        /// </summary>
        /// <remarks>
        /// Mapping the Commodore 128, register 28 bits 5-7.
        /// </remarks>
        [Test]
        public void CharacterHeight_DecidesTheSizeOfACharacterAndASet([Range(1, 32)] int lines)
        {
            int bytesEach = lines <= 16 ? 16 : 32;
            Vdc8563Bench bench = new Vdc8563Bench(65536);
            bench.ProgramScreen(16, 4, lines, true, 0x02);
            bench.Write(VdcRegister.CB, 0x50); // 4164 chips, characters at $4000
            LoadCharacters(bench, 0x4000, bytesEach);
            for (int cell = 0; cell < 64; cell++)
            {
                bench.Poke(Vdc8563Bench.ScreenBase + cell, (cell * 37) & 0xFF);
                bench.Poke(Vdc8563Bench.AttributeBase + cell, 0x0D | ((cell & 1) != 0 ? Vdc8563Bench.AttributeAlternateSet : 0));
            }

            bench.RunFrame();

            Assert.That(bench.Chip.Capabilities.Height, Is.EqualTo(4 * lines), "height of the picture");
            Assert.That(bench.Chip.Capabilities.Width, Is.EqualTo(128), "width of the picture");
            for (int cell = 0; cell < 64; cell++)
            {
                for (int line = 0; line < lines; line++)
                {
                    bench.ExpectCellLine(cell % 16, cell / 16, line, Pattern((cell * 37) & 0xFF, cell & 1, line), 13, 2, lines + " lines");
                }
            }
        }

        /// <summary>
        /// Register 28 bits 7-5 put the character set at a multiple of 8192, for characters of 16
        /// lines or fewer.
        /// </summary>
        [Test]
        public void CharacterSetAddress_IsBits7To5OfRegister28([Range(0, 7)] int place)
        {
            Vdc8563Bench bench = new Vdc8563Bench(65536);
            bench.ProgramScreen(8, 1, 8, false, 0xF0);
            bench.WritePair(VdcRegister.DS_HI, VdcRegister.DS_LO, 0x1F00);
            bench.Write(VdcRegister.CB, 0x10 | (place << 5));
            for (int i = 0; i < 8; i++)
            {
                bench.Poke((i * 0x2000) + (0x42 * 16), 0x81 + i); // character $42, a mark for each place
            }

            bench.Poke(0x1F00, 0x42);
            bench.RunFrame();
            bench.ExpectCellLine(0, 0, 0, 0x81 + place, 15, 0, "place " + place);
        }

        /// <summary>
        /// Register 23 is the number of the last scan line of a character that shows its definition
        /// (the number of lines minus 1). The lines after it have the background colour; the
        /// underline and both reverses still work there.
        /// </summary>
        /// <remarks>
        /// Programmer's Reference Guide, R23. Mapping the Commodore 128 calls the same register the
        /// number of lines, not the number minus 1; the guide is followed here. That underline and
        /// reverse work on the lines after it is what RetroCore does; no document was found.
        /// </remarks>
        [Test]
        public void Register23_LinesAfterItAreEmpty([Range(0, 9)] int lastLine, [Values] bool isScreenReversed)
        {
            Vdc8563Bench bench = new Vdc8563Bench(Size16K);
            const int lines = 10;
            bench.ProgramScreen(4, 1, lines, true, 0x01);
            LoadCharacters(bench, Vdc8563Bench.CharacterBase, 16);
            bench.Write(VdcRegister.CDV, lastLine);
            bench.Write(VdcRegister.UL, 6);
            bench.Write(VdcRegister.VSS, isScreenReversed ? 0x60 : 0x20);
            int[] attributes = new int[]
            {
                0x0E,
                0x0E | Vdc8563Bench.AttributeUnderline,
                0x0E | Vdc8563Bench.AttributeReverse,
                0x0E | Vdc8563Bench.AttributeUnderline | Vdc8563Bench.AttributeReverse,
            };
            for (int i = 0; i < 4; i++)
            {
                bench.Poke(Vdc8563Bench.ScreenBase + i, 0x31 + i);
                bench.Poke(Vdc8563Bench.AttributeBase + i, attributes[i]);
            }

            bench.RunFrame();
            for (int i = 0; i < 4; i++)
            {
                for (int line = 0; line < lines; line++)
                {
                    int shape = line <= lastLine ? Pattern(0x31 + i, 0, line) : 0x00;
                    int pattern = Vdc8563Bench.Decorate(shape, line, attributes[i], 6, isScreenReversed);
                    bench.ExpectCellLine(i, 0, line, pattern, 14, 1, "last line " + lastLine);
                }
            }
        }

        /// <summary>
        /// The screen and the attributes start where registers 12/13 and 20/21 say, and each row
        /// starts R1 plus R27 bytes after the one before, in both.
        /// </summary>
        [Test]
        public void StartAddressesAndRowStep_CountForScreenAndAttributes(
            [Values(0x0000, 0x0123, 0x07FF)] int screen, [Values(0x0800, 0x0ABC)] int attributes, [Values(0, 1, 40)] int extra)
        {
            Vdc8563Bench bench = new Vdc8563Bench(Size16K);
            bench.ProgramScreen(20, 5, 8, true, 0x03);
            LoadCharacters(bench, Vdc8563Bench.CharacterBase, 16);
            bench.WritePair(VdcRegister.DS_HI, VdcRegister.DS_LO, screen);
            bench.WritePair(VdcRegister.AA_HI, VdcRegister.AA_LO, attributes);
            bench.Write(VdcRegister.AI, extra);
            byte[] memory = new byte[0x2000];
            bench.OpenMemory(0);
            for (int address = 0; address < 0x2000; address++)
            {
                memory[address] = (byte)(((address * 3) + (address >> 6)) & 0x0F);
                bench.WriteNext(memory[address]);
            }

            bench.RunFrame();
            for (int row = 0; row < 5; row++)
            {
                for (int column = 0; column < 20; column++)
                {
                    int offset = (row * (20 + extra)) + column;
                    for (int line = 0; line < 8; line++)
                    {
                        bench.ExpectCellLine(column, row, line, Pattern(memory[screen + offset], 0, line), memory[attributes + offset], 3, "row step " + extra);
                    }
                }
            }
        }
    }
}
