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
    /// Verifies SunCgFour's Path C composition, P4 type byte (0x41), Bt458
    /// palette protocol, the plane→colormap pixel pipeline, and the
    /// Sun-3 absolute-address layout that the legacy CG4 address fix locked in.
    /// </summary>
    [TestFixture]
    public class SunCgFourTests
    {
        // Sun-3 canonical addresses per memory `sun3_cg4_address_fix` and DOCS/Sun_Display_Memory_Map.md
        private const uint REG_BASE = 0xFF200000u;     // Bt458 RAMDAC
        private const uint P4_ADDR = 0xFF300000u;      // base + 0x100000
        private const uint OVERLAY_BASE = 0xFF400000u; // base + 0x200000
        private const uint ENABLE_BASE = 0xFF600000u;  // base + 0x400000
        private const uint COLOR_BASE = 0xFF800000u;   // base + 0x600000

        private static SunCgFour Make()
        {
            SunCgFour chip = new SunCgFour();
            chip.SetRegisterBaseAddress(REG_BASE);
            chip.SetOverlayBaseAddress(OVERLAY_BASE);
            chip.SetEnableBaseAddress(ENABLE_BASE);
            chip.SetColorBaseAddress(COLOR_BASE);
            return chip;
        }

        // ── Path C: four IMemoryDevice surfaces ───────────────────────

        [Test]
        public void Construction_RegisterWindowSpansP4Page()
        {
            SunCgFour chip = Make();
            Assert.That(chip.StartAddress, Is.EqualTo(REG_BASE));
            Assert.That(chip.Size, Is.EqualTo(0x102000u));
        }

        [Test]
        public void Construction_PixelPlanesExposedSeparately()
        {
            SunCgFour chip = Make();
            Assert.That(chip.Overlay.Size, Is.EqualTo(128u * 1024));
            Assert.That(chip.Enable.Size, Is.EqualTo(128u * 1024));
            Assert.That(chip.Color.Size, Is.EqualTo(1152u * 900u));
        }

        [Test]
        public void Construction_PlaneAddressesMatchSunOsCg4Reg()
        {
            // Verifies the address fix recorded in memory `sun3_cg4_address_fix`:
            // SunOS cg4reg.h CG4B_ADDR_OVERLAY / _ENABLE / _COLOR match these absolutes.
            SunCgFour chip = Make();
            Assert.That(chip.Overlay.StartAddress, Is.EqualTo(0xFF400000u));
            Assert.That(chip.Enable.StartAddress, Is.EqualTo(0xFF600000u));
            Assert.That(chip.Color.StartAddress, Is.EqualTo(0xFF800000u));
        }

        // ── IsMappedAddress boundaries ────────────────────────────────

        [Test]
        public void IsMappedAddress_RegisterWindow_Bounds()
        {
            SunCgFour chip = Make();
            Assert.That(chip.IsMappedAddress(REG_BASE), Is.True);
            Assert.That(chip.IsMappedAddress(P4_ADDR + 3), Is.True);
            Assert.That(chip.IsMappedAddress(P4_ADDR + 0x2000), Is.False);
            Assert.That(chip.IsMappedAddress(REG_BASE - 1), Is.False);
        }

        [Test]
        public void IsMappedAddress_Planes_Bounds()
        {
            SunCgFour chip = Make();
            Assert.That(chip.Overlay.IsMappedAddress(OVERLAY_BASE), Is.True);
            Assert.That(chip.Overlay.IsMappedAddress(OVERLAY_BASE + 128 * 1024 - 1), Is.True);
            Assert.That(chip.Overlay.IsMappedAddress(OVERLAY_BASE + 128 * 1024), Is.False);

            Assert.That(chip.Color.IsMappedAddress(COLOR_BASE + 1152u * 900u - 1), Is.True);
            Assert.That(chip.Color.IsMappedAddress(COLOR_BASE + 1152u * 900u), Is.False);
        }

        // ── P4 register decode ────────────────────────────────────────

        [Test]
        public void P4Register_TypeByte_ReportsColor8P1Plus1152x900()
        {
            SunCgFour chip = Make();
            byte typeByte = chip.ReadByte(P4_ADDR + 0);
            Assert.That(typeByte, Is.EqualTo((byte)(SunCgFour.P4_ID_COLOR8P1 | SunCgFour.P4_ID_1152X900)));
            Assert.That(typeByte, Is.EqualTo((byte)0x41), "PROM/SunOS expects exactly 0x41 to recognize CG4 Type B");
        }

        [Test]
        public void P4Register_ControlByte_RoundTripsWriteable()
        {
            SunCgFour chip = Make();
            chip.WriteByte(P4_ADDR + 3, 0xAB);
            Assert.That(chip.P4ControlByte, Is.EqualTo((byte)0xAB));
            Assert.That(chip.ReadByte(P4_ADDR + 3), Is.EqualTo((byte)0xAB));
        }

        // ── Bt458 RAMDAC palette load + readback ──────────────────────

        [Test]
        public void Bt458_Palette_WriteRead_CyclesRgb()
        {
            SunCgFour chip = Make();
            chip.WriteByte(REG_BASE + 0x00, 0x00);            // address pointer = 0
            chip.WriteByte(REG_BASE + 0x04, 0x11);
            chip.WriteByte(REG_BASE + 0x04, 0x22);
            chip.WriteByte(REG_BASE + 0x04, 0x33);
            chip.WriteByte(REG_BASE + 0x00, 0x00);            // reset pointer
            Assert.That(chip.ReadByte(REG_BASE + 0x04), Is.EqualTo((byte)0x11));
            Assert.That(chip.ReadByte(REG_BASE + 0x04), Is.EqualTo((byte)0x22));
            Assert.That(chip.ReadByte(REG_BASE + 0x04), Is.EqualTo((byte)0x33));
        }

        [Test]
        public void Bt458_AddressPointer_RoundTrip()
        {
            SunCgFour chip = Make();
            chip.WriteByte(REG_BASE + 0x00, 0x77);
            Assert.That(chip.ReadByte(REG_BASE + 0x00), Is.EqualTo((byte)0x77));
        }

        [Test]
        public void Bt458_AddressAutoIncrement_AfterFullRgbWrite()
        {
            SunCgFour chip = Make();
            chip.WriteByte(REG_BASE + 0x00, 0x09);
            chip.WriteByte(REG_BASE + 0x04, 0x10);
            chip.WriteByte(REG_BASE + 0x04, 0x20);
            chip.WriteByte(REG_BASE + 0x04, 0x30);
            Assert.That(chip.ReadByte(REG_BASE + 0x00), Is.EqualTo((byte)0x0A));
        }

        // ── Plane round-trip ──────────────────────────────────────────

        [Test]
        public void Overlay_WriteRead_RoundTrip()
        {
            SunCgFour chip = Make();
            chip.Overlay.WriteByte(OVERLAY_BASE + 100, 0xCC);
            Assert.That(chip.Overlay.ReadByte(OVERLAY_BASE + 100), Is.EqualTo((byte)0xCC));
        }

        [Test]
        public void Enable_WriteRead_RoundTrip()
        {
            SunCgFour chip = Make();
            chip.Enable.WriteByte(ENABLE_BASE, 0xFF);
            Assert.That(chip.Enable.ReadByte(ENABLE_BASE), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Color_WriteRead_RoundTrip()
        {
            SunCgFour chip = Make();
            chip.Color.WriteByte(COLOR_BASE + 1152u * 900u - 1, 0xA5);
            Assert.That(chip.Color.ReadByte(COLOR_BASE + 1152u * 900u - 1), Is.EqualTo((byte)0xA5));
        }

        // ── Tick / VSYNC ──────────────────────────────────────────────

        [Test]
        public void Tick_SetsHasNewFrameAndFiresVsync()
        {
            SunCgFour chip = Make();
            int vsync = 0;
            chip.OnVsync += _ => vsync++;
            chip.Tick();
            Assert.That(((IDisplayChip)chip).HasNewFrame, Is.True);
            Assert.That(vsync, Is.EqualTo(1));
        }

        [Test]
        public void Tick_DisabledChip_IsNoop()
        {
            SunCgFour chip = Make();
            chip.IsEnabled = false;
            int vsync = 0;
            chip.OnVsync += _ => vsync++;
            chip.Tick();
            Assert.That(vsync, Is.EqualTo(0));
        }

        [Test]
        public void Tick_RaisesIrq_WhenP4InteEnabled()
        {
            SunCgFour chip = Make();
            int irq = 0;
            chip.OnIRQ += s => { if (s) irq++; };
            // Set INTEN (bit 1, value 0x02) in P4 low byte.
            chip.WriteByte(P4_ADDR + 3, 0x02);
            chip.Tick();
            Assert.That(irq, Is.GreaterThanOrEqualTo(1));
        }

        // ── P4 interrupt, per SunOS sundev/p4reg.h ────────────────────
        // INT (read bit 2) is the detect latch set at every vertical retrace;
        // INTCLR (write bit 2) clears it; INTEN (bit 1) gates it to the CPU.

        [Test]
        public void Retrace_SetsIntDetect_WithTheInterruptOff()
        {
            SunCgFour chip = Make();
            bool line = false;
            chip.OnIRQ += s => line = s;
            chip.WriteByte(P4_ADDR + 3, 0x20);            // VIDEO, INTEN off
            chip.Tick();
            Assert.That(chip.ReadByte(P4_ADDR + 3) & 0x04, Is.EqualTo(0x04), "INT reads set after a retrace");
            Assert.That(line, Is.False, "with INTEN off the CPU must not be interrupted");
        }

        [Test]
        public void IntClr_ClearsTheLatch_AndDropsTheLine()
        {
            SunCgFour chip = Make();
            bool line = false;
            chip.OnIRQ += s => line = s;
            chip.WriteByte(P4_ADDR + 3, 0x22);            // VIDEO | INTEN
            chip.Tick();
            Assert.That(line, Is.True);

            chip.WriteByte(P4_ADDR + 3, 0x26);            // VIDEO | INTCLR | INTEN
            Assert.That(line, Is.False, "INTCLR must drop the line");
            Assert.That(chip.ReadByte(P4_ADDR + 3), Is.EqualTo((byte)0x22), "INT reads clear; INTCLR is not stored");
        }

        [Test]
        public void IntenOff_DropsTheLine_ButKeepsTheLatch()
        {
            SunCgFour chip = Make();
            bool line = false;
            chip.OnIRQ += s => line = s;
            chip.WriteByte(P4_ADDR + 3, 0x22);
            chip.Tick();
            chip.WriteByte(P4_ADDR + 3, 0x20);            // INTEN off, no INTCLR
            Assert.That(line, Is.False);
            Assert.That(chip.ReadByte(P4_ADDR + 3) & 0x04, Is.EqualTo(0x04));
        }

        /// <summary>
        /// The SunOS enable sequence: an old retrace is cleared by the INTCLR written with INTEN,
        /// so the CPU is interrupted at the NEXT retrace, not at once.
        /// </summary>
        [Test]
        public void EnableWithIntClr_InterruptsAtTheNextRetrace()
        {
            SunCgFour chip = Make();
            bool line = false;
            chip.OnIRQ += s => line = s;
            chip.Tick();                                  // a retrace while disabled
            chip.WriteByte(P4_ADDR + 3, 0x26);            // VIDEO | INTCLR | INTEN
            Assert.That(line, Is.False, "no interrupt straight after enabling");
            chip.Tick();
            Assert.That(line, Is.True, "interrupt at the next retrace");
        }

        // ── Framebuffer pixel test: VRAM + palette → ARGB ─────────────

        [Test]
        public void GetDisplayBuffer_ColorPlane_RendersThroughMainColormap()
        {
            SunCgFour chip = Make();
            InitBt458(chip, 0x43); // palette RAM on, both overlay inputs on
            // Set palette entry 0x55 to (R=0x12, G=0x34, B=0x56)
            chip.WriteByte(REG_BASE + 0x00, 0x55);
            chip.WriteByte(REG_BASE + 0x04, 0x12);
            chip.WriteByte(REG_BASE + 0x04, 0x34);
            chip.WriteByte(REG_BASE + 0x04, 0x56);

            // Enable plane is zero → color plane shown.
            chip.Color.WriteByte(COLOR_BASE, 0x55);

            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            Assert.That(buf![0], Is.EqualTo(0xFF123456u));
        }

        // ── Bt458 control registers (data sheet Table 1-3, section 1.3) ──

        /// <summary>
        /// Program the Bt458 the way the Sun-3/60 v3.0.1 PROM does (measured):
        /// read mask 0xFF, blink mask 0, the given command, test 0.
        /// </summary>
        /// <param name="chip">The chip to program.</param>
        /// <param name="command">Command register value.</param>
        private static void InitBt458(SunCgFour chip, byte command)
        {
            chip.WriteByte(REG_BASE + 0x00, 0x04);
            chip.WriteByte(REG_BASE + 0x08, 0xFF);
            chip.WriteByte(REG_BASE + 0x00, 0x05);
            chip.WriteByte(REG_BASE + 0x08, 0x00);
            chip.WriteByte(REG_BASE + 0x00, 0x06);
            chip.WriteByte(REG_BASE + 0x08, command);
            chip.WriteByte(REG_BASE + 0x00, 0x07);
            chip.WriteByte(REG_BASE + 0x08, 0x00);
        }

        /// <summary>
        /// Write the four overlay colour registers starting at address 0.
        /// </summary>
        /// <param name="chip">The chip to program.</param>
        /// <param name="rgb">Twelve bytes: R, G, B for overlay colours 0 to 3.</param>
        private static void WriteOverlayColours(SunCgFour chip, byte[] rgb)
        {
            chip.WriteByte(REG_BASE + 0x00, 0x00);
            for (int i = 0; i < rgb.Length; i++)
            {
                chip.WriteByte(REG_BASE + 0x0C, rgb[i]);
            }
        }

        /// <summary>The overlay colours the v3.0.1 PROM writes (measured): yellow, white, cyan, black.</summary>
        private static readonly byte[] PromOverlayColours =
        {
            0xFF, 0xFF, 0x00,
            0xFF, 0xFF, 0xFF,
            0x00, 0xFF, 0xFF,
            0x00, 0x00, 0x00,
        };

        [Test]
        public void Bt458_ControlRegisters_WriteRead_ThroughTheAddressRegister()
        {
            SunCgFour chip = Make();
            InitBt458(chip, 0x73);

            chip.WriteByte(REG_BASE + 0x00, 0x04);
            Assert.That(chip.ReadByte(REG_BASE + 0x08), Is.EqualTo((byte)0xFF), "read mask");
            chip.WriteByte(REG_BASE + 0x00, 0x05);
            Assert.That(chip.ReadByte(REG_BASE + 0x08), Is.EqualTo((byte)0x00), "blink mask");
            chip.WriteByte(REG_BASE + 0x00, 0x06);
            Assert.That(chip.ReadByte(REG_BASE + 0x08), Is.EqualTo((byte)0x73), "command");
            Assert.That(chip.Bt458Command, Is.EqualTo((byte)0x73));
            Assert.That(chip.Bt458ReadMask, Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Bt458_ControlAccess_DoesNotStepTheAddressRegister()
        {
            SunCgFour chip = Make();
            chip.WriteByte(REG_BASE + 0x00, 0x06);
            chip.WriteByte(REG_BASE + 0x08, 0x43);
            chip.ReadByte(REG_BASE + 0x08);
            Assert.That(chip.ReadByte(REG_BASE + 0x00), Is.EqualTo((byte)0x06));
        }

        [Test]
        public void Bt458_TestRegister_KeepsOnlyTheLowNibble()
        {
            SunCgFour chip = Make();
            chip.WriteByte(REG_BASE + 0x00, 0x07);
            chip.WriteByte(REG_BASE + 0x08, 0xF5);
            Assert.That(chip.ReadByte(REG_BASE + 0x08) & 0x0F, Is.EqualTo(0x05));
        }

        [Test]
        public void Bt458_OverlayColours_WriteRead_AndAddressEndsAtFour()
        {
            SunCgFour chip = Make();
            WriteOverlayColours(chip, PromOverlayColours);

            Assert.That(chip.GetOverlayColor(0), Is.EqualTo(0xFFFFFF00u));
            Assert.That(chip.GetOverlayColor(1), Is.EqualTo(0xFFFFFFFFu));
            Assert.That(chip.GetOverlayColor(2), Is.EqualTo(0xFF00FFFFu));
            Assert.That(chip.GetOverlayColor(3), Is.EqualTo(0xFF000000u));
            // "the address register increments to $04 following a blue read or
            // write cycle to overlay register three"
            Assert.That(chip.ReadByte(REG_BASE + 0x00), Is.EqualTo((byte)0x04));

            chip.WriteByte(REG_BASE + 0x00, 0x02);
            Assert.That(chip.ReadByte(REG_BASE + 0x0C), Is.EqualTo((byte)0x00));
            Assert.That(chip.ReadByte(REG_BASE + 0x0C), Is.EqualTo((byte)0xFF));
            Assert.That(chip.ReadByte(REG_BASE + 0x0C), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Bt458_OverlayWrite_WithAddressAboveThree_IsIgnored()
        {
            SunCgFour chip = Make();
            WriteOverlayColours(chip, PromOverlayColours);
            chip.WriteByte(REG_BASE + 0x00, 0x05);
            chip.WriteByte(REG_BASE + 0x0C, 0x12);
            chip.WriteByte(REG_BASE + 0x0C, 0x34);
            chip.WriteByte(REG_BASE + 0x0C, 0x56);

            Assert.That(chip.GetOverlayColor(1), Is.EqualTo(0xFFFFFFFFu), "address 5 must not alias overlay colour 1");
            Assert.That(chip.ReadByte(REG_BASE + 0x00), Is.EqualTo((byte)0x05));
        }

        [Test]
        public void Bt458_PaletteWrap_FromFfToZero()
        {
            SunCgFour chip = Make();
            chip.WriteByte(REG_BASE + 0x00, 0xFF);
            chip.WriteByte(REG_BASE + 0x04, 0x01);
            chip.WriteByte(REG_BASE + 0x04, 0x02);
            chip.WriteByte(REG_BASE + 0x04, 0x03);
            Assert.That(chip.ReadByte(REG_BASE + 0x00), Is.EqualTo((byte)0x00));
            Assert.That(chip.GetPaletteColor(0xFF), Is.EqualTo(0xFF010203u));
        }

        [Test]
        public void Bt458_PeekOfPalettePort_DoesNotStepTheCounter()
        {
            SunCgFour chip = Make();
            chip.WriteByte(REG_BASE + 0x00, 0x10);
            Assert.That(chip.PeekByte(REG_BASE + 0x04), Is.EqualTo((byte)0x10));
            Assert.That(chip.PeekByte(REG_BASE + 0x04), Is.EqualTo((byte)0x10));
            Assert.That(chip.PeekByte(REG_BASE + 0x00), Is.EqualTo((byte)0x10));
        }

        // ── Pixel select: OL0 = enable plane, OL1 = overlay plane ─────

        /// <summary>
        /// Set pixel 0's enable bit, overlay bit and colour byte.
        /// </summary>
        /// <param name="chip">The chip.</param>
        /// <param name="enable">Enable-plane bit (OL0).</param>
        /// <param name="overlay">Overlay-plane bit (OL1).</param>
        /// <param name="colour">Colour-plane byte (P[7:0]).</param>
        private static uint Pixel0(SunCgFour chip, bool enable, bool overlay, byte colour)
        {
            chip.Enable.WriteByte(ENABLE_BASE, enable ? (byte)0x80 : (byte)0x00);
            chip.Overlay.WriteByte(OVERLAY_BASE, overlay ? (byte)0x80 : (byte)0x00);
            chip.Color.WriteByte(COLOR_BASE, colour);
            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            return buf![0];
        }

        [Test]
        public void Pixel_PromSetup_EnableSet_GivesBlackTextOnWhite()
        {
            SunCgFour chip = Make();
            InitBt458(chip, 0x73);
            WriteOverlayColours(chip, PromOverlayColours);

            Assert.That(Pixel0(chip, true, false, 0x00), Is.EqualTo(0xFFFFFFFFu),
                "enable 1, overlay 0 -> OL 01 -> overlay colour 1 (white background)");
            Assert.That(Pixel0(chip, true, true, 0x00), Is.EqualTo(0xFF000000u),
                "enable 1, overlay 1 -> OL 11 -> overlay colour 3 (black text)");
            Assert.That(Pixel0(chip, false, true, 0x00), Is.EqualTo(0xFF00FFFFu),
                "enable 0, overlay 1 -> OL 10 -> overlay colour 2");
        }

        [Test]
        public void Pixel_OverlaySelectZero_RamEnabled_UsesPaletteThroughReadMask()
        {
            SunCgFour chip = Make();
            InitBt458(chip, 0x43);
            WriteOverlayColours(chip, PromOverlayColours);
            chip.WriteByte(REG_BASE + 0x00, 0x05);
            chip.WriteByte(REG_BASE + 0x04, 0x64);
            chip.WriteByte(REG_BASE + 0x04, 0x41);
            chip.WriteByte(REG_BASE + 0x04, 0xB4);

            Assert.That(Pixel0(chip, false, false, 0x05), Is.EqualTo(0xFF6441B4u));

            // Read mask 0x0F: colour byte 0xF5 addresses entry 0x05.
            chip.WriteByte(REG_BASE + 0x00, 0x04);
            chip.WriteByte(REG_BASE + 0x08, 0x0F);
            Assert.That(Pixel0(chip, false, false, 0xF5), Is.EqualTo(0xFF6441B4u));
        }

        [Test]
        public void Pixel_OverlaySelectZero_RamDisabled_UsesOverlayColourZero()
        {
            SunCgFour chip = Make();
            InitBt458(chip, 0x03); // CR6 = 0
            WriteOverlayColours(chip, PromOverlayColours);
            Assert.That(Pixel0(chip, false, false, 0x05), Is.EqualTo(0xFFFFFF00u));
        }

        [Test]
        public void Pixel_OverlayDisplayDisabled_ForcesThatInputToZero()
        {
            SunCgFour chip = Make();
            WriteOverlayColours(chip, PromOverlayColours);

            InitBt458(chip, 0x41); // OL1 display off, OL0 on
            Assert.That(Pixel0(chip, true, true, 0x00), Is.EqualTo(0xFFFFFFFFu),
                "OL 11 masked to 01 -> overlay colour 1");

            InitBt458(chip, 0x40); // both off -> palette
            chip.WriteByte(REG_BASE + 0x00, 0x00);
            chip.WriteByte(REG_BASE + 0x04, 0x11);
            chip.WriteByte(REG_BASE + 0x04, 0x22);
            chip.WriteByte(REG_BASE + 0x04, 0x33);
            Assert.That(Pixel0(chip, true, true, 0x00), Is.EqualTo(0xFF112233u),
                "OL 11 masked to 00 with CR6 = 1 -> palette entry 0");
        }

        [Test]
        public void GetDisplayBuffer_VideoDisabled_ReturnsBlack()
        {
            SunCgFour chip = Make();
            chip.WriteByte(P4_ADDR + 3, 0x00); // clear VIDEO bit
            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            Assert.That(buf![0], Is.EqualTo(0xFF000000u));
        }

        // ── Capabilities ──────────────────────────────────────────────

        [Test]
        public void Capabilities_ReportsCg4Identity()
        {
            SunCgFour chip = Make();
            DisplayCapabilities caps = ((IDisplayChip)chip).Capabilities;
            Assert.That(caps.Width, Is.EqualTo(1152));
            Assert.That(caps.Height, Is.EqualTo(900));
            Assert.That(caps.ColorDepth, Is.EqualTo(8));
            Assert.That(caps.RefreshRate, Is.EqualTo(66.0));
        }

        // ── Reset ─────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsPlanesAndRestoresVideoEnable()
        {
            SunCgFour chip = Make();
            chip.Color.WriteByte(COLOR_BASE, 0xAB);
            chip.WriteByte(P4_ADDR + 3, 0x00); // clear VIDEO
            chip.Reset();
            Assert.That(chip.Color.ReadByte(COLOR_BASE), Is.EqualTo((byte)0x00));
            Assert.That(chip.P4ControlByte & 0x20, Is.EqualTo(0x20), "P4_REG_VIDEO restored on reset");
        }

        // ── MachineBuilder integration ────────────────────────────────

        [Test]
        public void MachineBuilder_Integration_AllFourWindowsAttach()
        {
            SunCgFour chip = Make();

            ISystemBus bus = new MachineBuilder()
                .Memory()
                    .Chip(chip, "CGFOUR")
                .Build();
            bus.AttachMemoryDevice(chip.Overlay);
            bus.AttachMemoryDevice(chip.Enable);
            bus.AttachMemoryDevice(chip.Color);

            // P4 type via bus
            Assert.That(bus.ReadMemory(P4_ADDR + 0), Is.EqualTo((byte)0x41));

            // Bt458 set-up as the cg4 driver does it: read mask 0xFF, command 0x43.
            bus.WriteMemory(REG_BASE + 0x00, 0x04);
            bus.WriteMemory(REG_BASE + 0x08, 0xFF);
            bus.WriteMemory(REG_BASE + 0x00, 0x06);
            bus.WriteMemory(REG_BASE + 0x08, 0x43);

            // Palette + pixel end-to-end
            bus.WriteMemory(REG_BASE + 0x00, 0x42);
            bus.WriteMemory(REG_BASE + 0x04, 0xAA);
            bus.WriteMemory(REG_BASE + 0x04, 0xBB);
            bus.WriteMemory(REG_BASE + 0x04, 0xCC);
            bus.WriteMemory(COLOR_BASE, 0x42);

            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            Assert.That(buf![0], Is.EqualTo(0xFFAABBCCu));
        }
    }
}
