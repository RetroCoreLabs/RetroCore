//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.MOS.Video.VDC;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Validation of the MOS 8563 VDC: the indirect <c>$D600</c>/<c>$D601</c>
    /// register access, the status register, video-RAM auto-increment read/write,
    /// block fill and copy, and the best-effort text renderer.
    /// </summary>
    [TestFixture]
    public class Vdc8563Tests
    {
        private const uint AddrReg = 0xD600;
        private const uint DataReg = 0xD601;

        // Select an internal register then write it via the data port.
        private static void WriteReg(MOS8563 vdc, VdcRegister reg, byte value)
        {
            vdc.Write(AddrReg, (byte)reg);
            vdc.Write(DataReg, value);
        }

        // Select an internal register then read it via the data port.
        private static byte ReadReg(MOS8563 vdc, VdcRegister reg)
        {
            vdc.Write(AddrReg, (byte)reg);
            return vdc.Read(DataReg);
        }

        // ── Indirect register access + status ──

        /// <summary>Internal registers round-trip through the indirect address/data ports.</summary>
        [Test]
        public void IndirectRegisters_RoundTrip()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            WriteReg(vdc, VdcRegister.HT, 0x7F);
            WriteReg(vdc, VdcRegister.VT, 0x20);
            Assert.That(ReadReg(vdc, VdcRegister.HT), Is.EqualTo(0x7F));
            Assert.That(ReadReg(vdc, VdcRegister.VT), Is.EqualTo(0x20));
        }

        /// <summary>Only the low 6 bits of the address register select a register.</summary>
        [Test]
        public void AddressRegister_IgnoresTopTwoBits()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            // Select HT (0) but with the unused top bits set.
            vdc.Write(AddrReg, 0xC0);
            vdc.Write(DataReg, 0x42);
            Assert.That(ReadReg(vdc, VdcRegister.HT), Is.EqualTo(0x42));
        }

        /// <summary>Reading $D600 returns the status: ready (bit 7) + chip version (bits 0-2).</summary>
        [Test]
        public void Status_ReadyAndVersion()
        {
            MOS8563 vdc = new MOS8563(version: 1);
            vdc.Reset();
            byte status = vdc.Read(AddrReg);
            Assert.That(status & 0x80, Is.EqualTo(0x80), "ready bit set");
            Assert.That(status & 0x07, Is.EqualTo(0x01), "version 1 in bits 0-2");
        }

        /// <summary>The VBLANK status bit toggles as the chip is clocked through a frame.</summary>
        [Test]
        public void Status_VBlankTogglesOverFrame()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            bool sawActive = false;
            bool sawInactive = false;
            for (int i = 0; i < 2000; i++)
            {
                vdc.Tick();
                if ((vdc.Read(AddrReg) & 0x20) != 0) sawActive = true; else sawInactive = true;
            }
            Assert.That(sawActive, Is.True, "VBLANK asserts during the frame");
            Assert.That(sawInactive, Is.True, "VBLANK deasserts during the frame");
        }

        // ── Video RAM via the data register (auto-increment) ──

        /// <summary>
        /// Writing register 31 stores into VRAM at the current address and
        /// auto-increments; reading it back walks the same way.
        /// </summary>
        [Test]
        public void DataRegister_AutoIncrementWriteRead()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();

            // Point the update address at $0400.
            WriteReg(vdc, VdcRegister.UA_HI, 0x04);
            WriteReg(vdc, VdcRegister.UA_LO, 0x00);

            // Stream 4 bytes through the data register.
            vdc.Write(AddrReg, (byte)VdcRegister.DR);
            vdc.Write(DataReg, 0x11);
            vdc.Write(DataReg, 0x22);
            vdc.Write(DataReg, 0x33);
            vdc.Write(DataReg, 0x44);

            // VRAM should now hold them contiguously from $0400.
            Assert.That(vdc.VideoRam[0x0400], Is.EqualTo(0x11));
            Assert.That(vdc.VideoRam[0x0401], Is.EqualTo(0x22));
            Assert.That(vdc.VideoRam[0x0402], Is.EqualTo(0x33));
            Assert.That(vdc.VideoRam[0x0403], Is.EqualTo(0x44));

            // Re-point and read them back through the data register.
            WriteReg(vdc, VdcRegister.UA_HI, 0x04);
            WriteReg(vdc, VdcRegister.UA_LO, 0x00);
            vdc.Write(AddrReg, (byte)VdcRegister.DR);
            Assert.That(vdc.Read(DataReg), Is.EqualTo(0x11));
            Assert.That(vdc.Read(DataReg), Is.EqualTo(0x22));
            Assert.That(vdc.Read(DataReg), Is.EqualTo(0x33));
            Assert.That(vdc.Read(DataReg), Is.EqualTo(0x44));
        }

        // ── Block operations ──

        /// <summary>A block fill writes the data-register byte across the run, advancing the address.</summary>
        [Test]
        public void BlockFill_FillsRun()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();

            // Fill mode (copy bit clear), destination $1000.
            WriteReg(vdc, VdcRegister.VSS, 0x00);
            WriteReg(vdc, VdcRegister.UA_HI, 0x10);
            WriteReg(vdc, VdcRegister.UA_LO, 0x00);

            // Seed the fill byte via the data register (writes 1 byte + increments).
            vdc.Write(AddrReg, (byte)VdcRegister.DR);
            vdc.Write(DataReg, 0xAA);

            // Now fill 16 more bytes.
            WriteReg(vdc, VdcRegister.WC, 16);

            // $1000 was the seed; $1001..$1010 are the fill.
            Assert.That(vdc.VideoRam[0x1000], Is.EqualTo(0xAA));
            for (int i = 0x1001; i <= 0x1010; i++)
            {
                Assert.That(vdc.VideoRam[i], Is.EqualTo(0xAA), $"fill byte at {i:X4}");
            }
            Assert.That(vdc.VideoRam[0x1011], Is.EqualTo(0x00), "byte past the run untouched");
        }

        /// <summary>A block copy moves a run from the source address to the update address.</summary>
        [Test]
        public void BlockCopy_CopiesRun()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();

            // Lay down a known source pattern at $2000 via the data register.
            WriteReg(vdc, VdcRegister.UA_HI, 0x20);
            WriteReg(vdc, VdcRegister.UA_LO, 0x00);
            vdc.Write(AddrReg, (byte)VdcRegister.DR);
            for (int i = 0; i < 8; i++)
            {
                vdc.Write(DataReg, (byte)(0x80 + i));
            }

            // Copy mode (VSS bit 7 set), source $2000, dest $3000, 8 bytes.
            WriteReg(vdc, VdcRegister.VSS, 0x80);
            WriteReg(vdc, VdcRegister.BA_HI, 0x20);
            WriteReg(vdc, VdcRegister.BA_LO, 0x00);
            WriteReg(vdc, VdcRegister.UA_HI, 0x30);
            WriteReg(vdc, VdcRegister.UA_LO, 0x00);
            WriteReg(vdc, VdcRegister.WC, 8);

            for (int i = 0; i < 8; i++)
            {
                Assert.That(vdc.VideoRam[0x3000 + i], Is.EqualTo(0x80 + i), $"copied byte {i}");
            }
        }

        /// <summary>A word count of 0 fills a full page of 256 bytes.</summary>
        [Test]
        public void BlockFill_ZeroCountIs256()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();
            WriteReg(vdc, VdcRegister.VSS, 0x00);
            WriteReg(vdc, VdcRegister.UA_HI, 0x08);
            WriteReg(vdc, VdcRegister.UA_LO, 0x00);
            WriteReg(vdc, VdcRegister.DR, 0x00); // also writes 1 byte at $0800
            // Set fill byte then fill a full page.
            vdc.Write(AddrReg, (byte)VdcRegister.DR);
            vdc.Write(DataReg, 0x5A);            // $0801 = 0x5A, address now $0802
            WriteReg(vdc, VdcRegister.WC, 0x00); // 256 bytes from $0802

            Assert.That(vdc.VideoRam[0x0802], Is.EqualTo(0x5A));
            Assert.That(vdc.VideoRam[0x0802 + 255], Is.EqualTo(0x5A));
        }

        // ── Renderer ──

        /// <summary>
        /// With a screen full of a solid glyph and a non-black foreground, the
        /// rendered framebuffer is non-black.
        /// </summary>
        [Test]
        public void RenderFrame_ProducesNonBlackOutput()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();

            // Program the display geometry so the VDC is actually DISPLAYING (a real VDC only drives a
            // screen once R1/R6 are set; an unprogrammed VDC now blanks instead of inventing an 80x25).
            WriteReg(vdc, VdcRegister.HD, 80);   // R1 = 80 displayed columns
            WriteReg(vdc, VdcRegister.VD, 25);   // R6 = 25 displayed rows
            WriteReg(vdc, VdcRegister.CTV, 7);   // R9 = 8 scan-lines per char (7 + 1)

            // Char base $2000 (CB bits 5-7 = $20), screen base $0000, fg white / bg blue.
            WriteReg(vdc, VdcRegister.CB, 0x20);
            WriteReg(vdc, VdcRegister.DS_HI, 0x00);
            WriteReg(vdc, VdcRegister.DS_LO, 0x00);
            WriteReg(vdc, VdcRegister.HSS, 0x00); // attribute mode off → use FG register colours
            WriteReg(vdc, VdcRegister.FG, 0xF2);  // fg = white (15), bg = blue (2)

            // Glyph 0 = solid block (all 16 def bytes 0xFF) at the char base.
            int charBase = (0x20 & 0xE0) << 8; // matches RenderFrame's decode → $2000
            WriteReg(vdc, VdcRegister.UA_HI, (byte)(charBase >> 8));
            WriteReg(vdc, VdcRegister.UA_LO, (byte)(charBase & 0xFF));
            vdc.Write(AddrReg, (byte)VdcRegister.DR);
            for (int i = 0; i < 16; i++)
            {
                vdc.Write(DataReg, 0xFF);
            }

            // Screen RAM is already all zeros → every cell is glyph 0.
            vdc.RenderFrame();

            uint[]? fb = vdc.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            uint white = VdcPalette.Colors[15];
            bool sawWhite = false;
            for (int i = 0; i < fb!.Length; i++)
            {
                if (fb[i] == white) { sawWhite = true; break; }
            }
            Assert.That(sawWhite, Is.True, "solid glyph should paint the foreground colour");
        }

        /// <summary>
        /// An unprogrammed VDC (no displayed columns/rows) must render a STABLE BLANK of the background
        /// colour, not an invented 80x25 screen painted from un-cleared VRAM. This is the fix for the
        /// C128 CP/M "blue noise" on the VDC when CP/M runs on the 40-column VIC and never sets the VDC up.
        /// </summary>
        [Test]
        public void RenderFrame_UnprogrammedVdc_BlanksToBackground_NotGarbage()
        {
            MOS8563 vdc = new MOS8563();
            vdc.Reset();   // R1 (HD) = R6 (VD) = 0 → not displaying; R26 (FG) = 0 → background index 0

            // Fill VRAM with garbage so the OLD invented-80x25 path would have painted noise.
            WriteReg(vdc, VdcRegister.UA_HI, 0x00);
            WriteReg(vdc, VdcRegister.UA_LO, 0x00);
            vdc.Write(AddrReg, (byte)VdcRegister.DR);
            for (int i = 0; i < 512; i++)
            {
                vdc.Write(DataReg, 0xAA);
            }

            vdc.RenderFrame();

            uint[]? fb = vdc.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            uint background = VdcPalette.Colors[0];
            bool allBackground = true;
            for (int i = 0; i < fb!.Length; i++)
            {
                if (fb[i] != background) { allBackground = false; break; }
            }
            Assert.That(allBackground, Is.True,
                "an unprogrammed VDC must blank to the background colour, not render VRAM garbage (the CP/M 'blue noise').");
        }

        /// <summary>The VDC advertises itself as a secondary display.</summary>
        [Test]
        public void Capabilities_IsSecondaryDisplay()
        {
            MOS8563 vdc = new MOS8563();
            Assert.That(vdc.Capabilities.Type, Is.EqualTo(DisplayType.Secondary));
            Assert.That(vdc.Capabilities.Width, Is.EqualTo(640));
            Assert.That(vdc.Capabilities.Height, Is.EqualTo(200));
        }
    }
}
