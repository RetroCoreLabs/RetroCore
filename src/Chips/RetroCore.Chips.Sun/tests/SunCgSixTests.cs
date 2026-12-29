//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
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

        private static SunCgSix Make(int cpuType = 1, uint vramBytes = 0x100000)
        {
            SunCgSix chip = new SunCgSix(cpuType, vramBytes: vramBytes);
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

        /// <summary>
        /// Setting RESET puts the counters at zero, and they run on while the bit stays set.
        /// </summary>
        /// <remarks>
        /// TEC manual 7.2: "When the RESET bit is set all state machines except for the CPU interface
        /// are reset". That it acts when it is set, and does not hold the counters, follows from the
        /// SPARCstation LX: its ROM and SunOS 4.1.4 leave HCMISC at 0x00041584, with RESET, video and
        /// sync all set, and the screen shows a picture.
        /// </remarks>
        [Test]
        public void Thc_Reset_ZeroesTheCounters_AndTheyRunOn()
        {
            ManualClock clock = new ManualClock();
            SunCgSix chip = MakeTimed(clock);
            clock.ToMiddleOfLine(500);
            Write32(chip, THC_HCMISC, 0x0000108F);
            Assert.That(Read32(chip, THC_HCHSDVS) & 0x7FFu, Is.EqualTo(0u), "RESET was set at line 500");

            clock.ToMiddleOfLine(503);
            Assert.That(Read32(chip, THC_HCHSDVS) & 0x7FFu, Is.EqualTo(3u), "three lines later, with RESET still set");

            // Written again with the bit as it was: no second reset.
            Write32(chip, THC_HCMISC, 0x0000108F);
            Assert.That(Read32(chip, THC_HCHSDVS) & 0x7FFu, Is.EqualTo(3u));
        }

        /// <summary>
        /// Software that waits on the FBC's MISC register alone sees each vertical blanking.
        /// </summary>
        /// <remarks>
        /// FBC manual chapter 10: "VBLANK OCCURED bit is set every time the display reaches the
        /// vertical blanking. ... This bit is used when the user's software wants to wait (by spinning
        /// on a bit)". The server of OpenWindows does so before it loads colours, and never touches a
        /// THC register while it waits; it stood there for good.
        /// </remarks>
        [Test]
        public void Fbc_Misc_VblankOccured_ComesWithoutAnyThcAccess()
        {
            const uint VblankOccured = 0x0008_0000;
            ManualClock clock = new ManualClock();
            SunCgSix chip = MakeTimed(clock);

            clock.ToMiddleOfLine(900);
            Write32(chip, FBC_MISC, VblankOccured);
            Assert.That(Read32(chip, FBC_MISC) & VblankOccured, Is.EqualTo(0u), "cleared by writing a one");
            clock.ToMiddleOfLine(930);
            Assert.That(Read32(chip, FBC_MISC) & VblankOccured, Is.EqualTo(0u), "not yet");
            clock.ToMiddleOfLine(940);
            Assert.That(Read32(chip, FBC_MISC) & VblankOccured, Is.EqualTo(VblankOccured), "the display went into its blanking");

            // A blanking that came before the clearing write is gone with it.
            clock.ToMiddleOfLine(937 * 3 + 100);
            Write32(chip, FBC_MISC, VblankOccured);
            Assert.That(Read32(chip, FBC_MISC) & VblankOccured, Is.EqualTo(0u));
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
        private const uint FBC_Y1 = FBC_BASE + 0x094;
        private const uint FBC_X2 = FBC_BASE + 0x0A0;
        private const uint FBC_Y2 = FBC_BASE + 0x0A4;
        private const uint FBC_X3 = FBC_BASE + 0x0B0;
        private const uint FBC_Y3 = FBC_BASE + 0x0B4;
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

        // RASTEROP the PROM loads: plane mask, pixel mask and pattern all "use ones",
        // overlapping polygons, attributes supported, and d = s when FCOLOR[p]=1, BCOLOR[p]=0.
        private const uint PromRasterOp = 0xA9806C60;

        /// <summary>
        /// A CG6 whose FBC holds the set-up the Sun-3 v3.0.1 PROM writes before it draws.
        /// </summary>
        private static SunCgSix MakeFbc(uint vramBytes = 0x100000)
        {
            SunCgSix chip = Make(vramBytes: vramBytes);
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

        // Figure 10-2, bits 21-20: 01 leaves the source out of the window check, 10 takes it in.
        private const uint MiscSourceExcluded = 0x00100000;
        private const uint MiscSourceIncluded = 0x00200000;

        // d = s in every plane, whatever the colours: the four rasterops of Figure 9-4 are SOURCE.
        private const uint CopyRasterOp = 0xA980CCCC;

        /// <summary>
        /// Load the source and destination corners (Table 6-1) and read BLITSTATUS.
        /// </summary>
        private static uint Blit(SunCgSix chip, int fromX, int fromY, int toX, int toY, int width, int height)
        {
            Write32(chip, FBC_X0, (uint)fromX);
            Write32(chip, FBC_Y0, (uint)fromY);
            Write32(chip, FBC_X1, (uint)(fromX + width - 1));
            Write32(chip, FBC_Y1, (uint)(fromY + height - 1));
            Write32(chip, FBC_X2, (uint)toX);
            Write32(chip, FBC_Y2, (uint)toY);
            Write32(chip, FBC_X3, (uint)(toX + width - 1));
            Write32(chip, FBC_Y3, (uint)(toY + height - 1));
            return Read32(chip, FBC_BLITSTATUS);
        }

        // A CG6 ready to copy, with a different value in each pixel of a 40 x 40 square at (0, 0).
        private static SunCgSix MakeBlit(uint sourceCheck, uint vramBytes = 0x100000)
        {
            SunCgSix chip = MakeFbc(vramBytes);
            Write32(chip, FBC_MISC, sourceCheck);
            Write32(chip, FBC_RASTEROP, CopyRasterOp);
            for (int y = 0; y < 40; y++)
            {
                for (int x = 0; x < 40; x++)
                {
                    chip.Vram.WriteByte(VRAM_BASE + (uint)(y * 1152 + x), Mark(x, y));
                }
            }
            return chip;
        }

        private static byte Mark(int x, int y) => (byte)(1 + (x * 7 + y * 41) % 251);

        /// <summary>
        /// The memory below the visible 900 lines keeps a copy. The server of OpenWindows on the LX puts
        /// what lies under a menu at line 1024 and copies it back when the menu closes.
        /// </summary>
        [Test]
        public void Fbc_Blit_KeepsACopyBelowTheVisibleLines()
        {
            SunCgSix chip = MakeBlit(MiscSourceIncluded, 0x200000);
            Write32(chip, FBC_CLIPMAXY, 1819);
            Blit(chip, 5, 5, 0, 1024, 20, 20);
            for (int y = 5; y < 25; y++)
            {
                for (int x = 5; x < 25; x++)
                    chip.Vram.WriteByte(VRAM_BASE + (uint)(y * 1152 + x), 0);
            }
            Blit(chip, 0, 1024, 5, 5, 20, 20);
            for (int y = 5; y < 25; y++)
            {
                for (int x = 5; x < 25; x++)
                    Assert.That(Pixel(chip, x, y), Is.EqualTo(Mark(x, y)), "pixel " + x + "," + y);
            }

            // 2 MB hold 1820 whole lines; what lies beyond changes nothing and stops nothing.
            Write32(chip, FBC_CLIPMAXY, 4000);
            Blit(chip, 5, 5, 0, 1815, 20, 20);
            Assert.That(Pixel(chip, 0, 1819), Is.EqualTo(Mark(5, 9)));
        }

        /// <summary>
        /// "The source and destination can overlap in any direction" (FBC manual, chapter 6).
        /// </summary>
        [TestCase(20, 10)]
        [TestCase(0, 9)]
        [TestCase(10, 0)]
        [TestCase(9, 10)]
        [TestCase(11, 10)]
        [TestCase(9, 11)]
        [TestCase(12, 12)]
        public void Fbc_Blit_CopiesTheRectangle_InAnyDirection(int toX, int toY)
        {
            SunCgSix chip = MakeBlit(MiscSourceIncluded);
            uint status = Blit(chip, 10, 10, toX, toY, 15, 12);

            // Figure 6-1: BLIT_HARDWARE (15), BLIT_SRC_VIS (11), BLIT_DST_VIS (8), no exception.
            Assert.That(status, Is.EqualTo(0x00008900u));
            for (int y = 0; y < 40; y++)
            {
                for (int x = 0; x < 40; x++)
                {
                    bool written = x >= toX && x < toX + 15 && y >= toY && y < toY + 12;
                    byte expected = written ? Mark(x - toX + 10, y - toY + 10) : Mark(x, y);
                    Assert.That(Pixel(chip, x, y), Is.EqualTo(expected), $"pixel {x},{y}");
                }
            }
        }

        /// <summary>
        /// The rules of 6.1 for who copies, and the clipping of the destination. The clip window
        /// is 5 to 30 in both directions.
        /// </summary>
        [TestCase(MiscSourceIncluded, 0, 10, 20, 10, 0x80005100u, 0, TestName = "source partly outside, included: left to the software")]
        [TestCase(MiscSourceExcluded, 0, 10, 20, 10, 0x00009100u, 100, TestName = "source partly outside, excluded")]
        [TestCase(MiscSourceIncluded, 10, 10, 25, 10, 0x00008A00u, 60, TestName = "destination partly outside: clipped")]
        [TestCase(MiscSourceIncluded, 5, 5, 21, 21, 0x00008900u, 100, TestName = "both at the edges of the window")]
        [TestCase(MiscSourceIncluded, 10, 10, 31, 10, 0x00008C00u, 0, TestName = "destination hidden")]
        [TestCase(MiscSourceIncluded, 31, 10, 10, 10, 0x0000A100u, 0, TestName = "source hidden, included")]
        [TestCase(MiscSourceExcluded, 31, 10, 10, 10, 0x0000A100u, 100, TestName = "source hidden, excluded")]
        public void Fbc_Blit_FollowsTheClipWindow(uint sourceCheck, int fromX, int fromY, int toX, int toY, uint status, int changed)
        {
            SunCgSix chip = MakeBlit(sourceCheck);
            Write32(chip, FBC_CLIPMINX, 5);
            Write32(chip, FBC_CLIPMINY, 5);
            Write32(chip, FBC_CLIPMAXX, 30);
            Write32(chip, FBC_CLIPMAXY, 30);

            Assert.That(Blit(chip, fromX, fromY, toX, toY, 10, 10), Is.EqualTo(status));
            int count = 0;
            for (int y = 0; y < 40; y++)
            {
                for (int x = 0; x < 45; x++)
                {
                    if (Pixel(chip, x, y) != (x < 40 ? Mark(x, y) : 0)) count++;
                }
            }
            Assert.That(count, Is.EqualTo(changed), "pixels changed");
        }

        [Test]
        public void Fbc_Blit_GoesThroughTheRasteropAndThePlaneMask()
        {
            SunCgSix chip = MakeBlit(MiscSourceIncluded);
            // d = s XOR d (0110) in every plane, and only planes 0 to 3 written.
            Write32(chip, FBC_RASTEROP, 0xE9806666);
            Write32(chip, FBC_PLANEMASK, 0x0F);
            Blit(chip, 1, 1, 20, 3, 1, 1);
            byte s = Mark(1, 1);
            byte d = Mark(20, 3);
            Assert.That(Pixel(chip, 20, 3), Is.EqualTo((byte)((d & 0xF0) | ((s ^ d) & 0x0F))));
        }

        // Loads four vertices as x,y pairs through X0,Y0 .. X3,Y3 and draws them.
        private static uint DrawVertices(SunCgSix chip, int[] xy)
        {
            for (int i = 0; i < 4; i++)
            {
                Write32(chip, FBC_X0 + (uint)(i * 0x10), (uint)xy[i * 2]);
                Write32(chip, FBC_Y0 + (uint)(i * 0x10), (uint)xy[(i * 2) + 1]);
            }
            return Read32(chip, FBC_DRAWSTATUS);
        }

        // The lit pixels of lines 0 to 24, columns 0 to 79, as "line:first-last" for each run.
        private static string Runs(SunCgSix chip)
        {
            System.Text.StringBuilder runs = new System.Text.StringBuilder();
            for (int y = 0; y < 25; y++)
            {
                int start = -1;
                for (int x = 0; x <= 80; x++)
                {
                    bool lit = x < 80 && Pixel(chip, x, y) != 0;
                    if (lit && start < 0) start = x;
                    if (!lit && start >= 0)
                    {
                        runs.Append(y).Append(':').Append(start).Append('-').Append(x - 1).Append(' ');
                        start = -1;
                    }
                }
            }
            return runs.ToString().TrimEnd();
        }

        // The figures 5-2 to 5-5 of the FBC manual, measured star by star on the scan (pages 12 and
        // 13): column 0 is the left border of the figure, line 0 the line of the top vertex.
        [TestCase(true, new[] { 49, 0, 16, 11, 22, 17, 55, 6 },
            "0:48-49 1:45-50 2:42-51 3:39-52 4:36-53 5:33-54 6:30-55 7:27-53 8:24-50 9:21-47 10:18-44 11:16-41 12:17-38 13:18-35 14:19-32 15:20-29 16:21-26 17:22-23",
            TestName = "Figure 5-2, overlapping quadrilateral")]
        [TestCase(false, new[] { 49, 0, 16, 11, 22, 17, 55, 6 },
            "1:46-49 2:43-50 3:40-51 4:37-52 5:34-53 6:31-54 7:28-51 8:25-48 9:22-45 10:19-42 11:16-39 12:17-36 13:18-33 14:19-30 15:20-27 16:21-24",
            TestName = "Figure 5-3, nonoverlapping quadrilateral")]
        [TestCase(true, new[] { 62, 8, 60, 6, 6, 0, 62, 8 },
            "0:6-10 1:10-19 2:17-28 3:24-37 4:31-46 5:38-55 6:45-60 7:52-61 8:59-62",
            TestName = "Figure 5-4, overlapping triangle")]
        [TestCase(false, new[] { 62, 8, 60, 6, 6, 0, 62, 8 },
            "1:13-14 2:20-23 3:27-32 4:34-41 5:41-50 6:48-59 7:55-60",
            TestName = "Figure 5-5, nonoverlapping triangle")]
        // By the rules of 5.2: half way goes right and down, and a line has no thickness.
        [TestCase(true, new[] { 10, 5, 20, 5, 20, 5, 20, 5 }, "5:10-20", TestName = "horizontal line")]
        [TestCase(true, new[] { 20, 5, 10, 5, 10, 5, 10, 5 }, "5:10-20", TestName = "horizontal line, from the right")]
        [TestCase(true, new[] { 7, 3, 7, 6, 7, 6, 7, 6 }, "3:7-7 4:7-7 5:7-7 6:7-7", TestName = "vertical line")]
        [TestCase(true, new[] { 10, 10, 14, 11, 14, 11, 14, 11 }, "10:10-11 11:12-14", TestName = "half way goes down")]
        [TestCase(true, new[] { 14, 11, 10, 10, 10, 10, 10, 10 }, "10:10-11 11:12-14", TestName = "half way goes down, other end first")]
        [TestCase(true, new[] { 10, 11, 14, 10, 14, 10, 14, 10 }, "10:13-14 11:10-12", TestName = "half way goes down, rising line")]
        [TestCase(true, new[] { 10, 10, 11, 14, 11, 14, 11, 14 }, "10:10-10 11:10-10 12:11-11 13:11-11 14:11-11", TestName = "half way goes right")]
        [TestCase(true, new[] { 11, 10, 10, 14, 10, 14, 10, 14 }, "10:11-11 11:11-11 12:11-11 13:10-10 14:10-10", TestName = "half way goes right, falling left")]
        [TestCase(false, new[] { 10, 10, 14, 13, 14, 13, 14, 13 }, "", TestName = "nonoverlapping line")]
        public void Fbc_Draw_FollowsTheManual(bool overlapping, int[] vertices, string runs)
        {
            SunCgSix chip = MakeFbc();
            Write32(chip, FBC_RASTEROP, (PromRasterOp & ~0x03000000u) | (overlapping ? 0x01000000u : 0x02000000u));

            Assert.That(DrawVertices(chip, vertices), Is.EqualTo(0x11u), "DRAW_HARDWARE and DRAW_VISIBLE");
            Assert.That(Runs(chip), Is.EqualTo(runs));
        }

        [Test]
        public void Fbc_Draw_IsClipped()
        {
            SunCgSix chip = MakeFbc();
            Write32(chip, FBC_CLIPMINX, 40);
            Write32(chip, FBC_CLIPMAXX, 45);
            Write32(chip, FBC_CLIPMINY, 3);
            Write32(chip, FBC_CLIPMAXY, 5);
            Assert.That(DrawVertices(chip, new[] { 49, 0, 16, 11, 22, 17, 55, 6 }), Is.EqualTo(0x12u), "DRAW_HARDWARE and DRAW_INTERSECT");
            Assert.That(Runs(chip), Is.EqualTo("3:40-45 4:40-45 5:40-45"));
        }

        [TestCase(new[] { 0, 0, 20, 10, 20, 0, 0, 10 }, TestName = "crossing itself: four active edges")]
        [TestCase(new[] { 0, 0, 20000, 10, 20, 20, 0, 10 }, TestName = "a vertex above 2**14-1")]
        public void Fbc_Draw_IsLeftToTheSoftware(int[] vertices)
        {
            SunCgSix chip = MakeFbc();
            uint status = DrawVertices(chip, vertices);
            // 5.1: DRAW_SOFTWARE (bit 3) sets DRAW_EXCEPTION (bit 31), and nothing is drawn.
            Assert.That(status & 0x80000018u, Is.EqualTo(0x80000008u));
            Assert.That(Runs(chip), Is.Empty);
        }

        // ── TEC transformation: Sun TEC manual v3.0, chapters 3 to 5 ──

        private const uint TEC_MV = TEC_BASE + 0x000;
        private const uint TEC_CLIPCHECK = TEC_BASE + 0x004;
        private const uint TEC_VDC = TEC_BASE + 0x008;
        private const uint TEC_COMMAND1 = TEC_BASE + 0x010;
        private const uint TEC_DATA = TEC_BASE + 0x100;
        private const uint TEC_BLINE = TEC_BASE + 0xA40;
        private const uint TEC_BPOINT = TEC_BASE + 0xA00;
        private const uint TEC_FQUAD = TEC_BASE + 0xCC0;
        private const uint TEC_FRECT = TEC_BASE + 0xD00;
        private const uint TYPE_FIXED = 0x2000;
        private const uint TYPE_FLOAT = 0x4000;
        // The matrix registers as the server of OpenWindows sets them: a 3x2 matrix at DATA34.
        private const uint MV_AT_34 = 0x0122;
        private const uint MV_AUTOLOAD = 0x4000;

        // Writes the 3x2 matrix at DATA34: x' = a x + b y + c, y' = d x + e y + f.
        private static void LoadMatrix(SunCgSix chip, float a, float b, float c, float d, float e, float f)
        {
            float[] elements = { a, b, c, d, e, f };
            Write32(chip, TEC_VDC, TYPE_FLOAT);
            for (int i = 0; i < elements.Length; i++)
                WriteFloat(chip, TEC_DATA + (uint)(34 + i) * 4, elements[i]);
        }

        private static void WriteFloat(SunCgSix chip, uint register, float value)
        {
            Write32(chip, register, BitConverter.SingleToUInt32Bits(value));
        }

        // Y first: writing X starts the transformation.
        private static void WritePoint(SunCgSix chip, uint group, float x, float y)
        {
            WriteFloat(chip, group + 4, y);
            WriteFloat(chip, group, x);
        }

        private static int[] Corners(SunCgSix chip)
        {
            int[] corners = new int[8];
            for (int i = 0; i < corners.Length; i++)
                corners[i] = (int)Read32(chip, FBC_BASE + 0x080 + (uint)(i / 2) * 0x10 + (uint)(i & 1) * 4);
            return corners;
        }

        /// <summary>
        /// The matrix registers read back as written, without the bits the figures give as 0.
        /// </summary>
        [Test]
        public void Tec_MatrixRegisters_ReadBackTheirBits()
        {
            SunCgSix chip = Make();
            Write32(chip, TEC_MV, 0xFFFFFFFF);
            Write32(chip, TEC_VDC, 0xFFFFFFFF);
            Write32(chip, TEC_CLIPCHECK, 0xFEFFFFFF);
            Assert.That(Read32(chip, TEC_MV), Is.EqualTo(0x0000F73Fu));
            Assert.That(Read32(chip, TEC_VDC), Is.EqualTo(0x0000F13Fu));
            Assert.That(Read32(chip, TEC_CLIPCHECK), Is.EqualTo(0x80FFFFFFu));
        }

        /// <summary>
        /// A data register takes and gives the three formats of 3.1.
        /// </summary>
        [Test]
        public void Tec_DataRegister_ConvertsBetweenTheFormats()
        {
            SunCgSix chip = Make();
            Write32(chip, TEC_VDC, TYPE_FIXED);
            Write32(chip, TEC_DATA + 0xFC, 0xFFFE8000);
            Assert.That(Read32(chip, TEC_DATA + 0xFC), Is.EqualTo(0xFFFE8000u), "-1.5 in 16.16");
            Write32(chip, TEC_VDC, TYPE_FLOAT);
            Assert.That(Read32(chip, TEC_DATA + 0xFC), Is.EqualTo(0xBFC00000u), "-1.5 as a float");
            WriteFloat(chip, TEC_DATA + 0xFC, 96f);
            Write32(chip, TEC_VDC, 0);
            Assert.That(Read32(chip, TEC_DATA + 0xFC), Is.EqualTo(96u), "a whole number");
        }

        /// <summary>
        /// Saving every register with INTERNAL0 and INTERNAL1 and putting it back loses nothing (3.1).
        /// </summary>
        [Test]
        public void Tec_InternalFormats_SaveAndRestoreARegister()
        {
            SunCgSix chip = Make();
            Write32(chip, TEC_VDC, TYPE_FLOAT);
            WriteFloat(chip, TEC_DATA + 8, 0.7999f);
            Write32(chip, TEC_VDC, 0x8000);
            uint part0 = Read32(chip, TEC_DATA + 8);
            Write32(chip, TEC_VDC, 0xA000);
            uint part1 = Read32(chip, TEC_DATA + 8);

            chip.Reset();
            Write32(chip, TEC_VDC, 0x8000);
            Write32(chip, TEC_DATA + 8, part0);
            Write32(chip, TEC_VDC, 0xA000);
            Write32(chip, TEC_DATA + 8, part1);
            Write32(chip, TEC_VDC, TYPE_FLOAT);
            Assert.That(Read32(chip, TEC_DATA + 8), Is.EqualTo(BitConverter.SingleToUInt32Bits(0.7999f)));
        }

        /// <summary>
        /// The command the server of OpenWindows gives: a 1x3 matrix at DATA50 times a 3x2 one at
        /// DATA18, to DATA54 (chapter 5).
        /// </summary>
        [Test]
        public void Tec_Command_MultipliesTheMatrices()
        {
            SunCgSix chip = Make();
            Write32(chip, TEC_VDC, TYPE_FLOAT);
            float[] matrix = { 2f, 3f, 100f, -4f, 5f, 200f };
            for (int i = 0; i < matrix.Length; i++)
                WriteFloat(chip, TEC_DATA + 0x48 + (uint)i * 4, matrix[i]);
            WriteFloat(chip, TEC_DATA + 0xC8, 10f);
            WriteFloat(chip, TEC_DATA + 0xCC, 20f);
            WriteFloat(chip, TEC_DATA + 0xD0, 1f);

            Write32(chip, TEC_COMMAND1, 0x90321236);
            Assert.That(BitConverter.UInt32BitsToSingle(Read32(chip, TEC_DATA + 0xD8)), Is.EqualTo(180f));
            Assert.That(BitConverter.UInt32BitsToSingle(Read32(chip, TEC_DATA + 0xDC)), Is.EqualTo(260f));

            // Element I22 = -1 turns the sign of the second product.
            Write32(chip, TEC_COMMAND1, 0x94321236);
            Assert.That(BitConverter.UInt32BitsToSingle(Read32(chip, TEC_DATA + 0xD8)), Is.EqualTo(60f));
            Assert.That(Read32(chip, TEC_COMMAND1), Is.EqualTo(0x94321236u), "the last command written");
        }

        /// <summary>
        /// Four points through the matrix come into the FBC as the corners of one object, with the
        /// raster offset, and DRAW fills it.
        /// </summary>
        [Test]
        public void Tec_Autoload_GivesTheFbcTheTransformedCorners()
        {
            SunCgSix chip = MakeFbc();
            Write32(chip, FBC_BASE + 0x0C0, 1000);
            LoadMatrix(chip, 2f, 0f, 10f, 0f, -1f, 500f);
            Write32(chip, TEC_MV, MV_AT_34 | MV_AUTOLOAD);
            WritePoint(chip, TEC_FQUAD, 0f, 0f);
            WritePoint(chip, TEC_FQUAD, 20f, 0f);
            WritePoint(chip, TEC_FQUAD, 20f, 30.4f);
            WritePoint(chip, TEC_FQUAD, 0f, 30.4f);
            Assert.That(Corners(chip), Is.EqualTo(new[] { 1010, 500, 1050, 500, 1050, 470, 1010, 470 }));

            // Without AUTOLOAD EN the FBC keeps its corners; the result stays in DATA04 and DATA05.
            Write32(chip, TEC_MV, MV_AT_34);
            WritePoint(chip, TEC_FQUAD, 1f, 1f);
            Assert.That(Corners(chip)[0], Is.EqualTo(1010));
            Assert.That(BitConverter.UInt32BitsToSingle(Read32(chip, TEC_DATA + 0x10)), Is.EqualTo(12f));
            Assert.That(BitConverter.UInt32BitsToSingle(Read32(chip, TEC_DATA + 0x14)), Is.EqualTo(499f));
        }

        /// <summary>
        /// Two opposite corners of a rectangle give all four: Y goes in before X, and each steps the
        /// FBC's index.
        /// </summary>
        [Test]
        public void Tec_Autoload_OfARectangle_FillsAllFourCorners()
        {
            SunCgSix chip = MakeFbc();
            LoadMatrix(chip, 1f, 0f, 0f, 0f, 1f, 0f);
            Write32(chip, TEC_MV, MV_AT_34 | MV_AUTOLOAD);
            WritePoint(chip, TEC_FRECT, 5f, 6f);
            WritePoint(chip, TEC_FRECT, 50f, 60f);
            Assert.That(Corners(chip), Is.EqualTo(new[] { 50, 6, 5, 6, 5, 60, 50, 60 }));
        }

        /// <summary>
        /// Relative points add to the last result (3.2). This is how the server of OpenWindows draws
        /// the frame of an icon: a point, then lines of 69 to the right, down and back.
        /// </summary>
        [Test]
        public void Tec_RelativePoints_GoOnFromTheLastResult()
        {
            SunCgSix chip = MakeFbc();
            Write32(chip, FBC_BASE + 0x0C0, 78);
            Write32(chip, FBC_BASE + 0x0C4, 830);
            LoadMatrix(chip, 1f, 0f, 0f, 0f, 1f, 0f);
            Write32(chip, TEC_MV, MV_AT_34 | MV_AUTOLOAD);
            Write32(chip, TEC_BPOINT + 4, 0);
            Write32(chip, TEC_BPOINT, 0);
            uint[] steps = { 69, 0, 0, 69, unchecked((uint)-69), 0 };
            int[][] ends = { new[] { 147, 830 }, new[] { 147, 899 }, new[] { 78, 899 } };
            for (int i = 0; i < ends.Length; i++)
            {
                Write32(chip, TEC_BLINE + 0x14, steps[i * 2 + 1] << 16);
                Write32(chip, TEC_BLINE + 0x10, steps[i * 2] << 16);
                int[] corners = Corners(chip);
                bool found = false;
                for (int corner = 0; corner < 4; corner++)
                    found |= corners[corner * 2] == ends[i][0] && corners[corner * 2 + 1] == ends[i][1];
                Assert.That(found, Is.True, "line " + i + " ends at " + string.Join(",", corners));
            }
        }

        /// <summary>
        /// The perspective divide and the VDC matrix: x' = A x/w + B (Figures 3-1 and 3-6).
        /// </summary>
        [Test]
        public void Tec_DivideAndVdc_ScaleAndMoveTheResult()
        {
            SunCgSix chip = MakeFbc();
            LoadMatrix(chip, 1f, 0f, 0f, 0f, 1f, 0f);
            float[] vdc = { 100f, 300f, -50f, 400f };
            for (int i = 0; i < vdc.Length; i++)
                WriteFloat(chip, TEC_DATA + (uint)(40 + i) * 4, vdc[i]);
            Write32(chip, TEC_VDC, TYPE_FLOAT | 0x1000 | 40);
            Write32(chip, TEC_MV, MV_AT_34 | MV_AUTOLOAD | 0x8000);
            WriteFloat(chip, TEC_FQUAD + 0xC, 2f);
            WritePoint(chip, TEC_FQUAD, 1f, 4f);
            Assert.That(Corners(chip)[0], Is.EqualTo(350));
            Assert.That(Corners(chip)[1], Is.EqualTo(300));
            Assert.That(Read32(chip, TEC_CLIPCHECK), Is.EqualTo(0u));

            // W = 0: an exception, which DRAWSTATUS repeats, and nothing is drawn.
            WriteFloat(chip, TEC_FQUAD + 0xC, 0f);
            WritePoint(chip, TEC_FQUAD, 1f, 4f);
            Assert.That(Read32(chip, TEC_CLIPCHECK), Is.EqualTo(0x80000000u));
            Assert.That(Read32(chip, FBC_DRAWSTATUS) & 0xC0000000u, Is.EqualTo(0xC0000000u));
        }

        /// <summary>
        /// The clip check collects where the points lie: inside, beyond the right edge, or both.
        /// </summary>
        [Test]
        public void Tec_ClipCheck_CollectsWhereThePointsLie()
        {
            const uint AllOn = 0x01000303;
            SunCgSix chip = MakeFbc();
            LoadMatrix(chip, 1f, 0f, 0f, 0f, 1f, 0f);
            Write32(chip, TEC_MV, MV_AT_34);
            Write32(chip, TEC_CLIPCHECK, AllOn);
            WritePoint(chip, TEC_FQUAD, 1f, -1f);
            Assert.That(Read32(chip, TEC_CLIPCHECK), Is.EqualTo(AllOn | 0x10002020u), "on the edge is inside: visible");
            WritePoint(chip, TEC_FQUAD, 1.5f, 0f);
            Assert.That(Read32(chip, TEC_CLIPCHECK), Is.EqualTo(AllOn | 0x20002034u), "one in, one to the right: intersecting");

            Write32(chip, TEC_CLIPCHECK, AllOn);
            WritePoint(chip, TEC_FQUAD, 1.5f, 0f);
            WritePoint(chip, TEC_FQUAD, 3f, 0f);
            Assert.That(Read32(chip, TEC_CLIPCHECK), Is.EqualTo(AllOn | 0x40002014u), "all to the right: hidden");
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

        // TEC manual v3.0, 7.2: EN_VBLANK_IRQ is bit 5, VBLANK_IRQ_OCCURED bit 4 "1=Clear Interrupt".
        [Test]
        public void VblankInterrupt_StaysUntilTheDriverWritesAOneToItsBit()
        {
            SunCgSix chip = Make();
            bool line = false;
            int changes = 0;
            chip.OnIRQ += asserted => { line = asserted; changes++; };

            chip.Tick();
            Assert.That(line, Is.False, "not enabled");

            Write32(chip, THC_HCMISC, 0x4A4);
            Assert.That(line, Is.False, "it comes at the next vertical blanking, not at once");
            chip.Tick();
            chip.Tick();
            Assert.That(line, Is.True);
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(Read32(chip, THC_HCMISC) & 0x30u, Is.EqualTo(0x30u));

            Write32(chip, THC_HCMISC, 0x4A4);
            Assert.That(line, Is.True, "a zero does not clear it");
            Write32(chip, THC_HCMISC, 0x4B4);
            Assert.That(line, Is.False, "a one clears it");
            Assert.That(Read32(chip, THC_HCMISC) & 0x30u, Is.EqualTo(0x20u));

            chip.Tick();
            Write32(chip, THC_HCMISC, 0x484);
            Assert.That(line, Is.False, "no longer enabled");
        }

        [Test]
        public void Reset_DropsTheVblankInterrupt()
        {
            SunCgSix chip = Make();
            bool line = false;
            chip.OnIRQ += asserted => line = asserted;
            Write32(chip, THC_HCMISC, 0x4A4);
            chip.Tick();
            Assume.That(line, Is.True);

            chip.Reset();
            Assert.That(line, Is.False);
            chip.Tick();
            Assert.That(line, Is.False, "the driver has to enable it again");
        }

        // ── Hardware cursor (TEC manual v3.0, chapter 6) ─────────────

        // Overlay colours 1 to 3 as red, green and blue; the screen is colour 0, black. The first line
        // of the cursor has, from the left: nothing, colour 1, colour 2, colour 3 (Figure 6-1).
        private static SunCgSix MakeCursor()
        {
            SunCgSix chip = Make();
            chip.WriteByte(REG_BASE + 0x00, 1);
            for (int i = 0; i < 9; i++)
                chip.WriteByte(REG_BASE + 0x0C, i % 4 == 0 ? (byte)0xFF : (byte)0);
            chip.WriteByte(REG_BASE + 0x00, 6);
            chip.WriteByte(REG_BASE + 0x08, 0x43);   // command register: both overlay planes shown
            Write32(chip, THC_BASE + 0x900, 0x30000000);
            Write32(chip, THC_BASE + 0x980, 0x50000001);
            return chip;
        }

        [Test]
        public void Cursor_IsShownInTheOverlayColours_FromTheNextVerticalBlanking()
        {
            SunCgSix chip = MakeCursor();
            Write32(chip, THC_BASE + 0x8FC, (100u << 16) | 50u);
            int first = (50 * 1152) + 100;
            Assert.That(chip.GetDisplayBuffer()![first + 1], Is.EqualTo(0xFF000000u), "6.2: the address is read at vertical blanking");

            chip.Tick();
            uint[] picture = chip.GetDisplayBuffer()!;
            Assert.That(picture[first], Is.EqualTo(0xFF000000u), "transparent");
            Assert.That(picture[first + 1], Is.EqualTo(0xFFFF0000u), "plane B: overlay colour 1");
            Assert.That(picture[first + 2], Is.EqualTo(0xFF00FF00u), "plane A: overlay colour 2");
            Assert.That(picture[first + 3], Is.EqualTo(0xFF0000FFu), "both: overlay colour 3");
            Assert.That(picture[first + 31], Is.EqualTo(0xFFFF0000u), "bit 0 is the right-most pixel");
            Assert.That(picture[first + 1152 + 1], Is.EqualTo(0xFF000000u), "one line only");
        }

        [Test]
        public void Cursor_IsCutOffAtTheEdgesOfTheScreen()
        {
            SunCgSix chip = MakeCursor();
            Write32(chip, THC_BASE + 0x8FC, 0xFFFE0000);   // X = -2
            chip.Tick();
            uint[] picture = chip.GetDisplayBuffer()!;
            Assert.That(picture[0], Is.EqualTo(0xFF00FF00u), "the third pixel of the cursor");
            Assert.That(picture[29], Is.EqualTo(0xFFFF0000u));

            Write32(chip, THC_BASE + 0x8FC, (1149u << 16) | 899u);
            chip.Tick();
            picture = chip.GetDisplayBuffer()!;
            Assert.That(picture[(900 * 1152) - 1], Is.EqualTo(0xFF00FF00u), "the last pixel of the screen");
            Assert.That(picture[899 * 1152], Is.EqualTo(0xFF000000u), "nothing wraps to the left edge");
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
