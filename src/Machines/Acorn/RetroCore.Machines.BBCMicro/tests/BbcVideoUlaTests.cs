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
    /// Unit tests for the Video ULA: control-register field decode, the palette +
    /// flash logic (with its one's-complement physical-colour quirk), and the
    /// choice of the four palette address bits out of a display byte (The Advanced User Guide
    /// for the BBC Microcomputer, chapter 19).
    /// </summary>
    [TestFixture]
    public class BbcVideoUlaTests
    {
        private const uint Black = 0xFF000000;
        private const uint Red = 0xFFFF0000;
        private const uint Green = 0xFF00FF00;
        private const uint Blue = 0xFF0000FF;
        private const uint Cyan = 0xFF00FFFF;
        private const uint White = 0xFFFFFFFF;

        [Test]
        public void Control_DecodesModeFields()
        {
            BbcVideoUla ula = new BbcVideoUla();

            // 0x9C = a typical MODE 0 control word: bitmap, high-frequency, mode
            // bits 3, cursor segment bit 7.
            ula.WriteControl(0x9C);
            Assert.That(ula.TeletextMode, Is.False);
            Assert.That(ula.HighFrequencyClock, Is.True);
            Assert.That(ula.ColourModeBits, Is.EqualTo(3));
            Assert.That(ula.PixelsPerByte, Is.EqualTo(8));
            Assert.That(ula.CursorSegments, Is.EqualTo(0x80));

            // Bit 1 selects teletext (MODE 7).
            ula.WriteControl(0x02);
            Assert.That(ula.TeletextMode, Is.True);

            // Low-frequency clock → 16 framebuffer pixels per byte.
            ula.WriteControl(0x00);
            Assert.That(ula.HighFrequencyClock, Is.False);
            Assert.That(ula.PixelsPerByte, Is.EqualTo(16));
        }

        [Test]
        public void Palette_MapsLogicalToPhysicalColour()
        {
            BbcVideoUla ula = new BbcVideoUla();

            // The register stores the ONE'S COMPLEMENT of the physical colour, so to
            // program physical P into logical L the low nibble is (P ^ 7).
            ula.WritePalette((byte)((1 << 4) | (1 ^ 7)));   // logical 1 -> red (1)
            ula.WritePalette((byte)((2 << 4) | (2 ^ 7)));   // logical 2 -> green (2)
            ula.WritePalette((byte)((3 << 4) | (4 ^ 7)));   // logical 3 -> blue (4)

            Assert.That(ula.Argb(1), Is.EqualTo(Red));
            Assert.That(ula.Argb(2), Is.EqualTo(Green));
            Assert.That(ula.Argb(3), Is.EqualTo(Blue));
        }

        [Test]
        public void Palette_FlashEntry_SwapsToComplementWhenFlashPhaseSet()
        {
            BbcVideoUla ula = new BbcVideoUla();

            // Logical 2 = flashing (bit 3 set) red. With the control flash bit clear it
            // shows red; when software sets the flash bit it swaps to the complement
            // (red 1 ^ 7 = cyan 6).
            ula.WritePalette((byte)((2 << 4) | 0x08 | (1 ^ 7)));
            Assert.That(ula.Argb(2), Is.EqualTo(Red), "flash phase 0 shows the physical colour");

            ula.WriteControl(0x01);   // flash-colour select on
            Assert.That(ula.Argb(2), Is.EqualTo(Cyan), "flash phase 1 shows the complement");

            ula.WriteControl(0x00);   // flash-colour select off again
            Assert.That(ula.Argb(2), Is.EqualTo(Red));
        }

        [Test]
        public void Reset_LeavesAllLogicalColoursWhite()
        {
            BbcVideoUla ula = new BbcVideoUla();
            ula.WritePalette((byte)((5 << 4) | (4 ^ 7)));   // dirty an entry
            ula.WriteControl(0x9C);

            ula.Reset();

            Assert.That(ula.Control, Is.EqualTo(0));
            // Power-on palette store is 0 → physical (0 ^ 7) = 7 = white for every entry.
            for (int logical = 0; logical < 16; logical++)
                Assert.That(ula.Argb(logical), Is.EqualTo(White), $"logical {logical}");
        }

        [Test]
        public void DecodeLogical_FinestMode_DeinterleavesPlaneBits()
        {
            BbcVideoUla ula = new BbcVideoUla();

            // Bits 7, 5, 3 and 1 are the logical colour (Advanced User Guide 19.2.2).
            Assert.That(ula.DecodeLogical(3, 0x00, 0), Is.EqualTo(0), "empty byte -> logical 0");
            Assert.That(ula.DecodeLogical(3, 0xFF, 0), Is.EqualTo(15), "full byte -> logical 15");
            Assert.That(ula.DecodeLogical(3, 0x80, 0), Is.EqualTo(8), "bit 7 only -> high plane of pixel 0");
            Assert.That(ula.DecodeLogical(3, 0x80, 1), Is.EqualTo(0), "bit 7 does not bleed into pixel 1");
            Assert.That(ula.DecodeLogical(3, 0x0F, 0), Is.EqualTo(3), "low nibble set -> planes 0+1 of pixel 0");
        }

        [Test]
        public void DecodeLogical_CoarsestMode_RepeatsAcrossTheByte()
        {
            BbcVideoUla ula = new BbcVideoUla();

            // Mode bits 0 are 10 characters in a line, an eighth of the pixel rate of mode bits 3
            // (Advanced User Guide 19.1.3), so eight steps in a row show one pixel.
            int expected = ula.DecodeLogical(3, 0xFF, 0);
            for (int c = 0; c < 8; c++)
                Assert.That(ula.DecodeLogical(0, 0xFF, c), Is.EqualTo(expected), $"column {c}");
        }

        /// <summary>
        /// The two pixels of a MODE 2 byte and the four of a MODE 1 byte come out at the right steps.
        /// </summary>
        /// <remarks>
        /// Advanced User Guide 19.1.7 gives the control words $F4 (MODE 2) and $D8 (MODE 1), and
        /// 19.2.2 the palette bits: all four in MODE 2, bits 7 and 5 in MODE 1.
        /// </remarks>
        [Test]
        public void DecodeLogical_Modes1And2_ShowEachPixelForItsWholeWidth()
        {
            BbcVideoUla ula = new BbcVideoUla();

            // Left pixel in bits 7, 5, 3, 1 = 1011 = 11, right pixel in bits 6, 4, 2, 0 = 0110 = 6.
            ula.WriteControl(0xF4);
            Assert.That(ula.PixelsPerByte, Is.EqualTo(8));
            for (int c = 0; c < 8; c++)
                Assert.That(ula.DecodeLogical(ula.ColourModeBits, 0b1001_1110, c), Is.EqualTo(c < 4 ? 11 : 6), $"MODE 2 step {c}");

            // Pixels 3, 0, 1, 2: the high bits 1001 in the upper half, the low bits 1010 in the lower.
            ula.WriteControl(0xD8);
            int[] pixels = { 3, 0, 1, 2 };
            for (int c = 0; c < 8; c++)
            {
                int logical = ula.DecodeLogical(ula.ColourModeBits, 0b1001_1010, c);
                Assert.That(((logical >> 2) & 2) | ((logical >> 1) & 1), Is.EqualTo(pixels[c / 2]), $"MODE 1 step {c}");
            }
        }
    }
}
