//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Expected values from the CL-GD542X Technical Reference Manual, January 1994, appendix D8 (the
// BitBLT engine) and GR20-GR39 (9-39 to 9-63). The raster-operation results are the second byte
// of each Microsoft raster-operation code in table D8-2 (the result for source CCh and
// destination AAh), so they come from the table and not from the engine's own formulas.
//

using NUnit.Framework;
using static RetroCore.Chips.Cirrus.Tests.CirrusGd5428RegisterTests;
using static RetroCore.Chips.Cirrus.Tests.CirrusGd5428RenderTests;

namespace RetroCore.Chips.Cirrus.Tests
{
    /// <summary>
    /// The CL-GD5428's BitBLT engine: the TRM's own examples (table D8-1 and the text expansion
    /// of table D8-9), the 16 raster operations, both directions, colour expansion, patterns,
    /// transparency, the CPU as source and destination, and start, suspend and reset.
    /// </summary>
    [TestFixture]
    public class CirrusGd5428BltTests
    {
        private const uint Window = 0xA0000;

        /// <summary>
        /// Table D8-1: 128 bytes x 64 lines from address 0 to 160200, both pitches 1600, SRCCOPY.
        /// The operation runs on the chip's clock, not inside the write that starts it.
        /// </summary>
        [Test]
        public void TableD8_1_SourceCopy_RunsOverTime()
        {
            CirrusGd5428 chip = Packed256();
            for (uint y = 0; y < 64; y++)
            {
                for (uint x = 0; x < 128; x++)
                {
                    Poke(chip, y * 1600 + x, (byte)(x + (y * 3)));
                }
            }
            SetBlt(chip, width: 128, height: 64, dstPitch: 1600, srcPitch: 1600, dst: 160200, src: 0, mode: 0x00, rop: 0x0D);
            WriteGfx(chip, 0x31, 0x02);

            Assert.That(ReadGfx(chip, 0x31), Is.EqualTo(0x0B), "started, busy, in progress");
            Assert.That(chip.PeekDisplayMemory(160200 + 63 * 1600 + 127), Is.EqualTo(0), "not done inside the write");

            int clocks = 128 * 64 / CirrusGd5428.BltBytesPerClock;
            RunClocks(chip, clocks - 1);
            Assert.That(ReadGfx(chip, 0x31) & 0x01, Is.EqualTo(1), "one clock short of the end");
            RunClocks(chip, 1);
            Assert.That(ReadGfx(chip, 0x31), Is.EqualTo(0x00), "done: GR31 bits 1, 0 and 3 clear");

            for (uint y = 0; y < 64; y++)
            {
                for (uint x = 0; x < 128; x += 9)
                {
                    Assert.That(chip.PeekDisplayMemory(160200 + y * 1600 + x), Is.EqualTo((byte)(x + (y * 3))), "line " + y + " byte " + x);
                }
            }
            Assert.That(chip.PeekDisplayMemory(160200 + 128), Is.EqualTo(0), "nothing past the width");
        }

        [TestCase(0x00, 0x00)]
        [TestCase(0x90, 0x11)]
        [TestCase(0x50, 0x22)]
        [TestCase(0xD0, 0x33)]
        [TestCase(0x09, 0x44)]
        [TestCase(0x0B, 0x55)]
        [TestCase(0x59, 0x66)]
        [TestCase(0xDA, 0x77)]
        [TestCase(0x05, 0x88)]
        [TestCase(0x95, 0x99)]
        [TestCase(0x06, 0xAA)]
        [TestCase(0xD6, 0xBB)]
        [TestCase(0x0D, 0xCC)]
        [TestCase(0xAD, 0xDD)]
        [TestCase(0x6D, 0xEE)]
        [TestCase(0x0E, 0xFF)]
        public void TableD8_2_EachRasterOperation(int rop, int expected)
        {
            CirrusGd5428 chip = Packed256();
            Poke(chip, 0x100, 0xCC);   // source
            Poke(chip, 0x200, 0xAA);   // destination
            SetBlt(chip, width: 1, height: 1, dstPitch: 0, srcPitch: 0, dst: 0x200, src: 0x100, mode: 0x00, rop: (byte)rop);
            RunBlt(chip);
            Assert.That(chip.PeekDisplayMemory(0x200), Is.EqualTo(expected));
        }

