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
    /// End-to-end bitmap-video validation through the REAL OS 1.20 + BASIC II ROMs:
    /// boots the machine, drives it into a bitmap MODE from the keyboard exactly as a
    /// user would, and asserts the per-scanline composite renders the real
    /// ROM-programmed field. Unlike <see cref="BbcBitmapVideoTests"/> (which pokes the
    /// CRTC / Video ULA registers directly and ticks the CRTC by hand) these exercise
    /// the whole real path — OS mode-change → CRTC + Video ULA programming → the
    /// clock-gated CRTC ticking inside the CPU run loop → per-scanline capture → render.
    /// </summary>
    /// <remarks>
    /// Needs the real (copyrighted) OS + BASIC ROMs in the machine's <c>ROMs/</c>
    /// folder; the tests are IGNORED (not failed) when they are absent so CI stays
    /// green, matching <see cref="BBCMicroBootTests"/>.
    /// </remarks>
    [TestFixture]
    public class BbcRealRomVideoTests
    {
        private const uint White = 0xFFFFFFFF;
        private const uint Blue = 0xFF0000FF;

        /// <summary>Count how many framebuffer pixels equal <paramref name="colour"/>.</summary>
        private static int CountColour(uint[] fb, uint colour)
        {
            int n = 0;
            for (int i = 0; i < fb.Length; i++)
                if (fb[i] == colour) n++;
            return n;
        }

        /// <summary>
        /// Drive the real OS into MODE 0 (the high-frequency 80-column bitmap mode,
        /// which clocks the CRTC at 2 MHz) and clear the screen to a background colour;
        /// the composite must leave the MODE 7 teletext path and render a real bitmap
        /// field filled with that colour. This validates the high-frequency bitmap path
        /// AND the CRTC clock-gating end-to-end: a 2 MHz field must complete once per
        /// 50 Hz frame or the per-scanline capture would only fill half the screen.
        /// </summary>
        [Test]
        [Timeout(60_000)]
        public void RealRom_ModeZero_BackgroundFill_RendersBitmapField()
        {
            BBCMicroMachine? machine = BbcTestHarness.BootToBasic();
            if (machine == null) return;
            BBCMicroMachine m = machine;

            BbcTestHarness.TypeLine(m, "MODE 0");
            BbcTestHarness.TypeLine(m, "COLOUR 129");   // text background = logical colour 1 (white in MODE 0)
            BbcTestHarness.TypeLine(m, "CLS");

            // A few more frames so a full bitmap field is captured and promoted.
            for (int frame = 0; frame < 8; frame++)
                m.Run(40_000);

            Assert.That(m.VideoUla.TeletextMode, Is.False,
                "MODE 0 must switch the Video ULA out of the teletext (MODE 7) path");

            uint[] fb = m.Display.GetDisplayBuffer()!;
            int white = CountColour(fb, White);
            Assert.That(white, Is.GreaterThan(fb.Length / 2),
                "MODE 0 cleared to background colour 1 must render a mostly-white bitmap field");
        }

        /// <summary>
        /// The faithful raster-split gate. Boots the real OS into MODE 0, then — while
        /// the CPU is running — remaps the background logical colour PARTWAY down each
        /// field via a real Video ULA palette write (<c>$FE21</c>), exactly as a
        /// machine-code raster-bar routine would. The completed field's top scanlines
        /// must keep the pre-split colour and the bottom scanlines show the post-split
        /// colour, proving the per-scanline capture works against the real ROM-programmed
        /// CRTC geometry and the clock-gated run loop, not just hand-built registers.
        /// </summary>
        [Test]
        [Timeout(60_000)]
        public void RealRom_ModeZero_MidFieldPaletteSwap_RendersRasterSplit()
        {
            BBCMicroMachine? machine = BbcTestHarness.BootToBasic();
            if (machine == null) return;
            BBCMicroMachine m = machine;

            BbcTestHarness.TypeLine(m, "MODE 0");

            // The whole screen is background logical colour 0; splitting colour 0's
            // palette mapping splits the whole field. Palette byte = (logical << 4) |
            // (flash << 3) | (physical ^ 7): logical 0 -> white is 0x00, -> blue is 0x03.
            const byte Logical0White = 0x00;
            const byte Logical0Blue = 0x03;

            int displayedLines = m.Crtc.VerticalDisplayed * m.Crtc.ScanlinesPerRow;
            int splitAt = displayedLines / 2;
            if (splitAt < 1) splitAt = 1;

            int lineInField = 0;
            // VSYNC fires near the bottom of each field, BEFORE the next field's line-0
            // capture — set the top (white) palette there so line 0 is captured white,
            // and reset the per-field line counter. The composite's own capture handlers
            // were subscribed first (in its ctor), so on the split scanline it captures
            // white before this handler swaps to blue — the split lands just below it.
            m.Crtc.OnVSync += level =>
            {
                if (!level) return;
                m.Bus.WriteMemory(0xFE21, Logical0White);
                lineInField = 0;
            };
            m.Crtc.OnDisplayEnable += active =>
            {
                if (!active) return;
                lineInField++;
                if (lineInField == splitAt)
                    m.Bus.WriteMemory(0xFE21, Logical0Blue);
            };

            // Run enough frames for several split fields to be captured and one promoted.
            for (int frame = 0; frame < 12; frame++)
                m.Run(40_000);

            uint[] fb = m.Display.GetDisplayBuffer()!;
            int w = BbcVideoOutput.FramebufferWidth;
            uint top = fb[30 * w + (w / 2)];        // ~6% down — well above the mid split
            uint bottom = fb[470 * w + (w / 2)];    // ~94% down — well below the mid split

            Assert.That(top, Is.EqualTo(White),
                "top scanlines must keep the pre-split (white) background palette");
            Assert.That(bottom, Is.EqualTo(Blue),
                "bottom scanlines must show the post-split (blue) background palette");
        }
    }
}
