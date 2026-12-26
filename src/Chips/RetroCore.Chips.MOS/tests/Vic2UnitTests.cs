//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VICII;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Module-level validation of each VIC-II sub-unit against the documented
    /// formulas in the MOS 6567/6569 application note and the C64 VIC-II
    /// reference (zimmers.net "vic-ii.txt"). These tests pin the behaviour the
    /// chip-level engine composes, so a regression in any single unit is caught
    /// in isolation.
    /// </summary>
    [TestFixture]
    public class Vic2UnitTests
    {
        // ── VicPalette ──

        /// <summary>The palette has 16 fully-opaque ARGB entries; 0 = black, 1 = white.</summary>
        [Test]
        public void Palette_Has16OpaqueEntries()
        {
            Assert.That(VicPalette.Colors.Length, Is.EqualTo(16));
            Assert.That(VicPalette.Colors[0], Is.EqualTo(0xFF000000), "colour 0 is black");
            Assert.That(VicPalette.Colors[1], Is.EqualTo(0xFFFFFFFF), "colour 1 is white");
            for (int i = 0; i < 16; i++)
            {
                Assert.That(VicPalette.Colors[i] & 0xFF000000, Is.EqualTo(0xFF000000), $"colour {i} must be opaque");
            }
        }

        // ── MemoryUnit address generation (app-note §3.6.2) ──

        /// <summary>
        /// $D018 = $14 is the C64 default: screen at $0400, char base $1000,
        /// sprite pointers at $07F8.
        /// </summary>
        [Test]
        public void MemoryUnit_DefaultPointers_MatchC64Layout()
        {
            MemoryUnit mem = new MemoryUnit();
            mem.UpdateMemoryPointers(0x14, 0x00);

            Assert.That(mem.c_addr_or, Is.EqualTo(0x0400), "screen (video matrix) base");
            Assert.That(mem.g_addr_or, Is.EqualTo(0x1000), "character generator base");
            Assert.That(mem.p_addr_or, Is.EqualTo(0x07F8), "sprite-pointer base");
            Assert.That(mem.i_addr, Is.EqualTo(0x3FFF), "idle-access address");
            Assert.That(mem.g_addr_and, Is.EqualTo(0xFFFF), "no ECM masking");
        }

        /// <summary>The ECM bit forces address lines 9 and 10 low on g/i accesses.</summary>
        [Test]
        public void MemoryUnit_EcmBit_MasksAddressLines9And10()
        {
            MemoryUnit mem = new MemoryUnit();
            mem.UpdateMemoryPointers(0x14, VicConstants.CTRL1_ECM);

            ushort masked = unchecked((ushort)~((1 << 10) | (1 << 9)));
            Assert.That(mem.i_addr, Is.EqualTo((ushort)(0x3FFF & masked)), "i_addr = $39FF under ECM");
            Assert.That(mem.g_addr_and, Is.EqualTo((ushort)(0xFFFF & masked)), "g AND-mask clears bits 9/10");
        }

        /// <summary>Each $D018 nibble maps to the correct base address.</summary>
        [Test]
        public void MemoryUnit_PointerNibbles_DecodeCorrectly()
        {
            MemoryUnit mem = new MemoryUnit();
            // Screen at $C000 (VM nibble = $F), char base $3800 (CB bits = $E).
            mem.UpdateMemoryPointers(0xFE, 0x00);
            Assert.That(mem.c_addr_or, Is.EqualTo(0xF << 10));        // (0xF0<<6) = $3C00? verify below
            Assert.That(mem.c_addr_or, Is.EqualTo(0x3C00));
            Assert.That(mem.g_addr_or, Is.EqualTo((0x0E) << 10));    // $3800
            Assert.That(mem.g_addr_or, Is.EqualTo(0x3800));
            Assert.That(mem.p_addr_or, Is.EqualTo(0x3C00 | 0x3F8));
        }

        // ── GraphicsUnit mode select (ECM/BMM/MCM → 0..7) ──

        /// <summary>The display mode is (ECM|BMM from ctrl1, MCM from ctrl2) >> 4.</summary>
        [Test]
        public void GraphicsUnit_ModeSelect_CoversAllEight()
        {
            GraphicsUnit g = new GraphicsUnit();

            g.UpdateMode(0x00, 0x00); Assert.That(g.mode, Is.EqualTo(0), "standard text");
            g.UpdateMode(0x00, VicConstants.CTRL2_MCM); Assert.That(g.mode, Is.EqualTo(1), "multicolour text");
            g.UpdateMode(VicConstants.CTRL1_BMM, 0x00); Assert.That(g.mode, Is.EqualTo(2), "standard bitmap");
            g.UpdateMode(VicConstants.CTRL1_BMM, VicConstants.CTRL2_MCM); Assert.That(g.mode, Is.EqualTo(3), "multicolour bitmap");
            g.UpdateMode(VicConstants.CTRL1_ECM, 0x00); Assert.That(g.mode, Is.EqualTo(4), "ECM text");
            g.UpdateMode(VicConstants.CTRL1_ECM, VicConstants.CTRL2_MCM); Assert.That(g.mode, Is.EqualTo(5), "invalid ECM+MCM");
            g.UpdateMode((byte)(VicConstants.CTRL1_ECM | VicConstants.CTRL1_BMM), 0x00); Assert.That(g.mode, Is.EqualTo(6), "invalid ECM+BMM");
            g.UpdateMode((byte)(VicConstants.CTRL1_ECM | VicConstants.CTRL1_BMM), VicConstants.CTRL2_MCM); Assert.That(g.mode, Is.EqualTo(7), "invalid ECM+BMM+MCM");
        }

        // ── GraphicsUnit pixel decode (mode 0 standard text) ──

        /// <summary>
        /// Mode 0: a set high shifter bit yields the foreground colour (from bits
        /// 8-11 of c-data, opaque), a clear bit yields background colour 0.
        /// </summary>
        [Test]
        public void GraphicsUnit_DecodeMode0_ForegroundVsBackground()
        {
            GraphicsUnit g = new GraphicsUnit();
            g.bg_rgba8[0] = 0x00112233; // alpha clear → background contract
            g.c_data = 0x0100;          // foreground colour index 1 (white) in bits 8-11

            g.outp = 0x80; // high bit set → foreground
            Assert.That(g.DecodeMode0(), Is.EqualTo(VicPalette.Colors[1]));

            g.outp = 0x00; // high bit clear → background
            Assert.That(g.DecodeMode0(), Is.EqualTo(0x00112233u));
        }

        /// <summary>
        /// Mode 2 (standard bitmap): foreground from upper nibble of c-data
        /// (opaque), background from lower nibble (alpha forced clear so the
        /// multiplexer treats it as background).
        /// </summary>
        [Test]
        public void GraphicsUnit_DecodeMode2_BitmapNibbles()
        {
            GraphicsUnit g = new GraphicsUnit();
            g.c_data = 0x71; // fg index 7, bg index 1

            g.outp = 0x80;
            Assert.That(g.DecodeMode2(), Is.EqualTo(VicPalette.Colors[7]), "foreground opaque");

            g.outp = 0x00;
            Assert.That(g.DecodeMode2(), Is.EqualTo(VicPalette.Colors[1] & 0x00FFFFFF), "background alpha clear");
        }

        // ── SpriteUnit horizontal geometry ──

        /// <summary>
        /// Sprite first-cycle = X/8 + 13, offset = X &amp; 7, unexpanded width
        /// spans 2 (+1 when offset non-zero) cycles.
        /// </summary>
        [Test]
        public void SpriteUnit_Position_BasicGeometry()
        {
            SpriteUnit s = new SpriteUnit();
            s.UpdateSpritePositions(0, mx: 0, mx8: 0, mxe: 0, mye: 0xFF);

            Assert.That(s.h_first[0], Is.EqualTo(13));
            Assert.That(s.h_offset[0], Is.EqualTo(0));
            Assert.That(s.h_last[0], Is.EqualTo(15)); // 13 + (2 + 0)
        }

        /// <summary>The X MSB register lifts the sprite past X=255.</summary>
        [Test]
        public void SpriteUnit_Position_XMsbAddsHighBit()
        {
            SpriteUnit s = new SpriteUnit();
            // Sprite 0: low byte 0, MSB set → X = 256 → first cycle = 256/8 + 13 = 45.
            s.UpdateSpritePositions(0, mx: 0, mx8: 0x01, mxe: 0, mye: 0xFF);
            Assert.That(s.h_first[0], Is.EqualTo(45));
        }

        /// <summary>X-expansion widens the visible cycle span.</summary>
        [Test]
        public void SpriteUnit_Position_XExpansionWidens()
        {
            SpriteUnit s = new SpriteUnit();
            s.UpdateSpritePositions(0, mx: 0, mx8: 0, mxe: 0x01, mye: 0xFF);
            // expanded width = 5 (+0 since offset 0) → last = 13 + 5 = 18.
            Assert.That(s.h_last[0], Is.EqualTo(18));
        }

        /// <summary>A clear MxYE bit sets the sprite's vertical expansion flip-flop.</summary>
        [Test]
        public void SpriteUnit_Position_YExpandFlipFlop()
        {
            SpriteUnit s = new SpriteUnit();
            s.UpdateSpritePositions(0, mx: 0, mx8: 0, mxe: 0, mye: 0x00); // MxYE clear
            Assert.That(s.expand[0], Is.True);
        }

        // ── SpriteUnit colour priority multiplexer ──

        /// <summary>No sprite colour → the bitmap colour passes through (opaque).</summary>
        [Test]
        public void ColorMultiplexer_NoSprite_UsesBitmap()
        {
            SpriteUnit s = new SpriteUnit();
            uint result = s.ColorMultiplexer(bmc: 0x00123456, sc: 0, mdp: 0xFF);
            Assert.That(result, Is.EqualTo(0xFF123456));
        }

        /// <summary>With no data-priority, the sprite colour is in front of the bitmap.</summary>
        [Test]
        public void ColorMultiplexer_SpriteInFront_WhenNoPriority()
        {
            SpriteUnit s = new SpriteUnit();
            // sprite 0 produced the colour (alpha bit 24 set); mdp bit 0 clear.
            uint sc = 0x01000000 | 0x00AABBCC;
            uint result = s.ColorMultiplexer(bmc: 0x00112233, sc: sc, mdp: 0x00);
            Assert.That(result, Is.EqualTo(0xFFAABBCC));
        }

        /// <summary>
        /// With data-priority set and a foreground bitmap pixel (alpha 0xFF), the
        /// bitmap wins over the sprite.
        /// </summary>
        [Test]
        public void ColorMultiplexer_DataPriority_BitmapForegroundWins()
        {
            SpriteUnit s = new SpriteUnit();
            uint sc = 0x01000000 | 0x00AABBCC;   // sprite 0
            uint bmc = 0xFF112233;               // foreground bitmap (alpha set)
            uint result = s.ColorMultiplexer(bmc, sc, mdp: 0x01); // priority for sprite 0
            Assert.That(result, Is.EqualTo(0xFF112233));
        }

        /// <summary>
        /// With data-priority set but a background bitmap pixel (alpha clear), the
        /// sprite shows through.
        /// </summary>
        [Test]
        public void ColorMultiplexer_DataPriority_SpriteOverBackground()
        {
            SpriteUnit s = new SpriteUnit();
            uint sc = 0x01000000 | 0x00AABBCC;
            uint bmc = 0x00112233;               // background bitmap (alpha clear)
            uint result = s.ColorMultiplexer(bmc, sc, mdp: 0x01);
            Assert.That(result, Is.EqualTo(0xFFAABBCC));
        }

        /// <summary>A sprite-vs-data overlap latches the IMBC interrupt + collision register.</summary>
        [Test]
        public void SpriteUnit_TestMobDataCollision_LatchesOnForegroundOverlap()
        {
            SpriteUnit s = new SpriteUnit();
            VicRegisters reg = new VicRegisters();

            // sprite 3 produced a colour (alpha bit 24+3), bitmap is foreground (alpha 0xFF).
            uint sc = (uint)(1 << (24 + 3));
            uint bmc = 0xFF000000;
            s.TestMobDataCollision(bmc, sc, reg);

            Assert.That(reg[VReg.SPFGCL_mcd] & (1 << 3), Is.EqualTo(1 << 3), "collision bit for sprite 3");
            Assert.That(reg[VReg.VICIRQ_int_latch] & VicConstants.INT_IMBC, Is.EqualTo(VicConstants.INT_IMBC));
        }

        // ── BorderUnit comparison values + flip-flops ──

        /// <summary>CSEL selects the 40- vs 38-column left/right border cycles.</summary>
        [Test]
        public void BorderUnit_CSEL_SelectsLeftRight()
        {
            BorderUnit b = new BorderUnit();

            b.UpdateBorderCSEL(VicConstants.CTRL2_CSEL); // CSEL=1, 40 columns
            Assert.That(b.left, Is.EqualTo(VicConstants.CSEL1_BORDER_LEFT));
            Assert.That(b.right, Is.EqualTo(VicConstants.CSEL1_BORDER_RIGHT));

            b.UpdateBorderCSEL(0x00); // CSEL=0, 38 columns
            Assert.That(b.left, Is.EqualTo(VicConstants.CSEL0_BORDER_LEFT));
            Assert.That(b.right, Is.EqualTo(VicConstants.CSEL0_BORDER_RIGHT));
        }

        /// <summary>RSEL selects the 25- vs 24-row top/bottom border rasters.</summary>
        [Test]
        public void BorderUnit_RSEL_SelectsTopBottom()
        {
            BorderUnit b = new BorderUnit();

            b.UpdateBorderRSEL(VicConstants.CTRL1_RSEL); // RSEL=1, 25 rows
            Assert.That(b.top, Is.EqualTo(VicConstants.RSEL1_BORDER_TOP));
            Assert.That(b.bottom, Is.EqualTo(VicConstants.RSEL1_BORDER_BOTTOM));

            b.UpdateBorderRSEL(0x00); // RSEL=0, 24 rows
            Assert.That(b.top, Is.EqualTo(VicConstants.RSEL0_BORDER_TOP));
            Assert.That(b.bottom, Is.EqualTo(VicConstants.RSEL0_BORDER_BOTTOM));
        }

        /// <summary>The right edge sets the main flip-flop; the left edge clears it when vert is clear.</summary>
        [Test]
        public void BorderUnit_MainFlipFlop_SetRightClearLeft()
        {
            BorderUnit b = new BorderUnit();
            b.UpdateBorderCSEL(VicConstants.CTRL2_CSEL); // left=16, right=56

            b.Right(56);
            Assert.That(b.main, Is.True, "main set at right edge");

            // At the left edge, with vert clear, main is reset.
            b.vert = false;
            b.Left(16, v_count: 100, ctrl_1: VicConstants.CTRL1_DEN);
            Assert.That(b.main, Is.False, "main cleared at left edge");
        }

        /// <summary>End() sets vert at the bottom raster and clears it at the top raster when DEN is set.</summary>
        [Test]
        public void BorderUnit_VertFlipFlop_EndOfLineRules()
        {
            BorderUnit b = new BorderUnit();
            b.UpdateBorderRSEL(VicConstants.CTRL1_RSEL); // top=51, bottom=251

            b.End(251, VicConstants.CTRL1_DEN);
            Assert.That(b.vert, Is.True, "vert set at bottom raster");

            b.End(51, VicConstants.CTRL1_DEN);
            Assert.That(b.vert, Is.False, "vert cleared at top raster (DEN set)");
        }

        // ── RasterUnit badline / display state ──

        /// <summary>A Bad Line needs the raster range, the DEN-in-$30 latch, and a YSCROLL match.</summary>
        [Test]
        public void RasterUnit_Badline_RequiresEnableAndYscrollMatch()
        {
            RasterUnit rs = new RasterUnit();
            byte ctrl1 = (byte)(VicConstants.CTRL1_DEN | 0x00); // DEN set, YSCROLL=0

            // Establish the frame badline-enable latch at raster $30.
            rs.v_count = 0x30;
            rs.UpdateBadline(ctrl1);
            Assert.That(rs.badline, Is.True, "raster $30 with YSCROLL 0 is a Bad Line");
            Assert.That(rs.display_state, Is.True, "Bad Line forces display state");

            // A line whose low 3 bits differ from YSCROLL is not a Bad Line.
            rs.v_count = 0x31;
            rs.UpdateBadline(ctrl1);
            Assert.That(rs.badline, Is.False, "YSCROLL mismatch → not a Bad Line");
        }

        /// <summary>With DEN never set in $30, no Bad Line occurs all frame.</summary>
        [Test]
        public void RasterUnit_Badline_SuppressedWhenDenClearAt30()
        {
            RasterUnit rs = new RasterUnit();
            byte ctrl1 = 0x00; // DEN clear, YSCROLL 0

            rs.v_count = 0x30;
            rs.UpdateBadline(ctrl1);
            Assert.That(rs.frame_badlines_enabled, Is.False);
            Assert.That(rs.badline, Is.False);

            rs.v_count = 0x38; // would match YSCROLL but enable latch is off
            rs.UpdateBadline(ctrl1);
            Assert.That(rs.badline, Is.False);
        }

        /// <summary>Outside raster $30-$F7 the Bad-Line state is always off.</summary>
        [Test]
        public void RasterUnit_Badline_OffOutsideRange()
        {
            RasterUnit rs = new RasterUnit();
            rs.v_count = 0xF8;
            rs.UpdateBadline((byte)(VicConstants.CTRL1_DEN));
            Assert.That(rs.badline, Is.False);
            Assert.That(rs.frame_badlines_enabled, Is.False);
        }

        /// <summary>The raster-compare line is (RST8 &lt;&lt; 1) | low byte.</summary>
        [Test]
        public void RasterUnit_IrqLine_CombinesRst8()
        {
            RasterUnit rs = new RasterUnit();
            rs.UpdateRasterIrqLine(VicConstants.CTRL1_RST8, 0x00);
            Assert.That(rs.v_irqline, Is.EqualTo(256));

            rs.UpdateRasterIrqLine(0x00, 0x40);
            Assert.That(rs.v_irqline, Is.EqualTo(0x40));
        }

        /// <summary>At RC=7 with no Bad Line, display state drops to idle and VCBASE latches VC.</summary>
        [Test]
        public void RasterUnit_DisplayState_IdleAtRc7()
        {
            RasterUnit rs = new RasterUnit();
            rs.display_state = true;
            rs.badline = false;
            rs.rc = 7;
            rs.vc = 0x123;

            rs.UpdateDisplayState();

            Assert.That(rs.vc_base, Is.EqualTo(0x123), "VCBASE latched from VC");
            Assert.That(rs.display_state, Is.False, "dropped to idle at RC=7");
        }

        /// <summary>MoveToNextRasterline wraps at VTOTAL and raises VSYNC.</summary>
        [Test]
        public void RasterUnit_NextLine_WrapsAndSignals()
        {
            RasterUnit rs = new RasterUnit();

            rs.v_count = 100;
            rs.MoveToNextRasterline(312);
            Assert.That(rs.v_count, Is.EqualTo(101));
            Assert.That(rs.hsync_flag, Is.True);
            Assert.That(rs.vsync_flag, Is.False);

            rs.v_count = 311;
            rs.MoveToNextRasterline(312);
            Assert.That(rs.v_count, Is.EqualTo(0), "wraps at VTOTAL");
            Assert.That(rs.vsync_flag, Is.True, "VSYNC at frame end");
        }

        // ── CrtState beam tracking ──

        /// <summary>NextCrtline resets X every line and Y at the vertical retrace line.</summary>
        [Test]
        public void CrtState_NextLine_ResetsBeam()
        {
            CrtState crt = new CrtState();
            crt.x = 40;
            crt.y = 5;

            crt.NextCrtline(v_count: 100, vRetracePos: 303);
            Assert.That(crt.x, Is.EqualTo(0));
            Assert.That(crt.y, Is.EqualTo(6), "Y increments off the retrace line");

            crt.NextCrtline(v_count: 303, vRetracePos: 303);
            Assert.That(crt.y, Is.EqualTo(0), "Y resets at vertical retrace");
        }
    }
}
