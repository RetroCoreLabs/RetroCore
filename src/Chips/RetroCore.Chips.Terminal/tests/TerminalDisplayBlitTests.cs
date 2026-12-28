//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Terminal.Terminals;
using NUnit.Framework;

namespace RetroCore.Chips.Terminal.Tests
{
    /// <summary>Render-path tests — covers the IDisplayChip surface.</summary>
    [TestFixture]
    public class TerminalDisplayBlitTests
    {
        [Test]
        public void Render_BlankTerminal_ProducesBuffer()
        {
            TerminalDisplay display = new TerminalDisplay(80, 25);

            uint[]? frame = display.GetDisplayBuffer();

            Assert.That(frame, Is.Not.Null);
            DisplayCapabilities caps = display.Capabilities;
            Assert.That(frame!.Length, Is.EqualTo(caps.Width * caps.Height));
        }

        [Test]
        public void Render_AfterWritingText_HasNonBlackPixels()
        {
            TerminalDisplay display = new TerminalDisplay(80, 25);

            // Write a few printable characters — at least one glyph should render.
            display.WriteByte((byte)'A');
            display.WriteByte((byte)'B');
            display.WriteByte((byte)'C');

            uint[]? frame = display.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null);

            // Find a foreground pixel in the top-left character cell area.
            bool foundForeground = false;
            DisplayCapabilities caps = display.Capabilities;
            int searchHeight = 25;
            int searchWidth = 64; // first ~4 glyph columns at 16 px
            for (int y = 0; y < searchHeight; y++)
            {
                for (int x = 0; x < searchWidth; x++)
                {
                    uint pixel = frame![y * caps.Width + x];
                    // Background is black (0xFF000000). Any other ARGB = foreground.
                    if (pixel != 0xFF000000)
                    {
                        foundForeground = true;
                        break;
                    }
                }
                if (foundForeground) break;
            }
            Assert.That(foundForeground, Is.True,
                "Expected at least one foreground pixel in top-left after writing 'ABC'.");
        }

        /// <summary>
        /// ESC[1m, bold, and ESC[4m, underline, are two of a VT100's own attributes; Turbo Pascal marks the
        /// letters of its menus with bold. They have to be seen in every colour the user can choose, white
        /// included.
        /// </summary>
        [Test]
        public void BoldAndUnderline_AreSeen_AndEndWithTheReset(
            [Values(1, 4)] int attribute,
            [Values(ColorStyle.GreenOnBlack, ColorStyle.GreenOnBlackReverse, ColorStyle.WhiteOnBlack, ColorStyle.WhiteOnBlackReverse)] ColorStyle style)
        {
            TerminalDisplay display = new TerminalDisplay(80, 25);
            display.Terminal.SetColor(style);
            string text = "A\u001b[" + attribute + "mA\u001b[0mA";
            for (int i = 0; i < text.Length; i++) display.WriteByte((byte)text[i]);

            uint[] frame = display.GetDisplayBuffer()!;
            int cell = display.Capabilities.Width / 80;
            int rows = display.Capabilities.Height / 25;
            int marked = 0;
            int after = 0;
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < cell; x++)
                {
                    uint plain = frame[y * display.Capabilities.Width + x];
                    if (frame[y * display.Capabilities.Width + cell + x] != plain) marked++;
                    if (frame[y * display.Capabilities.Width + 2 * cell + x] != plain) after++;
                }
            }
            Assert.That(marked, Is.GreaterThan(0), "the marked A differs from the plain one");
            Assert.That(after, Is.Zero, "the A after ESC[0m is plain again");
        }

        [Test]
        public void Capabilities_Reports_TextDisplayType()
        {
            TerminalDisplay display = new TerminalDisplay(80, 25);
            Assert.That(display.Capabilities.Type, Is.EqualTo(DisplayType.Text));
            Assert.That(display.Capabilities.ColorDepth, Is.EqualTo(32));
            Assert.That(display.Capabilities.Width, Is.GreaterThan(0));
            Assert.That(display.Capabilities.Height, Is.GreaterThan(0));
        }

        [Test]
        public void HasNewFrame_LatchesAndClears()
        {
            TerminalDisplay display = new TerminalDisplay(80, 25);
            // After construction the latch starts false.
            Assert.That(display.HasNewFrame, Is.False);

            display.WriteByte((byte)'X');
            Assert.That(display.HasNewFrame, Is.True, "WriteByte should set HasNewFrame.");
            Assert.That(display.HasNewFrame, Is.False, "Read should clear HasNewFrame.");
        }
    }
}
