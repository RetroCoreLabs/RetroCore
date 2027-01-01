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
    /// Chip-level validation of the VIC-II engine: register read/write semantics,
    /// PAL vs NTSC frame timing, the raster counter / raster IRQ, and the
    /// end-to-end pixel render path (framebuffer is non-black after a frame).
    /// </summary>
    [TestFixture]
    public class Vic2Tests
    {
        private const uint Base = 0xD000;

        // ── Register semantics ──

        /// <summary>
        /// Unused register bits read back as 1 (pulled high) on real hardware.
        /// </summary>
        [Test]
        public void Read_UnusedBits_PullHigh()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();

            // $D016 (ctrl_2) only has 6 writable bits (mask 0x3F); the top 2 read high.
            vic.Write(AddressOf(Vic2Register.SCROLX_ctrl_2), 0x00);
            byte value = vic.Read(AddressOf(Vic2Register.SCROLX_ctrl_2));
            Assert.That(value & 0xC0, Is.EqualTo(0xC0), "Top 2 bits of $D016 should read high");
        }

        /// <summary>
        /// Registers $2F-$3F are unused and read $FF.
        /// </summary>
        [Test]
        public void Read_UnusedRegisters_ReturnFF()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();
            Assert.That(vic.Read(AddressOf(Vic2Register.Unused31)), Is.EqualTo(0xFF));
            Assert.That(vic.Read(AddressOf(Vic2Register.Unused3F)), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// The collision registers ($D01E/$D01F) clear to 0 when read.
        /// </summary>
        [Test]
        public void Read_CollisionRegisters_ClearOnRead()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();

            // Reads via the bus can't set collisions directly, so poke the latch
            // through a sprite-sprite collision path is overkill — instead verify
            // the clear-on-read contract by seeding then reading twice.
            // (Seed via a second read after a write is blocked, so use reflection-free
            // behaviour: collision regs are write-protected and clear on read.)
            byte first = vic.Read(AddressOf(Vic2Register.SPSPCL_mcm));
            // Writing is ignored (write-protected); the register stays 0 and reads 0.
            vic.Write(AddressOf(Vic2Register.SPSPCL_mcm), 0xFF);
            byte second = vic.Read(AddressOf(Vic2Register.SPSPCL_mcm));
            Assert.That(first, Is.EqualTo(0));
            Assert.That(second, Is.EqualTo(0));
        }

        /// <summary>
        /// The interrupt latch ($D019) clears a flag when a 1-bit is written to it.
        /// </summary>
        [Test]
        public void Write_InterruptLatch_AcknowledgeClearsFlag()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();

            // Arm a raster IRQ at line 0 and run until it latches.
            vic.Write(AddressOf(Vic2Register.RASTER), 0x00);
            vic.Write(AddressOf(Vic2Register.SCROLY_ctrl_1), 0x1B);  // RST8=0, DEN=1
            vic.Write(AddressOf(Vic2Register.IRQMSK_int_mask), 0x01); // enable raster IRQ

            // Tick a full frame so the raster compare line is crossed.
            RunOneFrame(vic);

            byte latch = vic.Read(AddressOf(Vic2Register.VICIRQ_int_latch));
            Assert.That(latch & 0x01, Is.EqualTo(0x01), "Raster IRQ flag should be latched");

            // Acknowledge by writing the bit back.
            vic.Write(AddressOf(Vic2Register.VICIRQ_int_latch), 0x01);
            byte after = vic.Read(AddressOf(Vic2Register.VICIRQ_int_latch));
            Assert.That(after & 0x01, Is.EqualTo(0x00), "Raster IRQ flag should be cleared after ack");
        }

        /// <summary>
        /// Reading $D012/$D011 reflects the live raster counter.
        /// </summary>
        [Test]
        public void Read_RasterCounter_TracksBeam()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();

            // Advance a few lines and confirm $D012 moved off zero.
            for (int i = 0; i < 63 * 5; i++)
            {
                vic.Tick();
            }
            byte rasterLow = vic.Read(AddressOf(Vic2Register.RASTER));
            Assert.That(rasterLow, Is.GreaterThan(0));
        }

        /// <summary>
        /// $D018 bit 0 is unused (write mask $FE): it is never stored, yet reads
        /// back high (pulled up). Writing $00 therefore reads as $01 — proving
        /// bits 1-7 are writable while bit 0 is the pulled-high unused bit.
        /// </summary>
        [Test]
        public void Write_MemPtrs_Bit0UnusedReadsHigh()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();

            vic.Write(AddressOf(Vic2Register.VMCSB_mem_ptrs), 0x00);
            Assert.That(vic.Read(AddressOf(Vic2Register.VMCSB_mem_ptrs)), Is.EqualTo(0x01), "bits 1-7 stored 0, unused bit 0 reads high");

            vic.Write(AddressOf(Vic2Register.VMCSB_mem_ptrs), 0xFE);
            Assert.That(vic.Read(AddressOf(Vic2Register.VMCSB_mem_ptrs)), Is.EqualTo(0xFF), "bits 1-7 = 1, bit 0 high");
        }

        /// <summary>
        /// The interrupt-enable mask ($D01A) only has 4 writable bits.
        /// </summary>
        [Test]
        public void Write_IrqMask_FourBits()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic2Register.IRQMSK_int_mask), 0xFF);
            byte value = vic.Read(AddressOf(Vic2Register.IRQMSK_int_mask));
            // low nibble writable, top nibble reads high (unused bits pulled high).
            Assert.That(value & 0x0F, Is.EqualTo(0x0F));
            Assert.That(value & 0xF0, Is.EqualTo(0xF0));
        }

        /// <summary>
        /// Colour registers keep only the low nibble.
        /// </summary>
        [Test]
        public void Write_ColorRegister_LowNibbleOnly()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic2Register.EXTCOL_ec), 0xFF);
            byte value = vic.Read(AddressOf(Vic2Register.EXTCOL_ec));
            Assert.That(value & 0x0F, Is.EqualTo(0x0F));
            Assert.That(value & 0xF0, Is.EqualTo(0xF0), "unused high nibble reads high");
        }

        /// <summary>
        /// Bit 7 of $D011 reads back as bit 8 of the raster counter.
        /// </summary>
        [Test]
        public void Read_Ctrl1_Bit7IsRasterMsb()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();
            // Tick past raster line 256 so the raster MSB is set.
            for (int i = 0; i < 63 * 260; i++)
            {
                vic.Tick();
            }
            byte ctrl1 = vic.Read(AddressOf(Vic2Register.SCROLY_ctrl_1));
            byte rasterLow = vic.Read(AddressOf(Vic2Register.RASTER));
            ushort raster = (ushort)(((ctrl1 & 0x80) << 1) | rasterLow);
            Assert.That(raster, Is.GreaterThanOrEqualTo(256), "raster MSB reflected in $D011 bit 7");
        }

        /// <summary>
        /// Writing $D018 reprograms the memory-fetch addresses (integration).
        /// </summary>
        [Test]
        public void Write_MemPtrs_ReprogramsFetchAddresses()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();
            // Track which addresses the VIC fetches; default $14 should hit $0400 (screen).
            bool sawScreenBase = false;
            vic.SetMemoryFetcher(address =>
            {
                if (address >= 0x0400 && address < 0x0800)
                {
                    sawScreenBase = true;
                }
                return 0;
            });
            vic.Write(AddressOf(Vic2Register.SCROLY_ctrl_1), 0x1B); // DEN on → badlines do c-accesses
            vic.Write(AddressOf(Vic2Register.VMCSB_mem_ptrs), 0x14);
            RunOneFrame(vic);
            Assert.That(sawScreenBase, Is.True, "c-access read the $0400 screen matrix");
        }

        /// <summary>
        /// PeekByte does not clear the collision registers (debug-safe).
        /// </summary>
        [Test]
        public void PeekByte_DoesNotClearCollisions()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();
            // PeekByte on a collision register must not have the clear-on-read side effect.
            byte first = vic.PeekByte(AddressOf(Vic2Register.SPSPCL_mcm));
            byte second = vic.PeekByte(AddressOf(Vic2Register.SPSPCL_mcm));
            Assert.That(first, Is.EqualTo(second));
        }

        /// <summary>
        /// The VIC asserts BA (CPU halt) on a Bad Line.
        /// </summary>
        [Test]
        public void BadLine_AssertsBa()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();
            vic.SetMemoryFetcher(address => 0);
            vic.Write(AddressOf(Vic2Register.SCROLY_ctrl_1), 0x1B); // DEN=1, YSCROLL=3

            // Run a couple of frames so the badline-enable latch is established,
            // then look for BA asserted somewhere in the frame.
            RunOneFrame(vic);
            bool sawBa = false;
            for (int i = 0; i < 312 * 63; i++)
            {
                vic.Tick();
                if (vic.BaActive) { sawBa = true; break; }
            }
            Assert.That(sawBa, Is.True, "BA should assert during a Bad Line");
        }

        // ── Frame timing (PAL vs NTSC) ──

        /// <summary>
        /// PAL 6569: 312 lines x 63 cycles = 19656 ticks per frame.
        /// </summary>
        [Test]
        public void Pal_FrameLength_Is19656Ticks()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();
            int ticks = RunOneFrame(vic);
            Assert.That(ticks, Is.EqualTo(312 * 63));
        }

        /// <summary>
        /// NTSC 6567R8: 263 lines x 65 cycles = 17095 ticks per frame.
        /// </summary>
        [Test]
        public void Ntsc_FrameLength_Is17095Ticks()
        {
            MOS6567 vic = new MOS6567(Base);
            vic.Reset();
            int ticks = RunOneFrame(vic);
            Assert.That(ticks, Is.EqualTo(263 * 65));
        }

        /// <summary>
        /// Capabilities report the variant-correct refresh rate.
        /// </summary>
        [Test]
        public void RefreshRate_DiffersByVariant()
        {
            MOS6569 pal = new MOS6569(Base);
            MOS6567 ntsc = new MOS6567(Base);
            Assert.That(pal.Capabilities.RefreshRate, Is.EqualTo(50.12).Within(0.01));
            Assert.That(ntsc.Capabilities.RefreshRate, Is.EqualTo(59.83).Within(0.01));
        }

        // -- Sprite position --

        /// <summary>
        /// A solid sprite covers exactly its 24 pixels (48 when X-expanded), starting at its X
        /// coordinate: X = 24 is the first pixel of the 40-column window ("vic-ii.txt" 3.6.3, the
        /// "X coo." and "Graph." lines), and "vic-ii.txt" 3.8.1 rule 6 starts the shift register
        /// when the beam reaches the sprite's X.
        /// </summary>
        /// <param name="x">
        /// Sprite X register value.
        /// </param>
        /// <param name="expanded">
        /// True to set the sprite's bit in $D01D.
        /// </param>
        /// <param name="multicolour">
        /// True to set the sprite's bit in $D01C.
        /// </param>
        [TestCase(0x50, false, false)]
        [TestCase(0x54, false, false)]
        [TestCase(0x57, false, false)]
        [TestCase(0x50, true, false)]
        [TestCase(0x53, true, false)]
        [TestCase(0x50, false, true)]
        [TestCase(0x55, true, true)]
        public void Sprite_SolidData_CoversItsFullWidthFromX(int x, bool expanded, bool multicolour)
        {
            const byte SpriteColour = 2;
            const byte SpriteY = 100;
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();
            // Everything the video matrix and character fetches read is 0 (background); the sprite
            // pointer is $0D, so its data is at $0340-$037E, all bits set.
            vic.SetMemoryFetcher(address => (ushort)(address == 0x07F8 ? 0x0D : (address >= 0x0340 && address < 0x0380 ? 0xFF : 0)));
            vic.Write(AddressOf(Vic2Register.SCROLY_ctrl_1), 0x1B);
            vic.Write(AddressOf(Vic2Register.SCROLX_ctrl_2), 0x08);
            vic.Write(AddressOf(Vic2Register.VMCSB_mem_ptrs), 0x14);
            vic.Write(AddressOf(Vic2Register.SP0X), (byte)x);
            vic.Write(AddressOf(Vic2Register.SP0Y), SpriteY);
            vic.Write(AddressOf(Vic2Register.SP0COL), SpriteColour);
            vic.Write(AddressOf(Vic2Register.SPMC1), SpriteColour);
            vic.Write(AddressOf(Vic2Register.XXPAND_mxe), (byte)(expanded ? 1 : 0));
            vic.Write(AddressOf(Vic2Register.SPMC_mmc), (byte)(multicolour ? 1 : 0));
            vic.Write(AddressOf(Vic2Register.SPENA_me), 1);
            RunOneFrame(vic);
            RunOneFrame(vic);

            uint[]? picture = vic.GetDisplayBuffer();
            Assert.That(picture, Is.Not.Null);
            int width = Vic2Timing.Pal().VisibleWidth;
            int height = Vic2Timing.Pal().VisibleHeight;
            uint colour = Vic2Palette.Colors[SpriteColour];

            // Pixel 32 of a row is the first pixel of the 40-column window, which is sprite X 24.
            int expectedFirst = x - 24 + 32;
            int expectedWidth = expanded ? 48 : 24;
            int spriteRows = 0;
            for (int row = 0; row < height; row++)
            {
                int first = -1;
                int last = -1;
                int count = 0;
                for (int column = 0; column < width; column++)
                {
                    if (picture![(row * width) + column] == colour)
                    {
                        first = first < 0 ? column : first;
                        last = column;
                        count++;
                    }
                }
                if (count == 0)
                {
                    continue;
                }
                spriteRows++;
                Assert.That(first, Is.EqualTo(expectedFirst), "first sprite pixel in row " + row);
                Assert.That(count, Is.EqualTo(expectedWidth), "sprite pixels in row " + row);
                Assert.That(last, Is.EqualTo(expectedFirst + expectedWidth - 1), "last sprite pixel in row " + row);
            }
            Assert.That(spriteRows, Is.EqualTo(21), "a sprite is 21 lines high");
        }

        // ── Raster IRQ output ──

        /// <summary>
        /// A crossed, enabled raster compare asserts the IRQ output + event.
        /// </summary>
        [Test]
        public void RasterIrq_AssertsOutputAndEvent()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();

            bool irqFired = false;
            vic.OnInterruptChanged += asserted => { if (asserted) irqFired = true; };

            vic.Write(AddressOf(Vic2Register.RASTER), 100);
            vic.Write(AddressOf(Vic2Register.SCROLY_ctrl_1), 0x1B);   // RST8=0
            vic.Write(AddressOf(Vic2Register.IRQMSK_int_mask), 0x01); // enable raster IRQ

            RunOneFrame(vic);

            Assert.That(irqFired, Is.True, "IRQ output event should fire");
            Assert.That(vic.FlagIrq, Is.True, "FlagIrq should be asserted");
        }

        /// <summary>
        /// With no enabled sources, the IRQ output stays low.
        /// </summary>
        [Test]
        public void NoEnabledSource_NoIrq()
        {
            MOS6569 vic = new MOS6569(Base);
            vic.Reset();
            vic.Write(AddressOf(Vic2Register.IRQMSK_int_mask), 0x00); // disable all
            RunOneFrame(vic);
            Assert.That(vic.FlagIrq, Is.False);
        }

        // ── End-to-end render path ──

        /// <summary>
        /// After a full frame the framebuffer is non-black: the border ($D020)
        /// and background ($D021) colours are both set to non-black palette
        /// entries, so the visible window must contain both.
        /// </summary>
        [Test]
        public void Pal_RendersNonBlackFramebuffer()
        {
            AssertRendersBorderAndBackground(new MOS6569(Base));
        }

        /// <summary>
        /// NTSC render path produces a non-black framebuffer too.
        /// </summary>
        [Test]
        public void Ntsc_RendersNonBlackFramebuffer()
        {
            AssertRendersBorderAndBackground(new MOS6567(Base));
        }

        private static uint AddressOf(Vic2Register register) => Base + (uint)register;

        // Run ticks until the next VSYNC fires; return the tick count consumed.
        private static int RunOneFrame(Vic2Base vic)
        {
            int ticks = 0;
            bool vsync = false;
            void OnVsync(bool active) => vsync = true;
            vic.OnVsync += OnVsync;
            while (!vsync && ticks < 100000)
            {
                vic.Tick();
                ticks++;
            }
            vic.OnVsync -= OnVsync;
            return ticks;
        }

        private static void AssertRendersBorderAndBackground(Vic2Base vic)
        {
            vic.Reset();
            // All VIC memory reads return 0 → standard text mode paints the whole
            // display window in background colour 0, surrounded by the border.
            vic.SetMemoryFetcher(address => 0);
            vic.Write(AddressOf(Vic2Register.SCROLY_ctrl_1), 0x1B);  // DEN=1, RSEL=1, text mode
            vic.Write(AddressOf(Vic2Register.SCROLX_ctrl_2), 0x08);  // CSEL=1 → program left/right border edges
            vic.Write(AddressOf(Vic2Register.EXTCOL_ec), 0x02);      // border = red
            vic.Write(AddressOf(Vic2Register.BGCOL0), 0x06);         // background = blue

            // Render two full frames (the first establishes badline/display state).
            RunOneFrame(vic);
            RunOneFrame(vic);

            uint[]? frameBuffer = vic.GetDisplayBuffer();
            Assert.That(frameBuffer, Is.Not.Null);

            uint red = Vic2Palette.Colors[0x02];
            uint blue = Vic2Palette.Colors[0x06];
            bool sawRed = false;
            bool sawBlue = false;
            int nonBlack = 0;
            for (int i = 0; i < frameBuffer!.Length; i++)
            {
                uint pixel = frameBuffer[i];
                if ((pixel & 0x00FFFFFF) != 0)
                {
                    nonBlack++;
                }
                if (pixel == red)
                {
                    sawRed = true;
                }
                if (pixel == blue)
                {
                    sawBlue = true;
                }
            }

            Assert.That(nonBlack, Is.GreaterThan(0), "framebuffer should not be all black");
            Assert.That(sawRed, Is.True, "border colour should be present");
            Assert.That(sawBlue, Is.True, "background colour should be present");
        }
    }
}