        [Test]
        public void UnlistedRasterOperation_StopsLoudly()
        {
            CirrusGd5428 chip = Packed256();
            SetBlt(chip, width: 1, height: 1, dstPitch: 0, srcPitch: 0, dst: 0, src: 0, mode: 0x00, rop: 0x12);
            Assert.Throws<CirrusNotModeledException>(() => WriteGfx(chip, 0x31, 0x02));
        }

        /// <summary>
        /// GR30 bit 0 walks backwards from the highest bytes, so an overlapping copy to the right
        /// moves the bytes before they are written over (D8-10, figure D8-3).
        /// </summary>
        [Test]
        public void Backwards_OverlappingCopyToTheRight_DoesNotSmear()
        {
            CirrusGd5428 chip = Packed256();
            for (uint y = 0; y < 2; y++)
            {
                for (uint x = 0; x < 8; x++)
                {
                    Poke(chip, 1000 + y * 640 + x, (byte)(0x10 * (y + 1) + x));
                }
            }
            // Highest bytes: line 1, byte 7 of the source and byte 7 + 3 of the destination.
            SetBlt(chip, width: 8, height: 2, dstPitch: 640, srcPitch: 640, dst: 1000 + 640 + 10, src: 1000 + 640 + 7, mode: 0x01, rop: 0x0D);
            RunBlt(chip);
            for (uint y = 0; y < 2; y++)
            {
                for (uint x = 0; x < 8; x++)
                {
                    Assert.That(chip.PeekDisplayMemory(1000 + y * 640 + 3 + x), Is.EqualTo((byte)(0x10 * (y + 1) + x)), "line " + y + " byte " + x);
                }
            }
        }

        /// <summary>
        /// Colour expansion from display memory, 8-bit pixels: the most significant bit of the
        /// first source byte is the first pixel; each line starts on a new source byte, the source
        /// pitch unused (D8-7, D8-8, 9-54).
        /// </summary>
        [Test]
        public void ColourExpansion8_FromDisplayMemory()
        {
            CirrusGd5428 chip = Packed256();
            Poke(chip, 0x4000, 0xA0);   // line 0, pixels 0-7: 1 0 1 0 0 0 0 0
            Poke(chip, 0x4001, 0x80);   // line 0, pixels 8-9 (and six unused bits)
            Poke(chip, 0x4002, 0x40);   // line 1, pixels 0-7
            Poke(chip, 0x4003, 0x40);   // line 1, pixels 8-9
            WriteGfx(chip, 0x00, 0x11);
            WriteGfx(chip, 0x01, 0x22);
            SetBlt(chip, width: 10, height: 2, dstPitch: 640, srcPitch: 999, dst: 0, src: 0x4000, mode: 0x80, rop: 0x0D);
            RunBlt(chip);
            Assert.That(chip.PeekDisplayMemory(0), Is.EqualTo(0x22));
            Assert.That(chip.PeekDisplayMemory(1), Is.EqualTo(0x11));
            Assert.That(chip.PeekDisplayMemory(2), Is.EqualTo(0x22));
            Assert.That(chip.PeekDisplayMemory(8), Is.EqualTo(0x22));
            Assert.That(chip.PeekDisplayMemory(9), Is.EqualTo(0x11));
            Assert.That(chip.PeekDisplayMemory(10), Is.EqualTo(0x00), "past the width");
            Assert.That(chip.PeekDisplayMemory(640 + 1), Is.EqualTo(0x22), "line 1 from the third source byte");
            Assert.That(chip.PeekDisplayMemory(640 + 9), Is.EqualTo(0x22));
        }

