//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Mullard.Tests
{
    /// <summary>
    /// The control codes of a teletext row: from which place each one works, what a held graphics character does, the
    /// two rows of double height, and the flash rate.
    /// </summary>
    /// <remarks>
    /// Sources: ETS 300 706, table 26 ("set-at" and "set-after", "Hold Mosaics"); SAA5050 data sheet, table 1 and
    /// "Flash oscillator"; BBC Master Reference Manual Part 1, section E.5 (double height on two rows).
    /// </remarks>
    [TestFixture]
    public class SAA5050TeletextRowTests
    {
        private const uint Black = 0xFF000000;
        private const uint Red = 0xFFFF0000;
        private const uint Green = 0xFF00FF00;
        private const uint White = 0xFFFFFFFF;

        private const byte Full = 0x7F;             // all six blocks
        private const byte GraphicsWhite = 0x17;
        private const byte GraphicsRed = 0x11;
        private const byte LettersRed = 0x01;
        private const byte Hold = 0x1E;
        private const byte Release = 0x1F;

        private SAA5050 _chip = null!;

        [SetUp]
        public void SetUp() => _chip = new SAA5050();

        private void Show(params byte[] row0) => ShowAt(0, row0);

        private void ShowAt(int row, byte[] codes, byte[]? before = null)
        {
            byte[] screen = new byte[SAA5050.Columns * SAA5050.Rows];
            screen.AsSpan().Fill(0x20);
            before?.CopyTo(screen, (row - 1) * SAA5050.Columns);
            codes.CopyTo(screen, row * SAA5050.Columns);
            _chip.RenderFromBuffer(screen);
        }

        private uint Pixel(int col, int row, int x, int y) =>
            _chip.GetDisplayBuffer()![(row * SAA5050.CellHeight + y) * SAA5050.FramebufferWidth + col * SAA5050.CellWidth + x];

        // Colour of the inside of the top left block.
        private uint Block(int col, int row = 0) => Pixel(col, row, 3, 3);

        private int Count(int col, int row, uint colour)
        {
            int count = 0;
            for (int y = 0; y < SAA5050.CellHeight; y++)
                for (int x = 0; x < SAA5050.CellWidth; x++)
                    if (Pixel(col, row, x, y) == colour) count++;
            return count;
        }

        // ── Set-at and set-after ─────────────────────────────────────────────

        /// <summary>
        /// A colour works after its own place, so a held block there still has the old colour.
        /// </summary>
        [Test]
        public void Colour_IsSetAfter()
        {
            Show(GraphicsWhite, Full, Hold, GraphicsRed, 0x00);
            Assert.That(Block(3), Is.EqualTo(White), "the code's own place");
            Assert.That(Block(4), Is.EqualTo(Red), "the next one");
        }

        /// <summary>
        /// Hold works at its own place, release after it.
        /// </summary>
        [Test]
        public void Hold_IsSetAt_Release_IsSetAfter()
        {
            Show(GraphicsWhite, Full, Hold, Release, 0x00);
            Assert.That(Block(2), Is.EqualTo(White), "hold");
            Assert.That(Block(3), Is.EqualTo(White), "release");
            Assert.That(Block(4), Is.EqualTo(Black), "after release");
        }

        /// <summary>
        /// A new background takes the colour of the characters, at its own place; black background too.
        /// </summary>
        [Test]
        public void Background_IsSetAt()
        {
            Show(LettersRed, 0x1D, 0x20, 0x1C, 0x20);
            Assert.That(Block(0), Is.EqualTo(Black));
            Assert.That(Block(1), Is.EqualTo(Red), "new background");
            Assert.That(Block(2), Is.EqualTo(Red));
            Assert.That(Block(3), Is.EqualTo(Black), "black background");
        }

        /// <summary>
        /// Conceal ends with the next colour code, of letters or graphics, after its place.
        /// </summary>
        [TestCase(0x02)]
        [TestCase(0x12)]
        public void Conceal_EndsWithAColour(int colour)
        {
            Show(0x18, (byte)'A', (byte)colour, (byte)'A');
            Assert.That(Count(1, 0, White), Is.EqualTo(0), "hidden");
            Assert.That(Count(3, 0, Green), Is.GreaterThan(0), "shown again");
        }

        /// <summary>
        /// Flash works after its place, steady at its place.
        /// </summary>
        [Test]
        public void Flash_IsSetAfter_Steady_IsSetAt()
        {
            _chip.FlashVisible = false;
            Show(GraphicsWhite, Full, Hold, 0x08, 0x00, 0x09);
            Assert.That(Block(3), Is.EqualTo(White), "flash");
            Assert.That(Block(4), Is.EqualTo(Black), "after flash");
            Assert.That(Block(5), Is.EqualTo(White), "steady");
        }

        /// <summary>
        /// The codes without a meaning, and box, shift out and escape, change nothing.
        /// </summary>
        [TestCase(0x00)]
        [TestCase(0x0A)]
        [TestCase(0x0B)]
        [TestCase(0x0E)]
        [TestCase(0x0F)]
        [TestCase(0x10)]
        [TestCase(0x1B)]
        public void OtherCodes_ChangeNothing(int code)
        {
            Show(GraphicsRed, 0x1E, Full, (byte)code, Full, (byte)'A');
            Assert.That(Block(3), Is.EqualTo(Red), "the held block");
            Assert.That(Block(4), Is.EqualTo(Red));
            Assert.That(Count(5, 0, Red), Is.GreaterThan(0));
        }

        // ── Held graphics ────────────────────────────────────────────────────

        /// <summary>
        /// The held character is the last block character of the row, also when hold was off in between and a
        /// letter came after it.
        /// </summary>
        [Test]
        public void Held_IsTheLastBlockOfTheRow()
        {
            Show(GraphicsWhite, Full, 0x09, (byte)'A', Hold);
            Assert.That(Block(4), Is.EqualTo(White));
        }

        /// <summary>
        /// It is a space at the start of a row, and after a change between letters and graphics.
        /// </summary>
        [Test]
        public void Held_IsLostBetweenLettersAndGraphics()
        {
            Show(GraphicsWhite, Hold, Full, LettersRed, GraphicsWhite, 0x00);
            Assert.That(Block(1), Is.EqualTo(Black), "start of the row");
            Assert.That(Block(3), Is.EqualTo(White), "the letters code itself");
            Assert.That(Block(4), Is.EqualTo(Black), "in letters");
            Assert.That(Block(5), Is.EqualTo(Black), "back in graphics");
        }

        /// <summary>
        /// A change of height loses it; the height that is there already does not.
        /// </summary>
        [Test]
        public void Held_IsLostByAChangeOfHeight()
        {
            Show(GraphicsWhite, Hold, Full, 0x0C, 0x0D, 0x0D, Full, 0x0D, 0x0C);
            Assert.That(Block(3), Is.EqualTo(White), "normal height when it is normal");
            Assert.That(Block(4), Is.EqualTo(White), "double height works after its place");
            Assert.That(Block(5), Is.EqualTo(Black), "after it");
            Assert.That(Block(7), Is.EqualTo(White), "double height when it is double");
            Assert.That(Block(8), Is.EqualTo(Black), "normal height works at its place");
        }

        /// <summary>
        /// It keeps the form it had, joined or separated, when that changes afterwards.
        /// </summary>
        [Test]
        public void Held_KeepsItsForm()
        {
            Show(GraphicsWhite, Hold, Full, 0x1A, Full, 0x19);
            Assert.That(Count(3, 0, White), Is.EqualTo(Count(2, 0, White)), "joined stays joined");
            Assert.That(Count(5, 0, White), Is.EqualTo(Count(4, 0, White)), "separated stays separated");
            Assert.That(Count(4, 0, White), Is.LessThan(Count(2, 0, White)));
        }

        // ── Double height ────────────────────────────────────────────────────

        /// <summary>
        /// The row below shows the lower half with its own codes; a character of normal height there is a space in its
        /// background colour. The row after that is an ordinary one.
        /// </summary>
        [Test]
        public void DoubleHeight_TakesTwoRows()
        {
            byte[] codes = { 0x0D, (byte)'A', 0x0C, (byte)'A' };
            ShowAt(1, codes, codes);
            Assert.That(Count(1, 0, White), Is.GreaterThan(0), "upper half");
            Assert.That(Count(1, 1, White), Is.GreaterThan(0), "lower half");
            Assert.That(Count(3, 0, White), Is.GreaterThan(0), "normal height in the upper row");
            Assert.That(Count(3, 1, White), Is.EqualTo(0), "normal height in the lower row");

            byte[] three = new byte[SAA5050.Columns * SAA5050.Rows];
            three.AsSpan().Fill(0x20);
            for (int row = 0; row < 3; row++) codes.CopyTo(three, row * SAA5050.Columns);
            _chip.RenderFromBuffer(three);
            for (int y = 0; y < SAA5050.CellHeight; y++)
                for (int x = 0; x < SAA5050.CellWidth; x++)
                    Assert.That(Pixel(1, 2, x, y), Is.EqualTo(Pixel(1, 0, x, y)), "the third row starts afresh");
        }

        // ── Flash rate ───────────────────────────────────────────────────────

        /// <summary>
        /// 0.75 turns a second, three quarters of each on: at 50 pictures a second about 67 and 50.
        /// </summary>
        [Test]
        public void Flash_RateAndRatio()
        {
            _chip.OnReadMemory += (ushort offset, ref byte value) => value = 0x20;
            int on = 0;
            int starts = 0;
            bool last = false;
            for (int picture = 0; picture < 6000; picture++)    // two minutes
            {
                _chip.RenderFrame();
                if (_chip.FlashVisible) on++;
                if (_chip.FlashVisible && !last) starts++;
                last = _chip.FlashVisible;
            }
            Assert.That(starts, Is.EqualTo(90).Within(1));
            Assert.That(on / 6000.0, Is.EqualTo(0.75).Within(0.01));
        }
    }
}
