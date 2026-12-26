//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sinclair.Tests
{
    [TestFixture]
    public class UlaRasteriseTests
    {
        private const int Border = UlaConstants.DefaultBorder;
        private const int Width = UlaConstants.ScreenWidth + (Border * 2);

        private static int Fb(int x, int y) => ((Border + y) * Width) + Border + x;

        [Test]
        public void TopLeftCell_RendersInkAndPaperFromBitmapPattern()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            byte[] ram = ula.ScreenRam;

            // Cell (0,0): bitmap byte 0xA0 = 1010_0000 at offset 0.
            ram[0] = 0xA0;
            // Attribute cell (0,0) at 0x1800: ink=2 (red), paper=5 (cyan), no bright/flash.
            ram[UlaConstants.AttributeOffset] = (byte)((5 << 3) | 2);

            uint[] fb = ula.GetDisplayBuffer()!;

            uint red = UlaPalette.Argb(2, false);
            uint cyan = UlaPalette.Argb(5, false);

            Assert.That(fb[Fb(0, 0)], Is.EqualTo(red), "bit7 set -> INK");
            Assert.That(fb[Fb(1, 0)], Is.EqualTo(cyan), "bit6 clear -> PAPER");
            Assert.That(fb[Fb(2, 0)], Is.EqualTo(red), "bit5 set -> INK");
            Assert.That(fb[Fb(3, 0)], Is.EqualTo(cyan), "bit4 clear -> PAPER");
        }

        [Test]
        public void Border_FillsAroundInnerScreen()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            ula.WritePort(0x00FE, 0x06);   // border yellow (6)
            uint[] fb = ula.GetDisplayBuffer()!;

            uint yellow = UlaPalette.Argb(6, false);
            Assert.That(fb[0], Is.EqualTo(yellow), "top-left corner is border");
            Assert.That(fb[fb.Length - 1], Is.EqualTo(yellow), "bottom-right corner is border");
        }

        [Test]
        public void FlashPhase_SwapsInkAndPaper()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            byte[] ram = ula.ScreenRam;

            ram[0] = 0x80;   // only bit7 set -> first pixel INK
            // ink=1 (blue), paper=4 (green), FLASH bit set.
            ram[UlaConstants.AttributeOffset] = (byte)(0x80 | (4 << 3) | 1);

            uint blue = UlaPalette.Argb(1, false);
            uint green = UlaPalette.Argb(4, false);

            // Phase 0 (not flashing yet): INK = blue.
            uint[] fb = ula.GetDisplayBuffer()!;
            Assert.That(fb[Fb(0, 0)], Is.EqualTo(blue));

            // Advance 16 frames to flip FLASH phase.
            for (int f = 0; f < UlaConstants.FlashPeriodFrames; f++)
                for (int t = 0; t < UlaConstants.TStatesPerFrame48K; t++) ula.Tick();

            fb = ula.GetDisplayBuffer()!;
            Assert.That(fb[Fb(0, 0)], Is.EqualTo(green), "FLASH phase swaps INK/PAPER");
        }

        [Test]
        public void Rasterise_ReusesSameBufferAcrossFrames_NoAlloc()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            uint[] first = ula.GetDisplayBuffer()!;
            uint[] second = ula.GetDisplayBuffer()!;
            Assert.That(ReferenceEquals(first, second), Is.True, "framebuffer must be cached, not reallocated");
        }
    }
}