        /// <summary>
        /// Colour expansion from display memory at a source address that is not on a four-byte
        /// boundary: the CL-GD5426/28 reads the bytes from that address. Cirrus's Application
        /// Alert 5 (CL-GD543X Applications and Errata Book, April 1994), written for BitBLT
        /// programmers moving from the CL-GD5426/28 to the CL-GD5434, lists the four-byte rule
        /// for this case among the differences of the CL-GD5434. OS/2 Warp 3's Cirrus driver
        /// starts such a BitBLT at 974DAh in 640 x 480 x 65536 (measured 2026-11-20).
        /// </summary>
        [Test]
        public void ColourExpansion_FromAnUnalignedDisplaySource_ReadsFromThatByte()
        {
            CirrusGd5428 chip = Packed256();
            Poke(chip, 0x4000, 0xFF);   // the bytes before the source: all ones
            Poke(chip, 0x4001, 0xFF);
            Poke(chip, 0x4002, 0x40);   // line 0, pixels 0-7: 0 1 0 0 0 0 0 0
            Poke(chip, 0x4003, 0x80);   // line 1
            WriteGfx(chip, 0x00, 0x11);
            WriteGfx(chip, 0x01, 0x22);
            SetBlt(chip, width: 8, height: 2, dstPitch: 640, srcPitch: 0, dst: 0, src: 0x4002, mode: 0x80, rop: 0x0D);
            RunBlt(chip);
            Assert.That(chip.PeekDisplayMemory(0), Is.EqualTo(0x11), "pixel 0 from bit 7 of byte 4002h");
            Assert.That(chip.PeekDisplayMemory(1), Is.EqualTo(0x22), "pixel 1 from bit 6 of byte 4002h");
            Assert.That(chip.PeekDisplayMemory(2), Is.EqualTo(0x11));
            Assert.That(chip.PeekDisplayMemory(640), Is.EqualTo(0x22), "line 1 from byte 4003h");
            Assert.That(chip.PeekDisplayMemory(641), Is.EqualTo(0x11));
        }

        [Test]
        public void ColourExpansion16_TwoBytesAPixel_LowByteFirst()
        {
            CirrusGd5428 chip = Packed256();
            Poke(chip, 0x4000, 0x80);
            WriteGfx(chip, 0x00, 0x34);
            WriteGfx(chip, 0x10, 0x12);
            WriteGfx(chip, 0x01, 0xCD);
            WriteGfx(chip, 0x11, 0xAB);
            SetBlt(chip, width: 16, height: 1, dstPitch: 0, srcPitch: 0, dst: 0x100, src: 0x4000, mode: 0x90, rop: 0x0D);
            RunBlt(chip);
            Assert.That(chip.PeekDisplayMemory(0x100), Is.EqualTo(0xCD));
            Assert.That(chip.PeekDisplayMemory(0x101), Is.EqualTo(0xAB));
            Assert.That(chip.PeekDisplayMemory(0x102), Is.EqualTo(0x34));
            Assert.That(chip.PeekDisplayMemory(0x10F), Is.EqualTo(0x12));
        }

        /// <summary>
        /// Transparency set to the background colour gives an opaque foreground over an untouched
        /// background, the analogue of write mode 4 (D8-8).
        /// </summary>
        [Test]
        public void ColourExpansionWithTransparency_LeavesTheBackground()
        {
            CirrusGd5428 chip = Packed256();
            Poke(chip, 0x4000, 0x81);
            for (uint x = 0; x < 8; x++)
            {
                Poke(chip, x, 0x55);
            }
            WriteGfx(chip, 0x00, 0x11);   // background
            WriteGfx(chip, 0x01, 0x22);   // foreground
            WriteGfx(chip, 0x34, 0x11);   // transparent colour = background
            WriteGfx(chip, 0x35, 0x11);
            WriteGfx(chip, 0x38, 0x00);
            WriteGfx(chip, 0x39, 0x00);
            SetBlt(chip, width: 8, height: 1, dstPitch: 0, srcPitch: 0, dst: 0, src: 0x4000, mode: 0x88, rop: 0x0D);
            RunBlt(chip);
            Assert.That(chip.PeekDisplayMemory(0), Is.EqualTo(0x22));
            Assert.That(chip.PeekDisplayMemory(1), Is.EqualTo(0x55));
            Assert.That(chip.PeekDisplayMemory(6), Is.EqualTo(0x55));
            Assert.That(chip.PeekDisplayMemory(7), Is.EqualTo(0x22));
        }

