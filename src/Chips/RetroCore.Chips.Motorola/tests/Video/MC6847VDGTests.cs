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
    /// Smoke tests for the MC6847 VDG port. Verifies the chip integrates with
    /// the NuGet <c>DisplayChipBase</c> (framebuffer, capabilities, VSYNC /
    /// HSYNC events, <c>HasNewFrame</c> latch) and that external memory reads
    /// route through <see cref="MC6847VDG.OnReadMemory"/>.
    /// </summary>
    [TestFixture]
    [Category("Dragon32")]
    [Category("VDG")]
    public class MC6847VDGTests
    {
        private MC6847VDG _vdg = null!;

        [SetUp]
        public void SetUp()
        {
            _vdg = new MC6847VDG();
        }

        [Test]
        public void PowerOnCapabilities_Match256x192()
        {
            Assert.That(_vdg.Capabilities.Width, Is.EqualTo(256));
            Assert.That(_vdg.Capabilities.Height, Is.EqualTo(192));
            Assert.That(_vdg.Capabilities.RefreshRate, Is.EqualTo(50.0));
            Assert.That(_vdg.Capabilities.DisplayName, Is.EqualTo("MC6847 VDG"));
        }

        /// <summary>
        /// The reported size must describe the framebuffer in every SAM V mode, because a host copies Width times Height
        /// pixels out of it.
        /// </summary>
        /// <remarks>
        /// MC6847 data sheet: every mode fills the same 192-line by 256-dot active area. The chip renders every mode into
        /// its 256 by 192 buffer, so a mode such as SAM V = 6 must not report 128 by 96: the host then shows each 256-wide
        /// buffer line as two 128-wide rows, which cut the Dragon 32 Juxtaposition title picture into bands.
        /// </remarks>
        /// <param name="samV">
        /// The SAM V2-V0 value.
        /// </param>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        public void Capabilities_StayFramebufferSize_InEverySamMode(int samV)
        {
            _vdg.UpdateFromSam((byte)samV, 2);

            Assert.That(_vdg.Capabilities.Width, Is.EqualTo(256));
            Assert.That(_vdg.Capabilities.Height, Is.EqualTo(192));
            Assert.That(_vdg.DisplayMemory.Length, Is.EqualTo(_vdg.Capabilities.Width * _vdg.Capabilities.Height));
        }

        [Test]
        public void GetDisplayBuffer_ReturnsStableRgba8Surface()
        {
            uint[]? buffer = _vdg.GetDisplayBuffer();
            Assert.That(buffer, Is.Not.Null);
            Assert.That(buffer!.Length, Is.EqualTo(256 * 192));
            // After reset, every pixel is filled with Green (0x08FF08) + alpha (0xFF000000).
            Assert.That(buffer[0] & 0x00FFFFFFu, Is.EqualTo(0x08FF08u));
        }

        [Test]
        public void Tick_RaisesHsync_AfterEnoughCycles_PerLine()
        {
            int hsyncCount = 0;
            _vdg.OnHsync += _ => hsyncCount++;

            // 1 MHz / 50 Hz / 192 lines ≈ 104 cycles per line. Tick one line's worth.
            for (int i = 0; i < 110; i++) _vdg.Tick(1);

            Assert.That(hsyncCount, Is.GreaterThanOrEqualTo(1), "HSYNC must fire at least once per scanline-worth of cycles.");
        }

        [Test]
        public void Tick_RaisesVsync_AfterEnoughCycles_PerFrame()
        {
            int vsyncCount = 0;
            _vdg.OnVsync += _ => vsyncCount++;

            // Full frame = 192 lines × ~104 cycles = ~20000 cycles. Give headroom.
            for (int i = 0; i < 25000; i++) _vdg.Tick(1);

            Assert.That(vsyncCount, Is.GreaterThanOrEqualTo(1), "VSYNC must fire at least once per ~20000-cycle frame.");
        }

        [Test]
        public void Tick_SetsHasNewFrame_WhenFrameCompletes()
        {
            // Consume any stale latch state.
            _ = _vdg.HasNewFrame;

            for (int i = 0; i < 25000; i++) _vdg.Tick(1);

            Assert.That(_vdg.HasNewFrame, Is.True, "HasNewFrame latch must be set by VSYNC so the UI polls a fresh frame.");
        }

        [Test]
        public void OnReadMemory_FiresDuringRender_WithSamDirectedAddresses()
        {
            // In alphanumeric mode the VDG reads 32 × 16 = 512 character cells
            // from the SAM-directed video RAM base (F=2 → 0x0400). Push one
            // full frame through and verify external-memory reads landed there.
            int readCount = 0;
            ushort firstAddress = 0xFFFF;
            _vdg.OnReadMemory += (ushort addr, ref byte value) =>
            {
                if (readCount == 0) firstAddress = addr;
                readCount++;
                value = 0x20; // ASCII space — placeholder tile data.
            };

            // Default SAM sets video_ram_offset = 2 → base address = 2 × 512 = 0x400.
            for (int i = 0; i < 25000; i++) _vdg.Tick(1);

            Assert.That(readCount, Is.GreaterThan(0), "VDG must read video RAM during frame render.");
            Assert.That(firstAddress, Is.GreaterThanOrEqualTo(0x0400), "First fetch address should be at/after the SAM default video base ($0400).");
        }

        [Test]
        public void UpdateFromSam_AppliesVideoOffset_AffectingNextFrame()
        {
            // Move display base from 0x0400 (offset=2) to 0x0800 (offset=4)
            _vdg.UpdateFromSam(vdgMode: 0, vdgDisplayOffset: 4);

            ushort lowestAddress = 0xFFFF;
            _vdg.OnReadMemory += (ushort addr, ref byte value) =>
            {
                if (addr < lowestAddress) lowestAddress = addr;
                value = 0x00;
            };

            for (int i = 0; i < 25000; i++) _vdg.Tick(1);

            Assert.That(lowestAddress, Is.GreaterThanOrEqualTo(0x0800), "After SAM offset=4 the VDG should fetch from $0800 upward.");
        }

        [Test]
        public void UpdateFromPia_UpdatesVideoModeBits()
        {
            // Switch to graphics mode via PIA bit 4 (!A/G) and mode bits.
            // Bit 4 = 1 selects graphics; bits 1-3 select G1R (0x02).
            _vdg.UpdateFromPia(0x10 | 0x02);

            // Should not throw — mode decoder just shifts into graphics path.
            for (int i = 0; i < 25000; i++) _vdg.Tick(1);

            // VSYNC still fires — graphics mode doesn't break frame timing.
            int vsyncCount = 0;
            _vdg.OnVsync += _ => vsyncCount++;
            for (int i = 0; i < 25000; i++) _vdg.Tick(1);
            Assert.That(vsyncCount, Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void Reset_ClearsFrameCounters()
        {
            for (int i = 0; i < 50000; i++) _vdg.Tick(1);
            Assert.That(_vdg.GetDisplayStatistics().FrameCount, Is.GreaterThan(0));

            _vdg.Reset();

            Assert.That(_vdg.GetDisplayStatistics().FrameCount, Is.EqualTo(0), "Reset must zero the frame counter.");
        }

        [Test]
        public void IMemoryDevice_NoopReadsReturnZero_AndWritesDoNothing()
        {
            // MC6847 has no registers — the chip is memory-mapped with length 0
            // purely to satisfy the interface. Reads return 0, writes are ignored.
            Assert.That(_vdg.ReadByte(0), Is.EqualTo(0));
            _vdg.WriteByte(0, 0xFF);
            Assert.That(_vdg.ReadByte(0), Is.EqualTo(0));
        }

        /// <summary>
        /// The text screen reads the 512 bytes at the SAM display address as the internal
        /// character set: 01h is A, 41h (inverse) is A as well, 30h is 0, a semigraphics byte is
        /// '?'. In a graphics mode there is no text.
        /// </summary>
        [Test]
        public void ReadTextScreen_DecodesTheInternalCharacterSet()
        {
            byte[] ram = new byte[0x10000];
            for (int i = 0; i < 512; i++) ram[0x0800 + i] = 0x60;   // inverse space, as BASIC clears
            ram[0x0800] = 0x01;
            ram[0x0801] = 0x41;
            ram[0x0802] = 0x30;
            ram[0x0803] = 0x8F;
            ram[0x0800 + 32 * 15 + 31] = 0x1A;
            _vdg.OnReadMemory += (ushort addr, ref byte value) => value = ram[addr];
            _vdg.UpdateFromSam(vdgMode: 0, vdgDisplayOffset: 4);

            string[] rows = _vdg.ReadTextScreen();
            Assert.That(rows.Length, Is.EqualTo(16));
            Assert.That(rows[0], Is.EqualTo("AA0?" + new string(' ', 28)));
            Assert.That(rows[15][31], Is.EqualTo('Z'));

            _vdg.UpdateFromPia(0x10);
            Assert.That(_vdg.ReadTextScreen(), Is.Empty, "graphics: no text");
        }
    }
}
