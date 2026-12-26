//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Expected values from the CL-GD542X Technical Reference Manual, January 1994: SR10-SR13
// (9-14 to 9-17), appendix D3 (cursor planes table D3-1, the pattern layout of sections 3 and
// 4, the order of its two halves taken from Cirrus's Windows 3.1 driver v1.43, see CirrusGd5428.Cursor.cs), SR7 (9-7, inverting 16-bit data; no cursor with 24-bit pixels).
//

using NUnit.Framework;
using static RetroCore.Chips.Cirrus.Tests.CirrusGd5428RegisterTests;
using static RetroCore.Chips.Cirrus.Tests.CirrusGd5428RenderTests;

namespace RetroCore.Chips.Cirrus.Tests
{
    /// <summary>
    /// The CL-GD5428's hardware cursor: the two pattern planes, the 32 x 32 and 64 x 64 layouts
    /// and pattern select, the three extra DAC colours, inverted display data, and the picture's
    /// edges.
    /// </summary>
    [TestFixture]
    public class CirrusGd5428CursorTests
    {
        private const uint SeqIndex = 0x3C4;
        private const uint SeqData = 0x3C5;
        private const uint DacWriteIndex = 0x3C8;
        private const uint DacReadIndex = 0x3C7;
        private const uint DacData = 0x3C9;

        // The top 16 KB of the 1 MB: where the patterns are (TRM D3-3).
        private const uint PatternArea = 0x100000 - 0x4000;

        private const uint Red = 0xFFFF0000u;
        private const uint Blue = 0xFF0000FFu;

        [Test]
        public void Cursor32_TheFourStatesOfTableD3_1()
        {
            CirrusGd5428 chip = WithCursorColours();
            // Line 0, first byte: plane 1 at +0, plane 0 at +128 (the order Cirrus's Windows driver uses; see CirrusGd5428.Cursor.cs).
            WriteLinear(chip, PatternArea + 128, 0xC0);   // pixels 0 and 1 have plane 0 set (the second half)
            WriteLinear(chip, PatternArea + 0, 0xA0);     // pixels 0 and 2 have plane 1 set (the first half)
            SetDac(chip, 0x2A, 0, 63, 0);                 // what pixel 2 inverts from
            SetDac(chip, 0xD5, 63, 63, 0);                // NOT 2Ah = D5h
            WriteLinear(chip, 50u * 640u + 102u, 0x2A);
            SetCursor(chip, 100, 50, 0x01);

            uint[] frame = chip.GetDisplayBuffer()!;
            int row = 50 * 640;
            Assert.That(frame[row + 100], Is.EqualTo(Blue), "1 and 1: cursor colour 1, DAC entry 257");
            Assert.That(frame[row + 101], Is.EqualTo(Red), "1 and 0: cursor colour 0, DAC entry 256");
            Assert.That(frame[row + 102], Is.EqualTo(0xFFFFFF00u), "0 and 1: the display data inverted");
            Assert.That(frame[row + 103], Is.EqualTo(Dac(chip, 0)), "0 and 0: transparent");
        }

        [Test]
        public void Cursor32_LinesAreFourBytesOfPlane1_AndPlane0Follows128BytesOn()
        {
            CirrusGd5428 chip = WithCursorColours();
            // Line 31, last byte, last bit: pixel (31, 31) in both planes.
            WriteLinear(chip, PatternArea + 31 * 4 + 3, 0x01);
            WriteLinear(chip, PatternArea + 128 + 31 * 4 + 3, 0x01);
            SetCursor(chip, 10, 20, 0x01);

            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(frame[(20 + 31) * 640 + 10 + 31], Is.EqualTo(Blue));
            Assert.That(frame[(20 + 31) * 640 + 10 + 30], Is.Not.EqualTo(Blue));
        }

