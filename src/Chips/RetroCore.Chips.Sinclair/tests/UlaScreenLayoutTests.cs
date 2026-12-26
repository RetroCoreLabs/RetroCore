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
    public class UlaScreenLayoutTests
    {
        // Byte offset within the screen bank for pixel (x,y).
        private static int PixelByteOffset(int x, int y) => UlaConstants.RowOffset(y) + (x >> 3);

        [Test]
        public void Pixel_0_0_MapsToBankStart()
        {
            Assert.That(PixelByteOffset(0, 0), Is.EqualTo(0x0000));
        }

        [Test]
        public void Pixel_255_0_MapsToEndOfFirstRow()
        {
            // x=255 -> column byte 31, row 0 offset 0.
            Assert.That(PixelByteOffset(255, 0), Is.EqualTo(31));
        }

        [Test]
        public void Pixel_0_191_MapsToLastScrambledRow()
        {
            // y=191 = 0xBF: (0xBF&0xC0)<<5 = 0x80<<5 = 0x1000; (0xBF&0x07)<<8 = 7<<8 = 0x700;
            //              (0xBF&0x38)<<2 = 0x38<<2 = 0xE0  => 0x1000|0x700|0xE0 = 0x17E0 = 6112.
            // (Last visible row lands in the third 2 KB block, near its end.)
            Assert.That(UlaConstants.RowOffset(191), Is.EqualTo(0x17E0));
        }

        [Test]
        public void AllBitmapOffsets_StayWithin6144()
        {
            for (int y = 0; y < UlaConstants.ScreenHeight; y++)
            {
                int last = UlaConstants.RowOffset(y) + 31;
                Assert.That(last, Is.LessThan(UlaConstants.BitmapBytes), $"row {y} byte exceeds bitmap region");
            }
        }

        [Test]
        public void RowOffsets_AreUniqueAcrossAll192Lines()
        {
            bool[] seen = new bool[UlaConstants.BitmapBytes];
            for (int y = 0; y < UlaConstants.ScreenHeight; y++)
            {
                int off = UlaConstants.RowOffset(y);
                Assert.That(seen[off], Is.False, $"row {y} offset {off} collided");
                seen[off] = true;
            }
        }

        [Test]
        public void DisplayFootprint_Is6912Bytes()
        {
            Assert.That(UlaConstants.DisplayBytes, Is.EqualTo(6912));
            Assert.That(UlaConstants.AttributeOffset, Is.EqualTo(0x1800));
        }
    }
}
