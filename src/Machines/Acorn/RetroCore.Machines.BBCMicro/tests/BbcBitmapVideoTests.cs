//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Integration tests for the bitmap video path (MODES 0-6) through the composite
    /// <see cref="BbcVideoOutput"/>: programming the MC6845 + Video ULA + screen RAM
    /// directly (no ROM needed) and asserting the rendered framebuffer.
    /// </summary>
    [TestFixture]
    public class BbcBitmapVideoTests
    {
        private const uint White = 0xFFFFFFFF;
        private const uint Blue = 0xFF0000FF;
        private const uint Red = 0xFFFF0000;

        /// <summary>Program one MC6845 register through SHEILA ($FE00 = index, $FE01 = data).</summary>
        private static void Crtc(BBCMicroMachine m, byte register, byte value)
        {
            m.Bus.WriteMemory(0xFE00, register);
            m.Bus.WriteMemory(0xFE01, value);
        }

        /// <summary>Program a small bitmap geometry whose screen base is $3000 (the MODE 0-2 base).</summary>
        private static void ProgramSmallBitmap(BBCMicroMachine m)
        {
            Crtc(m, 1, 10);     // R1 horizontal displayed = 10 characters
            Crtc(m, 6, 4);      // R6 vertical displayed = 4 character rows
            Crtc(m, 9, 7);      // R9 max raster = 7 -> 8 scanlines per row
            Crtc(m, 12, 0x06);  // R12/R13 display start = 0x0600 -> (ma << 3) = $3000
            Crtc(m, 13, 0x00);
        }

        [Test]
        public void BitmapMode_RendersSolidColourFromScreenRam()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ProgramSmallBitmap(m);

            // Video ULA: bitmap (teletext off), high-frequency clock, mode bits 0.
            m.Bus.WriteMemory(0xFE20, 0x10);
            // Palette: logical 15 -> physical white. Low nibble = (7 ^ 7) = 0.
            m.Bus.WriteMemory(0xFE21, 0xF0);

            // Fill the screen RAM the geometry reads ($3000 upward) with 0xFF, which
            // decodes to logical 15 across every pixel.
            for (uint addr = 0x3000; addr < 0x3200; addr++)
                m.Bus.WriteMemory(addr, 0xFF);

            m.RenderVideoFrame();

            Assert.That(m.Display.HasNewFrame, Is.True);
            uint[] fb = m.Display.GetDisplayBuffer()!;
            int white = 0;
            for (int i = 0; i < fb.Length; i++) if (fb[i] == White) white++;
            Assert.That(white, Is.GreaterThan(fb.Length / 2),
                "a screen full of 0xFF in a white palette should render a mostly-white framebuffer");
        }

        [Test]
        public void BitmapMode_UsesProgrammedPalette()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ProgramSmallBitmap(m);

            m.Bus.WriteMemory(0xFE20, 0x10);   // bitmap, high-frequency, mode bits 0
            // Palette: logical 0 -> physical blue (4). Low nibble = (4 ^ 7) = 3.
            m.Bus.WriteMemory(0xFE21, 0x03);

            // Screen RAM 0x00 decodes to logical 0 everywhere.
            for (uint addr = 0x3000; addr < 0x3200; addr++)
                m.Bus.WriteMemory(addr, 0x00);

            m.RenderVideoFrame();

            uint[] fb = m.Display.GetDisplayBuffer()!;
            bool anyBlue = false;
            for (int i = 0; i < fb.Length; i++) if (fb[i] == Blue) { anyBlue = true; break; }
            Assert.That(anyBlue, Is.True, "logical colour 0 mapped to blue must paint the framebuffer blue");
        }

        /// <summary>
        /// A palette write PARTWAY down a field must produce a raster split: the
        /// scanlines scanned out before the write keep the old colour and the ones
        /// after it show the new colour. The pre-per-scanline renderer painted the
        /// whole field from the final register state, so it could never do this — this
        /// test is the regression gate for the per-scanline ULA snapshot capture.
        /// </summary>
        [Test]
        public void BitmapMode_MidFieldPaletteChange_RendersRasterSplit()
        {
            BBCMicroMachine m = new BBCMicroMachine();

            // A complete (if tiny) CRTC field: 8 displayed rows of 1 scanline each,
            // 10 character rows total, 4 character clocks per line.
            Crtc(m, 0, 3);      // R0 horizontal total -> 4 char clocks per line
            Crtc(m, 1, 2);      // R1 horizontal displayed = 2 characters
            Crtc(m, 2, 3);      // R2 horizontal sync position
            Crtc(m, 4, 9);      // R4 vertical total -> 10 character rows
            Crtc(m, 6, 8);      // R6 vertical displayed = 8 rows
            Crtc(m, 7, 8);      // R7 vertical sync position
            Crtc(m, 9, 0);      // R9 max raster = 0 -> 1 scanline per row
            Crtc(m, 12, 0x06);  // R12/R13 display start = 0x0600 -> (ma << 3) = $3000
            Crtc(m, 13, 0x00);

            // Bitmap, high-frequency, mode bits 0; screen RAM all 0x00 -> logical 0.
            m.Bus.WriteMemory(0xFE20, 0x10);
            m.Bus.WriteMemory(0xFE21, 0x03);   // logical 0 -> blue
            for (uint addr = 0x3000; addr < 0x3100; addr++)
                m.Bus.WriteMemory(addr, 0x00);

            // Drive the CRTC directly through whole fields. On the third field top the
            // measured field is promoted to the rendered ("ready") buffers; partway
            // through that measured field we flip logical 0 from blue to red. The
            // composite's capture handlers run before these (subscribed in its ctor),
            // so the scanline whose DISPEN edge triggers the change is captured blue
            // and the change lands on the following scanlines.
            int frames = 0;
            int displayedLines = 0;
            bool changed = false;
            m.Crtc.OnFrameComplete += () => frames++;
            m.Crtc.OnDisplayEnable += active =>
            {
                if (!active || frames != 2) return;
                displayedLines++;
                if (displayedLines == 4 && !changed)
                {
                    m.Bus.WriteMemory(0xFE21, 0x06);   // logical 0 -> red, mid field
                    changed = true;
                }
            };

            int guard = 0;
            while (frames < 3 && guard++ < 100_000)
                m.Crtc.Tick();

            Assert.That(changed, Is.True, "the mid-field palette change should have been triggered");

            m.RenderVideoFrame();

            uint[] fb = m.Display.GetDisplayBuffer()!;
            int w = BbcVideoOutput.FramebufferWidth;
            uint top = fb[30 * w + (w / 2)];        // near the top of the field
            uint bottom = fb[470 * w + (w / 2)];    // near the bottom of the field

            Assert.That(top, Is.EqualTo(Blue), "top scanlines keep the pre-split (blue) palette");
            Assert.That(bottom, Is.EqualTo(Red), "bottom scanlines show the post-split (red) palette");
        }

        /// <summary>
        /// Regression: a field captured while the ULA is in TELETEXT (MODE 7) must NOT be
        /// decoded through the bitmap path when the game switches to a bitmap mode — that
        /// produced garbage on the display "just when a game started" (the MODE 7 loader
        /// screen's RAM rendered as bitmap). The first bitmap frame must instead render
        /// the live bitmap state.
        /// </summary>
        [Test]
        public void TeletextCapturedField_ThenBitmap_RendersLiveBitmapNotGarbage()
        {
            BBCMicroMachine m = new BBCMicroMachine();

            // A complete tiny CRTC field (8 displayed rows of 1 scanline, 10 total).
            Crtc(m, 0, 3); Crtc(m, 1, 2); Crtc(m, 2, 3);
            Crtc(m, 4, 9); Crtc(m, 6, 8); Crtc(m, 7, 8); Crtc(m, 9, 0);
            Crtc(m, 12, 0x06); Crtc(m, 13, 0x00);   // start = 0x0600 -> $3000

            // Screen RAM all 0x00 -> logical 0; palette logical 0 -> blue.
            for (uint a = 0x3000; a < 0x3100; a++) m.Bus.WriteMemory(a, 0x00);
            m.Bus.WriteMemory(0xFE21, 0x03);         // logical 0 -> blue

            // Put the ULA in TELETEXT and scan two whole fields so the per-scanline
            // capture promotes a TELETEXT field into the "ready" buffers.
            m.Bus.WriteMemory(0xFE20, 0x02);         // teletext select
            for (int i = 0; i < 90; i++) m.Crtc.Tick();

            // Now switch the ULA to BITMAP and render. The ready field is teletext, so
            // the renderer must fall back to the live bitmap (blue), not the captured
            // teletext field.
            m.Bus.WriteMemory(0xFE20, 0x10);         // bitmap, high-frequency
            m.RenderVideoFrame();

            uint[] fb = m.Display.GetDisplayBuffer()!;
            int blue = 0;
            for (int i = 0; i < fb.Length; i++) if (fb[i] == Blue) blue++;
            Assert.That(blue, Is.GreaterThan(fb.Length / 2),
                "after a teletext field is captured then the ULA switches to bitmap, the frame " +
                "must render the live bitmap (mostly blue), not the teletext capture or black");
        }

        /// <summary>
        /// Regression: the per-scanline snapshot latches geometry once per field but reads
        /// screen RAM live at render time. When the program changes the screen-start (or
        /// mode) AFTER a field was captured — e.g. Exile clearing its title to build the
        /// f0-f7 menu — the stale geometry decoded the freshly rewritten RAM as garbage.
        /// The renderer must instead fall back to the live full-frame path.
        /// </summary>
        [Test]
        public void GeometryChangeAfterCapture_FallsBackToLiveState_NotGarbage()
        {
            BBCMicroMachine m = new BBCMicroMachine();

            Crtc(m, 0, 3); Crtc(m, 1, 2); Crtc(m, 2, 3);
            Crtc(m, 4, 9); Crtc(m, 6, 8); Crtc(m, 7, 8); Crtc(m, 9, 0);
            Crtc(m, 12, 0x06); Crtc(m, 13, 0x00);   // start = 0x0600 -> $3000

            m.Bus.WriteMemory(0xFE20, 0x10);         // bitmap, high-frequency
            m.Bus.WriteMemory(0xFE21, 0x03);         // logical 0  -> blue
            m.Bus.WriteMemory(0xFE21, 0xF0);         // logical 15 -> white
            for (uint a = 0x3000; a < 0x3100; a++) m.Bus.WriteMemory(a, 0x00);  // $3000 -> blue
            for (uint a = 0x3800; a < 0x3900; a++) m.Bus.WriteMemory(a, 0xFF);  // $3800 -> white

            // Capture a field at start $3000 (blue) into the ready buffers.
            for (int i = 0; i < 90; i++) m.Crtc.Tick();

            // Now move the screen start to $3800 (white). The captured field's start is
            // stale; the renderer must use the live state, showing white not blue.
            Crtc(m, 12, 0x07); Crtc(m, 13, 0x00);    // start = 0x0700 -> $3800
            m.RenderVideoFrame();

            uint[] fb = m.Display.GetDisplayBuffer()!;
            int white = 0, blue = 0;
            for (int i = 0; i < fb.Length; i++)
            {
                if (fb[i] == White) white++;
                else if (fb[i] == Blue) blue++;
            }
            Assert.That(white, Is.GreaterThan(blue),
                "after the screen-start changes, the frame must render the live screen " +
                "($3800 = white), not the stale captured field ($3000 = blue)");
        }

        [Test]
        public void TeletextBit_SwitchesBackToMode7Path()
        {
            BBCMicroMachine m = new BBCMicroMachine();

            // First render a bitmap field...
            ProgramSmallBitmap(m);
            m.Bus.WriteMemory(0xFE20, 0x10);
            m.Bus.WriteMemory(0xFE21, 0xF0);
            for (uint addr = 0x3000; addr < 0x3200; addr++)
                m.Bus.WriteMemory(addr, 0xFF);
            m.RenderVideoFrame();

            // ...then flip to teletext and render: the MODE 7 character at $7C00 must
            // now drive the output through the SAA5050.
            m.Bus.WriteMemory(0xFE20, 0x02);   // teletext select
            m.Bus.WriteMemory(0x7C00, (byte)'A');
            m.RenderVideoFrame();

            uint[] fb = m.Display.GetDisplayBuffer()!;
            bool anyWhite = false;
            for (int i = 0; i < fb.Length; i++) if (fb[i] == White) { anyWhite = true; break; }
            Assert.That(anyWhite, Is.True, "the teletext 'A' should render white glyph pixels");
        }

        // ── The cursor, the display signal and the addresses ─────────────────────

        private const uint Black = 0xFF000000;
        private const int Cells = 10;

        /// <summary>
        /// A screen of 10 cells by 4 rows, all zeros, drawn in blue, with the cursor in the third cell.
        /// </summary>
        /// <param name="linesPerRow">Lines in a character row.</param>
        private static BBCMicroMachine BlueScreen(int linesPerRow = 8)
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ProgramSmallBitmap(m);
            Crtc(m, 9, (byte)(linesPerRow - 1));
            m.Bus.WriteMemory(0xFE20, 0x10);
            m.Bus.WriteMemory(0xFE21, 0x03);        // logical 0 -> blue
            m.Bus.WriteMemory(0xFE21, 0xF0);        // logical 15 -> white
            for (uint addr = 0x3000; addr < 0x3200; addr++)
            {
                m.Bus.WriteMemory(addr, 0x00);
            }
            Crtc(m, 10, 0);
            Crtc(m, 11, 7);
            Crtc(m, 14, 0x06);
            Crtc(m, 15, 0x02);
            return m;
        }

        /// <summary>The colour in the middle of a cell in one line of the last picture.</summary>
        private static uint At(BBCMicroMachine m, int cell, int line, int linesPerRow = 8)
        {
            int x = ((cell * 2) + 1) * BbcVideoOutput.FramebufferWidth / (Cells * 2);
            int y = ((line * 2) + 1) * BbcVideoOutput.FramebufferHeight / (4 * linesPerRow * 2);
            return m.Display.GetDisplayBuffer()![(y * BbcVideoOutput.FramebufferWidth) + x];
        }

        /// <summary>
        /// Bits 7, 6 and 5 of the ULA's control register switch on the first, the second, and the third and fourth
        /// cell of the cursor: MODE 0 has $80, MODE 1 $C0, MODE 2 $E0 (Advanced User Guide 19.1.5 and 19.1.6). The
        /// cursor inverts the colour under it, blue to yellow.
        /// </summary>
        [TestCase(0x80, "x...")]
        [TestCase(0xC0, "xx..")]
        [TestCase(0xE0, "xxxx")]
        [TestCase(0x40, ".x..")]
        [TestCase(0x00, "....")]
        public void Cursor_ShowsInTheCellsTheControlBitsName(int bits, string expected)
        {
            BBCMicroMachine m = BlueScreen();
            m.Bus.WriteMemory(0xFE20, (byte)(0x10 | bits));
            m.RenderVideoFrame();

            char[] seen = new char[4];
            for (int i = 0; i < 4; i++)
            {
                seen[i] = At(m, 2 + i, 3) == 0xFFFFFF00 ? 'x' : '.';
            }
            Assert.That(new string(seen), Is.EqualTo(expected));
            Assert.That(At(m, 1, 3), Is.EqualTo(Blue), "the cell before it");
            Assert.That(At(m, 2, 11), Is.EqualTo(Blue), "the next row");
        }

        /// <summary>R10 and R11 give the first and the last line of the cursor.</summary>
        [Test]
        public void Cursor_CoversTheLinesOfItsRegisters()
        {
            BBCMicroMachine m = BlueScreen();
            m.Bus.WriteMemory(0xFE20, 0x90);
            Crtc(m, 10, 5);
            Crtc(m, 11, 6);
            m.RenderVideoFrame();
            for (int line = 0; line < 8; line++)
            {
                Assert.That(At(m, 2, line) != Blue, Is.EqualTo(line == 5 || line == 6), "line " + line);
            }
        }

        /// <summary>Bits 6-7 of R8 delay the cursor by that many cells, and 3 switches it off (HD6845 data sheet).</summary>
        [TestCase(0x00, 2)]
        [TestCase(0x40, 3)]
        [TestCase(0x80, 4)]
        [TestCase(0xC0, -1)]
        public void Cursor_IsDelayedByR8(int r8, int expected)
        {
            BBCMicroMachine m = BlueScreen();
            m.Bus.WriteMemory(0xFE20, 0x90);
            Crtc(m, 8, (byte)r8);
            m.RenderVideoFrame();
            int found = -1;
            for (int cell = 0; cell < Cells; cell++)
            {
                if (At(m, cell, 0) != Blue)
                {
                    found = cell;
                }
            }
            Assert.That(found, Is.EqualTo(expected));
        }

        /// <summary>Bits 4-5 of R8 both set hold the display enable signal off.</summary>
        [Test]
        public void DisplayOff_IsBlack()
        {
            BBCMicroMachine m = BlueScreen();
            Crtc(m, 8, 0x30);
            m.RenderVideoFrame();
            Assert.That(At(m, 5, 5), Is.EqualTo(Black));
        }

        /// <summary>MODES 3 and 6 have rows of ten lines, the last two of them dark.</summary>
        [Test]
        public void TenLineRows_EndWithTwoDarkLines()
        {
            BBCMicroMachine m = BlueScreen(10);
            m.RenderVideoFrame();
            for (int line = 0; line < 20; line++)
            {
                Assert.That(At(m, 5, line, 10), Is.EqualTo(line % 10 < 8 ? Blue : Black), "line " + line);
            }
        }

        /// <summary>Refresh address bit 13 selects the MODE 7 memory at $7C00, one byte for a cell.</summary>
        [Test]
        public void RefreshAddressBit13_ReadsTheTeletextMemory()
        {
            BBCMicroMachine m = BlueScreen();
            for (uint addr = 0x7C00; addr < 0x7C40; addr++)
            {
                m.Bus.WriteMemory(addr, 0x00);
            }
            m.Bus.WriteMemory(0x7C03, 0xFF);
            Crtc(m, 12, 0x28);
            m.RenderVideoFrame();
            for (int cell = 0; cell < Cells; cell++)
            {
                Assert.That(At(m, cell, 6), Is.EqualTo(cell == 3 ? White : Blue), "cell " + cell);
            }
        }

        /// <summary>
        /// A screen that runs past $7FFF goes on at its start address, which the two latch bits choose: $3000 for
        /// MODES 0-2, $4000 for MODE 3, $5800 for MODES 4 and 5, $6000 for MODE 6.
        /// </summary>
        /// <param name="latch4">Bit 4 of the addressable latch.</param>
        /// <param name="latch5">Bit 5 of it.</param>
        /// <param name="start">Where the screen goes on.</param>
        [TestCase(false, true, 0x3000)]
        [TestCase(false, false, 0x4000)]
        [TestCase(true, true, 0x5800)]
        [TestCase(true, false, 0x6000)]
        public void PastTheEndOfTheRam_GoesOnAtTheStartOfTheScreen(bool latch4, bool latch5, int start)
        {
            BBCMicroMachine m = BlueScreen();
            m.Bus.WriteMemory(0xFE42, 0x0F);                       // system VIA: PB0-PB3 drive the latch
            m.Bus.WriteMemory(0xFE40, (byte)(latch4 ? 0x0C : 0x04));
            m.Bus.WriteMemory(0xFE40, (byte)(latch5 ? 0x0D : 0x05));
            for (uint addr = 0x7F00; addr < 0x8000; addr++)
            {
                m.Bus.WriteMemory(addr, 0x00);
            }
            for (uint addr = 0; addr < 0x100; addr++)
            {
                m.Bus.WriteMemory((uint)start + addr, 0x00);
            }
            m.Bus.WriteMemory((uint)start, 0xFF);                  // its first line
            Crtc(m, 12, 0x0F);
            Crtc(m, 13, 0xFC);                                     // four cells before the end
            m.RenderVideoFrame();
            for (int cell = 0; cell < Cells; cell++)
            {
                Assert.That(At(m, cell, 0), Is.EqualTo(cell == 4 ? White : Blue), "cell " + cell);
            }
        }

        /// <summary>
        /// With interlaced sync and video (R8 bits 0-1 = 3) a field shows only the even or only the odd lines of
        /// the characters.
        /// </summary>
        [Test]
        public void InterlacedVideo_ShowsEveryOtherLineOfTheCharacter()
        {
            BBCMicroMachine m = BlueScreen();
            for (uint addr = 0x3000; addr < 0x3200; addr += 2)
            {
                m.Bus.WriteMemory(addr, 0xFF);      // even lines white
            }
            Crtc(m, 8, 3);
            m.RenderVideoFrame();
            uint seen = At(m, 5, 0);
            for (int line = 1; line < 16; line++)
            {
                Assert.That(At(m, 5, line), Is.EqualTo(seen), "line " + line);
            }
        }
    }
}
