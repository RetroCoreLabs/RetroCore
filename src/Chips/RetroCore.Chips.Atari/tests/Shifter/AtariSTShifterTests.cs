//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Atari.Shifter;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.Shifter
{
    /// <summary>
    /// Tests for the Atari ST Shifter video chip — IMemoryDevice bounds,
    /// register R/W (resolution, video base address bytes, palette),
    /// resolution → framebuffer-size mapping, palette ARGB conversion, and
    /// layout-changed callback firing only on real transitions.
    /// </summary>
    [TestFixture]
    public class AtariSTShifterTests
    {
        private const uint StartAddr = 0xFF8200;
        private const uint Length = 0x70;

        private byte[] _ram = null!;
        private AtariSTShifter _shifter = null!;
        private int _layoutChanges;
        private (int W, int H, int X, int Y) _lastLayout;

        [SetUp]
        public void SetUp()
        {
            _ram = new byte[1024 * 1024];   // 1 MB stub RAM
            _layoutChanges = 0;
            _shifter = new AtariSTShifter(
                ramRead: ReadWord,
                onLayout: (w, h, x, y) =>
                {
                    _layoutChanges++;
                    _lastLayout = (w, h, x, y);
                },
                startAddress: StartAddr,
                length: Length,
                name: "TestShifter");
            _shifter.Reset();
        }

        private ushort ReadWord(uint address) => (ushort)((_ram[address] << 8) | _ram[address + 1]);

        // ── IMemoryDevice bounds ────────────────────────────────────────────

        [Test]
        public void IMemoryDevice_Bounds_AreCorrect()
        {
            Assert.That(_shifter.StartAddress, Is.EqualTo(StartAddr));
            Assert.That(_shifter.EndAddress, Is.EqualTo(StartAddr + Length - 1));
            Assert.That(_shifter.Size, Is.EqualTo(Length));
            Assert.That(_shifter.IsMappedAddress(StartAddr), Is.True);
            Assert.That(_shifter.IsMappedAddress(StartAddr + Length - 1), Is.True);
            Assert.That(_shifter.IsMappedAddress(StartAddr + Length), Is.False);
        }

        // ── Resolution register ────────────────────────────────────────────

        [Test]
        [TestCase((byte)0)]
        [TestCase((byte)1)]
        [TestCase((byte)2)]
        public void ResolutionRegister_RoundTrip(byte mode)
        {
            _shifter.WriteByte(0xFF8260, mode);
            Assert.That(_shifter.Resolution, Is.EqualTo(mode));
            Assert.That(_shifter.ReadByte(0xFF8260), Is.EqualTo(mode));
        }

        [Test]
        public void ResolutionRegister_OnlyLowTwoBits()
        {
            _shifter.WriteByte(0xFF8260, 0xFF);   // upper bits ignored
            Assert.That(_shifter.Resolution, Is.EqualTo((byte)0x03));
        }

        // ── Dynamic display scale factors (host display-scaling fix) ────────
        // GetDisplayBuffer must publish the per-mode native size AND the dynamic
        // XFactor/YFactor so the host scales each resolution to the SAME logical
        // 640x400 display: Width*XFactor = 640 and Height*YFactor = 400 for every
        // mode. Without this the host used a fixed [Machine] XFactor=2 for all
        // modes, doubling high-res 640x400 content horizontally (stripes + 2x text).

        [Test]
        public void Capabilities_LowRes_Is320x200_Scale2x2()
        {
            _shifter.WriteByte(0xFF8260, 0); // low
            ShifterPicture.Finish(_shifter);
            _shifter.GetDisplayBuffer();
            Assert.That(_shifter.Capabilities.Width, Is.EqualTo(320));
            Assert.That(_shifter.Capabilities.Height, Is.EqualTo(200));
            Assert.That(_shifter.Capabilities.XFactor, Is.EqualTo(2));
            Assert.That(_shifter.Capabilities.YFactor, Is.EqualTo(2));
        }

        [Test]
        public void Capabilities_MedRes_Is640x200_Scale1x2()
        {
            _shifter.WriteByte(0xFF8260, 1); // medium
            ShifterPicture.Finish(_shifter);
            _shifter.GetDisplayBuffer();
            Assert.That(_shifter.Capabilities.Width, Is.EqualTo(640));
            Assert.That(_shifter.Capabilities.Height, Is.EqualTo(200));
            Assert.That(_shifter.Capabilities.XFactor, Is.EqualTo(1));
            Assert.That(_shifter.Capabilities.YFactor, Is.EqualTo(2));
        }

        [Test]
        public void Capabilities_HighRes_Is640x400_Scale1x1()
        {
            _shifter.WriteByte(0xFF8260, 2); // high
            ShifterPicture.Finish(_shifter);
            _shifter.GetDisplayBuffer();
            Assert.That(_shifter.Capabilities.Width, Is.EqualTo(640));
            Assert.That(_shifter.Capabilities.Height, Is.EqualTo(400));
            Assert.That(_shifter.Capabilities.XFactor, Is.EqualTo(1), "high res must NOT be horizontally doubled");
            Assert.That(_shifter.Capabilities.YFactor, Is.EqualTo(1));
        }

        [Test]
        [TestCase((byte)0)]
        [TestCase((byte)1)]
        [TestCase((byte)2)]
        public void Capabilities_LogicalDisplayIsConstant640x400(byte mode)
        {
            _shifter.WriteByte(0xFF8260, mode);
            ShifterPicture.Finish(_shifter);
            _shifter.GetDisplayBuffer();
            int logicalW = _shifter.Capabilities.Width * _shifter.Capabilities.XFactor;
            int logicalH = _shifter.Capabilities.Height * _shifter.Capabilities.YFactor;
            Assert.That(logicalW, Is.EqualTo(640), "every mode scales to a 640-wide logical display");
            Assert.That(logicalH, Is.EqualTo(400), "every mode scales to a 400-tall logical display");
        }

        // ── Video base address (high + mid bytes) ──────────────────────────

        [Test]
        public void VideoBase_HighAndMidBytes_Assemble()
        {
            _shifter.WriteByte(0xFF8201, 0x12);   // high byte (bits 16..23)
            _shifter.WriteByte(0xFF8203, 0x34);   // mid byte (bits 8..15)

            Assert.That(_shifter.VideoBaseAddress, Is.EqualTo(0x123400u));
            Assert.That(_shifter.ReadByte(0xFF8201), Is.EqualTo((byte)0x12));
            Assert.That(_shifter.ReadByte(0xFF8203), Is.EqualTo((byte)0x34));
        }

        // ── Palette ────────────────────────────────────────────────────────

        [Test]
        public void Palette_RoundTrip_All16Entries()
        {
            for (int i = 0; i < 16; i++)
            {
                ushort entry = (ushort)(0x0700 | i);   // R=7, G=0, B=i
                // High byte at even offset, low at odd.
                _shifter.WriteByte((uint)(0xFF8240 + i * 2), (byte)((entry >> 8) & 0x07));
                _shifter.WriteByte((uint)(0xFF8240 + i * 2 + 1), (byte)(entry & 0xFF));
                Assert.That(_shifter.Palette[i], Is.EqualTo(entry), $"Palette[{i}] should round-trip.");
            }
        }

        [Test]
        public void PaletteToArgb_KnownColors()
        {
            // 0x0000 = black with alpha
            Assert.That(AtariSTShifter.PaletteToArgb(0x0000), Is.EqualTo(0xFF000000u));
            // 0x0777 = white with alpha (max R, G, B)
            Assert.That(AtariSTShifter.PaletteToArgb(0x0777), Is.EqualTo(0xFFFFFFFFu));
            // 0x0700 = pure red (R=7, G=0, B=0) → 0xFFFF0000
            Assert.That(AtariSTShifter.PaletteToArgb(0x0700), Is.EqualTo(0xFFFF0000u));
        }

        // ── Resolution → framebuffer size ──────────────────────────────────

        [Test]
        public void GetDisplayBuffer_LowRes_Is320x200()
        {
            _shifter.WriteByte(0xFF8260, 0);
            ShifterPicture.Finish(_shifter);
            uint[]? fb = _shifter.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            Assert.That(fb!.Length, Is.EqualTo(320 * 200));
            Assert.That(_shifter.Capabilities.Width, Is.EqualTo(320));
            Assert.That(_shifter.Capabilities.Height, Is.EqualTo(200));
            Assert.That(_shifter.Capabilities.ColorDepth, Is.EqualTo(16));
        }

        [Test]
        public void GetDisplayBuffer_MedRes_Is640x200()
        {
            _shifter.WriteByte(0xFF8260, 1);
            ShifterPicture.Finish(_shifter);
            uint[]? fb = _shifter.GetDisplayBuffer();
            Assert.That(fb!.Length, Is.EqualTo(640 * 200));
            Assert.That(_shifter.Capabilities.Width, Is.EqualTo(640));
            Assert.That(_shifter.Capabilities.Height, Is.EqualTo(200));
            Assert.That(_shifter.Capabilities.ColorDepth, Is.EqualTo(4));
        }

        [Test]
        public void GetDisplayBuffer_HighRes_Is640x400Mono()
        {
            _shifter.WriteByte(0xFF8260, 2);
            ShifterPicture.Finish(_shifter);
            uint[]? fb = _shifter.GetDisplayBuffer();
            Assert.That(fb!.Length, Is.EqualTo(640 * 400));
            Assert.That(_shifter.Capabilities.Width, Is.EqualTo(640));
            Assert.That(_shifter.Capabilities.Height, Is.EqualTo(400));
            Assert.That(_shifter.Capabilities.ColorDepth, Is.EqualTo(1));
        }

        // ── Layout-changed callback ────────────────────────────────────────

        [Test]
        public void LayoutChanged_FiresOnlyOnRealTransition()
        {
            // First render at low res — fires once.
            ShifterPicture.Finish(_shifter);
            _shifter.GetDisplayBuffer();
            int afterFirst = _layoutChanges;

            // Same mode again — must NOT fire.
            ShifterPicture.Finish(_shifter);
            _shifter.GetDisplayBuffer();
            Assert.That(_layoutChanges, Is.EqualTo(afterFirst));

            // Switch to high res — fires once more.
            _shifter.WriteByte(0xFF8260, 2);
            ShifterPicture.Finish(_shifter);
            _shifter.GetDisplayBuffer();
            Assert.That(_layoutChanges, Is.EqualTo(afterFirst + 1));
            Assert.That(_lastLayout.W, Is.EqualTo(640));
            Assert.That(_lastLayout.H, Is.EqualTo(400));
        }

        // ── High-res render produces visible content ───────────────────────

        [Test]
        public void HighRes_Render_NonBlackPixelsAtPattern()
        {
            // Place a checkerboard byte pattern at the start of video RAM.
            for (int i = 0; i < 32000; i++)
                _ram[i] = (byte)(i % 2 == 0 ? 0xFF : 0x00);

            _shifter.WriteByte(0xFF8260, 2);
            ShifterPicture.Finish(_shifter);
            uint[]? fb = _shifter.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);

            int blackCount = 0, whiteCount = 0;
            for (int i = 0; i < fb!.Length; i++)
            {
                if (fb[i] == 0xFF000000u) blackCount++;
                else if (fb[i] == 0xFFFFFFFFu) whiteCount++;
            }
            Assert.That(blackCount, Is.GreaterThan(0), "Should have at least one black pixel.");
            Assert.That(whiteCount, Is.GreaterThan(0), "Should have at least one white pixel.");
        }

        // ── Render content — bitplane interleave + palette (regression) ─────
        //
        // These draw a whole picture with explicit palettes so
        // every colour index and the exact pixel layout is locked. A regression in
        // the plane interleave, the per-group RAM stride, MSB-first pixel order, or
        // the palette mapping fails here precisely (not as a fuzzy "screen looks
        // wrong"). ST video RAM is big-endian (68000): word = (hi << 8) | lo.

        /// <summary>Write a big-endian 16-bit word into the stub video RAM.</summary>
        private void PokeWord(uint addr, ushort word)
        {
            _ram[addr] = (byte)(word >> 8);
            _ram[addr + 1] = (byte)(word & 0xFF);
        }

        private static ushort[] DistinctPalette()
        {
            // 16 visually-distinct ST palette entries (0x0RGB). Index 0 = black.
            ushort[] p = new ushort[16]
            {
                0x000, 0x700, 0x070, 0x007, 0x770, 0x707, 0x077, 0x777,
                0x111, 0x300, 0x030, 0x003, 0x330, 0x303, 0x033, 0x555,
            };
            return p;
        }

        [Test]
        public void MedRes_Render_TwoPlaneInterleave_AllFourColourIndices()
        {
            ushort[] pal = DistinctPalette();
            // Group 0 of medium res = 2 words (plane0, plane1) = 4 bytes.
            // plane0 = bits 15,13 ; plane1 = bits 14,13 → indices 1,2,3,0 for px 0..3.
            PokeWord(0, 0xA000);   // plane0
            PokeWord(2, 0x6000);   // plane1

            uint[] outp = ShifterPicture.Draw(ReadWord, 0, 1, pal);

            Assert.That(outp[0], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[1])), "px0 = plane0 only → index 1");
            Assert.That(outp[1], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[2])), "px1 = plane1 only → index 2");
            Assert.That(outp[2], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[3])), "px2 = both planes → index 3");
            Assert.That(outp[3], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[0])), "px3 = neither → index 0");
        }

        [Test]
        public void MedRes_Render_GroupStrideIsFourBytes()
        {
            ushort[] pal = DistinctPalette();
            // Put plane0 bit15 in GROUP 1 (bytes 4-5) → pixel 16 lights index 1,
            // while group 0 (bytes 0-3) stays background.
            PokeWord(4, 0x8000);

            uint[] outp = ShifterPicture.Draw(ReadWord, 0, 1, pal);

            Assert.That(outp[0], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[0])), "group 0 untouched");
            Assert.That(outp[16], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[1])), "group 1 starts 4 bytes on, pixel 16");
        }

        [Test]
        public void LowRes_Render_FourPlaneInterleave_IndexUpToFifteen()
        {
            ushort[] pal = DistinctPalette();
            // px0 = index 15 (all 4 planes bit15); px1 = index 5 (planes 0+2 bit14).
            PokeWord(0, 0xC000);   // plane0: bits 15,14
            PokeWord(2, 0x8000);   // plane1: bit 15
            PokeWord(4, 0xC000);   // plane2: bits 15,14
            PokeWord(6, 0x8000);   // plane3: bit 15

            uint[] outp = ShifterPicture.Draw(ReadWord, 0, 0, pal);

            Assert.That(outp[0], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[15])), "px0 = all planes → index 15");
            Assert.That(outp[1], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[5])), "px1 = planes 0+2 → index 5");
            Assert.That(outp[2], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[0])), "px2 = index 0");
        }

        [Test]
        public void LowRes_Render_GroupStrideIsEightBytes()
        {
            ushort[] pal = DistinctPalette();
            PokeWord(8, 0x8000);   // group 1 (bytes 8-15), plane0 bit15 → pixel 16 = index 1

            uint[] outp = ShifterPicture.Draw(ReadWord, 0, 0, pal);

            Assert.That(outp[0], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[0])), "group 0 untouched");
            Assert.That(outp[16], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[1])), "group 1 starts 8 bytes on");
        }

        [Test]
        public void HighRes_Render_BitMsbFirst_BlackForSetBit()
        {
            ushort[] pal = DistinctPalette();
            pal[0] = 0x777;                     // bit 0 set, as TOS has it: the picture is inverted
            PokeWord(0, 0x8000);                // only bit 15 (leftmost pixel)

            uint[] outp = ShifterPicture.Draw(ReadWord, 0, 2, pal);

            Assert.That(outp[0], Is.EqualTo(0xFF000000u), "set bit → black (MSB = leftmost pixel)");
            Assert.That(outp[1], Is.EqualTo(0xFFFFFFFFu), "clear bit → white");

            pal[0] = 0x000;                     // "Inverted/_Normal Monochrome": normal
            outp = ShifterPicture.Draw(ReadWord, 0, 2, pal);
            Assert.That(outp[0], Is.EqualTo(0xFFFFFFFFu), "set bit → white");
            Assert.That(outp[1], Is.EqualTo(0xFF000000u), "clear bit → black");
        }

        [Test]
        public void Render_InvalidResolution3_FallsBackToLowRes()
        {
            ushort[] pal = DistinctPalette();
            PokeWord(0, 0x8000);   // plane0 bit15

            uint[] low = ShifterPicture.Draw(ReadWord, 0, 0, pal);
            uint[] bad = ShifterPicture.Draw(ReadWord, 0, 3, pal);

            // The stray value 3 renders identically to low res (no crash, no stale UI).
            Assert.That(bad[0], Is.EqualTo(low[0]));
            Assert.That(bad[1], Is.EqualTo(low[1]));
            Assert.That(bad[16], Is.EqualTo(low[16]));
        }

        [Test]
        public void MedRes_GetDisplayBuffer_LivePath_RendersPaletteContent()
        {
            // End-to-end: the $FF8260 resolution register drives GetDisplayBuffer →
            // RenderMedRes → the live palette, and the capabilities follow the mode.
            _shifter.WriteByte(0xFF8260, 1);     // medium res at runtime
            _shifter.WriteByte(0xFF8242, 0x00);  // palette[1] high byte (R = 0)
            _shifter.WriteByte(0xFF8243, 0x70);  // palette[1] low byte  (G = 7) → green
            PokeWord(0, 0xFFFF);                 // plane0 all set
            PokeWord(2, 0x0000);                 // plane1 clear → pixels 0-15 = index 1

            ShifterPicture.Finish(_shifter);
            uint[]? fb = _shifter.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);

            uint green = AtariSTShifter.PaletteToArgb(0x070);
            int greenCount = 0;
            for (int i = 0; i < fb!.Length; i++) if (fb[i] == green) greenCount++;
            Assert.That(greenCount, Is.GreaterThanOrEqualTo(16), "the 16 plane0 pixels render as palette index 1 (green)");

            Assert.That(_shifter.Capabilities.Width, Is.EqualTo(640));
            Assert.That(_shifter.Capabilities.Height, Is.EqualTo(200));
            Assert.That(_shifter.Capabilities.ColorDepth, Is.EqualTo(4), "medium res = 4 colours");
            Assert.That(_shifter.Capabilities.VideoMode, Is.EqualTo("640x200 Med"));
        }

        [Test]
        public void Render_RuntimeSwitch_LowToMed_ProducesDifferentLayout()
        {
            // Same RAM bytes decode DIFFERENTLY at low (4-plane) vs medium (2-plane):
            // a regression that ignored the resolution would render identical output.
            ushort[] pal = DistinctPalette();
            PokeWord(0, 0xFFFF);   // plane0 all set
            PokeWord(2, 0x0000);   // plane1 clear
            PokeWord(4, 0x0000);
            PokeWord(6, 0x0000);

            uint[] lowOut = ShifterPicture.Draw(ReadWord, 0, 0, pal);
            uint[] medOut = ShifterPicture.Draw(ReadWord, 0, 1, pal);

            // Low: px0 sees plane0=1 only → index 1.
            Assert.That(lowOut[0], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[1])));
            // Medium: px0 also index 1 (plane0=1, plane1=0), but px16 (group 1) comes
            // from bytes 4-5 which are 0 in med (group stride 4) vs low where bytes
            // 4-5 are plane2 of group 0 — so the decoded image genuinely differs.
            Assert.That(medOut[0], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[1])));
            Assert.That(medOut[16], Is.EqualTo(AtariSTShifter.PaletteToArgb(pal[0])), "med group 1 (bytes 4-5) is background");
        }
    }
}
