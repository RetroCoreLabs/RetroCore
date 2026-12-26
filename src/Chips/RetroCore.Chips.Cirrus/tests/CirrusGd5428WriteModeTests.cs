//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Expected values from the CL-GD542X Technical Reference Manual, January 1994: GRB (9-32,
// 9-33), SR2 (5-7), GR0/GR1 (7-4, 7-5), GR5 write modes 4 and 5 (7-11), GR10/GR11 (9-37,
// 9-38), appendix D6 (colour expansion).
//

using NUnit.Framework;
using static RetroCore.Chips.Cirrus.Tests.CirrusGd5428RegisterTests;
using static RetroCore.Chips.Cirrus.Tests.CirrusGd5428RenderTests;

namespace RetroCore.Chips.Cirrus.Tests
{
    /// <summary>
    /// The CL-GD5428's extended CPU writes: BY8 and BY16 addressing, write modes 4 and 5 with
    /// the foreground and background colour registers and the eight-bit pixel mask, and write
    /// mode 1 through the eight-byte latches.
    /// </summary>
    [TestFixture]
    public class CirrusGd5428WriteModeTests
    {
        private const uint Window = 0xA0000;

        [Test]
        public void Mode4By8_OnesWriteTheForeground_ZerosLeaveThePixel()
        {
            CirrusGd5428 chip = Packed256();
            Fill(chip, 40, 8, 0x11);
            SetWritePath(chip, grb: 0x06, mode: 0x04, sr2: 0xFF);
            WriteGfx(chip, 0x01, 0x2A);

            chip.WriteByte(Window + 5, 0xA0);   // block 5 x 8 = byte 40; bits 7 and 5

            Assert.That(chip.PeekDisplayMemory(40), Is.EqualTo(0x2A), "the most significant bit is the first pixel");
            Assert.That(chip.PeekDisplayMemory(41), Is.EqualTo(0x11));
            Assert.That(chip.PeekDisplayMemory(42), Is.EqualTo(0x2A));
            Assert.That(chip.PeekDisplayMemory(47), Is.EqualTo(0x11));
            Assert.That(chip.PeekDisplayMemory(48), Is.EqualTo(0x00), "nothing past the eight-pixel block");
        }

        [Test]
        public void Mode5By8_ZerosWriteTheBackground()
        {
            CirrusGd5428 chip = Packed256();
            SetWritePath(chip, grb: 0x06, mode: 0x05, sr2: 0xFF);
            WriteGfx(chip, 0x00, 0x11);   // background (8 bits with GRB bit 2)
            WriteGfx(chip, 0x01, 0x22);   // foreground

            chip.WriteByte(Window, 0x0F);

            for (uint i = 0; i < 4; i++)
            {
                Assert.That(chip.PeekDisplayMemory(i), Is.EqualTo(0x11), "pixel " + i);
                Assert.That(chip.PeekDisplayMemory(i + 4), Is.EqualTo(0x22), "pixel " + (i + 4));
            }
        }

        // SR2 in the order of the data bits: bit 7 is the first pixel (CirrusGd5428.WriteModes.cs).
        [TestCase(0x01, 7u)]
        [TestCase(0x80, 0u)]
        [TestCase(0x10, 3u)]
        public void Sr2_IsAnEightBitPixelMask(int sr2, uint onlyPixel)
        {
            CirrusGd5428 chip = Packed256();
            SetWritePath(chip, grb: 0x06, mode: 0x05, sr2: (byte)sr2);
            WriteGfx(chip, 0x00, 0x33);
            WriteGfx(chip, 0x01, 0x33);

            chip.WriteByte(Window, 0xFF);

            for (uint i = 0; i < 8; i++)
            {
                Assert.That(chip.PeekDisplayMemory(i), Is.EqualTo(i == onlyPixel ? 0x33 : 0x00), "pixel " + i);
            }
        }

        /// <summary>
        /// A write Windows 95's Cirrus driver makes for the left edge of an icon label at 800 x
        /// 600: mask 3Fh (the first two pixels kept) and glyph bits 11h. Both set bits are inside
        /// the mask and are drawn: pixels 3 and 7.
        /// </summary>
        [Test]
        public void Mode4_LeftEdgeMaskOfAGlyph_DrawsEveryGlyphBit()
        {
            CirrusGd5428 chip = Packed256();
            SetWritePath(chip, grb: 0x06, mode: 0x04, sr2: 0x3F);
            WriteGfx(chip, 0x01, 0xFF);

            chip.WriteByte(Window, 0x11);

            for (uint i = 0; i < 8; i++)
            {
                Assert.That(chip.PeekDisplayMemory(i), Is.EqualTo(i == 3 || i == 7 ? 0xFF : 0x00), "pixel " + i);
            }
        }

        [Test]
        public void Mode5By16_SixteenBitPixels_WithTheHighBytesFromGr10AndGr11()
        {
            CirrusGd5428 chip = Packed256();
            SetWritePath(chip, grb: 0x14, mode: 0x05, sr2: 0xFF);
            WriteGfx(chip, 0x00, 0x34);   // background 1234h
            WriteGfx(chip, 0x10, 0x12);
            WriteGfx(chip, 0x01, 0xCD);   // foreground ABCDh
            WriteGfx(chip, 0x11, 0xAB);

            chip.WriteByte(Window + 2, 0x80);   // block 2 x 16 = byte 32

            Assert.That(chip.PeekDisplayMemory(32), Is.EqualTo(0xCD));
            Assert.That(chip.PeekDisplayMemory(33), Is.EqualTo(0xAB));
            Assert.That(chip.PeekDisplayMemory(34), Is.EqualTo(0x34));
            Assert.That(chip.PeekDisplayMemory(35), Is.EqualTo(0x12));
            Assert.That(chip.PeekDisplayMemory(46), Is.EqualTo(0x34), "pixel 7");
            Assert.That(chip.PeekDisplayMemory(47), Is.EqualTo(0x12));
            Assert.That(chip.PeekDisplayMemory(48), Is.EqualTo(0x00));
        }

