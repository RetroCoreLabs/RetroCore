//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Verifies SunBwTwo's Path C composition:
    /// <list type="bullet">
    ///   <item><description><c>SunBwTwo</c> itself is the CSR/P4 register window (<see cref="IMemoryDevice"/>).</description></item>
    ///   <item><description><c>SunBwTwo.Vram</c> is a separate 128 KB <see cref="IMemoryDevice"/>.</description></item>
    ///   <item><description><c>SunBwTwo.MonitorSense</c> is a third <see cref="IMemoryDevice"/> on P4 variants only.</description></item>
    ///   <item><description>One <c>Tick()</c> call = one VSYNC (no countdown), drives <see cref="IDisplayChip.HasNewFrame"/> + <c>OnVsync</c> + interrupt.</description></item>
    /// </list>
    /// </summary>
    [TestFixture]
    public class SunBwTwoTests
    {
        // ── Path C: register window IS the chip ──────────────────────────

        [Test]
        public void Construction_P4_RegisterWindowIs4Bytes()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.P4);
            bwtwo.SetRegisterBaseAddress(0xFF300000);
            Assert.That(bwtwo.Size, Is.EqualTo(4u));
            Assert.That(bwtwo.StartAddress, Is.EqualTo(0xFF300000u));
            Assert.That(bwtwo.EndAddress, Is.EqualTo(0xFF300003u));
        }

        // The values are those the bwtwo driver in the SPARCstation IPC's boot PROM writes: 0x60
        // (timing and video on) to register 0x10, and the monitor sense in bits 6:4 of 0x11.
        [Test]
        public void SBus_VideoIsOff_UntilTheMasterControlRegisterTurnsItOn()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.SBus);
            bwtwo.Reset();
            Assert.That(bwtwo.VideoEnabled, Is.False);
            Assert.That(bwtwo.GetDisplayBuffer()![0], Is.EqualTo(0xFF00_0000u));

            bwtwo.WriteByte(0x10, 0x60);
            Assert.That(bwtwo.VideoEnabled, Is.True);
            Assert.That(bwtwo.ReadByte(0x10), Is.EqualTo((byte)0x60));
            Assert.That(bwtwo.GetDisplayBuffer()![0], Is.EqualTo(0xFFFF_FFFFu), "a 0 bit is white");

            bwtwo.Reset();
            Assert.That(bwtwo.VideoEnabled, Is.False);
            Assert.That(bwtwo.ReadByte(0x10), Is.Zero);
        }

        [Test]
        public void SBus_StatusRegister_GivesTheMonitorSense_AndClearsTheInterruptWhenWritten()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.SBus);
            bool line = false;
            bwtwo.OnIRQ += state => line = state;
            Assert.That((bwtwo.ReadByte(0x11) >> 4) & 7, Is.EqualTo(3));

            bwtwo.Tick();
            Assert.That(line, Is.False, "not enabled");
            bwtwo.WriteByte(0x10, 0xE0);
            bwtwo.Tick();
            Assert.That(line, Is.True);
            Assert.That(bwtwo.ReadByte(0x11) & 0x80, Is.EqualTo(0x80));

            bwtwo.WriteByte(0x11, 0);
            Assert.That(line, Is.False);
            Assert.That(bwtwo.ReadByte(0x11) & 0x80, Is.Zero);
        }

        [Test]
        public void SBus_ThePlaceOfTheRamdac_IsEmpty()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.SBus);
            bwtwo.WriteByte(0x00, 0x12);
            Assert.That(bwtwo.ReadByte(0x00), Is.EqualTo((byte)0xFF));
            Assert.That(bwtwo.Size, Is.EqualTo(0x20u));
        }

        [Test]
        public void Construction_Multibus_RegisterWindowIs256BytesMirror()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.Multibus);
            bwtwo.SetRegisterBaseAddress(0x781800);
            Assert.That(bwtwo.Size, Is.EqualTo(0x100u));
            Assert.That(bwtwo.IsMappedAddress(0x781800), Is.True);
            Assert.That(bwtwo.IsMappedAddress(0x7818FF), Is.True);
            Assert.That(bwtwo.IsMappedAddress(0x781900), Is.False);
        }

        [Test]
        public void Construction_Onboard_HasZeroSizeRegisterWindow()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.Onboard);
            bwtwo.SetRegisterBaseAddress(0);
            Assert.That(bwtwo.Size, Is.EqualTo(0u),
                "Onboard variant has no CSR — register window is size 0; machine doesn't install it");
            Assert.That(bwtwo.IsMappedAddress(0), Is.False);
        }

        [Test]
        public void Vram_AlwaysExposed_Is128KB()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            Assert.That(bwtwo.Vram, Is.Not.Null);
            Assert.That(bwtwo.Vram.Size, Is.EqualTo(128u * 1024));
        }

        [Test]
        public void MonitorSense_OnlyOnP4Variant()
        {
            Assert.That(new SunBwTwo(SunBwTwo.BwTwoType.Multibus).MonitorSense, Is.Null);
            Assert.That(new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard).MonitorSense, Is.Null);
            Assert.That(new SunBwTwo(SunBwTwo.BwTwoType.Onboard).MonitorSense, Is.Null);
            Assert.That(new SunBwTwo(SunBwTwo.BwTwoType.P4).MonitorSense, Is.Not.Null);
        }

        // ── P4 register read/write ───────────────────────────────────────

        [Test]
        public void P4Register_InitialValue_HasIdSizeAndVideoEnable()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.P4);
            bwtwo.SetRegisterBaseAddress(0xFF300000);

            // Big-endian byte order: offset 0 = high byte (bits 31:24)
            byte hi = bwtwo.ReadByte(0xFF300000);
            byte loByte = bwtwo.ReadByte(0xFF300003);

            // Initial = P4_ID_BWTWO (0x00) | SIZE_1152x900 (0x01 in bits 27:24) | VIDEO_ENABLE (0x20 in bits 5:0)
            // → 0x01000020
            // Hi byte = 0x01; lo byte = 0x20.
            Assert.That(hi, Is.EqualTo((byte)0x01));
            Assert.That(loByte, Is.EqualTo((byte)0x20));
        }

        [Test]
        public void P4Register_VideoEnableBit_ToggleableViaWrite()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.P4);
            bwtwo.SetRegisterBaseAddress(0xFF300000);

            // Clear bit 5 (video enable) by writing 0 to the low byte.
            // We need to preserve other writable bits — write 0x00 to the low byte clears VIDEO_ENABLE.
            bwtwo.WriteByte(0xFF300003, 0x00);

            Assert.That(bwtwo.VideoEnabled, Is.False);
        }

        [Test]
        public void P4Register_IdBits_ReadOnly()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.P4, SunBwTwo.P4_ID_BWTWO);
            bwtwo.SetRegisterBaseAddress(0xFF300000);

            // Try to overwrite ID with CGSIX value via high byte.
            bwtwo.WriteByte(0xFF300000, 0x60);

            // High byte should still report BWTWO ID (0x00) — bits 31:28 are read-only.
            byte hi = bwtwo.ReadByte(0xFF300000);
            Assert.That(hi & 0xF0, Is.EqualTo(0x00), "P4 ID bits 31:28 must be read-only");
        }

        // ── CSR (Multibus/OldOnboard) ─────────────────────────────────────

        [Test]
        public void CsrRegister_VideoEnableBit_ToggleableViaWrite()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            bwtwo.SetRegisterBaseAddress(0x780000);

            // CSR is 16-bit big-endian — bit 15 = VIDEO_ENABLE.
            // Write 0x80 to even offset (high byte) to set bit 15.
            bwtwo.WriteByte(0x780000, 0x80);

            Assert.That(bwtwo.VideoEnabled, Is.True);

            // Clear it.
            bwtwo.WriteByte(0x780000, 0x00);
            Assert.That(bwtwo.VideoEnabled, Is.False);
        }

        [Test]
        public void CsrRegister_MirrorsAcross256ByteWindow()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            bwtwo.SetRegisterBaseAddress(0x780000);

            // Write VIDEO_ENABLE at base offset 0.
            bwtwo.WriteByte(0x780000, 0x80);

            // Read at offset 0x80 — should mirror because CSR mirrors across 256 bytes.
            byte mirrored = bwtwo.ReadByte(0x780080);
            Assert.That(mirrored, Is.EqualTo((byte)0x80));
        }

        // ── Onboard variant ─────────────────────────────────────────────

        [Test]
        public void OnboardVariant_HasNoRegisterAccess()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.Onboard);
            bwtwo.SetRegisterBaseAddress(0);
            // Onboard has no CSR — Size is 0 so machine doesn't install it.
            // Reading via the register window directly (test only) returns open-bus.
            Assert.That(bwtwo.ReadByte(0), Is.EqualTo((byte)0xFF));
            // Writes are ignored.
            bwtwo.WriteByte(0, 0xAA);
            Assert.That(bwtwo.VideoEnabled, Is.False, "Onboard cannot enable video via CSR; needs external SetVideoEnabled");
        }

        // ── VRAM Path C — separately installable ────────────────────────

        [Test]
        public void Vram_WriteRead_RoundTrip()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            // Machine sets VRAM base via an internal setter — we use the IMemoryDevice surface
            // here directly for tests (the machine would call AttachMemoryDevice after
            // configuring the base).
            bwtwo.SetVramBaseAddress(0x000000u);

            bwtwo.Vram.WriteByte(0, 0xAA);
            bwtwo.Vram.WriteByte(0x1FFFFu, 0x55);

            Assert.That(bwtwo.Vram.ReadByte(0), Is.EqualTo((byte)0xAA));
            Assert.That(bwtwo.Vram.ReadByte(0x1FFFFu), Is.EqualTo((byte)0x55));
        }

        // ── Monitor sense — P4 only ─────────────────────────────────────

        [Test]
        public void MonitorSense_AlwaysReturns0x80()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.P4);
            bwtwo.SetMonitorSenseBaseAddress(0xFF1C0000u);

            for (uint i = 0; i < 4; i++)
            {
                Assert.That(bwtwo.MonitorSense!.ReadByte(0xFF1C0000u + i), Is.EqualTo((byte)0x80));
            }
        }

        [Test]
        public void MonitorSense_WriteIgnored()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.P4);
            bwtwo.SetMonitorSenseBaseAddress(0xFF1C0000u);

            bwtwo.MonitorSense!.WriteByte(0xFF1C0000u, 0x00);
            Assert.That(bwtwo.MonitorSense.ReadByte(0xFF1C0000u), Is.EqualTo((byte)0x80),
                "monitor sense is read-only");
        }

        // ── Scheduling: Tick() = one VSYNC ──────────────────────────────

        [Test]
        public void Tick_SetsHasNewFrame()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            Assert.That(((IDisplayChip)bwtwo).HasNewFrame, Is.False);
            bwtwo.Tick();
            Assert.That(((IDisplayChip)bwtwo).HasNewFrame, Is.True, "Tick must set HasNewFrame");
        }

        [Test]
        public void HasNewFrame_ClearsOnRead()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            bwtwo.Tick();
            _ = ((IDisplayChip)bwtwo).HasNewFrame;
            Assert.That(((IDisplayChip)bwtwo).HasNewFrame, Is.False,
                "second read after Tick must return false (clear-on-read semantics required by IDisplayChip)");
        }

        [Test]
        public void Tick_FiresOnVsyncEvent()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            int vsyncCalls = 0;
            bwtwo.OnVsync += _ => vsyncCalls++;
            bwtwo.Tick();
            bwtwo.Tick();
            bwtwo.Tick();
            Assert.That(vsyncCalls, Is.EqualTo(3));
        }

        [Test]
        public void Tick_NoCountdown_OneCallIsOneFrame()
        {
            // Sanity: a single Tick triggers a frame. Legacy needed VSYNC_CYCLES
            // (20000) calls because the scheduler ticked every CPU cycle. Path C
            // scheduler ticks at the chip's nominal frequency (66 Hz for bwtwo).
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            bwtwo.Tick();
            Assert.That(((IDisplayChip)bwtwo).HasNewFrame, Is.True);
        }

        [Test]
        public void Tick_RaisesInterruptWhenEnabled_Multibus()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.Multibus);
            bwtwo.SetRegisterBaseAddress(0x781800);

            int irqAssertions = 0;
            bwtwo.OnIRQ += state => { if (state) irqAssertions++; };

            // Enable VSYNC interrupt — CSR bit 13.
            // CSR is big-endian 16-bit: bit 13 lives in high byte (offset 0).
            // CSR_INT_ENABLE = 0x2000 → high byte = 0x20.
            bwtwo.WriteByte(0x781800, 0x20);

            bwtwo.Tick();

            Assert.That(irqAssertions, Is.GreaterThanOrEqualTo(1),
                "VSYNC with int-enable must raise OnIRQ");
        }

        [Test]
        public void Tick_DoesNotRaiseInterrupt_WhenChipDisabled()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.Multibus);
            bwtwo.SetRegisterBaseAddress(0x781800);
            bwtwo.IsEnabled = false;

            int vsyncCalls = 0;
            bwtwo.OnVsync += _ => vsyncCalls++;

            bwtwo.Tick();

            Assert.That(vsyncCalls, Is.EqualTo(0),
                "Tick on a disabled chip must be a no-op");
            Assert.That(((IDisplayChip)bwtwo).HasNewFrame, Is.False);
        }

        // ── Rendering: GetDisplayBuffer / GetDisplayBufferSpan ──────────

        [Test]
        public void GetDisplayBuffer_VideoDisabled_ReturnsBlackBuffer()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            bwtwo.SetVideoEnabled(false);

            uint[]? buf = ((IDisplayChip)bwtwo).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            Assert.That(buf!.Length, Is.EqualTo(1152 * 900));
            Assert.That(buf[0], Is.EqualTo(0xFF000000u));   // black
            Assert.That(buf[buf.Length - 1], Is.EqualTo(0xFF000000u));
        }

        [Test]
        public void GetDisplayBuffer_VideoEnabled_RendersVramAsArgb()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.P4);
            bwtwo.SetVramBaseAddress(0u);

            // Write a single byte 0b1010_1010 at VRAM offset 0 (top-left 8 pixels).
            bwtwo.Vram.WriteByte(0, 0b10101010);

            uint[]? buf = ((IDisplayChip)bwtwo).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);

            // Sun convention: bit=1 → background (black 0xFF000000), bit=0 → foreground (white 0xFFFFFFFF).
            // Bits 7..0 → pixels 0..7. Byte 0b1010_1010 = bits 7,5,3,1 are 1 (black), 6,4,2,0 are 0 (white).
            Assert.That(buf![0], Is.EqualTo(0xFF000000u), "pixel 0 (bit 7) = 1 → black");
            Assert.That(buf[1], Is.EqualTo(0xFFFFFFFFu), "pixel 1 (bit 6) = 0 → white");
            Assert.That(buf[2], Is.EqualTo(0xFF000000u), "pixel 2 (bit 5) = 1 → black");
        }

        [Test]
        public void GetDisplayBufferSpan_ReturnsSameDataAsArray()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            uint[]? arr = ((IDisplayChip)bwtwo).GetDisplayBuffer();
            System.ReadOnlySpan<uint> span = bwtwo.GetDisplayBufferSpan();
            Assert.That(span.Length, Is.EqualTo(arr!.Length));
            Assert.That(span[0], Is.EqualTo(arr[0]));
        }

        // ── DisplayCapabilities surface — generic UI integration ────────

        [Test]
        public void Capabilities_ReportsResolutionAndRefreshRate()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            DisplayCapabilities caps = ((IDisplayChip)bwtwo).Capabilities;
            Assert.That(caps.Width, Is.EqualTo(1152));
            Assert.That(caps.Height, Is.EqualTo(900));
            Assert.That(caps.RefreshRate, Is.EqualTo(66.0));
            Assert.That(caps.ColorDepth, Is.EqualTo(1));
            Assert.That(caps.RenderingMode, Is.EqualTo(DisplayRenderingMode.Frame));
        }

        [Test]
        public void GetDisplayStatistics_IncrementsFrameCount()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            bwtwo.Tick();
            bwtwo.Tick();
            bwtwo.Tick();

            DisplayStatistics stats = ((IDisplayChip)bwtwo).GetDisplayStatistics();
            Assert.That(stats.FrameCount, Is.EqualTo(3));
            Assert.That(stats.CurrentFPS, Is.EqualTo(66.0));
        }

        // ── Reset ───────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsVramAndState()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            bwtwo.SetVramBaseAddress(0u);
            bwtwo.Vram.WriteByte(0, 0xAA);
            bwtwo.Tick(); // sets HasNewFrame

            bwtwo.Reset();

            Assert.That(bwtwo.Vram.ReadByte(0), Is.EqualTo((byte)0x00), "Reset clears VRAM");
            Assert.That(((IDisplayChip)bwtwo).HasNewFrame, Is.False, "Reset clears HasNewFrame");
        }

        // ── HSYNC is declared but intentionally never fires ─────────────

        [Test]
        public void OnHsync_NeverFires_OnAnyNumberOfTicks()
        {
            SunBwTwo bwtwo = new SunBwTwo(SunBwTwo.BwTwoType.OldOnboard);
            int hsyncCount = 0;
            bwtwo.OnHsync += _ => hsyncCount++;
            for (int i = 0; i < 100; i++) bwtwo.Tick();
            Assert.That(hsyncCount, Is.EqualTo(0),
                "Sun framebuffers are DMA-based; HSYNC never fires (declared for interface uniformity only)");
        }
    }
}
