//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Model B+ 128K regression gates: the sideways-RAM banks (0, 1, 12, 13) must
    /// round-trip writes through the real machine bus via ROMSEL, and the real B+ MOS
    /// must still boot to its banner with the extra RAM banks present.
    /// </summary>
    [TestFixture]
    public class BbcBPlus128Tests
    {
        private const uint Mode7Base = 0x7C00;
        private const uint Mode7End = 0x7FFF;
        private const uint RomSel = 0xFE30;

        [Test]
        public void SidewaysRam_RoundTripsThroughTheBus_ViaRomsel()
        {
            // No ROMs needed — this is pure banked-memory behaviour through the bus.
            BbcModelBPlus128Machine m = new BbcModelBPlus128Machine();
            m.Reset();

            // Select sideways-RAM bank 0 (ROMSEL=0x00 → bank 0, bit 7 clear so the
            // private-RAM overlay stays off) and write across $8000-$BFFF.
            m.Bus.WriteMemory(RomSel, 0x00);
            m.Bus.WriteMemory(0x8000, 0x5A);
            m.Bus.WriteMemory(0xBFFF, 0xA5);
            Assert.That(m.Bus.ReadMemory(0x8000), Is.EqualTo(0x5A));
            Assert.That(m.Bus.ReadMemory(0xBFFF), Is.EqualTo(0xA5));

            // Bank 12 is a SEPARATE RAM bank — select it and confirm it is independent.
            m.Bus.WriteMemory(RomSel, 0x0C);
            Assert.That(m.Bus.ReadMemory(0x8000), Is.Not.EqualTo(0x5A), "bank 12 must not see bank 0's data");
            m.Bus.WriteMemory(0x8000, 0x3C);
            Assert.That(m.Bus.ReadMemory(0x8000), Is.EqualTo(0x3C));

            // Back to bank 0 — its data survived the bank switch.
            m.Bus.WriteMemory(RomSel, 0x00);
            Assert.That(m.Bus.ReadMemory(0x8000), Is.EqualTo(0x5A));
        }

        // Acorn BBC Microcomputer Service Manual, October 1985, IC36 and IC39: address bit 2 chooses the register
        // in $FE30-$FE3F. Sections 5.4.1 to 5.4.3: the ROM number is bits 3-0 and the paged RAM bit 7 of $FE30,
        // shadow mode is bit 7 of $FE34.
        [Test]
        public void PagingRegisters_AreChosenByAddressBit2()
        {
            BbcModelBPlus128Machine m = new BbcModelBPlus128Machine();
            m.Reset();
            for (uint address = 0xFE30; address <= 0xFE3F; address++)
            {
                bool romNumber = (address & 4) == 0;
                m.Bus.WriteMemory(0xFE30, 0x00);
                m.Bus.WriteMemory(0xFE34, 0x00);

                m.Bus.WriteMemory(address, 0x8C);
                Assert.That(m.SidewaysRom.ActiveBank, Is.EqualTo(romNumber ? 12 : 0), $"Service Manual, IC36: ROM number, ${address:X4}");
                Assert.That(m.BPlusMemory!.MemSel, Is.EqualTo(romNumber), $"Service Manual 5.4.2: paged RAM bit, ${address:X4}");
                Assert.That(m.BPlusMemory!.ShadowDisplay, Is.EqualTo(!romNumber), $"Service Manual 5.4.3, IC39: shadow bit, ${address:X4}");

                m.Bus.WriteMemory(address, 0x70);
                Assert.That(m.SidewaysRom.ActiveBank, Is.EqualTo(0), $"Service Manual 5.4.1: only bits 3-0 are the ROM number, ${address:X4}");
                Assert.That(m.BPlusMemory!.MemSel, Is.False, $"Service Manual 5.4.2: bits 6-4 are not the paged RAM bit, ${address:X4}");
                Assert.That(m.BPlusMemory!.ShadowDisplay, Is.False, $"Service Manual 5.4.3: bits 6-0 are not the shadow bit, ${address:X4}");
            }
        }

        [Test]
        public void NonRamBank_IgnoresWrites_ThroughTheBus()
        {
            BbcModelBPlus128Machine m = new BbcModelBPlus128Machine();
            m.Reset();

            // Bank 15 is the language ROM (or an empty socket without ROMs) — never RAM.
            Assert.That(m.SidewaysRom.IsSlotRam(15), Is.False);
            m.Bus.WriteMemory(RomSel, 0x0F);
            byte before = m.Bus.ReadMemory(0x8000);
            m.Bus.WriteMemory(0x8000, (byte)(before ^ 0xFF));
            Assert.That(m.Bus.ReadMemory(0x8000), Is.EqualTo(before), "a ROM / empty bank must ignore bus writes");
        }

        [Test]
        [Timeout(60_000)]
        public void BPlus128_Boot_ProducesBannerAndPrompt()
        {
            BBCMicroMachine m = new BbcModelBPlus128Machine();
            if (m.HasMissingRequiredRoms)
            {
                Assert.Ignore("BBC B+ MOS (bpos.rom) + BASIC II ROMs not present — drop them in to run the B+ 128K boot gate.");
                return;
            }

            m.Reset();

            const string Banner = "Acorn OS";
            const string Prompt = ">";
            bool sawBanner = false;
            bool sawPrompt = false;

            for (int frame = 0; frame < 60 && !(sawBanner && sawPrompt); frame++)
            {
                m.Run(40_000);
                string screen = ScanMode7Text(m);
                if (!sawBanner && screen.Contains(Banner)) sawBanner = true;
                if (sawBanner && screen.Contains(Prompt)) sawPrompt = true;
            }

            Assert.That(sawBanner, Is.True, "B+ 128K MODE 7 screen never showed the 'Acorn OS' banner");
            Assert.That(sawPrompt, Is.True, "B+ 128K MODE 7 screen never showed the '>' prompt after the banner");
        }

        private static string ScanMode7Text(BBCMicroMachine m)
        {
            StringBuilder sb = new StringBuilder((int)(Mode7End - Mode7Base + 1));
            for (uint addr = Mode7Base; addr <= Mode7End; addr++)
            {
                byte code = (byte)(m.Bus.ReadMemory(addr) & 0x7F);
                sb.Append(code >= 0x20 ? (char)code : ' ');
            }
            return sb.ToString();
        }
    }
}