        [Test]
        public void By16_EachSr2BitCoversTheTwoBytesOfOnePixel()
        {
            CirrusGd5428 chip = Packed256();
            SetWritePath(chip, grb: 0x14, mode: 0x04, sr2: 0x40);   // pixel 1
            WriteGfx(chip, 0x01, 0x55);
            WriteGfx(chip, 0x11, 0x66);

            chip.WriteByte(Window, 0xFF);

            Assert.That(chip.PeekDisplayMemory(0), Is.EqualTo(0x00));
            Assert.That(chip.PeekDisplayMemory(2), Is.EqualTo(0x55));
            Assert.That(chip.PeekDisplayMemory(3), Is.EqualTo(0x66));
            Assert.That(chip.PeekDisplayMemory(4), Is.EqualTo(0x00));
        }

        [Test]
        public void By8_TheBankIsAddedBeforeTheShift()
        {
            CirrusGd5428 chip = Packed256();
            SetWritePath(chip, grb: 0x06, mode: 0x04, sr2: 0xFF);
            WriteGfx(chip, 0x01, 0x77);
            WriteGfx(chip, 0x09, 0x01);   // 4 KB of CPU address

            chip.WriteByte(Window, 0x80);

            Assert.That(chip.PeekDisplayMemory(0x1000 * 8), Is.EqualTo(0x77));
        }

        [Test]
        public void Mode1By8_EightByteLatches_CopyABlock()
        {
            CirrusGd5428 chip = Packed256();
            for (uint i = 0; i < 8; i++)
            {
                WriteLinear(chip, i, (byte)(0x41 + i));
            }
            WriteGfx(chip, 0x09, 0x00);
            SetWritePath(chip, grb: 0x0E, mode: 0x01, sr2: 0xFF);

            chip.ReadByte(Window);           // block 0 into the latches
            chip.WriteByte(Window + 3, 0);   // block 3: bytes 24-31

            for (uint i = 0; i < 8; i++)
            {
                Assert.That(chip.PeekDisplayMemory(24 + i), Is.EqualTo(0x41 + i));
            }
        }

        [Test]
        public void Mode1By8_Sr2MasksTheCopiedPixels()
        {
            CirrusGd5428 chip = Packed256();
            for (uint i = 0; i < 8; i++)
            {
                WriteLinear(chip, i, 0x99);
            }
            WriteGfx(chip, 0x09, 0x00);
            SetWritePath(chip, grb: 0x0E, mode: 0x01, sr2: 0xF0);   // pixels 0-3

            chip.ReadByte(Window);
            chip.WriteByte(Window + 1, 0);

            Assert.That(chip.PeekDisplayMemory(8), Is.EqualTo(0x99));
            Assert.That(chip.PeekDisplayMemory(11), Is.EqualTo(0x99));
            Assert.That(chip.PeekDisplayMemory(12), Is.EqualTo(0x00));
        }

        [Test]
        public void ExtendedBitAlone_KeepsTheVgaWriteModes()
        {
            CirrusGd5428 chip = Packed256();
            SetWritePath(chip, grb: 0x04, mode: 0x00, sr2: 0x0F);
            chip.WriteByte(Window + 9, 0x5A);
            Assert.That(chip.PeekDisplayMemory(9), Is.EqualTo(0x5A));
        }

        [Test]
        public void PathsTheTrmDoesNotDescribe_StopLoudly()
        {
            CirrusGd5428 chip = Packed256();
            SetWritePath(chip, grb: 0x06, mode: 0x00, sr2: 0xFF);
            Assert.Throws<CirrusNotModeledException>(() => chip.WriteByte(Window, 0xFF), "write mode 0 with BY8");

            SetWritePath(chip, grb: 0x04, mode: 0x04, sr2: 0xFF);
            Assert.Throws<CirrusNotModeledException>(() => chip.WriteByte(Window, 0xFF), "mode 4 with no BY8/BY16");

            SetWritePath(chip, grb: 0x06, mode: 0x01, sr2: 0xFF);
            Assert.Throws<CirrusNotModeledException>(() => chip.WriteByte(Window, 0xFF), "mode 1 BY8 with four-byte latches");

            SetWritePath(chip, grb: 0x06, mode: 0x04, sr2: 0xFF);
            WriteSeq(chip, 0x07, 0x00);
            WriteSeq(chip, 0x04, 0x06);   // chain-4 off: planar
            Assert.Throws<CirrusNotModeledException>(() => chip.WriteByte(Window, 0xFF), "planar mode");
        }

        // ── Helpers ──

        private static CirrusGd5428 Packed256() => Mode640x480(sr7: 0x01, offset: 0x50);

        private static void SetWritePath(CirrusGd5428 chip, byte grb, byte mode, byte sr2)
        {
            WriteGfx(chip, 0x0B, grb);
            WriteGfx(chip, 0x05, (byte)(0x40 | mode));
            WriteSeq(chip, 0x02, sr2);
        }

        private static void Fill(CirrusGd5428 chip, uint start, uint count, byte value)
        {
            for (uint i = 0; i < count; i++)
            {
                WriteLinear(chip, start + i, value);
            }
            WriteGfx(chip, 0x09, 0x00);
        }
    }
}