        [Test]
        public void Cursor32_Sr13PicksOneOf64Patterns_256BytesApart()
        {
            CirrusGd5428 chip = WithCursorColours();
            WriteLinear(chip, PatternArea + 3 * 256 + 128, 0x80);   // pattern 3, pixel 0, plane 0
            SetCursor(chip, 0, 0, 0x01);
            WriteSeq(chip, 0x13, 0x03);

            Assert.That(chip.CursorPatternAddress, Is.EqualTo(PatternArea + 768));
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(frame[0], Is.EqualTo(Red));
        }

        [Test]
        public void Cursor64_LinesAreEightBytesOfPlane1_ThenEightOfPlane0()
        {
            CirrusGd5428 chip = WithCursorColours();
            // SR13 bits 5:2 = 1: the second 1 KB pattern. Pixel (63, 63): line 63, byte 7.
            uint pattern = PatternArea + 1024;
            WriteLinear(chip, pattern + 63 * 16 + 7, 0x01);
            WriteLinear(chip, pattern + 63 * 16 + 8 + 7, 0x01);
            // Pixel (8, 1) in plane 0 only: line 1, byte 1, top bit.
            WriteLinear(chip, pattern + 16 + 8 + 1, 0x80);
            SetCursor(chip, 200, 100, 0x05);
            WriteSeq(chip, 0x13, 0x04);

            Assert.That(chip.CursorSize, Is.EqualTo(64));
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(frame[(100 + 63) * 640 + 200 + 63], Is.EqualTo(Blue));
            Assert.That(frame[(100 + 1) * 640 + 200 + 8], Is.EqualTo(Red));
        }

        [Test]
        public void Cursor_AtTheRightAndBottomEdges_IsCutOff()
        {
            CirrusGd5428 chip = WithCursorColours();
            for (uint i = 0; i < 128; i++)
            {
                WriteLinear(chip, PatternArea + 128 + i, 0xFF);   // plane 0 all set: colour 0
            }
            SetCursor(chip, 630, 470, 0x01);

            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(frame[479 * 640 + 639], Is.EqualTo(Red), "the corner pixel is drawn");
            Assert.That(frame[470 * 640 + 629], Is.EqualTo(Dac(chip, 0)), "nothing left of the cursor");
            Assert.That(frame[0], Is.EqualTo(Dac(chip, 0)), "nothing wraps to the top left");
        }

        /// <summary>
        /// Interlaced (CR1A bit 0), 240 lines a field and 480 in the frame: the cursor Y counts
        /// lines of the frame, so Y = 300 is picture line 300, as Cirrus's Windows 3.1 driver
        /// v1.43 uses it (it centres the pointer of the interlaced 1024 x 768 mode at Y = 384).
        /// </summary>
        [Test]
        public void Interlaced_CursorYIsALineOfTheWholeFrame()
        {
            CirrusGd5428 chip = WithCursorColours();
            WriteCrtc(chip, 0x12, 0xEF);   // vertical display end 239: 240 lines a field
            WriteCrtc(chip, 0x07, 0x00);
            WriteCrtc(chip, 0x1A, 0x01);
            WriteLinear(chip, PatternArea + 128, 0x80);   // pixel (0, 0) of the pattern, plane 0
            SetCursor(chip, 100, 300, 0x01);

            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(chip.Capabilities.Height, Is.EqualTo(480), "both fields");
            Assert.That(frame[300 * 640 + 100], Is.EqualTo(Red), "drawn at frame line 300");
            Assert.That(frame[150 * 640 + 100], Is.EqualTo(Dac(chip, 0)), "not at field line 300 halved");
        }

        [Test]
        public void CursorOff_DrawsNothing()
        {
            CirrusGd5428 chip = WithCursorColours();
            WriteLinear(chip, PatternArea, 0xFF);
            SetCursor(chip, 0, 0, 0x00);
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(frame[0], Is.EqualTo(Dac(chip, 0)));
        }