        [Test]
        public void TransparencyMask_OnesAreDontCare()
        {
            CirrusGd5428 chip = Packed256();
            Poke(chip, 0x100, 0x1F);   // differs from the transparent colour 10h only in the masked bits
            Poke(chip, 0x101, 0x30);
            WriteGfx(chip, 0x34, 0x10);
            WriteGfx(chip, 0x38, 0x0F);
            SetBlt(chip, width: 2, height: 1, dstPitch: 0, srcPitch: 0, dst: 0x200, src: 0x100, mode: 0x08, rop: 0x0D);
            RunBlt(chip);
            Assert.That(chip.PeekDisplayMemory(0x200), Is.EqualTo(0x00), "matches under the mask: not written");
            Assert.That(chip.PeekDisplayMemory(0x201), Is.EqualTo(0x30));
        }

        /// <summary>
        /// An 8 x 8 pattern of 64 bytes (8-bit pixels) used over and over (D8-9).
        /// </summary>
        [Test]
        public void PatternFill8_RepeatsEveryEightPixelsAndLines()
        {
            CirrusGd5428 chip = Packed256();
            for (uint i = 0; i < 64; i++)
            {
                Poke(chip, 0x10000 + i, (byte)(0x80 + i));
            }
            SetBlt(chip, width: 20, height: 10, dstPitch: 640, srcPitch: 0, dst: 0, src: 0x10000, mode: 0x40, rop: 0x0D);
            RunBlt(chip);
            for (uint y = 0; y < 10; y++)
            {
                for (uint x = 0; x < 20; x++)
                {
                    Assert.That(chip.PeekDisplayMemory(y * 640 + x), Is.EqualTo((byte)(0x80 + ((y % 8) * 8) + (x % 8))), "x " + x + " y " + y);
                }
            }
        }

        /// <summary>
        /// A colour pattern is read linearly from its source address, which must be on a
        /// four-byte boundary (TRM 9-55, GR30 bit 6; Windows 95's Cirrus driver keeps its
        /// patterns at 90C08h).
        /// </summary>
        [TestCase(0x10008u)]
        [TestCase(0x10004u)]
        [TestCase(0x10000u)]
        public void PatternFill8_ReadLinearlyFromTheSourceAddress(uint source)
        {
            CirrusGd5428 chip = Packed256();
            for (uint i = 0; i < 80; i++)
            {
                Poke(chip, 0x10000 + i, (byte)(0x40 + i));
            }
            SetBlt(chip, width: 8, height: 9, dstPitch: 640, srcPitch: 0, dst: 0, src: source, mode: 0x40, rop: 0x0D);
            RunBlt(chip);
            for (uint y = 0; y < 9; y++)
            {
                for (uint x = 0; x < 8; x++)
                {
                    byte expected = (byte)(0x40 + (source - 0x10000) + ((y % 8) * 8) + x);
                    Assert.That(chip.PeekDisplayMemory(y * 640 + x), Is.EqualTo(expected), "x " + x + " y " + y);
                }
            }
        }

        /// <summary>
        /// A pattern off the boundary GR30 bit 6 asks for (four bytes for a colour pattern,
        /// eight for colour expansion) is not described for the CL-GD5428 and stops loudly.
        /// </summary>
        [TestCase(0x1000Bu, 0x40)]
        [TestCase(0x10002u, 0x40)]
        [TestCase(0x10004u, 0xC0)]
        public void Pattern_OffItsBoundary_StopsLoudly(uint source, int mode)
        {
            CirrusGd5428 chip = Packed256();
            SetBlt(chip, width: 8, height: 8, dstPitch: 640, srcPitch: 0, dst: 0, src: source, mode: (byte)mode, rop: 0x0D);
            Assert.Throws<CirrusNotModeledException>(() => RunBlt(chip));
        }

