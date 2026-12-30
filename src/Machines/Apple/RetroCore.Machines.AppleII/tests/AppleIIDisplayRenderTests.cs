//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Display-rendering regression tests: normal vs inverse polarity, blank
    /// space, and that a glyph actually draws — locking the text renderer that the
    /// cursor / flash / mask fixes touched.
    /// </summary>
    [TestFixture]
    public class AppleIIDisplayRenderTests
    {
        private const uint White = 0xFFFFFFFF;
        private const int ScreenWidth = 560;

        // Count foreground (white) dots in a 7x8 character cell at column `col`, row 0. A dot is two of
        // the 560 positions wide.
        private static int WhitePixels(uint[] fb, int col)
        {
            int x0 = col * 7;
            int n = 0;
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 7; x++)
                    if (fb[y * ScreenWidth + ((x0 + x) * 2)] == White) n++;
            return n;
        }

        [Test]
        public void NormalLetter_IsGlyphOnBlack_InverseLetter_IsGlyphCutFromWhite()
        {
            AppleIIMachine m = new AppleIIPlusMachine();
            m.Reset();
            for (int i = 0; i < 40; i++) m.Bus.WriteMemory((uint)(0x0400 + i), 0xA0); // clear row to spaces
            m.Bus.WriteMemory(0x0400, 0xC1);   // col 0: normal 'A'
            m.Bus.WriteMemory(0x0401, 0x01);   // col 1: inverse 'A'
            m.Bus.WriteMemory(0x0402, 0xA0);   // col 2: normal space

            m.Video.RenderFrame();
            uint[] fb = m.Video.GetDisplayBuffer()!;

            int normal = WhitePixels(fb, 0);
            int inverse = WhitePixels(fb, 1);
            int space = WhitePixels(fb, 2);

            Assert.That(normal, Is.GreaterThan(0), "a normal letter must light some pixels");
            Assert.That(normal, Is.LessThan(56), "a normal letter is not a solid block");
            Assert.That(space, Is.EqualTo(0), "a normal space is all background");
            // Inverse = the glyph cut out of a white field → far more white than normal.
            Assert.That(inverse, Is.GreaterThan(normal),
                "inverse video should have more foreground than the same normal glyph");
        }

        [Test]
        public void InverseSpace_IsSolidWhiteBlock()
        {
            AppleIIMachine m = new AppleIIPlusMachine();
            m.Reset();
            for (int i = 0; i < 40; i++) m.Bus.WriteMemory((uint)(0x0400 + i), 0xA0);
            m.Bus.WriteMemory(0x0400, 0x20);   // $20 = inverse space → solid block

            m.Video.RenderFrame();
            uint[] fb = m.Video.GetDisplayBuffer()!;
            Assert.That(WhitePixels(fb, 0), Is.EqualTo(56), "inverse space fills the whole 7x8 cell");
        }

        /// <summary>
        /// The text page reads back as text: $C1 (normal), $01 (inverse) and $41 (flashing) are
        /// all 'A', $B0 is '0', and row 8 starts at $0428 (the interleaved layout).
        /// </summary>
        [Test]
        public void ReadTextScreen_ReadsTheInterleavedTextPage()
        {
            AppleIIMachine m = new AppleIIPlusMachine();
            m.Reset();
            m.Bus.WriteMemory(0x0400, 0xC1);
            m.Bus.WriteMemory(0x0401, 0x01);
            m.Bus.WriteMemory(0x0402, 0x41);
            m.Bus.WriteMemory(0x0403, 0xB0);
            m.Bus.WriteMemory(0x0428, 0xDA);

            string[] rows = m.ReadScreenText();
            Assert.That(rows.Length, Is.EqualTo(24));
            Assert.That(rows[0].Length, Is.EqualTo(40));
            Assert.That(rows[0].Substring(0, 4), Is.EqualTo("AAA0"));
            Assert.That(rows[8][0], Is.EqualTo('Z'));
        }

        /// <summary>
        /// The J-Plus shows Latin letters after a start: its Monitor turns annunciator 2 on ($C05D), and
        /// the character ROM has katakana with annunciator 2 off ($C05C), for the codes $00-$7F.
        /// </summary>
        [Test]
        public void JPlus_ReadsLatinAfterC05D_AndKatakanaAfterC05C()
        {
            AppleIIMachine m = new AppleIIJPlusMachine();
            m.Reset();
            m.Bus.WriteMemory(0x0400, 0xC1);
            m.Bus.WriteMemory(0x0401, 0x01);
            m.Bus.WriteMemory(0x0402, 0x71);

            m.Bus.ReadMemory(0xC05D);
            string latin = m.ReadScreenText()[0].Substring(0, 3);
            m.Bus.ReadMemory(0xC05C);
            string kana = m.ReadScreenText()[0].Substring(0, 3);

            Assert.That(latin, Is.EqualTo("AA1"));
            Assert.That(kana, Is.EqualTo("A\u30C1\u30A2"), "A, chi, a flashing a");
        }

        /// <summary>
        /// Annunciator 2 is address line A10 of the J-Plus character ROM and bit 7 of the code is A9, so
        /// the 64 katakana lie at the start of the ROM and nowhere else.
        /// </summary>
        [Test]
        public void JPlus_TakesKatakanaFromTheFirst64Characters()
        {
            AppleIIMachine m = new AppleIIJPlusMachine();
            m.Reset();
            byte[] rom = new byte[0x0800];
            Array.Fill(rom, (byte)0x7F, 0, 64 * 8);          // the katakana, stored inverted: no dots
            Assert.That(m.Video.LoadCharacterRom(rom), Is.True);
            m.Bus.WriteMemory(0x0400, 0x81);

            m.Bus.WriteMemory(0x0401, 0x01);
            m.Bus.ReadMemory(0xC05C);
            m.Video.RenderFrame();
            int kana = WhitePixels(m.Video.GetDisplayBuffer()!, 1);
            int normal = WhitePixels(m.Video.GetDisplayBuffer()!, 0);
            m.Bus.ReadMemory(0xC05D);
            m.Video.RenderFrame();
            int latin = WhitePixels(m.Video.GetDisplayBuffer()!, 1);

            Assert.That(kana, Is.Zero, "stored inverted and shown inverted");
            Assert.That(normal, Is.Zero, "$80-$FF never shows katakana");
            Assert.That(latin, Is.EqualTo(56), "an empty character, inverted");
        }

        /// <summary>
        /// The character ROM of a ][ holds the leftmost dot in its highest bit, the dots of all characters the
        /// right way round, and bit 7 set in every second group of 64. That is how the dump of the 341-0036
        /// lies (measured). The ROM of a //e has the leftmost dot in bit 0 and its upper half inverted.
        /// </summary>
        /// <param name="iieRom">True for the way of the //e.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void CharacterRom_OfEitherKind_IsReadTheRightWayRound(bool iieRom)
        {
            AppleIIMachine m = new AppleIIPlusMachine();
            m.Reset();
            byte[] rom = new byte[0x0800];
            for (int code = 0; code < 256; code++)
            {
                for (int y = 0; y < 8; y++)
                {
                    bool bar = (code & 0x3F) == 0x0C && y > 0;     // an L of one stroke, at the left
                    byte dots = iieRom ? (byte)(bar ? 0x02 : 0x00) : (byte)(bar ? 0x20 : 0x00);
                    if (iieRom && code >= 0x80) dots ^= 0xFF;
                    if (!iieRom && (code & 0x40) != 0) dots |= 0x80;
                    rom[(code * 8) + y] = dots;
                }
            }
            Assert.That(m.Video.LoadCharacterRom(rom), Is.True);
            m.Bus.WriteMemory(0x0400, 0xCC);   // normal
            m.Bus.WriteMemory(0x0401, 0x0C);   // inverse
            m.Bus.WriteMemory(0x0402, 0xA0);   // a space
            m.Video.RenderFrame();

            uint[] picture = m.Video.GetDisplayBuffer()!;
            Assert.That(WhitePixels(picture, 0), Is.EqualTo(7), "normal: white on black");
            Assert.That(picture[ScreenWidth + 2], Is.EqualTo(White), "the stroke is the second dot from the left");
            Assert.That(WhitePixels(picture, 1), Is.EqualTo(49), "inverse: black on white");
            Assert.That(WhitePixels(picture, 2), Is.Zero, "a space");
        }
    }
}
