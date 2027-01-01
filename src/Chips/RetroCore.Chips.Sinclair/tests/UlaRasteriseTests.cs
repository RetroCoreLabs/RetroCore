//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sinclair.Tests
{
    /// <summary>
    /// The picture that comes out of bitmap, attributes, border and FLASH.
    /// </summary>
    [TestFixture]
    public class UlaRasteriseTests
    {
        /// <summary>
        /// A bit that is 1 shows INK, one that is 0 shows PAPER, and the highest bit is the leftmost pixel.
        /// </summary>
        [Test]
        public void TopLeftCell_RendersInkAndPaperFromBitmapPattern()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            ula.ScreenRam[0] = 0xA0;
            ula.ScreenRam[UlaConstants.AttributeOffset] = (5 << 3) | 2;
            UlaTestBeam.FinishFrame(ula);

            uint red = UlaPalette.Argb(2, false);
            uint cyan = UlaPalette.Argb(5, false);
            Assert.That(UlaTestBeam.Pixel(ula, 0, 0), Is.EqualTo(red), "bit 7 set: INK");
            Assert.That(UlaTestBeam.Pixel(ula, 1, 0), Is.EqualTo(cyan), "bit 6 clear: PAPER");
            Assert.That(UlaTestBeam.Pixel(ula, 2, 0), Is.EqualTo(red), "bit 5 set: INK");
            Assert.That(UlaTestBeam.Pixel(ula, 3, 0), Is.EqualTo(cyan), "bit 4 clear: PAPER");
        }

        /// <summary>
        /// A border colour that is not changed fills the whole border and nothing of the picture.
        /// </summary>
        [Test]
        public void Border_FillsAroundInnerScreen()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            ula.WritePort(0x00FE, 0x06);
            UlaTestBeam.FinishFrame(ula);

            uint yellow = UlaPalette.Argb(6, false);
            uint black = UlaPalette.Argb(0, false);
            for (int y = -UlaTestBeam.Border; y < UlaConstants.ScreenHeight + UlaTestBeam.Border; y++)
            {
                for (int x = -UlaTestBeam.Border; x < UlaConstants.ScreenWidth + UlaTestBeam.Border; x++)
                {
                    bool inside = x >= 0 && x < UlaConstants.ScreenWidth && y >= 0 && y < UlaConstants.ScreenHeight;
                    uint expected = inside ? black : yellow;
                    if (UlaTestBeam.Pixel(ula, x, y) != expected) Assert.Fail($"pixel {x},{y}");
                }
            }
        }

        /// <summary>
        /// FLASH: 16 frames as they are, 16 frames with INK and PAPER exchanged, and so on. Source: comp.sys.sinclair FAQ,
        /// "48K Spectrum".
        /// </summary>
        [Test]
        public void FlashPhase_SwapsInkAndPaper()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            ula.ScreenRam[0] = 0x80;
            ula.ScreenRam[UlaConstants.AttributeOffset] = 0x80 | (4 << 3) | 1;
            uint blue = UlaPalette.Argb(1, false);
            uint green = UlaPalette.Argb(4, false);

            for (int frame = 0; frame < 64; frame++)
            {
                UlaTestBeam.FinishFrame(ula);
                bool exchanged = (frame / 16) % 2 == 1;
                Assert.That(UlaTestBeam.Pixel(ula, 0, 0), Is.EqualTo(exchanged ? green : blue), $"INK pixel, frame {frame}");
                Assert.That(UlaTestBeam.Pixel(ula, 1, 0), Is.EqualTo(exchanged ? blue : green), $"PAPER pixel, frame {frame}");
            }
        }

        /// <summary>
        /// Every pixel of a picture with every kind of byte, against the layout in the BASIC manual: the lines of the
        /// bitmap in thirds, text rows and lines of a text row, the attributes in reading order.
        /// </summary>
        /// <param name="variant">
        /// Which ULA.
        /// </param>
        [TestCase(UlaVariant.Ula48K)]
        [TestCase(UlaVariant.Ula128K)]
        public void AWholePicture_IsShownAsTheManualSays(UlaVariant variant)
        {
            Ula ula = new Ula(variant);
            byte[] ram = ula.ScreenRam;
            new System.Random(1982).NextBytes(System.MemoryExtensions.AsSpan(ram, 0, UlaConstants.DisplayBytes));
            UlaTestBeam.FinishFrame(ula);

            for (int y = 0; y < 192; y++)
            {
                int third = y / 64;
                int textRow = (y / 8) % 8;
                int lineOfRow = y % 8;
                int bytes = (third * 2048) + (lineOfRow * 256) + (textRow * 32);
                for (int x = 0; x < 256; x++)
                {
                    bool ink = (ram[bytes + (x / 8)] & (128 >> (x % 8))) != 0;
                    byte attribute = ram[6144 + ((y / 8) * 32) + (x / 8)];
                    int colour = ink ? attribute % 8 : (attribute / 8) % 8;
                    uint expected = UlaPalette.Argb(colour, (attribute & 64) != 0);
                    if (UlaTestBeam.Pixel(ula, x, y) != expected) Assert.Fail($"pixel {x},{y}");
                }
            }
        }

        /// <summary>
        /// The host gets the same array until a new frame is finished.
        /// </summary>
        [Test]
        public void Rasterise_ReusesSameBufferAcrossFrames_NoAlloc()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            uint[] first = ula.GetDisplayBuffer()!;
            Assert.That(ula.GetDisplayBuffer(), Is.SameAs(first));
            UlaTestBeam.FinishFrame(ula);
            uint[] second = ula.GetDisplayBuffer()!;
            Assert.That(second, Is.Not.SameAs(first));
            UlaTestBeam.FinishFrame(ula);
            Assert.That(ula.GetDisplayBuffer(), Is.SameAs(first), "two pictures take turns");
        }
    }
}
