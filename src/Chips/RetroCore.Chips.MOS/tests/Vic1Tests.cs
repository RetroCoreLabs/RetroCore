//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.MOS.Video.VICI;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Validation of the MOS 6560/6561 VIC-I: register read/write + masks, the
    /// raster counter (register 4 + register 3 bit 7), the character-cell renderer
    /// (normal and multicolour decode), the analog (paddle / light-pen) reads, the
    /// sound enable/volume gating, and the PAL/NTSC geometry.
    /// </summary>
    [TestFixture]
    public class Vic1Tests
    {
        private const uint Base = 0x9000;

        // ── Register file ──

        /// <summary>
        /// Writable registers round-trip.
        /// </summary>
        [Test]
        public void Registers_RoundTrip()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic1Register.COLUMNS), 22);
            vic.Write(AddressOf(Vic1Register.COLORS), 0x1B);
            Assert.That(vic.Read(AddressOf(Vic1Register.COLUMNS)), Is.EqualTo(22));
            Assert.That(vic.Read(AddressOf(Vic1Register.COLORS)), Is.EqualTo(0x1B));
        }

        /// <summary>
        /// The raster, light-pen and paddle registers are read-only — writes are ignored.
        /// </summary>
        [Test]
        public void ReadOnlyRegisters_IgnoreWrites()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic1Register.RASTER), 0xFF);
            Assert.That(vic.Read(AddressOf(Vic1Register.RASTER)), Is.EqualTo(0x00), "raster is read-only / live");
        }

        /// <summary>
        /// The colour register decodes border, reverse and background fields.
        /// </summary>
        [Test]
        public void Colors_DecodeFields()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            // border = 3 (cyan), reverse on (bit 3), background = 6 (blue).
            vic.Write(AddressOf(Vic1Register.COLORS), (byte)(3 | 0x08 | (6 << 4)));
            Assert.That(vic.Read(AddressOf(Vic1Register.COLORS)), Is.EqualTo(0x6B));
        }

        // ── Raster counter ──

        /// <summary>
        /// Register 4 returns the raster line shifted right by one, and register 3
        /// bit 7 holds bit 0 of the raster line; together they give the line.
        /// </summary>
        /// <remarks>
        /// MOS 6560/6561 data sheet, February 1980, "Explanation of control register functions": "CR3: ... Bit 7 is
        /// part of the RASTER value found in CR4." The line is odd here, so the bit is 1.
        /// </remarks>
        [Test]
        public void Raster_Register4PlusRegister3Bit7()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();

            // Advance 101 raster lines (71 cycles/line PAL).
            for (int i = 0; i < 71 * 101; i++)
            {
                vic.Tick();
            }

            int register4 = vic.Read(AddressOf(Vic1Register.RASTER));
            int register3Bit7 = vic.Read(AddressOf(Vic1Register.ROWS)) >> 7;
            int line = (register4 << 1) | register3Bit7;
            Assert.That(line, Is.EqualTo(vic.RasterLine & 0x1FF));
            Assert.That(vic.RasterLine, Is.EqualTo(101));
        }

        /// <summary>
        /// The number of rows and the height of a character in register 3 read back as written, under the bit of the
        /// raster line.
        /// </summary>
        [Test]
        public void Register3_RowsAndHeightReadBackUnderTheRasterBit()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic1Register.ROWS), 0x2F); // 23 rows, characters of 16 lines
            byte read = vic.Read(AddressOf(Vic1Register.ROWS));
            Assert.That(read & 0x7F, Is.EqualTo(0x2F), "stored bits 0-6 read back");
        }

        /// <summary>
        /// The example of the data sheet: $2E in register 3 is 23 rows of characters 8 lines high, and bit 7 reads
        /// as bit 0 of the raster line.
        /// </summary>
        /// <remarks>
        /// MOS 6560/6561 data sheet, February 1980, "Example of VIC control register use": "CR3 2E X/010 111/0 Sets
        /// 010111 (=23 base 10) rows in Video Matrix. 8 x 8 character matrices are selected (D=0)."
        /// </remarks>
        [Test]
        public void Register3_DataSheetExample_Bit7FollowsTheRasterLine()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic1Register.ROWS), 0x2E);

            Assert.That(vic.Read(AddressOf(Vic1Register.ROWS)), Is.EqualTo(0x2E), "line 0: bit 7 is 0");

            for (int i = 0; i < 71; i++)
            {
                vic.Tick();
            }

            Assert.That(vic.RasterLine, Is.EqualTo(1));
            Assert.That(vic.Read(AddressOf(Vic1Register.ROWS)), Is.EqualTo(0xAE), "line 1: bit 7 is 1");
            IMemoryDevice device = vic;
            Assert.That(device.PeekByte(AddressOf(Vic1Register.ROWS)), Is.EqualTo(0xAE), "a look shows the same");
        }

        /// <summary>
        /// Bit 0 of register 3 selects characters 16 lines high; bit 7 does not.
        /// </summary>
        /// <remarks>
        /// MOS 6560/6561 data sheet, February 1980, "Explanation of control register functions": "CR3: Bits 1-6 set
        /// the number of rows in the Video Matrix. Bit 0 is used to select either 8 x 8 character matrices (D=0) or
        /// 16 x 8 character matrices (D=1)."
        /// </remarks>
        /// <param name="register3">
        /// The value written to register 3: one row, with bit 0 or bit 7 set or neither.
        /// </param>
        /// <param name="expectedHeight">
        /// The lines a character must cover.
        /// </param>
        [TestCase(0x02, 8)]
        [TestCase(0x03, 16)]
        [TestCase(0x82, 8)]
        public void Register3_Bit0_SelectsCharactersOfDoubleHeight(int register3, int expectedHeight)
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic1Register.ORIGIN_X), 0x00);
            vic.Write(AddressOf(Vic1Register.ORIGIN_Y), 0x00);
            vic.Write(AddressOf(Vic1Register.COLUMNS), 1);
            vic.Write(AddressOf(Vic1Register.ROWS), (byte)register3);
            vic.Write(AddressOf(Vic1Register.MEMORY), 0x01);   // screen base 0, char base $0400
            vic.Write(AddressOf(Vic1Register.COLORS), 0x0A);   // border 2 (red), normal video, background 0

            // Screen code 0; every line of its character is $FF.
            vic.SetMemoryFetcher(address => address >= 0x0400 ? (byte)0xFF : (byte)0x00);
            vic.SetColorFetcher(cell => 0x01);            // foreground white

            vic.RenderFrame();

            uint white = Vic1Palette.Colors[1];
            uint[]? frameBuffer = vic.GetDisplayBuffer();
            int height = 0;
            while (height < 32 && frameBuffer![height * 256] == white)
            {
                height++;
            }
            Assert.That(height, Is.EqualTo(expectedHeight));
        }

        // ── Renderer ──

        /// <summary>
        /// In normal (hires) mode a solid glyph paints the foreground colour from
        /// the colour nibble across the cell.
        /// </summary>
        [Test]
        public void Render_NormalMode_PaintsForeground()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();

            // 1 column x 1 row, origin 0, normal video, char size 8.
            vic.Write(AddressOf(Vic1Register.ORIGIN_X), 0x00);
            vic.Write(AddressOf(Vic1Register.ORIGIN_Y), 0x00);
            vic.Write(AddressOf(Vic1Register.COLUMNS), 1);
            vic.Write(AddressOf(Vic1Register.ROWS), 1 << 1);   // 1 row, 8x8
            vic.Write(AddressOf(Vic1Register.MEMORY), 0x01);   // screen base 0, char base $0400
            vic.Write(AddressOf(Vic1Register.COLORS), 0x08);   // border 0, normal video, background 0

            // Screen code 0 at screen base 0; char glyph 0 (8 bytes 0xFF) at char base $0400.
            vic.SetMemoryFetcher(address => address >= 0x0400 ? (byte)0xFF : (byte)0x00);
            vic.SetColorFetcher(cell => 0x01);            // foreground colour 1 (white), no multicolour

            vic.RenderFrame();

            uint white = Vic1Palette.Colors[1];
            uint[]? frameBuffer = vic.GetDisplayBuffer();
            Assert.That(frameBuffer![0], Is.EqualTo(white), "top-left pixel is the foreground colour");
        }

        /// <summary>
        /// In multicolour mode the 2-bit pixel pairs select bg / border / fg / aux.
        /// </summary>
        [Test]
        public void Render_MulticolorMode_SelectsFourColors()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();

            vic.Write(AddressOf(Vic1Register.ORIGIN_X), 0x00);
            vic.Write(AddressOf(Vic1Register.ORIGIN_Y), 0x00);
            vic.Write(AddressOf(Vic1Register.COLUMNS), 1);
            vic.Write(AddressOf(Vic1Register.ROWS), 1 << 1);
            vic.Write(AddressOf(Vic1Register.MEMORY), 0x01);    // screen base 0, char base $0400
            vic.Write(AddressOf(Vic1Register.COLORS), (byte)(2 | 0x08 | (5 << 4))); // border 2, bg 5
            vic.Write(AddressOf(Vic1Register.VOLUME_AUX), 0x70); // aux colour 7

            // Screen code 0; glyph byte 0b00_01_10_11 → selectors bg, border, fg, aux.
            vic.SetMemoryFetcher(address => address >= 0x0400 ? (byte)0b00_01_10_11 : (byte)0x00);
            vic.SetColorFetcher(cell => (byte)(0x08 | 0x03)); // multicolour, fg colour 3

            vic.RenderFrame();
            uint[]? frameBuffer = vic.GetDisplayBuffer();

            Assert.That(frameBuffer![0], Is.EqualTo(Vic1Palette.Colors[5]), "pair 0 → background (5)");
            Assert.That(frameBuffer[2], Is.EqualTo(Vic1Palette.Colors[2]), "pair 1 → border (2)");
            Assert.That(frameBuffer[4], Is.EqualTo(Vic1Palette.Colors[3]), "pair 2 → foreground (3)");
            Assert.That(frameBuffer[6], Is.EqualTo(Vic1Palette.Colors[7]), "pair 3 → auxiliary (7)");
        }

        /// <summary>
        /// The border colour fills the framebuffer outside the grid.
        /// </summary>
        [Test]
        public void Render_BorderFillsBackground()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic1Register.COLORS), 0x04); // border = 4 (purple)
            vic.SetMemoryFetcher(address => 0);
            vic.RenderFrame();
            uint[]? frameBuffer = vic.GetDisplayBuffer();
            // Bottom-right corner is always border (grid never reaches it here).
            Assert.That(frameBuffer![frameBuffer.Length - 1], Is.EqualTo(Vic1Palette.Colors[4]));
        }

        // ── Analog inputs ──

        /// <summary>
        /// The paddle and light-pen reads pull from the host callbacks.
        /// </summary>
        [Test]
        public void AnalogReads_PullFromHost()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            vic.OnReadPaddleX += () => 0x42;
            vic.OnReadPaddleY += () => 0x84;
            vic.OnReadLightPenX += () => 0x11;
            vic.OnReadLightPenY += () => 0x22;

            Assert.That(vic.Read(AddressOf(Vic1Register.POTX)), Is.EqualTo(0x42));
            Assert.That(vic.Read(AddressOf(Vic1Register.POTY)), Is.EqualTo(0x84));
            Assert.That(vic.Read(AddressOf(Vic1Register.LIGHTPEN_X)), Is.EqualTo(0x11));
            Assert.That(vic.Read(AddressOf(Vic1Register.LIGHTPEN_Y)), Is.EqualTo(0x22));
        }

        /// <summary>
        /// A debugger holds the chip as an <see cref="IMemoryDevice"/>. Its look must not ask the host for the
        /// paddles and the light pen, as a read of the program does.
        /// </summary>
        [Test]
        public void ALookThroughIMemoryDevice_DoesNotAskTheHost()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            int asked = 0;
            vic.OnReadPaddleX += () => (byte)++asked;
            vic.OnReadPaddleY += () => (byte)++asked;
            vic.OnReadLightPenX += () => (byte)++asked;
            vic.OnReadLightPenY += () => (byte)++asked;
            IMemoryDevice device = vic;

            for (uint register = 0; register < 16; register++)
            {
                device.PeekByte(Base + register);
            }

            Assert.That(asked, Is.EqualTo(0));
        }

        /// <summary>
        /// With no paddle handler the A/D reads the idle high value.
        /// </summary>
        [Test]
        public void PaddleRead_DefaultsHigh()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            Assert.That(vic.Read(AddressOf(Vic1Register.POTX)), Is.EqualTo(0xFF));
        }

        // ── Sound ──

        /// <summary>
        /// An enabled tone voice with volume produces audible output.
        /// </summary>
        [Test]
        public void Sound_EnabledVoice_Audible()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic1Register.VOLUME_AUX), 0x0F);    // volume 15
            vic.Write(AddressOf(Vic1Register.SOUND_ALTO), 0xC0);    // enabled, mid frequency
            Assert.That(PeakSound(vic, 60000), Is.GreaterThan(0.0f));
        }

        /// <summary>
        /// Volume 0 silences the sound even with a voice enabled.
        /// </summary>
        [Test]
        public void Sound_ZeroVolume_Silent()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic1Register.VOLUME_AUX), 0x00);    // volume 0
            vic.Write(AddressOf(Vic1Register.SOUND_ALTO), 0xC0);
            Assert.That(PeakSound(vic, 20000), Is.EqualTo(0.0f));
        }

        /// <summary>
        /// A disabled voice (bit 7 clear) is silent.
        /// </summary>
        [Test]
        public void Sound_DisabledVoice_Silent()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic1Register.VOLUME_AUX), 0x0F);
            vic.Write(AddressOf(Vic1Register.SOUND_ALTO), 0x40);    // frequency set but bit 7 clear
            Assert.That(PeakSound(vic, 20000), Is.EqualTo(0.0f));
        }

        // ── Geometry ──

        /// <summary>
        /// The PAL and NTSC variants report their distinct geometry + refresh.
        /// </summary>
        [Test]
        public void Variants_DistinctGeometry()
        {
            MOS6561 pal = new MOS6561(Base);
            MOS6560 ntsc = new MOS6560(Base);

            Assert.That(pal.Capabilities.RefreshRate, Is.EqualTo(50.0));
            Assert.That(ntsc.Capabilities.RefreshRate, Is.EqualTo(60.0));

            // PAL frame = 312 lines, NTSC = 261 lines: count raster wraps.
            pal.Reset();
            RunFrame(pal, 312, 71);
            Assert.That(pal.RasterLine, Is.EqualTo(0), "PAL wraps after 312 lines");
        }

        /// <summary>
        /// A VSYNC fires once per frame.
        /// </summary>
        [Test]
        public void Vsync_FiresOncePerFrame()
        {
            MOS6561 vic = new MOS6561(Base);
            vic.Reset();
            vic.SetMemoryFetcher(address => 0);
            int vsyncs = 0;
            vic.OnVsync += active => vsyncs++;
            RunFrame(vic, 312, 71);
            Assert.That(vsyncs, Is.EqualTo(1));
        }

        private static uint AddressOf(Vic1Register register) => Base + (uint)register;

        // Run a full frame's worth of ticks (PAL geometry).
        private static void RunFrame(Vic1Base vic, int lines, int cyclesPerLine)
        {
            for (int i = 0; i < lines * cyclesPerLine; i++)
            {
                vic.Tick();
            }
        }

        private static float PeakSound(Vic1Base vic, int ticks)
        {
            CapturingMixer mixer = new CapturingMixer();
            vic.RegisterWithSoundMixer(mixer);
            for (int i = 0; i < ticks; i++)
            {
                vic.Tick();
            }
            float peak = 0f;
            for (int i = 0; i < mixer.Samples.Count; i++)
            {
                float magnitude = Math.Abs(mixer.Samples[i]);
                if (magnitude > peak)
                {
                    peak = magnitude;
                }
            }
            return peak;
        }

        private sealed class CapturingMixer : ISoundMixer
        {
            public System.Collections.Generic.List<float> Samples { get; } = new System.Collections.Generic.List<float>();
            public int SampleRate => 44100;
            public void PushSample(ISoundChip chip, float sample) => Samples.Add(sample);
            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }
    }
}
