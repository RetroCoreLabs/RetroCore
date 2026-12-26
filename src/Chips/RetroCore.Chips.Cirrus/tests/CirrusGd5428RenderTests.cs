//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Pixel layouts from the CL-GD542X Technical Reference Manual, January 1994, appendix D1
// sections 4-7; the register values that select them from 9-6/9-7 (SR7), 9-72/9-73 (hidden DAC)
// and 9-68 (CR1B). The CRT controller values are the ones the TRM names for these modes: CR13 =
// A0h for 640 x 480 with 16-bit pixels, F0h with 24-bit pixels (9-7).
//

using RetroCore.Chips.Ibm.Video.Vga;
using NUnit.Framework;
using static RetroCore.Chips.Cirrus.Tests.CirrusGd5428RegisterTests;

namespace RetroCore.Chips.Cirrus.Tests
{
    /// <summary>
    /// The CL-GD5428's extended pictures, set up by hand from the TRM's register values: packed
    /// 256-colour, 5-5-5, mixed 5-5-5 and palette, 5-6-5 and 8-8-8.
    /// </summary>
    [TestFixture]
    public class CirrusGd5428RenderTests
    {
        private const uint PelMask = 0x3C6;
        private const uint DacData = 0x3C9;

        [Test]
        public void Packed256_640x480_DrawsTheDacColourOfEachByte()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x01, offset: 0x50);
            SetDac(chip, 7, 63, 0, 0);
            WriteLinear(chip, 2 * 640 + 10, 0x07);

            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(chip.Capabilities.Width, Is.EqualTo(640), "80 character clocks of eight pixels (TRM 9-7)");
            Assert.That(chip.Capabilities.Height, Is.EqualTo(480));
            Assert.That(frame[2 * 640 + 10], Is.EqualTo(0xFFFF0000u));
            Assert.That(frame[2 * 640 + 11], Is.EqualTo(Dac0(chip)), "the next byte is the next pixel");
        }

        [Test]
        public void Packed256_StartAddressBit16_FromCr1b()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x01, offset: 0x50);
            SetDac(chip, 9, 0, 63, 0);
            // Start address 10000h double words = 256 KB: CR1B bit 0.
            WriteCrtc(chip, 0x1B, 0x03);
            WriteLinear(chip, 0x40000 + 5, 0x09);
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(frame[5], Is.EqualTo(0xFF00FF00u));
        }

        [Test]
        public void Rgb565_640x480_TwoBytesAPixel_LowByteFirst()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x03, offset: 0xA0);
            SetHiddenDac(chip, 0xE1);
            uint pixel = 3 * 640 + 4;
            WriteLinear(chip, pixel * 2, 0x00);       // 0xF800: red 31, green 0, blue 0
            WriteLinear(chip, pixel * 2 + 1, 0xF8);
            WriteLinear(chip, (pixel + 1) * 2, 0xE0); // 0x07E0: green 63
            WriteLinear(chip, (pixel + 1) * 2 + 1, 0x07);
            WriteLinear(chip, (pixel + 2) * 2, 0x20); // 0x0420: green 100001b, all six bits count
            WriteLinear(chip, (pixel + 2) * 2 + 1, 0x04);
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(chip.Capabilities.Width, Is.EqualTo(640), "the clock/2 divider keeps eight pixels a character clock");
            Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(16));
            Assert.That(frame[pixel], Is.EqualTo(0xFFFF0000u));
            Assert.That(frame[pixel + 1], Is.EqualTo(0xFF00FF00u));
            Assert.That(frame[pixel + 2], Is.EqualTo(0xFF008600u), "green 33 of 63 widens to 86h");
        }

        [Test]
        public void Rgb555_BitsAreRed14To10_Green9To5_Blue4To0()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x03, offset: 0xA0);
            SetHiddenDac(chip, 0xC0);
            WriteLinear(chip, 0, 0x1F);   // 0x001F: blue 31
            WriteLinear(chip, 1, 0x00);
            WriteLinear(chip, 2, 0x00);   // 0x7C00: red 31
            WriteLinear(chip, 3, 0x7C);
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(frame[0], Is.EqualTo(0xFF0000FFu));
            Assert.That(frame[1], Is.EqualTo(0xFFFF0000u));
        }

        [Test]
        public void Mixed555_Bit15Set_PicksAPaletteEntry()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x03, offset: 0xA0);
            SetDac(chip, 0x21, 0, 0, 63);
            SetHiddenDac(chip, 0xD0);     // 5-5-5 with 32K colour control (bit 4)
            WriteLinear(chip, 0, 0x21);   // 0x8021: palette entry 21h
            WriteLinear(chip, 1, 0x80);
            WriteLinear(chip, 2, 0x00);   // 0x7C00: 5-5-5 red
            WriteLinear(chip, 3, 0x7C);
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(frame[0], Is.EqualTo(0xFF0000FFu), "bit 15 set: bits 7:0 choose a palette entry (TRM 9-73)");
            Assert.That(frame[1], Is.EqualTo(0xFFFF0000u), "bit 15 clear: 5-5-5");
        }

        [Test]
        public void Rgb888_ThreeBytesAPixel_BlueGreenRed()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x05, offset: 0xF0);
            SetHiddenDac(chip, 0xE5);
            uint pixel = 640 + 1;
            WriteLinear(chip, pixel * 3, 0x10);       // blue
            WriteLinear(chip, pixel * 3 + 1, 0x20);   // green
            WriteLinear(chip, pixel * 3 + 2, 0x30);   // red
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(24));
            Assert.That(frame[pixel], Is.EqualTo(0xFF302010u));
        }

        /// <summary>
        /// Hidden DAC 1001: 3-3-2, red bits 7:5, green 4:2, blue 1:0, no palette (TRM 1995
        /// edition, table B6-7).
        /// </summary>
        [Test]
        public void Rgb332_OneByteAPixel_RedGreenBlue()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x01, offset: 0x50);
            SetHiddenDac(chip, 0xC9);
            WriteLinear(chip, 0, 0xE0);
            WriteLinear(chip, 1, 0x1C);
            WriteLinear(chip, 2, 0x03);
            WriteLinear(chip, 3, 0xA5);   // red 101, green 001, blue 01
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(chip.Capabilities.VideoMode, Does.Contain("3-3-2"));
            Assert.That(frame[0], Is.EqualTo(0xFFFF0000u));
            Assert.That(frame[1], Is.EqualTo(0xFF00FF00u));
            Assert.That(frame[2], Is.EqualTo(0xFF0000FFu));
            Assert.That(frame[3], Is.EqualTo(0xFFB62455u));
        }

        /// <summary>
        /// Hidden DAC 1000: 8-bit grayscale, no palette (TRM 1995 edition, table B6-8).
        /// </summary>
        [Test]
        public void Grayscale_OneByteAPixel()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x01, offset: 0x50);
            SetHiddenDac(chip, 0xC8);
            WriteLinear(chip, 5, 0x7B);
            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(chip.Capabilities.ColorDepth, Is.EqualTo(8));
            Assert.That(frame[5], Is.EqualTo(0xFF7B7B7Bu));
        }

        [Test]
        public void WithSr7AndHdrClear_ThePictureIsTheVgas()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x00, offset: 0x50);
            chip.GetDisplayBuffer();
            Assert.That(chip.Capabilities.VideoMode, Does.StartWith("VGA"));
        }

        /// <summary>
        /// CR14 bit 6 (double-word addressing) in an extended mode is not described by the TRM:
        /// the picture is black and its mode name says it is not modelled, rather than a guess.
        /// </summary>
        [Test]
        public void Packed256_WithCr14DoubleWord_IsBlack_AndSaysNotModelled()
        {
            CirrusGd5428 chip = Mode640x480(sr7: 0x01, offset: 0x50);
            SetDac(chip, 7, 63, 0, 0);
            WriteLinear(chip, 10, 0x07);
            WriteCrtc(chip, (byte)VgaCrtcRegister.UnderlineLocation, 0x40);

            uint[] frame = chip.GetDisplayBuffer()!;
            Assert.That(frame[10], Is.EqualTo(0xFF000000u));
            Assert.That(chip.Capabilities.VideoMode, Does.Contain("not modelled"));
        }

        // ── Helpers ──

        // A 640 x 480 picture: 80 character clocks, 480 lines, CR14 = 00h and CR17 = E3h as the
        // Cirrus BIOS 1.41 writes them for mode 5Fh (measured 2026-11-18), the extended wrap on,
        // SR7 and CR13 as given.
        internal static CirrusGd5428 Mode640x480(byte sr7, byte offset)
        {
            CirrusGd5428 chip = Unlocked();
            // CPU writes reach all four planes as plain bytes (write mode 0, every bit).
            WriteSeq(chip, (byte)VgaSequencerRegister.MapMask, 0x0F);
            WriteSeq(chip, (byte)VgaSequencerRegister.MemoryMode, 0x0E);
            WriteSeq(chip, 0x07, sr7);
            WriteGfx(chip, (byte)VgaGraphicsRegister.Mode, 0x40);
            WriteGfx(chip, (byte)VgaGraphicsRegister.BitMask, 0xFF);
            WriteGfx(chip, (byte)VgaGraphicsRegister.Miscellaneous, 0x05);
            WriteCrtc(chip, (byte)VgaCrtcRegister.VerticalRetraceEnd, 0x00);   // unprotect CR0-7
            WriteCrtc(chip, (byte)VgaCrtcRegister.HorizontalDisplayEnd, 0x4F);
            WriteCrtc(chip, (byte)VgaCrtcRegister.VerticalDisplayEnd, 0xDF);
            WriteCrtc(chip, (byte)VgaCrtcRegister.Overflow, 0x02);   // VDE bit 8: 479
            WriteCrtc(chip, (byte)VgaCrtcRegister.MaximumScanLine, 0x00);
            WriteCrtc(chip, (byte)VgaCrtcRegister.Offset, offset);
            WriteCrtc(chip, (byte)VgaCrtcRegister.UnderlineLocation, 0x00);
            WriteCrtc(chip, (byte)VgaCrtcRegister.ModeControl, 0xE3);
            WriteCrtc(chip, 0x1B, 0x02);
            // Attribute controller in 8-bit colour, palette visible.
            chip.ReadPort(0x3DA);
            chip.WritePort(0x3C0, 0x30);
            chip.WritePort(0x3C0, 0x41);
            chip.WritePort(PelMask, 0xFF);
            return chip;
        }

        internal static void SetDac(CirrusGd5428 chip, byte index, byte r, byte g, byte b)
        {
            chip.WritePort(0x3C8, index);
            chip.WritePort(DacData, r);
            chip.WritePort(DacData, g);
            chip.WritePort(DacData, b);
        }

        private static uint Dac0(CirrusGd5428 chip)
        {
            chip.WritePort(0x3C7, 0);
            uint r = chip.ReadPort(DacData);
            uint g = chip.ReadPort(DacData);
            uint b = chip.ReadPort(DacData);
            r = (r << 2) | (r >> 4);
            g = (g << 2) | (g >> 4);
            b = (b << 2) | (b >> 4);
            return 0xFF000000u | (r << 16) | (g << 8) | b;
        }

        internal static void SetHiddenDac(CirrusGd5428 chip, byte value)
        {
            for (int i = 0; i < 4; i++)
            {
                chip.ReadPort(PelMask);
            }
            chip.WritePort(PelMask, value);
        }

        // Writes a byte at a linear display address through the CPU window and the 4 KB bank.
        internal static void WriteLinear(CirrusGd5428 chip, uint address, byte value)
        {
            WriteGfx(chip, 0x09, (byte)(address >> 12));
            chip.WriteByte(0xA0000 + (address & 0xFFF), value);
        }
    }
}
