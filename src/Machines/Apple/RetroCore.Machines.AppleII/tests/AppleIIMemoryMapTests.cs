//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Comprehensive regression tests for <see cref="AppleIIMemoryMap"/> routing:
    /// main vs aux RAM (RAMRD / RAMWRT), ALTZP zero-page/stack, 80STORE video-page
    /// carving, the Language-Card $D000-$FFFF banking (bank 1/2, shared, aux),
    /// LC read-RAM-vs-ROM + write enable, ROM write-protect, and CxROM routing.
    /// </summary>
    [TestFixture]
    public class AppleIIMemoryMapTests
    {
        private static (AppleIISoftSwitches sw, AppleIIMemoryMap mem) New()
        {
            AppleIISoftSwitches sw = new AppleIISoftSwitches();
            sw.Reset();
            AppleIIMemoryMap mem = new AppleIIMemoryMap(sw);
            mem.Reset();
            return (sw, mem);
        }

        // ── Main / aux RAM ──────────────────────────────────────────────────────

        [Test]
        public void MainRam_ReadWrite_RoundTrips()
        {
            (_, AppleIIMemoryMap mem) = New();
            mem.WriteByte(0x0300, 0x42);
            Assert.That(mem.ReadByte(0x0300), Is.EqualTo((byte)0x42));
            Assert.That(mem.MainRam[0x0300], Is.EqualTo((byte)0x42));
            Assert.That(mem.AuxRam[0x0300], Is.EqualTo((byte)0x00));
        }

        [Test]
        public void RamRd_RoutesReadsToAux()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            mem.MainRam[0x0900] = 0x11;
            mem.AuxRam[0x0900] = 0x99;

            Assert.That(mem.ReadByte(0x0900), Is.EqualTo((byte)0x11), "RAMRD off → main");
            sw.Write(0xC003, 0);  // RAMRD on
            Assert.That(mem.ReadByte(0x0900), Is.EqualTo((byte)0x99), "RAMRD on → aux");
        }

        [Test]
        public void RamWrt_RoutesWritesToAux()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            sw.Write(0xC005, 0);  // RAMWRT on
            mem.WriteByte(0x0900, 0x55);
            Assert.That(mem.AuxRam[0x0900], Is.EqualTo((byte)0x55));
            Assert.That(mem.MainRam[0x0900], Is.EqualTo((byte)0x00));
        }

        [Test]
        public void AltZp_RoutesZeroPageAndStackToAux()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            sw.Write(0xC009, 0);  // ALTZP on
            mem.WriteByte(0x0050, 0x77);
            mem.WriteByte(0x01FF, 0x88);
            Assert.That(mem.AuxRam[0x0050], Is.EqualTo((byte)0x77));
            Assert.That(mem.AuxRam[0x01FF], Is.EqualTo((byte)0x88));
            Assert.That(mem.MainRam[0x0050], Is.EqualTo((byte)0x00));
        }

        // ── 80STORE video-page carving ──────────────────────────────────────────

        [Test]
        public void Store80_TextPage_FollowsPage2()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            sw.Write(0xC001, 0);   // 80STORE on
            sw.Read(0xC055);       // PAGE2 on
            mem.WriteByte(0x0400, 0x33);
            Assert.That(mem.AuxRam[0x0400], Is.EqualTo((byte)0x33), "80STORE+PAGE2 → text page in aux");

            sw.Read(0xC054);       // PAGE1
            mem.WriteByte(0x0401, 0x34);
            Assert.That(mem.MainRam[0x0401], Is.EqualTo((byte)0x34), "80STORE+PAGE1 → text page in main");
        }

        [Test]
        public void Store80_HiResPage_FollowsPage2_OnlyWhenHiRes()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            sw.Write(0xC001, 0);   // 80STORE on
            sw.Read(0xC055);       // PAGE2 on

            // Without HIRES, $2000 uses plain RAMWRT (main, since RAMWRT off).
            mem.WriteByte(0x2000, 0x10);
            Assert.That(mem.MainRam[0x2000], Is.EqualTo((byte)0x10));

            sw.Read(0xC057);       // HIRES on → $2000-$3FFF now carved to aux on PAGE2
            mem.WriteByte(0x2001, 0x20);
            Assert.That(mem.AuxRam[0x2001], Is.EqualTo((byte)0x20));
        }

        // ── Language Card $D000-$FFFF ───────────────────────────────────────────

        [Test]
        public void LanguageCard_ReadsRom_ByDefault()
        {
            (_, AppleIIMemoryMap mem) = New();
            mem.InternalRom[0xD000 - 0xC000] = 0xAB;   // $D000 lives at InternalRom offset $1000
            Assert.That(mem.ReadByte(0xD000), Is.EqualTo((byte)0xAB), "LcReadRam off → ROM");
        }

        [Test]
        public void LanguageCard_WriteProtected_WhenWriteRamOff()
        {
            (_, AppleIIMemoryMap mem) = New();
            mem.InternalRom[0xD000 - 0xC000] = 0xAB;
            mem.WriteByte(0xD000, 0xFF);   // write-disabled LC drops the write
            Assert.That(mem.ReadByte(0xD000), Is.EqualTo((byte)0xAB));
        }

        [Test]
        public void LanguageCard_Bank2_ReadWrite_RoundTrips()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            // x=3 twice → bank 2, read RAM, write enabled.
            sw.Read(0xC083); sw.Read(0xC083);
            mem.WriteByte(0xD000, 0x5A);
            Assert.That(mem.ReadByte(0xD000), Is.EqualTo((byte)0x5A));
            // ROM underneath is untouched.
            Assert.That(mem.InternalRom[0x1000], Is.EqualTo((byte)0x00));
        }

        [Test]
        public void LanguageCard_Bank1AndBank2_AreDistinctAt_D000()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();

            // Bank 2: write 0x5A at $D000.
            sw.Read(0xC083); sw.Read(0xC083);
            mem.WriteByte(0xD000, 0x5A);

            // Bank 1: write 0x6B at $D000 (x=B twice).
            sw.Read(0xC08B); sw.Read(0xC08B);
            mem.WriteByte(0xD000, 0x6B);
            Assert.That(mem.ReadByte(0xD000), Is.EqualTo((byte)0x6B), "bank 1 read");

            // Back to bank 2 (read RAM) — original value still there.
            sw.Read(0xC080);
            Assert.That(mem.ReadByte(0xD000), Is.EqualTo((byte)0x5A), "bank 2 read");
        }

        [Test]
        public void LanguageCard_E000_Shared_AcrossBanks()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            // Bank 2 write at $E000.
            sw.Read(0xC083); sw.Read(0xC083);
            mem.WriteByte(0xE000, 0x77);
            // Switch to bank 1 read — $E000 is the SHARED region (not banked).
            sw.Read(0xC088);   // bank 1, read RAM
            Assert.That(mem.ReadByte(0xE000), Is.EqualTo((byte)0x77));
        }

        [Test]
        public void LanguageCard_AltZp_SelectsAuxBank()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            sw.Write(0xC009, 0);          // ALTZP on → LC comes from aux
            sw.Read(0xC083); sw.Read(0xC083);  // bank 2, read RAM, write
            mem.WriteByte(0xD000, 0x3C);
            Assert.That(mem.ReadByte(0xD000), Is.EqualTo((byte)0x3C));
            // The MAIN bank-2 array must be untouched (we wrote the aux bank).
            sw.Write(0xC008, 0);          // ALTZP off → main LC
            Assert.That(mem.ReadByte(0xD000), Is.EqualTo((byte)0x00));
        }

        // ── CxROM ($C100-$CFFF) ─────────────────────────────────────────────────

        [Test]
        public void CxRom_InternalVsSlot()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            mem.InternalRom[0x0100] = 0xC1;   // $C100

            Assert.That(mem.ReadByte(0xC100), Is.EqualTo((byte)0x00), "INTCXROM off, no slot card → 0");
            sw.Write(0xC007, 0);              // SETINTCXROM
            Assert.That(mem.ReadByte(0xC100), Is.EqualTo((byte)0xC1), "INTCXROM on → internal ROM");
        }

        [Test]
        public void CxRom_C3xx_InternalUnlessSlotC3Rom()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            mem.InternalRom[0x0300] = 0xC3;   // $C300

            // INTCXROM off but $C3xx still serves internal (the IIe quirk).
            Assert.That(mem.ReadByte(0xC300), Is.EqualTo((byte)0xC3));
            sw.Write(0xC00B, 0);              // SETC3ROM (slot 3 ROM)
            Assert.That(mem.ReadByte(0xC300), Is.EqualTo((byte)0x00), "now serves slot 3 (empty → 0)");
        }

        /// <summary>
        /// A reference to the //e's own $C3 page brings its ROM in at $C800, and $CFFF, read or
        /// written, takes it out again (Apple IIe Technical Reference Manual, pages 133 and 150).
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ExpansionRom_IsTheMachinesOwn_AfterTheC3Page_UntilCFFF(bool write)
        {
            (_, AppleIIMemoryMap mem) = New();
            mem.InternalRom[0x0800] = 0xC8;   // $C800
            byte before = mem.ReadByte(0xC800);
            mem.PeekByte(0xC300);
            byte afterALook = mem.ReadByte(0xC800);
            mem.ReadByte(0xC305);
            byte after = mem.ReadByte(0xC800);
            if (write) mem.WriteByte(0xCFFF, 0);
            else mem.ReadByte(0xCFFF);
            byte released = mem.ReadByte(0xC800);

            Assert.That(before, Is.Zero, "nothing has asked for it yet");
            Assert.That(afterALook, Is.Zero, "a debugger's look changes nothing");
            Assert.That(after, Is.EqualTo(0xC8));
            Assert.That(released, Is.Zero, "after $CFFF");
        }

        /// <summary>With the card's ROM at $C300 (SLOTC3ROM on), $C800 stays with the cards.</summary>
        [Test]
        public void ExpansionRom_StaysWithTheCards_WhenSlot3HasItsOwnRom()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            mem.InternalRom[0x0800] = 0xC8;
            sw.Write(0xC00B, 0);
            mem.ReadByte(0xC305);
            Assert.That(mem.ReadByte(0xC800), Is.Zero);
        }

        [Test]
        public void CxRom_IsReadOnly()
        {
            (AppleIISoftSwitches sw, AppleIIMemoryMap mem) = New();
            sw.Write(0xC007, 0);              // INTCXROM on
            mem.InternalRom[0x0100] = 0xC1;
            mem.WriteByte(0xC100, 0xFF);     // dropped
            Assert.That(mem.ReadByte(0xC100), Is.EqualTo((byte)0xC1));
        }
    }
}
