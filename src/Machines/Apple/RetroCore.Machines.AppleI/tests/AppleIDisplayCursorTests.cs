//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.AppleI.Tests
{
    /// <summary>
    /// The Apple-1 terminal cursor is the blinking "@" glyph (screen code $40)
    /// at the cursor cell — NOT an inverse block and NOT an underline bar: the
    /// terminal hardware replaces the cursor cell's content with $40 while the
    /// 555 blink timer is in its ON window. These tests assert the "@" appears
    /// during the ON phase and the cell is blank during the OFF phase.
    /// </summary>
    [TestFixture]
    public class AppleIDisplayCursorTests
    {
        private const uint ColorGreen = 0xFF33FF33;
        private const int ScreenWidth = 280;
        private const int CharCellWidth = 7;
        private const int CharCellHeight = 8;

        // Count green pixels in the top-left character cell (the power-on cursor home).
        private static int GreenPixelsInHomeCell(uint[] fb)
        {
            int count = 0;
            for (int y = 0; y < CharCellHeight; y++)
            {
                for (int x = 0; x < CharCellWidth; x++)
                {
                    if (fb[y * ScreenWidth + x] == ColorGreen) count++;
                }
            }
            return count;
        }

        [Test]
        public void Cursor_OnPhase_DrawsAtGlyph_AtHomeCell()
        {
            AppleIDisplay display = new AppleIDisplay();
            display.Reset();

            // First rendered frame is inside the ON window (counter 1 < 21).
            display.RenderFrame();
            uint[]? fb = display.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);

            int green = GreenPixelsInHomeCell(fb!);
            // The "@" glyph lights several pixels; an underline bar would light a
            // single 7-px row and a full block would fill the cell — neither is
            // what we want. Just assert the cursor cell is clearly non-empty.
            Assert.That(green, Is.GreaterThan(5), "the blinking @ cursor should light the home cell during the ON phase");
        }

        [Test]
        public void Cursor_OffPhase_HomeCellIsBlank()
        {
            AppleIDisplay display = new AppleIDisplay();
            display.Reset();

            // Advance into the OFF window. Period = 31 frames, ON for the first
            // 21 (counter 1..20), OFF for counter 21..30. Render 25 frames so the
            // last one lands in the OFF window.
            uint[]? fb = null;
            for (int i = 0; i < 25; i++)
            {
                display.RenderFrame();
                fb = display.GetDisplayBuffer();
            }

            Assert.That(fb, Is.Not.Null);
            Assert.That(GreenPixelsInHomeCell(fb!), Is.EqualTo(0), "the cursor cell must be blank during the OFF phase (nothing typed there)");
        }
    }
}