        [Test]
        public void PatternWithColourExpansion_EightBytesOfBits()
        {
            CirrusGd5428 chip = Packed256();
            for (uint i = 0; i < 8; i++)
            {
                Poke(chip, 0x10000 + i, (byte)(0x80 >> (int)i));   // a diagonal
            }
            WriteGfx(chip, 0x00, 0x00);
            WriteGfx(chip, 0x01, 0x0F);
            SetBlt(chip, width: 16, height: 9, dstPitch: 640, srcPitch: 0, dst: 0, src: 0x10000, mode: 0xC0, rop: 0x0D);
            RunBlt(chip);
            Assert.That(chip.PeekDisplayMemory(0), Is.EqualTo(0x0F));
            Assert.That(chip.PeekDisplayMemory(8), Is.EqualTo(0x0F), "the pattern repeats across");
            Assert.That(chip.PeekDisplayMemory(640 + 1), Is.EqualTo(0x0F));
            Assert.That(chip.PeekDisplayMemory(640 + 0), Is.EqualTo(0x00));
            Assert.That(chip.PeekDisplayMemory(8 * 640 + 0), Is.EqualTo(0x0F), "line 8 is pattern row 0 again");
        }

        /// <summary>
        /// System-to-screen copy: the CPU's writes anywhere in the window are the source, not
        /// display memory; each line takes whole double words and ignores the extra bytes (D8-10,
        /// D8-11).
        /// </summary>
        [Test]
        public void SystemSource_Plain_LinesAreWholeDoubleWords()
        {
            CirrusGd5428 chip = Packed256();
            SetBlt(chip, width: 6, height: 2, dstPitch: 640, srcPitch: 0, dst: 0x2000, src: 0, mode: 0x04, rop: 0x0D);
            WriteGfx(chip, 0x31, 0x02);
            for (int i = 0; i < 16; i++)
            {
                Assert.That(ReadGfx(chip, 0x31) & 0x01, Is.EqualTo(1), "busy until the last double word, byte " + i);
                chip.WriteByte(Window + 0x10, (byte)(0x40 + i));
            }
            Assert.That(ReadGfx(chip, 0x31), Is.EqualTo(0x00));
            Assert.That(chip.PeekDisplayMemory(0x2000), Is.EqualTo(0x40));
            Assert.That(chip.PeekDisplayMemory(0x2005), Is.EqualTo(0x45));
            Assert.That(chip.PeekDisplayMemory(0x2006), Is.EqualTo(0x00), "bytes 6 and 7 of the line are thrown away");
            Assert.That(chip.PeekDisplayMemory(0x2000 + 640), Is.EqualTo(0x48), "line 1 starts with the next double word");
            Assert.That(chip.PeekDisplayMemory(0x10), Is.EqualTo(0x00), "the window address was not written");

            chip.WriteByte(Window + 0x10, 0x99);
            Assert.That(chip.PeekDisplayMemory(0x10), Is.EqualTo(0x99), "after the operation, writes reach memory again");
        }