        [Test]
        public void ExtraDacColours_AreReachedAtX0hXFhX2h_OnlyWithSr12Bit1()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x01, offset: 0x50);
            SetDac(chip, 0x30, 1, 2, 3);
            WriteSeq(chip, 0x12, 0x02);
            SetDac(chip, 0x30, 10, 20, 30);   // x0h: entry 256
            SetDac(chip, 0x4F, 40, 50, 60);   // xFh: entry 257
            SetDac(chip, 0x22, 7, 8, 9);      // x2h: entry 258

            chip.WritePort(DacReadIndex, 0x00);
            Assert.That(chip.ReadPort(DacData), Is.EqualTo(10));
            Assert.That(chip.ReadPort(DacData), Is.EqualTo(20));
            Assert.That(chip.ReadPort(DacData), Is.EqualTo(30));
            Assert.That(chip.GetExtraDacColour(1), Is.EqualTo(0xFFA2CBF3u), "40, 50, 60 of 63");
            Assert.That(chip.GetExtraDacColour(2), Is.EqualTo(0xFF1C2024u));

            WriteSeq(chip, 0x12, 0x00);
            chip.WritePort(DacReadIndex, 0x30);
            Assert.That(chip.ReadPort(DacData), Is.EqualTo(1), "the ordinary entry 30h was not written over");
            Assert.That(chip.ReadPort(DacData), Is.EqualTo(2));
            Assert.That(chip.ReadPort(DacData), Is.EqualTo(3));
        }

        [Test]
        public void Rgb565_InvertsTheSixteenBitData()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x03, offset: 0xA0);
            SetHiddenDac(chip, 0xE1);
            WriteLinear(chip, PatternArea, 0x80);   // pixel 0: plane 1 only, invert
            SetCursor(chip, 0, 0, 0x01);
            // Display memory is 0 there (black); inverted it is FFFFh, white in 5-6-5.
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(frame[0], Is.EqualTo(0xFFFFFFFFu));
            Assert.That(frame[1], Is.EqualTo(0xFF000000u));
        }

        [Test]
        public void Rgb888_HasNoCursor()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x05, offset: 0xF0);
            SetHiddenDac(chip, 0xE5);
            WriteLinear(chip, PatternArea, 0xFF);
            SetCursor(chip, 0, 0, 0x01);
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(frame[0], Is.EqualTo(0xFF000000u), "TRM 9-7: the cursor is not supported with 24-bit pixels");
        }

        // ── Helpers ──

        // A 640 x 480 x 256 picture, cursor colour 0 red and colour 1 blue in the extra DAC
        // entries, and DAC entry 0 left as it is.
        private static CirrusGd5428 WithCursorColours()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x01, offset: 0x50);
            WriteSeq(chip, 0x12, 0x02);
            SetDac(chip, 0x00, 63, 0, 0);
            SetDac(chip, 0x0F, 0, 0, 63);
            WriteSeq(chip, 0x12, 0x00);
            return chip;
        }

        // The cursor position with the 16-bit writes the TRM gives (9-14): index bits 7:5 the low
        // three bits; then SR12.
        private static void SetCursor(CirrusGd5428 chip, int x, int y, byte sr12)
        {
            chip.WritePort(SeqIndex, (byte)(((x & 7) << 5) | 0x10));
            chip.WritePort(SeqData, (byte)(x >> 3));
            chip.WritePort(SeqIndex, (byte)(((y & 7) << 5) | 0x11));
            chip.WritePort(SeqData, (byte)(y >> 3));
            WriteSeq(chip, 0x12, sr12);
        }

        // An ordinary DAC entry's colour, read back through the ports.
        private static uint Dac(CirrusGd5428 chip, byte index)
        {
            chip.WritePort(DacReadIndex, index);
            uint r = chip.ReadPort(DacData);
            uint g = chip.ReadPort(DacData);
            uint b = chip.ReadPort(DacData);
            r = (r << 2) | (r >> 4);
            g = (g << 2) | (g >> 4);
            b = (b << 2) | (b >> 4);
            return 0xFF000000u | (r << 16) | (g << 8) | b;
        }
    }
}
