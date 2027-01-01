//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Verifies SunCgTwoBoard's contiguous 4 MB VME register layout, the two
    /// views of the picture memory (bit planes and pixels), rasterop SWWPIX
    /// operations, the status register, plane-mask and colormap behaviour.
    /// </summary>
    /// <remarks>
    /// Test deviations vs the legacy <c>Emulated.Tests/Display/SunCgTwoBoardTests.cs</c>:
    /// the legacy fixture exercised the same observable surfaces against the
    /// old DisplayChipBase API (<c>Read(uint)</c> / <c>Write(uint, byte)</c>).
    /// This fresh fixture exercises the equivalent observable behaviour
    /// against the new <see cref="IMemoryDevice"/> surface and adds explicit
    /// MachineBuilder integration coverage.
    /// </remarks>
    [TestFixture]
    public class SunCgTwoBoardTests
    {
        // Sun-3 VME canonical base for cgtwo (per file header table).
        private const uint BASE = 0xFF400000u;

        // Offsets within the 4 MB window
        private const uint BITMAPS = 0x000000u;
        private const uint PIXMAP = 0x100000u;
        private const uint ROP_DATA = 0x200000u;
        private const uint CSR = 0x309000u;
        private const uint PLANE_MASK = 0x30A000u;
        private const uint INT_VEC = 0x30F000u;
        private const uint CMAP = 0x310000u;

        private static SunCgTwoBoard Make()
        {
            SunCgTwoBoard chip = new SunCgTwoBoard();
            chip.SetBaseAddress(BASE);
            return chip;
        }

        // ── Memory layout ─────────────────────────────────────────────

        [Test]
        public void Construction_OccupiesFourMegabyteAddressWindow()
        {
            SunCgTwoBoard chip = Make();
            Assert.That(chip.Size, Is.EqualTo(0x400000u));
            Assert.That(chip.StartAddress, Is.EqualTo(BASE));
            Assert.That(chip.EndAddress, Is.EqualTo(BASE + 0x3FFFFFu));
        }

        [Test]
        public void IsMappedAddress_FullWindow_Bounds()
        {
            SunCgTwoBoard chip = Make();
            Assert.That(chip.IsMappedAddress(BASE), Is.True);
            Assert.That(chip.IsMappedAddress(BASE + 0x3FFFFFu), Is.True);
            Assert.That(chip.IsMappedAddress(BASE + 0x400000u), Is.False);
            Assert.That(chip.IsMappedAddress(BASE - 1u), Is.False);
        }

        // ── Bitmap / pixmap round-trip ────────────────────────────────

        [Test]
        public void Bitmap_WriteRead_RoundTrip()
        {
            SunCgTwoBoard chip = Make();
            chip.WriteByte(BASE + BITMAPS, 0xAA);
            chip.WriteByte(BASE + BITMAPS + 100, 0x55);
            Assert.That(chip.ReadByte(BASE + BITMAPS), Is.EqualTo((byte)0xAA));
            Assert.That(chip.ReadByte(BASE + BITMAPS + 100), Is.EqualTo((byte)0x55));
        }

        [Test]
        public void Pixmap_WriteRead_RoundTrip()
        {
            SunCgTwoBoard chip = Make();
            chip.WriteByte(BASE + PIXMAP, 0xCC);
            chip.WriteByte(BASE + PIXMAP + 0xFFFFFu, 0x33);
            Assert.That(chip.ReadByte(BASE + PIXMAP), Is.EqualTo((byte)0xCC));
            Assert.That(chip.ReadByte(BASE + PIXMAP + 0xFFFFFu), Is.EqualTo((byte)0x33));
        }

        // ── Pixmap ↔ bitmap synchronization ───────────────────────────

        [Test]
        public void PixmapWrite_AfterBitmapRead_SyncsBitmapsFromPixmap()
        {
            SunCgTwoBoard chip = Make();
            // Write pixel byte 0xFF to pixmap[0] → all 8 colour bits set for THIS pixel only.
            chip.WriteByte(BASE + PIXMAP, 0xFF);
            // The bit planes are another view of the same memory.
            // Pixel 0 is at bit 7 (MSB-first per byte). Only this one pixel is set,
            // so plane 0 byte 0 has just bit 7 set = 0x80. All other plane 0 bits are 0.
            byte plane0Byte0 = chip.ReadByte(BASE + BITMAPS + 0);
            byte plane1Byte0 = chip.ReadByte(BASE + BITMAPS + 0x20000);
            byte plane7Byte0 = chip.ReadByte(BASE + BITMAPS + 0xE0000);
            Assert.That(plane0Byte0, Is.EqualTo((byte)0x80), "plane 0 byte 0 has only pixel 0's bit (bit 7)");
            Assert.That(plane1Byte0, Is.EqualTo((byte)0x80), "plane 1 byte 0 has only pixel 0's bit (bit 7)");
            Assert.That(plane7Byte0, Is.EqualTo((byte)0x80), "plane 7 byte 0 has only pixel 0's bit (bit 7)");
        }

        [Test]
        public void BitmapWrite_AfterPixmapRead_SyncsPixmapFromBitmaps()
        {
            SunCgTwoBoard chip = Make();
            // Write 0x80 to plane 0 byte 0 (sets bit 7 = leftmost pixel of pixel 0)
            chip.WriteByte(BASE + BITMAPS + 0, 0x80);
            // Pixel 0 should have bit 0 set (= value 0x01) when read from pixmap.
            byte pix0 = chip.ReadByte(BASE + PIXMAP);
            Assert.That(pix0, Is.EqualTo((byte)0x01));
        }

        // ── CSR ───────────────────────────────────────────────────────

        [Test]
        public void Csr_InitialState_IsClearedAnd1152x900Size()
        {
            SunCgTwoBoard chip = Make();
            // Hardware manual 800-1377-02, page 17: the register "is cleared when a bus reset is issued".
            Assert.That(chip.IsVideoEnabled, Is.False);
            // Size field bits 15:8 = 0 (1152x900)
            Assert.That(chip.Csr & 0xFF00, Is.EqualTo(0x0000));
        }

        [Test]
        public void Csr_WriteLowByte_PreservesReadOnlyBits()
        {
            SunCgTwoBoard chip = Make();
            // CSR low byte writable bits = 0x3F. Write 0xFF — only 0x3F sticks.
            chip.WriteByte(BASE + CSR + 1, 0xFF);
            Assert.That(chip.Csr & 0x00FF, Is.EqualTo(0x003F));
        }

        [Test]
        public void Csr_WriteHighByte_IsIgnored()
        {
            SunCgTwoBoard chip = Make();
            chip.WriteByte(BASE + CSR + 0, 0xFF);
            // High byte (size) must remain 0x00
            Assert.That(chip.Csr & 0xFF00, Is.EqualTo(0x0000));
        }

        [Test]
        public void Csr_RetraceBit_ComesWithTimeAndNotWithReads()
        {
            SunCgTwoBoard chip = Make();
            for (int i = 0; i < 100; i++)
            {
                Assert.That(chip.ReadByte(BASE + CSR + 1) & 0x80, Is.Zero, "the beam is in the picture");
            }

            chip.Clock(new SchedulerTick(0, 0, 900));
            Assert.That(chip.ReadByte(BASE + CSR + 1) & 0x80, Is.EqualTo(0x80), "after the 900 lines of the picture");
        }

        // ── Plane mask ────────────────────────────────────────────────

        [Test]
        public void PlaneMask_WriteLowByte_RoundTrip()
        {
            SunCgTwoBoard chip = Make();
            chip.WriteByte(BASE + PLANE_MASK + 1, 0xAB);
            Assert.That(chip.PlaneMask, Is.EqualTo((byte)0xAB));
            Assert.That(chip.ReadByte(BASE + PLANE_MASK + 1), Is.EqualTo((byte)0xAB));
        }

        [Test]
        public void PlaneMask_HighByteRead_AlwaysZero()
        {
            SunCgTwoBoard chip = Make();
            chip.WriteByte(BASE + PLANE_MASK + 1, 0xFF);
            Assert.That(chip.ReadByte(BASE + PLANE_MASK), Is.EqualTo((byte)0x00));
        }

        // ── Interrupt vector ──────────────────────────────────────────

        [Test]
        public void InterruptVector_WriteRead_HasEightBitsInTheLowByte()
        {
            SunCgTwoBoard chip = Make();
            // Hardware manual 800-1377-02, page 20: "the 8-bit interrupt vector".
            chip.WriteByte(BASE + INT_VEC + 0, 0x12);
            chip.WriteByte(BASE + INT_VEC + 1, 0x34);
            Assert.That(chip.InterruptVector, Is.EqualTo((ushort)0x0034));
        }

        // ── Colormap ──────────────────────────────────────────────────

        [Test]
        public void Colormap_WriteR_G_B_RoundTrip()
        {
            SunCgTwoBoard chip = Make();
            // R[0] big-endian: byte 0 = high byte (always 0), byte 1 = R value
            chip.WriteByte(BASE + CMAP + 1, 0x10);
            // G[0] at offset +0x200, byte 1
            chip.WriteByte(BASE + CMAP + 0x200 + 1, 0x20);
            // B[0] at offset +0x400, byte 1
            chip.WriteByte(BASE + CMAP + 0x400 + 1, 0x30);
            Assert.That(chip.ReadByte(BASE + CMAP + 1), Is.EqualTo((byte)0x10));
            Assert.That(chip.ReadByte(BASE + CMAP + 0x200 + 1), Is.EqualTo((byte)0x20));
            Assert.That(chip.ReadByte(BASE + CMAP + 0x400 + 1), Is.EqualTo((byte)0x30));
        }

        // ── Rasterop SWWPIX ───────────────────────────────────────────

        [Test]
        public void RopData_SrcCopy_WritesSourceBufferToPixmap()
        {
            SunCgTwoBoard chip = Make();
            // Set CSR ROP mode to SWWPIX = 0x03 in bits 5:3 → value 0x18.
            chip.WriteByte(BASE + CSR + 1, 0x18);
            // Set plane mask = 0xFF (write all planes)
            chip.WriteByte(BASE + PLANE_MASK + 1, 0xFF);
            // Set unit 8 (last unit) reg 7 = ROP_OP_SRC (0xCC).
            // Unit 8 page is at offset 0x300000 + 8*0x1000 = 0x308000.
            // Reg 7 normal slot = unit 8 word 7 = offset 0x308000 + 14 (2 bytes per word).
            // Big-endian: even=hi, odd=lo. ROP_OP_SRC=0xCC stored in low byte:
            chip.WriteByte(BASE + 0x308000 + 14 + 1, 0xCC);

            // ROP write: first write buffers source for next write.
            chip.WriteByte(BASE + ROP_DATA, 0x55);  // buffers 0x55 → first write applies prev (0x00) source
            chip.WriteByte(BASE + ROP_DATA + 1, 0xAA); // buffers 0xAA, applies 0x55 → pixmap[1] = 0x55

            byte pix = chip.ReadByte(BASE + PIXMAP + 1);
            Assert.That(pix, Is.EqualTo((byte)0x55));
        }

        [Test]
        public void RopData_NotDst_InvertsDestination()
        {
            SunCgTwoBoard chip = Make();
            chip.WriteByte(BASE + CSR + 1, 0x18); // SWWPIX
            chip.WriteByte(BASE + PLANE_MASK + 1, 0xFF);
            chip.WriteByte(BASE + 0x308000 + 14 + 1, 0x55); // ROP_OP_NOT_DST

            // Pre-fill pixmap[0] = 0x0F
            chip.WriteByte(BASE + PIXMAP, 0x0F);
            // ROP write → pixmap[0] becomes ~0x0F = 0xF0
            chip.WriteByte(BASE + ROP_DATA, 0x00);

            byte pix = chip.ReadByte(BASE + PIXMAP);
            Assert.That(pix, Is.EqualTo((byte)0xF0));
        }

        // ── Tick / VSYNC ──────────────────────────────────────────────

        [Test]
        public void Tick_SetsHasNewFrameAndFiresVsync()
        {
            SunCgTwoBoard chip = Make();
            int vsync = 0;
            chip.OnVsync += _ => vsync++;
            chip.Tick();
            Assert.That(((IDisplayChip)chip).HasNewFrame, Is.True);
            Assert.That(vsync, Is.EqualTo(1));
        }

        [Test]
        public void Tick_RaisesIrqWhenCsrIntEnable()
        {
            SunCgTwoBoard chip = Make();
            int irq = 0;
            chip.OnIRQ += s => { if (s) irq++; };
            // INT_ENABLE = bit 2 = 0x04 in CSR low byte
            chip.WriteByte(BASE + CSR + 1, 0x04);
            chip.Tick();
            Assert.That(irq, Is.GreaterThanOrEqualTo(1));
        }

        // ── Framebuffer pixel test ────────────────────────────────────

        [Test]
        public void GetDisplayBuffer_ColormapApplied_ToPixmapPixel()
        {
            SunCgTwoBoard chip = Make();
            // Write colormap entry 0x42 = (R=0x10, G=0x20, B=0x30).
            // Each entry is 16-bit big-endian, low byte = value.
            chip.WriteByte(BASE + CMAP + (0x42 * 2) + 1, 0x10);            // R[0x42]
            chip.WriteByte(BASE + CMAP + 0x200 + (0x42 * 2) + 1, 0x20);    // G[0x42]
            chip.WriteByte(BASE + CMAP + 0x400 + (0x42 * 2) + 1, 0x30);    // B[0x42]

            // ENABLE_VIDEO (bit 0) + CMAP_UPDATE (bit 1): the screen gets the map at the next retrace.
            // While the update bit is set the map cannot be written, so it comes after the colours.
            chip.WriteByte(BASE + CSR + 1, 0x03);
            chip.Tick();

            // Write pixmap[0] = 0x42
            chip.WriteByte(BASE + PIXMAP, 0x42);

            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            Assert.That(buf![0], Is.EqualTo(0xFF102030u));
        }

        [Test]
        public void GetDisplayBuffer_VideoDisabled_ReturnsBlack()
        {
            SunCgTwoBoard chip = Make();
            // Clear ENABLE_VIDEO (bit 0).
            chip.WriteByte(BASE + CSR + 1, 0x00);
            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            Assert.That(buf![0], Is.EqualTo(0xFF000000u));
        }

        // ── Capabilities ──────────────────────────────────────────────

        [Test]
        public void Capabilities_ReportsCg2Identity()
        {
            SunCgTwoBoard chip = Make();
            DisplayCapabilities caps = ((IDisplayChip)chip).Capabilities;
            Assert.That(caps.Width, Is.EqualTo(1152));
            Assert.That(caps.Height, Is.EqualTo(900));
            Assert.That(caps.RefreshRate, Is.EqualTo(66.0));
            Assert.That(caps.ColorDepth, Is.EqualTo(256));
        }

        // ── Reset ─────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsRamAndVideoEnable()
        {
            SunCgTwoBoard chip = Make();
            chip.WriteByte(BASE + PIXMAP, 0xAB);
            chip.WriteByte(BASE + CSR + 1, 0x01); // set ENABLE_VIDEO
            chip.Reset();
            Assert.That(chip.ReadByte(BASE + PIXMAP), Is.EqualTo((byte)0x00));
            Assert.That(chip.IsVideoEnabled, Is.False);
        }

        // ── MachineBuilder integration ────────────────────────────────

        [Test]
        public void MachineBuilder_Integration_AttachesAsSingleRegion()
        {
            SunCgTwoBoard chip = Make();
            ISystemBus bus = new MachineBuilder()
                .Memory()
                    .Chip(chip, "CGTWO")
                .Build();

            // Round-trip pixmap byte via bus
            bus.WriteMemory(BASE + PIXMAP + 0x1000, 0x77);
            Assert.That(bus.ReadMemory(BASE + PIXMAP + 0x1000), Is.EqualTo((byte)0x77));

            // CSR ENABLE_VIDEO bit written and read via bus
            bus.WriteMemory(BASE + CSR + 1, 0x01);
            byte csrLow = bus.ReadMemory(BASE + CSR + 1);
            Assert.That(csrLow & 0x01, Is.EqualTo(0x01));
        }

        /// <summary>
        /// A look at the DMA window does not move its address counter on, a read does.
        /// </summary>
        [Test]
        public void DmaWindow_ALookIsNotARead()
        {
            const uint DmaOrigin = 0x30C000u;
            const uint LastOfSixteen = 0x32000Fu;
            SunCgTwoBoard chip = Make();
            IMemoryDevice window = chip;
            chip.WriteByte(BASE + PIXMAP + 15, 0x11);
            chip.WriteByte(BASE + PIXMAP + 1152 + 15, 0x22);
            chip.WriteByte(BASE + DmaOrigin, 0);
            chip.WriteByte(BASE + DmaOrigin + 1, 0);

            window.PeekByte(BASE + LastOfSixteen);
            Assert.That(window.PeekByte(BASE + LastOfSixteen), Is.EqualTo(0x11));
            Assert.That(chip.ReadByte(BASE + LastOfSixteen), Is.EqualTo(0x11));
            Assert.That(chip.ReadByte(BASE + LastOfSixteen), Is.EqualTo(0x22), "one line further down");
        }
    }
}
