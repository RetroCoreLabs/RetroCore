//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Mullard.Tests
{
    /// <summary>
    /// The 32 control codes of the teletext character generator: colours, graphics, held graphics, double
    /// height, flash and conceal.
    /// </summary>
    /// <remarks>
    /// Sources: Philips, SAA5050 data sheet, August 1978 (Table 1, the character set; Fig. 3 and 4, the
    /// graphics characters; "Flash oscillator"); "Broadcast Teletext Specification", September 1976,
    /// section 3.1 "Display modes"; ETSI EN 300 706, table 26 "Spacing attributes", for which codes work
    /// from their own cell on ("set-at") and which from the next ("set-after").
    /// </remarks>
    [TestFixture]
    public class SAA5050ControlCodeTests
    {
        private const int Space = 0x20;
        private const int LetterA = 0x41;
        private const int LetterF = 0x46;
        private const int Mosaic = 0x35;      // blocks 1, 3, 5
        private const int OtherMosaic = 0x6A; // blocks 2, 4, 7
        private const int FullMosaic = 0x7F;

        private const int Flash = 0x08;
        private const int Steady = 0x09;
        private const int NormalHeight = 0x0C;
        private const int DoubleHeight = 0x0D;
        private const int GraphicsWhite = 0x17;
        private const int Conceal = 0x18;
        private const int Contiguous = 0x19;
        private const int Separated = 0x1A;
        private const int BlackBackground = 0x1C;
        private const int NewBackground = 0x1D;
        private const int Hold = 0x1E;
        private const int Release = 0x1F;

        private TeletextBench _bench = null!;

        /// <summary>
        /// A new screen.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _bench = new TeletextBench();
        }

        /// <summary>
        /// Each of the 32 codes at the start of a row, with the letter A behind it. The code itself is a space;
        /// the A is white on black, in the colour of a letter colour code, in the second half's colour for a
        /// graphics colour (capitals stay letters), on white after a new background, and gone after conceal.
        /// </summary>
        [Test]
        public void EveryCode_AndTheLetterBehindIt([Range(0x00, 0x1F)] int code)
        {
            _bench.Chip.FlashVisible = true;
            _bench.Show(0, code, LetterA);
            uint[] expected = TeletextBench.Alone(LetterA, false, 7, 0);
            uint[] expectedCode = TeletextBench.Blank(0);
            if ((code & 0x0F) >= 1 && (code & 0x0F) <= 7)
            {
                expected = TeletextBench.Alone(LetterA, false, code & 7, 0);
            }
            else if (code == Conceal)
            {
                expected = TeletextBench.Blank(0);
            }
            else if (code == NewBackground)
            {
                expected = TeletextBench.Blank(7);
                expectedCode = TeletextBench.Blank(7);
            }

            Assert.That(_bench.Cell(0), Is.EqualTo(expectedCode), "the code itself");
            if (code == DoubleHeight)
            {
                Assert.That(_bench.Cell(1), Is.Not.EqualTo(expected), "the letter is stretched");
                return;
            }

            Assert.That(_bench.Cell(1), Is.EqualTo(expected), "the letter");
        }

        /// <summary>
        /// Every colour in front of every background: a new background takes the colour of the moment, from its own
        /// cell on, and a later colour code changes the letters only, from the next cell on.
        /// </summary>
        [Test]
        public void Background_IsTheColourOfTheMoment([Range(1, 7)] int background, [Range(1, 7)] int colour)
        {
            _bench.Show(0, background, NewBackground, colour, LetterF, 0x10 + colour, Mosaic, BlackBackground, Mosaic);
            Assert.That(_bench.Cell(0), Is.EqualTo(TeletextBench.Blank(0)), "before the new background");
            Assert.That(_bench.Cell(1), Is.EqualTo(TeletextBench.Blank(background)), "the code: set-at");
            Assert.That(_bench.Cell(2), Is.EqualTo(TeletextBench.Blank(background)), "the colour code");
            Assert.That(_bench.Cell(3), Is.EqualTo(TeletextBench.Alone(LetterF, false, colour, background)), "letter");
            Assert.That(_bench.Cell(4), Is.EqualTo(TeletextBench.Blank(background)), "the graphics colour code");
            Assert.That(_bench.Cell(5), Is.EqualTo(TeletextBench.Alone(Mosaic, true, colour, background)), "graphics");
            Assert.That(_bench.Cell(6), Is.EqualTo(TeletextBench.Blank(0)), "black background: set-at");
            Assert.That(_bench.Cell(7), Is.EqualTo(TeletextBench.Alone(Mosaic, true, colour, 0)), "graphics on black");
            Assert.That(_bench.Cell(39), Is.EqualTo(TeletextBench.Blank(0)), "to the end of the row");
        }

        /// <summary>
        /// "Those on the left are assumed at the start of every row": after a row with everything switched on the
        /// next one is white letters on black, steady, contiguous, with nothing held.
        /// </summary>
        [Test]
        public void NextRow_StartsAfresh()
        {
            _bench.Chip.FlashVisible = false;
            _bench.Show(0, 0x14, NewBackground, 0x11, Separated, Mosaic, Hold, Flash, Conceal);
            _bench.Show(1, LetterA, Mosaic, GraphicsWhite, Hold, Release, FullMosaic);
            Assert.That(_bench.Cell(39, 0), Is.EqualTo(TeletextBench.Blank(4)), "the background goes on to the end of the row");
            Assert.That(_bench.Cell(0, 1), Is.EqualTo(TeletextBench.Alone(LetterA, false, 7, 0)), "white on black, steady");
            Assert.That(_bench.Cell(1, 1), Is.EqualTo(TeletextBench.Alone(Mosaic, false, 7, 0)), "letters, no graphics");
            Assert.That(_bench.Cell(3, 1), Is.EqualTo(TeletextBench.Blank(0)), "nothing is held");
            Assert.That(_bench.Cell(5, 1), Is.EqualTo(TeletextBench.Blank(7)), "contiguous");
        }

        /// <summary>
        /// Fig. 3: bits 1, 2, 3, 4, 5 and 7 of the code are the blocks at the top left, top right, middle left,
        /// middle right, bottom left and bottom right. All 64 characters, contiguous and separated, looked at in
        /// the middle of each block.
        /// </summary>
        [Test]
        public void Graphics_AllSixtyFour([Values(false, true)] bool isSeparated)
        {
            int[] bits = { 0, 1, 2, 3, 4, 6 };
            for (int number = 0; number < 64; number++)
            {
                int code = 0x20 | (number & 0x1F) | ((number & 0x20) << 1);
                _bench.Show(0, 0x12, isSeparated ? Separated : Contiguous, code);
                uint[] cell = _bench.Cell(2);
                for (int block = 0; block < 6; block++)
                {
                    int x = (block & 1) == 0 ? 3 : 11;
                    int y = block < 2 ? 2 : block < 4 ? 9 : 16;
                    int expected = (code & (1 << bits[block])) != 0 ? 2 : 0;
                    Assert.That(cell[(y * SAA5050.CellWidth) + x], Is.EqualTo(TeletextBench.Colour(expected)), "code $" + code.ToString("X2") + " block " + block);
                }
            }
        }

        /// <summary>
        /// Codes 40 to 5F stay letters in graphics mode ("blast-through alphanumerics").
        /// </summary>
        [Test]
        public void Graphics_CapitalsStayLetters([Values(Contiguous, Separated)] int form)
        {
            for (int code = 0x40; code < 0x60; code++)
            {
                _bench.Show(0, 0x13, form, code);
                Assert.That(_bench.Cell(2), Is.EqualTo(TeletextBench.Alone(code, false, 3, 0)), "code $" + code.ToString("X2"));
            }
        }

        /// <summary>
        /// Fig. 4: contiguous blocks touch, so 1111111 fills the cell; separated ones have background between
        /// them, across and down.
        /// </summary>
        [Test]
        public void Separated_LeavesBackgroundBetweenTheBlocks()
        {
            _bench.Show(0, GraphicsWhite, FullMosaic, Separated, FullMosaic, Contiguous, FullMosaic);
            Assert.That(_bench.Cell(1), Is.EqualTo(TeletextBench.Blank(7)), "contiguous from the start");
            Assert.That(_bench.Cell(5), Is.EqualTo(TeletextBench.Blank(7)), "contiguous again");
            uint[] cell = _bench.Cell(3);
            uint black = TeletextBench.Colour(0);
            int gapsAcross = 0;
            for (int x = 4; x < 12; x++)
            {
                gapsAcross += cell[(2 * SAA5050.CellWidth) + x] == black ? 1 : 0;
            }

            int gapsDown = 0;
            bool last = false;
            for (int y = 2; y < 17; y++)
            {
                bool isGap = cell[(y * SAA5050.CellWidth) + 3] == black;
                gapsDown += isGap && !last ? 1 : 0;
                last = isGap;
            }

            Assert.That(gapsAcross, Is.GreaterThan(0), "between left and right");
            Assert.That(gapsDown, Is.EqualTo(2), "between top, middle and bottom");
        }

        /// <summary>
        /// Section 3.1.7: in hold mode every control code of a row in graphics mode shows the last graphics
        /// character. The code that begins the hold does so already; a graphics colour works from the next cell.
        /// </summary>
        [TestCase(0x00)]
        [TestCase(0x0A)]
        [TestCase(0x0B)]
        [TestCase(0x10)]
        [TestCase(0x11)]
        [TestCase(0x16)]
        [TestCase(Contiguous)]
        [TestCase(Separated)]
        [TestCase(0x1B)]
        [TestCase(BlackBackground)]
        [TestCase(Hold)]
        public void Hold_ShowsTheLastGraphics(int code)
        {
            _bench.Show(0, 0x12, Mosaic, Hold, code, code, OtherMosaic, code);
            int later = code >= 0x11 && code <= 0x17 ? code & 7 : 2;
            bool isSeparated = code == Separated;
            Assert.That(_bench.Cell(2), Is.EqualTo(TeletextBench.Alone(Mosaic, true, 2, 0)), "the hold code");
            Assert.That(_bench.Cell(3), Is.EqualTo(TeletextBench.Alone(Mosaic, true, 2, 0)), "the first code");
            Assert.That(_bench.Cell(4), Is.EqualTo(TeletextBench.Alone(Mosaic, true, later, 0)), "the second code");
            Assert.That(_bench.Cell(5), Is.EqualTo(TeletextBench.Alone(OtherMosaic, true, later, 0, isSeparated)), "a new graphics character");
            Assert.That(_bench.Cell(6), Is.EqualTo(TeletextBench.Alone(OtherMosaic, true, later, 0, isSeparated)), "it is held now");
        }

        /// <summary>
        /// A held character keeps the form it was first shown in, contiguous or separated, and takes the background
        /// of its new cell.
        /// </summary>
        [Test]
        public void Hold_KeepsTheForm([Values(false, true)] bool isSeparated)
        {
            _bench.Show(0, 0x12, isSeparated ? Separated : Contiguous, FullMosaic, Hold, isSeparated ? Contiguous : Separated, 0x11, NewBackground, 0x13, 0);
            Assert.That(_bench.Cell(4), Is.EqualTo(TeletextBench.Alone(FullMosaic, true, 2, 0, isSeparated)), "the code for the other form");
            Assert.That(_bench.Cell(5), Is.EqualTo(TeletextBench.Alone(FullMosaic, true, 2, 0, isSeparated)), "after it");
            Assert.That(_bench.Cell(8), Is.EqualTo(TeletextBench.Alone(FullMosaic, true, 3, 1, isSeparated)), "yellow on red");
        }

        /// <summary>
        /// Release works from the next cell: its own cell still shows the held character. A later hold brings the
        /// same character back ("not reset by a change in hold mode").
        /// </summary>
        [Test]
        public void Release_WorksFromTheNextCell()
        {
            _bench.Show(0, GraphicsWhite, Mosaic, Hold, Release, Hold, Release, 0);
            uint[] held = TeletextBench.Alone(Mosaic, true, 7, 0);
            Assert.That(_bench.Cell(3), Is.EqualTo(held), "release");
            Assert.That(_bench.Cell(4), Is.EqualTo(held), "hold again");
            Assert.That(_bench.Cell(5), Is.EqualTo(held), "release again");
            Assert.That(_bench.Cell(6), Is.EqualTo(TeletextBench.Blank(0)), "after it");
        }

        /// <summary>
        /// A letter colour ends the graphics from the next cell and the held character is gone, also when graphics
        /// come back. Without a graphics character, and in letters, a space is held. A capital between is no
        /// graphics character and is not held.
        /// </summary>
        [Test]
        public void Hold_EndsWithTheGraphics()
        {
            _bench.Show(0, GraphicsWhite, Mosaic, Hold, 0x07, 0, GraphicsWhite, 0, LetterA, 0, OtherMosaic, LetterA, 0);
            uint[] blank = TeletextBench.Blank(0);
            Assert.That(_bench.Cell(3), Is.EqualTo(TeletextBench.Alone(Mosaic, true, 7, 0)), "the letter colour itself");
            Assert.That(_bench.Cell(4), Is.EqualTo(blank), "in letters");
            Assert.That(_bench.Cell(5), Is.EqualTo(blank), "the graphics colour");
            Assert.That(_bench.Cell(6), Is.EqualTo(blank), "nothing held after the change");
            Assert.That(_bench.Cell(8), Is.EqualTo(blank), "a capital is not held");
            Assert.That(_bench.Cell(11), Is.EqualTo(TeletextBench.Alone(OtherMosaic, true, 7, 0)), "the last graphics character, not the capital");
        }

        /// <summary>
        /// Flash works from the next cell on letters, graphics and held graphics; while it is dark they are spaces
        /// on their background. Steady ends it.
        /// </summary>
        [Test]
        public void Flash_HidesTheCharacterOnly()
        {
            int[] codes = { 0x14, NewBackground, 0x13, Flash, LetterA, Mosaic, Hold, 0, Steady, LetterA };
            _bench.Chip.FlashVisible = true;
            _bench.Show(0, codes);
            Assert.That(_bench.Cell(4), Is.EqualTo(TeletextBench.Alone(LetterA, false, 3, 4)), "letter, light");
            Assert.That(_bench.Cell(9), Is.EqualTo(TeletextBench.Alone(LetterA, false, 3, 4)), "steady letter, light");
            _bench.Chip.FlashVisible = false;
            _bench.Show(0, codes);
            Assert.That(_bench.Cell(4), Is.EqualTo(TeletextBench.Blank(4)), "letter, dark");
            Assert.That(_bench.Cell(5), Is.EqualTo(TeletextBench.Blank(4)), "code 35, dark");
            Assert.That(_bench.Cell(9), Is.EqualTo(TeletextBench.Alone(LetterA, false, 3, 4)), "steady letter, dark");
            _bench.Show(0, GraphicsWhite, Mosaic, Hold, Flash, 0, Mosaic);
            Assert.That(_bench.Cell(3), Is.EqualTo(TeletextBench.Alone(Mosaic, true, 7, 0)), "the flash code itself");
            Assert.That(_bench.Cell(4), Is.EqualTo(TeletextBench.Blank(0)), "held graphics, dark");
            Assert.That(_bench.Cell(5), Is.EqualTo(TeletextBench.Blank(0)), "graphics, dark");
        }

        /// <summary>
        /// "Flash oscillator": light and dark in the ratio 3 to 1, always the same period. One picture is one frame of
        /// the machine.
        /// </summary>
        [Test]
        public void Flash_IsLightForThreeQuarters()
        {
            int light = 0;
            int firstStart = -1;
            int lastStart = -1;
            int periods = 0;
            int period = 0;
            bool last = true;
            for (int frame = 0; frame < 2000; frame++)
            {
                _bench.Chip.RenderFrame();
                bool isLight = _bench.Chip.FlashVisible;
                if (isLight && !last)
                {
                    if (lastStart >= 0)
                    {
                        Assert.That(period == 0 || frame - lastStart == period, Is.True, "the same period at frame " + frame);
                        period = frame - lastStart;
                        periods++;
                    }
                    else
                    {
                        firstStart = frame;
                    }

                    lastStart = frame;
                }

                last = isLight;
            }

            for (int frame = 0; frame < period; frame++)
            {
                _bench.Chip.RenderFrame();
                light += _bench.Chip.FlashVisible ? 1 : 0;
            }

            Assert.That(firstStart, Is.GreaterThan(0));
            Assert.That(periods, Is.GreaterThan(20), "it goes on");
            Assert.That((double)light / period, Is.EqualTo(0.75).Within(0.02), "part of the time it is light");
        }

        /// <summary>
        /// Section 3.1.6: the row with the code shows the upper half of each character, every line twice, the next
        /// row the lower half. Letters and graphics, both forms. The same codes stand in both rows, as programs for
        /// these machines have it.
        /// </summary>
        [TestCase(0x07, Contiguous, LetterA)]
        [TestCase(0x03, Contiguous, 0x67)]
        [TestCase(0x15, Contiguous, Mosaic)]
        [TestCase(0x12, Contiguous, OtherMosaic)]
        [TestCase(0x12, Separated, FullMosaic)]
        public void DoubleHeight_IsTheCharacterOverTwoRows(int colour, int form, int code)
        {
            int[] codes = { 0x04, NewBackground, colour, form, DoubleHeight, code };
            _bench.Show(3, codes);
            _bench.Show(4, codes);
            uint[] normal = TeletextBench.Alone(code, colour >= 0x10, colour & 7, 4, form == Separated);
            uint[] top = _bench.Cell(5, 3);
            uint[] bottom = _bench.Cell(5, 4);
            for (int y = 0; y < SAA5050.CellHeight * 2; y++)
            {
                for (int x = 0; x < SAA5050.CellWidth; x++)
                {
                    uint[] half = y < SAA5050.CellHeight ? top : bottom;
                    uint actual = half[(y % SAA5050.CellHeight * SAA5050.CellWidth) + x];
                    Assert.That(actual, Is.EqualTo(normal[(y / 2 * SAA5050.CellWidth) + x]), "line " + y + " dot " + x);
                }
            }
        }

        /// <summary>
        /// The other cells of the second row are spaces on the same background; the first row shows them as
        /// always. The row after the pair is a normal one, or begins a new pair.
        /// </summary>
        [Test]
        public void DoubleHeight_OtherCellsAndRows()
        {
            int[] codes = { 0x05, NewBackground, 0x02, LetterF, DoubleHeight, LetterA, NormalHeight, LetterF };
            for (int row = 6; row < 10; row++)
            {
                _bench.Show(row, codes);
            }

            _bench.Show(10, LetterF);
            uint[] letter = TeletextBench.Alone(LetterF, false, 2, 5);
            for (int row = 6; row < 10; row += 2)
            {
                Assert.That(_bench.Cell(3, row), Is.EqualTo(letter), "before the code, row " + row);
                Assert.That(_bench.Cell(7, row), Is.EqualTo(letter), "after normal height, row " + row);
                Assert.That(_bench.Cell(3, row + 1), Is.EqualTo(TeletextBench.Blank(5)), "before the code, row " + (row + 1));
                Assert.That(_bench.Cell(7, row + 1), Is.EqualTo(TeletextBench.Blank(5)), "after normal height, row " + (row + 1));
                Assert.That(_bench.Cell(5, row), Is.Not.EqualTo(_bench.Cell(5, row + 1)), "two halves, row " + row);
            }

            Assert.That(_bench.Cell(5, 8), Is.EqualTo(_bench.Cell(5, 6)), "the second pair: upper half");
            Assert.That(_bench.Cell(5, 9), Is.EqualTo(_bench.Cell(5, 7)), "the second pair: lower half");
            Assert.That(_bench.Cell(0, 10), Is.EqualTo(TeletextBench.Alone(LetterF, false, 7, 0)), "the row after the pairs");
        }

        /// <summary>
        /// Conceal works at once and on graphics too: a held character on the conceal code is gone, the background
        /// stays.
        /// </summary>
        [Test]
        public void Conceal_WorksInItsOwnCell()
        {
            _bench.Show(0, 0x14, NewBackground, 0x13, Mosaic, 0x13, 0x13, Hold, OtherMosaic, Conceal, OtherMosaic, LetterA);
            Assert.That(_bench.Cell(8), Is.EqualTo(TeletextBench.Blank(4)), "the conceal code");
            Assert.That(_bench.Cell(9), Is.EqualTo(TeletextBench.Blank(4)), "graphics");
            Assert.That(_bench.Cell(10), Is.EqualTo(TeletextBench.Blank(4)), "letter");
        }

        /// <summary>
        /// Fig. 4: the character 1111111 of the letters is a block that leaves background on all four sides; the
        /// one of the graphics fills the cell.
        /// </summary>
        [Test]
        public void BlockOfTheLetters_HasABorder()
        {
            _bench.Show(0, 0x7F);
            uint[] cell = _bench.Cell(0);
            uint black = TeletextBench.Colour(0);
            for (int x = 0; x < SAA5050.CellWidth; x++)
            {
                Assert.That(cell[((SAA5050.CellHeight - 1) * SAA5050.CellWidth) + x], Is.EqualTo(black), "last line");
            }

            for (int y = 0; y < SAA5050.CellHeight; y++)
            {
                Assert.That(cell[y * SAA5050.CellWidth], Is.EqualTo(black), "left side, line " + y);
                Assert.That(cell[(y * SAA5050.CellWidth) + SAA5050.CellWidth - 1], Is.EqualTo(black), "right side, line " + y);
            }

            Assert.That(cell[(9 * SAA5050.CellWidth) + 8], Is.EqualTo(TeletextBench.Colour(7)), "the middle");
            _bench.Show(0, Space);
            Assert.That(_bench.Cell(0), Is.EqualTo(TeletextBench.Blank(0)), "a space");
        }
    }
}
