//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.Chips.Atari.Blitter;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Integration tests for the Atari Mega ST — the ST plus the BLiTTER. Verifies
    /// the model wiring (blitter present + decoded), the plain-ST contrast (no
    /// blitter, window bus-errors), and a full machine-level blit driven through
    /// the physical bus exactly as the 68000's GEM blit routine would.
    /// </summary>
    [TestFixture]
    public class AtariMegaSTMachineTests
    {
        private const int Space = (int)AtariSTSpace.Physical;
        private const uint BlitterBase = 0xFF8A00;

        // ── Model identity ──────────────────────────────────────────────────

        [Test]
        public void MegaST_HasBlitter()
        {
            AtariMegaSTMachine machine = new AtariMegaSTMachine("MEGA2", null);
            Assert.That(machine.Blitter, Is.Not.Null);
        }

        [Test]
        public void PlainST_HasNoBlitter()
        {
            AtariSTMachine machine = new AtariSTMachine("1040");
            Assert.That(machine.Blitter, Is.Null);
        }

        [Test]
        public void MegaST_HasRtc()
        {
            AtariMegaSTMachine machine = new AtariMegaSTMachine("MEGA2", null);
            Assert.That(machine.Rtc, Is.Not.Null);
        }

        [Test]
        public void PlainST_HasNoRtc()
        {
            AtariSTMachine machine = new AtariSTMachine("1040");
            Assert.That(machine.Rtc, Is.Null);
        }

        [Test]
        public void MegaST_Rtc_IsReadableThroughTheBus()
        {
            // The RTC window is acknowledged on the Mega ST: a CPU read of the
            // seconds-units register ($FFFC21) returns a valid BCD digit (0-9) on D0-D3, not
            // the open-bus $FF a plain ST would float there. The chip has only those four data
            // lines (Ricoh RP5C15 data sheet, page 2), so D4-D7 read 1.
            AtariMegaSTMachine machine = new AtariMegaSTMachine("MEGA2", null);
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            byte secondsUnits = bus.ReadPhysical(0xFFFC21, Space);
            Assert.That(secondsUnits & 0x0F, Is.LessThanOrEqualTo(9), "seconds-units must be a single BCD digit from the RTC");
            Assert.That(secondsUnits & 0xF0, Is.EqualTo(0xF0), "nothing drives D4-D7");
        }

        [Test]
        public void MegaST_DefaultConfig_Is2MB()
        {
            AtariMegaSTMachine machine = new AtariMegaSTMachine("MEGA2", null);
            Assert.That(machine.ConfigId, Is.EqualTo("MEGA2"));
            Assert.That(machine.RamBytes, Is.EqualTo(2u * 1024u * 1024u));
        }

        // ── Address decode ──────────────────────────────────────────────────

        [Test]
        [TestCase(0xFF8A00u)]   // BLiTTER base
        [TestCase(0xFF8A3Du)]   // last BLiTTER register (skew)
        [TestCase(0xFF8A3Fu)]   // end of the tolerated window
        public void Translator_WithBlitter_AcknowledgesBlitterWindow(uint address)
        {
            AtariSTAddressTranslator t = new AtariSTAddressTranslator();
            t.SetRom(0xE00000, 256u * 1024u);
            t.SetBlitterPresent(true);
            bool ok = t.Translate(address, AccessKind.Read, 0, out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.True, $"address ${address:X6} must acknowledge when a blitter is fitted");
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
        }

        [Test]
        public void Translator_WithoutBlitter_BusErrorsBlitterWindow()
        {
            // The plain-ST default — TOS's blitter probe must bus-error so TOS
            // records "no blitter".
            AtariSTAddressTranslator t = new AtariSTAddressTranslator();
            t.SetRom(0xE00000, 256u * 1024u);
            bool ok = t.Translate(0xFF8A00, AccessKind.Read, 0, out _, out _, out TranslationFault fault);
            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(TranslationFault.BusError));
        }

        // ── Machine-level blit through the physical bus ─────────────────────

        [Test]
        public void MegaST_Blit_CopiesRamThroughTheBus()
        {
            AtariMegaSTMachine machine = new AtariMegaSTMachine("MEGA2", null);
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;

            // Seed a source word in RAM and clear the destination.
            const uint srcAddr = 0x1000;
            const uint dstAddr = 0x2000;
            bus.WritePhysical16(srcAddr, Space, 0xC0DE);
            bus.WritePhysical16(dstAddr, Space, 0x0000);

            // Program a single-word copy directly on the memory-mapped blitter,
            // exactly as 68000 register writes would (the chip is on the bus at
            // $FF8A00). HOP = source (2), LOP = D' = HOP (3), all-ones endmasks.
            AtariBlitter blt = machine.Blitter!;
            WriteWordReg(blt, 0x20, 2);          // src X incr
            WriteLongReg(blt, 0x24, srcAddr);    // src addr
            WriteWordReg(blt, 0x28, 0xFFFF);     // endmask 1
            WriteWordReg(blt, 0x2A, 0xFFFF);     // endmask 2
            WriteWordReg(blt, 0x2C, 0xFFFF);     // endmask 3
            WriteWordReg(blt, 0x2E, 2);          // dst X incr
            WriteLongReg(blt, 0x32, dstAddr);    // dst addr
            WriteWordReg(blt, 0x36, 1);          // x count
            WriteWordReg(blt, 0x38, 1);          // y count
            blt.WriteByte(BlitterBase + 0x3A, 2);    // HOP = source
            blt.WriteByte(BlitterBase + 0x3B, 3);    // LOP = D' = HOP
            blt.WriteByte(BlitterBase + 0x3D, 0);    // skew
            blt.WriteByte(BlitterBase + 0x3C, 0x80); // BUSY = start

            Assert.That(blt.Busy, Is.False, "BUSY must clear on completion");
            Assert.That(bus.ReadPhysical16(dstAddr, Space), Is.EqualTo(0xC0DE),
                "destination RAM must hold the copied source word after the blit");
        }

        [Test]
        public void MegaST_Reset_DoesNotThrow()
        {
            AtariMegaSTMachine machine = new AtariMegaSTMachine("MEGA2", null);
            Assert.DoesNotThrow(() => machine.Reset());
            Assert.That(machine.Blitter, Is.Not.Null);
        }

        // ── Helpers (big-endian register writes, like the 68000 bus) ────────

        private static void WriteWordReg(AtariBlitter blt, uint offset, ushort value)
        {
            blt.WriteByte(BlitterBase + offset, (byte)(value >> 8));
            blt.WriteByte(BlitterBase + offset + 1, (byte)value);
        }

        private static void WriteLongReg(AtariBlitter blt, uint offset, uint value)
        {
            blt.WriteByte(BlitterBase + offset + 0, (byte)(value >> 24));
            blt.WriteByte(BlitterBase + offset + 1, (byte)(value >> 16));
            blt.WriteByte(BlitterBase + offset + 2, (byte)(value >> 8));
            blt.WriteByte(BlitterBase + offset + 3, (byte)value);
        }
    }
}