        /// <summary>
        /// Table D8-9: 150 x 25 pixels expanded from system memory, destination pitch 1024. The
        /// lines' bits follow one another byte by byte (figure D8-4): 19 bytes a line, 475 in all,
        /// sent as 119 double words with the last byte thrown away.
        /// </summary>
        [Test]
        public void TableD8_9_TextExpansionFromSystemMemory()
        {
            CirrusGd5428 chip = Packed256();
            WriteGfx(chip, 0x00, 0x01);
            WriteGfx(chip, 0x01, 0x0E);
            SetBlt(chip, width: 150, height: 25, dstPitch: 1024, srcPitch: 0, dst: 0x8000, src: 0, mode: 0x84, rop: 0x0D);
            WriteGfx(chip, 0x31, 0x02);
            for (int i = 0; i < 119 * 4; i++)
            {
                // Byte 19 (line 1's first eight pixels) is 80h, everything else 00h but the last.
                byte value = i == 19 ? (byte)0x80 : (byte)0x00;
                if (i == 18) value = 0xFF;   // line 0, pixels 144-149 set, the two spare bits too
                chip.WriteByte(Window, value);
            }
            Assert.That(ReadGfx(chip, 0x31), Is.EqualTo(0x00), "done after 119 double words");
            Assert.That(chip.PeekDisplayMemory(0x8000 + 144), Is.EqualTo(0x0E));
            Assert.That(chip.PeekDisplayMemory(0x8000 + 149), Is.EqualTo(0x0E));
            Assert.That(chip.PeekDisplayMemory(0x8000 + 150), Is.EqualTo(0x00), "the spare bits do not draw");
            Assert.That(chip.PeekDisplayMemory(0x8000 + 1024), Is.EqualTo(0x0E), "line 1 starts at byte 19");
            Assert.That(chip.PeekDisplayMemory(0x8000 + 1025), Is.EqualTo(0x01));
            Assert.That(chip.PeekDisplayMemory(0x8000 + 24 * 1024 + 149), Is.EqualTo(0x01), "the last line is drawn");
            Assert.That(chip.PeekDisplayMemory(0), Is.EqualTo(0x00), "no CPU byte reached display memory");
        }

        [Test]
        public void SystemDestination_ReadsTheResults_LinesFilledToDoubleWords()
        {
            CirrusGd5428 chip = Packed256();
            for (uint i = 0; i < 5; i++)
            {
                Poke(chip, 0x300 + i, (byte)(0x60 + i));
                Poke(chip, 0x300 + 640 + i, (byte)(0x70 + i));
            }
            SetBlt(chip, width: 5, height: 2, dstPitch: 0, srcPitch: 640, dst: 0, src: 0x300, mode: 0x02, rop: 0xD0);
            WriteGfx(chip, 0x31, 0x02);
            byte[] read = new byte[16];
            for (int i = 0; i < 16; i++)
            {
                read[i] = chip.ReadByte(Window + 0x20);
            }
            Assert.That(read[0], Is.EqualTo(0x9F), "NOTSRCCOPY");
            Assert.That(read[4], Is.EqualTo(0x9B));
            Assert.That(read[8], Is.EqualTo(0x8F), "line 1 after a double word of line 0");
            Assert.That(ReadGfx(chip, 0x31), Is.EqualTo(0x00));
        }

        [Test]
        public void SystemDestination_WithARopThatReadsD_StopsLoudly()
        {
            CirrusGd5428 chip = Packed256();
            SetBlt(chip, width: 4, height: 1, dstPitch: 0, srcPitch: 0, dst: 0, src: 0, mode: 0x02, rop: 0x59);
            Assert.Throws<CirrusNotModeledException>(() => WriteGfx(chip, 0x31, 0x02));
        }

        [Test]
        public void ColourExpansionBackwards_StopsLoudly()
        {
            CirrusGd5428 chip = Packed256();
            SetBlt(chip, width: 8, height: 1, dstPitch: 0, srcPitch: 0, dst: 0x100, src: 0x4000, mode: 0x81, rop: 0x0D);
            Assert.Throws<CirrusNotModeledException>(() => WriteGfx(chip, 0x31, 0x02));
        }

