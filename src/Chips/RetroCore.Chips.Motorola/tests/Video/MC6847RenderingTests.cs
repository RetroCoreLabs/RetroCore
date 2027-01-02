//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.Video.MC6847;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.Video
{
    /// <summary>
    /// Pixel-level rendering tests for the MC6847 VDG, pinning the documented
    /// hardware behaviour of each display mode: resolution / full-screen scaling,
    /// the colour set selected by CSS, the 8-colour semigraphics-4 blocks, and
    /// alphanumeric foreground colour.
    /// </summary>
    /// <remarks>
    /// The MC6847 always paints a fixed 256×192 active area. Low-resolution
    /// graphics modes (e.g. RG2 = 128×96, the BASIC PMODE 0) are stretched by the
    /// VDG/SAM scan machinery to fill that 256×192 area — every on-screen pixel
    /// (including the bottom-right corner) must carry rendered content, not the
    /// power-on fill. These tests probe that.
    ///
    /// Probe trick: <see cref="MC6847VDG"/> resets its framebuffer to
    /// <c>0x08FF08</c> (a bright green that is NOT in the render palette), while a
    /// rendered green pixel is <c>0x1BFF00</c>. Any pixel still equal to the reset
    /// fill was never drawn — a coverage hole.
    ///
    /// Mode is driven exactly as the Dragon hardware drives it: PIA1 Port B bits
    /// 3-7 (¬A/G, GM2..GM0, CSS) via <see cref="MC6847VDG.UpdateFromPia"/>, and the
    /// SAM V-bits via <see cref="MC6847VDG.UpdateFromSam"/>. Video RAM is served
    /// through <see cref="MC6847VDG.OnReadMemory"/> from a flat byte array.
    /// </remarks>
    [TestFixture]
    [Category("Dragon32")]
    [Category("VDG")]
    [Category("VDGRendering")]
    public class MC6847RenderingTests
    {
        private const int Width = 256;
        private const int Height = 192;
        private const uint Rgb = 0x00FFFFFFu;

        // Render palette (the chip's colours_array). These are the values the VDG
        // writes; the power-on fill (0x08FF08) is deliberately different so an
        // un-rendered pixel is detectable.
        // The colours are worked out from the voltages in the MC6847 data sheet, page 3 and
        // figure 10, as a television shows them; the calculation is with colours_array, and
        // MC6847ColourTests works each one out again.
        private const uint Green = 0x1BFF00;
        private const uint Yellow = 0xFFFF1F;
        private const uint Blue = 0x3C12FF;
        private const uint Red = 0xB9003C;
        private const uint Buff = 0xFFFFFF;   // "white"/buff
        private const uint Cyan = 0x1BD999;
        private const uint Magenta = 0xFF2FFF;
        private const uint Orange = 0xFF8300;
        private const uint Black = 0x000000;
        private const uint NeverDrawn = 0x08FF08;   // power-on fill, never rendered (distinct from rendered green)

        // PIA1-PB mode bits as the VDG consumes them (already shifted right by 3
        // so bit4 = ¬A/G, bit3 = GM2, bit2 = GM1, bit1 = GM0, bit0 = CSS).
        private const byte Graphics = 0x10;     // ¬A/G : graphics
        private const byte Css = 0x01;    // colour-set select

        private MC6847VDG _vdg = null!;
        private byte[] _vram = null!;

        [SetUp]
        public void SetUp()
        {
            _vdg = new MC6847VDG();
            _vram = new byte[0x10000];
            _vdg.OnReadMemory += (ushort addr, ref byte value) => value = _vram[addr & 0xFFFF];
            // SAM default video base is offset 2 → $0400. Keep it; fill from there.
        }

        private uint Px(int x, int y) => _vdg.DisplayMemory[y * Width + x] & Rgb;

        private void FillVram(byte value)
        {
            for (int i = 0; i < _vram.Length; i++) _vram[i] = value;
        }

        private void RenderFrame()
        {
            // One full field is ~20000 master cycles (192 lines). Tick generously
            // so the frame-render at VSYNC runs at least once.
            for (int i = 0; i < 25_000; i++) _vdg.Tick(1);
        }

        // Count how many of the 256×192 pixels are still the power-on fill — i.e.
        // were never touched by the renderer. 0 = full coverage.
        private int UnrenderedPixelCount()
        {
            int n = 0;
            uint[] fb = _vdg.DisplayMemory;
            for (int i = 0; i < Width * Height; i++)
                if ((fb[i] & Rgb) == NeverDrawn) n++;
            return n;
        }

        // ── Graphics: resolution (1bpp) modes ───────────────────────────────

        [Test]
        public void RG6_Pmode4_AllSet_FillsScreenGreen_CSS0()
        {
            // RG6 = GM2 GM1 GM0 = 1 1 1 → PB mode 0x10 | 0x0E. 256×192, 1bpp.
            _vdg.UpdateFromSam(vdgMode: 6, vdgDisplayOffset: 2);   // SAM G6R
            _vdg.UpdateFromPia((byte)(Graphics | 0x0E));                 // ¬A/G + GM2/1/0
            FillVram(0xFF);
            RenderFrame();

            Assert.That(Px(0, 0), Is.EqualTo(Green), "RG6 set bits → green (CSS=0).");
            Assert.That(Px(Width - 1, Height - 1), Is.EqualTo(Green), "RG6 must paint the bottom-right corner.");
            Assert.That(UnrenderedPixelCount(), Is.EqualTo(0), "RG6 must fully cover 256×192.");
        }

        [Test]
        public void RG6_Pmode4_AllClear_IsBlack()
        {
            _vdg.UpdateFromSam(6, 2);
            _vdg.UpdateFromPia((byte)(Graphics | 0x0E));
            FillVram(0x00);
            RenderFrame();

            Assert.That(Px(0, 0), Is.EqualTo(Black));
            Assert.That(Px(Width - 1, Height - 1), Is.EqualTo(Black));
            Assert.That(UnrenderedPixelCount(), Is.EqualTo(0), "RG6 all-clear must still cover the screen (black).");
        }

        [Test]
        public void RG6_CSS1_SetBits_AreBuff()
        {
            _vdg.UpdateFromSam(6, 2);
            _vdg.UpdateFromPia((byte)(Graphics | 0x0E | Css));
            FillVram(0xFF);
            RenderFrame();

            Assert.That(Px(0, 0), Is.EqualTo(Buff), "RG6 set bits with CSS=1 → buff/white.");
        }

        [Test]
        public void RG2_Pmode0_FillsFullScreen()
        {
            // RG2 = GM2 GM1 GM0 = 0 1 1 → PB 0x10 | 0x06. 128×96 native, must be
            // stretched ×2 in BOTH axes to fill 256×192. This is the common
            // BASIC PMODE 0 used by many tape games.
            _vdg.UpdateFromSam(3, 2);                 // SAM mode for G2R
            _vdg.UpdateFromPia((byte)(Graphics | 0x06));
            FillVram(0xFF);
            RenderFrame();

            Assert.That(Px(0, 0), Is.EqualTo(Green));
            Assert.That(Px(Width - 1, Height - 1), Is.EqualTo(Green),
                "RG2/PMODE0 must scale to the full 256×192 — bottom-right corner must be rendered.");
            Assert.That(UnrenderedPixelCount(), Is.EqualTo(0),
                "RG2/PMODE0 must leave no un-rendered (power-on-fill) pixels.");
        }

        // ── Graphics: colour (2bpp) modes ───────────────────────────────────

        [Test]
        public void CG6_Pmode3_ColourSet0_DecodesFourColours()
        {
            // CG6 = GM2 GM1 GM0 = 1 1 0 → PB 0x10 | 0x0C. 128×192, 2bpp.
            // Byte 0b00_01_10_11 = 0x1B → colours {green,yellow,blue,red}.
            _vdg.UpdateFromSam(6, 2);                 // SAM G6C shares SAM mode 6
            _vdg.UpdateFromPia((byte)(Graphics | 0x0C));
            FillVram(0x1B);
            RenderFrame();

            // Each 2-bit element is 2 pixels wide (128 native × 2 = 256).
            Assert.That(Px(0, 0), Is.EqualTo(Green), "bits 00 → green");
            Assert.That(Px(2, 0), Is.EqualTo(Yellow), "bits 01 → yellow");
            Assert.That(Px(4, 0), Is.EqualTo(Blue), "bits 10 → blue");
            Assert.That(Px(6, 0), Is.EqualTo(Red), "bits 11 → red");
            Assert.That(UnrenderedPixelCount(), Is.EqualTo(0), "CG6 must fully cover 256×192.");
        }

        [Test]
        public void CG6_Pmode3_ColourSet1_DecodesFourColours()
        {
            _vdg.UpdateFromSam(6, 2);
            _vdg.UpdateFromPia((byte)(Graphics | 0x0C | Css));
            FillVram(0x1B);
            RenderFrame();

            Assert.That(Px(0, 0), Is.EqualTo(Buff), "bits 00, CSS=1 → buff");
            Assert.That(Px(2, 0), Is.EqualTo(Cyan), "bits 01, CSS=1 → cyan");
            Assert.That(Px(4, 0), Is.EqualTo(Magenta), "bits 10, CSS=1 → magenta");
            Assert.That(Px(6, 0), Is.EqualTo(Orange), "bits 11, CSS=1 → orange");
        }

        [Test]
        public void Cg_RowCountComesFromSamVMode_Not192WhenV6()
        {
            // The geometry (rows, bytes/row) must come from the SAM V-mode, not
            // the PIA GM bits. A game can run SAM V=6 (192 rows × 32 B) with a CG
            // (2bpp) pixel decode via PIA ¬A/G=1, GM0=0 — that is a 128×192
            // 4-colour screen (PMODE3-like). The earlier code derived the row
            // count from the PIA GM bits (→ CG3 = 96 rows, doubled), so the bottom
            // half was wrong / the image came out at half height. Put distinctive
            // data at native row 150 and require it to appear near the bottom —
            // only possible if all 192 rows are fetched.
            _vdg.UpdateFromSam(6, 2);                 // SAM V=6 → 192 rows, 32 B/row
            _vdg.UpdateFromPia((byte)(Graphics | 0x08));    // ¬A/G=1, GM=100 → CG (2bpp)

            FillVram(0x00);                           // bits 00 → green everywhere
            // SAM base = offset 2 → $0400. Native row 150 = +150*32 bytes.
            int row150 = 0x0400 + 150 * 32;
            for (int i = 0; i < 32; i++) _vram[row150 + i] = 0xFF;  // bits 11 → red

            RenderFrame();

            Assert.That(Px(0, 0), Is.EqualTo(Green), "Top row (native row 0 = 0x00) → green.");
            Assert.That(Px(0, 150), Is.EqualTo(Red),
                "Native row 150 (only reachable with 192-row SAM V=6 geometry) must render red at scanline 150.");
            Assert.That(UnrenderedPixelCount(), Is.EqualTo(0), "V=6 CG must cover the full 256×192.");
        }

        [Test]
        public void CG3_Pmode1_FillsFullScreen()
        {
            // CG3 = GM2 GM1 GM0 = 1 0 0 → PB 0x10 | 0x08. 128×96, 2bpp. Must
            // scale to fill 256×192 (BASIC PMODE 1).
            _vdg.UpdateFromSam(4, 2);
            _vdg.UpdateFromPia((byte)(Graphics | 0x08));
            FillVram(0x00);   // all bits 00 → green (CSS0)
            RenderFrame();

            Assert.That(Px(0, 0), Is.EqualTo(Green));
            Assert.That(Px(Width - 1, Height - 1), Is.EqualTo(Green),
                "CG3/PMODE1 must scale to the full 256×192.");
            Assert.That(UnrenderedPixelCount(), Is.EqualTo(0));
        }

        // ── Semigraphics-4 ──────────────────────────────────────────────────

        [Test]
        public void SG4_AllBlocksSet_FillsCellWithSelectedColour()
        {
            // Alphanumeric/SG4 mode: ¬A/G = 0. A data byte with bit7 = 1 selects
            // semigraphics-4. Colour = bits 6-4, luminance = bits 3-0 (the 2×2
            // block). 0x8F = SG + colour 000 (green) + all four blocks on.
            _vdg.UpdateFromSam(0, 2);
            _vdg.UpdateFromPia(0x00);              // alpha/semigraphics, CSS=0
            FillVram(0x8F);                        // every cell: green, all blocks
            RenderFrame();

            // The whole cell grid is filled green; black background only where a
            // block bit is clear (none here).
            Assert.That(Px(0, 0), Is.EqualTo(Green), "SG4 all-blocks-on top-left → green.");
            Assert.That(Px(4, 6), Is.EqualTo(Green), "SG4 bottom-right sub-block → green.");
        }

        [Test]
        public void SG4_ColourBitsSelectColour()
        {
            // Colour bits 6-4 = 011 → red (index 3 in the 8-colour set). 0xB? :
            // 0x80 (SG) | 0x30 (colour 011) | 0x0F (all blocks) = 0xBF.
            _vdg.UpdateFromSam(0, 2);
            _vdg.UpdateFromPia(0x00);
            FillVram(0xBF);
            RenderFrame();

            Assert.That(Px(0, 0), Is.EqualTo(Red), "SG4 colour bits 011 → red.");
        }

        [Test]
        public void SG4_ClearBlock_IsBlack()
        {
            // 0x80 = SG, colour 000 (green), all four block bits CLEAR → entire
            // cell black.
            _vdg.UpdateFromSam(0, 2);
            _vdg.UpdateFromPia(0x00);
            FillVram(0x80);
            RenderFrame();

            Assert.That(Px(0, 0), Is.EqualTo(Black), "SG4 with no blocks set → black cell.");
        }

        // ── Alphanumeric ────────────────────────────────────────────────────

        [Test]
        public void Alpha_Css0_ForegroundIsGreen()
        {
            // Alphanumeric internal: ¬A/G = 0, data bit7 = 0. Char code 0x0F is a
            // solid-ish glyph ('O' family) with set pixels. Foreground = green on
            // black for CSS=0.
            _vdg.UpdateFromSam(0, 2);
            _vdg.UpdateFromPia(0x00);
            FillVram(0x0F);
            RenderFrame();

            bool anyGreen = false, anyBlack = false;
            for (int y = 0; y < 12; y++)
                for (int x = 0; x < 8; x++)
                {
                    uint p = Px(x, y);
                    if (p == Green) anyGreen = true;
                    if (p == Black) anyBlack = true;
                }
            Assert.That(anyGreen, Is.True, "Alpha CSS=0 glyph must have green foreground pixels.");
            Assert.That(anyBlack, Is.True, "Alpha glyph cell must have black background pixels.");
        }

        // ── Semigraphics-6 (¬INT/EXT) + per-byte mode mixing ────────────────

        // PIA1-PB GM0 / ¬INT/EXT bit (pre-shifted: bit1). Selects SG6 over SG4.
        private const byte External = 0x02;

        [Test]
        public void Sg6_ViaExternalMode_ColourFromTopTwoBits()
        {
            // ¬A/G = 0, ¬INT/EXT = 1 (ALPHA_EXTERNAL). A byte with bit7 set is a
            // semigraphics-6 cell: colour = bits 7-6 (+CSS), 2×3 block in bits 5-0.
            // 0xFF → colour bits 11 = index 3 (red, CSS=0), all blocks on.
            _vdg.UpdateFromSam(0, 2);
            _vdg.UpdateFromPia(External);
            FillVram(0xFF);
            RenderFrame();

            Assert.That(Px(0, 0), Is.EqualTo(Red),
                "SG6 0xFF → colour bits 11 → red (CSS=0); proves EXT selects SG6, not SG4 (which would be orange).");
        }

        [Test]
        public void Sg6_L5LuminanceBit_RendersTopThird()
        {
            // Regression for the SG6 mask: the luminance field is 6 bits (L5..L0).
            // 0xA0 = bit7 (SG) + bits7-6 = 10 (blue) + L5 set (0x20). The top
            // third of the cell (rows 0-3) left half must be drawn. With the old
            // 5-bit mask (0x1f) L5 was discarded and the cell came out blank.
            _vdg.UpdateFromSam(0, 2);
            _vdg.UpdateFromPia(External);
            FillVram(0xA0);
            RenderFrame();

            Assert.That(Px(0, 0), Is.EqualTo(Blue), "SG6 L5 → top-third left half must render (blue).");
            Assert.That(Px(0, 8), Is.EqualTo(Black), "SG6 with only L5 set → bottom third stays black.");
        }

        [Test]
        public void PerByteMixing_AlphaAndSemigraphics_InSameRow()
        {
            // One alphanumeric row can mix text and semigraphics cell-by-cell via
            // data bit 7. Cell 0 = alpha glyph (bit7=0), cell 1 = SG4 block
            // (bit7=1, colour 011 = red, all blocks). They must render in their
            // own per-byte modes side by side.
            _vdg.UpdateFromSam(0, 2);
            _vdg.UpdateFromPia(0x00);   // alpha/SG4, CSS=0
            const int TextScreen = 0x0400;   // SAM offset 2 → $0400
            _vram[TextScreen + 0] = 0x0F;    // alphanumeric glyph
            _vram[TextScreen + 1] = 0xBF;    // SG4: colour 011 (red) + all blocks
            RenderFrame();

            // Cell 1 (pixels 8..15) is a solid red SG4 block.
            Assert.That(Px(8, 0), Is.EqualTo(Red), "Cell 1 must render as an SG4 red block.");
            // Cell 0 (pixels 0..7) is text: green foreground + black background.
            bool cell0Green = false, cell0Black = false;
            for (int yy = 0; yy < 12; yy++)
                for (int xx = 0; xx < 8; xx++)
                {
                    uint p = Px(xx, yy);
                    if (p == Green) cell0Green = true;
                    if (p == Black) cell0Black = true;
                }
            Assert.That(cell0Green && cell0Black, Is.True,
                "Cell 0 must render as an alphanumeric glyph (green on black) in the same row as the SG4 cell.");
        }

        [Test]
        public void Nitros9Console_ExternalAlphaTextRendersAsText_NotColouredBlocks()
        {
            // The NitrOS-9 Dragon 64 console is plain alphanumeric text. It runs
            // with ¬A/G=0, SAM V=0, CSS=0, and enables the lowercase charset via
            // PIA-PB4 → our decoder sees ¬INT/EXT and selects ALPHA_EXTERNAL. The
            // screen is blank-filled with $60 (inverse space) plus bit7-clear text
            // bytes. This must render as text colours (green / black), NEVER as
            // coloured semigraphics blocks on a red background.
            _vdg.UpdateFromSam(0, 2);
            _vdg.UpdateFromPia(External);    // ¬A/G=0, ¬INT/EXT=1 → ALPHA_EXTERNAL
            FillVram(0x60);             // NitrOS-9 blank cell (inverse space)
            _vram[0x0400] = 0x01;       // a text glyph (bit7 clear) in cell 0
            RenderFrame();

            // No pixel anywhere may be one of the semigraphics/graphics colours —
            // the console is monochrome green text.
            uint[] forbidden = { Red, Blue, Yellow, Magenta, Cyan, Orange };
            for (int i = 0; i < Width * Height; i++)
            {
                uint p = _vdg.DisplayMemory[i] & Rgb;
                for (int colour = 0; colour < forbidden.Length; colour++)
                    Assert.That(p, Is.Not.EqualTo(forbidden[colour]),
                        "Alphanumeric console must never render a semigraphics/graphics colour (e.g. the maroon RED background bug).");
            }
        }

        // ── Mid-frame mode switch (raster interrupt) ────────────────────────

        [Test]
        public void MidFrame_ModeSwitch_AppliesOnlyToLowerScanlines()
        {
            // Many games change the VDG mode partway down the screen on a raster
            // (HSYNC/FS) interrupt — e.g. a graphics playfield with a text/score
            // band. The renderer must latch the mode per scanline so the switch
            // affects only the lines BELOW it, not the whole field.
            //
            // Top: RG6 (PMODE4) with all bits set → green. After ~line 96 switch
            // to alphanumeric; VRAM still 0xFF, which in alpha mode is a
            // semigraphics-4 cell (bit7 set), colour bits 6-4 = 111 → orange.

            const int TicksPerLine = 57;    // 56.875: 227.5 periods of the chip's clock, four to a CPU cycle

            int vsyncs = 0;
            _vdg.OnVsync += _ => vsyncs++;

            _vdg.UpdateFromSam(6, 2);
            _vdg.UpdateFromPia((byte)(Graphics | 0x0E));   // RG6
            FillVram(0xFF);

            // Render the top ~96 scanlines of the field in RG6.
            for (int i = 0; i < 96 * TicksPerLine; i++) _vdg.Tick(1);

            // Raster-interrupt mode switch → alphanumeric.
            _vdg.UpdateFromSam(0, 2);
            _vdg.UpdateFromPia(0x00);

            // Finish the field; stop the instant VSYNC fires (before the next
            // field repaints line 0).
            int guard = 0;
            while (vsyncs == 0 && guard++ < 100_000) _vdg.Tick(1);

            Assert.That(Px(0, 10), Is.EqualTo(Green),
                "Top band (rendered before the switch) must stay RG6 green.");
            Assert.That(Px(0, 180), Is.EqualTo(Orange),
                "Bottom band (rendered after the switch) must be the new mode — SG4 colour 111 (orange).");
        }

        [Test]
        public void Alpha_UsesAuthenticFont_GlyphAtCorrectScanRow()
        {
            // The internal character ROM (font_6847) places glyphs starting at
            // scan row 3 of the 8×12 cell. Char code 1 = 'A'; its row 3 is the
            // apex 0x08 (a single dot at x=4), row 2 is blank. The old custom
            // font shifted glyphs up one row (apex at row 2), which this pins.
            _vdg.UpdateFromSam(0, 2);
            _vdg.UpdateFromPia(0x00);
            FillVram(0x01);            // 'A' in every cell
            RenderFrame();

            Assert.That(Px(4, 3), Is.EqualTo(Green), "'A' apex dot must be on scan row 3 (authentic font_6847 position).");
            Assert.That(Px(4, 2), Is.EqualTo(Black), "Scan row 2 of 'A' must be blank — text must not sit one pixel high.");
        }

        [Test]
        public void Alpha_Inverse_SwapsForegroundAndBackground()
        {
            // Bit 6 set = inverse video. Char 0x40 = code 0 inverse → background
            // becomes green, glyph dots become black.
            _vdg.UpdateFromSam(0, 2);
            _vdg.UpdateFromPia(0x00);
            FillVram(0x40);            // code 0, inverse
            RenderFrame();

            // An inverse blank (code 0) should be predominantly green.
            int green = 0;
            for (int y = 0; y < 12; y++)
                for (int x = 0; x < 8; x++)
                    if (Px(x, y) == Green) green++;
            Assert.That(green, Is.GreaterThan(0), "Inverse-video cell must show green background.");
        }
    }
}
