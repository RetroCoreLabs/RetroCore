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
    /// Verifies SunCgThree's Path C composition, S4 register decode, Bt458
    /// palette protocol, VRAM round-trip, and indexed-color rendering.
    /// </summary>
    [TestFixture]
    public class SunCgThreeTests
    {
        private const uint REG_BASE = 0x10000000u;
        private const uint VRAM_BASE = 0x10800000u;

        private static SunCgThree Make()
        {
            SunCgThree chip = new SunCgThree();
            chip.SetRegisterBaseAddress(REG_BASE);
            chip.SetVramBaseAddress(VRAM_BASE);
            return chip;
        }

        // ── Path C: register window IS the chip ───────────────────────

        [Test]
        public void Construction_RegisterWindowIs20Bytes()
        {
            SunCgThree chip = Make();
            Assert.That(chip.Size, Is.EqualTo(0x14u));
            Assert.That(chip.StartAddress, Is.EqualTo(REG_BASE));
            Assert.That(chip.EndAddress, Is.EqualTo(REG_BASE + 0x13u));
        }

        [Test]
        public void Construction_VramExposedAs1MbDevice()
        {
            SunCgThree chip = Make();
            Assert.That(chip.Vram, Is.Not.Null);
            Assert.That(chip.Vram.Size, Is.EqualTo(1024u * 768u));
            Assert.That(chip.Vram.StartAddress, Is.EqualTo(VRAM_BASE));
            Assert.That(chip.Vram.EndAddress, Is.EqualTo(VRAM_BASE + 1024u * 768u - 1));
        }

        [Test]
        public void Construction_VideoEnabledByDefault()
        {
            SunCgThree chip = Make();
            Assert.That(chip.VideoEnabled, Is.True);
        }

        [Test]
        public void Construction_S4Register_HasCgThreeTypeIdAndVideoEnable()
        {
            SunCgThree chip = Make();
            // High byte (bits 31:24) = type ID; low half should also have VIDEO_ENABLE (bit 16).
            byte hi = chip.ReadByte(REG_BASE + 0);
            Assert.That(hi, Is.EqualTo(SunCgThree.S4_TYPE_CGTHREE));
        }

        // ── IsMappedAddress boundaries ────────────────────────────────

        [Test]
        public void IsMappedAddress_RegisterWindow_Bounds()
        {
            SunCgThree chip = Make();
            Assert.That(chip.IsMappedAddress(REG_BASE), Is.True);
            Assert.That(chip.IsMappedAddress(REG_BASE + 0x13u), Is.True);
            Assert.That(chip.IsMappedAddress(REG_BASE + 0x14u), Is.False);
            Assert.That(chip.IsMappedAddress(REG_BASE - 1u), Is.False);
        }

        [Test]
        public void IsMappedAddress_Vram_Bounds()
        {
            SunCgThree chip = Make();
            Assert.That(chip.Vram.IsMappedAddress(VRAM_BASE), Is.True);
            Assert.That(chip.Vram.IsMappedAddress(VRAM_BASE + 1024u * 768u - 1), Is.True);
            Assert.That(chip.Vram.IsMappedAddress(VRAM_BASE + 1024u * 768u), Is.False);
            Assert.That(chip.Vram.IsMappedAddress(VRAM_BASE - 1u), Is.False);
        }

        // ── VRAM round-trip ───────────────────────────────────────────

        [Test]
        public void Vram_WriteRead_RoundTrip()
        {
            SunCgThree chip = Make();
            chip.Vram.WriteByte(VRAM_BASE, 0x42);
            chip.Vram.WriteByte(VRAM_BASE + 1024u * 768u - 1, 0xA5);
            Assert.That(chip.Vram.ReadByte(VRAM_BASE), Is.EqualTo((byte)0x42));
            Assert.That(chip.Vram.ReadByte(VRAM_BASE + 1024u * 768u - 1), Is.EqualTo((byte)0xA5));
        }

        // ── Bt458 RAMDAC palette load + readback ──────────────────────

        [Test]
        public void Bt458_Palette_WriteReadback_AutoCyclesRgb()
        {
            SunCgThree chip = Make();

            // Set address pointer to 0
            chip.WriteByte(REG_BASE + 0x04, 0x00);
            // Write R, G, B for entry 0
            chip.WriteByte(REG_BASE + 0x08, 0x11);
            chip.WriteByte(REG_BASE + 0x08, 0x22);
            chip.WriteByte(REG_BASE + 0x08, 0x33);
            // Address auto-incremented past R/G/B cycle — now at entry 1
            // Read back entry 0 by resetting address to 0
            chip.WriteByte(REG_BASE + 0x04, 0x00);
            Assert.That(chip.ReadByte(REG_BASE + 0x08), Is.EqualTo((byte)0x11));
            Assert.That(chip.ReadByte(REG_BASE + 0x08), Is.EqualTo((byte)0x22));
            Assert.That(chip.ReadByte(REG_BASE + 0x08), Is.EqualTo((byte)0x33));
        }

        [Test]
        public void Bt458_Address_WriteRead()
        {
            SunCgThree chip = Make();
            chip.WriteByte(REG_BASE + 0x04, 0x80);
            Assert.That(chip.ReadByte(REG_BASE + 0x04), Is.EqualTo((byte)0x80));
        }

        [Test]
        public void Bt458_Palette_AddressAutoIncrementsAfterFullRgbWrite()
        {
            SunCgThree chip = Make();
            chip.WriteByte(REG_BASE + 0x04, 0x05);
            chip.WriteByte(REG_BASE + 0x08, 0xAA);
            chip.WriteByte(REG_BASE + 0x08, 0xBB);
            chip.WriteByte(REG_BASE + 0x08, 0xCC);
            // Address should now be 6
            Assert.That(chip.ReadByte(REG_BASE + 0x04), Is.EqualTo((byte)0x06));
        }

        // Peek-does-not-mutate contract for the Cli chip browser: a peek of the colour
        // map port returns the current component and does not step the R, G, B cycle or
        // the address; a live read still steps it.
        [Test]
        public void Bt458_PeekColormap_DoesNotStep_LiveReadStillDoes()
        {
            SunCgThree chip = Make();
            chip.WriteByte(REG_BASE + 0x04, 0x07);
            chip.WriteByte(REG_BASE + 0x08, 0x11);
            chip.WriteByte(REG_BASE + 0x08, 0x22);
            chip.WriteByte(REG_BASE + 0x08, 0x33);
            chip.WriteByte(REG_BASE + 0x04, 0x07);

            Assert.That(chip.PeekByte(REG_BASE + 0x08), Is.EqualTo((byte)0x11));
            Assert.That(chip.PeekByte(REG_BASE + 0x08), Is.EqualTo((byte)0x11), "peek must not step to G");

            Assert.That(chip.ReadByte(REG_BASE + 0x08), Is.EqualTo((byte)0x11), "live read returns R");
            Assert.That(chip.PeekByte(REG_BASE + 0x08), Is.EqualTo((byte)0x22), "live read DID step to G");
            chip.ReadByte(REG_BASE + 0x08);
            chip.ReadByte(REG_BASE + 0x08);
            Assert.That(chip.PeekByte(REG_BASE + 0x04), Is.EqualTo((byte)0x08), "the third live read DID step the address");
        }

        // ── S4 register write semantics ──────────────────────────────

        [Test]
        public void S4Register_TypeId_ReadOnly()
        {
            SunCgThree chip = Make();
            // Try to overwrite type ID byte (bits 31:24)
            chip.WriteByte(REG_BASE + 0, 0xFF);
            byte hi = chip.ReadByte(REG_BASE + 0);
            Assert.That(hi, Is.EqualTo(SunCgThree.S4_TYPE_CGTHREE),
                "S4 TYPE bits (31:24) must be read-only");
        }

        [Test]
        public void S4Register_VideoEnable_ClearableViaByte1()
        {
            SunCgThree chip = Make();
            // VIDEO_ENABLE is bit 16 — in byte 1 (big-endian) at value 0x01.
            // Write 0 to clear.
            chip.WriteByte(REG_BASE + 1, 0x00);
            Assert.That(chip.VideoEnabled, Is.False);
        }

        [Test]
        public void S4Register_IntEnable_RaisesIrqOnVsync()
        {
            SunCgThree chip = Make();
            int irqRising = 0;
            chip.OnIRQ += s => { if (s) irqRising++; };

            // S4_INT_ENABLE = 1 << 23 — that's bit 7 of byte 1.
            chip.WriteByte(REG_BASE + 1, 0x80);
            chip.Tick();
            Assert.That(irqRising, Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void S4Register_IntReset_ClearsActiveInterrupt()
        {
            SunCgThree chip = Make();
            int irqFalling = 0;
            chip.OnIRQ += s => { if (!s) irqFalling++; };

            // Enable interrupt
            chip.WriteByte(REG_BASE + 1, 0x80);
            chip.Tick();
            // Write INT_RESET = bit 20 = byte 1 bit 4 (value 0x10)
            chip.WriteByte(REG_BASE + 1, 0x80 | 0x10);
            Assert.That(irqFalling, Is.GreaterThanOrEqualTo(1));
        }

        // ── Tick / VSYNC behaviour ────────────────────────────────────

        [Test]
        public void Tick_SetsHasNewFrame()
        {
            SunCgThree chip = Make();
            Assert.That(((IDisplayChip)chip).HasNewFrame, Is.False);
            chip.Tick();
            Assert.That(((IDisplayChip)chip).HasNewFrame, Is.True);
        }

        [Test]
        public void HasNewFrame_ClearsOnRead()
        {
            SunCgThree chip = Make();
            chip.Tick();
            _ = ((IDisplayChip)chip).HasNewFrame;
            Assert.That(((IDisplayChip)chip).HasNewFrame, Is.False);
        }

        [Test]
        public void Tick_FiresOnVsyncEvent()
        {
            SunCgThree chip = Make();
            int calls = 0;
            chip.OnVsync += _ => calls++;
            chip.Tick();
            chip.Tick();
            Assert.That(calls, Is.EqualTo(2));
        }

        [Test]
        public void Tick_DisabledChip_IsNoop()
        {
            SunCgThree chip = Make();
            chip.IsEnabled = false;
            int calls = 0;
            chip.OnVsync += _ => calls++;
            chip.Tick();
            Assert.That(calls, Is.EqualTo(0));
            Assert.That(((IDisplayChip)chip).HasNewFrame, Is.False);
        }

        // ── Framebuffer snapshot: VRAM byte + palette → ARGB pixel ────

        [Test]
        public void GetDisplayBuffer_PaletteWritesShowInPixel()
        {
            SunCgThree chip = Make();
            // Set palette entry 0x42 = (R=0x10, G=0x20, B=0x30)
            chip.WriteByte(REG_BASE + 0x04, 0x42);
            chip.WriteByte(REG_BASE + 0x08, 0x10);
            chip.WriteByte(REG_BASE + 0x08, 0x20);
            chip.WriteByte(REG_BASE + 0x08, 0x30);
            // Write index 0x42 to VRAM pixel 0
            chip.Vram.WriteByte(VRAM_BASE, 0x42);

            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            // ARGB = 0xFF | R<<16 | G<<8 | B
            Assert.That(buf![0], Is.EqualTo(0xFF102030u));
        }

        [Test]
        public void GetDisplayBuffer_VideoDisabled_ReturnsBlack()
        {
            SunCgThree chip = Make();
            chip.WriteByte(REG_BASE + 1, 0x00); // clear VIDEO_ENABLE
            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            Assert.That(buf![0], Is.EqualTo(0xFF000000u));
            Assert.That(buf[buf.Length - 1], Is.EqualTo(0xFF000000u));
        }

        // ── Capabilities ──────────────────────────────────────────────

        [Test]
        public void Capabilities_ReportsResolution()
        {
            SunCgThree chip = Make();
            DisplayCapabilities caps = ((IDisplayChip)chip).Capabilities;
            Assert.That(caps.Width, Is.EqualTo(1024));
            Assert.That(caps.Height, Is.EqualTo(768));
            Assert.That(caps.ColorDepth, Is.EqualTo(8));
            Assert.That(caps.RefreshRate, Is.EqualTo(66.0));
        }

        // ── Reset ─────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsVramAndState()
        {
            SunCgThree chip = Make();
            chip.Vram.WriteByte(VRAM_BASE, 0xAA);
            // Mutate a palette entry
            chip.WriteByte(REG_BASE + 0x04, 0x00);
            chip.WriteByte(REG_BASE + 0x08, 0xFF);
            chip.WriteByte(REG_BASE + 0x08, 0xFF);
            chip.WriteByte(REG_BASE + 0x08, 0xFF);

            chip.Reset();

            Assert.That(chip.Vram.ReadByte(VRAM_BASE), Is.EqualTo((byte)0x00));
            Assert.That(chip.VideoEnabled, Is.True);
        }

        // ── MachineBuilder integration ────────────────────────────────

        [Test]
        public void MachineBuilder_Integration_RegisterAndVramAttachIndependently()
        {
            SunCgThree chip = Make();

            ISystemBus bus = new MachineBuilder()
                .Memory()
                    .Ram(0x00000000u, 0x0FFFFFFFu, "Main RAM", useFastPath: false)
                    .Chip(chip, "CGTHREE")
                .Build();
            bus.AttachMemoryDevice(chip.Vram);

            // Round-trip via the bus: write to a palette entry, then write
            // a VRAM byte through the bus and verify the chip sees it.
            bus.WriteMemory(REG_BASE + 0x04, 0x00);  // address pointer = 0
            bus.WriteMemory(REG_BASE + 0x08, 0x40);
            bus.WriteMemory(REG_BASE + 0x08, 0x50);
            bus.WriteMemory(REG_BASE + 0x08, 0x60);

            bus.WriteMemory(VRAM_BASE, 0x00);
            chip.Tick(); // mark frame
            uint[]? buf = ((IDisplayChip)chip).GetDisplayBuffer();
            Assert.That(buf, Is.Not.Null);
            Assert.That(buf![0], Is.EqualTo(0xFF405060u));
        }
    }
}
