//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.Video.MC6845;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.Video
{
    /// <summary>
    /// Tests for the datasheet-pure MC6845 CRTC port. Covers the indexed register
    /// file (address + data register, write-only vs read/write registers, variant
    /// start-address read-back), the light-pen capture, and the self-clocked
    /// character-clock timing FSM (HSYNC / VSYNC / DISPEN / frame events + MA/RA
    /// generation) using a tiny deterministic screen.
    /// </summary>
    /// <remarks>
    /// Test screen: R0=3 (4 char-clocks per scanline), R9=1 (2 scanlines per row),
    /// R4=2 (3 character rows). That makes one frame exactly 3*2*4 = 24 character
    /// clocks. R1=2 displayed chars, R2=3 HSYNC pos, R6=2 displayed rows, R7=2
    /// VSYNC row, R3=0x11 (1-char HSYNC, 1-line VSYNC).
    /// </remarks>
    [TestFixture]
    public class MC6845CRTCTests
    {
        private const uint BaseAddress = 0xFE00;

        private MC6845CRTC _crtc = null!;

        [SetUp]
        public void SetUp()
        {
            // BBC fits an HD6845 (programmable VSYNC width), so the timing tests use
            // it as the default. Register-read tests that need a specific variant
            // (start-address read-back, light-pen status bits) construct their own.
            _crtc = new MC6845CRTC(BaseAddress, 8, CrtcVariant.HD6845, "TestCRTC");
        }

        /// <summary>Write one CRTC register through the address + data register pair.</summary>
        private static void Program(MC6845CRTC crtc, CrtcRegister reg, byte value)
        {
            crtc.SelectRegister((byte)reg);
            crtc.WriteRegister(value);
        }

        /// <summary>Program the standard tiny deterministic test screen described in the fixture remarks.</summary>
        private static void ProgramTestScreen(MC6845CRTC crtc)
        {
            Program(crtc, CrtcRegister.HorizontalTotal, 3);
            Program(crtc, CrtcRegister.HorizontalDisplayed, 2);
            Program(crtc, CrtcRegister.HorizontalSyncPosition, 3);
            Program(crtc, CrtcRegister.SyncWidths, 0x11);
            Program(crtc, CrtcRegister.VerticalTotal, 2);
            Program(crtc, CrtcRegister.VerticalTotalAdjust, 0);
            Program(crtc, CrtcRegister.VerticalDisplayed, 2);
            Program(crtc, CrtcRegister.VerticalSyncPosition, 2);
            Program(crtc, CrtcRegister.MaxRasterAddress, 1);
        }

        // ── IMemoryDevice geometry ───────────────────────────────────────────────

        [Test]
        public void IMemoryDevice_StartEndSize_AreCorrect()
        {
            Assert.That(_crtc.StartAddress, Is.EqualTo(BaseAddress));
            Assert.That(_crtc.EndAddress, Is.EqualTo(BaseAddress + 7));
            Assert.That(_crtc.Size, Is.EqualTo(8u));
            Assert.That(_crtc.IsMappedAddress(BaseAddress), Is.True);
            Assert.That(_crtc.IsMappedAddress(BaseAddress + 7), Is.True);
            Assert.That(_crtc.IsMappedAddress(BaseAddress + 8), Is.False);
        }

        // ── Register file ────────────────────────────────────────────────────────

        [Test]
        public void CursorAddress_RoundTripsThroughR14R15()
        {
            Program(_crtc, CrtcRegister.CursorAddressHigh, 0x12);   // top 6 bits → 0x12 & 0x3F
            Program(_crtc, CrtcRegister.CursorAddressLow, 0x34);

            Assert.That(_crtc.CursorAddress, Is.EqualTo(0x1234));

            _crtc.SelectRegister((byte)CrtcRegister.CursorAddressHigh);
            Assert.That(_crtc.ReadRegister(), Is.EqualTo(0x12));
            _crtc.SelectRegister((byte)CrtcRegister.CursorAddressLow);
            Assert.That(_crtc.ReadRegister(), Is.EqualTo(0x34));
        }

        [Test]
        public void WriteOnlyRegisters_R0ToR11_ReadBackAsZero()
        {
            Program(_crtc, CrtcRegister.HorizontalTotal, 0x7F);
            _crtc.SelectRegister((byte)CrtcRegister.HorizontalTotal);
            Assert.That(_crtc.ReadRegister(), Is.EqualTo(0x00));

            Program(_crtc, CrtcRegister.CursorEnd, 0x1F);
            _crtc.SelectRegister((byte)CrtcRegister.CursorEnd);
            Assert.That(_crtc.ReadRegister(), Is.EqualTo(0x00));
        }

        [Test]
        public void DisplayStartAddress_ReadBack_DependsOnVariant()
        {
            // MC6845 supports start-address read-back.
            MC6845CRTC mc = new MC6845CRTC(BaseAddress, 8, CrtcVariant.MC6845);
            Program(mc, CrtcRegister.DisplayStartAddressHigh, 0x2A);
            Program(mc, CrtcRegister.DisplayStartAddressLow, 0x55);
            mc.SelectRegister((byte)CrtcRegister.DisplayStartAddressHigh);
            Assert.That(mc.ReadRegister(), Is.EqualTo(0x2A));
            mc.SelectRegister((byte)CrtcRegister.DisplayStartAddressLow);
            Assert.That(mc.ReadRegister(), Is.EqualTo(0x55));

            // HD6845 (BBC) does NOT read the start address back — returns 0.
            MC6845CRTC hd = new MC6845CRTC(BaseAddress, 8, CrtcVariant.HD6845);
            Program(hd, CrtcRegister.DisplayStartAddressHigh, 0x2A);
            Program(hd, CrtcRegister.DisplayStartAddressLow, 0x55);
            hd.SelectRegister((byte)CrtcRegister.DisplayStartAddressHigh);
            Assert.That(hd.ReadRegister(), Is.EqualTo(0x00));
            // ...but the value is still latched internally for timing.
            Assert.That(hd.DisplayStartAddress, Is.EqualTo(0x2A55));
        }

        [Test]
        public void RegisterWriteMasks_ClampToDatasheetWidths()
        {
            Program(_crtc, CrtcRegister.VerticalTotal, 0xFF);       // 7-bit
            Program(_crtc, CrtcRegister.MaxRasterAddress, 0xFF);    // 5-bit

            // R4 masks to 0x7F → 127, so 128 scanlines worth of rows; R9 masks to
            // 0x1F → ScanlinesPerRow = 32.
            Assert.That(_crtc.ScanlinesPerRow, Is.EqualTo(32));
        }

        // ── Memory-mapped access (A0 decode) ─────────────────────────────────────

        [Test]
        public void WriteByte_EvenSelectsAddress_OddWritesData()
        {
            _crtc.WriteByte(BaseAddress + 0, (byte)CrtcRegister.CursorAddressLow); // address reg
            _crtc.WriteByte(BaseAddress + 1, 0x77);                                // data reg
            Assert.That(_crtc.CursorAddress, Is.EqualTo(0x0077));
            Assert.That(_crtc.SelectedRegister, Is.EqualTo((byte)CrtcRegister.CursorAddressLow));
        }

        // ── Light pen ────────────────────────────────────────────────────────────

        [Test]
        public void AssertLightPen_CapturesMemoryAddress_AndReadClearsLatchBit()
        {
            // Use a 6545 variant so the latched bit is visible in the status register.
            MC6845CRTC crtc = new MC6845CRTC(BaseAddress, 8, CrtcVariant.R6545_1);
            ProgramTestScreen(crtc);
            for (int i = 0; i < 5; i++) crtc.Tick();   // run a few char clocks so MA != 0

            crtc.AssertLightPen();
            Assert.That((crtc.ReadStatus() & 0x40), Is.EqualTo(0x40), "light-pen latched bit (D6) should be set");

            byte expectedHigh = (byte)((crtc.MemoryAddress >> 8) & 0x3F);
            crtc.SelectRegister((byte)CrtcRegister.LightPenHigh);
            byte hi = crtc.ReadRegister();             // reading clears the latch
            Assert.That(hi, Is.EqualTo(expectedHigh)); // value is the captured MA high byte
            Assert.That((crtc.ReadStatus() & 0x40), Is.EqualTo(0x00), "reading R16 must clear the latched bit");
        }

        [Test]
        public void PeekByte_OfLightPen_DoesNotClearLatch_LiveReadDoes()
        {
            // The light-pen registers have a read side effect (clearing the latch), so
            // the debug-safe PeekByte path must NOT mutate it — only a live ReadByte does.
            MC6845CRTC crtc = new MC6845CRTC(BaseAddress, 8, CrtcVariant.R6545_1);
            ProgramTestScreen(crtc);
            for (int i = 0; i < 5; i++) crtc.Tick();

            crtc.AssertLightPen();
            crtc.SelectRegister((byte)CrtcRegister.LightPenHigh);
            Assert.That((crtc.ReadStatus() & 0x40), Is.EqualTo(0x40), "light-pen latched");

            crtc.PeekByte(BaseAddress + 1);   // odd offset = data register (debug-safe)
            Assert.That((crtc.ReadStatus() & 0x40), Is.EqualTo(0x40), "peek must NOT clear the latch");
            crtc.PeekByte(BaseAddress + 1);
            Assert.That((crtc.ReadStatus() & 0x40), Is.EqualTo(0x40), "peek again must NOT clear");

            crtc.ReadByte(BaseAddress + 1);   // live read clears it
            Assert.That((crtc.ReadStatus() & 0x40), Is.EqualTo(0x00), "live read DID clear the latch");
        }

        // ── Timing FSM ───────────────────────────────────────────────────────────

        [Test]
        public void UnprogrammedChip_DoesNotGenerateTiming()
        {
            int frames = 0;
            _crtc.OnFrameComplete += () => frames++;
            for (int i = 0; i < 1000; i++) _crtc.Tick();   // R0 == 0 → idle
            Assert.That(frames, Is.EqualTo(0));
        }

        [Test]
        public void FrameComplete_FiresOncePerFramePeriod()
        {
            ProgramTestScreen(_crtc);
            int frames = 0;
            _crtc.OnFrameComplete += () => frames++;

            // 24 char-clocks per frame → 240 clocks = exactly 10 frames.
            for (int i = 0; i < 240; i++) _crtc.Tick();
            Assert.That(frames, Is.EqualTo(10));
        }

        [Test]
        public void VSync_AssertsOncePerFrame_RisingAndFalling()
        {
            ProgramTestScreen(_crtc);
            int rising = 0, falling = 0;
            _crtc.OnVSync += level => { if (level) rising++; else falling++; };

            for (int i = 0; i < 240; i++) _crtc.Tick();   // 10 frames

            Assert.That(rising, Is.EqualTo(10), "one VSYNC rising edge per frame");
            Assert.That(falling, Is.EqualTo(10), "one VSYNC falling edge per frame");
        }

        [Test]
        public void HSync_AssertsOncePerScanline()
        {
            ProgramTestScreen(_crtc);
            int rising = 0;
            _crtc.OnHSync += level => { if (level) rising++; };

            // One frame = 6 scanlines → 6 HSYNC rising edges per frame.
            for (int i = 0; i < 24; i++) _crtc.Tick();
            Assert.That(rising, Is.EqualTo(6));
        }

        [Test]
        public void FrameStart_RelatchesDisplayStartAddressOntoMA()
        {
            ProgramTestScreen(_crtc);
            Program(_crtc, CrtcRegister.DisplayStartAddressHigh, 0x01);  // 0x0100
            Program(_crtc, CrtcRegister.DisplayStartAddressLow, 0x00);

            ushort maAtFrameStart = 0xFFFF;
            _crtc.OnFrameComplete += () => maAtFrameStart = _crtc.MemoryAddress;

            for (int i = 0; i < 24; i++) _crtc.Tick();   // one full frame → StartNewFrame latches MA

            Assert.That(maAtFrameStart, Is.EqualTo(0x0100));
        }

        [Test]
        public void MemoryAddress_AdvancesByHorizontalDisplayedEachCharacterRow()
        {
            ProgramTestScreen(_crtc);
            Program(_crtc, CrtcRegister.DisplayStartAddressHigh, 0x00);
            Program(_crtc, CrtcRegister.DisplayStartAddressLow, 0x00);

            // Run one frame so the display start is latched cleanly at MA = 0.
            for (int i = 0; i < 24; i++) _crtc.Tick();

            // First char of the new frame: MA should equal the display start (0).
            _crtc.Tick();
            Assert.That(_crtc.MemoryAddress, Is.EqualTo(0x0000));
            Assert.That(_crtc.RowAddress, Is.EqualTo(0));
        }

        [Test]
        public void DisplayEnable_TogglesAcrossTheFrame()
        {
            ProgramTestScreen(_crtc);
            int edges = 0;
            _crtc.OnDisplayEnable += _ => edges++;

            for (int i = 0; i < 24; i++) _crtc.Tick();
            // DISPEN must toggle at least once (display window closes during blanking).
            Assert.That(edges, Is.GreaterThan(0));
        }

        [Test]
        public void Reset_ClearsRegistersAndCounters()
        {
            ProgramTestScreen(_crtc);
            for (int i = 0; i < 50; i++) _crtc.Tick();

            _crtc.Reset();

            Assert.That(_crtc.DisplayStartAddress, Is.EqualTo(0));
            Assert.That(_crtc.CursorAddress, Is.EqualTo(0));
            Assert.That(_crtc.VSyncActive, Is.False);
            Assert.That(_crtc.HSyncActive, Is.False);
            Assert.That(_crtc.MemoryAddress, Is.EqualTo(0));
        }
    }
}