        /// <summary>
        /// Writing GR31 bit 1 = 0 suspends at the end of the current line: bit 0 clears, bit 3
        /// stays; writing it to 1 resumes (9-57, D8-11).
        /// </summary>
        [Test]
        public void Suspend_StopsAtTheEndOfTheLine_AndResumes()
        {
            CirrusGd5428 chip = Packed256();
            for (uint i = 0; i < 64; i++)
            {
                Poke(chip, i, 0x77);
                Poke(chip, 64 + i, 0x77);
            }
            SetBlt(chip, width: 64, height: 2, dstPitch: 64, srcPitch: 64, dst: 0x1000, src: 0, mode: 0x00, rop: 0x0D);
            WriteGfx(chip, 0x31, 0x02);
            RunClocks(chip, 2);                // 16 bytes into line 0
            WriteGfx(chip, 0x31, 0x00);
            RunClocks(chip, 100);
            Assert.That(ReadGfx(chip, 0x31), Is.EqualTo(0x08), "suspended: not busy, still in progress");
            Assert.That(chip.PeekDisplayMemory(0x1000 + 63), Is.EqualTo(0x77), "line 0 finished");
            Assert.That(chip.PeekDisplayMemory(0x1000 + 64), Is.EqualTo(0x00), "line 1 not started");

            WriteGfx(chip, 0x31, 0x02);
            RunClocks(chip, 100);
            Assert.That(ReadGfx(chip, 0x31), Is.EqualTo(0x00));
            Assert.That(chip.PeekDisplayMemory(0x1000 + 127), Is.EqualTo(0x77));
        }

        [Test]
        public void Reset_StopsForGood_AndClearsTheStatus()
        {
            CirrusGd5428 chip = Packed256();
            Poke(chip, 0, 0x77);
            Poke(chip, 640, 0x77);
            SetBlt(chip, width: 640, height: 2, dstPitch: 640, srcPitch: 640, dst: 0x10000, src: 0, mode: 0x00, rop: 0x0D);
            WriteGfx(chip, 0x31, 0x02);
            RunClocks(chip, 1);
            WriteGfx(chip, 0x31, 0x04);
            Assert.That(ReadGfx(chip, 0x31) & 0x09, Is.EqualTo(0x00));
            WriteGfx(chip, 0x31, 0x00);
            RunClocks(chip, 1000);
            Assert.That(chip.PeekDisplayMemory(0x10000 + 640), Is.EqualTo(0x00), "line 1 was never copied");
        }

        // ── Helpers ──

        private static CirrusGd5428 Packed256() => Mode640x480(sr7: 0x01, offset: 0x50);

        private static void Poke(CirrusGd5428 chip, uint address, byte value)
        {
            WriteLinear(chip, address, value);
            WriteGfx(chip, 0x09, 0x00);
        }

        private static void SetBlt(CirrusGd5428 chip, int width, int height, int dstPitch, int srcPitch, uint dst, uint src, byte mode, byte rop)
        {
            WriteGfx(chip, 0x20, (byte)(width - 1));
            WriteGfx(chip, 0x21, (byte)((width - 1) >> 8));
            WriteGfx(chip, 0x22, (byte)(height - 1));
            WriteGfx(chip, 0x23, (byte)((height - 1) >> 8));
            WriteGfx(chip, 0x24, (byte)dstPitch);
            WriteGfx(chip, 0x25, (byte)(dstPitch >> 8));
            WriteGfx(chip, 0x26, (byte)srcPitch);
            WriteGfx(chip, 0x27, (byte)(srcPitch >> 8));
            WriteGfx(chip, 0x28, (byte)dst);
            WriteGfx(chip, 0x29, (byte)(dst >> 8));
            WriteGfx(chip, 0x2A, (byte)(dst >> 16));
            WriteGfx(chip, 0x2C, (byte)src);
            WriteGfx(chip, 0x2D, (byte)(src >> 8));
            WriteGfx(chip, 0x2E, (byte)(src >> 16));
            WriteGfx(chip, 0x30, mode);
            WriteGfx(chip, 0x32, rop);
        }

        // Starts the operation and runs the chip's clock until GR31 bit 0 clears.
        private static void RunBlt(CirrusGd5428 chip)
        {
            WriteGfx(chip, 0x31, 0x02);
            int guard = 0;
            while ((ReadGfx(chip, 0x31) & 0x01) != 0)
            {
                chip.Tick();
                Assert.That(++guard, Is.LessThan(1_000_000), "the operation never finished");
            }
        }

        private static void RunClocks(CirrusGd5428 chip, int clocks)
        {
            for (int i = 0; i < clocks; i++)
            {
                chip.Tick();
            }
        }
    }
}
