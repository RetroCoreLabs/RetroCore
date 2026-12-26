//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Bus-error matrix for the Atari ST address decoder
    /// (<see cref="AtariSTAddressTranslator"/>): for every documented region of
    /// the 24-bit address space, assert the decoder either acknowledges
    /// (translation succeeds, identity physical address) or raises a bus error
    /// (translation fails with <see cref="TranslationFault.BusError"/>).
    /// </summary>
    /// <remarks>
    /// The map is the plain-ST one documented in the Atari ST hardware
    /// documentation: the entire <c>$000000-$3FFFFF</c> DRAM window acknowledges
    /// (populated rows are RAM, unpopulated rows float open-bus — neither
    /// bus-errors, which is what TOS's write-readback RAM sizing depends on), as
    /// do the ROM + 128 KB cartridge windows and the device-register + documented
    /// void I-O addresses. The address-space gaps (<c>$400000-$DFFFFF</c>,
    /// <c>$E40000-$FF7FFF</c>) and unassigned I-O (including the Blitter window,
    /// absent on a plain ST) bus-error.
    /// </remarks>
    [TestFixture]
    public class AtariSTBusErrorMatrixTests
    {
        private const uint Rom2Base = 0xE00000;       // TOS 2.x base
        private const uint Rom2Len = 256u * 1024u;    // 256 KB

        private static AtariSTAddressTranslator Build()
        {
            AtariSTAddressTranslator t = new AtariSTAddressTranslator();
            t.SetRom(Rom2Base, Rom2Len);
            return t;
        }

        private static bool Acknowledges(AtariSTAddressTranslator t, uint address)
        {
            bool ok = t.Translate(address, AccessKind.Read, 0, out _, out int space, out TranslationFault fault);
            if (ok)
            {
                Assert.That(space, Is.EqualTo(0), $"address ${address:X6} should resolve to flat space 0");
                Assert.That(fault, Is.EqualTo(TranslationFault.None), $"address ${address:X6} acknowledged → fault must be None");
            }
            else
            {
                Assert.That(fault, Is.EqualTo(TranslationFault.BusError), $"address ${address:X6} rejected → fault must be BusError");
            }
            return ok;
        }

        // ── Populated DRAM + reset-vector redirect ──────────────────────────

        [Test]
        public void ResetVectors_RedirectToRom()
        {
            AtariSTAddressTranslator t = Build();
            // $0-$7 redirect to the ROM header (SSP/PC), not RAM.
            t.Translate(0x000000, AccessKind.Read, 0, out uint pa0, out _, out _);
            t.Translate(0x000004, AccessKind.Read, 0, out uint pa4, out _, out _);
            Assert.That(pa0, Is.EqualTo(Rom2Base), "$0 must redirect to ROM base");
            Assert.That(pa4, Is.EqualTo(Rom2Base + 4), "$4 must redirect to ROM base + 4");
        }

        [Test]
        [TestCase(0x000100u)]   // low RAM (above the reset vectors)
        [TestCase(0x007FFFu)]   // system-variable area
        [TestCase(0x0FFFFFu)]   // last byte of 1 MB DRAM
        public void PopulatedDram_Acknowledges(uint address)
        {
            Assert.That(Acknowledges(Build(), address), Is.True);
        }

        [Test]
        [TestCase(0x100000u)]   // first byte past 1 MB of populated RAM
        [TestCase(0x200000u)]   // mid unpopulated DRAM (the address TOS's sizing loop probes)
        [TestCase(0x3FFFFFu)]   // top of the 4 MB DRAM window
        public void UnpopulatedDram_FloatsNoBusError(uint address)
        {
            // The whole $000000-$3FFFFF DRAM window acknowledges (DTACK) — populated
            // rows are RAM, unpopulated rows float open-bus. Neither bus-errors;
            // that float is exactly what TOS's write-then-readback sizing relies on.
            Assert.That(Acknowledges(Build(), address), Is.True);
        }

        // ── ROM + cartridge + gaps ──────────────────────────────────────────

        [Test]
        [TestCase(0xE00000u)]   // ROM base
        [TestCase(0xE3FFFFu)]   // ROM end (256 KB)
        [TestCase(0xFA0000u)]   // cartridge window base
        [TestCase(0xFBFFFFu)]   // cartridge window end
        public void RomAndCartridge_Acknowledge(uint address)
        {
            Assert.That(Acknowledges(Build(), address), Is.True);
        }

        [Test]
        [TestCase(0x400000u)]   // gap above DRAM area
        [TestCase(0xDFFFFFu)]   // gap just below ROM
        [TestCase(0xE40000u)]   // gap just above ROM
        [TestCase(0xF9FFFFu)]   // gap just below the cartridge window
        [TestCase(0xFC0000u)]   // gap above the cartridge window (TOS 2.x has no ROM here)
        [TestCase(0xFF7FFFu)]   // last byte before the I-O region
        public void AddressSpaceGaps_BusError(uint address)
        {
            Assert.That(Acknowledges(Build(), address), Is.False);
        }

        // ── I-O region: device registers + void → acknowledge ───────────────

        [Test]
        [TestCase(0xFF8001u)]   // MMU memory configuration
        [TestCase(0xFF8201u)]   // Shifter video base high
        [TestCase(0xFF8240u)]   // Shifter palette 0
        [TestCase(0xFF8260u)]   // Shifter resolution
        [TestCase(0xFF8604u)]   // DMA / FDC data
        [TestCase(0xFF8606u)]   // DMA status / mode
        [TestCase(0xFF8800u)]   // YM2149 PSG select
        [TestCase(0xFF8804u)]   // YM2149 PSG select mirror (only A1 decoded)
        [TestCase(0xFF8806u)]   // YM2149 PSG data mirror (only A1 decoded)
        [TestCase(0xFF88FEu)]   // YM2149 PSG data mirror near the top of the window
        [TestCase(0xFFFA01u)]   // MFP GPIP
        [TestCase(0xFFFA17u)]   // MFP vector register
        [TestCase(0xFFFC00u)]   // keyboard ACIA control/status
        [TestCase(0xFFFC02u)]   // keyboard ACIA data
        [TestCase(0xFFFC04u)]   // MIDI ACIA control/status
        public void IoRegisters_Acknowledge(uint address)
        {
            Assert.That(Acknowledges(Build(), address), Is.True);
        }

        [Test]
        [TestCase(0xFF8270u)]   // Shifter void tail
        [TestCase(0xFFFA31u)]   // MFP void tail
        [TestCase(0xFFFC1Fu)]   // ACIA window void byte
        [TestCase(0xFFFC21u)]   // RTC / clock-test void on a plain ST
        [TestCase(0xFFFC40u)]   // upper I-O void below the MonSTer window
        [TestCase(0xFFFDFFu)]   // last byte before the MonSTer window
        [TestCase(0xFFFF00u)]   // upper I-O void above the MonSTer window
        [TestCase(0xFFFFFFu)]   // top of the address space (void)
        public void IoVoid_Acknowledges(uint address)
        {
            Assert.That(Acknowledges(Build(), address), Is.True);
        }

        // ── I-O region: unassigned + Blitter (plain ST) → bus error ─────────

        [Test]
        [TestCase(0xFF8A00u)]   // Blitter base — absent on a plain ST, TOS probes it
        [TestCase(0xFF8A3Fu)]   // Blitter end
        [TestCase(0xFF8002u)]   // unassigned, just above the MMU register
        [TestCase(0xFF8400u)]   // unassigned, between Shifter and DMA
        [TestCase(0xFF8900u)]   // unassigned, just above the PSG sound window ($FF8800-$FF88FF)
        [TestCase(0xFF860Eu)]   // unassigned, just above the DMA window
        [TestCase(0xFFFE00u)]   // MonSTer RAM-expansion register — absent → bus-error (else phantom alt-RAM at $400000)
        [TestCase(0xFFFEFFu)]   // end of the MonSTer register window — bus-error
        public void IoUnassignedAndBlitter_BusError(uint address)
        {
            Assert.That(Acknowledges(Build(), address), Is.False);
        }
    }
}
