//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.Video.MC6847;
using RetroCore.Machines.Coco.Chips;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Unit tests for <see cref="GimeVideo"/> — the GIME native display generator.
    /// Drives the GIME registers + RAM + palette directly and asserts the rendered
    /// framebuffer (no machine / ROM needed).
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("GimeVideo")]
    public class GimeVideoTests
    {
        private Gime _gime = null!;
        private GimeVideo _video = null!;

        [SetUp]
        public void SetUp()
        {
            _gime = new Gime(512 * 1024);
            // A real MC6847 VDG (256x192) serves as the legacy delegate.
            _video = new GimeVideo(_gime, new MC6847VDG());
            // Native mode: INIT0 = 0 (COCO bit clear) is the reset state, so the
            // GIME is already in native video mode.
        }

        [Test]
        public void PaletteToArgb_MapsSixBitColour()
        {
            // 0 → black, 0x3F → white (all R/G/B bits set → 0xFF each).
            Assert.That(GimeVideo.PaletteToArgb(0x00), Is.EqualTo(0xFF000000));
            Assert.That(GimeVideo.PaletteToArgb(0x3F), Is.EqualTo(0xFFFFFFFF));
        }

        [Test]
        public void Native_OneBpp_320x225_RendersTwoColourBitmap()
        {
            // $FF99: HRES=0x0c (40 bytes/row → bit pattern 011 in bits 4:2),
            // CRES=00 (1 bpp), LPF=11 (225 lines). Value = 0x60 | (3<<2) | 0 = 0x6C.
            _gime.WriteRegister(0xFF99, 0x6C);
            // $FF98 BP=1 (graphics).
            _gime.WriteRegister(0xFF98, 0x80);
            // Palette: index 0 = black (0), index 1 = white (0x3F).
            _gime.WriteRegister(0xFFB0, 0x00);
            _gime.WriteRegister(0xFFB1, 0x3F);
            // Video base = 0 ($FF9D/$FF9E = 0). Set the first byte = 0x80 → first
            // pixel set (index 1 = white), next 7 clear (index 0 = black).
            _gime.Ram[0] = 0x80;

            uint[]? fb = _video.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            Assert.That(_video.Capabilities.Width, Is.EqualTo(320));
            Assert.That(_video.Capabilities.Height, Is.EqualTo(225));
            Assert.That(fb!.Length, Is.EqualTo(320 * 225));

            // First pixel = white, second = black (MSB-first unpack of 0x80).
            Assert.That(fb[0], Is.EqualTo(0xFFFFFFFFu), "pixel 0 = palette[1] = white");
            Assert.That(fb[1], Is.EqualTo(0xFF000000u), "pixel 1 = palette[0] = black");
        }

        [Test]
        public void Native_FourBpp_RendersSixteenColourPixels()
        {
            // Pin to the RGB monitor so the rendered pixels equal the direct 6-bit
            // RGB mapping this test asserts (the default is the composite palette).
            _video.CompositeMonitor = false;
            // $FF99: HRES=0x14 (80 bytes → 101 in 4:2), CRES=10 (4 bpp), LPF=11.
            // Value = 0x60 | (5<<2) | 2 = 0x76. Width = 80*8/4 = 160.
            _gime.WriteRegister(0xFF99, 0x76);
            _gime.WriteRegister(0xFF98, 0x80); // graphics
            // Palette index 5 = a known colour, index 10 = another.
            _gime.WriteRegister((uint)(0xFFB0 + 5), 0x2A);
            _gime.WriteRegister((uint)(0xFFB0 + 10), 0x15);
            // First byte = 0x5A → high nibble 5 (pixel0 index 5), low nibble A (pixel1 index 10).
            _gime.Ram[0] = 0x5A;

            uint[]? fb = _video.GetDisplayBuffer();
            Assert.That(_video.Capabilities.Width, Is.EqualTo(160));
            Assert.That(fb![0], Is.EqualTo(GimeVideo.PaletteToArgb(0x2A)), "pixel 0 = palette[5]");
            Assert.That(fb[1], Is.EqualTo(GimeVideo.PaletteToArgb(0x15)), "pixel 1 = palette[10]");
        }

        [Test]
        public void CompositeMonitor_UsesCompositePalette_NotDirectRgb()
        {
            // With the default composite monitor, a mid palette value renders the
            // muted composite colour, NOT the bright direct-RGB mapping. Value $20
            // (the MultiVue desktop background) is bright red on RGB but muted on
            // composite — this is the fix for the "red desktop" report.
            Assert.That(_video.CompositeMonitor, Is.True, "composite is the default monitor type.");

            _video.CompositeMonitor = false;
            _gime.WriteRegister(0xFF99, 0x76); // 4 bpp, 160 wide
            _gime.WriteRegister(0xFF98, 0x80);
            _gime.WriteRegister((uint)(0xFFB0 + 5), 0x20); // palette[5] = $20
            _gime.Ram[0] = 0x50;                            // pixel 0 = index 5
            uint rgb = _video.GetDisplayBuffer()![0];

            _video.CompositeMonitor = true;
            uint composite = _video.GetDisplayBuffer()![0];

            Assert.That(rgb, Is.EqualTo(GimeVideo.PaletteToArgb(0x20)), "RGB path = direct 6-bit mapping.");
            Assert.That(composite, Is.Not.EqualTo(rgb), "composite path differs from RGB for $20.");
        }

        [Test]
        public void Native_Text_RendersGlyphFromFont()
        {
            // $FF99: HRES=001 (40 columns → bits 4:2 = 0x04), CRES=0 (no attribute),
            // LPF=11 (225 lines). Value = 0x60 | 0x04 = 0x64.
            _gime.WriteRegister(0xFF99, 0x64);
            // $FF98: BP=0 (text), LPR=3 (8 scanlines per char row).
            _gime.WriteRegister(0xFF98, 0x03);
            // Palette: 0 = black (background), 1 = white (foreground).
            _gime.WriteRegister(0xFFB0, 0x00);
            _gime.WriteRegister(0xFFB1, 0x3F);
            // Put 'A' (0x41) at video base 0, and a space (0x20) in the next cell.
            _gime.Ram[0] = 0x41;
            _gime.Ram[1] = 0x20;

            uint[]? fb = _video.GetDisplayBuffer();
            Assert.That(_video.Capabilities.Width, Is.EqualTo(320), "40 columns × 8 px");
            Assert.That(_video.Capabilities.Height, Is.EqualTo(225));

            // The 'A' cell (top-left 8×8) must have SOME white pixels (the glyph) but
            // not be entirely white — i.e. a real glyph was rasterised.
            int width = 320;
            int whiteA = 0;
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                    if (fb![y * width + x] == 0xFFFFFFFFu) whiteA++;
            Assert.That(whiteA, Is.GreaterThan(0), "the 'A' glyph should set foreground pixels");
            Assert.That(whiteA, Is.LessThan(64), "the 'A' glyph should not fill the whole cell");

            // The space cell (next 8 columns) must be entirely background (black).
            int whiteSpace = 0;
            for (int y = 0; y < 8; y++)
                for (int x = 8; x < 16; x++)
                    if (fb![y * width + x] == 0xFFFFFFFFu) whiteSpace++;
            Assert.That(whiteSpace, Is.EqualTo(0), "a space cell should be all background");
        }

        [Test]
        public void Native_Text_HighBitChar_RendersAsBaseGlyph()
        {
            // 40-col text, no attributes (HRES=001, CRES=0 → $FF99=$64).
            _gime.WriteRegister(0xFF99, 0x64);
            _gime.WriteRegister(0xFF98, 0x03); // text, LPR=8
            _gime.WriteRegister(0xFFB0, 0x00);
            _gime.WriteRegister(0xFFB1, 0x3F);
            // Cell 0 = 'A' (0x41); cell 1 = 'A' | $80 (0xC1, an OS-9 name terminator).
            // They MUST render identically — the GIME font repeats $80-$FF.
            _gime.Ram[0] = 0x41;
            _gime.Ram[1] = 0xC1;

            uint[]? fb = _video.GetDisplayBuffer();
            int width = 320;
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                    Assert.That(fb![y * width + 8 + x], Is.EqualTo(fb[y * width + x]),
                        $"high-bit char cell must match the base glyph at ({x},{y})");
        }

        [Test]
        public void GimeFont_ReturnsAuthenticGlyphData_ForLetterA()
        {
            // The authentic GIME hi-res 'A' (0x41) is {10,28,44,44,7c,44,44,00}
            // (MAME gime.cpp hires_font). This locks the genuine silicon font so it
            // can never silently regress to a stand-in ASCII font again.
            ushort[] rows = new ushort[GimeFont.Height];
            GimeFont.GetGlyphRows(0x41, rows);

            ushort[] expected = { 0x10, 0x28, 0x44, 0x44, 0x7c, 0x44, 0x44, 0x00 };
            Assert.That(GimeFont.Height, Is.EqualTo(8));
            for (int i = 0; i < expected.Length; i++)
                Assert.That(rows[i], Is.EqualTo(expected[i]), $"row {i} of 'A'");
        }

        [Test]
        public void GimeFont_RepeatsHighBitCodes_AsBaseGlyph()
        {
            // The GIME repeats $80-$FF as $00-$7F, so 0xC1 ('A' | $80, an OS-9 name
            // terminator) must return exactly the same rows as 0x41.
            ushort[] baseRows = new ushort[GimeFont.Height];
            ushort[] highRows = new ushort[GimeFont.Height];
            GimeFont.GetGlyphRows(0x41, baseRows);
            GimeFont.GetGlyphRows(0xC1, highRows);

            for (int i = 0; i < GimeFont.Height; i++)
                Assert.That(highRows[i], Is.EqualTo(baseRows[i]), $"row {i}");
        }

        [Test]
        public void LegacyMode_DelegatesToVdg()
        {
            // Set the COCO bit (INIT0 b7) → legacy mode → GimeVideo returns the
            // stub VDG's 256x192 buffer and mirrors its caps.
            _gime.WriteRegister(0xFF90, 0x80);

            uint[]? fb = _video.GetDisplayBuffer();
            Assert.That(fb!.Length, Is.EqualTo(256 * 192), "legacy frame comes from the VDG");
            Assert.That(_video.Capabilities.Width, Is.EqualTo(256));
            Assert.That(_video.Capabilities.Height, Is.EqualTo(192));
        }
    }
}
