//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Verifies SunCgSix's Path C composition, FHC type byte (0x61),
    /// THC timing-default attach values, FBC status "not busy", Bt458 palette
    /// protocol, and Sun-3x/80 register-window + VRAM layout.
    /// </summary>
    /// <remarks>
    /// Test deviations vs the 675-line legacy <c>Emulated.Tests/SunCgSixTests.cs</c>:
    /// the legacy fixture verifies the same FHC/THC/FBC/TEC/Bt458 surfaces
    /// against the legacy DisplayChipBase API (single contiguous region,
    /// <c>Read(uint)</c> / <c>Write(uint, byte)</c>). This fresh fixture
    /// exercises the equivalent observable behaviour against the new
    /// Path C IMemoryDevice surface (register window + separate VRAM
    /// property) and adds explicit MachineBuilder integration coverage.
    /// </remarks>
    [TestFixture]
    public class SunCgSixTests
    {
        // Sun-3x/80 canonical addresses (per DOCS/Sun_Display_Memory_Map.md)
        // Register window opens at CG6_ADDR_CMAP = 0x50200000.
        // Color VRAM at CG6_ADDR_COLOR = 0x50800000 = regBase + 0x600000.
        private const uint REG_BASE = 0x50200000u;
        private const uint VRAM_BASE = 0x50800000u;

        // Offsets within the register window (window starts at OFF_CMAP).
        private const uint FHC_REG = 0x100000u;          // 0x300000 - 0x200000
        private const uint THC_BASE = 0x101000u;         // 0x301000 - 0x200000
        private const uint THC_HCMISC = THC_BASE + 0x818;
        private const uint FBC_BASE = 0x500000u;         // 0x700000 - 0x200000
        private const uint TEC_BASE = 0x501000u;         // 0x701000 - 0x200000

        private static SunCgSix Make(int cpuType = 1)
        {
            SunCgSix chip = new SunCgSix(cpuType);
            chip.SetRegisterBaseAddress(REG_BASE);
            chip.SetVramBaseAddress(VRAM_BASE);
            return chip;
        }

        // ── Path C surface ───────────────────────────────────────────

        [Test]
        public void Construction_RegisterWindowCoversCmapThroughTec()
        {
            SunCgSix chip = Make();
            // Window starts at CG6_ADDR_CMAP (0x200000) and runs through
            // end of TEC region (0x701000 + 0x1000 = 0x702000), so size is 0x502000.
            Assert.That(chip.StartAddress, Is.EqualTo(REG_BASE));
            Assert.That(chip.Size, Is.EqualTo(0x502000u));
        }

        [Test]
        public void Construction_VramExposedAs1MbDevice()
        {
            SunCgSix chip = Make();
            Assert.That(chip.Vram.Size, Is.EqualTo(0x100000u));
            Assert.That(chip.Vram.StartAddress, Is.EqualTo(VRAM_BASE));
        }

        [Test]
        public void Construction_WithTwoMegabytes_ExposesAndKeepsTheSecondMegabyte()
        {
            // The SPARCstation LX GX with its VSIMM: 2 MB, and the PROM's probe writes 1 MB in.
            SunCgSix chip = new SunCgSix(cpuType: 0, vramBytes: 0x200000);
            Assert.That(chip.Vram.Size, Is.EqualTo(0x200000u));
            chip.Vram.WriteByte(chip.Vram.StartAddress + 0x100000, 0x5A);
            Assert.That(chip.Vram.ReadByte(chip.Vram.StartAddress + 0x100000), Is.EqualTo(0x5A));
        }

        [Test]
        public void Construction_SmallerThanOnePicture_Throws()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new SunCgSix(cpuType: 0, vramBytes: 1152 * 900 - 1));
        }

        // ── FHC: type byte must be 0x61 for SunOS cgsixprobe ─────────

        [Test]
        public void Fhc_TypeByte_Reports0x61_For1152x900FastColor()
        {
            SunCgSix chip = Make();
            byte typeByte = chip.ReadByte(REG_BASE + FHC_REG);
            // cgsixprobe(): (id >> 24) & 0xF0 must equal 0x60 (P4_ID_FASTCOLOR)
            //               (id >> 24) & 0x0F must equal 0x01 (1152x900)
            Assert.That(typeByte, Is.EqualTo((byte)0x61));
            Assert.That(typeByte & 0xF0, Is.EqualTo(SunCgSix.P4_ID_FASTCOLOR));
            Assert.That(typeByte & 0x0F, Is.EqualTo(SunCgSix.P4_ID_1152X900));
        }

        [Test]
        public void Fhc_CpuType_DefaultsToMc68020ForSun3x80()
        {
            SunCgSix chip = Make(cpuType: 1);
            // CPU bits at FHC bits 10:9 = 01 (MC68020) = value 0x200
            Assert.That(chip.FhcConfig & 0x600u, Is.EqualTo(0x200u));
        }

        [Test]
        public void Fhc_CpuType_SparcSelectsZero()
        {
            SunCgSix chip = Make(cpuType: 0);
            // SPARC = 00 in bits 10:9
            Assert.That(chip.FhcConfig & 0x600u, Is.EqualTo(0u));
        }

        [Test]
        public void Fhc_RevisionAndResBits_AreReadOnly()
        {
            SunCgSix chip = Make();
            uint originalRoBits = chip.FhcConfig & 0xFFF01800u;
            // Try to overwrite all four FHC bytes
            for (uint b = 0; b < 4; b++)
                chip.WriteByte(REG_BASE + FHC_REG + b, 0xAA);
            uint afterRoBits = chip.FhcConfig & 0xFFF01800u;
            Assert.That(afterRoBits, Is.EqualTo(originalRoBits));
        }

        // ── THC HCMISC ───────────────────────────────────────────────

        [Test]
        public void Thc_Hcmisc_InitialStateHasVideoAndSyncEnabled()
        {
            SunCgSix chip = Make();
            Assert.That(chip.IsVideoEnabled, Is.True);
            // Revision bits 19:16 = 4
            Assert.That((chip.ThcHcmisc >> 16) & 0xF, Is.EqualTo(0x4u));
        }

        [Test]
        public void Thc_Hcmisc_RevisionBits_AreReadOnly()
        {
            SunCgSix chip = Make();
            uint originalRev = chip.ThcHcmisc & 0x000F0000u;
            // Try to overwrite via byte 1 (which spans bits 23:16)
            chip.WriteByte(REG_BASE + THC_HCMISC + 1, 0xFF);
            uint afterRev = chip.ThcHcmisc & 0x000F0000u;
            Assert.That(afterRev, Is.EqualTo(originalRev));
        }

        [Test]
        public void Thc_Hcmisc_VideoBit_Toggleable()
        {
            SunCgSix chip = Make();
            // VIDEO = 0x400 = byte 2 bit 2 = value 0x04 (big-endian byte 2)
            // Clear it by writing 0 to byte 2
            chip.WriteByte(REG_BASE + THC_HCMISC + 2, 0x00);
            Assert.That(chip.IsVideoEnabled, Is.False);
        }

        // ── THC raster counters: Sun TEC manual v3.0, chapter 7 ─────
        //
        // 1152x900: 92.9405 MHz pixel clock, 1504 pixels a line (94 counts of 16), 937 lines,
        // vertical sync on lines 2..5 (Tables 7-1 and 7-2). The constructor already holds
        // the Table 7-2 values for this monitor; the tests write them again so they do not
        // lean on that.

        private const uint THC_HCHSDVS = THC_BASE + 0x804;
        private const uint THC_HCHD = THC_BASE + 0x808;
        private const uint THC_HCVS = THC_BASE + 0x80C;
        private const uint THC_HCVD = THC_BASE + 0x810;
        private const long PixelsPerLine = 1504;
        private const long LinesPerScreen = 937;

        /// <summary>
        /// A hand-driven clock for the THC.
        /// </summary>
        private sealed class ManualClock
        {
            public long Nanoseconds;

            public long Read() => Nanoseconds;

            /// <summary>
            /// Move to the first nanosecond at which the pixel counter has reached the
            /// middle of <paramref name="line"/>.
            /// </summary>
            /// <param name="line">
            /// Line from the moment the counters started.
            /// </param>
            public void ToMiddleOfLine(long line)
            {
                long pixel = line * PixelsPerLine + PixelsPerLine / 2;
                Nanoseconds = (pixel * 1_000_000_000L + 92_940_499) / 92_940_500;
            }
        }

        private static void Write32(SunCgSix chip, uint offset, uint value)
        {
            chip.WriteByte(REG_BASE + offset, (byte)(value >> 24));
            chip.WriteByte(REG_BASE + offset + 1, (byte)(value >> 16));
            chip.WriteByte(REG_BASE + offset + 2, (byte)(value >> 8));
            chip.WriteByte(REG_BASE + offset + 3, (byte)value);
        }

        private static uint Read32(SunCgSix chip, uint offset)
        {
            return ((uint)chip.ReadByte(REG_BASE + offset) << 24)
                 | ((uint)chip.ReadByte(REG_BASE + offset + 1) << 16)
                 | ((uint)chip.ReadByte(REG_BASE + offset + 2) << 8)
                 | chip.ReadByte(REG_BASE + offset + 3);
        }

        /// <summary>
        /// A CG6 started the way the Sun-3 v3.0.1 PROM starts it: RESET, then HCMISC 0x8F,
        /// then the 1152x900 timing values, all at time zero.
        /// </summary>
        private static SunCgSix MakeTimed(ManualClock clock)
        {
            SunCgSix chip = Make();
            chip.TimeSource = clock.Read;
            Write32(chip, THC_HCMISC, 0x00001000);
            Write32(chip, THC_HCMISC, 0x0000008F);
            Write32(chip, THC_HCVS, 0x00010005);
            Write32(chip, THC_HCHD, 0x0015005D);
            Write32(chip, THC_HCVD, 0x002403A8);
            return chip;
        }

        [Test]
        public void Thc_Vsync_IsLowOnLinesTwoToFive_At1152x900()
        {
            ManualClock clock = new ManualClock();
            SunCgSix chip = MakeTimed(clock);

            int lowLines = 0;
            long firstLow = -1;
            long lastLow = -1;
            for (long line = 0; line < LinesPerScreen; line++)
            {
                clock.ToMiddleOfLine(line);
                bool vsyncHigh = (Read32(chip, THC_HCMISC) & 0x100u) != 0;
                if (!vsyncHigh)
                {
                    lowLines++;
                    if (firstLow < 0) firstLow = line;
                    lastLow = line;
                }
            }

            // Table 7-1: sync width 4 lines; Table 7-2: VSS 1, VSE 5, so lines 2..5.
            Assert.That(lowLines, Is.EqualTo(4));
            Assert.That(firstLow, Is.EqualTo(2));
            Assert.That(lastLow, Is.EqualTo(5));
        }

        [Test]
        public void Thc_Cvline_CountsLinesAndWrapsAfter937()
        {
            ManualClock clock = new ManualClock();
            SunCgSix chip = MakeTimed(clock);

            clock.ToMiddleOfLine(500);
            Assert.That(Read32(chip, THC_HCHSDVS) & 0x7FFu, Is.EqualTo(500u));

            clock.ToMiddleOfLine(936);
            Assert.That(Read32(chip, THC_HCHSDVS) & 0x7FFu, Is.EqualTo(936u));

            // Line 937 from the start is line 0 of the second screen, 2 + 937 is line 2.
            clock.ToMiddleOfLine(937);
            Assert.That(Read32(chip, THC_HCHSDVS) & 0x7FFu, Is.EqualTo(0u));
            clock.ToMiddleOfLine(939);
            Assert.That(Read32(chip, THC_HCHSDVS) & 0x7FFu, Is.EqualTo(2u));
            Assert.That(Read32(chip, THC_HCMISC) & 0x100u, Is.EqualTo(0u), "second screen's vertical sync");
        }

        [Test]
        public void Thc_Reset_HoldsTheCountersAtZero()
        {
            ManualClock clock = new ManualClock();
            SunCgSix chip = MakeTimed(clock);
            Write32(chip, THC_HCMISC, 0x00001000);

            clock.ToMiddleOfLine(500);
            Assert.That(Read32(chip, THC_HCHSDVS) & 0x7FFu, Is.EqualTo(0u));

            // Released at line 500 of wall time, the counter starts from zero there.
            Write32(chip, THC_HCMISC, 0x0000008F);
            clock.ToMiddleOfLine(503);
            Assert.That(Read32(chip, THC_HCHSDVS) & 0x7FFu, Is.EqualTo(3u));
        }

        [Test]
        public void Thc_WithoutTimeSource_VsyncReadsAsStored()
        {
            SunCgSix chip = Make();
            Assert.That(Read32(chip, THC_HCMISC) & 0x100u, Is.EqualTo(0u));
        }

        // ── Bt458 RAMDAC palette load + readback ─────────────────────

        [Test]
        public void Bt458_Palette_WriteRead_CyclesRgb()
        {
            SunCgSix chip = Make();
            // RAMDAC is at the start of the register window (offset 0).
            chip.WriteByte(REG_BASE + 0x00, 0x00);
            chip.WriteByte(REG_BASE + 0x04, 0x10);
            chip.WriteByte(REG_BASE + 0x04, 0x20);
            chip.WriteByte(REG_BASE + 0x04, 0x30);
            // Verify via the public accessor
            var entry = chip.GetColormapEntry(0);
            Assert.That(entry.R, Is.EqualTo((byte)0x10));
            Assert.That(entry.G, Is.EqualTo((byte)0x20));
            Assert.That(entry.B, Is.EqualTo((byte)0x30));
        }

        [Test]
        public void Bt458_AddressPointer_RoundTrip()
        {
            SunCgSix chip = Make();
            chip.WriteByte(REG_BASE + 0x00, 0x42);
            Assert.That(chip.ReadByte(REG_BASE + 0x00), Is.EqualTo((byte)0x42));
        }

        [Test]
        public void Bt458_OverlayMap_RoundTrip()
        {
            SunCgSix chip = Make();
            chip.WriteByte(REG_BASE + 0x00, 0x00); // address = 0
            chip.WriteByte(REG_BASE + 0x0C, 0x55);
            chip.WriteByte(REG_BASE + 0x0C, 0x66);
            chip.WriteByte(REG_BASE + 0x0C, 0x77);
            var entry = chip.GetOverlayEntry(0);
            Assert.That(entry.R, Is.EqualTo((byte)0x55));
            Assert.That(entry.G, Is.EqualTo((byte)0x66));
            Assert.That(entry.B, Is.EqualTo((byte)0x77));
        }

        // ── DHC: the Bt458 registers are also reached here (ASSUMPTION) ─────

        // The LX PROM writes its whole palette at +0x240000 and nothing at +0x200000. That the
        // hardware decodes the Bt458 at both offsets is not confirmed by a document.
        [Test]
        public void Dhc_Region_ReachesTheBt458Palette()
        {
            SunCgSix chip = Make();
            // OFF_DHC = 0x240000 → window offset = 0x40000; address register at +0, colour map at +4.
            chip.WriteByte(REG_BASE + 0x40000, 0x07);
            chip.WriteByte(REG_BASE + 0x40004, 0x11);
            chip.WriteByte(REG_BASE + 0x40004, 0x22);
            chip.WriteByte(REG_BASE + 0x40004, 0x33);
            var entry = chip.GetColormapEntry(7);
            Assert.That(entry.R, Is.EqualTo((byte)0x11));
            Assert.That(entry.G, Is.EqualTo((byte)0x22));
            Assert.That(entry.B, Is.EqualTo((byte)0x33));
        }

        [Test]
        public void Dhc_Region_AddressRegisterReadsBack()
        {
            SunCgSix chip = Make();
            chip.WriteByte(REG_BASE + 0x40000, 0x42);
            Assert.That(chip.ReadByte(REG_BASE + 0x40000), Is.EqualTo((byte)0x42));
        }

        // ── ALT write-sink returns 0 ─────────────────────────────────

        [Test]
        public void Alt_Region_IsWriteSinkReadingZero()
        {
            SunCgSix chip = Make();
            // OFF_ALT = 0x280000 → window offset = 0x80000
            chip.WriteByte(REG_BASE + 0x80000, 0xAA);
            Assert.That(chip.ReadByte(REG_BASE + 0x80000), Is.EqualTo((byte)0x00));
        }

        // ── FBC: Sun FBC Reference Manual v3.0 ───────────────────────

        private const uint FBC_MISC = FBC_BASE + 0x004;
        private const uint FBC_STATUS = FBC_BASE + 0x010;
        private const uint FBC_DRAWSTATUS = FBC_BASE + 0x014;
        private const uint FBC_BLITSTATUS = FBC_BASE + 0x018;
        private const uint FBC_FONT = FBC_BASE + 0x01C;
        private const uint FBC_X0 = FBC_BASE + 0x080;
        private const uint FBC_Y0 = FBC_BASE + 0x084;
        private const uint FBC_X1 = FBC_BASE + 0x090;
        private const uint FBC_AUTOINCX = FBC_BASE + 0x0D0;
        private const uint FBC_AUTOINCY = FBC_BASE + 0x0D4;
        private const uint FBC_CLIPMINX = FBC_BASE + 0x0E0;
        private const uint FBC_CLIPMINY = FBC_BASE + 0x0E4;
        private const uint FBC_CLIPMAXX = FBC_BASE + 0x0F0;
        private const uint FBC_CLIPMAXY = FBC_BASE + 0x0F4;
        private const uint FBC_FCOLOR = FBC_BASE + 0x100;
        private const uint FBC_BCOLOR = FBC_BASE + 0x104;
        private const uint FBC_RASTEROP = FBC_BASE + 0x108;
        private const uint FBC_PLANEMASK = FBC_BASE + 0x10C;
        private const uint FBC_PIXELMASK = FBC_BASE + 0x110;
        private const uint FBC_IRECTABSX = FBC_BASE + 0x900;
        private const uint FBC_IRECTABSY = FBC_BASE + 0x904;
        private const uint FBC_IQUADABSX = FBC_BASE + 0x8C0;
        private const uint FBC_IQUADABSY = FBC_BASE + 0x8C4;

        // RASTEROP the PROM loads: plane mask, pixel mask and pattern all "use ones",
        // overlapping polygons, attributes supported, and d = s when FCOLOR[p]=1, BCOLOR[p]=0.
        private const uint PromRasterOp = 0xA9806C60;

        /// <summary>
        /// A CG6 whose FBC holds the set-up the Sun-3 v3.0.1 PROM writes before it draws.
        /// </summary>
        private static SunCgSix MakeFbc()
        {
            SunCgSix chip = Make();
            Write32(chip, FBC_MISC, 0x0014AAC0);     // COLOR1, RENDER, buffer 0 written, INDEX 0
            Write32(chip, FBC_RASTEROP, PromRasterOp);
            Write32(chip, FBC_FCOLOR, 0xFF);
            Write32(chip, FBC_BCOLOR, 0x00);
            Write32(chip, FBC_PLANEMASK, 0xFF);
            Write32(chip, FBC_PIXELMASK, 0xFFFFFFFF);
            Write32(chip, FBC_CLIPMINX, 0);
            Write32(chip, FBC_CLIPMINY, 0);
            Write32(chip, FBC_CLIPMAXX, 0x47F);
            Write32(chip, FBC_CLIPMAXY, 0x383);
            Write32(chip, FBC_AUTOINCX, 0);
            Write32(chip, FBC_AUTOINCY, 1);
            return chip;
        }

        private static byte Pixel(SunCgSix chip, int x, int y)
        {
            return chip.Vram.ReadByte(VRAM_BASE + (uint)(y * 1152 + x));
        }

        /// <summary>
        /// Load an aligned rectangle the way the PROM does: Y, X, Y, X through IRECTABS
        /// (Table 3-1), then read DRAWSTATUS.
        /// </summary>
        private static uint DrawRect(SunCgSix chip, int left, int top, int right, int bottom)
        {
            Write32(chip, FBC_IRECTABSY, (uint)top);
            Write32(chip, FBC_IRECTABSX, (uint)left);
            Write32(chip, FBC_IRECTABSY, (uint)bottom);
            Write32(chip, FBC_IRECTABSX, (uint)right);
            return Read32(chip, FBC_DRAWSTATUS);
        }

        [Test]
        public void Fbc_Status_IsNotBusy()
        {
            SunCgSix chip = MakeFbc();
            // STATUS bit 28 BUSY, bit 29 FULL (Figure 8-1): drawing ends inside the read.
            Assert.That(Read32(chip, FBC_STATUS) & 0x30000000u, Is.EqualTo(0u));
        }

        [Test]
        public void Fbc_Attributes_ReadBack()
        {
            SunCgSix chip = MakeFbc();
            Assert.That(Read32(chip, FBC_FCOLOR), Is.EqualTo(0xFFu));
            Assert.That(Read32(chip, FBC_RASTEROP), Is.EqualTo(PromRasterOp));
            Assert.That(Read32(chip, FBC_MISC), Is.EqualTo(0x0014AA80u), "MISC reads its fields; bit 6 only acts on a write");
        }

        [Test]
        public void Fbc_RasterOp_ZeroSelectFieldsKeepTheirValue()
        {
            SunCgSix chip = MakeFbc();
            // Figure 9-4: a select field written as 00 is "Ignore"; bits 17-0 always load.
            Write32(chip, FBC_RASTEROP, 0x00000C0C);
            Assert.That(Read32(chip, FBC_RASTEROP), Is.EqualTo(0xA9800C0Cu));
        }

        [Test]
        public void Fbc_Rectangle_FillsCornersInclusive_WithOverlappingPolygons()
        {
            SunCgSix chip = MakeFbc();
            // The PROM's character cell: x 0x40..0x4B, y 0x38..0x4D.
            uint status = DrawRect(chip, 0x40, 0x38, 0x4B, 0x4D);

            // Figure 5-1: DRAW_HARDWARE (bit 4) and DRAW_VISIBLE (bit 0), no exception.
            Assert.That(status, Is.EqualTo(0x11u));
            Assert.That(Pixel(chip, 0x40, 0x38), Is.EqualTo((byte)0xFF));
            Assert.That(Pixel(chip, 0x4B, 0x4D), Is.EqualTo((byte)0xFF));
            Assert.That(Pixel(chip, 0x3F, 0x38), Is.EqualTo((byte)0x00));
            Assert.That(Pixel(chip, 0x4C, 0x38), Is.EqualTo((byte)0x00));
            Assert.That(Pixel(chip, 0x40, 0x4E), Is.EqualTo((byte)0x00));

            int lit = 0;
            for (int y = 0x30; y < 0x58; y++)
            {
                for (int x = 0x38; x < 0x58; x++)
                {
                    if (Pixel(chip, x, y) != 0) lit++;
                }
            }
            Assert.That(lit, Is.EqualTo(12 * 22));
        }

        [Test]
        public void Fbc_Rectangle_NonoverlappingLeavesOutRightColumnAndBottomLine()
        {
            SunCgSix chip = MakeFbc();
            Write32(chip, FBC_RASTEROP, (PromRasterOp & ~0x03000000u) | 0x02000000u);
            DrawRect(chip, 10, 10, 13, 12);

            Assert.That(Pixel(chip, 12, 11), Is.EqualTo((byte)0xFF));
            Assert.That(Pixel(chip, 13, 11), Is.EqualTo((byte)0x00), "right-most column");
            Assert.That(Pixel(chip, 12, 12), Is.EqualTo((byte)0x00), "bottom line");
        }

        [Test]
        public void Fbc_Rectangle_IsClippedAndReportsIntersect()
        {
            SunCgSix chip = MakeFbc();
            Write32(chip, FBC_CLIPMAXX, 20);
            uint status = DrawRect(chip, 15, 0, 25, 0);

            Assert.That(status, Is.EqualTo(0x12u), "DRAW_HARDWARE and DRAW_INTERSECT");
            Assert.That(Pixel(chip, 20, 0), Is.EqualTo((byte)0xFF));
            Assert.That(Pixel(chip, 21, 0), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void Fbc_Rectangle_ColourComesFromFcolorThroughTheRasterop()
        {
            SunCgSix chip = MakeFbc();
            // FCOLOR 0x5A: planes with a 1 take ROp10 = SOURCE (1100), planes with a 0 take
            // ROp00 = 0000 (clear), so the pixel becomes 0x5A.
            Write32(chip, FBC_FCOLOR, 0x5A);
            DrawRect(chip, 1, 1, 1, 1);
            Assert.That(Pixel(chip, 1, 1), Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void Fbc_PlaneMask_ProtectsPlanes()
        {
            SunCgSix chip = MakeFbc();
            // Plane mask select 11 = use PLANEMASK (Figure 9-4).
            Write32(chip, FBC_RASTEROP, PromRasterOp | 0xC0000000u);
            Write32(chip, FBC_PLANEMASK, 0x0F);
            DrawRect(chip, 2, 2, 2, 2);
            Assert.That(Pixel(chip, 2, 2), Is.EqualTo((byte)0x0F));
        }

        [Test]
        public void Fbc_Font_Color1_WritesX0ToX1AndStepsY0()
        {
            SunCgSix chip = MakeFbc();
            // A 12-pixel line at (0x60, 0x4C), as the PROM loads one.
            Write32(chip, FBC_X0, 0x60);
            Write32(chip, FBC_Y0, 0x4C);
            Write32(chip, FBC_X1, 0x6B);
            // Figure 7-3: bit 31 is X0. Bits 31 and 20 are X0 and X0+11; bit 19 (X0+12) is
            // past X1 and must not be written.
            Write32(chip, FBC_FONT, 0x80180000);

            Assert.That(Pixel(chip, 0x60, 0x4C), Is.EqualTo((byte)0xFF));
            Assert.That(Pixel(chip, 0x61, 0x4C), Is.EqualTo((byte)0x00));
            Assert.That(Pixel(chip, 0x6B, 0x4C), Is.EqualTo((byte)0xFF));
            Assert.That(Pixel(chip, 0x6C, 0x4C), Is.EqualTo((byte)0x00));
            Assert.That(Read32(chip, FBC_Y0), Is.EqualTo(0x4Du), "AUTOINCY = 1");
            Assert.That(Read32(chip, FBC_X0), Is.EqualTo(0x60u), "AUTOINCX = 0");
        }

        [Test]
        public void Fbc_Font_PixelMaskSkipsPixels()
        {
            SunCgSix chip = MakeFbc();
            Write32(chip, FBC_RASTEROP, PromRasterOp | 0x30000000u);   // pixel mask select 11
            Write32(chip, FBC_PIXELMASK, 0x7FFFFFFF);                  // x%32 == 0 masked
            Write32(chip, FBC_X0, 0x40);
            Write32(chip, FBC_Y0, 0);
            Write32(chip, FBC_X1, 0x41);
            Write32(chip, FBC_FONT, 0xC0000000);
            Assert.That(Pixel(chip, 0x40, 0), Is.EqualTo((byte)0x00));
            Assert.That(Pixel(chip, 0x41, 0), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Fbc_Blit_IsNotModelled_AndSaysSo()
        {
            SunCgSix chip = MakeFbc();
            Assert.Throws<System.NotSupportedException>(() => Read32(chip, FBC_BLITSTATUS));
        }

        [Test]
        public void Fbc_NonRectangleDraw_IsNotModelled_AndSaysSo()
        {
            SunCgSix chip = MakeFbc();
            // Four IQUADABS vertices that do not form an aligned rectangle.
            Write32(chip, FBC_IQUADABSY, 0);
            Write32(chip, FBC_IQUADABSX, 0);
            Write32(chip, FBC_IQUADABSY, 0);
            Write32(chip, FBC_IQUADABSX, 10);
            Write32(chip, FBC_IQUADABSY, 10);
            Write32(chip, FBC_IQUADABSX, 5);
            Write32(chip, FBC_IQUADABSY, 10);
            Write32(chip, FBC_IQUADABSX, 0);
            Assert.Throws<System.NotSupportedException>(() => Read32(chip, FBC_DRAWSTATUS));
        }

        // ── TEC stub ─────────────────────────────────────────────────

        [Test]
        public void Tec_MvClipVdc_RoundTrip()
        {
            SunCgSix chip = Make();
            chip.WriteByte(REG_BASE + TEC_BASE + 0, 0x11);
            chip.WriteByte(REG_BASE + TEC_BASE + 4, 0x22);
            chip.WriteByte(REG_BASE + TEC_BASE + 8, 0x33);
            Assert.That(chip.ReadByte(REG_BASE + TEC_BASE + 0), Is.EqualTo((byte)0x11));
            Assert.That(chip.ReadByte(REG_BASE + TEC_BASE + 4), Is.EqualTo((byte)0x22));
            Assert.That(chip.ReadByte(REG_BASE + TEC_BASE + 8), Is.EqualTo((byte)0x33));
        }

        // ── VRAM round-trip ──────────────────────────────────────────

        [Test]
        public void Vram_WriteRead_RoundTrip()
        {
            SunCgSix chip = Make();
            chip.Vram.WriteByte(VRAM_BASE + 100, 0x77);
            chip.Vram.WriteByte(VRAM_BASE + 0x100000 - 1, 0x88);
            Assert.That(chip.Vram.ReadByte(VRAM_BASE + 100), Is.EqualTo((byte)0x77));
            Assert.That(chip.Vram.ReadByte(VRAM_BASE + 0x100000 - 1), Is.EqualTo((byte)0x88));
        }

        // ── Tick / VSYNC ─────────────────────────────────────────────

        [Test]
        public void Tick_SetsHasNewFrameAndFiresVsync()
        {
            SunCgSix chip = Make();
            int vsync = 0;
            chip.OnVsync += _ => vsync++;
            chip.Tick();
            Assert.That(((IDisplayChip)chip).HasNewFrame, Is.True);
            Assert.That(vsync, Is.EqualTo(1));
        }

        [Test]
        public void Tick_RaisesIrq_WhenThcInteEnabled()
        {
            SunCgSix chip = Make();
            int irq = 0;
            chip.OnIRQ += s => { if (s) irq++; };
            // INTEN = 0x20 = byte 3 bit 5 of HCMISC.
            // HCMISC byte 3 (LSB) currently has VIDEO(0x04 of byte 2) and SYNCEN(0x80 of byte 3 = bit 7).
            // Set INTEN: read current low byte, OR with 0x20, write back.
            byte curByte3 = chip.ReadByte(REG_BASE + THC_HCMISC + 3);
            chip.WriteByte(REG_BASE + THC_HCMISC + 3, (byte)(curByte3 | 0x20));
            chip.Tick();
            Assert.That(irq, Is.GreaterThanOrEqualTo(1));
        }

        // ── Framebuffer pixel test ───────────────────────────────────

        [Test]
        public void GetDisplayBuffer_ColorPlane_RendersThroughColormap()
        {
            SunCgSix chip = Make();
            // Palette entry 0x33 = (R=0x12, G=0x34, B=0x56)
            chip.WriteByte(REG_BASE + 0x00, 0x33);
            chip.WriteByte(REG_BASE + 0x04, 0x12);
            chip.WriteByte(REG_BASE + 0x04, 0x34);
            chip.WriteByte(REG_BASE + 0x04, 0x56);
            chip.Vram.WriteByte(VRAM_BASE, 0x33);

            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            Assert.That(buf![0], Is.EqualTo(0xFF123456u));
        }

        [Test]
        public void GetDisplayBuffer_VideoDisabled_ReturnsBlack()
        {
            SunCgSix chip = Make();
            chip.WriteByte(REG_BASE + THC_HCMISC + 2, 0x00); // clear VIDEO bit
            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            Assert.That(buf![0], Is.EqualTo(0xFF000000u));
        }

        // ── Capabilities ─────────────────────────────────────────────

        [Test]
        public void Capabilities_ReportsCg6Identity()
        {
            SunCgSix chip = Make();
            DisplayCapabilities caps = ((IDisplayChip)chip).Capabilities;
            Assert.That(caps.Width, Is.EqualTo(1152));
            Assert.That(caps.Height, Is.EqualTo(900));
            Assert.That(caps.ColorDepth, Is.EqualTo(8));
            Assert.That(caps.RefreshRate, Is.EqualTo(66.0));
        }

        // ── Reset ────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsVram_RestoresVideoEnable_HomesCursor()
        {
            SunCgSix chip = Make();
            chip.Vram.WriteByte(VRAM_BASE, 0xDE);
            chip.WriteByte(REG_BASE + THC_HCMISC + 2, 0x00); // clear VIDEO
            chip.Reset();
            Assert.That(chip.Vram.ReadByte(VRAM_BASE), Is.EqualTo((byte)0x00));
            Assert.That(chip.IsVideoEnabled, Is.True, "Reset restores THC VIDEO bit");
        }

        // ── MachineBuilder integration ───────────────────────────────

        [Test]
        public void MachineBuilder_Integration_RegisterAndVramAttachIndependently()
        {
            SunCgSix chip = Make();
            ISystemBus bus = new MachineBuilder()
                .Memory()
                    .Chip(chip, "CGSIX")
                .Build();
            bus.AttachMemoryDevice(chip.Vram);

            // FHC type byte via bus
            Assert.That(bus.ReadMemory(REG_BASE + FHC_REG), Is.EqualTo((byte)0x61));

            // Palette + pixel end-to-end
            bus.WriteMemory(REG_BASE + 0x00, 0x10);
            bus.WriteMemory(REG_BASE + 0x04, 0x80);
            bus.WriteMemory(REG_BASE + 0x04, 0x40);
            bus.WriteMemory(REG_BASE + 0x04, 0x20);
            bus.WriteMemory(VRAM_BASE, 0x10);

            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            Assert.That(buf![0], Is.EqualTo(0xFF804020u));
        }

        // ── The debugger's memory window ─────────────────────────────

        /// <summary>
        /// A look at the RAMDAC's palette port shows the next colour byte and does not step the
        /// address counter on.
        /// </summary>
        [Test]
        public void ALookAtThePalette_DoesNotStepIt()
        {
            SunCgSix chip = Make();
            chip.WriteByte(REG_BASE + 0, 5);
            chip.WriteByte(REG_BASE + 4, 0x11);
            chip.WriteByte(REG_BASE + 4, 0x22);
            chip.WriteByte(REG_BASE + 4, 0x33);
            chip.WriteByte(REG_BASE + 0, 5);
            RetroCore.Abstractions.Chips.IMemoryDevice window = chip;

            Assert.That(window.PeekByte(REG_BASE + 4), Is.EqualTo(0x11));
            Assert.That(window.PeekByte(REG_BASE + 4), Is.EqualTo(0x11));
            Assert.That(chip.ReadByte(REG_BASE + 4), Is.EqualTo(0x11));
            Assert.That(chip.ReadByte(REG_BASE + 4), Is.EqualTo(0x22));
        }

        /// <summary>
        /// A read of DRAWSTATUS draws (FBC manual 7.1). A look at the whole FBC page draws nothing,
        /// stops on no register that is not modelled, and leaves the rectangle for the program's read.
        /// </summary>
        [Test]
        public void ALookAtTheFbcPage_DrawsNothing()
        {
            SunCgSix chip = MakeFbc();
            Write32(chip, FBC_IRECTABSY, 10);
            Write32(chip, FBC_IRECTABSX, 20);
            Write32(chip, FBC_IRECTABSY, 11);
            Write32(chip, FBC_IRECTABSX, 21);
            RetroCore.Abstractions.Chips.IMemoryDevice window = chip;

            for (uint offset = 0; offset < 0x1000; offset++)
            {
                window.PeekByte(REG_BASE + FBC_BASE + offset);
            }

            Assert.That(Pixel(chip, 20, 10), Is.Zero, "a look draws nothing");
            Read32(chip, FBC_DRAWSTATUS);
            Assert.That(Pixel(chip, 20, 10), Is.EqualTo(0xFF), "the program's read draws the rectangle");
        }
    }
}
